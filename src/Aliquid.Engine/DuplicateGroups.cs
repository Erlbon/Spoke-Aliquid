// The rule that keeps the duplicates window from removing the file itself, kept out of the window so a test holds it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aliquid.Engine
{
    public static class DuplicateGroups
    {
        /// <summary>
        /// A group with every copy ticked keeps its oldest, which is its first copy (<see cref="Czkawka.Read"/> puts the
        /// oldest first). Unticks it and returns how many groups it did that for.
        /// </summary>
        public static int KeepOldest<T>(IEnumerable<IEnumerable<T>> groups, Func<T, bool> isTicked, Action<T> untick)
        {
            int kept = 0;
            foreach (var group in groups)
            {
                var copies = group.ToList();
                if (copies.Count == 0 || !copies.All(isTicked)) continue;
                untick(copies[0]);
                kept++;
            }
            return kept;
        }

        /// <summary>
        /// Two paths that name the same file on disk (overlapping folders, a junction or subst alias, or a hard link)
        /// are not two copies: removing one removes the other's file too, so a group that is really one file seen twice
        /// must not be offered. Keeps the first entry per <paramref name="identityOf"/> key (so the oldest survives) and
        /// drops any group that falls below two distinct files.
        /// </summary>
        public static IReadOnlyList<IReadOnlyList<FoundFile>> MergeSameFile(
            IReadOnlyList<IReadOnlyList<FoundFile>> groups, Func<string, string> identityOf)
        {
            var result = new List<IReadOnlyList<FoundFile>>();
            foreach (var group in groups)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var merged = new List<FoundFile>();
                foreach (var file in group)
                    if (seen.Add(identityOf(file.Path) ?? "path:" + file.Path.TrimEnd('\\')))   // unopenable: fall back to the path, so identical spellings still merge
                        merged.Add(file);
                if (merged.Count > 1) result.Add(merged);
            }
            return result;
        }
    }
}
