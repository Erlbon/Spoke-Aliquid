// Spoke-Aliquid addition (23 Dec 2026): what Windows deleted permanently is not reported as moved to the Recycle Bin.
// The $I files are made up here; no test touches the real Recycle Bin.
using Aliquid.Engine;
using System;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Aliquid.Tests
{
    public sealed class RecycleBinTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "aliquid-bin-tests-" + Guid.NewGuid().ToString("N"));

        public RecycleBinTests() => Directory.CreateDirectory(_root);

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static byte[] Info(int version, string path, DateTime deleted)
        {
            byte[] text = Encoding.Unicode.GetBytes(path + "\0");
            if (version == 1) Array.Resize(ref text, 520);
            var head = BitConverter.GetBytes((long)version).Concat(BitConverter.GetBytes(5L)).Concat(BitConverter.GetBytes(deleted.ToFileTimeUtc()));
            if (version == 2) head = head.Concat(BitConverter.GetBytes(path.Length + 1));
            return head.Concat(text).ToArray();
        }

        private string NewFile(string name)
        {
            string file = Path.Combine(_root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "x");
            return file;
        }

        private static bool Delete(string path) { File.Delete(path); return true; }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void AnInfoFileGivesTheOriginalPathAndTime(int version)
        {
            var when = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
            Assert.True(RecycleBinContents.TryParse(Info(version, @"D:\Pictures\a.jpg", when), out string path, out DateTime deleted));
            Assert.Equal(@"D:\Pictures\a.jpg", path);
            Assert.Equal(when, deleted);
        }

        [Fact]
        public void ADamagedInfoFileIsRefused()
        {
            byte[] good = Info(2, @"D:\a.jpg", DateTime.UtcNow);
            Assert.False(RecycleBinContents.TryParse(good.Take(20).ToArray(), out _, out _));
            Assert.False(RecycleBinContents.TryParse(good.Take(32).ToArray(), out _, out _)); // the path is cut off
            Assert.False(RecycleBinContents.TryParse(new byte[64], out _, out _));
        }

        [Fact]
        public void OnlyWhatWasDeletedSinceThenIsRead()
        {
            DateTime since = DateTime.UtcNow.AddMinutes(-1);
            File.WriteAllBytes(Path.Combine(_root, "$INEW.jpg"), Info(2, @"D:\new.jpg", DateTime.UtcNow));
            File.WriteAllBytes(Path.Combine(_root, "$IOLD.jpg"), Info(2, @"D:\old.jpg", since.AddDays(-1)));
            File.WriteAllText(Path.Combine(_root, "$RNEW.jpg"), "the file itself");

            Assert.Equal(new[] { @"D:\new.jpg" }, RecycleBinContents.Read(_root, since));
            Assert.Null(RecycleBinContents.Read(Path.Combine(_root, "none"), since));
        }

        [Fact]
        public void TwoFilesWithOneNameAreToldApart()
        {
            Assert.Equal(new[] { false, true }, RecycleBinContents.Match(new[] { @"D:\a\x.jpg", @"D:\b\x.jpg" }, new[] { @"d:\B\x.jpg" }));
            Assert.Equal(new[] { true, false }, RecycleBinContents.Match(new[] { @"S:\x.jpg", @"S:\y.jpg" }, new[] { @"C:\sub\x.jpg" }));
        }

        [Fact]
        public void AFileThatIsGoneButNotInTheBinWasDeletedPermanently()
        {
            string small = NewFile("small.jpg"), big = NewFile("big.iso");

            var outcomes = RecycleBinMover.Remove(new[] { small, big }, hasBin: _ => true, recycle: Delete, binSince: (_, _) => new[] { small });

            Assert.All(outcomes, o => Assert.Null(o.LeftBecause));
            Assert.Equal(new[] { false, true }, outcomes.Select(o => o.DeletedPermanently));
        }

        [Fact]
        public void ABinThatCannotBeReadGivesNoFalseAlarm()
        {
            string file = NewFile("a.jpg");
            var outcome = Assert.Single(RecycleBinMover.Remove(new[] { file }, hasBin: _ => true, recycle: Delete, binSince: (_, _) => null));
            Assert.False(outcome.DeletedPermanently);
        }
    }
}
