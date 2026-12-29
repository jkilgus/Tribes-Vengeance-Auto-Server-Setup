// Keeps packages a server doesn't use out of its Program\Bin.
// Why: when a player's game has a package loaded (a HUD add-on like FlagHUD, or promod from another server) and the
// server has a file with the same name or ID that isn't byte-identical, the server kicks the player with
// "corrupt game files" at the next map change. Server folders copied from a player's install pick up such files.
// So a server keeps only: the game's own files, our mods, promod (in ProMod mode), and what its settings or maps use.
// The rest is moved (never deleted) to unused-packages\ in the server folder, where the game doesn't look.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TvServerHost
{
    public static class Cleanup
    {
        public const string Folder = "unused-packages";
        // Client add-ons we know of. Always left out of a server.
        static readonly Regex KnownClientOnly = new Regex(@"^(FlagHUD|PingHUD|SpeedBar|Speedo|T2FlagHud)", RegexOptions.IgnoreCase);
        // Renamed backups of a package still carry its name table and ID, so they count as the package.
        static readonly Regex BackupCopy = new Regex(@"(_old|_bak|_backup|\s-\sCopy|\(\d+\))$|^Copy of ", RegexOptions.IgnoreCase);
        // Our promod-only files and promod itself: used only in ProMod mode.
        public static readonly string[] PromodFiles = { "promod_v1rc7", "meta_cracked", "AutoExec", "promod_v1rc7_b3", "xStats_c1" };

        public static bool IsClientOnly(string packageName) { return KnownClientOnly.IsMatch(packageName) || BackupCopy.IsMatch(packageName); }

        static bool IsStock(FileInfo f) { return f.LastWriteTime <= new DateTime(2004, 10, 2); }

        // The .u files in Program\Bin that this server doesn't use, by file name.
        public static List<string> FindUnused(string root, bool promod)
        {
            string bin = Path.Combine(root, "Program", "Bin");
            var all = new DirectoryInfo(bin).GetFiles("*.u");
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Payload.Mods) keep.Add(m);
            if (promod) foreach (var m in PromodFiles) keep.Add(m); else foreach (var m in PromodFiles) keep.Remove(m);
            // Every name the server's settings mention (packages, actors, edit packages).
            string text = "";
            foreach (var f in new[] { Path.Combine(root, "settings", "base.ini"), Path.Combine(bin, "Default.ini"), Path.Combine(bin, "DefUser.ini") })
                try { text += File.ReadAllText(f, Engine.Ansi) + "\n"; } catch { }
            var named = new HashSet<string>(Regex.Matches(text, @"[A-Za-z0-9_]+").Cast<Match>().Select(m => m.Value), StringComparer.OrdinalIgnoreCase);

            var candidates = new List<FileInfo>();
            foreach (var f in all)
            {
                string n = Path.GetFileNameWithoutExtension(f.Name);
                bool clientOnly = IsClientOnly(n);
                if (!clientOnly && (IsStock(f) || keep.Contains(n))) continue;
                if (!clientOnly && named.Contains(n) && (promod || !PromodFiles.Contains(n, StringComparer.OrdinalIgnoreCase))) continue;
                candidates.Add(f);
            }
            if (candidates.Count == 0) return new List<string>();

            // A candidate that a kept package or any multiplayer map needs stays (scanned through their name tables).
            var todo = new Queue<string>(all.Where(f => !candidates.Contains(f)).Select(f => f.FullName));
            string maps = Path.Combine(root, "Content", "Maps");
            if (Directory.Exists(maps)) foreach (var m in Directory.GetFiles(maps, "*.tvm").Where(p => !Path.GetFileName(p).StartsWith("SP-", StringComparison.OrdinalIgnoreCase))) todo.Enqueue(m);
            while (todo.Count > 0 && candidates.Count > 0)
            {
                string names; try { names = Engine.NameTableText(todo.Dequeue()); } catch { continue; }
                foreach (var c in candidates.ToList())
                {
                    string n = Path.GetFileNameWithoutExtension(c.Name);
                    if (IsClientOnly(n)) continue;
                    if (Engine.NameTableHas(names, n)) { candidates.Remove(c); todo.Enqueue(c.FullName); }
                }
            }
            return candidates.Select(f => f.Name).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Moves the files into unused-packages\ (a file already there is kept under a numbered name).
        public static void MoveOut(string root, IEnumerable<string> files)
        {
            string bin = Path.Combine(root, "Program", "Bin"), dir = Path.Combine(root, Folder);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "README.txt"),
                "Tribes Server Host moved these files out of Program\\Bin because the server doesn't use them.\r\n" +
                "A server that has a package a player also has loaded, but not byte-identical, kicks that player\r\n" +
                "with \"corrupt game files\" at the next map change. Client add-ons (HUDs etc.) belong in a player's game, not a server.\r\n" +
                "Nothing here is needed by the server. To undo, move a file back into Program\\Bin.\r\n");
            foreach (var f in files)
            {
                string to = Path.Combine(dir, f); int i = 2;
                while (File.Exists(to)) to = Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + " (" + i++ + ")" + Path.GetExtension(f));
                File.Move(Path.Combine(bin, f), to);
            }
        }

        // Back to ProMod: the host's own promod files come back from unused-packages\ if they were moved there.
        public static List<string> RestorePromod(string root)
        {
            var back = new List<string>();
            string bin = Path.Combine(root, "Program", "Bin"), dir = Path.Combine(root, Folder);
            if (!Directory.Exists(dir)) return back;
            foreach (var n in Engine.PromodPackages)
            {
                string from = Path.Combine(dir, n + ".u"), to = Path.Combine(bin, n + ".u");
                if (File.Exists(from) && !File.Exists(to)) { File.Move(from, to); back.Add(n + ".u"); }
            }
            return back;
        }

        // For the server copy: files of Program\Bin that were moved out before aren't copied again.
        public static bool MovedOut(string root, string fileName) { return File.Exists(Path.Combine(root, Folder, fileName)); }
    }
}
