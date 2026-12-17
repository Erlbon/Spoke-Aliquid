// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search/HostControl.cs); the dates and cards below are Roda's.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;

namespace Indago.Engine
{
    /// <summary>
    /// Turning the desktop helper on and off (822A) from Roda or the search window. Both need one UAC yes: the logon
    /// task runs with the user's highest rights, and only an administrator may create or remove such a task. The same
    /// yes lets the helper copy itself to a folder only administrators can write (HelperPlace, Roda card 2825); the
    /// task runs that copy, not the one beside Roda.
    /// </summary>
    public static class HostControl
    {
        public const string HostExeName = "RodaSearchHost.exe";
        public const string WindowExeName = "RodaFind.exe";

        public static string HostExePath => Path.Combine(AppContext.BaseDirectory, HostExeName);
        public static string WindowExePath => Path.Combine(AppContext.BaseDirectory, WindowExeName);

        /// <summary>True when this process may read volumes itself (SYSTEM in RodaPE, or an elevated administrator).</summary>
        public static bool CanReadVolumes
        {
            get
            {
                using var id = WindowsIdentity.GetCurrent();
                if (id.IsSystem) return true;
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>Creates the logon task and starts the helper. False when the user said no to UAC or it failed.</summary>
        public static bool TurnOn()
        {
            using var id = WindowsIdentity.GetCurrent();
            bool? ran = RunElevated("--install \"" + id.Name + "\"");
            if (ran == false) return false;
            for (int i = 0; i < (ran == null ? 240 : 40); i++) // null: the install is still running, so wait for the helper longer
            {
                if (SearchPipe.HostRunning()) return true;
                Thread.Sleep(250);
            }
            return SearchPipe.HostRunning();
        }

        /// <summary>
        /// RodaPE (861A, 3 Dec 2026): starts the helper in this session, with no logon task. Everything in the PE runs as
        /// SYSTEM, which may read the volumes, and the helper and Roda meet on the same pipe name. A separate process,
        /// so a crash in the helper cannot take the desktop down. Does nothing when one already answers.
        /// </summary>
        public static void StartLocal()
        {
            if (!File.Exists(HostExePath) || SearchPipe.HostRunning()) return;
            Process.Start(new ProcessStartInfo(HostExePath) { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }

        /// <summary>
        /// True when fast search is on but the protected copy is not the helper beside Roda: after an update of Roda.
        /// The older copy keeps answering; <see cref="Renew"/> replaces it.
        /// </summary>
        public static bool NeedsRenewal
            => File.Exists(HelperPlace.ExePath) && File.Exists(HostExePath) && !HelperPlace.SameAs(AppContext.BaseDirectory);

        /// <summary>Replaces the protected copy with the helper beside Roda. One UAC yes, as for <see cref="TurnOn"/>.</summary>
        public static bool Renew() => TurnOn();

        /// <summary>Stops the helper, removes the logon task and the protected copy.</summary>
        public static bool TurnOff()
        {
            bool? ran = RunElevated("--uninstall");
            if (ran != null) return ran.Value;
            for (int i = 0; i < 240; i++) // still running after 30 s: wait for the helper to stop
            {
                if (!SearchPipe.HostRunning()) return true;
                Thread.Sleep(250);
            }
            return false;
        }

        /// <summary>True or false when the elevated helper ended within 30 s after the UAC answer; null when it still runs.</summary>
        private static bool? RunElevated(string arguments)
        {
            if (!File.Exists(HostExePath)) return false;
            try
            {
                using var p = Process.Start(new ProcessStartInfo(HostExePath, arguments)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                if (p == null) return false;
                if (!p.WaitForExit(30000)) return null;
                return p.ExitCode == 0;
            }
            catch (Win32Exception) { return false; } // 1223: the user said no
        }

        /// <summary>Opens the search window, optionally with a search already typed.</summary>
        public static void OpenWindow(string query = null)
        {
            if (!File.Exists(WindowExePath)) return;
            var psi = new ProcessStartInfo(WindowExePath) { UseShellExecute = false };
            if (!string.IsNullOrWhiteSpace(query))
            {
                psi.ArgumentList.Add("--query");
                psi.ArgumentList.Add(query);
            }
            Process.Start(psi)?.Dispose();
        }

        /// <summary>16 Dec 2026, Roda 3292A: the "Find duplicates" window, on <paramref name="drive"/> or (null) in the
        /// user's own folders.</summary>
        public static void OpenDuplicates(string czkawkaExe, string workFolder, string drive = null)
        {
            if (!File.Exists(WindowExePath)) return;
            var psi = new ProcessStartInfo(WindowExePath) { UseShellExecute = false };
            foreach (string a in new[] { "--duplicates", "--czkawka", czkawkaExe, "--work", workFolder }) psi.ArgumentList.Add(a);
            if (drive != null)
            {
                psi.ArgumentList.Add("--drive");
                psi.ArgumentList.Add(drive);
            }
            Process.Start(psi)?.Dispose();
        }
    }
}
