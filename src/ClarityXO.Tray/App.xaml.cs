// ClarityXO -- Application entry point and service composition root
//
// Creates all services, wires them together, and manages app lifecycle.
// No DI container — explicit construction keeps the dependency graph
// visible and the startup fast.
//
// Enforces single-instance via a named mutex. Only one tray app
// process may run at a time — multiple writers to the shared memory
// double buffer would corrupt the APO's parameter reads.

using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Windows;
using ClarityXO.Tray.Services;
using Serilog;
using Application = System.Windows.Application;

namespace ClarityXO.Tray;

// WPF Application subclasses manage cleanup in OnExit, not IDisposable.
// CA1001 is a false positive for this pattern.
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF Application lifecycle is managed by OnExit, not IDisposable.")]
public partial class App : Application
{
    // Named mutex for single-instance enforcement.
    // If another instance holds this, we exit immediately.
    private const string SingleInstanceMutexName = "Global\\ClarityXOMutex";

    private Mutex? _singleInstanceMutex;
    private ILogger _log = null!;
    private SettingsManager _settings = null!;
    private SharedMemoryWriter _sharedMemory = null!;
    private HeartbeatService _heartbeat = null!;
    private TrayIconManager _trayIcon = null!;
    private CorrectionController _controller = null!;
    private SpectrumAnalyzerService _analyzer = null!;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --- Single-instance guard ---
        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another instance is running. Exit silently.
            // TODO: Could signal the existing instance to show its window.
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        // --- Logging ---
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var logDir = Path.Combine(appData, "ClarityXO", "logs");
        Directory.CreateDirectory(logDir);

        // CA1305: Serilog's formatProvider parameter is not locale-sensitive in the
        // way the rule intends — the output template is a fixed format string.
#pragma warning disable CA1305
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(
                path: Path.Combine(logDir, "clarityxo.log"),
                rollingInterval: RollingInterval.Infinite,
                fileSizeLimitBytes: 5 * 1024 * 1024, // 5 MB
                retainedFileCountLimit: 2,            // current + 1 backup
                outputTemplate: "[{Timestamp:yyyy-MM-ddTHH:mm:ss.fffZ}] [{Level:u4}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
#pragma warning restore CA1305

        _log = Log.Logger;

        // Catch any unhandled exception on the WPF dispatcher thread and log it
        // before the process exits — without this, crashes are silent in the log.
        DispatcherUnhandledException += (_, ex) =>
        {
            _log.Fatal(ex.Exception, "Unhandled dispatcher exception — app will exit");
            Log.CloseAndFlush();
        };

        _log.Information("ClarityXO starting, version={Version}, PID={Pid}",
            typeof(App).Assembly.GetName().Version, Environment.ProcessId);

        // --- Services ---
        _settings = new SettingsManager(_log);
        _sharedMemory = new SharedMemoryWriter(_log);
        _heartbeat = new HeartbeatService(_sharedMemory, _log);
        _trayIcon = new TrayIconManager(_log);
        _controller = new CorrectionController(_settings, _sharedMemory, _heartbeat, _trayIcon, _log);

        // --- Tray icon ---
        _trayIcon.Initialize();
        _trayIcon.ToggleRequested += () => _controller.ToggleCorrection();
        _trayIcon.OpenRequested += ShowMainWindow;
        _trayIcon.QuitRequested += () => Shutdown();

        // --- Start correction system ---
        _controller.Start();

        // --- Spectrum analyzer (WASAPI loopback in tray — no APO changes) ---
        _analyzer = new SpectrumAnalyzerService(_log);
        _analyzer.Start();

        _log.Information("ClarityXO started successfully");
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null || !_mainWindow.IsLoaded)
        {
            _mainWindow = new MainWindow(_settings, _controller, _analyzer, _log);
            _mainWindow.Closed += (_, _) => _mainWindow = null;
        }

        _mainWindow.Show();
        _mainWindow.Activate();

        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Information("ClarityXO shutting down");

        // Disposal order matters:
        // 1. Controller (unsubscribes from settings events)
        // 2. Heartbeat (stops thread — must complete before shared memory is unmapped)
        // 3. Shared memory (sets valid=false, then unmaps)
        // 4. Tray icon (removes from system tray)
        // 5. Settings (flushes dirty settings to disk)
        // 6. Mutex (releases single-instance lock)
        _analyzer?.Dispose();
        _controller?.Dispose();
        _heartbeat?.Dispose();
        _sharedMemory?.Dispose();
        _trayIcon?.Dispose();
        _settings?.Dispose();

        if (_singleInstanceMutex != null)
        {
            _singleInstanceMutex.ReleaseMutex();
            _singleInstanceMutex.Dispose();
        }

        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
