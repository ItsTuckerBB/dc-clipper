using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DCClipper
{
    internal sealed class MainForm : Form
    {
        const int WM_HOTKEY = 0x0312;
        const int HotkeyId = 0x4443;
        const double SoundboardSafe = 5.1;
        const double SoundboardMax = 5.2;
        static readonly int[] BufferChoices = { 10, 15, 20, 30, 45, 60, 90, 120 };

        readonly AppSettings cfg;
        readonly CaptureEngine engine;
        readonly MicEngine mic;
        readonly WavePlayer player = new WavePlayer();
        readonly WavePlayer blip = new WavePlayer();
        readonly short[] blipPcm = AudioFx.MakeBlip(CaptureEngine.SampleRate);
        readonly List<ClipItem> clips = new List<ClipItem>();
        // clip name -> sound it was exported as ("" if marked done by hand); kept in a hidden file in the clips folder
        readonly Dictionary<string, string> doneNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        const string NotesFileName = ".dcclipper";
        readonly TaskScheduler ui;

        bool startHidden, exiting, hotkeyOk, exporting, playing, settingMicSlider, settingSpeed, playingFx;
        double playSpeed = 1.0;   // how fast the current playback runs through the clip (for the playhead)
        ClipItem current;
        short[] curPcm;           // what you hear/see/export (main + mic mixed)
        short[] curMain, curMic;  // the clip's two tracks
        int curCh = 2, curRate = CaptureEngine.SampleRate;
        long playFrom, playTo;
        DateTime lastClip = DateTime.MinValue;
        string lastExport;
        int clipFlash;

        // header
        StatusLabel status;
        LiveStrip live;
        RoundButton btnClip, btnSettings, btnSrcDiscord, btnSrcAll, btnSrcOther;
        HotkeyPicker hkPicker;
        Label lblHotkeyCaption;
        HRow hotkeyRow;
        ComboBox cmbBuffer;
        HRow sourceRow;
        // clip list
        ClipList list;
        Label lblCount;
        RoundButton btnOpenClips, btnDelete;
        // editor
        Label lblClipTitle, lblClipInfo, lblSel, lblBadge, lblGain, lblFadeIn, lblFadeOut;
        RoundButton btnRename, btnDone, btnPlay, btnSelAll, btnTrim, btnCap, btnFit, btnZoomSel, btnZoomAll, btnMp3, btnWav, btnOpenSounds;
        WaveformView wave;
        DarkScroll scroll;
        DarkCheck chkLoop, chkNormalize, chkMono, chkMic, chkKeepPitch;
        DarkSlider sldGain, sldFadeIn, sldFadeOut, sldMic, sldSpeed;
        Label lblSpeed;
        System.Windows.Forms.Timer speedTimer;
        Label lblMic, lblMicPct;
        System.Windows.Forms.Timer micMixTimer;
        readonly ToolTip tips = new ToolTip { InitialDelay = 400, AutoPopDelay = 12000 };
        TextBox txtName;
        Label statusBar;
        Panel editor;
        NotifyIcon tray;
        System.Windows.Forms.Timer timer;

        public MainForm(bool startHidden, EventWaitHandle showEvent)
        {
            this.startHidden = startHidden;
            ui = TaskScheduler.FromCurrentSynchronizationContext();
            cfg = AppSettings.Load();
            TryCreateDir(cfg.ClipsFolder);
            TryCreateDir(cfg.SoundsFolder);

            Text = "DC Clipper";
            Icon = AppIcon.Get();
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font;
            StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(Theme.S(1240), wa.Width - 40), Math.Min(Theme.S(820), wa.Height - 40));
            MinimumSize = new Size(Math.Min(Theme.S(1060), wa.Width), Math.Min(Theme.S(680), wa.Height));

            engine = new CaptureEngine(cfg.BufferSeconds);
            engine.SetTarget(cfg.Target);
            mic = new MicEngine(cfg.BufferSeconds);
            mic.Configure(cfg.IncludeMic, cfg.MicDeviceId);

            BuildUi();
            BuildTray();
            engine.Start();
            mic.Start();
            live.MicRing = cfg.IncludeMic ? mic.Ring : null;

            timer = new System.Windows.Forms.Timer { Interval = 40 };
            timer.Tick += OnTick;
            timer.Start();

            LoadClips(null);
            UpdateSourceButtons();
            UpdateClipButtonText();
            UpdateEditorState();

            ThreadPool.RegisterWaitForSingleObject(showEvent, (s, t) =>
            {
                try { if (IsHandleCreated) BeginInvoke((Action)ShowFromTray); } catch { }
            }, null, -1, false);
        }

        // ================================================================
        //  UI construction
        // ================================================================

        static void Stack(Control parent, params Control[] outerToInner)
        {
            for (int i = outerToInner.Length - 1; i >= 0; i--) parent.Controls.Add(outerToInner[i]);
        }

        static Panel Box(DockStyle dock, Color back, int size = 0)
        {
            var p = new Panel { Dock = dock, BackColor = back };
            if (dock == DockStyle.Left || dock == DockStyle.Right) p.Width = size;
            else if (dock == DockStyle.Top || dock == DockStyle.Bottom) p.Height = size;
            return p;
        }


        void BuildUi()
        {
            SuspendLayout();
            int S8 = Theme.S(8);

            // ---------------- header ----------------
            var header = Box(DockStyle.Top, Theme.Panel, Theme.S(204));
            header.Padding = new Padding(Theme.S(20), Theme.S(14), Theme.S(20), Theme.S(14));

            var right = Box(DockStyle.Right, Theme.Panel, Theme.S(270));
            btnClip = new RoundButton("Clip", BtnKind.Primary) { Font = Theme.Big, Dock = DockStyle.Top, Height = Theme.S(84), CornerRadius = Theme.S(12) };
            btnClip.Click += (s, e) => DoClip();
            hkPicker = new HotkeyPicker { Height = Theme.S(30), Width = Theme.S(150) };
            hkPicker.SetCombo(cfg.HkCtrl, cfg.HkAlt, cfg.HkShift, cfg.HkWin, cfg.HkKey);
            hkPicker.Started += (s, e) =>
            {
                Native.UnregisterHotKey(Handle, HotkeyId); // so pressing the current combo doesn't clip
                SetStatusBar("Press the keys you want for clipping, for example Ctrl+Shift+F9. Esc cancels.", false);
            };
            hkPicker.Cancelled += (s, e) => { RegisterHotkey(); SetStatusBar("Hotkey unchanged.", false); };
            hkPicker.Picked += (s, e) => ApplyPickedHotkey();
            tips.SetToolTip(hkPicker, "Click, then press the keys you want. Works anywhere, even in a game.");
            lblHotkeyCaption = Theme.Label("Clip hotkey", Theme.Font, Theme.Dim);
            hotkeyRow = new HRow(Theme.S(40)) { Dock = DockStyle.Top };
            hotkeyRow.L(lblHotkeyCaption).R(hkPicker);
            Deactivate += (s, e) => hkPicker.Cancel();
            cmbBuffer = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Panel2, ForeColor = Theme.Text, Font = Theme.Font, Width = Theme.S(120)
            };
            foreach (int b in BufferChoices) cmbBuffer.Items.Add(b + " seconds");
            cmbBuffer.SelectedIndex = Math.Max(0, Array.IndexOf(BufferChoices, NearestChoice(cfg.BufferSeconds)));
            cmbBuffer.SelectedIndexChanged += (s, e) => SetBufferSeconds(BufferChoices[cmbBuffer.SelectedIndex]);
            var bufRow = new HRow(Theme.S(40)) { Dock = DockStyle.Top };
            bufRow.L(Theme.Label("Keep the last", Theme.Font, Theme.Dim)).R(cmbBuffer);
            Stack(right, btnClip, Box(DockStyle.Top, Theme.Panel, Theme.S(6)), hotkeyRow, bufRow);

            var left = Box(DockStyle.Fill, Theme.Panel);
            var titleRow = new HRow(Theme.S(38)) { Dock = DockStyle.Top };
            btnSettings = new RoundButton("⚙  Settings", BtnKind.Ghost);
            btnSettings.Click += (s, e) => OpenSettings();
            titleRow.L(Theme.Label("DC Clipper", Theme.Title, Color.White)).R(btnSettings);

            sourceRow = new HRow(Theme.S(40)) { Dock = DockStyle.Top };
            status = new StatusLabel { Width = Theme.S(380) };
            btnSrcDiscord = new RoundButton("Discord only") { Height = Theme.S(30) };
            btnSrcAll = new RoundButton("Everything") { Height = Theme.S(30) };
            btnSrcOther = new RoundButton("Other app…") { Height = Theme.S(30) };
            btnSrcDiscord.Click += (s, e) => SetSource("Discord");
            btnSrcAll.Click += (s, e) => SetSource(CaptureEngine.EverythingTarget);
            btnSrcOther.Click += (s, e) => PickOtherApp();
            chkMic = new DarkCheck("Include my mic", cfg.IncludeMic);
            chkMic.CheckedChanged += (s, e) => SetIncludeMic(chkMic.Checked);
            tips.SetToolTip(chkMic, "Also records your microphone on its own track, so you can turn your voice up, down or off per clip.\n" +
                                    "Heads up: it hears you even when you're muted in Discord. It's only kept in memory until you clip.");
            sourceRow.Gap = Theme.S(6);
            sourceRow.Fill = status;
            sourceRow.L(status).R(btnSrcOther, btnSrcAll, btnSrcDiscord, Theme.Label("Record:", Theme.Font, Theme.Dim), HRow.Space(Theme.S(12)), chkMic);

            live = new LiveStrip { Dock = DockStyle.Fill, Ring = engine.Ring, Seconds = cfg.BufferSeconds };
            var liveGap = Box(DockStyle.Top, Theme.Panel, Theme.S(6));
            Stack(left, titleRow, sourceRow, liveGap, live);

            Stack(header, right, Box(DockStyle.Right, Theme.Panel, Theme.S(22)), left);

            // ---------------- status bar ----------------
            statusBar = new Label
            {
                Dock = DockStyle.Bottom, Height = Theme.S(28), ForeColor = Theme.Dim, BackColor = Theme.Bg,
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Theme.S(16), 0, 0, 0), UseMnemonic = false,
                Text = "Ready."
            };

            // ---------------- body ----------------
            var body = Box(DockStyle.Fill, Theme.Bg);
            body.Padding = new Padding(Theme.S(14), Theme.S(14), Theme.S(14), 0);

            // clip list
            var listPanel = Box(DockStyle.Left, Theme.Panel, Theme.S(280));
            listPanel.Padding = new Padding(Theme.S(8), Theme.S(6), Theme.S(8), Theme.S(8));
            var listHeader = new HRow(Theme.S(40)) { Dock = DockStyle.Top, Padding = new Padding(Theme.S(6), 0, Theme.S(6), 0) };
            lblCount = Theme.Label("", Theme.Small, Theme.Dim);
            listHeader.L(Theme.Label("Your clips", Theme.H2, Color.White)).R(lblCount);
            var listFooter = new HRow(Theme.S(44)) { Dock = DockStyle.Bottom, Padding = new Padding(Theme.S(4), 0, Theme.S(4), 0) };
            btnOpenClips = new RoundButton("Open folder") { Height = Theme.S(30) };
            btnOpenClips.Click += (s, e) => OpenFolder(cfg.ClipsFolder, null);
            btnDelete = new RoundButton("Delete", BtnKind.Ghost) { Height = Theme.S(30) };
            btnDelete.Click += (s, e) => DeleteClip();
            listFooter.L(btnOpenClips).R(btnDelete);
            list = new ClipList { Dock = DockStyle.Fill, TodoCollapsed = cfg.CollapseTodo, DoneCollapsed = cfg.CollapseDone };
            list.ClipChosen += item => { if (item != current) OpenClip(item); };
            list.SectionToggled += (s, e) =>
            {
                cfg.CollapseTodo = list.TodoCollapsed;
                cfg.CollapseDone = list.DoneCollapsed;
                cfg.Save();
            };
            list.ContextMenuStrip = BuildListMenu();
            list.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                int i = list.IndexFromPoint(e.Location);
                if (i >= 0 && list.Items[i] is ClipItem) list.SelectedIndex = i;
            };
            Stack(listPanel, listHeader, listFooter, list);

            // editor
            editor = Box(DockStyle.Fill, Theme.Panel);
            editor.Padding = new Padding(Theme.S(18), Theme.S(8), Theme.S(18), Theme.S(8));

            var edTitle = new HRow(Theme.S(48)) { Dock = DockStyle.Top };
            lblClipTitle = Theme.Label("No clip selected", Theme.H2, Color.White);
            lblClipInfo = Theme.Label("", Theme.Font, Theme.Dim);
            btnRename = new RoundButton("Rename", BtnKind.Ghost) { Height = Theme.S(30) };
            btnRename.Click += (s, e) => RenameClip();
            btnDone = new RoundButton("✓  Completed", BtnKind.Ghost) { Height = Theme.S(30) };
            btnDone.FitWidth();
            btnDone.Text = "Mark done";
            btnDone.Click += (s, e) => ToggleDone();
            tips.SetToolTip(btnDone, "Moves this clip to Completed (or back to To do). Exporting a sound does this for you. Ctrl+D");
            lblMic = Theme.Label("Your mic", Theme.Font, Theme.Green);
            sldMic = new DarkSlider(0, 40, 20, 0) { Width = Theme.S(110), DefaultValue = 20 };
            lblMicPct = FixedLabel(Theme.S(44));
            micMixTimer = new System.Windows.Forms.Timer { Interval = 60 };
            micMixTimer.Tick += (s, e) => { micMixTimer.Stop(); Remix(); };
            sldMic.ValueChanged += (s, e) =>
            {
                lblMicPct.Text = sldMic.Value == 0 ? "Off" : sldMic.Value * 5 + "%";
                if (settingMicSlider || current == null) return;
                current.MicGain = sldMic.Value * 5 / 100.0;
                micMixTimer.Stop();
                micMixTimer.Start();
            };
            lblMicPct.Text = "100%";
            tips.SetToolTip(sldMic, "How loud your mic is in this clip. Slide all the way left to remove your voice. Double-click to reset.");
            edTitle.L(lblClipTitle, lblClipInfo).R(btnRename, btnDone, HRow.Space(Theme.S(10)), lblMicPct, sldMic, lblMic);

            wave = new WaveformView
            {
                Dock = DockStyle.Fill,
                Placeholder = "No clip yet.\n\nWhen something funny happens, hit the Clip button or your hotkey.\nThe last few seconds get saved here so you can trim them into a soundboard sound."
            };
            wave.SelectionChanged += (s, e) => UpdateSelectionInfo();
            wave.ViewChanged += (s, e) => scroll.SetRange(wave.TotalFrames, wave.VisibleFrames, wave.ViewStartFrames);
            wave.ClickedAt += f => PlayFrom(f);
            var waveFrame = Box(DockStyle.Fill, Theme.WaveBg);
            waveFrame.Padding = new Padding(1);
            waveFrame.Controls.Add(wave);

            scroll = new DarkScroll { Dock = DockStyle.Bottom };
            scroll.Scrolled += (s, e) => wave.ScrollTo(scroll.Value);

            // transport row
            var transport = new HRow(Theme.S(50)) { Dock = DockStyle.Bottom };
            btnPlay = new RoundButton("▶  Play selection", BtnKind.Primary);
            btnPlay.FitWidth(TextRenderer.MeasureText("▶  Play selection", Theme.Semi).Width + Theme.S(30));
            btnPlay.Click += (s, e) => TogglePlay();
            chkLoop = new DarkCheck("Loop");
            btnSelAll = new RoundButton("Select all");
            btnSelAll.Click += (s, e) => { if (wave.HasAudio) wave.SetSelection(0, wave.TotalFrames); };
            btnTrim = new RoundButton("Trim silence");
            btnTrim.Click += (s, e) => TrimSilence();
            btnCap = new RoundButton("Cap to 5 s");
            btnCap.Click += (s, e) => CapSelection();
            tips.SetToolTip(btnCap, "Cuts the end off so the sound is exactly 5 seconds.\nKeeps the start, plays at the speed you've set.");
            btnFit = new RoundButton("Fit to 5 s");
            btnFit.Click += (s, e) => FitToFive();
            tips.SetToolTip(btnFit, "Keeps your whole selection and speeds it up just enough to be 5 seconds.");
            btnZoomSel = new RoundButton("Zoom to selection", BtnKind.Ghost);
            btnZoomSel.Click += (s, e) => { if (wave.HasAudio) wave.ZoomTo(wave.SelStart, wave.SelEnd); };
            btnZoomAll = new RoundButton("Show all", BtnKind.Ghost);
            btnZoomAll.Click += (s, e) => wave.ZoomAll();
            transport.L(btnPlay, chkLoop, HRow.Space(Theme.S(10)), btnSelAll, btnTrim, btnCap, btnFit).R(btnZoomAll, btnZoomSel);

            // selection info row
            var selRow = new HRow(Theme.S(34)) { Dock = DockStyle.Bottom };
            lblSel = Theme.Label("", Theme.Font, Theme.Text);
            lblBadge = Theme.Label("", Theme.Semi, Theme.Green);
            selRow.L(lblSel).R(lblBadge);

            // effects row
            var fxRow = new HRow(Theme.S(44)) { Dock = DockStyle.Bottom };
            sldGain = new DarkSlider(-40, 40, (int)Math.Round(cfg.FxGainDb * 2), 0) { Width = Theme.S(110), DefaultValue = 0 };
            lblGain = FixedLabel(Theme.S(64));
            chkNormalize = new DarkCheck("Auto volume", cfg.FxNormalize);
            sldFadeIn = new DarkSlider(0, 50, cfg.FxFadeInMs / 10, 0) { Width = Theme.S(84), DefaultValue = 1 };
            lblFadeIn = FixedLabel(Theme.S(56));
            sldFadeOut = new DarkSlider(0, 50, cfg.FxFadeOutMs / 10, 0) { Width = Theme.S(84), DefaultValue = 6 };
            lblFadeOut = FixedLabel(Theme.S(56));
            sldGain.ValueChanged += (s, e) => FxChanged();
            sldFadeIn.ValueChanged += (s, e) => FxChanged();
            sldFadeOut.ValueChanged += (s, e) => FxChanged();
            chkNormalize.CheckedChanged += (s, e) => FxChanged();
            // speed row
            var speedRow = new HRow(Theme.S(40)) { Dock = DockStyle.Bottom };
            sldSpeed = new DarkSlider(50, 200, 100, 100) { Width = Theme.S(150), DefaultValue = 100 };
            lblSpeed = FixedLabel(Theme.S(52));
            lblSpeed.Text = "100%";
            lblSpeed.ForeColor = Theme.Dim;
            chkKeepPitch = new DarkCheck("Keep pitch", cfg.FxKeepPitch);
            speedTimer = new System.Windows.Forms.Timer { Interval = 150 };
            speedTimer.Tick += (s, e) => { speedTimer.Stop(); if (playing && playingFx) PlaySelection(); };
            sldSpeed.ValueChanged += (s, e) =>
            {
                lblSpeed.Text = sldSpeed.Value + "%";
                lblSpeed.ForeColor = sldSpeed.Value == 100 ? Theme.Dim : Theme.Text;
                if (settingSpeed || current == null) return;
                current.Speed = sldSpeed.Value / 100.0;
                UpdateSelectionInfo();
                speedTimer.Stop();
                speedTimer.Start(); // replay at the new speed once you stop dragging
            };
            chkKeepPitch.CheckedChanged += (s, e) =>
            {
                SaveFx();
                speedTimer.Stop();
                speedTimer.Start();
            };
            tips.SetToolTip(sldSpeed, "Plays the sound faster or slower: 106% is 6% faster and 6% shorter. Double-click for normal speed.");
            tips.SetToolTip(chkKeepPitch, "On: voices sound normal, just quicker.\nOff: like a sped-up tape — faster means higher (chipmunk mode).");
            speedRow.Gap = Theme.S(6);
            speedRow.L(Theme.Label("Speed", Theme.Font, Theme.Dim), sldSpeed, lblSpeed, chkKeepPitch);

            fxRow.Gap = Theme.S(6);
            fxRow.L(Theme.Label("Volume", Theme.Font, Theme.Dim), sldGain, lblGain, chkNormalize, HRow.Space(Theme.S(14)),
                    Theme.Label("Fade in", Theme.Font, Theme.Dim), sldFadeIn, lblFadeIn, HRow.Space(Theme.S(6)),
                    Theme.Label("Fade out", Theme.Font, Theme.Dim), sldFadeOut, lblFadeOut);

            // export row
            var exportRow = new HRow(Theme.S(56)) { Dock = DockStyle.Bottom };
            txtName = new TextBox
            {
                Width = Theme.S(220), BackColor = Theme.Panel2, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10.5f)
            };
            txtName.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Export(true); }
            };
            chkMono = new DarkCheck("Mono", cfg.FxMono);
            chkMono.CheckedChanged += (s, e) => FxChanged();
            btnMp3 = new RoundButton("Export MP3", BtnKind.Primary) { Height = Theme.S(36) };
            btnMp3.FitWidth(Theme.S(120));
            btnMp3.Click += (s, e) => Export(true);
            btnWav = new RoundButton("WAV") { Height = Theme.S(36) };
            btnWav.Click += (s, e) => Export(false);
            btnOpenSounds = new RoundButton("Open sounds folder", BtnKind.Ghost) { Height = Theme.S(36) };
            btnOpenSounds.Click += (s, e) => OpenFolder(cfg.SoundsFolder, lastExport);
            exportRow.L(Theme.Label("Sound name", Theme.Font, Theme.Dim), txtName, chkMono, btnMp3, btnWav).R(btnOpenSounds);

            Stack(editor, edTitle, exportRow, fxRow, speedRow, selRow, transport, scroll, waveFrame);

            Stack(body, listPanel, Box(DockStyle.Left, Theme.Bg, Theme.S(14)), editor);

            Stack(this, header, statusBar, body);

            FxChanged();
            ResumeLayout(true);
        }

        static Label FixedLabel(int width)
        {
            return new Label { AutoSize = false, Width = width, Height = Theme.S(22), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        }

        ContextMenuStrip BuildListMenu()
        {
            var m = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, Font = Theme.Font };
            var done = new ToolStripMenuItem("Mark as completed", null, (s, e) => ToggleDone());
            m.Items.Add(done);
            m.Items.Add("Rename…", null, (s, e) => RenameClip());
            m.Items.Add("Show in folder", null, (s, e) => { if (current != null) OpenFolder(cfg.ClipsFolder, current.Path); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Delete (to Recycle Bin)", null, (s, e) => DeleteClip());
            m.Opening += (s, e) =>
            {
                // only for a clip row, not the section titles or empty space
                var p = list.PointToClient(Cursor.Position);
                if (current == null || !list.IsClipAt(p)) { e.Cancel = true; return; }
                done.Text = current.Done ? "Move back to To do" : "Mark as completed";
            };
            return m;
        }

        void BuildTray()
        {
            var menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), ShowImageMargin = false, Font = Theme.Font };
            menu.Items.Add("Clip now", null, (s, e) => DoClip());
            menu.Items.Add("Open DC Clipper", null, (s, e) => ShowFromTray());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitApp());
            tray = new NotifyIcon
            {
                Icon = AppIcon.GetSized(SystemInformation.SmallIconSize.Width),
                Text = "DC Clipper",
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
            tray.BalloonTipClicked += (s, e) => ShowFromTray();
        }

        // ================================================================
        //  Window plumbing
        // ================================================================

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden)
            {
                startHidden = false;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.TryDarkTitleBar(Handle);
            RegisterHotkey();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                DoClip();
                return;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool typing = ActiveControl is TextBox || ActiveControl is ComboBox;
            if (!typing)
            {
                if (keyData == Keys.Space) { TogglePlay(); return true; }
                if (keyData == (Keys.Control | Keys.A) && wave.HasAudio) { wave.SetSelection(0, wave.TotalFrames); return true; }
                if (keyData == Keys.Delete && ActiveControl == list) { DeleteClip(); return true; }
                if (keyData == Keys.F2) { RenameClip(); return true; }
                if (keyData == (Keys.Control | Keys.D)) { ToggleDone(); return true; }
            }
            if (keyData == (Keys.Control | Keys.E)) { Export(true); return true; }
            if (keyData == Keys.Escape && playing) { StopPlayback(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        void ExitApp()
        {
            exiting = true;
            Close();
        }

        // test hooks
        internal void ForceExit() { ExitApp(); }
        internal void TestFit() { FitToFive(); }

        internal void TestSelect(double a, double b)
        {
            if (!wave.HasAudio) return;
            wave.SetSelection((long)(a * curRate), (long)(b * curRate));
        }

        /// <summary>Changes the hotkey on the main screen with simulated key presses, then logs what happened.</summary>
        internal void RunHotkeyTest(string logPath)
        {
            var log = new System.Text.StringBuilder();
            var t = new System.Windows.Forms.Timer { Interval = 2000 };
            int step = 0, clipsBefore = 0;
            Action<Keys[]> press = keys => System.Threading.Tasks.Task.Run(() => HotkeyCapture.InjectCombo(keys));
            Action<string> state = label => log.AppendLine(label + ": hotkey=" + cfg.HotkeyText + " registered=" + hotkeyOk +
                " button=\"" + hkPicker.Text + "\" capturing=" + hkPicker.Capturing + " caption=\"" + lblHotkeyCaption.Text + "\" status=\"" + statusBar.Text + "\"");
            t.Tick += (s, e) =>
            {
                step++;
                if (step == 1)
                {
                    state("start");
                    hkPicker.Begin();
                    log.AppendLine("picking: button=\"" + hkPicker.Text + "\" keyboard hook=" + hkPicker.UsingHook);
                    press(new[] { Keys.ControlKey, Keys.ShiftKey, Keys.F9 });
                }
                else if (step == 2)
                {
                    state("after Ctrl+Shift+F9");
                    string ini = File.ReadAllText(Path.Combine(AppSettings.AppDataDir, "settings.ini"));
                    log.AppendLine("saved to settings.ini: " + (ini.Contains("HkKey=" + (int)Keys.F9) && ini.Contains("HkShift=True") && ini.Contains("HkAlt=False")));
                    hkPicker.Begin();
                    press(new[] { Keys.F12 }); // F12 is taken on this PC
                }
                else if (step == 3)
                {
                    state("after F12 (taken)");
                    hkPicker.Begin();
                    press(new[] { Keys.K }); // plain letter: should ask for a modifier
                }
                else if (step == 4)
                {
                    state("after plain K");
                    hkPicker.Cancel();
                    state("after cancel");
                    clipsBefore = clips.Count;
                    press(new[] { Keys.ControlKey, Keys.ShiftKey, Keys.F9 }); // the new hotkey, for real
                }
                else if (step == 5)
                {
                    log.AppendLine("pressed new hotkey: clips " + clipsBefore + " -> " + clips.Count);
                    t.Stop();
                    File.WriteAllText(logPath, log.ToString());
                    ExitApp();
                }
            };
            t.Start();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>Walks the clip list (arrow keys, done/undone, folding, rename, export, delete) and logs what happened.</summary>
        internal void RunListTest(string logPath)
        {
            var log = new System.Text.StringBuilder();
            Action<string> dump = label =>
            {
                log.AppendLine("-- " + label + " (open: " + (current == null ? "none" : current.Name) + ", highlighted row " + list.SelectedIndex + ")");
                for (int i = 0; i < list.Items.Count; i++)
                {
                    var h = list.Items[i] as ClipListHeader;
                    var c = list.Items[i] as ClipItem;
                    if (h != null) log.AppendLine("   " + i + (h.IsSection ? " [" + h.Text + " " + h.Count + (h.Collapsed ? " folded" : "") + "]" : "   ~ " + h.Text));
                    else log.AppendLine("   " + i + "     " + c.Name + (c.Done ? "  done" + (string.IsNullOrEmpty(c.DoneAs) ? "" : " -> " + c.DoneAs) : ""));
                }
            };
            Action<Keys> key = k => { list.Focus(); SendMessage(list.Handle, 0x0100, (IntPtr)(int)k, IntPtr.Zero); SendMessage(list.Handle, 0x0101, (IntPtr)(int)k, IntPtr.Zero); };
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            int step = 0;
            t.Tick += (s, e) =>
            {
                try
                {
                    step++;
                    if (step == 1)
                    {
                        dump("start");
                        log.AppendLine("notes file: " + File.Exists(NotesPath) + (File.Exists(NotesPath) ? " hidden=" + ((File.GetAttributes(NotesPath) & FileAttributes.Hidden) != 0) : ""));
                        key(Keys.Up);
                        log.AppendLine("Up from first clip -> open " + current.Name + ", row " + list.SelectedIndex);
                        key(Keys.Down); key(Keys.Down); key(Keys.Down);
                        log.AppendLine("Down x3 -> open " + current.Name + ", row " + list.SelectedIndex + " (" + (list.SelectedItem is ClipItem ? "clip" : "HEADER") + ")");
                        key(Keys.Home);
                        log.AppendLine("Home -> open " + current.Name + ", row " + list.SelectedIndex);
                        key(Keys.End);
                        log.AppendLine("End -> open " + current.Name + ", row " + list.SelectedIndex);
                        key(Keys.Home);
                    }
                    else if (step == 2)
                    {
                        string n = current.Name;
                        ProcessCmdKey(ref dummyMsg, Keys.Control | Keys.D);
                        dump("after Ctrl+D on " + n + " | button \"" + btnDone.Text + "\" | status: " + statusBar.Text);
                        list.Toggle(true);
                        dump("after folding Completed (editor still on " + (current == null ? "none" : current.Name) + ")");
                        log.AppendLine("saved fold: CollapseDone=" + cfg.CollapseDone);
                        list.Toggle(true);
                        list.Highlight(current);
                        dump("after unfolding");
                        ToggleDone();
                        dump("after marking it not done again");
                        ToggleDone();
                    }
                    else if (step == 3)
                    {
                        string newName = "renamed done clip";
                        string old = current.Name;
                        // rename without the dialog
                        string np = Path.Combine(Path.GetDirectoryName(current.Path), newName + ".wav");
                        File.Move(current.Path, np);
                        if (current.MicPath != null && File.Exists(current.MicPath)) File.Move(current.MicPath, ClipItem.MicPathFor(np));
                        current.Path = np;
                        if (doneNotes.ContainsKey(old)) { doneNotes[newName] = doneNotes[old]; doneNotes.Remove(old); SaveDoneNotes(); }
                        log.AppendLine("renamed " + old + " -> " + newName + "; notes file now:\r\n" + File.ReadAllText(NotesPath));
                        // open a to-do clip and export it
                        var todo = clips.First(c => !c.Done);
                        list.SelectedIndex = list.Items.IndexOf(todo);
                        log.AppendLine("clicked to-do clip " + todo.Name + " -> open " + current.Name);
                        txtName.Text = "list test sound";
                        Export(false);
                    }
                    else if (step == 4)
                    {
                        dump("after exporting a WAV | status: " + statusBar.Text);
                        var victim = current;
                        DeleteClip();
                        dump("after deleting " + victim.Name + " | status: " + statusBar.Text);
                        log.AppendLine("notes file now:\r\n" + File.ReadAllText(NotesPath));
                        LoadClips(null);
                        dump("after reloading from disk");
                        list.Toggle(false);
                        dump("after folding To do");
                    }
                    else if (step == 5)
                    {
                        log.AppendLine("buffered seconds: " + engine.Ring.AvailableSeconds.ToString("0.0") + " (" + engine.StatusText + ")");
                        DoClip();
                    }
                    else if (step == 6)
                    {
                        dump("after a new clip while To do was folded | status: " + statusBar.Text);
                        t.Stop();
                        File.WriteAllText(logPath, log.ToString());
                        ExitApp();
                    }
                }
                catch (Exception ex)
                {
                    t.Stop();
                    log.AppendLine("TEST CRASHED: " + ex);
                    File.WriteAllText(logPath, log.ToString());
                    ExitApp();
                }
            };
            t.Start();
        }
        Message dummyMsg;

        /// <summary>Tries Fit to 5 s / Cap to 5 s / Keep pitch on the demo clip, exports, checks the files, then saves a screenshot.</summary>
        internal void RunSpeedTest(string logPath)
        {
            var log = new System.Text.StringBuilder();
            Action<string> state = label => log.AppendLine(label + ": speed=" + sldSpeed.Value + "% | " + lblSel.Text + " | " + lblBadge.Text);
            Func<string, string> wavInfo = name =>
            {
                string p = Path.Combine(cfg.SoundsFolder, name);
                int ch, rate; long frames;
                return File.Exists(p) && Wav.TryReadInfo(p, out ch, out rate, out frames)
                    ? name + ": " + frames + " frames = " + (frames / (double)rate).ToString("0.000") + " s, " + ch + " ch"
                    : name + ": MISSING";
            };
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            int step = 0;
            t.Tick += (s, e) =>
            {
                try
                {
                    step++;
                    if (step == 1)
                    {
                        TopMost = true;
                        Activate();
                        TestSelect(17.2, 22.5);
                        state("5.3 s selected");
                        log.AppendLine("Cap tooltip: " + tips.GetToolTip(btnCap).Replace("\n", " / "));
                        log.AppendLine("Fit tooltip: " + tips.GetToolTip(btnFit).Replace("\n", " / "));
                        FitToFive();
                        state("after Fit to 5 s");
                        log.AppendLine("status: " + statusBar.Text);
                        log.AppendLine("Fit tooltip now: " + tips.GetToolTip(btnFit).Replace("\n", " / "));
                        txtName.Text = "fit keep pitch";
                        Export(false);
                    }
                    else if (step == 2)
                    {
                        log.AppendLine("export status: " + statusBar.Text);
                        chkKeepPitch.Checked = false;
                        txtName.Text = "fit tape style";
                        Export(false);
                    }
                    else if (step == 3)
                    {
                        chkKeepPitch.Checked = true;
                        log.AppendLine(wavInfo("fit keep pitch.wav"));
                        log.AppendLine(wavInfo("fit tape style.wav"));
                        TestSelect(10, 20);
                        state("10 s selected at the same speed");
                        CapSelection();
                        state("after Cap to 5 s");
                        TestSelect(5, 17);
                        FitToFive();
                        state("12 s selected, Fit");
                        log.AppendLine("status: " + statusBar.Text);
                        TestSelect(17.2, 20.5);
                        FitToFive();
                        state("3.3 s selected, Fit");
                        log.AppendLine("status: " + statusBar.Text);
                        TestSelect(17.2, 22.5);
                        FitToFive();
                    }
                    else if (step == 4)
                    {
                        state("final");
                        Program.SaveWindowShot(this, Path.Combine(Path.GetDirectoryName(logPath), "speed.png"));
                        t.Stop();
                        File.WriteAllText(logPath, log.ToString());
                        ExitApp();
                    }
                }
                catch (Exception ex)
                {
                    t.Stop();
                    log.AppendLine("TEST CRASHED: " + ex);
                    File.WriteAllText(logPath, log.ToString());
                    ExitApp();
                }
            };
            t.Start();
        }

        /// <summary>Clips, trims and exports through the real code paths, then logs what happened.</summary>
        internal void RunAutoTest(string logPath)
        {
            var log = new System.Text.StringBuilder();
            var t = new System.Windows.Forms.Timer { Interval = 4000 };
            int step = 0;
            int before = 0;
            t.Tick += (s, e) =>
            {
                step++;
                if (step == 1)
                {
                    log.AppendLine("engine: " + engine.State + " / " + engine.StatusText);
                    log.AppendLine("hotkey registered: " + hotkeyOk + " (" + cfg.HotkeyText + ")");
                    log.AppendLine("buffered seconds: " + engine.Ring.AvailableSeconds.ToString("0.00"));
                    before = clips.Count;
                    DoClip();
                    t.Interval = 1500;
                }
                else if (step == 2)
                {
                    log.AppendLine("clips before/after: " + before + " / " + clips.Count);
                    log.AppendLine("selected clip: " + (current == null ? "none" : current.Name + " " + current.Seconds.ToString("0.00") + "s"));
                    log.AppendLine("mic: enabled=" + cfg.IncludeMic + " state=" + mic.State + " status=\"" + mic.StatusText + "\" packets=" + mic.Stats.Packets);
                    if (current != null)
                    {
                        log.AppendLine("clip has mic track: " + current.HasMic + " file exists: " + (current.MicPath != null && File.Exists(current.MicPath)) +
                                       " mic slider visible: " + sldMic.Visible + " track loaded: " + (curMic != null));
                        if (curMic != null)
                        {
                            int micPeak = 0;
                            foreach (var v in curMic) micPeak = Math.Max(micPeak, Math.Abs((int)v));
                            sldMic.Value = 0;
                            Remix();
                            bool offIsMain = ReferenceEquals(curPcm, curMain);
                            sldMic.Value = 40;
                            Remix();
                            log.AppendLine("mic peak " + (micPeak / 32768.0).ToString("0.000") + ", mic off -> main only: " + offIsMain +
                                           ", 200% -> mixed differs: " + !ReferenceEquals(curPcm, curMain) + ", gain=" + current.MicGain);
                            sldMic.Value = 20;
                            Remix();
                        }
                    }
                    TrimSilence();
                    log.AppendLine("after trim silence: " + lblSel.Text + " | " + lblBadge.Text);
                    CapSelection();
                    log.AppendLine("after cap: " + lblSel.Text + " | " + lblBadge.Text);
                    txtName.Text = "autotest sound";
                    Export(true);
                    Export(false); // ignored while the MP3 export is running
                }
                else if (step == 3)
                {
                    Export(false);
                }
                else
                {
                    t.Stop();
                    log.AppendLine("status bar: " + statusBar.Text);
                    foreach (var f in Directory.GetFiles(cfg.SoundsFolder))
                        log.AppendLine("sound file: " + Path.GetFileName(f) + " " + new FileInfo(f).Length + " bytes");
                    File.WriteAllText(logPath, log.ToString());
                    ExitApp();
                }
            };
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && cfg.CloseToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                StopPlayback();
                Hide();
                if (!cfg.TrayHintShown)
                {
                    cfg.TrayHintShown = true;
                    cfg.Save();
                    tray.ShowBalloonTip(4000, "DC Clipper is still recording",
                        "It's running in the tray so your hotkey keeps working. Right-click the icon to exit.", ToolTipIcon.None);
                }
                return;
            }
            base.OnFormClosing(e);
            if (e.Cancel) return;
            timer.Stop();
            SaveFx();
            cfg.Save();
            player.Dispose();
            blip.Dispose();
            engine.Dispose();
            mic.Dispose();
            tray.Visible = false;
            tray.Dispose();
        }

        void RegisterHotkey()
        {
            if (!IsHandleCreated) return;
            Native.UnregisterHotKey(Handle, HotkeyId);
            hotkeyOk = cfg.HkKey != Keys.None && Native.RegisterHotKey(Handle, HotkeyId, cfg.HotkeyModifiers, (uint)cfg.HkKey);
            UpdateHotkeyLabel();
            if (!hotkeyOk)
                SetStatusBar("Couldn't use " + cfg.HotkeyText + " as the hotkey — another app has it. Click it under the Clip button to pick another.", true);
        }

        void UpdateHotkeyLabel()
        {
            if (hkPicker == null) return;
            hkPicker.SetCombo(cfg.HkCtrl, cfg.HkAlt, cfg.HkShift, cfg.HkWin, cfg.HkKey);
            lblHotkeyCaption.Text = hotkeyOk ? "Clip hotkey" : "Hotkey taken!";
            lblHotkeyCaption.ForeColor = hotkeyOk ? Theme.Dim : Theme.Yellow;
            if (tray != null) tray.Text = "DC Clipper — " + cfg.HotkeyText + " to clip";
        }

        /// <summary>The user picked a new combo on the main screen: use it if it's free, else keep the old one.</summary>
        void ApplyPickedHotkey()
        {
            var p = hkPicker;
            Native.UnregisterHotKey(Handle, HotkeyId);
            bool ok = Native.RegisterHotKey(Handle, HotkeyId, AppSettings.ModsFor(p.Ctrl, p.Alt, p.Shift, p.Win), (uint)p.Key);
            if (ok)
            {
                cfg.HkCtrl = p.Ctrl; cfg.HkAlt = p.Alt; cfg.HkShift = p.Shift; cfg.HkWin = p.Win; cfg.HkKey = p.Key;
                cfg.Save();
                hotkeyOk = true;
                UpdateHotkeyLabel();
                SetStatusBar("Clip hotkey is now " + cfg.HotkeyText + ". It works anywhere, even in a game.", false);
            }
            else
            {
                string tried = p.ComboText;
                RegisterHotkey(); // put the old one back
                SetStatusBar(tried + " is already used by another app or by Windows. Kept " + cfg.HotkeyText + ". Try a different combo.", true);
            }
        }

        // ================================================================
        //  Timer: status, live view, playhead
        // ================================================================

        void OnTick(object sender, EventArgs e)
        {
            string st = engine.StatusText;
            bool micProblem = false;
            if (cfg.IncludeMic)
            {
                if (mic.State == CaptureState.Capturing) st += " + your mic";
                else if (mic.State == CaptureState.Error) { st += "  ·  Mic: " + mic.StatusText; micProblem = true; }
            }
            switch (engine.State)
            {
                case CaptureState.Capturing: status.Set(micProblem ? Theme.Yellow : Theme.Green, st, !micProblem); break;
                case CaptureState.Waiting: status.Set(Theme.Yellow, st, false); break;
                case CaptureState.Error: status.Set(Theme.Red, st, false); break;
                default: status.Set(Theme.Dim, st, false); break;
            }
            if (status.Text != tips.GetToolTip(status)) tips.SetToolTip(status, status.Text);
            live.Recording = engine.State == CaptureState.Capturing;
            bool shown = Visible && WindowState != FormWindowState.Minimized;
            if (shown)
            {
                live.Invalidate();
                status.Tick();
            }

            if (playing)
            {
                if (!player.IsPlaying) StopPlayback();
                else
                {
                    long pos = playFrom + (long)(player.PositionFrames * playSpeed);
                    if (pos > playTo) pos = playTo;
                    wave.Playhead = pos;
                    if (shown) wave.Invalidate();
                }
            }

            if (clipFlash > 0 && --clipFlash == 0) UpdateClipButtonText();

            // While hidden/minimized there's nothing to draw: tick 4x a second instead of 25x.
            int want = shown || playing || clipFlash > 0 ? 40 : 250;
            if (timer.Interval != want) timer.Interval = want;
        }

        // ================================================================
        //  Source / buffer
        // ================================================================

        static bool IsDiscord(string t)
        {
            return string.IsNullOrWhiteSpace(t) || t.Trim().Equals("Discord", StringComparison.OrdinalIgnoreCase);
        }

        void SetSource(string target)
        {
            if (cfg.Target == target) return;
            cfg.Target = target;
            cfg.Save();
            engine.SetTarget(target);
            UpdateSourceButtons();
            SetStatusBar(CaptureEngine.IsEverything(target)
                ? "Now recording everything you hear (videos, games, Discord…), except DC Clipper's own playback."
                : "Now recording only " + CaptureEngine.DisplayName(target) + ".", false);
        }

        void PickOtherApp()
        {
            string pick = Dialogs.PickApp(this, IsDiscord(cfg.Target) || CaptureEngine.IsEverything(cfg.Target) ? "" : cfg.Target);
            if (pick == null) return;
            if (pick.Length == 0) pick = "Discord";
            SetSource(pick);
        }

        void UpdateSourceButtons()
        {
            bool d = IsDiscord(cfg.Target), all = CaptureEngine.IsEverything(cfg.Target);
            btnSrcDiscord.Kind = d ? BtnKind.Selected : BtnKind.Neutral;
            btnSrcAll.Kind = all ? BtnKind.Selected : BtnKind.Neutral;
            btnSrcOther.Kind = !d && !all ? BtnKind.Selected : BtnKind.Neutral;
            btnSrcOther.Text = !d && !all ? "App: " + Shorten(cfg.Target, 16) : "Other app…";
            btnSrcDiscord.FitWidth();
            btnSrcAll.FitWidth();
            btnSrcOther.FitWidth();
            sourceRow.PerformLayout();
        }

        static string Shorten(string s, int max)
        {
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        static int NearestChoice(int secs)
        {
            int best = BufferChoices[0];
            foreach (int b in BufferChoices) if (Math.Abs(b - secs) < Math.Abs(best - secs)) best = b;
            return best;
        }

        void SetBufferSeconds(int secs)
        {
            cfg.BufferSeconds = secs;
            cfg.Save();
            engine.Ring.Resize(secs);
            mic.Ring.Resize(secs);
            live.Seconds = secs;
            UpdateClipButtonText();
        }

        void SetIncludeMic(bool on)
        {
            if (cfg.IncludeMic == on) return;
            cfg.IncludeMic = on;
            cfg.Save();
            mic.Configure(on, cfg.MicDeviceId);
            live.MicRing = on ? mic.Ring : null;
            SetStatusBar(on
                ? "Your mic is now recorded too (green in the live view). It's saved on its own track, so you can turn it down per clip."
                : "Mic recording is off.", false);
        }

        void UpdateClipButtonText()
        {
            btnClip.Text = "✂   Clip last " + cfg.BufferSeconds + " s";
            btnClip.Kind = BtnKind.Primary;
        }

        // ================================================================
        //  Clipping
        // ================================================================

        void DoClip()
        {
            if ((DateTime.Now - lastClip).TotalMilliseconds < 700) return;
            lastClip = DateTime.Now;

            const int ch = CaptureEngine.Channels;
            var pcm = engine.Ring.Snapshot(cfg.BufferSeconds);
            short[] micPcm = cfg.IncludeMic && mic.State == CaptureState.Capturing ? mic.Ring.Snapshot(cfg.BufferSeconds) : null;
            int frames = Math.Max(pcm.Length, micPcm == null ? 0 : micPcm.Length) / ch;
            // both buffers end "now": line them up at the end
            pcm = AudioFx.FitTail(pcm, frames, ch);
            if (micPcm != null) micPcm = AudioFx.FitTail(micPcm, frames, ch);
            if (frames < CaptureEngine.SampleRate / 4)
            {
                SetStatusBar("Nothing to clip yet — the buffer is still empty.", true);
                if (!IsActiveWindow()) tray.ShowBalloonTip(2500, "Nothing to clip yet", "The buffer is still empty.", ToolTipIcon.None);
                return;
            }
            if (cfg.PlayClipSound) blip.Play(blipPcm, 1, CaptureEngine.SampleRate, false);

            TryCreateDir(cfg.ClipsFolder);
            DateTime when = DateTime.Now;
            string path = UniquePath(cfg.ClipsFolder, "Clip " + when.ToString("yyyy-MM-dd HH.mm.ss"), ".wav");
            btnClip.Text = "✓   Clipped!";
            btnClip.Kind = BtnKind.Selected;
            clipFlash = 30;

            Task.Run(() =>
            {
                Wav.Write(path, pcm, ch, CaptureEngine.SampleRate);
                if (micPcm != null) Wav.Write(ClipItem.MicPathFor(path), micPcm, ch, CaptureEngine.SampleRate);
            }).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    SetStatusBar("Couldn't save the clip: " + t.Exception.GetBaseException().Message, true);
                    return;
                }
                var item = new ClipItem
                {
                    Path = path,
                    Created = when,
                    Seconds = frames / (double)CaptureEngine.SampleRate,
                    HasMic = micPcm != null,
                    Bytes = SafeLength(path) + (micPcm != null ? SafeLength(ClipItem.MicPathFor(path)) : 0)
                };
                clips.Insert(0, item);
                UpdateCount();
                if (list.TodoCollapsed) list.Toggle(false); // a new clip should be in view
                OpenClip(item);
                list.SetClips(clips, item);
                list.TopIndex = 0;
                SetStatusBar("Saved " + item.Name + " (" + item.Seconds.ToString("0.0") + " s). Drag the edges in the waveform to trim it.", false);
                if (!IsActiveWindow())
                    tray.ShowBalloonTip(2500, "Clip saved", item.Seconds.ToString("0") + " seconds saved. Open DC Clipper to trim it.", ToolTipIcon.None);
            }, ui);
        }

        bool IsActiveWindow()
        {
            return Visible && WindowState != FormWindowState.Minimized && Form.ActiveForm == this;
        }

        // ================================================================
        //  Clip list
        // ================================================================

        void LoadClips(string selectPath)
        {
            clips.Clear();
            try
            {
                if (Directory.Exists(cfg.ClipsFolder))
                {
                    foreach (var f in Directory.GetFiles(cfg.ClipsFolder, "*.wav"))
                    {
                        if (ClipItem.IsMicFile(f)) continue;
                        int ch, rate;
                        long frames;
                        if (!Wav.TryReadInfo(f, out ch, out rate, out frames) || rate <= 0) continue;
                        var fi = new FileInfo(f);
                        string micPath = ClipItem.MicPathFor(f);
                        bool hasMic = File.Exists(micPath);
                        clips.Add(new ClipItem
                        {
                            Path = f,
                            Created = fi.CreationTime,
                            Seconds = frames / (double)rate,
                            HasMic = hasMic,
                            Bytes = fi.Length + (hasMic ? SafeLength(micPath) : 0)
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatusBar("Couldn't read the clips folder: " + ex.Message, true);
            }
            clips.Sort((a, b) => b.Created.CompareTo(a.Created));
            LoadDoneNotes();
            current = null;
            list.SetClips(clips, null);
            UpdateCount();
            var sel = selectPath == null ? null : clips.Find(c => string.Equals(c.Path, selectPath, StringComparison.OrdinalIgnoreCase));
            if (sel == null) sel = list.FirstClip();
            OpenClip(sel);
            list.Highlight(sel);
        }

        // ---- "Completed" bookkeeping ----

        string NotesPath { get { return Path.Combine(cfg.ClipsFolder, NotesFileName); } }

        void LoadDoneNotes()
        {
            doneNotes.Clear();
            bool haveFile = false;
            try
            {
                if (File.Exists(NotesPath))
                {
                    haveFile = true;
                    foreach (var line in File.ReadAllLines(NotesPath, System.Text.Encoding.UTF8))
                    {
                        var parts = line.Split('\t');
                        if (parts.Length >= 2 && parts[0] == "done" && parts[1].Length > 0)
                            doneNotes[parts[1]] = parts.Length >= 3 ? parts[2] : "";
                    }
                }
            }
            catch { }

            if (!haveFile)
            {
                // First run with this feature: clips whose suggested sound name is already in the sounds folder were exported before.
                try
                {
                    if (Directory.Exists(cfg.SoundsFolder))
                    {
                        var sounds = Directory.GetFiles(cfg.SoundsFolder)
                            .Where(f => f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                            .Select(Path.GetFileName).ToList();
                        foreach (var c in clips)
                        {
                            string want = DefaultSoundName(c);
                            string hit = sounds.FirstOrDefault(f =>
                            {
                                string n = Path.GetFileNameWithoutExtension(f);
                                return string.Equals(n, want, StringComparison.OrdinalIgnoreCase) ||
                                       (n.StartsWith(want + " (", StringComparison.OrdinalIgnoreCase) && n.EndsWith(")")); // "name (2)"
                            });
                            if (hit != null) doneNotes[c.Name] = hit;
                        }
                    }
                }
                catch { }
            }

            foreach (var c in clips)
            {
                string s;
                c.Done = doneNotes.TryGetValue(c.Name, out s);
                c.DoneAs = c.Done ? s : null;
            }
            // forget clips that are gone
            foreach (var k in doneNotes.Keys.ToList())
                if (!clips.Any(c => string.Equals(c.Name, k, StringComparison.OrdinalIgnoreCase)) && !File.Exists(Path.Combine(cfg.ClipsFolder, k + ".wav")))
                    doneNotes.Remove(k);
            if (!haveFile && clips.Count > 0) SaveDoneNotes();
        }

        void SaveDoneNotes()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.Append("# DC Clipper: clips you've finished. Deleting this file just moves them all back to \"To do\".\r\n");
                foreach (var kv in doneNotes.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
                    sb.Append("done\t").Append(kv.Key).Append('\t').Append(kv.Value ?? "").Append("\r\n");
                var bytes = new System.Text.UTF8Encoding(false).GetBytes(sb.ToString());
                TryCreateDir(cfg.ClipsFolder);
                // OpenOrCreate + SetLength: File.Create refuses to overwrite a hidden file
                using (var fs = new FileStream(NotesPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                {
                    fs.SetLength(0);
                    fs.Write(bytes, 0, bytes.Length);
                }
                var fi = new FileInfo(NotesPath);
                if ((fi.Attributes & FileAttributes.Hidden) == 0) fi.Attributes |= FileAttributes.Hidden;
            }
            catch (Exception ex)
            {
                SetStatusBar("Couldn't save which clips are completed: " + ex.Message, true);
            }
        }

        void SetDone(ClipItem item, bool done, string soundFile)
        {
            if (item == null) return;
            bool moved = item.Done != done;
            item.Done = done;
            item.DoneAs = done ? (soundFile ?? item.DoneAs) : null;
            if (done) doneNotes[item.Name] = item.DoneAs ?? "";
            else doneNotes.Remove(item.Name);
            SaveDoneNotes();
            if (moved)
            {
                if (done && list.DoneCollapsed) list.Toggle(true); // show where it went
                list.SetClips(clips, current);
            }
            else list.Invalidate();
            UpdateEditorState();
        }

        void ToggleDone()
        {
            if (current == null) return;
            bool done = !current.Done;
            SetDone(current, done, null);
            SetStatusBar(done ? "Moved " + current.Name + " to Completed." : "Moved " + current.Name + " back to To do.", false);
        }

        void UpdateCount()
        {
            long bytes = clips.Sum(c => c.Bytes);
            lblCount.Text = clips.Count == 0 ? "" : clips.Count + (clips.Count == 1 ? " clip" : " clips") + " · " + (bytes / 1048576.0).ToString("0") + " MB";
        }

        void OpenClip(ClipItem item)
        {
            StopPlayback();
            if (current != null && wave.HasAudio)
            {
                current.SelStart = wave.SelStart;
                current.SelEnd = wave.SelEnd;
            }
            current = item;
            curPcm = curMain = curMic = null;
            if (item != null)
            {
                try
                {
                    curMain = Wav.Read(item.Path, out curCh, out curRate);
                    if (item.HasMic)
                    {
                        try
                        {
                            int mch, mrate;
                            var m = Wav.Read(item.MicPath, out mch, out mrate);
                            if (mch == curCh && mrate == curRate) curMic = AudioFx.FitTail(m, curMain.Length / curCh, curCh);
                        }
                        catch (Exception ex)
                        {
                            SetStatusBar("Couldn't open the mic track: " + ex.Message, true);
                        }
                    }
                    curPcm = AudioFx.Mix(curMain, curMic, item.MicGain);
                }
                catch (Exception ex)
                {
                    SetStatusBar("Couldn't open " + item.Name + ": " + ex.Message, true);
                    current = null;
                    curPcm = curMain = curMic = null;
                }
            }
            wave.SetAudio(curPcm, curCh, curRate);
            if (current != null)
            {
                settingMicSlider = true;
                sldMic.Value = (int)Math.Round(current.MicGain * 100 / 5);
                settingMicSlider = false;
            }
            settingSpeed = true;
            sldSpeed.Value = current != null ? (int)Math.Round(current.Speed * 100) : 100;
            settingSpeed = false;
            if (current != null && current.SelEnd > current.SelStart && current.SelEnd <= wave.TotalFrames)
                wave.SetSelection(current.SelStart, current.SelEnd);
            txtName.Text = current != null ? DefaultSoundName(current) : "";
            UpdateEditorState();
            UpdateSelectionInfo();
        }

        static string DefaultSoundName(ClipItem c)
        {
            string n = c.Name;
            if (n.StartsWith("Clip ", StringComparison.Ordinal)) return "sound " + c.Created.ToString("MMM d h.mm.ss tt").ToLowerInvariant();
            return n;
        }

        void UpdateEditorState()
        {
            bool has = current != null && wave.HasAudio;
            foreach (Control c in new Control[] { btnRename, btnPlay, chkLoop, btnSelAll, btnTrim, btnCap, btnFit, btnZoomSel, btnZoomAll,
                                                   sldFadeIn, sldFadeOut, chkNormalize, chkMono, txtName, btnMp3, btnWav, sldSpeed, chkKeepPitch })
                c.Enabled = has;
            sldGain.Enabled = has && !chkNormalize.Checked;
            btnDelete.Enabled = current != null;
            btnDone.Enabled = current != null;
            btnDone.Text = current != null && current.Done ? "✓  Completed" : "Mark done";
            btnDone.Kind = current != null && current.Done ? BtnKind.Selected : BtnKind.Ghost;
            bool showMic = has && curMic != null;
            if (lblMic.Visible != showMic)
            {
                lblMic.Visible = sldMic.Visible = lblMicPct.Visible = showMic;
                lblMic.Parent.PerformLayout();
            }
            if (current == null)
            {
                lblClipTitle.Text = clips.Count == 0 ? "Ready when you are" : "No clip selected";
                lblClipInfo.Text = "";
            }
            else
            {
                lblClipTitle.Text = Shorten(current.Name, 40);
                lblClipInfo.Text = current.Seconds.ToString("0.0") + " s  ·  " + current.Created.ToString("MMM d, h:mm:ss tt");
            }
        }

        void RenameClip()
        {
            if (current == null) return;
            string n = Dialogs.Ask(this, "Rename clip", "New name for this clip:", current.Name);
            if (n == null) return;
            n = SanitizeName(n);
            if (n.EndsWith(".mic", StringComparison.OrdinalIgnoreCase)) n += "_";
            if (n.Length == 0 || n == current.Name) return;
            string np = Path.Combine(Path.GetDirectoryName(current.Path), n + ".wav");
            if (File.Exists(np) || File.Exists(ClipItem.MicPathFor(np)))
            {
                SetStatusBar("There's already a clip called \"" + n + "\".", true);
                return;
            }
            try
            {
                string oldSuggest = DefaultSoundName(current);
                string oldMic = current.MicPath;
                File.Move(current.Path, np);
                if (oldMic != null && File.Exists(oldMic)) File.Move(oldMic, ClipItem.MicPathFor(np));
                string oldName = current.Name;
                current.Path = np;
                if (doneNotes.ContainsKey(oldName))
                {
                    doneNotes[n] = doneNotes[oldName];
                    doneNotes.Remove(oldName);
                    SaveDoneNotes();
                }
                if (txtName.Text == oldSuggest) txtName.Text = n;
                list.Invalidate();
                UpdateEditorState();
                SetStatusBar("Renamed to " + n + ".", false);
            }
            catch (Exception ex)
            {
                SetStatusBar("Couldn't rename: " + ex.Message, true);
            }
        }

        void DeleteClip()
        {
            if (current == null) return;
            var item = current;
            var next = list.NeighborOf(item);
            StopPlayback();
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                string micPath = item.MicPath;
                if (micPath != null && File.Exists(micPath))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(micPath,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex)
            {
                SetStatusBar("Couldn't delete: " + ex.Message, true);
                return;
            }
            current = null;
            clips.Remove(item);
            if (doneNotes.Remove(item.Name)) SaveDoneNotes();
            UpdateCount();
            OpenClip(next);
            list.SetClips(clips, next);
            SetStatusBar("Moved " + item.Name + " to the Recycle Bin.", false);
        }

        // ================================================================
        //  Editing
        // ================================================================

        /// <summary>Rebuilds the mixed audio after the "Your mic" slider moves.</summary>
        void Remix()
        {
            if (current == null || curMain == null) return;
            bool wasPlaying = playing;
            StopPlayback();
            curPcm = AudioFx.Mix(curMain, curMic, current.MicGain);
            wave.ReplaceSamples(curPcm);
            if (wasPlaying) PlaySelection();
        }

        void UpdateSelectionInfo()
        {
            if (!wave.HasAudio)
            {
                lblSel.Text = "";
                lblBadge.Text = "";
                return;
            }
            double a = wave.SelStart / (double)curRate, b = wave.SelEnd / (double)curRate, srcLen = b - a;
            double speed = CurrentSpeed;
            double len = AudioFx.OutputFrames(wave.SelEnd - wave.SelStart, speed) / (double)curRate; // what you'll actually get
            double kb = len * cfg.Mp3Bitrate / 8.0 * 1000 / 1024 + 1;
            string lenText = Math.Abs(speed - 1) < 1e-6
                ? "Length " + len.ToString("0.00") + " s"
                : "Length " + srcLen.ToString("0.00") + " → " + len.ToString("0.00") + " s at " + Math.Round(speed * 100) + "%";
            lblSel.Text = WaveformView.FormatTime(a, true) + "  →  " + WaveformView.FormatTime(b, true) +
                          "      " + lenText + "      MP3 ≈ " + kb.ToString("0") + " KB";
            int fitPct = FitPercent(srcLen);
            tips.SetToolTip(btnFit, fitPct <= 100
                ? "Keeps your whole selection and speeds it up just enough to be 5 seconds.\nThis selection already fits at normal speed."
                : "Keeps your whole selection (" + srcLen.ToString("0.00") + " s) and speeds it up just enough to be 5 seconds.\n" +
                  "For this one that's " + Math.Min(200, fitPct) + "% speed, " + (Math.Min(200, fitPct) - 100) + "% faster" +
                  (fitPct > 200 ? " — the most it can do, so trim the selection too." : "."));
            if (len <= SoundboardSafe)
            {
                lblBadge.Text = "✓ Fits the Discord soundboard";
                lblBadge.ForeColor = Theme.Green;
            }
            else if (len <= SoundboardMax)
            {
                lblBadge.Text = "⚠ Right at Discord's 5.2 s limit — trim a hair or Fit to 5 s";
                lblBadge.ForeColor = Theme.Yellow;
            }
            else
            {
                lblBadge.Text = fitPct > 200
                    ? "✗ Too long for the soundboard (5.2 s max) — trim it or Cap to 5 s"
                    : "✗ Too long for the soundboard (5.2 s max) — try Fit to 5 s";
                lblBadge.ForeColor = Theme.Red;
            }
        }

        void TrimSilence()
        {
            if (!wave.HasAudio) return;
            long s, e;
            if (AudioFx.FindSound(curPcm, curCh, curRate, wave.SelStart, wave.SelEnd, out s, out e))
            {
                wave.SetSelection(s, e);
                SetStatusBar("Trimmed the quiet bits off both ends.", false);
            }
            else SetStatusBar("That selection is all silence.", true);
        }

        void CapSelection()
        {
            if (!wave.HasAudio) return;
            long max = (long)(5.0 * CurrentSpeed * curRate); // 5 s of output at the current speed
            if (wave.SelEnd - wave.SelStart > max) wave.SetSelection(wave.SelStart, wave.SelStart + max);
            wave.EnsureVisible(wave.SelStart);
        }

        double CurrentSpeed { get { return current != null ? current.Speed : 1.0; } }

        /// <summary>Speed (in %) that makes <paramref name="seconds"/> of audio come out at 5 s or less.</summary>
        static int FitPercent(double seconds)
        {
            return (int)Math.Ceiling(seconds / 5.0 * 100 - 1e-6);
        }

        void FitToFive()
        {
            if (!wave.HasAudio || current == null) return;
            double len = (wave.SelEnd - wave.SelStart) / (double)curRate;
            int pct = FitPercent(len);
            if (pct <= 100)
            {
                sldSpeed.Value = 100;
                SetStatusBar("This selection already fits at normal speed (" + len.ToString("0.00") + " s).", false);
                return;
            }
            if (pct > 200)
            {
                sldSpeed.Value = 200;
                SetStatusBar("Even at double speed this is " + (len / 2).ToString("0.00") + " s. Trim the selection a bit, or use Cap to 5 s.", true);
                return;
            }
            sldSpeed.Value = pct;
            double outLen = AudioFx.OutputFrames(wave.SelEnd - wave.SelStart, pct / 100.0) / (double)curRate;
            SetStatusBar("Sped up to " + pct + "% (" + (pct - 100) + "% faster): " + len.ToString("0.00") + " s → " + outLen.ToString("0.00") + " s. Press Space to hear it.", false);
        }

        void FxChanged()
        {
            double db = sldGain.Value / 2.0;
            lblGain.Text = (db > 0 ? "+" : "") + db.ToString("0.0") + " dB";
            lblFadeIn.Text = sldFadeIn.Value * 10 + " ms";
            lblFadeOut.Text = sldFadeOut.Value * 10 + " ms";
            sldGain.Enabled = !chkNormalize.Checked && current != null;
            lblGain.ForeColor = chkNormalize.Checked ? Theme.Dim : Theme.Text;
            SaveFx();
        }

        void SaveFx()
        {
            cfg.FxGainDb = sldGain.Value / 2.0;
            cfg.FxNormalize = chkNormalize.Checked;
            cfg.FxFadeInMs = sldFadeIn.Value * 10;
            cfg.FxFadeOutMs = sldFadeOut.Value * 10;
            cfg.FxMono = chkMono.Checked;
            cfg.FxKeepPitch = chkKeepPitch.Checked;
        }

        FxOptions CurrentFx()
        {
            return new FxOptions
            {
                GainDb = sldGain.Value / 2.0,
                Normalize = chkNormalize.Checked,
                FadeInMs = sldFadeIn.Value * 10,
                FadeOutMs = sldFadeOut.Value * 10,
                Mono = chkMono.Checked,
                Speed = CurrentSpeed,
                KeepPitch = chkKeepPitch.Checked
            };
        }

        // ================================================================
        //  Playback
        // ================================================================

        void TogglePlay()
        {
            if (playing) StopPlayback();
            else PlaySelection();
        }

        void PlaySelection()
        {
            if (!wave.HasAudio) return;
            int ch;
            var fx = CurrentFx();
            var pcm = AudioFx.Render(curPcm, curCh, curRate, wave.SelStart, wave.SelEnd, fx, out ch);
            StartPlayback(pcm, ch, wave.SelStart, wave.SelEnd, chkLoop.Checked);
            playingFx = true;
            playSpeed = fx.Speed;
        }

        void PlayFrom(long frame)
        {
            if (!wave.HasAudio) return;
            long end = frame >= wave.SelStart && frame < wave.SelEnd ? wave.SelEnd : wave.TotalFrames;
            if (end - frame < curRate / 50) return;
            int ch;
            var pcm = AudioFx.Render(curPcm, curCh, curRate, frame, end, new FxOptions(), out ch);
            StartPlayback(pcm, ch, frame, end, false);
            playingFx = false;
            playSpeed = 1.0;
        }

        void StartPlayback(short[] pcm, int ch, long from, long to, bool loop)
        {
            player.Play(pcm, ch, curRate, loop);
            if (!player.IsPlaying)
            {
                SetStatusBar("Couldn't play audio — is an output device connected?", true);
                return;
            }
            playFrom = from;
            playTo = to;
            playing = true;
            btnPlay.Text = "■  Stop";
        }

        void StopPlayback()
        {
            player.Stop();
            if (!playing && wave.Playhead < 0) return;
            playing = false;
            wave.Playhead = -1;
            wave.Invalidate();
            btnPlay.Text = "▶  Play selection";
        }

        // ================================================================
        //  Export
        // ================================================================

        void Export(bool mp3)
        {
            if (!wave.HasAudio || exporting || current == null) return;
            string name = SanitizeName(txtName.Text);
            if (name.Length == 0) name = SanitizeName(DefaultSoundName(current));
            TryCreateDir(cfg.SoundsFolder);
            string path = UniquePath(cfg.SoundsFolder, name, mp3 ? ".mp3" : ".wav");
            int ch;
            var pcm = AudioFx.Render(curPcm, curCh, curRate, wave.SelStart, wave.SelEnd, CurrentFx(), out ch);
            int rate = curRate, kbps = cfg.Mp3Bitrate;
            double len = (pcm.Length / ch) / (double)curRate;
            var fromClip = current;

            exporting = true;
            btnMp3.Enabled = btnWav.Enabled = false;
            SetStatusBar("Exporting " + Path.GetFileName(path) + "…", false);
            Task.Run(() =>
            {
                if (mp3) Mp3Encoder.Encode(pcm, ch, rate, kbps, path);
                else Wav.Write(path, pcm, ch, rate);
            }).ContinueWith(t =>
            {
                exporting = false;
                btnMp3.Enabled = btnWav.Enabled = current != null;
                if (t.IsFaulted)
                {
                    var ex = t.Exception.GetBaseException();
                    SetStatusBar((mp3 ? "MP3 export failed (" + ex.Message + "). WAV export still works." : "Export failed: " + ex.Message), true);
                    return;
                }
                lastExport = path;
                long size = SafeLength(path);
                string msg = "Saved " + Path.GetFileName(path) + "  ·  " + Math.Max(1, size / 1024) + " KB";
                if (mp3)
                {
                    if (size > 512 * 1024) msg += "  —  over Discord's 512 KB limit, try Mono or a shorter selection";
                    else if (len > SoundboardMax) msg += "  —  longer than Discord's 5.2 s limit";
                    else msg += "  —  ready to upload to your Discord soundboard";
                }
                if (clips.Contains(fromClip))
                {
                    bool wasDone = fromClip.Done;
                    SetDone(fromClip, true, Path.GetFileName(path));
                    if (!wasDone) msg += "  ·  clip moved to Completed";
                }
                SetStatusBar(msg, false);
                btnOpenSounds.Text = "Show in folder";
            }, ui);
        }

        // ================================================================
        //  Settings
        // ================================================================

        void OpenSettings()
        {
            string oldClips = cfg.ClipsFolder;
            Native.UnregisterHotKey(Handle, HotkeyId); // so pressing the old combo in the dialog doesn't clip
            bool saved = Dialogs.EditSettings(this, cfg);
            RegisterHotkey();
            if (!saved) return;
            cfg.Save();
            mic.Configure(cfg.IncludeMic, cfg.MicDeviceId);
            TryCreateDir(cfg.ClipsFolder);
            TryCreateDir(cfg.SoundsFolder);
            if (!string.Equals(oldClips, cfg.ClipsFolder, StringComparison.OrdinalIgnoreCase)) LoadClips(null);
            UpdateSelectionInfo();
            SetStatusBar("Settings saved.", false);
        }

        // ================================================================
        //  Helpers
        // ================================================================

        void SetStatusBar(string text, bool warn)
        {
            statusBar.Text = text;
            statusBar.ForeColor = warn ? Theme.Yellow : Theme.Dim;
        }

        static void TryCreateDir(string d)
        {
            try { if (!string.IsNullOrEmpty(d)) Directory.CreateDirectory(d); } catch { }
        }

        static long SafeLength(string p)
        {
            try { return new FileInfo(p).Length; } catch { return 0; }
        }

        static string SanitizeName(string n)
        {
            n = (n ?? "").Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c.ToString(), "");
            n = n.Trim().TrimEnd('.');
            if (n.Length > 80) n = n.Substring(0, 80).Trim();
            return n;
        }

        static string UniquePath(string folder, string name, string ext)
        {
            string p = Path.Combine(folder, name + ext);
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(folder, name + " (" + i + ")" + ext);
            return p;
        }

        void OpenFolder(string folder, string selectFile)
        {
            try
            {
                if (!string.IsNullOrEmpty(selectFile) && File.Exists(selectFile))
                    Process.Start("explorer.exe", "/select,\"" + selectFile + "\"");
                else
                {
                    TryCreateDir(folder);
                    Process.Start("explorer.exe", "\"" + folder + "\"");
                }
            }
            catch (Exception ex)
            {
                SetStatusBar("Couldn't open the folder: " + ex.Message, true);
            }
        }
    }
}
