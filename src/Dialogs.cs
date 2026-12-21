using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DCClipper
{
    internal class DarkDialog : Form
    {
        public DarkDialog(string title, int width, int height)
        {
            Text = title;
            Icon = AppIcon.Get();
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Font = Theme.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(width), Theme.S(height));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.TryDarkTitleBar(Handle);
        }

        protected Label AddLabel(string text, int x, int y, Font f = null, Color? c = null)
        {
            var l = Theme.Label(text, f, c);
            l.Location = new Point(Theme.S(x), Theme.S(y));
            Controls.Add(l);
            return l;
        }

        protected TextBox AddText(string text, int x, int y, int w)
        {
            var t = new TextBox
            {
                Text = text,
                Location = new Point(Theme.S(x), Theme.S(y)),
                Width = Theme.S(w),
                BackColor = Theme.Panel2,
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10.5f)
            };
            Controls.Add(t);
            return t;
        }

        protected void AddOkCancel(string okText, Action onOk)
        {
            var ok = new RoundButton(okText, BtnKind.Primary);
            ok.FitWidth(Theme.S(90));
            var cancel = new RoundButton("Cancel");
            cancel.FitWidth(Theme.S(90));
            ok.Location = new Point(ClientSize.Width - Theme.S(16) - ok.Width, ClientSize.Height - Theme.S(16) - ok.Height);
            cancel.Location = new Point(ok.Left - Theme.S(8) - cancel.Width, ok.Top);
            ok.Anchor = cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            ok.Click += (s, e) => { if (onOk != null) onOk(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(ok);
            Controls.Add(cancel);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessDialogKey(keyData);
        }
    }

    internal static class Dialogs
    {
        public static string Ask(IWin32Window owner, string title, string prompt, string initial)
        {
            using (var d = new DarkDialog(title, 420, 150))
            {
                d.Controls.Add(MakeLabel(prompt, 16, 14));
                var t = new TextBox
                {
                    Text = initial,
                    Location = new Point(Theme.S(16), Theme.S(42)),
                    Width = Theme.S(388),
                    BackColor = Theme.Panel2,
                    ForeColor = Color.White,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Segoe UI", 10.5f)
                };
                d.Controls.Add(t);
                string result = null;
                Action ok = () => { result = t.Text; d.DialogResult = DialogResult.OK; d.Close(); };
                AddButtons(d, "OK", ok);
                t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ok(); } };
                d.Shown += (s, e) => { t.Focus(); t.SelectAll(); };
                return d.ShowDialog(owner) == DialogResult.OK ? result : null;
            }
        }

        static Label MakeLabel(string text, int x, int y, Color? c = null, Font f = null)
        {
            var l = Theme.Label(text, f, c);
            l.Location = new Point(Theme.S(x), Theme.S(y));
            return l;
        }

        static void AddButtons(Form d, string okText, Action onOk)
        {
            var ok = new RoundButton(okText, BtnKind.Primary);
            ok.FitWidth(Theme.S(90));
            var cancel = new RoundButton("Cancel");
            cancel.FitWidth(Theme.S(90));
            ok.Location = new Point(d.ClientSize.Width - Theme.S(16) - ok.Width, d.ClientSize.Height - Theme.S(14) - ok.Height);
            cancel.Location = new Point(ok.Left - Theme.S(8) - cancel.Width, ok.Top);
            ok.Click += (s, e) => onOk();
            cancel.Click += (s, e) => { d.DialogResult = DialogResult.Cancel; d.Close(); };
            d.Controls.Add(ok);
            d.Controls.Add(cancel);
        }

        /// <summary>Lets the user pick a running app to record. Returns null on cancel.</summary>
        public static string PickApp(IWin32Window owner, string current)
        {
            using (var d = new DarkDialog("Record another app", 460, 430))
            {
                d.Controls.Add(MakeLabel("Pick a running app. DC Clipper records only that app's sound", 16, 14));
                d.Controls.Add(MakeLabel("(and anything it launches).", 16, 34, Theme.Dim));
                var lb = new ListBox
                {
                    Location = new Point(Theme.S(16), Theme.S(62)),
                    Size = new Size(Theme.S(428), Theme.S(250)),
                    BackColor = Theme.Panel2,
                    ForeColor = Theme.Text,
                    BorderStyle = BorderStyle.None,
                    Font = Theme.Font,
                    IntegralHeight = false
                };
                lb.HandleCreated += (s, e) => Native.TryDarkScrollbars(lb.Handle);
                var names = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int me = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == me || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrEmpty(p.MainWindowTitle)) continue;
                        if (!names.ContainsKey(p.ProcessName)) names[p.ProcessName] = p.ProcessName + "   —   " + p.MainWindowTitle;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                var keys = names.Keys.ToList();
                foreach (var k in keys) lb.Items.Add(names[k]);
                d.Controls.Add(lb);

                d.Controls.Add(MakeLabel("Or type its process name (like chrome or vlc):", 16, 324));
                var t = new TextBox
                {
                    Text = current ?? "",
                    Location = new Point(Theme.S(16), Theme.S(346)),
                    Width = Theme.S(428),
                    BackColor = Theme.Panel2,
                    ForeColor = Color.White,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Segoe UI", 10.5f)
                };
                d.Controls.Add(t);
                lb.SelectedIndexChanged += (s, e) => { if (lb.SelectedIndex >= 0) t.Text = keys[lb.SelectedIndex]; };

                string result = null;
                Action ok = () =>
                {
                    result = t.Text.Trim();
                    if (result.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) result = result.Substring(0, result.Length - 4);
                    d.DialogResult = DialogResult.OK;
                    d.Close();
                };
                lb.DoubleClick += (s, e) => { if (lb.SelectedIndex >= 0) ok(); };
                t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ok(); } };
                AddButtons(d, "Record this app", ok);
                return d.ShowDialog(owner) == DialogResult.OK ? result : null;
            }
        }

        public static bool EditSettings(IWin32Window owner, AppSettings cfg)
        {
            using (var d = new DarkDialog("DC Clipper settings", 520, 532))
            {
                int y = 16;
                d.Controls.Add(MakeLabel("Clip hotkey", 16, y, Color.White, Theme.Semi));
                d.Controls.Add(MakeLabel("Click the button, then press the keys you want (works even in games).", 16, y + 22, Theme.Dim));
                var hk = new HotkeyPicker { Location = new Point(Theme.S(16), Theme.S(y + 48)), Width = Theme.S(200), Height = Theme.S(32) };
                hk.SetCombo(cfg.HkCtrl, cfg.HkAlt, cfg.HkShift, cfg.HkWin, cfg.HkKey);
                var hkNote = MakeLabel("", 228, y + 55, Theme.Dim);
                hk.Started += (s, e) => { hkNote.ForeColor = Theme.Dim; hkNote.Text = "Press the combo now. Esc cancels."; };
                hk.Cancelled += (s, e) => { hkNote.Text = ""; };
                hk.Picked += (s, e) =>
                {
                    if (HotkeyCapture.IsFree(hk.Ctrl, hk.Alt, hk.Shift, hk.Win, hk.Key))
                    {
                        hkNote.ForeColor = Theme.Green;
                        hkNote.Text = "✓ That one is free. Click Save to use it.";
                    }
                    else
                    {
                        hkNote.ForeColor = Theme.Yellow;
                        hkNote.Text = hk.ComboText + " is taken by another app.";
                        hk.SetCombo(cfg.HkCtrl, cfg.HkAlt, cfg.HkShift, cfg.HkWin, cfg.HkKey);
                    }
                };
                d.Deactivate += (s, e) => hk.Cancel();
                d.Controls.Add(hk);
                d.Controls.Add(hkNote);
                y += 92;

                var chkSound = new DarkCheck("Play a quiet blip when a clip is saved", cfg.PlayClipSound) { Location = new Point(Theme.S(16), Theme.S(y)) };
                var chkTray = new DarkCheck("Closing the window keeps recording in the tray", cfg.CloseToTray) { Location = new Point(Theme.S(16), Theme.S(y + 30)) };
                var chkStart = new DarkCheck("Start DC Clipper with Windows (in the tray)", AppSettings.StartWithWindows) { Location = new Point(Theme.S(16), Theme.S(y + 60)) };
                d.Controls.Add(chkSound);
                d.Controls.Add(chkTray);
                d.Controls.Add(chkStart);
                y += 104;

                d.Controls.Add(MakeLabel("MP3 quality", 16, y + 4, Color.White, Theme.Semi));
                var cmb = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Theme.Panel2,
                    ForeColor = Theme.Text,
                    Location = new Point(Theme.S(130), Theme.S(y)),
                    Width = Theme.S(140)
                };
                int[] rates = { 96, 128, 160, 192, 256, 320 };
                foreach (int r in rates) cmb.Items.Add(r + " kbps");
                int ri = Array.IndexOf(rates, cfg.Mp3Bitrate);
                cmb.SelectedIndex = ri >= 0 ? ri : 3;
                d.Controls.Add(cmb);
                d.Controls.Add(MakeLabel("192 is plenty; Discord's limit is 512 KB.", 282, y + 4, Theme.Dim));
                y += 48;

                d.Controls.Add(MakeLabel("Microphone", 16, y + 4, Color.White, Theme.Semi));
                var micCmb = new ComboBox
                {
                    DropDownStyle = ComboBoxStyle.DropDownList,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Theme.Panel2,
                    ForeColor = Theme.Text,
                    Location = new Point(Theme.S(130), Theme.S(y)),
                    Width = Theme.S(374)
                };
                var mics = MicEngine.ListDevices();
                micCmb.Items.Add("Windows default microphone");
                foreach (var m in mics) micCmb.Items.Add(m.Value);
                int mi = mics.FindIndex(m => m.Key == cfg.MicDeviceId);
                micCmb.SelectedIndex = mi >= 0 ? mi + 1 : 0;
                d.Controls.Add(micCmb);
                d.Controls.Add(MakeLabel("Used when \"Include my mic\" is ticked. Pick the same mic Discord uses.", 130, y + 30, Theme.Dim));
                y += 62;

                var clipsBox = FolderRow(d, "Clips folder (full-length recordings)", cfg.ClipsFolder, ref y);
                var soundsBox = FolderRow(d, "Sounds folder (your exported soundboard sounds)", cfg.SoundsFolder, ref y);

                bool saved = false;
                AddButtons(d, "Save", () =>
                {
                    if (hk.Key != Keys.None)
                    {
                        cfg.HkCtrl = hk.Ctrl; cfg.HkAlt = hk.Alt; cfg.HkShift = hk.Shift; cfg.HkWin = hk.Win; cfg.HkKey = hk.Key;
                    }
                    cfg.PlayClipSound = chkSound.Checked;
                    cfg.CloseToTray = chkTray.Checked;
                    if (chkStart.Checked != AppSettings.StartWithWindows) AppSettings.StartWithWindows = chkStart.Checked;
                    cfg.Mp3Bitrate = rates[Math.Max(0, cmb.SelectedIndex)];
                    cfg.MicDeviceId = micCmb.SelectedIndex <= 0 ? "" : mics[micCmb.SelectedIndex - 1].Key;
                    if (clipsBox.Text.Trim().Length > 0) cfg.ClipsFolder = clipsBox.Text.Trim();
                    if (soundsBox.Text.Trim().Length > 0) cfg.SoundsFolder = soundsBox.Text.Trim();
                    saved = true;
                    d.DialogResult = DialogResult.OK;
                    d.Close();
                });
                d.ShowDialog(owner);
                return saved;
            }
        }

        static TextBox FolderRow(Form d, string title, string value, ref int y)
        {
            d.Controls.Add(MakeLabel(title, 16, y, Color.White, Theme.Semi));
            var t = new TextBox
            {
                Text = value,
                Location = new Point(Theme.S(16), Theme.S(y + 24)),
                Width = Theme.S(380),
                BackColor = Theme.Panel2,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                ReadOnly = true
            };
            var b = new RoundButton("Change…") { Height = Theme.S(28) };
            b.FitWidth(Theme.S(100));
            b.Location = new Point(Theme.S(404), Theme.S(y + 22));
            b.Click += (s, e) =>
            {
                using (var fb = new FolderBrowserDialog { SelectedPath = t.Text, ShowNewFolderButton = true })
                    if (fb.ShowDialog(d) == DialogResult.OK) t.Text = fb.SelectedPath;
            };
            d.Controls.Add(t);
            d.Controls.Add(b);
            y += 64;
            return t;
        }
    }
}
