namespace ProxyGate.Core;

/// Chooses the next working proxy by user rules: country allow/deny lists, proxy kind and latency.
public static class ProxySelector
{
    public static HashSet<string> ParseCountries(string? text)
    {
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) return res;
        foreach (var raw in text.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var c = raw.Trim().ToUpperInvariant();
            if (c.Length is >= 2 and <= 3) res.Add(c);
        }
        return res;
    }

    public static ProxyKind? ParseKind(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "http" => ProxyKind.Http,
        "https" => ProxyKind.Https,
        "socks4" => ProxyKind.Socks4,
        "socks5" => ProxyKind.Socks5,
        _ => null,
    };

    public static bool CountryAllowed(string? country, string? allowText, string? denyText)
    {
        string code = (country ?? "").Trim();
        var deny = ParseCountries(denyText);
        if (code.Length > 0 && deny.Contains(code)) return false;
        var allow = ParseCountries(allowText);
        if (allow.Count == 0) return true;
        return code.Length > 0 && allow.Contains(code);
    }

    /// A working proxy that matches the country rules and the preferred kind.
    public static bool IsAllowed(ProxyProfile p, AppSettings s)
    {
        if (!States.IsWorking(p.State)) return false;
        var kind = ParseKind(s.OnlyKind);
        if (kind != null && p.Kind != kind) return false;
        return CountryAllowed(p.Country, s.AllowedCountries, s.ExcludedCountries);
    }

    /// Next allowed working proxy. With PreferLowestLatency the proxies are visited in latency order,
    /// otherwise in list order; the search starts after excludeId and wraps around.
    public static ProxyProfile? PickNext(IEnumerable<ProxyProfile> profiles, string? excludeId, AppSettings s)
    {
        var list = profiles.ToList();
        var ordered = new List<(ProxyProfile p, int idx)>();
        for (int i = 0; i < list.Count; i++)
            if (IsAllowed(list[i], s)) ordered.Add((list[i], i));
        if (ordered.Count == 0) return null;
        if (s.PreferLowestLatency)
            ordered = ordered
                .OrderBy(c => c.p.LatencyMs > 0 ? c.p.LatencyMs : int.MaxValue)
                .ThenBy(c => c.idx)
                .ToList();
        int cur = excludeId == null ? -1 : ordered.FindIndex(c => c.p.Id == excludeId);
        if (cur >= 0) return ordered.Count > 1 ? ordered[(cur + 1) % ordered.Count].p : null;
        return ordered[0].p;
    }

    /// Human-readable selection rules for the log.
    public static string DescribeRules(AppSettings s)
    {
        var parts = new List<string>
        {
            s.PreferLowestLatency ? "по задержке" : "по порядку списка",
        };
        var allow = ParseCountries(s.AllowedCountries);
        var deny = ParseCountries(s.ExcludedCountries);
        parts.Add(allow.Count > 0 ? "страны: " + string.Join(", ", allow.OrderBy(x => x)) : "страны: все");
        if (deny.Count > 0) parts.Add("кроме: " + string.Join(", ", deny.OrderBy(x => x)));
        var kind = ParseKind(s.OnlyKind);
        parts.Add(kind != null ? "тип: " + Kinds.ShortName(kind.Value) : "тип: любой");
        return string.Join("; ", parts);
    }
}
