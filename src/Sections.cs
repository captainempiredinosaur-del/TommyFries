using System.Text.RegularExpressions;

namespace TommyFries;

/// <summary>A sidebar section (Accounts, Email, or one you made) and the one-click sites offered when adding to it.</summary>
sealed record Section(string Id, string Title, string AddLabel, string Hint, (string Name, string Url)[] Presets)
{
    public static readonly Section[] BuiltIn =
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
                ("TikTok (sign up)", "https://www.tiktok.com/"),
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
                ("Drifturr Mail", "https://drifturrmail.com/"),
            }),
    };

    /// <summary>
    /// Sign-up templates: the account's home stays the site itself, but its first page is the sign-up form.
    /// The chip says "(sign up)"; the account is just named after the site.
    /// </summary>
    public static readonly Dictionary<string, string> SignupStart = new()
    {
        ["https://www.tiktok.com/"] = "https://www.tiktok.com/signup",
    };

    public static string PresetAccountName(string chip) => chip.Replace(" (sign up)", "");

    /// <summary>Every section in sidebar order. Set by <see cref="Load"/> from the saved list.</summary>
    public static Section[] All { get; private set; } = BuiltIn;

    static readonly (string Name, string Url)[] AllPresets = BuiltIn.SelectMany(s => s.Presets).ToArray();

    public bool IsCustom => BuiltIn.All(b => b.Id != Id);
    /// <summary>Header text, e.g. "ACCOUNTS" or "ART".</summary>
    public string Display => Title.ToUpperInvariant();
    /// <summary>Name for menus, e.g. "Accounts" or "Art".</summary>
    public string Name => IsCustom ? Title : char.ToUpper(Title[0]) + Title[1..].ToLowerInvariant();

    public static void Load(IEnumerable<SectionInfo> order)
    {
        var list = new List<Section>();
        foreach (var si in order)
        {
            var b = BuiltIn.FirstOrDefault(x => x.Id == si.Id);
            var sec = b ?? Custom(si);
            if (list.All(x => x.Id != sec.Id)) list.Add(sec);
        }
        foreach (var b in BuiltIn) if (list.All(x => x.Id != b.Id)) list.Add(b);
        All = list.ToArray();
    }

    public static Section Custom(SectionInfo si) => new(si.Id, si.Title, "Add to " + si.Title,
        "Drag accounts here from other sections,\nor add a new one. Any site works.", AllPresets);

    /// <summary>The section an account shows in. Unknown ids fall back to ACCOUNTS, so nothing ever disappears.</summary>
    public static Section Get(string id) => All.FirstOrDefault(s => s.Id == id) ?? BuiltIn[0];

    static readonly HashSet<string> MailSites = new(BuiltIn[1].Presets.Select(p => SiteOf(p.Url)));
    static string SiteOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u)
        ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host) : url;

    /// <summary>Inboxes keep their unread count and address wherever you sort them.</summary>
    public static bool IsMail(Account a) => a.Group == "email" || MailSites.Contains(a.Site);
}

/// <summary>Sidebar rows that are not accounts.</summary>
sealed record HeaderRow(Section Section);
sealed record HintRow(Section Section);
sealed record NewSectionRow;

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
