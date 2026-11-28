/**
 * ClarityXO -- APO logging implementation
 */

#include "apo_log.h"

static HANDLE s_hLogFile = INVALID_HANDLE_VALUE;

void ApoLogOpenFile()
{
    s_hLogFile = CreateFileW(
        L"C:\\ProgramData\\ClarityXO\\logs\\ClarityXO-apo.log",
        FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
}

void ApoLogCloseFile()
{
    if (s_hLogFile != INVALID_HANDLE_VALUE)
    {
        CloseHandle(s_hLogFile);
        s_hLogFile = INVALID_HANDLE_VALUE;
    }
}

void ApoLog(const wchar_t* msg)
{
    if (s_hLogFile == INVALID_HANDLE_VALUE) return;
    char buf[2048];
    int len = WideCharToMultiByte(CP_UTF8, 0, msg, -1, buf, (int)sizeof(buf) - 1, nullptr, nullptr);
    if (len > 0)
    {
        DWORD written;
        WriteFile(s_hLogFile, buf, (DWORD)len, &written, nullptr);
    }
}
