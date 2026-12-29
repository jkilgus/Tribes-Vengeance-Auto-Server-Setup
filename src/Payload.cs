// The files that travel inside the .exe: our server mods (.u) and the settings templates from the live servers.
// They are plain embedded resources: open the .exe's source folder (src\payload) to see each one.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace TvServerHost
{
    public static class Payload
    {
        public static readonly string[] Mods = { "BucklerDisc", "LagComp", "MoveRate", "NoFog", "ServerTick", "SuperTank", "TestPanel", "QuickAdmin", "promod_v1rc7_b3", "xStats_c1", "TribesVengeanceServerStatus" };
        // Templates as earlier versions shipped them (SHA-256), so an unedited older copy gets updated too.
        static readonly Dictionary<string, string[]> OldTemplates = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            { "xStats.ini", new[] {
                "8B30CA903DAB95B7EEBB6EBDBC79CEC1486288D918FD6E7A4CC77B26431AB049",   // before burner midairs counted (min damage 40)
                "FD4FE6871CAB92116E05DE1BC6AC06F20BAE58F52243DDCCCC1E4564E32987B4" } } };   // the xStats_b2 ini, before the xStats_c1 distance fix + Long Shot
        public static readonly string[] Templates = { "base.ini", "promod.ini", "meta.ini", "BucklerDisc.ini", "LagComp.ini", "SuperTank.ini", "TestPanel.ini", "xStats.ini" };

        public static byte[] Get(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) throw new FileNotFoundException("This copy of Tribes Server Host is missing its built-in file " + name + ". Download it again.");
                var m = new MemoryStream(); s.CopyTo(m); return m.ToArray();
            }
        }

        public static string Hash(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", ""); }

        static bool SameAs(string path, byte[] b)
        {
            try { var f = new FileInfo(path); return f.Exists && f.Length == b.Length && File.ReadAllBytes(path).SequenceEqual(b); } catch { return false; }
        }

        static void Put(string path, byte[] b)
        {
            if (File.Exists(path)) { var a = File.GetAttributes(path); if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, a & ~FileAttributes.ReadOnly); }
            File.WriteAllBytes(path, b);
        }

        // Puts our mods into Program\Bin (the promod-only ones only in ProMod mode). Returns how many were new or changed.
        public static int WriteMods(string bin, bool promod)
        {
            int n = 0;
            foreach (var m in Mods) { if (!promod && Cleanup.PromodFiles.Contains(m, StringComparer.OrdinalIgnoreCase)) continue; var b = Get("mods/" + m + ".u"); string p = Path.Combine(bin, m + ".u"); if (!SameAs(p, b)) { Put(p, b); n++; } }
            return n;
        }

        // settings\.written remembers what this program wrote last, so a file someone edited by hand is never overwritten.
        static Dictionary<string, string> ReadRecord(string set)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var l in File.ReadAllLines(Path.Combine(set, ".written"))) { int e = l.IndexOf('='); if (e > 0) d[l.Substring(0, e)] = l.Substring(e + 1); } } catch { }
            return d;
        }
        static void SaveRecord(string set, Dictionary<string, string> d)
        {
            string p = Path.Combine(set, ".written");
            try { if (File.Exists(p)) File.SetAttributes(p, FileAttributes.Normal); } catch { }
            File.WriteAllLines(p, d.Select(kv => kv.Key + "=" + kv.Value).ToArray());
            try { File.SetAttributes(p, FileAttributes.Hidden); } catch { }
        }

        // Writes the settings templates and settings\commands.txt (the weapon values for the mode).
        // A template that is missing, or still exactly what we wrote, gets the current one. One edited by hand is kept.
        // commands.txt: switching mode swaps it; an edited one is first saved next to it.
        public static void WriteSettings(string set, bool promod, Action<string> log)
        {
            Directory.CreateDirectory(set);
            var rec = ReadRecord(set);
            foreach (var t in Templates)
            {
                var b = Get("settings/" + t); string p = Path.Combine(set, t); string had;
                string[] olds; string cur = File.Exists(p) ? Hash(File.ReadAllBytes(p)) : null;
                bool ours = cur == null || SameAs(p, b) || (rec.TryGetValue(t, out had) && had == cur) || (OldTemplates.TryGetValue(t, out olds) && olds.Contains(cur));
                if (ours) { if (!SameAs(p, b)) Put(p, b); rec[t] = Hash(b); }
                else log("Kept your own edited settings\\" + t + ".");
            }
            string mode = promod ? "promod" : "vanilla", other = promod ? "vanilla" : "promod";
            var want = Get("settings/commands-" + mode + ".txt"); var otherT = Get("settings/commands-" + other + ".txt");
            string cp = Path.Combine(set, "commands.txt");
            // The record holds what we last wrote there and which mode the file is for: "<sha256>|promod".
            string was, wasHash = null, madeFor = null;
            if (rec.TryGetValue("commands.txt", out was) && was.Contains("|")) { wasHash = was.Substring(0, was.IndexOf('|')); madeFor = was.Substring(was.IndexOf('|') + 1); }
            if (!File.Exists(cp) || SameAs(cp, want) || SameAs(cp, otherT) || Hash(File.ReadAllBytes(cp)) == wasHash) { Put(cp, want); wasHash = Hash(want); }
            else
            {
                // Edited by hand. Without a record (set up by an older version), promod's values name promod's classes.
                if (madeFor == null) madeFor = File.ReadAllText(cp).IndexOf("promod_v1rc7.", StringComparison.OrdinalIgnoreCase) >= 0 ? "promod" : "vanilla";
                if (madeFor == mode) log("Kept your own edited settings\\commands.txt (the weapon values).");
                else
                {
                    string keep = Path.Combine(set, "commands-" + other + "-edited-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm") + ".txt");
                    File.Copy(cp, keep, true); Put(cp, want); wasHash = Hash(want);
                    log("Switched the weapon values to " + (promod ? "ProMod" : "Vanilla") + ". Your edited " + other + " values are saved as settings\\" + Path.GetFileName(keep) + ".");
                }
            }
            rec["commands.txt"] = (wasHash ?? "") + "|" + mode;
            SaveRecord(set, rec);
        }

        // Copies this program into the server folder, where the Windows task and the "run" mode use it.
        // Returns false if the copy there is in use (the server runs from it), so it couldn't be updated now.
        public static bool CopySelf(string root)
        {
            string dst = Program.SelfPathIn(root);
            if (string.Equals(Path.GetFullPath(dst), Program.SelfPath, StringComparison.OrdinalIgnoreCase)) return true;
            var me = File.ReadAllBytes(Program.SelfPath);
            if (SameAs(dst, me)) return true;
            try { Put(dst, me); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
    }
}
