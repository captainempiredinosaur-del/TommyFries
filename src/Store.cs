using System.Text.Json;
using System.Text.Json.Serialization;

namespace TommyFries;

public sealed class Account
{
    public string Id { get; set; } = "";          // also the WebView2 profile name (own cookie jar)
    public string Name { get; set; } = "";
    public string HomeUrl { get; set; } = "";
    public string? LastUrl { get; set; }
    public string Color { get; set; } = "#F5B82E";
    public bool NeverLogOut { get; set; } = true;  // turn "until browser closes" logins into lasting ones
    public string Group { get; set; } = "accounts"; // sidebar section: "accounts" or "email"
    public bool KeepAwake { get; set; }             // never sleep (live unread counts)
    public bool BlockAds { get; set; } = true;      // per-account ad/popup blocking switch
    public int Unread { get; set; }                 // last unread count read from the page title
    public string? Detected { get; set; }           // e.g. the Gmail address read from the title

    [JsonIgnore]
    public string Site => Uri.TryCreate(HomeUrl, UriKind.Absolute, out var u)
        ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host)
        : HomeUrl;
}

/// <summary>A sidebar section as saved: built-ins ("accounts", "email") and your own, in sidebar order.</summary>
public sealed class SectionInfo
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
}

public sealed class AppData
{
    public List<SectionInfo> Sections { get; set; } = new();
    public List<Account> Accounts { get; set; } = new();
    public string? LastAccountId { get; set; }
    public int IdleUnloadSeconds { get; set; } = 20;   // 0 = never unload hidden accounts
    public bool StrictTrackers { get; set; }
    public bool BlockAds { get; set; } = true;
    public List<string> Collapsed { get; set; } = new();
    public string SearchUrl { get; set; } = "https://duckduckgo.com/?q=";
    public int[]? Window { get; set; }
    public ProxyInfo Proxy { get; set; } = new();
    public WarrantData Warrant { get; set; } = new();
    public McpSettings Mcp { get; set; } = new();
    public ClawData Claw { get; set; } = new();
}

/// <summary>Mail Claw: remembered addresses and view state. It never stores email text and never changes accounts.</summary>
public sealed class ClawData
{
    public Dictionary<string, string> Addresses { get; set; } = new();   // account id -> email address seen in its inbox
    public List<string> Collapsed { get; set; } = new();
    public string Search { get; set; } = "";
}

/// <summary>AI control over MCP: off until the user turns it on, and only for the accounts they tick.</summary>
public sealed class McpSettings
{
    public bool Enabled { get; set; }
    public List<string> Allowed { get; set; } = new() { "search-warrant" };   // account ids, or "search-warrant"
}

/// <summary>One proxy for the whole browser (the engine takes it at start-up).</summary>
public sealed class ProxyInfo
{
    public bool Enabled { get; set; }
    public string Type { get; set; } = "http";      // http, https, socks5, socks4
    public string Host { get; set; } = "";
    public int Port { get; set; } = 8080;

    public static readonly string[] Types = { "http", "https", "socks5", "socks4" };

    /// <summary>Host names and IP addresses only: nothing that could smuggle extra engine switches in.</summary>
    public static bool ValidHost(string h) =>
        h.Length is > 0 and < 254 && h.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '[' or ']');

    [JsonIgnore] public bool Usable => Enabled && Types.Contains(Type) && ValidHost(Host) && Port is > 0 and < 65536;
    [JsonIgnore] public string Address => $"{Type}://{Host}:{Port}";

    /// <summary>Engine switches: route everything through the proxy, and stop WebRTC from going around it.</summary>
    public string BrowserArgs() => Usable
        ? $"--proxy-server={Address} --force-webrtc-ip-handling-policy=disable_non_proxied_udp"
        : "";
}

/// <summary>Search Warrant: one sealed cookie jar shared by all of its tabs.</summary>
public sealed class WarrantData
{
    public List<Account> Tabs { get; set; } = new();
    public string? ActiveTabId { get; set; }
}

public sealed class Store
{
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };
    readonly string path;
    public AppData Data { get; }

    public Store(string dir, bool selftest)
    {
        Directory.CreateDirectory(dir);
        path = Path.Combine(dir, "accounts.json");
        AppData? d = null;
        if (File.Exists(path))
        {
            try { d = JsonSerializer.Deserialize<AppData>(File.ReadAllText(path)); } catch { }
        }
        Data = d ?? Defaults(selftest);
        bool changed = NormalizeSections(Data);
        Section.Load(Data.Sections);
        if (d == null || changed) Save();
    }

    static AppData Defaults(bool selftest) => selftest
        ? new AppData
        {
            Accounts =
            {
                new Account { Id = "test-a", Name = "Test A", HomeUrl = "https://example.com/" },
                new Account { Id = "test-b", Name = "Test B", HomeUrl = "https://example.com/" },
            }
        }
        : new AppData
        {
            Accounts =
            {
                new Account { Id = "uttp", Name = "UTTP Forum", HomeUrl = "https://www.uttpforum.st/", Color = "#D7372F" },
                new Account { Id = "deviantart", Name = "DeviantArt", HomeUrl = "https://www.deviantart.com/", Color = "#05CC47" },
            }
        };

    /// <summary>
    /// Upgrade older files: make sure both built-in sections are listed (in their old order) and drop
    /// empty or duplicate entries. Accounts are never touched here: one whose section is missing is just
    /// shown under ACCOUNTS until it is moved.
    /// </summary>
    static bool NormalizeSections(AppData d)
    {
        int before = d.Sections.Count;
        var seen = new HashSet<string>();
        d.Sections.RemoveAll(si => string.IsNullOrWhiteSpace(si.Id) || !seen.Add(si.Id));
        bool changed = d.Sections.Count != before;
        foreach (var (id, i) in new[] { ("accounts", 0), ("email", 1) })
            if (!d.Sections.Any(si => si.Id == id))
            {
                d.Sections.Insert(Math.Min(i, d.Sections.Count), new SectionInfo { Id = id });
                changed = true;
            }
        foreach (var si in d.Sections.Where(si => si.Title.Length == 0 && si.Id is not ("accounts" or "email")))
            si.Title = "Section";
        return changed;
    }

    public static string NewSectionId()
    {
        const string c = "abcdefghijkmnpqrstuvwxyz23456789";
        return "sec-" + string.Concat(Enumerable.Range(0, 6).Select(_ => c[Random.Shared.Next(c.Length)]));
    }

    public void Save()
    {
        try
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Opt));
            File.Move(tmp, path, true);
        }
        catch { }
    }

    public static string NewId()
    {
        const string c = "abcdefghijkmnpqrstuvwxyz23456789";
        return "acct-" + string.Concat(Enumerable.Range(0, 6).Select(_ => c[Random.Shared.Next(c.Length)]));
    }

    public static string NormalizeUrl(string t)
    {
        t = t.Trim();
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https")) return u.ToString();
        return "https://" + t;
    }
}
