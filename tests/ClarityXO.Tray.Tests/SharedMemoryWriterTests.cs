using System.Runtime.InteropServices;
using ClarityXO.Tray.Interop;
using ClarityXO.Tray.Services;
using Xunit;

namespace ClarityXO.Tray.Tests;

/// <summary>
/// Tests for SharedMemoryWriter buffer offset calculations.
/// These verify that the offsets used for double-buffer writes match
/// the struct layout — a mismatch would cause silent data corruption
/// in the APO's real-time audio path.
/// </summary>
public class SharedMemoryWriterTests
{
    [Fact]
    public void Buffer0Offset_MatchesStructLayout()
    {
        var expected = Marshal.OffsetOf<ClarityXOSharedMemory>(
            nameof(ClarityXOSharedMemory.Buffer0)).ToInt32();
        Assert.Equal(expected, SharedMemoryWriter.Buffer0Offset);
        Assert.Equal(12, expected); // sanity: header is 12 bytes
    }

    [Fact]
    public void Buffer1Offset_MatchesStructLayout()
    {
        var expected = Marshal.OffsetOf<ClarityXOSharedMemory>(
            nameof(ClarityXOSharedMemory.Buffer1)).ToInt32();
        Assert.Equal(expected, SharedMemoryWriter.Buffer1Offset);
        Assert.Equal(104, expected); // sanity: 12 + sizeof(ClarityXOParams)=92
    }

    [Fact]
    public void Buffer1Offset_IsBuffer0Offset_PlusParamsSize()
    {
        // This is the fundamental invariant: buffer[1] starts immediately
        // after buffer[0], with no padding between them.
        var paramsSize = Marshal.SizeOf<ClarityXOParams>();
        Assert.Equal(
            SharedMemoryWriter.Buffer0Offset + paramsSize,
            SharedMemoryWriter.Buffer1Offset);
    }
}
