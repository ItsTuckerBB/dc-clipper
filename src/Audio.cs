using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DCClipper
{
    internal static class Wav
    {
        static void WriteHeader(BinaryWriter w, int channels, int rate, int dataBytes)
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + dataBytes);
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)channels);
            w.Write(rate);
            w.Write(rate * channels * 2);
            w.Write((short)(channels * 2));
            w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(dataBytes);
        }

        public static void Write(string path, short[] samples, int channels, int rate)
        {
            int dataBytes = samples.Length * 2;
            var bytes = new byte[dataBytes];
            Buffer.BlockCopy(samples, 0, bytes, 0, dataBytes);
            string tmp = path + ".part";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                WriteHeader(w, channels, rate, dataBytes);
                w.Write(bytes);
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        static bool FindChunks(BinaryReader r, out int fmtTag, out int channels, out int rate, out int bits, out long dataPos, out int dataLen)
        {
            fmtTag = channels = rate = bits = dataLen = 0;
            dataPos = -1;
            var s = r.BaseStream;
            if (s.Length < 12) return false;
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF") return false;
            r.ReadInt32();
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE") return false;
            bool haveFmt = false;
            while (s.Position + 8 <= s.Length)
            {
                string id = Encoding.ASCII.GetString(r.ReadBytes(4));
                int len = r.ReadInt32();
                long next = s.Position + len + (len & 1);
                if (id == "fmt ")
                {
                    fmtTag = r.ReadUInt16();
                    channels = r.ReadUInt16();
                    rate = r.ReadInt32();
                    r.ReadInt32();
                    r.ReadUInt16();
                    bits = r.ReadUInt16();
                    if (fmtTag == 0xFFFE && len >= 40)
                    {
                        r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32();
                        fmtTag = r.ReadUInt16(); // first two bytes of the sub-format GUID
                    }
                    haveFmt = true;
                }
                else if (id == "data")
                {
                    dataPos = s.Position;
                    dataLen = (int)Math.Min(len, s.Length - s.Position);
                    if (haveFmt) return true;
                }
                if (next > s.Length) break;
                s.Position = next;
            }
            return haveFmt && dataPos >= 0;
        }

        public static bool TryReadInfo(string path, out int channels, out int rate, out long frames)
        {
            channels = rate = 0;
            frames = 0;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new BinaryReader(fs))
                {
                    int tag, bits, len;
                    long pos;
                    if (!FindChunks(r, out tag, out channels, out rate, out bits, out pos, out len)) return false;
                    if (channels <= 0 || bits <= 0) return false;
                    frames = len / (channels * (bits / 8));
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>Reads PCM 16/24-bit or 32-bit float WAV into 16-bit samples.</summary>
        public static short[] Read(string path, out int channels, out int rate)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var r = new BinaryReader(fs))
            {
                int tag, bits, len;
                long pos;
                if (!FindChunks(r, out tag, out channels, out rate, out bits, out pos, out len))
                    throw new InvalidDataException("Not a WAV file.");
                fs.Position = pos;
                byte[] data = r.ReadBytes(len);
                if (tag == 1 && bits == 16)
                {
                    var res = new short[data.Length / 2];
                    Buffer.BlockCopy(data, 0, res, 0, res.Length * 2);
                    return res;
                }
                if (tag == 1 && bits == 24)
                {
                    var res = new short[data.Length / 3];
                    for (int i = 0; i < res.Length; i++) res[i] = (short)(data[i * 3 + 1] | (data[i * 3 + 2] << 8));
                    return res;
                }
                if (tag == 3 && bits == 32)
                {
                    var res = new short[data.Length / 4];
                    for (int i = 0; i < res.Length; i++)
                    {
                        float f = BitConverter.ToSingle(data, i * 4);
                        res[i] = AudioFx.ToShort(f);
                    }
                    return res;
                }
                throw new InvalidDataException("Unsupported WAV format (" + bits + "-bit, tag " + tag + ").");
            }
        }
    }

    internal sealed class FxOptions
    {
        public double GainDb;
        public bool Normalize;
        public int FadeInMs;
        public int FadeOutMs;
        public bool Mono;
        /// <summary>Playback speed: 1 = normal, 1.06 = 6% faster (and 6% shorter).</summary>
        public double Speed = 1.0;
        /// <summary>When speeding up, stretch time so voices keep their pitch (otherwise it's tape-style: faster = higher).</summary>
        public bool KeepPitch = true;
    }

    internal static class AudioFx
    {
        public static short ToShort(float f)
        {
            float v = f * 32767f;
            if (v > 32767f) return 32767;
            if (v < -32768f) return -32768;
            return (short)Math.Round(v);
        }

        /// <summary>How many frames <see cref="Render"/> returns for <paramref name="frames"/> input frames at this speed.</summary>
        public static long OutputFrames(long frames, double speed)
        {
            return Math.Abs(speed - 1.0) < 1e-6 ? frames : (long)Math.Round(frames / speed);
        }

        /// <summary>Cuts [start,end) frames and applies speed / volume / normalize / fades / mono.</summary>
        public static short[] Render(short[] src, int ch, int rate, long start, long end, FxOptions o, out int outCh)
        {
            if (start < 0) start = 0;
            long total = src.Length / ch;
            if (end > total) end = total;
            int frames = (int)Math.Max(0, end - start);
            outCh = o.Mono ? 1 : ch;
            var f = new float[frames * outCh];
            for (int i = 0; i < frames; i++)
            {
                int si = (int)((start + i) * ch);
                if (o.Mono)
                {
                    float sum = 0;
                    for (int c = 0; c < ch; c++) sum += src[si + c];
                    f[i] = sum / ch / 32768f;
                }
                else
                {
                    for (int c = 0; c < ch; c++) f[i * ch + c] = src[si + c] / 32768f;
                }
            }

            if (Math.Abs(o.Speed - 1.0) > 1e-6 && frames > 0)
            {
                f = ChangeSpeed(f, outCh, rate, o.Speed, o.KeepPitch);
                frames = f.Length / outCh;
            }
            float peak = 0f;
            foreach (float v in f) { float a = Math.Abs(v); if (a > peak) peak = a; }

            float gain;
            if (o.Normalize) gain = peak > 1e-5f ? 0.891f / peak : 1f; // -1 dBFS
            else gain = (float)Math.Pow(10, o.GainDb / 20.0);

            int fi = (int)Math.Min(frames, (long)o.FadeInMs * rate / 1000);
            int fo = (int)Math.Min(frames, (long)o.FadeOutMs * rate / 1000);
            var outp = new short[f.Length];
            for (int i = 0; i < frames; i++)
            {
                float g = gain;
                if (fi > 0 && i < fi) g *= (float)i / fi;
                if (fo > 0 && i >= frames - fo) g *= (float)(frames - 1 - i) / fo;
                for (int c = 0; c < outCh; c++)
                    outp[i * outCh + c] = ToShort(f[i * outCh + c] * g);
            }
            return outp;
        }

        /// <summary>
        /// Plays <paramref name="x"/> (interleaved, <paramref name="ch"/> channels) faster or slower.
        /// keepPitch: WSOLA time-stretch, so voices sound normal, just quicker.
        /// Otherwise it's resampled like a sped-up tape (faster = higher pitch).
        /// Output is always <see cref="OutputFrames"/> frames long.
        /// </summary>
        public static float[] ChangeSpeed(float[] x, int ch, int rate, double speed, bool keepPitch)
        {
            int n = x.Length / ch;
            int outN = (int)OutputFrames(n, speed);
            if (outN == n) return x;
            var y = new float[outN * ch];
            if (outN == 0) return y;

            int N = Math.Max(64, rate * 40 / 1000) & ~1; // 40 ms frames
            if (!keepPitch || n < N * 2)
            {
                // tape-style: read the input at `speed` samples per output sample
                double step = outN > 1 ? (n - 1) / (double)(outN - 1) : 0;
                for (int i = 0; i < outN; i++)
                {
                    double p = i * step;
                    int i0 = Math.Min(n - 1, (int)p), i1 = Math.Min(n - 1, i0 + 1);
                    float t = (float)(p - i0);
                    for (int c = 0; c < ch; c++) y[i * ch + c] = x[i0 * ch + c] * (1 - t) + x[i1 * ch + c] * t;
                }
                return y;
            }

            // ---- WSOLA: copy 40 ms grains, each nudged (±10 ms) to line up with the last one, and cross-fade them ----
            int Ha = N / 2;                        // output hop
            int tol = rate * 10 / 1000;            // search range
            const int D = 4;                       // search on a 4x smaller mono copy first, then refine
            double Hs = Ha * speed;                // input hop

            var mono = new float[n];
            for (int i = 0; i < n; i++)
            {
                float s = 0;
                for (int c = 0; c < ch; c++) s += x[i * ch + c];
                mono[i] = s / ch;
            }
            var small = new float[n / D];
            for (int i = 0; i < small.Length; i++)
                small[i] = (mono[i * D] + mono[i * D + 1] + mono[i * D + 2] + mono[i * D + 3]) * 0.25f;

            var win = new float[N];
            for (int i = 0; i < N; i++) win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)); // sums to 1 at 50% overlap

            int maxPos = n - N, prev = 0;
            for (int k = 0; ; k++)
            {
                int outPos = k * Ha;
                if (outPos >= outN) break;
                int pos;
                if (k == 0) pos = 0;
                else
                {
                    int nominal = (int)Math.Round(k * Hs);
                    int natural = prev + Ha; // what would have followed the previous grain
                    int lo = Math.Max(0, nominal - tol), hi = Math.Min(maxPos, nominal + tol);
                    if (natural > maxPos || hi < lo) pos = Math.Max(0, Math.Min(maxPos, nominal));
                    else
                    {
                        int best = Search(small, natural / D, lo / D, hi / D, N / D) * D;
                        pos = Search(mono, natural, Math.Max(lo, best - D), Math.Min(hi, best + D), N);
                    }
                }
                for (int i = 0; i < N; i++)
                {
                    int dst = outPos + i;
                    if (dst >= outN) break;
                    int src = pos + i;
                    if (src >= n) break;
                    float g = k == 0 && i < Ha ? 1f : win[i]; // nothing to cross-fade with at the very start
                    for (int c = 0; c < ch; c++) y[dst * ch + c] += x[src * ch + c] * g;
                }
                prev = pos;
            }
            return y;
        }

        /// <summary>Position in [lo,hi] whose next <paramref name="len"/> samples best match the ones at <paramref name="target"/> (normalized cross-correlation).</summary>
        static int Search(float[] s, int target, int lo, int hi, int len)
        {
            int best = lo;
            double bestScore = double.NegativeInfinity;
            int tl = Math.Min(len, s.Length - target);
            for (int p = lo; p <= hi; p++)
            {
                int l = Math.Min(tl, s.Length - p);
                double dot = 0, energy = 1e-9;
                for (int i = 0; i < l; i++)
                {
                    float v = s[p + i];
                    dot += s[target + i] * v;
                    energy += v * v;
                }
                double score = dot / Math.Sqrt(energy);
                if (score > bestScore) { bestScore = score; best = p; }
            }
            return best;
        }

        /// <summary>Adds the mic track (scaled by <paramref name="micGain"/>) onto the main track.</summary>
        public static short[] Mix(short[] main, short[] mic, double micGain)
        {
            if (mic == null || micGain <= 0.001) return main;
            var r = new short[main.Length];
            int n = Math.Min(main.Length, mic.Length);
            float g = (float)micGain;
            for (int i = 0; i < n; i++)
            {
                float v = main[i] + mic[i] * g;
                r[i] = v > 32767f ? (short)32767 : v < -32768f ? (short)-32768 : (short)v;
            }
            if (n < main.Length) Array.Copy(main, n, r, n, main.Length - n);
            return r;
        }

        /// <summary>Returns <paramref name="s"/> as exactly <paramref name="frames"/> frames, keeping the end (pads/cuts the front).</summary>
        public static short[] FitTail(short[] s, int frames, int ch)
        {
            int have = s.Length / ch;
            if (have == frames) return s;
            var r = new short[frames * ch];
            if (have > frames) Array.Copy(s, (have - frames) * ch, r, 0, frames * ch);
            else Array.Copy(s, 0, r, (frames - have) * ch, have * ch);
            return r;
        }

        /// <summary>Finds where sound starts/ends inside [start,end). Returns false if it's all quiet.</summary>
        public static bool FindSound(short[] src, int ch, int rate, long start, long end, out long soundStart, out long soundEnd)
        {
            const int threshold = 260; // about -42 dBFS
            soundStart = start;
            soundEnd = end;
            long first = -1, last = -1;
            for (long fIdx = start; fIdx < end; fIdx++)
            {
                long si = fIdx * ch;
                for (int c = 0; c < ch; c++)
                {
                    int v = src[si + c];
                    if (v > threshold || v < -threshold) { if (first < 0) first = fIdx; last = fIdx; break; }
                }
            }
            if (first < 0) return false;
            soundStart = Math.Max(start, first - rate * 40 / 1000);
            soundEnd = Math.Min(end, last + rate * 120 / 1000);
            return true;
        }

        /// <summary>Short, quiet two-note "got it" blip.</summary>
        public static short[] MakeBlip(int rate)
        {
            int n1 = rate * 60 / 1000, n2 = rate * 90 / 1000;
            var res = new short[n1 + n2];
            for (int i = 0; i < res.Length; i++)
            {
                bool second = i >= n1;
                int k = second ? i - n1 : i;
                int len = second ? n2 : n1;
                double freq = second ? 1318.5 : 987.8;
                double env = Math.Min(1.0, k / (rate * 0.004)) * Math.Min(1.0, (len - k) / (rate * 0.02));
                res[i] = (short)(Math.Sin(2 * Math.PI * freq * k / rate) * env * 0.16 * 32767);
            }
            return res;
        }
    }

    /// <summary>Minimal waveOut player with an accurate position (for the playhead).</summary>
    internal sealed class WavePlayer : IDisposable
    {
        const int WHDR_DONE = 0x1, WHDR_BEGINLOOP = 0x4, WHDR_ENDLOOP = 0x8;
        static readonly int HdrSize = Marshal.SizeOf(typeof(WaveHdr));
        static readonly int FlagsOffset = (int)Marshal.OffsetOf(typeof(WaveHdr), "dwFlags");

        IntPtr hwo, data, hdr;
        long frames;
        public bool Looping { get; private set; }

        public bool IsPlaying
        {
            get
            {
                if (hwo == IntPtr.Zero) return false;
                int flags = Marshal.ReadInt32(hdr, FlagsOffset);
                return (flags & WHDR_DONE) == 0;
            }
        }

        public void Play(short[] pcm, int channels, int rate, bool loop)
        {
            Stop();
            if (pcm == null || pcm.Length < channels) return;
            var fmt = WaveFormatEx.Pcm16(rate, channels);
            IntPtr h;
            if (Native.waveOutOpen(out h, -1, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0) return;
            hwo = h;
            int bytes = pcm.Length * 2;
            data = Marshal.AllocHGlobal(bytes);
            Marshal.Copy(pcm, 0, data, pcm.Length);
            frames = pcm.Length / channels;
            var wh = new WaveHdr
            {
                lpData = data,
                dwBufferLength = (uint)bytes,
                dwFlags = loop ? (uint)(WHDR_BEGINLOOP | WHDR_ENDLOOP) : 0,
                dwLoops = loop ? 0x7FFFFFFF : 0u
            };
            hdr = Marshal.AllocHGlobal(HdrSize);
            Marshal.StructureToPtr(wh, hdr, false);
            Looping = loop;
            if (Native.waveOutPrepareHeader(hwo, hdr, HdrSize) != 0 || Native.waveOutWrite(hwo, hdr, HdrSize) != 0)
                Stop();
        }

        /// <summary>Frames played since Play (wrapped when looping).</summary>
        public long PositionFrames
        {
            get
            {
                if (hwo == IntPtr.Zero) return 0;
                var t = new MmTime { wType = 2 /* TIME_SAMPLES */ };
                if (Native.waveOutGetPosition(hwo, ref t, Marshal.SizeOf(typeof(MmTime))) != 0 || t.wType != 2) return 0;
                long pos = t.u;
                if (Looping && frames > 0) pos %= frames;
                else if (pos > frames) pos = frames;
                return pos;
            }
        }

        public void Stop()
        {
            if (hwo != IntPtr.Zero)
            {
                Native.waveOutReset(hwo);
                Native.waveOutUnprepareHeader(hwo, hdr, HdrSize);
                Native.waveOutClose(hwo);
                hwo = IntPtr.Zero;
            }
            if (hdr != IntPtr.Zero) { Marshal.FreeHGlobal(hdr); hdr = IntPtr.Zero; }
            if (data != IntPtr.Zero) { Marshal.FreeHGlobal(data); data = IntPtr.Zero; }
            Looping = false;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
