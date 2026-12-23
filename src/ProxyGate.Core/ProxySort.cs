using System.Globalization;

namespace ProxyGate.Core;

/// Sidebar folders of the proxy table ("ПАПКИ").
public static class ProxyFolders
{
    public const string All = "all";
    public const string Alive = "alive";
    public const string Fast = "fast";
    public const string Elite = "elite";
    public const string Favorites = "favorites";
    public const string Manual = "manual";
    public const string Http = "http";
    public const string Socks4 = "socks4";
    public const string Socks5 = "socks5";
    public const string Unknown = "unknown";
    public const string Dead = "dead";

    /// Order of the folder buttons in the sidebar.
    public static readonly string[] Ids =
    {
        All, Alive, Fast, Elite, Favorites, Manual, Http, Socks4, Socks5, Unknown, Dead,
    };

    /// The fast folder threshold: working proxies with latency up to this value (ms).
    public const int FastLatencyMs = 500;

    public static string Title(string? folder) => (folder ?? All) switch
    {
        Alive => "Рабочие",
        Fast => "Быстрые (<500 мс)",
        Elite => "Элитные",
        Favorites => "Избранное",
        Manual => "Добавленные вручную",
        Http => "HTTP / HTTPS",
        Socks4 => "SOCKS4",
        Socks5 => "SOCKS5",
        Unknown => "Не проверенные",
        Dead => "Нерабочие",
        _ => "Все прокси",
    };

    public static bool Matches(string? folder, ProxyProfile p)
    {
        if (p == null) return false;
        switch (folder ?? All)
        {
            case Alive:
                return States.IsWorking(p.State);
            case Fast:
                return States.IsWorking(p.State) && p.LatencyMs > 0 && p.LatencyMs <= FastLatencyMs;
            case Elite:
                return p.State == ProxyState.Elite;
            case Favorites:
                return p.Favorite;
            case Manual:
                return string.IsNullOrEmpty(p.Source);
            case Http:
                return p.Kind is ProxyKind.Http or ProxyKind.Https;
            case Socks4:
                return p.Kind == ProxyKind.Socks4;
            case Socks5:
                return p.Kind == ProxyKind.Socks5;
            case Unknown:
                return p.State == ProxyState.Unknown;
            case Dead:
                return p.State == ProxyState.Dead;
            default:
                return true;
        }
    }

    public static int Count(IEnumerable<ProxyProfile> profiles, string? folder)
    {
        int n = 0;
        foreach (var p in profiles)
            if (Matches(folder, p)) n++;
        return n;
    }
}

/// Table sorting: proxies without a measured latency go last, dead proxies always go to the end of the list.
public static class ProxySort
{
    /// Table column ids in the same order as the columns of the proxy table.
    public static readonly string[] Columns =
    {
        "status", "address", "kind", "country", "anon", "latency", "exit", "group", "source", "checked",
    };

    public const string DefaultColumn = "latency";

    public static string ColumnId(int index) =>
        index >= 0 && index < Columns.Length ? Columns[index] : DefaultColumn;

    public static int ColumnIndex(string? column)
    {
        string id = Normalize(column);
        return Array.IndexOf(Columns, id);
    }

    public static string Normalize(string? column)
    {
        string id = (column ?? "").Trim().ToLowerInvariant();
        return Array.IndexOf(Columns, id) >= 0 ? id : DefaultColumn;
    }

    /// 0 = a normal (not dead) proxy, 1 = dead. Dead proxies are always shown after all other proxies.
    public static int DeadRank(ProxyProfile p) => p == null || p.State == ProxyState.Dead ? 1 : 0;

    /// Latency used for sorting: dead proxies and proxies without a latency have no rank (int.MaxValue, shown last).
    public static int LatencyKey(ProxyProfile p) =>
        p == null || p.State == ProxyState.Dead || p.LatencyMs <= 0 ? int.MaxValue : p.LatencyMs;

    private static int StateOrder(ProxyState s) => s switch
    {
        ProxyState.Alive or ProxyState.Anonymous or ProxyState.Elite or ProxyState.Socks4 or ProxyState.Socks5 => 0,
        ProxyState.Checking => 1,
        ProxyState.Unknown => 2,
        ProxyState.Private => 3,
        ProxyState.Dead => 4,
        _ => 2,
    };

    private static int AnonOrder(ProxyState s) => s switch
    {
        ProxyState.Elite => 0,
        ProxyState.Anonymous => 1,
        ProxyState.Alive => 2,
        ProxyState.Socks4 or ProxyState.Socks5 => 3,
        ProxyState.Private => 4,
        ProxyState.Checking => 5,
        ProxyState.Unknown => 6,
        ProxyState.Dead => 7,
        _ => 6,
    };

    private static string CountryKey(ProxyProfile p) =>
        string.IsNullOrEmpty(p.Country) ? "" : GeoDb.CountryName(p.Country) + " " + p.Country;

    /// Ordered copy of the list. Default column is "latency" (ping): fastest working proxy first, dead proxies last.
    public static List<ProxyProfile> Order(IEnumerable<ProxyProfile> profiles, string? column = null, bool ascending = true)
    {
        string col = Normalize(column);
        var cmp = Comparer<ProxyProfile>.Create((a, b) => Compare(a, b, col, ascending));
        return profiles.Where(p => p != null).OrderBy(p => p, cmp).ToList();
    }

    public static int Compare(ProxyProfile a, ProxyProfile b, string? column, bool ascending)
    {
        string col = Normalize(column);
        a ??= new ProxyProfile();
        b ??= new ProxyProfile();

        // Dead proxies always stay at the bottom of the list, whatever column or direction is selected.
        int dead = DeadRank(a).CompareTo(DeadRank(b));
        if (dead != 0) return dead;

        int c;
        if (col == "latency")
        {
            int lat = CompareLatency(a, b, ascending);
            if (lat != 0) return lat;
            return string.Compare(a.Address, b.Address, StringComparison.OrdinalIgnoreCase);
        }

        c = col switch
        {
            "status" => StateOrder(a.State).CompareTo(StateOrder(b.State)),
            "address" => string.Compare(a.Address, b.Address, StringComparison.OrdinalIgnoreCase),
            "kind" => ((int)a.Kind).CompareTo((int)b.Kind),
            "country" => string.Compare(CountryKey(a), CountryKey(b), StringComparison.CurrentCultureIgnoreCase),
            "anon" => AnonOrder(a.State).CompareTo(AnonOrder(b.State)),
            "exit" => string.Compare(a.ExitIp, b.ExitIp, StringComparison.OrdinalIgnoreCase),
            "group" => string.Compare(a.Group, b.Group, StringComparison.CurrentCultureIgnoreCase),
            "source" => string.Compare(a.Source, b.Source, StringComparison.OrdinalIgnoreCase),
            "checked" => string.Compare(a.LastChecked ?? "", b.LastChecked ?? "", StringComparison.Ordinal),
            _ => 0,
        };
        if (!ascending) c = -c;
        if (c == 0) c = CompareLatency(a, b, true);
        if (c == 0) c = string.Compare(a.Address, b.Address, StringComparison.OrdinalIgnoreCase);
        return c;
    }

    /// Compares measured latencies. Proxies without a latency are always after the measured ones (in both directions).
    private static int CompareLatency(ProxyProfile a, ProxyProfile b, bool ascending)
    {
        int ka = LatencyKey(a);
        int kb = LatencyKey(b);
        if (ka == int.MaxValue || kb == int.MaxValue)
            return ka == kb ? 0 : (ka == int.MaxValue ? 1 : -1);
        int c = ka.CompareTo(kb);
        if (!ascending) c = -c;
        return c;
    }

    /// Text of the "Проверен" column: time part of LastChecked, or "—".
    public static string CheckedText(string? lastChecked)
    {
        if (string.IsNullOrWhiteSpace(lastChecked)) return "—";
        if (DateTime.TryParseExact(lastChecked.Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var t))
            return t.Date == DateTime.Today ? t.ToString("HH:mm:ss") : t.ToString("dd.MM HH:mm");
        return lastChecked.Trim();
    }
}
