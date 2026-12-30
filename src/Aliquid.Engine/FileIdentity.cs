// The dedup rule (DuplicateGroups.MergeSameFile) needs to tell when two paths are the same physical file; .NET has no
// managed API for the NTFS file id, so a small P/Invoke supplies it, kept apart so the rule stays testable with a fake.
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Aliquid.Engine
{
    public static class FileIdentity
    {
        /// <summary>
        /// A key that is equal for two paths iff they name the same file on disk (overlapping folders, a junction or
        /// subst alias, or a hard link), or null when the file cannot be opened to ask.
        /// </summary>
        public static string Of(string path)
        {
            using var handle = CreateFileW(path, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open,
                FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)) return null;
            return $"{info.dwVolumeSerialNumber:X8}:{info.nFileIndexHigh:X8}{info.nFileIndexLow:X8}";
        }

        private const int FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;   // lets a folder be opened too

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string fileName, int desiredAccess, FileShare shareMode,
            IntPtr security, FileMode creationDisposition, int flagsAndAttributes, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out BY_HANDLE_FILE_INFORMATION info);

        [StructLayout(LayoutKind.Sequential)]
        private struct BY_HANDLE_FILE_INFORMATION
        {
            public uint dwFileAttributes;
            public FILETIME ftCreationTime, ftLastAccessTime, ftLastWriteTime;
            public uint dwVolumeSerialNumber;
            public uint nFileSizeHigh, nFileSizeLow;
            public uint nNumberOfLinks;
            public uint nFileIndexHigh, nFileIndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FILETIME { public uint Low, High; }
    }
}
