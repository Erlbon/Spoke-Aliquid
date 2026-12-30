using Aliquid.Engine;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;

namespace Aliquid.Tests
{
    /// <summary>
    /// Roda card 2825: the helper's protected copy. What can be tested without administrator rights: which files are
    /// copied, that a copy is checked, what counts as inside the folder, and who may write there.
    /// </summary>
    public class HelperPlaceTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "aliquid-helperplace-" + Guid.NewGuid().ToString("N"));

        public HelperPlaceTests() => Directory.CreateDirectory(_dir);
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

        private const string Deps = @"{
  ""targets"": {
    "".NETCoreApp,Version=v10.0/win-x64"": {
      ""RodaSearchHost/0.1.0"": { ""dependencies"": { ""Aliquid.Engine"": ""0.1.0"" }, ""runtime"": { ""RodaSearchHost.dll"": {} } },
      ""runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.1"": {
        ""runtime"": { ""System.Private.CoreLib.dll"": {}, ""System.Runtime.dll"": {} },
        ""native"": { ""coreclr.dll"": {}, ""hostfxr.dll"": {} }
      },
      ""Some.Package/1.0.0"": { ""runtime"": { ""lib/net10.0/Some.Package.dll"": {} } },
      ""Aliquid.Engine/0.1.0"": { ""runtime"": { ""Aliquid.Engine.dll"": {} } }
    }
  }
}";

        [Fact]
        public void FilesAreTheProgramAndEverythingItsDepsFileNames()
        {
            var files = HelperPlace.FilesFor(Deps);
            foreach (string name in new[]
            {
                "RodaSearchHost.exe", "RodaSearchHost.dll", "RodaSearchHost.deps.json", "RodaSearchHost.runtimeconfig.json",
                "System.Private.CoreLib.dll", "System.Runtime.dll", "coreclr.dll", "hostfxr.dll", "Some.Package.dll", "Aliquid.Engine.dll"
            })
            {
                Assert.Contains(name, files);
            }
            Assert.Equal(files.Count, files.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(files, f => Assert.Equal(f, Path.GetFileName(f)));
        }

        [Fact]
        public void TheBuiltHelpersOwnDepsFileNamesFilesThatAreAllThere()
        {
            // the real RodaSearchHost beside the tests: every file its deps.json names must exist, or the copy would fail
            var files = HelperPlace.FilesIn(AppContext.BaseDirectory);
            Assert.Contains("Aliquid.Engine.dll", files);
            Assert.Contains("coreclr.dll", files);
            Assert.All(files, f => Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, f)), f + " is missing"));
        }

        [Fact]
        public void ADepsFileWithoutTargetsIsRefused()
        {
            Assert.Throws<InvalidDataException>(() => HelperPlace.FilesFor("{}"));
        }

        [Fact]
        public void CopyCheckedCopiesEveryFileAndSaysWhenOneIsMissing()
        {
            string from = Directory.CreateDirectory(Path.Combine(_dir, "from")).FullName;
            string to = Directory.CreateDirectory(Path.Combine(_dir, "to")).FullName;
            File.WriteAllText(Path.Combine(from, "a.dll"), "one");
            File.WriteAllText(Path.Combine(from, "b.dll"), "two");

            Assert.Null(HelperPlace.CopyChecked(from, to, new[] { "a.dll", "b.dll" }));
            Assert.Equal("one", File.ReadAllText(Path.Combine(to, "a.dll")));
            Assert.Equal("two", File.ReadAllText(Path.Combine(to, "b.dll")));

            Assert.Equal("missing: c.dll", HelperPlace.CopyChecked(from, to, new[] { "a.dll", "c.dll" }));
        }

        // on harmless programs in place of schtasks and ping, so the task of the PC the test runs on is left alone
        [Fact]
        public void TurningOffTakesTheFolderAwayAndNothingBesideIt()
        {
            string system = Path.Combine(_dir, "system"), folder = Path.Combine(_dir, "Program Files", "Roda", "SearchHost");
            Directory.CreateDirectory(system);
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(Path.Combine(_dir, "Program Files", "Roda", "Sincere"));
            File.WriteAllText(Path.Combine(folder, "RodaSearchHost.exe"), "");
            foreach (string name in new[] { "schtasks.exe", "ping.exe" }) File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), Path.Combine(system, name));

            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), HostControl.RemoveCommand(system, folder)) { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit();
            Assert.Equal(new[] { Path.Combine(_dir, "Program Files", "Roda", "Sincere") }, Directory.GetDirectories(Path.Combine(_dir, "Program Files", "Roda")));
        }

        [Fact]
        public void SameAsSeesAChangedOrMissingFile()
        {
            string from = Directory.CreateDirectory(Path.Combine(_dir, "from")).FullName;
            string to = Directory.CreateDirectory(Path.Combine(_dir, "to")).FullName;
            File.WriteAllText(Path.Combine(from, "RodaSearchHost.deps.json"), Deps);
            var files = HelperPlace.AllFilesIn(from);   // the deps files and the launcher
            foreach (string name in files.Where(f => f != "RodaSearchHost.deps.json")) File.WriteAllText(Path.Combine(from, name), name);
            Assert.Null(HelperPlace.CopyChecked(from, to, files));
            Assert.True(HelperPlace.SameAs(from, to));

            string launcher = Path.Combine(to, HelperPlace.LauncherName);   // the launcher is part of the protected set
            File.Delete(launcher);
            Assert.False(HelperPlace.SameAs(from, to));
            File.WriteAllText(launcher, HelperPlace.LauncherName);
            Assert.True(HelperPlace.SameAs(from, to));

            File.WriteAllText(Path.Combine(from, "Aliquid.Engine.dll"), "Aliquid.Engine.dlL"); // same length, other content
            Assert.False(HelperPlace.SameAs(from, to));

            File.WriteAllText(Path.Combine(from, "Aliquid.Engine.dll"), "Aliquid.Engine.dll");
            File.Delete(Path.Combine(to, "coreclr.dll"));
            Assert.False(HelperPlace.SameAs(from, to));
            Assert.False(HelperPlace.SameAs(Path.Combine(_dir, "nowhere"), to));
        }

        [Theory]
        [InlineData(@"C:\Program Files\Roda\SearchHost\RodaSearchHost.exe", true)]
        [InlineData(@"""C:\Program Files\Roda\SearchHost\RodaSearchHost.exe""", true)]
        [InlineData(@"c:\program files\roda\searchhost", true)]
        [InlineData(@"C:\Program Files\Roda\SearchHost2\RodaSearchHost.exe", false)]
        [InlineData(@"C:\Program Files\Roda\SearchHost\..\Elsewhere\RodaSearchHost.exe", false)]
        [InlineData(@"C:\Users\someone\AppData\Local\Programs\Roda\RodaSearchHost.exe", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsInside(string path, bool inside)
        {
            Assert.Equal(inside, HelperPlace.IsInside(path, @"C:\Program Files\Roda\SearchHost"));
        }

        private static readonly SecurityIdentifier Admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier LocalSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier Someone = new SecurityIdentifier("S-1-5-21-1-2-3-1001");

        [Fact]
        public void OnlyAdministratorsAndSystemMayOwnOrWrite()
        {
            var locked = new[]
            {
                (LocalSystem, (int)FileSystemRights.FullControl, true),
                (Admins, (int)FileSystemRights.FullControl, true),
                (Users, (int)FileSystemRights.ReadAndExecute, true),
            };
            Assert.Null(HelperPlace.AccessProblem(Admins, locked));
            Assert.Null(HelperPlace.AccessProblem(LocalSystem, locked));

            Assert.NotNull(HelperPlace.AccessProblem(Someone, locked));                                   // the owner can change the rules
            Assert.NotNull(HelperPlace.AccessProblem(null, locked));
            Assert.NotNull(HelperPlace.AccessProblem(Admins, locked.Append((Users, (int)FileSystemRights.Modify, true))));
            Assert.NotNull(HelperPlace.AccessProblem(Admins, locked.Append((Someone, (int)FileSystemRights.WriteData, true))));
            Assert.NotNull(HelperPlace.AccessProblem(Admins, locked.Append((Someone, (int)FileSystemRights.Delete, true))));
            Assert.NotNull(HelperPlace.AccessProblem(Admins, locked.Append((Someone, (int)FileSystemRights.ChangePermissions, true))));
            Assert.NotNull(HelperPlace.AccessProblem(Admins, locked.Append((Someone, 0x10000000, true)))); // GENERIC_ALL
            Assert.Null(HelperPlace.AccessProblem(Admins, locked.Append((Someone, (int)FileSystemRights.Modify, false)))); // a deny
            Assert.Null(HelperPlace.AccessProblem(Admins, locked.Append((Someone, (int)FileSystemRights.ReadAndExecute, true))));
        }
    }
}
