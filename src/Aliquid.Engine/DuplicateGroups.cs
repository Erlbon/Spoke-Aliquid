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
    }
}
