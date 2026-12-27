// Hands focus back to the app the user was in when another window comes forward.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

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
    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }

    readonly IntPtr previous = GetForegroundWindow();
    readonly List<IntPtr> open = new List<IntPtr>();   // windows on screen at the start, front to back
    readonly Dictionary<IntPtr, bool> covered = new Dictionary<IntPtr, bool>();   // the intruder's windows: was most of it hidden?
    readonly Func<int, bool> isIntruder;
    readonly bool active;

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

    // Returns focus and puts the intruding window back the way it was. Says what it did, or null if there was nothing to do.
    public string GiveBack()
    {
        IntPtr h = GetForegroundWindow();
        if (!active || h == IntPtr.Zero || h == previous || !isIntruder(Pid(h))) return null;
        if (!covered.ContainsKey(h)) { ShowWindow(h, 6); return "minimized again"; }   // it was minimized or closed

        uint pid, other = GetWindowThreadProcessId(h, out pid), me = GetCurrentThreadId();
        AttachThreadInput(me, other, true);
        SetForegroundWindow(previous);
        AttachThreadInput(me, other, false);
        Thread.Sleep(50);
        int place = open.IndexOf(h);
        if (place > 0) SetWindowPos(h, open[place - 1], 0, 0, 0, 0, 0x13);   // back under the window that was in front of it
        if (!covered[h]) return "left in view";
        if (GetForegroundWindow() == h) { ShowWindow(h, 6); return "minimized, it would not give up focus"; }
        return "put back behind your window";
    }
}
