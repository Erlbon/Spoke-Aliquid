// Spoke-Aliquid addition (16 Dec 2026, Roda card 3294A): what the duplicates window removes goes to the Recycle Bin,
// and only there. A file on a drive without one (a USB stick, a network drive, a drive set to "don't move files to the
// Recycle Bin") is left where it is, with the reason. Windows can still
// ask to delete one permanently (too big for the bin); after a "yes" there, the outcome says so.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Aliquid.Engine
{
    /// <summary>One file or folder the window asked to remove: <see cref="LeftBecause"/> is null when it is gone
    /// from its place, else why it is still there. <see cref="DeletedPermanently"/>: it is gone, and not in the Recycle
    /// Bin. False too when the bin could not be read.</summary>
    public sealed record RemoveOutcome(string Path, string LeftBecause, bool DeletedPermanently = false);

    public static class RecycleBinMover
    {
        private const uint FO_DELETE = 3;
        private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOF_WANTNUKEWARNING = 0x4000;

        // FOF_WANTNUKEWARNING: should Windows still find it cannot recycle one (bigger than the bin, say), it asks
        // instead of deleting for good; a "no" there leaves the file, which Remove then reports
        internal const ushort Flags = FOF_ALLOWUNDO | FOF_WANTNUKEWARNING | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI;

        public static IReadOnlyList<RemoveOutcome> Remove(IEnumerable<string> paths) => Remove(paths, HasRecycleBin, Recycle, RecycleBinContents.Since);

        internal static IReadOnlyList<RemoveOutcome> Remove(IEnumerable<string> paths, Func<string, bool> hasBin, Func<string, bool> recycle,
            Func<string, DateTime, IReadOnlyList<string>> binSince)
        {
            DateTime since = DateTime.UtcNow.AddSeconds(-2); // FAT keeps times to 2 seconds
            var outcomes = new List<RemoveOutcome>();
            foreach (string path in paths)
            {
                outcomes.Add(new RemoveOutcome(path, Why(path)));
            }
            var gone = Enumerable.Range(0, outcomes.Count).Where(i => outcomes[i].LeftBecause == null);
            foreach (var drive in gone.GroupBy(i => Path.GetPathRoot(Path.GetFullPath(outcomes[i].Path)), StringComparer.OrdinalIgnoreCase).ToList())
            {
                var inBin = binSince(drive.Key, since);
                if (inBin == null) continue;
                var indexes = drive.ToList();
                bool[] found = RecycleBinContents.Match(indexes.Select(i => Path.GetFullPath(outcomes[i].Path)).ToList(), inBin);
                for (int n = 0; n < indexes.Count; n++)
                    if (!found[n]) outcomes[indexes[n]] = outcomes[indexes[n]] with { DeletedPermanently = true };
            }
            return outcomes;

            string Why(string path)
            {
                if (!Exists(path)) return "it is no longer there";
                if (!hasBin(Path.GetPathRoot(Path.GetFullPath(path)))) return "this drive has no Recycle Bin";
                if (!recycle(path) || Exists(path)) return "Windows did not move it to the Recycle Bin";
                return null;
            }
        }

        private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        /// <summary>True for a local fixed drive whose Recycle Bin is on.</summary>
        internal static bool HasRecycleBin(string root)
        {
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            if (new DriveInfo(root).DriveType != DriveType.Fixed) return false;
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            if (SHQueryRecycleBin(root, ref info) != 0) return false;
            return !NukeOnDelete(root);
        }

        /// <summary>The volume's "Don't move files to the Recycle Bin" setting.</summary>
        private static bool NukeOnDelete(string root)
        {
            var name = new StringBuilder(64);
            if (!GetVolumeNameForVolumeMountPoint(root, name, name.Capacity)) return false;
            string volume = name.ToString();   // \\?\Volume{guid}\
            int open = volume.IndexOf('{'), close = volume.IndexOf('}');
            if (open < 0 || close < open) return false;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume.Substring(open, close - open + 1));
            return key?.GetValue("NukeOnDelete") is int nuke && nuke != 0;
        }

        private static bool Recycle(string path)
        {
            var op = new SHFILEOPSTRUCT { wFunc = FO_DELETE, pFrom = Path.GetFullPath(path) + "\0\0", fFlags = Flags };
            return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO info);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName, int length);
    }
}
