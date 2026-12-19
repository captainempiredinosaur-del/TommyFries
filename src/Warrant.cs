using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace TommyFries;

/// <summary>Panel that paints without flicker (used for the Search Warrant button and its tab strip).</summary>
sealed class BufferedPanel : Panel
{
    public BufferedPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }
}

/// <summary>
/// Search Warrant: a browsing space with tabs and one cookie jar of its own. It is sealed off from every
/// account exactly like accounts are from each other (its own engine profile), and all its tabs share it.
/// Each tab is a Session like an account's, so the address bar, back/forward, ad blocking, popups,
/// "never log out" and sleeping all work the same way.
/// </summary>
sealed partial class MainForm
{
    public const string WarrantProfile = "search-warrant";
    const string WarrantName = "Search Warrant";

    BufferedPanel warrantBtn = null!, tabStrip = null!;
    bool warrantHover;
    int tabHover = -1;
    bool tabCloseHover, plusHover;

    List<Account> Tabs => store.Data.Warrant.Tabs;
    bool IsTab(Account a) => store.Data.Warrant.Tabs.Contains(a);
    bool WarrantOpen => current != null && !current.Dead && IsTab(current.Account);

    string SearchHome => Uri.TryCreate(store.Data.SearchUrl, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}/" : "https://duckduckgo.com/";

    /// <summary>Builds the button above the sections and the tab strip above the page.</summary>
    void BuildWarrant(Panel side, Control list)
    {
        // Tabs saved by an older or damaged file: make sure every one is usable.
        Tabs.RemoveAll(t => string.IsNullOrWhiteSpace(t.Id));
        foreach (var t in Tabs) { t.Name = WarrantName; t.Group = "warrant"; if (string.IsNullOrEmpty(t.HomeUrl)) t.HomeUrl = SearchHome; }

        warrantBtn = new BufferedPanel { Dock = DockStyle.Top, Height = S(50), BackColor = Theme.Side, Cursor = Cursors.Hand };
        warrantBtn.Paint += PaintWarrantButton;
        warrantBtn.MouseEnter += (_, _) => { warrantHover = true; warrantBtn.Invalidate(); };
        warrantBtn.MouseLeave += (_, _) => { warrantHover = false; warrantBtn.Invalidate(); };
        warrantBtn.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OpenWarrant();
            else if (e.Button == MouseButtons.Right) WarrantMenu().Show(warrantBtn, e.Location);
        };
        tips.SetToolTip(warrantBtn, "Search Warrant: browse in tabs with a cookie jar of its own,\nsealed off from all your accounts.  (Ctrl+T new tab)");
        side.Controls.Add(warrantBtn);
        side.Controls.SetChildIndex(warrantBtn, side.Controls.GetChildIndex(list) + 1);   // docks right under the title

        tabStrip = new BufferedPanel { Dock = DockStyle.Top, Height = S(36), BackColor = Theme.Side, Visible = false };
        tabStrip.Paint += PaintTabStrip;
        tabStrip.MouseMove += (_, e) => TabHoverAt(e.Location);
        tabStrip.MouseLeave += (_, _) => { tabHover = -1; tabCloseHover = plusHover = false; tabStrip.Invalidate(); };
        tabStrip.MouseUp += (_, e) => TabClick(e);
    }

    // ------------------------------------------------------------------ open / tabs

    void OpenWarrant()
    {
        if (Tabs.Count == 0) { NewTab(); return; }
        var t = Tabs.FirstOrDefault(x => x.Id == store.Data.Warrant.ActiveTabId) ?? Tabs[0];
        ShowAccount(t);
    }

    Account NewTab(string? url = null, Account? after = null)
    {
        var t = new Account
        {
            Id = "sw-" + Guid.NewGuid().ToString("N")[..8], Name = WarrantName, Group = "warrant",
            HomeUrl = SearchHome, LastUrl = url, Color = "#F5B82E",
        };
        int at = after != null ? Tabs.IndexOf(after) + 1 : Tabs.Count;
        Tabs.Insert(Math.Clamp(at, 0, Tabs.Count), t);
        store.Save();
        ShowAccount(t);
        return t;
    }

    async Task CloseTab(Account t)
    {
        int i = Tabs.IndexOf(t);
        if (i < 0) return;
        if (current?.Account == t)
        {
            if (Tabs.Count == 1) NewTab();                                   // the warrant always keeps one tab
            else ShowAccount(Tabs[i + 1 < Tabs.Count ? i + 1 : i - 1]);
        }
        Tabs.Remove(t);
        if (icons.Remove(t.Id, out var img)) img.Dispose();
        if (sessions.TryGetValue(t.Id, out var s)) await Unload(s);            // saves its cookies first
        store.Save();
        UpdateWarrantUi();
    }

    void CycleTab(int d)
    {
        if (!WarrantOpen || Tabs.Count < 2) return;
        int i = Tabs.IndexOf(current!.Account);
        ShowAccount(Tabs[(i + d + Tabs.Count) % Tabs.Count]);
    }

    async Task CloseAllTabs()
    {
        var keep = NewTab();
        foreach (var t in Tabs.Where(x => x != keep).ToList()) await CloseTab(t);
    }

    async Task ClearWarrant()
    {
        if (MessageBox.Show(this,
                "Clear the Search Warrant's cookies, logins and site data?\n\nYour accounts are not touched. Open tabs stay open.",
                "TommyFries", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        OpenWarrant();
        var s = current;
        if (s == null || !IsTab(s.Account)) return;
        try
        {
            await s.Ready.Task;
            await s.Core.Profile.ClearBrowsingDataAsync();
            foreach (var x in sessions.Values.Where(x => IsTab(x.Account) && x.IsReady)) x.Core.Reload();
        }
        catch { }
    }

    ContextMenuStrip WarrantMenu()
    {
        var m = Ui.Menu();
        m.Items.Add("New tab   (Ctrl+T)", null, (_, _) => NewTab());
        m.Items.Add("Close all tabs", null, async (_, _) => await CloseAllTabs());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Clear Search Warrant cookies and data…", null, async (_, _) => await ClearWarrant());
        var ai = new ToolStripMenuItem("Let AI use Search Warrant (MCP)") { Checked = store.Data.Mcp.Allowed.Contains(WarrantProfile), CheckOnClick = true };
        ai.CheckedChanged += (_, _) =>
        {
            store.Data.Mcp.Allowed.Remove(WarrantProfile);
            if (ai.Checked) store.Data.Mcp.Allowed.Add(WarrantProfile);
            store.Save();
        };
        m.Items.Add(ai);
        return m;
    }

    void UpdateWarrantUi()
    {
        bool on = WarrantOpen;
        if (tabStrip.Visible != on) tabStrip.Visible = on;
        tabStrip.Invalidate();
        warrantBtn.Invalidate();
    }

    string TabTitle(Account t)
    {
        if (sessions.TryGetValue(t.Id, out var s) && s.IsReady && !string.IsNullOrWhiteSpace(s.Core.DocumentTitle))
            return s.Core.DocumentTitle;
        string? u = t.LastUrl ?? t.HomeUrl;
        if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            return uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host;
        return "New tab";
    }

    // ------------------------------------------------------------------ drawing

    void PaintWarrantButton(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        bool open = WarrantOpen;
        var r = new Rectangle(S(10), S(6), warrantBtn.Width - S(20), warrantBtn.Height - S(12));
        using (var path = Ui.RoundRect(r, S(8)))
        {
            using var b = new SolidBrush(open ? Theme.Selected : warrantHover ? Theme.Hover : Theme.Field);
            g.FillPath(b, path);
            if (open) using (var pen = new Pen(Theme.Fry, Math.Max(1, S(1)))) g.DrawPath(pen, path);
        }
        using (var gf = new Font("Segoe MDL2 Assets", 12f))
            TextRenderer.DrawText(g, "\ue721", gf, new Rectangle(r.X + S(10), r.Y, S(24), r.Height), Theme.Fry,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, WarrantName, nameFont, new Rectangle(r.X + S(40), r.Y, r.Width - S(90), r.Height), Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        if (Tabs.Count > 0)
        {
            string n = Tabs.Count == 1 ? "1 tab" : $"{Tabs.Count} tabs";
            TextRenderer.DrawText(g, n, subFont, new Rectangle(r.X, r.Y, r.Width - S(10), r.Height), Theme.Sub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
        }
    }

    (List<(Account tab, Rectangle r, Rectangle x)> tabs, Rectangle plus) TabLayout()
    {
        int n = Tabs.Count, pad = S(6), plusW = S(32);
        int avail = Math.Max(0, tabStrip.Width - pad * 2 - plusW - S(4));
        int w = n == 0 ? 0 : Math.Clamp(avail / n, Math.Min(S(56), avail / Math.Max(1, n)), S(220));
        var list = new List<(Account, Rectangle, Rectangle)>();
        int x = pad;
        foreach (var t in Tabs)
        {
            var r = new Rectangle(x, S(4), w - S(2), tabStrip.Height - S(4));
            var xr = new Rectangle(r.Right - S(26), r.Y + (r.Height - S(20)) / 2, S(20), S(20));
            list.Add((t, r, xr));
            x += w;
        }
        return (list, new Rectangle(x + S(2), S(6), plusW, tabStrip.Height - S(10)));
    }

    void PaintTabStrip(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var (tabs, plus) = TabLayout();
        using var xFont = new Font("Segoe MDL2 Assets", 7f);
        for (int i = 0; i < tabs.Count; i++)
        {
            var (t, r, xr) = tabs[i];
            bool active = current?.Account == t;
            var bg = active ? Theme.Bg : i == tabHover ? Theme.Hover : Theme.Side;
            using (var path = TopRounded(r, S(7))) using (var b = new SolidBrush(bg)) g.FillPath(b, path);
            if (active) using (var b = new SolidBrush(Theme.Fry)) g.FillRectangle(b, r.X + S(8), r.Y, r.Width - S(16), Math.Max(2, S(2)));

            int tx = r.X + S(10);
            if (r.Width > S(70))
            {
                var ir = new Rectangle(tx, r.Y + (r.Height - S(16)) / 2, S(16), S(16));
                if (icons.TryGetValue(t.Id, out var img)) g.DrawImage(img, ir);
                else using (var gf = new Font("Segoe MDL2 Assets", 9f))
                    TextRenderer.DrawText(g, "\ue721", gf, ir, Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                tx += S(22);
            }
            bool showX = active || i == tabHover || r.Width > S(110);
            var textR = new Rectangle(tx, r.Y, (showX ? xr.X : r.Right - S(6)) - tx - S(2), r.Height);
            TextRenderer.DrawText(g, TabTitle(t), subFont, textR, active ? Theme.Text : Theme.Sub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (showX)
            {
                if (i == tabHover && tabCloseHover) using (var b = new SolidBrush(Theme.Line)) g.FillEllipse(b, xr);
                TextRenderer.DrawText(g, "\ue711", xFont, xr, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
        if (plusHover) using (var path = Ui.RoundRect(plus, S(6))) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, path);
        using (var pf = new Font("Segoe MDL2 Assets", 9f))
            TextRenderer.DrawText(g, "\ue710", pf, plus, Theme.Fry, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    static GraphicsPath TopRounded(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        p.CloseFigure();
        return p;
    }

    // ------------------------------------------------------------------ mouse

    void TabHoverAt(Point p)
    {
        var (tabs, plus) = TabLayout();
        int h = tabs.FindIndex(x => x.r.Contains(p));
        bool onX = h >= 0 && tabs[h].x.Contains(p);
        bool onPlus = plus.Contains(p);
        if (h == tabHover && onX == tabCloseHover && onPlus == plusHover) return;
        tabHover = h; tabCloseHover = onX; plusHover = onPlus;
        tips.SetToolTip(tabStrip, h >= 0 ? TabTitle(tabs[h].tab) : onPlus ? "New tab  (Ctrl+T)" : "");
        tabStrip.Invalidate();
    }

    void TabClick(MouseEventArgs e)
    {
        var (tabs, plus) = TabLayout();
        if (e.Button == MouseButtons.Left && plus.Contains(e.Location)) { NewTab(); return; }
        int i = tabs.FindIndex(x => x.r.Contains(e.Location));
        if (i < 0) return;
        var (t, _, xr) = tabs[i];
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && xr.Contains(e.Location))) _ = CloseTab(t);
        else if (e.Button == MouseButtons.Left) ShowAccount(t);
        else if (e.Button == MouseButtons.Right)
        {
            var m = Ui.Menu();
            m.Items.Add("New tab", null, (_, _) => NewTab(null, t));
            m.Items.Add("Reload", null, (_, _) => { ShowAccount(t); if (current?.IsReady == true) current.Core.Reload(); });
            m.Items.Add("Close tab   (Ctrl+W)", null, async (_, _) => await CloseTab(t));
            m.Items.Add("Close other tabs", null, async (_, _) => { ShowAccount(t); foreach (var o in Tabs.Where(x => x != t).ToList()) await CloseTab(o); });
            m.Show(tabStrip, e.Location);
        }
    }
}
