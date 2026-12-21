using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("DC Clipper")]
[assembly: AssemblyProduct("DC Clipper")]
[assembly: AssemblyDescription("Keeps the last few seconds of Discord audio so you can clip them into soundboard sounds.")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace DCClipper
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // build helper: write the app icon
            if (args.Length >= 2 && args[0] == "--write-icon")
            {
                using (var fs = File.Create(args[1])) AppIcon.WriteIco(fs, new[] { 16, 20, 24, 32, 40, 48, 64, 256 });
                return 0;
            }

            bool minimized = false;
            string screenshot = null;
            bool demo = false, shotFit = false;
            string autotest = null, hotkeytest = null, listtest = null, speedtest = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) minimized = true;
                else if (a == "--profile" && i + 1 < args.Length) AppSettings.ProfileDir = args[++i];
                else if (a == "--screenshot" && i + 1 < args.Length) screenshot = args[++i];
                else if (a == "--demo") demo = true;
                else if (a == "--fit") shotFit = true;
                else if (a == "--autotest" && i + 1 < args.Length) autotest = args[++i];
                else if (a == "--hotkeytest" && i + 1 < args.Length) hotkeytest = args[++i];
                else if (a == "--listtest" && i + 1 < args.Length) listtest = args[++i];
                else if (a == "--speedtest" && i + 1 < args.Length) speedtest = args[++i];
            }

            string instanceName = AppSettings.ProfileDir == null ? "DCClipper.SingleInstance.v1" : "DCClipper.Test." + AppSettings.ProfileDir.GetHashCode();
            bool created;
            using (var mutex = new Mutex(true, instanceName, out created))
            {
                if (!created)
                {
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(instanceName + ".Show")) ev.Set();
                    }
                    catch { }
                    return 0;
                }

                Native.TrySetDpiAware();
                Theme.Init();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) =>
                {
                    LogCrash(e.Exception);
                    MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "DC Clipper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception);

                if (demo) WriteDemoClip();

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".Show"))
                {
                    var form = new MainForm(minimized, showEvent);
                    if (screenshot != null) ScheduleScreenshot(form, screenshot, shotFit);
                    if (autotest != null && AppSettings.ProfileDir != null) form.RunAutoTest(autotest);
                    if (hotkeytest != null && AppSettings.ProfileDir != null) form.RunHotkeyTest(hotkeytest);
                    if (listtest != null && AppSettings.ProfileDir != null) form.RunListTest(listtest);
                    if (speedtest != null && AppSettings.ProfileDir != null) form.RunSpeedTest(speedtest);
                    Application.Run(form);
                }
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        static void LogCrash(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.AppDataDir);
                File.AppendAllText(Path.Combine(AppSettings.AppDataDir, "crash.log"), DateTime.Now + "\r\n" + ex + "\r\n\r\n");
            }
            catch { }
        }

        // ---------------- test hooks (only used with --profile) ----------------

        static void WriteDemoClip()
        {
            var cfg = AppSettings.Load();
            Directory.CreateDirectory(cfg.ClipsFolder);
            string path = Path.Combine(cfg.ClipsFolder, "Clip 2026-12-19 21.14.07.wav");
            if (File.Exists(path)) return;
            int rate = 48000, n = rate * 30;
            var pcm = new short[n * 2];
            var rnd = new Random(7);
            double[] starts = { 2.1, 6.8, 11.0, 17.4, 21.2, 23.9, 26.5 };
            double[] lens = { 1.6, 2.4, 1.1, 2.9, 1.4, 1.8, 2.2 };
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double env = 0;
                for (int k = 0; k < starts.Length; k++)
                {
                    double x = (t - starts[k]) / lens[k];
                    if (x > 0 && x < 1) env = Math.Max(env, Math.Sin(Math.PI * x) * (0.55 + 0.45 * Math.Sin(t * 23 + k)) * (0.35 + 0.1 * k));
                }
                double voice = Math.Sin(2 * Math.PI * (140 + 30 * Math.Sin(t * 3)) * t) * 0.6 + (rnd.NextDouble() * 2 - 1) * 0.4;
                short v = (short)(voice * env * 0.8 * 32767);
                pcm[i * 2] = v;
                pcm[i * 2 + 1] = v;
            }
            Wav.Write(path, pcm, 2, rate);

            // fake "your mic" track: a couple of replies between the other bursts
            var micPcm = new short[n * 2];
            double[] ms = { 4.4, 9.0, 13.3, 19.0 };
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate, env = 0;
                foreach (double s in ms)
                {
                    double x = (t - s) / 1.5;
                    if (x > 0 && x < 1) env = Math.Max(env, Math.Sin(Math.PI * x) * 0.3);
                }
                short v = (short)((Math.Sin(2 * Math.PI * 190 * t) * 0.5 + (rnd.NextDouble() * 2 - 1) * 0.5) * env * 32767);
                micPcm[i * 2] = v;
                micPcm[i * 2 + 1] = v;
            }
            Wav.Write(ClipItem.MicPathFor(path), micPcm, 2, rate);
        }

        static void ScheduleScreenshot(MainForm form, string path, bool fit)
        {
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            int step = 0;
            t.Tick += (s, e) =>
            {
                step++;
                if (step == 1)
                {
                    form.TopMost = true;
                    form.Activate();
                    if (fit) { form.TestSelect(17.2, 22.5); form.TestFit(); }
                    else form.TestSelect(17.2, 20.5);
                    t.Interval = 700;
                    return;
                }
                t.Stop();
                SaveWindowShot(form, path);
                form.ForceExit();
            };
            t.Start();
        }

        /// <summary>Renders just this window (not the screen), so nothing behind or on top of it ends up in the image.</summary>
        internal static void SaveWindowShot(Form form, string path)
        {
            {
                var r = form.Bounds;
                using (var full = new Bitmap(r.Width, r.Height))
                {
                    using (var g = Graphics.FromImage(full))
                    {
                        IntPtr hdc = g.GetHdc();
                        try { PrintWindow(form.Handle, hdc, 2 /* PW_RENDERFULLCONTENT */); }
                        finally { g.ReleaseHdc(hdc); }
                    }
                    // crop off the invisible resize borders
                    var crop = new Rectangle(0, 0, r.Width, r.Height);
                    RECT f;
                    if (DwmGetWindowAttribute(form.Handle, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out f, Marshal.SizeOf(typeof(RECT))) == 0)
                        crop = Rectangle.Intersect(crop, new Rectangle(f.L - r.X, f.T - r.Y, f.R - f.L, f.B - f.T));
                    using (var bmp = full.Clone(crop, full.PixelFormat)) bmp.Save(path, ImageFormat.Png);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
    }
}
