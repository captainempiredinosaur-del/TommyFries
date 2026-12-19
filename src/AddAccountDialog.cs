namespace TommyFries;

sealed class AddAccountDialog : DarkDialog
{
    readonly TextBox name, url;
    readonly List<Account> existing;
    readonly List<Button> chips = new();

    public string AccountName => name.Text.Trim();
    public string Url => Store.NormalizeUrl(url.Text);

    /// <summary>First page to open (a sign-up form) when a sign-up template was picked and its address kept.</summary>
    public string? StartUrl => pickedUrl != null && url.Text == pickedUrl && Section.SignupStart.TryGetValue(pickedUrl, out var s) ? s : null;
    string? pickedUrl;

    public AddAccountDialog(Section section, List<Account> existing) : base(section.AddLabel)
    {
        this.existing = existing;
        float k = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * k);
        int ex = section.Presets.Length > 8 ? S(38) : 0;   // your own sections offer every preset
        ClientSize = new Size(S(470), S(318) + ex);

        var head = new Label
        {
            Text = section.Hint,
            ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(12)),
        };

        var flow = new FlowLayoutPanel { Location = new Point(S(12), S(56)), Size = new Size(S(450), S(76) + ex), BackColor = Theme.Side };
        var chipFont = new Font("Segoe UI", 9f);
        foreach (var p in section.Presets)
        {
            var b = Ui.FlatButton(p.Name, Theme.Text, Theme.Field, chipFont);
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(S(6), S(2), S(6), S(2));
            b.Margin = new Padding(S(4));
            b.Click += (_, _) => Pick(b, p.Name, p.Url);
            chips.Add(b);
            flow.Controls.Add(b);
        }

        var nl = new Label { Text = "Name", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(140) + ex) };
        name = Ui.Field(new Font("Segoe UI", 10f));
        name.SetBounds(S(16), S(162) + ex, S(438), S(28));

        var ul = new Label { Text = "Site address", ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(16), S(200) + ex) };
        url = Ui.Field(new Font("Segoe UI", 10f));
        url.SetBounds(S(16), S(222) + ex, S(438), S(28));

        var ok = Ui.FlatButton(section.IsCustom ? "Add account" : section.AddLabel, Color.Black, Theme.Fry, new Font("Segoe UI Semibold", 9.5f));
        ok.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 205, 90);
        ok.SetBounds(S(256), S(270) + ex, S(110), S(34));
        ok.Click += (_, _) =>
        {
            if (url.Text.Trim().Length == 0) { url.Focus(); return; }
            if (name.Text.Trim().Length == 0) name.Text = Url;
            DialogResult = DialogResult.OK;
        };
        var cancel = Ui.FlatButton("Cancel", Theme.Text, Theme.Field, new Font("Segoe UI", 9.5f));
        cancel.SetBounds(S(372), S(270) + ex, S(82), S(34));
        cancel.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { head, flow, nl, name, ul, url, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;
    }

    void Pick(Button chip, string presetName, string presetUrl)
    {
        foreach (var c in chips) { c.BackColor = Theme.Field; c.ForeColor = Theme.Text; }
        chip.BackColor = Theme.Fry;
        chip.ForeColor = Color.Black;
        url.Text = presetUrl;
        pickedUrl = presetUrl;

        string site = new Uri(presetUrl).Host.Replace("www.", "");
        int n = existing.Count(a => a.Site == site);
        string baseName = Section.PresetAccountName(presetName);
        name.Text = n == 0 ? baseName : $"{baseName} {n + 1}";
        name.Focus();
        name.SelectAll();
    }
}
