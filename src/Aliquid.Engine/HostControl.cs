// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/HostControl.cs); the dates and cards below are Roda's.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;

namespace Aliquid.Engine
{
    /// <summary>
    /// Turning the desktop helper on and off (822A) from the search window. Roda has its own copy of
    /// TurnOn. Both need one UAC yes: the logon task runs with the user's highest rights, and only an administrator may create or remove such a task. The same
    /// yes lets the helper copy itself to a folder only administrators can write (HelperPlace, Roda card 2825); the
    /// task runs that copy, not the one beside the window.
    /// </summary>
    public static class HostControl
    {
        public const string HostExeName = "RodaSearchHost.exe";

        public static string HostExePath => Path.Combine(AppContext.BaseDirectory, HostExeName);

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
    }
}
