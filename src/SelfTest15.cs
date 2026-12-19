using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace TommyFries;

/// <summary>A tiny local web site for --selftest mcp: a page with a link, a button, a text box and a password box.</summary>
sealed class TestSite : IDisposable
{
    readonly TcpListener listener;
    public int Port { get; }
    public string Url => $"http://127.0.0.1:{Port}/";

    const string Home = """
        <html><head><title>TF Test</title></head><body style="font:16px sans-serif;background:#fff">
        <h1>Hello from the test page</h1>
        <p><a href="/second">Second page</a></p>
        <button id="b" onclick="document.title='Clicked ' + (event.isTrusted ? 'trusted' : 'script')">Press me</button>
        <p><input id="t" placeholder="Your name" onkeydown="if (event.key === 'Enter') document.title = 'Typed ' + this.value"></p>
        <p><input id="p" type="password" placeholder="Password"></p>
        <div style="height:3000px"></div><p>Bottom of page</p>
        </body></html>
        """;
    const string Second = "<html><head><title>Second page</title></head><body><p>You made it to page two.</p></body></html>";

    public TestSite()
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
                string path = sb.ToString().Split(' ')[1];
                string body = path.StartsWith("/second") ? Second : path == "/" ? Home : "";
                string status = body.Length > 0 ? "200 OK" : "404 Not Found";
                var bytes = Encoding.UTF8.GetBytes(body);
                await st.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                await st.WriteAsync(bytes);
            }
            catch { }
        }
    }

    public void Dispose() { try { listener.Stop(); } catch { } }
}

/// <summary>Self-tests for 1.5.0: a real MCP client talks to "TommyFries.exe --mcp" over stdio.</summary>
sealed partial class MainForm
{
    async Task SelfTest15(List<string> log, Account A, Account B)
    {
        void Check(bool ok, string pass, string fail) => log.Add(ok ? "PASS " + pass : "FAIL " + fail);
        int accountsBefore = store.Data.Accounts.Count;
        Process? shim = null;
        using var site = new TestSite();
        try
        {
            if (selftest == "mcpui")
            {
                store.Data.Mcp.Enabled = true;
                store.Data.Mcp.Allowed = new() { WarrantProfile, A.Id };
                var choices = new List<(string, string)> { (WarrantProfile, "🔍 Search Warrant (its own cookie jar)") };
                foreach (var a in DisplayAccounts()) choices.Add((a.Id, $"{a.Name}  —  {a.Site}  ({Section.Get(a.Group).Name})"));
                using var d = new McpDialog(store.Data.Mcp, choices, Environment.ProcessPath!, null);
                d.StartPosition = FormStartPosition.Manual;
                d.Show(this);
                await Task.Delay(600);
                using var bmp = new Bitmap(d.Width, d.Height);
                d.DrawToBitmap(bmp, new Rectangle(Point.Empty, d.Size));
                bmp.Save(Path.Combine(dataDir, "mcp-dialog.png"));
                d.Close();
                log.Add("INFO dialog saved");
                File.WriteAllLines(outFile!, log);
                Close();
                return;
            }

            // The connector, started exactly the way Claude Code starts an MCP server.
            shim = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--mcp \"{dataDir}\"")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
            })!;
            shim.StandardInput.AutoFlush = true;
            int nextId = 1;
            async Task<JsonObject> Rpc(string method, JsonObject? prm = null)
            {
                int id = nextId++;
                var msg = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
                if (prm != null) msg["params"] = prm;
                await shim!.StandardInput.WriteLineAsync(msg.ToJsonString());
                while (true)
                {
                    string? line = await shim.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
                    if (line == null) throw new Exception("connector closed");
                    var o = JsonNode.Parse(line)!.AsObject();
                    if ((int?)o["id"] == id) return o;
                }
            }
            async Task<(bool error, string text, JsonArray content)> Call(string tool, JsonObject? args = null)
            {
                var r = await Rpc("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() });
                var res = r["result"]!.AsObject();
                var content = res["content"]!.AsArray();
                string text = string.Join("\n", content.Where(c => (string?)c!["type"] == "text").Select(c => (string?)c!["text"]));
                return ((bool?)res["isError"] == true, text, content);
            }
            int Ref(string page, string label)
            {
                var line = page.Split('\n').FirstOrDefault(l => l.Contains(label));
                if (line == null || !line.StartsWith("[")) return -1;
                return int.Parse(line[1..line.IndexOf(']')]);
            }

            var init = await Rpc("initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "tf-selftest", ["version"] = "1" },
            });
            await shim.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            Check((string?)init["result"]?["serverInfo"]?["name"] == "tommyfries" && (string?)init["result"]?["protocolVersion"] == "2025-06-18",
                "connector + window answer MCP initialize", "initialize: " + init.ToJsonString());

            var list = await Rpc("tools/list");
            var names = list["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]).ToList();
            Check(names.Count == 11 && names.Contains("read_page") && names.Contains("click") && names.Contains("type") && names.Contains("screenshot"),
                $"tools/list gives the {names.Count} tools", "tools: " + string.Join(",", names));

            store.Data.Mcp.Enabled = false;
            var off = await Call("list_accounts");
            Check(off.error && off.text.Contains("turn it on"), "with AI control off, tools refuse and say how to turn it on", "while off: " + off.text);

            store.Data.Mcp.Enabled = true;
            store.Data.Mcp.Allowed = new() { A.Id, WarrantProfile };
            var acc = await Call("list_accounts");
            Check(!acc.error && acc.text.Contains(A.Id) && acc.text.Contains("Search Warrant") && !acc.text.Contains(B.Id) && !acc.text.Contains(B.Name),
                "list_accounts shows only ticked accounts", "list_accounts: " + acc.text);

            var denied = await Call("open", new JsonObject { ["target"] = B.Id });
            Check(denied.error && denied.text.Contains("not one of the accounts"), "an unticked account is refused", "open B: " + denied.text);
            var denied2 = await Call("navigate", new JsonObject { ["target"] = B.Name, ["url"] = site.Url });
            Check(denied2.error && current?.Account != B, "unticked account can't be used by name either", "navigate B: " + denied2.text);

            var nav = await Call("navigate", new JsonObject { ["target"] = A.Id, ["url"] = site.Url });
            Check(!nav.error && nav.text.Contains("TF Test") && current?.Account == A, "navigate loads the page, on screen in that account", "navigate: " + nav.text);

            await sessions[A.Id].Core.ExecuteScriptAsync("document.getElementById('p').value = 'hunter2'");
            var page = await Call("read_page", new JsonObject { ["target"] = A.Id });
            int btn = Ref(page.text, "Press me"), box = Ref(page.text, "Your name"), pw = Ref(page.text, "Password"), link = Ref(page.text, "Second page");
            Check(!page.error && page.text.Contains("Hello from the test page") && btn > 0 && box > 0 && pw > 0 && link > 0,
                "read_page gives page text and numbered elements", "read_page: " + page.text[..Math.Min(600, page.text.Length)]);
            Check(!page.text.Contains("hunter2"), "read_page never shows what's in a password field", "password value leaked");

            var click = await Call("click", new JsonObject { ["ref"] = btn });
            Check(!click.error && click.text.Contains("Clicked trusted"), "click presses the button like a real mouse (trusted event)", "click: " + click.text);

            var type = await Call("type", new JsonObject { ["ref"] = box, ["text"] = "War", ["submit"] = true });
            Check(!type.error && type.text.Contains("Typed War"), "type fills the field and Enter submits it", "type: " + type.text);

            var secret = await Call("type", new JsonObject { ["ref"] = pw, ["text"] = "stolen" });
            string pwNow = await Js(sessions[A.Id], "document.getElementById('p').value");
            Check(secret.error && secret.text.Contains("password") && pwNow == "hunter2", "typing into a password field is refused", $"password type: {secret.text} / value {pwNow}");

            var scroll = await Call("scroll", new JsonObject { ["direction"] = "bottom" });
            string y = await Js(sessions[A.Id], "String(Math.round(scrollY))");
            Check(!scroll.error && int.TryParse(y, out int yy) && yy > 1000, $"scroll moves the page ({y}px)", "scroll: " + scroll.text);

            page = await Call("read_page", new JsonObject());
            link = Ref(page.text, "Second page");
            var go = await Call("click", new JsonObject { ["ref"] = link });
            Check(!go.error && go.text.Contains("Second page"), "clicking a link waits for the next page", "link click: " + go.text);
            var back = await Call("navigate", new JsonObject { ["action"] = "back" });
            Check(!back.error && back.text.Contains("TF Test"), "navigate back works", "back: " + back.text);

            var js = await Call("navigate", new JsonObject { ["url"] = "javascript:alert(1)" });
            var file = await Call("navigate", new JsonObject { ["url"] = "file:///C:/Windows/win.ini" });
            Check(js.error && file.error, "javascript: and file: addresses are refused", $"js {js.text} / file {file.text}");

            var shot = await Call("screenshot", new JsonObject { ["target"] = A.Id });
            var img = shot.content.FirstOrDefault(c => (string?)c!["type"] == "image");
            int w = 0;
            if (img != null)
            {
                using var ms = new MemoryStream(Convert.FromBase64String((string)img["data"]!));
                using var im = Image.FromStream(ms);
                w = im.Width;
            }
            Check(!shot.error && img != null && (string?)img["mimeType"] == "image/jpeg" && w > 200, $"screenshot returns a real image ({w}px wide)", "screenshot: " + shot.text);

            UpdateMem();
            Check(mem.Text.Contains("AI:"), "footer shows what the AI just did", "footer: " + mem.Text.Replace('\n', ' '));

            int tabsBefore = Tabs.Count;
            var nt = await Call("new_tab", new JsonObject { ["url"] = site.Url });
            var newId = Tabs.Count > tabsBefore ? Tabs[^1].Id : "";
            Check(!nt.error && Tabs.Count == tabsBefore + 1 && nt.text.Contains(newId) && WarrantOpen, "new_tab opens a Search Warrant tab", "new_tab: " + nt.text);
            var ct = await Call("close_tab", new JsonObject { ["tab"] = newId });
            Check(!ct.error && !Tabs.Any(t => t.Id == newId), "close_tab closes it", "close_tab: " + ct.text);

            store.Data.Mcp.Allowed.Remove(WarrantProfile);
            var nt2 = await Call("new_tab");
            Check(nt2.error, "Search Warrant is refused when it isn't ticked", "new_tab while unticked: " + nt2.text);

            var bad = await Call("no_such_tool");
            var ping = await Rpc("ping");
            Check(bad.error && ping["result"] != null, "unknown tools give an error, ping answers", "unknown/ping wrong");

            shim.StandardInput.Close();
            bool exited = await Task.Run(() => shim.WaitForExit(8000));
            Check(exited, "connector exits when the AI app disconnects", "connector still running");
            Check(store.Data.Accounts.Count == accountsBefore, "no account lost", "account count changed");
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        finally { try { if (shim is { HasExited: false }) shim.Kill(); } catch { } }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}
