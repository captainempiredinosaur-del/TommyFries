namespace TommyFries;

/// <summary>Self-test for 1.5.1: the TikTok sign-up account template.</summary>
sealed partial class MainForm
{
    async Task SelfTest16(List<string> log)
    {
        void Check(bool ok, string pass, string fail) => log.Add(ok ? "PASS " + pass : "FAIL " + fail);
        int before = store.Data.Accounts.Count;
        try
        {
            var acc = Section.Get("accounts");
            Check(acc.Presets.Any(p => p.Name == "TikTok (sign up)"), "ACCOUNTS offers the TikTok (sign up) template", "no TikTok preset in ACCOUNTS");
            var mine = AddSection("Socials");
            Check(mine.Presets.Any(p => p.Name == "TikTok (sign up)"), "your own sections offer it too", "no TikTok preset in a custom section");

            static Button Chip(Control root, string text) =>
                root.Controls.OfType<Control>().SelectMany(c => c.Controls.OfType<Button>().Append(c as Button)).OfType<Button>().First(b => b.Text == text);

            foreach (var sec in new[] { acc, mine })
            {
                using var shotDlg = new AddAccountDialog(sec, store.Data.Accounts) { StartPosition = FormStartPosition.Manual };
                shotDlg.Show(this);
                await Task.Delay(500);
                Chip(shotDlg, "TikTok (sign up)").PerformClick();
                await Task.Delay(200);
                using var bmp = new Bitmap(shotDlg.Width, shotDlg.Height);
                shotDlg.DrawToBitmap(bmp, new Rectangle(Point.Empty, shotDlg.Size));
                bmp.Save(Path.Combine(dataDir, $"add-{sec.Id}.png"));
                var chip = Chip(shotDlg, "TikTok (sign up)");
                var flow = chip.Parent!;
                Check(chip.Bottom <= flow.ClientSize.Height && chip.Right <= flow.ClientSize.Width,
                    $"TikTok chip fits in the {sec.Name} add window", $"chip {chip.Bounds} outside {flow.ClientSize} in {sec.Name}");
                shotDlg.Close();
            }

            using var dlg = new AddAccountDialog(acc, store.Data.Accounts) { StartPosition = FormStartPosition.Manual };
            dlg.Show(this);
            await Task.Delay(300);
            Chip(dlg, "TikTok (sign up)").PerformClick();
            Check(dlg.AccountName == "TikTok" && dlg.Url == "https://www.tiktok.com/" && dlg.StartUrl == "https://www.tiktok.com/signup",
                "picking it names the account TikTok, home tiktok.com, first page the sign-up form",
                $"name {dlg.AccountName}, url {dlg.Url}, start {dlg.StartUrl}");
            var urlBox = dlg.Controls.OfType<TextBox>().First(t => t.Text == "https://www.tiktok.com/");
            urlBox.Text = "https://www.tiktok.com/@someone";
            Check(dlg.StartUrl == null, "typing a different address drops the sign-up start page", "start still " + dlg.StartUrl);
            urlBox.Text = "https://www.tiktok.com/";
            string? start = dlg.StartUrl;
            dlg.Close();

            var a = CreateAccount(acc, "TikTok", "https://www.tiktok.com/", start);
            var s = sessions[a.Id];
            string? firstNav = null;
            await s.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Check(s.Profile == a.Id && s.Core.Profile.ProfileName == a.Id, "the TikTok account gets its own sealed profile", "profile " + s.Profile);
            try { await s.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(45)); } catch (TimeoutException) { }
            firstNav = s.Core.Source;
            Check(a.HomeUrl == "https://www.tiktok.com/" && firstNav.Contains("tiktok.com"),
                $"it opens TikTok's sign-up page ({firstNav})", $"opened {firstNav}, home {a.HomeUrl}");
            Check(firstNav.Contains("signup") || firstNav.Contains("login"), "first page is the sign-up form, not the feed", "first page: " + firstNav);

            using (var dlg2 = new AddAccountDialog(acc, store.Data.Accounts))
            {
                dlg2.Show(this);
                Chip(dlg2, "TikTok (sign up)").PerformClick();
                Check(dlg2.AccountName == "TikTok 2", "a second one is named TikTok 2", "second name: " + dlg2.AccountName);
                dlg2.Close();
            }

            store.Save();
            string json = File.ReadAllText(Path.Combine(dataDir, "accounts.json"));
            Check(store.Data.Accounts.Count == before + 1 && json.Contains("https://www.tiktok.com/"), "saved, and no account lost", "count " + store.Data.Accounts.Count);
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}
