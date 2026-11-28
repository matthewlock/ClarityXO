/**
 * ClarityXO -- Shared memory reader implementation
 *
 * See shared_memory_reader.h for design notes.
 */

#include "shared_memory_reader.h"
#include "../apo_log.h"
#include <sddl.h>    // ConvertStringSecurityDescriptorToSecurityDescriptorW
#include <string.h>  // memcpy

SharedMemoryReader::SharedMemoryReader()
    : m_hMap(NULL)
    , m_pView(nullptr)
    , m_lastSeenHeartbeat(0)
{
    m_lastHeartbeatQpc.QuadPart = 0;
    QueryPerformanceFrequency(&m_qpcFrequency);
}

SharedMemoryReader::~SharedMemoryReader()
{
    Close();
}

bool SharedMemoryReader::TryOpen()
{
    if (m_pView != nullptr)
        return true; // already open

    // Build a security descriptor granting:
    //   IU  (Interactive Users, S-1-5-4)  — GENERIC_READ | GENERIC_WRITE
    //   LS  (LOCAL SERVICE,     S-1-5-19) — GENERIC_ALL  (this process)
    //   SY  (SYSTEM,            S-1-5-18) — GENERIC_ALL
    // This allows the tray app (interactive user) to open the mapping for
    // writing without needing SeCreateGlobalPrivilege.
    PSECURITY_DESCRIPTOR pSd = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(
            L"D:(A;;GRGW;;;IU)(A;;GA;;;LS)(A;;GA;;;SY)",
            SDDL_REVISION_1, &pSd, nullptr))
    {
        ApoLog(L"[ClarityXOAPO] Failed to create security descriptor\n");
        return false;
    }

    SECURITY_ATTRIBUTES sa = {};
    sa.nLength              = sizeof(sa);
    sa.lpSecurityDescriptor = pSd;
    sa.bInheritHandle       = FALSE;

    m_hMap = CreateFileMappingW(
        INVALID_HANDLE_VALUE,   // page-file backed
        &sa,
        PAGE_READWRITE,
        0, CLARITYXO_SHARED_MEM_SIZE,
        CLARITYXO_SHARED_MEM_NAME);

    LocalFree(pSd);

    if (m_hMap == NULL)
    {
        ApoLog(L"[ClarityXOAPO] CreateFileMapping failed\n");
        return false;
    }

    // APO only reads — map view read-only
    void* pView = MapViewOfFile(m_hMap, FILE_MAP_READ, 0, 0,
                                sizeof(ClarityXOSharedMemory));
    if (pView == nullptr)
    {
        CloseHandle(m_hMap);
        m_hMap = NULL;
        return false;
    }

    m_pView = static_cast<const ClarityXOSharedMemory*>(pView);

    // Initialize heartbeat tracking
    m_lastSeenHeartbeat = m_pView->heartbeat;
    QueryPerformanceCounter(&m_lastHeartbeatQpc);

    ApoLog(L"[ClarityXOAPO] Shared memory created successfully\n");
    return true;
}

bool SharedMemoryReader::ReadParams(ClarityXOParams* out_params)
{
    if (m_pView == nullptr)
        return false;

    // Check valid flag
    if (m_pView->valid == 0)
        return false;

    // Check heartbeat freshness
    uint32_t currentHeartbeat = m_pView->heartbeat;
    if (currentHeartbeat != m_lastSeenHeartbeat)
    {
        m_lastSeenHeartbeat = currentHeartbeat;
        QueryPerformanceCounter(&m_lastHeartbeatQpc);
    }
    else if (IsHeartbeatStale())
    {
        return false;
    }

    // Read from the active buffer (double-buffer protocol)
    uint32_t generation = m_pView->generation;
    if (generation > 1)
        return false; // corrupt — treat as invalid

    // memcpy to local — guarantees we use consistent data for
    // the entire buffer processing, even if the writer updates mid-read.
    memcpy(out_params, &m_pView->buffers[generation], sizeof(ClarityXOParams));

    return true;
}

bool SharedMemoryReader::IsHeartbeatStale() const
{
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);

    double elapsedMs = static_cast<double>(now.QuadPart - m_lastHeartbeatQpc.QuadPart)
                       * 1000.0 / static_cast<double>(m_qpcFrequency.QuadPart);

    return (elapsedMs > static_cast<double>(CLARITYXO_HEARTBEAT_STALE_MS));
}

void SharedMemoryReader::Close()
{
    if (m_pView != nullptr)
    {
        UnmapViewOfFile(m_pView);
        m_pView = nullptr;
    }

    if (m_hMap != NULL)
    {
        CloseHandle(m_hMap);
        m_hMap = NULL;
    }

    ApoLog(L"[ClarityXOAPO] Shared memory closed\n");
}
