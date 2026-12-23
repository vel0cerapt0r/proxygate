using System.Globalization;

namespace ProxyGate.Core;

/// One source list fetched in the current download cycle. Keys are "kind|host:port" of all listed proxies.
public sealed record FetchedSource(string Url, HashSet<string> Keys, bool NotModified);

/// Cleans the proxy list: stale proxies that disappeared from their source lists, dead/unchecked cleanup and the size limit.
public static class ProxyCleanup
{
    public static string Key(ProxyProfile p) => $"{Kinds.WireName(p.Kind)}|{p.Host}:{p.Port}";

    public static DateTime? ParseLastChecked(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal, out var t)) return t;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out t) ? t : null;
    }

    public static bool IsOlderThan(ProxyProfile p, int days, DateTime now)
    {
        if (days <= 0) return false;
        var t = ParseLastChecked(p.LastChecked);
        return t.HasValue && now - t.Value >= TimeSpan.FromDays(days);
    }

    /// Increments MissCount for proxies from fetched sources when they are absent from all fetched lists
    /// (N consecutive misses = removal). Proxies from sources with "not modified" keep MissCount at zero.
    /// The active proxy is never removed. Returns how many proxies were removed.
    public static int ApplyMisses(List<ProxyProfile> profiles, IReadOnlyCollection<FetchedSource> fetched,
        int staleMisses, string? activeId = null)
    {
        if (staleMisses <= 0 || fetched.Count == 0) return 0;
        var byUrl = new Dictionary<string, FetchedSource>(StringComparer.OrdinalIgnoreCase);
        var union = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fetched)
        {
            byUrl[f.Url] = f;
            if (!f.NotModified)
                foreach (var k in f.Keys) union.Add(k);
        }
        int removed = 0;
        profiles.RemoveAll(p =>
        {
            if (string.IsNullOrEmpty(p.Source)) return false;
            if (!byUrl.TryGetValue(p.Source, out var own)) return false;
            if (own.NotModified)
            {
                p.MissCount = 0;
                return false;
            }
            if (union.Contains(Key(p)))
            {
                p.MissCount = 0;
                return false;
            }
            p.MissCount++;
            if (p.MissCount < staleMisses || p.Id == activeId) return false;
            removed++;
            return true;
        });
        return removed;
    }

    /// Removes dead proxies first, then "password required", then unchecked ones, then the slowest working ones
    /// until the limit is met. The active proxy is never removed. Returns how many proxies were removed.
    public static int TrimToLimit(List<ProxyProfile> profiles, int maxProfiles, string? activeId = null)
    {
        if (maxProfiles <= 0 || profiles.Count <= maxProfiles) return 0;
        int excess = profiles.Count - maxProfiles;
        var victims = profiles
            .Where(p => p.Id != activeId)
            .Select((p, idx) => (p.Id, idx, rank: StateRank(p.State), latency: LatencyRank(p),
                checkedTicks: ParseLastChecked(p.LastChecked)?.Ticks ?? 0))
            .OrderBy(x => x.rank)
            .ThenBy(x => x.rank == 4 ? -x.latency : 0)
            .ThenBy(x => x.checkedTicks)
            .ThenBy(x => x.idx)
            .Take(excess)
            .Select(x => x.Id)
            .ToHashSet();
        if (victims.Count == 0) return 0;
        int before = profiles.Count;
        profiles.RemoveAll(p => victims.Contains(p.Id));
        return before - profiles.Count;
    }

    private static int StateRank(ProxyState st) => st switch
    {
        ProxyState.Dead => 0,
        ProxyState.Private => 1,
        ProxyState.Unknown => 2,
        ProxyState.Checking => 3,
        _ => 4,
    };

    private static int LatencyRank(ProxyProfile p) => p.LatencyMs > 0 ? p.LatencyMs : int.MaxValue;

    /// Removes proxies that match the predicate. The active proxy is kept. Returns how many proxies were removed.
    public static int Remove(List<ProxyProfile> profiles, Func<ProxyProfile, bool> match, string? activeId = null)
    {
        int removed = 0;
        profiles.RemoveAll(p =>
        {
            if (p.Id == activeId || !match(p)) return false;
            removed++;
            return true;
        });
        return removed;
    }

    public static int RemoveDead(List<ProxyProfile> profiles, string? activeId = null) =>
        Remove(profiles, p => p.State == ProxyState.Dead, activeId);

    public static int RemoveUnchecked(List<ProxyProfile> profiles, string? activeId = null) =>
        Remove(profiles, p => p.State == ProxyState.Unknown, activeId);

    public static int RemoveDeadOlderThan(List<ProxyProfile> profiles, int days, DateTime now, string? activeId = null) =>
        Remove(profiles, p => p.State == ProxyState.Dead && IsOlderThan(p, days, now), activeId);
}
