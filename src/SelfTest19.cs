using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;

namespace TommyFries;

/// <summary>Self-tests for 1.6.2: Drifturr Mail in Mail Claw, right-click copy of addresses.</summary>
sealed partial class MainForm
{
    /// <summary>Real data, read-only: logs only the SHAPE (field names, types, lengths) of Drifturr's API answers, never values.</summary>
    async Task DrifturrShapeProbe(List<string> log)
    {
      foreach (var a in store.Data.Accounts.Where(x => x.Site == "drifturrmail.com").ToList())
      {
        var v = new WebView2 { Visible = false, Size = new Size(1280, 900) };
        host.Controls.Add(v);
        try
        {
            var o = env!.CreateCoreWebView2ControllerOptions();
            o.ProfileName = a.Id;
            await v.EnsureCoreWebView2Async(env, o);
            v.CoreWebView2.IsMuted = true;
            await NavigateAndWait(v.CoreWebView2, "https://drifturrmail.com/mail/", 35);
            await Task.Delay(3000);
            log.Add("INFO url " + new Uri(v.CoreWebView2.Source).AbsolutePath);
            const string Js = """
                (async () => {
                  const shape = (x, d = 0) => {
                    if (x === null) return 'null';
                    if (Array.isArray(x)) return '[' + x.length + ' x ' + (x.length ? shape(x[0], d + 1) : '?') + ']';
                    if (typeof x === 'object') return d > 4 ? '{..}' : '{' + Object.keys(x).map(k => k + ':' + shape(x[k], d + 1)).join(', ') + '}';
                    if (typeof x === 'string') return 'str' + (/^[^@\s]+@[^@\s]+$/.test(x) ? '(email)' : /^\d{4}-\d\d-\d\dT/.test(x) ? '(date)' : '') + x.length;
                    return typeof x;
                  };
                  const get = async (p, h) => { const r = await fetch('/api' + p, { headers: h || {}, credentials: 'same-origin' }); let j = null; try { j = await r.json(); } catch {} return { status: r.status, j }; };
                  const out = { ls: Object.keys(localStorage), ss: Object.keys(sessionStorage) };
                  const acc = await get('/auth/accounts'); out.accounts = acc.status + ' ' + shape(acc.j);
                  let id = null; try { const list = acc.j.accounts || acc.j; id = list[0] && (list[0].id || list[0].accountId); } catch {}
                  const h = id ? { 'X-Active-Account': id } : {};
                  for (const k of out.ls) { try { const v = JSON.parse(localStorage.getItem(k)); out['ls:' + k] = shape(v); } catch { out['ls:' + k] = 'raw' + (localStorage.getItem(k) || '').length; } }
                  const f = await get('/folders', h); out.folders = f.status + ' ' + shape(f.j);
                  let names = []; try { const fl = f.j.folders || f.j; names = fl.map(x => (x.path || x.name || x.id || '').toString()); } catch {}
                  out.folderNames = names.filter(n => /inbox|sent|spam|junk|trash|draft|archive/i.test(n));
                  const inbox = names.find(n => /^inbox$/i.test(n)) || 'INBOX';
                  const m = await get('/folders/' + encodeURIComponent(inbox) + '/messages?page=0&per_page=50', h); out.messages = m.status + ' ' + shape(m.j);
                  return JSON.stringify(out);
                })()
                """;
            // ExecuteScriptAsync does not await promises: stash the result on window and poll for it.
            await v.CoreWebView2.ExecuteScriptAsync("window.__tfShape = null; " + Js + ".then(r => window.__tfShape = r, e => window.__tfShape = 'ERR ' + e)");
            string res = "null";
            for (int i = 0; i < 60 && res == "null"; i++) { await Task.Delay(300); res = await v.CoreWebView2.ExecuteScriptAsync("window.__tfShape"); }
            string text = res == "null" ? "timeout" : JsonSerializer.Deserialize<string>(res)!;
            try { foreach (var p in JsonDocument.Parse(text).RootElement.EnumerateObject()) log.Add("SHAPE " + p.Name + " = " + p.Value + "  [" + a.Name + "]"); }
            catch { log.Add("SHAPE raw " + text); }
        }
        catch (Exception ex) { log.Add("FAIL " + ex.Message); }
        finally { host.Controls.Remove(v); v.Dispose(); }
        if (log.Any(l => l.StartsWith("SHAPE messages") && !l.Contains("[0 x"))) break;
      }
        File.WriteAllLines(outFile!, log);
        Close();
    }

    async Task SelfTest19(List<string> log)
    {
        void Check(bool ok, string pass, string fail) => log.Add(ok ? "PASS " + pass : "FAIL " + fail);
        using var fd = new FakeDrifturr();
        try
        {
            Account Make(string name, string home, string group = "email", string? detected = null)
            {
                var a = new Account { Id = Store.NewId(), Name = name, HomeUrl = home, Group = group, Detected = detected, Color = "#33DDC4" };
                store.Data.Accounts.Add(a);
                return a;
            }
            var d1 = Make("Drifturr Mail", "https://drifturrmail.com/");
            var d2 = Make("Drifturr Mail 2", "https://drifturrmail.com/");
            var d3 = Make("Drifturr Mail 3", "https://drifturrmail.com/");
            var d4 = Make("Drifturr Mail 4", "https://drifturrmail.com/");
            var y = Make("Yahoo Mail", "https://mail.yahoo.com/", detected: "me.test@yahoo.com");
            var y2 = Make("Yahoo Mail 2", "https://mail.yahoo.com/");
            var x = Make("X / Twitter", "https://x.com/", "accounts");
            var who = new Dictionary<string, string> { [d1.Id] = "one", [d2.Id] = "out", [d3.Id] = "busy", [d4.Id] = "two" };
            ClawDrifturrBase = a => fd.Base + "d/" + who[a.Id];
            store.Save();
            RebuildList();
            string AccountsJson() => JsonSerializer.Serialize(store.Data.Accounts);
            string before = AccountsJson();

            // Right-click before Mail Claw has run: the address is looked up on demand.
            ToolStripItem? Item(ContextMenuStrip m, string name) => m.Items.Find(name, false).FirstOrDefault();
            var m4 = AccountMenu(d4);
            var c4 = Item(m4, "copy-address");
            Check(c4 != null && c4.Enabled && c4.Text.Contains("finds it"), "an inbox whose address isn't known yet offers to find it", "item: " + c4?.Text);
            Clipboard.Clear();
            c4!.PerformClick();
            for (int i = 0; i < 100 && Clipboard.GetText() != "drift.two@dmail.gg"; i++) await Task.Delay(100);
            Check(Clipboard.GetText() == "drift.two@dmail.gg" && store.Data.Claw.Addresses.GetValueOrDefault(d4.Id) == "drift.two@dmail.gg",
                "right-click > Copy email address finds it, copies it and remembers it", "clipboard: " + Clipboard.GetText());
            Check(!sessions.ContainsKey(d4.Id), "finding it didn't open the account", "account was opened");
            Check(mem.Text.Contains("Copied drift.two@dmail.gg"), "the footer says what was copied", "footer: " + mem.Text);

            await OpenClaw();
            async Task<JsonElement> Dom(string js) =>
                JsonDocument.Parse(JsonSerializer.Deserialize<string>(await clawView!.CoreWebView2.ExecuteScriptAsync(js))!).RootElement;
            const string Cards = "JSON.stringify([...document.querySelectorAll('.card')].map(c=>({id:c.dataset.id, addr:c.querySelector('.addr').textContent, unread:c.querySelector('.unread').textContent, state:c.querySelector('.state').textContent, msgs:[...c.querySelectorAll('.msg')].map(r=>({cls:r.className, from:r.querySelector('.from').textContent, line:r.querySelector('.line').textContent, time:r.querySelector('.time').textContent})), note:(c.querySelector('.note')||{}).textContent||'', html:c.querySelector('.msgs').innerHTML})))";
            await Task.Delay(400);
            var cards = await Dom(Cards);
            JsonElement Card(Account a) => cards.EnumerateArray().First(c => c.GetProperty("id").GetString() == a.Id);
            Check(cards.GetArrayLength() == 4 && !ClawOthers.Any(IsDrifturr), "Drifturr Mail accounts get full inbox cards in Mail Claw", "cards: " + cards.GetArrayLength());
            var one = Card(d1);
            var msgs = one.GetProperty("msgs");
            Check(one.GetProperty("addr").GetString() == "drift.one@dmail.gg" && one.GetProperty("unread").GetString() == "1" && msgs.GetArrayLength() == 2,
                "its address, unread count and messages show up (the account header was sent)", $"addr {one.GetProperty("addr")}, unread {one.GetProperty("unread")}, msgs {msgs.GetArrayLength()}");
            Check(msgs[0].GetProperty("from").GetString() == "Rae" && msgs[0].GetProperty("line").GetString()!.Contains("Welcome aboard") && msgs[0].GetProperty("time").GetString()!.Length > 0
                && msgs[0].GetProperty("cls").GetString()!.Contains("unseen") && !msgs[1].GetProperty("cls").GetString()!.Contains("unseen"),
                "sender, subject, time and read/unread are right", "first message: " + msgs[0]);
            Check(!one.GetProperty("html").GetString()!.Contains("<b>"), "email text stays text", "HTML from an email got into the page");
            Check(Card(d2).GetProperty("state").GetString() == "not signed in" && Card(d2).GetProperty("note").GetString()!.Contains("not signed in"), "a signed-out Drifturr account says so", "signed out: " + Card(d2).GetProperty("state"));
            Check(Card(d3).GetProperty("state").GetString()!.StartsWith("updated") && fd.Busy503 > 0, $"a busy server (503) is retried ({fd.Busy503} retries)", "busy state: " + Card(d3).GetProperty("state"));
            Check(fd.MaxParallel == 1, "Drifturr inboxes are read one at a time", "parallel: " + fd.MaxParallel);
            Check(fd.Writes == 0, "only reads: nothing marked read, moved or changed", "write requests: " + fd.Writes);
            Check(AccountsJson() == before && sessions.Count == 0 && host.Controls.OfType<WebView2>().Count() == 1, "accounts untouched, no account opened, readers gone",
                $"sessions {sessions.Count}, views {host.Controls.OfType<WebView2>().Count()}");

            await clawView!.CoreWebView2.ExecuteScriptAsync($"document.querySelector('.card[data-id=\"{d1.Id}\"] .addr').dispatchEvent(new MouseEvent('contextmenu', {{bubbles:true, cancelable:true}}))");
            await Task.Delay(400);
            Check(Clipboard.GetText() == "drift.one@dmail.gg", "right-clicking an address in Mail Claw copies it", "clipboard: " + Clipboard.GetText());

            // Sidebar menus.
            Check(AddressOf(d1) == "drift.one@dmail.gg", "the sidebar shows the address under the account name", "AddressOf: " + AddressOf(d1));
            var c1 = Item(AccountMenu(d1), "copy-address");
            Check(c1 != null && c1.Text.EndsWith("drift.one@dmail.gg"), "the right-click item shows the address", "item: " + c1?.Text);
            c1!.PerformClick();
            await Task.Delay(300);
            Check(Clipboard.GetText() == "drift.one@dmail.gg", "and copies it at once", "clipboard: " + Clipboard.GetText());
            var cy = Item(AccountMenu(y), "copy-address");
            cy!.PerformClick();
            await Task.Delay(300);
            Check(Clipboard.GetText() == "me.test@yahoo.com", "works for any inbox whose address is known (Yahoo)", "clipboard: " + Clipboard.GetText());
            var cy2 = Item(AccountMenu(y2), "copy-address");
            Check(cy2 != null && !cy2.Enabled, "an inbox with no known address and no way to find it is greyed out", "item: " + cy2?.Text + " " + cy2?.Enabled);
            Check(Item(AccountMenu(x), "copy-address") == null, "non-email accounts don't get the item", "X has a copy item");
            var all = Item(SectionMenu(Section.Get("email")), "copy-all");
            Check(all != null && all.Text.Contains("(4)"), "the EMAIL section's right-click offers Copy all email addresses", "item: " + all?.Text);
            all!.PerformClick();
            await Task.Delay(300);
            var lines = Clipboard.GetText().Split(Environment.NewLine);
            Check(lines.Length == 4 && lines.Contains("drift.busy@dmail.gg") && lines.Contains("drift.one@dmail.gg") && lines.Contains("drift.two@dmail.gg") && lines.Contains("me.test@yahoo.com"),
                "it copies every known address, one per line", "copied: " + Clipboard.GetText().Replace(Environment.NewLine, " | "));
            using (var bmp = new Bitmap(list.Width, list.Height)) { list.DrawToBitmap(bmp, new Rectangle(Point.Empty, list.Size)); bmp.Save(Path.Combine(dataDir, "sidebar.png")); }
            try
            {
                using var ms = new MemoryStream();
                await clawView.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, ms);
                File.WriteAllBytes(Path.Combine(dataDir, "mail-claw-drifturr.png"), ms.ToArray());
            }
            catch { }
            store.Save();
            string after = AccountsJson();
            int k = 0; while (k < Math.Min(before.Length, after.Length) && before[k] == after[k]) k++;
            Check(after == before, "saved, no account lost or changed",
                "accounts changed at: ..." + before.Substring(Math.Max(0, k - 120), Math.Min(200, before.Length - Math.Max(0, k - 120))) + " >>> " + after.Substring(Math.Max(0, k - 120), Math.Min(200, after.Length - Math.Max(0, k - 120))));
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}

/// <summary>A local stand-in for Drifturr Mail's JSON API (/d/&lt;who&gt;/api/...).</summary>
sealed class FakeDrifturr : IDisposable
{
    readonly TcpListener listener;
    public string Base { get; }
    public int Busy503, Writes, MaxParallel;
    int open;
    readonly HashSet<string> busySeen = new();

    public FakeDrifturr()
    {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Base = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        _ = Loop();
    }

    async Task Loop()
    {
        while (true)
        {
            TcpClient c;
            try { c = await listener.AcceptTcpClientAsync(); } catch { return; }
            _ = Serve(c);
        }
    }

    async Task Serve(TcpClient c)
    {
        using (c)
        {
            try
            {
                var st = c.GetStream();
                var buf = new byte[8192];
                var sb = new StringBuilder();
                while (!sb.ToString().Contains("\r\n\r\n"))
                {
                    int n = await st.ReadAsync(buf);
                    if (n <= 0) return;
                    sb.Append(Encoding.ASCII.GetString(buf, 0, n));
                }
                string req = sb.ToString();
                string method = req.Split(' ')[0], path = req.Split(' ')[1];
                if (method != "GET") Interlocked.Increment(ref Writes);
                if (!path.StartsWith("/d/")) { await st.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 404 X\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")); return; }   // favicon and the like
                var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);   // d, who, api, ...
                string who = parts.Length > 1 ? parts[1] : "";
                string api = "/" + string.Join('/', parts.Skip(3));
                string active = req.Split("\r\n").FirstOrDefault(l => l.StartsWith("X-Active-Account:", StringComparison.OrdinalIgnoreCase))?.Split(':', 2)[1].Trim() ?? "";
                string id = who == "two" ? "acc-two" : "acc-one";
                int now = Interlocked.Increment(ref open);
                lock (busySeen) MaxParallel = Math.Max(MaxParallel, now);
                await Task.Delay(150);
                int status = 200;
                string body;
                bool first;
                lock (busySeen) first = who == "busy" && busySeen.Add(api);
                if (first) { status = 503; body = "{\"error\":{\"code\":\"SERVICE_UNAVAILABLE\",\"message\":\"busy\",\"status\":503}}"; Interlocked.Increment(ref Busy503); }
                else if (api.StartsWith("/auth/accounts"))
                    body = who == "out" ? "{\"accounts\":[]}" : $"{{\"accounts\":[{{\"email\":\"drift.{(who == "two" ? "two" : who == "busy" ? "busy" : "one")}@dmail.gg\",\"id\":\"{id}\",\"imapHost\":\"imap.dmail.gg\",\"smtpHost\":\"smtp.dmail.gg\"}}]}}";
                else if (active != id) { status = 400; body = "{\"error\":{\"code\":\"NO_ACCOUNT\",\"message\":\"no active account\",\"status\":400}}"; }
                else if (api == "/folders")
                    body = "{\"folders\":[{\"name\":\"Archive\",\"delimiter\":\"/\",\"attributes\":[\"\\\\Archive\"],\"is_subscribed\":true,\"total_count\":0,\"unread_count\":0}," +
                           "{\"name\":\"INBOX\",\"delimiter\":\"/\",\"attributes\":[\"\\\\Inbox\"],\"is_subscribed\":true,\"total_count\":2,\"unread_count\":1}]}";
                else if (api.StartsWith("/folders/INBOX/messages"))
                    body = "{\"messages\":[" +
                           $"{{\"uid\":7,\"subject\":\"Welcome aboard\",\"from_name\":\"Rae\",\"from_address\":\"rae@dmail.gg\",\"date\":\"{DateTime.UtcNow:O}\",\"snippet\":\"glad <b>you</b> are here\",\"flags\":[],\"has_attachments\":false}}," +
                           "{\"uid\":3,\"subject\":\"Older note\",\"from_name\":\"\",\"from_address\":\"old@dmail.gg\",\"date\":\"2026-11-02T10:00:00Z\",\"snippet\":\"seen already\",\"flags\":[\"\\\\Seen\"],\"has_attachments\":false}" +
                           "],\"total_count\":2,\"page\":0,\"per_page\":50,\"syncing\":false}";
                else { status = 404; body = "{}"; }
                Interlocked.Decrement(ref open);
                var bytes = Encoding.UTF8.GetBytes(body);
                await st.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                await st.WriteAsync(bytes);
            }
            catch { }
        }
    }

    public void Dispose() { try { listener.Stop(); } catch { } }
}
