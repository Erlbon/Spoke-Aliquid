// Moved to Spoke-Indago on 11 Dec 2026 from Roda (src/Roda.Search.Host/LogonTask.cs); the dates and cards below are Roda's.
using System;
using System.Runtime.InteropServices;
using System.Security;

namespace Indago.Host
{
    /// <summary>
    /// The Task Scheduler task "Roda search" (822A): at the user's logon, run RodaSearchHost.exe with the highest rights
    /// the user has, with no time limit. Registered through the Task Scheduler COM API, so no file is written.
    /// </summary>
    internal static class LogonTask
    {
        public const string TaskName = "Roda search";

        private const int TASK_CREATE_OR_UPDATE = 6;
        private const int TASK_LOGON_INTERACTIVE_TOKEN = 3;

        public static void Install(string user, string exePath)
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
                task.Run(null);
            }
            finally { Marshal.FinalReleaseComObject(service); }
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
