using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DCClipper
{
    /// <summary>
    /// Waveform editor: drag to select, drag the edges to trim, drag inside to move,
    /// click to listen from that spot, wheel to zoom, Shift+wheel to scroll.
    /// </summary>
    internal sealed class WaveformView : Control
    {
        short[] samples;
        int channels = 2;
        int rate = 48000;
        long frames;

        long selStart, selEnd;
        public long Playhead = -1;

        double viewStart;
        double fpp = 1; // frames per pixel
        float[] colMin, colMax;
        bool cacheValid;
        int hoverX = -1;

        enum DragMode { None, Pending, NewSel, Start, End, Move }
        DragMode drag;
        bool pendingInside;
        int downX;
        long downFrame, origStart, origEnd;

        public string Placeholder = "";
        public event EventHandler SelectionChanged;
        public event EventHandler ViewChanged;
        public event Action<long> ClickedAt;

        public WaveformView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Font = Theme.Small;
            BackColor = Theme.WaveBg;
        }

        public bool HasAudio { get { return samples != null && frames > 0; } }
        public long TotalFrames { get { return frames; } }
        public int SampleRate { get { return rate; } }
        public long SelStart { get { return selStart; } }
        public long SelEnd { get { return selEnd; } }
        public double ViewStartFrames { get { return viewStart; } }
        public double VisibleFrames { get { return Math.Max(1, ClientSize.Width) * fpp; } }

        int RulerH { get { return Theme.S(22); } }
        int Grip { get { return Theme.S(7); } }

        public void SetAudio(short[] pcm, int ch, int sampleRate)
        {
            samples = pcm;
            channels = Math.Max(1, ch);
            rate = sampleRate;
            frames = pcm == null ? 0 : pcm.Length / channels;
            selStart = 0;
            selEnd = frames;
            Playhead = -1;
            ZoomAll();
        }

        /// <summary>Swap in new samples of the same length, keeping the selection and zoom.</summary>
        public void ReplaceSamples(short[] pcm)
        {
            if (pcm == null || samples == null || pcm.Length != samples.Length) { SetAudio(pcm, channels, rate); return; }
            samples = pcm;
            cacheValid = false;
            Invalidate();
        }

        public void SetSelection(long a, long b)
        {
            if (!HasAudio) return;
            if (b < a) { long t = a; a = b; b = t; }
            a = Math.Max(0, Math.Min(frames, a));
            b = Math.Max(0, Math.Min(frames, b));
            if (b - a < 1) b = Math.Min(frames, a + 1);
            selStart = a;
            selEnd = b;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        double MaxFpp { get { return Math.Max(1, frames / (double)Math.Max(1, ClientSize.Width)); } }
        const double MinFpp = 1;

        bool fitAll = true;

        public void ZoomAll()
        {
            viewStart = 0;
            fpp = MaxFpp;
            fitAll = true;
            ViewUpdated();
        }

        public void ZoomTo(long a, long b)
        {
            if (!HasAudio) return;
            double len = Math.Max(rate * 0.05, b - a);
            double pad = len * 0.08;
            fpp = Math.Max(MinFpp, Math.Min(MaxFpp, (len + pad * 2) / Math.Max(1, ClientSize.Width)));
            fitAll = fpp >= MaxFpp;
            viewStart = a - pad;
            ViewUpdated();
        }

        public void ZoomAt(double factor, int x)
        {
            if (!HasAudio) return;
            double f = viewStart + x * fpp;
            fpp = Math.Max(MinFpp, Math.Min(MaxFpp, fpp * factor));
            fitAll = fpp >= MaxFpp;
            viewStart = f - x * fpp;
            ViewUpdated();
        }

        public void ScrollTo(double startFrame)
        {
            viewStart = startFrame;
            ViewUpdated();
        }

        public void EnsureVisible(long frame)
        {
            if (!HasAudio) return;
            double vis = VisibleFrames;
            if (frame < viewStart || frame > viewStart + vis)
            {
                viewStart = frame - vis * 0.1;
                ViewUpdated();
            }
        }

        void ViewUpdated()
        {
            double vis = VisibleFrames;
            if (vis >= frames) viewStart = 0;
            else viewStart = Math.Max(0, Math.Min(frames - vis, viewStart));
            cacheValid = false;
            Invalidate();
            if (ViewChanged != null) ViewChanged(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (HasAudio)
            {
                fpp = fitAll ? MaxFpp : Math.Min(fpp, MaxFpp);
                ViewUpdated();
            }
        }

        float X(long f) { return (float)((f - viewStart) / fpp); }

        long FrameAt(int x)
        {
            long f = (long)Math.Round(viewStart + x * fpp);
            return Math.Max(0, Math.Min(frames, f));
        }

        void BuildCache()
        {
            int w = Math.Max(1, ClientSize.Width);
            if (colMin == null || colMin.Length != w) { colMin = new float[w]; colMax = new float[w]; }
            for (int x = 0; x < w; x++)
            {
                long f0 = (long)Math.Floor(viewStart + x * fpp);
                long f1 = (long)Math.Floor(viewStart + (x + 1) * fpp);
                if (f1 <= f0) f1 = f0 + 1;
                if (f0 < 0) f0 = 0;
                if (f1 > frames) f1 = frames;
                if (f0 >= f1) { colMin[x] = 1; colMax[x] = -1; continue; }
                int mn = short.MaxValue, mx = short.MinValue;
                long i0 = f0 * channels, i1 = f1 * channels;
                for (long i = i0; i < i1; i++)
                {
                    int v = samples[i];
                    if (v < mn) mn = v;
                    if (v > mx) mx = v;
                }
                colMin[x] = mn / 32768f;
                colMax[x] = mx / 32768f;
            }
            cacheValid = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.WaveBg);
            int w = ClientSize.Width, h = ClientSize.Height;
            if (!HasAudio)
            {
                TextRenderer.DrawText(g, Placeholder, Theme.Font, new Rectangle(Theme.S(30), 0, w - Theme.S(60), h), Theme.Dim, Theme.WaveBg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            if (!cacheValid) BuildCache();

            int top = RulerH;
            int waveH = h - top;
            float mid = top + waveH / 2f;
            float amp = waveH / 2f * 0.92f;

            float xs = X(selStart), xe = X(selEnd);

            // ruler
            using (var rb = new SolidBrush(Theme.Panel)) g.FillRectangle(rb, 0, 0, w, top);
            DrawRuler(g, w, top);

            // selection background
            using (var sb = new SolidBrush(Color.FromArgb(38, Theme.Accent)))
                g.FillRectangle(sb, xs, top, Math.Max(1, xe - xs), waveH);

            // center line
            using (var p = new Pen(Color.FromArgb(50, 255, 255, 255))) g.DrawLine(p, 0, mid, w, mid);

            // waveform
            using (var pIn = new Pen(Color.FromArgb(150, 162, 255)))
            using (var pOut = new Pen(Color.FromArgb(84, 90, 120)))
            {
                for (int x = 0; x < w && x < colMin.Length; x++)
                {
                    if (colMin[x] > colMax[x]) continue;
                    float y1 = mid - colMax[x] * amp;
                    float y2 = mid - colMin[x] * amp;
                    if (y2 - y1 < 1) { y1 -= 0.5f; y2 += 0.5f; }
                    g.DrawLine(x >= xs && x <= xe ? pIn : pOut, x, y1, x, y2);
                }
            }

            // end of audio marker
            float xEndAudio = X(frames);
            if (xEndAudio < w)
                using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, xEndAudio, top, w - xEndAudio, waveH);

            // selection edges + handles
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Accent, Theme.S(2)))
            using (var b = new SolidBrush(Theme.Accent))
            {
                foreach (float hx in new[] { xs, xe })
                {
                    if (hx < -Grip || hx > w + Grip) continue;
                    g.DrawLine(p, hx, top, hx, h);
                    float tw = Theme.S(10), th = Theme.S(12);
                    using (var path = new GraphicsPath())
                    {
                        path.AddPolygon(new[] { new PointF(hx - tw / 2, top), new PointF(hx + tw / 2, top), new PointF(hx + tw / 2, top + th * 0.6f), new PointF(hx, top + th), new PointF(hx - tw / 2, top + th * 0.6f) });
                        g.FillPath(b, path);
                    }
                }
            }
            g.SmoothingMode = SmoothingMode.None;

            // hover line
            if (hoverX >= 0 && drag == DragMode.None)
            {
                using (var p = new Pen(Color.FromArgb(70, 255, 255, 255))) g.DrawLine(p, hoverX, top, hoverX, h);
                string t = FormatTime(FrameAt(hoverX) / (double)rate, true);
                var sz = TextRenderer.MeasureText(t, Font);
                int tx = Math.Min(w - sz.Width - 2, hoverX + Theme.S(4));
                var tr = new Rectangle(tx, top + Theme.S(4), sz.Width, sz.Height);
                using (var b = new SolidBrush(Color.FromArgb(200, Theme.Bg))) g.FillRectangle(b, tr);
                TextRenderer.DrawText(g, t, Font, tr.Location, Theme.Text);
            }

            // playhead
            if (Playhead >= 0)
            {
                float px = X(Playhead);
                using (var p = new Pen(Theme.Yellow, Theme.S(2))) g.DrawLine(p, px, top, px, h);
            }
        }

        void DrawRuler(Graphics g, int w, int top)
        {
            double secsPerPx = fpp / rate;
            double[] steps = { 0.01, 0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60 };
            double step = 60;
            foreach (var s in steps) { if (s / secsPerPx >= Theme.S(80)) { step = s; break; } }
            double t0 = viewStart / rate;
            double first = Math.Ceiling(t0 / step) * step;
            using (var p = new Pen(Theme.Border))
            {
                for (double t = first; ; t += step)
                {
                    float x = (float)((t * rate - viewStart) / fpp);
                    if (x > w) break;
                    g.DrawLine(p, x, top - Theme.S(6), x, top);
                    string label = FormatTime(t, step < 1);
                    TextRenderer.DrawText(g, label, Font, new Point((int)x + Theme.S(3), Theme.S(3)), Theme.Dim);
                    // minor ticks
                    for (int k = 1; k < 5; k++)
                    {
                        float mx = (float)(((t + step * k / 5) * rate - viewStart) / fpp);
                        if (mx > w) break;
                        g.DrawLine(p, mx, top - Theme.S(3), mx, top);
                    }
                }
            }
        }

        public static string FormatTime(double secs, bool fine)
        {
            if (secs < 0) secs = 0;
            int m = (int)(secs / 60);
            double s = secs - m * 60;
            return fine ? m + ":" + s.ToString("00.00") : m + ":" + ((int)Math.Round(s)).ToString("00");
        }

        // ---------------- mouse ----------------

        DragMode HitTest(int x)
        {
            float xs = X(selStart), xe = X(selEnd);
            float ds = Math.Abs(x - xs), de = Math.Abs(x - xe);
            if (de <= Grip && de <= ds) return DragMode.End;
            if (ds <= Grip) return DragMode.Start;
            if (x > xs && x < xe) return DragMode.Move;
            return DragMode.NewSel;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (!HasAudio || e.Button != MouseButtons.Left) return;
            var hit = HitTest(e.X);
            downX = e.X;
            downFrame = FrameAt(e.X);
            origStart = selStart;
            origEnd = selEnd;
            Capture = true;
            if (hit == DragMode.Start || hit == DragMode.End) drag = hit;
            else { drag = DragMode.Pending; pendingInside = hit == DragMode.Move; }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!HasAudio) return;
            if (drag == DragMode.None)
            {
                hoverX = e.X;
                var hit = HitTest(e.X);
                Cursor = hit == DragMode.Start || hit == DragMode.End ? Cursors.SizeWE : hit == DragMode.Move ? Cursors.SizeAll : Cursors.IBeam;
                Invalidate();
                return;
            }
            if (drag == DragMode.Pending)
            {
                if (Math.Abs(e.X - downX) < Theme.S(4)) return;
                drag = pendingInside ? DragMode.Move : DragMode.NewSel;
            }
            long f = FrameAt(e.X);
            long minLen = Math.Max(1, rate / 100);
            switch (drag)
            {
                case DragMode.NewSel:
                    selStart = Math.Min(downFrame, f);
                    selEnd = Math.Max(downFrame, f);
                    if (selEnd - selStart < 1) selEnd = Math.Min(frames, selStart + 1);
                    break;
                case DragMode.Start:
                    selStart = Math.Max(0, Math.Min(selEnd - minLen, f));
                    break;
                case DragMode.End:
                    selEnd = Math.Min(frames, Math.Max(selStart + minLen, f));
                    break;
                case DragMode.Move:
                    long len = origEnd - origStart;
                    long ns = origStart + (f - downFrame);
                    ns = Math.Max(0, Math.Min(frames - len, ns));
                    selStart = ns;
                    selEnd = ns + len;
                    break;
            }
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (drag == DragMode.Pending && ClickedAt != null) ClickedAt(downFrame);
            drag = DragMode.None;
            Capture = false;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverX = -1;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!HasAudio) return;
            if ((ModifierKeys & Keys.Shift) != 0)
            {
                viewStart -= Math.Sign(e.Delta) * VisibleFrames * 0.15;
                ViewUpdated();
            }
            else
            {
                ZoomAt(e.Delta > 0 ? 0.75 : 1 / 0.75, e.X);
            }
        }
    }
}
