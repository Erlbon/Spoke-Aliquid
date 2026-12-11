// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search.Host/Program.cs); the dates and cards below are Roda's.
using Indago.Engine;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Indago.Host
{
    /// <summary>
    /// RodaSearchHost.exe
    ///   (no arguments)              run: load the internal drives, follow their journals, answer on the pipe
    ///   --install DOMAIN\user       (elevated) create the logon task "Roda search" and start it
    ///   --uninstall                 (elevated) stop a running helper and remove the task
    ///   --bench C[,D] --report file measure load time, memory and a sample search; write the numbers to the file
    /// </summary>
    internal static class Program
    {
        private static readonly ManualResetEventSlim Stop = new ManualResetEventSlim(false);

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "";
                switch (verb)
                {
                    case "--install":
                        LogonTask.Install(args.Length > 1 ? args[1] : WindowsIdentity.GetCurrent().Name,
                            Process.GetCurrentProcess().MainModule.FileName);
                        return 0;
                    case "--uninstall":
                        SearchPipe.Ask(new PipeRequest { Op = "stop" });
                        LogonTask.Uninstall();
                        return 0;
                    case "--bench":
                        return Bench(args);
                    case "--drives": // run on the named drives only (tests and trials): --drives D or --drives -
                        // --suffix X (tests): a pipe and mutex of its own, apart from the user's running helper
                        int s = Array.FindIndex(args, a => a.Equals("--suffix", StringComparison.OrdinalIgnoreCase));
                        if (s >= 0 && s + 1 < args.Length) SearchPipe.NameSuffix = args[s + 1];
                        return Run(args.Length > 1 ? args[1] : "-");
                    default:
                        return Run(null);
                }
            }
            catch (Exception ex)
            {
                Trace(ex.ToString());
                return 1;
            }
        }

        private static int Run(string onlyDrives)
        {
            using var single = new Mutex(true, @"Local\Roda.SearchHost" + SearchPipe.NameSuffix, out bool first);
            if (!first) return 0;
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = ProcessPriorityClass.BelowNormal;

            using var engine = new SearchEngine(keepDeleted: false, followJournal: true);
            var drives = DriveCatalog.InternalDrives(); // 824A: fixed internal drives
            if (onlyDrives != null) drives = drives.Where(d => onlyDrives.IndexOf(d.Letter.ToString(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            engine.Load(drives);

            var user = WindowsIdentity.GetCurrent().User;
            string name = SearchPipe.NameFor(user);
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                PipeAccessRights.FullControl, AccessControlType.Allow));

            bool firstInstance = true;
            var workers = new List<Task>();
            for (int i = 0; i < 3; i++)
            {
                bool isFirst = firstInstance;
                firstInstance = false;
                workers.Add(Task.Factory.StartNew(() => Serve(engine, name, security, isFirst), TaskCreationOptions.LongRunning));
                Thread.Sleep(50); // the first instance must exist before the others are created
            }
            Stop.Wait();
            return 0;
        }

        private static void Serve(SearchEngine engine, string name, PipeSecurity security, bool firstInstance)
        {
            while (!Stop.IsSet)
            {
                NamedPipeServerStream pipe;
                try
                {
                    // (.NET 6 has no FirstPipeInstance; the single-instance mutex and the pipe's access list do that job.)
                    pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 3, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                        64 * 1024, 64 * 1024, security);
                }
                catch (Exception ex)
                {
                    Trace("pipe create: " + ex.Message);
                    if (firstInstance) { Stop.Set(); return; } // someone else owns the name: do not run beside it
                    Thread.Sleep(1000);
                    continue;
                }
                firstInstance = false;
                using (pipe)
                {
                    try
                    {
                        pipe.WaitForConnectionAsync().Wait();
                        Handle(engine, pipe);
                    }
                    catch (Exception ex) { Trace("pipe: " + ex.Message); }
                }
            }
        }

        private static void Handle(SearchEngine engine, NamedPipeServerStream pipe)
        {
            var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            var readTask = reader.ReadLineAsync();
            if (!readTask.Wait(3000)) return;
            var request = JsonSerializer.Deserialize<PipeRequest>(readTask.Result ?? "{}", SearchPipe.Json);
            var response = new PipeResponse();

            switch (request?.Op)
            {
                case "search":
                    var q = request.Query ?? new SearchQuery();
                    q.IncludeDeleted = false;                      // the desktop never shows deleted files (829B)
                    q.MaxResults = Math.Clamp(q.MaxResults, 1, 5000);
                    SearchResult result = null;
                    // 823B: the hits are checked as the asking user, folder by folder.
                    pipe.RunAsClient(() => result = engine.Search(q, CanOpenFolder));
                    response.Result = result;
                    response.Drives = result?.Drives;
                    break;
                case "status":
                    response.Drives = engine.Drives;
                    break;
                case "stop":
                    Stop.Set();
                    break;
                default:
                    response.Error = "unknown request";
                    break;
            }

            var writer = new StreamWriter(pipe, new UTF8Encoding(false), 65536, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine(JsonSerializer.Serialize(response, SearchPipe.Json));
            pipe.WaitForPipeDrain();
        }

        /// <summary>Runs while impersonating the client: true when that user may list the folder.</summary>
        private static bool CanOpenFolder(string folder)
        {
            try
            {
                using var e = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
                e.MoveNext();
                return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        private static int Bench(string[] args)
        {
            string drives = args.Length > 1 ? args[1] : "C";
            int r = Array.FindIndex(args, a => a.Equals("--report", StringComparison.OrdinalIgnoreCase));
            string report = r >= 0 && r + 1 < args.Length ? args[r + 1] : null;
            var sb = new StringBuilder();
            sb.AppendLine("RodaSearchHost --bench " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            using (var engine = new SearchEngine(keepDeleted: false, followJournal: false))
            {
                long before = GC.GetTotalMemory(true);
                foreach (var d in DriveCatalog.InternalDrives().Where(d => drives.IndexOf(d.Letter) >= 0 || drives.IndexOf(char.ToLowerInvariant(d.Letter)) >= 0))
                {
                    var s = engine.LoadNow(d);
                    sb.AppendLine($"{s.Letter}: {s.State} by {s.Method}: {s.Entries:N0} entries in {s.LoadMs:N0} ms, index {SizeText.Format(s.MemoryBytes)} {s.Message}");
                }
                long after = GC.GetTotalMemory(true);
                sb.AppendLine($"Managed memory held after loading: {SizeText.Format(after - before)}");
                foreach (var text in new[] { "tax", "report 2025", "*.pdf", "a" })
                {
                    engine.Search(new SearchQuery { Text = text, MaxResults = 10 }); // warm-up
                    var res = engine.Search(new SearchQuery { Text = text, MaxResults = 10 });
                    sb.AppendLine($"Search \"{text}\": {res.TotalMatches:N0} matches in {res.ElapsedMs:N1} ms");
                }
            }
            if (report != null) File.WriteAllText(report, sb.ToString());
            return 0;
        }

        /// <summary>Problems go to the debugger output only: the helper writes no files (read-only, memory only).</summary>
        private static void Trace(string message) => System.Diagnostics.Trace.WriteLine("RodaSearchHost: " + message);
    }
}
