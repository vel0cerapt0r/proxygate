using System.Text.Json.Serialization;

namespace ProxyGate.Core;

public enum ProxyKind
{
    Http,
    Https,
    Socks4,
    Socks5,
}

public enum ProxyState
{
    Unknown,
    Checking,
    Alive,
    Anonymous,
    Elite,
    Socks4,
    Socks5,
    Private,
    Dead,
}

public sealed class ProxyProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public ProxyKind Kind { get; set; } = ProxyKind.Http;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 8080;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Group { get; set; } = "";
    public string Note { get; set; } = "";
    public ProxyState State { get; set; } = ProxyState.Unknown;
    public int LatencyMs { get; set; }
    public string ExitIp { get; set; } = "";
    public string Country { get; set; } = "";
    public string LastChecked { get; set; } = "";
    /// Marked as favorite by the user (kept in the "Избранное" folder).
    public bool Favorite { get; set; }
    /// URL of the source list that added this proxy (empty for manual profiles).
    public string Source { get; set; } = "";
    /// How many consecutive downloads of the source list did not contain this proxy.
    public int MissCount { get; set; }

    [JsonIgnore]
    public string Address => $"{Host}:{Port}";

    public ProxyProfile Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = Name,
        Kind = Kind,
        Host = Host,
        Port = Port,
        Username = Username,
        Password = Password,
        Group = Group,
        Note = Note,
        Favorite = Favorite,
    };
}

public sealed class AppSettings
{
    public string TestUrl { get; set; } = "http://httpbin.org/get";
    public int TimeoutMs { get; set; } = 8000;
    /// Number of parallel check threads. Kept low so that mass checks do not look like a port scan to endpoint security.
    public int Threads { get; set; } = 4;
    /// Pause after each proxy check done by one worker thread, in milliseconds (0 = off).
    public int CheckDelayMs { get; set; } = 100;
    public int KeepAliveIntervalSec { get; set; } = 15;
    public int AutoSwitchIntervalSec { get; set; } = 0;
    public string BypassList { get; set; } = "<local>";
    public bool HotkeyToggle { get; set; } = true;
    public bool HotkeyNext { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public string ActiveId { get; set; } = "";
    public string Mode { get; set; } = "direct";
    public bool LocalProxyEnabled { get; set; }
    public int LocalHttpPort { get; set; } = 3128;
    public int LocalSocksPort { get; set; } = 1080;
    /// User-defined and built-in proxy list sources (URL, type, credentials, schedule).
    public List<ProxySourceDef> Sources { get; set; } = new();
    /// Legacy list of source lines "kind|url"; migrated into Sources on load and then dropped.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ProxySources { get; set; } = new(ProxySourceCatalog.Defaults);
    public string UpdateUrl { get; set; } = "";
    public bool CheckUpdatesOnStartup { get; set; } = false;
    public string GeoUrl { get; set; } = "https://raw.githubusercontent.com/sapics/ip-location-db/main/dbip-country/dbip-country-ipv4.csv";
    public bool AutoUpdateGeo { get; set; } = false;
    /// Check new proxies right after their source lists are downloaded.
    public bool AutoCheckNew { get; set; } = false;
    /// Days used by "Delete dead older than N days".
    public int DeadRetentionDays { get; set; } = 7;
    /// Maximum number of proxies in the list (0 = no limit).
    public int MaxProfiles { get; set; } = 20000;
    /// Remove a proxy after it was absent from its source list N downloads in a row (0 = never).
    public int StaleMisses { get; set; } = 3;
    /// Master opt-in for automatic network activity at startup and in the background. Manual actions remain available.
    public bool AllowBackgroundNetwork { get; set; } = false;
    /// Download scheduled source lists at program start (false = first run after the source interval).
    public bool DownloadOnStartup { get; set; } = false;
    /// Spread scheduled refreshes of different sources over this many minutes (0 = off).
    public int SourceJitterMinutes { get; set; } = 5;
    /// Countries allowed for automatic proxy selection (codes, comma separated; empty = all).
    public string AllowedCountries { get; set; } = "";
    /// Countries excluded from automatic proxy selection (codes, comma separated).
    public string ExcludedCountries { get; set; } = "";
    /// Prefer the working proxy with the lowest measured latency.
    public bool PreferLowestLatency { get; set; } = true;
    /// Proxy kind for automatic selection: "" = any, or http, https, socks4, socks5.
    public string OnlyKind { get; set; } = "";
}

public sealed record TestResult(ProxyState State, int LatencyMs, string ExitIp, string Message,
    IReadOnlyList<KeyValuePair<string, string>>? Headers = null);

public static class Kinds
{
    public static string ShortName(ProxyKind k) => k switch
    {
        ProxyKind.Http => "HTTP",
        ProxyKind.Https => "HTTPS",
        ProxyKind.Socks4 => "SOCKS4",
        ProxyKind.Socks5 => "SOCKS5",
        _ => k.ToString(),
    };

    public static string WireName(ProxyKind k) => k switch
    {
        ProxyKind.Http => "http",
        ProxyKind.Https => "https",
        ProxyKind.Socks4 => "socks4",
        ProxyKind.Socks5 => "socks5",
        _ => "http",
    };
}

public static class States
{
    public static string Russian(ProxyState s) => s switch
    {
        ProxyState.Unknown => "—",
        ProxyState.Checking => "Проверка…",
        ProxyState.Alive => "Живой",
        ProxyState.Anonymous => "Анонимный",
        ProxyState.Elite => "Элитный",
        ProxyState.Socks4 => "SOCKS4",
        ProxyState.Socks5 => "SOCKS5",
        ProxyState.Private => "Нужен пароль",
        ProxyState.Dead => "Мёртвый",
        _ => s.ToString(),
    };

    public static bool IsWorking(ProxyState s) => s is ProxyState.Alive or ProxyState.Anonymous
        or ProxyState.Elite or ProxyState.Socks4 or ProxyState.Socks5;
}
