// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/StaReader.cs); the dates and cards below are Roda's.
using System;
using System.Threading;

namespace Indago.Engine
{
    /// <summary>
    /// Roda addition (4 Dec 2026, the search-box freeze): runs one slow read at a time on its own STA background
    /// thread and hands the result to a callback on that thread. Start never waits: it returns at once, and returns
    /// false while an earlier read is still running (a read that hangs is never started twice and never blocks the
    /// caller). STA because the Start menu is read through shell folders (COM). The thread is a background thread, so
    /// a read that never ends does not keep Roda from exiting.
    /// </summary>
    public sealed class StaReader<T>
    {
        private readonly Func<T> _read;
        private readonly string _name;
        private int _busy;

        public StaReader(Func<T> read, string name)
        {
            _read = read ?? throw new ArgumentNullException(nameof(read));
            _name = string.IsNullOrEmpty(name) ? "Roda reader" : name;
        }

        /// <summary>True while a read is running.</summary>
        public bool IsBusy => Volatile.Read(ref _busy) != 0;

        /// <summary>Starts a read unless one is running. <paramref name="done"/> or <paramref name="failed"/> is called
        /// on the reader's own thread (marshal to the UI thread yourself).</summary>
        public bool Start(Action<T> done, Action<Exception> failed)
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                return false;
            }

            var thread = new Thread(() =>
            {
                T result = default;
                Exception error = null;
                try { result = _read(); }
                catch (Exception ex) { error = ex; }
                Volatile.Write(ref _busy, 0);

                try
                {
                    if (error != null) failed?.Invoke(error);
                    else done?.Invoke(result);
                }
                catch
                {
                    // a callback that throws must not take the process down from a background thread
                }
            })
            {
                IsBackground = true,
                Name = _name
            };
            thread.SetApartmentState(ApartmentState.STA);

            try
            {
                thread.Start();
            }
            catch
            {
                Volatile.Write(ref _busy, 0);
                throw;
            }
            return true;
        }
    }
}
