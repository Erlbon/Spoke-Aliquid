// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/FolderWalker.cs); the dates and cards below are Roda's.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Aliquid.Engine
{
    /// <summary>
    /// The fallback for drives that are not NTFS (FAT32 / exFAT sticks) or whose table cannot be read: a plain folder
    /// walk into the same kind of index. Junctions and symbolic links are not followed.
    /// </summary>
    public static class FolderWalker
    {
        /// <param name="fullPaths">True when <paramref name="root"/> is a folder below the drive root and its own path
        /// should show in the results (the window's trial switch); false: <paramref name="root"/> counts as the drive root.</param>
        public static FileIndex Walk(string root, char drive, CancellationToken cancel = default, Action<int> progress = null, bool fullPaths = false)
        {
            var index = new FileIndex(drive, keepDeleted: false);
            index.InitWalk();
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                AttributesToSkip = 0,
                ReturnSpecialDirectories = false
            };
            int start = FileIndex.RootRecord;
            if (fullPaths)
            {
                string rest = root.Substring(Path.GetPathRoot(root).Length);
                foreach (var part in rest.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
                    start = index.AddWalked(start, part, true, 0, 0);
            }
            var stack = new Stack<(string Path, int Number)>();
            stack.Push((root, start));
            int seen = 0;
            while (stack.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                var (path, number) = stack.Pop();
                IEnumerable<FileSystemInfo> items;
                try { items = new DirectoryInfo(path).EnumerateFileSystemInfos("*", options); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                try
                {
                    foreach (var item in items)
                    {
                        bool dir = (item.Attributes & FileAttributes.Directory) != 0;
                        long size = dir ? 0 : ((FileInfo)item).Length;
                        long modified = 0;
                        try { modified = item.LastWriteTimeUtc.ToFileTimeUtc(); } catch (ArgumentOutOfRangeException) { }
                        int child = index.AddWalked(number, item.Name, dir, size, modified);
                        if (dir && (item.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push((item.FullName, child));
                        if (++seen % 5000 == 0) progress?.Invoke(seen);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            index.FinishWalk();
            return index;
        }
    }
}
