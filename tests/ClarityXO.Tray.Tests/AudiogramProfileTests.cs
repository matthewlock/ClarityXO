using ClarityXO.Tray.Interop;
using ClarityXO.Tray.Models;
using Xunit;

namespace ClarityXO.Tray.Tests;

public class AudiogramProfileTests
{
    [Fact]
    public void DefaultProfile_HasZeroBands()
    {
        var profile = new AudiogramProfile();
        Assert.All(profile.Left.Bands, b => Assert.Equal(0f, b));
        Assert.All(profile.Right.Bands, b => Assert.Equal(0f, b));
    }

    [Fact]
    public void DefaultProfile_IsNotConfigured()
    {
        var profile = new AudiogramProfile();
        Assert.False(profile.Left.IsConfigured);
        Assert.False(profile.Right.IsConfigured);
    }

    [Fact]
    public void Profile_IsConfigured_WhenAnyBandNonZero()
    {
        var profile = new AudiogramProfile();
        profile.Left.Bands[3] = 40f; // 2 kHz
        Assert.True(profile.Left.IsConfigured);
        Assert.False(profile.Right.IsConfigured);
    }

    [Fact]
    public void ClampedBands_ClampsToValidRange()
    {
        var ear = new EarAudiogram();
        ear.Bands[0] = -10f;  // below minimum
        ear.Bands[1] = 50f;   // valid
        ear.Bands[2] = 100f;  // above maximum

        var clamped = ear.GetClampedBands();
        Assert.Equal(0f, clamped[0]);
        Assert.Equal(50f, clamped[1]);
        Assert.Equal(80f, clamped[2]);
    }

    [Fact]
    public void ResetToFlat_ClearsAllBands()
    {
        var ear = new EarAudiogram { Enabled = true };
        ear.Bands[0] = 40f;
        ear.Bands[5] = 60f;

        ear.ResetToFlat();

        Assert.All(ear.Bands, b => Assert.Equal(0f, b));
        Assert.True(ear.Enabled); // ResetToFlat does not change enabled state
    }

    [Fact]
    public void ToSharedParams_MapsCorrectly()
    {
        var profile = new AudiogramProfile();
        profile.Left.Enabled = true;
        profile.Left.Bands = [10, 20, 30, 40, 50, 60];
        profile.Right.Enabled = false;
        profile.Right.Bands = [5, 15, 25, 35, 45, 55];

        var p = profile.ToSharedParams(correctionOn: true, strength: 0.75f, balanceDb: -3.0f);

        Assert.Equal(1, p.CorrectionOn);
        Assert.Equal(1, p.LeftEnabled);
        Assert.Equal(0, p.RightEnabled);
        Assert.Equal(0.75f, p.Strength);
        Assert.Equal(-3.0f, p.BalanceDb);

        var leftBands = p.GetLeftBands();
        Assert.Equal([10f, 20f, 30f, 40f, 50f, 60f], leftBands);

        var rightBands = p.GetRightBands();
        Assert.Equal([5f, 15f, 25f, 35f, 45f, 55f], rightBands);
    }

    [Fact]
    public void ToSharedParams_ClampsStrengthAndBalance()
    {
        var profile = new AudiogramProfile();
        var p = profile.ToSharedParams(correctionOn: false, strength: 5.0f, balanceDb: -20.0f);

        Assert.Equal(SharedConstants.MaxStrength, p.Strength);
        Assert.Equal(SharedConstants.MinBalanceDb, p.BalanceDb);
    }

    [Fact]
    public void ToSharedParams_ClampsBandValues()
    {
        var profile = new AudiogramProfile();
        profile.Left.Bands[0] = 100f; // exceeds max 80

        var p = profile.ToSharedParams(true, 0.5f, 0f);
        Assert.Equal(80f, p.GetLeftBands()[0]);
    }
}
