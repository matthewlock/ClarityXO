using ClarityXO.Tray.Interop;
using ClarityXO.Tray.Models;
using Xunit;

namespace ClarityXO.Tray.Tests;

public class AudiogramProfileTests
{
    [Fact]
    public void DefaultProfile_HasTenZeroBandsPerEar()
    {
        var profile = new AudiogramProfile();
        Assert.Equal(SharedConstants.NumBands, profile.Left.Bands.Length);
        Assert.Equal(SharedConstants.NumBands, profile.Right.Bands.Length);
        Assert.All(profile.Left.Bands, b => Assert.Equal(0f, b));
        Assert.All(profile.Right.Bands, b => Assert.Equal(0f, b));
    }

    [Fact]
    public void ClampedBands_ClampsToValidRange()
    {
        var ear = new EarAudiogram();
        ear.Bands[0] = -10f;  // below minimum
        ear.Bands[1] = 50f;   // valid
        ear.Bands[2] = 150f;  // above maximum

        var clamped = ear.GetClampedBands();
        Assert.Equal(0f, clamped[0]);
        Assert.Equal(50f, clamped[1]);
        Assert.Equal(SharedConstants.MaxBandDbHl, clamped[2]);
    }

    [Fact]
    public void ClampedBands_PadsShortArraysWithZeros()
    {
        // A settings file from the old 6-band layout deserializes with 6 values.
        var ear = new EarAudiogram { Bands = [10, 20, 30, 40, 50, 60] };

        var clamped = ear.GetClampedBands();

        Assert.Equal(SharedConstants.NumBands, clamped.Length);
        Assert.Equal(new float[] { 10, 20, 30, 40, 50, 60, 0, 0, 0, 0 }, clamped);
    }

    [Fact]
    public void ToSharedParams_MapsCorrectly()
    {
        var profile = new AudiogramProfile();
        profile.Left.Bands = [10, 10, 15, 20, 25, 30, 40, 45, 50, 55];
        profile.Right.Bands = [5, 5, 5, 10, 10, 15, 20, 25, 25, 30];

        var p = profile.ToSharedParams(correctionOn: true, balanceDb: -3.0f, strength: 0.75f);

        Assert.Equal(1, p.CorrectionOn);
        Assert.Equal(0.75f, p.Strength);
        Assert.Equal(-3.0f, p.BalanceDb);
        Assert.Equal(profile.Left.Bands, p.GetLeftBands());
        Assert.Equal(profile.Right.Bands, p.GetRightBands());
    }

    [Fact]
    public void ToSharedParams_BothEarsAlwaysEnabled()
    {
        // Per-ear toggles were removed: an all-zero ear simply gets no correction.
        var p = new AudiogramProfile().ToSharedParams(correctionOn: true, balanceDb: 0f, strength: 1f);

        Assert.Equal(1, p.LeftEnabled);
        Assert.Equal(1, p.RightEnabled);
    }

    [Fact]
    public void ToSharedParams_CorrectionOff_MapsToZero()
    {
        var p = new AudiogramProfile().ToSharedParams(correctionOn: false, balanceDb: 0f, strength: 1f);
        Assert.Equal(0, p.CorrectionOn);
    }

    [Fact]
    public void ToSharedParams_ClampsStrengthAndBalance()
    {
        var profile = new AudiogramProfile();

        var high = profile.ToSharedParams(correctionOn: false, balanceDb: 20.0f, strength: 5.0f);
        Assert.Equal(SharedConstants.MaxStrength, high.Strength);
        Assert.Equal(SharedConstants.MaxBalanceDb, high.BalanceDb);

        var low = profile.ToSharedParams(correctionOn: false, balanceDb: -20.0f, strength: -1.0f);
        Assert.Equal(SharedConstants.MinStrength, low.Strength);
        Assert.Equal(SharedConstants.MinBalanceDb, low.BalanceDb);
    }

    [Fact]
    public void ToSharedParams_ClampsBandValues()
    {
        var profile = new AudiogramProfile();
        profile.Left.Bands[0] = 150f;  // exceeds max 110 dB HL
        profile.Right.Bands[9] = -5f;  // below 0

        var p = profile.ToSharedParams(correctionOn: true, balanceDb: 0f, strength: 1f);

        Assert.Equal(SharedConstants.MaxBandDbHl, p.GetLeftBands()[0]);
        Assert.Equal(0f, p.GetRightBands()[9]);
    }
}
