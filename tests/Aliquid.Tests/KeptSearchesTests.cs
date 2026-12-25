using Aliquid.Find;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Aliquid.Tests
{
    // Roda's card 4256A
    public class KeptSearchesTests : IDisposable
    {
        private readonly string _folder = Directory.CreateTempSubdirectory("aliquid-kept-").FullName;
        private string File => Path.Combine(_folder, "kept.json");

        public void Dispose() => Directory.Delete(_folder, true);

        [Fact]
        public void AKeptSearchComesBackAsItWasAndOneOfTheSameNameTakesItsPlace()
        {
            Assert.Empty(KeptSearches.Read(File));
            KeptSearches.Keep(File, new KeptSearch { Name = "Photos this week", Text = "*.jpg", Days = 7 });
            KeptSearches.Keep(File, new KeptSearch { Name = "Big files on D:", Drive = "D", MinSize = 1024L * 1024 * 1024 + 1 });
            KeptSearches.Keep(File, new KeptSearch { Name = "photos this WEEK", Text = "*.png", Days = 7 });

            var kept = KeptSearches.Read(File);

            Assert.Equal(new[] { "photos this WEEK", "Big files on D:" }, kept.Select(k => k.Name));
            Assert.Equal(("*.png", 7, "", (long?)null), (kept[0].Text, kept[0].Days, kept[0].Drive, kept[0].MinSize));
            Assert.Equal(("", 0, "D", (long?)(1024L * 1024 * 1024 + 1), (long?)null), (kept[1].Text, kept[1].Days, kept[1].Drive, kept[1].MinSize, kept[1].MaxSize));
            Assert.Equal(new[] { File }, Directory.GetFiles(_folder));
        }

        [Fact]
        public void ADamagedFileIsNotWrittenOver()
        {
            System.IO.File.WriteAllText(File, "[{ \"name\": \"Pho");

            Assert.Throws<JsonException>(() => KeptSearches.Keep(File, new KeptSearch { Name = "New" }));

            Assert.Equal("[{ \"name\": \"Pho", System.IO.File.ReadAllText(File));
        }
    }
}
