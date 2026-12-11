// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/Ntfs/NativeMethods.cs); the dates and cards below are Roda's.
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Indago.Engine.Ntfs
{
    /// <summary>Win32 calls used by the engine. Every handle is opened for reading only.</summary>
    internal static class NativeMethods
    {
        internal const uint GENERIC_READ = 0x80000000;
        internal const uint FILE_SHARE_READ = 0x1;
        internal const uint FILE_SHARE_WRITE = 0x2;
        internal const uint FILE_SHARE_DELETE = 0x4;
        internal const uint OPEN_EXISTING = 3;

        internal const uint FSCTL_QUERY_USN_JOURNAL = 0x000900F4;
        internal const uint FSCTL_READ_USN_JOURNAL = 0x000900BB;
        internal const uint FSCTL_GET_NTFS_FILE_RECORD = 0x00090068;

        internal const int ERROR_HANDLE_EOF = 38;
        internal const int ERROR_JOURNAL_NOT_ACTIVE = 1179;
        internal const int ERROR_JOURNAL_DELETE_IN_PROGRESS = 1178;
        internal const int ERROR_JOURNAL_ENTRY_DELETED = 1181;
        internal const int ERROR_OPERATION_ABORTED = 995;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
            IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool ReadFile(SafeFileHandle file, byte* buffer, int toRead, out int read,
            ref NativeOverlapped overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool DeviceIoControl(SafeFileHandle device, uint code, byte* inBuffer, int inSize,
            byte* outBuffer, int outSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);

        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeOverlapped
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public uint OffsetLow;
            public uint OffsetHigh;
            public IntPtr EventHandle;
        }

        /// <summary>Opens a volume (for example "C") for reading. Needs administrator rights (or SYSTEM).</summary>
        internal static SafeFileHandle OpenVolume(char drive)
        {
            var handle = CreateFile(@"\\.\" + char.ToUpperInvariant(drive) + ":", GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            return handle;
        }
    }
}
