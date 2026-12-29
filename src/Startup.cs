// Start-with-Windows (a scheduled task) and the firewall rules: the only things that need administrator rights.
// The window runs this program a second time with a Windows permission prompt (runas) just for these steps.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace TvServerHost
{
    public static class Startup
    {
        public static string TaskName(string serverName, string root)
        {
            var clean = new string(serverName.Select(c => "\\/:*?\"<>|".IndexOf(c) >= 0 || char.IsControl(c) ? ' ' : c).ToArray()).Trim();
            if (clean.Length == 0) clean = Path.GetFileName(root.TrimEnd('\\'));
            if (clean.Length > 60) clean = clean.Substring(0, 60).Trim();
            return "Tribes Server - " + clean;
        }

        public static string TaskFile(string root) { return Path.Combine(root, "settings", "task.txt"); }
        public static string SavedTask(string root) { try { var t = File.ReadAllText(TaskFile(root)).Trim(); return t.Length > 0 ? t : null; } catch { return null; } }

        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        // Runs a Windows tool hidden and returns its exit code and output.
        public static int Tool(string exe, string args, out string output)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            try
            {
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync(); output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); output = (output + err.Result).Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception e) { output = e.Message; return -1; }
        }
        static string Sys(string exe) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe); }

        // The task as Windows has it, or null if it isn't there or this user may not read it.
        public static string QueryTask(string task)
        {
            string o; return Tool(Sys("schtasks.exe"), "/query /tn \"" + task + "\" /xml", out o) == 0 ? o : null;
        }

        // True if the task is there and starts this server folder's own copy of the program.
        public static bool TaskIsCurrent(string task, string root)
        {
            var x = QueryTask(task);
            return x != null && x.IndexOf(SecurityElement.Escape(Path.Combine(root, Program.ExeName)), StringComparison.OrdinalIgnoreCase) >= 0
                   && x.IndexOf("<Arguments>--run</Arguments>", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Runs this program again with administrator rights for one step. Returns its exit code, or -2 if the prompt was declined.
        public static int RunElevated(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Program.SelfPath, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }))
                { p.WaitForExit(); return p.ExitCode; }
            }
            catch (System.ComponentModel.Win32Exception) { return -2; }
        }

        static string TaskXml(string root, string userSid, bool withSd)
        {
            string exe = SecurityElement.Escape(Path.Combine(root, Program.ExeName)), dir = SecurityElement.Escape(root);
            // The security line lets the person who set the server up start and stop its task later without a permission prompt.
            string sd = withSd && userSid.Length > 0 ? "<SecurityDescriptor>D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;AU)(A;;FA;;;" + SecurityElement.Escape(userSid) + ")</SecurityDescriptor>" : "";
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
"  <RegistrationInfo><Description>Runs the Tribes: Vengeance game server in " + dir + " (set up by Tribes Server Host).</Description>" + sd + "</RegistrationInfo>\r\n" +
"  <Triggers><BootTrigger><Enabled>true</Enabled><Delay>PT30S</Delay></BootTrigger></Triggers>\r\n" +
"  <Principals><Principal id=\"Author\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
"  <Settings>\r\n" +
"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
"    <AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>true</StartWhenAvailable>\r\n" +
"    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n" +
"    <AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
"    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
"    <Priority>4</Priority>\r\n" +
"  </Settings>\r\n" +
"  <Actions Context=\"Author\"><Exec><Command>\"" + exe + "\"</Command><Arguments>--run</Arguments><WorkingDirectory>" + dir + "</WorkingDirectory></Exec></Actions>\r\n" +
"</Task>\r\n";
        }

        static void FirewallRules(string task, string root, int downloadPort, StringBuilder log)
        {
            string fw = Sys("netsh.exe"), o;
            foreach (var suffix in new[] { " (game)", " (downloads)" }) Tool(fw, "advfirewall firewall delete rule name=\"" + task + suffix + "\"", out o);
            string game = Path.Combine(root, "Program", "Bin", "TV_CD_DVD.exe");
            if (Tool(fw, "advfirewall firewall add rule name=\"" + task + " (game)\" dir=in action=allow program=\"" + game + "\" enable=yes profile=any", out o) != 0) log.AppendLine("Firewall rule for the game not added: " + o);
            if (downloadPort > 0 && Tool(fw, "advfirewall firewall add rule name=\"" + task + " (downloads)\" dir=in action=allow protocol=TCP localport=" + downloadPort + " program=\"" + Program.SelfPathIn(root) + "\" enable=yes profile=any", out o) != 0)
                log.AppendLine("Firewall rule for downloads not added: " + o);
        }

        // --setup-startup <root> <task> <userSid> <downloadPort> [<old task>]   (runs elevated)
        public static int Setup(string root, string task, string userSid, int downloadPort, string oldTask)
        {
            var log = new StringBuilder(); string o;
            string schtasks = Sys("schtasks.exe"), tmp = Path.Combine(Path.GetTempPath(), "TribesServerHost-task.xml");
            if (!string.IsNullOrEmpty(oldTask) && !string.Equals(oldTask, task, StringComparison.OrdinalIgnoreCase))
            {
                Tool(schtasks, "/delete /tn \"" + oldTask + "\" /f", out o);
                foreach (var suffix in new[] { " (game)", " (downloads)" }) Tool(Sys("netsh.exe"), "advfirewall firewall delete rule name=\"" + oldTask + suffix + "\"", out o);
            }
            int rc = -1;
            foreach (bool sd in new[] { true, false })
            {
                File.WriteAllText(tmp, TaskXml(root, userSid, sd), Encoding.Unicode);
                rc = Tool(schtasks, "/create /tn \"" + task + "\" /xml \"" + tmp + "\" /f", out o);
                if (rc == 0) break;
                log.AppendLine("schtasks: " + o);
            }
            try { File.Delete(tmp); } catch { }
            if (rc == 0)
            {
                File.WriteAllText(TaskFile(root), task, Encoding.ASCII);
                FirewallRules(task, root, downloadPort, log);
            }
            WriteResult(root, log.ToString());
            return rc == 0 ? 0 : 1;
        }

        // --remove-startup <root> <task>   (runs elevated)
        public static int Remove(string root, string task)
        {
            string o; var log = new StringBuilder();
            int rc = Tool(Sys("schtasks.exe"), "/delete /tn \"" + task + "\" /f", out o);
            if (rc != 0 && QueryTask(task) != null) log.AppendLine("schtasks: " + o);
            foreach (var suffix in new[] { " (game)", " (downloads)" }) Tool(Sys("netsh.exe"), "advfirewall firewall delete rule name=\"" + task + suffix + "\"", out o);
            bool gone = QueryTask(task) == null;
            if (gone) { try { File.Delete(TaskFile(root)); } catch { } }
            WriteResult(root, log.ToString());
            return gone ? 0 : 1;
        }

        // The elevated copy has no window, so it leaves what went wrong in a file for the window to show.
        public static string ResultFile(string root) { return Path.Combine(root, "logs", "startup-setup.txt"); }
        static void WriteResult(string root, string text)
        {
            try { Directory.CreateDirectory(Path.Combine(root, "logs")); File.WriteAllText(ResultFile(root), text); } catch { }
        }
    }
}
