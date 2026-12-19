using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

namespace TommyFries;

/// <summary>
/// The MCP tools. They run on the window's own thread and work through the visible UI: every tool first shows
/// the account it acts on, so the user watches what the AI does. Only accounts the user ticked can be seen.
/// No tool runs scripts the AI writes, and typing into password or card fields is refused.
/// </summary>
sealed partial class MainForm
{
    McpServer? mcp;
    string aiLast = "";
    DateTime aiAt = DateTime.MinValue;

    const string McpInstructions =
        "TommyFries is the user's multi-account browser. Each account is a separate login. Start with list_accounts. " +
        "Use read_page to see a page's text and its numbered links, buttons and fields, then click or type with those numbers " +
        "(numbers change after the page changes, so read_page again). Everything you do is shown on the user's screen. " +
        "You can only use the accounts the user allowed, and you cannot type into password or payment fields: ask the user to do those.";

    static JsonObject Schema(params (string name, string type, string desc, bool required)[] props)
    {
        var p = new JsonObject();
        var req = new JsonArray();
        foreach (var (n, t, d, r) in props)
        {
            p[n] = new JsonObject { ["type"] = t, ["description"] = d };
            if (r) req.Add(n);
        }
        var o = new JsonObject { ["type"] = "object", ["properties"] = p };
        if (req.Count > 0) o["required"] = req;
        return o;
    }

    static readonly (string, string, string, bool) Target =
        ("target", "string", "Account id or name from list_accounts, \"warrant\" for the Search Warrant's current tab, or a tab id. Leave out to use what is on screen.", false);

    static JsonObject Tool(string name, string title, string desc, JsonObject schema, bool readOnly) => new()
    {
        ["name"] = name, ["title"] = title, ["description"] = desc, ["inputSchema"] = schema,
        ["annotations"] = new JsonObject { ["readOnlyHint"] = readOnly, ["openWorldHint"] = true },
    };

    static JsonArray McpToolList() => new()
    {
        Tool("list_accounts", "List accounts", "Accounts and Search Warrant tabs the user lets you use: id, name, site, section, awake or asleep, unread count, current page.", Schema(), true),
        Tool("open", "Open account", "Show an account or tab on screen.", Schema(Target), true),
        Tool("navigate", "Navigate", "Go to a web address (http/https) or search for words, or go back, forward or reload. Waits for the page to load.",
            Schema(Target, ("url", "string", "Address or search words.", false), ("action", "string", "Instead of url: back, forward or reload.", false)), false),
        Tool("read_page", "Read page", "The page's title, address, visible text and a numbered list of its links, buttons and fields (use the numbers with click and type).",
            Schema(Target, ("max_chars", "integer", "Most characters of page text (default 6000).", false), ("max_elements", "integer", "Most elements to list (default 150).", false)), true),
        Tool("click", "Click", "Click a link, button or field by its number from read_page.", Schema(Target, ("ref", "integer", "Element number from read_page.", true)), false),
        Tool("type", "Type", "Type text into a field by its number from read_page. Password and payment fields are refused.",
            Schema(Target, ("ref", "integer", "Field number from read_page.", true), ("text", "string", "Text to type.", true),
                ("submit", "boolean", "Press Enter afterwards.", false), ("clear", "boolean", "Replace what is in the field (default true).", false)), false),
        Tool("press_key", "Press key", "Press one key in the page: Enter, Tab, Escape, Backspace, Space, ArrowUp, ArrowDown, ArrowLeft, ArrowRight, PageUp, PageDown, Home, End.",
            Schema(Target, ("key", "string", "Key name.", true)), false),
        Tool("scroll", "Scroll", "Scroll the page down, up, to the top or to the bottom, or bring an element into view.",
            Schema(Target, ("direction", "string", "down, up, top or bottom (default down).", false), ("ref", "integer", "Instead: element number to scroll to.", false)), false),
        Tool("screenshot", "Screenshot", "A picture of the account's page as it is on screen.", Schema(Target), true),
        Tool("new_tab", "New Search Warrant tab", "Open a new Search Warrant tab (its own cookie jar, separate from all accounts).", Schema(("url", "string", "Address or search words (optional).", false)), false),
        Tool("close_tab", "Close Search Warrant tab", "Close a Search Warrant tab by its id from list_accounts.", Schema(("tab", "string", "Tab id.", true)), false),
    };

    void ShowMcp()
    {
        var choices = new List<(string, string)> { (WarrantProfile, "🔍 Search Warrant (its own cookie jar)") };
        foreach (var a in DisplayAccounts()) choices.Add((a.Id, $"{a.Name}  —  {a.Site}  ({Section.Get(a.Group).Name})"));
        string exe = Environment.ProcessPath ?? Application.ExecutablePath;
        bool defaultData = string.Equals(Path.GetFullPath(DataLocation.Resolve()).TrimEnd('\\'), Path.GetFullPath(dataDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        using var d = new McpDialog(store.Data.Mcp, choices, exe, defaultData ? null : Path.GetFullPath(dataDir));
        if (d.ShowDialog(this) != DialogResult.OK) return;
        // Keep ids of accounts not shown (none today) and replace the rest with what was ticked.
        var shown = choices.Select(c => c.Item1).ToHashSet();
        store.Data.Mcp.Allowed = store.Data.Mcp.Allowed.Where(x => !shown.Contains(x)).Concat(d.Allowed).Distinct().ToList();
        store.Data.Mcp.Enabled = d.On;
        store.Save();
        UpdateMem();
    }

    void StartMcp()
    {
        try { mcp = new McpServer(dataDir, McpToolList(), McpInstructions, (n, a) => OnUi(() => McpCall(n, a))); }
        catch { }
    }

    Task<JsonObject> OnUi(Func<Task<JsonObject>> f)
    {
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            BeginInvoke(async () =>
            {
                try { tcs.TrySetResult(await f()); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
        }
        catch (Exception ex) { tcs.TrySetException(ex); }
        return tcs.Task;
    }

    // ------------------------------------------------------------------ permissions and targets

    bool AiAllowed(Account a) => IsTab(a)
        ? store.Data.Mcp.Allowed.Contains(WarrantProfile)
        : store.Data.Mcp.Allowed.Contains(a.Id);

    Account FindTarget(string? target)
    {
        target = target?.Trim();
        if (string.IsNullOrEmpty(target))
        {
            if (current == null || current.Dead) throw new McpError("Nothing is on screen. Pick a target from list_accounts.");
            return Allow(current.Account);
        }
        if (target.Equals("warrant", StringComparison.OrdinalIgnoreCase) || target.Equals(WarrantProfile, StringComparison.OrdinalIgnoreCase) ||
            target.Equals(WarrantName, StringComparison.OrdinalIgnoreCase))
        {
            if (!store.Data.Mcp.Allowed.Contains(WarrantProfile)) throw NotAllowed(WarrantName);
            if (Tabs.Count == 0) NewTab();
            return Tabs.FirstOrDefault(x => x.Id == store.Data.Warrant.ActiveTabId) ?? Tabs[0];
        }
        var tab = Tabs.FirstOrDefault(x => x.Id.Equals(target, StringComparison.OrdinalIgnoreCase));
        if (tab != null) return Allow(tab);
        var byId = store.Data.Accounts.FirstOrDefault(x => x.Id.Equals(target, StringComparison.OrdinalIgnoreCase));
        if (byId != null) return Allow(byId);
        var byName = store.Data.Accounts.Where(x => x.Name.Equals(target, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byName.Count == 1) return Allow(byName[0]);
        if (byName.Count > 1) throw new McpError($"Several accounts are called \"{target}\". Use the id from list_accounts.");
        throw new McpError($"No account or tab called \"{target}\". Use list_accounts.");
    }

    Account Allow(Account a) => AiAllowed(a) ? a : throw NotAllowed(IsTab(a) ? WarrantName : a.Name);

    static McpError NotAllowed(string name) => new(
        $"\"{name}\" is not one of the accounts the user lets AI use. Ask the user to tick it in TommyFries: ⚙ → AI control (MCP).");

    /// <summary>Show the account (so the user sees it) and wait until its page can take commands.</summary>
    async Task<Session> Bring(Account a)
    {
        ShowAccount(a);
        if (!sessions.TryGetValue(a.Id, out var s)) throw new McpError("Could not open " + a.Name);
        await s.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        try { await s.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(30)); } catch (TimeoutException) { }
        return s;
    }

    string Label(Account a) => IsTab(a) ? $"{WarrantName} tab {a.Id}" : $"{a.Name} ({a.Id})";

    string Where(Session s) => $"{Label(s.Account)}\nTitle: {s.Core.DocumentTitle}\nAddress: {s.Core.Source}";

    async Task<bool> WaitForLoad(Session s, Action start, int seconds = 30)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Fin(object? _, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult();
        s.Core.NavigationCompleted += Fin;
        try
        {
            start();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(seconds));
            return true;
        }
        catch (TimeoutException) { return false; }
        finally { s.Core.NavigationCompleted -= Fin; }
    }

    string McpUrl(string t)
    {
        t = t.Trim();
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme.Length > 1 && !t.Contains(' '))
        {
            if (u.Scheme is "http" or "https") return u.ToString();
            throw new McpError("Only http and https addresses can be opened.");
        }
        if (!t.Contains(' ') && t.Contains('.') && !t.EndsWith('.')) return "https://" + t;
        return store.Data.SearchUrl + Uri.EscapeDataString(t);
    }

    void AiNote(string what)
    {
        aiLast = what;
        aiAt = DateTime.Now;
        UpdateMem();
    }

    async Task<string> Js(Session s, string script)
    {
        string raw = await s.Core.ExecuteScriptAsync(script);
        try { return JsonSerializer.Deserialize<string>(raw) ?? ""; } catch { return raw; }
    }

    Task Cdp(Session s, string method, object args) =>
        s.Core.CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(args));

    // ------------------------------------------------------------------ the tools

    async Task<JsonObject> McpCall(string name, JsonObject a)
    {
        if (!store.Data.Mcp.Enabled)
            return McpServer.ToolError("AI control is off in TommyFries. Ask the user to turn it on: ⚙ (next to the TommyFries title) → AI control (MCP).");
        string? S(string k) => a[k] is JsonValue v && v.TryGetValue<string>(out var x) ? x : a[k]?.ToString();
        int I(string k, int def) => a[k] is JsonValue v && (v.TryGetValue<int>(out var n) || (v.TryGetValue<string>(out var str) && int.TryParse(str, out n))) ? n : def;
        bool B(string k, bool def) => a[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : def;

        switch (name)
        {
            case "list_accounts":
            {
                AiNote("list accounts");
                var sb = new StringBuilder();
                var allowed = DisplayAccounts().Where(AiAllowed).ToList();
                sb.AppendLine(allowed.Count == 0 ? "No accounts are allowed (the user can tick them in ⚙ → AI control)." : "Accounts (id | name | site | section | state | page):");
                foreach (var x in allowed)
                {
                    string state = sessions.ContainsKey(x.Id) ? "awake" : "asleep";
                    string unread = Section.IsMail(x) && x.Unread > 0 ? $" | {x.Unread} unread" : "";
                    sb.AppendLine($"- {x.Id} | {x.Name} | {x.Site} | {Section.Get(x.Group).Name} | {state}{unread} | {x.LastUrl ?? x.HomeUrl}");
                }
                if (store.Data.Mcp.Allowed.Contains(WarrantProfile))
                {
                    sb.AppendLine($"Search Warrant (target \"warrant\", its own cookie jar), {Tabs.Count} tab(s):");
                    foreach (var t in Tabs)
                        sb.AppendLine($"- {t.Id} | {TabTitle(t)} | {t.LastUrl ?? t.HomeUrl}{(t.Id == store.Data.Warrant.ActiveTabId ? " | active" : "")}");
                }
                if (current != null && AiAllowed(current.Account)) sb.AppendLine("On screen now: " + Label(current.Account));
                return McpServer.ToolText(sb.ToString().TrimEnd());
            }

            case "open":
            {
                var t = FindTarget(S("target"));
                AiNote("open " + (IsTab(t) ? WarrantName : t.Name));
                var s = await Bring(t);
                return McpServer.ToolText(Where(s));
            }

            case "navigate":
            {
                var t = FindTarget(S("target"));
                string? action = S("action")?.ToLowerInvariant(), url = S("url");
                if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(action)) throw new McpError("Give a url or an action (back, forward, reload).");
                string go = url != null && action == null ? McpUrl(url) : "";
                AiNote(action != null ? $"{action} in {t.Name}" : $"go to {go}");
                var s = await Bring(t);
                bool loaded = action switch
                {
                    "back" => s.Core.CanGoBack ? await WaitForLoad(s, s.Core.GoBack) : throw new McpError("There is no page to go back to."),
                    "forward" => s.Core.CanGoForward ? await WaitForLoad(s, s.Core.GoForward) : throw new McpError("There is no page to go forward to."),
                    "reload" => await WaitForLoad(s, s.Core.Reload),
                    null => await WaitForLoad(s, () => s.Core.Navigate(go)),
                    _ => throw new McpError("action must be back, forward or reload."),
                };
                return McpServer.ToolText((loaded ? "" : "(still loading)\n") + Where(s));
            }

            case "read_page":
            {
                var t = FindTarget(S("target"));
                AiNote("read " + (IsTab(t) ? WarrantName : t.Name));
                var s = await Bring(t);
                int maxChars = Math.Clamp(I("max_chars", 6000), 200, 50000), maxEl = Math.Clamp(I("max_elements", 150), 0, 1000);
                string json = await Js(s, SnapshotScript.Replace("__MAXEL__", maxEl.ToString()).Replace("__MAXCH__", maxChars.ToString()));
                var o = JsonNode.Parse(json)!.AsObject();
                var sb = new StringBuilder();
                sb.AppendLine(Label(t));
                sb.AppendLine("Title: " + (string?)o["title"]);
                sb.AppendLine("Address: " + (string?)o["url"]);
                var els = o["elements"]!.AsArray();
                sb.AppendLine();
                sb.AppendLine(els.Count == 0 ? "No links, buttons or fields found." : "Elements (use the number with click / type):");
                foreach (var e in els) sb.AppendLine((string?)e);
                sb.AppendLine();
                sb.AppendLine("Page text:");
                sb.Append((string?)o["text"]);
                return McpServer.ToolText(sb.ToString());
            }

            case "click":
            {
                var t = FindTarget(S("target"));
                int r = I("ref", -1);
                AiNote($"click #{r} in " + (IsTab(t) ? WarrantName : t.Name));
                var s = await Bring(t);
                string pos = await Js(s, $$"""
                    (() => { const e = document.querySelector('[data-tf-ref="{{r}}"]'); if (!e) return 'gone';
                      e.scrollIntoView({block:'center', inline:'center'}); const b = e.getBoundingClientRect();
                      return Math.round(b.left + b.width/2) + ',' + Math.round(b.top + b.height/2); })()
                    """);
                if (pos == "gone") throw new McpError($"Element {r} isn't on the page any more. Call read_page again.");
                var xy = pos.Split(',').Select(int.Parse).ToArray();
                bool navigated = false;
                void Started(object? _, CoreWebView2NavigationStartingEventArgs e) => navigated = true;
                s.Core.NavigationStarting += Started;
                try
                {
                    // Real mouse input through the engine, so sites treat it like a person's click.
                    await Cdp(s, "Input.dispatchMouseEvent", new { type = "mouseMoved", x = xy[0], y = xy[1] });
                    await Cdp(s, "Input.dispatchMouseEvent", new { type = "mousePressed", x = xy[0], y = xy[1], button = "left", clickCount = 1 });
                    await Cdp(s, "Input.dispatchMouseEvent", new { type = "mouseReleased", x = xy[0], y = xy[1], button = "left", clickCount = 1 });
                    await Task.Delay(700);
                }
                finally { s.Core.NavigationStarting -= Started; }
                if (navigated && s.Loading) await WaitForLoad(s, () => { }, 20);
                var now = current ?? s;
                return McpServer.ToolText((navigated ? "Clicked; the page changed.\n" : "Clicked.\n") + Where(now));
            }

            case "type":
            {
                var t = FindTarget(S("target"));
                int r = I("ref", -1);
                string text = S("text") ?? "";
                AiNote($"type into #{r} in " + (IsTab(t) ? WarrantName : t.Name));
                var s = await Bring(t);
                string ok = await Js(s, $$"""
                    (() => { const e = document.querySelector('[data-tf-ref="{{r}}"]'); if (!e) return 'gone';
                      const ac = (e.getAttribute('autocomplete') || '').toLowerCase();
                      const id = ((e.name || '') + ' ' + (e.id || '')).toLowerCase();
                      if (e.type === 'password' || /password|cc-|one-time-code/.test(ac) || /passw|pwd|cardnum|card-number|cvv|cvc|ssn/.test(id)) return 'secret';
                      const editable = e.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(e.tagName);
                      if (!editable) return 'notfield';
                      e.scrollIntoView({block:'center'}); e.focus();
                      if ({{(B("clear", true) ? "true" : "false")}}) {
                        if (e.select) e.select(); else { const rg = document.createRange(); rg.selectNodeContents(e); const sl = getSelection(); sl.removeAllRanges(); sl.addRange(rg); }
                      }
                      return document.activeElement && document.activeElement.type === 'password' ? 'secret' : 'ok'; })()
                    """);
                if (ok == "gone") throw new McpError($"Element {r} isn't on the page any more. Call read_page again.");
                if (ok == "secret") throw new McpError("That is a password or payment field. TommyFries never lets AI type there: ask the user to fill it in.");
                if (ok == "notfield") throw new McpError($"Element {r} isn't a text field.");
                await Cdp(s, "Input.insertText", new { text });
                if (B("submit", false)) await PressKey(s, "Enter");
                await Task.Delay(500);
                if (s.Loading) await WaitForLoad(s, () => { }, 20);
                return McpServer.ToolText("Typed.\n" + Where(current ?? s));
            }

            case "press_key":
            {
                var t = FindTarget(S("target"));
                string key = S("key") ?? "";
                AiNote($"press {key}");
                var s = await Bring(t);
                await PressKey(s, key);
                await Task.Delay(400);
                if (s.Loading) await WaitForLoad(s, () => { }, 20);
                return McpServer.ToolText($"Pressed {key}.\n" + Where(current ?? s));
            }

            case "scroll":
            {
                var t = FindTarget(S("target"));
                var s = await Bring(t);
                int r = I("ref", -1);
                string dir = (S("direction") ?? "down").ToLowerInvariant();
                AiNote(r > 0 ? $"scroll to #{r}" : "scroll " + dir);
                string js = r > 0
                    ? $$"""(() => { const e = document.querySelector('[data-tf-ref="{{r}}"]'); if (!e) return 'gone'; e.scrollIntoView({block:'center'}); return 'ok'; })()"""
                    : dir switch
                    {
                        "up" => "(() => { scrollBy(0, -innerHeight * 0.8); return 'ok'; })()",
                        "top" => "(() => { scrollTo(0, 0); return 'ok'; })()",
                        "bottom" => "(() => { scrollTo(0, document.documentElement.scrollHeight); return 'ok'; })()",
                        "down" => "(() => { scrollBy(0, innerHeight * 0.8); return 'ok'; })()",
                        _ => throw new McpError("direction must be down, up, top or bottom."),
                    };
                if (await Js(s, js) == "gone") throw new McpError($"Element {r} isn't on the page any more. Call read_page again.");
                await Task.Delay(300);
                string at = await Js(s, "(() => Math.round(scrollY) + ' of ' + Math.max(0, document.documentElement.scrollHeight - innerHeight))()");
                return McpServer.ToolText($"Scrolled ({at} px).");
            }

            case "screenshot":
            {
                var t = FindTarget(S("target"));
                AiNote("screenshot " + (IsTab(t) ? WarrantName : t.Name));
                var s = await Bring(t);
                await Task.Delay(300);
                using var ms = new MemoryStream();
                await s.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                using var src = Image.FromStream(ms);
                double scale = Math.Min(1.0, 1280.0 / src.Width);
                using var bmp = new Bitmap(src, Math.Max(1, (int)(src.Width * scale)), Math.Max(1, (int)(src.Height * scale)));
                using var outMs = new MemoryStream();
                var jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                bmp.Save(outMs, jpg, ep);
                return new JsonObject
                {
                    ["content"] = new JsonArray(
                        new JsonObject { ["type"] = "image", ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(outMs.ToArray()) },
                        new JsonObject { ["type"] = "text", ["text"] = Where(s) }),
                    ["isError"] = false,
                };
            }

            case "new_tab":
            {
                if (!store.Data.Mcp.Allowed.Contains(WarrantProfile)) throw NotAllowed(WarrantName);
                string? url = S("url");
                string? go = string.IsNullOrWhiteSpace(url) ? null : McpUrl(url);
                AiNote("new Search Warrant tab");
                var t = NewTab(go);
                var s = await Bring(t);
                return McpServer.ToolText("New tab " + t.Id + "\n" + Where(s));
            }

            case "close_tab":
            {
                if (!store.Data.Mcp.Allowed.Contains(WarrantProfile)) throw NotAllowed(WarrantName);
                string id = S("tab") ?? "";
                var t = Tabs.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                        ?? throw new McpError($"No Search Warrant tab {id}. Use list_accounts.");
                AiNote("close tab");
                await CloseTab(t);
                return McpServer.ToolText($"Closed {id}. {Tabs.Count} tab(s) left.");
            }
        }
        return McpServer.ToolError("Unknown tool: " + name);
    }

    static readonly Dictionary<string, (string key, string code, int vk, string? text)> Keys2 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = ("Enter", "Enter", 13, "\r"), ["Tab"] = ("Tab", "Tab", 9, null), ["Escape"] = ("Escape", "Escape", 27, null),
        ["Backspace"] = ("Backspace", "Backspace", 8, null), ["Space"] = (" ", "Space", 32, " "),
        ["ArrowUp"] = ("ArrowUp", "ArrowUp", 38, null), ["ArrowDown"] = ("ArrowDown", "ArrowDown", 40, null),
        ["ArrowLeft"] = ("ArrowLeft", "ArrowLeft", 37, null), ["ArrowRight"] = ("ArrowRight", "ArrowRight", 39, null),
        ["PageUp"] = ("PageUp", "PageUp", 33, null), ["PageDown"] = ("PageDown", "PageDown", 34, null),
        ["Home"] = ("Home", "Home", 36, null), ["End"] = ("End", "End", 35, null),
    };

    async Task PressKey(Session s, string name)
    {
        if (!Keys2.TryGetValue(name, out var k)) throw new McpError("Unknown key. Use: " + string.Join(", ", Keys2.Keys));
        if (k.text != null)
            await Cdp(s, "Input.dispatchKeyEvent", new { type = "keyDown", key = k.key, code = k.code, windowsVirtualKeyCode = k.vk, nativeVirtualKeyCode = k.vk, text = k.text });
        else
            await Cdp(s, "Input.dispatchKeyEvent", new { type = "rawKeyDown", key = k.key, code = k.code, windowsVirtualKeyCode = k.vk, nativeVirtualKeyCode = k.vk });
        await Cdp(s, "Input.dispatchKeyEvent", new { type = "keyUp", key = k.key, code = k.code, windowsVirtualKeyCode = k.vk, nativeVirtualKeyCode = k.vk });
    }

    /// <summary>Numbers every visible link, button and field, and reads the page text. Never reads password values.</summary>
    const string SnapshotScript = """
        (() => {
          const maxEl = __MAXEL__, maxCh = __MAXCH__;
          document.querySelectorAll('[data-tf-ref]').forEach(e => e.removeAttribute('data-tf-ref'));
          const sel = 'a[href],button,input:not([type=hidden]),textarea,select,summary,[role=button],[role=link],[role=tab],[role=menuitem],[role=checkbox],[contenteditable=""],[contenteditable=true],[onclick]';
          const out = []; let n = 0;
          const clean = s => (s || '').replace(/\s+/g, ' ').trim().slice(0, 90);
          for (const e of document.querySelectorAll(sel)) {
            if (n >= maxEl) break;
            const b = e.getBoundingClientRect(), st = getComputedStyle(e);
            if (b.width < 1 || b.height < 1 || st.visibility === 'hidden' || st.display === 'none') continue;
            const ref = ++n;
            e.setAttribute('data-tf-ref', ref);
            const tag = e.tagName.toLowerCase();
            const secret = e.type === 'password' || /password|cc-/.test((e.getAttribute('autocomplete') || '').toLowerCase());
            const val = (tag === 'input' || tag === 'textarea') && !secret && e.type !== 'checkbox' && e.type !== 'radio' && e.value ? ' value="' + clean(e.value) + '"' : '';
            const label = clean(e.getAttribute('aria-label') || (tag === 'input' || tag === 'textarea' ? '' : e.innerText) || e.placeholder || e.title || e.alt || e.name || '');
            const kind = tag + (e.type && tag === 'input' ? '[' + e.type + ']' : '') + (e.getAttribute('role') ? '(' + e.getAttribute('role') + ')' : '');
            const checked = (e.type === 'checkbox' || e.type === 'radio') ? (e.checked ? ' checked' : ' unchecked') : '';
            const off = b.bottom < 0 || b.top > innerHeight ? ' (off screen)' : '';
            const href = tag === 'a' && e.href ? ' -> ' + e.href.slice(0, 150) : '';
            out.push('[' + ref + '] ' + kind + ' "' + label + '"' + val + checked + href + off);
          }
          const text = (document.body ? document.body.innerText : '').replace(/[ \t]+/g, ' ').replace(/\n\s*\n\s*\n+/g, '\n\n').trim();
          return JSON.stringify({ title: document.title, url: location.href,
            text: text.length > maxCh ? text.slice(0, maxCh) + '\n… (more text; scroll or raise max_chars)' : text, elements: out });
        })()
        """;
}
