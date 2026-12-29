// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/HostControl.cs); the dates and cards below are Roda's.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace Aliquid.Engine
{
    /// <summary>
    /// Turning the desktop helper on and off (822A) from the search window. Both need one UAC yes: the logon task runs with
    /// the user's highest rights, and only an administrator may create or remove such a task. Nothing beside the window is
    /// ever started with those rights, since any program of the user's could swap it just before the yes: Roda puts the
    /// release's own copy in the protected folder (HelperPlace), and Windows' own commands take it away.
    /// </summary>
    public static class HostControl
    {
        public const string HostExeName = "RodaSearchHost.exe";

        /// <summary>The Roda.exe that opened the window ("--roda"), or null. An older Roda does not give it.</summary>
        public static string Roda { get; set; }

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

        /// <summary>Has Roda turn it on. Problem: why it is still off; empty when the user said no.</summary>
        public static (bool On, string Problem) TurnOn()
        {
            var start = new ProcessStartInfo(Roda) { UseShellExecute = false, RedirectStandardOutput = true };
            start.ArgumentList.Add("/fast-search=on");
            start.ArgumentList.Add(AppContext.BaseDirectory);
            using var p = Process.Start(start);
            string problem = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode == 0, problem);
        }

        /// <summary>Stops the helper, removes the logon task and the protected copy.</summary>
        public static bool TurnOff()
        {
            string system = Environment.SystemDirectory;
            try
            {
                using var p = Process.Start(new ProcessStartInfo(Path.Combine(system, "cmd.exe"), RemoveCommand(system, HelperPlace.Folder))
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                p.WaitForExit();
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // the user said no
            return !SearchPipe.HostRunning();
        }

        /// <summary>The ping is a wait of two seconds, for the ended helper to let go of its files.</summary>
        internal static string RemoveCommand(string system, string folder) =>
            $"/d /c \"{system}\\schtasks.exe /End /TN \"Roda search\" & {system}\\schtasks.exe /Delete /TN \"Roda search\" /F"
            + $" & {system}\\ping.exe -n 3 127.0.0.1 & rmdir /s /q \"{folder}\"\"";
    }
}
