// Spoke-Aliquid addition (23 Dec 2026): Windows does not say whether it recycled a file or, after a "yes" to its own
// question, deleted it permanently. So the Recycle Bin is read afterwards. Read-only: nothing in the bin is changed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace Aliquid.Engine
{
    internal static class RecycleBinContents
    {
        /// <summary>The original paths of what this user put in the drive's Recycle Bin since <paramref name="sinceUtc"/>;
        /// null when the bin could not be read.</summary>
        internal static IReadOnlyList<string> Since(string root, DateTime sinceUtc)
        {
            string bin = Path.Combine(root, "$Recycle.Bin");
            using var user = WindowsIdentity.GetCurrent();
            string own = Path.Combine(bin, user.User?.Value ?? "");
            return Read(Directory.Exists(own) ? own : bin, sinceUtc); // a drive without NTFS can have no folder per user
        }

        /// <summary>Reads the $I files of one bin folder: Windows writes one beside each recycled file or folder, with
        /// its original path and the time it was deleted.</summary>
        internal static IReadOnlyList<string> Read(string folder, DateTime sinceUtc)
        {
            var paths = new List<string>();
            try
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles("$I*"))
                {
                    if (file.LastWriteTimeUtc < sinceUtc) continue;
                    if (!TryParse(File.ReadAllBytes(file.FullName), out string path, out DateTime deleted)) return null;
                    if (deleted >= sinceUtc) paths.Add(path);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
            return paths;
        }

        /// <summary>One $I file. Version 1 (before Windows 10) has 260 characters of path at 24; version 2 has the
        /// length at 24 and the path at 28. Both have the size at 8 and the time at 16.</summary>
        internal static bool TryParse(byte[] data, out string path, out DateTime deletedUtc)
        {
            path = null;
            deletedUtc = default;
            if (data.Length < 28) return false;
            long version = BitConverter.ToInt64(data, 0), time = BitConverter.ToInt64(data, 16);
            if (version is not (1 or 2) || time < 0 || time > DateTime.MaxValue.ToFileTimeUtc()) return false;
            int start = version == 1 ? 24 : 28;
            long bytes = version == 1 ? data.Length - start : BitConverter.ToInt32(data, 24) * 2L;
            if (bytes <= 0 || bytes > data.Length - start) return false;
            path = Encoding.Unicode.GetString(data, start, (int)bytes);
            int end = path.IndexOf('\0');
            if (end >= 0) path = path.Substring(0, end);
            deletedUtc = DateTime.FromFileTimeUtc(time);
            return path.Length > 0;
        }

        /// <summary>For each removed path, whether the bin has it. The full path decides first. What is left is matched by
        /// name, because the bin can know the same file by another path (a drive letter made with subst).</summary>
        internal static bool[] Match(IReadOnlyList<string> removed, IEnumerable<string> inBin)
        {
            var left = new List<string>(inBin);
            var found = new bool[removed.Count];
            foreach (var key in new Func<string, string>[] { p => p, NameOf })
            {
                var counts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in left)
                {
                    if (!counts.TryGetValue(key(path), out var same)) counts[key(path)] = same = new List<string>();
                    same.Add(path);
                }
                for (int i = 0; i < removed.Count; i++)
                {
                    if (found[i] || !counts.TryGetValue(key(removed[i]), out var same) || same.Count == 0) continue;
                    same.RemoveAt(same.Count - 1);
                    found[i] = true;
                }
                left.Clear();
                foreach (var same in counts.Values) left.AddRange(same);
            }
            return found;
        }

        private static string NameOf(string path) => path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
    }
}
