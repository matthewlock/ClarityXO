/**
 * ClarityXO -- Shared memory reader (APO side)
 *
 * Creates the named Global\ shared memory mapping and reads
 * correction parameters using the double-buffer protocol.
 *
 * Thread safety: This class is used from the APO's APOProcess callback
 * which runs on the audio engine's real-time thread. All operations
 * must be non-blocking. No allocations, no locks, no syscalls in the
 * hot path (ReadParams). Only TryOpen makes a syscall.
 */

#pragma once

#include <windows.h>
#include "../shared_structs.h"

class SharedMemoryReader
{
public:
    SharedMemoryReader();
    ~SharedMemoryReader();

    /**
     * Create the shared memory mapping (APO is the owner/creator).
     * Returns true if the mapping is now open.
     * Safe to call repeatedly — no-ops if already open.
     * Makes several syscalls (CreateFileMapping + security descriptor).
     * Acceptable on first load; never called from the RT hot path.
     */
    bool TryOpen();

    /**
     * Read current parameters into a local copy.
     * Returns true if valid parameters were read.
     * Returns false if: mapping not open, valid=0, heartbeat stale.
     * On false, the caller should use passthrough.
     *
     * HOT PATH — no syscalls, no allocations.
     */
    bool ReadParams(ClarityXOParams* out_params);

    /**
     * True after TryOpen() succeeds and before Close().
     * Safe to call from the RT thread — no syscalls.
     */
    bool IsOpen() const { return m_pView != nullptr; }

    /**
     * Close the mapping handle and view.
     */
    void Close();

    /**
     * Returns true if the heartbeat is stale (>500ms since last change).
     * Uses QueryPerformanceCounter for wall-clock timing.
     */
    bool IsHeartbeatStale() const;

private:
    HANDLE      m_hMap;
    const ClarityXOSharedMemory* m_pView;

    // Heartbeat tracking
    uint32_t    m_lastSeenHeartbeat;
    LARGE_INTEGER m_lastHeartbeatQpc;
    LARGE_INTEGER m_qpcFrequency;
};
