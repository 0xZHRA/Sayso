// The small panel above the tray icon: which microphone to use, how loud it hears
// you, and whether Sayso starts with Windows. It closes when you click elsewhere.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public sealed class Panel : Form
{
    // Sizes in 96-dpi pixels.
    const int Wide = 320, Edge = 8, Row = 38, Head = 38, Gap = 9;
    static readonly Color Back = Color.FromArgb(38, 38, 38), Lit = Color.FromArgb(55, 55, 55);
    static readonly Color Ink = Color.FromArgb(236, 236, 236), Dim = Color.FromArgb(150, 150, 150);

    readonly Timer timer = new Timer { Interval = 30 };
    readonly StringFormat line = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
    List<Mic.Device> mics = new List<Mic.Device>();       // the first is "Windows default"
    IMic open;                      // listens while the panel is open, only for the level
    volatile float loud;
    float level;
    bool deaf;                      // the chosen microphone could not be opened
    bool starts;
    int over = -1;
    float scale = 1;

    public DateTime ClosedAt;       // the click that closes the panel is often on the tray icon

    public Panel()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        BackColor = Back;
        Text = "Sayso";
        timer.Tick += delegate
        {
            level += (loud - level) * (loud > level ? 0.6f : 0.15f);
            Invalidate();
        };
    }

    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x80; return p; }     // not in Alt+Tab
    }

    public void Open()
    {
        Fill();
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        int gap = (int)(10 * scale);
        Location = new Point(Math.Max(area.Left + gap, Math.Min(area.Right - Width - gap, Cursor.Position.X - Width / 2)), area.Bottom - Height - gap);
        Show();
        Activate();
        Listen();
        timer.Start();
    }

    // Reads the current choices and takes the matching size.
    public void Fill()
    {
        mics = Mic.List();
        mics.Insert(0, new Mic.Device { Id = "", Name = "Windows default" });
        starts = Settings.StartsWithWindows;
        over = -1;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        ClientSize = new Size((int)(Wide * scale), (int)((Head + mics.Count * Row + 2 * Gap + Row + Edge) * scale));
        int round = 2;
        try { DwmSetWindowAttribute(Handle, 33, ref round, 4); } catch (Exception) { }     // round corners on Windows 11
    }

    void Listen()
    {
        Quiet();
        try
        {
            open = new Mic();
            open.Start(delegate(float[] s, int n)
            {
                double e = 0;
                for (int i = 0; i < n; i++) e += s[i] * s[i];
                double db = 10 * Math.Log10(e / Math.Max(1, n) + 1e-9);
                loud = (float)Math.Max(0, Math.Min(1, (db + 60) / 45));
            });
            deaf = false;
        }
        catch (Exception) { open = null; deaf = true; }
    }

    void Quiet()
    {
        if (open != null) open.Stop();
        open = null;
        loud = level = 0;
    }

    // Also called when a dictation starts, which needs the microphone for itself.
    public void Shut()
    {
        if (!Visible) return;
        timer.Stop();
        Quiet();
        ClosedAt = DateTime.UtcNow;
        Hide();
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Shut(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int now = Chosen(), last = mics.Count;             // the last row is the switch
        if (e.KeyCode == Keys.Escape) Shut();
        else if (e.KeyCode == Keys.Down) { over = Math.Min(last, (over < 0 ? now : over) + 1); Invalidate(); }
        else if (e.KeyCode == Keys.Up) { over = Math.Max(0, (over < 0 ? now : over) - 1); Invalidate(); }
        else if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && over >= 0) Pick(over);
        else base.OnKeyDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e) { over = RowAt(e.Y); Cursor = over < 0 ? Cursors.Default : Cursors.Hand; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = -1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Pick(RowAt(e.Y)); }

    void Pick(int row)
    {
        if (row < 0) return;
        if (row < mics.Count) { Settings.Microphone = mics[row].Id; Listen(); }
        else { Settings.StartsWithWindows = !starts; starts = Settings.StartsWithWindows; }
        Invalidate();
    }

    // A chosen microphone that is not connected right now falls back to the default.
    int Chosen()
    {
        string id = Settings.Microphone;
        return Math.Max(0, mics.FindIndex(delegate(Mic.Device m) { return m.Id == id; }));
    }

    RectangleF RowBox(int i)
    {
        return new RectangleF(Edge, Head + i * Row + (i == mics.Count ? 2 * Gap : 0), Wide - 2 * Edge, Row);
    }

    int RowAt(int y)
    {
        for (int i = 0; i <= mics.Count; i++) if (y / scale >= RowBox(i).Top && y / scale < RowBox(i).Bottom) return i;
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.ScaleTransform(scale, scale);
        int chosen = Chosen();
        using (var font = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var small = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(Ink))
        using (var dim = new SolidBrush(Dim))
        using (var lit = new SolidBrush(Lit))
        using (var pen = new Pen(Ink, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawString(deaf ? "Microphone: can't open this one" : "Microphone", small, dim, new RectangleF(Edge + 9, 8, Wide - 40, Head - 10), line);
            for (int i = 0; i <= mics.Count; i++)
            {
                var r = RowBox(i);
                if (i == over) using (var p = Round(r.X, r.Y + 1, r.Width, r.Height - 2, 7)) g.FillPath(lit, p);
                bool mic = i < mics.Count;
                float right = i == chosen || !mic ? 62 : 14;
                g.DrawString(mic ? mics[i].Name : "Start with Windows", font, ink, new RectangleF(r.X + (mic ? 32 : 9), r.Y, r.Width - (mic ? 32 : 9) - right, r.Height), line);
                float y = r.Y + r.Height / 2;
                if (i == chosen)
                {
                    g.DrawLines(pen, new[] { new PointF(r.X + 13, y), new PointF(r.X + 17, y + 4), new PointF(r.X + 24, y - 4.5f) });
                    // The voice string again, as loud as this microphone hears you.
                    var s = new PointF[23];
                    double t = Environment.TickCount / 1000.0 * 9;
                    for (int k = 0; k < s.Length; k++) s[k] = new PointF(r.Right - 56 + 2 * k, y + (float)(Math.Sin(Math.PI * k / 22) * Math.Sin(k * 0.62 - t) * 10 * level));
                    int shade = (int)(112 + 124 * Math.Min(1, level * 3));
                    using (var w = new Pen(Color.FromArgb(shade, shade, shade), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(w, s);
                }
                if (!mic)
                {
                    using (var rule = new Pen(Color.FromArgb(62, 62, 62))) g.DrawLine(rule, r.X + 9, r.Y - Gap, r.Right - 9, r.Y - Gap);
                    using (var track = Round(r.Right - 46, y - 10, 36, 20, 10))
                    using (var on = new SolidBrush(starts ? Ink : Color.FromArgb(84, 84, 84)))
                    using (var knob = new SolidBrush(starts ? Back : Dim))
                    {
                        g.FillPath(on, track);
                        g.FillEllipse(knob, r.Right - (starts ? 27 : 43), y - 7, 14, 14);
                    }
                }
            }
        }
    }

    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        float d = 2 * r;
        var p = new GraphicsPath();
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
}
