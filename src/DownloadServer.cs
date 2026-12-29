// Hands out the files in the downloads folder over HTTP, so players get mods and maps faster than through the game.
// The server runner starts it when settings\server.txt has a DownloadURL. It only reads, and only from that folder.
// (Port of downloads.ps1 from the live servers.)
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace TvServerHost
{
    public sealed class DownloadServer
    {
        const int MaxRequest = 8192, MaxConnections = 32, ReadMs = 10000, WriteMs = 30000;
        static readonly Regex Good = new Regex(@"^[A-Za-z0-9_.-]+\.(u|tvm|pkg)(\.uz2)?\z");
        int open; readonly string folder, errorFile; TcpListener listener; Thread thread; volatile bool stopping;

        DownloadServer(string dir, string errors) { folder = Path.GetFullPath(dir); errorFile = errors; }

        public bool HasExited { get { return thread == null || !thread.IsAlive; } }

        public static DownloadServer Start(string dir, int port, string errors)
        {
            var d = new DownloadServer(dir, errors);
            try { d.listener = new TcpListener(IPAddress.Any, port); d.listener.Start(); }
            catch (Exception e) { d.Error("Could not listen on TCP port " + port + ": " + e.Message); return d; }
            d.thread = new Thread(d.Loop) { IsBackground = true, Name = "downloads" }; d.thread.Start();
            return d;
        }

        public void Stop() { stopping = true; try { if (listener != null) listener.Stop(); } catch { } }

        void Error(string t) { try { File.AppendAllText(errorFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + t + "\r\n"); } catch { } }

        void Loop()
        {
            while (!stopping)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (SocketException) { if (stopping) return; Thread.Sleep(50); continue; }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }
                if (Interlocked.Increment(ref open) > MaxConnections) { Interlocked.Decrement(ref open); c.Close(); continue; }
                try { var t = new Thread(Serve) { IsBackground = true }; t.Start(c); } catch { Interlocked.Decrement(ref open); c.Close(); }
            }
        }

        void Serve(object o)
        {
            var c = (TcpClient)o;
            try
            {
                using (c)
                {
                    c.SendTimeout = WriteMs; NetworkStream s = c.GetStream();
                    string req = ReadRequest(c, s); bool head;
                    FileInfo f = Find(req, out head);
                    if (f == null) { Head(s, "404 Not Found", 0); c.Client.Shutdown(SocketShutdown.Send); return; }
                    using (var d = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        Head(s, "200 OK", d.Length);
                        if (!head) { byte[] b = new byte[65536]; int n; while ((n = d.Read(b, 0, b.Length)) > 0) s.Write(b, 0, n); }
                    }
                    c.Client.Shutdown(SocketShutdown.Send);
                }
            }
            catch { }
            finally { Interlocked.Decrement(ref open); }
        }

        // The whole request must arrive within 10 seconds and 8 KB. Anything else counts as a bad request.
        static string ReadRequest(TcpClient c, NetworkStream s)
        {
            byte[] b = new byte[MaxRequest]; int have = 0; var w = Stopwatch.StartNew();
            while (have < MaxRequest)
            {
                int left = ReadMs - (int)w.ElapsedMilliseconds; if (left <= 0) return null;
                c.ReceiveTimeout = left; int n; try { n = s.Read(b, have, MaxRequest - have); } catch (IOException) { return null; }
                if (n == 0) return null;
                have += n; string t = Encoding.ASCII.GetString(b, 0, have); if (t.Contains("\r\n\r\n")) return t;
            }
            return null;
        }

        // The asked name is only compared with the names that are in the folder, and never used to build a path.
        FileInfo Find(string request, out bool head)
        {
            head = false;
            if (request == null) return null;
            string[] p = request.Substring(0, request.IndexOf("\r\n", StringComparison.Ordinal)).Split(' ');
            if (p.Length != 3 || (p[0] != "GET" && p[0] != "HEAD") || !p[2].StartsWith("HTTP/1.", StringComparison.Ordinal) || !p[1].StartsWith("/", StringComparison.Ordinal)) return null;
            head = p[0] == "HEAD";
            // The game writes even dots and underscores as %2e and %5f, so the name is decoded once and then checked.
            string name = Uri.UnescapeDataString(p[1].Substring(1)); if (!Good.IsMatch(name)) return null;
            foreach (FileInfo f in new DirectoryInfo(folder).GetFiles())
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase) && (f.Attributes & FileAttributes.ReparsePoint) == 0) return Old(f) ? null : f;
            return null;
        }

        // A copy older than the server's own file would give players the wrong version, so it counts as missing.
        bool Old(FileInfo f)
        {
            string name = Regex.Replace(f.Name, @"\.uz2\z", "", RegexOptions.IgnoreCase), root = Path.GetDirectoryName(folder);
            foreach (string dir in new[] { Path.Combine("Program", "Bin"), "Content" })
            {
                string d = Path.Combine(root, dir); if (!Directory.Exists(d)) continue;
                foreach (string own in Directory.GetFiles(d, name, SearchOption.AllDirectories)) if (File.GetLastWriteTimeUtc(own) > f.LastWriteTimeUtc) return true;
            }
            return false;
        }

        static void Head(NetworkStream s, string status, long length)
        {
            byte[] h = Encoding.ASCII.GetBytes("HTTP/1.0 " + status + "\r\nContent-Type: application/octet-stream\r\nContent-Length: " + length + "\r\nConnection: close\r\n\r\n");
            s.Write(h, 0, h.Length);
        }
    }
}
