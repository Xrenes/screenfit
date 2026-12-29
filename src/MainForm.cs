using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace ScreenFit
{
    class MainForm : Form
    {
        static readonly Color Accent = Color.FromArgb(0, 95, 184);
        static readonly Color Good = Color.FromArgb(16, 124, 16);
        static readonly Color Muted = Color.FromArgb(100, 100, 100);
        static readonly Color Warn = Color.FromArgb(180, 40, 30);
        static readonly string[] SideNames = { "Bottom", "Top", "Left", "Right" };
        static readonly int[] SideEdges = { Edge.Bottom, Edge.Top, Edge.Left, Edge.Right };
        static readonly string[] OrientationNames = { "Landscape", "Portrait", "Landscape (flipped)", "Portrait (flipped)" };
        static readonly string[] TaskbarNames =
        {
            "Automatic \u2013 move it off the black side", "Top", "Bottom", "Left", "Right", "Hide it", "Don't change it"
        };
        const int HotkeyRescue = 1, HotkeyTaskbar = 2;
        const int WM_QUERYENDSESSION = 0x0011;

        readonly ApplicationContext context;
        readonly Config cfg = Config.Load();
        readonly float scale = 1f;
        List<MonitorInfo> monitors = new List<MonitorInfo>();
        MonitorInfo target;
        ReserveBar bar;
        NotifyIcon tray;
        readonly Timer tick = new Timer { Interval = 1000 };
        readonly Timer displayDebounce = new Timer { Interval = 900 };
        readonly Timer startupCheck = new Timer { Interval = 5000 };
        bool loading, busy, quitting, taskbarHidden, taskbarToggled, hintShown;
        Icon appIcon, smallIcon;

        Label lblStatus, lblDetail, lblBusy, lblPanel, lblTaskbarNow, lblTaskbarInfo;
        Button btnFix, btnOff, btnMark, btnInstallEP, btnUninstallEP, btnEPSettings, btnLock;
        Label lblEP;
        ComboBox cmbAlign;
        Control alignRow;
        ComboBox cmbScreen, cmbOrientation, cmbSide, cmbTaskbar;
        NumericUpDown numCm, numPx, numPanel;
        CheckBox chkMouse, chkRescue, chkAutostart, chkOpenAtStartup;
        ToolStripMenuItem miFix, miOff;

        public MainForm(ApplicationContext context, bool background)
        {
            this.context = context;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            LoadIcons();
            BuildUi();
            ShowInTaskbar = false;   // lives near the clock (the ^ arrow), not on the taskbar
            BuildTray();

            RefreshMonitors();
            if (!cfg.AutostartInitialized)
            {
                try { Installer.Autostart = true; } catch { }
                cfg.AutostartInitialized = true;
                cfg.Save();
            }
            LoadControls();

            var h = Handle;   // create the window now, so hotkeys and messages work while it is hidden
            Native.RegisterHotKey(h, HotkeyRescue, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (int)Keys.R);
            Native.RegisterHotKey(h, HotkeyTaskbar, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (int)Keys.T);

            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            displayDebounce.Tick += (s, e) => { displayDebounce.Stop(); OnDisplaysSettled(); };
            tick.Tick += (s, e) => OnTick();
            tick.Start();
            startupCheck.Tick += (s, e) => { startupCheck.Stop(); EnsureTaskbar(false); };
            startupCheck.Start();
            StartSignalListener();

            // Started with Windows: the black area is protected straight away, without asking,
            // because a question could open behind the black strip where it cannot be seen.
            if (background && cfg.IsMeasured && !cfg.Enabled) { cfg.Enabled = true; cfg.Save(); }
            ApplyState();
            if (!background || !cfg.IsMeasured || cfg.OpenAtStartup) ShowMain();
        }

        // ================================================================ derived values

        int Orientation { get { return target != null ? target.Orientation : 0; } }
        int CurrentEdge { get { return cfg.EdgeFor(Orientation); } }
        int CurrentPx { get { return target == null ? 0 : (int)Math.Round(cfg.Fraction * Edge.Across(target.Bounds, CurrentEdge)); } }
        bool Active { get { return cfg.Enabled && target != null && CurrentPx > 0; } }

        static int NaturalHeightPx(MonitorInfo m) { return m.Orientation % 2 == 0 ? m.Bounds.Height : m.Bounds.Width; }

        double CmPerPixel
        {
            get { return target == null || cfg.PanelHeightCm <= 0 ? 0 : cfg.PanelHeightCm / NaturalHeightPx(target); }
        }

        static double DefaultPanelHeightCm(MonitorInfo m)
        {
            if (m.PanelHeightCm > 0) return m.PanelHeightCm;     // reported by the monitor itself
            double w = m.Orientation % 2 == 0 ? m.Bounds.Width : m.Bounds.Height, h = NaturalHeightPx(m);
            return Math.Round(24 * 2.54 * h / Math.Sqrt(w * w + h * h), 1);   // otherwise assume 24 inches
        }

        // ================================================================ user interface

        int S(int v) { return (int)Math.Round(v * scale); }

        void LoadIcons()
        {
            try
            {
                var asm = typeof(MainForm).Assembly;
                using (var s = asm.GetManifestResourceStream("ScreenFit.ico")) appIcon = new Icon(s);
                using (var s = asm.GetManifestResourceStream("ScreenFit.ico")) smallIcon = new Icon(s, SystemInformation.SmallIconSize);
            }
            catch { appIcon = smallIcon = SystemIcons.Application; }
        }

        void BuildUi()
        {
            Text = "ScreenFit";
            Icon = appIcon;
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Color.White;
            Padding = new Padding(S(18), S(10), S(18), S(14));

            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            Controls.Add(root);

            root.Controls.Add(new Label { Text = "ScreenFit", AutoSize = true, Font = new Font("Segoe UI Semibold", 17f), Margin = new Padding(0) });
            lblStatus = new Label { AutoSize = true, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), Margin = new Padding(0, S(6), 0, 0) };
            lblDetail = new Label { AutoSize = true, ForeColor = Muted, MaximumSize = new Size(S(600), 0), Margin = new Padding(0, S(2), 0, S(10)) };
            root.Controls.Add(lblStatus);
            root.Controls.Add(lblDetail);

            btnFix = new Button
            {
                Text = "Fix my screen", AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                BackColor = Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                Padding = new Padding(S(18), S(6), S(18), S(6)), Margin = new Padding(0, 0, S(8), 0), Cursor = Cursors.Hand,
            };
            btnFix.FlatAppearance.BorderSize = 0;
            btnOff = new Button
            {
                Text = "Turn off", AutoSize = true, Padding = new Padding(S(10), S(4), S(10), S(4)), Margin = new Padding(0),
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Bottom,
            };
            lblBusy = new Label { AutoSize = true, ForeColor = Accent, Anchor = AnchorStyles.Left, Margin = new Padding(S(12), 0, 0, 0) };
            root.Controls.Add(Row(btnFix, btnOff, lblBusy));

            // 1 - which screen
            cmbScreen = Combo(S(340));
            var btnIdentify = Btn("Identify screens");
            cmbOrientation = Combo(S(190));
            cmbOrientation.Items.AddRange(OrientationNames);
            var g1 = Grid(3);
            AddRow(g1, Caption("Screen:"), cmbScreen, btnIdentify);
            AddRow(g1, Caption("Orientation:"), cmbOrientation, Hint("Changing it turns the picture."));
            AddSection(root, "1   The damaged screen", g1);

            // 2 - the black area
            cmbSide = Combo(S(120));
            cmbSide.Items.AddRange(SideNames);
            btnMark = Btn("Mark it on the screen\u2026");
            numCm = Num(1, 0.1m, 0, 100, S(72));
            numPx = Num(0, 1, 0, 8000, S(78));
            numPanel = Num(1, 0.1m, 5, 400, S(72));
            lblPanel = Caption("Screen height:");
            var g2 = Grid(3);
            AddRow(g2, Caption("Black side:"), cmbSide, btnMark);
            AddRow(g2, Caption("Size:"), Row(numCm, Caption("cm    ="), numPx, Caption("pixels")));
            AddRow(g2, lblPanel, Row(numPanel, Caption("cm"), Hint("the whole picture, edge to edge")));
            AddSection(root, "2   The black area", g2);

            // 3 - taskbar
            cmbTaskbar = Combo(S(300));
            cmbTaskbar.Items.AddRange(TaskbarNames);
            btnInstallEP = Btn("Install ExplorerPatcher");
            lblTaskbarNow = Wrap(SystemColors.ControlText);
            lblTaskbarInfo = Wrap(Muted);
            var g3 = Grid(3);
            AddRow(g3, Caption("Taskbar:"), cmbTaskbar, null);
            var moveButtons = new List<Control> { Caption("Move it now:") };
            for (int i = 0; i < 4; i++)
            {
                int edge = new[] { Edge.Top, Edge.Bottom, Edge.Left, Edge.Right }[i];
                var b = Btn(new[] { "Top", "Bottom", "Left", "Right" }[i]);
                b.Click += (s, e) => MoveTaskbarNow(edge);
                moveButtons.Add(b);
            }
            AddSpan(g3, Row(moveButtons.ToArray()));
            AddSpan(g3, lblTaskbarNow);
            AddSpan(g3, lblTaskbarInfo);
            AddSection(root, "3   The taskbar", g3);

            // 3b - ExplorerPatcher controls
            btnUninstallEP = Btn("Uninstall it");
            btnEPSettings = Btn("ExplorerPatcher settings\u2026");
            btnLock = Btn("Unlock taskbar");
            lblEP = Wrap(Muted);
            cmbAlign = Combo(S(260));
            cmbAlign.Items.AddRange(Taskbar.AlignNames);
            cmbAlign.SelectedIndexChanged += (s, e) =>
            {
                if (loading || cmbAlign.SelectedIndex < 0) return;
                Taskbar.Alignment = Taskbar.AlignValues[cmbAlign.SelectedIndex];
            };
            var g3b = Grid(1);
            AddRow(g3b, Row(btnInstallEP, btnEPSettings, btnLock, btnUninstallEP));
            alignRow = Row(Caption("Icons:"), cmbAlign);
            AddRow(g3b, alignRow);
            AddRow(g3b, lblEP);
            AddSection(root, "    ExplorerPatcher (lets the Windows 11 taskbar move)", g3b);

            // 4 - automatic help
            chkMouse = Check("Keep the mouse pointer out of the black area");
            chkRescue = Check("Move windows out of the black area automatically");
            chkAutostart = Check("Start ScreenFit with Windows");
            var g4 = Grid(1);
            AddRow(g4, chkMouse);
            AddRow(g4, chkRescue);
            AddRow(g4, chkAutostart);
            chkOpenAtStartup = Check("Open this window when Windows starts");
            AddRow(g4, chkOpenAtStartup);
            AddRow(g4, Hint("Shortcuts:   Ctrl+Alt+R  pull windows out of the black area      Ctrl+Alt+T  show / hide the taskbar"));
            AddSection(root, "4   Automatic help", g4);

            var btnUninstall = Btn("Uninstall\u2026");
            var btnExit = Btn("Exit ScreenFit");
            var btnClose = Btn("Close");
            var footer = Row(btnUninstall, btnExit, btnClose);
            footer.Anchor = AnchorStyles.Right;
            footer.Margin = new Padding(0, S(16), 0, 0);
            root.Controls.Add(footer);

            btnFix.Click += (s, e) => FixMyScreen();
            btnOff.Click += (s, e) => TurnOff();
            btnIdentify.Click += (s, e) => { foreach (var m in monitors) new IdentifyForm(m).Show(); };
            btnMark.Click += (s, e) => MarkOnScreen();
            btnInstallEP.Click += (s, e) => EnsureTaskbar(true, true);
            btnEPSettings.Click += (s, e) =>
            {
                string err = Taskbar.OpenExplorerPatcherSettings();
                if (err != null) MessageBox.Show(this, err, "ScreenFit", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            btnLock.Click += (s, e) =>
            {
                Taskbar.Locked = !Taskbar.Locked;
                UpdateTaskbarLabels();
                if (!Taskbar.Locked) Notify("Taskbar unlocked: drag an empty part of it to any side of the screen. Lock it again when you're done.");
            };
            btnUninstallEP.Click += (s, e) => UninstallExplorerPatcher();
            btnUninstall.Click += (s, e) => StartUninstall();
            btnExit.Click += (s, e) => Quit();
            btnClose.Click += (s, e) => HideMain();
            cmbScreen.SelectedIndexChanged += (s, e) => OnScreenChosen();
            cmbOrientation.SelectedIndexChanged += (s, e) => { if (!loading) Rotate(cmbOrientation.SelectedIndex); };
            cmbSide.SelectedIndexChanged += (s, e) => OnSideChosen();
            numPx.ValueChanged += (s, e) => OnSizeChanged(false);
            numCm.ValueChanged += (s, e) => OnSizeChanged(true);
            numPanel.ValueChanged += (s, e) => OnPanelChanged();
            cmbTaskbar.SelectedIndexChanged += (s, e) => OnTaskbarModeChosen();
            chkMouse.CheckedChanged += (s, e) => { if (loading) return; cfg.MouseGuard = chkMouse.Checked; cfg.Save(); ApplyState(); };
            chkRescue.CheckedChanged += (s, e) => { if (loading) return; cfg.AutoRescue = chkRescue.Checked; cfg.Save(); };
            chkAutostart.CheckedChanged += (s, e) => { if (loading) return; try { Installer.Autostart = chkAutostart.Checked; } catch { } chkOpenAtStartup.Enabled = chkAutostart.Checked; };
            chkOpenAtStartup.CheckedChanged += (s, e) => { if (loading) return; cfg.OpenAtStartup = chkOpenAtStartup.Checked; cfg.Save(); };
        }

        Label Caption(string t) { return new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, S(6), S(8), S(6)) }; }
        Label Hint(string t) { var l = Caption(t); l.ForeColor = Muted; return l; }
        Label Wrap(Color c) { return new Label { AutoSize = true, ForeColor = c, MaximumSize = new Size(S(600), 0), Margin = new Padding(0, S(4), 0, 0) }; }
        CheckBox Check(string t) { return new CheckBox { Text = t, AutoSize = true, Margin = new Padding(0, S(3), 0, S(3)) }; }

        ComboBox Combo(int width)
        {
            return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Anchor = AnchorStyles.Left, Margin = new Padding(0, S(3), S(8), S(3)) };
        }

        NumericUpDown Num(int decimals, decimal step, decimal min, decimal max, int width)
        {
            return new NumericUpDown
            {
                DecimalPlaces = decimals, Increment = step, Minimum = min, Maximum = max, Width = width,
                TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left, Margin = new Padding(0, S(3), S(6), S(3)),
            };
        }

        Button Btn(string t)
        {
            return new Button
            {
                Text = t, AutoSize = true, Anchor = AnchorStyles.Left, UseVisualStyleBackColor = true,
                Padding = new Padding(S(6), S(2), S(6), S(2)), Margin = new Padding(0, S(2), S(6), S(2)),
            };
        }

        static FlowLayoutPanel Row(params Control[] cells)
        {
            var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0), Anchor = AnchorStyles.Left };
            f.Controls.AddRange(cells);
            return f;
        }

        static TableLayoutPanel Grid(int columns)
        {
            var t = new TableLayoutPanel { ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            for (int i = 0; i < columns; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            return t;
        }

        static void AddRow(TableLayoutPanel g, params Control[] cells)
        {
            int row = g.RowCount;
            g.RowCount = row + 1;
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            for (int c = 0; c < cells.Length; c++) if (cells[c] != null) g.Controls.Add(cells[c], c, row);
        }

        static void AddSpan(TableLayoutPanel g, Control c)
        {
            int row = g.RowCount;
            g.RowCount = row + 1;
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.Controls.Add(c, 0, row);
            g.SetColumnSpan(c, g.ColumnCount);
        }

        void AddSection(TableLayoutPanel root, string title, Control content)
        {
            root.Controls.Add(new Label
            {
                Text = title, AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = Accent,
                Margin = new Padding(0, S(8), 0, S(2)),
            });
            content.Margin = new Padding(S(16), 0, 0, 0);
            root.Controls.Add(content);
        }

        void BuildTray()
        {
            var menu = new ContextMenuStrip();
            var open = new ToolStripMenuItem("Open ScreenFit", null, (s, e) => ShowMain());
            open.Font = new Font(open.Font, FontStyle.Bold);
            miFix = new ToolStripMenuItem("Fix my screen", null, (s, e) => { ShowMain(); FixMyScreen(); });
            miOff = new ToolStripMenuItem("Turn off", null, (s, e) => TurnOff());
            var rescue = new ToolStripMenuItem("Pull windows out of the black area", null, (s, e) => RescueNow()) { ShortcutKeyDisplayString = "Ctrl+Alt+R" };
            var toggle = new ToolStripMenuItem("Show / hide the taskbar", null, (s, e) => ToggleTaskbar()) { ShortcutKeyDisplayString = "Ctrl+Alt+T" };
            var exit = new ToolStripMenuItem("Exit ScreenFit", null, (s, e) => Quit());
            menu.Items.AddRange(new ToolStripItem[] { open, miFix, miOff, new ToolStripSeparator(), rescue, toggle, new ToolStripSeparator(), exit });
            tray = new NotifyIcon { Icon = smallIcon, Text = "ScreenFit", Visible = true, ContextMenuStrip = menu };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };
        }

        // ================================================================ screens and controls

        void RefreshMonitors()
        {
            monitors = Monitors.GetAll();
            target = null;
            if (!string.IsNullOrEmpty(cfg.MonitorId))
                target = monitors.FirstOrDefault(m => string.Equals(m.Id, cfg.MonitorId, StringComparison.OrdinalIgnoreCase));
            if (target == null && string.IsNullOrEmpty(cfg.MonitorId))
            {
                target = monitors.FirstOrDefault(m => m.Primary) ?? monitors.FirstOrDefault();
                if (target != null) { cfg.MonitorId = target.Id; cfg.Save(); }
            }
            if (target != null && cfg.PanelHeightCm <= 0) { cfg.PanelHeightCm = DefaultPanelHeightCm(target); cfg.Save(); }
        }

        void LoadControls()
        {
            loading = true;
            try
            {
                cmbScreen.Items.Clear();
                foreach (var m in monitors) cmbScreen.Items.Add(m.Label);
                cmbScreen.SelectedIndex = target == null ? -1 : monitors.IndexOf(target);
                bool has = target != null;
                cmbOrientation.Enabled = cmbSide.Enabled = btnMark.Enabled = numCm.Enabled = numPx.Enabled = numPanel.Enabled = has;
                if (has)
                {
                    int edge = CurrentEdge, across = Edge.Across(target.Bounds, edge);
                    cmbOrientation.SelectedIndex = target.Orientation;
                    cmbSide.SelectedIndex = Array.IndexOf(SideEdges, edge);
                    numPx.Maximum = across;
                    numPx.Value = Clamp(numPx, CurrentPx);
                    numCm.Value = Clamp(numCm, (decimal)Math.Round(CurrentPx * CmPerPixel, 1));
                    lblPanel.Text = Edge.IsHorizontal(edge) ? "Screen height:" : "Screen width:";
                    numPanel.Value = Clamp(numPanel, (decimal)Math.Round(across * CmPerPixel, 1));
                }
                cmbTaskbar.SelectedIndex = (int)cfg.Taskbar;
                chkMouse.Checked = cfg.MouseGuard;
                chkRescue.Checked = cfg.AutoRescue;
                chkAutostart.Checked = Installer.Autostart;
                chkOpenAtStartup.Checked = cfg.OpenAtStartup;
                chkOpenAtStartup.Enabled = chkAutostart.Checked;
            }
            finally { loading = false; }
            UpdateTaskbarLabels();
            UpdateStatus();
        }

        static decimal Clamp(NumericUpDown n, decimal v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

        void OnScreenChosen()
        {
            if (loading || cmbScreen.SelectedIndex < 0 || cmbScreen.SelectedIndex >= monitors.Count) return;
            var m = monitors[cmbScreen.SelectedIndex];
            if (target != null && m.Id == target.Id) return;
            cfg.MonitorId = m.Id;
            cfg.PanelHeightCm = DefaultPanelHeightCm(m);
            cfg.TaskbarFailKey = "";
            cfg.Save();
            target = m;
            LoadControls();
            ApplyState();
            if (Active) EnsureTaskbar(false);
        }

        void OnSideChosen()
        {
            if (loading || target == null || cmbSide.SelectedIndex < 0) return;
            int px = CurrentPx, edge = SideEdges[cmbSide.SelectedIndex];
            cfg.SetEdge(Orientation, edge);
            if (px > 0) cfg.Fraction = px / (double)Edge.Across(target.Bounds, edge);   // keep the same size
            cfg.TaskbarFailKey = "";
            SaveAndApply();
            if (Active) EnsureTaskbar(false);
        }

        void OnSizeChanged(bool fromCm)
        {
            if (loading || target == null) return;
            int across = Edge.Across(target.Bounds, CurrentEdge);
            if (fromCm)
            {
                if (CmPerPixel <= 0) return;
                cfg.Fraction = (double)numCm.Value / CmPerPixel / across;
            }
            else cfg.Fraction = (double)numPx.Value / across;
            SaveAndApply();
        }

        void OnPanelChanged()
        {
            if (loading || target == null) return;
            double cmPerPx = (double)numPanel.Value / Edge.Across(target.Bounds, CurrentEdge);
            cfg.PanelHeightCm = cmPerPx * NaturalHeightPx(target);
            SaveAndApply();
        }

        void OnTaskbarModeChosen()
        {
            if (loading || cmbTaskbar.SelectedIndex < 0) return;
            cfg.Taskbar = (TaskbarMode)cmbTaskbar.SelectedIndex;
            cfg.TaskbarFailKey = "";
            cfg.Save();
            taskbarToggled = false;
            ApplyState();
            if (Active) EnsureTaskbar(true);
            else UpdateTaskbarLabels();
        }

        void SaveAndApply()
        {
            cfg.Save();
            LoadControls();
            ApplyState();
        }

        void UpdateStatus()
        {
            if (lblStatus == null) return;
            string amount = CurrentPx + " pixels" + (CmPerPixel > 0 ? " (" + (CurrentPx * CmPerPixel).ToString("0.0") + " cm)" : "");
            string where = "the " + Edge.Names[CurrentEdge] + " " + amount + " of " + (target != null ? "Screen " + target.Number : "the screen");
            if (target == null)
                SetStatus("The damaged screen is not connected", Muted,
                    "ScreenFit starts working again as soon as it is connected. You can also choose another screen below.");
            else if (CurrentPx <= 0)
                SetStatus("Mark the black area to get started", Accent,
                    "Press \u201cMark it on the screen\u2026\u201d below (or type its size), then press Fix my screen.");
            else if (Active)
                SetStatus("\u25CF  Working", Good, "Windows no longer uses " + where + ".");
            else
                SetStatus("\u25CB  Off", Muted, "Press Fix my screen to stop Windows from using " + where + ".");
            btnOff.Enabled = Active && !busy;
            if (miOff != null) miOff.Enabled = Active;
            if (tray != null) tray.Text = Active ? "ScreenFit \u2013 working" : "ScreenFit \u2013 off";
        }

        void SetStatus(string title, Color color, string detail)
        {
            lblStatus.Text = title;
            lblStatus.ForeColor = color;
            lblDetail.Text = detail;
        }

        void UpdateTaskbarLabels()
        {
            if (lblTaskbarNow == null) return;
            if (target == null) { lblTaskbarNow.Text = ""; lblTaskbarInfo.Text = ""; btnInstallEP.Visible = false; return; }

            var tb = Taskbar.OnScreen(target.DeviceName);
            if (tb == null)
            {
                lblTaskbarNow.Text = "This screen has no taskbar.";
                lblTaskbarNow.ForeColor = SystemColors.ControlText;
            }
            else if (taskbarHidden)
            {
                lblTaskbarNow.Text = "The taskbar is hidden. Press Ctrl+Alt+T to show it for a moment.";
                lblTaskbarNow.ForeColor = SystemColors.ControlText;
            }
            else
            {
                int now = Taskbar.EdgeOf(tb, target.Bounds);
                bool inBlack = CurrentPx > 0 && now == CurrentEdge;
                lblTaskbarNow.Text = "The taskbar is at the " + Edge.Names[now] + " of this screen" +
                                     (inBlack ? " \u2013 inside the black area, where you can't see it." : ".");
                lblTaskbarNow.ForeColor = inBlack ? Warn : SystemColors.ControlText;
            }

            if (!Taskbar.IsWindows11)
                lblTaskbarInfo.Text = "Windows 10 can put the taskbar on any side by itself.";
            else if (Taskbar.ExplorerPatcherInstalled && !Taskbar.Windows11TaskbarRunning)
                lblTaskbarInfo.Text = "ExplorerPatcher is installed, so the taskbar can go on any side.";
            else if (Taskbar.ExplorerPatcherInstalled)
                lblTaskbarInfo.Text = "ExplorerPatcher is installed, but the Windows 11 taskbar is still in use. Fix my screen switches " +
                                      "to the Windows 10 style taskbar, which can move.";
            else
                lblTaskbarInfo.Text = "Windows 11 keeps its taskbar at the bottom. To move it, ScreenFit installs the free " +
                                      "ExplorerPatcher when needed (it asks you first).";
            bool ep = Taskbar.ExplorerPatcherInstalled;
            btnInstallEP.Visible = Taskbar.IsWindows11 && !ep;
            btnUninstallEP.Visible = btnEPSettings.Visible = ep;
            btnLock.Visible = Taskbar.CanMove;
            alignRow.Visible = ep;
            int ai = Array.IndexOf(Taskbar.AlignValues, Taskbar.Alignment);
            bool was = loading; loading = true;
            cmbAlign.SelectedIndex = ai >= 0 ? ai : -1;
            loading = was;
            lblTaskbarInfo.Visible = !ep;   // the ExplorerPatcher area below says the rest
            btnLock.Text = Taskbar.Locked ? "Unlock taskbar" : "Lock taskbar";
            if (!Taskbar.IsWindows11)
                lblEP.Text = "Not needed on Windows 10: its own taskbar can already go on any side. (Centering the icons is not a built-in Windows 10 feature.)";
            else if (!ep)
                lblEP.Text = "How it works: 1) Press Install ExplorerPatcher and allow it when Windows asks.  2) Wait about a minute " +
                             "while the taskbar restarts.  3) Press Top (or Left / Right) above. You can also unlock the taskbar and drag it.";
            else if (Taskbar.Windows11TaskbarRunning)
                lblEP.Text = "ExplorerPatcher is installed, but the Windows 11 taskbar is still in use. Press Top / Left / Right above " +
                             "and ScreenFit switches to the Windows 10 style taskbar first.";
            else
                lblEP.Text = "Ready. Use Top / Bottom / Left / Right above, or unlock the taskbar and drag it. " +
                             "More options (Start menu, icons, style) are in ExplorerPatcher settings.";
        }

        // ================================================================ doing the work

        void FixMyScreen()
        {
            if (busy) return;
            if (target == null)
            {
                MessageBox.Show(this, "The screen with the black area is not connected right now.", "ScreenFit",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (CurrentPx <= 0)
            {
                MarkOnScreen();
                if (CurrentPx <= 0) return;
            }
            cfg.Enabled = true;
            cfg.TaskbarFailKey = "";
            cfg.Save();
            taskbarToggled = false;
            ApplyState();
            WindowRescue.Run(target.Bounds, CurrentEdge, CurrentPx, true);
            EnsureTaskbar(true);
        }

        void TurnOff()
        {
            cfg.Enabled = false;
            cfg.Save();
            taskbarToggled = false;
            ApplyState();
            UpdateTaskbarLabels();
        }

        /// Makes the reserved strip, the mouse guard and a hidden taskbar match the settings.
        void ApplyState()
        {
            if (quitting) return;
            if (Active)
            {
                int edge = CurrentEdge, px = CurrentPx;
                if (bar == null) bar = new ReserveBar();
                bar.Apply(target.Bounds, edge, px);
                if (cfg.MouseGuard)
                    MouseGuard.Set(Edge.Strip(target.Bounds, edge, px), target.Bounds, edge, monitors.Select(m => m.Bounds).ToArray());
                else MouseGuard.Clear();
            }
            else
            {
                RemoveBar();
                MouseGuard.Clear();
            }
            ApplyTaskbarVisibility();
            UpdateStatus();
        }

        void RemoveBar()
        {
            if (bar == null) return;
            bar.Close();
            bar.Dispose();
            bar = null;
        }

        void ApplyTaskbarVisibility()
        {
            bool hide = (Active && cfg.Taskbar == TaskbarMode.Hide) != taskbarToggled;
            if (hide)
            {
                var screen = target ?? monitors.FirstOrDefault(m => m.Primary);
                if (screen == null) return;
                Taskbar.Hide(screen.DeviceName, screen.Bounds, target != null && cfg.IsMeasured ? CurrentEdge : -1);
                taskbarHidden = true;
            }
            else if (taskbarHidden)
            {
                Taskbar.Unhide();
                taskbarHidden = false;
            }
        }

        void OnTick()
        {
            if (quitting) return;
            if (taskbarHidden) ApplyTaskbarVisibility();      // Explorer sometimes shows it again
            if (Active && cfg.AutoRescue && !busy) WindowRescue.Run(target.Bounds, CurrentEdge, CurrentPx, false);
        }

        int WantedTaskbarEdge()
        {
            var tb = Taskbar.OnScreen(target.DeviceName);
            if (tb == null) return -1;
            int now = Taskbar.EdgeOf(tb, target.Bounds), black = CurrentEdge;
            switch (cfg.Taskbar)
            {
                case TaskbarMode.Automatic: return now == black ? Edge.Opposite(black) : -1;
                case TaskbarMode.Top: return now == Edge.Top ? -1 : Edge.Top;
                case TaskbarMode.Bottom: return now == Edge.Bottom ? -1 : Edge.Bottom;
                case TaskbarMode.Left: return now == Edge.Left ? -1 : Edge.Left;
                case TaskbarMode.Right: return now == Edge.Right ? -1 : Edge.Right;
                default: return -1;
            }
        }

        /// Moves the taskbar if it has to move. 'interactive' = the user just asked for something, so ScreenFit may
        /// ask about ExplorerPatcher and restart Explorer; otherwise it only tries the quiet way.
        void EnsureTaskbar(bool interactive, bool installOnly = false, bool manual = false)
        {
            UpdateTaskbarLabels();
            if (busy || quitting || target == null) return;
            int want = -1;
            if (!installOnly)
            {
                if (!Active && !manual) return;
                want = WantedTaskbarEdge();
                if (want < 0) return;
            }
            string key = target.Id + "|" + CurrentEdge + "|" + want;
            if (!interactive && cfg.TaskbarFailKey == key) return;

            bool needInstall = Taskbar.IsWindows11 && !Taskbar.ExplorerPatcherInstalled;
            bool needStyle = Taskbar.IsWindows11 && !needInstall &&
                             (Taskbar.ExplorerPatcherStyle == 0 || Taskbar.Windows11TaskbarRunning);
            if (installOnly && !needInstall) return;
            if ((needInstall || needStyle) && !interactive) return;
            if (needInstall && !AskInstall()) return;
            if (needStyle && !AskStyle()) return;

            var screen = target;
            SetBusy(needInstall ? "Downloading ExplorerPatcher\u2026" : "Moving the taskbar\u2026");
            var worker = new Thread(() =>
            {
                string error = null;
                bool ok = true;
                try
                {
                    if (needInstall)
                    {
                        string file = Taskbar.DownloadExplorerPatcher();
                        Ui(() => lblBusy.Text = "Installing ExplorerPatcher \u2013 allow it when Windows asks\u2026");
                        error = Taskbar.RunInstaller(file);
                        ok = error == null;
                    }
                    if (ok && Taskbar.IsWindows11 && (Taskbar.ExplorerPatcherStyle == 0 || Taskbar.Windows11TaskbarRunning))
                    {
                        Ui(() => lblBusy.Text = "Switching to the Windows 10 style taskbar\u2026");
                        if (Taskbar.ExplorerPatcherStyle == 0) Taskbar.ExplorerPatcherStyle = 2;
                        Taskbar.RestartExplorer(null);
                        if (Taskbar.Windows11TaskbarRunning)
                        {
                            ok = false;
                            error = "ExplorerPatcher did not switch to its Windows 10 style taskbar. Open its settings " +
                                    "(right-click the taskbar \u203a Properties) and check \u201cTaskbar style\u201d.";
                        }
                    }
                    if (ok && want >= 0)
                    {
                        Ui(() => lblBusy.Text = "Moving the taskbar\u2026");
                        ok = Taskbar.Move(screen, want, interactive);
                        if (!ok) error = "Windows did not let ScreenFit move the taskbar to the " + Edge.Names[want] + ".";
                    }
                }
                catch (Exception ex) { ok = false; error = ex.Message; }
                Ui(() => TaskbarDone(ok, error, key, interactive, want));
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        void TaskbarDone(bool ok, string error, string key, bool interactive, int want)
        {
            ClearBusy();
            cfg.TaskbarFailKey = ok ? "" : key;
            cfg.Save();
            ApplyState();
            UpdateTaskbarLabels();
            if (ok && want >= 0) Notify("The taskbar is now at the " + Edge.Names[want] + " of the screen.");
            else if (!ok && interactive)
            {
                ShowMain();
                MessageBox.Show(this, (error ?? "Something went wrong.") +
                    "\n\nYou can pick \u201cHide it\u201d under Taskbar instead.", "ScreenFit", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// The Top / Bottom / Left / Right buttons: remember the choice and move the taskbar right away.
        void MoveTaskbarNow(int edge)
        {
            if (busy || target == null) return;
            var mode = edge == Edge.Top ? TaskbarMode.Top : edge == Edge.Bottom ? TaskbarMode.Bottom
                     : edge == Edge.Left ? TaskbarMode.Left : TaskbarMode.Right;
            if (cfg.IsMeasured && edge == CurrentEdge &&
                MessageBox.Show(this, "That is the side with the black area, so you won't be able to see the taskbar there.\n\nMove it there anyway?",
                    "ScreenFit", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            cfg.Taskbar = mode;
            cfg.TaskbarFailKey = "";
            cfg.Save();
            taskbarToggled = false;
            LoadControls();
            ApplyState();
            EnsureTaskbar(true, false, true);
        }

        void UninstallExplorerPatcher()
        {
            if (busy) return;
            if (MessageBox.Show(this, "Remove ExplorerPatcher? The taskbar goes back to the Windows 11 taskbar at the bottom " +
                    "(inside the black area). Windows asks for permission.", "ScreenFit", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SetBusy("Removing ExplorerPatcher\u2026");
            var t = new Thread(() =>
            {
                string err = Taskbar.UninstallExplorerPatcher();
                Taskbar.WaitForTaskbar(30000);
                Ui(() =>
                {
                    ClearBusy();
                    UpdateTaskbarLabels();
                    if (err != null) MessageBox.Show(this, err, "ScreenFit", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        bool AskInstall()
        {
            ShowMain();
            return MessageBox.Show(this,
                "Windows 11 keeps its taskbar at the bottom of the screen \u2013 inside your black area.\n\n" +
                "ScreenFit can install ExplorerPatcher, a free open-source tool (github.com/valinet/ExplorerPatcher) " +
                "that brings back the Windows 10 taskbar, which can sit on any side of the screen.\n\n" +
                "\u2022  Windows will ask for permission to install it.\n" +
                "\u2022  The taskbar and desktop restart once or twice; open File Explorer windows close.\n" +
                "\u2022  You can remove it later in Settings \u203a Apps.\n\n" +
                "Install ExplorerPatcher now?",
                "ScreenFit", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        bool AskStyle()
        {
            ShowMain();
            return MessageBox.Show(this,
                "ExplorerPatcher is installed, but the Windows 11 taskbar is still in use, and it can't move to the side you need.\n\n" +
                "Switch to ExplorerPatcher's Windows 10 style taskbar? The taskbar restarts once.",
                "ScreenFit", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        void SetBusy(string text)
        {
            busy = true;
            lblBusy.Text = text;
            btnFix.Enabled = btnOff.Enabled = btnInstallEP.Enabled = cmbTaskbar.Enabled = btnMark.Enabled = false;
            if (miFix != null) miFix.Enabled = false;
        }

        void ClearBusy()
        {
            busy = false;
            lblBusy.Text = "";
            btnFix.Enabled = btnInstallEP.Enabled = cmbTaskbar.Enabled = true;
            btnMark.Enabled = target != null;
            if (miFix != null) miFix.Enabled = true;
            UpdateStatus();
        }

        void MarkOnScreen()
        {
            if (target == null || busy) return;
            int edgeBefore = CurrentEdge;
            RemoveBar();
            MouseGuard.Paused = true;
            Hide();
            try
            {
                using (var f = new MarkForm(target, CmPerPixel))
                {
                    if (f.ShowDialog() == DialogResult.OK)
                    {
                        cfg.SetEdge(Orientation, f.ResultEdge);
                        cfg.Fraction = f.ResultPx / (double)Edge.Across(target.Bounds, f.ResultEdge);
                        cfg.TaskbarFailKey = "";
                        cfg.Save();
                    }
                }
            }
            finally
            {
                MouseGuard.Paused = false;
                ShowMain();
                LoadControls();
                ApplyState();
            }
            if (Active && CurrentEdge != edgeBefore) EnsureTaskbar(true);
        }

        void Rotate(int orientation)
        {
            if (target == null || orientation < 0 || orientation == target.Orientation) return;
            int before = target.Orientation;
            string device = target.DeviceName, error;
            if (!Monitors.SetOrientation(device, orientation, out error))
            {
                MessageBox.Show(this, error, "ScreenFit", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                LoadControls();
                return;
            }
            using (var d = new KeepDialog())
                if (d.ShowDialog(this) != DialogResult.OK) Monitors.SetOrientation(device, before, out error);
            // the display-change event refreshes everything else
        }

        void RescueNow()
        {
            if (target == null || CurrentPx <= 0) return;
            int n = WindowRescue.Run(target.Bounds, CurrentEdge, CurrentPx, true);
            Notify(n == 0 ? "No windows were in the black area." : n + (n == 1 ? " window was" : " windows were") + " moved out of the black area.");
        }

        void ToggleTaskbar()
        {
            taskbarToggled = !taskbarToggled;
            ApplyTaskbarVisibility();
            UpdateTaskbarLabels();
            Notify(taskbarHidden ? "Taskbar hidden. Press Ctrl+Alt+T to show it again." : "Taskbar shown. Press Ctrl+Alt+T to hide it again.");
        }

        void Notify(string text)
        {
            if (tray != null) tray.ShowBalloonTip(3000, "ScreenFit", text, ToolTipIcon.None);
        }

        // ================================================================ display changes, signals, lifetime

        void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            if (quitting || !IsHandleCreated) return;
            BeginInvoke((Action)(() => { displayDebounce.Stop(); displayDebounce.Start(); }));
        }

        void OnDisplaysSettled()
        {
            if (quitting) return;
            RefreshMonitors();
            LoadControls();
            ApplyState();
            if (Active) EnsureTaskbar(false);
        }

        void StartSignalListener()
        {
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitEventName);
            var t = new Thread(() =>
            {
                var handles = new WaitHandle[] { show, quit };
                while (true)
                {
                    if (WaitHandle.WaitAny(handles) == 0) Ui(ShowMain);
                    else { Ui(Quit); break; }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        void Ui(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); } catch { }
        }

        void StartUninstall()
        {
            string exe = File.Exists(Installer.Exe) ? Installer.Exe : Application.ExecutablePath;
            try { Process.Start(new ProcessStartInfo(exe, "/uninstall") { UseShellExecute = false }); } catch { }
        }

        bool placed;

        void ShowMain()
        {
            if (quitting) return;
            if (!placed) { PlaceInVisibleArea(); placed = true; }
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        /// Opens the window in the middle of the part of the screen you can see.
        void PlaceInVisibleArea()
        {
            var screen = target ?? monitors.FirstOrDefault(m => m.Primary);
            if (screen == null) return;
            var area = Screen.FromRectangle(screen.Bounds).WorkingArea;
            if (CurrentPx > 0) area = Rectangle.Intersect(area, Edge.Without(screen.Bounds, CurrentEdge, CurrentPx));
            if (area.Width <= 0 || area.Height <= 0) return;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2), area.Top + Math.Max(0, (area.Height - Height) / 2));
        }

        void HideMain()
        {
            Hide();
            if (!hintShown)
            {
                hintShown = true;
                Notify("ScreenFit keeps working in the background. Click its icon near the clock to open it.");
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideMain();
                return;
            }
            if (!quitting) Cleanup();
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotkeyRescue) RescueNow();
                else if (id == HotkeyTaskbar) ToggleTaskbar();
            }
            else if (m.Msg == WM_QUERYENDSESSION && taskbarHidden)
            {
                Taskbar.Unhide();     // never leave the taskbar hidden for the next sign-in
                taskbarHidden = false;
            }
            base.WndProc(ref m);
        }

        void Quit()
        {
            if (quitting) return;
            Cleanup();
            context.ExitThread();
        }

        void Cleanup()
        {
            quitting = true;
            tick.Stop();
            displayDebounce.Stop();
            startupCheck.Stop();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            if (IsHandleCreated)
            {
                Native.UnregisterHotKey(Handle, HotkeyRescue);
                Native.UnregisterHotKey(Handle, HotkeyTaskbar);
            }
            MouseGuard.Stop();
            RemoveBar();
            if (taskbarHidden) { Taskbar.Unhide(); taskbarHidden = false; }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
        }
    }
}
