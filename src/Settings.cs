using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DCClipper
{
    internal sealed class AppSettings
    {
        public int BufferSeconds = 30;
        public bool HkCtrl = true, HkAlt = true, HkShift = false, HkWin = false;
        public Keys HkKey = Keys.C;
        public string Target = "Discord";          // "Discord", "*" (everything) or a process name
        public string ClipsFolder;
        public string SoundsFolder;
        public bool PlayClipSound = true;
        public bool CloseToTray = true;
        public bool TrayHintShown;
        public int Mp3Bitrate = 192;
        public bool IncludeMic;
        public string MicDeviceId = "";  // "" = Windows default mic
        public bool CollapseTodo, CollapseDone;  // folded sections in the clip list

        // last-used effect settings
        public bool FxNormalize = true;
        public double FxGainDb;
        public int FxFadeInMs = 10;
        public int FxFadeOutMs = 60;
        public bool FxMono;
        public bool FxKeepPitch = true;

        /// <summary>Test hook: keep settings and clips in this folder instead of AppData/Documents.</summary>
        public static string ProfileDir;

        public static string AppDataDir
        {
            get
            {
                if (ProfileDir != null) return ProfileDir;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DC Clipper");
            }
        }

        static string FilePath { get { return Path.Combine(AppDataDir, "settings.ini"); } }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            string docs = ProfileDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DC Clipper");
            s.ClipsFolder = Path.Combine(docs, "Clips");
            s.SoundsFolder = Path.Combine(docs, "Soundboard Sounds");
            try
            {
                if (!File.Exists(FilePath)) return s;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                s.BufferSeconds = GetInt(d, "BufferSeconds", s.BufferSeconds, 5, AudioRing.MaxSeconds);
                s.HkCtrl = GetBool(d, "HkCtrl", s.HkCtrl);
                s.HkAlt = GetBool(d, "HkAlt", s.HkAlt);
                s.HkShift = GetBool(d, "HkShift", s.HkShift);
                s.HkWin = GetBool(d, "HkWin", s.HkWin);
                s.HkKey = (Keys)GetInt(d, "HkKey", (int)s.HkKey, 0, 0xFFFF);
                string v;
                if (d.TryGetValue("Target", out v) && v.Length > 0) s.Target = v;
                if (d.TryGetValue("ClipsFolder", out v) && v.Length > 0) s.ClipsFolder = v;
                if (d.TryGetValue("SoundsFolder", out v) && v.Length > 0) s.SoundsFolder = v;
                s.PlayClipSound = GetBool(d, "PlayClipSound", s.PlayClipSound);
                s.CloseToTray = GetBool(d, "CloseToTray", s.CloseToTray);
                s.TrayHintShown = GetBool(d, "TrayHintShown", s.TrayHintShown);
                s.Mp3Bitrate = GetInt(d, "Mp3Bitrate", s.Mp3Bitrate, 32, 320);
                s.IncludeMic = GetBool(d, "IncludeMic", s.IncludeMic);
                if (d.TryGetValue("MicDeviceId", out v)) s.MicDeviceId = v;
                s.CollapseTodo = GetBool(d, "CollapseTodo", s.CollapseTodo);
                s.CollapseDone = GetBool(d, "CollapseDone", s.CollapseDone);
                s.FxNormalize = GetBool(d, "FxNormalize", s.FxNormalize);
                s.FxGainDb = GetInt(d, "FxGainTenths", (int)(s.FxGainDb * 10), -200, 200) / 10.0;
                s.FxFadeInMs = GetInt(d, "FxFadeInMs", s.FxFadeInMs, 0, 2000);
                s.FxFadeOutMs = GetInt(d, "FxFadeOutMs", s.FxFadeOutMs, 0, 2000);
                s.FxMono = GetBool(d, "FxMono", s.FxMono);
                s.FxKeepPitch = GetBool(d, "FxKeepPitch", s.FxKeepPitch);
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppDataDir);
                var sb = new StringBuilder();
                Action<string, object> add = (k, val) => sb.Append(k).Append('=').Append(Convert.ToString(val, CultureInfo.InvariantCulture)).AppendLine();
                add("BufferSeconds", BufferSeconds);
                add("HkCtrl", HkCtrl); add("HkAlt", HkAlt); add("HkShift", HkShift); add("HkWin", HkWin);
                add("HkKey", (int)HkKey);
                add("Target", Target);
                add("ClipsFolder", ClipsFolder);
                add("SoundsFolder", SoundsFolder);
                add("PlayClipSound", PlayClipSound);
                add("CloseToTray", CloseToTray);
                add("TrayHintShown", TrayHintShown);
                add("Mp3Bitrate", Mp3Bitrate);
                add("IncludeMic", IncludeMic);
                add("MicDeviceId", MicDeviceId ?? "");
                add("CollapseTodo", CollapseTodo);
                add("CollapseDone", CollapseDone);
                add("FxNormalize", FxNormalize);
                add("FxGainTenths", (int)Math.Round(FxGainDb * 10));
                add("FxFadeInMs", FxFadeInMs);
                add("FxFadeOutMs", FxFadeOutMs);
                add("FxMono", FxMono);
                add("FxKeepPitch", FxKeepPitch);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        static int GetInt(Dictionary<string, string> d, string k, int def, int min, int max)
        {
            string v;
            int r;
            if (d.TryGetValue(k, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r))
                return Math.Max(min, Math.Min(max, r));
            return def;
        }

        static bool GetBool(Dictionary<string, string> d, string k, bool def)
        {
            string v;
            bool r;
            if (d.TryGetValue(k, out v) && bool.TryParse(v, out r)) return r;
            return def;
        }

        public uint HotkeyModifiers
        {
            get { return ModsFor(HkCtrl, HkAlt, HkShift, HkWin); }
        }

        public static uint ModsFor(bool ctrl, bool alt, bool shift, bool win)
        {
            uint m = 0x4000; // MOD_NOREPEAT
            if (alt) m |= 0x1;
            if (ctrl) m |= 0x2;
            if (shift) m |= 0x4;
            if (win) m |= 0x8;
            return m;
        }

        public string HotkeyText
        {
            get { return FormatHotkey(HkCtrl, HkAlt, HkShift, HkWin, HkKey); }
        }

        public static string FormatHotkey(bool ctrl, bool alt, bool shift, bool win, Keys key)
        {
            var sb = new StringBuilder();
            if (ctrl) sb.Append("Ctrl+");
            if (alt) sb.Append("Alt+");
            if (shift) sb.Append("Shift+");
            if (win) sb.Append("Win+");
            sb.Append(KeyName(key));
            return sb.ToString();
        }

        public static string KeyName(Keys k)
        {
            if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num" + (k - Keys.NumPad0);
            switch (k)
            {
                case Keys.Oemtilde: return "`";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.OemPipe: return "\\";
                case Keys.Next: return "PageDown";
                case Keys.Prior: return "PageUp";
            }
            return k.ToString();
        }

        // ---- start with Windows (HKCU Run key) ----
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "DC Clipper";

        public static bool StartWithWindows
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && k.GetValue(RunName) != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --minimized");
                        else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
                    }
                }
                catch { }
            }
        }
    }
}
