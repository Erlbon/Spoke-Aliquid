// Spoke-Aliquid addition (16 Dec 2026, Roda card 3296A): where the duplicates window looks unless told otherwise: the
// user's own folders. From Roda's "Free up space on X:" (3293B) only those on that drive; a drive that has none of
// them is looked through whole. Wherever a whole drive is looked through, the folders in FileIndex.SystemRootFolders
// (Windows, Program Files, ProgramData, Windows.old, Recovery and the like, at the drive's root) are left out. Other
// install folders, such as D:\Games, are not: they are offered like any other folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Aliquid.Engine
{
    public static class DuplicateFolders
    {
        private static readonly Guid Downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        public static IReadOnlyList<string> Default(string drive) => Choose(UserFolders(), drive);

        internal static IReadOnlyList<string> Choose(IReadOnlyList<string> userFolders, string drive)
        {
            if (string.IsNullOrEmpty(drive)) return userFolders;
            string root = Path.GetPathRoot(drive);
            var onDrive = userFolders.Where(f => string.Equals(Path.GetPathRoot(f), root, StringComparison.OrdinalIgnoreCase)).ToList();
            return onDrive.Count > 0 ? onDrive : new[] { root };
        }

        /// <summary>For every whole drive among <paramref name="folders"/>, its Windows and program folders.</summary>
        public static IReadOnlyList<string> LeaveOut(IEnumerable<string> folders) =>
            folders.Where(f => string.Equals(Path.GetPathRoot(f), f, StringComparison.OrdinalIgnoreCase))
                   .SelectMany(root => FileIndex.SystemRootFolders.Select(s => Path.Combine(root, s)))
                   .ToList();

        /// <summary>Documents, Pictures, Downloads, Desktop, Music and Videos, those that exist, each once.</summary>
        public static IReadOnlyList<string> UserFolders()
        {
            var folders = new[]
            {
                Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.DesktopDirectory,
                Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
            }.Select(Environment.GetFolderPath).ToList();
            if (SHGetKnownFolderPath(Downloads, 0, IntPtr.Zero, out IntPtr path) == 0)
            {
                folders.Insert(2, Marshal.PtrToStringUni(path));
                Marshal.FreeCoTaskMem(path);
            }
            return folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    }
}
