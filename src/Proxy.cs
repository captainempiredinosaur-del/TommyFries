using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TommyFries;

static class ProxyCheck
{
    /// <summary>Ask a "what is my IP" page through the proxy: that is the address websites will see.</summary>
    public static async Task<string> PublicIpAsync(ProxyInfo p, string url = "http://api.ipify.org/")
    {
        using var h = new HttpClientHandler { Proxy = new WebProxy(new Uri(p.Address)), UseProxy = true };
        using var c = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(12) };
        string ip = (await c.GetStringAsync(url)).Trim();
        if (ip.Length > 64 || !IPAddress.TryParse(ip, out _)) throw new Exception("the proxy answered with something that isn't an IP address");
        return ip;
    }
}

sealed class ProxyDialog : DarkDialog
{
    public ProxyInfo Result { get; private set; }

    public ProxyDialog(ProxyInfo current, bool activeNow) : base("Proxy")
    {
        float k = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * k);
        ClientSize = new Size(S(460), S(330));
        Result = current;
        var small = new Font("Segoe UI", 8.5f);

        var on = new CheckBox
        {
            Text = "Use a proxy for every account and Search Warrant", Checked = current.Enabled,
            AutoSize = true, Location = new Point(S(16), S(16)), ForeColor = Theme.Text,
        };
        var state = new Label
        {
            Text = activeNow ? "On now: " + current.Address : "Off now: websites see your own connection.",
            ForeColor = activeNow ? Theme.Fry : Theme.Sub, AutoSize = true, Location = new Point(S(34), S(42)), Font = small,
        };

        var typeLbl = new Label { Text = "Type", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(74)) };
        var type = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Field, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10f),
        };
        type.Items.AddRange(new object[] { "HTTP", "HTTPS", "SOCKS5", "SOCKS4" });
        type.SelectedIndex = Math.Max(0, Array.IndexOf(ProxyInfo.Types, current.Type));
        type.SetBounds(S(16), S(96), S(100), S(28));

        var hostLbl = new Label { Text = "Host (name or IP address)", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(128), S(74)) };
        var host = Ui.Field(new Font("Segoe UI", 10f));
        host.Text = current.Host;
        host.SetBounds(S(128), S(96), S(226), S(28));

        var portLbl = new Label { Text = "Port", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(366), S(74)) };
        var port = Ui.Field(new Font("Segoe UI", 10f));
        port.Text = current.Port.ToString();
        port.SetBounds(S(366), S(96), S(78), S(28));
        port.KeyPress += (_, e) => { if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true; };

        var test = Ui.FlatButton("Test", Theme.Text, Theme.Field, new Font("Segoe UI", 9.5f));
        test.SetBounds(S(16), S(140), S(88), S(30));
        var testOut = new Label
        {
            Text = "Checks which IP address websites will see through this proxy.", ForeColor = Theme.Sub,
            AutoSize = false, Location = new Point(S(114), S(140)), Size = new Size(S(330), S(34)), Font = small,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        var note = new Label
        {
            Text = "Changes apply when TommyFries restarts (it can do that for you).\n" +
                   "WebRTC is limited to the proxy too, so calls can't leak your real IP.\n" +
                   "Proxies that ask for a username and password aren't supported yet.",
            ForeColor = Theme.Sub, AutoSize = false, Location = new Point(S(16), S(186)), Size = new Size(S(428), S(60)), Font = small,
        };

        var ok = Ui.FlatButton("Save", Color.Black, Theme.Fry, new Font("Segoe UI Semibold", 9.5f));
        ok.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 205, 90);
        ok.SetBounds(S(262), S(282), S(88), S(32));
        var cancel = Ui.FlatButton("Cancel", Theme.Text, Theme.Field, new Font("Segoe UI", 9.5f));
        cancel.SetBounds(S(356), S(282), S(88), S(32));
        cancel.DialogResult = DialogResult.Cancel;

        ProxyInfo Read() => new()
        {
            Enabled = on.Checked,
            Type = ProxyInfo.Types[Math.Max(0, type.SelectedIndex)],
            Host = host.Text.Trim(),
            Port = int.TryParse(port.Text, out int n) ? n : 0,
        };
        string? Problem(ProxyInfo p) =>
            !ProxyInfo.ValidHost(p.Host) ? "Type the proxy's host name or IP address (letters, digits, dots and dashes only)." :
            p.Port is < 1 or > 65535 ? "The port must be a number from 1 to 65535." : null;

        void Sync() { foreach (var c in new Control[] { type, host, port, test }) c.Enabled = on.Checked; }
        on.CheckedChanged += (_, _) => Sync();
        Sync();

        test.Click += async (_, _) =>
        {
            var p = Read();
            p.Enabled = true;
            if (Problem(p) is string bad) { testOut.ForeColor = Theme.Ketchup; testOut.Text = bad; return; }
            test.Enabled = false;
            testOut.ForeColor = Theme.Sub;
            testOut.Text = "Testing…";
            try
            {
                string ip = await ProxyCheck.PublicIpAsync(p);
                testOut.ForeColor = Theme.Live;
                testOut.Text = "Works. Websites will see " + ip;
            }
            catch (Exception ex)
            {
                testOut.ForeColor = Theme.Ketchup;
                testOut.Text = "Didn't work: " + (ex.InnerException?.Message ?? ex.Message);
            }
            finally { test.Enabled = on.Checked; }
        };

        ok.Click += (_, _) =>
        {
            var p = Read();
            if (p.Enabled && Problem(p) is string bad)
            {
                MessageBox.Show(this, bad, "Proxy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Result = p;
            DialogResult = DialogResult.OK;
        };

        Controls.AddRange(new Control[] { on, state, typeLbl, type, hostLbl, host, portLbl, port, test, testOut, note, ok, cancel });
        ActiveControl = on;
        CancelButton = cancel;
    }
}

/// <summary>
/// A tiny local proxy for --selftest only: answers every page with a fixed one, so a test can prove the
/// browser really went through the proxy without touching the internet.
/// </summary>
sealed class FakeProxy : IDisposable
{
    readonly TcpListener listener;
    public int Port { get; }
    public readonly List<string> Requests = new();
    public const string FakeIp = "203.0.113.7";

    public FakeProxy(int port = 0)
    {
        listener = new TcpListener(IPAddress.Loopback, port);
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
                string line = sb.ToString().Split("\r\n")[0];
                lock (Requests) Requests.Add(line);
                string body = line.Contains("ipify") ? FakeIp
                    : "<html><head><title>PROXY-OK</title></head><body>Served by the TommyFries test proxy</body></html>";
                string status = line.StartsWith("CONNECT") ? "403 Forbidden" : "200 OK";
                if (line.StartsWith("CONNECT")) body = "";
                var bytes = Encoding.UTF8.GetBytes(body);
                var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
                await st.WriteAsync(head);
                await st.WriteAsync(bytes);
            }
            catch { }
        }
    }

    public bool Saw(string text) { lock (Requests) return Requests.Any(r => r.Contains(text)); }

    public void Dispose() { try { listener.Stop(); } catch { } }
}
