// Makes a separate server copy of a Tribes install, with only what a dedicated server uses.
// Left out: the single-player missions (Content\Maps\SP-*.tvm and the texture packages only they use), the movies,
// caches, saves and logs. Optionally also the multiplayer maps that aren't in the rotation.
// The free space is checked before anything is copied, and a full disk stops the copy with one clear message.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace TvServerHost
{
    public sealed class CopyPlan
    {
        public string From, To;
        public List<string> Files = new List<string>();      // relative paths to copy
        public long Bytes, SkippedBytes, InstallBytes, AlreadyThere;
        public int SkippedMaps, SkippedPackages;
    }

    public static class ServerCopy
    {
        // Top folders inside Content that a dedicated server never reads.
        static readonly string[] SkipContentDirs = { "Movies", "Cache", "Saves" };
        static readonly string[] SkipAnyDirs = { "logs", "tv-checkup-backup", "downloads" };

        static string Rel(string root, string full) { return full.Substring(root.Length).TrimStart('\\', '/'); }

        static IEnumerable<FileInfo> Walk(DirectoryInfo d)
        {
            FileInfo[] fs = new FileInfo[0]; DirectoryInfo[] ds = new DirectoryInfo[0];
            try { fs = d.GetFiles(); } catch { }
            try { ds = d.GetDirectories(); } catch { }
            foreach (var f in fs) yield return f;
            foreach (var s in ds)
            {
                if ((s.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var f in Walk(s)) yield return f;
            }
        }

        // keepMaps: null = every multiplayer map; otherwise only these (plus Entry, which the game always loads).
        public static CopyPlan Plan(string from, string to, ICollection<string> keepMaps, Func<bool> cancelled)
        {
            from = Path.GetFullPath(from).TrimEnd('\\', '/'); to = Path.GetFullPath(to).TrimEnd('\\', '/');
            var plan = new CopyPlan { From = from, To = to };
            string mapsDir = Path.Combine(from, "Content", "Maps");
            var mapFiles = new List<FileInfo>(); var other = new List<FileInfo>();
            foreach (var f in Walk(new DirectoryInfo(from)))
            {
                if (cancelled()) throw new OperationCanceledException();
                plan.InstallBytes += f.Length;
                string rel = Rel(from, f.FullName); string[] parts = rel.Split('\\', '/');
                bool skip = parts.Take(parts.Length - 1).Any(p => SkipAnyDirs.Contains(p, StringComparer.OrdinalIgnoreCase))
                    || (parts.Length > 2 && string.Equals(parts[0], "Content", StringComparison.OrdinalIgnoreCase) && SkipContentDirs.Contains(parts[1], StringComparer.OrdinalIgnoreCase))
                    || string.Equals(f.Name, "server.log", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".dmp", StringComparison.OrdinalIgnoreCase);
                // Client add-ons and packages moved out of this server before stay out (see Cleanup.cs).
                if (!skip && parts.Length == 3 && string.Equals(parts[0], "Program", StringComparison.OrdinalIgnoreCase) && string.Equals(parts[1], "Bin", StringComparison.OrdinalIgnoreCase)
                    && f.Extension.Equals(".u", StringComparison.OrdinalIgnoreCase) && (Cleanup.IsClientOnly(Path.GetFileNameWithoutExtension(f.Name)) || Cleanup.MovedOut(to, f.Name))) skip = true;
                if (skip) { plan.SkippedBytes += f.Length; continue; }
                if (string.Equals(f.DirectoryName.TrimEnd('\\', '/'), mapsDir, StringComparison.OrdinalIgnoreCase)) mapFiles.Add(f); else other.Add(f);
            }
            // Maps: the wanted .tvm files, then every package in the Maps folder that they (or those packages) name.
            var tvms = new List<FileInfo>(); var pkgs = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase); var rest = new List<FileInfo>();
            foreach (var f in mapFiles)
            {
                string bn = Path.GetFileNameWithoutExtension(f.Name); string ext = f.Extension.ToLowerInvariant();
                if (ext == ".tvm")
                {
                    bool want = bn.Equals("Entry", StringComparison.OrdinalIgnoreCase)
                        || (!bn.StartsWith("SP-", StringComparison.OrdinalIgnoreCase) && (keepMaps == null || keepMaps.Contains(bn, StringComparer.OrdinalIgnoreCase)));
                    if (want) tvms.Add(f); else { plan.SkippedMaps++; plan.SkippedBytes += f.Length; }
                }
                else if (ext == ".pkg" || ext == ".u") pkgs[bn] = f;
                else if (bn.StartsWith("SP-", StringComparison.OrdinalIgnoreCase)) plan.SkippedBytes += f.Length;
                else rest.Add(f);
            }
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var todo = new Queue<FileInfo>(tvms);
            while (todo.Count > 0)
            {
                if (cancelled()) throw new OperationCanceledException();
                var f = todo.Dequeue(); string names;
                try { names = Engine.NameTableText(f.FullName); }
                catch { continue; }
                foreach (var p in pkgs) if (!keep.Contains(p.Key) && Engine.NameTableHas(names, p.Key)) { keep.Add(p.Key); todo.Enqueue(p.Value); }
            }
            foreach (var p in pkgs) if (!keep.Contains(p.Key)) { plan.SkippedPackages++; plan.SkippedBytes += p.Value.Length; }
            foreach (var f in other.Concat(tvms).Concat(pkgs.Where(p => keep.Contains(p.Key)).Select(p => p.Value)).Concat(rest))
            {
                string rel = Rel(from, f.FullName); plan.Files.Add(rel);
                var d = new FileInfo(Path.Combine(to, rel));
                if (Same(d, f)) plan.AlreadyThere += f.Length; else plan.Bytes += f.Length;
            }
            return plan;
        }

        // Same size and date (within 2 seconds, which covers every kind of drive) counts as already copied.
        static bool Same(FileInfo d, FileInfo s) { return d.Exists && d.Length == s.Length && Math.Abs((d.LastWriteTimeUtc - s.LastWriteTimeUtc).TotalSeconds) < 2; }

        // Free space where the copy goes. Asks for the deepest folder that already exists, so a drive mounted
        // in a folder or a network share counts right, not just the drive letter.
        public static long FreeBytes(string path)
        {
            string dir = Path.GetFullPath(path);
            while (!Directory.Exists(dir) && Path.GetDirectoryName(dir) != null) dir = Path.GetDirectoryName(dir);
            try { ulong free, total, tfree; if (GetDiskFreeSpaceEx(dir.EndsWith("\\") ? dir : dir + "\\", out free, out total, out tfree)) return (long)free; }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            try { return new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace; } catch { return -1; }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceEx(string dir, out ulong free, out ulong total, out ulong totalFree);

        public static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + " GB";
            return Math.Max(1, b / (1L << 20)) + " MB";
        }

        const int DiskFull = unchecked((int)0x80070070), HandleDiskFull = unchecked((int)0x80070027);

        // Copies the plan. Files already there with the same size and date are skipped, so a stopped copy can go on later.
        public static void Run(CopyPlan plan, Action<long, string> progress, Func<bool> cancelled)
        {
            long done = 0; byte[] buf = new byte[1 << 20];
            foreach (var rel in plan.Files)
            {
                if (cancelled()) throw new OperationCanceledException();
                var src = new FileInfo(Path.Combine(plan.From, rel)); var dst = new FileInfo(Path.Combine(plan.To, rel));
                if (Same(dst, src)) continue;
                Directory.CreateDirectory(dst.DirectoryName);
                try
                {
                    if (dst.Exists && (dst.Attributes & FileAttributes.ReadOnly) != 0) dst.Attributes &= ~FileAttributes.ReadOnly;
                    using (var i = new FileStream(src.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var o = new FileStream(dst.FullName, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        o.SetLength(src.Length);   // claims the space first, so a full disk shows up before the copy, not half way through it
                        int n; while ((n = i.Read(buf, 0, buf.Length)) > 0) { o.Write(buf, 0, n); done += n; progress(done, rel); if (cancelled()) break; }
                    }
                    if (cancelled()) { try { File.Delete(dst.FullName); } catch { } throw new OperationCanceledException(); }
                    File.SetLastWriteTimeUtc(dst.FullName, src.LastWriteTimeUtc);
                }
                catch (IOException e)
                {
                    try { File.Delete(dst.FullName); } catch { }
                    int h = Marshal.GetHRForException(e);
                    if (h == DiskFull || h == HandleDiskFull)
                        throw new IOException("The disk " + Path.GetPathRoot(plan.To) + " is full, so the copy stopped at " + rel + ". " +
                            "Free up some space or pick a folder on another drive, then press the button again: what's already copied is kept.");
                    throw new IOException("Couldn't copy " + rel + ": " + e.Message);
                }
            }
        }
    }
}
