// The Tribes Server Host window: a few questions, then it lays our mods and settings onto a copy of the game and runs it.
// Everything it saves ends up in plain files you can also edit by hand:
//   settings\server.txt    name, players, port, mode, which fixes are on, downloads, maps
//   settings\commands.txt  the weapon and hitbox values
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TvServerHost
{
    sealed class MapItem
    {
        public string Name; public bool Installed;
        public override string ToString() { return Installed ? Name : Name + "   (not in this install)"; }
    }

    // What the window's boxes say, read on the window's thread and handed to the work thread.
    sealed class Choices
    {
        public string Install, Root, Name, Password, DlUrl, DlHost;
        public bool Copy, OnlyRotation, Promod, ReducedFog, Lag, Move, SwitchFix, Buck, Tank, Panel, XStats, Quick, StatsRep, Instant, Dl, Task;
        public int Players, Port, Spec, Tick, MoveRate;
        public List<string> Maps;
    }

    public sealed class MainForm : Form
    {
        static readonly string[] PromodMaps = { "MP-REV2-Highlands", "MP-REV2-CanyonCrusade", "MP-REV3-Bregina", "MP-REV3-Faith", "MP-REV2-Raindance", "MP-REV-Simoon", "MP-BEML4-Frontline", "MP-BEML6-Folly", "MP-BEML5-Miasma", "MP-REV-Impact", "MP-x2-DangerousCrossing", "MP-x2-Crusader", "MP-x2-Wonderland", "MP-REV2-Mayata", "MP-Emerald", "MP-Tropics", "MP-VM-BloodVeldt" };
        static readonly string[] VanillaMaps = { "MP-Isle", "MP-Junk", "MP-Arid", "MP-Utopia", "MP-Tropics", "MP-Fort", "MP-WinterLake", "MP-Emerald", "MP-Cavern", "MP-Highlands", "MP-Spiridian" };

        Panel main, bottom; int y = 12;
        TextBox txtInstall, txtServer, txtName, txtPass, txtDl, txtDlHost, txtLog;
        Button btnInstall, btnServer, btnStart, btnSave, btnStop, btnCheck, btnMakeDl, btnPwd, btnOpen;
        RadioButton rbHere, rbCopy, rbPromod, rbVanilla;
        CheckBox cbOnlyRot, cbReducedFog, cbLag, cbMove, cbSwitchFix, cbBuck, cbTank, cbPanel, cbStats, cbQuick, cbStatsRep, cbInstant, cbDl, cbTask;
        NumericUpDown numPlayers, numPort, numSpec, numTick, numMove;
        CheckedListBox clbMaps;
        Label lblStatus, lblStatusText;
        System.Windows.Forms.Timer timer;
        volatile bool busy, cancel; Thread worker;
        string tailFile; long tailPos;

        public MainForm()
        {
            // Layout is in 96-dpi units and scaled by hand once, below. (WinForms' own Dpi scaling mangled it at 200-250%.)
            float k = ScreenScale(); bool testScale;
            k = TestScale(k, out testScale);
            SuspendLayout();
            TvStyle.ApplyForm(this, "Tribes Server Host " + Program.Version, LoadIcon());
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(720, 880);

            BuildBottom();
            main = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = TvStyle.Body };
            Controls.Add(main);
            Controls.Add(TvStyle.MakeHeader("Tribes Server Host", "Set up and run a Tribes: Vengeance server with the community fixes", LoadLogo(k)));
            main.BringToFront();
            main.Size = new Size(720, 880 - 72 - 250);   // its size before docking, so the cards' anchors are measured right
            BuildCards();
            ResumeLayout(false); PerformLayout();
            if (k > 1.01f)
            {
                if (testScale) ScaleFonts(this, k);   // on Windows the fonts (in points) already come out bigger by themselves
                Scale(new SizeF(k, k));
            }
            MinimumSize = new Size((int)(640 * k), (int)(560 * k));

            Load += (s, e) => { FitToScreen(); FirstFill(); };
            FormClosing += OnClosing;
            timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += (s, e) => RefreshStatus();
            timer.Start();
        }

        static Icon LoadIcon() { try { return Icon.ExtractAssociatedIcon(Program.SelfPath); } catch { return null; } }
        static Image LoadLogo(float k) { try { return Logo.Render((int)(48 * k)); } catch { return null; } }

        // Windows' scaling for this screen: 1 at 100%, 2.5 at 250%.
        static float ScreenScale()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; }
        }
        // For testing a scale on a PC that has another one: set TSH_TEST_SCALE=2.5 before starting.
        static float TestScale(float k, out bool test)
        {
            test = false; float t; string v = Environment.GetEnvironmentVariable("TSH_TEST_SCALE");
            if (!string.IsNullOrEmpty(v) && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out t) && t >= 1f) { test = true; return t; }
            return k;
        }
        static void ScaleFonts(Control c, float k)
        {
            if (c.Parent == null || !ReferenceEquals(c.Font, c.Parent.Font)) c.Font = new Font(c.Font.FontFamily, c.Font.Size * k, c.Font.Style);
            foreach (Control x in c.Controls) ScaleFonts(x, k);
        }

        void FitToScreen()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            if (Height > wa.Height) Height = wa.Height;
            if (Width > wa.Width) Width = wa.Width;
            Location = new Point(wa.Left + Math.Max(0, (wa.Width - Width) / 2), wa.Top + Math.Max(0, (wa.Height - Height) / 2));
        }

        // ================================================================ layout
        void BuildBottom()
        {
            bottom = new Panel { Dock = DockStyle.Bottom, Height = 250, BackColor = TvStyle.Card };
            bottom.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, BackColor = TvStyle.CardLine });
            Controls.Add(bottom);

            lblStatus = TvStyle.StatusLabel("NOT SET UP", TvStyle.Muted); lblStatus.Location = new Point(14, 14); bottom.Controls.Add(lblStatus);
            lblStatusText = new Label { Text = "", ForeColor = TvStyle.Muted, AutoSize = true, Location = new Point(120, 14), Font = TvStyle.Ui(9f) }; bottom.Controls.Add(lblStatusText);

            btnStart = TvStyle.PrimaryButton("Save and start"); btnStart.Location = new Point(12, 40); btnStart.Width = 170; bottom.Controls.Add(btnStart);
            btnStart.EnabledChanged += (s, e) => btnStart.BackColor = btnStart.Enabled ? TvStyle.Accent : Color.FromArgb(205, 205, 205);   // a flat button keeps its colour when disabled
            btnSave = TvStyle.SecondaryButton("Save only"); btnSave.Location = new Point(190, 40); btnSave.Width = 110; bottom.Controls.Add(btnSave);
            btnStop = TvStyle.SecondaryButton("Stop server"); btnStop.Location = new Point(308, 40); btnStop.Width = 110; bottom.Controls.Add(btnStop);
            btnCheck = TvStyle.SecondaryButton("Check maps"); btnCheck.Location = new Point(426, 40); btnCheck.Width = 130; bottom.Controls.Add(btnCheck);
            btnMakeDl = TvStyle.SecondaryButton("Make download files"); btnMakeDl.Location = new Point(12, 80); btnMakeDl.Width = 170; bottom.Controls.Add(btnMakeDl);
            btnPwd = TvStyle.SecondaryButton("Admin password"); btnPwd.Location = new Point(190, 80); btnPwd.Width = 140; bottom.Controls.Add(btnPwd);
            btnOpen = TvStyle.SecondaryButton("Open server folder"); btnOpen.Location = new Point(338, 80); btnOpen.Width = 160; bottom.Controls.Add(btnOpen);

            txtLog = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.FromArgb(250, 250, 250), Font = new Font("Consolas", 9f), WordWrap = true };
            var logArea = new Panel { Dock = DockStyle.Bottom, Height = 128, Padding = new Padding(12, 0, 12, 10) };
            logArea.Controls.Add(txtLog); bottom.Controls.Add(logArea);

            btnStart.Click += (s, e) => StartWork(true);
            btnSave.Click += (s, e) => StartWork(false);
            btnStop.Click += (s, e) => StopServer();
            btnCheck.Click += (s, e) => CheckOrMake(true);
            btnMakeDl.Click += (s, e) => CheckOrMake(false);
            btnPwd.Click += (s, e) => ShowPassword();
            btnOpen.Click += (s, e) => { string r = ServerRoot(); if (Directory.Exists(r)) Process.Start("explorer.exe", "\"" + r + "\""); else Log("That folder isn't there yet."); };
        }

        Panel Card(string title, int height)
        {
            var c = new Panel { Location = new Point(12, y), Size = new Size(720 - 24 - 17, height), BackColor = TvStyle.Card, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            c.Paint += (s, e) => { using (var p = new Pen(TvStyle.CardLine)) e.Graphics.DrawRectangle(p, 0, 0, c.Width - 1, c.Height - 1); };
            c.Controls.Add(new Label { Text = title, Font = TvStyle.Ui(10.5f, FontStyle.Bold), ForeColor = Color.FromArgb(30, 30, 30), AutoSize = true, Location = new Point(12, 8) });
            main.Controls.Add(c); y += height + 10; return c;
        }
        static Label Lbl(Control parent, string text, int x, int yy, int w, bool muted = false)
        {
            var l = new Label { Text = text, Location = new Point(x, yy), Size = new Size(w, 20), ForeColor = muted ? TvStyle.Muted : Color.FromArgb(40, 40, 40) };
            parent.Controls.Add(l); return l;
        }
        static T Add<T>(Control parent, T c, int x, int yy, int w, int h = 24) where T : Control
        {
            c.Location = new Point(x, yy); c.Size = new Size(w, h); parent.Controls.Add(c); return c;
        }
        static NumericUpDown Num(int min, int max, int val) { return new NumericUpDown { Minimum = min, Maximum = max, Value = val }; }
        static Button SmallButton(string t) { var b = TvStyle.SecondaryButton(t); b.Height = 26; return b; }

        void BuildCards()
        {
            var loc = Card("Game and server folder", 182);
            Lbl(loc, "Your Tribes: Vengeance install:", 14, 38, 300);
            txtInstall = Add(loc, new TextBox { Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right }, 14, 60, loc.Width - 130);
            btnInstall = Add(loc, SmallButton("Browse"), loc.Width - 108, 59, 94, 26); btnInstall.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            rbHere = Add(loc, new RadioButton { Text = "Run the server from that folder (quickest)", Checked = true }, 14, 94, 400);
            rbCopy = Add(loc, new RadioButton { Text = "Make a separate server copy at:" }, 14, 120, 230);
            txtServer = Add(loc, new TextBox { Text = @"C:\TribesServer", Enabled = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right }, 248, 120, loc.Width - 364);
            btnServer = Add(loc, SmallButton("Browse"), loc.Width - 108, 119, 94, 26); btnServer.Enabled = false; btnServer.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cbOnlyRot = Add(loc, new CheckBox { Text = "Copy only the maps in the rotation (saves disk space; players can then vote only those maps)", Enabled = false }, 32, 148, 640);

            var bas = Card("Server basics", 150);
            Lbl(bas, "Server name:", 14, 40, 100);
            txtName = Add(bas, new TextBox { Text = "My Tribes Server" }, 120, 38, 290);
            Lbl(bas, "Password (blank = public):", 430, 40, 220);
            txtPass = Add(bas, new TextBox(), 430, 62, 200);
            Lbl(bas, "Max players:", 14, 74, 100); numPlayers = Add(bas, Num(2, 32, 16), 120, 72, 64);
            Lbl(bas, "Game port:", 200, 74, 80); numPort = Add(bas, Num(1024, 65535, 7777), 282, 72, 82);
            Lbl(bas, "Spectators:", 14, 106, 100); numSpec = Add(bas, Num(0, 16, 2), 120, 104, 64);
            Lbl(bas, "Tick rate:", 200, 106, 80); numTick = Add(bas, Num(20, 200, 140), 282, 104, 64);
            Lbl(bas, "updates a second. Lower it only if the PC can't keep up.", 354, 102, 300, true).Height = 36;

            var mode = Card("Game mode", 96);
            rbPromod = Add(mode, new RadioButton { Text = "ProMod: competitive hitboxes, weapon values and packs (needs the promod pack in the game)", Checked = true }, 14, 38, 670);
            rbVanilla = Add(mode, new RadioButton { Text = "Vanilla: the original game's weapons, armor, packs and vehicles" }, 14, 62, 670);

            var fix = Card("Fixes and extras (the defaults are what we run)", 316);
            cbReducedFog = Add(fix, new CheckBox { Text = "Reduced fog (see across the whole map; players set their own level with F11)", Checked = true }, 14, 38, 660);
            cbLag = Add(fix, new CheckBox { Text = "Lag compensation (aim straight at targets up to about 150 ms ping)", Checked = true }, 14, 62, 660);
            cbMove = Add(fix, new CheckBox { Text = "Move rate (smoother with several players) at", Checked = true }, 14, 86, 300);
            numMove = Add(fix, Num(30, 250, 120), 316, 84, 64); Lbl(fix, "per second", 386, 88, 100);
            cbSwitchFix = Add(fix, new CheckBox { Text = "Weapon switch lag fix (weapons switch at once online, not after a round trip; needs move rate on)", Checked = true }, 14, 110, 660);
            cbBuck = Add(fix, new CheckBox { Text = "Buckler deflect (a held buckler bounces discs back, 25 energy)", Checked = true }, 14, 134, 660);
            cbTank = Add(fix, new CheckBox { Text = "Super tank and rover (repair stations drop a super vehicle)", Checked = true }, 14, 158, 660);
            cbPanel = Add(fix, new CheckBox { Text = "Test panel (admins press F7 for live tuning sliders)", Checked = true }, 14, 182, 660);
            cbStats = Add(fix, new CheckBox { Text = "xStats: midair, headshot and long-shot points (ProMod only)", Checked = true }, 14, 206, 660);
            cbStatsRep = Add(fix, new CheckBox { Text = "Report this server's stats to the website leaderboard (stats.tribesrevengeance.net)", Checked = true }, 14, 230, 660);
            cbInstant = Add(fix, new CheckBox { Text = "Instant weapon switch (spinfusor, grenade launcher, mortar, blaster and burner fire right away)", Checked = true }, 14, 254, 660);
            cbQuick = Add(fix, new CheckBox { Text = "Fast admin panel (the Esc > Admin map list opens at once, no scan)", Checked = true }, 14, 278, 660);

            var dl = Card("Fast downloads (optional: players get mods and maps quickly)", 150);
            cbDl = Add(dl, new CheckBox { Text = "Hand out mods and maps fast over the web" }, 14, 38, 400);
            Lbl(dl, "Your address:", 14, 68, 100);
            txtDl = Add(dl, new TextBox { Text = "http://your-address:7780/", Enabled = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right }, 120, 66, dl.Width - 136);
            Lbl(dl, "Files are on another PC (optional, address:port):", 14, 98, 300);
            txtDlHost = Add(dl, new TextBox { Enabled = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right }, 318, 96, dl.Width - 334);
            Lbl(dl, "Forward that TCP port on your router (for example 7780). Leave this off if you're not sure.", 14, 124, 660, true);

            var map = Card("Map rotation (played in this order)", 250);
            clbMaps = Add(map, new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right }, 14, 38, map.Width - 170, 198);
            var bAll = Add(map, SmallButton("All"), map.Width - 146, 38, 130, 28); bAll.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var bNone = Add(map, SmallButton("None"), map.Width - 146, 72, 130, 28); bNone.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var bUp = Add(map, SmallButton("Move up"), map.Width - 146, 112, 130, 28); bUp.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var bDown = Add(map, SmallButton("Move down"), map.Width - 146, 146, 130, 28); bDown.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var note = Lbl(map, "Maps that aren't in the game folder are skipped.", map.Width - 146, 182, 136, true); note.Height = 52; note.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            var win = Card("Starting", 100);
            cbTask = Add(win, new CheckBox { Text = "Start the server when Windows starts, even before anyone signs in (asks for permission once)", Checked = true }, 14, 38, 670);
            Lbl(win, "The server restarts itself after a crash either way, and keeps running when you close this window.", 14, 66, 670, true);

            // ---- behaviour
            rbPromod.CheckedChanged += (s, e) => { if (rbPromod.Checked) { cbStats.Enabled = true; cbStats.Checked = true; cbBuck.Checked = true; cbTank.Checked = true; FillMaps(PromodMaps); } };
            rbVanilla.CheckedChanged += (s, e) => { if (rbVanilla.Checked) { cbStats.Checked = false; cbStats.Enabled = false; cbTank.Checked = false; cbBuck.Checked = false; FillMaps(VanillaMaps); } };
            cbMove.CheckedChanged += (s, e) => { numMove.Enabled = cbMove.Checked; cbSwitchFix.Enabled = cbMove.Checked; };
            cbDl.CheckedChanged += (s, e) => { txtDl.Enabled = cbDl.Checked; txtDlHost.Enabled = cbDl.Checked; };
            rbCopy.CheckedChanged += (s, e) => { txtServer.Enabled = btnServer.Enabled = cbOnlyRot.Enabled = rbCopy.Checked; RefreshStatus(); };
            txtInstall.Leave += (s, e) => { FillMaps(Checked()); RefreshStatus(); };
            txtServer.Leave += (s, e) => RefreshStatus();
            bAll.Click += (s, e) => { for (int i = 0; i < clbMaps.Items.Count; i++) clbMaps.SetItemChecked(i, true); };
            bNone.Click += (s, e) => { for (int i = 0; i < clbMaps.Items.Count; i++) clbMaps.SetItemChecked(i, false); };
            bUp.Click += (s, e) => MoveMap(-1);
            bDown.Click += (s, e) => MoveMap(1);
            btnInstall.Click += (s, e) => { var p = PickFolder("Pick your Tribes: Vengeance folder (the one with Program and Content in it).", txtInstall.Text); if (p != null) { txtInstall.Text = p; LoadExisting(p, false); FillMaps(Checked()); RefreshStatus(); } };
            btnServer.Click += (s, e) => { var p = PickFolder("Pick where to put the server copy (not inside Program Files).", txtServer.Text); if (p != null) { txtServer.Text = p; RefreshStatus(); } };
        }

        // ================================================================ maps
        List<string> Checked() { return clbMaps.CheckedItems.Cast<MapItem>().Select(m => m.Name).ToList(); }

        // The checked maps first (in their order), then the mode's usual maps, then every other multiplayer map in the game folder.
        void FillMaps(IEnumerable<string> chosen)
        {
            var on = chosen.ToList();
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string md = Path.Combine(txtInstall.Text.Trim(), "Content", "Maps");
                if (Directory.Exists(md)) foreach (var f in Directory.GetFiles(md, "MP-*.tvm")) have.Add(Path.GetFileNameWithoutExtension(f));
            }
            catch { }
            var names = new List<string>();
            foreach (var n in on.Concat(rbVanilla.Checked ? VanillaMaps : PromodMaps).Concat(have.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)))
                if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
            clbMaps.BeginUpdate(); clbMaps.Items.Clear();
            foreach (var n in names)
            {
                string real = have.FirstOrDefault(h => h.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? n;
                clbMaps.Items.Add(new MapItem { Name = real, Installed = have.Count == 0 || have.Contains(n) }, on.Contains(n, StringComparer.OrdinalIgnoreCase));
            }
            clbMaps.EndUpdate();
        }

        void MoveMap(int d)
        {
            int i = clbMaps.SelectedIndex, j = i + d; if (i < 0 || j < 0 || j >= clbMaps.Items.Count) return;
            var it = clbMaps.Items[i]; bool c = clbMaps.GetItemChecked(i);
            clbMaps.Items.RemoveAt(i); clbMaps.Items.Insert(j, it); clbMaps.SetItemChecked(j, c); clbMaps.SelectedIndex = j;
        }

        // ================================================================ finding things
        static bool IsInstall(string p) { try { return !string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, "Program", "Bin", "TV_CD_DVD.exe")); } catch { return false; } }
        static bool InProgramFiles(string p) { return Regex.IsMatch(p ?? "", @"\\Program Files", RegexOptions.IgnoreCase); }

        static string FindInstall()
        {
            var dir = Program.SelfDir;
            foreach (var c in new[] { dir, Path.GetDirectoryName(dir) }) if (IsInstall(c)) return c;
            var roots = new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"), @"C:\", @"D:\", @"C:\Games", @"D:\Games" };
            foreach (var r in roots.Where(r => !string.IsNullOrEmpty(r)))
                foreach (var n in new[] { @"VUGames\Tribes Vengeance", "Tribes Vengeance", "Tribes" }) { string g = Path.Combine(r, n); if (IsInstall(g)) return g; }
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var un = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                        if (un != null) foreach (var k in un.GetSubKeyNames())
                            using (var e = un.OpenSubKey(k))
                            {
                                var name = e == null ? null : e.GetValue("DisplayName") as string; var loc = e == null ? null : e.GetValue("InstallLocation") as string;
                                if (name != null && name.IndexOf("Tribes", StringComparison.OrdinalIgnoreCase) >= 0 && IsInstall(loc)) return loc.TrimEnd('\\');
                            }
                }
                catch { }
            }
            return null;
        }

        string ServerRoot() { return (rbCopy.Checked ? txtServer.Text : txtInstall.Text).Trim().TrimEnd('\\'); }

        void FirstFill()
        {
            var found = FindInstall();
            if (found != null) { txtInstall.Text = found; Log("Found Tribes at " + found + "."); }
            else Log("Couldn't find Tribes by itself. Click Browse next to the install box and pick your Tribes: Vengeance folder.");
            if (found != null && LoadExisting(found, true)) { }
            else
            {
                if (found != null && InProgramFiles(found))
                {
                    rbCopy.Checked = true;
                    Log("That folder is inside Program Files, where Windows hides the files a server writes, so the server gets its own copy (recommended).");
                    LoadExisting(txtServer.Text, false);
                }
                FillMaps(Checked().Count > 0 ? Checked() : PromodMaps.ToList());
            }
            ShowTail(true);
            RefreshStatus();
        }

        // A folder that already has a server set up fills the window with its settings.
        bool LoadExisting(string root, bool sayIt)
        {
            string f = Path.Combine(root, "settings", "server.txt");
            if (!File.Exists(f)) return false;
            ServerSettings s; try { s = Engine.ReadLoose(f); } catch { return false; }
            txtName.Text = s["ServerName"]; txtPass.Text = s["GamePassword"];
            SetNum(numPlayers, s["MaxPlayers"]); SetNum(numPort, s["Port"]); SetNum(numSpec, s["MaxSpectators"]); SetNum(numTick, s["TickRate"]);
            if (s.Is("Promod")) rbPromod.Checked = true; else rbVanilla.Checked = true;
            cbBuck.Checked = s.Is("BucklerDeflect"); cbLag.Checked = s.Is("LagComp"); cbTank.Checked = s.Is("SuperTank"); cbPanel.Checked = s.Is("TestPanel");
            cbStats.Checked = s.Is("xStats"); cbQuick.Checked = s.Is("QuickAdmin"); cbStatsRep.Checked = s.Is("StatsReport"); cbInstant.Checked = s.Is("InstantSwitch");
            cbReducedFog.Checked = s.Is("ReducedFog"); cbSwitchFix.Checked = s.Is("WeaponSwitchLagFix");
            int mr; int.TryParse(s["MoveRate"], out mr); cbMove.Checked = mr != 0; if (mr != 0) SetNum(numMove, s["MoveRate"]); cbSwitchFix.Enabled = cbMove.Checked;
            cbDl.Checked = s["DownloadURL"].Length > 0; if (cbDl.Checked) { txtDl.Text = s["DownloadURL"]; txtDlHost.Text = s["DownloadHost"]; }
            cbTask.Checked = Startup.SavedTask(root) != null;
            FillMaps(s.Maps);
            if (sayIt) Log("Loaded the settings of the server already set up in " + root + ".");
            return true;
        }
        static void SetNum(NumericUpDown n, string v) { decimal d; if (decimal.TryParse(v, out d)) n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, d)); }

        static string PickFolder(string desc, string start)
        {
            using (var d = new FolderBrowserDialog { Description = desc })
            {
                try { if (Directory.Exists(start)) d.SelectedPath = start; } catch { }
                return d.ShowDialog() == DialogResult.OK ? d.SelectedPath : null;
            }
        }

        // ================================================================ log and status
        void Log(string m, Tone t = Tone.Normal)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => Log(m, t))); return; }
            string mark = t == Tone.Bad ? "ERROR: " : t == Tone.Warn ? "Note: " : "";
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + mark + m + "\r\n");
        }

        // Shows what the background server writes to logs\server-output.txt.
        void ShowTail(bool fromStart)
        {
            string f = Path.Combine(ServerRoot(), "logs", "server-output.txt");
            if (f != tailFile) { tailFile = f; tailPos = -1; }
            try
            {
                if (!File.Exists(f)) return;
                using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (tailPos < 0 || tailPos > s.Length)
                    {
                        if (!fromStart && tailPos < 0) { tailPos = s.Length; return; }
                        tailPos = Math.Max(0, s.Length - 3000);
                    }
                    s.Seek(tailPos, SeekOrigin.Begin);
                    string text = new StreamReader(s, Encoding.UTF8).ReadToEnd(); tailPos = s.Length;
                    if (text.Length == 0) return;
                    if (tailPos > 0 && fromStart) { int nl = text.IndexOf('\n'); if (nl >= 0 && text.Length > 2900) text = text.Substring(nl + 1); }
                    foreach (var l in text.Replace("\r", "").Split('\n').Where(x => x.Length > 0)) txtLog.AppendText("  server: " + l + "\r\n");
                }
            }
            catch { }
        }

        static bool ServerRunning(string port)
        {
            try { Mutex m; if (Mutex.TryOpenExisting(Engine.MutexName(port), out m)) { m.Dispose(); return true; } return false; }
            catch (UnauthorizedAccessException) { return true; }
            catch { return false; }
        }
        string SavedPort(string root)
        {
            try { return Engine.ReadLoose(Path.Combine(root, "settings", "server.txt"))["Port"]; } catch { return null; }
        }

        bool lastRunning;
        void RefreshStatus()
        {
            string root = ServerRoot(); string port = SavedPort(root);
            ShowTail(false);
            if (busy) return;
            if (port == null) { SetStatus("NOT SET UP", TvStyle.Muted, "Fill in the boxes, then press Save and start."); lastRunning = false; return; }
            bool run = ServerRunning(port);
            if (run)
            {
                string up = LastServerLine(root);
                SetStatus("RUNNING", TvStyle.Ok, "on port " + port + (up.Length > 0 ? ".  " + up : "") + ".  It keeps running if you close this window.");
            }
            else SetStatus("STOPPED", TvStyle.Warn, Startup.SavedTask(root) != null ? "It starts with Windows, or press Save and start." : "Press Save and start to run it.");
            lastRunning = run;
        }
        static string LastServerLine(string root)
        {
            try
            {
                var lines = File.ReadAllLines(Path.Combine(root, "logs", "server-output.txt"));
                var l = lines.LastOrDefault(x => x.Contains("The server is up") || x.Contains("Map: ") || x.Contains("Starting on port"));
                if (l == null) return "";
                if (l.Contains("Map: ")) return "Playing " + l.Substring(l.IndexOf("Map: ") + 5).Trim();
                return l.Contains("The server is up") ? "Up and waiting for players" : "Starting up";
            }
            catch { return ""; }
        }
        void SetStatus(string word, Color c, string text)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => SetStatus(word, c, text))); return; }
            lblStatus.Text = word; lblStatus.ForeColor = c; lblStatusText.Text = text;
            lblStatusText.Left = lblStatus.Right + 10;
        }

        void SetBusy(bool b, Button keep = null)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => SetBusy(b, keep))); return; }
            busy = b;
            foreach (var x in new[] { btnStart, btnSave, btnStop, btnCheck, btnMakeDl }) x.Enabled = !b || x == keep;
            main.Enabled = !b;
        }

        // ================================================================ save and start
        Choices Read()
        {
            return new Choices
            {
                Install = txtInstall.Text.Trim().TrimEnd('\\'), Root = ServerRoot(), Copy = rbCopy.Checked, OnlyRotation = cbOnlyRot.Checked,
                Name = txtName.Text.Trim(), Password = txtPass.Text.Trim(), Players = (int)numPlayers.Value, Port = (int)numPort.Value, Spec = (int)numSpec.Value, Tick = (int)numTick.Value,
                Promod = rbPromod.Checked, ReducedFog = cbReducedFog.Checked, Lag = cbLag.Checked, Move = cbMove.Checked, MoveRate = (int)numMove.Value, SwitchFix = cbMove.Checked && cbSwitchFix.Checked, Buck = cbBuck.Checked, Tank = cbTank.Checked, Panel = cbPanel.Checked,
                XStats = rbPromod.Checked && cbStats.Checked, Quick = cbQuick.Checked, StatsRep = cbStatsRep.Checked, Instant = cbInstant.Checked, Dl = cbDl.Checked, DlUrl = txtDl.Text.Trim(), DlHost = txtDlHost.Text.Trim(), Task = cbTask.Checked,
                Maps = Checked()
            };
        }

        void StartWork(bool start)
        {
            if (busy) return;
            var c = Read();
            if (c.Maps.Count == 0) { Log("Tick at least one map.", Tone.Bad); return; }
            if (c.Name.Length == 0) { Log("Give the server a name.", Tone.Bad); return; }
            if (c.Dl && !Regex.IsMatch(c.DlUrl, @"^http://[A-Za-z0-9.-]+(:\d{1,5})?/?$", RegexOptions.IgnoreCase)) { Log("The fast downloads address should look like http://your-address:7780/ (your outside address or name, and the port).", Tone.Bad); return; }
            if (c.Dl && c.DlHost.Length > 0 && !Regex.IsMatch(c.DlHost, @"^[A-Za-z0-9.-]+:\d{1,5}$")) { Log("The other PC for downloads should look like 192.168.1.20:7780, or leave it empty.", Tone.Bad); return; }
            string port = SavedPort(c.Root);
            bool running = port != null && ServerRunning(port);
            if (running && start && MessageBox.Show(this, "The server is running. Restart it with these settings? Players on it get dropped for about a minute.", "Tribes Server Host", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            cancel = false; SetBusy(true);
            worker = new Thread(() =>
            {
                try
                {
                    if (running && start) { Log("Stopping the server..."); if (!StopAndWait(c.Root, port)) throw new StopException("The server didn't stop, so the new settings weren't put in. Try Stop server, then Save and start."); }
                    Apply(c);
                    SetupStartup(c);
                    if (start) StartServer(c.Root);
                    else if (running) Log("Saved. Restart the server (Save and start) to use the new settings.", Tone.Good);
                    else Log("Saved. Press Save and start to run it.", Tone.Good);
                }
                catch (OperationCanceledException) { Log("Stopped.", Tone.Warn); }
                catch (StopException e) { Log(e.Message, Tone.Bad); }
                catch (Exception e) { Log(e.Message, Tone.Bad); }
                finally { SetBusy(false); BeginInvoke((Action)RefreshStatus); }
            }) { IsBackground = true };
            worker.Start();
        }

        // Copies the game if asked, puts our mods and settings in, and writes settings\server.txt.
        void Apply(Choices c)
        {
            if (!IsInstall(c.Install)) throw new StopException("That Tribes folder has no Program\\Bin\\TV_CD_DVD.exe. Pick the folder that has Program and Content in it.");
            string root = c.Root;
            if (root.Length == 0) throw new StopException("Pick where the server should be set up.");
            if (c.Copy)
            {
                if (InProgramFiles(root)) throw new StopException("Don't put the server copy inside Program Files: Windows hides files written there. Try C:\\TribesServer.");
                if (string.Equals(Path.GetFullPath(c.Install).TrimEnd('\\'), Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    throw new StopException("The copy location is the same as the install. Pick a different folder, or choose \"Run the server from that folder\".");
                CopyGame(c);
            }
            else if (InProgramFiles(root)) throw new StopException("This Tribes folder is inside Program Files, where Windows hides the files a server writes. Choose \"Make a separate server copy\" instead (for example C:\\TribesServer).");

            string bin = Path.Combine(root, "Program", "Bin"), set = Path.Combine(root, "settings");
            Directory.CreateDirectory(set); Directory.CreateDirectory(Path.Combine(root, "downloads")); Directory.CreateDirectory(Path.Combine(root, "logs"));
            int n = Payload.WriteMods(bin, c.Promod);
            Log(n > 0 ? "Put " + n + " of our mods into Program\\Bin." : "Our mods in Program\\Bin are up to date.");
            if (c.Promod) { var back = Cleanup.RestorePromod(root); if (back.Count > 0) Log("Put the promod files back from " + Cleanup.Folder + ": " + string.Join(", ", back) + "."); }
            CleanBin(c, root);
            Payload.WriteSettings(set, c.Promod, m => Log(m, Tone.Warn));
            if (!Payload.CopySelf(root)) Log("The server is running from the Tribes Server Host in its folder, so that copy wasn't updated. Stop the server and save again to update it.", Tone.Warn);
            Engine.AdminPassword(set);

            var sb = new StringBuilder();
            sb.AppendLine("; Settings for the game server. Change a line, save, then restart the server.");
            sb.AppendLine("; Lines that start with ; are ignored. The Tribes Server Host window writes this file, but you can edit it by hand too.");
            sb.AppendLine();
            sb.AppendLine("ServerName=" + c.Name); sb.AppendLine("MaxPlayers=" + c.Players); sb.AppendLine("MaxSpectators=" + c.Spec);
            sb.AppendLine("Port=" + c.Port); sb.AppendLine("TickRate=" + c.Tick); sb.AppendLine("GamePassword=" + c.Password);
            sb.AppendLine();
            sb.AppendLine("; False: no promod, so weapons, armor, packs and vehicles have the original settings.");
            sb.AppendLine("Promod=" + TF(c.Promod));
            sb.AppendLine();
            sb.AppendLine("; The fixes. ReducedFog is the no-fog mod (see across the whole map); players still pick their own fog level in game with F11.");
            sb.AppendLine("ReducedFog=" + TF(c.ReducedFog));
            sb.AppendLine("BucklerDeflect=" + TF(c.Buck)); sb.AppendLine("LagComp=" + TF(c.Lag)); sb.AppendLine("MoveRate=" + (c.Move ? c.MoveRate : 0));
            sb.AppendLine("; True: weapons switch on your screen at once online instead of after a round trip (needs MoveRate on).");
            sb.AppendLine("WeaponSwitchLagFix=" + TF(c.SwitchFix));
            sb.AppendLine("xStats=" + TF(c.XStats)); sb.AppendLine("TestPanel=" + TF(c.Panel)); sb.AppendLine("SuperTank=" + TF(c.Tank));
            sb.AppendLine("; True: the in-game admin panel (Esc > Admin) opens its map list at once instead of scanning every map (no gameplay change, works in both modes).");
            sb.AppendLine("QuickAdmin=" + TF(c.Quick));
            sb.AppendLine("; True: report this server and its players to the website leaderboard at stats.tribesrevengeance.net (server-side only, players download nothing).");
            sb.AppendLine("StatsReport=" + TF(c.StatsRep));
            sb.AppendLine("; True: the spinfusor, grenade launcher, mortar, blaster and burner can fire as soon as they're switched to (the game's own wait is 0.3 s).");
            sb.AppendLine("InstantSwitch=" + TF(c.Instant));
            sb.AppendLine();
            sb.AppendLine("; Faster downloads of mods and maps. Forward this TCP port on the router. Leave DownloadURL empty to turn it off.");
            sb.AppendLine("DownloadURL=" + (c.Dl ? c.DlUrl : "")); sb.AppendLine("DownloadHost=" + (c.Dl ? c.DlHost : ""));
            sb.AppendLine();
            sb.AppendLine("; The server plays these in order. Players can also vote for any map in Content\\Maps.");
            foreach (var m in c.Maps) sb.AppendLine("Maps=" + m);
            File.WriteAllText(Path.Combine(set, "server.txt"), sb.ToString());
            Log("Wrote the settings for \"" + c.Name + "\" (" + (c.Promod ? "ProMod" : "Vanilla") + ", " + c.Maps.Count + " maps).");

            if (c.Promod)
            {
                var miss = Engine.PromodPackages.Where(p => !File.Exists(Path.Combine(bin, p + ".u"))).ToList();
                if (miss.Count > 0) Log("ProMod needs these files in Program\\Bin, which aren't there: " + string.Join(", ", miss) + ". Get the promod pack from the community downloads, or pick Vanilla.", Tone.Warn);
            }
            if (!File.Exists(Path.Combine(bin, "TVEd.u"))) Log("Program\\Bin\\TVEd.u isn't there. The server settings list it, so players may not be able to join. Copy it from a full Tribes install.", Tone.Warn);
            var missingMaps = c.Maps.Where(m => !File.Exists(Path.Combine(root, "Content", "Maps", m + ".tvm"))).ToList();
            if (missingMaps.Count > 0) Log("These maps aren't in the game folder and will be skipped: " + string.Join(", ", missingMaps) + ".", Tone.Warn);
        }
        // Packages the server doesn't use make it kick players whose copy differs (see Cleanup.cs), so they're moved out.
        void CleanBin(Choices c, string root)
        {
            Log("Checking Program\\Bin for packages the server doesn't use...");
            var unused = Cleanup.FindUnused(root, c.Promod);
            if (unused.Count == 0) { Log("Program\\Bin has only what the server uses."); return; }
            string list = string.Join(", ", unused);
            bool move = c.Copy;
            if (!move)
            {
                // Running from the folder someone may also play from: their HUD add-ons would stop working there, so ask.
                string q = "Program\\Bin has packages this server doesn't use:\r\n\r\n" + list + "\r\n\r\n" +
                    "A server holding a package that a player also has loaded, but in a different version, kicks that player at the next map change (\"corrupt game files\"). " +
                    "Client add-ons like HUDs belong in a player's game, not a server.\r\n\r\n" +
                    "Move them to the " + Cleanup.Folder + " folder (nothing is deleted)?\r\n\r\n" +
                    "If you also PLAY from this folder, those add-ons stop working in your game. Then answer No and use \"Make a separate server copy\" instead.";
                move = (bool)Invoke((Func<bool>)(() => MessageBox.Show(this, q, "Tribes Server Host", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes));
            }
            if (move) { Cleanup.MoveOut(root, unused); Log("Moved " + unused.Count + " packages the server doesn't use to " + Cleanup.Folder + " (they can get players kicked): " + list + ".", Tone.Good); }
            else Log("Left these in Program\\Bin: " + list + ". Players who have a different version of one loaded can get kicked at map change. A separate server copy leaves them out.", Tone.Warn);
        }

        static string TF(bool b) { return b ? "True" : "False"; }

        void CopyGame(Choices c)
        {
            Log("Working out what a server needs from the game folder...");
            var keep = c.OnlyRotation ? c.Maps : null;
            var plan = ServerCopy.Plan(c.Install, c.Root, keep, () => cancel);
            long free = ServerCopy.FreeBytes(c.Root), margin = 300L << 20;
            string drive = Path.GetPathRoot(Path.GetFullPath(c.Root));
            Log("The server copy is " + ServerCopy.Size(plan.Bytes + plan.AlreadyThere) + " (the game folder is " + ServerCopy.Size(plan.InstallBytes) + "; left out: " + ServerCopy.Size(plan.SkippedBytes) +
                " of single-player missions, movies and maps the server doesn't use)." + (plan.AlreadyThere > 0 ? " " + ServerCopy.Size(plan.AlreadyThere) + " of it is already there." : ""));
            if (free >= 0 && free < plan.Bytes + margin)
            {
                string msg = "There isn't enough space on " + drive + " for the server copy: it needs " + ServerCopy.Size(plan.Bytes + margin) + " and " + drive + " has " + ServerCopy.Size(free) + " free. Nothing was copied.";
                if (keep == null)
                {
                    var small = ServerCopy.Plan(c.Install, c.Root, c.Maps, () => cancel);
                    if (free >= small.Bytes + margin) msg += " Tick \"Copy only the maps in the rotation\": then it needs " + ServerCopy.Size(small.Bytes + margin) + ", which fits.";
                    else msg += " Pick a folder on a drive with more space.";
                }
                else msg += " Pick a folder on a drive with more space.";
                if (!InProgramFiles(c.Install)) msg += " Or choose \"Run the server from that folder\", which needs no copy.";
                throw new StopException(msg);
            }
            if (plan.Bytes == 0) { Log("The server copy is already up to date."); return; }
            Log("Copying " + ServerCopy.Size(plan.Bytes) + " to " + c.Root + ". This can take a few minutes.");
            long total = Math.Max(1, plan.Bytes); int lastPct = -1;
            ServerCopy.Run(plan, (done, file) =>
            {
                int pct = (int)(done * 100 / total);
                if (pct != lastPct) { lastPct = pct; SetStatus("COPYING", TvStyle.Accent, pct + "%  " + ServerCopy.Size(done) + " of " + ServerCopy.Size(total)); }
            }, () => cancel);
            Log("Game copied.", Tone.Good);
        }

        // ================================================================ start-with-Windows (the one step that needs admin)
        void SetupStartup(Choices c)
        {
            string old = Startup.SavedTask(c.Root);
            if (!c.Task)
            {
                if (old == null) return;
                Log("Turning off start-with-Windows (you'll see a Windows permission prompt)...");
                int rc = Startup.RunElevated("--remove-startup \"" + c.Root + "\" \"" + old + "\"");
                Log(rc == 0 ? "The server no longer starts with Windows." : rc == -2 ? "Skipped: the permission prompt was declined, so the server still starts with Windows." : "Couldn't remove the Windows task \"" + old + "\". " + ReadResult(c.Root), rc == 0 ? Tone.Good : Tone.Warn);
                return;
            }
            string task = Startup.TaskName(c.Name, c.Root);
            if (old != null && string.Equals(old, task, StringComparison.OrdinalIgnoreCase) && Startup.TaskIsCurrent(task, c.Root)) { Log("Start-with-Windows is already set up (task \"" + task + "\")."); return; }
            Log("Setting up start-with-Windows and the firewall (you'll see a Windows permission prompt)...");
            string sid = ""; try { sid = WindowsIdentity.GetCurrent().User.Value; } catch { }
            int dport = 0;
            if (c.Dl && c.DlHost.Length == 0) { var m = Regex.Match(c.DlUrl, @":(\d{1,5})/?$"); dport = m.Success ? int.Parse(m.Groups[1].Value) : 80; }
            int r = Startup.RunElevated("--setup-startup \"" + c.Root + "\" \"" + task + "\" \"" + sid + "\" " + dport + (old != null ? " \"" + old + "\"" : ""));
            if (r == 0) { Log("The server now starts with Windows (task \"" + task + "\").", Tone.Good); string extra = ReadResult(c.Root); if (extra.Length > 0) Log(extra, Tone.Warn); }
            else if (r == -2) Log("Skipped start-with-Windows: the permission prompt was declined. The server still runs from here; tick the box and save again to set it up later.", Tone.Warn);
            else Log("Couldn't set up start-with-Windows. " + ReadResult(c.Root) + " The server still runs from here.", Tone.Warn);
        }
        static string ReadResult(string root) { try { return File.ReadAllText(Startup.ResultFile(root)).Trim(); } catch { return ""; } }

        // ================================================================ start / stop
        void StartServer(string root)
        {
            string task = Startup.SavedTask(root); string o;
            string schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            bool started = false;
            if (task != null && Startup.TaskIsCurrent(task, root))
            {
                started = Startup.Tool(schtasks, "/run /tn \"" + task + "\"", out o) == 0;
                if (!started) { Log("Starting the server's Windows task (permission prompt)..."); started = Startup.RunElevated("--start-task \"" + task + "\"") == 0; }
                if (started) Log("Started the server in the background (Windows task \"" + task + "\").");
            }
            if (!started)
            {
                Process.Start(new ProcessStartInfo(Program.SelfPathIn(root), "--run") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true });
                Log("Started the server in the background.");
            }
            Log("Its messages show below. It takes about a minute to load the first map.");
        }

        // Asks the server to stop (it watches logs\stop-request), then makes sure. Returns true once it's stopped.
        bool StopAndWait(string root, string port)
        {
            try { Directory.CreateDirectory(Path.Combine(root, "logs")); File.WriteAllText(Path.Combine(root, "logs", "stop-request"), DateTime.Now.ToString("s")); } catch { }
            for (int i = 0; i < 30; i++) { if (!ServerRunning(port)) return true; Thread.Sleep(500); }
            string task = Startup.SavedTask(root), o;
            if (task != null)
            {
                if (Startup.Tool(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/end /tn \"" + task + "\"", out o) != 0) Startup.RunElevated("--stop-task \"" + task + "\"");
            }
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Program.ExeName)))
            {
                try { if (p.Id != Process.GetCurrentProcess().Id && string.Equals(p.MainModule.FileName, Program.SelfPathIn(root), StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch { }
            }
            for (int i = 0; i < 20; i++) { if (!ServerRunning(port)) return true; Thread.Sleep(500); }
            return false;
        }

        void StopServer()
        {
            if (busy) { cancel = true; Log("Stopping..."); return; }
            string root = ServerRoot(), port = SavedPort(root);
            if (port == null || !ServerRunning(port)) { Log("The server isn't running."); return; }
            SetBusy(true);
            new Thread(() =>
            {
                Log("Stopping the server...");
                bool ok = StopAndWait(root, port);
                Log(ok ? "The server is stopped." + (Startup.SavedTask(root) != null ? " It starts again with Windows, or with Save and start." : "") : "The server didn't stop. Use Task Manager to end TribesServerHost.exe and TV_CD_DVD.exe.", ok ? Tone.Good : Tone.Bad);
                SetBusy(false); BeginInvoke((Action)RefreshStatus);
            }) { IsBackground = true }.Start();
        }

        // Check maps / make download files run here in the window, on the saved settings.
        void CheckOrMake(bool check)
        {
            var btn = check ? btnCheck : btnMakeDl;
            if (busy) { if (worker != null && worker.IsAlive && btn.Text.StartsWith("Cancel")) { cancel = true; Log("Stopping after this step..."); } return; }
            string root = ServerRoot(), port = SavedPort(root);
            if (port == null) { Log("Save the settings first.", Tone.Warn); return; }
            if (check && ServerRunning(port)) { Log("Stop the server first: checking loads each map on the same port.", Tone.Warn); return; }
            cancel = false; string label = btn.Text; btn.Text = "Cancel"; SetBusy(true, btn);
            Log(check ? "Loading every map in the rotation once to check it. This takes about a minute a map." : "Making the compressed download copies of mods and maps that are missing or out of date...");
            worker = new Thread(() =>
            {
                var en = new Engine(root, false, (t, tone) => Log(t, tone));
                try { if (check) en.Check(() => cancel); else en.MakeDownloads(); }
                finally { BeginInvoke((Action)(() => { btn.Text = label; })); SetBusy(false); BeginInvoke((Action)RefreshStatus); }
            }) { IsBackground = true };
            worker.Start();
        }

        void ShowPassword()
        {
            string set = Path.Combine(ServerRoot(), "settings");
            if (!Directory.Exists(set)) { Log("Save the settings first: the admin password is made then.", Tone.Warn); return; }
            string pw = Engine.AdminPassword(set);
            MessageBox.Show(this, "Admin login: Admin\r\nPassword: " + pw + "\r\n\r\nIn the game console:  adminlogin Admin " + pw + "\r\n\r\nIt's kept in settings\\admin-password.txt. Change it there, then restart the server.", "Server admin password", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (busy && MessageBox.Show(this, "Tribes Server Host is still working (copying or checking). Close anyway?", "Tribes Server Host", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { e.Cancel = true; return; }
            cancel = true;
        }
    }
}
