// Spoke-Aliquid addition (16 Dec 2026, Roda cards 3290B 3291B): duplicates, empty folders and broken files, found by
// czkawka_cli (MIT, github.com/qarmin/czkawka, checked at 12.0.2), a program of its own that Aliquid starts and whose
// compact JSON it reads. czkawka is never given its delete switch: removing is RecycleBinMover's job (3294A).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Aliquid.Engine
{
    public enum Finder { Duplicates, EmptyFolders, BrokenFiles }

    public sealed record FoundFile(string Path, long Size, DateTime Modified);

    public sealed record BrokenFile(FoundFile File, string Reason);

    public sealed class CzkawkaResult
    {
        public IReadOnlyList<IReadOnlyList<FoundFile>> Groups { get; init; } = Array.Empty<IReadOnlyList<FoundFile>>();
        public IReadOnlyList<string> EmptyFolders { get; init; } = Array.Empty<string>();
        public IReadOnlyList<BrokenFile> Broken { get; init; } = Array.Empty<BrokenFile>();
    }

    public static class Czkawka
    {
        public const string ExeName = "czkawka_cli.exe";

        public static IReadOnlyList<string> Arguments(Finder finder, IEnumerable<string> folders, IEnumerable<string> leaveOut, string jsonPath)
        {
            var args = new List<string>
            {
                finder switch { Finder.Duplicates => "dup", Finder.EmptyFolders => "empty-folders", _ => "broken" },
            };
            // one folder per flag: czkawka's clap options take one value each
            foreach (string f in folders) { args.Add("--directories"); args.Add(f); }
            foreach (string f in leaveOut) { args.Add("--excluded-directories"); args.Add(f); }
            args.AddRange(new[] { "--compact-file-to-save", jsonPath, "--do-not-print-results", "--ignore-error-code-on-found" });
            return args;
        }

        /// <summary>Runs czkawka_cli and reads what it found. Throws with czkawka's own words when it fails.</summary>
        public static async Task<CzkawkaResult> RunAsync(string exe, Finder finder, IReadOnlyList<string> folders, IReadOnlyList<string> leaveOut,
                                                         string workFolder, CancellationToken cancel)
        {
            Directory.CreateDirectory(workFolder);
            string json = Path.Combine(workFolder, finder + ".json");
            File.Delete(json);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (string a in Arguments(finder, folders, leaveOut, json)) psi.ArgumentList.Add(a);
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("czkawka would not start");
            var output = process.StandardOutput.ReadToEndAsync(cancel);
            var errors = process.StandardError.ReadToEndAsync(cancel);
            try
            {
                await process.WaitForExitAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            await Task.WhenAll(output, errors);
            if (process.ExitCode != 0 || !File.Exists(json))
            {
                string said = (await errors).Trim();
                throw new InvalidOperationException($"czkawka ended with code {process.ExitCode}{(said.Length > 0 ? ": " + said : "")}");
            }
            return Read(finder, await File.ReadAllTextAsync(json, cancel));
        }

        public static CzkawkaResult Read(Finder finder, string json) => finder switch
        {
            Finder.Duplicates => new CzkawkaResult { Groups = ReadDuplicates(json) },
            Finder.EmptyFolders => new CzkawkaResult { EmptyFolders = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>() },
            _ => new CzkawkaResult { Broken = ReadBroken(json) },
        };

        /// <summary>czkawka's hash search: { "size": [ [entry, entry], [entry, entry] ], ... }, a list of groups per
        /// file size. Biggest files first, so the space to gain is at the top.</summary>
        internal static List<IReadOnlyList<FoundFile>> ReadDuplicates(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var groups = new List<IReadOnlyList<FoundFile>>();
            foreach (var size in doc.RootElement.EnumerateObject())
                foreach (var group in size.Value.EnumerateArray())
                {
                    var files = group.EnumerateArray().Select(Entry).OrderBy(f => f.Modified).ToList();
                    if (files.Count > 1) groups.Add(files);
                }
            return groups.OrderByDescending(g => g[0].Size).ToList();
        }

        internal static List<BrokenFile> ReadBroken(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.EnumerateArray().Select(e => new BrokenFile(Entry(e), string.Join(", ",
                Field(e, "errors").EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.String).Select(x => x.Value.GetString())))).ToList();
        }

        private static FoundFile Entry(JsonElement e) => new FoundFile(
            Field(e, "path").GetString(),
            Field(e, "size").GetInt64(),
            DateTimeOffset.FromUnixTimeSeconds(Field(e, "modified_date").GetInt64()).LocalDateTime);

        // czkawka's output is a boundary: a later release may rename or drop a field
        private static JsonElement Field(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value)
                ? value
                : throw new InvalidDataException("czkawka's answer is not in the form expected");
    }
}
