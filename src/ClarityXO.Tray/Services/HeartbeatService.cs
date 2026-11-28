// ClarityXO -- Heartbeat service
//
// Dedicated thread that increments the heartbeat counter in shared
// memory every 100ms. The APO uses this to detect tray app crashes —
// if the heartbeat stops for >500ms, the APO enters passthrough.
//
// Uses a dedicated thread (not Task/Timer) for reliable timing.
// Timer coalescing and thread pool starvation can cause missed ticks;
// a dedicated thread with Thread.Sleep is more predictable for a
// 100ms heartbeat.

using ClarityXO.Tray.Interop;
using Serilog;

namespace ClarityXO.Tray.Services;

public sealed class HeartbeatService : IDisposable
{
    private readonly SharedMemoryWriter _sharedMemory;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;

    public HeartbeatService(SharedMemoryWriter sharedMemory, ILogger logger)
    {
        _sharedMemory = sharedMemory;
        _log = logger.ForContext<HeartbeatService>();
    }

    /// <summary>
    /// Start the heartbeat thread. Safe to call multiple times.
    /// </summary>
    public void Start()
    {
        if (_thread != null)
            return;

        _thread = new Thread(HeartbeatLoop)
        {
            Name = "ClarityXO.Heartbeat",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
        };

        _thread.Start();
        _log.Information("Heartbeat started, interval={IntervalMs}ms, thread={ThreadId}",
            SharedConstants.HeartbeatIntervalMs, _thread.ManagedThreadId);
    }

    private void HeartbeatLoop()
    {
        var token = _cts.Token;
        var waitHandle = _cts.Token.WaitHandle;

        while (!token.IsCancellationRequested)
        {
            try
            {
                _sharedMemory.IncrementHeartbeat();

                // WaitOne returns true if signaled (cancelled), false on timeout.
                // Unlike Thread.Sleep, this wakes immediately on cancellation.
                if (waitHandle.WaitOne(SharedConstants.HeartbeatIntervalMs))
                    break; // cancelled
            }
            catch (ObjectDisposedException)
            {
                break; // CTS disposed
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Heartbeat thread exception");
                // Continue — missing one tick is recoverable.
                // The APO has a 500ms stale window (5 ticks).
            }
        }

        _log.Information("Heartbeat stopped");
    }

    public void Dispose()
    {
        _cts.Cancel();
        _thread?.Join(timeout: TimeSpan.FromSeconds(2));
        _cts.Dispose();
    }
}
