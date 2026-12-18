using System.Text.RegularExpressions;

namespace TommyFries;

/// <summary>A sidebar section (Accounts, Email) and the one-click sites offered when adding to it.</summary>
sealed record Section(string Id, string Title, string AddLabel, string Hint, (string Name, string Url)[] Presets)
{
    public static readonly Section[] All =
    {
        new("accounts", "ACCOUNTS", "Add account",
            "Every account gets its own sealed cookie jar.\nAdd the same site as many times as you like.",
            new[]
            {
                ("X / Twitter", "https://x.com/"),
                ("DeviantArt", "https://www.deviantart.com/"),
                ("UTTP Forum", "https://www.uttpforum.st/"),
                ("YouTube", "https://www.youtube.com/"),
                ("Discord", "https://discord.com/app"),
                ("Reddit", "https://www.reddit.com/"),
                ("Twitch", "https://www.twitch.tv/"),
            }),
        new("email", "EMAIL", "Add email",
            "Each inbox is sealed off from the others,\nso you can keep as many Gmail or Yahoo logins as you need.",
            new[]
            {
                ("Gmail", "https://mail.google.com/"),
                ("Yahoo Mail", "https://mail.yahoo.com/"),
                ("GuerrillaMail", "https://www.guerrillamail.com/"),
                ("Outlook", "https://outlook.live.com/mail/"),
                ("Proton Mail", "https://mail.proton.me/"),
            }),
    };

    public static Section Get(string id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];
}

/// <summary>Sidebar rows that are not accounts.</summary>
sealed record HeaderRow(Section Section);
sealed record HintRow(Section Section);

static class MailTitle
{
    static readonly Regex Count = new(@"\((\d[\d,.]*)\s*(?:unread|new)?\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Address = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

    /// <summary>
    /// Reads an inbox page title such as "Inbox (3) - me@gmail.com - Gmail" or "(12 unread) - Yahoo Mail".
    /// unread is null when the title says nothing about the inbox (e.g. a single open email).
    /// </summary>
    public static (int? unread, string? address) Parse(string title)
    {
        int? unread = null;
        var m = Count.Match(title);
        if (m.Success && int.TryParse(m.Groups[1].Value.Replace(",", "").Replace(".", ""), out int n)) unread = n;
        else if (title.StartsWith("Inbox", StringComparison.OrdinalIgnoreCase)) unread = 0;
        var a = Address.Match(title);
        return (unread, a.Success ? a.Value : null);
    }
}
