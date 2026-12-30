// Spoke-Aliquid addition (16 Dec 2026, Roda cards 3290B 3294A 3295B 3296A): reading czkawka_cli's JSON, the command
// line it is given, where it looks, and the Recycle Bin rule. The JSON samples follow czkawka 12.0.2's serde types
// (DuplicateEntry, BrokenEntry, the empty-folder list).
using Aliquid.Engine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Aliquid.Tests
{
    public sealed class DuplicatesTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "aliquid-dup-tests-" + Guid.NewGuid().ToString("N"));

        public DuplicatesTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        [Fact]
        public void DuplicatesComeBiggestFirstWithTheOldestCopyFirst()
        {
            const string json = """
                {"4100":[[{"path":"C:\\Users\\a\\Downloads\\IMG_2041.jpg","modified_date":1705000000,"size":4100,"hash":"ab"},
                          {"path":"C:\\Users\\a\\Pictures\\IMG_2041.jpg","modified_date":1559520000,"size":4100,"hash":"ab"}]],
                 "90000":[[{"path":"C:\\Users\\a\\film.mp4","modified_date":1600000000,"size":90000,"hash":"cd"},
                           {"path":"C:\\Users\\a\\Desktop\\film.mp4","modified_date":1700000000,"size":90000,"hash":"cd"}],
                          [{"path":"C:\\Users\\a\\lonely.bin","modified_date":1600000000,"size":90000,"hash":"ef"}]]}
                """;
            var groups = Czkawka.Read(Finder.Duplicates, json).Groups;

            Assert.Equal(2, groups.Count);                       // a group of one is not a duplicate
            Assert.Equal(90000, groups[0][0].Size);
            Assert.Equal(@"C:\Users\a\Pictures\IMG_2041.jpg", groups[1][0].Path);   // 2019 before 2024: the oldest stays unticked
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1559520000).LocalDateTime, groups[1][0].Modified);
        }

        [Fact]
        public void EmptyFoldersAndBrokenFilesAreRead()
        {
            var empty = Czkawka.Read(Finder.EmptyFolders, """["C:\\Users\\a\\old","C:\\Users\\a\\old2"]""").EmptyFolders;
            Assert.Equal(new[] { @"C:\Users\a\old", @"C:\Users\a\old2" }, empty);

            var broken = Czkawka.Read(Finder.BrokenFiles, """
                [{"path":"C:\\Users\\a\\scan.pdf","modified_date":1700000000,"size":12,"errors":{"Pdf":"Invalid file header","Image":null}}]
                """).Broken;
            Assert.Equal(@"C:\Users\a\scan.pdf", Assert.Single(broken).File.Path);
            Assert.Equal("Invalid file header", broken[0].Reason);
        }

        [Fact]
        public void AChangedJsonFieldIsReportedAsOneKindOfError()
        {
            Assert.Throws<InvalidDataException>(() => Czkawka.Read(Finder.Duplicates, """{"10":[[{"path":"C:\\a","size":10,"modified":1},{"path":"C:\\b","size":10,"modified":1}]]}"""));
            Assert.Throws<InvalidDataException>(() => Czkawka.Read(Finder.BrokenFiles, """[{"path":"C:\\a","modified_date":1,"size":1}]"""));
        }

        [Fact]
        public void AGroupWithEveryCopyTickedKeepsItsOldest()
        {
            var everyCopy = new[] { new Copy(true), new Copy(true), new Copy(true) };
            var oldestKept = new[] { new Copy(false), new Copy(true) };

            int kept = DuplicateGroups.KeepOldest(new[] { everyCopy, oldestKept }, c => c.Ticked, c => c.Ticked = false);

            Assert.Equal(1, kept);
            Assert.Equal(new[] { false, true, true }, everyCopy.Select(c => c.Ticked));
            Assert.Equal(new[] { false, true }, oldestKept.Select(c => c.Ticked));
        }

        private sealed class Copy
        {
            public Copy(bool ticked) => Ticked = ticked;
            public bool Ticked { get; set; }
        }

        [Fact]
        public void TwoPathsToTheSameFileAreNotOfferedAsCopies()
        {
            var id = new System.Collections.Generic.Dictionary<string, string>
            {
                ["p1"] = "same", ["p2"] = "same",                   // one physical file reached by two paths
                ["m1"] = "same", ["m2"] = "same", ["m3"] = "other", // same file twice, plus a genuinely separate copy
                ["r1"] = "one", ["r2"] = "two",                     // two separate files
            };
            var merged = DuplicateGroups.MergeSameFile(
                new[] { Group("p1", "p2"), Group("m1", "m2", "m3"), Group("r1", "r2") }, p => id[p]);

            Assert.Equal(2, merged.Count);                                    // the one-file-twice group is gone
            Assert.Equal(new[] { "m1", "m3" }, merged[0].Select(f => f.Path)); // mixed: one row per physical file, oldest first
            Assert.Equal(new[] { "r1", "r2" }, merged[1].Select(f => f.Path)); // two separate files stay
        }

        [Fact]
        public void WhenAFileCannotBeOpenedTheSpellingStillMergesRepeats()
        {
            var merged = DuplicateGroups.MergeSameFile(
                new[] { Group(@"C:\x\f", @"C:\x\f"), Group(@"C:\x\f", @"C:\y\f") }, _ => null);

            Assert.Equal(@"C:\y\f", Assert.Single(merged)[1].Path);   // identical spellings collapse; distinct ones remain a pair
        }

        // oldest first, matching Czkawka.Read's order
        private static IReadOnlyList<FoundFile> Group(params string[] paths) =>
            paths.Select((p, i) => new FoundFile(p, 10, DateTime.UnixEpoch.AddMinutes(i))).ToList();

        [Fact]
        public void TheFileIdTellsAHardLinkFromASeparateCopy()
        {
            string original = Path.Combine(_root, "photo.jpg");
            string separate = Path.Combine(_root, "photo-copy.jpg");
            File.WriteAllText(original, "same bytes");
            File.WriteAllText(separate, "same bytes");
            string link = Path.Combine(_root, "photo-link.jpg");
            if (!CreateHardLinkW(link, original, IntPtr.Zero)) throw new IOException("could not make a hard link to test with");

            Assert.Equal(FileIdentity.Of(original), FileIdentity.Of(link));      // same underlying file
            Assert.NotEqual(FileIdentity.Of(original), FileIdentity.Of(separate)); // a real copy differs
            Assert.Null(FileIdentity.Of(Path.Combine(_root, "not-there.jpg")));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLinkW(string link, string target, IntPtr attributes);

        private string FakeCzkawka(params string[] lines)
        {
            string path = Path.Combine(_root, "czkawka_cli.cmd");
            File.WriteAllText(path, string.Join(Environment.NewLine, new[] { "@echo off" }.Concat(lines)));
            return path;
        }

        [Fact]
        public async Task CzkawkaFailingIsReportedWithItsOwnWords()
        {
            string exe = FakeCzkawka("echo boom 1>&2", "exit /b 3");

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Czkawka.RunAsync(exe, Finder.Duplicates, new[] { _root }, Array.Empty<string>(), Path.Combine(_root, "work"), CancellationToken.None));

            Assert.Contains("code 3", error.Message);
            Assert.Contains("boom", error.Message);
        }

        [Fact]
        public async Task StoppingALookKillsCzkawka()
        {
            string held = Path.Combine(_root, "held.txt");
            string exe = FakeCzkawka("ping -n 60 127.0.0.1 > \"" + held + "\"");   // ping keeps held.txt open while it runs
            using var stop = new CancellationTokenSource();
            var look = Czkawka.RunAsync(exe, Finder.Duplicates, new[] { _root }, Array.Empty<string>(), Path.Combine(_root, "work"), stop.Token);
            for (int i = 0; i < 100 && !File.Exists(held); i++) await Task.Delay(50);
            Assert.True(File.Exists(held), "the fake czkawka did not start");

            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => look);

            bool freed = false;
            for (int i = 0; i < 60 && !freed; i++)
            {
                try { File.Delete(held); freed = true; }
                catch (IOException) { await Task.Delay(50); }
            }
            Assert.True(freed, "czkawka is still running after Stop");
        }

        [Fact]
        public void CzkawkaIsNeverAskedToDelete()
        {
            var args = Czkawka.Arguments(Finder.Duplicates, new[] { @"C:\A", @"D:\" }, new[] { @"D:\Windows" }, @"C:\w\out.json");

            Assert.Equal("dup", args[0]);
            Assert.Equal(new[] { "--directories", @"C:\A", "--directories", @"D:\", "--excluded-directories", @"D:\Windows" }, args.Skip(1).Take(6));
            Assert.DoesNotContain(args, a => a is "-D" or "--delete-method" or "--delete-files" or "-y" or "--move-to-trash");
        }

        [Fact]
        public void FromAFullDriveItLooksInYourFoldersThereOrTheDriveWithoutWindows()
        {
            var mine = new[] { @"C:\Users\a\Documents", @"D:\Pictures" };

            Assert.Equal(mine, DuplicateFolders.Choose(mine, null));
            Assert.Equal(new[] { @"D:\Pictures" }, DuplicateFolders.Choose(mine, @"D:\"));
            var whole = DuplicateFolders.Choose(mine, @"E:\");
            Assert.Equal(new[] { @"E:\" }, whole);
            Assert.Contains(@"E:\Windows", DuplicateFolders.LeaveOut(whole));
            Assert.Contains(@"E:\Program Files", DuplicateFolders.LeaveOut(whole));
            Assert.Contains(@"E:\Windows.old", DuplicateFolders.LeaveOut(whole));
            Assert.Empty(DuplicateFolders.LeaveOut(mine));
        }

        [Fact]
        public void AFileOnADriveWithoutARecycleBinIsNeverHandedToWindows()
        {
            string file = Path.Combine(_root, "copy.jpg");
            File.WriteAllText(file, "x");
            bool handed = false;

            var outcome = Assert.Single(RecycleBinMover.Remove(new[] { file }, hasBin: _ => false, recycle: _ => handed = true, binSince: (_, _) => null));

            Assert.False(handed);
            Assert.True(File.Exists(file));
            Assert.Equal("this drive has no Recycle Bin", outcome.LeftBecause);
        }

        [Fact]
        public void WindowsIsAskedToRecycleAndAFileStillThereIsReported()
        {
            string file = Path.Combine(_root, "copy.jpg");
            File.WriteAllText(file, "x");

            // Windows said yes but the file is still there (a "no" to its own question, say): reported, not counted as gone
            var outcome = Assert.Single(RecycleBinMover.Remove(new[] { file }, hasBin: _ => true, recycle: _ => true, binSince: (_, _) => null));

            Assert.Equal("Windows did not move it to the Recycle Bin", outcome.LeftBecause);
            Assert.NotEqual(0, RecycleBinMover.Flags & 0x40);    // FOF_ALLOWUNDO: to the Recycle Bin
            Assert.NotEqual(0, RecycleBinMover.Flags & 0x4000);  // FOF_WANTNUKEWARNING: Windows asks before it would destroy
            Assert.False(RecycleBinMover.HasRecycleBin(@"\\server\share\"));
        }
    }
}
