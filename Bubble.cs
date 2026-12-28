// A small speech bubble with three moving dots beside the desktop button, shown while voice mode starts and while someone speaks on a call. Clicks pass through it.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

class Bubble : Form
{
    // Each character is one 3 x 3 pixel square, in the colors of the button's character.
    static readonly string[] Shape = {
        "  kkkkkkkkkkkkkk  ",
        " kwwwwwwwwwwwwwwk ",
        "kwwwwwwwwwwwwwwwwk",
        "kwwwwwwwwwwwwwwwwk",
        "kwwwwwwwwwwwwwwwwk",
        "kwwwwwwwwwwwwwwwwk",
        "kwwwwwwwwwwwwwwwwk",
        " kwwwwwwwwwwwwwwk ",
        "  kkwwkkkkkkkkkk  ",
        "   kwk            ",
        "   kk             " };
    const int Wide = 54, High = 33;
    const double Shortest = 1.8, FadeIn = 0.12, FadeOut = 0.2;   // seconds

    readonly Form button;
    readonly Timer beat = new Timer { Interval = 33 };
    readonly Stopwatch since = new Stopwatch();
    double closeAt;
    bool mirrored, below;

    public Bubble(Form beside)
    {
        button = beside;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(Wide, High);
        Text = "Always Voice bubble";
        beat.Tick += delegate { Draw(); };
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x080800A0; return p; }   // layered, click-through, never takes focus, not in Alt+Tab
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    public void Open()
    {
        closeAt = double.MaxValue;
        if (Visible) return;
        Owner = button;   // keeps it right above the button, on top or not
        since.Restart();
        Follow();
        Show();
        Draw();
        beat.Start();
    }

    // Goes away at once if voice mode did not start.
    public void Finish(bool started)
    {
        double now = since.Elapsed.TotalSeconds;
        if (Visible && closeAt == double.MaxValue) closeAt = started ? Math.Max(now, Shortest) : now;
    }

    public void Dismiss() { beat.Stop(); Hide(); }

    // Above the character's head, or on another side where the screen ends.
    public void Follow()
    {
        Rectangle b = button.Bounds, screen = Screen.FromRectangle(b).Bounds;
        int head = Array.FindIndex(Looks.For(DateTime.Today), row => row.Trim() != "") * 3;
        mirrored = b.Left + 20 + Wide > screen.Right;
        below = b.Top + head - High < screen.Top;
        Location = new Point(mirrored ? b.Right - 20 - Wide : b.Left + 20, below ? b.Bottom : b.Top + head - High);
    }

    public static Bitmap Picture(double seconds)
    {
        var bmp = new Bitmap(Wide, High, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            for (int y = 0; y < Shape.Length; y++)
                for (int x = 0; x < Shape[y].Length; x++)
                    if (Shape[y][x] != ' ')
                        using (var ink = new SolidBrush(Looks.Colors[Shape[y][x]])) g.FillRectangle(ink, x * 3, y * 3, 3, 3);
            int up = (int)(seconds / 0.2) % 4;   // the fourth beat is a rest
            for (int i = 0; i < 3; i++)
                using (var ink = new SolidBrush(Looks.Colors[i == up ? 'o' : 'e'])) g.FillRectangle(ink, 12 + i * 12, i == up ? 9 : 12, 6, 6);
        }
        return bmp;
    }

    void Draw()
    {
        double now = since.Elapsed.TotalSeconds, left = 1 - (now - closeAt) / FadeOut;
        if (left <= 0) { Dismiss(); return; }
        using (Bitmap bmp = Picture(now))
        {
            if (mirrored) bmp.RotateFlip(RotateFlipType.RotateNoneFlipX);
            if (below) bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);
            DesktopButton.Put(Handle, bmp, Location, Math.Min(Math.Min(1, left), now / FadeIn));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) beat.Dispose();
        base.Dispose(disposing);
    }
}
