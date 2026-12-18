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

public sealed class AppData
{
    public List<Account> Accounts { get; set; } = new();
    public string? LastAccountId { get; set; }
    public int IdleUnloadSeconds { get; set; } = 20;   // 0 = never unload hidden accounts
    public bool StrictTrackers { get; set; }
    public bool BlockAds { get; set; } = true;
    public List<string> Collapsed { get; set; } = new();
    public string SearchUrl { get; set; } = "https://duckduckgo.com/?q=";
    public int[]? Window { get; set; }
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
        if (d == null) Save();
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
