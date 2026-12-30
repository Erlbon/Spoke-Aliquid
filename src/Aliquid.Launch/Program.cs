using System;
using System.Collections;
using System.Diagnostics;
using System.IO;

namespace Aliquid.Launch
{
    public static class Launcher
    {
        public static int Main(string[] args)
        {
            // Strip the variables from our own block first; Process.Start below inherits it, so the helper never sees them.
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
                if (IsRuntimeLoaderVariable((string)entry.Key))
                    Environment.SetEnvironmentVariable((string)entry.Key, null);

            string host = Path.Combine(AppContext.BaseDirectory, "RodaSearchHost.exe");
            var start = new ProcessStartInfo(host) { UseShellExecute = false };
            foreach (string arg in args) start.ArgumentList.Add(arg);   // the task passes none; forwarded for faithfulness
            using var helper = Process.Start(start);
            if (helper == null) return 1;
            helper.WaitForExit();   // the task counts as running while the helper runs, as it did before this launcher
            return helper.ExitCode;
        }

        /// <summary>
        /// True for the environment variables the .NET host reads at start-up to load a native or managed DLL of the
        /// setter's choosing: the profiler (CORECLR_*), startup hooks and the GC (DOTNET_*), and the legacy COMPlus_*
        /// aliases. Matched by prefix, so a variable a later runtime adds to the same families is covered too.
        /// </summary>
        public static bool IsRuntimeLoaderVariable(string name) =>
            name.StartsWith("CORECLR_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("COMPLUS_", StringComparison.OrdinalIgnoreCase);
    }
}
