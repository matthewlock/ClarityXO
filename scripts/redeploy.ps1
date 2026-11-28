#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Builds ClarityXO and redeploys it to the audio engine.

.DESCRIPTION
    1. Runs a clean cmake build (--clean-first guarantees the DLL is fresh).
    2. Calls register_apo.ps1, which copies the DLL to ProgramData, updates
       COM registration, and restarts the Windows Audio service.

    Run this after every source change. Keep DebugView open (Capture Global
    Win32 / Ctrl+G) before running so you catch the DLL_PROCESS_ATTACH line.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot  = Split-Path -Parent $ScriptDir

$cmake = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
$vsdev  = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\Common7\Tools\VsDevCmd.bat'

# --------------------------------------------------------------------------
#  Step 1 — Build
# --------------------------------------------------------------------------

Write-Host "`n[1/2] Building ClarityXO (clean)..." -ForegroundColor Yellow

$buildOutput = cmd /c "`"$vsdev`" >nul 2>&1 && `"$cmake`" --build `"$RepoRoot\build`" --config Release --clean-first 2>&1"

# Show only the lines that matter
$buildOutput | Where-Object { $_ -match 'error|warning|clarityxo|\.cpp|\.dll' } |
    ForEach-Object { Write-Host "  $_" }

if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed (exit $LASTEXITCODE). Fix errors above before deploying."
}

$dll = Join-Path $RepoRoot 'build\Release\clarityxo-apo.dll'
if (-not (Test-Path $dll)) {
    Write-Error "Build succeeded but DLL not found at: $dll"
}

$ts = (Get-Item $dll).LastWriteTime
Write-Host "  Built: $dll ($ts)" -ForegroundColor Green

# --------------------------------------------------------------------------
#  Step 2 — Register + restart audio
# --------------------------------------------------------------------------

Write-Host "`n[2/2] Deploying..." -ForegroundColor Yellow

& "$ScriptDir\register_apo.ps1"

Write-Host "`nDone. Watch DebugView for [ClarityXOAPO] DLL_PROCESS_ATTACH." -ForegroundColor Cyan
