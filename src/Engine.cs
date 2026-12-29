// The server engine: runs the Tribes: Vengeance dedicated server and watches it.
// This is a line-by-line C# port of server.ps1, the script our live servers ran, so it behaves the same:
//   Run()            runs the server, restarts it after a crash, stops if it keeps crashing or loops maps
//   Check()          loads every map in settings\server.txt once and says which ones work
//   MakeDownloads()  makes the compressed copies in the downloads folder that are missing or out of date
// Everything it needs is in the server folder: settings\server.txt, settings\commands.txt and the other settings files.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace TvServerHost
{
    public enum Tone { Normal, Good, Warn, Bad }

    // Thrown to stop with a message (server.ps1's Stop-WithMessage).
    public sealed class StopException : Exception { public StopException(string m) : base(m) { } }

    public sealed class ServerSettings
    {
        public Dictionary<string, string> V = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Maps = new List<string>();
        public List<string> Mods = new List<string>();
        public string this[string k] { get { return V[k]; } set { V[k] = value; } }
        public bool Is(string k) { return string.Equals(V[k], "True", StringComparison.OrdinalIgnoreCase); }
        public bool HasMod(string m) { return Mods.Contains(m, StringComparer.OrdinalIgnoreCase); }
    }

    public sealed class NeededFile { public string Name; public FileInfo File; public bool Ready; }

    public sealed class Engine
    {
        const RegexOptions I = RegexOptions.IgnoreCase;            // PowerShell's -match / -replace ignore case
        public static readonly Encoding Ansi = Encoding.GetEncoding(1252);

        public readonly string Root, Bin, Set, Logs, Exe, Log, TickIni, OutFile, StopFile;
        readonly bool toFile;
        readonly Action<string, Tone> sink;
        public int QuickSeconds = 180, MaxQuickCrashes = 3, MaxMapLoads = 6, MapLoadSeconds = 180;

        // The extra mods that players download, with the names of their files (order matters: it is the ini order).
        public static readonly string[][] Packages = {
            new[] { "MoveRate", "MoveRate" }, new[] { "xStats", "promod_v1rc7_b3", "xStats_c1" }, new[] { "TestPanel", "TestPanel" }, new[] { "SuperTank", "SuperTank" }, new[] { "QuickAdmin", "QuickAdmin" } };
        // What promod needs. With Promod=False these stay out, and the game plays with its original settings.
        public static readonly string[] PromodPackages = { "promod_v1rc7", "meta_cracked", "AutoExec" };
        // The weapons whose raise time isn't already zero in the stock game.
        public static readonly string[] InstantSwitchWeapons = { "WeaponSpinfusor", "WeaponGrenadeLauncher", "WeaponMortar", "WeaponBlaster", "WeaponBurner" };
        // Server-only mods (no client download) whose .u file is named differently from the setting.
        static readonly Dictionary<string, string> ServerOnlyFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "StatsReport", "TribesVengeanceServerStatus" } };

        public Engine(string root, bool logToFile, Action<string, Tone> say)
        {
            Root = root.TrimEnd('\\', '/');
            Bin = Path.Combine(Root, "Program", "Bin"); Set = Path.Combine(Root, "settings"); Logs = Path.Combine(Root, "logs");
            Exe = Path.Combine(Bin, "TV_CD_DVD.exe"); Log = Path.Combine(Bin, "server.log"); TickIni = Path.Combine(Bin, "ServerTick.ini");
            OutFile = Path.Combine(Logs, "server-output.txt"); StopFile = Path.Combine(Logs, "stop-request");
            toFile = logToFile; sink = say;
            if (toFile)
            {
                Directory.CreateDirectory(Logs);
                try { if (File.Exists(OutFile)) { var keep = File.ReadAllLines(OutFile); if (keep.Length > 1000) File.WriteAllLines(OutFile, keep.Skip(keep.Length - 1000).ToArray()); } } catch { }
            }
        }

        public void Say(string t, Tone c = Tone.Normal)
        {
            if (sink != null) { try { sink(t, c); } catch { } }
            if (toFile) { try { File.AppendAllText(OutFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + t + "\r\n"); } catch { } }
        }
        static StopException Stop(string t) { return new StopException(t); }

        static IEnumerable<string> ModPackages(IEnumerable<string> mods)
        {
            foreach (var p in Packages) if (mods.Contains(p[0], StringComparer.OrdinalIgnoreCase)) for (int i = 1; i < p.Length; i++) yield return p[i];
        }

        // ------------------------------------------------------------------ settings\server.txt
        public static ServerSettings Defaults()
        {
            var s = new ServerSettings();
            foreach (var kv in new[] { "ServerName=Tribes server", "MaxPlayers=16", "MaxSpectators=2", "Port=7777", "TickRate=140", "GamePassword=", "DownloadURL=", "DownloadHost=",
                "Promod=True", "ReducedFog=True", "BucklerDeflect=False", "LagComp=False", "MoveRate=0", "WeaponSwitchLagFix=True", "xStats=False", "TestPanel=False", "SuperTank=False", "QuickAdmin=True", "StatsReport=False", "InstantSwitch=True" })
            { int e = kv.IndexOf('='); s.V[kv.Substring(0, e)] = kv.Substring(e + 1); }
            return s;
        }

        // Reads server.txt without judging it (for the window to fill itself in). Unknown lines are skipped.
        public static ServerSettings ReadLoose(string file)
        {
            var s = Defaults();
            foreach (var l in File.ReadAllLines(file))
            {
                var m = Regex.Match(l, @"^\s*(\w+)\s*=\s*(.*?)\s*$");
                if (!m.Success || Regex.IsMatch(l, @"^\s*(;|$)")) continue;
                string k = m.Groups[1].Value, v = m.Groups[2].Value;
                if (string.Equals(k, "Maps", StringComparison.OrdinalIgnoreCase)) s.Maps.Add(Regex.Replace(v, @"\.tvm$", "", I));
                else if (s.V.ContainsKey(k)) s.V[k] = v;
            }
            return s;
        }

        public ServerSettings ReadSettings(int port = 0)
        {
            var s = Defaults();
            foreach (var l in File.ReadAllLines(Path.Combine(Set, "server.txt")))
            {
                if (Regex.IsMatch(l, @"^\s*(;|$)")) continue;
                var m = Regex.Match(l, @"^\s*(\w+)\s*=\s*(.*?)\s*$");
                if (!m.Success) throw Stop("settings\\server.txt has a line I don't understand: " + l);
                string k = m.Groups[1].Value, v = m.Groups[2].Value;
                if (string.Equals(k, "Maps", StringComparison.OrdinalIgnoreCase)) s.Maps.Add(Regex.Replace(v, @"\.tvm$", "", I));
                else if (s.V.ContainsKey(k)) s.V[k] = v;
                else throw Stop("settings\\server.txt has an unknown setting: " + k);
            }
            foreach (var k in new[] { "MaxPlayers", "MaxSpectators", "Port" }) if (!Regex.IsMatch(s[k], @"^\d+$")) throw Stop(k + " in settings\\server.txt must be a number.");
            if (!Regex.IsMatch(s["TickRate"], @"^\d{2,3}$") || int.Parse(s["TickRate"]) < 20 || int.Parse(s["TickRate"]) > 200) throw Stop("TickRate in settings\\server.txt must be a number from 20 to 200.");
            foreach (var k in new[] { "Promod", "ReducedFog", "BucklerDeflect", "LagComp", "WeaponSwitchLagFix", "xStats", "TestPanel", "SuperTank", "QuickAdmin", "StatsReport", "InstantSwitch" })
                if (!string.Equals(s[k], "True", StringComparison.OrdinalIgnoreCase) && !string.Equals(s[k], "False", StringComparison.OrdinalIgnoreCase)) throw Stop(k + " in settings\\server.txt must be True or False.");
            if (!Regex.IsMatch(s["MoveRate"], @"^\d{1,3}$") || (int.Parse(s["MoveRate"]) != 0 && (int.Parse(s["MoveRate"]) < 30 || int.Parse(s["MoveRate"]) > 250))) throw Stop("MoveRate in settings\\server.txt must be 0 (off) or a number from 30 to 250.");
            if (!s.Is("Promod") && s.Is("xStats")) throw Stop("xStats in settings\\server.txt needs promod, so with Promod=False it must be False too.");
            var on = new List<string>();
            if (s.Is("BucklerDeflect")) on.Add("BucklerDisc"); if (s.Is("LagComp")) on.Add("LagComp"); if (int.Parse(s["MoveRate"]) != 0) on.Add("MoveRate");
            if (s.Is("xStats")) on.Add("xStats"); if (s.Is("TestPanel")) on.Add("TestPanel"); if (s.Is("SuperTank")) on.Add("SuperTank"); if (s.Is("QuickAdmin")) on.Add("QuickAdmin"); if (s.Is("StatsReport")) on.Add("StatsReport");
            // A mod whose file is missing is left out, and the server starts without it.
            foreach (var m in on)
            {
                string[] files = m == "xStats" ? Packages[1].Skip(1).ToArray() : ServerOnlyFiles.ContainsKey(m) ? new[] { ServerOnlyFiles[m] } : new[] { m };
                var gone = files.Where(f => !File.Exists(Path.Combine(Bin, f + ".u"))).ToList();
                if (gone.Count > 0) Say("Program\\Bin\\" + gone[0] + ".u isn't there, so the server runs without " + m + ".", Tone.Warn);
                else if (m != "MoveRate" && m != "StatsReport" && m != "QuickAdmin" && !File.Exists(Path.Combine(Set, m + ".ini"))) Say("settings\\" + m + ".ini isn't there, so the server runs without " + m + ".", Tone.Warn);
                else s.Mods.Add(m);
            }
            if (port != 0) s["Port"] = port.ToString();
            return s;
        }

        // The commands that the ServerTick mod runs on every map, after AutoExec: settings\commands.txt and the tick rate.
        public List<string> GetCommands(ServerSettings s)
        {
            var r = new List<string> { "set IpDrv.TcpNetDriver NetServerMaxTickRate " + s["TickRate"], "set IpDrv.TcpNetDriver LanServerMaxTickRate " + s["TickRate"] };
            string f = Path.Combine(Set, "commands.txt");
            foreach (var l in File.Exists(f) ? File.ReadAllLines(f, Ansi) : new string[0])
            {
                if (Regex.IsMatch(l, @"^\s*(;|$)")) continue;
                var m = Regex.Match(l, @"^\s*(set\s+[\w.]+\s+[\w()]+\s+\S.*?)\s*$", I);
                if (!m.Success) throw Stop("settings\\commands.txt has a line that isn't a set command: " + l);
                r.Add(Regex.Replace(m.Groups[1].Value, @"^set\s+(\S+)\s+(\S+)\s+", "set $1 $2 ", I));
            }
            // Instant weapon switch: the slow weapons come up ready to fire at once (stock 0.3 s). Last, so it wins over commands.txt.
            if (s.Is("InstantSwitch")) foreach (var w in InstantSwitchWeapons) r.Add("set EquipmentClasses." + w + " equipDuration 0");
            return r;
        }

        // A map that isn't there is how a rotation gets stuck, so missing ones are left out before the server starts.
        public List<string> GetGoodMaps(ServerSettings s)
        {
            var good = new List<string>();
            foreach (var m in s.Maps)
            {
                if (File.Exists(Path.Combine(Root, "Content", "Maps", m + ".tvm"))) good.Add(m);
                else Say("Skipping " + m + ", because Content\\Maps\\" + m + ".tvm isn't there.", Tone.Warn);
            }
            if (good.Count == 0) throw Stop("None of the maps in settings\\server.txt are in Content\\Maps.");
            return good;
        }

        // The game's own ini files are written from scratch at every start, so a setting that went wrong can't survive a restart.
        public void WriteConfig(ServerSettings s, IList<string> maps, string url = "")
        {
            string t = File.ReadAllText(Path.Combine(Set, "base.ini"), Ansi);
            t = t.Replace("@ServerName@", s["ServerName"]).Replace("@MaxPlayers@", s["MaxPlayers"]).Replace("@MaxSpectators@", s["MaxSpectators"]).Replace("@Port@", s["Port"])
                 .Replace("@TickRate@", s["TickRate"]).Replace("@GamePassword@", s["GamePassword"]).Replace("@DownloadURL@", url)
                 .Replace("@Maps@", string.Join("\r\n", maps.Select(m => "Maps=" + m)));
            // The extra mods from server.txt.
            var actors = new[] { new[] { "BucklerDisc", "BucklerDisc.BucklerDiscMutator" }, new[] { "xStats", "xStats_c1.Main" }, new[] { "TestPanel", "TestPanel.TestPanelMutator" },
                                 new[] { "SuperTank", "SuperTank.SuperTankMutator" }, new[] { "QuickAdmin", "QuickAdmin.QuickAdminInfo" }, new[] { "StatsReport", "TribesVengeanceServerStatus.SSLink" } };
            string a = string.Concat(actors.Where(x => s.HasMod(x[0])).Select(x => "ServerActors=" + x[1] + "\r\n"));
            string g = string.Concat(ModPackages(s.Mods).Select(p => "ServerPackages=" + p + "\r\n"));
            t = t.Replace("ServerActors=ServerTick.ServerTick\r\n", "ServerActors=ServerTick.ServerTick\r\n" + a).Replace("ServerPackages=NoFog\r\n", "ServerPackages=NoFog\r\n" + g);
            if (s.HasMod("MoveRate")) File.WriteAllText(Path.Combine(Bin, "MoveRate.ini"), "[MoveRate.MoveRateMutator]\r\nMoveRate=" + s["MoveRate"] + "\r\nSelfPackage=MoveRate\r\nbPredictSwitch=" + (s.Is("WeaponSwitchLagFix") ? "True" : "False") + "\r\n", Ansi);
            // TestPanelChanges.ini isn't touched here: it holds what an admin changed with the sliders, and the normal values.
            foreach (var m in new[] { "BucklerDisc", "LagComp", "xStats", "TestPanel", "SuperTank" }) if (s.HasMod(m)) CopyOver(Path.Combine(Set, m + ".ini"), Path.Combine(Bin, m + ".ini"));
            if (!s.Is("Promod")) { t = t.Replace("ServerActors=AutoExec.AutoExec\r\n", ""); foreach (var m in PromodPackages) t = t.Replace("ServerPackages=" + m + "\r\n", ""); }
            // No-fog (Reduced Fog) is in base.ini as an always-on mod; turning it off takes its two lines back out (the injected mod lines after them stay).
            if (!s.Is("ReducedFog")) { t = t.Replace("ServerActors=NoFog.NoFogMutator\r\n", ""); t = t.Replace("ServerPackages=NoFog\r\n", ""); }
            WriteOver(Path.Combine(Bin, "TV_CD_DVD.ini"), t);
            // The game throws its ini away if Default.ini is newer, which can happen after copying the folder.
            foreach (var f in new[] { "Default.ini", "DefUser.ini" }) { string p = Path.Combine(Bin, f); ClearReadOnly(p); File.SetLastWriteTime(p, new DateTime(2004, 9, 22)); }
            CopyOver(Path.Combine(Bin, "DefUser.ini"), Path.Combine(Bin, "User.ini"));
            File.SetLastWriteTime(Path.Combine(Bin, "User.ini"), DateTime.Now);
            if (s.Is("Promod")) foreach (var f in new[] { "promod.ini", "meta.ini" }) CopyOver(Path.Combine(Set, f), Path.Combine(Bin, f));
            // promod has midair stats of its own. With xStats on they would count the same hits again, so they are turned off.
            if (s.HasMod("xStats"))
            {
                string f = Path.Combine(Bin, "promod.ini"); string x = File.ReadAllText(f, Ansi);
                x = Regex.Replace(x, @"(?s)(\[promod_v1rc7\.promod\][^\[]*?\nBonusStatsOn=)True", "${1}False"); File.WriteAllText(f, x, Ansi);
            }
            // The ServerTick mod runs these commands after AutoExec on every map, and measures the real tick rate.
            var tick = new StringBuilder();
            tick.Append("[ServerTick.ServerTick]\r\nRate=" + s["TickRate"] + "\r\nAverage=0\r\nLowMinutes=0\r\nbRegisterStats=" + (s.HasMod("xStats") ? "True" : "False") + "\r\n");
            foreach (var c in GetCommands(s)) tick.Append("Commands=" + c + "\r\n");
            foreach (var m in s.Mods) if (m == "LagComp" || m == "MoveRate") tick.Append("Mutators=" + m + "." + m + "Mutator\r\n");
            WriteOver(TickIni, tick.ToString());
            // Out of the box the admin login is Admin / Admin, so every install gets its own password.
            string pw = AdminPassword(Set);
            if (!Regex.IsMatch(pw, "^[A-Za-z0-9]{6,}$")) throw Stop("settings\\admin-password.txt must hold one password of at least 6 letters and numbers.");
            WriteOver(Path.Combine(Bin, "TribesAdmin.ini"), "[TribesAdmin.TribesAdminConfigIni]\r\nAdminUsers=(AdminName=\"Admin\",Password=\"" + pw + "\",Privileges=\"\",Groups=(\"Admin\"),ManagedGroups=())\r\nAdminGroups=(GroupName=\"Admin\",Privileges=\"\",GameSecLevel=255)\r\n");
        }

        // Makes settings\admin-password.txt the first time, and returns the password in it.
        public static string AdminPassword(string setDir)
        {
            string pf = Path.Combine(setDir, "admin-password.txt");
            if (!File.Exists(pf))
            {
                char[] c = "abcdefghjkmnpqrstuvwxyz23456789".ToCharArray(); byte[] b = new byte[12];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
                File.WriteAllText(pf, new string(b.Select(x => c[x % c.Length]).ToArray()));
            }
            return File.ReadAllText(pf).Trim();
        }

        static void ClearReadOnly(string p) { try { if (File.Exists(p)) { var a = File.GetAttributes(p); if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(p, a & ~FileAttributes.ReadOnly); } } catch { } }
        void WriteOver(string p, string text) { ClearReadOnly(p); File.WriteAllText(p, text, Ansi); }
        static void CopyOver(string from, string to) { ClearReadOnly(to); File.Copy(from, to, true); }

        // ------------------------------------------------------------------ the game process
        // The game server's own window is hidden and can't be closed, so Windows is told to end the server together with this program.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, byte[] i, int l);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
        static IntPtr job = IntPtr.Zero;
        static IntPtr Job()
        {
            if (job == IntPtr.Zero)
            {
                job = CreateJobObject(IntPtr.Zero, null);
                byte[] info = new byte[IntPtr.Size == 8 ? 144 : 112]; info[17] = 0x20;   // 0x2000 = end with the job
                SetInformationJobObject(job, 9, info, info.Length);
            }
            return job;
        }

        // -newwindow: without it the game hands the map to a Tribes game that is already open on this PC, and quits.
        Process StartGame(string map)
        {
            try { File.Delete(Log); } catch { }
            var p = Process.Start(new ProcessStartInfo(Exe, map + "?game=GameClasses.ModeCTF -server -newwindow -norunaway -log=server.log -forcelogflush")
            { WorkingDirectory = Bin, WindowStyle = ProcessWindowStyle.Minimized, UseShellExecute = true });
            if (!AssignProcessToJobObject(Job(), p.Handle)) Say("Closing this program won't stop the server. Use Task Manager to end TV_CD_DVD.exe.", Tone.Warn);
            return p;
        }

        static void StopGame(Process p) { try { if (!p.HasExited) { p.Kill(); p.WaitForExit(10000); } } catch { } }

        public string ReadLog()
        {
            if (!File.Exists(Log)) return "";
            try { using (var f = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f, Ansi)) return r.ReadToEnd(); }
            catch { return ""; }
        }

        string SaveLog(string why)
        {
            string t = Regex.Replace(Regex.Replace(ReadLog(), @"(?im)^(.*DoLogin:).*$", "$1 (hidden)"), @"(?im)^(.*AdminLogin ).*$", "$1(hidden)");
            if (t.Length == 0) return "no log was written";
            Directory.CreateDirectory(Logs);
            string f = Path.Combine(Logs, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + why + ".log");
            File.WriteAllText(f, t, Ansi);
            foreach (var old in new DirectoryInfo(Logs).GetFiles("*.log").OrderByDescending(x => x.LastWriteTime).Skip(40)) { try { old.Delete(); } catch { } }
            return f;
        }

        static string LastMap(string t) { var m = Regex.Matches(t, @"(?m)LoadMap: ([^?\r\n]+)"); return m.Count > 0 ? m[m.Count - 1].Groups[1].Value : "none"; }
        static bool IsCrashText(string t) { return Regex.IsMatch(t, @"(?m)^(Critical|History): ", I); }
        // "Bringing Level" is written once a map has loaded and play is starting.
        static bool IsUp(string t) { return t.IndexOf("Bringing Level", StringComparison.OrdinalIgnoreCase) >= 0; }

        // What to say when the real tick rate stayed more than 15% below the setting for 3 minutes in a row, or nothing.
        // The game never goes above 120, so a higher setting counts as 120.
        string SlowText(ServerSettings s)
        {
            string i; try { i = File.ReadAllText(TickIni, Ansi); } catch { return ""; }
            var low = Regex.Match(i, @"(?m)^LowMinutes=(\d+)", I); if (!low.Success || int.Parse(low.Groups[1].Value) < 3) return "";
            var avg = Regex.Match(i, @"(?m)^Average=(\d+)", I); if (!avg.Success) return "";
            return "This PC can't keep up: the server updates the game " + avg.Groups[1].Value + " times a second instead of " + Math.Min(120, int.Parse(s["TickRate"])) + ". Lower the tick rate, then restart.";
        }

        // Which mods didn't start on this map, by what they write to the log.
        static List<string> MissingMods(string t, ServerSettings s)
        {
            var r = new List<string>();
            Func<string, bool> has = p => Regex.IsMatch(t, p, I);
            if (s.Is("Promod")) { if (!has("AutoExec: ")) r.Add("AutoExec"); if (!has("Registering promod_v1rc7")) r.Add("promod"); }
            if (s.Is("ReducedFog") && !has("NoFog: server sends")) r.Add("NoFog"); if (!has("ServerTick: wants")) r.Add("ServerTick");
            if (s.HasMod("BucklerDisc") && !has("BucklerDisc: bucklers deflect")) r.Add("BucklerDisc");
            if (s.HasMod("LagComp") && !has(@"mutator LagComp\.LagCompMutator is on")) r.Add("LagComp");
            if (s.HasMod("MoveRate") && !has(@"players get the class MoveRate\.MoveRatePC")) r.Add("MoveRate");
            if (s.HasMod("xStats") && (!has("xStats_c1: Startup completed") || !has("ServerTick: the game counts"))) r.Add("xStats");
            if (s.HasMod("TestPanel") && !has(@"TestPanel: [1-9]\d* of \d+ sliders ready")) r.Add("TestPanel");
            if (s.HasMod("SuperTank") && !has("SuperTank: super (tanks|vehicles) are o(n|ff)")) r.Add("SuperTank");
            if (s.HasMod("StatsReport") && !has(@"ServerStatus\] BeginPlay")) r.Add("StatsReport");
            return r;
        }

        // ------------------------------------------------------------------ downloads
        // Every file a player may have to download: the mods, the listed maps, and the player-made packages those need. A package is
        // needed if its name is in the name table of a file that is needed. The original game's files are from 1 October 2004 or earlier.
        static IEnumerable<string> ServerPackagesIn(string f)
        {
            foreach (var l in File.ReadAllLines(f)) { var m = Regex.Match(l, @"^\s*ServerPackages=(\S+)", I); if (m.Success) yield return m.Groups[1].Value; }
        }

        // The names in a package's name table, as one Latin-1 string to search (see NameTableHas).
        public static string NameTableText(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                r.ReadBytes(16); r.BaseStream.Seek(r.ReadInt32(), SeekOrigin.Begin);
                return Encoding.GetEncoding(28591).GetString(r.ReadBytes(2 * 1024 * 1024));
            }
        }
        public static bool NameTableHas(string names, string package)
        {
            return names.IndexOf(((char)(package.Length + 1)).ToString() + package + "\0", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public List<NeededFile> GetDownloadList(IList<string> maps, IList<string> mods, bool promod)
        {
            var have = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            var all = new DirectoryInfo(Bin).GetFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Concat(SortedTree(new DirectoryInfo(Path.Combine(Root, "Content"))));
            foreach (var f in all)
            {
                string e = f.Extension.ToLowerInvariant(); string bn = Path.GetFileNameWithoutExtension(f.Name);
                if ((e == ".u" || e == ".pkg" || e == ".tvm") && !have.ContainsKey(bn)) have[bn] = f;
            }
            var made = have.Values.Where(f => !string.Equals(f.Extension, ".tvm", StringComparison.OrdinalIgnoreCase) && f.LastWriteTime > new DateTime(2004, 10, 2)).ToList();
            var stock = ServerPackagesIn(Path.Combine(Bin, "Default.ini")).ToList();
            var todo = new Queue<FileInfo>(); var need = new Dictionary<string, NeededFile>(StringComparer.OrdinalIgnoreCase);
            var start = ServerPackagesIn(Path.Combine(Set, "base.ini")).Where(n => !stock.Contains(n, StringComparer.OrdinalIgnoreCase) && (promod || !PromodPackages.Contains(n, StringComparer.OrdinalIgnoreCase)))
                        .Concat(ModPackages(mods)).Concat(maps);
            foreach (var n in start) { FileInfo f; if (have.TryGetValue(n, out f)) todo.Enqueue(f); }
            while (todo.Count > 0)
            {
                var f = todo.Dequeue(); if (need.ContainsKey(f.Name)) continue;
                var z = new FileInfo(Path.Combine(Root, "downloads", f.Name + ".uz2"));
                need[f.Name] = new NeededFile { Name = f.Name, File = f, Ready = z.Exists && z.Length > 0 && z.LastWriteTime >= f.LastWriteTime };
                string names = NameTableText(f.FullName);
                foreach (var m in made) if (NameTableHas(names, Path.GetFileNameWithoutExtension(m.Name))) todo.Enqueue(m);
            }
            return need.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Like Get-ChildItem -Recurse: each folder's files, then its subfolders, by name.
        static IEnumerable<FileInfo> SortedTree(DirectoryInfo d)
        {
            if (!d.Exists) yield break;
            var stack = new Stack<DirectoryInfo>(); stack.Push(d);
            while (stack.Count > 0)
            {
                var c = stack.Pop(); FileInfo[] fs; DirectoryInfo[] ds;
                try { fs = c.GetFiles(); ds = c.GetDirectories(); } catch { continue; }
                foreach (var f in fs.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) yield return f;
                foreach (var s in ds.OrderByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase)) stack.Push(s);
            }
        }

        // Starts the download server if there is a DownloadURL and it isn't running yet. Returns the address only if it really hands out
        // files, and otherwise nothing, so players then download through the game.
        DownloadServer dl;
        List<NeededFile> need = new List<NeededFile>();
        string StartDownloads(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            var m = Regex.Match(url, @"^http://[A-Za-z0-9.-]+(:(\d{1,5}))?/?$", I);
            if (!m.Success) { Say("DownloadURL should look like http://example.com:7780/ . Leaving fast downloads off.", Tone.Warn); return ""; }
            int dport = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 80;
            var files = need.Where(n => n.Ready).Select(n => new FileInfo(Path.Combine(Root, "downloads", n.Name + ".uz2"))).ToList();
            if (files.Count > 0 && (dl == null || dl.HasExited))
            {
                Directory.CreateDirectory(Logs);
                dl = DownloadServer.Start(Path.Combine(Root, "downloads"), dport, Path.Combine(Logs, "downloads-errors.txt"));
            }
            var w = Stopwatch.StartNew();
            while (w.Elapsed.TotalSeconds < 15 && files.Count > 0 && !dl.HasExited)
            {
                try
                {
                    var q = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + dport + "/" + files[0].Name); q.Proxy = null; q.Timeout = 2000;
                    long n; using (var r = q.GetResponse()) n = r.ContentLength;
                    if (n == files[0].Length && !dl.HasExited) return url.TrimEnd('/') + "/";
                }
                catch { }
                Thread.Sleep(500);
            }
            if (files.Count > 0) Say("The download server doesn't work on port " + dport + ", so fast downloads are off. See logs\\downloads-errors.txt.", Tone.Warn);
            else Say("The downloads folder has no up-to-date file, so fast downloads are off.", Tone.Warn);
            return "";
        }

        // With DownloadHost, another PC hands out the files. Asks it for every needed file (HEAD) and compares the size with this PC's own
        // copy in downloads. Returns the address, or nothing if that PC doesn't answer, so players then download through the game.
        string TestDownloadHost(string url, string at)
        {
            if (!Regex.IsMatch(url, @"^http://[A-Za-z0-9.-]+(:\d{1,5})?/?$", I)) { Say("DownloadURL should look like http://example.com:7780/ . Leaving fast downloads off.", Tone.Warn); return ""; }
            if (!Regex.IsMatch(at, @"^[A-Za-z0-9.-]+:\d{1,5}$", I)) { Say("DownloadHost should look like 192.168.1.20:7780 . Leaving fast downloads off.", Tone.Warn); return ""; }
            // After a power cut that PC or the network may need a little longer than this one, so it gets a minute.
            var missing = new List<string>(); var different = new List<string>(); int good = 0; var w = Stopwatch.StartNew();
            foreach (var n in need)
            {
                long size = -1;
                for (int tr = 1; size == -1 && (tr <= 2 || w.Elapsed.TotalSeconds < 60); tr++)
                {
                    if (tr > 1) Thread.Sleep(2000);
                    try
                    {
                        var q = (HttpWebRequest)WebRequest.Create("http://" + at + "/" + n.Name + ".uz2"); q.Method = "HEAD"; q.Proxy = null; q.Timeout = 5000; q.KeepAlive = false;
                        using (var r = q.GetResponse()) size = r.ContentLength;
                    }
                    catch (WebException e) { if (e.Response != null) { e.Response.Close(); size = -2; } }
                    catch { }
                }
                if (size == -1) { Say("The download PC at " + at + " doesn't answer, so fast downloads are off until the next restart of the server.", Tone.Warn); return ""; }
                var own = new FileInfo(Path.Combine(Root, "downloads", n.Name + ".uz2"));
                if (size == -2) missing.Add(n.Name); else if (!own.Exists || own.Length != size) different.Add(n.Name); else good++;
            }
            if (missing.Count > 0) Say("Not on the download PC, so slower for players who need them: " + string.Join(", ", missing) + ".", Tone.Warn);
            // A wrong version would keep players from joining, and a missing one only slows them down.
            if (different.Count > 0) { Say("Not the same on the download PC as in the downloads folder here, so fast downloads are off. Copy these there again: " + string.Join(", ", different) + ".", Tone.Warn); return ""; }
            if (good == 0) { Say("The download PC has none of the files, so fast downloads are off.", Tone.Warn); return ""; }
            return url.TrimEnd('/') + "/";
        }

        // ------------------------------------------------------------------ checks before anything starts
        void CheckFolder()
        {
            if (!File.Exists(Exe)) throw Stop("TV_CD_DVD.exe isn't in " + Bin + ". Copy the whole folder, not just part of it.");
            if (Regex.IsMatch(Root, @"\\Program Files", I)) throw Stop("Move this folder out of Program Files, for example to C:\\TribesServer. Windows blocks or hides saved files there.");
        }

        public bool GameAlreadyRunning()
        {
            foreach (var p in Process.GetProcessesByName("TV_CD_DVD"))
            {
                try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) return true; } catch { }
            }
            return false;
        }

        static bool UdpPortInUse(int port)
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(e => e.Port == port);
        }

        // Runs fn and turns a StopException into a red line and exit code 1, like server.ps1's Stop-WithMessage.
        int Guard(Func<int> fn)
        {
            try { return fn(); }
            catch (StopException e) { Say(e.Message, Tone.Bad); return 1; }
            catch (Exception e) { Say("Something went wrong: " + e.Message, Tone.Bad); return 1; }
        }

        // ------------------------------------------------------------------ make-downloads
        public int MakeDownloads()
        {
            return Guard(() =>
            {
                CheckFolder();
                var s = ReadSettings(); string ucc = Path.Combine(Bin, "UCC.exe"); if (!File.Exists(ucc)) throw Stop("UCC.exe isn't in " + Bin + ".");
                string dir = Path.Combine(Root, "downloads"); Directory.CreateDirectory(dir); int bad = 0;
                var todo = GetDownloadList(GetGoodMaps(s), s.Mods, s.Is("Promod")).Where(n => !n.Ready).ToList();
                var own = new[] { "UCC.log", "UCC.ini" }.Select(f => Path.Combine(Bin, f)).Where(f => !File.Exists(f)).ToList();
                foreach (var n in todo)
                {
                    string made = n.File.FullName + ".uz2"; try { File.Delete(made); } catch { }
                    string outp = "";
                    try
                    {
                        var psi = new ProcessStartInfo(ucc, "compress \"..\\.." + n.File.FullName.Substring(Root.Length) + "\"")
                        { WorkingDirectory = Bin, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                        using (var p = Process.Start(psi))
                        {
                            var err = p.StandardError.ReadToEndAsync(); outp = p.StandardOutput.ReadToEnd(); p.WaitForExit(); outp += err.Result;
                        }
                        if (!File.Exists(made) || new FileInfo(made).Length == 0) throw new Exception("UCC.exe made no file. " + outp.Trim());
                        File.SetLastWriteTime(made, DateTime.Now);
                        string to = Path.Combine(dir, n.Name + ".uz2"); if (File.Exists(to)) File.Delete(to); File.Move(made, to);
                        Say(n.Name + "  done", Tone.Good);
                    }
                    catch (Exception e) { bad++; Say(n.Name + "  FAILED: " + e.Message, Tone.Bad); }
                }
                foreach (var f in own) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
                if (bad > 0) throw Stop(bad + " of " + todo.Count + " files failed.");
                Say("The downloads folder is up to date (" + todo.Count + " made).", Tone.Good); return 0;
            });
        }

        // ------------------------------------------------------------------ check every map
        public int Check(Func<bool> cancelled)
        {
            return Guard(() =>
            {
                CheckFolder();
                if (GameAlreadyRunning()) throw Stop("This server is already running. Stop it first, then check the maps.");
                var s = ReadSettings(); var maps = GetGoodMaps(s);
                if (UdpPortInUse(int.Parse(s["Port"]))) throw Stop("Port " + s["Port"] + " is already in use, so another server or program is running on it.");
                int bad = 0;
                foreach (var m in maps)
                {
                    if (cancelled()) throw Stop("Check stopped.");
                    WriteConfig(s, new[] { m }); var p = StartGame(m); var t0 = DateTime.Now; string why = "it took more than 90 seconds"; string t = "";
                    try
                    {
                        while ((DateTime.Now - t0).TotalSeconds < 90)
                        {
                            Thread.Sleep(1000); t = ReadLog();
                            if (cancelled()) throw Stop("Check stopped.");
                            if (p.HasExited) { why = "the server closed"; break; }
                            if (IsCrashText(t)) { why = "the server crashed"; break; }
                            if (IsUp(t) && Regex.IsMatch(t, "Level is Level " + Regex.Escape(m) + @"\.", I)) { why = ""; break; }
                        }
                        if (why.Length == 0) { Thread.Sleep(8000); t = ReadLog(); if (p.HasExited || IsCrashText(t)) why = "it crashed soon after loading"; }
                        var mods = MissingMods(t, s);
                        if (why.Length == 0 && mods.Count > 0) why = "these mods didn't start: " + string.Join(", ", mods);
                        long mb = 0; try { if (!p.HasExited) { p.Refresh(); mb = p.WorkingSet64 / (1024 * 1024); } } catch { }
                        StopGame(p);
                        if (why.Length > 0) { bad++; Say(m + "  FAILED: " + why + ". Log: " + SaveLog("check-" + m), Tone.Bad); } else Say(m + "  OK (" + mb + " MB)", Tone.Good);
                    }
                    finally { StopGame(p); }
                }
                if (bad > 0) throw Stop(bad + " of " + maps.Count + " maps failed.");
                Say("All " + maps.Count + " maps loaded with the mods running.", Tone.Good); return 0;
            });
        }

        // ------------------------------------------------------------------ run the server
        public static string MutexName(string port) { return "Global\\TribesServer-" + port; }

        bool StopAsked() { try { if (File.Exists(StopFile)) { File.Delete(StopFile); return true; } } catch { } return false; }
        // Sleeps, but wakes early when the window asks the server to stop.
        bool SleepOrStop(int ms) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (StopAsked()) return true; Thread.Sleep(Math.Min(500, ms)); } return StopAsked(); }

        public int Run(int port = 0)
        {
            Mutex one = null;
            try
            {
                return Guard(() =>
                {
                    CheckFolder();
                    if (GameAlreadyRunning()) throw Stop("This server is already running. Stop it first.");
                    var s = ReadSettings(port); var maps = GetGoodMaps(s);
                    if (UdpPortInUse(int.Parse(s["Port"]))) throw Stop("Port " + s["Port"] + " is already in use, so another server or program is running on it.");
                    // Only one copy may run the server, also while it waits between a crash and the next start.
                    bool free;
                    try { one = new Mutex(false, MutexName(s["Port"])); try { free = one.WaitOne(0); } catch (AbandonedMutexException) { free = true; } }
                    catch (UnauthorizedAccessException) { free = false; }
                    if (!free) { one = null; throw Stop("This server is already running."); }
                    try { File.Delete(StopFile); } catch { }

                    bool slowSaid = false;
                    if (s["DownloadURL"].Length > 0)
                    {
                        need = GetDownloadList(maps, s.Mods, s.Is("Promod")); var slow = need.Where(n => !n.Ready).Select(n => n.Name).ToList();
                        if (slow.Count > 0) Say("Downloads will be slower for players who need these, because there is no up-to-date .uz2 of them: " + string.Join(", ", slow) + ". Use \"Make download files\", then restart.", Tone.Warn);
                    }
                    int quick = 0;
                    while (true)
                    {
                        string url = s["DownloadURL"].Length > 0 && s["DownloadHost"].Length > 0 ? TestDownloadHost(s["DownloadURL"], s["DownloadHost"]) : StartDownloads(s["DownloadURL"]);
                        if (url.Length > 0) Say("Fast downloads are on: " + url);
                        WriteConfig(s, maps, url);
                        var p = StartGame(maps[0]); var t0 = DateTime.Now; var loads = new List<DateTime>(); int seen = 0; bool said = false; DateTime? upAt = null; string why = ""; string t = "";
                        Say("Starting on port " + s["Port"] + " with " + maps[0] + "...");
                        while (true)
                        {
                            if (SleepOrStop(2000)) { StopGame(p); Say("The server was stopped."); return 0; }
                            t = ReadLog();
                            if (url.Length > 0 && dl != null && dl.HasExited) { Say("The download server stopped, so starting it again.", Tone.Warn); url = StartDownloads(url); }
                            int n = Regex.Matches(t, @"(?m)LoadMap: (?!Entry)").Count;
                            while (seen < n) { loads.Add(DateTime.Now); seen++; if (seen > 1) Say("Map: " + LastMap(t)); }
                            if (!said && IsUp(t)) { said = true; upAt = DateTime.Now; Say("The server is up.", Tone.Good); }
                            if (upAt.HasValue && (DateTime.Now - upAt.Value).TotalSeconds >= 10)
                            {
                                upAt = null; var mods = MissingMods(t, s);
                                if (mods.Count > 0) Say("These mods didn't start: " + string.Join(", ", mods) + ".", Tone.Warn); else if (s.Mods.Count > 0) Say("All mods are running, with " + string.Join(", ", s.Mods) + ".");
                            }
                            if (!slowSaid) { string slow = SlowText(s); if (slow.Length > 0) { slowSaid = true; Say(slow, Tone.Warn); } }
                            if (p.HasExited) { if (Regex.IsMatch(t, "ID_NotifyExit|appRequestExit", I)) { Say("The server was closed. Done."); return 0; } why = "closed by itself"; break; }
                            if (IsCrashText(t)) { Thread.Sleep(2000); why = "crashed"; break; }
                            if (!said && (DateTime.Now - t0).TotalSeconds > 120) { why = "didn't finish loading in 2 minutes"; break; }
                            if (loads.Count(x => (DateTime.Now - x).TotalSeconds < MapLoadSeconds) >= MaxMapLoads)
                            {
                                StopGame(p); string lf = SaveLog("map-loop");
                                throw Stop("Stopped: the server loaded " + MaxMapLoads + " maps in under " + Math.Ceiling(MapLoadSeconds / 60.0) + " minutes, so it was looping. Last map: " + LastMap(t) + ". Log: " + lf);
                            }
                        }
                        t = ReadLog(); StopGame(p); double up = (DateTime.Now - t0).TotalSeconds; string f = SaveLog("crash");
                        if (up < QuickSeconds) quick++; else quick = 0;
                        Say("The server " + why + " after " + (int)up + " seconds. Last map: " + LastMap(t) + ". Log: " + f, Tone.Warn);
                        if (quick >= MaxQuickCrashes)
                        {
                            Say("The last lines of the log:", Tone.Warn);
                            foreach (var l in Regex.Split(t, "\r?\n").Where(x => x.Length > 0).Reverse().Take(15).Reverse()) Say("    " + l);
                            throw Stop("Stopped: it failed " + quick + " times in a row, so restarting won't help. Send the log above to whoever helps you with the server.");
                        }
                        Say("Restarting in 10 seconds.");
                        if (SleepOrStop(10000)) { Say("The server was stopped."); return 0; }
                    }
                });
            }
            finally
            {
                if (dl != null) dl.Stop();
                if (one != null) { try { one.ReleaseMutex(); } catch { } one.Dispose(); }
            }
        }
    }
}
