// ClarityXO -- Audiogram profile model
//
// Represents one user's hearing profile: left and right ear audiogram
// values at 10 standard frequencies. There are no per-ear toggles: an ear
// whose bands are all zero simply gets no correction.
//
// This is the domain model. It maps to/from the shared memory struct
// (ClarityXOParams) and to/from the settings JSON file.

using ClarityXO.Tray.Interop;

namespace ClarityXO.Tray.Models;

/// <summary>
/// Audiogram values for a single ear at the 10 standard frequencies.
/// All values are in clinical dB HL — read directly off a clinical audiogram
/// (0 = normal hearing at top of chart, 110 = profound loss at bottom).
/// </summary>
public sealed class EarAudiogram
{
    /// <summary>
    /// dB HL values at [250, 500, 750, 1000, 1500, 2000, 3000, 4000, 6000, 8000] Hz.
    /// Each value is clamped to [0, 110] and snapped to 5 dB increments by the UI.
    /// </summary>
    public float[] Bands { get; set; } = new float[SharedConstants.NumBands];

    /// <summary>
    /// Returns a clamped copy of the bands array (each value in [0, MaxBandDbHl]).
    /// </summary>
    public float[] GetClampedBands()
    {
        var clamped = new float[SharedConstants.NumBands];
        for (int i = 0; i < SharedConstants.NumBands; i++)
        {
            float val = i < Bands.Length ? Bands[i] : 0f;
            clamped[i] = Math.Clamp(val, 0f, SharedConstants.MaxBandDbHl);
        }
        return clamped;
    }
}

/// <summary>
/// Complete audiogram profile for both ears.
/// </summary>
public sealed class AudiogramProfile
{
    public EarAudiogram Left { get; set; } = new();
    public EarAudiogram Right { get; set; } = new();

    /// <summary>
    /// Populate a ClarityXOParams struct from this profile and the given
    /// global settings (correction on/off, strength, balance).
    /// </summary>
    public ClarityXOParams ToSharedParams(bool correctionOn, float balanceDb, float strength)
    {
        var p = new ClarityXOParams
        {
            CorrectionOn  = correctionOn ? (byte)1 : (byte)0,
            LeftEnabled   = 1,  // always on — zero bands = no correction naturally
            RightEnabled  = 1,
            BalanceDb     = Math.Clamp(balanceDb, SharedConstants.MinBalanceDb, SharedConstants.MaxBalanceDb),
            Strength      = Math.Clamp(strength, SharedConstants.MinStrength, SharedConstants.MaxStrength),
        };

        p.SetLeftBands(Left.GetClampedBands());
        p.SetRightBands(Right.GetClampedBands());

        return p;
    }
}
