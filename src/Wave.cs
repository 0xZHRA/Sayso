// The small island above the text box: your latest words slide along, and the
// line under them vibrates with your voice like a guitar string.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public sealed class Wave : Form
{
    // Sizes in 96-dpi pixels.
    const float PillHeight = 50f, Side = 20f, TextMin = 56f, TextMax = 320f;
    const float FullWidth = Side + TextMax + Side;
    const float Swing = 8.5f;                      // how far the string moves when you are loud
    static readonly Color Back = Color.FromArgb(38, 38, 38);

    readonly Timer timer = new Timer { Interval = 15 };
    readonly Stopwatch clock = new Stopwatch();
    readonly Font font = new Font("Segoe UI", 14.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    readonly Font small = new Font("Segoe UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
    readonly StringFormat format = new StringFormat(StringFormat.GenericTypographic);
    readonly Graphics measure = Graphics.FromHwnd(IntPtr.Zero);
    double lastFrame;
    float voice;            // how strongly the string vibrates, 0 to 1
    float phase;            // how far the vibration has travelled
    float opacity, target, scale = 1;
    bool listening;
    Point place;

    string text = "";       // the words being shown
    int cut;                // where in the full text they start
    float textWidth;        // their real width
    string hint;            // small grey line in place of the string, or null
    float hintWidth;
    float slid;             // the width on screen, gliding towards the real one

    // Written by the microphone thread.
    readonly object gate = new object();
    double sum;
    int count;
    double floor, peak;
    float heard;

    public Wave()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        measure.TextRenderingHint = TextRenderingHint.AntiAlias;
        timer.Tick += delegate { Frame(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Layered, click-through, never focused, not in Alt+Tab, always on top.
            p.ExStyle |= 0x80000 | 0x20 | 0x8000000 | 0x80 | 0x8;
            return p;
        }
    }

    // box: the text box being typed into, or empty if unknown.
    public void Begin(Rectangle box)
    {
        var screen = box.IsEmpty ? Screen.FromHandle(GetForegroundWindow()) : Screen.FromRectangle(box);
        var area = screen.WorkingArea;
        uint dx = 96, dy;
        try { GetDpiForMonitor(MonitorFromPoint(new Point(area.X + area.Width / 2, area.Y + area.Height / 2), 2), 0, out dx, out dy); }
        catch (Exception) { }
        scale = dx / 96f;

        var size = PixelSize();
        int gap = (int)(10 * scale);
        int x = area.X + (area.Width - size.Width) / 2, y = area.Bottom - size.Height - 2 * gap;
        if (!box.IsEmpty && box.Height < area.Height * 0.45)
        {
            x = box.X + (box.Width - size.Width) / 2;
            y = box.Top - size.Height - gap;
            if (y < area.Top) y = box.Bottom + gap;
        }
        place = new Point(Math.Max(area.Left, Math.Min(area.Right - size.Width, x)), Math.Max(area.Top, Math.Min(area.Bottom - size.Height, y)));

        text = "";
        hint = null;
        cut = 0;
        textWidth = slid = voice = 0;
        lock (gate) { sum = 0; count = 0; floor = -60; peak = -30; heard = 0; }
        clock.Restart();
        lastFrame = 0;
        if (!Visible) opacity = 0;
        target = 1;
        listening = true;
        if (!Visible) Show();
        SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);   // on top, without focus
        timer.Start();
        Frame();
    }

    public void StopListening() { listening = false; }

    // Keeps the island open without listening: words that wait, or a short message.
    public void Stay(string words, string below)
    {
        listening = false;
        target = 1;
        cut = 0;
        hint = below;
        hintWidth = measure.MeasureString(below, small, 100000, format).Width;
        ShowText(words);
        slid = textWidth;
    }

    public void Finish() { listening = false; target = 0; }

    public void Hear(float[] s, int n)
    {
        double e = 0;
        for (int i = 0; i < n; i++) e += s[i] * s[i];
        lock (gate) { sum += e; count += n; }
    }

    // all: everything said in this dictation so far.
    public void ShowText(string all)
    {
        if (cut > all.Length) { cut = 0; slid = 0; }
        string now = all.Substring(cut);
        // Words far off the left edge are dropped, without moving what is visible.
        while (now.Length > 110)
        {
            int space = now.IndexOf(' ', 30);
            if (space < 0) break;
            string rest = now.Substring(space + 1);
            slid -= WidthOf(now) - WidthOf(rest);
            cut += space + 1;
            now = rest;
        }
        text = now;
        textWidth = WidthOf(now);
        slid = Math.Max(slid, 0);
    }

    float WidthOf(string s) { return s.Length == 0 ? 0 : measure.MeasureString(s, font, 100000, format).Width; }

    // Loudness from 0 to 1, adapted to how loud this microphone and room are.
    float Level()
    {
        double db;
        lock (gate)
        {
            if (count == 0) return heard;
            db = 10 * Math.Log10(sum / count + 1e-9);
            sum = 0;
            count = 0;
        }
        floor = db < floor ? db : floor + (db - floor) * 0.003;
        floor = Math.Max(-75, Math.Min(-35, floor));
        peak = db > peak ? db : peak - 0.015;
        peak = Math.Max(floor + 26, peak);
        double v = (db - floor - 7) / (peak - floor - 7);
        return heard = (float)Math.Pow(Math.Max(0, Math.Min(1, v)), 1.2);
    }

    Size PixelSize()
    {
        return new Size((int)Math.Ceiling(FullWidth * scale), (int)Math.Ceiling(PillHeight * scale));
    }

    void Frame()
    {
        double t = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.1, t - lastFrame);
        lastFrame = t;
        opacity += Math.Sign(target - opacity) * Math.Min(Math.Abs(target - opacity), dt / 0.14f);
        if (opacity <= 0 && target == 0)
        {
            timer.Stop();
            Hide();
            return;
        }
        slid += (textWidth - slid) * (1 - (float)Math.Exp(-dt * 9));
        // Plucked at once by your voice, then it rings out softly.
        float now = listening ? Level() : 0;
        voice += (now - voice) * (1 - (float)Math.Exp(-dt * (now > voice ? 40 : 11)));
        phase += dt * (9 + 9 * voice);
        using (var bmp = Render()) Push(bmp);
    }

    Bitmap Render()
    {
        var size = PixelSize();
        var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(scale, scale);

            // The island starts as just the string and grows with the words.
            float inner = Math.Max(hint == null ? TextMin : Math.Max(TextMin, hintWidth), Math.Min(TextMax, slid));
            float w = inner + 2 * Side, h = PillHeight;
            float left = (FullWidth - w) / 2, a = left + Side, b = a + inner;
            float words = Math.Min(1, slid / 24);          // 0: string only, 1: words above it
            using (var pill = Round(left + 0.75f, 0.75f, w - 1.5f, h - 1.5f))
            using (var back = new SolidBrush(Back))
            using (var edge = new Pen(Color.FromArgb(69, 69, 69), 1))
            {
                g.FillPath(back, pill);
                g.DrawPath(edge, pill);
            }

            if (text.Length > 0)
            {
                float y = h / 2 - 7 - font.GetHeight(96) / 2;
                float x = slid < inner ? a + (inner - slid) / 2 : b - slid;
                g.SetClip(new RectangleF(a - 1, 0, inner + 2, h));
                using (var ink = new SolidBrush(Color.FromArgb((int)(236 * words), 236, 236, 236)))
                    g.DrawString(text, font, ink, x, y, format);
                float hidden = Math.Min(1, Math.Max(0, slid - TextMax) / 12);
                if (hidden > 0)
                    using (var f = new LinearGradientBrush(new RectangleF(a - 3, 4, 40, h - 8), Color.FromArgb((int)(255 * hidden), Back), Color.FromArgb(0, Back), 0f))
                        g.FillRectangle(f, new RectangleF(a - 2, 4, 38, h - 8));
                g.ResetClip();
            }

            if (hint != null)
            {
                using (var ink = new SolidBrush(Color.FromArgb(150, 150, 150)))
                    g.DrawString(hint, small, ink, a + (inner - hintWidth) / 2, h / 2 + 3, format);
                return bmp;
            }

            // The string: held still at both ends, grey while it is quiet.
            float line = h / 2 + 12 * words;
            float swing = voice * (Swing + 5 * (1 - words));
            var points = new PointF[(int)(inner / 2) + 1];
            for (int i = 0; i < points.Length; i++)
            {
                double u = (double)i / (points.Length - 1), x = u * inner;
                double shape = Math.Sin(x * 0.16 - phase) * (0.65 + 0.35 * Math.Sin(x * 0.047 + phase * 0.31));
                points[i] = new PointF(a + (float)x, line + (float)(Math.Sin(Math.PI * u) * swing * shape));
            }
            int shade = (int)(112 + 133 * Math.Min(1, voice * 6));
            using (var pen = new Pen(Color.FromArgb(shade, shade, shade), 1.7f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, points);
        }
        return bmp;
    }

    static GraphicsPath Round(float x, float y, float w, float h)
    {
        float d = Math.Min(w, h);
        var p = new GraphicsPath();
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void Push(Bitmap bmp)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen);
        IntPtr h = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, h);
        var size = bmp.Size;
        var src = Point.Empty;
        var blend = new Blend { alpha = (byte)(255 * opacity), format = 1 };
        UpdateLayeredWindow(Handle, screen, ref place, ref size, mem, ref src, 0, ref blend, 2);
        SelectObject(mem, old);
        DeleteObject(h);
        DeleteDC(mem);
        ReleaseDC(IntPtr.Zero, screen);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend { public byte op, flags, alpha, format; }

    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr w, IntPtr dst, ref Point pos, ref Size size, IntPtr src, ref Point from, int key, ref Blend b, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, int flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
}
