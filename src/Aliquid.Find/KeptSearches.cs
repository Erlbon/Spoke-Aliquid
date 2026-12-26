// 25 Dec 2026, Roda's card 4256A: searches the user keeps under a name. They are in one JSON file that Roda names
// (--kept) and shows in its Files menu; Roda renames and removes them there. So add fields, and never rename or remove them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Aliquid.Find
{
    /// <summary>The question, not the answer: "the last 7 days" is kept as 7 days, so it always means the last seven.</summary>
    internal sealed class KeptSearch
    {
        public string Name { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>One drive letter; empty for all drives.</summary>
        public string Drive { get; set; } = "";
        public long? MinSize { get; set; }
        public long? MaxSize { get; set; }
        /// <summary>As <see cref="Filters.Ages"/>: 0 any time, 7 the last seven days, -365 older than a year.</summary>
        public int Days { get; set; }
    }

    internal static class KeptSearches
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

        /// <summary>In the order they were kept; none when there is no file yet.</summary>
        public static List<KeptSearch> Read(string file) =>
            File.Exists(file) ? JsonSerializer.Deserialize<List<KeptSearch>>(File.ReadAllText(file), Json) ?? new List<KeptSearch>() : new List<KeptSearch>();

        public static KeptSearch Find(IEnumerable<KeptSearch> kept, string name)
        {
            foreach (var k in kept)
                if (string.Equals(k.Name, name, StringComparison.CurrentCultureIgnoreCase)) return k;
            return null;
        }

        /// <summary>Keeps it; one with the same name gives up its place to it.</summary>
        public static void Keep(string file, KeptSearch search)
        {
            var kept = Read(file);
            var old = Find(kept, search.Name);
            if (old == null) kept.Add(search);
            else kept[kept.IndexOf(old)] = search;
            string beside = file + ".new";
            File.WriteAllText(beside, JsonSerializer.Serialize(kept, Json));
            File.Move(beside, file, overwrite: true);
        }
    }
}
