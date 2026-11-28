// ClarityXO -- Shared memory writer
//
// Opens the named memory-mapped file created by the APO (LOCAL SERVICE
// inside AudioDG) and writes correction parameters using the
// double-buffer write protocol.
//
// The APO owns the mapping lifetime — it creates Global\ClarityXOSharedMem
// with a DACL granting write access to interactive users. The tray app
// opens it here. If the APO is not running yet, TryOpen() returns false;
// the caller should retry until it succeeds.
//
// Lifecycle:
//   1. TryOpen() — opens the mapping (returns false if APO not running)
//   2. WriteParams() — writes to inactive buffer, swaps generation
//   3. SetValid(true/false) — controls the valid flag
//   4. Dispose() — sets valid=false, unmaps, closes handle

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClarityXO.Tray.Interop;
using Serilog;

namespace ClarityXO.Tray.Services;

public sealed class SharedMemoryWriter : IDisposable
{
    // Offsets derived from the struct layout, not hardcoded.
    internal static readonly int Buffer0Offset =
        Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Buffer0)).ToInt32();
    internal static readonly int Buffer1Offset =
        Marshal.OffsetOf<ClarityXOSharedMemory>(nameof(ClarityXOSharedMemory.Buffer1)).ToInt32();

    private readonly ILogger _log;
    private nint _mapHandle;
    private nint _viewPtr;
    private bool _disposed;

    public SharedMemoryWriter(ILogger logger)
    {
        _log = logger.ForContext<SharedMemoryWriter>();
    }

    /// <summary>
    /// True after TryOpen() succeeds and before Dispose().
    /// </summary>
    public bool IsCreated => _viewPtr != 0;

    /// <summary>
    /// Open the shared memory mapping created by the APO.
    /// Returns true on success, false if the APO is not running yet.
    /// Safe to call repeatedly — no-ops if already open.
    /// </summary>
    public bool TryOpen()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_viewPtr != 0)
            return true; // already open

        // FILE_MAP_WRITE implicitly includes FILE_MAP_READ on the view
        var handle = NativeMethods.OpenFileMapping(
            NativeMethods.FILE_MAP_WRITE,
            false,
            SharedConstants.SharedMemName);

        if (handle == 0)
        {
            var err = Marshal.GetLastWin32Error();
            _log.Verbose("OpenFileMapping failed (APO not running?). Win32 error: {Err}", err);
            return false;
        }

        var view = NativeMethods.MapViewOfFile(
            handle,
            NativeMethods.FILE_MAP_WRITE,
            0, 0,
            (nuint)SharedConstants.SharedMemSize);

        if (view == 0)
        {
            var err = Marshal.GetLastWin32Error();
            NativeMethods.CloseHandle(handle);
            _log.Warning("MapViewOfFile failed. Win32 error: {Err}", err);
            return false;
        }

        _mapHandle = handle;
        _viewPtr   = view;
        _log.Information("Shared memory opened successfully, view at 0x{Ptr:X}", _viewPtr);
        return true;
    }

    /// <summary>
    /// Write correction parameters using the double-buffer protocol:
    ///   1. Read current generation G
    ///   2. Write to buffers[1 - G]
    ///   3. Memory fence
    ///   4. Atomically swap generation to (1 - G)
    /// </summary>
    public void WriteParams(ClarityXOParams parameters)
    {
        if (_viewPtr == 0)
            return;

        unsafe
        {
            var shm = (ClarityXOSharedMemory*)_viewPtr;

            // Read current generation
            uint g = Volatile.Read(ref shm->Generation);
            uint inactive = 1 - (g & 1); // ensure 0 or 1

            // Write to inactive buffer — offsets from struct layout, not magic numbers
            var bufferPtr = (inactive == 0)
                ? (ClarityXOParams*)((byte*)_viewPtr + Buffer0Offset)
                : (ClarityXOParams*)((byte*)_viewPtr + Buffer1Offset);

            *bufferPtr = parameters;

            // Memory fence — ensure writes are visible before swapping
            Thread.MemoryBarrier();

            // Atomically swap generation index
            Volatile.Write(ref shm->Generation, inactive);
        }
    }

    /// <summary>
    /// Increment the heartbeat counter. Called by HeartbeatService every 100ms.
    /// </summary>
    public void IncrementHeartbeat()
    {
        if (_viewPtr == 0)
            return;

        unsafe
        {
            var shm = (ClarityXOSharedMemory*)_viewPtr;
            Interlocked.Increment(ref Unsafe.AsRef(in shm->Heartbeat));
        }
    }

    /// <summary>
    /// Set the valid flag (1 = tray app running, 0 = shutdown).
    /// </summary>
    public void SetValid(bool valid)
    {
        if (_viewPtr == 0)
            return;

        unsafe
        {
            var shm = (ClarityXOSharedMemory*)_viewPtr;
            Volatile.Write(ref Unsafe.AsRef(in shm->Valid), valid ? (byte)1 : (byte)0);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Signal shutdown before closing — APO sees valid=0 immediately
        SetValid(false);

        if (_viewPtr != 0)
        {
            NativeMethods.UnmapViewOfFile(_viewPtr);
            _viewPtr = 0;
        }

        if (_mapHandle != 0)
        {
            NativeMethods.CloseHandle(_mapHandle);
            _mapHandle = 0;
        }

        _log.Information("Shared memory disposed");
    }
}
