using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TommyFries;

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(23, 23, 26);
    public static readonly Color Side = Color.FromArgb(30, 30, 34);
    public static readonly Color Hover = Color.FromArgb(42, 42, 48);
    public static readonly Color Selected = Color.FromArgb(50, 47, 40);
    public static readonly Color Field = Color.FromArgb(40, 40, 46);
    public static readonly Color Line = Color.FromArgb(52, 52, 58);
    public static readonly Color Text = Color.FromArgb(237, 237, 237);
    public static readonly Color Sub = Color.FromArgb(150, 150, 160);
    public static readonly Color Fry = Color.FromArgb(245, 184, 46);
    public static readonly Color Ketchup = Color.FromArgb(215, 55, 47);
    public static readonly Color Live = Color.FromArgb(76, 195, 138);

    public static readonly string[] Palette =
        { "#F5B82E", "#D7372F", "#4C9BE8", "#4CC38A", "#B57BE8", "#E8884C", "#E84C9B", "#4CD3D3" };
}

static class Native
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void DarkTitle(IntPtr hwnd)
    {
        int on = 1;
        try { DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); } catch { }
    }
}

static class Ui
{
    public static ContextMenuStrip Menu() => new()
    {
        BackColor = Theme.Side,
        ForeColor = Theme.Text,
        Font = new Font("Segoe UI", 9.5f),
        ShowImageMargin = true,
    };

    public static void Round(Control c, int radius)
    {
        void apply()
        {
            if (c.Width <= 0 || c.Height <= 0) return;
            using var p = RoundRect(new Rectangle(0, 0, c.Width, c.Height), radius);
            c.Region = new Region(p);
        }
        c.Resize += (_, _) => apply();
        apply();
    }

    public static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Button FlatButton(string text, Color fore, Color back, Font font)
    {
        var b = new Button
        {
            Text = text, ForeColor = fore, BackColor = back, Font = font,
            FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, TabStop = false, UseMnemonic = false,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        b.FlatAppearance.MouseDownBackColor = Theme.Selected;
        return b;
    }

    public static TextBox Field(Font font) => new()
    {
        BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = font,
    };

    /// <summary>Small dark one-line input box. Returns null on cancel.</summary>
    public static string? Prompt(IWin32Window owner, string title, string label, string initial)
    {
        using var f = new DarkDialog(title);
        float k = f.DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * k);
        f.ClientSize = new Size(S(420), S(140));

        var lbl = new Label { Text = label, ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(14)) };
        var box = Field(new Font("Segoe UI", 10f));
        box.Text = initial;
        box.SetBounds(S(16), S(38), S(388), S(28));
        var ok = FlatButton("OK", Color.Black, Theme.Fry, new Font("Segoe UI Semibold", 9.5f));
        ok.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 205, 90);
        ok.SetBounds(S(222), S(92), S(88), S(32));
        ok.DialogResult = DialogResult.OK;
        var cancel = FlatButton("Cancel", Theme.Text, Theme.Field, new Font("Segoe UI", 9.5f));
        cancel.SetBounds(S(316), S(92), S(88), S(32));
        cancel.DialogResult = DialogResult.Cancel;

        f.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
    }
}

class DarkDialog : Form
{
    public DarkDialog(string title)
    {
        Text = title;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Side;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.DarkTitle(Handle);
    }
}

sealed class DarkColors : ProfessionalColorTable
{
    public override Color MenuBorder => Theme.Line;
    public override Color MenuItemBorder => Theme.Hover;
    public override Color MenuItemSelected => Theme.Hover;
    public override Color MenuItemSelectedGradientBegin => Theme.Hover;
    public override Color MenuItemSelectedGradientEnd => Theme.Hover;
    public override Color MenuItemPressedGradientBegin => Theme.Selected;
    public override Color MenuItemPressedGradientEnd => Theme.Selected;
    public override Color ToolStripDropDownBackground => Theme.Side;
    public override Color ImageMarginGradientBegin => Theme.Side;
    public override Color ImageMarginGradientMiddle => Theme.Side;
    public override Color ImageMarginGradientEnd => Theme.Side;
    public override Color SeparatorDark => Theme.Line;
    public override Color SeparatorLight => Theme.Side;
    public override Color CheckBackground => Theme.Side;
    public override Color CheckSelectedBackground => Theme.Hover;
    public override Color CheckPressedBackground => Theme.Hover;
}

sealed class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item.ForeColor != Theme.Ketchup)
            e.TextColor = e.Item.Enabled ? Theme.Text : Color.FromArgb(95, 95, 102);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Sub;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        using var f = new Font("Segoe MDL2 Assets", 9f);
        TextRenderer.DrawText(e.Graphics, "", f, r, Theme.Fry,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>
/// Owner-drawn ListBox that paints into a back buffer. The stock ListBox erases its background and then
/// draws each row straight to the screen, so every repaint (hover, unread badge, wake/sleep dot) blinks.
/// </summary>
sealed class SmoothList : ListBox
{
    public SmoothList()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, e.ClipRectangle);
        for (int i = Math.Max(0, TopIndex); i < Items.Count; i++)
        {
            var r = GetItemRectangle(i);
            if (r.Top > ClientSize.Height) break;
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, r, i, DrawItemState.Default));
        }
        Overlay?.Invoke(e.Graphics);
    }

    /// <summary>Drawn on top of the rows in the same buffered pass (drag-and-drop marker).</summary>
    public event Action<Graphics>? Overlay;

    protected override void OnPaintBackground(PaintEventArgs e) { }   // all painting happens in OnPaint
}

/// <summary>Label that redraws through a back buffer, so a changing number never blinks.</summary>
sealed class SmoothLabel : Label
{
    public SmoothLabel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }
}
