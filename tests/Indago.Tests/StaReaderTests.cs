// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search.Tests/StaReaderTests.cs); the dates and cards below are Roda's.
using Indago.Engine;
using System;
using System.Diagnostics;
using System.Threading;
using Xunit;

namespace Indago.Tests
{
    /// <summary>
    /// The search box reads the Programs list through StaReader (4 Dec 2026, the search-box freeze). In RodaPE that read
    /// never came back while it ran on the UI thread. These tests pin down that Start never waits for the read, that a
    /// hung read is not started twice, and that the read runs on an STA background thread.
    /// </summary>
    public class StaReaderTests
    {
        [Fact]
        public void StartReturnsAtOnceWhileTheReadHangs()
        {
            using var release = new ManualResetEventSlim(false);
            var reader = new StaReader<int>(() => { release.Wait(); return 42; }, "test");
            try
            {
                var clock = Stopwatch.StartNew();
                Assert.True(reader.Start(_ => { }, _ => { }));
                Assert.True(clock.ElapsedMilliseconds < 1000, $"Start waited {clock.ElapsedMilliseconds} ms");
                Assert.True(reader.IsBusy);

                // A second open of the box while the first read still hangs: not started again, and no wait either.
                clock.Restart();
                Assert.False(reader.Start(_ => { }, _ => { }));
                Assert.True(clock.ElapsedMilliseconds < 1000, $"the second Start waited {clock.ElapsedMilliseconds} ms");
            }
            finally
            {
                release.Set();
            }
        }

        [Fact]
        public void ResultArrivesOnAnStaBackgroundThreadAndTheReaderCanRunAgain()
        {
            using var done = new ManualResetEventSlim(false);
            int result = 0;
            ApartmentState apartment = ApartmentState.Unknown;
            bool background = false;
            int callerThread = Environment.CurrentManagedThreadId;
            int readThread = callerThread;

            var reader = new StaReader<int>(() =>
            {
                apartment = Thread.CurrentThread.GetApartmentState();
                background = Thread.CurrentThread.IsBackground;
                readThread = Environment.CurrentManagedThreadId;
                return 7;
            }, "test");

            Assert.True(reader.Start(r => { result = r; done.Set(); }, _ => done.Set()));
            Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "the result never came");
            Assert.Equal(7, result);
            Assert.Equal(ApartmentState.STA, apartment);
            Assert.True(background);
            Assert.NotEqual(callerThread, readThread);

            // Not busy any more (the flag is cleared before the callback), so the next open reads again.
            Assert.False(reader.IsBusy);
            done.Reset();
            Assert.True(reader.Start(r => done.Set(), _ => done.Set()));
            Assert.True(done.Wait(TimeSpan.FromSeconds(10)));
        }

        [Fact]
        public void AFailedReadGoesToTheFailureCallback()
        {
            using var done = new ManualResetEventSlim(false);
            Exception error = null;
            bool gotResult = false;
            var reader = new StaReader<int>(() => throw new InvalidOperationException("no catalog"), "test");

            Assert.True(reader.Start(_ => { gotResult = true; done.Set(); }, ex => { error = ex; done.Set(); }));
            Assert.True(done.Wait(TimeSpan.FromSeconds(10)));
            Assert.False(gotResult);
            Assert.IsType<InvalidOperationException>(error);
            Assert.False(reader.IsBusy);
        }
    }
}
