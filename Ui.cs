// The look shared by the app's windows, its menu and the installer. Follows Windows' light or dark setting.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class Ui
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);

    public static bool Dark;
    public static Color Back, Raised, Hover, Line, Text, Soft, Accent, Wrong;

    static Ui()
    {
        Use(WindowsIsDark());
        SystemEvents.UserPreferenceChanged += delegate { Use(WindowsIsDark()); };
    }

    static bool WindowsIsDark()
    {
        object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return light is int && (int)light == 0;
    }

    public static void Use(bool dark)
    {
        Dark = dark;
        Back = dark ? Color.FromArgb(32, 32, 35) : Color.FromArgb(250, 250, 252);
        Raised = dark ? Color.FromArgb(47, 47, 52) : Color.White;
        Hover = dark ? Color.FromArgb(60, 60, 66) : Color.FromArgb(236, 237, 241);
        Line = dark ? Color.FromArgb(74, 74, 82) : Color.FromArgb(214, 215, 221);
        Text = dark ? Color.FromArgb(243, 243, 246) : Color.FromArgb(28, 28, 32);
        Soft = dark ? Color.FromArgb(172, 172, 182) : Color.FromArgb(96, 97, 106);
        Accent = Color.FromArgb(0, 105, 217);
        Wrong = dark ? Color.FromArgb(255, 140, 130) : Color.FromArgb(186, 38, 38);
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Box(Graphics g, Rectangle r, float radius, Color fill, Color line, float width)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float inset = (width - 1) / 2;
        using (GraphicsPath p = Round(new RectangleF(r.X + inset, r.Y + inset, r.Width - width, r.Height - width), radius))
        using (var b = new SolidBrush(fill))
        using (var pen = new Pen(line, width)) { g.FillPath(b, p); g.DrawPath(pen, p); }
        g.SmoothingMode = SmoothingMode.Default;
    }

    static bool Tell(IntPtr h, int what, int value) { return DwmSetWindowAttribute(h, what, ref value, 4) == 0; }

    // Makes the title bar part of the window.
    public static void TitleBar(IntPtr h)
    {
        Tell(h, 20, Dark ? 1 : 0);
        Tell(h, 35, ColorTranslator.ToWin32(Back));
    }

    // Rounds a menu's corners. False before Windows 11.
    public static bool RoundMenu(IntPtr h) { Tell(h, 34, ColorTranslator.ToWin32(Line)); return Tell(h, 33, 2); }

    public static void Style(ToolStripDropDown menu)
    {
        var look = new MenuLook();
        menu.Renderer = look;
        menu.Font = new Font("Segoe UI", 9.75f);
        menu.Opening += delegate { menu.BackColor = Back; };
        menu.Padding = new Padding(4, 6, 4, 6);
        menu.Opened += delegate { look.Square = !RoundMenu(menu.Handle); };
        foreach (ToolStripMenuItem item in menu.Items.OfType<ToolStripMenuItem>())
        {
            item.Padding = new Padding(0, 5, 0, 5);
            if (item.HasDropDownItems) Style(item.DropDown);
        }
    }

    // Shows a message and returns the number of the button that was chosen, or -1 if it was closed.
    public static int Ask(string title, string text, params string[] choices)
    {
        using (var w = new Window(460, 190) { Text = "Always Voice", StartPosition = FormStartPosition.CenterScreen })
        {
            int answer = -1, right = 436;
            w.Heading(title, 24, 20, 412);
            w.Note(text, 24, 60, 412, 60);
            for (int i = choices.Length - 1; i >= 0; i--)
            {
                int me = i;
                var b = new PillButton { Text = choices[i], Primary = i == 0 };
                int wide = TextRenderer.MeasureText(choices[i], w.Font).Width + 36;
                b.SetBounds(right - wide, 136, wide, 34);
                right -= wide + 10;
                b.Click += delegate { answer = me; w.Close(); };
                w.Controls.Add(b);
                if (i == 0) { w.AcceptButton = b; w.ActiveControl = b; }
            }
            w.ShowDialog();
            return answer;
        }
    }
}

class Window : Form
{
    public Window(int width, int height)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 10);
        BackColor = Ui.Back;
        ForeColor = Ui.Text;
        ClientSize = new Size(width, height);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        KeyPreview = true;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Ui.TitleBar(Handle); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyData == Keys.Escape) Close(); }

    public Label Heading(string text, int x, int y, int width)
    {
        var l = new Label { Text = text, Font = new Font("Segoe UI Semibold", 15), UseMnemonic = false };
        l.SetBounds(x, y, width, 34);
        Controls.Add(l);
        return l;
    }

    public Label Note(string text, int x, int y, int width, int height)
    {
        var l = new Label { Text = text, ForeColor = Ui.Soft, UseMnemonic = false };
        l.SetBounds(x, y, width, height);
        Controls.Add(l);
        return l;
    }
}

class PillButton : Button
{
    bool over, down;
    public bool Primary;

    public PillButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Hand; }

    protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = down = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent.BackColor);
        Color fill = Primary ? (down ? ControlPaint.Dark(Ui.Accent, 0.02f) : over ? Color.FromArgb(22, 124, 235) : Ui.Accent) : over ? Ui.Hover : Ui.Raised;
        Color text = Primary ? Color.White : Ui.Text;
        if (!Enabled) { fill = Ui.Hover; text = Ui.Soft; }
        Ui.Box(e.Graphics, ClientRectangle, 7, fill, Primary || !Enabled ? fill : Ui.Line, 1);
        if (Focused && ShowFocusCues) Ui.Box(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3), 5, fill, text, 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

// A thin progress bar, from 0 to 100.
class SlimBar : Control
{
    int value;
    public int Value { set { this.value = value; Invalidate(); } }

    public SlimBar() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent.BackColor);
        Ui.Box(e.Graphics, ClientRectangle, Height / 2f - 1, Ui.Hover, Ui.Hover, 1);
        int wide = Math.Max(Height, Width * value / 100);
        Ui.Box(e.Graphics, new Rectangle(0, 0, wide, Height), Height / 2f - 1, Ui.Accent, Ui.Accent, 1);
    }
}

class MenuLook : ToolStripRenderer
{
    public bool Square = true;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Ui.Back); }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (!Square) return;   // Windows 11 draws its own
        using (var pen = new Pen(Ui.Line)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (e.Item.Enabled && (e.Item.Selected || e.Item.Pressed)) Ui.Box(e.Graphics, new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2), 5, Ui.Hover, Ui.Hover, 1);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        bool keys = e.Item is ToolStripMenuItem && e.Text == ((ToolStripMenuItem)e.Item).ShortcutKeyDisplayString;
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, new Rectangle(e.TextRectangle.X, 0, e.TextRectangle.Width, e.Item.Height), keys || !e.Item.Enabled ? Ui.Soft : Ui.Text, e.TextFormat | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle r = e.ImageRectangle;
        float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Ui.Dark ? Color.FromArgb(96, 176, 255) : Ui.Accent, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            e.Graphics.DrawLines(pen, new[] { new PointF(x - 4.5f, y), new PointF(x - 1.5f, y + 3.5f), new PointF(x + 5, y - 4) });
        e.Graphics.SmoothingMode = SmoothingMode.Default;
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        Rectangle r = e.ArrowRectangle;
        float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Ui.Soft, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            e.Graphics.DrawLines(pen, new[] { new PointF(x - 2, y - 4), new PointF(x + 2, y), new PointF(x - 2, y + 4) });
        e.Graphics.SmoothingMode = SmoothingMode.Default;
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (var pen = new Pen(Ui.Line)) e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
    }
}
