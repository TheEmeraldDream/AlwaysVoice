// A small button on the desktop, behind every window unless it is set to stay on top. Faint until the mouse is over it, unless a higher opacity is chosen.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class DesktopButton : Form
{
    delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
    [StructLayout(LayoutKind.Sequential)] struct Pair { public int X, Y; public Pair(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, ref Pair at, ref Pair size, IntPtr source, ref Pair from, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent cb, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder s, int max);

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    const int Side = 56;
    const double DanceTime = 2;   // seconds
    const float Live = 0.5f;
    public static readonly int[] Opacities = { 12, 25, 50, 75, 100 };   // percent
    static readonly string SavedAs = Path.Combine(Log.Dir, "button.txt");

    readonly Action clicked;
    readonly ContextMenuStrip menu;
    readonly Timer fade = new Timer { Interval = 20 }, settle = new Timer { Interval = 250 }, daily = new Timer { Interval = 600000 };
    readonly Timer dance = new Timer { Interval = 33 }, mood = new Timer();
    readonly Stopwatch dancing = new Stopwatch();
    readonly Random luck = new Random();
    readonly Bubble bubble;
    readonly WinEvent onForeground;   // held so it isn't collected while Windows still calls it
    readonly IntPtr hook;
    Color light = Color.Gray;
    Point grab, spot, home;   // home is where a dance started
    int move;
    DateTime cheered;
    double turn;   // how far a spin is, in radians
    DateTime lastClick;
    bool over, dragging, listening;
    float shown;

    public bool Wanted { get; private set; }
    public bool OnTop { get; private set; }
    public bool Animated { get; private set; }
    public int Resting { get; private set; }   // opacity in percent while the mouse is elsewhere

    public DesktopButton(Action onClick, ContextMenuStrip onRightClick)
    {
        clicked = onClick;
        menu = onRightClick;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(Side, Side);
        Cursor = Cursors.Hand;
        Text = "Always Voice button";

        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        spot = new Point(area.Right - Side - 40, area.Bottom - Side - 80);
        Wanted = true;
        Resting = Opacities[0];
        Animated = true;
        if (File.Exists(SavedAs))
        {
            int[] v = File.ReadAllText(SavedAs).Split(',').Select(int.Parse).ToArray();
            spot = new Point(v[0], v[1]);
            Wanted = v[2] == 1;
            if (v.Length > 3) Resting = v[3];
            if (v.Length > 4) OnTop = v[4] == 1;
            if (v.Length > 5) Animated = v[5] == 1;
        }
        shown = Goal();
        Place();

        fade.Tick += delegate
        {
            float goal = Goal(), step = goal - shown;
            shown = Math.Abs(step) < 0.02f ? goal : shown + step * 0.3f;
            if (shown == goal) fade.Stop();
            Draw();
        };
        // The desktop comes to the front a moment after it gets the focus, so check again shortly after.
        settle.Tick += delegate { settle.Stop(); Sink(); };
        onForeground = delegate { Sink(); settle.Stop(); settle.Start(); };
        hook = SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 0);
        daily.Tick += delegate { Draw(); };   // picks up the next look after midnight
        daily.Start();
        SystemEvents.DisplaySettingsChanged += Moved;

        bubble = new Bubble(this);
        move = luck.Next(3);
        dance.Tick += delegate { Step(); };
        mood.Tick += delegate
        {
            bool now = Animated && !listening && !over && !dragging && !bubble.Visible && !Busy();
            if (now) Dance();
            mood.Interval = now ? Rest() : Minutes(5, 10);
        };
        mood.Interval = Rest();
        mood.Start();
    }

    // Time until the next dance of its own accord: rare, less so around holidays.
    int Rest() { return Looks.Holiday(DateTime.Today) ? Minutes(60, 120) : Minutes(120, 240); }
    int Minutes(int from, int to) { return luck.Next(from * 60000, to * 60000); }

    // True while a full-screen app, game or presentation is up, or nobody is at the PC.
    static bool Busy() { int state; return SHQueryUserNotificationState(out state) == 0 && state < 5; }

    protected override CreateParams CreateParams
    {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08080080; return p; }   // layered, never takes focus, not in Alt+Tab
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override void OnShown(EventArgs e) { base.OnShown(e); Draw(); Sink(); }

    void Moved(object o, EventArgs e) { BeginInvoke((Action)delegate { StopDance(); Place(); Draw(); }); }

    // Uses the saved spot, or the main screen's corner while the saved spot is off screen.
    void Place()
    {
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        bool visible = Screen.AllScreens.Any(s => s.Bounds.Contains(new Rectangle(spot, Size)));
        Location = visible ? spot : new Point(area.Right - Side - 40, area.Bottom - Side - 80);
    }

    void Save() { File.WriteAllText(SavedAs, spot.X + "," + spot.Y + "," + (Wanted ? 1 : 0) + "," + Resting + "," + (OnTop ? 1 : 0) + "," + (Animated ? 1 : 0)); }

    public void Toggle()
    {
        Wanted = !Wanted;
        Save();
        StopDance();
        bubble.Dismiss();
        if (Wanted) { Show(); Draw(); Sink(); } else Hide();
    }

    public void ToggleOnTop()
    {
        OnTop = !OnTop;
        Save();
        if (!OnTop) SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, 0x13);
        Sink();
    }

    public void ToggleAnimated()
    {
        Animated = !Animated;
        Save();
        if (Animated) return;
        StopDance();
        bubble.Dismiss();
    }

    // Shows the speech bubble from the wake phrase until voice mode has started.
    public void Woke()
    {
        if (!Animated || !Visible) return;
        StopDance();
        OpenBubble();
    }
    public void Answered(bool started) { bubble.Finish(started); }

    // Keeps the speech bubble up while you or Claude speak on a call.
    public void Talk(bool on)
    {
        if (!on) bubble.Finish(true);
        else if (Animated && Visible) OpenBubble();
    }

    void OpenBubble()
    {
        bubble.Open();
        if (OnTop) SetWindowPos(bubble.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);
    }

    // Dances to what you said on a call. Asking for a dance always works, praise and holiday wishes only every two minutes.
    public void Cheer(string phrase)
    {
        if (!Animated || !listening || phrase != "dance" && DateTime.UtcNow - cheered < TimeSpan.FromMinutes(2)) return;
        cheered = DateTime.UtcNow;
        Dance();
    }

    // Hops, wiggles and spins, one of them each time.
    public void Dance()
    {
        if (!Visible || dance.Enabled) return;
        home = Location;
        move = (move + 1) % 3;
        dancing.Restart();
        dance.Start();
        fade.Start();
    }

    void Step()
    {
        double t = dancing.Elapsed.TotalSeconds / DanceTime, swell = Math.Sin(Math.PI * t);
        if (t >= 1) { StopDance(); return; }
        double x = 0, up = 0;
        if (move == 0) up = 14 * Math.Abs(Math.Sin(4 * Math.PI * t));
        else if (move == 1) { x = 7 * swell * Math.Sin(12 * Math.PI * t); up = 4 * Math.Abs(Math.Sin(12 * Math.PI * t)); }
        else { turn = 4 * Math.PI * t; up = 8 * swell; }
        Location = new Point(home.X + (int)Math.Round(x), home.Y - (int)Math.Round(up));
        Draw();
    }

    void StopDance()
    {
        if (!dance.Enabled) return;
        dance.Stop();
        turn = 0;
        Location = home;
        Draw();
        fade.Start();
    }

    public void SetResting(int percent)
    {
        Resting = percent;
        Save();
        fade.Start();
    }

    public void SetStatus(Color color, bool on)
    {
        light = color;
        listening = on;
        if (!IsHandleCreated) return;
        Draw();
        fade.Start();
    }

    // Stays above every app if the user chose that. Otherwise stays behind them, but just above the desktop when that is brought to the front (Win+D).
    void Sink()
    {
        IntPtr front = GetForegroundWindow();
        if (OnTop) { SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13); return; }
        if (front == Handle || front == menu.Handle) return;
        var name = new StringBuilder(64);
        GetClassName(front, name, 64);
        bool desktop = name.ToString() == "Progman" || name.ToString() == "WorkerW";
        IntPtr after = new IntPtr(1);   // the bottom
        if (desktop)
        {
            after = GetWindow(front, 3);   // the window just above the desktop
            if (after == Handle) return;
        }
        SetWindowPos(Handle, after, 0, 0, 0, 0, 0x13);   // no move, no resize, no focus
    }

    float Goal() { return over || dragging || dance.Enabled ? 1f : listening ? Math.Max(Live, Resting / 100f) : Resting / 100f; }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; fade.Start(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; fade.Start(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); StopDance(); grab = PointToClient(Cursor.Position); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left) return;
        if (Math.Abs(e.X - grab.X) > 5 || Math.Abs(e.Y - grab.Y) > 5) dragging = true;
        if (dragging) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y);
    }
    protected override void OnMove(EventArgs e) { base.OnMove(e); if (bubble != null && bubble.Visible) bubble.Follow(); }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { SetForegroundWindow(menu.Handle); menu.Show(Cursor.Position); return; }
        if (e.Button != MouseButtons.Left) return;
        if (!dragging)
        {
            bool again = DateTime.UtcNow - lastClick < TimeSpan.FromMilliseconds(SystemInformation.DoubleClickTime);
            lastClick = DateTime.UtcNow;
            if (!again) clicked();
            return;
        }
        dragging = false;
        spot = Location;
        Save();
        fade.Start();
    }

    public static Bitmap Picture(Color status, DateTime day, double turn = 0)
    {
        string[] look = Looks.For(day);
        var bmp = new Bitmap(Side, Side, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        using (var dark = new SolidBrush(Color.FromArgb(24, 26, 32)))
        using (var light = new SolidBrush(status))
        {
            for (int y = 0; y < look.Length; y++)
                for (int x = 0; x < look[y].Length; x++)
                    if (look[y][x] != ' ')
                        using (var ink = new SolidBrush(Looks.Colors[look[y][x]])) g.FillRectangle(ink, 1 + x * 3, 1 + y * 3, 3, 3);
            if (turn != 0) Turn(g, bmp, turn);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(dark, 41, 41, 14, 14);
            g.FillEllipse(light, 43, 43, 10, 10);
        }
        return bmp;
    }

    // Squeezes the character sideways, and shows its mirror image while it faces away, so it looks like it spins.
    static void Turn(Graphics g, Bitmap bmp, double turn)
    {
        float side = (float)Math.Cos(turn) * Side;
        if (Math.Abs(side) < 3) side = 3;
        using (var flat = (Bitmap)bmp.Clone())
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            if (side < 0) flat.RotateFlip(RotateFlipType.RotateNoneFlipX);
            side = Math.Abs(side);
            g.DrawImage(flat, (Side - side) / 2, 0, side, Side);
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }
    }

    void Draw() { using (Bitmap bmp = Picture(light, DateTime.Today, turn)) Put(Handle, bmp, Location, shown); }

    // Puts a picture with see-through parts on a layered window.
    public static void Put(IntPtr window, Bitmap bmp, Point place, double opacity)
    {
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen);
        IntPtr image = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(dc, image);
        var at = new Pair(place.X, place.Y);
        var size = new Pair(bmp.Width, bmp.Height);
        var from = new Pair(0, 0);
        var blend = new Blend { Alpha = (byte)(opacity * 255), Format = 1 };
        UpdateLayeredWindow(window, screen, ref at, ref size, dc, ref from, 0, ref blend, 2);
        SelectObject(dc, old);
        DeleteObject(image);
        DeleteDC(dc);
        ReleaseDC(IntPtr.Zero, screen);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.DisplaySettingsChanged -= Moved;
            UnhookWinEvent(hook);
            fade.Dispose();
            settle.Dispose();
            daily.Dispose();
            dance.Dispose();
            mood.Dispose();
            bubble.Dispose();
        }
        base.Dispose(disposing);
    }
}
