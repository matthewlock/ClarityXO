using System.Runtime.InteropServices;
using ClarityXO.Tray.Interop;
using Xunit;

namespace ClarityXO.Tray.Tests;

/// <summary>
/// Tests that the shared memory structs survive a raw byte roundtrip.
/// This simulates exactly what happens in production: C# writes the struct
/// as raw bytes to shared memory, and C++ reads it back with memcpy.
/// A failure here means the APO will read garbage.
/// </summary>
public class InteropRoundtripTests
{
    [Fact]
    public void ClarityXOParams_SurvivesByteRoundtrip()
    {
        var original = new ClarityXOParams
        {
            CorrectionOn = 1,
            LeftEnabled = 1,
            RightEnabled = 0,
            Strength = 0.65f,
            BalanceDb = -4.5f,
        };
        original.SetLeftBands([10, 20, 30, 40, 50, 60]);
        original.SetRightBands([5, 15, 25, 35, 45, 55]);

        // Serialize to raw bytes (what C# does when writing to shared memory)
        int size = Marshal.SizeOf<ClarityXOParams>();
        var bytes = new byte[size];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Marshal.StructureToPtr(original, handle.AddrOfPinnedObject(), false);
        }
        finally
        {
            handle.Free();
        }

        // Deserialize from raw bytes (what C++ does with memcpy)
        handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        ClarityXOParams restored;
        try
        {
            restored = Marshal.PtrToStructure<ClarityXOParams>(handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }

        Assert.Equal(original.CorrectionOn, restored.CorrectionOn);
        Assert.Equal(original.LeftEnabled, restored.LeftEnabled);
        Assert.Equal(original.RightEnabled, restored.RightEnabled);
        Assert.Equal(original.Strength, restored.Strength);
        Assert.Equal(original.BalanceDb, restored.BalanceDb);
        Assert.Equal(original.GetLeftBands(), restored.GetLeftBands());
        Assert.Equal(original.GetRightBands(), restored.GetRightBands());
    }

    [Fact]
    public void ClarityXOSharedMemory_BufferOffsets_AlignWithDirectAccess()
    {
        // Verify that accessing Buffer0/Buffer1 via FieldOffset gives
        // the same result as computing the offset manually and casting.
        var shm = new ClarityXOSharedMemory
        {
            Generation = 0,
            Heartbeat = 42,
            Valid = 1,
        };
        shm.Buffer0 = new ClarityXOParams { Strength = 0.5f };
        shm.Buffer1 = new ClarityXOParams { Strength = 0.75f };

        // Marshal the whole struct to bytes
        int size = Marshal.SizeOf<ClarityXOSharedMemory>();
        var bytes = new byte[size];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Marshal.StructureToPtr(shm, handle.AddrOfPinnedObject(), false);

            // Read Buffer0.Strength directly from byte offset 12 + 4 = 16
            // (Buffer0 starts at 12, Strength is at offset 4 within ClarityXOParams)
            float b0Strength = BitConverter.ToSingle(bytes, 12 + 4);
            Assert.Equal(0.5f, b0Strength);

            // Read Buffer1.Strength from byte offset 72 + 4 = 76
            float b1Strength = BitConverter.ToSingle(bytes, 72 + 4);
            Assert.Equal(0.75f, b1Strength);
        }
        finally
        {
            handle.Free();
        }
    }

    [Fact]
    public void Padding_Bytes_AreZero()
    {
        // The padding byte at offset 3 in ClarityXOParams and bytes 9-11
        // in ClarityXOSharedMemory should be zero-initialized.
        // Non-zero padding could confuse the C++ side if it ever reads
        // the raw bytes for debugging.
        var p = new ClarityXOParams { CorrectionOn = 1, LeftEnabled = 1, RightEnabled = 1 };

        int size = Marshal.SizeOf<ClarityXOParams>();
        var bytes = new byte[size];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Marshal.StructureToPtr(p, handle.AddrOfPinnedObject(), false);
        }
        finally
        {
            handle.Free();
        }

        // Byte 3 is _pad1
        Assert.Equal(0, bytes[3]);
    }
}
