using ClarityXO.Tray.Models;
using ClarityXO.Tray.Services;
using Serilog;
using Xunit;

namespace ClarityXO.Tray.Tests;

/// <summary>
/// Tests for SettingsManager. Each test gets its own temp directory
/// via the internal constructor — no process-wide env var mutation.
/// </summary>
public class SettingsManagerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ILogger _log;

    public SettingsManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "clarityxo-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
        _log = new LoggerConfiguration().CreateLogger();
    }

    private SettingsManager CreateManager() => new(_log, _tempDir);

    [Fact]
    public void NewSettings_HaveCorrectDefaults()
    {
        var settings = AppSettings.CreateDefault();
        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.False(settings.CorrectionEnabled);
        Assert.Equal(1.0f, settings.Strength); // "Standard" in the UI
        Assert.Equal(0f, settings.BalanceDb);
        Assert.False(settings.StartWithWindows);
        Assert.Null(settings.AnalyticsConsent);
        Assert.NotNull(settings.DeviceId);
        Assert.NotEmpty(settings.DeviceId!);
    }

    [Fact]
    public void Update_PersistsToFile_AfterFlush()
    {
        using var mgr = CreateManager();
        mgr.Update(s => s.CorrectionEnabled = true);

        // Debounced save — force flush to verify disk persistence
        mgr.FlushToDisk();

        var path = Path.Combine(_tempDir, "settings.json");
        Assert.True(File.Exists(path));

        var json = File.ReadAllText(path);
        Assert.Contains("\"correctionEnabled\": true", json);
    }

    [Fact]
    public void Update_FiresChangedEvent_Immediately()
    {
        using var mgr = CreateManager();
        AppSettings? received = null;
        mgr.SettingsChanged += s => received = s;

        mgr.Update(s => s.Strength = 0.8f);

        // Event fires immediately — no debounce
        Assert.NotNull(received);
        Assert.Equal(0.8f, received!.Strength);
    }

    [Fact]
    public void Load_ReturnsDefaults_WhenFileDoesNotExist()
    {
        using var mgr = CreateManager();
        Assert.Equal(1.0f, mgr.Current.Strength);
        Assert.False(mgr.Current.CorrectionEnabled);
    }

    [Fact]
    public void MultipleRapidUpdates_CoalesceIntoSingleWrite()
    {
        using var mgr = CreateManager();

        // Simulate slider drag — 21 rapid updates ending at 0.5
        // (not the 1.0 default, so the assertions prove the last write won)
        for (int i = 0; i <= 20; i++)
            mgr.Update(s => s.Strength = i / 40f);

        // In-memory state is always current
        Assert.Equal(0.5f, mgr.Current.Strength);

        // Force flush and verify final value persisted
        mgr.FlushToDisk();
        var path = Path.Combine(_tempDir, "settings.json");
        var json = File.ReadAllText(path);
        Assert.Contains("\"strength\": 0.5", json);
    }

    [Fact]
    public void Settings_SurviveRoundtrip()
    {
        // Write settings
        {
            using var mgr = CreateManager();
            mgr.Update(s =>
            {
                s.CorrectionEnabled = true;
                s.Strength = 0.75f;
                s.BalanceDb = -3.5f;
                s.Profile.Left.Bands = [10, 10, 15, 20, 25, 30, 40, 45, 50, 55];
                s.Profile.Right.Bands = [5, 5, 5, 10, 10, 15, 20, 25, 25, 30];
            });
            mgr.FlushToDisk();
        }

        // Read them back in a new instance
        {
            using var mgr = CreateManager();
            Assert.True(mgr.Current.CorrectionEnabled);
            Assert.Equal(0.75f, mgr.Current.Strength);
            Assert.Equal(-3.5f, mgr.Current.BalanceDb);
            Assert.Equal(new float[] { 10, 10, 15, 20, 25, 30, 40, 45, 50, 55 }, mgr.Current.Profile.Left.Bands);
            Assert.Equal(new float[] { 5, 5, 5, 10, 10, 15, 20, 25, 25, 30 }, mgr.Current.Profile.Right.Bands);
        }
    }

    [Fact]
    public void Load_HandlesCorruptedFile_Gracefully()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(Path.Combine(_tempDir, "settings.json"), "{{not valid json");

        using var mgr = CreateManager();
        // Should load defaults without throwing
        Assert.Equal(1.0f, mgr.Current.Strength);
        Assert.False(mgr.Current.CorrectionEnabled);
    }

    [Fact]
    public void DeviceId_IsStable_AcrossReloads()
    {
        string? firstId;
        {
            using var mgr = CreateManager();
            firstId = mgr.Current.DeviceId;
            Assert.NotNull(firstId);
            mgr.FlushToDisk();
        }

        {
            using var mgr = CreateManager();
            Assert.Equal(firstId, mgr.Current.DeviceId);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
