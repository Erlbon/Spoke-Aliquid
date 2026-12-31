// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Find/Sources.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
using Roda.Common;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace Aliquid.Find
{
    /// <summary>Where the window's answers come from: the engine in this process, or the desktop helper.</summary>
    internal interface ISearchSource : IDisposable
    {
        /// <summary>True when the source can answer at all (false: the desktop helper is off).</summary>
        bool Available { get; }
        List<DriveStatus> Drives();
        /// <summary>Null when no answer came: that is not the same as nothing found.</summary>
        SearchResult Search(SearchQuery query);
    }

    /// <summary>RodaPE (SYSTEM) or an elevated desktop window: the engine runs right here.</summary>
    internal sealed class LocalSource : ISearchSource
    {
        private readonly SearchEngine _engine;

        public LocalSource(bool keepDeleted)
        {
            _engine = new SearchEngine(keepDeleted, followJournal: false);
            _engine.Load(DriveCatalog.InternalDrives()); // 831A: all internal drives
        }

        public bool Available => true;
        public List<DriveStatus> Drives() => _engine.Drives;
        public SearchResult Search(SearchQuery query) => _engine.Search(query);
        public void Dispose() => _engine.Dispose();
    }

    /// <summary>Trial source: one folder walked into memory (the "--walk folder" switch).</summary>
    internal sealed class WalkSource : ISearchSource
    {
        private readonly SearchEngine _engine = new SearchEngine(false, false);

        public WalkSource(string folder) { _engine.AddFolder(folder); }

        public bool Available => true;
        public List<DriveStatus> Drives() => _engine.Drives;
        public SearchResult Search(SearchQuery query) => _engine.Search(query);
        public void Dispose() => _engine.Dispose();
    }

    /// <summary>The desktop build: RodaSearchHost answers over the pipe (822A).</summary>
    internal sealed class PipeSource : ISearchSource
    {
        private List<DriveStatus> _last = new List<DriveStatus>();

        public bool Available { get; private set; } = true;

        public List<DriveStatus> Drives()
        {
            var r = SearchPipe.Ask(new PipeRequest { Op = "status" });
            Available = r != null;
            // the helper goes on listing a drive that has been taken out since it started
            if (r?.Drives != null) _last = r.Drives.Where(d => DriveInfo.GetDrives().Any(here => char.ToUpperInvariant(here.Name[0]) == d.Letter)).ToList();
            return _last;
        }

        public SearchResult Search(SearchQuery query)
        {
            var r = SearchPipe.Ask(new PipeRequest { Op = "search", Query = query }, 1500);
            Available = r != null;
            return r?.Result;
        }

        public void Dispose() { }
    }

    /// <summary>One row of the list.</summary>
    internal sealed class Row : INotifyPropertyChanged
    {
        private bool _chosen;

        public Row(SearchHit hit) { Hit = hit; }

        public SearchHit Hit { get; }
        public string Name => Hit.Name;
        public string Folder => Hit.Folder;
        public long Size => Hit.IsDirectory ? -1 : Hit.Size;
        public string SizeText => Hit.IsDirectory ? "" : Aliquid.Engine.SizeText.Format(Hit.Size);
        public DateTime Modified => Hit.ModifiedUtc == DateTime.MinValue ? DateTime.MinValue : Hit.ModifiedUtc.ToLocalTime();
        public string ModifiedText => Modified == DateTime.MinValue ? "" : Modified.ToString("dd.MM.yyyy HH:mm");
        public bool IsDirectory => Hit.IsDirectory;
        public bool IsDeleted => Hit.IsDeleted;
        public bool CanChoose => !Hit.IsDeleted;
        public string DeletedNote => Hit.IsDeleted ? RodaLanguage.Text("deleted - try Salvage or PhotoRec-I to get it back") : null;

        public bool Chosen
        {
            get => _chosen;
            set
            {
                if (_chosen == value || (value && !CanChoose)) return;
                _chosen = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chosen)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal sealed class Choice<T>
    {
        public Choice(string text, T value) { Text = text; Value = value; }
        public string Text { get; }
        public T Value { get; }
        public override string ToString() => Text;
    }

    internal static class Filters
    {
        private const long MB = 1024 * 1024;

        public static List<Choice<(long? Min, long? Max)>> Sizes() => new List<Choice<(long?, long?)>>
        {
            new Choice<(long?, long?)>("Any size", (null, null)),
            new Choice<(long?, long?)>("Under 1 MB", (null, MB - 1)),
            new Choice<(long?, long?)>("1 - 100 MB", (MB, 100 * MB)),
            new Choice<(long?, long?)>("Over 100 MB", (100 * MB + 1, null)),
            new Choice<(long?, long?)>("Over 1 GB", (1024 * MB + 1, null)),
        };

        public static List<Choice<int>> Ages() => new List<Choice<int>>
        {
            new Choice<int>("Changed any time", 0),
            new Choice<int>("Today", 1),
            new Choice<int>("Last 7 days", 7),
            new Choice<int>("Last 30 days", 30),
            new Choice<int>("Last 12 months", 365),
            new Choice<int>("Older than a year", -365),
        };

        public static void ApplyAge(SearchQuery q, int days)
        {
            if (days == 0) return;
            var now = DateTime.Now;
            if (days == 1) q.ChangedAfterUtc = now.Date.ToUniversalTime();
            else if (days > 0) q.ChangedAfterUtc = now.AddDays(-days).ToUniversalTime();
            else q.ChangedBeforeUtc = now.AddDays(days).ToUniversalTime();
        }
    }
}
