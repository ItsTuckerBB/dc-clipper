using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DCClipper
{
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(30, 31, 34);
        public static readonly Color Panel = Color.FromArgb(43, 45, 49);
        public static readonly Color Panel2 = Color.FromArgb(56, 58, 64);
        public static readonly Color WaveBg = Color.FromArgb(24, 25, 28);
        public static readonly Color Border = Color.FromArgb(70, 72, 79);
        public static readonly Color Text = Color.FromArgb(219, 222, 225);
        public static readonly Color Dim = Color.FromArgb(148, 155, 164);
        public static readonly Color Accent = Color.FromArgb(88, 101, 242);
        public static readonly Color AccentHover = Color.FromArgb(108, 121, 255);
        public static readonly Color AccentDown = Color.FromArgb(71, 82, 196);
        public static readonly Color Neutral = Color.FromArgb(78, 80, 88);
        public static readonly Color NeutralHover = Color.FromArgb(96, 98, 107);
        public static readonly Color NeutralDown = Color.FromArgb(66, 68, 75);
        public static readonly Color Green = Color.FromArgb(35, 165, 90);
        public static readonly Color Red = Color.FromArgb(242, 63, 67);
        public static readonly Color Yellow = Color.FromArgb(240, 178, 50);

        public static float Scale = 1f;
        public static int S(int px) { return (int)Math.Round(px * Scale); }

        public static readonly Font Font = new Font("Segoe UI", 9.75f);
        public static readonly Font Small = new Font("Segoe UI", 8.5f);
        public static readonly Font Semi = new Font("Segoe UI Semibold", 9.75f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 15f);
        public static readonly Font H2 = new Font("Segoe UI Semibold", 12f);
        public static readonly Font Big = new Font("Segoe UI Semibold", 14f);

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Label Label(string text, Font font = null, Color? color = null)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = font ?? Font,
                ForeColor = color ?? Text,
                BackColor = Color.Transparent,
                UseMnemonic = false
            };
        }
    }

    internal enum BtnKind { Neutral, Primary, Danger, Ghost, Selected }

    internal class RoundButton : Control
    {
        bool hover, down;
        BtnKind kind;

        public RoundButton(string text, BtnKind kind = BtnKind.Neutral)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            this.kind = kind;
            Font = Theme.Semi;
            Text = text;
            Cursor = Cursors.Hand;
            Height = Theme.S(34);
            FitWidth();
        }

        public BtnKind Kind
        {
            get { return kind; }
            set { kind = value; Invalidate(); }
        }

        public int CornerRadius = -1;

        public void FitWidth(int min = 0)
        {
            Width = Math.Max(min, TextRenderer.MeasureText(Text, Font).Width + Theme.S(26));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg, fg = Color.White;
            switch (kind)
            {
                case BtnKind.Primary:
                case BtnKind.Selected:
                    bg = down ? Theme.AccentDown : hover ? Theme.AccentHover : Theme.Accent; break;
                case BtnKind.Danger:
                    bg = down ? Color.FromArgb(200, 45, 50) : hover ? Color.FromArgb(255, 85, 90) : Theme.Red; break;
                case BtnKind.Ghost:
                    bg = down ? Theme.NeutralDown : hover ? Theme.Neutral : (Parent != null ? Parent.BackColor : Theme.Panel);
                    fg = hover ? Color.White : Theme.Text; break;
                default:
                    bg = down ? Theme.NeutralDown : hover ? Theme.NeutralHover : Theme.Neutral; break;
            }
            if (!Enabled)
            {
                bg = Theme.Mix(bg, Parent != null ? Parent.BackColor : Theme.Panel, 0.55f);
                fg = Theme.Mix(fg, bg, 0.5f);
            }
            float r = CornerRadius >= 0 ? CornerRadius : Theme.S(6);
            using (var path = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), r))
            using (var b = new SolidBrush(bg))
                g.FillPath(b, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, bg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class DarkCheck : Control
    {
        bool isChecked, hover;
        public event EventHandler CheckedChanged;

        public DarkCheck(string text, bool on = false)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Font = Theme.Font;
            Text = text;
            isChecked = on;
            Cursor = Cursors.Hand;
            Height = Theme.S(26);
            Width = Theme.S(24) + TextRenderer.MeasureText(text, Font).Width;
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !Checked; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Parent != null ? Parent.BackColor : Theme.Panel;
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int box = Theme.S(16);
            var r = new RectangleF(0.5f, (Height - box) / 2f, box, box);
            Color fill = isChecked ? (hover ? Theme.AccentHover : Theme.Accent) : (hover ? Theme.NeutralHover : Theme.Panel2);
            if (!Enabled) fill = Theme.Mix(fill, back, 0.5f);
            using (var path = Theme.Round(r, Theme.S(4)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!isChecked) using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            if (isChecked)
            {
                using (var p = new Pen(Color.White, Theme.S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLines(p, new[]
                    {
                        new PointF(r.X + box * 0.24f, r.Y + box * 0.52f),
                        new PointF(r.X + box * 0.43f, r.Y + box * 0.70f),
                        new PointF(r.X + box * 0.77f, r.Y + box * 0.32f)
                    });
                }
            }
            var tr = new Rectangle(Theme.S(22), 0, Width - Theme.S(22), Height);
            TextRenderer.DrawText(g, Text, Font, tr, Enabled ? Theme.Text : Theme.Dim, back,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class DarkSlider : Control
    {
        int min, max = 100, val, origin;
        bool dragging, hover;
        public int DefaultValue;
        public event EventHandler ValueChanged;

        public DarkSlider(int min, int max, int value, int origin)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            this.min = min;
            this.max = max;
            this.origin = origin;
            val = Clamp(value);
            DefaultValue = val;
            Size = new Size(Theme.S(130), Theme.S(24));
            Cursor = Cursors.Hand;
        }

        int Clamp(int v) { return v < min ? min : v > max ? max : v; }

        public int Value
        {
            get { return val; }
            set
            {
                int v = Clamp(value);
                if (v == val) return;
                val = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        int Pad { get { return Theme.S(8); } }
        float XOf(int v) { return Pad + (Width - 2 * Pad) * (v - min) / (float)Math.Max(1, max - min); }
        int ValueAt(int x) { return min + (int)Math.Round((x - Pad) / (float)Math.Max(1, Width - 2 * Pad) * (max - min)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled) return;
            dragging = true;
            Capture = true;
            Value = ValueAt(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) Value = ValueAt(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Capture = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            Value = DefaultValue;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Enabled) Value = val + Math.Sign(e.Delta) * Math.Max(1, (max - min) / 40);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Parent != null ? Parent.BackColor : Theme.Panel;
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cy = Height / 2f;
            float th = Theme.S(4);
            using (var path = Theme.Round(new RectangleF(Pad, cy - th / 2, Width - 2 * Pad, th), th / 2))
            using (var b = new SolidBrush(Theme.Panel2))
                g.FillPath(b, path);
            float x0 = XOf(Clamp(origin)), x1 = XOf(val);
            Color acc = Enabled ? Theme.Accent : Theme.Neutral;
            using (var b = new SolidBrush(acc))
                g.FillRectangle(b, Math.Min(x0, x1), cy - th / 2, Math.Abs(x1 - x0), th);
            float kr = Theme.S(hover || dragging ? 8 : 7);
            using (var b = new SolidBrush(Enabled ? Color.White : Theme.Dim))
                g.FillEllipse(b, x1 - kr, cy - kr, kr * 2, kr * 2);
        }
    }

    /// <summary>Thin horizontal scrollbar for the zoomed waveform.</summary>
    internal sealed class DarkScroll : Control
    {
        public double Total = 1, Span = 1, Value;
        bool dragging;
        int dragX;
        double dragValue;
        public event EventHandler Scrolled;

        public DarkScroll()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Height = Theme.S(12);
        }

        bool Active { get { return Span < Total - 0.5; } }

        RectangleF Thumb()
        {
            float w = Math.Max(Theme.S(30), (float)(Width * Span / Total));
            float x = (float)((Width - w) * (Value / Math.Max(1, Total - Span)));
            return new RectangleF(x, Theme.S(3), w, Height - Theme.S(6));
        }

        public void SetRange(double total, double visible, double value)
        {
            Total = Math.Max(1, total);
            Span = Math.Min(Total, Math.Max(1, visible));
            Value = Math.Max(0, Math.Min(Total - Span, value));
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Active) return;
            var t = Thumb();
            if (e.X >= t.Left && e.X <= t.Right)
            {
                dragging = true;
                dragX = e.X;
                dragValue = Value;
                Capture = true;
            }
            else
            {
                Value += (e.X < t.Left ? -1 : 1) * Span * 0.9;
                Value = Math.Max(0, Math.Min(Total - Span, Value));
                Invalidate();
                if (Scrolled != null) Scrolled(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            var t = Thumb();
            double perPx = (Total - Span) / Math.Max(1, Width - t.Width);
            Value = Math.Max(0, Math.Min(Total - Span, dragValue + (e.X - dragX) * perPx));
            Invalidate();
            if (Scrolled != null) Scrolled(this, EventArgs.Empty);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
            Capture = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Panel);
            if (!Active) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var t = Thumb();
            using (var path = Theme.Round(t, t.Height / 2))
            using (var b = new SolidBrush(dragging ? Theme.Dim : Theme.Neutral))
                g.FillPath(b, path);
        }
    }

    /// <summary>Colored dot + text.</summary>
    internal sealed class StatusLabel : Control
    {
        Color dot = Theme.Dim;
        bool pulse;
        int tick;

        public StatusLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Font;
            Height = Theme.S(24);
        }

        public void Set(Color c, string text, bool pulsing)
        {
            if (c == dot && text == Text && pulse == pulsing) return;
            dot = c;
            pulse = pulsing;
            Text = text;
            Invalidate();
        }

        public void Tick()
        {
            if (!pulse) return;
            tick++;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Parent != null ? Parent.BackColor : Theme.Panel;
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int d = Theme.S(10);
            float cy = Height / 2f;
            if (pulse)
            {
                float ph = (float)(0.5 + 0.5 * Math.Sin(tick * 0.25));
                float rr = d * (0.9f + ph * 0.8f);
                using (var b = new SolidBrush(Color.FromArgb((int)(70 * (1 - ph)) + 20, dot)))
                    g.FillEllipse(b, d / 2f + Theme.S(2) - rr / 2, cy - rr / 2, rr, rr);
            }
            using (var b = new SolidBrush(dot))
                g.FillEllipse(b, Theme.S(2), cy - d / 2f, d, d);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Theme.S(20), 0, Width - Theme.S(20), Height), Theme.Text, back,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Lays children left-to-right (and right-to-left for Right items), vertically centered.</summary>
    internal sealed class HRow : Panel
    {
        readonly List<Control> left = new List<Control>();
        readonly List<Control> right = new List<Control>();
        public int Gap = Theme.S(8);

        public HRow(int height)
        {
            Height = height;
            DoubleBuffered = true;
        }

        public HRow L(params Control[] cs)
        {
            foreach (var c in cs) { left.Add(c); Controls.Add(c); }
            return this;
        }

        public HRow R(params Control[] cs)
        {
            foreach (var c in cs) { right.Add(c); Controls.Add(c); }
            return this;
        }

        public static Control Space(int w)
        {
            return new Control { Width = w, Height = 1, TabStop = false };
        }

        /// <summary>Optional left item that stretches to the space the right items leave.</summary>
        public Control Fill;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int xr = Width - Padding.Right;
            foreach (var c in right)
            {
                if (!c.Visible) continue;
                xr -= c.Width;
                c.Location = new Point(xr, (Height - c.Height) / 2);
                xr -= Gap;
            }
            int x = Padding.Left;
            foreach (var c in left)
            {
                if (!c.Visible) continue;
                if (c == Fill)
                {
                    int rest = 0;
                    bool after = false;
                    foreach (var o in left) { if (o == Fill) { after = true; continue; } if (after && o.Visible) rest += o.Width + Gap; }
                    c.Width = Math.Max(Theme.S(60), xr - x - rest);
                }
                c.Location = new Point(x, (Height - c.Height) / 2);
                x += c.Width + Gap;
            }
        }
    }

    /// <summary>Scrolling view of what's in the rolling buffer right now.</summary>
    internal sealed class LiveStrip : Control
    {
        public AudioRing Ring;
        public AudioRing MicRing;   // drawn in green when set
        public int Seconds = 30;
        public bool Recording;
        float[] peaks = new float[AudioRing.MaxSeconds * AudioRing.PeaksPerSecond];
        float[] micPeaks = new float[AudioRing.MaxSeconds * AudioRing.PeaksPerSecond];

        public LiveStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Small;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Parent != null ? Parent.BackColor : Theme.Panel;
            g.Clear(back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new RectangleF(0, 0, Width - 1, Height - Theme.S(18));
            using (var path = Theme.Round(area, Theme.S(8)))
            using (var b = new SolidBrush(Theme.WaveBg))
                g.FillPath(b, path);

            int labelY = (int)area.Bottom + Theme.S(2);
            TextRenderer.DrawText(g, "−" + Seconds + "s", Font, new Point(Theme.S(2), labelY), Theme.Dim, back);
            var nowSize = TextRenderer.MeasureText("now", Font);
            TextRenderer.DrawText(g, "now", Font, new Point(Width - nowSize.Width - Theme.S(2), labelY), Theme.Dim, back);

            if (Ring == null) return;
            int n = Seconds * AudioRing.PeaksPerSecond;
            if (peaks.Length < n) peaks = new float[n];
            int valid = Ring.CopyPeaks(peaks, n);

            if (Ring != null)
            {
                double avail = Math.Min(Seconds, Ring.AvailableSeconds);
                string mid = avail >= Seconds - 0.05 ? "Buffer full — " + Seconds + " s ready to clip" : avail.ToString("0") + " of " + Seconds + " s buffered";
                var ms = TextRenderer.MeasureText(mid, Font);
                TextRenderer.DrawText(g, mid, Font, new Point((Width - ms.Width) / 2, labelY), Theme.Dim, back);
            }

            float padX = Theme.S(8);
            float w = area.Width - padX * 2;
            float cy = area.Height / 2f;
            float hmax = area.Height / 2f - Theme.S(6);
            int bar = Theme.S(3), gap = Theme.S(1);
            int cols = Math.Max(1, (int)(w / (bar + gap)));
            int micValid = 0;
            if (MicRing != null)
            {
                if (micPeaks.Length < n) micPeaks = new float[n];
                micValid = MicRing.CopyPeaks(micPeaks, n);
            }
            Color col = Recording ? Theme.Accent : Theme.Neutral;
            using (var b = new SolidBrush(col))
            using (var mb = new SolidBrush(Color.FromArgb(200, Theme.Green)))
            using (var dimB = new SolidBrush(Theme.Panel2))
            {
                for (int c = 0; c < cols; c++)
                {
                    int i0 = (int)((long)c * n / cols), i1 = (int)((long)(c + 1) * n / cols);
                    float x = padX + c * (bar + gap);
                    if (i1 <= n - valid && i1 <= n - micValid) { g.FillRectangle(dimB, x, cy - 0.5f, bar, 1); continue; }
                    float m = 0, mm = 0;
                    for (int i = Math.Max(i0, n - valid); i < i1; i++) if (peaks[i] > m) m = peaks[i];
                    for (int i = Math.Max(i0, n - micValid); i < i1; i++) if (micPeaks[i] > mm) mm = micPeaks[i];
                    // gentle curve so quiet voices are still visible
                    float h = Math.Max(1f, (float)Math.Sqrt(Math.Min(1f, m * 1.4f)) * hmax);
                    g.FillRectangle(b, x, cy - h, bar, h * 2);
                    if (mm > 0.004f)
                    {
                        float mh = Math.Max(1f, (float)Math.Sqrt(Math.Min(1f, mm * 1.4f)) * hmax);
                        g.FillRectangle(mb, x, cy - mh, bar, mh * 2);
                    }
                }
            }
        }
    }

    internal sealed class ClipItem
    {
        public string Path;
        public DateTime Created;
        public double Seconds;
        public long Bytes;
        public long SelStart = -1, SelEnd = -1;
        public double MicGain = 1.0;
        public double Speed = 1.0;  // 1.06 = 6% faster

        /// <summary>True when your mic was saved next to the clip as "name.mic.wav".</summary>
        public bool HasMic;

        public string MicPath { get { return HasMic ? MicPathFor(Path) : null; } }

        public static string MicPathFor(string clipPath)
        {
            return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(clipPath), System.IO.Path.GetFileNameWithoutExtension(clipPath) + ".mic.wav");
        }

        public static bool IsMicFile(string path)
        {
            return path.EndsWith(".mic.wav", StringComparison.OrdinalIgnoreCase);
        }

        public string Name { get { return System.IO.Path.GetFileNameWithoutExtension(Path); } }

        /// <summary>True once you've exported a sound from this clip (or marked it done yourself).</summary>
        public bool Done;

        /// <summary>File name of the last sound exported from this clip, if known.</summary>
        public string DoneAs;

        public override string ToString() { return Name; }
    }

    /// <summary>A non-clickable row in the clip list: a section title ("To do", "Completed") or a day divider.</summary>
    internal sealed class ClipListHeader
    {
        public bool IsSection;   // false = day divider
        public bool DoneSection; // which section this is (or belongs to)
        public string Text;
        public int Count;
        public bool Collapsed;
        public bool First;       // first row in the list: less space above it
    }

    /// <summary>
    /// The "Your clips" list: clips grouped into "To do" and "Completed", with a divider for each day.
    /// Clicking a section title folds it away.
    /// </summary>
    internal sealed class ClipList : ListBox
    {
        const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONDBLCLK = 0x0203;

        bool quiet;
        int lastIndex = -1;
        List<ClipItem> all = new List<ClipItem>();
        ClipItem shown;

        public bool TodoCollapsed, DoneCollapsed;

        /// <summary>You picked a clip (mouse or keyboard).</summary>
        public event Action<ClipItem> ClipChosen;

        /// <summary>A section was folded or unfolded.</summary>
        public event EventHandler SectionToggled;

        public ClipList()
        {
            DrawMode = DrawMode.OwnerDrawVariable;
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            IntegralHeight = false;
            Font = Theme.Font;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.TryDarkScrollbars(Handle);
        }

        /// <summary>Rebuilds the list. <paramref name="current"/> is the clip open in the editor; it stays highlighted if it's visible.</summary>
        public void SetClips(IEnumerable<ClipItem> clips, ClipItem current)
        {
            all = clips.ToList();
            shown = current;
            Rebuild();
        }

        /// <summary>Highlights a clip without raising <see cref="ClipChosen"/>.</summary>
        public void Highlight(ClipItem c)
        {
            shown = c;
            quiet = true;
            int i = c == null ? -1 : Items.IndexOf(c);
            SelectedIndex = i;
            lastIndex = i;
            if (i >= 0) RevealHeadersAbove(i);
            quiet = false;
        }

        public ClipItem FirstClip()
        {
            foreach (var o in Items) if (o is ClipItem) return (ClipItem)o;
            return null;
        }

        /// <summary>The clip to open after <paramref name="c"/> goes away: the next one down, else the one above.</summary>
        public ClipItem NeighborOf(ClipItem c)
        {
            int i = Items.IndexOf(c);
            if (i < 0) return FirstClip();
            for (int j = i + 1; j < Items.Count; j++) if (Items[j] is ClipItem) return (ClipItem)Items[j];
            for (int j = i - 1; j >= 0; j--) if (Items[j] is ClipItem) return (ClipItem)Items[j];
            return null;
        }

        public bool IsClipAt(Point p)
        {
            int i = IndexFromPoint(p);
            return i >= 0 && Items[i] is ClipItem;
        }

        void Rebuild()
        {
            quiet = true;
            // remember the scroll spot by the first clip on screen
            ClipItem topClip = null;
            bool topWasHeader = false;
            if (TopIndex >= 0 && TopIndex < Items.Count)
            {
                topWasHeader = !(Items[TopIndex] is ClipItem);
                for (int j = TopIndex; j < Items.Count && topClip == null; j++) topClip = Items[j] as ClipItem;
            }

            BeginUpdate();
            Items.Clear();
            var todo = all.Where(c => !c.Done).OrderByDescending(c => c.Created).ToList();
            var done = all.Where(c => c.Done).OrderByDescending(c => c.Created).ToList();
            if (todo.Count > 0) AddSection(false, todo, TodoCollapsed);
            if (done.Count > 0) AddSection(true, done, DoneCollapsed);
            EndUpdate();

            int ti = topClip == null ? -1 : Items.IndexOf(topClip);
            if (ti >= 0)
            {
                if (topWasHeader) while (ti > 0 && !(Items[ti - 1] is ClipItem)) ti--;
                TopIndex = ti;
            }
            quiet = false;
            Highlight(shown);
        }

        void AddSection(bool isDone, List<ClipItem> items, bool collapsed)
        {
            Items.Add(new ClipListHeader
            {
                IsSection = true, DoneSection = isDone, Text = isDone ? "Completed" : "To do",
                Count = items.Count, Collapsed = collapsed, First = Items.Count == 0
            });
            if (collapsed) return;
            DateTime day = DateTime.MinValue;
            foreach (var c in items)
            {
                if (c.Created.Date != day)
                {
                    day = c.Created.Date;
                    Items.Add(new ClipListHeader { DoneSection = isDone, Text = DayName(day) });
                }
                Items.Add(c);
            }
        }

        static string DayName(DateTime d)
        {
            var today = DateTime.Today;
            if (d == today) return "Today";
            if (d == today.AddDays(-1)) return "Yesterday";
            if (d > today.AddDays(-7) && d < today) return d.ToString("dddd");
            return d.Year == today.Year ? d.ToString("ddd, MMM d") : d.ToString("MMM d, yyyy");
        }

        // ---- selection: skip over the header rows ----

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            if (quiet) return;
            int i = SelectedIndex;
            if (i >= 0 && !(Items[i] is ClipItem))
            {
                int dir = i >= lastIndex ? 1 : -1;
                int j = NextClip(i, dir);
                if (j < 0) j = NextClip(i, -dir);
                if (j < 0) j = lastIndex;
                lastIndex = j;
                SelectedIndex = j; // comes back here with a clip
                return;
            }
            lastIndex = i;
            if (i >= 0) RevealHeadersAbove(i);
            base.OnSelectedIndexChanged(e);
            var c = i >= 0 ? (ClipItem)Items[i] : null;
            if (c != null && c != shown)
            {
                shown = c;
                if (ClipChosen != null) ClipChosen(c);
            }
        }

        int NextClip(int from, int dir)
        {
            for (int j = from + dir; j >= 0 && j < Items.Count; j += dir) if (Items[j] is ClipItem) return j;
            return -1;
        }

        /// <summary>When a clip is the top row, scroll up a little so its section/day title shows too.</summary>
        void RevealHeadersAbove(int i)
        {
            int t = i;
            while (t > 0 && !(Items[t - 1] is ClipItem)) t--;
            if (TopIndex > t && TopIndex <= i) TopIndex = t;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_LBUTTONDOWN || m.Msg == WM_LBUTTONDBLCLK)
            {
                long lp = m.LParam.ToInt64();
                var p = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                int i = IndexFromPoint(p);
                var h = i >= 0 ? Items[i] as ClipListHeader : null;
                if (h != null)
                {
                    Focus();
                    if (h.IsSection) Toggle(h.DoneSection);
                    return; // headers are never selected
                }
            }
            base.WndProc(ref m);
        }

        public void Toggle(bool doneSection)
        {
            if (doneSection) DoneCollapsed = !DoneCollapsed;
            else TodoCollapsed = !TodoCollapsed;
            Rebuild();
            if (SectionToggled != null) SectionToggled(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexFromPoint(e.Location);
            var h = i >= 0 ? Items[i] as ClipListHeader : null;
            Cursor want = h != null && h.IsSection ? Cursors.Hand : Cursors.Default;
            if (Cursor != want) Cursor = want;
        }

        // ---- drawing ----

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            var h = e.Index >= 0 && e.Index < Items.Count ? Items[e.Index] as ClipListHeader : null;
            if (h == null) e.ItemHeight = Theme.S(54);
            else if (h.IsSection) e.ItemHeight = Theme.S(h.First ? 34 : 46);
            else e.ItemHeight = Theme.S(26);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            var g = e.Graphics;
            using (var bb = new SolidBrush(BackColor)) g.FillRectangle(bb, e.Bounds);
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var h = Items[e.Index] as ClipListHeader;
            if (h != null)
            {
                if (h.IsSection) DrawSection(g, e.Bounds, h);
                else DrawDay(g, e.Bounds, h);
                return;
            }
            var item = Items[e.Index] as ClipItem;
            if (item == null) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = new Rectangle(e.Bounds.X + Theme.S(6), e.Bounds.Y + Theme.S(3), e.Bounds.Width - Theme.S(12), e.Bounds.Height - Theme.S(6));
            Color bg = sel ? Theme.Mix(Theme.Panel, Theme.Accent, 0.55f) : Theme.Panel;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (sel)
                using (var path = Theme.Round(r, Theme.S(6)))
                using (var b = new SolidBrush(bg))
                    g.FillPath(b, path);

            int checkW = item.Done ? Theme.S(22) : 0;
            var nameR = new Rectangle(r.X + Theme.S(10), r.Y, r.Width - Theme.S(16) - checkW, r.Height / 2);
            TextRenderer.DrawText(g, item.Name, Theme.Semi, nameR, item.Done && !sel ? Theme.Text : Color.White, bg,
                TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (item.Done)
            {
                int d = Theme.S(16);
                var cr = new Rectangle(nameR.Right + Theme.S(4), r.Y + r.Height / 2 - d - Theme.S(1), d, d);
                using (var b = new SolidBrush(Theme.Green)) g.FillEllipse(b, cr);
                using (var p = new Pen(Color.White, Math.Max(1.5f, Theme.S(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[]
                    {
                        new PointF(cr.X + d * 0.28f, cr.Y + d * 0.52f),
                        new PointF(cr.X + d * 0.44f, cr.Y + d * 0.68f),
                        new PointF(cr.X + d * 0.73f, cr.Y + d * 0.35f)
                    });
            }

            string info = item.Created.ToString("h:mm:ss tt") + "  ·  " + item.Seconds.ToString("0.0") + " s" + (item.HasMic ? "  ·  + mic" : "");
            if (item.Done && !string.IsNullOrEmpty(item.DoneAs)) info = item.Created.ToString("h:mm tt") + "  ·  → " + item.DoneAs;
            var infoR = new Rectangle(nameR.X, r.Y + r.Height / 2 + Theme.S(3), r.Width - Theme.S(16), r.Height / 2 - Theme.S(3));
            TextRenderer.DrawText(g, info, Theme.Small, infoR, sel ? Theme.Text : Theme.Dim, bg,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void DrawSection(Graphics g, Rectangle b, ClipListHeader h)
        {
            int x = b.X + Theme.S(8);
            var textR = new Rectangle(x, b.Bottom - Theme.S(30), b.Width - Theme.S(16), Theme.S(26));
            string arrow = h.Collapsed ? "▸" : "▾";
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, arrow, Theme.Font, textR, Theme.Dim, BackColor, flags);
            int ax = TextRenderer.MeasureText(g, arrow, Theme.Font, Size.Empty, flags).Width + Theme.S(6);
            var titleR = new Rectangle(textR.X + ax, textR.Y, textR.Width - ax, textR.Height);
            string title = h.Text.ToUpperInvariant();
            Color titleColor = h.DoneSection ? Theme.Green : Color.White;
            TextRenderer.DrawText(g, title, Theme.Semi, titleR, titleColor, BackColor, flags);
            int tw = TextRenderer.MeasureText(g, title, Theme.Semi, Size.Empty, flags).Width;
            var countR = new Rectangle(titleR.X + tw + Theme.S(8), titleR.Y, titleR.Width - tw - Theme.S(8), titleR.Height);
            string count = h.Count.ToString() + (h.Collapsed ? (h.DoneSection ? "  ·  hidden, click to show" : "  ·  hidden") : "");
            TextRenderer.DrawText(g, count, Theme.Small, countR, Theme.Dim, BackColor, flags);
            using (var p = new Pen(Theme.Border))
                g.DrawLine(p, b.X + Theme.S(6), b.Bottom - 2, b.Right - Theme.S(6), b.Bottom - 2);
        }

        void DrawDay(Graphics g, Rectangle b, ClipListHeader h)
        {
            var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var textR = new Rectangle(b.X + Theme.S(16), b.Y + Theme.S(2), b.Width - Theme.S(28), b.Height - Theme.S(2));
            TextRenderer.DrawText(g, h.Text, Theme.Small, textR, Theme.Dim, BackColor, flags);
            int tw = TextRenderer.MeasureText(g, h.Text, Theme.Small, Size.Empty, flags).Width;
            int y = textR.Y + textR.Height / 2;
            int x0 = textR.X + tw + Theme.S(8), x1 = b.Right - Theme.S(12);
            if (x1 > x0)
                using (var p = new Pen(Theme.Mix(Theme.Panel, Theme.Border, 0.7f)))
                    g.DrawLine(p, x0, y, x1, y);
        }
    }

    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Dim;
            base.OnRenderItemText(e);
        }

        sealed class DarkColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Theme.Bg; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Bg; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Bg; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color MenuItemBorder { get { return Theme.Accent; } }
            public override Color MenuItemSelected { get { return Theme.Accent; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Accent; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Accent; } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Bg; } }
        }
    }

    internal static class AppIcon
    {
        public static Bitmap Draw(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                var r = new RectangleF(size * 0.03f, size * 0.03f, size * 0.94f, size * 0.94f);
                using (var path = Theme.Round(r, size * 0.24f))
                using (var b = new LinearGradientBrush(r, Color.FromArgb(118, 130, 255), Color.FromArgb(76, 88, 230), 90f))
                    g.FillPath(b, path);
                float[] hs = { 0.26f, 0.52f, 0.74f, 0.44f, 0.30f };
                float bw = size * 0.11f, gap = size * 0.055f;
                float total = hs.Length * bw + (hs.Length - 1) * gap;
                float x = (size - total) / 2f;
                using (var b = new SolidBrush(Color.White))
                {
                    foreach (float h in hs)
                    {
                        float hh = size * h;
                        var br = new RectangleF(x, (size - hh) / 2f, bw, hh);
                        using (var p = Theme.Round(br, bw / 2f)) g.FillPath(b, p);
                        x += bw + gap;
                    }
                }
            }
            return bmp;
        }

        static Icon cached;

        public static Icon Get()
        {
            if (cached != null) return cached;
            try
            {
                var ms = new MemoryStream();
                WriteIco(ms, new[] { 16, 20, 24, 32, 40, 48, 64, 256 });
                ms.Position = 0;
                cached = new Icon(ms);
            }
            catch
            {
                using (var b = Draw(32)) cached = Icon.FromHandle(b.GetHicon());
            }
            return cached;
        }

        public static Icon GetSized(int size)
        {
            try { return new Icon(Get(), size, size); } catch { return Get(); }
        }

        /// <summary>Writes an .ico (32-bit DIB entries, PNG for 256 px) with the given sizes.</summary>
        public static void WriteIco(Stream s, int[] sizes)
        {
            var pngs = new List<byte[]>();
            foreach (int sz in sizes)
                using (var b = Draw(sz))
                using (var ms = new MemoryStream())
                {
                    if (sz >= 256) b.Save(ms, ImageFormat.Png);
                    else WriteDib(ms, b);
                    pngs.Add(ms.ToArray());
                }
            var w = new BinaryWriter(s);
            w.Write((short)0);
            w.Write((short)1);
            w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((short)1);
                w.Write((short)32);
                w.Write(pngs[i].Length);
                w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
            w.Flush();
        }

        static void WriteDib(Stream s, Bitmap b)
        {
            int sz = b.Width;
            int maskRow = ((sz + 31) / 32) * 4;
            var w = new BinaryWriter(s);
            w.Write(40);
            w.Write(sz);
            w.Write(sz * 2);
            w.Write((short)1);
            w.Write((short)32);
            w.Write(0);
            w.Write(sz * sz * 4 + maskRow * sz);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            var data = b.LockBits(new Rectangle(0, 0, sz, sz), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[sz * 4];
                for (int y = sz - 1; y >= 0; y--)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    w.Write(row);
                }
            }
            finally { b.UnlockBits(data); }
            w.Write(new byte[maskRow * sz]);
            w.Flush();
        }
    }
}
