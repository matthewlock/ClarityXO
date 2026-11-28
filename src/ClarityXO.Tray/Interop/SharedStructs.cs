// ClarityXO -- Shared memory structure definitions (C# mirror)
//
// MUST match the canonical C definition in src/apo/shared_structs.h
// byte-for-byte. Any change there must be reflected here.

using System.Runtime.InteropServices;

namespace ClarityXO.Tray.Interop;

/// <summary>
/// Shared constants matching the C header defines.
/// </summary>
public static class SharedConstants
{
    public const int NumBands = 10;
    public const float MaxGainDb = 15.0f;
    public const float MinBalanceDb = -12.0f;
    public const float MaxBalanceDb = 12.0f;
    public const float MinStrength = 0.0f;
    public const float MaxStrength = 2.0f;
    public const float MaxBandDbHl = 110.0f;
    public const float BandStepDb  = 5.0f;
    public const int HeartbeatIntervalMs = 100;
    public const int HeartbeatStaleMs = 500;
    // The APO (LOCAL SERVICE inside AudioDG) creates "Global\ClarityXOSharedMem"
    // with a DACL granting write access to interactive users. The tray app opens
    // it with OpenFileMapping — no SeCreateGlobalPrivilege required to open.
    public const string SharedMemName = @"Global\ClarityXOSharedMem";
    public const int SharedMemSize = 4096;

    /// <summary>
    /// Audiogram band center frequencies in Hz.
    /// </summary>
    public static readonly int[] BandFrequencies = [250, 500, 750, 1_000, 1_500, 2_000, 3_000, 4_000, 6_000, 8_000];

    /// <summary>
    /// APO CLSID — must match CLARITYXO_APO_CLSID_STRING in shared_structs.h.
    /// Generate a permanent GUID before MVP.
    /// </summary>
    public const string ApoClsid = "{7B3E8F1A-4C2D-4E9F-B5A6-8D7C1E2F3A4B}";

    /// <summary>
    /// PKEY_FX property GUID used in registry paths.
    /// </summary>
    public const string PkeyFxPropertyGuid = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}";

    /// <summary>
    /// PKEY_FX_ModeEffectClsid property index. MUST be 6, not 5.
    /// </summary>
    public const int PkeyFxModeEffectIndex = 6;

    /// <summary>
    /// The registry value name for the MFX CLSID on an endpoint.
    /// </summary>
    public static string MfxRegistryValueName => $"{PkeyFxPropertyGuid},{PkeyFxModeEffectIndex}";
}

/// <summary>
/// Correction parameters. Two copies exist in shared memory (double buffer).
/// sizeof = 92 bytes, pack = 1, matching the C struct exactly.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 92, Pack = 1)]
public struct ClarityXOParams
{
    [FieldOffset(0)]  public byte CorrectionOn;     // 0 or 1
    [FieldOffset(1)]  public byte LeftEnabled;       // 0 or 1
    [FieldOffset(2)]  public byte RightEnabled;      // 0 or 1
    // offset 3: padding (implicit)

    [FieldOffset(4)]  public float BalanceDb;        // -12.0 to +12.0
    [FieldOffset(8)]  public float Strength;         // 0.0 to 1.0

    // Left ear bands (offsets 12..51): 250, 500, 750, 1k, 1.5k, 2k, 3k, 4k, 6k, 8k Hz
    [FieldOffset(12)] public float LeftBand0;
    [FieldOffset(16)] public float LeftBand1;
    [FieldOffset(20)] public float LeftBand2;
    [FieldOffset(24)] public float LeftBand3;
    [FieldOffset(28)] public float LeftBand4;
    [FieldOffset(32)] public float LeftBand5;
    [FieldOffset(36)] public float LeftBand6;
    [FieldOffset(40)] public float LeftBand7;
    [FieldOffset(44)] public float LeftBand8;
    [FieldOffset(48)] public float LeftBand9;

    // Right ear bands (offsets 52..91): 250, 500, 750, 1k, 1.5k, 2k, 3k, 4k, 6k, 8k Hz
    [FieldOffset(52)] public float RightBand0;
    [FieldOffset(56)] public float RightBand1;
    [FieldOffset(60)] public float RightBand2;
    [FieldOffset(64)] public float RightBand3;
    [FieldOffset(68)] public float RightBand4;
    [FieldOffset(72)] public float RightBand5;
    [FieldOffset(76)] public float RightBand6;
    [FieldOffset(80)] public float RightBand7;
    [FieldOffset(84)] public float RightBand8;
    [FieldOffset(88)] public float RightBand9;

    public void SetLeftBands(ReadOnlySpan<float> bands)
    {
        if (bands.Length != SharedConstants.NumBands)
            throw new ArgumentException($"Expected {SharedConstants.NumBands} bands", nameof(bands));
        LeftBand0 = bands[0]; LeftBand1 = bands[1]; LeftBand2 = bands[2];
        LeftBand3 = bands[3]; LeftBand4 = bands[4]; LeftBand5 = bands[5];
        LeftBand6 = bands[6]; LeftBand7 = bands[7]; LeftBand8 = bands[8];
        LeftBand9 = bands[9];
    }

    public void SetRightBands(ReadOnlySpan<float> bands)
    {
        if (bands.Length != SharedConstants.NumBands)
            throw new ArgumentException($"Expected {SharedConstants.NumBands} bands", nameof(bands));
        RightBand0 = bands[0]; RightBand1 = bands[1]; RightBand2 = bands[2];
        RightBand3 = bands[3]; RightBand4 = bands[4]; RightBand5 = bands[5];
        RightBand6 = bands[6]; RightBand7 = bands[7]; RightBand8 = bands[8];
        RightBand9 = bands[9];
    }

    public readonly float[] GetLeftBands() =>
        [LeftBand0, LeftBand1, LeftBand2, LeftBand3, LeftBand4,
         LeftBand5, LeftBand6, LeftBand7, LeftBand8, LeftBand9];

    public readonly float[] GetRightBands() =>
        [RightBand0, RightBand1, RightBand2, RightBand3, RightBand4,
         RightBand5, RightBand6, RightBand7, RightBand8, RightBand9];
}

/// <summary>
/// Top-level shared memory layout.
/// APO creates it (Global\ namespace, LOCAL SERVICE inside AudioDG).
/// Tray app opens it with OpenFileMapping and writes parameters.
/// sizeof = 196 bytes (12 header + 2 * 92 params).
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 196, Pack = 1)]
public struct ClarityXOSharedMemory
{
    [FieldOffset(0)]   public uint Generation;    // 0 or 1 — active buffer index
    [FieldOffset(4)]   public uint Heartbeat;     // incremented every 100ms
    [FieldOffset(8)]   public byte Valid;          // 1 = running, 0 = shutdown
    // offsets 9-11: padding (implicit)

    [FieldOffset(12)]  public ClarityXOParams Buffer0;
    [FieldOffset(104)] public ClarityXOParams Buffer1;
}
