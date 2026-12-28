using System.Drawing.Drawing2D;
using System.Media;
using System.Runtime.InteropServices;

namespace InstantReplay.Tray;

/// <summary>A short message in the corner. It never takes focus or clicks, and recordings do not show it.</summary>
sealed class Toast : Form
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2500 };
    static readonly SoundPlayer chime = new(Chime());
    string title = "", detail = "";
    Color accent;

    public Toast()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(24, 24, 27);
        Opacity = 0.95;
        DoubleBuffered = true;
        timer.Tick += (_, _) => { timer.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000 | 0x8; // no activate, tool window, click-through, layered, topmost
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowDisplayAffinity(Handle, 0x11 /* WDA_EXCLUDEFROMCAPTURE */);
    }

    public void Show(string title, string detail, Color accent)
    {
        (this.title, this.detail, this.accent) = (title, detail, accent);
        AccessibleName = $"{title} {detail}";
        var area = Screen.PrimaryScreen!.WorkingArea;
        float scale = DeviceDpi / 96f;
        Size = new Size((int)(320 * scale), (int)((detail.Length > 0 ? 68 : 46) * scale));
        Location = new Point(area.Right - Width - (int)(16 * scale), area.Bottom - Height - (int)(16 * scale));
        timer.Stop();
        if (!Visible) Show();
        SetWindowPos(Handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* keep size, place and focus */);
        Invalidate();
        timer.Start();
    }

    public static void PlayChime() => chime.Play();

    protected override void OnPaint(PaintEventArgs e)
    {
        float scale = DeviceDpi / 96f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(accent)) e.Graphics.FillRectangle(brush, 0, 0, 4 * scale, Height);
        using var bold = new Font("Segoe UI Semibold", 11);
        using var normal = new Font("Segoe UI", 9);
        int left = (int)(16 * scale), width = Width - left - (int)(12 * scale);
        const TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(e.Graphics, title, bold, new Rectangle(left, (int)(11 * scale), width, (int)(24 * scale)), Color.White, flags);
        TextRenderer.DrawText(e.Graphics, detail, normal, new Rectangle(left, (int)(37 * scale), width, (int)(20 * scale)), Color.Silver, flags);
    }

    /// <summary>Two soft rising notes as a WAV file.</summary>
    static MemoryStream Chime()
    {
        const int rate = 44100, frames = rate * 26 / 100;
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
        {
            w.Write("RIFF"u8); w.Write(36 + frames * 2); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(frames * 2);
            for (int i = 0; i < frames; i++)
            {
                double t = (double)i / rate, note = t < 0.09 ? t : t - 0.09;
                double fade = Math.Min(1, note / 0.005) * Math.Exp(-note * 18);
                w.Write((short)(5000 * fade * Math.Sin(2 * Math.PI * (t < 0.09 ? 880 : 1318.5) * t)));
            }
        }
        stream.Position = 0;
        return stream;
    }

    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
