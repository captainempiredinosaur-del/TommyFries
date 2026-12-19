namespace TommyFries;

/// <summary>⚙ → AI control (MCP): the on/off switch, which accounts AI may use, and how to connect an AI app.</summary>
sealed class McpDialog : DarkDialog
{
    public bool On { get; private set; }
    public List<string> Allowed { get; } = new();

    public McpDialog(McpSettings now, IReadOnlyList<(string id, string label)> choices, string exe, string? dataArg) : base("AI control (MCP)")
    {
        float k = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * k);
        ClientSize = new Size(S(520), S(560));
        var small = new Font("Segoe UI", 8.5f);
        var mono = new Font("Consolas", 8.5f);

        var on = new CheckBox
        {
            Text = "Let AI apps (Claude Code, Claude Desktop…) control TommyFries", Checked = now.Enabled,
            AutoSize = true, Location = new Point(S(16), S(16)), ForeColor = Theme.Text,
        };
        var pick = new Label { Text = "Accounts AI can see and use (the rest stay invisible to it):", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(50)) };
        var list = new CheckedListBox
        {
            BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, CheckOnClick = true,
            Font = new Font("Segoe UI", 9.5f), IntegralHeight = false,
        };
        list.SetBounds(S(16), S(72), S(488), S(170));
        foreach (var (id, label) in choices) list.Items.Add(label, now.Allowed.Contains(id));

        var all = Ui.FlatButton("Tick all", Theme.Text, Theme.Field, small);
        all.SetBounds(S(16), S(248), S(80), S(26));
        var none = Ui.FlatButton("Untick all", Theme.Text, Theme.Field, small);
        none.SetBounds(S(102), S(248), S(80), S(26));
        all.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
        none.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };

        var safety = new Label
        {
            Text = "• Everything the AI does happens on screen, and the footer shows its last action.\n" +
                   "• It can read pages, click, type, scroll and take screenshots in ticked accounts.\n" +
                   "• It can never type into password or payment fields, or see what's in them.\n" +
                   "• It can't run its own code in your pages. Only apps you run as this Windows\n" +
                   "  user can connect; nothing is opened to the network.",
            ForeColor = Theme.Sub, AutoSize = false, Location = new Point(S(16), S(284)), Size = new Size(S(488), S(84)), Font = small,
        };

        string args = dataArg == null ? "--mcp" : $"--mcp \"{dataArg}\"";
        string cli = $"claude mcp add tommyfries -- \"{exe}\" {args}";
        string desktopArgs = dataArg == null ? "[\"--mcp\"]" : $"[\"--mcp\", \"{Json(dataArg)}\"]";
        string desktop = "{\n  \"mcpServers\": {\n    \"tommyfries\": {\n      \"command\": \"" + Json(exe) + "\",\n      \"args\": " + desktopArgs + "\n    }\n  }\n}";

        var cliLbl = new Label { Text = "Connect Claude Code (run once in a terminal):", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(378)) };
        var cliBox = new TextBox
        {
            Text = cli, ReadOnly = true, BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = mono,
        };
        cliBox.SetBounds(S(16), S(400), S(400), S(26));
        var copyCli = Ui.FlatButton("Copy", Theme.Text, Theme.Field, small);
        copyCli.SetBounds(S(424), S(400), S(80), S(26));
        copyCli.Click += (_, _) => { Clipboard.SetText(cli); copyCli.Text = "Copied"; };

        var deskLbl = new Label { Text = "Claude Desktop: add this to claude_desktop_config.json", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(438)) };
        var copyDesk = Ui.FlatButton("Copy config", Theme.Text, Theme.Field, small);
        copyDesk.SetBounds(S(424), S(434), S(80), S(26));
        copyDesk.Click += (_, _) => { Clipboard.SetText(desktop); copyDesk.Text = "Copied"; };

        var ok = Ui.FlatButton("Save", Color.Black, Theme.Fry, new Font("Segoe UI Semibold", 9.5f));
        ok.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 205, 90);
        ok.SetBounds(S(322), S(512), S(88), S(32));
        var cancel = Ui.FlatButton("Cancel", Theme.Text, Theme.Field, new Font("Segoe UI", 9.5f));
        cancel.SetBounds(S(416), S(512), S(88), S(32));
        cancel.DialogResult = DialogResult.Cancel;

        ok.Click += (_, _) =>
        {
            On = on.Checked;
            for (int i = 0; i < choices.Count; i++) if (list.GetItemChecked(i)) Allowed.Add(choices[i].id);
            DialogResult = DialogResult.OK;
        };

        Controls.AddRange(new Control[] { on, pick, list, all, none, safety, cliLbl, cliBox, copyCli, deskLbl, copyDesk, ok, cancel });
        CancelButton = cancel;
        ActiveControl = on;
    }

    static string Json(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
