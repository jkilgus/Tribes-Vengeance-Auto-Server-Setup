// Tribes Server Host: sets up and runs a Tribes: Vengeance dedicated server with the community fixes.
//   TribesServerHost.exe                     the setup window
//   TribesServerHost.exe --run               runs the server in this folder in the background (what the window and the Windows task start)
//   TribesServerHost.exe --check / --make-downloads   the same as the window's buttons, for a script (writes to logs\server-output.txt)
// Steps that need administrator rights (start with Windows, firewall rules) run as a second copy of this program behind
// a Windows permission prompt: --setup-startup, --remove-startup, --start-task, --stop-task.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Tribes Server Host")]
[assembly: AssemblyDescription("Sets up and runs a Tribes: Vengeance dedicated server with the community fixes")]
[assembly: AssemblyProduct("Tribes Server Host")]
[assembly: AssemblyCompany("Tribes: Vengeance community")]
[assembly: AssemblyCopyright("Free and open source. Source code is included in the download.")]
[assembly: AssemblyVersion("1.0.5.0")]
[assembly: AssemblyFileVersion("1.0.5.0")]
[assembly: AssemblyInformationalVersion("1.0.5")]

namespace TvServerHost
{
    public static class Program
    {
        public const string ExeName = "TribesServerHost.exe";
        public const string Version = "1.0.4";
        public static string SelfPath { get { return Path.GetFullPath(Assembly.GetExecutingAssembly().Location); } }
        public static string SelfDir { get { return Path.GetDirectoryName(SelfPath); } }
        public static string SelfPathIn(string root) { return Path.Combine(root, ExeName); }

        static string Arg(string[] a, int i, string fallback = "") { return a.Length > i ? a[i] : fallback; }

        [STAThread]
        public static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            try
            {
                switch (mode)
                {
                    case "--run": return new Engine(Arg(args, 1, SelfDir), true, null).Run();
                    case "--check": return new Engine(Arg(args, 1, SelfDir), true, null).Check(() => false);
                    case "--make-downloads": return new Engine(Arg(args, 1, SelfDir), true, null).MakeDownloads();
                    case "--setup-startup": return Startup.Setup(args[1], args[2], Arg(args, 3), int.Parse(Arg(args, 4, "0")), Arg(args, 5));
                    case "--remove-startup": return Startup.Remove(args[1], args[2]);
                    case "--start-task": { string o; return Startup.Tool(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"" + args[1] + "\"", out o); }
                    case "--stop-task": { string o; return Startup.Tool(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/end /tn \"" + args[1] + "\"", out o); }
                    case "--write-config": return WriteConfigOnly(args[1]);   // for testing: writes the game's ini files and exits
                }
            }
            catch (Exception e)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "TribesServerHost-error.txt"), DateTime.Now + "  " + mode + "  " + e + "\r\n"); } catch { }
                return 1;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Oops(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Oops(e.ExceptionObject as Exception);
            Application.Run(new MainForm());
            return 0;
        }

        static void Oops(Exception e)
        {
            try { MessageBox.Show("Something went wrong in Tribes Server Host:\r\n\r\n" + (e == null ? "unknown error" : e.Message) + "\r\n\r\n" + (e == null ? "" : e.StackTrace), "Tribes Server Host", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        }

        static int WriteConfigOnly(string root)
        {
            var en = new Engine(root, false, (t, c) => Console.WriteLine(t));
            try { var s = en.ReadSettings(); en.WriteConfig(s, en.GetGoodMaps(s), ""); Console.WriteLine("Mods: " + string.Join(",", s.Mods)); return 0; }
            catch (StopException e) { Console.WriteLine("STOP: " + e.Message); return 1; }
        }
    }
}
