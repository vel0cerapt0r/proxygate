using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;

namespace ProxyGate.Core;

/// One proxy list source: URL, type of proxies in the list, optional HTTP credentials and refresh schedule.
public sealed class ProxySourceDef
{
    public string Name { get; set; } = "";
    public ProxyKind Kind { get; set; } = ProxyKind.Http;
    public string Url { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    /// 0 = refresh only manually; otherwise the list is reloaded every N minutes.
    public int RefreshMinutes { get; set; }
    public bool Enabled { get; set; } = true;
    /// UTC time (ISO 8601) of the last download attempt, successful or not.
    public string LastLoadedUtc { get; set; } = "";
    /// HTTP validators from the last successful download, used for conditional requests (HTTP 304).
    public string ETag { get; set; } = "";
    public string LastModified { get; set; } = "";

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? HostOf(Url) : Name.Trim();

    public static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    public ProxySourceDef Clone() => (ProxySourceDef)MemberwiseClone();
}

/// Controls whether downloading source lists is allowed to trigger a proxy scan.
public static class ProxyDownloadPolicy
{
    /// Manual downloads never scan proxies. Scheduled background downloads may do so only when
    /// both background network activity and the explicit auto-check option are enabled.
    public static bool ShouldAutoCheckNew(bool scheduled, bool allowBackgroundNetwork,
        bool autoCheckNew, int addedCount) =>
        scheduled && allowBackgroundNetwork && autoCheckNew && addedCount > 0;
}

public sealed record SourceFetchResult(ProxySourceDef Source, List<ProxyProfile> List, string Error,
    bool NotModified = false, string? ETag = null, string? LastModified = null);

/// Built-in public proxy list sources, parsing of legacy source lines ("kind|url") and schedule helpers.
public static class ProxySourceCatalog
{
    public sealed record BuiltInSource(string Name, ProxyKind Kind, string Url, int RefreshMinutes = 60);

    /// Free lists that are updated automatically. Each one is refreshed on its own schedule.
    /// The default refresh interval matches how often the provider updates the list.
    public static readonly BuiltInSource[] BuiltIns =
    {
        new("TheSpeedX HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/http.txt", 60),
        new("TheSpeedX SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/socks4.txt", 60),
        new("TheSpeedX SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/socks5.txt", 60),
        new("monosans HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/http.txt", 60),
        new("monosans SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/socks4.txt", 60),
        new("monosans SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/monosans/proxy-list/main/proxies/socks5.txt", 60),
        new("proxifly HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/proxifly/free-proxy-list/main/proxies/protocols/http/data.txt", 10),
        new("proxifly SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/proxifly/free-proxy-list/main/proxies/protocols/socks4/data.txt", 10),
        new("proxifly SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/proxifly/free-proxy-list/main/proxies/protocols/socks5/data.txt", 10),
        new("ProxyScrape HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/proxyscrape/free-proxy-list/main/proxies/protocols/http/data.txt", 10),
        new("ProxyScrape HTTPS", ProxyKind.Https, "https://raw.githubusercontent.com/proxyscrape/free-proxy-list/main/proxies/protocols/https/data.txt", 10),
        new("ProxyScrape SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/proxyscrape/free-proxy-list/main/proxies/protocols/socks4/data.txt", 10),
        new("ProxyScrape SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/proxyscrape/free-proxy-list/main/proxies/protocols/socks5/data.txt", 10),
        new("hproxy HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/hproxy-com/free-proxy-list/main/http.txt", 60),
        new("hproxy HTTPS", ProxyKind.Https, "https://raw.githubusercontent.com/hproxy-com/free-proxy-list/main/https.txt", 60),
        new("hproxy SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/hproxy-com/free-proxy-list/main/socks4.txt", 60),
        new("hproxy SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/hproxy-com/free-proxy-list/main/socks5.txt", 60),
        new("proxmint HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/proxmint/free-proxy-list/main/proxies/http.txt", 30),
        new("proxmint HTTPS", ProxyKind.Https, "https://raw.githubusercontent.com/proxmint/free-proxy-list/main/proxies/https.txt", 30),
        new("proxmint SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/proxmint/free-proxy-list/main/proxies/socks4.txt", 30),
        new("proxmint SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/proxmint/free-proxy-list/main/proxies/socks5.txt", 30),
        new("maximilianfeix HTTP", ProxyKind.Http, "https://raw.githubusercontent.com/maximilianfeix/free-proxy-list/main/http.txt", 60),
        new("maximilianfeix SOCKS4", ProxyKind.Socks4, "https://raw.githubusercontent.com/maximilianfeix/free-proxy-list/main/socks4.txt", 60),
        new("maximilianfeix SOCKS5", ProxyKind.Socks5, "https://raw.githubusercontent.com/maximilianfeix/free-proxy-list/main/socks5.txt", 60),
        // spys.one: the site's own text lists (the HTML pages are protected by a browser check and forbid scraping).
        new("spys.me HTTP", ProxyKind.Http, "https://spys.me/proxy.txt", 60),
        new("spys.me SOCKS5", ProxyKind.Socks5, "https://spys.me/socks.txt", 60),
    };

    public static readonly string[] Defaults = BuiltIns.Select(b => $"{Kinds.WireName(b.Kind)}|{b.Url}").ToArray();

    public static bool IsValidUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) &&
        (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) &&
        !string.IsNullOrEmpty(u.Host);

    /// Parses one legacy source line ("kind|url" or "url"). Returns null for comments and invalid lines.
    public static ProxySourceDef? FromLine(string? raw)
    {
        var line = (raw ?? "").Trim();
        if (line.Length == 0 || line.StartsWith('#')) return null;
        var kind = ProxyKind.Http;
        string url = line;
        int bar = line.IndexOf('|');
        if (bar > 0)
        {
            var k = line[..bar].Trim().ToLowerInvariant();
            var rest = line[(bar + 1)..].Trim();
            if (k is "http" or "https" or "socks4" or "socks5")
            {
                kind = k switch
                {
                    "https" => ProxyKind.Https,
                    "socks4" => ProxyKind.Socks4,
                    "socks5" => ProxyKind.Socks5,
                    _ => ProxyKind.Http,
                };
                url = rest;
            }
        }
        if (!IsValidUrl(url)) return null;
        return new ProxySourceDef { Name = ProxySourceDef.HostOf(url), Kind = kind, Url = url };
    }

    public static List<ProxySourceDef> FromLines(IEnumerable<string>? lines)
    {
        var res = new List<ProxySourceDef>();
        if (lines == null) return res;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var d = FromLine(line);
            if (d != null && seen.Add(Kinds.WireName(d.Kind) + "|" + d.Url)) res.Add(d);
        }
        return res;
    }

    public static List<ProxySourceDef> DefaultSources() =>
        BuiltIns.Select(b => new ProxySourceDef
        {
            Name = b.Name,
            Kind = b.Kind,
            Url = b.Url,
            RefreshMinutes = b.RefreshMinutes,
        }).ToList();

    /// Old settings kept sources as lines in ProxySources; move them into structured Sources once.
    /// Built-in lists get their name and refresh interval so they update themselves.
    public static AppSettings EnsureSources(AppSettings s)
    {
        s.Sources ??= new List<ProxySourceDef>();
        s.Sources.RemoveAll(x => x == null);
        if (s.Sources.Count == 0 && s.ProxySources != null && s.ProxySources.Count > 0)
        {
            s.Sources = FromLines(s.ProxySources);
            foreach (var d in s.Sources)
            {
                var b = BuiltIns.FirstOrDefault(x =>
                    x.Kind == d.Kind && x.Url.Equals(d.Url, StringComparison.OrdinalIgnoreCase));
                if (b == null) continue;
                if (string.IsNullOrWhiteSpace(d.Name) || d.Name == ProxySourceDef.HostOf(d.Url)) d.Name = b.Name;
                if (d.RefreshMinutes == 0) d.RefreshMinutes = b.RefreshMinutes;
            }
        }
        s.ProxySources = null;
        return s;
    }

    /// Stable jitter offset (0..jitterMinutes-1) for one source; spreads refreshes of different sources over time.
    public static int JitterOffset(ProxySourceDef s, int jitterMinutes)
    {
        if (jitterMinutes <= 0) return 0;
        uint hash = 2166136261; // FNV-1a: the same source always gets the same offset
        string key = Kinds.WireName(s.Kind) + "|" + (s.Url ?? "").Trim().ToLowerInvariant();
        foreach (char ch in key)
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return (int)(hash % (uint)jitterMinutes);
    }

    /// True when the source has a schedule and its next run time has come (or it was never loaded).
    /// jitterMinutes adds a stable per-source offset to the interval (0 = off).
    /// fallbackLastUtc is the time used for a source that was never loaded (for example, "do not download at startup").
    public static bool IsDue(ProxySourceDef s, DateTime utcNow, int jitterMinutes = 0, DateTime? fallbackLastUtc = null)
    {
        if (s == null || !s.Enabled || s.RefreshMinutes <= 0 || !IsValidUrl(s.Url)) return false;
        DateTime last;
        if (string.IsNullOrWhiteSpace(s.LastLoadedUtc))
        {
            if (fallbackLastUtc == null) return true;
            last = fallbackLastUtc.Value.ToUniversalTime();
        }
        else if (!DateTime.TryParse(s.LastLoadedUtc, CultureInfo.InvariantCulture,
                     DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out last))
        {
            return true;
        }
        int minutes = s.RefreshMinutes + JitterOffset(s, jitterMinutes);
        return utcNow.ToUniversalTime() - last.ToUniversalTime() >= TimeSpan.FromMinutes(minutes);
    }

    public static string FormatSchedule(int minutes)
    {
        if (minutes <= 0) return "вручную";
        if (minutes % 1440 == 0) return $"каждые {minutes / 1440} сут";
        if (minutes % 60 == 0) return $"каждые {minutes / 60} ч";
        return $"каждые {minutes} мин";
    }

    public static string FormatLastRun(string? lastLoadedUtc)
    {
        if (string.IsNullOrWhiteSpace(lastLoadedUtc)) return "—";
        if (!DateTime.TryParse(lastLoadedUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) return "—";
        return t.ToLocalTime().ToString("dd.MM HH:mm");
    }
}

/// Downloads one source and parses IP:port entries. Credentials are sent as HTTP Basic auth.
public static class ProxySourceFetcher
{
    public static async Task<SourceFetchResult> FetchAsync(HttpClient http, ProxySourceDef src)
    {
        try
        {
            string url = src.Url.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            string user = src.Username ?? "";
            string pass = src.Password ?? "";
            if (user.Length == 0 && Uri.TryCreate(url, UriKind.Absolute, out var su) && su.UserInfo.Length > 0)
            {
                var parts = su.UserInfo.Split(':', 2);
                user = Uri.UnescapeDataString(parts[0]);
                pass = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";
            }
            if (user.Length > 0)
            {
                string token = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + pass));
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
            }
            // Conditional request: an unchanged list is answered with 304 and an empty body.
            if (!string.IsNullOrWhiteSpace(src.ETag))
                req.Headers.TryAddWithoutValidation("If-None-Match", src.ETag);
            if (!string.IsNullOrWhiteSpace(src.LastModified))
                req.Headers.TryAddWithoutValidation("If-Modified-Since", src.LastModified);

            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            string? etag = resp.Headers.ETag?.ToString();
            if (etag == null && resp.Headers.TryGetValues("ETag", out var etagValues)) etag = etagValues.FirstOrDefault();
            string? lastMod = resp.Content.Headers.LastModified?.ToString("R");
            if (resp.StatusCode == System.Net.HttpStatusCode.NotModified)
                return new SourceFetchResult(src, new List<ProxyProfile>(), "", true,
                    etag ?? src.ETag, lastMod ?? src.LastModified);
            if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                return new SourceFetchResult(src, new List<ProxyProfile>(), "нужен логин и пароль (HTTP 401)");
            if (!resp.IsSuccessStatusCode)
                return new SourceFetchResult(src, new List<ProxyProfile>(), $"HTTP {(int)resp.StatusCode}");
            string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            var list = ProxyText.ParseList(text, src.Kind);
            return new SourceFetchResult(src, list, "", false, etag, lastMod);
        }
        catch (Exception ex)
        {
            string msg = ex.Message.Replace("\r", " ").Replace("\n", " ").Trim();
            if (msg.Length > 90) msg = msg[..90];
            return new SourceFetchResult(src, new List<ProxyProfile>(), msg);
        }
    }
}
