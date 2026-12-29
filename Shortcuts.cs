// Keyboard shortcuts that work in any app: one starts or ends a call, the other pauses. Also the window for choosing them.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Shortcuts : NativeWindow
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

    public const int Call = 0, Pause = 1;
    public static readonly string[] Names = { "Start or end a call", "Pause or resume" };
    static readonly string SavedAs = Path.Combine(Log.Dir, "shortcuts.txt");
    const int Trial = 9;

    readonly Action[] actions;
    readonly Keys[] keys = { Keys.None, Keys.Control | Keys.Alt | Keys.V };
    readonly bool[] live = new bool[2];
    ShortcutWindow window;
    public event Action Changed;

    public Shortcuts(Action onCall, Action onPause)
    {
        actions = new[] { onCall, onPause };
        if (File.Exists(SavedAs)) keys = File.ReadAllText(SavedAs).Split(',').Select(s => (Keys)int.Parse(s)).ToArray();
        CreateHandle(new CreateParams());
        Listen(true);
        for (int i = 0; i < 2; i++)
            if (keys[i] != Keys.None && !live[i]) Log.Write(Text(keys[i]) + " is taken by another app, so the shortcut to " + Names[i].ToLowerInvariant() + " is off");
    }

    public Keys this[int slot] { get { return keys[slot]; } }

    // What the menu shows: empty when the shortcut isn't working.
    public string Shown(int slot) { return live[slot] ? Text(keys[slot]) : ""; }

    bool Register(int id, Keys k)
    {
        uint mods = 0x4000;   // no auto-repeat
        if ((k & Keys.Alt) != 0) mods |= 1;
        if ((k & Keys.Control) != 0) mods |= 2;
        if ((k & Keys.Shift) != 0) mods |= 4;
        return RegisterHotKey(Handle, id, mods, (uint)(k & Keys.KeyCode));
    }

    // Off while a box is waiting for keys, so the current shortcuts can be pressed there too.
    public void Listen(bool on)
    {
        for (int i = 0; i < 2; i++)
        {
            if (live[i]) UnregisterHotKey(Handle, i);
            live[i] = on && keys[i] != Keys.None && Register(i, keys[i]);
        }
    }

    // Why these keys can't be used, or null if they can.
    public string Problem(int slot, Keys k)
    {
        Keys code = k & Keys.KeyCode;
        int held = new[] { Keys.Control, Keys.Alt, Keys.Shift }.Count(m => (k & m) != 0);
        if (code == Keys.F12 || k == (Keys.Alt | Keys.F4)) return "Windows needs that one. Try another.";
        if (code >= Keys.F13 && code <= Keys.F24) { }
        else if (code >= Keys.F1 && code <= Keys.F11) { if ((k & (Keys.Control | Keys.Alt)) == 0) return "Hold Ctrl or Alt too, so that key still works in other apps."; }
        else if (held < 2) return "Hold two of Ctrl, Alt and Shift, so it doesn't clash with other apps.";
        if (keys[1 - slot] == k) return "You already use that to " + Names[1 - slot].ToLowerInvariant() + ".";
        if (!Register(Trial, k)) return "Another app is using that. Try another.";
        UnregisterHotKey(Handle, Trial);
        return null;
    }

    public void Set(int slot, Keys k)
    {
        keys[slot] = k;
        File.WriteAllText(SavedAs, (int)keys[0] + "," + (int)keys[1]);
        Log.Write("Shortcut to " + Names[slot].ToLowerInvariant() + ": " + Text(k));
    }

    public void Refresh() { Listen(true); if (Changed != null) Changed(); }

    public static string Text(Keys k) { return k == Keys.None ? "None" : string.Join("+", Parts(k)); }

    public static IEnumerable<string> Parts(Keys k)
    {
        Keys code = k & Keys.KeyCode;
        if ((k & Keys.Control) != 0) yield return "Ctrl";
        if ((k & Keys.Alt) != 0) yield return "Alt";
        if ((k & Keys.Shift) != 0) yield return "Shift";
        yield return code.ToString().StartsWith("Oem") ? ((char)(MapVirtualKey((uint)code, 2) & 0x7FFF)).ToString() : new KeysConverter().ConvertToInvariantString(code);
    }

    public void Choose()
    {
        if (window == null || window.IsDisposed) window = new ShortcutWindow(this);
        window.Show();
        window.Activate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) actions[m.WParam.ToInt32()]();
        base.WndProc(ref m);
    }

    public void Release() { Listen(false); DestroyHandle(); }
}

class ShortcutWindow : Window
{
    const string Hint = "Click a box, then press the keys you want.";
    readonly Label note;

    public ShortcutWindow(Shortcuts shortcuts) : base(480, 262)
    {
        Text = "Always Voice";
        Heading("Keyboard shortcuts", 24, 16, 432);
        Note("These work in any app.", 24, 50, 432, 24);
        var done = new PillButton { Text = "Done", Primary = true };
        done.SetBounds(366, 208, 90, 34);
        done.Click += delegate { Close(); };
        for (int i = 0; i < 2; i++)
        {
            int slot = i;
            var name = new Label { Text = Shortcuts.Names[slot] };
            name.SetBounds(24, 97 + slot * 48, 150, 24);
            var box = new KeyBox { Value = shortcuts[slot], AccessibleName = Shortcuts.Names[slot] };
            box.SetBounds(180, 86 + slot * 48, 194, 38);
            var clear = new PillButton { Text = "Clear", AccessibleName = "Clear " + Shortcuts.Names[slot] };
            clear.SetBounds(384, 88 + slot * 48, 72, 34);
            box.GotFocus += delegate { shortcuts.Listen(false); box.Wait(); Say(Hint, false); };
            box.LostFocus += delegate { box.Value = shortcuts[slot]; shortcuts.Refresh(); };
            box.Pressed += delegate(Keys k)
            {
                string problem = k == Keys.None ? null : shortcuts.Problem(slot, k);
                if (problem != null) { box.Refuse(k); Say(problem, true); return; }
                shortcuts.Set(slot, k);
                done.Focus();   // the new shortcut works from here on
                Say(k == Keys.None ? "Cleared." : "Saved. You can try it now.", false);
            };
            clear.Click += delegate
            {
                shortcuts.Set(slot, Keys.None);
                box.Value = Keys.None;
                shortcuts.Refresh();
                Say("Cleared.", false);
            };
            Controls.AddRange(new Control[] { name, box, clear });
        }
        note = Note(Hint, 24, 196, 330, 58);
        note.TextAlign = ContentAlignment.MiddleLeft;
        Controls.Add(done);
        ActiveControl = done;
        FormClosed += delegate { shortcuts.Refresh(); };
    }

    void Say(string text, bool wrong)
    {
        note.Text = text;
        note.ForeColor = wrong ? Ui.Wrong : Ui.Soft;
    }
}

// Shows a shortcut as keys, and reports what is pressed while it has the focus.
class KeyBox : Control
{
    public event Action<Keys> Pressed;
    Keys value;
    bool waiting, refused;

    public KeyBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    public Keys Value { get { return value; } set { Set(value, false, false); } }
    public void Wait() { Set(value, true, false); }
    public void Refuse(Keys k) { Set(k, false, true); }

    void Set(Keys k, bool wait, bool refuse)
    {
        value = k;
        waiting = wait;
        refused = refuse;
        Text = wait ? "Press the keys..." : k == Keys.None ? "Not set" : string.Join("+", Shortcuts.Parts(k));   // also what screen readers say
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent.BackColor);
        Ui.Box(g, ClientRectangle, 7, Ui.Raised, refused ? Ui.Wrong : Focused ? Ui.Accent : Ui.Line, refused || Focused ? 2 : 1);
        const TextFormatFlags middle = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        if (waiting || value == Keys.None)
        {
            TextRenderer.DrawText(g, Text, Font, new Rectangle(10, 0, Width - 20, Height), Ui.Soft, middle);
            return;
        }
        int x = 7;
        foreach (string part in Shortcuts.Parts(value))
        {
            int wide = Math.Max(26, TextRenderer.MeasureText(part, Font).Width + 6);
            var cap = new Rectangle(x, 7, wide, Height - 14);
            Ui.Box(g, cap, 5, Ui.Hover, Ui.Line, 1);
            TextRenderer.DrawText(g, part, Font, cap, Ui.Text, middle | TextFormatFlags.HorizontalCenter);
            x += wide + 5;
        }
    }

    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        Keys code = k & Keys.KeyCode;
        if (k == Keys.Tab || k == (Keys.Shift | Keys.Tab) || k == Keys.Escape || k == Keys.Enter) return base.ProcessCmdKey(ref m, k);
        if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin) return true;
        Pressed(k == Keys.Back || k == Keys.Delete ? Keys.None : k);
        return true;
    }
}
