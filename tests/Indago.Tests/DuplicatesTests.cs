// Spoke-Indago addition (16 Dec 2026, Roda cards 3290B 3294A 3295B 3296A): reading czkawka_cli's JSON, the command
// line it is given, where it looks, and the Recycle Bin rule. The JSON samples follow czkawka 12.0.2's serde types
// (DuplicateEntry, BrokenEntry, the empty-folder list).
using Indago.Engine;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Indago.Tests
{
    public sealed class DuplicatesTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "indago-dup-tests-" + Guid.NewGuid().ToString("N"));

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

            var outcome = Assert.Single(RecycleBinMover.Remove(new[] { file }, hasBin: _ => false, recycle: _ => handed = true));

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
            var outcome = Assert.Single(RecycleBinMover.Remove(new[] { file }, hasBin: _ => true, recycle: _ => true));

            Assert.Equal("Windows did not move it to the Recycle Bin", outcome.LeftBecause);
            Assert.NotEqual(0, RecycleBinMover.Flags & 0x40);    // FOF_ALLOWUNDO: to the Recycle Bin
            Assert.NotEqual(0, RecycleBinMover.Flags & 0x4000);  // FOF_WANTNUKEWARNING: Windows asks before it would destroy
            Assert.False(RecycleBinMover.HasRecycleBin(@"\\server\share\"));
        }
    }
}
