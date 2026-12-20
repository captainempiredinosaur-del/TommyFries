using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TommyFries;

/// <summary>One inbox as Mail Claw shows it. Kept in memory only.</summary>
sealed class ClawInbox
{
    public string State = "";          // loading, ok, signedout, error
    public string Updated = "";
    public int Unread;
    public string? Address;
    public JsonArray Messages = new();
}

/// <summary>
/// Mail Claw: every saved Gmail inbox in one scrollable list, under the Search Warrant button.
/// Each inbox is read by a short-lived hidden view in that account's own profile, the same as opening Gmail there,
/// then the view is closed. Accounts themselves are never changed: no session is created, nothing is marked read,
/// and the account's page, unread count and settings stay as they were.
/// </summary>
sealed partial class MainForm
{
    const string ClawProfile = "mail-claw";
    BufferedPanel clawBtn = null!;
    bool clawHover, clawOpen, clawRefreshing;
    WebView2? clawView;
    Task? clawReady, clawRefreshTask;
    int clawRefreshes;
    readonly Dictionary<string, ClawInbox> clawCache = new();

    /// <summary>The inbox address read for an account (tests point it at a local fake Gmail).</summary>
    Func<Account, string> ClawUrlFor = _ => "https://mail.google.com/mail/u/0/#inbox";

    /// <summary>Drifturr Mail's own API base for an account (tests point it at a local fake).</summary>
    Func<Account, string> ClawDrifturrBase = _ => "https://drifturrmail.com";

    static bool IsGmail(Account a) => a.Site == "mail.google.com" || a.Site == "gmail.com";
    static bool IsDrifturr(Account a) => a.Site == "drifturrmail.com";
    /// <summary>Inboxes Mail Claw can read in full (messages listed under them).</summary>
    static bool ClawReads(Account a) => IsGmail(a) || IsDrifturr(a);

    IEnumerable<Account> ClawFull => DisplayAccounts().Where(ClawReads);
    IEnumerable<Account> ClawOthers => DisplayAccounts().Where(a => !ClawReads(a) && Section.IsMail(a));

    /// <summary>The account's email address: from its tab title, or remembered by Mail Claw. Never changes the account.</summary>
    string? AddressOf(Account a) =>
        !string.IsNullOrEmpty(a.Detected) ? a.Detected : store.Data.Claw.Addresses.GetValueOrDefault(a.Id);

    /// <summary>Finds an account's address with a hidden reader when it isn't known yet (Gmail and Drifturr only).</summary>
    async Task<string?> LookupAddress(Account a)
    {
        var known = AddressOf(a);
        if (known != null || !ClawReads(a) || env == null) return known;
        try
        {
            var got = await ReadInbox(a);
            if (got.Address == null) return null;
            store.Data.Claw.Addresses[a.Id] = got.Address;
            store.Save();
            InvalidateList();
            return got.Address;
        }
        catch { return null; }
    }

    void FooterNote(string text)
    {
        noteText = text;
        noteAt = DateTime.Now;
        UpdateMem();
    }
    string noteText = "";
    DateTime noteAt = DateTime.MinValue;

    async Task CopyAddress(Account a)
    {
        string? addr = AddressOf(a);
        if (addr == null)
        {
            FooterNote("Looking up " + a.Name + "'s address…");
            addr = await LookupAddress(a);
        }
        if (addr == null)
        {
            FooterNote("Couldn't find " + a.Name + "'s address: open it and sign in once");
            return;
        }
        try { Clipboard.SetText(addr); } catch { }
        FooterNote("Copied " + addr);
    }

    void CopyAddresses(IEnumerable<Account> accounts)
    {
        var all = accounts.Where(Section.IsMail).Select(AddressOf).Where(x => x != null).Distinct().ToList();
        if (all.Count == 0) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine, all)); } catch { }
        FooterNote($"Copied {all.Count} address{(all.Count == 1 ? "" : "es")}");
    }

    void BuildClaw(Panel side, Control list)
    {
        clawBtn = new BufferedPanel { Dock = DockStyle.Top, Height = S(46), BackColor = Theme.Side, Cursor = Cursors.Hand };
        clawBtn.Paint += PaintClawButton;
        clawBtn.MouseEnter += (_, _) => { clawHover = true; clawBtn.Invalidate(); };
        clawBtn.MouseLeave += (_, _) => { clawHover = false; clawBtn.Invalidate(); };
        clawBtn.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) _ = OpenClaw(); };
        tips.SetToolTip(clawBtn, "Mail Claw: all your saved Gmail and Drifturr Mail inboxes in one list.\nReads each inbox without changing the account.");
        side.Controls.Add(clawBtn);
        side.Controls.SetChildIndex(clawBtn, side.Controls.GetChildIndex(list) + 1);   // docks right under Search Warrant
    }

    void PaintClawButton(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var r = new Rectangle(S(10), S(2), clawBtn.Width - S(20), clawBtn.Height - S(8));
        using (var path = Ui.RoundRect(r, S(8)))
        {
            using var b = new SolidBrush(clawOpen ? Theme.Selected : clawHover ? Theme.Hover : Theme.Field);
            g.FillPath(b, path);
            if (clawOpen) using (var pen = new Pen(Theme.Fry, Math.Max(1, S(1)))) g.DrawPath(pen, path);
        }
        using (var gf = new Font("Segoe MDL2 Assets", 12f))
            TextRenderer.DrawText(g, "\ue715", gf, new Rectangle(r.X + S(10), r.Y, S(24), r.Height), Theme.Fry,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Mail Claw", nameFont, new Rectangle(r.X + S(40), r.Y, r.Width - S(90), r.Height), Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        int unread = clawCache.Values.Sum(x => x.Unread);
        string right = clawRefreshing ? "↻" : unread > 0 ? unread.ToString("N0") : "";
        if (right.Length > 0)
            TextRenderer.DrawText(g, right, subFont, new Rectangle(r.X, r.Y, r.Width - S(10), r.Height), clawRefreshing ? Theme.Sub : Theme.Fry,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
    }

    // ------------------------------------------------------------------ open / close

    async Task OpenClaw()
    {
        if (env == null) return;
        if (current != null) { HideSession(current); current = null; }
        clawOpen = true;
        clawReady ??= InitClawView();
        clawView!.Visible = true;
        clawView.BringToFront();
        UpdateWarrantUi();
        InvalidateList();
        clawBtn.Invalidate();
        UpdateChrome();
        await clawReady;
        PushClaw();
        clawRefreshTask = RefreshClaw();   // inboxes refresh every time Mail Claw opens
        await clawRefreshTask;
    }

    void CloseClaw()
    {
        if (!clawOpen) return;
        clawOpen = false;
        if (clawView != null) clawView.Visible = false;
        clawBtn.Invalidate();
    }

    async Task InitClawView()
    {
        clawView = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Bg, Visible = true };
        host.Controls.Add(clawView);
        clawView.BringToFront();
        var o = env!.CreateCoreWebView2ControllerOptions();
        o.ProfileName = ClawProfile;   // an empty profile of its own: the page needs no cookies and uses no network
        await clawView.EnsureCoreWebView2Async(env, o);
        var c = clawView.CoreWebView2;
        c.Settings.IsStatusBarEnabled = false;
        c.Settings.IsZoomControlEnabled = true;
        c.NewWindowRequested += (_, e) => e.Handled = true;
        c.NavigationStarting += (_, e) => { if (!(e.Uri.StartsWith("data:") || e.Uri.StartsWith("about:"))) e.Cancel = true; };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        c.WebMessageReceived += (_, e) =>
        {
            JsonObject m;
            try { m = JsonNode.Parse(e.WebMessageAsJson)!.AsObject(); } catch { return; }
            if ((string?)m["type"] == "ready") { ready.TrySetResult(); return; }
            ClawMessage(m);
        };
        c.NavigateToString(ClawPage.Html);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    void ClawMessage(JsonObject m)
    {
        string id = (string?)m["id"] ?? "";
        switch ((string?)m["type"])
        {
            case "copy":
                string text = (string?)m["text"] ?? "";
                if (text.Length > 0) try { Clipboard.SetText(text); } catch { }
                break;
            case "refresh":
                if (!clawRefreshing) clawRefreshTask = RefreshClaw();
                break;
            case "search":
                store.Data.Claw.Search = ((string?)m["q"] ?? "").Trim();
                store.Save();
                break;
            case "collapse":
                store.Data.Claw.Collapsed.Remove(id);
                if ((bool?)m["collapsed"] == true) store.Data.Claw.Collapsed.Add(id);
                store.Save();
                break;
            case "open":
                var a = store.Data.Accounts.FirstOrDefault(x => x.Id == id);
                if (a == null) return;
                string thread = (string?)m["thread"] ?? "", link = (string?)m["link"] ?? "";
                string? url = link.StartsWith("https://mail.google.com/") ? link
                    : thread.Length > 0 && thread.All(char.IsAsciiLetterOrDigit) ? ClawBase(a) + "#inbox/" + thread : null;
                OpenFromClaw(a, url);
                break;
        }
    }

    string ClawBase(Account a)
    {
        string u = ClawUrlFor(a);
        int cut = u.IndexOfAny(new[] { '?', '#' });
        return cut < 0 ? u : u[..cut];
    }

    /// <summary>Clicking a message opens it in its own account: the one thing in Mail Claw that touches an account, on purpose.</summary>
    async void OpenFromClaw(Account a, string? url)
    {
        if (url != null && !sessions.ContainsKey(a.Id)) a.LastUrl = url;
        ShowAccount(a);
        if (url == null || !sessions.TryGetValue(a.Id, out var s)) return;
        try
        {
            await s.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            if (s.Core.Source != url) s.Core.Navigate(url);
        }
        catch { }
    }

    // ------------------------------------------------------------------ reading inboxes

    async Task RefreshClaw()
    {
        if (clawRefreshing) return;
        clawRefreshing = true;
        clawRefreshes++;
        clawBtn.Invalidate();
        try
        {
            var gmails = ClawFull.ToList();
            foreach (var a in gmails)
            {
                if (!clawCache.TryGetValue(a.Id, out var ci)) clawCache[a.Id] = ci = new ClawInbox();
                ci.State = "loading";
            }
            PushClaw();
            using var gmailGate = new SemaphoreSlim(2);      // two Gmail inboxes at a time keeps memory low
            using var drifturrGate = new SemaphoreSlim(1);   // Drifturr's server answers 503 when pushed: one at a time
            await Task.WhenAll(gmails.Select(async a =>
            {
                var gate = IsDrifturr(a) ? drifturrGate : gmailGate;
                await gate.WaitAsync();
                try
                {
                    var got = await ReadInbox(a);
                    clawCache[a.Id] = got;
                    if (got.Address != null) store.Data.Claw.Addresses[a.Id] = got.Address;
                }
                catch { clawCache[a.Id] = new ClawInbox { State = "error" }; }
                finally { gate.Release(); }
                PushClaw();
                clawBtn.Invalidate();
            }));
            store.Save();
        }
        finally
        {
            clawRefreshing = false;
            clawBtn.Invalidate();
            PushClaw();
        }
    }

    const string GmailScrape = """
        (() => {
          const rows = [...document.querySelectorAll('tr.zA')].slice(0, 50);
          const msgs = rows.map(r => {
            // textContent, not innerText: this view is hidden, so nothing is laid out and innerText is empty.
            const tx = e => e ? e.textContent.replace(/\s+/g, ' ').trim() : '';
            const s = r.querySelector('.yW [email], .yX [email], [email]');
            const subj = r.querySelector('.bog'), sn = r.querySelector('.y2'), t = r.querySelector('td.xW span[title], .xW span, td.xW');
            const tid = r.querySelector('[data-legacy-thread-id]');
            return { from: s ? (s.getAttribute('name') || tx(s)) : '', fromEmail: s ? (s.getAttribute('email') || '') : '',
              subject: tx(subj), snippet: tx(sn).replace(/^-\s*/, ''),
              time: tx(t), full: t ? (t.getAttribute('title') || '') : '',
              unread: r.classList.contains('zE'), thread: tid ? tid.getAttribute('data-legacy-thread-id') : '' };
          });
          return JSON.stringify({ rows: msgs.length, msgs, title: document.title, url: location.href,
            empty: !!document.querySelector('td.TC') });
        })()
        """;

    const string AtomScrape = """
        (() => {
          const t = (e, n) => { const x = e.getElementsByTagName(n)[0]; return x ? x.textContent.trim() : ''; };
          const es = [...document.getElementsByTagName('entry')].slice(0, 20);
          return JSON.stringify({ full: +(t(document, 'fullcount') || 0), title: t(document, 'title'),
            msgs: es.map(e => ({ subject: t(e, 'title'), snippet: t(e, 'summary'), from: t(e, 'name'), fromEmail: t(e, 'email'),
              full: t(e, 'issued'), time: (t(e, 'issued') || '').slice(5, 10), unread: true,
              link: (e.getElementsByTagName('link')[0] || { getAttribute: () => '' }).getAttribute('href') || '' })) });
        })()
        """;

    Task<ClawInbox> ReadInbox(Account a) => IsDrifturr(a) ? ReadDrifturr(a) : ReadGmail(a);

    /// <summary>
    /// Drifturr Mail: the same read-only requests its own page makes (accounts, folders, the first page of INBOX),
    /// sent from a hidden view in the account's profile so its login cookie goes with them. Nothing is marked read.
    /// </summary>
    const string DrifturrScrape = """
        (async () => {
          const B = location.pathname.replace(/\/api\/auth\/accounts.*$/, '') + '/api';
          const get = async (p, h) => {
            for (let i = 0; ; i++) {
              const r = await fetch(B + p, { headers: h || {}, credentials: 'same-origin' });
              if ((r.status >= 500 || r.status == 429) && i < 3) { await new Promise(z => setTimeout(z, 1500 * (i + 1))); continue; }
              let j = null; try { j = await r.json(); } catch {}
              return { ok: r.ok, status: r.status, j };
            }
          };
          const acc = await get('/auth/accounts');
          const list = (acc.j && acc.j.accounts) || [];
          if (!acc.ok || !list.length) return JSON.stringify({ signedout: acc.ok || acc.status == 401 || acc.status == 403, status: acc.status });
          let id = null; try { id = localStorage.getItem('oxi-active-account-id'); } catch {}
          const me = list.find(x => x.id === id) || list[0];
          const h = { 'X-Active-Account': me.id };
          const f = await get('/folders', h);
          const folders = (f.j && f.j.folders) || [];
          const inbox = folders.find(x => /^inbox$/i.test(x.name)) || { name: 'INBOX' };
          const m = await get('/folders/' + encodeURIComponent(inbox.name) + '/messages?page=0&per_page=50', h);
          if (!m.ok) return JSON.stringify({ error: m.status, address: me.email });
          const now = new Date();
          const msgs = ((m.j && m.j.messages) || []).map(x => {
            const d = new Date(x.date); const ok = !isNaN(d);
            const time = !ok ? '' : d.toDateString() == now.toDateString() ? d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })
              : d.getFullYear() == now.getFullYear() ? d.toLocaleDateString([], { month: 'short', day: 'numeric' }) : d.toLocaleDateString();
            return { from: x.from_name || x.from_address || '', fromEmail: x.from_address || '', subject: x.subject || '', snippet: x.snippet || '',
              time, full: ok ? d.toLocaleString() : '', unread: !(x.flags || []).some(g => /seen/i.test(g)), thread: '' };
          });
          const unread = typeof inbox.unread_count == 'number' ? inbox.unread_count : msgs.filter(x => x.unread).length;
          return JSON.stringify({ address: me.email || null, unread, msgs });
        })()
        """;

    async Task<ClawInbox> ReadDrifturr(Account a)
    {
        var v = new WebView2 { Visible = false, Size = new Size(800, 600), DefaultBackgroundColor = Theme.Bg };
        host.Controls.Add(v);
        try
        {
            var o = env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = a.Id;
            await v.EnsureCoreWebView2Async(env, o);
            var c = v.CoreWebView2;
            c.IsMuted = true;
            c.NewWindowRequested += (_, e) => e.Handled = true;
            // A small JSON page on the same site: its cookies apply and none of the mail app has to load.
            await NavigateAndWait(c, ClawDrifturrBase(a) + "/api/auth/accounts", 30);
            await c.ExecuteScriptAsync("window.__tf = null; " + DrifturrScrape + ".then(r => window.__tf = r, e => window.__tf = JSON.stringify({ error: String(e) }))");
            string res = "null";
            for (int i = 0; i < 150 && res == "null"; i++) { await Task.Delay(200); res = await c.ExecuteScriptAsync("window.__tf"); }
            if (res == "null") return new ClawInbox { State = "error", Address = AddressOf(a) };
            var j = JsonNode.Parse(JsonSerializer.Deserialize<string>(res)!)!.AsObject();
            string? addr = (string?)j["address"] ?? AddressOf(a);
            if ((bool?)j["signedout"] == true) return new ClawInbox { State = "signedout", Address = AddressOf(a) };
            if (j["msgs"] is not JsonArray msgs) return new ClawInbox { State = "error", Address = addr };
            return new ClawInbox { State = "ok", Updated = DateTime.Now.ToString("h:mm tt"), Address = addr, Unread = (int?)j["unread"] ?? 0, Messages = msgs };
        }
        finally
        {
            host.Controls.Remove(v);
            v.Dispose();
        }
    }

    async Task<ClawInbox> ReadGmail(Account a)
    {
        string url = ClawUrlFor(a);
        string prefix = ClawBase(a);
        prefix = prefix[..(prefix.IndexOf("/mail/", StringComparison.Ordinal) + 6)];

        // A hidden, short-lived view in the account's own profile: same cookies, same browser, nothing saved.
        var v = new WebView2 { Visible = false, Size = new Size(1280, 900), DefaultBackgroundColor = Theme.Bg };
        host.Controls.Add(v);
        try
        {
            var o = env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = a.Id;
            await v.EnsureCoreWebView2Async(env, o);
            var c = v.CoreWebView2;
            c.IsMuted = true;
            c.NewWindowRequested += (_, e) => e.Handled = true;
            await AttachBlocker(a, c, null);

            await NavigateAndWait(c, url, 35);
            JsonObject? page = null;
            var until = DateTime.Now.AddSeconds(25);
            while (DateTime.Now < until)
            {
                if (!c.Source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return new ClawInbox { State = "signedout", Address = store.Data.Claw.Addresses.GetValueOrDefault(a.Id) ?? a.Detected };
                try { page = JsonNode.Parse(JsonSerializer.Deserialize<string>(await c.ExecuteScriptAsync(GmailScrape))!)!.AsObject(); } catch { page = null; }
                if (page != null && ((int?)page["rows"] > 0 || (bool?)page["empty"] == true)) break;
                await Task.Delay(700);
            }

            var inbox = new ClawInbox { State = "ok", Updated = DateTime.Now.ToString("h:mm tt") };
            var (titleUnread, addr) = MailTitle.Parse((string?)page?["title"] ?? "");
            if (page != null && ((int?)page["rows"] > 0 || (bool?)page["empty"] == true))
            {
                inbox.Messages = page["msgs"]!.AsArray();
            }
            else
            {
                // Gmail's own page didn't give a list in time: fall back to its unread feed (same profile, same cookies).
                await NavigateAndWait(c, prefix + "u/0/feed/atom", 20);
                if (!c.Source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return new ClawInbox { State = "signedout", Address = addr };
                var feed = JsonNode.Parse(JsonSerializer.Deserialize<string>(await c.ExecuteScriptAsync(AtomScrape))!)!.AsObject();
                inbox.Messages = feed["msgs"]!.AsArray();
                titleUnread ??= (int?)feed["full"];
                if (addr == null)
                {
                    var m = System.Text.RegularExpressions.Regex.Match((string?)feed["title"] ?? "", @"[\w.+-]+@[\w.-]+\.\w+");
                    if (m.Success) addr = m.Value;
                }
            }
            inbox.Address = addr ?? store.Data.Claw.Addresses.GetValueOrDefault(a.Id) ?? a.Detected;
            inbox.Unread = titleUnread ?? inbox.Messages.Count(x => (bool?)x?["unread"] == true);
            return inbox;
        }
        finally
        {
            host.Controls.Remove(v);
            v.Dispose();
        }
    }

    static async Task NavigateAndWait(CoreWebView2 c, string url, int seconds)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Fin(object? _, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult();
        c.NavigationCompleted += Fin;
        try
        {
            c.Navigate(url);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(seconds));
        }
        catch (TimeoutException) { }
        finally { c.NavigationCompleted -= Fin; }
    }

    void PushClaw()
    {
        if (clawView?.CoreWebView2 == null || clawReady?.IsCompletedSuccessfully != true) return;
        var gm = new JsonArray();
        foreach (var a in ClawFull)
        {
            clawCache.TryGetValue(a.Id, out var ci);
            gm.Add(new JsonObject
            {
                ["id"] = a.Id, ["name"] = a.Name, ["color"] = a.Color,
                ["address"] = ci?.Address ?? store.Data.Claw.Addresses.GetValueOrDefault(a.Id) ?? a.Detected,
                ["unread"] = ci?.Unread ?? 0, ["state"] = ci?.State ?? "", ["updated"] = ci?.Updated ?? "",
                ["messages"] = ci?.Messages.DeepClone() ?? new JsonArray(),
            });
        }
        var ot = new JsonArray();
        foreach (var a in ClawOthers)
            ot.Add(new JsonObject
            {
                ["id"] = a.Id, ["name"] = a.Name, ["color"] = a.Color, ["site"] = a.Site,
                ["address"] = store.Data.Claw.Addresses.GetValueOrDefault(a.Id) ?? a.Detected, ["unread"] = a.Unread,
            });
        var msg = new JsonObject
        {
            ["type"] = "data", ["gmail"] = gm, ["others"] = ot,
            ["collapsed"] = new JsonArray(store.Data.Claw.Collapsed.Select(x => (JsonNode?)x).ToArray()),
            ["q"] = store.Data.Claw.Search,
        };
        try { clawView.CoreWebView2.PostWebMessageAsJson(msg.ToJsonString()); } catch { }
    }
}
