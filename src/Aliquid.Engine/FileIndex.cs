// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/FileIndex.cs); the dates and cards below are Roda's.
using Aliquid.Engine.Ntfs;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Aliquid.Engine
{
    /// <summary>
    /// The in-memory table of one drive: one compact entry per file record, names packed in one character pool.
    /// Nothing here is ever written to disk (answer 833A: names, folders, sizes and dates kept, packed tightly).
    /// </summary>
    public sealed class FileIndex
    {
        public const int RootRecord = 5;
        private const int ExtendRecord = 11; // $Extend: NTFS's own files ($UsnJrnl, $Quota ...) live under it

        [Flags]
        internal enum EntryFlags : byte { None = 0, Used = 1, Directory = 2, Deleted = 4, System = 8 }

        internal struct Entry
        {
            public int NameOffset;
            public ushort NameLength;
            public EntryFlags Flags;
            public int Parent;
            public long Size;
            public long Modified; // FILETIME UTC
        }

        // Folders whose contents go last in the ranking (answer 828A), and that a whole-drive duplicates scan leaves out.
        internal static readonly HashSet<string> SystemRootFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information",
            "Windows.old", "Recovery", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "MSOCache"
        };

        private readonly ReaderWriterLockSlim _lock = new ReaderWriterLockSlim(LockRecursionPolicy.NoRecursion);
        private Entry[] _entries = Array.Empty<Entry>();
        private char[] _pool = new char[1 << 16];
        private int _poolUsed;
        private int _poolWasted;

        public FileIndex(char drive, bool keepDeleted)
        {
            Drive = char.ToUpperInvariant(drive);
            KeepDeleted = keepDeleted;
        }

        public char Drive { get; }
        public bool KeepDeleted { get; }

        /// <summary>Entries that hold a name (files, folders and, if kept, deleted records).</summary>
        public int Count { get; private set; }

        /// <summary>Approximate bytes held (entries plus name pool), for the memory report (833A).</summary>
        public long MemoryBytes => (long)_entries.Length * 32 + (long)_pool.Length * 2;

        // ------------------------------------------------------------------ building

        /// <summary>Collects records from the MFT reader, then <see cref="Builder.Finish"/> merges and cleans up.</summary>
        public sealed class Builder
        {
            private readonly FileIndex _index;
            private readonly List<(long Base, string Name, long Parent, byte Ns, long Size)> _extensions =
                new List<(long, string, long, byte, long)>();
            private readonly byte[] _nameSpaces;

            public Builder(FileIndex index, long recordCount)
            {
                _index = index;
                index._entries = new Entry[Math.Max(recordCount, RootRecord + 1)];
                _nameSpaces = new byte[index._entries.Length];
            }

            public void Add(MftRecord r)
            {
                if (r.RecordNumber >= _index._entries.Length) return;
                if (r.BaseRecord != 0)
                {
                    if (r.InUse && (r.Name != null || r.Size >= 0))
                        _extensions.Add((r.BaseRecord, r.Name, r.ParentRecord, r.NameSpace, r.Size));
                    return;
                }
                bool deleted = !r.InUse;
                if (deleted && (!_index.KeepDeleted || r.Name == null)) return;

                ref Entry e = ref _index._entries[r.RecordNumber];
                e.Flags = EntryFlags.Used | (r.IsDirectory ? EntryFlags.Directory : 0) | (deleted ? EntryFlags.Deleted : 0);
                e.Parent = r.ParentRecord is >= 0 and <= int.MaxValue ? (int)r.ParentRecord : -1;
                e.Size = r.IsDirectory ? 0 : (r.Size >= 0 ? r.Size : Math.Max(0, r.FileNameSize));
                e.Modified = r.Modified != 0 ? r.Modified : r.FileNameModified;
                _nameSpaces[r.RecordNumber] = r.NameSpace;
                if (r.Name != null) _index.SetName(ref e, r.Name);
                else e.NameLength = 0;
            }

            public FileIndex Finish()
            {
                var entries = _index._entries;
                foreach (var x in _extensions)
                {
                    if (x.Base < 0 || x.Base >= entries.Length) continue;
                    ref Entry e = ref entries[x.Base];
                    if ((e.Flags & EntryFlags.Used) == 0 || (e.Flags & EntryFlags.Deleted) != 0) continue;
                    byte ns = _nameSpaces[x.Base];
                    if (x.Name != null && (e.NameLength == 0 || (ns == 2 && x.Ns != 2)))
                    {
                        _index.SetName(ref e, x.Name);
                        e.Parent = x.Parent is >= 0 and <= int.MaxValue ? (int)x.Parent : -1;
                        _nameSpaces[x.Base] = x.Ns;
                    }
                    if (x.Size >= 0 && (e.Flags & EntryFlags.Directory) == 0) e.Size = x.Size;
                }
                _index.CleanUp();
                return _index;
            }
        }

        /// <summary>For the folder walk (non-NTFS drives): adds one entry under a known parent, returns its number.</summary>
        internal int AddWalked(int parent, string name, bool isDirectory, long size, long modified)
        {
            int number = _nextWalk++;
            if (number >= _entries.Length) Array.Resize(ref _entries, _entries.Length * 2);
            ref Entry e = ref _entries[number];
            e.Flags = EntryFlags.Used | (isDirectory ? EntryFlags.Directory : 0);
            e.Parent = parent;
            e.Size = isDirectory ? 0 : size;
            e.Modified = modified;
            SetName(ref e, name);
            Count++;
            return number;
        }

        /// <summary>For the folder walk: makes the root entry.</summary>
        internal void InitWalk()
        {
            _entries = new Entry[1 << 14];
            ref Entry root = ref _entries[RootRecord];
            root.Flags = EntryFlags.Used | EntryFlags.Directory;
            root.Parent = RootRecord;
            Count = 0;
            _nextWalk = RootRecord + 1;
        }

        private int _nextWalk = RootRecord + 1;

        internal void FinishWalk() => MarkSystemFolders();

        private void CleanUp()
        {
            int count = 0;
            for (int i = 0; i < _entries.Length; i++)
            {
                ref Entry e = ref _entries[i];
                if ((e.Flags & EntryFlags.Used) == 0) continue;
                bool metafile = i < 24 && i != RootRecord;
                if (metafile || IsUnderExtend(e.Parent) || (e.NameLength == 0 && i != RootRecord))
                {
                    e.Flags = EntryFlags.None;
                    continue;
                }
                if (i != RootRecord) count++;
            }
            ref Entry root = ref _entries[RootRecord];
            root.Flags = EntryFlags.Used | EntryFlags.Directory;
            root.NameLength = 0;
            root.Parent = RootRecord;
            Count = count;
            MarkSystemFolders();
        }

        /// <summary>True when the folder is $Extend or lies anywhere below it. Follows Parent even through entries already cleared.</summary>
        private bool IsUnderExtend(int parent)
        {
            int guard = 0;
            for (int p = parent; p >= 0 && p < _entries.Length && p != RootRecord && guard++ < 512; p = _entries[p].Parent)
            {
                if (p == ExtendRecord) return true;
            }
            return false;
        }

        private void MarkSystemFolders()
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                ref Entry e = ref _entries[i];
                if ((e.Flags & (EntryFlags.Used | EntryFlags.Directory)) != (EntryFlags.Used | EntryFlags.Directory) || i == RootRecord) continue;
                var name = NameSpan(e);
                bool system = (e.Parent == RootRecord && SystemRootFolders.Contains(name.ToString()))
                              || name.Equals("AppData", StringComparison.OrdinalIgnoreCase);
                if (system) e.Flags |= EntryFlags.System;
                else e.Flags &= ~EntryFlags.System;
            }
        }

        private void SetName(ref Entry e, string name)
        {
            if (name.Length > ushort.MaxValue) name = name.Substring(0, ushort.MaxValue);
            if (_poolUsed + name.Length > _pool.Length)
            {
                int size = _pool.Length;
                while (size < _poolUsed + name.Length) size *= 2;
                Array.Resize(ref _pool, size);
            }
            name.AsSpan().CopyTo(_pool.AsSpan(_poolUsed));
            e.NameOffset = _poolUsed;
            e.NameLength = (ushort)name.Length;
            _poolUsed += name.Length;
        }

        private ReadOnlySpan<char> NameSpan(in Entry e) => _pool.AsSpan(e.NameOffset, e.NameLength);

        // ------------------------------------------------------------------ live updates (USN journal, desktop)

        /// <summary>A file was created, renamed or changed. Size and modified stay as they were when not known (-1 / 0).</summary>
        public void Upsert(long record, long parent, string name, bool isDirectory, long size, long modified)
        {
            if (record < 0 || record > int.MaxValue || string.IsNullOrEmpty(name)) return;
            _lock.EnterWriteLock();
            try
            {
                if (record >= _entries.Length)
                {
                    long size2 = Math.Max(record + 1, _entries.Length + _entries.Length / 8 + 1024);
                    Array.Resize(ref _entries, (int)Math.Min(size2, int.MaxValue));
                }
                ref Entry e = ref _entries[record];
                bool wasNew = (e.Flags & EntryFlags.Used) == 0 || (e.Flags & EntryFlags.Deleted) != 0;
                e.Flags = EntryFlags.Used | (isDirectory ? EntryFlags.Directory : 0);
                e.Parent = parent is >= 0 and <= int.MaxValue ? (int)parent : -1;
                if (!NameSpan(e).SequenceEqual(name.AsSpan()))
                {
                    _poolWasted += e.NameLength;
                    SetName(ref e, name);
                }
                if (isDirectory) e.Size = 0;
                else if (size >= 0) e.Size = size;
                if (modified != 0) e.Modified = modified;
                bool system = isDirectory && ((e.Parent == RootRecord && SystemRootFolders.Contains(name))
                                               || name.Equals("AppData", StringComparison.OrdinalIgnoreCase));
                if (system) e.Flags |= EntryFlags.System;
                if (IsUnderExtend(e.Parent)) Free(ref e);
                else if (wasNew) Count++;
                CompactPoolIfWasteful();
            }
            finally { _lock.ExitWriteLock(); }
        }

        /// <summary>Drops the entry and counts its name as waste in the pool.</summary>
        private void Free(ref Entry e)
        {
            _poolWasted += e.NameLength;
            e.NameOffset = 0;
            e.NameLength = 0;
            e.Flags = EntryFlags.None;
        }

        // The pool only grows as names are added: when over half of it is names nobody uses (and that is more than the
        // 64 K characters a pool starts with), it is rebuilt.
        private void CompactPoolIfWasteful()
        {
            if (_poolWasted <= _poolUsed / 2 || _poolWasted < 1 << 16) return;
            int live = 0;
            for (int i = 0; i < _entries.Length; i++)
                if ((_entries[i].Flags & EntryFlags.Used) != 0) live += _entries[i].NameLength;
            var pool = new char[Math.Max(1 << 16, live)];
            int used = 0;
            for (int i = 0; i < _entries.Length; i++)
            {
                ref Entry e = ref _entries[i];
                if ((e.Flags & EntryFlags.Used) == 0)
                {
                    e.NameOffset = 0; // no longer inside the new pool
                    e.NameLength = 0;
                    continue;
                }
                _pool.AsSpan(e.NameOffset, e.NameLength).CopyTo(pool.AsSpan(used));
                e.NameOffset = used;
                used += e.NameLength;
            }
            _pool = pool;
            _poolUsed = used;
            _poolWasted = 0;
        }

        public void Remove(long record)
        {
            if (record < 0 || record >= _entries.Length) return;
            _lock.EnterWriteLock();
            try
            {
                ref Entry e = ref _entries[record];
                if ((e.Flags & EntryFlags.Used) == 0 || (e.Flags & EntryFlags.Deleted) != 0) return;
                if (KeepDeleted) e.Flags |= EntryFlags.Deleted;
                else Free(ref e);
                Count--;
                CompactPoolIfWasteful();
            }
            finally { _lock.ExitWriteLock(); }
        }

        // ------------------------------------------------------------------ searching

        internal readonly struct Candidate
        {
            public Candidate(FileIndex index, int record, int rank, long modified)
            { Index = index; Record = record; Rank = rank; Modified = modified; }
            public FileIndex Index { get; }
            public int Record { get; }
            public int Rank { get; }
            public long Modified { get; }
        }

        internal List<Candidate> Match(QueryPlan plan, CancellationToken cancel)
        {
            _lock.EnterReadLock();
            try
            {
                var entries = _entries;
                var pool = _pool;
                var systemMemo = new byte[entries.Length]; // 0 unknown, 1 no, 2 yes
                var results = new List<Candidate>();
                const int Slice = 1 << 16;
                int slices = (entries.Length + Slice - 1) / Slice;

                Parallel.For(0, slices, new ParallelOptions { CancellationToken = cancel }, () => new List<Candidate>(),
                    (s, _, local) =>
                    {
                        int end = Math.Min(entries.Length, (s + 1) * Slice);
                        for (int i = s * Slice; i < end; i++)
                        {
                            ref Entry e = ref entries[i];
                            if ((e.Flags & EntryFlags.Used) == 0 || i == RootRecord) continue;
                            if ((e.Flags & EntryFlags.Deleted) != 0 && !plan.IncludeDeleted) continue;
                            bool dir = (e.Flags & EntryFlags.Directory) != 0;
                            if (dir && plan.FilesOnly) continue;
                            if (!dir && (e.Size < plan.MinSize || e.Size > plan.MaxSize)) continue;
                            if (plan.HasSizeFilter && dir) continue;
                            if (e.Modified < plan.ChangedAfter || e.Modified > plan.ChangedBefore) continue;
                            var name = new ReadOnlySpan<char>(pool, e.NameOffset, e.NameLength);
                            if (!plan.Matches(name)) continue;
                            int rank = plan.Rank(name);
                            if (IsUnderSystem(entries, i, systemMemo)) rank += 3;
                            local.Add(new Candidate(this, i, rank, e.Modified));
                        }
                        return local;
                    },
                    local => { lock (results) results.AddRange(local); });
                return results;
            }
            finally { _lock.ExitReadLock(); }
        }

        private static bool IsUnderSystem(Entry[] entries, int record, byte[] memo)
        {
            int p = entries[record].Parent;
            int guard = 0;
            var path = new List<int>(8);
            bool result = false;
            while (p >= 0 && p < entries.Length && p != RootRecord && guard++ < 512)
            {
                if (memo[p] != 0) { result = memo[p] == 2; break; }
                if ((entries[p].Flags & EntryFlags.System) != 0) { result = true; path.Add(p); break; }
                path.Add(p);
                p = entries[p].Parent;
            }
            byte mark = result ? (byte)2 : (byte)1;
            foreach (int q in path) memo[q] = mark;
            return result;
        }

        internal SearchHit Materialize(int record)
        {
            _lock.EnterReadLock();
            try
            {
                if (record < 0 || record >= _entries.Length) return null;
                Entry e = _entries[record];
                if ((e.Flags & EntryFlags.Used) == 0) return null;
                return new SearchHit
                {
                    Drive = Drive,
                    Name = NameSpan(e).ToString(),
                    Folder = FolderOf(e.Parent),
                    Size = e.Size,
                    ModifiedUtc = FileTimeToUtc(e.Modified),
                    IsDirectory = (e.Flags & EntryFlags.Directory) != 0,
                    IsDeleted = (e.Flags & EntryFlags.Deleted) != 0
                };
            }
            finally { _lock.ExitReadLock(); }
        }

        /// <summary>Full folder path of a record, for example "C:\Users\Ola". A broken chain starts with "C:\?".</summary>
        private string FolderOf(int parent)
        {
            var parts = new List<int>(16);
            int p = parent;
            int guard = 0;
            bool broken = false;
            while (p != RootRecord)
            {
                if (p < 0 || p >= _entries.Length || (_entries[p].Flags & EntryFlags.Used) == 0 || guard++ > 512)
                {
                    broken = true;
                    break;
                }
                parts.Add(p);
                p = _entries[p].Parent;
            }
            var sb = new StringBuilder();
            sb.Append(Drive).Append(':');
            if (broken) sb.Append("\\?");
            for (int i = parts.Count - 1; i >= 0; i--) sb.Append('\\').Append(NameSpan(_entries[parts[i]]));
            if (sb.Length == 2) sb.Append('\\');
            return sb.ToString();
        }

        internal static DateTime FileTimeToUtc(long fileTime)
        {
            if (fileTime <= 0 || fileTime > DateTime.MaxValue.ToFileTimeUtc()) return DateTime.MinValue;
            try { return DateTime.FromFileTimeUtc(fileTime); } catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }
    }
}
