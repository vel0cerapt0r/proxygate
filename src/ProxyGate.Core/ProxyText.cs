using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ProxyGate.Core;

public static class ProxyText
{
    private static readonly Regex TokenRx = new(
        @"(?:(?<kind>socks5|socks4|socks|https|http)\s*(?:=|://)\s*)?(?:(?<user>[A-Za-z0-9._\-]+):(?<pass>[^\s@,;""'<>]+)@)?(?<host>\d{1,3}(?:\.\d{1,3}){3}|[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?)+):(?<port>\d{1,5})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static bool IsValidHost(string host)
    {
        var parts = host.Split('.');
        bool allNumeric = parts.All(p => p.Length > 0 && p.All(char.IsDigit));
        if (allNumeric)
            return parts.Length == 4 && parts.All(p => byte.TryParse(p, out _));
        return host.Contains('.') && parts.Length >= 2;
    }

    public static List<ProxyProfile> ParseList(string text, ProxyKind defaultKind = ProxyKind.Http)
    {
        var result = new List<ProxyProfile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text)) return result;

        foreach (Match m in TokenRx.Matches(text))
        {
            var host = m.Groups["host"].Value.Trim();
            if (!IsValidHost(host)) continue;
            if (!int.TryParse(m.Groups["port"].Value, out var port) || port < 1 || port > 65535) continue;

            var kind = defaultKind;
            var k = m.Groups["kind"].Value.ToLowerInvariant();
            if (k is "socks" or "socks5") kind = ProxyKind.Socks5;
            else if (k == "socks4") kind = ProxyKind.Socks4;
            else if (k == "https") kind = ProxyKind.Https;
            else if (k == "http") kind = ProxyKind.Http;

            var key = $"{kind}|{host}:{port}";
            if (!seen.Add(key)) continue;

            result.Add(new ProxyProfile
            {
                Name = $"{host}:{port}",
                Kind = kind,
                Host = host,
                Port = port,
                Username = m.Groups["user"].Value,
                Password = m.Groups["pass"].Value,
            });
        }
        return result;
    }

    public static string FormatPlain(IEnumerable<ProxyProfile> profiles)
    {
        var sb = new StringBuilder();
        foreach (var p in profiles)
        {
            sb.Append(Kinds.WireName(p.Kind)).Append('=');
            if (!string.IsNullOrEmpty(p.Username))
                sb.Append(p.Username).Append(':').Append(p.Password).Append('@');
            sb.Append(p.Host).Append(':').Append(p.Port).Append("\r\n");
        }
        return sb.ToString();
    }

    public static IEnumerable<ProxyProfile> Missing(IEnumerable<ProxyProfile> existing, IEnumerable<ProxyProfile> incoming)
    {
        var keys = new HashSet<string>(existing.Select(e => $"{e.Kind}|{e.Host}:{e.Port}"), StringComparer.OrdinalIgnoreCase);
        foreach (var p in incoming)
            if (keys.Add($"{p.Kind}|{p.Host}:{p.Port}"))
                yield return p;
    }
}
