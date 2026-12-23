using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ProxyGate.Core;

public sealed class ConnectionReport
{
    public string ModeLabel { get; set; } = "";
    public string TestUrl { get; set; } = "";
    public bool ViaProxy { get; set; }
    public bool ProxyReachable { get; set; }
    public int LatencyMs { get; set; }
    public string Error { get; set; } = "";
    public string DirectIp { get; set; } = "";
    public string ExitIp { get; set; } = "";
    public string DirectCountry { get; set; } = "";
    public string ExitCountry { get; set; } = "";
    public string AnonymityLevel { get; set; } = "";
    public List<KeyValuePair<string, string>> Headers { get; set; } = new();
    public List<string> ProxyHeaderNames { get; set; } = new();
    public List<string> DnsSystemServers { get; set; } = new();
    public bool DnsLocalDetected { get; set; }
    public bool DnsViaProxyWorks { get; set; }
    public List<string> LeakWarnings { get; set; } = new();
    public List<string> Notes { get; set; } = new();
    public string Summary { get; set; } = "";
    public bool HasLeaks => LeakWarnings.Count > 0;
}

/// Checks the current connection through the active proxy: exit IP, country, DNS, headers seen by the target and leak signs.
public static class ConnectionChecker
{
    public static async Task<ConnectionReport> RunAsync(ProxyProfile? proxy, TestOptions opt, GeoDb? geo,
        IReadOnlyList<string>? systemDns, CancellationToken ct = default)
    {
        var direct = await ProxyTester.FetchDirectEchoAsync(opt, ct).ConfigureAwait(false);
        string directIp = direct.ip;

        if (proxy == null)
        {
            var directResult = new TestResult(ProxyState.Alive, 0, directIp, "OK", direct.headers);
            return Analyze(null, directResult, directIp, systemDns, geo, false, false, opt.TestUrl);
        }

        var via = new TestOptions
        {
            TestUrl = opt.TestUrl,
            TimeoutMs = opt.TimeoutMs,
            UserAgent = opt.UserAgent,
            RealIp = directIp,
        };
        TestResult res;
        try
        {
            res = await ProxyTester.TestAsync(proxy, via, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            res = new TestResult(ProxyState.Dead, 0, "", ex.Message);
        }

        bool reachable = States.IsWorking(res.State);
        bool hostIsDomain = IsDomainHost(opt.TestUrl);
        bool dnsViaProxy = false;
        if (reachable)
        {
            if (hostIsDomain)
            {
                // The proxy received the hostname itself (absolute URI / CONNECT / SOCKS domain), so it resolved the name.
                dnsViaProxy = true;
            }
            else
            {
                try
                {
                    dnsViaProxy = await TestDnsViaProxyAsync(proxy, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    dnsViaProxy = false;
                }
            }
        }
        return Analyze(proxy, res, directIp, systemDns, geo, dnsViaProxy, hostIsDomain, opt.TestUrl);
    }

    /// Pure analysis: builds the report from already collected data (no network access).
    public static ConnectionReport Analyze(ProxyProfile? proxy, TestResult? result, string directIp,
        IReadOnlyList<string>? systemDns, GeoDb? geo, bool dnsViaProxyWorks, bool testHostIsDomain, string? testUrl)
    {
        var r = new ConnectionReport
        {
            TestUrl = testUrl ?? "",
            DirectIp = directIp ?? "",
            DnsViaProxyWorks = dnsViaProxyWorks,
        };
        r.DirectCountry = LookupCountry(geo, r.DirectIp);

        // ---- DNS system servers ----
        if (systemDns != null)
        {
            foreach (var s in systemDns)
            {
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (!r.DnsSystemServers.Contains(s)) r.DnsSystemServers.Add(s);
            }
        }
        var localDns = r.DnsSystemServers.Where(IsPrivateIp).ToList();
        r.DnsLocalDetected = localDns.Count > 0;

        // ---- direct mode ----
        if (proxy == null)
        {
            r.ViaProxy = false;
            r.ProxyReachable = false;
            r.ModeLabel = "напрямую (активный прокси не выбран)";
            r.ExitIp = r.DirectIp;
            r.Headers = result?.Headers != null ? new List<KeyValuePair<string, string>>(result.Headers) : new();
            r.AnonymityLevel = "нет прокси";
            r.Notes.Add("Прокси не выбран: сайты видят ваш реальный IP, заголовки и DNS-серверы.");
            if (r.DnsSystemServers.Count == 0)
                r.Notes.Add("Системные DNS-серверы не определены (нет данных от сетевых адаптеров).");
            r.Summary = "Прокси не выбран — проверка выполнена напрямую.";
            return r;
        }

        // ---- proxy mode ----
        r.ViaProxy = true;
        r.ModeLabel = $"через прокси {proxy.Name} [{proxy.Address}] ({Kinds.ShortName(proxy.Kind)})";
        r.ProxyReachable = result != null && States.IsWorking(result.State);
        r.LatencyMs = result?.LatencyMs ?? 0;
        r.ExitIp = result?.ExitIp ?? "";
        r.ExitCountry = LookupCountry(geo, r.ExitIp);
        r.Headers = result?.Headers != null ? new List<KeyValuePair<string, string>>(result.Headers) : new();

        if (result != null)
        {
            r.AnonymityLevel = result.State switch
            {
                ProxyState.Alive => "Прозрачный (передаёт ваш IP)",
                ProxyState.Anonymous => "Анонимный (видны заголовки прокси)",
                ProxyState.Elite => "Элитный (прокси не раскрывает себя)",
                ProxyState.Socks4 => "SOCKS4 (аналог элитного)",
                ProxyState.Socks5 => "SOCKS5 (аналог элитного)",
                ProxyState.Private => "Требуется авторизация",
                ProxyState.Dead => "Не отвечает",
                _ => "",
            };
        }

        if (!r.ProxyReachable)
        {
            r.Error = result?.Message ?? "нет ответа";
            r.Summary = $"Прокси не отвечает: {r.Error}. Проверка через прокси невозможна.";
            return r;
        }

        // ---- headers seen by the target ----
        var leakHits = new List<string>();
        foreach (var kv in r.Headers)
        {
            if (ProxyTester.IsProxyHeader(kv.Key) && !r.ProxyHeaderNames.Contains(kv.Key))
                r.ProxyHeaderNames.Add(kv.Key);
            if (ProxyTester.IsLeakHeader(kv.Key) && r.DirectIp.Length > 0 &&
                kv.Value.Contains(r.DirectIp, StringComparison.Ordinal))
                leakHits.Add($"{kv.Key}: {kv.Value}");
        }

        // ---- leak signs: IP ----
        if (r.DirectIp.Length == 0)
            r.Notes.Add("Не удалось определить ваш реальный IP напрямую — сравнение IP не выполнялось.");
        else if (r.ExitIp.Length == 0)
            r.Notes.Add("Цель не вернула IP выхода (origin). Проверьте тестовый URL в настройках.");
        else if (r.DirectIp == r.ExitIp)
            r.LeakWarnings.Add($"Ваш реальный IP не изменился: сайты видят {r.DirectIp}. Прокси не скрывает ваш адрес.");

        foreach (var hit in leakHits.Distinct())
            r.LeakWarnings.Add($"Ваш реальный IP передан в заголовке {hit}.");

        if (r.ProxyHeaderNames.Count > 0 && leakHits.Count == 0)
            r.Notes.Add("Прокси добавляет заголовки: " + string.Join(", ", r.ProxyHeaderNames) +
                        ". Сайт видит, что вы используете прокси (уровень «Анонимный», не «Элитный»).");

        if (r.ExitIp.Length > 0 && IsPrivateIp(r.ExitIp))
            r.Notes.Add($"IP выхода {r.ExitIp} — частный или локальный: проверьте, что прокси действительно внешний.");

        if (r.Headers.Count == 0)
            r.Notes.Add("Цель не вернула заголовки запроса (нужен сервис вроде httpbin.org/get) — проверить утечку через заголовки нельзя.");

        // ---- leak signs: DNS ----
        if (!r.DnsViaProxyWorks)
        {
            string dnsList = localDns.Count > 0 ? $" ({string.Join(", ", localDns)})" : "";
            r.LeakWarnings.Add($"DNS через прокси не подтверждён: имена сайтов могут разрешаться локальным DNS{dnsList} вне прокси.");
        }
        else if (r.DnsLocalDetected)
        {
            r.Notes.Add($"Системный DNS ({string.Join(", ", localDns)}) — локальный. Для проверки через прокси имя узла разрешал прокси" +
                        (testHostIsDomain ? "." : " (дополнительный тест example.com).") +
                        " Но программы, которые ходят в сеть в обход прокси, будут использовать этот DNS.");
        }
        else
        {
            r.Notes.Add("DNS-запросы к тестовому узлу разрешил прокси, локальный DNS не использовался.");
        }
        if (r.DnsSystemServers.Count == 0)
            r.Notes.Add("Системные DNS-серверы не определены (нет данных от сетевых адаптеров).");

        r.Summary = r.LeakWarnings.Count == 0
            ? "Утечек не найдено: IP изменён, реальный IP и DNS не раскрыты."
            : $"Обнаружены признаки утечки: {r.LeakWarnings.Count}. Смотрите раздел «Признаки утечки».";
        return r;
    }

    public static bool IsDomainHost(string? testUrl)
    {
        if (!Uri.TryCreate(testUrl, UriKind.Absolute, out var u)) return false;
        return !IPAddress.TryParse(u.Host, out _);
    }

    public static bool IsPrivateIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        if (!IPAddress.TryParse(ip.Trim(), out var addr)) return false;
        if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
        var b = addr.GetAddressBytes();
        if (addr.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] == 10 || b[0] == 127 || b[0] == 0 ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254) ||
                   (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }
        if (addr.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (addr.Equals(IPAddress.IPv6Loopback)) return true;
            if (addr.IsIPv6LinkLocal || addr.IsIPv6SiteLocal) return true;
            return (b[0] & 0xFE) == 0xFC; // fc00::/7 unique local
        }
        return false;
    }

    private static string LookupCountry(GeoDb? geo, string ip)
    {
        if (geo == null || string.IsNullOrWhiteSpace(ip)) return "";
        return geo.Lookup(ip);
    }

    private static async Task<bool> TestDnsViaProxyAsync(ProxyProfile proxy, CancellationToken ct)
    {
        const string host = "example.com";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(8000);
        var token = cts.Token;
        try
        {
            if (proxy.Kind is ProxyKind.Socks4 or ProxyKind.Socks5 or ProxyKind.Https)
            {
                await using var s = await ProxyDialer.OpenViaProxyAsync(proxy, host, 443, token).ConfigureAwait(false);
                return true;
            }
            // HTTP proxy: absolute-form request, so the proxy resolves the hostname itself.
            await using var s2 = await ProxyDialer.OpenProxyTcpAsync(proxy, token).ConfigureAwait(false);
            var sb = new StringBuilder();
            sb.Append("GET http://").Append(host).Append("/ HTTP/1.1\r\n");
            sb.Append("Host: ").Append(host).Append("\r\n");
            sb.Append("User-Agent: ProxyGate/1.2\r\n");
            if (!string.IsNullOrEmpty(proxy.Username))
                sb.Append("Proxy-Authorization: Basic ")
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes($"{proxy.Username}:{proxy.Password}")))
                    .Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");
            await s2.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), token).ConfigureAwait(false);
            await s2.FlushAsync(token).ConfigureAwait(false);
            var buf = new byte[512];
            int n = await s2.ReadAsync(buf.AsMemory(0, buf.Length), token).ConfigureAwait(false);
            if (n <= 0) return false;
            string first = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n")[0];
            return ProxyDialer.TryParseStatus(first, out int code, out _) && code != 407;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    public static string FormatReport(ConnectionReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Проверка соединения ProxyGate");
        sb.AppendLine("Режим: " + r.ModeLabel);
        if (r.TestUrl.Length > 0) sb.AppendLine("Тестовая цель: " + r.TestUrl);
        sb.AppendLine();

        sb.AppendLine("IP и страна");
        sb.AppendLine("  Ваш IP (напрямую): " + IpText(r.DirectIp, r.DirectCountry));
        if (r.ViaProxy)
        {
            sb.AppendLine("  IP через прокси:   " + (r.ProxyReachable ? IpText(r.ExitIp, r.ExitCountry) : "—"));
            sb.AppendLine("  Прокси отвечает:   " + (r.ProxyReachable
                ? $"да ({r.LatencyMs} мс)"
                : "нет" + (r.Error.Length > 0 ? " — " + r.Error : "")));
            if (r.AnonymityLevel.Length > 0) sb.AppendLine("  Анонимность:       " + r.AnonymityLevel);
            if (r.DirectIp.Length > 0 && r.ExitIp.Length > 0 && r.DirectIp != r.ExitIp)
                sb.AppendLine("  IP изменён:        да");
        }
        sb.AppendLine();

        sb.AppendLine("DNS");
        sb.AppendLine("  Системные DNS:     " + (r.DnsSystemServers.Count == 0
            ? "не определены"
            : string.Join(", ", r.DnsSystemServers) + (r.DnsLocalDetected ? " (есть локальный)" : "")));
        if (r.ViaProxy)
            sb.AppendLine("  DNS через прокси:  " + (r.ProxyReachable
                ? (r.DnsViaProxyWorks ? "да" : "не подтверждён")
                : "—"));
        sb.AppendLine();

        sb.AppendLine($"Заголовки, которые видит сайт ({r.Headers.Count}):");
        if (r.Headers.Count == 0)
        {
            sb.AppendLine("  (нет данных)");
        }
        else
        {
            foreach (var kv in r.Headers)
                sb.AppendLine($"  {kv.Key}: {kv.Value}");
        }
        sb.AppendLine();

        sb.AppendLine("Признаки утечки:");
        if (r.LeakWarnings.Count == 0)
        {
            sb.AppendLine("  не обнаружены" + (r.ViaProxy && !r.ProxyReachable ? " (прокси не отвечает)" : ""));
        }
        else
        {
            foreach (var w in r.LeakWarnings)
                sb.AppendLine("  ! " + w);
        }

        if (r.Notes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Примечания:");
            foreach (var n in r.Notes)
                sb.AppendLine("  - " + n);
        }
        sb.AppendLine();
        sb.AppendLine("Итог: " + r.Summary);
        return sb.ToString();
    }

    private static string IpText(string ip, string iso)
    {
        if (string.IsNullOrEmpty(ip)) return "не определён";
        if (string.IsNullOrEmpty(iso)) return $"{ip} (страна не определена)";
        return $"{ip} ({GeoDb.CountryName(iso)}, {iso})";
    }
}
