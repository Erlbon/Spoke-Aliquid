// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/SearchEngine.cs); the dates and cards below are Roda's.
using Microsoft.Win32.SafeHandles;
using Aliquid.Engine.Ntfs;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Aliquid.Engine
{
    /// <summary>
    /// The search engine: one in-memory index per drive, loaded from the NTFS table (or a folder walk), searched in
    /// parallel. Used in-process by the RodaPE window and by the desktop helper (RodaSearchHost). Read-only.
    /// </summary>
    public sealed class SearchEngine : IDisposable
    {
        private sealed class DriveSlot
        {
            public DriveStatus Status;
            public FileIndex Index;
            public UsnJournal Journal;
            public SafeFileHandle Handle;
        }

        private readonly bool _keepDeleted;
        private readonly bool _followJournal;
        private readonly List<DriveSlot> _slots = new List<DriveSlot>();
        private readonly object _gate = new object();
        private readonly CancellationTokenSource _dispose = new CancellationTokenSource();

        /// <param name="keepDeleted">Keep deleted records (RodaPE, 829B). The desktop never shows them.</param>
        /// <param name="followJournal">Keep the indexes current from the change journal (desktop).</param>
        public SearchEngine(bool keepDeleted, bool followJournal)
        {
            _keepDeleted = keepDeleted;
            _followJournal = followJournal;
        }

        /// <summary>Raised from worker threads whenever a drive's state or progress changes.</summary>
        public event Action StatusChanged;

        public List<DriveStatus> Drives
        {
            get { lock (_gate) return _slots.Select(s => Copy(s.Status)).ToList(); }
        }

        public bool AllSettled
        {
            get { lock (_gate) return _slots.All(s => s.Status.State != DriveState.Waiting && s.Status.State != DriveState.Loading); }
        }

        /// <summary>Starts loading the given drives in the background (drives already loaded are skipped).</summary>
        public void Load(IEnumerable<DriveStatus> drives)
        {
            foreach (var d in drives)
            {
                DriveSlot slot;
                lock (_gate)
                {
                    if (_slots.Any(s => s.Status.Letter == d.Letter)) continue;
                    slot = new DriveSlot { Status = Copy(d) };
                    _slots.Add(slot);
                }
                if (slot.Status.State == DriveState.Locked) { Raise(); continue; }
                Task.Factory.StartNew(() => LoadDrive(slot), _dispose.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            Raise();
        }

        /// <summary>Loads one drive and waits for it (used by the tests and the command line).</summary>
        public DriveStatus LoadNow(DriveStatus drive)
        {
            var slot = new DriveSlot { Status = Copy(drive) };
            lock (_gate) _slots.Add(slot);
            LoadDrive(slot);
            return Copy(slot.Status);
        }

        private void LoadDrive(DriveSlot slot)
        {
            var sw = Stopwatch.StartNew();
            var st = slot.Status;
            st.State = DriveState.Loading;
            st.Progress = 0;
            Raise();
            string tableProblem = null;
            try
            {
                if (string.Equals(st.Format, "NTFS", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        LoadTable(slot, sw);
                        return;
                    }
                    catch (Win32Exception ex) { tableProblem = ex.Message; }
                    catch (InvalidDataException ex) { tableProblem = ex.Message; }
                    catch (IOException ex) { tableProblem = ex.Message; }
                    catch (UnauthorizedAccessException ex) { tableProblem = ex.Message; }
                    CloseHandle(slot);
                }

                var index = FolderWalker.Walk(st.Letter + @":\", st.Letter, _dispose.Token, n =>
                {
                    st.Entries = n;
                    Raise();
                });
                Finish(slot, index, "walk", sw, tableProblem == null ? null : "File table not readable (" + tableProblem + "); folders walked instead");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                st.State = DriveState.Failed;
                st.Message = ex.Message;
                Raise();
            }
        }

        private void LoadTable(DriveSlot slot, Stopwatch sw)
        {
            var st = slot.Status;
            slot.Handle = NativeMethods.OpenVolume(st.Letter);
            ulong journalId = 0;
            long nextUsn = 0;
            bool journal = _followJournal && UsnJournal.TryQuery(slot.Handle, out journalId, out nextUsn);

            var reader = new MftReader(new HandleVolumeSource(slot.Handle));
            reader.Open();
            var index = new FileIndex(st.Letter, _keepDeleted);
            var builder = new FileIndex.Builder(index, reader.RecordCount);
            long lastRaise = 0;
            reader.ReadAll(builder.Add, _dispose.Token, p =>
            {
                st.Progress = p;
                if (sw.ElapsedMilliseconds - lastRaise > 200) { lastRaise = sw.ElapsedMilliseconds; Raise(); }
            });
            builder.Finish();

            if (journal)
            {
                slot.Journal = UsnJournal.Follow(slot.Handle, index, reader.Boot, journalId, nextUsn);
                slot.Journal.Lost += _ => Reload(slot);
                st.Live = true;
            }
            else
            {
                CloseHandle(slot);
            }
            Finish(slot, index, "table", sw, journal || !_followJournal ? null : "No change journal on this drive: not kept current");
        }

        private void Finish(DriveSlot slot, FileIndex index, string method, Stopwatch sw, string message)
        {
            lock (_gate) slot.Index = index;
            var st = slot.Status;
            st.Method = method;
            st.Entries = index.Count;
            st.MemoryBytes = index.MemoryBytes;
            st.LoadMs = sw.Elapsed.TotalMilliseconds;
            st.Progress = 1;
            st.Message = message;
            st.State = DriveState.Ready;
            Raise();
        }

        private void Reload(DriveSlot slot)
        {
            slot.Journal?.Dispose();
            slot.Journal = null;
            CloseHandle(slot);
            slot.Status.Live = false;
            Task.Run(() => LoadDrive(slot));
        }

        private static void CloseHandle(DriveSlot slot)
        {
            slot.Handle?.Dispose();
            slot.Handle = null;
        }

        /// <summary>
        /// Searches the ready drives. <paramref name="folderAllowed"/> (823B, desktop) drops hits in folders the asking
        /// user cannot open; it is called once per distinct folder.
        /// </summary>
        public SearchResult Search(SearchQuery query, Func<string, bool> folderAllowed = null, CancellationToken cancel = default)
        {
            var sw = Stopwatch.StartNew();
            var result = new SearchResult { Drives = Drives };
            var plan = new QueryPlan(query);
            bool anyFilter = query.MinSize.HasValue || query.MaxSize.HasValue || query.ChangedAfterUtc.HasValue || query.ChangedBeforeUtc.HasValue;
            if (plan.IsEmpty && !anyFilter) return result;

            List<FileIndex> indexes;
            lock (_gate)
            {
                indexes = _slots.Where(s => s.Index != null && s.Status.State == DriveState.Ready
                                            && (string.IsNullOrEmpty(query.Drives) || query.Drives.IndexOf(s.Status.Letter.ToString(), StringComparison.OrdinalIgnoreCase) >= 0))
                                .Select(s => s.Index).ToList();
            }

            var all = new List<FileIndex.Candidate>();
            foreach (var index in indexes) all.AddRange(index.Match(plan, cancel));
            all.Sort((a, b) =>
            {
                int c = a.Rank.CompareTo(b.Rank);
                if (c != 0) return c;
                c = b.Modified.CompareTo(a.Modified);
                if (c != 0) return c;
                c = a.Index.Drive.CompareTo(b.Index.Drive);
                return c != 0 ? c : a.Record.CompareTo(b.Record);
            });
            result.TotalMatches = all.Count;

            var allowed = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in all)
            {
                if (result.Hits.Count >= query.MaxResults) break;
                cancel.ThrowIfCancellationRequested();
                var hit = c.Index.Materialize(c.Record);
                if (hit == null) continue;
                if (folderAllowed != null)
                {
                    if (!allowed.TryGetValue(hit.Folder, out bool ok))
                    {
                        ok = folderAllowed(hit.Folder);
                        allowed[hit.Folder] = ok;
                    }
                    if (!ok) continue;
                }
                result.Hits.Add(hit);
            }
            result.ElapsedMs = sw.Elapsed.TotalMilliseconds;
            return result;
        }

        /// <summary>Walks one folder into memory as if it were its drive (trials without administrator rights).</summary>
        public void AddFolder(string folder)
        {
            string full = System.IO.Path.GetFullPath(folder);
            var sw = Stopwatch.StartNew();
            var index = FolderWalker.Walk(full, full[0], _dispose.Token, null, fullPaths: true);
            lock (_gate)
            {
                _slots.Add(new DriveSlot
                {
                    Index = index,
                    Status = new DriveStatus
                    {
                        Letter = char.ToUpperInvariant(full[0]), Format = "folder", State = DriveState.Ready, Entries = index.Count,
                        Method = "walk", LoadMs = sw.Elapsed.TotalMilliseconds, MemoryBytes = index.MemoryBytes,
                        Message = "trial: only " + full
                    }
                });
            }
            Raise();
        }

        /// <summary>Puts an index built elsewhere (tests) in as a ready drive.</summary>
        internal void AddReady(FileIndex index, string format = "NTFS")
        {
            lock (_gate)
            {
                _slots.Add(new DriveSlot
                {
                    Index = index,
                    Status = new DriveStatus { Letter = index.Drive, Format = format, State = DriveState.Ready, Entries = index.Count, Method = "table" }
                });
            }
        }

        private void Raise()
        {
            try { StatusChanged?.Invoke(); } catch { /* a listener's problem must not stop a load */ }
        }

        private static DriveStatus Copy(DriveStatus s) => new DriveStatus
        {
            Letter = s.Letter, Label = s.Label, Format = s.Format, TotalBytes = s.TotalBytes, State = s.State,
            Method = s.Method, Progress = s.Progress, Entries = s.Entries, MemoryBytes = s.MemoryBytes, LoadMs = s.LoadMs,
            Message = s.Message, Live = s.Live
        };

        public void Dispose()
        {
            _dispose.Cancel();
            lock (_gate)
            {
                foreach (var s in _slots)
                {
                    s.Journal?.Dispose();
                    CloseHandle(s);
                }
            }
        }
    }
}
