// Console self-test for the capture engine and MP3 encoder (developer tool, not part of the app).
// Build it from the repo folder with the same compiler build.ps1 finds, for example:
//   csc /langversion:9 /target:exe /out:obj\SelfTest.exe src\Native.cs src\Capture.cs src\Audio.cs src\Mp3Encoder.cs tests\SelfTest.cs
// Run: obj\SelfTest.exe <output folder>
// It plays a quiet test tone and checks it is captured; mic levels are checked in memory only, nothing is saved.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace DCClipper
{
    internal static class SelfTest
    {
        [MTAThread]
        static int Main(string[] args)
        {
            if (args.Length >= 1 && args[0] == "tone")
            {
                double secs = double.Parse(args[1]);
                int rate = 48000;
                int n = (int)(rate * secs);
                var pcm = new short[n * 2];
                for (int i = 0; i < n; i++)
                {
                    double env = Math.Min(1.0, Math.Min(i, n - i) / (rate * 0.02));
                    short v = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 0.06 * 32767 * env);
                    pcm[i * 2] = v;
                    pcm[i * 2 + 1] = v;
                }
                using (var p = new WavePlayer())
                {
                    p.Play(pcm, 2, rate, false);
                    while (p.IsPlaying) Thread.Sleep(20);
                }
                return 0;
            }
            if (args.Length >= 1 && args[0] == "idle")
            {
                Thread.Sleep((int)(double.Parse(args[1]) * 1000));
                return 0;
            }

            string outDir = args.Length > 0 ? args[0] : ".";
            string self = Process.GetCurrentProcess().MainModule.FileName;
            var idle = Process.Start(new ProcessStartInfo(self, "idle 6") { UseShellExecute = false, CreateNoWindow = true });
            var tone = Process.Start(new ProcessStartInfo(self, "tone 3") { UseShellExecute = false, CreateNoWindow = true });

            var eTone = new CaptureEngine(10);
            eTone.SetForcedPid(tone.Id);
            var eIdle = new CaptureEngine(10);
            eIdle.SetForcedPid(idle.Id);
            var eAll = new CaptureEngine(10);
            eAll.SetTarget(CaptureEngine.EverythingTarget);
            var eDiscord = new CaptureEngine(10);
            eDiscord.SetTarget("Discord");

            eTone.Start(); eIdle.Start(); eAll.Start(); eDiscord.Start();
            Thread.Sleep(5000);

            Report("tone process   ", eTone, true, outDir);
            Report("idle process   ", eIdle, false, null);
            Report("everything     ", eAll, false, null);
            Console.WriteLine("discord mode   : state=" + eDiscord.State + " pid=" + eDiscord.Pid + " status=\"" + eDiscord.StatusText + "\"");

            eTone.Dispose(); eIdle.Dispose(); eAll.Dispose(); eDiscord.Dispose();

            foreach (var m in MicEngine.ListDevices()) Console.WriteLine("mic device   : " + m.Value);
            var mic = new MicEngine(10);
            mic.Configure(true, "");
            mic.Start();
            Thread.Sleep(2500);
            var mpcm = mic.Ring.Snapshot(10);
            int mpeak = 0;
            foreach (var v in mpcm) mpeak = Math.Max(mpeak, Math.Abs((int)v));
            Console.WriteLine("mic          : state=" + mic.State + " status=\"" + mic.StatusText + "\" buffered=" + (mpcm.Length / 2 / 48000.0).ToString("0.00") + "s packets=" + mic.Stats.Packets + " peak=" + (mpeak / 32768.0).ToString("0.000") + " (in memory only)");
            mic.Configure(false, "");
            Thread.Sleep(300);
            Console.WriteLine("mic off      : state=" + mic.State + " buffered after off=" + mic.Ring.AvailableSeconds.ToString("0.00") + "s");
            mic.Dispose();
            try { idle.Kill(); } catch { }

            // MP3 encode test
            try
            {
                string wav = Path.Combine(outDir, "tone_capture.wav");
                int ch, rate;
                var pcm = Wav.Read(wav, out ch, out rate);
                var fx = new FxOptions { Normalize = true, FadeInMs = 10, FadeOutMs = 50 };
                int outCh;
                var cut = AudioFx.Render(pcm, ch, rate, 0, Math.Min(pcm.Length / ch, rate * 5), fx, out outCh);
                string mp3 = Path.Combine(outDir, "tone_capture.mp3");
                var sw = Stopwatch.StartNew();
                Mp3Encoder.Encode(cut, outCh, rate, 192, mp3);
                var bytes = File.ReadAllBytes(mp3);
                Console.WriteLine("mp3            : " + bytes.Length + " bytes in " + sw.ElapsedMilliseconds + " ms, header " + BitConverter.ToString(bytes, 0, 4));
                string mp3m = Path.Combine(outDir, "tone_capture_mono.mp3");
                var mono = AudioFx.Render(pcm, ch, rate, 0, Math.Min(pcm.Length / ch, rate * 5), new FxOptions { Mono = true }, out outCh);
                Mp3Encoder.Encode(mono, outCh, rate, 128, mp3m);
                Console.WriteLine("mp3 mono       : " + new FileInfo(mp3m).Length + " bytes");
            }
            catch (Exception ex)
            {
                Console.WriteLine("mp3            : FAILED " + ex);
            }
            return 0;
        }

        static void Report(string label, CaptureEngine e, bool save, string outDir)
        {
            var pcm = e.Ring.Snapshot(10);
            int frames = pcm.Length / 2;
            int peak = 0;
            int crossings = 0;
            long loudFrames = 0;
            for (int i = 0; i < frames; i++)
            {
                int v = Math.Abs((int)pcm[i * 2]);
                if (v > peak) peak = v;
                if (v > 500) loudFrames++;
                if (i > 0 && (pcm[(i - 1) * 2] < 0) != (pcm[i * 2] < 0) && v > 200) crossings++;
            }
            double loudSecs = loudFrames / 48000.0;
            Console.WriteLine(label + ": state=" + e.State + " buffered=" + (frames / 48000.0).ToString("0.00") + "s packets=" + e.Stats.Packets +
                " silentPackets=" + e.Stats.SilentPackets + " filled=" + (e.Stats.FilledFrames / 48000.0).ToString("0.00") + "s maxGap=" + e.Stats.MaxPacketGapMs.ToString("0") +
                "ms peak=" + (peak / 32768.0).ToString("0.000") + " status=\"" + e.StatusText + "\"");
            if (save && frames > 0)
            {
                Wav.Write(Path.Combine(outDir, "tone_capture.wav"), pcm, 2, 48000);
                Console.WriteLine("                 approx tone freq from zero crossings: " + (crossings / 2.0 / Math.Max(0.001, loudSecs)).ToString("0") + " Hz over " + loudSecs.ToString("0.00") + "s of sound");
            }
        }
    }
}
