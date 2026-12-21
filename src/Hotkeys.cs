using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DCClipper
{
    /// <summary>
    /// Catches the next key combination the user presses, for picking a hotkey.
    /// While picking (a few seconds at most) it uses a low-level keyboard hook, which sees keys
    /// before other apps (Medal, overlays, games) can grab them. The hook is removed as soon as a
    /// combo is picked, so it costs nothing the rest of the time. If the hook can't be installed it
    /// falls back to the app's own key messages.
    /// </summary>
    internal sealed class HotkeyCapture : IMessageFilter, IDisposable
    {
        public delegate void ComboHandler(bool ctrl, bool alt, bool shift, bool win, Keys key);
        public event ComboHandler Captured;
        public event Action Cancelled;
        public event Action<string> Preview;

        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        const byte MaskKey = 0xE8; // unassigned key, tapped so releasing Alt/Win doesn't open a menu

        delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        IntPtr hook;
        LowLevelKeyboardProc proc; // kept alive while hooked
        SynchronizationContext ui;
        bool active, filtering;

        public bool Active { get { return active; } }
        public bool UsingHook { get { return hook != IntPtr.Zero; } }

        public void Start()
        {
            if (active) return;
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            active = true;
            proc = HookProc;
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(null), 0);
            Application.AddMessageFilter(this);
            filtering = true;
        }

        public void Stop()
        {
            active = false;
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            if (filtering) { Application.RemoveMessageFilter(this); filtering = false; }
        }

        public void Dispose() { Stop(); }

        static bool IsModifier(Keys k)
        {
            switch (k)
            {
                case Keys.ControlKey: case Keys.LControlKey: case Keys.RControlKey:
                case Keys.ShiftKey: case Keys.LShiftKey: case Keys.RShiftKey:
                case Keys.Menu: case Keys.LMenu: case Keys.RMenu:
                case Keys.LWin: case Keys.RWin:
                    return true;
            }
            return false;
        }

        /// <summary>Keys that are fine as a hotkey on their own (they don't type anything).</summary>
        public static bool OkAlone(Keys k)
        {
            return (k >= Keys.F1 && k <= Keys.F24) || k == Keys.Pause || k == Keys.Scroll;
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        void ModState(Keys ev, bool evDown, out bool c, out bool a, out bool s, out bool w)
        {
            c = Down(0x11); a = Down(0x12); s = Down(0x10); w = Down(0x5B) || Down(0x5C);
            // the key being pressed/released right now isn't in the async state yet
            if (ev == Keys.ControlKey || ev == Keys.LControlKey || ev == Keys.RControlKey) c = evDown;
            if (ev == Keys.Menu || ev == Keys.LMenu || ev == Keys.RMenu) a = evDown;
            if (ev == Keys.ShiftKey || ev == Keys.LShiftKey || ev == Keys.RShiftKey) s = evDown;
            if (ev == Keys.LWin || ev == Keys.RWin) w = evDown;
        }

        IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && active)
            {
                int msg = wParam.ToInt32();
                var k = (Keys)Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode
                bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
                if ((int)k != MaskKey && (down || up))
                {
                    bool c, a, s, w;
                    ModState(k, down, out c, out a, out s, out w);
                    if (IsModifier(k))
                    {
                        Post(() => ShowPreview(c, a, s, w));
                    }
                    else if (down)
                    {
                        Post(() => OnKey(c, a, s, w, k));
                        return (IntPtr)1; // swallow: don't type it, don't trigger other apps
                    }
                }
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (!active || (m.Msg != WM_KEYDOWN && m.Msg != WM_SYSKEYDOWN)) return false;
            var k = (Keys)(m.WParam.ToInt64() & 0xFFFF);
            if (k == (Keys)MaskKey) return false;
            bool c, a, s, w;
            ModState(Keys.None, false, out c, out a, out s, out w);
            if (IsModifier(k))
            {
                ModState(k, true, out c, out a, out s, out w);
                ShowPreview(c, a, s, w);
                return false;
            }
            OnKey(c, a, s, w, k);
            return true;
        }

        void Post(Action a) { ui.Post(_ => a(), null); }

        void ShowPreview(bool c, bool a, bool s, bool w)
        {
            if (!active || Preview == null) return;
            if (!c && !a && !s && !w) { Preview("Press keys…"); return; }
            string t = (c ? "Ctrl+" : "") + (a ? "Alt+" : "") + (s ? "Shift+" : "") + (w ? "Win+" : "") + "…";
            Preview(t);
        }

        void OnKey(bool c, bool a, bool s, bool w, Keys k)
        {
            if (!active) return;
            bool anyMod = c || a || s || w;
            if (k == Keys.Escape && !anyMod)
            {
                Stop();
                if (Cancelled != null) Cancelled();
                return;
            }
            if (!anyMod && !OkAlone(k))
            {
                if (Preview != null) Preview("Add Ctrl, Alt or Shift");
                return;
            }
            Stop();
            if (a || w)
            {
                keybd_event(MaskKey, 0, 0, UIntPtr.Zero);
                keybd_event(MaskKey, 0, 2, UIntPtr.Zero);
            }
            if (Captured != null) Captured(c, a, s, w, k);
        }

        /// <summary>Test helper: presses the keys in order, then releases them in reverse.</summary>
        internal static void InjectCombo(params Keys[] keys)
        {
            foreach (var k in keys) { keybd_event((byte)k, 0, 0, UIntPtr.Zero); Thread.Sleep(40); }
            for (int i = keys.Length - 1; i >= 0; i--) { keybd_event((byte)keys[i], 0, 2, UIntPtr.Zero); Thread.Sleep(40); }
        }

        /// <summary>True if no other app (or Windows) already uses this combo.</summary>
        public static bool IsFree(bool ctrl, bool alt, bool shift, bool win, Keys key)
        {
            const int probeId = 0x5A5A;
            uint mods = AppSettings.ModsFor(ctrl, alt, shift, win);
            if (!Native.RegisterHotKey(IntPtr.Zero, probeId, mods, (uint)key)) return false;
            Native.UnregisterHotKey(IntPtr.Zero, probeId);
            return true;
        }
    }

    /// <summary>A button that shows a hotkey; click it, press keys, done.</summary>
    internal sealed class HotkeyPicker : RoundButton
    {
        public bool Ctrl, Alt, Shift, Win;
        public Keys Key;
        public event EventHandler Started, Cancelled, Picked;

        readonly HotkeyCapture cap = new HotkeyCapture();
        readonly System.Windows.Forms.Timer timeout = new System.Windows.Forms.Timer { Interval = 10000 };
        BtnKind restKind;

        public HotkeyPicker() : base("")
        {
            restKind = Kind;
            cap.Preview += t => { Text = t; timeout.Stop(); timeout.Start(); };
            cap.Captured += (c, a, s, w, k) =>
            {
                EndCapture();
                SetCombo(c, a, s, w, k);
                if (Picked != null) Picked(this, EventArgs.Empty);
            };
            cap.Cancelled += () => Cancel();
            timeout.Tick += (s, e) => Cancel();
        }

        public bool Capturing { get { return cap.Active; } }
        public bool UsingHook { get { return cap.UsingHook; } }
        public string ComboText { get { return AppSettings.FormatHotkey(Ctrl, Alt, Shift, Win, Key); } }

        public void SetCombo(bool ctrl, bool alt, bool shift, bool win, Keys key)
        {
            Ctrl = ctrl; Alt = alt; Shift = shift; Win = win; Key = key;
            if (!Capturing) Text = ComboText;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Capturing) Cancel();
            else Begin();
        }

        public void Begin()
        {
            if (Capturing) return;
            restKind = Kind;
            Kind = BtnKind.Selected;
            Text = "Press keys…";
            if (Started != null) Started(this, EventArgs.Empty);
            cap.Start();
            timeout.Start();
        }

        public void Cancel()
        {
            if (!Capturing && Kind != BtnKind.Selected) return;
            EndCapture();
            Text = ComboText;
            if (Cancelled != null) Cancelled(this, EventArgs.Empty);
        }

        void EndCapture()
        {
            cap.Stop();
            timeout.Stop();
            Kind = restKind;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { cap.Dispose(); timeout.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
