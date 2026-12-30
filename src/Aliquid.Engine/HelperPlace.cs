using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;

namespace Aliquid.Engine
{
    /// <summary>
    /// Where the desktop helper runs from (Roda card 2825, 12 Dec 2026). The sign-in task starts the helper with the
    /// user's highest rights and no prompt, so the program it starts, and everything that program loads, must sit where
    /// only administrators can write: otherwise any program of the user's could swap a file and be run as administrator
    /// at the next sign-in. Roda's own folder is the user's, so the helper is copied out of it, by the step that already
    /// asks for administrator rights, to <c>%ProgramFiles%\Roda\SearchHost</c>, and the task points there.
    /// </summary>
    public static class HelperPlace
    {
        private const string HostName = "RodaSearchHost";

        /// <summary>%ProgramFiles%\Roda: made by the helper, written only by administrators and SYSTEM.</summary>
        public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roda");

        /// <summary>The helper's own folder: the program, its libraries and the .NET runtime it loads.</summary>
        public static string Folder => Path.Combine(Root, "SearchHost");

        public static string ExePath => Path.Combine(Folder, HostControl.HostExeName);

        /// <summary>The Native-AOT launcher the logon task starts: it clears the .NET start-up DLL-load variables, then
        /// runs the helper. Named by the task in place of the helper so an ordinary user cannot make the elevated helper
        /// load a DLL of theirs with a CORECLR_/DOTNET_/COMPlus_ variable set before sign-in.</summary>
        public const string LauncherName = "RodaSearchLauncher.exe";

        public static string LauncherPath => Path.Combine(Folder, LauncherName);

        /// <summary>Everything the protected folder must hold: the helper and all it loads (from its deps.json), plus the launcher.</summary>
        internal static IReadOnlyList<string> AllFilesIn(string folder) => FilesIn(folder).Append(LauncherName).ToList();

        /// <summary>True when the file or folder lies inside the folder (or is the folder itself).</summary>
        public static bool IsInside(string path, string folder)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
            try
            {
                string full = Path.GetFullPath(path.Trim().Trim('"'));
                string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                return full.Equals(root, StringComparison.OrdinalIgnoreCase)
                    || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        /// The files the helper needs, read from its deps.json: the program's own four files, and every library and
        /// native file the .NET host will load for it. File names only; all of them lie beside the program.
        /// </summary>
        internal static IReadOnlyList<string> FilesFor(string depsJson)
        {
            var files = new List<string>
            {
                HostName + ".exe", HostName + ".dll", HostName + ".deps.json", HostName + ".runtimeconfig.json"
            };
            using var doc = JsonDocument.Parse(depsJson);
            if (!doc.RootElement.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("deps.json has no targets");
            foreach (var target in targets.EnumerateObject())
            {
                if (target.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var library in target.Value.EnumerateObject())
                {
                    foreach (string kind in new[] { "runtime", "native" })
                    {
                        if (library.Value.ValueKind != JsonValueKind.Object) continue;
                        if (!library.Value.TryGetProperty(kind, out var assets) || assets.ValueKind != JsonValueKind.Object) continue;
                        foreach (var asset in assets.EnumerateObject())
                        {
                            string name = Path.GetFileName(asset.Name.Replace('/', Path.DirectorySeparatorChar));
                            if (name.Length > 0) files.Add(name);
                        }
                    }
                }
            }
            return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The files the helper in this folder needs; throws when its deps.json is missing or unreadable.</summary>
        internal static IReadOnlyList<string> FilesIn(string folder)
            => FilesFor(File.ReadAllText(Path.Combine(folder, HostName + ".deps.json")));

        /// <summary>
        /// Copies the files and checks the copy: each file is read once, written, then read back from the target and
        /// compared with what was read. Null when every file arrived whole; otherwise what went wrong.
        /// </summary>
        internal static string CopyChecked(string sourceFolder, string targetFolder, IEnumerable<string> files)
        {
            var written = new List<(string Name, byte[] Hash, long Length)>();
            foreach (string name in files)
            {
                string from = Path.Combine(sourceFolder, name);
                if (!File.Exists(from)) return "missing: " + name;
                byte[] bytes = File.ReadAllBytes(from);
                File.WriteAllBytes(Path.Combine(targetFolder, name), bytes);
                written.Add((name, SHA256.HashData(bytes), bytes.LongLength));
            }
            foreach (var (name, hash, length) in written)
            {
                string to = Path.Combine(targetFolder, name);
                if ((File.GetAttributes(to) & FileAttributes.ReparsePoint) != 0) return "a link, not a file: " + name;
                byte[] back = File.ReadAllBytes(to);
                if (back.LongLength != length || !SHA256.HashData(back).AsSpan().SequenceEqual(hash))
                    return "the copy differs: " + name;
            }
            return null;
        }

        /// <summary>
        /// True when the protected copy holds the same helper as the one in this folder (Roda's own). False after an
        /// update: the task then still runs the older, protected copy until it is renewed.
        /// </summary>
        public static bool SameAs(string sourceFolder) => SameAs(sourceFolder, Folder);

        internal static bool SameAs(string sourceFolder, string targetFolder)
        {
            try
            {
                foreach (string name in AllFilesIn(sourceFolder))
                {
                    string from = Path.Combine(sourceFolder, name), to = Path.Combine(targetFolder, name);
                    if (!File.Exists(from) || !File.Exists(to)) return false;
                    if (new FileInfo(from).Length != new FileInfo(to).Length) return false;
                    if (!SHA256.HashData(File.ReadAllBytes(from)).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(to)))) return false;
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException)
            {
                return false;
            }
        }

        // ---- who may write ------------------------------------------------------------------------------------------

        private static readonly SecurityIdentifier LocalSystem = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        private static readonly SecurityIdentifier TrustedInstaller =
            new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

        // Everything that lets a file or folder be changed, replaced or taken over, with the generic forms Windows
        // keeps on inherit-only entries (GENERIC_WRITE, GENERIC_ALL).
        private const int WriteRights = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData
            | FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership) | 0x40000000 | 0x10000000;

        private static bool Trusted(SecurityIdentifier sid)
            => sid != null && (sid.Equals(LocalSystem) || sid.Equals(Administrators) || sid.Equals(TrustedInstaller));

        /// <summary>
        /// Null when only administrators, SYSTEM and Windows' own installer own the folder and may write to it;
        /// otherwise who else can. The rule the protected folder is checked against after it is made.
        /// </summary>
        internal static string AccessProblem(SecurityIdentifier owner, IEnumerable<(SecurityIdentifier Sid, int Rights, bool Allow)> rules)
        {
            if (!Trusted(owner)) return "owned by " + (owner?.Value ?? "nobody");
            foreach (var (sid, rights, allow) in rules)
            {
                if (allow && (rights & WriteRights) != 0 && !Trusted(sid)) return "writable by " + sid.Value;
            }
            return null;
        }

        private static string AccessProblem(string folder)
        {
            var info = new DirectoryInfo(folder);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return "a link, not a folder";
            var security = info.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Select(r => ((SecurityIdentifier)r.IdentityReference, (int)r.FileSystemRights, r.AccessControlType == AccessControlType.Allow));
            return AccessProblem((SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier)), rules);
        }

        /// <summary>Administrators and SYSTEM: everything. Users: read and run. Nothing inherited from above.</summary>
        private static DirectorySecurity Locked()
        {
            const InheritanceFlags down = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(Administrators);
            security.AddAccessRule(new FileSystemAccessRule(LocalSystem, FileSystemRights.FullControl, down, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Administrators, FileSystemRights.FullControl, down, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, down, PropagationFlags.None, AccessControlType.Allow));
            return security;
        }

        private static void MakeLocked(string folder)
        {
            if (Directory.Exists(folder)) new DirectoryInfo(folder).SetAccessControl(Locked());
            else Locked().CreateDirectory(folder);
        }

        /// <summary>
        /// Needs administrator rights. Copies the helper from the folder (Roda's own) into the protected folder and
        /// checks it: the files arrived whole, and nobody but administrators can write there. The copy is built in a
        /// folder beside the final one and swapped in, so a failure leaves an earlier copy as it was. Null on success;
        /// otherwise what went wrong, and nothing new is in place.
        /// </summary>
        public static string Install(string sourceFolder)
        {
            string staging = Folder + ".new";
            try
            {
                MakeLocked(Root);
                string problem = AccessProblem(Root);
                if (problem != null) return Root + ": " + problem;

                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                MakeLocked(staging);
                problem = AccessProblem(staging) ?? CopyChecked(sourceFolder, staging, AllFilesIn(sourceFolder));
                if (problem != null)
                {
                    Directory.Delete(staging, recursive: true);
                    return problem;
                }

                // An earlier copy goes only now; its helper was asked to stop first and may need a moment to let go.
                for (int i = 0; Directory.Exists(Folder); i++)
                {
                    try { Directory.Delete(Folder, recursive: true); }
                    catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && i < 20) { Thread.Sleep(250); }
                }
                Directory.Move(staging, Folder);
                problem = AccessProblem(Folder);
                if (problem == null && !File.Exists(ExePath)) problem = "the helper is not there";
                if (problem == null && !File.Exists(LauncherPath)) problem = "the launcher is not there";
                if (problem != null)
                {
                    Directory.Delete(Folder, recursive: true);
                    return Folder + ": " + problem;
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException
                || ex is InvalidDataException || ex is InvalidOperationException || ex is System.Security.SecurityException)
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch (Exception) { }
                return ex.Message;
            }
        }

        /// <summary>Needs administrator rights. Takes the protected copy away, and Roda's folder there when it is empty.</summary>
        public static void Remove()
        {
            foreach (string folder in new[] { Folder, Folder + ".new" })
            {
                for (int i = 0; Directory.Exists(folder); i++)
                {
                    try { Directory.Delete(folder, recursive: true); }
                    catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && i < 20) { Thread.Sleep(250); }
                }
            }
            try
            {
                if (Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
