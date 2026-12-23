// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search.Tests/EngineTests.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
using Aliquid.Engine.Ntfs;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using static Aliquid.Tests.FakeNtfs;

namespace Aliquid.Tests
{
    public class EngineTests
    {
        private const long MB = 1024 * 1024;

        /// <summary>The made-up C: used by most tests.</summary>
        internal static byte[] SampleVolume(bool tearOne = true)
        {
            var v = new FakeNtfs()
                .Add(5, R(true, true).Si(Time(2020, 1, 1)).Fn(5, ".", 3))
                .Add(11, R(true, true).Si(Time(2020, 1, 1)).Fn(5, "$Extend", 3))
                .Add(24, R(true, true).Si(Time(2025, 1, 1)).Fn(5, "Users", 3))
                .Add(25, R(true, true).Si(Time(2025, 1, 1)).Fn(24, "Ola", 3))
                // The 8.3 name comes first in the record; the long name must win.
                .Add(26, R(true, false).Si(Time(2026, 4, 14)).Fn(25, "TAXRET~1.PDF", 2).Fn(25, "Tax return 2025.pdf", 1)
                        .DataNonResident(new byte[] { 0x01, 0x80, 0x00 }, 1_234_567).NamedData("Zone.Identifier", 26))
                .Add(27, R(true, false).Si(Time(2026, 3, 2)).Fn(25, "tax 2025 receipts.xlsx", 3).DataResident(300))
                .Add(28, R(true, true).Si(Time(2025, 1, 1)).Fn(5, "Windows", 3))
                .Add(29, R(true, false).Si(Time(2026, 11, 30)).Fn(28, "tax2025.dll", 3).DataResident(10))
                .Add(30, R(false, false).Si(Time(2026, 11, 30)).Fn(25, "Thesis final (2).docx", 3).DataResident(50))
                .Add(31, R(true, false).Si(Time(2026, 1, 1)).Fn(11, "$UsnJrnl", 3).DataResident(8))
                .Add(32, R(true, false).Si(Time(2026, 6, 1)).Fn(25, "big.iso", 3).AttributeList())
                .Add(40, R(true, false, baseRecord: 32).DataNonResident(new byte[] { 0x01, 0x10, 0x00 }, 5L * 1024 * MB))
                .Add(33, R(true, false).Si(Time(2024, 1, 1)).Fn(25, "tax 2025.txt", 3).DataResident(5))
                .Add(34, R(true, true).Si(Time(2025, 1, 1)).Fn(25, "AppData", 3))
                .Add(35, R(true, false).Si(Time(2026, 12, 1)).Fn(34, "tax 2025 cache.tmp", 3).DataResident(1))
                .Add(36, R(true, false).Si(Time(2026, 12, 1)).Fn(25, "torn.txt", 3).DataResident(1))
                .Add(41, R(true, true).Si(Time(2020, 1, 1)).Fn(11, "$TxfLog", 3))
                .Add(42, R(true, false).Si(Time(2020, 1, 1)).Fn(41, "$TxfLog.blf", 3).DataResident(8))
                .Add(50, R(true, false).Si(Time(2026, 5, 5)).Fn(25, "second fragment.txt", 3).DataResident(7));
            if (tearOne) v.Tear(36);
            return v.Image();
        }

        internal static FileIndex Load(byte[] image, bool keepDeleted = false)
        {
            var reader = new MftReader(new MemoryVolumeSource(image));
            reader.Open();
            var index = new FileIndex('C', keepDeleted);
            var builder = new FileIndex.Builder(index, reader.RecordCount);
            reader.ReadAll(builder.Add);
            return builder.Finish();
        }

        private static SearchEngine Engine(bool keepDeleted = false)
        {
            var e = new SearchEngine(keepDeleted, followJournal: false);
            e.AddReady(Load(SampleVolume(), keepDeleted));
            return e;
        }

        private static List<SearchHit> Find(SearchEngine e, string text, Action<SearchQuery> more = null)
        {
            var q = new SearchQuery { Text = text };
            more?.Invoke(q);
            return e.Search(q).Hits;
        }

        [Fact]
        public void BootSectorIsRead()
        {
            var reader = new MftReader(new MemoryVolumeSource(SampleVolume()));
            reader.Open();
            Assert.Equal(512, reader.Boot.BytesPerSector);
            Assert.Equal(4096, reader.Boot.ClusterSize);
            Assert.Equal(1024, reader.Boot.RecordSize);
            Assert.Equal(4, reader.Boot.MftLcn);
            Assert.Equal(Records, reader.RecordCount);
        }

        [Fact]
        public void NotNtfsIsRefused()
        {
            var reader = new MftReader(new MemoryVolumeSource(new byte[64 * 1024]));
            Assert.Throws<InvalidDataException>(() => reader.Open());
        }

        [Fact]
        public void DataRunsDecodeWithNegativeAndSparseRuns()
        {
            // 16 clusters at 256, 8 clusters at 256-16 = 240, then 4 sparse clusters.
            var runs = MftRecordParser.DecodeRuns(new byte[] { 0x21, 0x10, 0x00, 0x01, 0x11, 0x08, 0xF0, 0x01, 0x04, 0x00 });
            Assert.Equal(3, runs.Count);
            Assert.Equal((256L, 16L), (runs[0].Lcn, runs[0].Length));
            Assert.Equal((240L, 8L), (runs[1].Lcn, runs[1].Length));
            Assert.Equal((-1L, 4L), (runs[2].Lcn, runs[2].Length));
        }

        [Fact]
        public void TornRecordIsSkipped()
        {
            var e = Engine();
            Assert.Empty(Find(e, "torn"));
        }

        [Fact]
        public void RecordsInTheSecondFragmentAreRead()
        {
            var hit = Assert.Single(Find(Engine(), "fragment"));
            Assert.Equal(@"C:\Users\Ola\second fragment.txt", hit.FullPath);
        }

        [Fact]
        public void LongNameWinsOverDosName()
        {
            var e = Engine();
            Assert.Empty(Find(e, "TAXRET~1"));
            var hit = Assert.Single(Find(e, "return"));
            Assert.Equal("Tax return 2025.pdf", hit.Name);
            Assert.Equal(@"C:\Users\Ola", hit.Folder);
        }

        [Fact]
        public void SizesComeFromTheUnnamedDataStream()
        {
            var e = Engine();
            Assert.Equal(1_234_567, Find(e, "return").Single().Size);   // non-resident, named stream ignored
            Assert.Equal(300, Find(e, "receipts").Single().Size);        // resident
            Assert.Equal(5L * 1024 * MB, Find(e, "big.iso").Single().Size); // from the extension record
        }

        [Fact]
        public void DatesComeFromStandardInformation()
        {
            var hit = Find(Engine(), "return").Single();
            Assert.Equal(new DateTime(2026, 4, 14, 12, 0, 0, DateTimeKind.Utc), hit.ModifiedUtc);
        }

        [Fact]
        public void NtfsOwnFilesAreHidden()
        {
            var e = Engine();
            Assert.Empty(Find(e, "$MFT"));
            Assert.Empty(Find(e, "UsnJrnl"));
            Assert.Empty(Find(e, "Extend"));
            Assert.Empty(Find(e, "Txf"));   // a folder below $Extend and the file in it
        }

        [Fact]
        public void ARecordOnADiskWith4096ByteSectorsIsReadWhole()
        {
            // the name runs across the 512-byte mark of the record, where NTFS keeps its update-sequence check
            string longName = new string('n', 150) + ".txt";
            var volume = new FakeNtfs(sector: 4096, recordSize: 4096)
                .Add(5, R(true, true).Si(Time(2020, 1, 1)).Fn(5, ".", 3))
                .Add(24, R(true, true).Si(Time(2025, 1, 1)).Fn(5, "Users", 3))
                .Add(26, R(true, false).Si(Time(2026, 4, 14)).Fn(24, longName, 3).DataResident(10))
                .Image();

            var reader = new MftReader(new MemoryVolumeSource(volume));
            reader.Open();
            Assert.Equal(4096, reader.Boot.BytesPerSector);
            Assert.Equal(4096, reader.Boot.RecordSize);

            var e = new SearchEngine(false, false);
            e.AddReady(Load(volume));
            var hit = Assert.Single(Find(e, "nnnn"));
            Assert.Equal(longName, hit.Name);
            Assert.Equal(@"C:\Users", hit.Folder);
        }

        [Fact]
        public void ThePoolOfNamesDoesNotGrowForEverWhileFilesComeAndGo()
        {
            var index = Load(SampleVolume());
            index.Upsert(61, 25, "survivor.txt", false, 1, 1);
            long before = index.MemoryBytes;
            string pad = new string('x', 40);
            for (int i = 0; i < 100_000; i++)
            {
                index.Upsert(60, 25, $"build {i} {pad}.obj", false, 1, 1);
                if (i % 2 == 0) index.Remove(60);
            }

            Assert.True(index.MemoryBytes < before + MB, $"the index grew from {before} to {index.MemoryBytes} bytes");
            var e = new SearchEngine(false, false);
            e.AddReady(index);
            Assert.Equal(@"C:\Users\Ola\survivor.txt", Assert.Single(Find(e, "survivor")).FullPath);
            Assert.Equal("Tax return 2025.pdf", Assert.Single(Find(e, "*.pdf")).Name);
            Assert.Equal("build 99999 " + pad + ".obj", Assert.Single(Find(e, "build 99999")).Name);
        }

        [Fact]
        public void DeletedFilesOnlyWhenKeptAndAskedFor()
        {
            Assert.Empty(Find(Engine(), "Thesis", q => q.IncludeDeleted = true));
            var pe = Engine(keepDeleted: true);
            Assert.Empty(Find(pe, "Thesis"));
            var hit = Assert.Single(Find(pe, "Thesis", q => q.IncludeDeleted = true));
            Assert.True(hit.IsDeleted);
            Assert.Equal(@"C:\Users\Ola", hit.Folder);
        }

        [Fact]
        public void WordsMatchInAnyOrderAndCase()
        {
            var names = Find(Engine(), "2025 TAX").Select(h => h.Name).ToList();
            Assert.Contains("Tax return 2025.pdf", names);
            Assert.Contains("tax 2025 receipts.xlsx", names);
            Assert.DoesNotContain("big.iso", names);
        }

        [Fact]
        public void RankingPutsExactThenStartThenSystemLast()
        {
            var names = Find(Engine(), "tax 2025").Select(h => h.Name).ToList();
            Assert.Equal(new[]
            {
                "tax 2025.txt",             // exact name without extension
                "Tax return 2025.pdf",      // starts with "tax", changed 14.04.2026
                "tax 2025 receipts.xlsx",   // starts with "tax", changed 02.03.2026
                "tax 2025 cache.tmp",       // under AppData: last, newest first
                "tax2025.dll"               // under Windows
            }, names);
        }

        [Fact]
        public void WildcardsMatchTheWholeName()
        {
            var e = Engine();
            Assert.Equal("Tax return 2025.pdf", Assert.Single(Find(e, "*.pdf")).Name);
            Assert.Equal("big.iso", Assert.Single(Find(e, "b?g.*")).Name);
            Assert.Empty(Find(e, "tax*.dl"));
        }

        [Fact]
        public void SizeAndDateFilters()
        {
            var e = Engine();
            var big = Find(e, "", q => q.MinSize = MB).Select(h => h.Name).ToList();
            Assert.Equal(new[] { "big.iso", "Tax return 2025.pdf" }, big);
            var recent = Find(e, "tax", q => q.ChangedAfterUtc = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc)).Select(h => h.Name);
            Assert.DoesNotContain("tax 2025 receipts.xlsx", recent);
            Assert.Contains("Tax return 2025.pdf", recent);
        }

        [Fact]
        public void EmptyQueryFindsNothing()
        {
            Assert.Empty(Find(Engine(), "   "));
        }

        [Fact]
        public void FoldersAreFoundAndFilesOnlyDropsThem()
        {
            var e = Engine();
            var ola = Assert.Single(Find(e, "Ola"));
            Assert.True(ola.IsDirectory);
            Assert.Equal(@"C:\Users", ola.Folder);
            Assert.Empty(Find(e, "Ola", q => q.FilesOnly = true));
        }

        [Fact]
        public void AccessFilterDropsWholeFolders()
        {
            var e = Engine();
            var r = e.Search(new SearchQuery { Text = "tax" }, folder => !folder.StartsWith(@"C:\Windows", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(r.Hits, h => h.Name == "tax2025.dll");
            Assert.Equal(5, r.TotalMatches); // counted before the filter
        }

        [Fact]
        public void MaxResultsCapsTheList()
        {
            var r = Engine().Search(new SearchQuery { Text = "tax", MaxResults = 2 });
            Assert.Equal(2, r.Hits.Count);
            Assert.True(r.TotalMatches > 2);
        }

        [Fact]
        public void JournalStyleUpdatesApply()
        {
            var index = Load(SampleVolume());
            var e = new SearchEngine(false, false);
            e.AddReady(index);
            index.Upsert(60, 25, "new notes.txt", false, 42, Time(2026, 12, 3));
            Assert.Equal(42, Assert.Single(Find(e, "new notes")).Size);
            index.Upsert(60, 24, "renamed notes.txt", false, -1, 0); // rename and move, size unknown: kept
            var hit = Assert.Single(Find(e, "notes"));
            Assert.Equal(@"C:\Users\renamed notes.txt", hit.FullPath);
            Assert.Equal(42, hit.Size);
            index.Remove(60);
            Assert.Empty(Find(e, "notes"));
            index.Upsert(5000, 25, "far record.txt", false, 1, 1); // beyond the table read at logon: the table grows
            Assert.Single(Find(e, "far record"));
        }

        [Fact]
        public void MemoryIsReported()
        {
            var index = Load(SampleVolume());
            Assert.True(index.MemoryBytes > 0);
            Assert.Equal(11, index.Count); // Users Ola pdf xlsx Windows dll iso txt AppData tmp fragment
        }
    }
}
