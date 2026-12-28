// Hands focus back to the app the user was in when another window comes forward.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

class FocusKeeper
{
    delegate bool EnumProc(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool on);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Edges r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out Edges value, int size);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] static extern void NotifyWinEvent(uint what, IntPtr h, int obj, int child);
    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }

    readonly IntPtr previous = GetForegroundWindow();
    readonly List<IntPtr> open = new List<IntPtr>();   // windows on screen at the start, front to back
    readonly Dictionary<IntPtr, bool> covered = new Dictionary<IntPtr, bool>();   // the intruder's windows: was most of it hidden?
    readonly Func<int, bool> isIntruder;
    readonly bool active;
    const int Layered = 0x80000, ClickThrough = 0x20;
    IntPtr ghost;   // the intruder's window while it is raised unseen
    int style;
    uint key, mode;   // how the window was layered before, if it was
    byte alpha;
    bool wasMinimized;

    // Remembers the current window and the order of the others. Does nothing later if the user is already in the intruding app.
    public FocusKeeper(Func<int, bool> intruder)
    {
        isIntruder = intruder;
        active = previous != IntPtr.Zero && !intruder(Pid(previous));
        EnumWindows((h, p) =>
        {
            int cloaked;
            DwmGetWindowAttribute(h, 14, out cloaked, 4);
            bool topmost = (GetWindowLong(h, -20) & 8) != 0;
            if (IsWindowVisible(h) && !IsIconic(h) && cloaked == 0 && !topmost) open.Add(h);
            return true;
        }, IntPtr.Zero);
        for (int i = 0; i < open.Count; i++)
        {
            if (!intruder(Pid(open[i]))) continue;
            Rectangle mine = Area(open[i]);
            covered[open[i]] = open.Take(i).Select(h => Rectangle.Intersect(Area(h), mine)).Any(x => x.Width * x.Height * 2 > mine.Width * mine.Height);
        }
    }

    static int Pid(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return (int)pid; }
    static Rectangle Area(IntPtr h) { Edges r; GetWindowRect(h, out r); return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom); }

    // True if no part of the window can be seen, which is when Chromium apps stop updating what they show.
    bool OutOfSight(IntPtr h)
    {
        if (IsIconic(h)) return true;
        int place = open.IndexOf(h);
        if (place < 0) return false;
        using (var seen = new Region(Visible(h)))
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
        {
            seen.Intersect(Screen.FromHandle(h).WorkingArea);
            foreach (IntPtr above in open.Take(place)) if (Covers(above)) seen.Exclude(Visible(above));
            return seen.IsEmpty(g);
        }
    }
    static bool Covers(IntPtr h)
    {
        uint key, mode;
        byte alpha;
        int now = GetWindowLong(h, -20);
        if ((now & ClickThrough) != 0) return false;
        return (now & Layered) == 0 || !GetLayeredWindowAttributes(h, out key, out alpha, out mode) || (mode & 2) == 0 || alpha == 255;
    }
    static Rectangle Visible(IntPtr h)
    {
        Edges r;
        return DwmGetWindowAttribute(h, 9, out r, 16) == 0 ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Area(h);
    }

    // Brings the window to the top fully transparent and without focus, so its app wakes up and the user sees nothing.
    public bool RaiseUnseen(IntPtr h, bool always)
    {
        if (!active || ghost != IntPtr.Zero || !always && !OutOfSight(h)) return false;
        style = GetWindowLong(h, -20);
        mode = 0;
        if ((style & Layered) != 0) GetLayeredWindowAttributes(h, out key, out alpha, out mode);
        wasMinimized = IsIconic(h);
        ghost = h;
        SetWindowLong(h, -20, style | Layered | ClickThrough);
        if (!SetLayeredWindowAttributes(h, 0, 0, 2)) { ghost = IntPtr.Zero; Uncover(h); return false; }
        if (wasMinimized) ShowWindow(h, 4);
        SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x13);
        NotifyWinEvent(0x000B, h, 0, 0);   // Chromium looks again at what is covered when a window finishes moving
        return true;
    }

    // Puts it back where it was and makes it visible again.
    public void Lower()
    {
        if (ghost == IntPtr.Zero) return;
        IntPtr h = ghost;
        ghost = IntPtr.Zero;
        bool taken = GetForegroundWindow() == h;
        SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, 0x13);
        if (!taken)
        {
            int place = open.IndexOf(h);
            if (wasMinimized) ShowWindow(h, 7);
            else if (place > 0) SetWindowPos(h, open[place - 1], 0, 0, 0, 0, 0x13);
            Thread.Sleep(300);   // let the minimize animation end unseen
        }
        Uncover(h);
        NotifyWinEvent(0x000B, h, 0, 0);
    }

    void Uncover(IntPtr h)
    {
        if ((style & Layered) != 0)
        {
            if (mode != 0) SetLayeredWindowAttributes(h, key, alpha, mode);
            else SetLayeredWindowAttributes(h, 0, 255, 2);
        }
        SetWindowLong(h, -20, style);
    }

    // Repairs a window left transparent because this app was killed halfway.
    public static void Repair(IntPtr h)
    {
        uint key, flags;
        byte alpha;
        int now = GetWindowLong(h, -20), both = Layered | ClickThrough;
        if ((now & both) != both || !GetLayeredWindowAttributes(h, out key, out alpha, out flags) || alpha != 0) return;
        SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, 0x13);
        SetLayeredWindowAttributes(h, 0, 255, 2);
        SetWindowLong(h, -20, now & ~ClickThrough);
    }

    // Returns focus and puts the intruding window back the way it was. Says what it did, or null if there was nothing to do.
    public string GiveBack()
    {
        IntPtr h = GetForegroundWindow();
        if (!active || h == IntPtr.Zero || h == previous || !isIntruder(Pid(h))) return null;
        if (h != ghost && !covered.ContainsKey(h)) { ShowWindow(h, 6); return "minimized again"; }   // it was minimized or closed

        uint pid, other = GetWindowThreadProcessId(h, out pid), me = GetCurrentThreadId();
        AttachThreadInput(me, other, true);
        SetForegroundWindow(previous);
        AttachThreadInput(me, other, false);
        if (h == ghost) return "kept out of sight";
        Thread.Sleep(50);
        int place = open.IndexOf(h);
        if (place > 0) SetWindowPos(h, open[place - 1], 0, 0, 0, 0, 0x13);   // back under the window that was in front of it
        if (!covered[h]) return "left in view";
        if (GetForegroundWindow() == h) { ShowWindow(h, 6); return "minimized, it would not give up focus"; }
        return "put back behind your window";
    }
}
