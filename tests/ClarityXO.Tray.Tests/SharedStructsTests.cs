using System.Runtime.InteropServices;
using ClarityXO.Tray.Interop;
using Xunit;

namespace ClarityXO.Tray.Tests;

/// <summary>
/// Verify the shared memory struct layout matches the C header exactly.
/// These are the most critical tests in the project — a size or offset
/// mismatch between C++ and C# causes silent data corruption in the
/// real-time audio path.
///
/// Expected values come from the layout in src/apo/shared_structs.h.
/// </summary>
public class SharedStructsTests
{
    private static int Offset<T>(string field) => Marshal.OffsetOf<T>(field).ToInt32();

    [Fact]
    public void ClarityXOParams_Size_Is92()
    {
        Assert.Equal(92, Marshal.SizeOf<ClarityXOParams>());
    }

    [Fact]
    public void ClarityXOSharedMemory_Size_Is196()
    {
        Assert.Equal(196, Marshal.SizeOf<ClarityXOSharedMemory>());
    }

    [Fact]
    public void ClarityXOParams_FieldOffsets_MatchCHeader()
    {
        Assert.Equal(0, Offset<ClarityXOParams>(nameof(ClarityXOParams.CorrectionOn)));
        Assert.Equal(1, Offset<ClarityXOParams>(nameof(ClarityXOParams.LeftEnabled)));
        Assert.Equal(2, Offset<ClarityXOParams>(nameof(ClarityXOParams.RightEnabled)));
        // offset 3: _pad1
        Assert.Equal(4, Offset<ClarityXOParams>(nameof(ClarityXOParams.BalanceDb)));
        Assert.Equal(8, Offset<ClarityXOParams>(nameof(ClarityXOParams.Strength)));
        Assert.Equal(12, Offset<ClarityXOParams>(nameof(ClarityXOParams.LeftBand0)));
        Assert.Equal(48, Offset<ClarityXOParams>(nameof(ClarityXOParams.LeftBand9)));
        Assert.Equal(52, Offset<ClarityXOParams>(nameof(ClarityXOParams.RightBand0)));
        Assert.Equal(88, Offset<ClarityXOParams>(nameof(ClarityXOParams.RightBand9)));
    }

    [Fact]
    public void ClarityXOSharedMemory_FieldOffsets_MatchCHeader()
    {
        Assert.Equal(0, Offset<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Generation)));
        Assert.Equal(4, Offset<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Heartbeat)));
        Assert.Equal(8, Offset<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Valid)));
        // offsets 9-11: _pad
        Assert.Equal(12, Offset<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Buffer0)));
        Assert.Equal(104, Offset<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Buffer1)));
    }

    [Fact]
    public void ClarityXOParams_SetAndGetBands_Roundtrip()
    {
        var p = new ClarityXOParams();
        var left = new float[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
        var right = new float[] { 5, 15, 25, 35, 45, 55, 65, 75, 85, 95 };

        p.SetLeftBands(left);
        p.SetRightBands(right);

        Assert.Equal(left, p.GetLeftBands());
        Assert.Equal(right, p.GetRightBands());
    }

    [Fact]
    public void ClarityXOParams_SetBands_ThrowsOnWrongLength()
    {
        var p = new ClarityXOParams();
        Assert.Throws<ArgumentException>(() => p.SetLeftBands(new float[6]));   // old 6-band layout
        Assert.Throws<ArgumentException>(() => p.SetRightBands(new float[11]));
    }

    [Fact]
    public void SharedConstants_BandFrequencies_MatchTenBandLayout()
    {
        Assert.Equal(SharedConstants.NumBands, SharedConstants.BandFrequencies.Length);
        Assert.Equal(
            new[] { 250, 500, 750, 1000, 1500, 2000, 3000, 4000, 6000, 8000 },
            SharedConstants.BandFrequencies);
    }
}
