namespace TommyFries;

/// <summary>Self-test for 1.6.1: the Drifturr Mail email template.</summary>
sealed partial class MainForm
{
    async Task SelfTest18(List<string> log)
    {
        void Check(bool ok, string pass, string fail) => log.Add(ok ? "PASS " + pass : "FAIL " + fail);
        const string Chip = "Drifturr Mail", Home = "https://drifturrmail.com/";
        int before = store.Data.Accounts.Count;
        try
        {
            var email = Section.Get("email");
            Check(email.Presets.Any(p => p.Name == Chip && p.Url == Home), "EMAIL offers the Drifturr Mail template", "no Drifturr preset in EMAIL");
            var mine = AddSection("Mail stash");
            Check(mine.Presets.Any(p => p.Name == Chip), "your own sections offer it too", "no Drifturr preset in a custom section");

            static Button FindChip(Control root, string text) =>
                root.Controls.OfType<Control>().SelectMany(c => c.Controls.OfType<Button>().Append(c as Button)).OfType<Button>().First(b => b.Text == text);

            foreach (var sec in new[] { email, mine })
            {
                using var shotDlg = new AddAccountDialog(sec, store.Data.Accounts) { StartPosition = FormStartPosition.Manual };
                shotDlg.Show(this);
                await Task.Delay(500);
                FindChip(shotDlg, Chip).PerformClick();
                await Task.Delay(200);
                using var bmp = new Bitmap(shotDlg.Width, shotDlg.Height);
                shotDlg.DrawToBitmap(bmp, new Rectangle(Point.Empty, shotDlg.Size));
                bmp.Save(Path.Combine(dataDir, $"add-{sec.Id}.png"));
                var chip = FindChip(shotDlg, Chip);
                var flow = chip.Parent!;
                bool allFit = flow.Controls.OfType<Button>().All(b => b.Bottom <= flow.ClientSize.Height && b.Right <= flow.ClientSize.Width);
                Check(allFit, $"every chip still fits in the {sec.Name} add window", $"chip {chip.Bounds} outside {flow.ClientSize} in {sec.Name}");
                shotDlg.Close();
            }

            using (var dlg = new AddAccountDialog(email, store.Data.Accounts) { StartPosition = FormStartPosition.Manual })
            {
                dlg.Show(this);
                await Task.Delay(300);
                FindChip(dlg, Chip).PerformClick();
                Check(dlg.AccountName == "Drifturr Mail" && dlg.Url == Home && dlg.StartUrl == null,
                    "picking it names the account Drifturr Mail at drifturrmail.com", $"name {dlg.AccountName}, url {dlg.Url}, start {dlg.StartUrl}");
                dlg.Close();
            }

            var a = CreateAccount(email, "Drifturr Mail", Home, null);
            Check(Section.IsMail(a) && a.Site == "drifturrmail.com", "it counts as an inbox (unread badge, address line)", $"IsMail {Section.IsMail(a)}, site {a.Site}");
            var s = sessions[a.Id];
            await s.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Check(s.Core.Profile.ProfileName == a.Id, "it gets its own sealed profile", "profile " + s.Core.Profile.ProfileName);
            try { await s.FirstLoad.Task.WaitAsync(TimeSpan.FromSeconds(45)); } catch (TimeoutException) { }
            string form = "";
            for (int i = 0; i < 40; i++)
            {
                form = System.Text.Json.JsonSerializer.Deserialize<string>(await s.Core.ExecuteScriptAsync(
                    "[!!document.querySelector('input[type=password]'), [...document.querySelectorAll('button')].some(b => /sign in/i.test(b.textContent)), document.title].join('|')")) ?? "";
                if (form.StartsWith("true|true")) break;
                await Task.Delay(500);
            }
            Check(s.Core.Source.StartsWith(Home) && form.StartsWith("true|true"),
                $"the real site loads with its sign-in form, not broken by the ad blocker ({form})", $"source {s.Core.Source}, form {form}");
            try
            {
                using var ms = new MemoryStream();
                await s.Core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, ms);
                File.WriteAllBytes(Path.Combine(dataDir, "drifturr.png"), ms.ToArray());
            }
            catch { }

            var (n, addr) = MailTitle.Parse("Inbox (3) - you@dmail.gg - Drifturr Mail");
            Check(n == 3 && addr == "you@dmail.gg", "a title like \"Inbox (3) - you@dmail.gg\" gives the unread badge and address", $"parsed {n} / {addr}");

            a.Group = "accounts";
            Check(Section.IsMail(a), "it stays an inbox if you drag it to another section", "lost inbox status after moving");
            a.Group = "email";
            Check(ClawFull.Contains(a) && !ClawOthers.Contains(a), "Mail Claw gives it a full inbox card", "not a full card in Mail Claw");

            using (var dlg2 = new AddAccountDialog(email, store.Data.Accounts))
            {
                dlg2.Show(this);
                FindChip(dlg2, Chip).PerformClick();
                Check(dlg2.AccountName == "Drifturr Mail 2", "a second one is named Drifturr Mail 2", "second name: " + dlg2.AccountName);
                dlg2.Close();
            }

            store.Save();
            string json = File.ReadAllText(Path.Combine(dataDir, "accounts.json"));
            Check(store.Data.Accounts.Count == before + 1 && json.Contains(Home), "saved, and no account lost", "count " + store.Data.Accounts.Count);
        }
        catch (Exception ex) { log.Add("FAIL exception: " + ex); }
        File.WriteAllLines(outFile!, log);
        Close();
    }
}
