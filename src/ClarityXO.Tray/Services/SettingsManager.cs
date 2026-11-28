// ClarityXO -- Settings persistence
//
// Reads/writes AppSettings to %APPDATA%\ClarityXO\settings.json.
// All writes are atomic: write to temp file, then rename to target.
// A crash can corrupt the temp file but never the last good settings.
//
// IMPORTANT: Disk saves are debounced (500ms) to avoid write storms
// during slider interaction. The in-memory state is always current.
// Callers who need the latest values read from Current, not from disk.

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClarityXO.Tray.Models;
using Serilog;
using Timer = System.Threading.Timer;

namespace ClarityXO.Tray.Services;

public sealed class SettingsManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private const int SaveDebounceMs = 500;

    private readonly string _settingsDir;
    private readonly string _settingsPath;
    private readonly ILogger _log;
    private readonly object _writeLock = new();
    private readonly Timer _saveTimer;

    private AppSettings _current;
    private volatile bool _dirty;
    private bool _disposed;

    public SettingsManager(ILogger logger)
    {
        _log = logger.ForContext<SettingsManager>();

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _settingsDir = Path.Combine(appData, "ClarityXO");
        _settingsPath = Path.Combine(_settingsDir, "settings.json");

        _saveTimer = new Timer(OnSaveTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
        _current = Load();
    }

    /// <summary>
    /// Construct with an explicit directory path (for testing).
    /// </summary>
    internal SettingsManager(ILogger logger, string settingsDir)
    {
        _log = logger.ForContext<SettingsManager>();
        _settingsDir = settingsDir;
        _settingsPath = Path.Combine(_settingsDir, "settings.json");
        _saveTimer = new Timer(OnSaveTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
        _current = Load();
    }

    /// <summary>
    /// The current in-memory settings. Always returns a valid object.
    /// </summary>
    public AppSettings Current => _current;

    /// <summary>
    /// Raised after settings are updated in memory (before disk save).
    /// Consumers should use this for real-time response (IPC push, UI update).
    /// The disk save is debounced separately.
    /// </summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>
    /// Update settings in memory, fire the change event immediately,
    /// and schedule a debounced disk save.
    /// </summary>
    public void Update(Action<AppSettings> mutate)
    {
        mutate(_current);
        SettingsChanged?.Invoke(_current);
        ScheduleSave();
    }

    /// <summary>
    /// Force an immediate save (e.g., on app exit). Blocks until complete.
    /// </summary>
    public void FlushToDisk()
    {
        if (_dirty)
            SaveNow();
    }

    /// <summary>
    /// Schedule a debounced disk save. Resets the timer on each call,
    /// so rapid changes coalesce into a single write.
    /// </summary>
    private void ScheduleSave()
    {
        _dirty = true;
        _saveTimer.Change(SaveDebounceMs, Timeout.Infinite);
    }

    private void OnSaveTimerElapsed(object? state)
    {
        SaveNow();
    }

    /// <summary>
    /// Load settings from disk. Returns defaults if file is missing or corrupt.
    /// </summary>
    private AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                _log.Information("No settings file found at {Path}, using defaults", _settingsPath);
                var defaults = AppSettings.CreateDefault();
                SaveNow(defaults); // persist defaults immediately
                return defaults;
            }

            var json = File.ReadAllText(_settingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

            if (settings == null)
            {
                _log.Warning("Settings file deserialized to null, using defaults");
                return AppSettings.CreateDefault();
            }

            // Schema migration
            if (settings.SchemaVersion < AppSettings.CurrentSchemaVersion)
            {
                _log.Information("Migrating settings from schema {Old} to {New}",
                    settings.SchemaVersion, AppSettings.CurrentSchemaVersion);
                settings = Migrate(settings);
                SaveNow(settings);
            }

            // Ensure device ID exists (could be missing from old schema)
            if (string.IsNullOrEmpty(settings.DeviceId))
            {
                settings.DeviceId = Guid.NewGuid().ToString("D");
                SaveNow(settings);
            }

            _log.Information("Settings loaded from {Path}, schema version {Version}",
                _settingsPath, settings.SchemaVersion);
            return settings;
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Failed to load settings from {Path}, resetting to defaults", _settingsPath);
            return AppSettings.CreateDefault();
        }
    }

    /// <summary>
    /// Atomic write: serialize to temp file, then rename over the target.
    /// </summary>
    private void SaveNow(AppSettings? settingsOverride = null)
    {
        lock (_writeLock)
        {
            try
            {
                var settings = settingsOverride ?? _current;
                Directory.CreateDirectory(_settingsDir);

                var tempPath = _settingsPath + ".tmp";
                var json = JsonSerializer.Serialize(settings, JsonOptions);
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _settingsPath, overwrite: true);

                _dirty = false;
                _log.Debug("Settings saved to {Path}", _settingsPath);
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Failed to save settings to {Path}", _settingsPath);
            }
        }
    }

    /// <summary>
    /// Migrate settings from an older schema version to current.
    /// Add migration steps here as the schema evolves.
    /// </summary>
    private static AppSettings Migrate(AppSettings old)
    {
        // Schema v0 -> v1: no changes needed, just bump the version.
        // Future migrations go here as cases in a version chain.
        old.SchemaVersion = AppSettings.CurrentSchemaVersion;
        return old;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _saveTimer.Dispose();
        FlushToDisk(); // final save
    }
}
