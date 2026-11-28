using System.Runtime.InteropServices;
using ClarityXO.Tray.Interop;
using Xunit;

namespace ClarityXO.Tray.Tests;

/// <summary>
/// Verify the shared memory struct layout matches the C header exactly.
/// These are the most critical tests in the project — a size or offset
/// mismatch between C++ and C# causes silent data corruption in the
/// real-time audio path.
/// </summary>
public class SharedStructsTests
{
    [Fact]
    public void ClarityXOParams_Size_Is60()
    {
        Assert.Equal(60, Marshal.SizeOf<ClarityXOParams>());
    }

    [Fact]
    public void ClarityXOSharedMemory_Size_Is132()
    {
        Assert.Equal(132, Marshal.SizeOf<ClarityXOSharedMemory>());
    }

    [Fact]
    public void ClarityXOParams_FieldOffsets_MatchCHeader()
    {
        // These must match the layout comment in shared_structs.h
        Assert.Equal(0, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.CorrectionOn)).ToInt32());
        Assert.Equal(1, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.LeftEnabled)).ToInt32());
        Assert.Equal(2, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.RightEnabled)).ToInt32());
        Assert.Equal(4, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.Strength)).ToInt32());
        Assert.Equal(8, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.BalanceDb)).ToInt32());
        Assert.Equal(12, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.LeftBand0)).ToInt32());
        Assert.Equal(36, Marshal.OffsetOf<ClarityXOParams>(nameof(ClarityXOParams.RightBand0)).ToInt32());
    }

    [Fact]
    public void ClarityXOSharedMemory_FieldOffsets_MatchCHeader()
    {
        Assert.Equal(0, Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Generation)).ToInt32());
        Assert.Equal(4, Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Heartbeat)).ToInt32());
        Assert.Equal(8, Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Valid)).ToInt32());
        Assert.Equal(12, Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Buffer0)).ToInt32());
        Assert.Equal(72, Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Buffer1)).ToInt32());
    }

    [Fact]
    public void ClarityXOParams_SetAndGetBands_Roundtrip()
    {
        var p = new ClarityXOParams();
        float[] left = [10, 20, 30, 40, 50, 60];
        float[] right = [5, 15, 25, 35, 45, 55];

        p.SetLeftBands(left);
        p.SetRightBands(right);

        Assert.Equal(left, p.GetLeftBands());
        Assert.Equal(right, p.GetRightBands());
    }

    [Fact]
    public void ClarityXOParams_SetBands_ThrowsOnWrongLength()
    {
        var p = new ClarityXOParams();
        Assert.Throws<ArgumentException>(() => p.SetLeftBands(new float[5]));
        Assert.Throws<ArgumentException>(() => p.SetRightBands(new float[7]));
    }

    [Fact]
    public void SharedConstants_BandFrequencies_HasCorrectValues()
    {
        Assert.Equal(6, SharedConstants.BandFrequencies.Length);
        Assert.Equal(new[] { 250, 500, 1000, 2000, 4000, 8000 }, SharedConstants.BandFrequencies);
    }
}
