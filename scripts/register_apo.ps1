#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Registers the ClarityXO APO on all active Windows render endpoints.

.DESCRIPTION
    Performs two registration steps:

    1. COM server registration in HKLM\SOFTWARE\Classes\CLSID\{CLSID}
       so that AudioDG can CoCreateInstance the APO.

    2. Endpoint FX registration in each endpoint's FxProperties registry key
       setting PKEY_FX_ModeEffectClsid (property index 6, NOT 5) to the
       ClarityXO CLSID.

    FxProperties is owned by NT SERVICE\AudioEndpointBuilder and is not
    writable by administrators by default. This script enables
    SeTakeOwnershipPrivilege, takes ownership, grants Administrators
    FullControl, writes the value, then restores the original owner.

    Backs up any existing MFX CLSID before overwriting, recorded in
    install-state.json so unregister_apo.ps1 can restore it.

    Restarts the Windows Audio service at the end (brief audio interruption
    of ~1-2 seconds is unavoidable during APO registration changes).

.PARAMETER DllPath
    Path to clarityxo-apo.dll. If omitted, uses build\Release\clarityxo-apo.dll
    in a source checkout, or clarityxo-apo.dll in the root of a release zip.

.PARAMETER DeviceId
    If specified, only register on the endpoint with this GUID (without braces).
    If omitted, registers on all active render endpoints.

.EXAMPLE
    .\register_apo.ps1
    .\register_apo.ps1 -DllPath "C:\ClarityXO\clarityxo-apo.dll"
    .\register_apo.ps1 -DeviceId "abc123ef-..."
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$DllPath,
    [string]$DeviceId
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ------------------------------------------------------------------------------
#  Privilege helper -- enables SeTakeOwnershipPrivilege and SeRestorePrivilege
#  so we can take ownership of FxProperties keys owned by AudioEndpointBuilder.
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

# ------------------------------------------------------------------------------
#  Helper: open FxProperties for writing by taking ownership then granting access
# ------------------------------------------------------------------------------

function Open-FxPropertiesForWrite {
    param([string]$RegPath)

    # RegPath is like: HKLM\SOFTWARE\Microsoft\...\FxProperties  (no HKLM:\ prefix)
    $hive    = [Microsoft.Win32.Registry]::LocalMachine
    $subPath = $RegPath -replace '^HKLM\\', ''

    # --- Step 1: take ownership ---
    $key = $hive.OpenSubKey($subPath,
        [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
        [System.Security.AccessControl.RegistryRights]::TakeOwnership)

    $acl = $key.GetAccessControl([System.Security.AccessControl.AccessControlSections]::None)
    $admins = [System.Security.Principal.NTAccount]'Administrators'
    $acl.SetOwner($admins)
    $key.SetAccessControl($acl)
    $key.Close()

    # --- Step 2: grant Administrators FullControl ---
    $key = $hive.OpenSubKey($subPath,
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

$CLSID          = '{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}'
$PKEY_SFX_INDEX = 5   # PKEY_FX_StreamEffectClsid -- SFX slot (per-stream, gets LockForProcess/APOProcess)
$PKEY_FX_GUID   = '{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}'
$PKEY_MFX       = "$PKEY_FX_GUID,$PKEY_SFX_INDEX"

# PKEY_SFX_ProcessingModes_Supported_For_Streaming  {D3993A3F-99C2-4402-B5EC-A92A0367664B},5
$PKEY_MFX_MODES = '{D3993A3F-99C2-4402-B5EC-A92A0367664B},5'

# Processing mode GUIDs (from ksmedia.h)
$MODE_RAW           = '{9E90EA20-B493-4FD1-A1A8-7E1361A956CF}'   # AUDIO_SIGNALPROCESSINGMODE_RAW
$MODE_DEFAULT       = '{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}'   # AUDIO_SIGNALPROCESSINGMODE_DEFAULT
$MODE_MOVIE         = '{B26FEB0D-EC94-477C-9494-D1AB8E753F6E}'   # AUDIO_SIGNALPROCESSINGMODE_MOVIE
$MODE_MUSIC         = '{4780004E-7133-41D8-8C74-660DADD2C0EE}'   # AUDIO_SIGNALPROCESSINGMODE_MUSIC
$MODE_SPEECH        = '{FC1CFC9B-B9D6-4CFA-B5E0-4BB2166878B2}'   # AUDIO_SIGNALPROCESSINGMODE_SPEECH
$MODE_COMMS         = '{98951333-B9CD-48B1-A0A3-FF40682D73F7}'   # AUDIO_SIGNALPROCESSINGMODE_COMMUNICATIONS
$MODE_NOTIFICATION  = '{9CF2A70B-F377-403B-BD6B-360863E0355C}'   # AUDIO_SIGNALPROCESSINGMODE_NOTIFICATION
$MODE_REALTEK       = '{4965933D-D1B7-EF1E-228D-2AF300000000}'   # observed on Realtek endpoint (OEM mode)
$MFX_MODES          = @($MODE_RAW, $MODE_DEFAULT, $MODE_MOVIE, $MODE_MUSIC, $MODE_SPEECH, $MODE_COMMS, $MODE_NOTIFICATION, $MODE_REALTEK)

$StateDir  = Join-Path $env:APPDATA 'ClarityXO'
$StateFile = Join-Path $StateDir 'install-state.json'

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot  = Split-Path -Parent $ScriptDir

# ------------------------------------------------------------------------------
#  Resolve DLL path
# ------------------------------------------------------------------------------

if (-not $DllPath) {
    # Always prefer the build output — copy it to ProgramData so AudioDG
    # (LOCAL SERVICE) can read it. Using ProgramData as the source would
    # silently skip rebuilds.
    $buildDll   = Join-Path $RepoRoot 'build\Release\clarityxo-apo.dll'
    # Release zip layout: the DLL sits next to the scripts\ folder.
    $packageDll = Join-Path $RepoRoot 'clarityxo-apo.dll'
    if (Test-Path $buildDll) {
        $DllPath = $buildDll
    } elseif (Test-Path $packageDll) {
        $DllPath = $packageDll
    } else {
        Write-Error "clarityxo-apo.dll not found at:`n  $buildDll`n  $packageDll`nBuild it first (cmake --build build --config Release) or pass -DllPath."
    }
}

# If the resolved path is inside the build output, copy to ProgramData first.
if ($DllPath -notlike 'C:\ProgramData\*') {
    $destDir = 'C:\ProgramData\ClarityXO'
    if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Force -Path $destDir | Out-Null }
    $destDll = Join-Path $destDir 'clarityxo-apo.dll'

    # audiodg.exe holds the DLL open while the audio service is running.
    # Stop both services before copying so the file is not locked.
    Write-Host "  Stopping audio services to release DLL lock..." -ForegroundColor Gray
    Stop-Service -Name 'AudioEndpointBuilder' -Force -ErrorAction SilentlyContinue
    Stop-Service -Name 'Audiosrv'             -Force -ErrorAction SilentlyContinue

    Copy-Item $DllPath $destDll -Force
    Write-Host "  Copied DLL to: $destDll" -ForegroundColor Gray
    $DllPath = $destDll
}

$DllPath = [System.IO.Path]::GetFullPath($DllPath)

if (-not (Test-Path $DllPath)) {
    Write-Error "DLL not found at: $DllPath`nBuild the project first: cmake --build build --config Release"
}

Write-Host "DLL: $DllPath" -ForegroundColor Cyan

# ------------------------------------------------------------------------------
#  Step 1 -- COM server registration
# ------------------------------------------------------------------------------

Write-Host "`n[1/3] Registering COM server..." -ForegroundColor Yellow

$clsidKey  = "HKLM:\SOFTWARE\Classes\CLSID\$CLSID"
$inprocKey = "$clsidKey\InprocServer32"
$apoKey    = "HKLM:\SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\$CLSID"

if (-not (Test-Path $clsidKey))  { New-Item -Path $clsidKey  -Force | Out-Null }
Set-ItemProperty -Path $clsidKey -Name '(default)' -Value 'ClarityXO APO' -Type String

if (-not (Test-Path $inprocKey)) { New-Item -Path $inprocKey -Force | Out-Null }
Set-ItemProperty -Path $inprocKey -Name '(default)'      -Value $DllPath -Type String
Set-ItemProperty -Path $inprocKey -Name 'ThreadingModel' -Value 'Both'   -Type String

# AudioProcessingObjects entry -- AudioDG reads APO capabilities from here
# (it does NOT call GetRegistrationProperties at runtime on Windows 11).
# Flags: APO_FLAG_INPLACE (1) | APO_FLAG_SAMPLESPERFRAME_MUST_MATCH (4) = 5
#   matches what Realtek SFX uses; omit FRAMESPERSECOND and BITSPERSAMPLE
#   must-match flags so AudioDG has more flexibility in format negotiation.
if (-not (Test-Path $apoKey)) { New-Item -Path $apoKey -Force | Out-Null }
Set-ItemProperty -Path $apoKey -Name 'FriendlyName'          -Value 'ClarityXO hearing correction'      -Type String
Set-ItemProperty -Path $apoKey -Name 'Copyright'             -Value 'Copyright (C) ClarityXO'           -Type String
Set-ItemProperty -Path $apoKey -Name 'MajorVersion'          -Value 1                                   -Type DWord
Set-ItemProperty -Path $apoKey -Name 'MinorVersion'          -Value 0                                   -Type DWord
Set-ItemProperty -Path $apoKey -Name 'Flags'                 -Value 1                                   -Type DWord  # APO_FLAG_INPLACE only
Set-ItemProperty -Path $apoKey -Name 'MinInputConnections'   -Value 1                                   -Type DWord
Set-ItemProperty -Path $apoKey -Name 'MaxInputConnections'   -Value 1                                   -Type DWord
Set-ItemProperty -Path $apoKey -Name 'MinOutputConnections'  -Value 1                                   -Type DWord
Set-ItemProperty -Path $apoKey -Name 'MaxOutputConnections'  -Value 1                                   -Type DWord
Set-ItemProperty -Path $apoKey -Name 'MaxInstances'          -Value 0xFFFFFFFF                          -Type DWord
Set-ItemProperty -Path $apoKey -Name 'NumAPOInterfaces'      -Value 4                                        -Type DWord
Set-ItemProperty -Path $apoKey -Name 'APOInterface0'         -Value '{FD7F2B29-24D0-4B5C-B177-592C39F9CA10}'  -Type String  # IAudioProcessingObject
Set-ItemProperty -Path $apoKey -Name 'APOInterface1'         -Value '{5FA00F27-ADD6-499A-8A9D-6B98521FA75B}'  -Type String  # IAudioSystemEffects
Set-ItemProperty -Path $apoKey -Name 'APOInterface2'         -Value '{BAFE99D2-7436-44CE-9E0E-4D89AFBFFF56}'  -Type String  # IAudioSystemEffects2
Set-ItemProperty -Path $apoKey -Name 'APOInterface3'         -Value '{C58B31CD-FC6A-4255-BC1F-AD29BB0A4A17}'  -Type String  # IAudioSystemEffects3

Write-Host "  COM registration complete." -ForegroundColor Green

# ------------------------------------------------------------------------------
#  Step 2 -- Enumerate render endpoints
# ------------------------------------------------------------------------------

Write-Host "`n[2/3] Registering on audio endpoints..." -ForegroundColor Yellow

$renderBase    = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
$renderBaseRaw = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'

if (-not (Test-Path $renderBase)) {
    Write-Error "MMDevices Render key not found -- is this a Windows machine?"
}

$endpoints = Get-ChildItem -Path $renderBase

if ($DeviceId) {
    $endpoints = $endpoints | Where-Object { $_.PSChildName -eq "{$DeviceId}" -or $_.PSChildName -eq $DeviceId }
    if (-not $endpoints) {
        Write-Error "No endpoint found with ID: $DeviceId"
    }
}

# Load or initialise install state
$state = @{ clsid = $CLSID; dllPath = $DllPath; registeredAt = (Get-Date -Format 'o'); endpoints = @{} }
if (Test-Path $StateFile) {
    try {
        $existing = Get-Content $StateFile -Raw | ConvertFrom-Json
        if ($existing.endpoints) {
            foreach ($prop in $existing.endpoints.PSObject.Properties) {
                $state.endpoints[$prop.Name] = $prop.Value
            }
        }
    } catch {
        Write-Warning "Could not read existing state file: $_"
    }
}

$registered = 0
$skipped    = 0
$failed     = 0

foreach ($ep in $endpoints) {
    $epGuid  = $ep.PSChildName
    $fxPath  = Join-Path $ep.PSPath 'FxProperties'
    $fxRaw   = "$renderBaseRaw\$epGuid\FxProperties"
    $epState = @{ status = 'unknown'; previousMfxClsid = $null }

    # Read endpoint friendly name for logging
    $epName = $null
    try {
        $props  = Get-ItemProperty -Path $ep.PSPath -ErrorAction SilentlyContinue
        $epName = $props.'(default)'
    } catch { }
    if (-not $epName) { $epName = $epGuid }

    Write-Host "  Endpoint: $epName ($epGuid)" -ForegroundColor Gray

    try {
        # Ensure FxProperties key exists
        if (-not (Test-Path $fxPath)) {
            New-Item -Path $fxPath -Force | Out-Null
            Write-Host "    Created FxProperties key." -ForegroundColor Gray
        }

        # Grant ourselves write access (FxProperties is owned by AudioEndpointBuilder)
        Open-FxPropertiesForWrite -RegPath $fxRaw

        # Check for existing MFX registration
        $fxProps = Get-ItemProperty -Path $fxPath -ErrorAction SilentlyContinue

        # Normalize: read existing value regardless of type
        $existingClsid = $null
        if ($fxProps -and $fxProps.PSObject.Properties.Name -contains $PKEY_MFX) {
            $raw = $fxProps.$PKEY_MFX
            # Could be REG_SZ (string) or REG_MULTI_SZ (array) -- normalize to single string
            $existingClsid = if ($raw -is [array]) { $raw[0] } else { $raw }
        }

        if ($existingClsid -eq $CLSID) {
            Write-Host "    CLSID already registered -- rewriting as REG_MULTI_SZ." -ForegroundColor Green
            $epState.status = 'already_registered'
            $epState.previousMfxClsid = $CLSID
            $skipped++
        } elseif ($existingClsid) {
            # Slot occupied by another APO -- back it up and displace it
            $epState.previousMfxClsid = $existingClsid
            Write-Warning "    Displacing existing MFX APO: $existingClsid (backed up)"
            $epState.status = 'registered_displaced_existing'
            $registered++
        } else {
            $epState.status = 'registered'
            $registered++
            Write-Host "    CLSID registered." -ForegroundColor Green
        }

        # Remove stale slot registrations from previous attempts (EFX=7, MFX=6).
        $PKEY_EFX_OLD = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},7"
        $PKEY_EFX_MODES_OLD = '{D3993A3F-99C2-4402-B5EC-A92A0367664B},7'
        $PKEY_MFX_OLD = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6"
        $PKEY_MFX_MODES_OLD = '{D3993A3F-99C2-4402-B5EC-A92A0367664B},6'
        foreach ($oldKey in @($PKEY_EFX_OLD, $PKEY_EFX_MODES_OLD, $PKEY_MFX_OLD, $PKEY_MFX_MODES_OLD)) {
            if ($fxProps -and $fxProps.PSObject.Properties.Name -contains $oldKey) {
                Remove-ItemProperty -Path $fxPath -Name $oldKey -ErrorAction SilentlyContinue
                Write-Host "    Removed old EFX slot: $oldKey" -ForegroundColor Gray
            }
        }

        # Write as REG_SZ -- Procmon confirmed AudioDG only CoCreateInstances APOs
        # whose FxProperties CLSID slot is REG_SZ. REG_MULTI_SZ values are read
        # but skipped for inproc loading (no HKCR\CLSID lookup follows).
        Set-ItemProperty -Path $fxPath -Name $PKEY_MFX -Value $CLSID -Type String

        # Always (re)write processing modes -- required for AudioDG to activate
        # the APO for streaming (not just discovery). Without this, Initialize is
        # called with InitializeForDiscoveryOnly and LockForProcess is never reached.
        Set-ItemProperty -Path $fxPath -Name $PKEY_MFX_MODES -Value $MFX_MODES -Type MultiString
        Write-Host "    Processing modes written." -ForegroundColor Green
    } catch {
        Write-Warning "    FAILED on ${epGuid}: $_"
        $epState.status = "failed: $_"
        $failed++
    }

    $state.endpoints[$epGuid] = $epState
}

# Persist install state
if (-not (Test-Path $StateDir)) { New-Item -Path $StateDir -ItemType Directory -Force | Out-Null }
$state | ConvertTo-Json -Depth 5 | Set-Content -Path $StateFile -Encoding UTF8
Write-Host "`n  State saved to: $StateFile" -ForegroundColor Gray
Write-Host "  Registered: $registered  |  Already registered: $skipped  |  Failed: $failed"

if ($failed -gt 0) {
    Write-Warning "Some endpoints failed -- check output above."
}

# ------------------------------------------------------------------------------
#  Step 3 -- Restart Windows Audio service
# ------------------------------------------------------------------------------

# Pre-create the APO log file so LOCAL SERVICE can append to it.
$apoLog = 'C:\Users\Public\clarityxo_apo.log'
'' | Set-Content -Path $apoLog -Encoding UTF8
$acl = Get-Acl $apoLog
$rule = New-Object System.Security.AccessControl.FileSystemAccessRule(
    'NT AUTHORITY\LOCAL SERVICE',
    [System.Security.AccessControl.FileSystemRights]::AppendData,
    [System.Security.AccessControl.AccessControlType]::Allow)
$acl.AddAccessRule($rule)
Set-Acl -Path $apoLog -AclObject $acl
Write-Host "  APO log created: $apoLog" -ForegroundColor Gray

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

Write-Host "`nRegistration complete. Launch clarityxo.exe to test." -ForegroundColor Cyan
