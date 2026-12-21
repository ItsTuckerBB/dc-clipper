using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DCClipper
{
    internal enum CaptureState { Stopped, Waiting, Capturing, Error }

    /// <summary>
    /// Rolling buffer of the last N seconds of 16-bit interleaved audio, plus a
    /// low-resolution peak history (100 per second) for the live view.
    /// </summary>
    internal sealed class AudioRing
    {
        public const int MaxSeconds = 120;
        public const int PeaksPerSecond = 100;

        readonly object sync = new object();
        public readonly int SampleRate;
        public readonly int Channels;

        short[] buf;
        int capFrames;
        int writeFrame;
        long totalFrames;
        short[] tmp = new short[48000 * 2];

        readonly int blockFrames;
        readonly float[] peaks = new float[MaxSeconds * PeaksPerSecond];
        int peakWrite;
        long peakCount;
        int blockFill;
        int blockMax;

        public AudioRing(int seconds, int rate, int channels)
        {
            SampleRate = rate;
            Channels = channels;
            blockFrames = rate / PeaksPerSecond;
            Resize(seconds);
        }

        public int CapacitySeconds { get { lock (sync) return capFrames / SampleRate; } }

        public double AvailableSeconds
        {
            get { lock (sync) return Math.Min(totalFrames, capFrames) / (double)SampleRate; }
        }

        public void Resize(int seconds)
        {
            if (seconds < 1) seconds = 1;
            if (seconds > MaxSeconds) seconds = MaxSeconds;
            lock (sync)
            {
                int newCap = seconds * SampleRate;
                if (newCap == capFrames) return;
                var nb = new short[newCap * Channels];
                int keep = 0;
                if (buf != null)
                {
                    int avail = (int)Math.Min(totalFrames, capFrames);
                    keep = Math.Min(avail, newCap);
                    if (keep > 0) CopyTail(nb, keep);
                }
                buf = nb;
                capFrames = newCap;
                writeFrame = keep % newCap;
                totalFrames = keep;
            }
        }

        public void Clear()
        {
            lock (sync)
            {
                Array.Clear(buf, 0, buf.Length);
                writeFrame = 0;
                totalFrames = 0;
                peakCount = 0;
                peakWrite = 0;
                blockFill = 0;
                blockMax = 0;
            }
        }

        // caller holds lock
        void CopyTail(short[] dest, int frames)
        {
            int start = writeFrame - frames;
            if (start < 0) start += capFrames;
            int first = Math.Min(frames, capFrames - start);
            Array.Copy(buf, start * Channels, dest, 0, first * Channels);
            if (first < frames)
                Array.Copy(buf, 0, dest, first * Channels, (frames - first) * Channels);
        }

        public void Write(IntPtr data, int frames)
        {
            int samples = frames * Channels;
            if (tmp.Length < samples) tmp = new short[samples];
            Marshal.Copy(data, tmp, 0, samples);
            Write(tmp, frames);
        }

        public void Write(short[] src, int frames)
        {
            lock (sync)
            {
                int skip = frames > capFrames ? frames - capFrames : 0;
                totalFrames += skip;
                int off = skip;
                int remaining = frames - skip;
                while (remaining > 0)
                {
                    int n = Math.Min(remaining, capFrames - writeFrame);
                    Array.Copy(src, off * Channels, buf, writeFrame * Channels, n * Channels);
                    writeFrame = (writeFrame + n) % capFrames;
                    off += n;
                    remaining -= n;
                    totalFrames += n;
                }
                AccumulatePeaks(src, frames);
            }
        }

        public void WriteSilence(int frames)
        {
            if (frames <= 0) return;
            lock (sync)
            {
                int skip = frames > capFrames ? frames - capFrames : 0;
                totalFrames += skip;
                int remaining = frames - skip;
                while (remaining > 0)
                {
                    int n = Math.Min(remaining, capFrames - writeFrame);
                    Array.Clear(buf, writeFrame * Channels, n * Channels);
                    writeFrame = (writeFrame + n) % capFrames;
                    remaining -= n;
                    totalFrames += n;
                }
                AccumulatePeaks(null, Math.Min(frames, MaxSeconds * SampleRate));
            }
        }

        void AccumulatePeaks(short[] src, int frames)
        {
            int ch = Channels;
            for (int f = 0; f < frames; f++)
            {
                if (src != null)
                {
                    int baseIdx = f * ch;
                    for (int c = 0; c < ch; c++)
                    {
                        int v = src[baseIdx + c];
                        if (v < 0) v = -v;
                        if (v > blockMax) blockMax = v;
                    }
                }
                if (++blockFill >= blockFrames)
                {
                    peaks[peakWrite] = blockMax / 32768f;
                    peakWrite = (peakWrite + 1) % peaks.Length;
                    peakCount++;
                    blockFill = 0;
                    blockMax = 0;
                }
            }
        }

        /// <summary>Copies up to <paramref name="count"/> newest peaks so dest[count-1] is the newest. Returns how many are valid.</summary>
        public int CopyPeaks(float[] dest, int count)
        {
            lock (sync)
            {
                long validL = Math.Min(Math.Min(peakCount, peaks.Length), Math.Min(totalFrames, capFrames) / blockFrames);
                int n = (int)Math.Min(count, validL);
                for (int i = 0; i < n; i++)
                {
                    int idx = peakWrite - 1 - i;
                    if (idx < 0) idx += peaks.Length;
                    dest[count - 1 - i] = peaks[idx];
                }
                return n;
            }
        }

        /// <summary>Returns the most recent <paramref name="seconds"/> of audio (or whatever is available).</summary>
        public short[] Snapshot(int seconds)
        {
            lock (sync)
            {
                int avail = (int)Math.Min(totalFrames, capFrames);
                int frames = (int)Math.Min(avail, (long)seconds * SampleRate);
                var res = new short[frames * Channels];
                if (frames > 0) CopyTail(res, frames);
                return res;
            }
        }
    }

    /// <summary>
    /// Captures one app's audio (and its child processes) using Windows' per-process
    /// loopback, or everything except this app. Audio-only, ~no CPU.
    /// </summary>
    internal sealed class CaptureEngine : IDisposable
    {
        public const int SampleRate = 48000;
        public const int Channels = 2;
        public const string EverythingTarget = "*";

        public readonly AudioRing Ring;

        readonly object cfgLock = new object();
        string target = "Discord";
        string[] targetNames = ExpandNames("Discord");
        int forcedPid;
        volatile bool stopping;
        volatile int generation;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Thread thread;

        public volatile CaptureState State = CaptureState.Stopped;
        public volatile string StatusText = "Starting…";
        public volatile int Pid;

        // stats (used by the self-test)
        public readonly PumpStats Stats = new PumpStats();

        public CaptureEngine(int bufferSeconds)
        {
            Ring = new AudioRing(bufferSeconds, SampleRate, Channels);
        }

        public static bool IsEverything(string t)
        {
            return t == EverythingTarget;
        }

        public static string DisplayName(string t)
        {
            if (IsEverything(t)) return "all PC audio";
            return string.IsNullOrWhiteSpace(t) ? "Discord" : t.Trim();
        }

        static string[] ExpandNames(string app)
        {
            app = (app ?? "").Trim();
            if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app.Substring(0, app.Length - 4);
            if (app.Length == 0 || app.Equals("Discord", StringComparison.OrdinalIgnoreCase))
                return new[] { "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment" };
            return new[] { app };
        }

        /// <summary>"Discord", any process name, or "*" for everything except this app.</summary>
        public void SetTarget(string appName)
        {
            lock (cfgLock)
            {
                target = string.IsNullOrWhiteSpace(appName) ? "Discord" : appName.Trim();
                targetNames = IsEverything(target) ? null : ExpandNames(target);
            }
            generation++;
            wake.Set();
        }

        public string Target { get { lock (cfgLock) return target; } }

        /// <summary>Test hook: capture exactly this process id.</summary>
        public void SetForcedPid(int pid)
        {
            forcedPid = pid;
            generation++;
            wake.Set();
        }

        public void Start()
        {
            if (thread != null) return;
            thread = new Thread(Run) { IsBackground = true, Name = "DC Clipper capture" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            if (thread != null) thread.Join(3000);
        }

        void SetStatus(CaptureState s, string text, int pid)
        {
            State = s;
            StatusText = text;
            Pid = pid;
        }

        void Run()
        {
            while (!stopping)
            {
                int gen = generation;
                string tgt;
                string[] names;
                lock (cfgLock) { tgt = target; names = targetNames; }

                int pid;
                bool exclude = false;
                string label;
                if (forcedPid > 0)
                {
                    pid = forcedPid;
                    label = "process " + pid;
                }
                else if (IsEverything(tgt))
                {
                    pid = Process.GetCurrentProcess().Id;
                    exclude = true;
                    label = "all PC audio";
                }
                else
                {
                    string found;
                    pid = Native.FindRootProcess(names, out found);
                    label = found ?? DisplayName(tgt);
                }

                if (pid <= 0)
                {
                    SetStatus(CaptureState.Waiting, DisplayName(tgt) + " isn't running — waiting for it to start…", 0);
                    wake.WaitOne(2000);
                    continue;
                }

                var started = Stopwatch.StartNew();
                string err = RunSession(pid, exclude, label, gen);
                if (err != null && !stopping)
                {
                    SetStatus(CaptureState.Error, err, pid);
                    wake.WaitOne(4000);
                }
                else if (!stopping && gen == generation && started.ElapsedMilliseconds < 1000)
                {
                    // target vanished right away (e.g. app closing) — don't spin
                    wake.WaitOne(1000);
                }
            }
            SetStatus(CaptureState.Stopped, "Stopped", 0);
        }

        static IAudioClient Activate(int pid, bool exclude, out string error)
        {
            error = null;
            var p = new AudioClientActivationParams
            {
                ActivationType = 1,
                TargetProcessId = (uint)pid,
                ProcessLoopbackMode = exclude ? 1 : 0
            };
            int pSize = Marshal.SizeOf(typeof(AudioClientActivationParams));
            IntPtr pParams = Marshal.AllocHGlobal(pSize);
            IntPtr pPv = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(PropVariantBlob)));
            IActivateAudioInterfaceAsyncOperation op = null;
            try
            {
                Marshal.StructureToPtr(p, pParams, false);
                var pv = new PropVariantBlob { vt = 65 /* VT_BLOB */, cbSize = (uint)pSize, pBlobData = pParams };
                Marshal.StructureToPtr(pv, pPv, false);

                var handler = new ActivationHandler();
                Native.ActivateAudioInterfaceAsync(Native.VirtualProcessLoopback, Native.IID_IAudioClient, pPv, handler, out op);
                if (!handler.Done.WaitOne(8000))
                {
                    error = "Windows didn't respond when starting audio capture.";
                    return null;
                }
                if (handler.Result < 0 || handler.Interface == null)
                {
                    error = DescribeActivationError(handler.Result);
                    return null;
                }
                return (IAudioClient)handler.Interface;
            }
            catch (Exception ex)
            {
                error = DescribeActivationError(ex.HResult) + " (" + ex.Message + ")";
                return null;
            }
            finally
            {
                if (op != null) Marshal.ReleaseComObject(op);
                Marshal.FreeHGlobal(pPv);
                Marshal.FreeHGlobal(pParams);
            }
        }

        static string DescribeActivationError(int hr)
        {
            uint u = unchecked((uint)hr);
            if (u == 0x80070057 || u == 0x80004001 || u == 0x80070032)
                return "This version of Windows can't capture a single app's audio (needs Windows 10 2004 or newer).";
            return "Couldn't start audio capture (error 0x" + u.ToString("X8") + ").";
        }

        string RunSession(int pid, bool exclude, string label, int gen)
        {
            IAudioClient client = null;
            Process proc = null;
            try
            {
                if (!exclude)
                {
                    try { proc = Process.GetProcessById(pid); }
                    catch { return null; } // vanished between finding and opening it
                }

                string err;
                client = Activate(pid, exclude, out err);
                if (client == null) return err;

                var sw = Stopwatch.StartNew();
                double lastAliveCheck = 0;
                return Pump(client, Ring, Native.AUDCLNT_STREAMFLAGS_LOOPBACK, () =>
                {
                    if (stopping || gen != generation) return false;
                    double now = sw.Elapsed.TotalSeconds;
                    if (proc != null && now - lastAliveCheck > 1.0)
                    {
                        lastAliveCheck = now;
                        bool exited;
                        try { proc.Refresh(); exited = proc.HasExited; } catch { exited = false; }
                        if (exited) return false; // supervisor will look for it again
                    }
                    return true;
                }, () => SetStatus(CaptureState.Capturing, exclude ? "Recording all PC audio" : "Recording " + label, pid), Stats);
            }
            catch (Exception ex)
            {
                return "Capture failed: " + ex.Message;
            }
            finally
            {
                if (client != null) Marshal.ReleaseComObject(client);
                if (proc != null) proc.Dispose();
            }
        }

        internal static string Hr(int hr)
        {
            uint u = unchecked((uint)hr);
            switch (u)
            {
                case 0x80070005: return "Windows blocked access (check Settings › Privacy › Microphone › \"Let desktop apps access your microphone\").";
                case 0x88890004: return "The device was unplugged or disabled.";
                case 0x8889000A: return "Another app is using the device in exclusive mode.";
            }
            return "error 0x" + u.ToString("X8");
        }

        /// <summary>
        /// Initializes an audio client for 48 kHz 16-bit stereo and copies everything it captures into
        /// <paramref name="ring"/> until <paramref name="keepGoing"/> says stop. Returns null or an error.
        /// </summary>
        internal static string Pump(IAudioClient client, AudioRing ring, uint extraFlags, Func<bool> keepGoing, Action onStarted, PumpStats stats)
        {
            IAudioCaptureClient capture = null;
            AutoResetEvent evt = null;
            try
            {
                var fmt = WaveFormatEx.Pcm16(ring.SampleRate, ring.Channels);
                uint flags = extraFlags | Native.AUDCLNT_STREAMFLAGS_EVENTCALLBACK |
                             Native.AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | Native.AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
                int hr = client.Initialize(0, flags, 2000000 /* 200 ms */, 0, ref fmt, IntPtr.Zero);
                if (hr < 0) return "Couldn't set up audio capture: " + Hr(hr);

                evt = new AutoResetEvent(false);
                hr = client.SetEventHandle(evt.SafeWaitHandle.DangerousGetHandle());
                if (hr < 0) return "Couldn't set up audio events: " + Hr(hr);

                Guid iid = Native.IID_IAudioCaptureClient;
                object svc;
                hr = client.GetService(ref iid, out svc);
                if (hr < 0 || svc == null) return "Couldn't get the capture client: " + Hr(hr);
                capture = (IAudioCaptureClient)svc;

                hr = client.Start();
                if (hr < 0) return "Couldn't start capture: " + Hr(hr);
                onStarted();

                var sw = Stopwatch.StartNew();
                double lastActivity = 0, lastPacket = -1;
                while (keepGoing())
                {
                    evt.WaitOne(15);
                    bool got = false;
                    while (true)
                    {
                        uint packet;
                        hr = capture.GetNextPacketSize(out packet);
                        if (hr < 0) return "Audio capture stopped: " + Hr(hr);
                        if (packet == 0) break;

                        IntPtr data;
                        uint frames, bflags;
                        ulong devPos, qpc;
                        hr = capture.GetBuffer(out data, out frames, out bflags, out devPos, out qpc);
                        if (hr < 0) return "Audio capture stopped: " + Hr(hr);
                        if (frames > 0)
                        {
                            if ((bflags & Native.AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == IntPtr.Zero)
                            {
                                ring.WriteSilence((int)frames);
                                stats.SilentPackets++;
                            }
                            else
                            {
                                ring.Write(data, (int)frames);
                            }
                            stats.Packets++;
                            got = true;
                        }
                        capture.ReleaseBuffer(frames);
                    }

                    double now = sw.Elapsed.TotalSeconds;
                    if (got)
                    {
                        if (lastPacket >= 0) stats.MaxPacketGapMs = Math.Max(stats.MaxPacketGapMs, (now - lastPacket) * 1000);
                        lastPacket = now;
                        lastActivity = now;
                    }
                    else if (now - lastActivity > 0.12)
                    {
                        // Nothing is playing: Windows sends no packets, so keep the timeline
                        // moving with silence (otherwise a clip would glue old audio to new).
                        int fill = (int)((now - lastActivity) * ring.SampleRate);
                        ring.WriteSilence(fill);
                        stats.FilledFrames += fill;
                        lastActivity = now;
                        lastPacket = -1;
                    }
                }
                client.Stop();
                return null;
            }
            finally
            {
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (evt != null) evt.Dispose();
            }
        }
    }

    internal sealed class PumpStats
    {
        public long Packets;
        public long SilentPackets;
        public long FilledFrames;
        public double MaxPacketGapMs;
    }

    /// <summary>Records your microphone into its own rolling buffer (only while enabled).</summary>
    internal sealed class MicEngine : IDisposable
    {
        public readonly AudioRing Ring;
        public readonly PumpStats Stats = new PumpStats();

        readonly object cfgLock = new object();
        bool enabled;
        string deviceId = "";
        volatile bool stopping;
        volatile int generation;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Thread thread;

        public volatile CaptureState State = CaptureState.Stopped;
        public volatile string StatusText = "Mic off";
        public volatile string DeviceName = "";

        public MicEngine(int bufferSeconds)
        {
            Ring = new AudioRing(bufferSeconds, CaptureEngine.SampleRate, CaptureEngine.Channels);
        }

        public bool Enabled { get { lock (cfgLock) return enabled; } }

        /// <summary>Turn the mic on/off and pick a device ("" = Windows default).</summary>
        public void Configure(bool on, string device)
        {
            lock (cfgLock)
            {
                enabled = on;
                deviceId = device ?? "";
            }
            generation++;
            wake.Set();
        }

        public void Start()
        {
            if (thread != null) return;
            thread = new Thread(Run) { IsBackground = true, Name = "DC Clipper mic" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            if (thread != null) thread.Join(3000);
        }

        void Run()
        {
            while (!stopping)
            {
                int gen = generation;
                bool on;
                string id;
                lock (cfgLock) { on = enabled; id = deviceId; }
                if (!on)
                {
                    State = CaptureState.Stopped;
                    StatusText = "Mic off";
                    Ring.Clear(); // don't keep old mic audio around while it's off
                    wake.WaitOne();
                    continue;
                }
                string err = RunSession(id, gen);
                if (err != null && !stopping && gen == generation)
                {
                    State = CaptureState.Error;
                    StatusText = err;
                    wake.WaitOne(3000);
                }
            }
            State = CaptureState.Stopped;
        }

        string RunSession(string id, int gen)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            IAudioClient client = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                bool useDefault = string.IsNullOrEmpty(id);
                int hr = useDefault ? en.GetDefaultAudioEndpoint(1, 0, out dev) : en.GetDevice(id, out dev);
                if (hr < 0 || dev == null) return useDefault ? "No microphone found." : "That microphone isn't connected.";
                int state;
                if (dev.GetState(out state) >= 0 && state != 1) return "That microphone isn't connected.";
                string actualId;
                dev.GetId(out actualId);
                DeviceName = Native.FriendlyName(dev);

                Guid iid = Native.IID_IAudioClient;
                object o;
                hr = dev.Activate(ref iid, 0x17, IntPtr.Zero, out o);
                if (hr < 0 || o == null) return "Couldn't open the mic: " + CaptureEngine.Hr(hr);
                client = (IAudioClient)o;

                var sw = Stopwatch.StartNew();
                double lastCheck = 0;
                return CaptureEngine.Pump(client, Ring, 0, () =>
                {
                    if (stopping || gen != generation) return false;
                    if (useDefault && sw.Elapsed.TotalSeconds - lastCheck > 3)
                    {
                        // follow Windows if you switch your default mic
                        lastCheck = sw.Elapsed.TotalSeconds;
                        IMMDevice d2;
                        if (en.GetDefaultAudioEndpoint(1, 0, out d2) >= 0 && d2 != null)
                        {
                            string id2;
                            d2.GetId(out id2);
                            Marshal.ReleaseComObject(d2);
                            if (id2 != actualId) return false;
                        }
                    }
                    return true;
                }, () =>
                {
                    State = CaptureState.Capturing;
                    StatusText = "Mic: " + DeviceName;
                }, Stats);
            }
            catch (Exception ex)
            {
                return "Mic error: " + ex.Message;
            }
            finally
            {
                if (client != null) Marshal.ReleaseComObject(client);
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        /// <summary>Active microphones as (id, name).</summary>
        public static List<KeyValuePair<string, string>> ListDevices()
        {
            var res = new List<KeyValuePair<string, string>>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection col = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                if (en.EnumAudioEndpoints(1, 1, out col) < 0 || col == null) return res;
                int n;
                col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d;
                    if (col.Item(i, out d) < 0 || d == null) continue;
                    string id;
                    d.GetId(out id);
                    res.Add(new KeyValuePair<string, string>(id, Native.FriendlyName(d)));
                    Marshal.ReleaseComObject(d);
                }
            }
            catch { }
            finally
            {
                if (col != null) Marshal.ReleaseComObject(col);
                if (en != null) Marshal.ReleaseComObject(en);
            }
            return res;
        }
    }
}
