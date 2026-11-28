// ClarityXO -- Application settings model
//
// Persisted to %APPDATA%\ClarityXO\settings.json.
// Schema-versioned for forward-compatible upgrades.

using System.Text.Json.Serialization;

namespace ClarityXO.Tray.Models;

/// <summary>
/// Root settings object. Serialized to/from JSON.
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// Schema version for forward-compatible migrations.
    /// Increment when the settings structure changes.
    /// </summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>
    /// Current schema version constant. Bump this when adding/removing fields
    /// and add migration logic in SettingsManager.
    /// </summary>
    [JsonIgnore]
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Global correction on/off state. When false, APO passes through.
    /// </summary>
    public bool CorrectionEnabled { get; set; }

    /// <summary>
    /// Left/right balance in dB. Negative = shift toward left,
    /// positive = shift toward right. Range: [-12, +12]. Default: 0.
    /// </summary>
    public float BalanceDb { get; set; }

    /// <summary>
    /// Global correction strength. Scales the half-gain EQ boost linearly.
    /// 0.0 = silence, 1.0 = standard half-gain rule (default), 2.0 = double.
    /// </summary>
    public float Strength { get; set; } = 1.0f;

    /// <summary>
    /// The hearing profile for both ears.
    /// </summary>
    public AudiogramProfile Profile { get; set; } = new();

    /// <summary>
    /// Whether the app starts with Windows (user opt-in, default off).
    /// </summary>
    public bool StartWithWindows { get; set; }

    /// <summary>
    /// Whether the user has consented to anonymous analytics.
    /// Null = not yet asked. False = declined. True = accepted.
    /// </summary>
    public bool? AnalyticsConsent { get; set; }

    /// <summary>
    /// Random UUID generated once at install. Used as the anonymous
    /// device identifier for analytics. Not derived from hardware.
    /// </summary>
    public string? DeviceId { get; set; }

    /// <summary>
    /// Create default settings (flat audiogram, correction off, standard 1.0 strength).
    /// </summary>
    public static AppSettings CreateDefault()
    {
        var settings = new AppSettings
        {
            DeviceId = Guid.NewGuid().ToString("D"),
        };
        return settings;
    }
}
