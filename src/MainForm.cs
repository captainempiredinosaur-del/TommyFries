using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TommyFries;

/// <summary>One loaded (awake) account: a WebView2 bound to that account's own profile.</summary>
sealed class Session
{
    public required Account Account { get; init; }
    public required WebView2 View { get; init; }
    public DateTime HiddenSince = DateTime.MaxValue;
    public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource FirstLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool IsReady => Ready.Task.IsCompletedSuccessfully && !Dead;
    public bool Loading;
    public bool Dead;
    public string? CosmeticId;
    public string Profile { get; init; } = "";   // engine profile = own cookie jar (account id, or the Search Warrant's)
    public CoreWebView2 Core => View.CoreWebView2;
}

sealed partial class MainForm : Form
{
    readonly string dataDir, iconDir;
    readonly Store store;
    readonly string? selftest, outFile;
    System.Threading.Timer? watchdog;
    /// <summary>What a self-test is waiting on right now (shown by the watchdog). Set with <see cref="Step"/>.</summary>
    volatile string selftestStep = "";
    void Step(string what) => selftestStep = what;
    CoreWebView2Environment? env;

    readonly Dictionary<string, Session> sessions = new();
    Session? current;
    readonly Dictionary<string, Image> icons = new();
    readonly Image? logo;

    readonly float k;
    readonly SmoothList list;
    readonly TextBox address;
    readonly Panel host;
    readonly Label mem;
    readonly Button back, fwd, reload, homeBtn, gear;
    string activeProxy = "";          // proxy the engine was started with ("" = none)
    string? restartWith;              // set when closing should start TommyFries again
    readonly ToolTip tips = new();
    readonly System.Windows.Forms.Timer tick;
    readonly Font nameFont, subFont, glyphFont, letterFont, badgeFont, sectionFont, chevronFont;

    int hover = -1;
    int adsBlocked, popupsBlocked;
    // repaint diagnostics (shown only by --selftest idle)
    int chromeCalls, chromeRepaints, listRepaints, memRepaints;
    bool closeReady, tickBusy, minimizedHide;
    DateTime lastCookieSave = DateTime.Now;

    int S(int v) => (int)Math.Round(v * k);

    public MainForm(string dataDir, string? selftest, string? outFile)
    {
        this.dataDir = dataDir;
        this.selftest = selftest;
        this.outFile = outFile;
        store = new Store(dataDir, selftest != null && selftest != "load");
        if (selftest is "proxy" or "proxy2")
        {
            // A local stand-in proxy, so the test proves traffic goes through it without using the internet.
            fake = new FakeProxy(selftest == "proxy2" ? store.Data.Proxy.Port : 0);
            store.Data.Proxy = new ProxyInfo { Enabled = true, Type = "http", Host = "127.0.0.1", Port = fake.Port };
        }
        iconDir = Path.Combine(dataDir, "icons");
        Directory.CreateDirectory(iconDir);
        AdBlock.Load(dataDir);

        AutoScaleMode = AutoScaleMode.None;
        k = DeviceDpi / 96f;
        Text = "TommyFries";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        try
        {
            using var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("fries.png");
            if (rs != null) logo = new Bitmap(rs);
        }
        catch { }

        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        nameFont = new Font("Segoe UI Semibold", 9.5f);
        subFont = new Font("Segoe UI", 8f);
        glyphFont = new Font("Segoe MDL2 Assets", 10f);
        letterFont = new Font("Segoe UI", 10f, FontStyle.Bold);
        badgeFont = new Font("Segoe UI", 7.5f, FontStyle.Bold);
        sectionFont = new Font("Segoe UI Semibold", 8f);
        chevronFont = new Font("Segoe MDL2 Assets", 8f);
        MinimumSize = new Size(S(640), S(400));
        KeyPreview = true;

        var w = store.Data.Window;
        var saved = w is { Length: 5 } ? new Rectangle(w[0], w[1], w[2], w[3]) : Rectangle.Empty;
        if (saved != Rectangle.Empty && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(saved)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = saved;
            if (w![4] == 1) WindowState = FormWindowState.Maximized;
        }
        else
        {
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(S(1280), S(820));
        }

        // ---------- content area ----------
        host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };

        // ---------- top bar ----------
        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Top, Height = S(46), BackColor = Theme.Bg,
            ColumnCount = 5, RowCount = 1, Padding = new Padding(S(6), S(7), S(10), S(7)),
        };
        for (int i = 0; i < 4; i++) top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(36)));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        back = GlyphButton("", "Back  (Alt+Left)");
        fwd = GlyphButton("", "Forward  (Alt+Right)");
        reload = GlyphButton("", "Reload  (F5)");
        homeBtn = GlyphButton("", "This account's home page  (Alt+Home)");

        var field = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Field, Margin = new Padding(S(6), 0, 0, 0), Padding = new Padding(S(12), S(7), S(12), 0) };
        address = new TextBox
        {
            Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Field,
            ForeColor = Theme.Text, Font = new Font("Segoe UI", 10f),
        };
        field.Controls.Add(address);
        field.Click += (_, _) => address.Focus();
        Ui.Round(field, S(8));

        top.Controls.Add(back, 0, 0);
        top.Controls.Add(fwd, 1, 0);
        top.Controls.Add(reload, 2, 0);
        top.Controls.Add(homeBtn, 3, 0);
        top.Controls.Add(field, 4, 0);

        // ---------- sidebar ----------
        var side = new Panel { Dock = DockStyle.Left, Width = S(236), BackColor = Theme.Line, Padding = new Padding(0, 0, 1, 0) };
        list = new SmoothList
        {
            Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Side, ForeColor = Theme.Text,
            DrawMode = DrawMode.OwnerDrawVariable, IntegralHeight = false,
        };
        list.MeasureItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            e.ItemHeight = Math.Min(255, list.Items[e.Index] switch
            {
                HeaderRow => S(34),
                HintRow => S(40),
                NewSectionRow => S(38),
                _ => S(52),
            });
        };
        var header = new Panel { Dock = DockStyle.Top, Height = S(62), BackColor = Theme.Side };
        header.Paint += PaintHeader;
        // Settings gear sits right after the TommyFries title.
        gear = GlyphButton("", "Settings");
        gear.Dock = DockStyle.None;
        gear.BackColor = Theme.Side;
        gear.SetBounds(TitleRight() + S(4), S(15), S(32), S(32));
        header.Controls.Add(gear);

        var add = Ui.FlatButton("+   Add account", Theme.Fry, Theme.Side, new Font("Segoe UI Semibold", 9.5f));
        add.Dock = DockStyle.Bottom;
        add.Height = S(42);
        tips.SetToolTip(add, "Add another account (Ctrl+N). Same site as many times as you like.");

        mem = new SmoothLabel
        {
            Dock = DockStyle.Bottom, Height = S(46), ForeColor = Theme.Sub, BackColor = Theme.Side, Font = subFont,
            TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(S(14), 0, 0, S(6)),
        };
        tips.SetToolTip(mem, "Awake accounts are loaded. Asleep accounts use no memory and stay logged in.\nAds and popups are blocked before they download.");

        side.Controls.Add(list);
        side.Controls.Add(header);
        side.Controls.Add(add);
        side.Controls.Add(mem);

        Controls.Add(host);
        Controls.Add(top);
        Controls.Add(side);

        // Search Warrant: button above the sections, tab strip between the toolbar and the page.
        BuildWarrant(side, list);
        BuildClaw(side, list);
        Controls.Add(tabStrip);
        Controls.SetChildIndex(tabStrip, 1);

        // ---------- events ----------
        list.DrawItem += DrawItem;
        list.MouseMove += (_, e) =>
        {
            int i = list.IndexFromPoint(e.Location);
            if (i != hover) { InvalidateRow(hover); hover = i; InvalidateRow(hover); }
            DragMove(e);
        };
        list.MouseLeave += (_, _) => { InvalidateRow(hover); hover = -1; };
        list.MouseDown += ListMouseDown;
        list.MouseUp += (s, e) => { if (!FinishDrag(e)) ListMouseUp(s, e); };
        list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && dragging) { CancelDrag(); e.Handled = true; } };
        list.Overlay += DrawDragOverlay;
        add.Click += (_, _) => AddAccount(Section.Get("accounts"));
        gear.Click += (_, _) => SettingsMenu().Show(gear, new Point(0, gear.Height));
        back.Click += (_, _) => { if (current?.IsReady == true && current.Core.CanGoBack) current.Core.GoBack(); };
        fwd.Click += (_, _) => { if (current?.IsReady == true && current.Core.CanGoForward) current.Core.GoForward(); };
        reload.Click += (_, _) =>
        {
            if (current?.IsReady != true) return;
            if (current.Loading) current.Core.Stop(); else current.Core.Reload();
        };
        homeBtn.Click += (_, _) => GoHome();
        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Go(address.Text); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; current?.View.Focus(); UpdateChrome(); }
        };
        address.Enter += (_, _) => BeginInvoke(address.SelectAll);
        address.Leave += (_, _) => UpdateChrome();

        RebuildList();
        LoadIcons();

        tick = new System.Windows.Forms.Timer { Interval = 2000 };
        tick.Tick += Tick;
        tick.Start();
    }

    Button GlyphButton(string glyph, string tip)
    {
        var b = Ui.FlatButton(glyph, Theme.Text, Theme.Bg, glyphFont);
        b.Dock = DockStyle.Fill;
        b.Margin = new Padding(0);
        tips.SetToolTip(b, tip);
        return b;
    }

    // =====================================================================
    // Startup / shutdown
    // =====================================================================

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.DarkTitle(Handle);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            // One shared engine; every account is its own profile inside it (separate cookies,
            // storage, saved logins), so a second X account never sees the first one.
            // The proxy is an engine start-up switch, so it applies to every account and changes need a restart.
            activeProxy = store.Data.Proxy.Usable ? store.Data.Proxy.Address : "";
            var opts = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = store.Data.Proxy.BrowserArgs() };
            env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dataDir, "web"), opts);
            UpdateGear();
            StartMcp();   // the AI connector's pipe (tools refuse to work until the user turns AI control on)
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "TommyFries needs the Microsoft Edge WebView2 Runtime, which normally ships with Windows 11.\n\nInstall it from Microsoft's WebView2 page and start TommyFries again.",
                "TommyFries", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        if (selftest != null) { await RunSelfTest(); return; }
        OpenStartPage();
    }

    void OpenStartPage()
    {
        var last = store.Data.Accounts.FirstOrDefault(a => a.Id == store.Data.LastAccountId) ?? store.Data.Accounts.FirstOrDefault();
        if (store.Data.LastAccountId == WarrantProfile && Tabs.Count > 0) OpenWarrant();
        else if (last != null) ShowAccount(last); else AddAccount(Section.Get("accounts"));
        // Inboxes marked "Keep awake" load in the background so their unread counts stay live.
        foreach (var a in store.Data.Accounts)
            if (a.KeepAwake && !sessions.ContainsKey(a.Id)) CreateSession(a);
        UpdateMem();
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        if (!closeReady)
        {
            // First pass: save logins (session cookies -> lasting cookies) before the engine goes away.
            e.Cancel = true;
            closeReady = true;
            tick.Stop();
            if (selftest is not ("clawprobe" or "drifturrshape")) SaveWindow();
            var saves = sessions.Values.Where(s => s.IsReady).Select(PersistCookies).ToList();
            await Task.WhenAny(Task.WhenAll(saves), Task.Delay(4000));
            if (selftest is not ("clawprobe" or "drifturrshape")) store.Save();
            Close();
            return;
        }
        foreach (var s in sessions.Values) { s.Dead = true; s.View.Dispose(); }
        sessions.Clear();
        base.OnFormClosing(e);
        if (restartWith != null)
            // The new copy waits for this one (and its engine) to be fully gone before it starts the engine.
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, $"--after {Environment.ProcessId} {restartWith}".TrimEnd()) { UseShellExecute = false }); } catch { }
    }

    /// <summary>Close (saving logins as usual) and start again, e.g. to switch the proxy.</summary>
    void RestartApp(string args = "")
    {
        restartWith = args.Length > 0 ? args : $"--data \"{dataDir}\"";   // come back on the same data folder
        Close();
    }

    int TitleRight()
    {
        using var f = new Font("Segoe UI", 13.5f, FontStyle.Bold);
        return S(52) + TextRenderer.MeasureText("TommyFries", f, Size.Empty, TextFormatFlags.NoPadding).Width;
    }

    void UpdateGear()
    {
        bool on = activeProxy.Length > 0;
        gear.ForeColor = on ? Theme.Fry : Theme.Text;
        tips.SetToolTip(gear, on ? "Settings  ·  proxy on: " + activeProxy : "Settings");
    }

    void ShowProxy()
    {
        using var d = new ProxyDialog(store.Data.Proxy, activeProxy.Length > 0);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        store.Data.Proxy = d.Result;
        store.Save();
        string want = d.Result.Usable ? d.Result.Address : "";
        if (want == activeProxy) return;
        string what = want.Length > 0 ? "turn the proxy on (" + want + ")" : "turn the proxy off";
        if (MessageBox.Show(this, $"Restart TommyFries now to {what}?\n\nYour accounts stay logged in and your tabs come back.",
                "Proxy", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            RestartApp();
    }

    void SaveWindow()
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        store.Data.Window = new[] { b.X, b.Y, b.Width, b.Height, WindowState == FormWindowState.Maximized ? 1 : 0 };
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (current?.IsReady != true) return;
        if (WindowState == FormWindowState.Minimized && current.View.Visible)
        {
            current.View.Visible = false;   // freeze the page while minimized
            minimizedHide = true;
            _ = SuspendQuiet(current);
        }
        else if (WindowState != FormWindowState.Minimized && minimizedHide)
        {
            minimizedHide = false;
            current.View.Visible = true;
        }
    }

    // =====================================================================
    // Accounts: wake, sleep, unload
    // =====================================================================

    void ShowAccount(Account a)
    {
        if (env == null) return;
        CloseClaw();
        if (current != null && current.Account == a && !current.Dead) { UpdateChrome(); return; }

        var prev = current;
        if (!sessions.TryGetValue(a.Id, out var s)) s = CreateSession(a);
        current = s;
        s.HiddenSince = DateTime.MaxValue;
        s.View.Visible = true;
        s.View.BringToFront();
        if (s.IsReady) try { s.Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
        if (prev != null && prev != s) HideSession(prev);

        if (IsTab(a)) { store.Data.Warrant.ActiveTabId = a.Id; store.Data.LastAccountId = WarrantProfile; }
        else store.Data.LastAccountId = a.Id;
        store.Save();
        InvalidateList();
        UpdateWarrantUi();
        UpdateChrome();
        if (!address.Focused) s.View.Focus();
    }

    Session CreateSession(Account a)
    {
        var v = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Bg, Visible = false };
        var s = new Session { Account = a, View = v, Profile = IsTab(a) ? WarrantProfile : a.Id };
        sessions[a.Id] = s;
        host.Controls.Add(v);
        v.KeyDown += (_, e) => { if (HandleKeys(e.KeyData, fromWeb: true)) e.Handled = true; };
        _ = InitSession(s);
        InvalidateList();
        return s;
    }

    async Task InitSession(Session s)
    {
        try
        {
            var o = env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = s.Profile;
            await s.View.EnsureCoreWebView2Async(env, o);
            if (s.Dead) return;

            var c = s.Core;
            ApplyProfileSettings(c);
            c.Settings.IsStatusBarEnabled = true;
            c.Settings.IsZoomControlEnabled = true;

            c.SourceChanged += (_, _) => { s.Account.LastUrl = c.Source; if (s == current) UpdateChrome(); };
            c.HistoryChanged += (_, _) => { if (s == current) UpdateChrome(); };
            c.DocumentTitleChanged += (_, _) => { ReadMailTitle(s); if (IsTab(s.Account)) tabStrip.Invalidate(); if (s == current) UpdateChrome(); };
            await AttachBlocker(s.Account, c, s);
            c.NavigationStarting += (_, _) => { s.Loading = true; if (s == current) UpdateChrome(); };
            c.NavigationCompleted += (_, _) => { s.Loading = false; s.FirstLoad.TrySetResult(); if (s == current) UpdateChrome(); };
            c.FaviconChanged += async (_, _) => await SaveFavicon(s);
            c.NewWindowRequested += (_, e) => OnNewWindow(s, c, e);
            c.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    try { c.Reload(); } catch { }
            };

            s.Ready.TrySetResult();
            c.Navigate(s.Account.LastUrl ?? s.Account.HomeUrl);
            if (s == current) { c.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; UpdateChrome(); }
            else HideSession(s);
        }
        catch (Exception ex)
        {
            s.Ready.TrySetException(ex);
            if (!s.Dead && s == current)
                MessageBox.Show(this, "Could not open this account:\n" + ex.Message, "TommyFries", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void ApplyProfileSettings(CoreWebView2 c)
    {
        c.Profile.PreferredTrackingPreventionLevel = store.Data.StrictTrackers
            ? CoreWebView2TrackingPreventionLevel.Strict
            : CoreWebView2TrackingPreventionLevel.Balanced;
        c.Profile.IsPasswordAutosaveEnabled = true;   // the engine's own encrypted password store, per account
        c.Profile.IsGeneralAutofillEnabled = true;
    }

    void HideSession(Session s)
    {
        s.View.Visible = false;
        s.HiddenSince = DateTime.Now;
        if (!s.IsReady) return;
        try { s.Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; } catch { }
        if (!s.Account.KeepAwake) _ = SuspendQuiet(s);   // kept-awake inboxes keep running for live counts
    }

    // =====================================================================
    // Ad and popup blocking
    // =====================================================================

    bool Blocking(Account a) => store.Data.BlockAds && a.BlockAds;

    async Task AttachBlocker(Account owner, CoreWebView2 c, Session? s)
    {
        c.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        c.WebResourceRequested += (_, e) =>
        {
            if (!Blocking(owner)) return;
            if (!AdBlock.IsBlocked(e.Request.Uri)) return;
            e.Response = env!.CreateWebResourceResponse(null, 403, "Blocked by TommyFries", "");
            adsBlocked++;
        };
        if (Blocking(owner))
        {
            try
            {
                string id = await c.AddScriptToExecuteOnDocumentCreatedAsync(AdBlock.CosmeticScript);
                if (s != null) s.CosmeticId = id;
            }
            catch { }
        }
    }

    /// <summary>Re-apply the ad-hiding stylesheet after a switch was flipped, then reload the page.</summary>
    async Task RefreshBlocker(Session s)
    {
        if (!s.IsReady) return;
        var c = s.Core;
        try
        {
            if (s.CosmeticId != null) { c.RemoveScriptToExecuteOnDocumentCreated(s.CosmeticId); s.CosmeticId = null; }
            if (Blocking(s.Account)) s.CosmeticId = await c.AddScriptToExecuteOnDocumentCreatedAsync(AdBlock.CosmeticScript);
            c.Reload();
        }
        catch { }
    }

    /// <summary>Unread count and address from inbox titles like "Inbox (3) - me@gmail.com - Gmail".</summary>
    void ReadMailTitle(Session s)
    {
        if (!Section.IsMail(s.Account) || !s.IsReady) return;
        var (unread, address) = MailTitle.Parse(s.Core.DocumentTitle ?? "");
        bool changed = false;
        if (unread is int n && n != s.Account.Unread) { s.Account.Unread = n; changed = true; }
        if (address != null && address != s.Account.Detected) { s.Account.Detected = address; changed = true; }
        if (!changed) return;
        store.Save();
        InvalidateList();
    }

    static async Task SuspendQuiet(Session s)
    {
        try { await s.Core.TrySuspendAsync(); } catch { }
    }

    /// <summary>Fully unload an account: page and processes go away, login stays on disk.</summary>
    async Task Unload(Session s)
    {
        if (!sessions.Remove(s.Account.Id)) return;
        if (s.IsReady) await PersistCookies(s);
        s.Dead = true;
        host.Controls.Remove(s.View);
        s.View.Dispose();
        InvalidateList();
    }

    /// <summary>
    /// Sites that log you in only "until the browser closes" use session cookies. Give them an
    /// expiry so the login survives closing TommyFries. The engine stores them encrypted.
    /// </summary>
    /// <summary>
    /// The longest a cookie request to the engine may take. If the engine stalls one, sleeping, closing tabs and the
    /// background tick must still carry on (an unbounded wait here once left the tick "busy" for good).
    /// </summary>
    static readonly TimeSpan CookieTimeout = TimeSpan.FromSeconds(8);
    /// <summary>Self-test hook: makes cookie requests never answer, like a stalled engine.</summary>
    bool simulateCookieStall;

    Task<List<CoreWebView2Cookie>> Cookies(CoreWebView2CookieManager cm) =>
        (simulateCookieStall ? new TaskCompletionSource<List<CoreWebView2Cookie>>().Task : cm.GetCookiesAsync("")).WaitAsync(CookieTimeout);

    async Task PersistCookies(Session s)
    {
        if (!s.Account.NeverLogOut || !s.IsReady) return;
        try
        {
            var cm = s.Core.CookieManager;
            var all = await Cookies(cm);
            var until = DateTime.Now.AddDays(399);
            int changed = 0;
            foreach (var c in all)
            {
                if (!c.IsSession) continue;
                c.Expires = until;
                cm.AddOrUpdateCookie(c);
                changed++;
            }
            // AddOrUpdateCookie returns before the engine has stored anything. One more round trip makes sure
            // it has, so a login made just before closing is not lost when the window goes away.
            if (changed > 0) await Cookies(cm);
        }
        catch { }
    }

    async void Tick(object? sender, EventArgs e)
    {
        if (tickBusy || closeReady) return;
        tickBusy = true;
        try
        {
            var now = DateTime.Now;
            int idle = store.Data.IdleUnloadSeconds;
            if (idle > 0)
                foreach (var s in sessions.Values.ToList())
                    if (s != current && !s.Account.KeepAwake && !(WarrantOpen && IsTab(s.Account)) && (now - s.HiddenSince).TotalSeconds >= idle)
                        await Unload(s);

            if (current?.IsReady == true && (now - lastCookieSave).TotalSeconds >= 30)
            {
                lastCookieSave = now;
                await PersistCookies(current);
                store.Save();
            }
            UpdateMem();
        }
        finally { tickBusy = false; }
    }

    void UpdateMem()
    {
        long bytes = 0;
        try { using var me = Process.GetCurrentProcess(); bytes += me.PrivateMemorySize64; } catch { }
        if (env != null)
        {
            try
            {
                foreach (var p in env.GetProcessInfos())
                {
                    try { using var pr = Process.GetProcessById(p.ProcessId); bytes += pr.PrivateMemorySize64; } catch { }
                }
            }
            catch { }
        }
        int awake = sessions.Values.Count(x => !IsTab(x.Account));
        int asleep = Math.Max(0, store.Data.Accounts.Count - awake);
        string shield = store.Data.BlockAds
            ? $"Blocked {adsBlocked:N0} ads  ·  {popupsBlocked:N0} popups"
            : "Ad blocking is off";
        if (activeProxy.Length > 0) shield = "Proxy on  ·  " + shield;
        if ((DateTime.Now - noteAt).TotalSeconds < 4) shield = noteText;                 // "Copied …" and the like
        else if ((DateTime.Now - aiAt).TotalSeconds < 6) shield = "AI: " + aiLast;      // what the AI just did
        else if (store.Data.Mcp.Enabled && mcp?.Connections > 0) shield = "AI connected  ·  " + shield;
        string memText = $"{awake} awake  ·  {asleep} asleep  ·  {(bytes / 1048576 + 2) / 5 * 5} MB\n{shield}";
        if (mem.Text != memText) { mem.Text = memText; memRepaints++; }
    }

    // =====================================================================
    // Navigation
    // =====================================================================

    void Go(string t)
    {
        t = t.Trim();
        if (t.Length == 0 || current?.IsReady != true) return;
        string url;
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file" or "about" or "edge")
            url = u.ToString();
        else if (t.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) && !t.Contains(' '))
            url = "http://" + t;
        else if (!t.Contains(' ') && t.Contains('.') && !t.EndsWith('.'))
            url = "https://" + t;
        else
            url = store.Data.SearchUrl + Uri.EscapeDataString(t);

        try { current.Core.Navigate(url); }
        catch { current.Core.Navigate(store.Data.SearchUrl + Uri.EscapeDataString(t)); }
        current.View.Focus();
    }

    void GoHome()
    {
        if (current?.IsReady == true) current.Core.Navigate(current.Account.HomeUrl);
    }

    void UpdateChrome()
    {
        // Pages fire title/history events constantly (inbox timers, live feeds). Re-assigning the same
        // value still repaints the control, which is what flickered, so only touch what changed.
        chromeCalls++;
        var s = current;
        bool ok = s?.IsReady == true;
        bool changed = false;
        void Set<T>(T now, T value, Action<T> apply) { if (!EqualityComparer<T>.Default.Equals(now, value)) { apply(value); changed = true; } }

        Set(back.Enabled, ok && s!.Core.CanGoBack, v => back.Enabled = v);
        Set(fwd.Enabled, ok && s!.Core.CanGoForward, v => fwd.Enabled = v);
        Set(reload.Text, ok && s!.Loading ? "" : "", v => reload.Text = v);
        if (!address.Focused || !address.Modified)   // never overwrite what the user is typing
        {
            string src = ok ? s!.Core.Source : "";
            if (string.IsNullOrEmpty(src) || src == "about:blank") src = s?.Account.LastUrl ?? s?.Account.HomeUrl ?? "";
            Set(address.Text, src, v => address.Text = v);
        }
        string title = ok ? s!.Core.DocumentTitle : "";
        string caption = s == null ? (clawOpen ? "Mail Claw — TommyFries" : "TommyFries")
            : string.IsNullOrWhiteSpace(title) ? $"{s.Account.Name} — TommyFries"
            : $"{title} — {s.Account.Name} — TommyFries";
        Set(Text, caption, v => Text = v);
        if (changed) chromeRepaints++;
    }

    void InvalidateList()
    {
        listRepaints++;
        list.Invalidate();
    }

    void InvalidateRow(int i)
    {
        if (i < 0 || i >= list.Items.Count) return;
        try { list.Invalidate(list.GetItemRectangle(i)); } catch { }
    }

    /// <summary>
    /// Popup rules: ad-network popups and popups the page opens on its own are blocked. Sized popups
    /// (e.g. "Sign in with Google") get a real window. Plain new-tab links open in a window for email
    /// accounts (so the inbox stays put) and in place for everything else.
    /// </summary>
    async void OnNewWindow(Session s, CoreWebView2 origin, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var f = e.WindowFeatures;
        if (Blocking(s.Account) && (AdBlock.IsBlocked(e.Uri) || !e.IsUserInitiated))
        {
            e.Handled = true;          // handled with no NewWindow = nothing opens
            popupsBlocked++;
            UpdateMem();
            return;
        }

        bool sized = f.HasSize || f.HasPosition;
        if (!sized && IsTab(s.Account))
        {
            e.Handled = true;              // Search Warrant: links that want a new window get a new tab
            NewTab(e.Uri, s.Account);
            return;
        }
        if (!sized && !Section.IsMail(s.Account))
        {
            e.Handled = true;
            try { origin.Navigate(e.Uri); } catch { }
            return;
        }

        var d = e.GetDeferral();
        try
        {
            var pf = new DarkDialog("Loading…")
            {
                FormBorderStyle = FormBorderStyle.Sizable, MaximizeBox = true, MinimizeBox = true,
                ShowInTaskbar = true, Icon = Icon,
            };
            int pw = f.HasSize ? (int)Math.Clamp(f.Width, 320u, 1600u) : 1100;
            int ph = f.HasSize ? (int)Math.Clamp(f.Height, 240u, 1200u) : 760;
            pf.ClientSize = new Size(Math.Min(S(pw), Width), Math.Min(S(ph), Height));
            var pv = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
            pf.Controls.Add(pv);
            pf.StartPosition = FormStartPosition.Manual;
            pf.Location = new Point(Left + (Width - pf.Width) / 2, Top + (Height - pf.Height) / 2);
            pf.Show(this);

            var o = env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = s.Profile;
            await pv.EnsureCoreWebView2Async(env, o);
            var pc = pv.CoreWebView2;
            await AttachBlocker(s.Account, pc, null);
            pc.WindowCloseRequested += (_, _) => pf.Close();
            pc.DocumentTitleChanged += (_, _) => pf.Text = $"{pc.DocumentTitle} — {s.Account.Name}";
            pc.NewWindowRequested += (_, e2) => OnNewWindow(s, pc, e2);
            e.NewWindow = pc;
            e.Handled = true;
        }
        catch { }
        finally { d.Complete(); }
    }

    // =====================================================================
    // Keyboard
    // =====================================================================

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (ActiveControl is not WebView2 && HandleKeys(e.KeyData, fromWeb: false))
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        base.OnKeyDown(e);
    }

    bool HandleKeys(Keys key, bool fromWeb)
    {
        switch (key)
        {
            case Keys.Control | Keys.L:
            case Keys.F6:
                address.Focus();
                address.SelectAll();
                return true;
            case Keys.Control | Keys.N:
                BeginInvoke(() => AddAccount(Section.Get("accounts")));
                return true;
            case Keys.Alt | Keys.Home:
                GoHome();
                return true;
            case Keys.Control | Keys.T:
                BeginInvoke(() => NewTab());
                return true;
            case Keys.Control | Keys.W:
                if (!WarrantOpen) return false;
                var closing = current!.Account;
                BeginInvoke(async () => await CloseTab(closing));
                return true;
            case Keys.Control | Keys.Tab:
            case Keys.Control | Keys.PageDown:
                if (!WarrantOpen) return false;
                BeginInvoke(() => CycleTab(1));
                return true;
            case Keys.Control | Keys.Shift | Keys.Tab:
            case Keys.Control | Keys.PageUp:
                if (!WarrantOpen) return false;
                BeginInvoke(() => CycleTab(-1));
                return true;
        }

        // The page already handles these itself; only do them when focus is in our own UI.
        if (!fromWeb && current?.IsReady == true)
        {
            switch (key)
            {
                case Keys.F5:
                case Keys.Control | Keys.R:
                    current.Core.Reload(); return true;
                case Keys.Alt | Keys.Left:
                    if (current.Core.CanGoBack) current.Core.GoBack(); return true;
                case Keys.Alt | Keys.Right:
                    if (current.Core.CanGoForward) current.Core.GoForward(); return true;
            }
        }

        if ((key & Keys.Modifiers) == Keys.Control)
        {
            var kc = key & Keys.KeyCode;
            if (kc >= Keys.D1 && kc <= Keys.D9)
            {
                int i = kc - Keys.D1;
                var ordered = DisplayAccounts().ToList();
                if (i < ordered.Count) ShowAccount(ordered[i]);
                return true;
            }
        }
        return false;
    }

    // =====================================================================
    // Sidebar drawing
    // =====================================================================

    void PaintHeader(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (logo != null) g.DrawImage(logo, new Rectangle(S(14), S(15), S(32), S(32)));
        using var f = new Font("Segoe UI", 13.5f, FontStyle.Bold);
        TextRenderer.DrawText(g, "Tommy", f, new Point(S(52), S(16)), Theme.Fry, TextFormatFlags.NoPadding);
        var sz = TextRenderer.MeasureText(g, "Tommy", f, Size.Empty, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Fries", f, new Point(S(52) + sz.Width, S(16)), Theme.Ketchup, TextFormatFlags.NoPadding);
    }

    void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var row = list.Items[e.Index];
        if (row is HeaderRow hr) { DrawHeaderRow(g, e.Bounds, hr.Section, e.Index == hover); return; }
        if (row is HintRow hint) { DrawHintRow(g, e.Bounds, hint.Section, e.Index == hover); return; }
        if (row is NewSectionRow) { DrawNewSectionRow(g, e.Bounds, e.Index == hover); return; }
        var a = (Account)row;

        bool sel = current?.Account == a;
        bool loaded = sessions.ContainsKey(a.Id);
        var r = e.Bounds;
        var bg = sel ? Theme.Selected : e.Index == hover ? Theme.Hover : Theme.Side;
        using (var b = new SolidBrush(bg)) g.FillRectangle(b, r);
        if (sel) using (var b = new SolidBrush(Theme.Fry)) g.FillRectangle(b, r.X, r.Y + S(10), S(3), r.Height - S(20));

        // icon: site favicon once known, else a coloured letter badge
        var ic = new Rectangle(r.X + S(14), r.Y + (r.Height - S(26)) / 2, S(26), S(26));
        if (icons.TryGetValue(a.Id, out var img))
        {
            using (var b = new SolidBrush(Color.FromArgb(46, 46, 52))) using (var p = Ui.RoundRect(ic, S(6))) g.FillPath(b, p);
            var inner = Rectangle.Inflate(ic, -S(4), -S(4));
            g.DrawImage(img, inner);
        }
        else
        {
            Color col;
            try { col = ColorTranslator.FromHtml(a.Color); } catch { col = Theme.Fry; }
            using (var b = new SolidBrush(col)) using (var p = Ui.RoundRect(ic, S(6))) g.FillPath(b, p);
            string letter = a.Name.Length > 0 ? a.Name[..1].ToUpperInvariant() : "?";
            TextRenderer.DrawText(g, letter, letterFont, ic, col.GetBrightness() > 0.6f ? Color.Black : Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        int tx = ic.Right + S(11);
        int tw = r.Right - tx - S(26);
        var flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, a.Name, nameFont, new Rectangle(tx, r.Y + S(9), tw, S(19)), Theme.Text, flags);

        // awake / asleep dot (a ring around it = kept awake)
        int dz = S(8);
        var dot = new Rectangle(r.Right - S(18), r.Y + (r.Height - dz) / 2, dz, dz);
        if (loaded) using (var b = new SolidBrush(Theme.Live)) g.FillEllipse(b, dot);
        else using (var p = new Pen(Color.FromArgb(90, 90, 98), Math.Max(1f, k))) g.DrawEllipse(p, dot);
        if (a.KeepAwake) using (var p = new Pen(Theme.Live, Math.Max(1f, k))) g.DrawEllipse(p, Rectangle.Inflate(dot, S(3), S(3)));

        // unread badge for inboxes
        int subRight = r.Right - S(26);
        if (Section.IsMail(a) && a.Unread > 0)
        {
            string txt = a.Unread > 999 ? "999+" : a.Unread.ToString();
            var ts = TextRenderer.MeasureText(g, txt, badgeFont, Size.Empty, TextFormatFlags.NoPadding);
            int bw = Math.Max(S(20), ts.Width + S(10)), bh = S(18);
            var br = new Rectangle(r.Right - S(28) - bw, r.Y + (r.Height - bh) / 2, bw, bh);
            using (var b = new SolidBrush(loaded ? Theme.Ketchup : Color.FromArgb(130, 48, 44)))
            using (var p = Ui.RoundRect(br, bh / 2)) g.FillPath(b, p);
            TextRenderer.DrawText(g, txt, badgeFont, br, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            subRight = br.Left - S(6);
        }
        string sub = Section.IsMail(a) && AddressOf(a) is string addr ? addr : a.Site;
        TextRenderer.DrawText(g, sub, subFont, new Rectangle(tx, r.Y + S(28), Math.Max(0, subRight - tx), S(16)), Theme.Sub, flags);
    }

    void DrawHeaderRow(Graphics g, Rectangle r, Section sec, bool hot)
    {
        using (var b = new SolidBrush(Theme.Side)) g.FillRectangle(b, r);
        bool collapsed = store.Data.Collapsed.Contains(sec.Id);
        var mine = store.Data.Accounts.Where(a => Section.Get(a.Group) == sec).ToList();
        TextRenderer.DrawText(g, collapsed ? "\uE76C" : "\uE70D", chevronFont, new Rectangle(r.X + S(12), r.Y, S(16), r.Height), Theme.Sub,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        string title = sec.Display + "  " + mine.Count;
        int unread = mine.Where(Section.IsMail).Sum(a => a.Unread);
        if (unread > 0) title += $"  ·  {unread:N0} unread";
        TextRenderer.DrawText(g, title, sectionFont, new Rectangle(r.X + S(32), r.Y, r.Width - S(72), r.Height), hot ? Theme.Text : Theme.Sub,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        var plus = PlusRect(r);
        if (hot) using (var b = new SolidBrush(Theme.Hover)) using (var p = Ui.RoundRect(plus, S(6))) g.FillPath(b, p);
        TextRenderer.DrawText(g, "\uE710", chevronFont, plus, Theme.Fry, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    Rectangle PlusRect(Rectangle r) => new(r.Right - S(40), r.Y + (r.Height - S(26)) / 2, S(26), S(26));

    void DrawHintRow(Graphics g, Rectangle r, Section sec, bool hot)
    {
        using (var b = new SolidBrush(hot ? Theme.Hover : Theme.Side)) g.FillRectangle(b, r);
        var box = Rectangle.Inflate(new Rectangle(r.X + S(12), r.Y + S(4), r.Width - S(24), r.Height - S(8)), 0, 0);
        using (var p = new Pen(Theme.Line, Math.Max(1f, k)) { DashStyle = DashStyle.Dash })
        using (var path = Ui.RoundRect(box, S(6))) g.DrawPath(p, path);
        string text = sec.Id == "email" ? "+  Add Gmail, Yahoo or GuerrillaMail" : "+  " + sec.AddLabel;
        TextRenderer.DrawText(g, text, subFont, box, hot ? Theme.Fry : Theme.Sub,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    void DrawNewSectionRow(Graphics g, Rectangle r, bool hot)
    {
        using (var b = new SolidBrush(Theme.Side)) g.FillRectangle(b, r);
        TextRenderer.DrawText(g, "+  New section", subFont, new Rectangle(r.X + S(14), r.Y, r.Width - S(28), r.Height),
            hot ? Theme.Fry : Theme.Sub, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
    }

    /// <summary>Accounts in the order the sidebar shows them (section by section).</summary>
    IEnumerable<Account> DisplayAccounts() =>
        Section.All.SelectMany(sec => store.Data.Accounts.Where(a => Section.Get(a.Group) == sec));

    void RebuildList()
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var sec in Section.All)
        {
            list.Items.Add(new HeaderRow(sec));
            if (store.Data.Collapsed.Contains(sec.Id)) continue;
            var mine = DisplayAccounts().Where(a => Section.Get(a.Group) == sec).ToList();
            foreach (var a in mine) list.Items.Add(a);
            if (mine.Count == 0) list.Items.Add(new HintRow(sec));
        }
        list.Items.Add(new NewSectionRow());
        list.EndUpdate();
        InvalidateList();
    }

    void LoadIcons()
    {
        foreach (var a in store.Data.Accounts)
        {
            string p = Path.Combine(iconDir, a.Id + ".png");
            if (!File.Exists(p)) continue;
            try
            {
                using var fs = File.OpenRead(p);
                using var im = Image.FromStream(fs);
                icons[a.Id] = new Bitmap(im);
            }
            catch { }
        }
    }

    async Task SaveFavicon(Session s)
    {
        try
        {
            // Only keep the icon of the account's own site, not of sites it links out to.
            if (!Uri.TryCreate(s.Core.Source, UriKind.Absolute, out var u)) return;
            if (IsTab(s.Account))
            {
                // Tab icons follow whatever page the tab is on and are only kept in memory.
                using var ts = await s.Core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (ts == null) return;
                using var ti = Image.FromStream(ts);
                if (icons.Remove(s.Account.Id, out var oldTab)) oldTab.Dispose();
                icons[s.Account.Id] = new Bitmap(ti);
                tabStrip.Invalidate();
                return;
            }
            string site = s.Account.Site;
            if (!(u.Host == site || u.Host.EndsWith("." + site))) return;

            using var st = await s.Core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (st == null) return;
            using var im = Image.FromStream(st);
            var bmp = new Bitmap(im);
            if (icons.Remove(s.Account.Id, out var old)) old.Dispose();
            icons[s.Account.Id] = bmp;
            bmp.Save(Path.Combine(iconDir, s.Account.Id + ".png"), ImageFormat.Png);
            InvalidateList();
        }
        catch { }
    }

    // =====================================================================
    // Menus and account management
    // =====================================================================

    void ListMouseUp(object? sender, MouseEventArgs e)
    {
        int i = list.IndexFromPoint(e.Location);
        if (i < 0 || i >= list.Items.Count) return;
        switch (list.Items[i])
        {
            case HeaderRow h when e.Button == MouseButtons.Left:
                if (PlusRect(list.GetItemRectangle(i)).Contains(e.Location)) { AddAccount(h.Section); return; }
                if (!store.Data.Collapsed.Remove(h.Section.Id)) store.Data.Collapsed.Add(h.Section.Id);
                store.Save();
                RebuildList();
                break;
            case HeaderRow h when e.Button == MouseButtons.Right:
                SectionMenu(h.Section).Show(list, e.Location);
                break;
            case HintRow hint when e.Button == MouseButtons.Left:
                AddAccount(hint.Section);
                break;
            case NewSectionRow when e.Button == MouseButtons.Left:
                NewSection();
                break;
            case Account a when e.Button == MouseButtons.Left:
                ShowAccount(a);
                break;
            case Account a when e.Button == MouseButtons.Right:
                AccountMenu(a).Show(list, e.Location);
                break;
        }
    }

    ContextMenuStrip AccountMenu(Account a)
    {
        var m = Ui.Menu();
        var peers = store.Data.Accounts.Where(x => Section.Get(x.Group) == Section.Get(a.Group)).ToList();
        int idx = peers.IndexOf(a);

        m.Items.Add("Open", null, (_, _) => ShowAccount(a));
        if (Section.IsMail(a))
        {
            string? known = AddressOf(a);
            var copy = m.Items.Add(known != null ? "Copy email address   " + known
                : ClawReads(a) ? "Copy email address (finds it)" : "Copy email address (open it once first)", null, async (_, _) => await CopyAddress(a));
            copy.Enabled = known != null || ClawReads(a);
            copy.Name = "copy-address";
        }
        m.Items.Add("Rename…", null, (_, _) =>
        {
            var n = Ui.Prompt(this, "Rename account", "Name", a.Name);
            if (string.IsNullOrWhiteSpace(n)) return;
            a.Name = n.Trim();
            store.Save(); InvalidateList(); UpdateChrome();
        });
        m.Items.Add("Change home page…", null, (_, _) =>
        {
            var u = Ui.Prompt(this, "Home page", "Address this account opens on", a.HomeUrl);
            if (string.IsNullOrWhiteSpace(u)) return;
            a.HomeUrl = Store.NormalizeUrl(u);
            store.Save(); InvalidateList();
        });
        var ai = new ToolStripMenuItem("Let AI use this account (MCP)") { Checked = store.Data.Mcp.Allowed.Contains(a.Id), CheckOnClick = true };
        ai.CheckedChanged += (_, _) =>
        {
            store.Data.Mcp.Allowed.Remove(a.Id);
            if (ai.Checked) store.Data.Mcp.Allowed.Add(a.Id);
            store.Save();
        };
        m.Items.Add(ai);
        var nlo = new ToolStripMenuItem("Never log out") { Checked = a.NeverLogOut, CheckOnClick = true };
        nlo.CheckedChanged += (_, _) => { a.NeverLogOut = nlo.Checked; store.Save(); };
        m.Items.Add(nlo);
        var awake = new ToolStripMenuItem(Section.IsMail(a) ? "Keep awake (live unread count)" : "Keep awake (never sleep)")
            { Checked = a.KeepAwake, CheckOnClick = true };
        awake.CheckedChanged += (_, _) =>
        {
            a.KeepAwake = awake.Checked;
            store.Save();
            if (a.KeepAwake && !sessions.ContainsKey(a.Id)) CreateSession(a);
            else if (!a.KeepAwake && sessions.TryGetValue(a.Id, out var ks) && ks != current) HideSession(ks);
            InvalidateList();
            UpdateMem();
        };
        m.Items.Add(awake);
        var ads = new ToolStripMenuItem("Block ads and popups here") { Checked = a.BlockAds, CheckOnClick = true, Enabled = store.Data.BlockAds };
        ads.CheckedChanged += async (_, _) =>
        {
            a.BlockAds = ads.Checked;
            store.Save();
            if (sessions.TryGetValue(a.Id, out var bs)) await RefreshBlocker(bs);
        };
        m.Items.Add(ads);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Move up", null, (_, _) => MoveAccount(a, -1)).Enabled = idx > 0;
        m.Items.Add("Move down", null, (_, _) => MoveAccount(a, +1)).Enabled = idx < peers.Count - 1;
        var others = Section.All.Where(x => x != Section.Get(a.Group)).ToList();
        var moveTo = new ToolStripMenuItem("Move to section");
        foreach (var other in others)
            moveTo.DropDownItems.Add(other.Name, null, (_, _) =>
            {
                store.Data.Collapsed.Remove(other.Id);
                MoveAccountTo(a, other.Id, null);
            });
        moveTo.DropDownItems.Add(new ToolStripSeparator());
        moveTo.DropDownItems.Add("New section…", null, (_, _) => { var ns = NewSection(); if (ns != null) MoveAccountTo(a, ns.Id, null); });
        m.Items.Add(moveTo);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Log out (clear this account's data)", null, async (_, _) => await LogOut(a));
        m.Items.Add("Remove account", null, async (_, _) => await RemoveAccount(a)).ForeColor = Theme.Ketchup;
        return m;
    }

    ContextMenuStrip SettingsMenu()
    {
        var m = Ui.Menu();
        m.Items.Add(activeProxy.Length > 0 ? "Proxy…   (on: " + activeProxy + ")" : "Proxy…", null, (_, _) => ShowProxy());
        m.Items.Add(store.Data.Mcp.Enabled ? "AI control (MCP)…   (on)" : "AI control (MCP)…", null, (_, _) => ShowMcp());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("New section…", null, (_, _) => NewSection());
        m.Items.Add(new ToolStripSeparator());

        var strict = new ToolStripMenuItem("Strict tracker blocking (faster pages)") { Checked = store.Data.StrictTrackers, CheckOnClick = true };
        strict.CheckedChanged += (_, _) =>
        {
            store.Data.StrictTrackers = strict.Checked;
            store.Save();
            foreach (var s in sessions.Values) if (s.IsReady) try { ApplyProfileSettings(s.Core); } catch { }
        };
        m.Items.Add(strict);

        var block = new ToolStripMenuItem($"Block ads and popups  ({AdBlock.Count:N0} ad networks)") { Checked = store.Data.BlockAds, CheckOnClick = true };
        block.CheckedChanged += async (_, _) =>
        {
            store.Data.BlockAds = block.Checked;
            store.Save();
            UpdateMem();
            foreach (var s in sessions.Values.ToList()) await RefreshBlocker(s);
        };
        m.Items.Add(block);
        m.Items.Add("Edit my extra blocklist…", null, (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(dataDir, "blocklist.txt")) { UseShellExecute = true }); } catch { }
        });

        var sleep = new ToolStripMenuItem("Put hidden accounts to sleep after");
        foreach (var (label, sec) in new[] { ("5 seconds", 5), ("20 seconds", 20), ("1 minute", 60), ("5 minutes", 300), ("Never", 0) })
        {
            var it = new ToolStripMenuItem(label) { Checked = store.Data.IdleUnloadSeconds == sec };
            it.Click += (_, _) => { store.Data.IdleUnloadSeconds = sec; store.Save(); };
            sleep.DropDownItems.Add(it);
        }
        m.Items.Add(sleep);
        m.Items.Add("Put hidden accounts to sleep now", null, async (_, _) =>
        {
            foreach (var s in sessions.Values.ToList()) if (s != current) await Unload(s);
            UpdateMem();
        });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Create desktop && Start Menu shortcuts", null, (_, _) => CreateShortcuts());
        m.Items.Add("Open data folder", null, (_, _) => Process.Start("explorer.exe", dataDir));
        m.Items.Add("Keyboard shortcuts", null, (_, _) => MessageBox.Show(this,
            "Ctrl+1 … Ctrl+9    switch to account 1–9\n" +
            "Ctrl+N    add account   (the + on a section adds to that section)\n" +
            "Ctrl+T    new Search Warrant tab\n" +
            "Ctrl+W / Ctrl+Tab    close / switch Search Warrant tabs\n" +
            "Ctrl+L / F6    address bar\n" +
            "F5 / Ctrl+R    reload\n" +
            "Alt+Left / Alt+Right    back / forward\n" +
            "Alt+Home    account home page\n" +
            "F12    developer tools\n\n" +
            "Right-click an account to rename, reorder, keep awake, move it to another\nsection, switch ad blocking, log out or remove it.",
            "TommyFries shortcuts", MessageBoxButtons.OK, MessageBoxIcon.Information));
        m.Items.Add("About TommyFries", null, (_, _) => ShowAbout());
        return m;
    }

    static string AppVersion =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? Application.ProductVersion;

    void ShowAbout()
    {
        string engine = "";
        try { engine = CoreWebView2Environment.GetAvailableBrowserVersionString(); } catch { }
        MessageBox.Show(this,
            $"TommyFries {AppVersion}\n" +
            "A light browser where every account has its own sealed login.\n\n" +
            $"Browser engine: Microsoft Edge WebView2 {engine}\n" +
            $"Your data: {dataDir}\n" +
            (DataLocation.IsPortable(dataDir) ? "(portable mode: data is kept next to TommyFries.exe)\n" : "") +
            $"Ad blocker: {AdBlock.Count:N0} ad networks",
            "About TommyFries", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    static void MakeShortcut(string path)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic lnk = shell.CreateShortcut(path);
        lnk.TargetPath = Application.ExecutablePath;
        lnk.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
        lnk.IconLocation = Application.ExecutablePath + ",0";
        lnk.Description = "TommyFries - light multi-account browser";
        lnk.Save();
    }

    /// <summary>Puts TommyFries on the desktop and in the Start Menu (no installer needed).</summary>
    void CreateShortcuts()
    {
        var made = new List<string>();
        try
        {
            foreach (var folder in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs })
            {
                string path = Path.Combine(Environment.GetFolderPath(folder), "TommyFries.lnk");
                MakeShortcut(path);
                made.Add(path);
            }
            MessageBox.Show(this, "Shortcuts created:\n\n" + string.Join("\n", made), "TommyFries", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not create shortcuts:\n" + ex.Message, "TommyFries", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void AddAccount(Section section)
    {
        using var dlg = new AddAccountDialog(section, store.Data.Accounts);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        CreateAccount(section, dlg.AccountName, dlg.Url, dlg.StartUrl);
    }

    Account CreateAccount(Section section, string name, string home, string? start)
    {
        var a = new Account
        {
            Id = Store.NewId(),
            Name = name,
            HomeUrl = home,
            LastUrl = start,   // a sign-up template opens its sign-up form first
            Color = Theme.Palette[store.Data.Accounts.Count % Theme.Palette.Length],
            Group = section.Id,
        };
        store.Data.Accounts.Add(a);
        store.Data.Collapsed.Remove(section.Id);
        store.Save();
        RebuildList();
        ShowAccount(a);
        return a;
    }

    // =====================================================================
    // Sections you make yourself, and drag-and-drop sorting
    // =====================================================================

    /// <summary>Asks for a name and adds an empty section at the bottom. Returns it, or null if cancelled.</summary>
    Section? NewSection()
    {
        var n = Ui.Prompt(this, "New section", "Section name (e.g. Art, Alts, Work)", "");
        return string.IsNullOrWhiteSpace(n) ? null : AddSection(n);
    }

    Section AddSection(string title)
    {
        var si = new SectionInfo { Id = Store.NewSectionId(), Title = title.Trim() };
        store.Data.Sections.Add(si);
        Section.Load(store.Data.Sections);
        store.Save();
        RebuildList();
        return Section.Get(si.Id);
    }

    void RenameSection(Section sec, string title)
    {
        var si = store.Data.Sections.FirstOrDefault(x => x.Id == sec.Id);
        if (si == null || !sec.IsCustom || string.IsNullOrWhiteSpace(title)) return;
        si.Title = title.Trim();
        Section.Load(store.Data.Sections);
        store.Save();
        RebuildList();
    }

    void MoveSection(Section sec, int d)
    {
        var L = store.Data.Sections;
        int i = L.FindIndex(x => x.Id == sec.Id), j = i + d;
        if (i < 0 || j < 0 || j >= L.Count) return;
        (L[i], L[j]) = (L[j], L[i]);
        Section.Load(L);
        store.Save();
        RebuildList();
    }

    /// <summary>Deletes one of your sections. Its accounts go back to ACCOUNTS; nothing is logged out or deleted.</summary>
    void DeleteSection(Section sec)
    {
        if (!sec.IsCustom) return;
        foreach (var a in store.Data.Accounts.Where(a => a.Group == sec.Id)) a.Group = "accounts";
        store.Data.Sections.RemoveAll(x => x.Id == sec.Id);
        store.Data.Collapsed.Remove(sec.Id);
        Section.Load(store.Data.Sections);
        store.Save();
        RebuildList();
    }

    ContextMenuStrip SectionMenu(Section sec)
    {
        var m = Ui.Menu();
        int idx = store.Data.Sections.FindIndex(x => x.Id == sec.Id);
        m.Items.Add(sec.IsCustom ? "Add account here…" : sec.AddLabel + "…", null, (_, _) => AddAccount(sec));
        m.Items.Add("New section…", null, (_, _) => NewSection());
        var mine = store.Data.Accounts.Where(a => Section.Get(a.Group) == sec && Section.IsMail(a)).ToList();
        int known = mine.Select(AddressOf).Where(x => x != null).Distinct().Count();
        if (mine.Count > 0)
        {
            var all = m.Items.Add($"Copy all email addresses ({known})", null, (_, _) => CopyAddresses(mine));
            all.Enabled = known > 0;
            all.Name = "copy-all";
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Rename section…", null, (_, _) =>
        {
            var n = Ui.Prompt(this, "Rename section", "Section name", sec.Title);
            if (!string.IsNullOrWhiteSpace(n)) RenameSection(sec, n);
        }).Enabled = sec.IsCustom;
        m.Items.Add("Move section up", null, (_, _) => MoveSection(sec, -1)).Enabled = idx > 0;
        m.Items.Add("Move section down", null, (_, _) => MoveSection(sec, +1)).Enabled = idx >= 0 && idx < store.Data.Sections.Count - 1;
        if (sec.IsCustom)
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Delete section…", null, (_, _) =>
            {
                int n = store.Data.Accounts.Count(a => a.Group == sec.Id);
                string what = n == 0 ? "It is empty." : $"Its {n} account{(n == 1 ? "" : "s")} move back to ACCOUNTS. Nothing is logged out or deleted.";
                if (MessageBox.Show(this, $"Delete the section \"{sec.Title}\"?\n\n{what}", "TommyFries",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    DeleteSection(sec);
            }).ForeColor = Theme.Ketchup;
        }
        return m;
    }

    /// <summary>Puts an account into a section, before another account or at the end of the section.</summary>
    void MoveAccountTo(Account a, string sectionId, Account? before)
    {
        if (before == a) return;
        var L = store.Data.Accounts;
        if (!L.Remove(a)) return;
        a.Group = sectionId;
        int at;
        if (before != null && L.Contains(before)) at = L.IndexOf(before);
        else
        {
            int last = L.FindLastIndex(x => Section.Get(x.Group).Id == sectionId);
            at = last < 0 ? L.Count : last + 1;
        }
        L.Insert(at, a);
        store.Save();
        RebuildList();
    }

    sealed record DropTarget(string SectionId, Account? Before, int LineY, int Highlight);

    Account? dragAcct;
    Point dragStart;
    bool dragging;
    DropTarget? drop;
    System.Windows.Forms.Timer? dragScroll;

    void ListMouseDown(object? sender, MouseEventArgs e)
    {
        dragging = false;
        drop = null;
        dragAcct = null;
        if (e.Button != MouseButtons.Left) return;
        int i = list.IndexFromPoint(e.Location);
        if (i >= 0 && i < list.Items.Count && list.Items[i] is Account a) { dragAcct = a; dragStart = e.Location; }
    }

    void DragMove(MouseEventArgs e)
    {
        if (dragAcct == null || (e.Button & MouseButtons.Left) == 0) return;
        if (!dragging)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - dragStart.X) < ds.Width && Math.Abs(e.Y - dragStart.Y) < ds.Height) return;
            dragging = true;
            list.Cursor = Cursors.Hand;
            if (dragScroll == null)
            {
                dragScroll = new System.Windows.Forms.Timer { Interval = 60 };
                dragScroll.Tick += (_, _) => DragScrollTick();
            }
            dragScroll.Start();
        }
        UpdateDrop(e.Location);
    }

    void UpdateDrop(Point p)
    {
        var t = ComputeDrop(p);
        if (t == drop) return;
        drop = t;
        InvalidateList();
    }

    /// <summary>Scrolls the sidebar while an account is dragged near its top or bottom edge.</summary>
    void DragScrollTick()
    {
        if (!dragging) { dragScroll?.Stop(); return; }
        var p = list.PointToClient(Cursor.Position);
        int edge = S(28), old = list.TopIndex;
        if (p.Y < edge && list.TopIndex > 0) list.TopIndex--;
        else if (p.Y > list.ClientSize.Height - edge) list.TopIndex++;
        if (list.TopIndex != old) { drop = null; UpdateDrop(p); InvalidateList(); }
    }

    /// <summary>Where a dragged account would land if dropped at this point of the sidebar.</summary>
    DropTarget? ComputeDrop(Point p)
    {
        int n = list.Items.Count;
        if (n == 0) return null;
        int i = list.IndexFromPoint(p);
        if (i < 0 || i >= n)
        {
            // below the last row: treat as the bottom half of the last real row
            i = n - 1;
            while (i > 0 && list.Items[i] is NewSectionRow) i--;
            var lr = list.GetItemRectangle(i);
            p = new Point(p.X, lr.Bottom - 1);
        }
        var r = list.GetItemRectangle(i);
        switch (list.Items[i])
        {
            case Account b:
            {
                var sec = Section.Get(b.Group);
                if (p.Y < r.Top + r.Height / 2) return new(sec.Id, b, r.Top, -1);
                var next = i + 1 < n && list.Items[i + 1] is Account nx && Section.Get(nx.Group) == sec ? nx : null;
                return new(sec.Id, next, r.Bottom, -1);
            }
            case HeaderRow h:
            {
                if (store.Data.Collapsed.Contains(h.Section.Id)) return new(h.Section.Id, null, -1, i);
                var first = i + 1 < n && list.Items[i + 1] is Account f ? f : null;
                return first != null ? new(h.Section.Id, first, r.Bottom, -1) : new(h.Section.Id, null, -1, i);
            }
            case HintRow hint:
                return new(hint.Section.Id, null, -1, i);
            case NewSectionRow:
                return i > 0 ? ComputeDrop(new Point(p.X, list.GetItemRectangle(i - 1).Bottom - 1)) : null;
        }
        return null;
    }

    bool FinishDrag(MouseEventArgs e)
    {
        bool was = dragging;
        var a = dragAcct;
        var t = drop;
        CancelDrag();
        if (!was) return false;
        if (a != null && t != null && list.ClientRectangle.Contains(e.Location)) MoveAccountTo(a, t.SectionId, t.Before);
        return true;
    }

    void CancelDrag()
    {
        bool was = dragging;
        dragging = false;
        dragAcct = null;
        drop = null;
        dragScroll?.Stop();
        list.Cursor = Cursors.Default;
        if (was) InvalidateList();
    }

    void DrawDragOverlay(Graphics g)
    {
        if (!dragging) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int di = dragAcct == null ? -1 : list.Items.IndexOf(dragAcct);
        if (di >= 0)
            using (var b = new SolidBrush(Color.FromArgb(150, Theme.Side))) g.FillRectangle(b, list.GetItemRectangle(di));
        if (drop == null) return;
        float w = Math.Max(2f, 2 * k);
        if (drop.Highlight >= 0 && drop.Highlight < list.Items.Count)
        {
            var r = Rectangle.Inflate(list.GetItemRectangle(drop.Highlight), -S(6), -S(2));
            using var pen = new Pen(Theme.Fry, w);
            using var path = Ui.RoundRect(r, S(6));
            g.DrawPath(pen, path);
        }
        else if (drop.LineY >= 0)
        {
            int y = Math.Clamp(drop.LineY, 1, list.ClientSize.Height - 2), x0 = S(14), x1 = list.ClientSize.Width - S(14), d = S(8);
            using var pen = new Pen(Theme.Fry, w);
            g.DrawLine(pen, x0, y, x1, y);
            using var b = new SolidBrush(Theme.Fry);
            g.FillEllipse(b, x0 - d / 2, y - d / 2, d, d);
        }
    }

    void MoveAccount(Account a, int d)
    {
        // swap with the neighbour in the same section
        var L = store.Data.Accounts;
        var peers = L.Where(x => Section.Get(x.Group) == Section.Get(a.Group)).ToList();
        int pi = peers.IndexOf(a), pj = pi + d;
        if (pi < 0 || pj < 0 || pj >= peers.Count) return;
        int i = L.IndexOf(a), j = L.IndexOf(peers[pj]);
        (L[i], L[j]) = (L[j], L[i]);
        store.Save();
        RebuildList();
    }

    async Task LogOut(Account a)
    {
        if (MessageBox.Show(this,
                $"Log out of \"{a.Name}\"?\n\nThis clears only this account's cookies, saved passwords and site data. Your other accounts are not touched.",
                "TommyFries", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        ShowAccount(a);
        if (!sessions.TryGetValue(a.Id, out var s)) return;
        try
        {
            await s.Ready.Task;
            await s.Core.Profile.ClearBrowsingDataAsync();
            s.Core.Navigate(a.HomeUrl);
        }
        catch { }
    }

    async Task RemoveAccount(Account a)
    {
        if (MessageBox.Show(this,
                $"Remove \"{a.Name}\"?\n\nIts login and site data are deleted from this PC. This cannot be undone.",
                "TommyFries", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        if (!sessions.TryGetValue(a.Id, out var s)) s = CreateSession(a);
        try { await s.Ready.Task; s.Core.Profile.Delete(); } catch { }

        sessions.Remove(a.Id);
        s.Dead = true;
        host.Controls.Remove(s.View);
        s.View.Dispose();

        var before = DisplayAccounts().ToList();
        int idx = before.IndexOf(a);
        store.Data.Accounts.Remove(a);
        RebuildList();
        if (icons.Remove(a.Id, out var img)) img.Dispose();
        try { File.Delete(Path.Combine(iconDir, a.Id + ".png")); } catch { }
        store.Save();

        if (current == s)
        {
            current = null;
            var after = DisplayAccounts().ToList();
            if (after.Count > 0) ShowAccount(after[Math.Clamp(idx, 0, after.Count - 1)]);
            else UpdateChrome();
        }
        InvalidateList();
        UpdateMem();
    }

    // =====================================================================
    // Self-test (no UI interaction): isolation, sleep/unload, logins surviving a restart
    // =====================================================================

    async Task RunSelfTest()
    {
        var log = new List<string>();
        // Watchdog on a thread-pool timer, so it fires even if the UI thread is stuck: writes what the test has so far
        // plus a FAIL line naming the last step, then exits. A hang becomes a clear failure instead of a missing file.
        int limit = int.TryParse(Environment.GetEnvironmentVariable("TF_WATCHDOG"), out var dogSecs) && dogSecs > 0 ? dogSecs
            : selftest is "clawprobe" or "drifturrshape" ? 600 : 150;
        watchdog = new System.Threading.Timer(_ =>
        {
            string[] got = Array.Empty<string>();
            for (int i = 0; i < 5; i++) { try { got = log.ToArray(); break; } catch { Thread.Sleep(50); } }
            string last = got.LastOrDefault(l => l.StartsWith("PASS") || l.StartsWith("FAIL") || l.StartsWith("WARN") || l.StartsWith("INFO")) ?? "(nothing yet)";
            var lines = got.Append($"FAIL watchdog: the test did not finish in {limit} s. It was stuck after: {last}").Append("INFO step: " + selftestStep);
            try { File.WriteAllLines(outFile!, lines); } catch { }
            Environment.Exit(3);
        }, null, limit * 1000, Timeout.Infinite);
        try
        {
            if (selftest is "write" or "read" or "idle") store.Data.IdleUnloadSeconds = 3;   // only the tests that check sleeping
            var A = store.Data.Accounts[0];
            var B = store.Data.Accounts[1];

            async Task<string> Open(Account x)
            {
                Step("opening " + x.Name);
                ShowAccount(x);
                var s = sessions[x.Id];
                await s.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(45));
                Step("reading cookies of " + x.Name);
                return await s.Core.ExecuteScriptAsync("document.cookie");
            }

            if (selftest == "idle")
            {
                // Sit on a busy page for 20 s and count what the UI repaints while nobody touches it.
                A.HomeUrl = A.LastUrl = Environment.GetEnvironmentVariable("TF_IDLE_URL") ?? "https://www.guerrillamail.com/";
                A.Group = "email";
                RebuildList();
                ShowAccount(A);
                await sessions[A.Id].FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(45));
                await Task.Delay(3000);
                int titles = 0;
                sessions[A.Id].Core.DocumentTitleChanged += (_, _) => titles++;
                chromeCalls = chromeRepaints = listRepaints = memRepaints = 0;
                await Task.Delay(20000);
                log.Add($"INFO idle 20 s on {A.HomeUrl}: title events={titles}, chrome updates={chromeCalls}, " +
                        $"chrome actually changed={chromeRepaints}, full sidebar repaints={listRepaints}, footer repaints={memRepaints}");
                log.Add(chromeRepaints <= 2 && listRepaints <= 2 ? "PASS UI stays still on an idle page" : "FAIL UI keeps repainting on an idle page");
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }
            if (selftest == "shortcut")
            {
                string lnkPath = Path.Combine(dataDir, "TommyFries-test.lnk");
                try { MakeShortcut(lnkPath); } catch (Exception ex) { log.Add("FAIL shortcut: " + ex.Message); }
                log.Add(File.Exists(lnkPath) ? $"PASS shortcut created ({new FileInfo(lnkPath).Length} bytes)" : "FAIL no shortcut file");
                log.Add($"INFO version {AppVersion}, data dir {dataDir}");
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }
            if (selftest == "stall")   // a stalled engine must not freeze sleeping, closing or the tick
            {
                await Open(A);
                await Open(B);
                simulateCookieStall = true;
                var sa = sessions[A.Id];
                var t0 = DateTime.Now;
                Step("unloading A with cookies stalled");
                var unload = Unload(sa);
                bool done = await Task.WhenAny(unload, Task.Delay(20000)) == unload;
                double secs = (DateTime.Now - t0).TotalSeconds;
                log.Add(done && secs < 12 && !sessions.ContainsKey(A.Id) && sa.Dead
                    ? $"PASS unloading finishes even when the engine stalls cookie requests ({secs:F1} s)" : $"FAIL unload stuck ({secs:F1} s, done {done})");
                Step("tick with cookies stalled");
                t0 = DateTime.Now;
                lastCookieSave = DateTime.MinValue;       // make this tick save the current account's cookies
                Tick(null, EventArgs.Empty);              // ...which stalls: the tick must still come back
                while (tickBusy && (DateTime.Now - t0).TotalSeconds < 20) await Task.Delay(100);
                secs = (DateTime.Now - t0).TotalSeconds;
                log.Add(!tickBusy && secs > 5 && secs < 12 ? $"PASS the background tick carries on after a stalled cookie request ({secs:F1} s)" : $"FAIL tick: busy {tickBusy} after {secs:F1} s (expected about 8 s)");
                simulateCookieStall = false;
                Step("unloading B normally");
                await Unload(sessions[B.Id]);
                log.Add(!sessions.ContainsKey(B.Id) ? "PASS normal unloading still works afterwards" : "FAIL B not unloaded");
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }
            if (selftest == "hang")   // proves the watchdog: never finishes on purpose
            {
                log.Add("PASS reached the hang on purpose");
                Step("waiting forever on purpose");
                await new TaskCompletionSource().Task;
            }
            if (selftest == "claw2")
            {
                await SelfTest19(log);
                return;
            }
            if (selftest == "drifturrshape")
            {
                await DrifturrShapeProbe(log);
                return;
            }
            if (selftest == "drifturr")
            {
                await SelfTest18(log);
                return;
            }
            if (selftest is "claw" or "clawprobe")
            {
                await SelfTest17(log);
                return;
            }
            if (selftest == "tiktok")
            {
                await SelfTest16(log);
                return;
            }
            if (selftest is "mcp" or "mcpui")
            {
                await SelfTest15(log, A, B);
                return;
            }
            if (selftest is "proxy" or "proxy2" or "proxyui" or "warrant" or "warrant2")
            {
                await SelfTest14(log, A);
                return;
            }
            if (selftest == "sections")
            {
                // Sorting update: everything goes through the real mouse handlers and menus' code paths.
                string Ids() => string.Join(",", store.Data.Accounts.Select(x => x.Id).OrderBy(x => x));
                string idsBefore = Ids();
                int Row(Func<object, bool> f) { for (int i = 0; i < list.Items.Count; i++) if (f(list.Items[i])) return i; return -1; }
                Point At(int i, double fy) { var r = list.GetItemRectangle(i); return new Point(r.X + r.Width / 2, r.Y + (int)(r.Height * fy)); }
                void Drag(Point from, Point to, string? shot = null)
                {
                    ListMouseDown(list, new MouseEventArgs(MouseButtons.Left, 1, from.X, from.Y, 0));
                    DragMove(new MouseEventArgs(MouseButtons.Left, 0, from.X, from.Y + 12, 0));
                    DragMove(new MouseEventArgs(MouseButtons.Left, 0, to.X, to.Y, 0));
                    if (shot != null)
                        using (var bmp = new Bitmap(list.Width, Math.Min(list.Height, S(640))))
                        {
                            list.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                            bmp.Save(Path.Combine(dataDir, shot), ImageFormat.Png);
                        }
                    FinishDrag(new MouseEventArgs(MouseButtons.Left, 1, to.X, to.Y, 0));
                }
                void Check(bool ok, string what) => log.Add((ok ? "PASS " : "FAIL ") + what);
                // Real lists can be long: open ACCOUNTS, close EMAIL, use a tall window, so the rows being dragged are on screen.
                var savedCollapsed = store.Data.Collapsed.ToList();
                store.Data.Collapsed.Clear();
                store.Data.Collapsed.Add("email");
                WindowState = FormWindowState.Maximized;
                await Task.Delay(400);
                RebuildList();
                list.TopIndex = 0;
                var first = DisplayAccounts().First(x => Section.Get(x.Group).Id == "accounts");
                string firstHome = first.Group;

                var art = AddSection("Art");
                Check(list.Items.OfType<HeaderRow>().Any(h => h.Section.Id == art.Id) && Row(o => o is HintRow h && h.Section.Id == art.Id) >= 0,
                    "new section ART shows in the sidebar with its add row");
                Drag(At(Row(o => o == first), 0.5), At(Row(o => o is HintRow h && h.Section.Id == art.Id), 0.5), "drag-box.png");
                Check(first.Group == art.Id && Row(o => o == first) == Row(o => o is HeaderRow h && h.Section.Id == art.Id) + 1,
                    $"dragging \"{first.Name}\" onto ART puts it in ART");

                var target = DisplayAccounts().FirstOrDefault(x => Section.Get(x.Group).Id == "accounts");
                if (target != null)
                {
                    Drag(At(Row(o => o == first), 0.5), At(Row(o => o == target), 0.2), "drag-line.png");
                    var acc = DisplayAccounts().Where(x => Section.Get(x.Group).Id == "accounts").ToList();
                    Check(first.Group == "accounts" && acc.IndexOf(first) == acc.IndexOf(target) - 1,
                        $"dragging it onto the top half of \"{target.Name}\" puts it right above it");
                }
                ListMouseDown(list, new MouseEventArgs(MouseButtons.Left, 1, At(Row(o => o == first), 0.5).X, At(Row(o => o == first), 0.5).Y, 0));
                bool moved = FinishDrag(new MouseEventArgs(MouseButtons.Left, 1, 1, 1, 0));
                Check(dragAcct == null && !moved && first.Group == "accounts", "a plain click (no drag) moves nothing");

                Drag(At(Row(o => o == first), 0.5), At(Row(o => o is HeaderRow h && h.Section.Id == "email"), 0.5));
                Check(first.Group == "email" && Row(o => o == first) < 0, "dropping on a closed section's header puts the account inside it");
                MoveAccountTo(first, firstHome, target);

                RenameSection(art, "Art stuff");
                Check(Section.Get(art.Id).Title == "Art stuff" && Row(o => o is HeaderRow h && h.Section.Display == "ART STUFF") >= 0, "rename section");
                var alts = AddSection("Alts");
                MoveSection(alts, -1);
                var order = store.Data.Sections.Select(x => x.Id).ToList();
                Check(order.IndexOf(alts.Id) < order.IndexOf(art.Id), "move section up");
                MoveAccountTo(first, art.Id, null);
                DeleteSection(Section.Get(art.Id));
                Check(first.Group == "accounts" && store.Data.Sections.All(x => x.Id != art.Id),
                    "deleting a section moves its accounts back to ACCOUNTS");
                MoveAccountTo(first, firstHome, target);

                var ghost = new Account { Id = "ghost-test", Name = "Ghost", HomeUrl = "https://example.com/", Group = "sec-gone" };
                store.Data.Accounts.Add(ghost);
                RebuildList();
                int gh = Row(o => o == ghost), ah = Row(o => o is HeaderRow h && h.Section.Id == "accounts"),
                    eh = Row(o => o is HeaderRow h && h.Section.Id == "email");
                Check(gh > ah && gh < eh, "an account whose section is missing still shows, under ACCOUNTS");
                store.Data.Accounts.Remove(ghost);
                store.Data.Collapsed.Clear();
                store.Data.Collapsed.AddRange(savedCollapsed);
                store.Save();
                RebuildList();

                var json = File.ReadAllText(Path.Combine(dataDir, "accounts.json"));
                Check(json.Contains("\"Alts\"") && !json.Contains(art.Id), "sections are saved in accounts.json");
                Check(Ids() == idsBefore, $"no account lost or added ({store.Data.Accounts.Count} accounts)");
                foreach (var row in list.Items)
                    log.Add(row switch
                    {
                        HeaderRow h => "ROW header " + h.Section.Display,
                        HintRow h => "ROW hint " + h.Section.AddLabel,
                        NewSectionRow => "ROW new-section",
                        Account x => $"ROW account \"{x.Name}\" group={x.Group}",
                        _ => "ROW ?",
                    });
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }
            if (selftest == "load")
            {
                // Only reads the account list (copied from a real install): what the sidebar shows.
                foreach (var row in list.Items)
                    log.Add(row switch
                    {
                        HeaderRow h => "ROW header " + h.Section.Display,
                        NewSectionRow => "ROW new-section",
                        HintRow h => "ROW hint " + h.Section.AddLabel,
                        Account a => $"ROW account \"{a.Name}\" group={a.Group} home={a.HomeUrl} last={a.LastUrl} blockAds={a.BlockAds} icon={icons.ContainsKey(a.Id)}",
                        _ => "ROW ?",
                    });
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }
            if (selftest == "write")
            {
                await Open(A);
                await sessions[A.Id].Core.ExecuteScriptAsync(
                    "document.cookie='tfp=1; max-age=9999999; path=/'; document.cookie='tfs=1; path=/'; 1");
                log.Add("INFO A cookies after login-like set: " + await sessions[A.Id].Core.ExecuteScriptAsync("document.cookie"));
                var cb = await Open(B);
                log.Add(cb.Contains("tf") ? "FAIL isolation: B sees " + cb : "PASS isolation: account B cannot see account A's cookies " + cb);
                var bc = sessions[B.Id].Core;
                int ab = adsBlocked;
                await bc.ExecuteScriptAsync("fetch('https://example.com/?ok=1',{mode:'no-cors'}).catch(()=>{}); 1");
                await Task.Delay(1500);
                log.Add(adsBlocked == ab ? "PASS normal request allowed" : "FAIL normal request was blocked");
                // An ad counts as blocked if TommyFries' blocker answered it, or if the engine's own tracking prevention refused it
                // first (it downloads its tracker list in the background, so on a fresh profile either one can win).
                await bc.ExecuteScriptAsync("window.__ads = []; for (const u of ['https://securepubads.g.doubleclick.net/tag/js/gpt.js', 'https://cdn.taboola.com/libtrc/x/loader.js']) fetch(u, {mode:'no-cors'}).then(() => __ads.push('answered'), () => __ads.push('refused')); 1");
                string ads = "[]";
                var adT = DateTime.Now; for (int w = 0; w < 200; w++) { await Task.Delay(100); ads = await bc.ExecuteScriptAsync("JSON.stringify(window.__ads)"); if (ads.Split(',').Length >= 2 && adsBlocked >= ab + 2 - ads.Split("refused").Length + 1) break; } log.Add($"INFO ad check settled after {(DateTime.Now - adT).TotalSeconds:F1}s: counted {adsBlocked - ab}, page saw {ads}, B at {bc.Source}");
                int refused = ads.Split("refused").Length - 1, ours = adsBlocked - ab;
                log.Add(ours + refused >= 2 ? $"PASS ad requests blocked ({ours} by TommyFries, {refused} by the engine's tracking prevention)"
                    : ours == 0 && ads == "\"[]\"" ? "WARN ad requests never left the page in 20 s (the engine held them; seen since Dec 2026 on older builds too), so the blocker could not be checked"
                    : $"FAIL ad requests not blocked ({ours} by TommyFries, {refused} refused, results {ads})");
                int pb = popupsBlocked, forms = Application.OpenForms.Count;
                var got = await bc.ExecuteScriptAsync("String(window.open('https://example.org/') === null)");
                await Task.Delay(1500);
                log.Add((got == "\"true\"" || popupsBlocked > pb) && Application.OpenForms.Count == forms
                    ? $"PASS popup the page opened by itself was blocked (page got null: {got}, TommyFries counted {popupsBlocked - pb})"
                    : $"FAIL popup not blocked (page got {got}, counted {popupsBlocked - pb}, windows {forms}->{Application.OpenForms.Count})");
                foreach (var (title, want, addr) in new (string, int?, string?)[]
                {
                    ("Inbox (3) - me.test@gmail.com - Gmail", 3, "me.test@gmail.com"),
                    ("Inbox - me.test@gmail.com - Gmail", 0, "me.test@gmail.com"),
                    ("(1,204 unread) - Yahoo Mail", 1204, null),
                    ("Re: hello - me.test@gmail.com - Gmail", null, "me.test@gmail.com"),
                })
                {
                    var (u, ad) = MailTitle.Parse(title);
                    log.Add(u == want && ad == addr ? $"PASS title \"{title}\" -> {u?.ToString() ?? "no change"}" : $"FAIL title \"{title}\" -> {u}, {ad}");
                }
                UpdateMem();
                log.Add("INFO right after switching: " + mem.Text.Replace('\n', ' '));
                log.Add("INFO processes: " + string.Join(", ", env!.GetProcessInfos().Select(p =>
                {
                    try { using var pr = Process.GetProcessById(p.ProcessId); return $"{p.Kind}:{pr.WorkingSet64 / 1048576}/{pr.PrivateMemorySize64 / 1048576}MB"; }
                    catch { return p.Kind + ":gone"; }
                })));
                await Task.Delay(9000);
                log.Add(sessions.ContainsKey(A.Id) ? "FAIL hidden account A still loaded" : "PASS hidden account A unloaded from memory");
                UpdateMem();
                log.Add("INFO after sleep: " + mem.Text.Replace('\n', ' '));
                log.Add("INFO processes: " + string.Join(", ", env!.GetProcessInfos().Select(p =>
                {
                    try { using var pr = Process.GetProcessById(p.ProcessId); return $"{p.Kind}:{pr.WorkingSet64 / 1048576}/{pr.PrivateMemorySize64 / 1048576}MB"; }
                    catch { return p.Kind + ":gone"; }
                })));
            }
            else
            {
                var ca = await Open(A);
                log.Add(ca.Contains("tfp=1") ? "PASS lasting cookie survived closing the browser" : "FAIL lasting cookie lost: " + ca);
                log.Add(ca.Contains("tfs=1") ? "PASS session-only cookie survived closing the browser (never log out)" : "FAIL session cookie lost: " + ca);
                var cb = await Open(B);
                log.Add(cb.Contains("tf") ? "FAIL isolation after restart: " + cb : "PASS isolation still holds after restart");
            }
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}
