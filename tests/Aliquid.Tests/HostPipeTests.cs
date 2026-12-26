// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search.Tests/HostPipeTests.cs); the dates and cards below are Roda's.
using Aliquid.Engine;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using Xunit;

namespace Aliquid.Tests
{
    /// <summary>
    /// Starts the real RodaSearchHost.exe with no drives ("--drives -", so it reads no volume and needs no rights) and
    /// talks to it over the per-user pipe: status, a search, and stop.
    /// </summary>
    public class HostPipeTests
    {
        [Fact]
        public void HostAnswersOnThePipeAndStops()
        {
            string exe = Path.Combine(AppContext.BaseDirectory, "RodaSearchHost.exe");
            Assert.True(File.Exists(exe), "RodaSearchHost.exe is not beside the tests");
            // A pipe of its own: without it the test reached the user's running helper (9 Dec 2026) and would have
            // sent it "stop".
            string suffix = ".test-" + Guid.NewGuid().ToString("N");
            SearchPipe.NameSuffix = suffix;
            using var host = Process.Start(new ProcessStartInfo(exe, "--drives - --suffix " + suffix) { UseShellExecute = false });
            try
            {
                // Until the pipe exists the helper needs 0.2 to 1.2 s on a quiet PC and up to 6 s with every core saturated
                // (a helper at BelowNormal priority took up to 69 s: with --drives it now keeps normal priority).
                // Wait by the clock, not by a number of tries: a try takes about 0.5 s while the pipe is missing, so 40 tries gave up after about 20 s.
                PipeResponse status = null;
                var waited = Stopwatch.StartNew();
                while (status == null && waited.Elapsed < TimeSpan.FromSeconds(60))
                {
                    status = SearchPipe.Ask(new PipeRequest { Op = "status" });
                    if (status == null) Thread.Sleep(100);
                }
                Assert.NotNull(status);
                Assert.Empty(status.Drives);

                var search = SearchPipe.Ask(new PipeRequest { Op = "search", Query = new SearchQuery { Text = "anything", IncludeDeleted = true } }, readTimeoutMs: 30000);
                Assert.NotNull(search?.Result);
                Assert.Empty(search.Result.Hits);

                SearchPipe.Ask(new PipeRequest { Op = "stop" }, readTimeoutMs: 30000);
                Assert.True(host.WaitForExit(30000), "the host did not stop");
            }
            finally
            {
                if (!host.HasExited) host.Kill();
                SearchPipe.NameSuffix = "";
            }
        }

        [Fact]
        public void ASearchWithNoAnswerIsNotNothingFound()
        {
            SearchPipe.NameSuffix = ".test-" + Guid.NewGuid().ToString("N");   // no helper there
            try { Assert.Null(new Aliquid.Find.PipeSource().Search(new SearchQuery { Text = "txt" })); }
            finally { SearchPipe.NameSuffix = ""; }
        }

        [Fact]
        public void AHelperThatNeedsSixSecondsForItsFirstAnswerIsNotOff()
        {
            SearchPipe.NameSuffix = ".test-" + Guid.NewGuid().ToString("N");
            try
            {
                using var slow = new NamedPipeServerStream(SearchPipe.NameForCurrentUser(), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                    4096, 4096);
                var answered = System.Threading.Tasks.Task.Run(() =>
                {
                    slow.WaitForConnection();
                    System.Threading.Thread.Sleep(6000);
                    slow.Write(System.Text.Encoding.UTF8.GetBytes("{}\n"));
                });
                Assert.True(SearchPipe.HostRunning());
                answered.Wait();
            }
            finally { SearchPipe.NameSuffix = ""; }
        }

        [Fact]
        public void AHelperThatAcceptsButNeverAnswersDoesNotHangTheCaller()
        {
            SearchPipe.NameSuffix = ".test-" + Guid.NewGuid().ToString("N");
            try
            {
                using var silent = new NamedPipeServerStream(SearchPipe.NameForCurrentUser(), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                    4096, 4096); // with no buffer a write waits for the other side to read, and this side never does
                var accepted = silent.WaitForConnectionAsync();

                var watch = Stopwatch.StartNew();
                var response = SearchPipe.Ask(new PipeRequest { Op = "status" }, connectTimeoutMs: 2000, readTimeoutMs: 300);

                Assert.Null(response);
                Assert.True(accepted.IsCompleted);
                Assert.True(watch.ElapsedMilliseconds < 3000);
            }
            finally { SearchPipe.NameSuffix = ""; }
        }
    }
}
