// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search.Tests/FolderAndCopyTests.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;

namespace Aliquid.Tests
{
    /// <summary>Folder walk and copy tests. Each test gets a fresh folder under the system temp path, removed afterwards.</summary>
    public sealed class FolderAndCopyTests : IDisposable
    {
        private readonly string _root;

        public FolderAndCopyTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "roda-search-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private string Make(string relative, string text = "x", DateTime? modifiedUtc = null)
        {
            string path = Path.Combine(_root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            if (modifiedUtc.HasValue) File.SetLastWriteTimeUtc(path, modifiedUtc.Value);
            return path;
        }

        [Fact]
        public void FolderWalkFindsFilesWithPathsAndSizes()
        {
            Make(@"stick\Photos\2025\beach.jpg", new string('a', 1000));
            Make(@"stick\notes.txt");
            var index = FolderWalker.Walk(Path.Combine(_root, "stick"), 'E');
            var engine = new SearchEngine(false, false);
            engine.AddReady(index, "exFAT");
            var hit = Assert.Single(engine.Search(new SearchQuery { Text = "beach" }).Hits);
            Assert.Equal(@"E:\Photos\2025", hit.Folder);
            Assert.Equal(1000, hit.Size);
            Assert.True(Assert.Single(engine.Search(new SearchQuery { Text = "2025" }).Hits).IsDirectory);
            Assert.Equal(4, index.Count);
        }

        [Fact]
        public void CopyKeepsDrivePathDatesAndWritesLog()
        {
            var when = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
            string src = Make(@"disk\Users\Ola\Tax\return.pdf", "pdf", when);
            var hit = new SearchHit { Drive = 'C', Name = "return.pdf", Folder = Path.GetDirectoryName(src), Size = 3 };
            var plan = CopyService.Plan(new[] { hit }, keepPath: true);
            string run = CopyService.NewRunFolder(Path.Combine(_root, "stick"), new DateTime(2026, 12, 3, 14, 12, 0));
            Assert.EndsWith(@"Found files\2026-12-03 14.12", run);
            var report = CopyService.Copy(plan, run);
            Assert.Equal(1, report.Copied);
            Assert.Empty(report.Failed);
            string copied = Path.Combine(run, CopyService.KeepPathRelative(src));
            Assert.Equal("pdf", File.ReadAllText(copied));
            Assert.Equal(when, File.GetLastWriteTimeUtc(copied));
            Assert.True(File.Exists(Path.Combine(run, "copy-log.txt")));
        }

        [Fact]
        public void SecondRunTheSameMinuteGetsItsOwnFolder()
        {
            var now = new DateTime(2026, 12, 3, 14, 12, 0);
            string first = CopyService.NewRunFolder(_root, now);
            Directory.CreateDirectory(first);
            Assert.Equal(first + " (2)", CopyService.NewRunFolder(_root, now));
        }

        [Fact]
        public void FolderCopyTakesEverythingBelowIt()
        {
            Make(@"disk\Pictures\a.jpg");
            Make(@"disk\Pictures\Summer\b.jpg");
            var folder = new SearchHit { Drive = 'C', Name = "Pictures", Folder = Path.Combine(_root, "disk"), IsDirectory = true };
            var plan = CopyService.Plan(new[] { folder }, keepPath: false);
            Assert.Equal(2, plan.Items.Count);
            var report = CopyService.Copy(plan, Path.Combine(_root, "out"));
            Assert.Equal(2, report.Copied);
            Assert.True(File.Exists(Path.Combine(_root, @"out\Pictures\Summer\b.jpg")));
        }

        [Fact]
        public void AJunctionInsideACopiedFolderIsNotFollowedButListed()
        {
            Make(@"disk\Pictures\a.jpg");
            Make(@"elsewhere\secret.txt");
            string link = Path.Combine(_root, @"disk\Pictures\Linked");
            using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.Combine(_root, "elsewhere")}\"")
                   { UseShellExecute = false, CreateNoWindow = true }))
            {
                mklink.WaitForExit();
                Assert.Equal(0, mklink.ExitCode);
            }
            var folder = new SearchHit { Drive = 'C', Name = "Pictures", Folder = Path.Combine(_root, "disk"), IsDirectory = true };

            var plan = CopyService.Plan(new[] { folder }, keepPath: false);
            var report = CopyService.Copy(plan, Path.Combine(_root, "out"));

            Assert.Equal(1, report.Copied);
            Assert.Equal(link, Assert.Single(report.Failed).Path);
            Assert.Contains("Linked", File.ReadAllText(report.LogPath));
        }

        [Fact]
        public void UnreadableFileIsSkippedAndListed()
        {
            string good = Make(@"disk\good.txt");
            string gone = Make(@"disk\gone.txt");
            var hits = new[] { good, gone }.Select(p => new SearchHit { Drive = 'C', Name = Path.GetFileName(p), Folder = Path.GetDirectoryName(p), Size = 1 });
            var plan = CopyService.Plan(hits, keepPath: false);
            File.Delete(gone); // vanishes (or cannot be read) between the search and the copy
            var report = CopyService.Copy(plan, Path.Combine(_root, "out"));
            Assert.Equal(1, report.Copied);
            Assert.Equal(gone, Assert.Single(report.Failed).Path);
            Assert.Contains("gone.txt", File.ReadAllText(report.LogPath));
        }

        [Fact]
        public void DeletedHitsAreNotCopied()
        {
            var plan = CopyService.Plan(new[] { new SearchHit { Drive = 'C', Name = "x", Folder = _root, IsDeleted = true } }, true);
            Assert.Empty(plan.Items);
        }

        [Fact]
        public void FlatNamesDoNotCollide()
        {
            string a = Make(@"one\same.txt"), b = Make(@"two\same.txt");
            var hits = new[] { a, b }.Select(p => new SearchHit { Drive = 'C', Name = "same.txt", Folder = Path.GetDirectoryName(p), Size = 1 });
            var plan = CopyService.Plan(hits, keepPath: false);
            Assert.Equal(new[] { "same.txt", "same (2).txt" }, plan.Items.Select(i => i.Relative));
        }
    }
}
