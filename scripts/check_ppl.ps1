# ClarityXO -- Phase 0: Check AudioDG.exe PPL (Protected Process Light) status
#
# This is the first thing to run before any APO development.
# If AudioDG is PPL-protected, test-signed DLLs will not load.
#
# Usage: powershell -ExecutionPolicy Bypass -File check_ppl.ps1

Write-Host "ClarityXO - Phase 0: AudioDG PPL Check" -ForegroundColor Cyan
Write-Host "=======================================" -ForegroundColor Cyan
Write-Host ""

# Check if AudioDG is running
$audiodg = Get-Process -Name audiodg -ErrorAction SilentlyContinue
if (-not $audiodg) {
    Write-Host "[WARN] AudioDG.exe is not running. Play some audio first." -ForegroundColor Yellow
    Write-Host "       Open a YouTube video or any audio, then re-run this script."
    exit 1
}

Write-Host "[OK] AudioDG.exe is running (PID: $($audiodg.Id))" -ForegroundColor Green

# Check Windows version
$os = Get-CimInstance Win32_OperatingSystem
Write-Host "[INFO] Windows version: $($os.Version) ($($os.Caption))" -ForegroundColor Gray

# Check if test signing is enabled
$testSigning = bcdedit /enum "{current}" 2>$null | Select-String "testsigning"
if ($testSigning -match "Yes") {
    Write-Host "[OK] Test signing is ENABLED" -ForegroundColor Green
} else {
    Write-Host "[INFO] Test signing is NOT enabled" -ForegroundColor Yellow
    Write-Host "       To enable: bcdedit /set testsigning on (requires admin + reboot)"
}

# Try to detect PPL status
# Method 1: Check process protection via WMI (limited)
Write-Host ""
Write-Host "Checking AudioDG protection level..." -ForegroundColor Cyan
Write-Host ""
Write-Host "[ACTION REQUIRED] Use Process Explorer (Sysinternals) to check:" -ForegroundColor Yellow
Write-Host "  1. Download: https://docs.microsoft.com/en-us/sysinternals/downloads/process-explorer"
Write-Host "  2. Run Process Explorer as Administrator"
Write-Host "  3. Find audiodg.exe in the process list"
Write-Host "  4. Double-click it -> Security tab"
Write-Host "  5. Look for 'Protection' field"
Write-Host ""
Write-Host "  If Protection shows 'PsProtectedSignerAudioDg-Light': PPL IS active"
Write-Host "  If Protection is empty or shows 'None': PPL is NOT active"
Write-Host ""

# Check for the DisableProtectedAudioDG registry key
$regPath = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Audio"
$disablePPL = Get-ItemProperty -Path $regPath -Name "DisableProtectedAudioDG" -ErrorAction SilentlyContinue
if ($disablePPL) {
    Write-Host "[INFO] DisableProtectedAudioDG registry key EXISTS (value: $($disablePPL.DisableProtectedAudioDG))" -ForegroundColor Green
    if ($disablePPL.DisableProtectedAudioDG -eq 1) {
        Write-Host "[OK] AudioDG PPL is disabled via registry" -ForegroundColor Green
    }
} else {
    Write-Host "[INFO] DisableProtectedAudioDG registry key not found" -ForegroundColor Gray
    Write-Host "       If PPL is blocking test-signed DLLs, try (as admin):"
    Write-Host "       reg add `"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Audio`" /v DisableProtectedAudioDG /t REG_DWORD /d 1 /f"
    Write-Host "       Then restart the audio service: net stop audiosrv && net start audiosrv"
}

Write-Host ""
Write-Host "Phase 0 complete. Review the output above." -ForegroundColor Cyan
Write-Host "If PPL is active and cannot be disabled, see spike spec Section 13, Phase 0." -ForegroundColor Gray
