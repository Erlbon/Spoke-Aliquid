// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search.Host/Program.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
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

namespace Aliquid.Host
{
    /// <summary>
    /// RodaSearchHost.exe
    ///   (no arguments)              run: load the internal drives, follow their journals, answer on the pipe
    ///   --install DOMAIN\user       (elevated) copy the helper to the protected folder (HelperPlace), create the logon
    ///                               task "Roda search" for that copy and start it
    ///   --uninstall                 (elevated) stop a running helper, remove the task and the protected copy
    ///   --after-update              (as the user, from Roda's setup) a task that still names a helper outside the
    ///                               protected folder is run once, so the helper moves itself (see MoveOut)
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
                        return Install(args.Length > 1 ? args[1] : WindowsIdentity.GetCurrent().Name);
                    case "--uninstall":
                        StopRunning();
                        LogonTask.Uninstall();
                        HelperPlace.Remove();
                        return 0;
                    case "--after-update":
                        return AfterUpdate();
                    case "--bench":
                        return Bench(args);
                    case "--drives": // run on the named drives only (tests and trials): --drives D or --drives -
                        // --suffix X (tests): a pipe and mutex of its own, apart from the user's running helper
                        int s = Array.FindIndex(args, a => a.Equals("--suffix", StringComparison.OrdinalIgnoreCase));
                        if (s >= 0 && s + 1 < args.Length) SearchPipe.NameSuffix = args[s + 1];
                        return Run(args.Length > 1 ? args[1] : "-");
                    default:
#if !ALIQUID_PE
                        if (StartedFromOldPlace()) return MoveOut();
#endif
                        return Run(null);
                }
            }
            catch (Exception ex)
            {
                Trace(ex.ToString());
                return 1;
            }
        }

        private static string OwnFolder => Path.GetDirectoryName(Environment.ProcessPath);

        /// <summary>
        /// Roda card 2825: the task must never name a program the user's programs can replace. So the helper is first
        /// copied to the protected folder and checked there; only then is the task made, for that copy. Exit code 2
        /// when the copy could not be made safely: no task is made then.
        /// </summary>
        private static int Install(string user)
        {
            if (!HelperPlace.IsInside(Environment.ProcessPath, HelperPlace.Folder))
            {
                if (!StopRunning()) // a renewal: the earlier copy's files must be free, or the swap would leave it half deleted
                {
                    Trace("install: the helper that is running did not stop");
                    return 2;
                }
                string problem = HelperPlace.Install(OwnFolder);
                if (problem != null)
                {
                    Trace("install: " + problem);
                    return 2;
                }
            }
            // The task starts the launcher (beside the protected helper), not the helper itself: it clears the .NET
            // start-up DLL-load variables before running the helper with the user's highest rights.
            LogonTask.Install(user, HelperPlace.LauncherPath);
            return 0;
        }

        /// <summary>Asks a running helper to stop and waits (up to ten seconds) until it has. False when it still runs.</summary>
        private static bool StopRunning()
        {
            SearchPipe.Ask(new PipeRequest { Op = "stop" });
            for (int i = 0; i < 40; i++)
            {
                if (!Mutex.TryOpenExisting(@"Local\Roda.SearchHost" + SearchPipe.NameSuffix, out Mutex running)) return true;
                running.Dispose();
                Thread.Sleep(250);
            }
            return false;
        }

        /// <summary>
        /// True when this copy was started with administrator rights by a task that names a program outside the
        /// protected folder: the task of a Roda from before card 2825, at a sign-in after the update.
        /// </summary>
        private static bool StartedFromOldPlace()
        {
            if (HelperPlace.IsInside(Environment.ProcessPath, HelperPlace.Folder)) return false;
            using var id = WindowsIdentity.GetCurrent();
            if (id.IsSystem || !new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)) return false;
            string command = LogonTask.Command();
            return command != null && !HelperPlace.IsInside(command, HelperPlace.Folder);
        }

        /// <summary>
        /// The old task started this copy with administrator rights, so no prompt is needed to put things right: copy
        /// the helper to the protected folder, point the task there, start that copy, and end. If that cannot be done
        /// the old task is removed instead of left as it was; Roda's search then offers "Turn on" again.
        /// </summary>
        private static int MoveOut()
        {
            try
            {
                string problem = HelperPlace.Install(OwnFolder);
                if (problem == null)
                {
                    using var id = WindowsIdentity.GetCurrent();
                    LogonTask.Register(id.Name, HelperPlace.LauncherPath, run: false); // this run still counts as the task's
                    Process.Start(new ProcessStartInfo(HelperPlace.LauncherPath) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                    return 0;
                }
                Trace("move out: " + problem);
            }
            catch (Exception ex) { Trace("move out: " + ex); }
            try { LogonTask.Uninstall(); }
            catch (Exception ex) { Trace("move out, removing the task: " + ex.Message); }
            return 2;
        }

        /// <summary>
        /// Run as the user by Roda's setup, and by Roda after it has put a newer Aliquid in place. Exit codes:
        /// 0 nothing to do or done; 3 the protected copy is older than Roda's (renewing it needs administrator rights: --install).
        /// </summary>
        private static int AfterUpdate()
        {
            string command = LogonTask.Command();
            if (command == null) return 0; // fast search is off
            if (HelperPlace.IsInside(command, HelperPlace.Folder)) return HelperPlace.SameAs(OwnFolder) ? 0 : 3;

            // A task from before card 2825. Running it starts the new helper with the task's rights, and that copy
            // moves itself (MoveOut). Should Windows refuse, the same happens at the next sign-in.
            StopRunning();
            if (!LogonTask.RunNow()) return 0;
            for (int i = 0; i < 120; i++)
            {
                Thread.Sleep(250);
                command = LogonTask.Command();
                if (command == null || HelperPlace.IsInside(command, HelperPlace.Folder)) break;
            }
            return 0;
        }

        private static int Run(string onlyDrives)
        {
            using var single = new Mutex(true, @"Local\Roda.SearchHost" + SearchPipe.NameSuffix, out bool first);
            if (!first) return 0;
            using var process = Process.GetCurrentProcess();
            if (onlyDrives == null) process.PriorityClass = ProcessPriorityClass.BelowNormal; // a trial or test helper holds no drive and must not starve behind a busy PC

            using var engine = new SearchEngine(keepDeleted: false, followJournal: true);
            var drives = DriveCatalog.InternalDrives(); // 824A: fixed internal drives
            if (onlyDrives != null) drives = drives.Where(d => onlyDrives.IndexOf(d.Letter.ToString(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            engine.Load(drives);

            var user = WindowsIdentity.GetCurrent().User;
            string name = SearchPipe.NameFor(user);
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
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
                    var options = firstInstance ? PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance : PipeOptions.Asynchronous;
                    pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 3, PipeTransmissionMode.Byte, options,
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
