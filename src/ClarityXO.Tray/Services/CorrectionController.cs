// ClarityXO -- Correction controller
//
// Coordinates the relationship between settings, shared memory, and
// tray icon state. This is the central "brain" of the tray app — it
// reads from SettingsManager and pushes state to SharedMemoryWriter
// and TrayIconManager.
//
// Any settings change flows through here to ensure consistency between
// the persisted state, the IPC state, and the visual state.

using ClarityXO.Tray.Interop;
using Timer = System.Threading.Timer;
using ClarityXO.Tray.Models;
using Serilog;

namespace ClarityXO.Tray.Services;

public sealed class CorrectionController : IDisposable
{
    private readonly SettingsManager _settings;
    private readonly SharedMemoryWriter _sharedMemory;
    private readonly HeartbeatService _heartbeat;
    private readonly TrayIconManager _trayIcon;
    private readonly ILogger _log;
    private Timer? _connectRetryTimer;

    public CorrectionController(
        SettingsManager settings,
        SharedMemoryWriter sharedMemory,
        HeartbeatService heartbeat,
        TrayIconManager trayIcon,
        ILogger logger)
    {
        _settings = settings;
        _sharedMemory = sharedMemory;
        _heartbeat = heartbeat;
        _trayIcon = trayIcon;
        _log = logger.ForContext<CorrectionController>();

        _settings.SettingsChanged += OnSettingsChanged;
    }

    /// <summary>
    /// Start the correction system: open shared memory (if APO is running),
    /// start heartbeat, push initial state. If the APO is not running yet,
    /// retries every second in the background until it becomes available.
    /// </summary>
    public void Start()
    {
        _heartbeat.Start();

        if (_sharedMemory.TryOpen())
        {
            OnConnected();
        }
        else
        {
            _log.Warning("APO shared memory not available — APO may not be registered or audio service is restarting. Retrying...");
            _trayIcon.SetState(TrayIconState.Error);
            _connectRetryTimer = new Timer(RetryConnect, null,
                TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    private void RetryConnect(object? _)
    {
        if (!_sharedMemory.TryOpen())
            return;

        _connectRetryTimer?.Dispose();
        _connectRetryTimer = null;
        OnConnected();
    }

    private void OnConnected()
    {
        _sharedMemory.SetValid(true);
        PushCurrentState();
        _log.Information("Correction controller started");
    }

    /// <summary>
    /// Toggle the global correction on/off state.
    /// </summary>
    public void ToggleCorrection()
    {
        _settings.Update(s => s.CorrectionEnabled = !s.CorrectionEnabled);
        _log.Information("Correction toggled to {State}",
            _settings.Current.CorrectionEnabled ? "ON" : "OFF");
    }

    /// <summary>
    /// Set balance (-12 to +12 dB).
    /// </summary>
    public void SetBalance(float balanceDb)
    {
        _settings.Update(s => s.BalanceDb = Math.Clamp(balanceDb,
            SharedConstants.MinBalanceDb, SharedConstants.MaxBalanceDb));
    }

    /// <summary>
    /// Set correction strength (0.0 = off, 1.0 = full).
    /// </summary>
    public void SetStrength(float strength)
    {
        _settings.Update(s => s.Strength = Math.Clamp(strength,
            SharedConstants.MinStrength, SharedConstants.MaxStrength));
    }

    /// <summary>
    /// Called whenever settings change. Pushes new state to shared memory
    /// and updates the tray icon.
    /// </summary>
    private void OnSettingsChanged(AppSettings settings)
    {
        PushCurrentState();
    }

    /// <summary>
    /// Push current settings to shared memory and update tray icon.
    /// </summary>
    private void PushCurrentState()
    {
        var s = _settings.Current;
        var p = s.Profile.ToSharedParams(s.CorrectionEnabled, s.BalanceDb, s.Strength);

        _sharedMemory.WriteParams(p);

        _trayIcon.SetState(s.CorrectionEnabled
            ? TrayIconState.Enabled
            : TrayIconState.Disabled);
    }

    public void Dispose()
    {
        _connectRetryTimer?.Dispose();
        _connectRetryTimer = null;
        _settings.SettingsChanged -= OnSettingsChanged;
    }
}

