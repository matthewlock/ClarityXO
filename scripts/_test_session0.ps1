Add-Type -MemberDefinition @'
[DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
public static extern void OutputDebugString(string lpOutputString);
[DllImport("kernel32.dll", SetLastError=true)]
public static extern IntPtr LoadLibrary(string lpFileName);
'@ -Name 'Dbg' -Namespace 'Win32'

[Win32.Dbg]::OutputDebugString("[ClarityXO_SESSION0_TEST] Script running as: $env:USERNAME in session")
[Win32.Dbg]::OutputDebugString("[ClarityXO_SESSION0_TEST] Loading APO DLL...")
$h = [Win32.Dbg]::LoadLibrary('C:\ProgramData\ClarityXO\clarityxo-apo.dll')
[Win32.Dbg]::OutputDebugString("[ClarityXO_SESSION0_TEST] LoadLibrary handle=$h")
