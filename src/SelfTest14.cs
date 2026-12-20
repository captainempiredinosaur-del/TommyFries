using Microsoft.Web.WebView2.Core;

namespace TommyFries;

/// <summary>Self-tests for 1.4.0: the settings gear and proxy, and the Search Warrant.</summary>
sealed partial class MainForm
{
    FakeProxy? fake;

    async Task SelfTest14(List<string> log, Account A)
    {
        void Check(bool ok, string pass, string fail) => log.Add(ok ? "PASS " + pass : "FAIL " + fail);
        async Task Settle(int ms = 400) { await Task.Delay(ms); Application.DoEvents(); }
        async Task<Session> Loaded(Account x)
        {
            var s = sessions[x.Id];
            Step("engine for " + x.Name);
            await s.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Step("first load of " + x.Name + " (" + (x.LastUrl ?? x.HomeUrl) + ")");
            await s.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Step("after loading " + x.Name);
            return s;
        }
        async Task<string> Cookies(Session s)
        {
            Step("reading cookies");
            return string.Join(";", (await s.Core.CookieManager.GetCookiesAsync("https://example.com/")).Select(c => c.Name + "=" + c.Value));
        }
        void SetCookie(Session s, string name)
        {
            var cm = s.Core.CookieManager;
            cm.AddOrUpdateCookie(cm.CreateCookie(name, "1", "example.com", "/"));   // session cookie
        }
        string json() => File.ReadAllText(Path.Combine(dataDir, "accounts.json"));
        int accountsBefore = store.Data.Accounts.Count;

        try
        {
            if (selftest == "proxy")
            {
                int dx = gear.Left - TitleRight();
                Check(gear.Parent != null && dx >= 0 && dx <= S(10) && gear.Right < S(236),
                    $"gear sits right after the title (gap {dx}px)", $"gear position off: gap {dx}, right {gear.Right}");
                var menu = SettingsMenu();
                Check(menu.Items[0].Text.StartsWith("Proxy…") && menu.Items[0].Text.Contains("127.0.0.1"),
                    "settings menu starts with Proxy… and shows it is on", "menu first item: " + menu.Items[0].Text);
                Check(activeProxy == $"http://127.0.0.1:{fake!.Port}", "engine started with the proxy", "active proxy: " + activeProxy);

                A.LastUrl = "http://tf-proxy-test.example/";
                ShowAccount(A);
                var sa = await Loaded(A);
                Check(sa.Core.DocumentTitle == "PROXY-OK" && fake.Saw("tf-proxy-test.example"),
                    "account pages go through the proxy", $"account page title '{sa.Core.DocumentTitle}', proxy saw: {string.Join(" | ", fake.Requests.Take(5))}");

                var t = NewTab("http://tf-warrant-test.example/");
                var st = await Loaded(t);
                Check(st.Core.DocumentTitle == "PROXY-OK" && fake.Saw("tf-warrant-test.example"),
                    "Search Warrant tabs go through the proxy too", $"tab title '{st.Core.DocumentTitle}'");

                string ip = "";
                try { ip = await ProxyCheck.PublicIpAsync(store.Data.Proxy); } catch (Exception ex) { ip = ex.Message; }
                Check(ip == FakeProxy.FakeIp, "Test button reports the IP sites see through the proxy (" + ip + ")", "Test button got: " + ip);

                var evil = new ProxyInfo { Enabled = true, Host = "1.2.3.4 --no-sandbox", Port = 80 };
                var good = new ProxyInfo { Enabled = true, Type = "socks5", Host = "proxy.example.net", Port = 1080 };
                Check(evil.BrowserArgs() == "" && !ProxyInfo.ValidHost("a\"b"),
                    "a host with spaces or quotes can't add engine switches", "unsafe host accepted: " + evil.BrowserArgs());
                Check(good.BrowserArgs() == "--proxy-server=socks5://proxy.example.net:1080 --force-webrtc-ip-handling-policy=disable_non_proxied_udp",
                    "SOCKS5 settings become the right engine switches (WebRTC kept on the proxy)", "socks5 args: " + good.BrowserArgs());
                good.Enabled = false;
                Check(good.BrowserArgs() == "", "proxy off means no engine switches", "off args: " + good.BrowserArgs());

                store.Save();
                Check(json().Contains("\"Proxy\"") && json().Contains($"\"Port\": {fake.Port}"), "proxy settings saved with the accounts", "proxy not in accounts.json");
                UpdateMem();
                Check(mem.Text.Contains("Proxy on"), "footer says Proxy on", "footer: " + mem.Text.Replace('\n', ' '));
                Check(store.Data.Accounts.Count == accountsBefore, "no account lost", "account count changed");

                // Restart as the Save button would: the new copy must start the engine with the proxy.
                File.WriteAllLines(outFile!, log);
                RestartApp($"--selftest proxy2 \"{dataDir}\" \"{outFile}.2\"");
                return;
            }

            if (selftest == "proxyui")
            {
                store.Data.Proxy = new ProxyInfo { Enabled = true, Type = "socks5", Host = "proxy.example.net", Port = 1080 };
                using var d = new ProxyDialog(store.Data.Proxy, false);
                d.StartPosition = FormStartPosition.Manual;
                d.Show(this);
                await Settle(600);
                using var bmp = new Bitmap(d.Width, d.Height);
                d.DrawToBitmap(bmp, new Rectangle(Point.Empty, d.Size));
                bmp.Save(Path.Combine(dataDir, "proxy-dialog.png"));
                d.Close();
                log.Add("INFO proxy dialog saved");
            }

            if (selftest == "proxy2")
            {
                Check(activeProxy == $"http://127.0.0.1:{fake!.Port}", "after restart the engine uses the saved proxy", "after restart: '" + activeProxy + "'");
                Check(Tabs.Count >= 1, $"Search Warrant tabs came back after restart ({Tabs.Count})", "tabs lost on restart");
                A.LastUrl = "http://tf-proxy-test2.example/";
                ShowAccount(A);
                var sa = await Loaded(A);
                Check(sa.Core.DocumentTitle == "PROXY-OK", "pages go through the proxy after the restart", "title after restart: " + sa.Core.DocumentTitle);
            }

            if (selftest == "warrant")
            {
                var header = warrantBtn.Parent!.Controls.OfType<Panel>().First(p => p != warrantBtn && p.Dock == DockStyle.Top && p is not BufferedPanel);
                Check(warrantBtn.Top >= header.Bottom && list.Top >= warrantBtn.Bottom,
                    "Search Warrant button sits above the sections", $"button {warrantBtn.Bounds}, header {header.Bounds}, list {list.Bounds}");

                OpenWarrant();
                var t1 = current!.Account;
                var s1 = await Loaded(t1);
                Check(WarrantOpen && tabStrip.Visible && Tabs.Count == 1 && s1.Profile == WarrantProfile,
                    "opening it shows the tab strip with one tab in its own profile", $"open={WarrantOpen} strip={tabStrip.Visible} tabs={Tabs.Count} profile={s1.Profile}");
                Check(s1.Core.Profile.ProfileName == WarrantProfile, "engine profile is 'search-warrant'", "engine profile: " + s1.Core.Profile.ProfileName);
                Check(tabStrip.Top == Controls.OfType<TableLayoutPanel>().First().Bottom && host.Top == tabStrip.Bottom,
                    "tab strip sits between the toolbar and the page", $"strip {tabStrip.Bounds}, host {host.Bounds}");

                HandleKeys(Keys.Control | Keys.T, fromWeb: true);
                await Settle();
                var t2 = current!.Account;
                var s2 = await Loaded(t2);
                Check(Tabs.Count == 2 && t2 != t1, "Ctrl+T opens a new tab", $"tabs={Tabs.Count}");

                SetCookie(s1, "sw");
                await Settle(300);
                Check((await Cookies(s2)).Contains("sw=1"), "all tabs share the warrant's one cookie jar", "tab 2 cookies: " + await Cookies(s2));

                ShowAccount(A);
                var sa = await Loaded(A);
                SetCookie(sa, "acc");
                await Settle(300);
                Check(!(await Cookies(sa)).Contains("sw=") && !(await Cookies(s2)).Contains("acc="),
                    "warrant cookies and account cookies never see each other", $"account: {await Cookies(sa)} / warrant: {await Cookies(s2)}");
                Check(!tabStrip.Visible, "tab strip hides when you go back to an account", "strip still visible on an account");

                OpenWarrant();
                await Settle();
                Check(current!.Account == t2 && tabStrip.Visible, "clicking Search Warrant again returns to the last tab", "came back to " + current.Account.Id);
                HandleKeys(Keys.Control | Keys.Tab, fromWeb: true);
                await Settle();
                Check(current!.Account == t1, "Ctrl+Tab switches tabs", "Ctrl+Tab went to " + current.Account.Id);

                var (lay, plus) = TabLayout();
                var r2 = lay[1].r;
                TabClick(new MouseEventArgs(MouseButtons.Left, 1, r2.X + S(30), r2.Y + r2.Height / 2, 0));
                await Settle();
                Check(current!.Account == t2, "clicking a tab selects it", "click selected " + current.Account.Id);

                // A link that asks for a new window opens as a new tab.
                t2.BlockAds = false;   // the test clicks from script, which popup blocking would (rightly) stop
                s2.Core.NavigateToString("<a id=l target=_blank href='https://example.com/#from-link'>x</a>");
                await Settle(1500);
                await s2.Core.ExecuteScriptAsync("document.getElementById('l').click()");
                await Settle(1500);
                t2.BlockAds = true;
                var t3 = Tabs.Count == 3 ? Tabs[2] : null;
                Check(t3 != null && current!.Account == t3 && (t3.LastUrl ?? "").Contains("from-link"),
                    "a link that opens a new window opens a new tab instead", $"tabs={Tabs.Count}, last url {t3?.LastUrl}");

                await Settle(800);
                try
                {
                    using var bmp = new Bitmap(Width, Height);
                    DrawToBitmap(bmp, new Rectangle(Point.Empty, Size));
                    bmp.Save(Path.Combine(dataDir, "warrant-tabs.png"));
                }
                catch { }

                (lay, plus) = TabLayout();
                var x3 = lay[2].x;
                TabClick(new MouseEventArgs(MouseButtons.Left, 1, x3.X + x3.Width / 2, x3.Y + x3.Height / 2, 0));
                await Settle();
                Check(Tabs.Count == 2 && !sessions.ContainsKey(t3?.Id ?? "-"), "the × closes a tab and frees it", $"tabs={Tabs.Count}");

                (lay, plus) = TabLayout();
                TabClick(new MouseEventArgs(MouseButtons.Left, 1, plus.X + plus.Width / 2, plus.Y + plus.Height / 2, 0));
                await Settle();
                Check(Tabs.Count == 3, "the + button opens a new tab", $"tabs={Tabs.Count}");
                (lay, _) = TabLayout();
                var r3 = lay[2].r;
                TabClick(new MouseEventArgs(MouseButtons.Middle, 1, r3.X + S(20), r3.Y + r3.Height / 2, 0));
                await Settle();
                Check(Tabs.Count == 2, "middle-click closes a tab", $"tabs={Tabs.Count}");

                HandleKeys(Keys.Control | Keys.W, fromWeb: true);
                await Settle();
                Check(Tabs.Count == 1, "Ctrl+W closes the current tab", $"tabs={Tabs.Count}");
                var only = Tabs[0];
                await CloseTab(only);
                await Settle();
                Check(Tabs.Count == 1 && Tabs[0] != only && WarrantOpen, "closing the last tab leaves a fresh one", $"tabs={Tabs.Count}");

                // Hidden tabs stay loaded while you use the warrant, and sleep like accounts once you leave it.
                var keep = Tabs[0];
                var other = NewTab("https://example.com/");
                await Loaded(other);
                ShowAccount(keep);
                int idleWas = store.Data.IdleUnloadSeconds;
                store.Data.IdleUnloadSeconds = 2;
                await Task.Delay(6500);
                Check(sessions.ContainsKey(other.Id), "hidden tabs stay loaded while the warrant is open", "a hidden tab was unloaded while in use");
                ShowAccount(A);
                await Task.Delay(6500);
                Check(!sessions.Keys.Any(k => k.StartsWith("sw-")), "warrant tabs go to sleep after you leave it", "tabs still loaded: " + string.Join(",", sessions.Keys));
                store.Data.IdleUnloadSeconds = idleWas;

                // Leave something to find after a restart: two tabs, the warrant open, a login-style session cookie.
                OpenWarrant();
                var sk = await Loaded(current!.Account);
                SetCookie(sk, "sws");
                store.Data.Warrant.ActiveTabId = current.Account.Id;
                await Settle(500);
                Check(store.Data.Accounts.Count == accountsBefore && json().Contains("\"Warrant\"") && json().Contains(other.Id),
                    "tabs saved with the accounts, no account lost", "save problem");
            }

            if (selftest == "warrant2")
            {
                string active = store.Data.Warrant.ActiveTabId ?? "";
                OpenStartPage();
                await Settle();
                Check(WarrantOpen && Tabs.Count == 2 && current!.Account.Id == active,
                    "TommyFries reopens on the Search Warrant with both tabs and the same active tab", $"open={WarrantOpen} tabs={Tabs.Count} active={current?.Account.Id} want {active}");
                var sw = await Loaded(current!.Account);
                Check((await Cookies(sw)).Contains("sws=1"), "the warrant's session cookie survived closing (never log out)", "warrant cookies: " + await Cookies(sw));
                ShowAccount(A);
                var sa = await Loaded(A);
                Check(!(await Cookies(sa)).Contains("sw"), "accounts still can't see warrant cookies after restart", "account cookies: " + await Cookies(sa));
                Check(store.Data.Accounts.Count == accountsBefore, "no account lost", "account count changed");
            }
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}
