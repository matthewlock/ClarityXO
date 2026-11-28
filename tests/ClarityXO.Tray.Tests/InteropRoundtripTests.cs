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
    private static byte[] ToBytes<T>(T value) where T : struct
    {
        var bytes = new byte[Marshal.SizeOf<T>()];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Marshal.StructureToPtr(value, handle.AddrOfPinnedObject(), false);
        }
        finally
        {
            handle.Free();
        }
        return bytes;
    }

    private static T FromBytes<T>(byte[] bytes) where T : struct
    {
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            return Marshal.PtrToStructure<T>(handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }
    }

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
        original.SetLeftBands([10, 20, 30, 40, 50, 60, 70, 80, 90, 100]);
        original.SetRightBands([5, 15, 25, 35, 45, 55, 65, 75, 85, 95]);

        var restored = FromBytes<ClarityXOParams>(ToBytes(original));

        Assert.Equal(original.CorrectionOn, restored.CorrectionOn);
        Assert.Equal(original.LeftEnabled, restored.LeftEnabled);
        Assert.Equal(original.RightEnabled, restored.RightEnabled);
        Assert.Equal(original.Strength, restored.Strength);
        Assert.Equal(original.BalanceDb, restored.BalanceDb);
        Assert.Equal(original.GetLeftBands(), restored.GetLeftBands());
        Assert.Equal(original.GetRightBands(), restored.GetRightBands());
    }

    [Fact]
    public void ClarityXOSharedMemory_FieldsLandAtCHeaderByteOffsets()
    {
        // The APO reads these fields at fixed byte offsets (shared_structs.h):
        // buffers[0] at 12, buffers[1] at 104; within ClarityXOParams,
        // balance_db at +4, strength at +8, left_bands[9] at +48.
        var shm = new ClarityXOSharedMemory { Generation = 1, Heartbeat = 42, Valid = 1 };
        var b0 = new ClarityXOParams { BalanceDb = -3f, Strength = 0.5f };
        b0.SetLeftBands([0, 0, 0, 0, 0, 0, 0, 0, 0, 55]);
        var b1 = new ClarityXOParams { BalanceDb = 6f, Strength = 0.75f };
        b1.SetRightBands([30, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        shm.Buffer0 = b0;
        shm.Buffer1 = b1;

        var bytes = ToBytes(shm);

        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 0));
        Assert.Equal(42u, BitConverter.ToUInt32(bytes, 4));
        Assert.Equal(1, bytes[8]);

        Assert.Equal(-3f, BitConverter.ToSingle(bytes, 12 + 4));
        Assert.Equal(0.5f, BitConverter.ToSingle(bytes, 12 + 8));
        Assert.Equal(55f, BitConverter.ToSingle(bytes, 12 + 48));

        Assert.Equal(6f, BitConverter.ToSingle(bytes, 104 + 4));
        Assert.Equal(0.75f, BitConverter.ToSingle(bytes, 104 + 8));
        Assert.Equal(30f, BitConverter.ToSingle(bytes, 104 + 52));
    }

    [Fact]
    public void Padding_Bytes_AreZero()
    {
        // The padding byte at offset 3 in ClarityXOParams and bytes 9-11
        // in ClarityXOSharedMemory should be zero-initialized.
        // Non-zero padding could confuse the C++ side if it ever reads
        // the raw bytes for debugging.
        var paramBytes = ToBytes(new ClarityXOParams { CorrectionOn = 1, LeftEnabled = 1, RightEnabled = 1 });
        Assert.Equal(0, paramBytes[3]);

        var shmBytes = ToBytes(new ClarityXOSharedMemory { Generation = 1, Heartbeat = 7, Valid = 1 });
        Assert.Equal(0, shmBytes[9]);
        Assert.Equal(0, shmBytes[10]);
        Assert.Equal(0, shmBytes[11]);
    }
}
