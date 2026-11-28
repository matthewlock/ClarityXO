// ClarityXO -- Win32 P/Invoke declarations for shared memory
//
// Used by SharedMemoryWriter to create a named memory-mapped file
// with a custom DACL granting access to both the current user and
// LOCAL SERVICE (S-1-5-19).

using System.Runtime.InteropServices;

namespace ClarityXO.Tray.Interop;

internal static partial class NativeMethods
{
    // --- File mapping ---

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileMappingW",
        SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFileMapping(
        nint hFile,
        ref SECURITY_ATTRIBUTES lpAttributes,
        uint flProtect,
        uint dwMaximumSizeHigh,
        uint dwMaximumSizeLow,
        string lpName);

    [LibraryImport("kernel32.dll", EntryPoint = "OpenFileMappingW",
        SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint OpenFileMapping(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        string lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint MapViewOfFile(
        nint hFileMappingObject,
        uint dwDesiredAccess,
        uint dwFileOffsetHigh,
        uint dwFileOffsetLow,
        nuint dwNumberOfBytesToMap);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnmapViewOfFile(nint lpBaseAddress);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint hObject);

    // --- Security descriptor ---

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW",
        SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string sddl,
        uint requestedRevision,
        out nint securityDescriptor,
        out uint securityDescriptorSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint LocalFree(nint hMem);

    // --- Current user SID ---

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenProcessToken(
        nint processHandle,
        uint desiredAccess,
        out nint tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTokenInformation(
        nint tokenHandle,
        int tokenInformationClass,
        nint tokenInformation,
        uint tokenInformationLength,
        out uint returnLength);

    [LibraryImport("advapi32.dll", EntryPoint = "ConvertSidToStringSidW",
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ConvertSidToStringSid(
        nint sid,
        out nint stringSid);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    // --- Constants ---

    internal const nint INVALID_HANDLE_VALUE = -1;
    internal const uint PAGE_READWRITE = 0x04;
    internal const uint FILE_MAP_ALL_ACCESS = 0xF001F;
    internal const uint FILE_MAP_READ = 0x0004;
    internal const uint FILE_MAP_WRITE = 0x0002;
    internal const uint TOKEN_QUERY = 0x0008;
    internal const int TokenUser = 1; // TOKEN_INFORMATION_CLASS
    internal const uint SDDL_REVISION_1 = 1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SECURITY_ATTRIBUTES
    {
        public uint nLength;
        public nint lpSecurityDescriptor;
        public int bInheritHandle;
    }
}
