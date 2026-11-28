/**
 * ClarityXO -- APO logging
 *
 * Thin file-backed logger. Safe to call from VEH (only WriteFile, no heap).
 * Log path: C:\ProgramData\ClarityXO\logs\ClarityXO-apo.log
 *
 * ApoLogOpenFile() — call once from DLL_PROCESS_ATTACH.
 * ApoLogCloseFile() — call once from DLL_PROCESS_DETACH.
 * ApoLog()          — write a wide string as UTF-8.
 */

#pragma once

#include <windows.h>

void ApoLogOpenFile();
void ApoLogCloseFile();
void ApoLog(const wchar_t* msg);
