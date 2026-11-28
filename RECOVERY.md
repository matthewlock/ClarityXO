# ClarityXO -- Emergency Recovery

Fully removes ClarityXO from the audio pipeline and restores native Windows audio.

---

## Option A -- Use the unregister script (preferred)

Run in **admin PowerShell**:

```powershell
.\scripts\unregister_apo.ps1
```

This removes the APO CLSID from all endpoints and restarts audio.

---

## Option B -- Manual nuclear reset

If the script fails or audio is broken, run these steps in **admin PowerShell** one at a time.

### Step 1 -- Stop audio services

```powershell
Stop-Service AudioEndpointBuilder, Audiosrv -Force
```

### Step 2 -- Remove APO from all endpoints

```powershell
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

$base    = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
$hive    = [Microsoft.Win32.Registry]::LocalMachine
$admins  = [System.Security.Principal.NTAccount]'Administrators'
$CLSID   = '{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}'
$pkeyMfx = '{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5'
$pkeyModes  = '{D3993A3F-99C2-4402-B5EC-A92A0367664B},5'
$pkeyBypass = '{0f8412d3-dc5c-4db3-b174-dc47a859435c},0'

Get-ChildItem $base | ForEach-Object {
    $subPath = "SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\$($_.PSChildName)\FxProperties"
    $fxPath  = "HKLM:\$subPath"
    if (-not (Test-Path $fxPath)) { return }

    # Grant write access
    try {
        $key = $hive.OpenSubKey($subPath, [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
            [System.Security.AccessControl.RegistryRights]::TakeOwnership)
        $acl = $key.GetAccessControl([System.Security.AccessControl.AccessControlSections]::None)
        $acl.SetOwner($admins); $key.SetAccessControl($acl); $key.Close()

        $key = $hive.OpenSubKey($subPath, [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
            [System.Security.AccessControl.RegistryRights]::ChangePermissions)
        $acl = $key.GetAccessControl()
        $rule = New-Object System.Security.AccessControl.RegistryAccessRule(
            $admins, [System.Security.AccessControl.RegistryRights]::FullControl,
            [System.Security.AccessControl.InheritanceFlags]::None,
            [System.Security.AccessControl.PropagationFlags]::None,
            [System.Security.AccessControl.AccessControlType]::Allow)
        $acl.AddAccessRule($rule); $key.SetAccessControl($acl); $key.Close()
    } catch { }

    # Remove our values
    Remove-ItemProperty -Path $fxPath -Name $pkeyMfx    -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $fxPath -Name $pkeyModes  -ErrorAction SilentlyContinue
    Remove-ItemProperty -Path $fxPath -Name $pkeyBypass -ErrorAction SilentlyContinue
    Write-Host "Cleaned $($_.PSChildName)"
}
```

### Step 3 -- Remove COM registration

```powershell
$CLSID = '{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}'
Remove-Item "HKLM:\SOFTWARE\Classes\CLSID\$CLSID" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "HKLM:\SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\$CLSID" -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "COM registration removed"
```

### Step 4 -- Start audio services

```powershell
Start-Service Audiosrv, AudioEndpointBuilder
```

### Step 5 -- Verify

Play audio. It should work normally through the native pipeline with no APO.

---

## Option C -- Last resort (if audio still broken)

Open **Control Panel -> Sound** (`mmsys.cpl`), right-click your speakers, choose
**Properties -> Enhancements**, tick **Disable all enhancements**, click OK.

Or run:

```powershell
# Disable SysFx entirely on one endpoint (bypasses all APOs).
# Find your endpoint's GUID under
#   HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render
# (each subkey is one output device; its Properties subkey holds the friendly name).
$ep     = '{your-endpoint-guid}'
$fxPath = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\$ep\FxProperties"
Set-ItemProperty -Path $fxPath -Name '{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5' -Value 1 -Type DWord
Stop-Service AudioEndpointBuilder, Audiosrv -Force
Start-Service Audiosrv, AudioEndpointBuilder
```

To re-enable SysFx later:

```powershell
Remove-ItemProperty -Path $fxPath -Name '{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5' -ErrorAction SilentlyContinue
Stop-Service AudioEndpointBuilder, Audiosrv -Force
Start-Service Audiosrv, AudioEndpointBuilder
```

---

## Verify the APO is fully gone

```powershell
$CLSID = '{20C37218-53A3-4001-A7B4-2D6CDBCAAA5A}'
$base  = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
$key   = '{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5'

$clsidExists = Test-Path "HKLM:\SOFTWARE\Classes\CLSID\$CLSID"
Write-Host "COM CLSID registered: $clsidExists"  # should be False

Get-ChildItem $base | ForEach-Object {
    $p = Get-ItemProperty "$($_.PSPath)\FxProperties" -ErrorAction SilentlyContinue
    if ($p -and $p.$key) { Write-Host "Still registered on $($_.PSChildName): $($p.$key)" }
}
Write-Host "Done -- if no endpoints printed above, APO is fully removed"
```
