using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;

namespace TommyFries;

/// <summary>A local stand-in for Gmail's inbox page (same row markup Gmail uses), one inbox per "who".</summary>
sealed class FakeGmail : IDisposable
{
    readonly TcpListener listener;
    public int Port { get; }
    public string Base => $"http://127.0.0.1:{Port}/";
    public int Hits;

    public FakeGmail()
    {
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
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

    static string Row(bool unread, string name, string email, string subject, string snippet, string time, string thread) =>
        $"<tr class=\"zA {(unread ? "zE" : "yO")}\"><td class=\"yX\"><span class=\"yP\" email=\"{email}\" name=\"{name}\">{name}</span></td>" +
        $"<td><span class=\"bog\">{subject}</span><span class=\"y2\"> - {snippet}</span></td>" +
        $"<td class=\"xW\"><span title=\"Dec 18, 2026, {time}\">{time}</span></td><td><span data-legacy-thread-id=\"{thread}\"></span></td></tr>";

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
                Interlocked.Increment(ref Hits);
                string path = sb.ToString().Split(' ')[1];
                string who = path.Contains("who=") ? path[(path.IndexOf("who=") + 4)..].Split('&', '#')[0] : "";
                string head, body = "";
                if (path.StartsWith("/mail/") && who == "signedout")
                    head = "HTTP/1.1 302 Found\r\nLocation: /about\r\nContent-Length: 0\r\n";
                else if (path.StartsWith("/mail/"))
                {
                    string addr = who == "two" ? "test.two@gmail.com" : "test.one@gmail.com";
                    string rows = who == "two"
                        ? Row(true, "Dana", "dana@example.com", "Party on Friday", "bring snacks", "9:02 AM", "18c0ffee21")
                        : Row(true, "Alice", "alice@example.com", "Hello there", "first message <b>bold?</b>", "3:41 PM", "18c0ffee01") +
                          Row(true, "Bob", "bob@example.com", "Your order shipped", "tracking inside", "1:15 PM", "18c0ffee02") +
                          Row(false, "Carol", "carol@example.com", "Old news", "already read", "Dec 17", "18c0ffee03");
                    int unread = who == "two" ? 1 : 2;
                    // Rows arrive a moment after load, like Gmail's own page.
                    body = $"<html><head><title>Inbox ({unread}) - {addr} - Gmail</title></head><body><table><tbody id=t></tbody></table>" +
                           $"<script>setTimeout(()=>{{document.getElementById('t').innerHTML={JsonSerializer.Serialize(rows)};}},900)</script></body></html>";
                    head = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n";
                }
                else
                {
                    body = "<html><head><title>Gmail: Private and secure email</title></head><body>Sign in</body></html>";
                    head = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n";
                }
                var bytes = Encoding.UTF8.GetBytes(body);
                await st.WriteAsync(Encoding.ASCII.GetBytes(head + (head.Contains("Content-Length") ? "" : $"Content-Length: {bytes.Length}\r\n") + "Connection: close\r\n\r\n"));
                await st.WriteAsync(bytes);
            }
            catch { }
        }
    }

    public void Dispose() { try { listener.Stop(); } catch { } }
}

/// <summary>Self-test for 1.6.0: Mail Claw.</summary>
sealed partial class MainForm
{
    async Task SelfTest17(List<string> log)
    {
        void Check(bool ok, string pass, string fail) => log.Add(ok ? "PASS " + pass : "FAIL " + fail);
        using var gm = new FakeGmail();
        try
        {
            if (selftest == "clawprobe")
            {
                // Real inboxes, read-only: reports counts only, never email text. Saves nothing.
                await OpenClaw();
                foreach (var a in ClawGmails)
                {
                    var ci = clawCache.GetValueOrDefault(a.Id);
                    log.Add($"INFO {a.Name}: state={ci?.State} messages={ci?.Messages.Count} unread={ci?.Unread} address={(ci?.Address != null ? "seen" : "none")}" +
                        (ci == null ? "" : string.Concat(new[] { "from", "subject", "time", "thread" }.Select(f => $" {f}={ci.Messages.Count(m => !string.IsNullOrEmpty((string?)m?[f]))}"))));
                }
                bool allOk = ClawGmails.All(a => clawCache.GetValueOrDefault(a.Id)?.State is "ok" or "signedout");
                Check(allOk && ClawGmails.Any(a => clawCache[a.Id].Messages.Count > 0), "real Gmail inboxes read", "some inboxes failed");
                Check(ClawGmails.SelectMany(a => clawCache[a.Id].Messages).All(m => !string.IsNullOrEmpty((string?)m?["subject"]) && !string.IsNullOrEmpty((string?)m?["time"])),
                    "every message has its subject and time", "some messages came back without subject or time");
                Check(sessions.Count == 0, "no account was opened or woken", "sessions: " + sessions.Count);
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }

            // Test accounts: two Gmails with different inboxes, one signed out, and a Yahoo inbox.
            var email = Section.Get("email");
            Account Make(string name, string home, string? detected = null, int unread = 0)
            {
                var a = new Account { Id = Store.NewId(), Name = name, HomeUrl = home, Group = "email", Detected = detected, Unread = unread, Color = "#4C9BE8" };
                store.Data.Accounts.Add(a);
                return a;
            }
            var g1 = Make("Gmail", "https://mail.google.com/");
            var g2 = Make("Gmail 2", "https://mail.google.com/");
            var g3 = Make("Gmail 3", "https://mail.google.com/");
            var y = Make("Yahoo Mail", "https://mail.yahoo.com/", "me.test@yahoo.com", 5);
            var who = new Dictionary<string, string> { [g1.Id] = "one", [g2.Id] = "two", [g3.Id] = "signedout" };
            ClawUrlFor = a => gm.Base + "mail/u/0/?who=" + who.GetValueOrDefault(a.Id, "one") + "#inbox";
            store.Data.Claw.Search = "";
            store.Save();
            RebuildList();
            string AccountsJson() => JsonSerializer.Serialize(store.Data.Accounts);
            string accountsBefore = AccountsJson();
            int sessionsBefore = sessions.Count;

            Check(clawBtn.Top >= warrantBtn.Bottom && list.Top >= clawBtn.Bottom, "Mail Claw button sits under Search Warrant",
                $"warrant {warrantBtn.Bounds}, claw {clawBtn.Bounds}, list {list.Bounds}");

            var t0 = DateTime.Now;
            await OpenClaw();
            var took = DateTime.Now - t0;
            Check(clawOpen && clawView!.Visible && current == null && !tabStrip.Visible && Text.StartsWith("Mail Claw"),
                "pressing it shows Mail Claw in the main area", $"open={clawOpen} current={current?.Account.Name} caption={Text}");

            async Task<JsonElement> Dom(string js) =>
                JsonDocument.Parse(JsonSerializer.Deserialize<string>(await clawView!.CoreWebView2.ExecuteScriptAsync(js))!).RootElement;
            const string Cards = "JSON.stringify([...document.querySelectorAll('.card')].map(c=>({id:c.dataset.id, addr:c.querySelector('.addr').textContent, msgs:c.querySelectorAll('.msg').length, unread:c.querySelector('.unread').textContent, state:c.querySelector('.state').textContent, cls:c.className, html:c.querySelector('.msgs').innerHTML})))";
            await Task.Delay(400);
            var cards = await Dom(Cards);
            JsonElement Card(Account a) => cards.EnumerateArray().First(c => c.GetProperty("id").GetString() == a.Id);
            Check(cards.GetArrayLength() == 3, "all three saved Gmails are listed", "cards: " + cards.GetArrayLength());
            Check(Card(g1).GetProperty("addr").GetString() == "test.one@gmail.com" && Card(g2).GetProperty("addr").GetString() == "test.two@gmail.com",
                "each card shows that account's own address (different cookie jars)", $"addresses {Card(g1).GetProperty("addr")} / {Card(g2).GetProperty("addr")}");
            Check(Card(g1).GetProperty("msgs").GetInt32() == 3 && Card(g2).GetProperty("msgs").GetInt32() == 1 && Card(g1).GetProperty("unread").GetString() == "2",
                $"inboxes are listed under each account ({took.TotalSeconds:F1}s for all)", $"msgs {Card(g1).GetProperty("msgs")}/{Card(g2).GetProperty("msgs")}, unread {Card(g1).GetProperty("unread")}");
            Check(Card(g3).GetProperty("state").GetString() == "not signed in", "a signed-out account says so", "signed-out state: " + Card(g3).GetProperty("state"));
            Check(!Card(g1).GetProperty("html").GetString()!.Contains("<b>"), "email text is shown as text, never as page code", "HTML from an email got into the page");
            var other = await Dom("JSON.stringify([...document.querySelectorAll('.other')].map(o=>o.dataset.id + '|' + o.textContent))");
            Check(other.GetArrayLength() == 1 && other[0].GetString()!.StartsWith(y.Id) && other[0].GetString()!.Contains("me.test@yahoo.com") && other[0].GetString()!.Contains("5"),
                "other inboxes (Yahoo) listed with address and unread count", "others: " + other);

            Check(AccountsJson() == accountsBefore, "accounts are untouched (pages, unread counts, addresses, settings)", "accounts changed");
            Check(sessions.Count == sessionsBefore && host.Controls.OfType<WebView2>().Count() == sessions.Count + 1,
                "no account was opened, and the hidden readers are gone", $"sessions {sessions.Count}, views {host.Controls.OfType<WebView2>().Count()}");
            Check(store.Data.Claw.Addresses.GetValueOrDefault(g2.Id) == "test.two@gmail.com", "addresses are remembered for quick use", "address not saved");

            await clawView!.CoreWebView2.ExecuteScriptAsync($"document.querySelector('.card[data-id=\"{g2.Id}\"] .addr').click()");
            await Task.Delay(400);
            Check(Clipboard.GetText() == "test.two@gmail.com", "clicking an address copies it", "clipboard: " + Clipboard.GetText());
            await clawView.CoreWebView2.ExecuteScriptAsync("document.getElementById('copyall').click()");
            await Task.Delay(400);
            string all = Clipboard.GetText();
            Check(all.Contains("test.one@gmail.com") && all.Contains("test.two@gmail.com") && all.Contains("me.test@yahoo.com"), "Copy all addresses copies every one", "copy all: " + all);

            await clawView.CoreWebView2.ExecuteScriptAsync("{ const q=document.getElementById('q'); q.value='test.two'; q.dispatchEvent(new Event('input')); }");
            for (int i = 0; i < 20 && store.Data.Claw.Search != "test.two"; i++) await Task.Delay(100);
            cards = await Dom(Cards);
            Check(cards[0].GetProperty("id").GetString() == g2.Id && cards[0].GetProperty("cls").GetString()!.Contains("match") && cards[1].GetProperty("cls").GetString()!.Contains("dim"),
                "typing an address puts that inbox at the top", "order after search: " + string.Join(",", cards.EnumerateArray().Select(c => c.GetProperty("id").GetString())));
            Check(store.Data.Claw.Search == "test.two", "the search is kept for next time", "saved search: '" + store.Data.Claw.Search + "' field: " + (await Dom("JSON.stringify(document.getElementById('q').value)")));

            await clawView.CoreWebView2.ExecuteScriptAsync($"document.querySelector('.card[data-id=\"{g1.Id}\"] .head').click()");
            await Task.Delay(400);
            cards = await Dom(Cards);
            Check(Card(g1).GetProperty("cls").GetString()!.Contains("collapsed") && store.Data.Claw.Collapsed.Contains(g1.Id),
                "clicking an inbox's header closes it (and it stays closed)", "collapse failed");

            await Task.Delay(300);
            try
            {
                using var ms = new MemoryStream();
                await clawView.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, ms);
                File.WriteAllBytes(Path.Combine(dataDir, "mail-claw.png"), ms.ToArray());
            }
            catch { }

            // Every open refreshes.
            int refreshesBefore = clawRefreshes, hitsBefore = gm.Hits;
            ShowAccount(store.Data.Accounts[0]);
            Check(!clawOpen && !clawView.Visible && current != null, "picking an account leaves Mail Claw", "still open");
            await OpenClaw();
            Check(clawRefreshes == refreshesBefore + 1 && gm.Hits > hitsBefore, "inboxes refresh every time it opens", $"refreshes {clawRefreshes - refreshesBefore}, hits {gm.Hits - hitsBefore}");

            // Opening a message is the one thing that uses the account, on purpose.
            await clawView.CoreWebView2.ExecuteScriptAsync("{ const q=document.getElementById('q'); q.value=''; q.dispatchEvent(new Event('input')); }");
            await clawView.CoreWebView2.ExecuteScriptAsync($"document.querySelector('.card[data-id=\"{g1.Id}\"] .head').click()");
            await Task.Delay(300);
            await clawView.CoreWebView2.ExecuteScriptAsync($"document.querySelector('.card[data-id=\"{g1.Id}\"] .msg').click()");
            await Task.Delay(500);
            var s1 = sessions.GetValueOrDefault(g1.Id);
            if (s1 != null) try { await s1.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(20)); } catch { }
            Check(current?.Account == g1 && s1 != null && s1.Core.Source.Contains("18c0ffee01"), "clicking a message opens it in its own account", "opened: " + s1?.Core.Source);

            store.Save();
            Check(store.Data.Accounts.Count == JsonSerializer.Deserialize<List<Account>>(accountsBefore)!.Count, "no account lost", "account count changed");
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}
