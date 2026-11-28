$paths = @(
    'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Audio',
    'HKLM:\SYSTEM\CurrentControlSet\Control\AudioFaultTolerance',
    'HKLM:\SYSTEM\CurrentControlSet\Services\Audiosrv\FaultTolerance',
    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Audio\FaultTolerance'
)
foreach ($p in $paths) {
    if (Test-Path $p) { Write-Host "EXISTS: $p"; Get-ItemProperty $p | Format-List }
    else { Write-Host "NOT FOUND: $p" }
}

# Also search the MMDevices endpoint for any non-zero DWORD that looks like a failure counter
Write-Host "`n=== Searching for APO failure counter in FxProperties ==="
$ep = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{464e6319-485f-4562-8b52-140401520c67}'
Get-ChildItem $ep -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
    Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue |
        Select-Object -Property * |
        Get-Member -MemberType NoteProperty |
        Where-Object { $_.Name -notmatch 'PSPath|PSParent|PSChild|PSDrive|PSProvider' }
} | Format-List

# Check for any Windows Audio state files
Write-Host "`n=== Windows Audio state files ==="
@('C:\Windows\System32\AudioEngState*', 'C:\ProgramData\Microsoft\Windows\Audio*') |
    ForEach-Object { Get-ChildItem $_ -ErrorAction SilentlyContinue | Format-Table FullName, LastWriteTime }
