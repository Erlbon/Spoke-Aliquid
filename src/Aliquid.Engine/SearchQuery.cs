// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/SearchQuery.cs); the dates and cards below are Roda's.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Aliquid.Engine
{
    /// <summary>What the user asked for. Serialised as is over the desktop pipe.</summary>
    public sealed class SearchQuery
    {
        /// <summary>Words, any order, anywhere in the name, case ignored; * and ? are wildcards for the whole name (827A).</summary>
        public string Text { get; set; } = "";
        public long? MinSize { get; set; }
        public long? MaxSize { get; set; }
        public DateTime? ChangedAfterUtc { get; set; }
        public DateTime? ChangedBeforeUtc { get; set; }
        /// <summary>Deleted records still in the table (RodaPE only, answer 829B).</summary>
        public bool IncludeDeleted { get; set; }
        public bool FilesOnly { get; set; }
        /// <summary>Drive letters to search; null or empty = all loaded drives.</summary>
        public string Drives { get; set; }
        public int MaxResults { get; set; } = 1000;
    }

    /// <summary>One result row.</summary>
    public sealed class SearchHit
    {
        public char Drive { get; set; }
        public string Name { get; set; }
        public string Folder { get; set; }
        public long Size { get; set; }
        public DateTime ModifiedUtc { get; set; }
        public bool IsDirectory { get; set; }
        public bool IsDeleted { get; set; }

        public string FullPath => Folder.EndsWith("\\", StringComparison.Ordinal) ? Folder + Name : Folder + "\\" + Name;
    }

    public sealed class SearchResult
    {
        public List<SearchHit> Hits { get; set; } = new List<SearchHit>();
        /// <summary>All matches before the result limit and the access filter.</summary>
        public int TotalMatches { get; set; }
        public double ElapsedMs { get; set; }
        public List<DriveStatus> Drives { get; set; } = new List<DriveStatus>();
    }

    /// <summary>The query turned into fast checks.</summary>
    internal sealed class QueryPlan
    {
        private readonly string[] _words;
        private readonly Regex[] _wildcards;
        private readonly string _full;
        private readonly string _first;

        public bool IncludeDeleted { get; }
        public bool FilesOnly { get; }
        public long MinSize { get; }
        public long MaxSize { get; }
        public bool HasSizeFilter { get; }
        public long ChangedAfter { get; }
        public long ChangedBefore { get; }
        public bool IsEmpty => _words.Length == 0 && _wildcards.Length == 0;

        public QueryPlan(SearchQuery q)
        {
            var tokens = (q.Text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            _words = tokens.Where(t => t.IndexOfAny(new[] { '*', '?' }) < 0).ToArray();
            _wildcards = tokens.Where(t => t.IndexOfAny(new[] { '*', '?' }) >= 0)
                .Select(t => new Regex(WildcardToRegex(t), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .ToArray();
            _full = string.Join(" ", tokens);
            _first = _words.FirstOrDefault() ?? "";
            IncludeDeleted = q.IncludeDeleted;
            FilesOnly = q.FilesOnly;
            MinSize = q.MinSize ?? long.MinValue;
            MaxSize = q.MaxSize ?? long.MaxValue;
            HasSizeFilter = q.MinSize.HasValue || q.MaxSize.HasValue;
            ChangedAfter = q.ChangedAfterUtc.HasValue ? q.ChangedAfterUtc.Value.ToFileTimeUtc() : long.MinValue;
            ChangedBefore = q.ChangedBeforeUtc.HasValue ? q.ChangedBeforeUtc.Value.ToFileTimeUtc() : long.MaxValue;
        }

        internal static string WildcardToRegex(string word)
        {
            var sb = new StringBuilder("^");
            foreach (char c in word)
            {
                if (c == '*') sb.Append(".*");
                else if (c == '?') sb.Append('.');
                else sb.Append(Regex.Escape(c.ToString()));
            }
            return sb.Append('$').ToString();
        }

        public bool Matches(ReadOnlySpan<char> name)
        {
            foreach (var w in _words)
                if (name.IndexOf(w.AsSpan(), StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (_wildcards.Length > 0)
            {
                string s = name.ToString();
                foreach (var r in _wildcards)
                    if (!r.IsMatch(s)) return false;
            }
            return true;
        }

        /// <summary>0 = the name is what was typed (with or without extension), 1 = starts with the first word, 2 = the rest (828A).</summary>
        public int Rank(ReadOnlySpan<char> name)
        {
            if (_full.Length > 0)
            {
                if (name.Equals(_full.AsSpan(), StringComparison.OrdinalIgnoreCase)) return 0;
                int dot = name.LastIndexOf('.');
                if (dot > 0 && name.Slice(0, dot).Equals(_full.AsSpan(), StringComparison.OrdinalIgnoreCase)) return 0;
            }
            if (_first.Length > 0 && name.StartsWith(_first.AsSpan(), StringComparison.OrdinalIgnoreCase)) return 1;
            return 2;
        }
    }
}
