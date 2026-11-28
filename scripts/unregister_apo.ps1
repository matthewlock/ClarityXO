#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Unregisters the ClarityXO APO from all endpoints where it was installed.

.DESCRIPTION
    Performs the reverse of register_apo.ps1:

    1. Reads install-state.json from %APPDATA%\ClarityXO\ to know which
       endpoints were modified and what MFX CLSID (if any) was displaced.

    2. For each registered endpoint:
       - If a previous MFX CLSID was backed up, restores it.
       - If the slot was empty before install, removes the FxProperties entry.

    3. Removes COM server registration from HKLM\SOFTWARE\Classes\CLSID and
       the AudioProcessingObjects key.

    4. Restarts the Windows Audio service.

.PARAMETER DeviceId
    If specified, only unregisters from the endpoint with this GUID.
    If omitted, processes all endpoints recorded in install-state.json.

.PARAMETER KeepComRegistration
    Skip removal of HKLM\SOFTWARE\Classes\CLSID\{CLSID}.
    Useful when reinstalling (register replaces it anyway).

.EXAMPLE
    .\unregister_apo.ps1
    .\unregister_apo.ps1 -DeviceId "abc123ef-..."
    .\unregister_apo.ps1 -KeepComRegistration
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$DeviceId,
    [switch]$KeepComRegistration
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ------------------------------------------------------------------------------
#  Privilege helper
# ------------------------------------------------------------------------------

$PrivDef = @'
using System;
using System.Runtime.InteropServices;
public static class PrivHelper {
    [DllImport("advapi32.dll", ExactSpelling=true, SetLastError=true)]
    static extern bool OpenProcessToken(IntPtr process, int access, ref IntPtr token);
    [DllImport("advapi32.dll", SetLastError=true)]
    static extern bool LookupPrivilegeValue(string host, string name, ref long luid);
    [DllImport("advapi32.dll", ExactSpelling=true, SetLastError=true)]
    static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll,
        ref LUID_AND_ATTR newState, int bufLen, IntPtr prev, IntPtr relen);
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    struct LUID_AND_ATTR { public int Count; public long Luid; public int Attr; }
    const int TOKEN_QUERY = 0x0008;
    const int TOKEN_ADJUST_PRIVILEGES = 0x0020;
    const int SE_PRIVILEGE_ENABLED = 0x0002;
    public static void Enable(string privilege) {
        var token = IntPtr.Zero;
        OpenProcessToken(System.Diagnostics.Process.GetCurrentProcess().Handle,
            TOKEN_QUERY | TOKEN_ADJUST_PRIVILEGES, ref token);
        var s = new LUID_AND_ATTR { Count = 1, Attr = SE_PRIVILEGE_ENABLED };
        LookupPrivilegeValue(null, privilege, ref s.Luid);
        AdjustTokenPrivileges(token, false, ref s, 0, IntPtr.Zero, IntPtr.Zero);
    }
}
'@
Add-Type -TypeDefinition $PrivDef -ErrorAction SilentlyContinue

[PrivHelper]::Enable('SeTakeOwnershipPrivilege')
[PrivHelper]::Enable('SeRestorePrivilege')
[PrivHelper]::Enable('SeBackupPrivilege')

function Open-FxPropertiesForWrite {
    param([string]$RegPath)

    $hive    = [Microsoft.Win32.Registry]::LocalMachine
    $subPath = $RegPath -replace '^HKLM\\', ''

    $key = $hive.OpenSubKey($subPath,
        [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
        [System.Security.AccessControl.RegistryRights]::TakeOwnership)

    $acl    = $key.GetAccessControl([System.Security.AccessControl.AccessControlSections]::None)
    $admins = [System.Security.Principal.NTAccount]'Administrators'
    $acl.SetOwner($admins)
    $key.SetAccessControl($acl)
    $key.Close()

    $key  = $hive.OpenSubKey($subPath,
        [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
        [System.Security.AccessControl.RegistryRights]::ChangePermissions)

    $acl  = $key.GetAccessControl()
    $rule = New-Object System.Security.AccessControl.RegistryAccessRule(
        $admins,
        [System.Security.AccessControl.RegistryRights]::FullControl,
        [System.Security.AccessControl.InheritanceFlags]::None,
        [System.Security.AccessControl.PropagationFlags]::None,
        [System.Security.AccessControl.AccessControlType]::Allow)
    $acl.AddAccessRule($rule)
    $key.SetAccessControl($acl)
    $key.Close()
}

# ------------------------------------------------------------------------------
#  Constants
# ------------------------------------------------------------------------------

$PKEY_SFX_INDEX = 5
$PKEY_FX_GUID   = '{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}'
$PKEY_MFX       = "$PKEY_FX_GUID,$PKEY_SFX_INDEX"
$PKEY_MFX_MODES = '{D3993A3F-99C2-4402-B5EC-A92A0367664B},5'
# CLSID is read from install-state.json below — never hardcode it here.

$StateDir  = Join-Path $env:APPDATA 'ClarityXO'
$StateFile = Join-Path $StateDir 'install-state.json'

# ------------------------------------------------------------------------------
#  Load install state
# ------------------------------------------------------------------------------

if (-not (Test-Path $StateFile)) {
    Write-Warning "No install-state.json found at: $StateFile"
    Write-Warning "Nothing to unregister (or it was already removed)."
    exit 0
}

$state = Get-Content $StateFile -Raw | ConvertFrom-Json

if (-not $state.clsid) {
    Write-Error "install-state.json is missing 'clsid' field -- file may be corrupt."
}

$CLSID = $state.clsid
Write-Host "  CLSID: $CLSID"

Write-Host "Install state loaded from: $StateFile" -ForegroundColor Cyan
Write-Host "  Registered at: $($state.registeredAt)"
Write-Host "  DLL was:       $($state.dllPath)"

# ------------------------------------------------------------------------------
#  Step 1 -- Restore / remove endpoint FxProperties entries
# ------------------------------------------------------------------------------

Write-Host "`n[1/3] Removing APO from audio endpoints..." -ForegroundColor Yellow

$renderBaseRaw = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
$renderBase    = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'

$restored = 0
$removed  = 0
$skipped  = 0
$failed   = 0

$endpointEntries = $state.endpoints.PSObject.Properties
if ($DeviceId) {
    $normalised = if ($DeviceId.StartsWith('{')) { $DeviceId } else { "{$DeviceId}" }
    $endpointEntries = $endpointEntries | Where-Object { $_.Name -eq $normalised }
    if (-not $endpointEntries) {
        Write-Error "DeviceId '$DeviceId' not found in install-state.json."
    }
}

foreach ($entry in $endpointEntries) {
    $epGuid  = $entry.Name
    $epState = $entry.Value

    $fxPath = "$renderBase\$epGuid\FxProperties"
    $fxRaw  = "$renderBaseRaw\$epGuid\FxProperties"

    Write-Host "  Endpoint: $epGuid" -ForegroundColor Gray
    Write-Host "    Status at install: $($epState.status)" -ForegroundColor Gray

    if ($epState.status -eq 'already_registered') {
        Write-Host "    Was already registered before install -- no change needed." -ForegroundColor Green
        $skipped++
        continue
    }

    if ($epState.status -like 'failed*') {
        Write-Host "    Install failed on this endpoint -- skipping." -ForegroundColor Gray
        $skipped++
        continue
    }

    if (-not (Test-Path $fxPath)) {
        Write-Host "    FxProperties key does not exist -- nothing to remove." -ForegroundColor Gray
        $skipped++
        continue
    }

    try {
        Open-FxPropertiesForWrite -RegPath $fxRaw

        $fxProps    = Get-ItemProperty -Path $fxPath -ErrorAction SilentlyContinue
        $currentMfx = $null
        if ($fxProps -and $fxProps.PSObject.Properties.Name -contains $PKEY_MFX) {
            $raw = $fxProps.$PKEY_MFX
            $currentMfx = if ($raw -is [array]) { $raw[0] } else { $raw }
        }

        if ($currentMfx -ne $CLSID) {
            Write-Warning "    Current MFX CLSID is '$currentMfx' -- not ours. Skipping to avoid removing another APO."
            $skipped++
            continue
        }

        $previous = $epState.previousMfxClsid

        if ($previous -and $previous -ne $CLSID) {
            Set-ItemProperty -Path $fxPath -Name $PKEY_MFX -Value $previous -Type String
            Write-Host "    Restored previous MFX APO: $previous" -ForegroundColor Green
            $restored++
        } else {
            Remove-ItemProperty -Path $fxPath -Name $PKEY_MFX -ErrorAction SilentlyContinue
            Write-Host "    Removed MFX entry (slot was empty before install)." -ForegroundColor Green
            $removed++
        }

        # Remove the processing modes value we added
        Remove-ItemProperty -Path $fxPath -Name $PKEY_MFX_MODES -ErrorAction SilentlyContinue
    } catch {
        Write-Warning "    FAILED on ${epGuid}: $_"
        $failed++
    }
}

Write-Host "`n  Restored: $restored  |  Removed: $removed  |  Skipped: $skipped  |  Failed: $failed"

if ($failed -gt 0) {
    Write-Warning "Some endpoints failed -- check output above."
}

# ------------------------------------------------------------------------------
#  Step 2 -- Remove COM server registration
# ------------------------------------------------------------------------------

if (-not $KeepComRegistration) {
    Write-Host "`n[2/3] Removing COM server registration..." -ForegroundColor Yellow

    $clsidKey = "HKLM:\SOFTWARE\Classes\CLSID\$CLSID"
    $apoKey   = "HKLM:\SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\$CLSID"

    if (Test-Path $clsidKey) {
        Remove-Item -Path $clsidKey -Recurse -Force
        Write-Host "  Removed: $clsidKey" -ForegroundColor Green
    } else {
        Write-Host "  COM CLSID key not found -- already removed." -ForegroundColor Gray
    }

    if (Test-Path $apoKey) {
        Remove-Item -Path $apoKey -Recurse -Force
        Write-Host "  Removed: $apoKey" -ForegroundColor Green
    } else {
        Write-Host "  AudioProcessingObjects key not found -- already removed." -ForegroundColor Gray
    }
} else {
    Write-Host "`n[2/3] Skipping COM registration removal (-KeepComRegistration)." -ForegroundColor Gray
}

# ------------------------------------------------------------------------------
#  Step 3 -- Restart Windows Audio service
# ------------------------------------------------------------------------------

Write-Host "`n[3/3] Restarting Windows Audio (brief interruption)..." -ForegroundColor Yellow

try {
    Stop-Service -Name 'AudioEndpointBuilder' -Force -ErrorAction Stop
    Stop-Service -Name 'Audiosrv' -Force -ErrorAction Stop
    Start-Sleep -Milliseconds 500
    Start-Service -Name 'Audiosrv' -ErrorAction Stop
    Start-Service -Name 'AudioEndpointBuilder' -ErrorAction Stop
    Write-Host "  Audio service restarted." -ForegroundColor Green
} catch {
    Write-Warning "Could not restart audio service: $_`nYou may need to restart manually or reboot."
}

# ------------------------------------------------------------------------------
#  Clean up state file (only if full unregister, not single-device)
# ------------------------------------------------------------------------------

if (-not $DeviceId -and -not $KeepComRegistration) {
    try {
        Remove-Item -Path $StateFile -Force
        Write-Host "`n  Removed state file: $StateFile" -ForegroundColor Gray
    } catch {
        Write-Warning "Could not remove state file: $_"
    }
}

Write-Host "`nUnregistration complete." -ForegroundColor Cyan
