// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search.Host/LogonTask.cs); the dates and cards below are Roda's.
using System;
using System.Runtime.InteropServices;
using System.Security;

namespace Aliquid.Host
{
    /// <summary>
    /// The Task Scheduler task "Roda search" (822A): at the user's logon, run RodaSearchHost.exe with the highest rights
    /// the user has, with no time limit. Registered through the Task Scheduler COM API, so no file is written.
    /// Since Roda card 2825 (12 Dec 2026) the program it names is the protected copy (HelperPlace), never the one in
    /// Roda's own folder, which the user's programs can write.
    /// </summary>
    internal static class LogonTask
    {
        public const string TaskName = "Roda search";

        private const int TASK_CREATE_OR_UPDATE = 6;
        private const int TASK_LOGON_INTERACTIVE_TOKEN = 3;
        private const int TASK_ACTION_EXEC = 0;

        /// <summary>Creates or replaces the task and starts it.</summary>
        public static void Install(string user, string exePath) => Register(user, exePath, run: true);

        /// <summary>Creates or replaces the task; started only when asked.</summary>
        public static void Register(string user, string exePath, bool run)
        {
            string xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>Roda fast file search: reads the NTFS file tables at logon and keeps them in memory, read-only. No index file is written. Turned off from Roda's search window.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(user)}</UserId></LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{SecurityElement.Escape(user)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec><Command>{SecurityElement.Escape(exePath)}</Command></Exec>
  </Actions>
</Task>";
            dynamic service = Connect();
            try
            {
                dynamic folder = service.GetFolder("\\");
                dynamic task = folder.RegisterTask(TaskName, xml, TASK_CREATE_OR_UPDATE, null, null, TASK_LOGON_INTERACTIVE_TOKEN, null);
                if (run) task.Run(null);
            }
            finally { Marshal.FinalReleaseComObject(service); }
        }

        /// <summary>
        /// The program the task starts; null when there is no task, or it cannot be read. Works without administrator
        /// rights for the user the task belongs to.
        /// </summary>
        public static string Command()
        {
            try
            {
                dynamic service = Connect();
                try
                {
                    dynamic task = service.GetFolder("\\").GetTask(TaskName);
                    foreach (dynamic action in task.Definition.Actions)
                    {
                        if ((int)action.Type == TASK_ACTION_EXEC) return ((string)action.Path)?.Trim().Trim('"');
                    }
                    return null;
                }
                finally { Marshal.FinalReleaseComObject(service); }
            }
            catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException || ex is System.IO.FileNotFoundException
                || ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                return null;
            }
        }

        /// <summary>Starts the task now, with the rights it was registered with. False when Windows refuses.</summary>
        public static bool RunNow()
        {
            try
            {
                dynamic service = Connect();
                try
                {
                    service.GetFolder("\\").GetTask(TaskName).Run(null);
                    return true;
                }
                finally { Marshal.FinalReleaseComObject(service); }
            }
            catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException || ex is System.IO.FileNotFoundException)
            {
                return false;
            }
        }

        public static void Uninstall()
        {
            dynamic service = Connect();
            try
            {
                dynamic folder = service.GetFolder("\\");
                try { folder.DeleteTask(TaskName, 0); }
                catch (COMException) { /* not there */ }
            }
            finally { Marshal.FinalReleaseComObject(service); }
        }

        private static object Connect()
        {
            var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true);
            dynamic service = Activator.CreateInstance(type);
            service.Connect();
            return service;
        }
    }
}
