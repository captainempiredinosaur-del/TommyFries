namespace TommyFries;

/// <summary>
/// Domain-level ad / tracker / popunder blocking. A request is blocked when its host, or any parent
/// domain of it, is on the list ("ads.example.com" is caught by "example.com"). Users can add more in
/// data\blocklist.txt (plain domains or hosts-file lines).
/// </summary>
static class AdBlock
{
    static readonly HashSet<string> Domains = new(StringComparer.OrdinalIgnoreCase);

    static readonly string[] BuiltIn =
    {
        // Google ad serving and measurement (google.com, gstatic, recaptcha and youtube are NOT listed)
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com",
        "googletagservices.com", "googletagmanager.com", "google-analytics.com", "2mdn.net",
        "app-measurement.com", "admob.com",
        // big exchanges and SSPs
        "amazon-adsystem.com", "assoc-amazon.com", "adnxs.com", "adnxs-simple.com", "pubmatic.com",
        "rubiconproject.com", "openx.net", "casalemedia.com", "indexww.com", "criteo.com", "criteo.net",
        "adform.net", "adsrvr.org", "smartadserver.com", "yieldmo.com", "sharethrough.com",
        "triplelift.com", "3lift.com", "teads.tv", "media.net", "contextweb.com", "sovrn.com", "lijit.com",
        "gumgum.com", "bidswitch.net", "33across.com", "districtm.io", "emxdgt.com", "rhythmone.com",
        "spotxchange.com", "springserve.com", "stickyadstv.com", "undertone.com", "kargo.com",
        "serving-sys.com", "flashtalking.com", "advertising.com", "adtechus.com", "zedo.com",
        "infolinks.com", "vibrantmedia.com", "buysellads.com", "carbonads.com", "carbonads.net",
        "ads.yahoo.com", "ads.yap.yahoo.com", "analytics.yahoo.com", "bat.bing.com",
        "an.facebook.com", "pixel.facebook.com", "ads-twitter.com", "static.ads-twitter.com",
        "ads.linkedin.com", "ads.pinterest.com", "ads.tiktok.com", "analytics.tiktok.com",
        "an.yandex.ru", "mc.yandex.ru", "ad.mail.ru",
        // "recommended for you" content-ad widgets
        "taboola.com", "outbrain.com", "outbrainimg.com", "revcontent.com", "mgid.com", "zergnet.com",
        "zemanta.com", "nativo.com", "adskeeper.com", "adskeeper.co.uk",
        // site-wide ad managers
        "ezoic.net", "ezojs.com", "adthrive.com", "cafemedia.com", "mediavine.com",
        // verification / data brokers / trackers
        "moatads.com", "doubleverify.com", "adsafeprotected.com", "scorecardresearch.com",
        "quantserve.com", "quantcount.com", "hotjar.com", "mouseflow.com", "crazyegg.com", "clarity.ms",
        "bluekai.com", "krxd.net", "rlcdn.com", "agkn.com", "mathtag.com", "tapad.com", "adroll.com",
        "eyeota.net",
        // mobile / in-app ad networks
        "inmobi.com", "applovin.com", "unityads.unity3d.com", "vungle.com", "chartboost.com",
        "adcolony.com", "mopub.com",
        // popunder, redirect and push-spam networks
        "popads.net", "popcash.net", "propellerads.com", "propellerclick.com", "onclickads.net",
        "onclkds.com", "adsterra.com", "adsterratech.com", "highperformanceformat.com",
        "profitabledisplaynetwork.com", "exoclick.com", "exosrv.com", "realsrv.com", "magsrv.com",
        "juicyads.com", "trafficjunky.net", "trafficjunky.com", "trafficstars.com", "tsyndicate.com",
        "hilltopads.net", "clickadu.com", "adcash.com", "admaven.com", "ad-maven.com", "monetag.com",
        "richads.com", "galaksion.com", "evadav.com", "zeropark.com", "popmyads.com", "clickaine.com",
        "a-ads.com", "coinzilla.com", "bitmedia.io",
    };

    /// <summary>Hides the empty boxes ads leave behind. Only specific ad selectors, nothing generic.</summary>
    public const string CosmeticScript = """
        (() => {
          const css = `
            ins.adsbygoogle, .adsbygoogle, [id^="google_ads_iframe"], [id^="div-gpt-ad"],
            iframe[src*="doubleclick.net"], iframe[src*="googlesyndication"], iframe[id^="google_ads"],
            [id^="taboola-"], .trc_related_container, .OUTBRAIN, amp-ad, amp-embed[type="taboola"],
            #carbonads, [id^="mgid_"], [id^="ezoic-pub-ad"], .ezoic-ad, [class^="adthrive"], .adthrive-ad,
            [data-ad-slot], [data-ad-unit], [data-google-query-id]
            { display: none !important; }`;
          const add = () => {
            if (document.getElementById('__tommyfries_ab')) return;
            const root = document.head || document.documentElement;
            if (!root) return;
            const s = document.createElement('style');
            s.id = '__tommyfries_ab';
            s.textContent = css;
            root.appendChild(s);
          };
          add();
          document.addEventListener('readystatechange', add);
          document.addEventListener('DOMContentLoaded', add);
        })();
        """;

    public static int Count => Domains.Count;

    public static void Load(string dataDir)
    {
        Domains.Clear();
        foreach (var d in BuiltIn) Domains.Add(d);

        string user = Path.Combine(dataDir, "blocklist.txt");
        try
        {
            if (!File.Exists(user))
            {
                File.WriteAllText(user,
                    "# TommyFries extra blocklist. One domain per line (subdomains are included).\n" +
                    "# Hosts-file lines like \"0.0.0.0 ads.example.com\" also work. Lines starting with # are ignored.\n" +
                    "# Restart TommyFries after editing.\n");
                return;
            }
            foreach (var raw in File.ReadLines(user))
            {
                var line = raw.Trim();
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line[..hash].Trim();
                if (line.Length == 0) continue;
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var host = parts.Length >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1") ? parts[1] : parts[0];
                if (host is "localhost" or "0.0.0.0" or "127.0.0.1" || !host.Contains('.')) continue;
                Domains.Add(host.TrimStart('.', '*'));
            }
        }
        catch { }
    }

    public static bool IsBlocked(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return false;
        string h = u.Host;
        while (true)
        {
            if (Domains.Contains(h)) return true;
            int i = h.IndexOf('.');
            if (i < 0) return false;
            h = h[(i + 1)..];
            if (h.IndexOf('.') < 0) return false; // never match a bare TLD
        }
    }
}
