// ClarityXO -- Live spectrum analyzer
//
// Captures the default render endpoint's output via WASAPI loopback (post-APO mix)
// and computes per-band energy at the 10 audiogram center frequencies.
// Raises LevelsUpdated on the UI thread at ~30 fps.
//
// Architecture note: runs entirely in the tray process — no APO changes required.
// Loopback captures what the user actually hears (post-correction), which is what
// we want for threshold-relative coloring.
//
// Retry behaviour: transient WASAPI errors (device transition, invalidation) are
// retried every 2 seconds. Permanent errors (unsupported format) give up immediately.

using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.Dsp;
using NAudio.Wave;
using Serilog;

namespace ClarityXO.Tray.Services;

public sealed class SpectrumAnalyzerService : IDisposable
{
    private static readonly int[] CenterFreqsHz = { 250, 500, 750, 1000, 1500, 2000, 3000, 4000, 6000, 8000 };

    // Assumed SPL at 0 dBFS for threshold-relative color mapping (not a real calibration).
    internal const float FullScaleSpl = 90f;

    private const int FftSize = 2048;
    private const int FftBits = 11; // log2(2048)
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    // 1-pole smoothing coefficients at 30 fps
    private static readonly float AlphaAttack  = 1f - MathF.Exp(-1f / (30f * 0.030f)); // ~30 ms attack
    private static readonly float AlphaRelease = 1f - MathF.Exp(-1f / (30f * 0.200f)); // ~200 ms release

    private readonly ILogger _log;
    private readonly Dispatcher _dispatcher;

    // Circular buffer: last FftSize float samples per channel
    private readonly float[] _bufL = new float[FftSize];
    private readonly float[] _bufR = new float[FftSize];
    private int _bufPos;
    private readonly object _bufLock = new();

    // Smoothed output levels in dBFS, initialized to silence
    private readonly float[] _smoothL = new float[10];
    private readonly float[] _smoothR = new float[10];

    // Per-band FFT bin range [min, max] inclusive, computed from sample rate at Start()
    private int[] _bandMin = Array.Empty<int>();
    private int[] _bandMax = Array.Empty<int>();

    private int _channels = 2;
    private WasapiLoopbackCapture? _capture;
    private DispatcherTimer?       _timer;
    private DispatcherTimer?       _retryTimer;
    private bool _disposed;

    /// <summary>
    /// Raised on the UI thread at ~30 fps. Arguments are (leftDb[10], rightDb[10]) in dBFS.
    /// The arrays are reused each call — do not store the reference.
    /// </summary>
    public event Action<float[], float[]>? LevelsUpdated;

    public SpectrumAnalyzerService(ILogger log)
    {
        _log        = log.ForContext<SpectrumAnalyzerService>();
        _dispatcher = Dispatcher.CurrentDispatcher;
        Array.Fill(_smoothL, -96f);
        Array.Fill(_smoothR, -96f);
    }

    public void Start()
    {
        TryStart();
    }

    public void Stop()
    {
        CancelRetry();
        TearDownCapture();
        _timer?.Stop();
        _timer = null;
    }

    // --- Internal start / retry ---

    private void TryStart()
    {
        if (_disposed) return;

        try
        {
            _capture = new WasapiLoopbackCapture();
            var fmt = _capture.WaveFormat;

            if (fmt.Encoding != WaveFormatEncoding.IeeeFloat)
            {
                // Permanent failure — unsupported endpoint format, no point retrying.
                _log.Warning("Spectrum analyzer: endpoint format {Encoding} is not IeeeFloat — disabled", fmt.Encoding);
                _capture.Dispose();
                _capture = null;
                return;
            }

            _channels = fmt.Channels;
            PrecomputeBandBins(fmt.SampleRate);

            _capture.DataAvailable    += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            _capture.StartRecording();

            _log.Information("Spectrum analyzer started: {Rate} Hz, {Ch} ch", fmt.SampleRate, fmt.Channels);
        }
        catch (COMException ex)
        {
            // Transient — device mid-transition (AUDCLNT_E_DEVICE_INVALIDATED etc.). Retry.
            _log.Warning("Spectrum analyzer failed to start ({Hr:#x}) — retrying in {Sec}s",
                ex.HResult, RetryInterval.TotalSeconds);
            TearDownCapture();
            ScheduleRetry();
            return;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Spectrum analyzer failed to start — retrying in {Sec}s", RetryInterval.TotalSeconds);
            TearDownCapture();
            ScheduleRetry();
            return;
        }

        // Start the 30 fps display timer only after capture is confirmed running.
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 30.0) };
            _timer.Tick += OnTimerTick;
        }
        _timer.Start();
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        // Fires on a NAudio background thread — marshal to the UI thread before
        // touching DispatcherTimer or scheduling a retry.
        _dispatcher.Invoke(() =>
        {
            if (_disposed) return;

            if (e.Exception != null)
            {
                _log.Warning(e.Exception, "Spectrum analyzer capture stopped unexpectedly — retrying in {Sec}s",
                    RetryInterval.TotalSeconds);
                TearDownCapture();
                _timer?.Stop();
                ScheduleRetry();
            }
            // If e.Exception is null the stop was intentional (Stop() was called) — do nothing.
        });
    }

    private void ScheduleRetry()
    {
        if (_disposed) return;

        _retryTimer?.Stop();
        _retryTimer = new DispatcherTimer { Interval = RetryInterval };
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer?.Stop();
            _retryTimer = null;
            TryStart();
        };
        _retryTimer.Start();
    }

    private void CancelRetry()
    {
        _retryTimer?.Stop();
        _retryTimer = null;
    }

    private void TearDownCapture()
    {
        if (_capture is null) return;
        try { _capture.StopRecording(); } catch { /* ignore */ }
        _capture.DataAvailable    -= OnDataAvailable;
        _capture.RecordingStopped -= OnRecordingStopped;
        _capture.Dispose();
        _capture = null;
    }

    // --- Audio capture callback ---

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        // Interpret byte buffer directly as float32 (endpoint is IeeeFloat, validated at TryStart)
        var floats = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded));
        int ch         = _channels;
        int frameCount = floats.Length / ch;

        lock (_bufLock)
        {
            for (int i = 0; i < frameCount; i++)
            {
                _bufL[_bufPos] = floats[i * ch];
                _bufR[_bufPos] = ch >= 2 ? floats[i * ch + 1] : floats[i * ch];
                _bufPos = (_bufPos + 1) % FftSize;
            }
        }
    }

    // --- 30 fps display timer ---

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_bandMin.Length == 0) return;

        // Snapshot ring buffer (ordered oldest→newest)
        var snapL = new float[FftSize];
        var snapR = new float[FftSize];
        lock (_bufLock)
        {
            for (int i = 0; i < FftSize; i++)
            {
                int src = (_bufPos + i) % FftSize;
                snapL[i] = _bufL[src];
                snapR[i] = _bufR[src];
            }
        }

        var levelsL = ComputeBandLevels(snapL);
        var levelsR = ComputeBandLevels(snapR);

        for (int i = 0; i < 10; i++)
        {
            Smooth(ref _smoothL[i], levelsL[i]);
            Smooth(ref _smoothR[i], levelsR[i]);
        }

        LevelsUpdated?.Invoke(_smoothL, _smoothR);
    }

    // --- DSP ---

    private float[] ComputeBandLevels(float[] snap)
    {
        var fftBuf = new Complex[FftSize];
        for (int i = 0; i < FftSize; i++)
        {
            float w = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1))); // Hann window
            fftBuf[i].X = snap[i] * w;
            fftBuf[i].Y = 0f;
        }

        FastFourierTransform.FFT(true, FftBits, fftBuf);

        var levels = new float[10];
        for (int b = 0; b < 10; b++)
        {
            int lo = _bandMin[b];
            int hi = _bandMax[b];
            float power = 0f;
            for (int k = lo; k <= hi; k++)
            {
                float re = fftBuf[k].X, im = fftBuf[k].Y;
                power += re * re + im * im;
            }
            power /= (hi - lo + 1);
            levels[b] = 10f * MathF.Log10(power + 1e-30f);
        }
        return levels;
    }

    private static void Smooth(ref float smoothed, float raw)
    {
        float alpha = raw > smoothed ? AlphaAttack : AlphaRelease;
        smoothed += alpha * (raw - smoothed);
    }

    private void PrecomputeBandBins(int sampleRate)
    {
        float freqPerBin = sampleRate / (float)FftSize;
        float halfOctave = MathF.Pow(2f, 1f / 6f); // 2^(1/6) for 1/3-octave boundaries

        _bandMin = new int[10];
        _bandMax = new int[10];

        for (int i = 0; i < 10; i++)
        {
            float fc  = CenterFreqsHz[i];
            _bandMin[i] = Math.Max(1,               (int)MathF.Floor(fc / halfOctave / freqPerBin));
            _bandMax[i] = Math.Min(FftSize / 2 - 1, (int)MathF.Ceiling(fc * halfOctave / freqPerBin));
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
