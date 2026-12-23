using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace ProxyGate.Core;

public sealed class TestOptions
{
    public string TestUrl { get; set; } = "http://httpbin.org/get";
    public int TimeoutMs { get; set; } = 8000;
    public string UserAgent { get; set; } = "ProxyGate/1.1 (Windows)";
    public string RealIp { get; set; } = "";
}

public sealed class ProxyAuthRequiredException : Exception
{
}

public sealed class ProxyHandshakeException : Exception
{
    public ProxyHandshakeException(string message) : base(message)
    {
    }
}

public static class ProxyTester
{
    private static readonly HashSet<string> ProxyHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "via", "forwarded", "x-forwarded-for", "x-forwarded-host", "x-forwarded-proto", "x-forwarded-port",
        "x-real-ip", "client-ip", "x-client-ip", "true-client-ip", "x-proxyuser-ip", "proxy-client-ip",
        "wl-proxy-client-ip", "http-client-ip", "http-via", "x-via", "x-forwarded",
    };

    private static readonly HashSet<string> LeakHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "x-forwarded-for", "forwarded", "x-real-ip", "client-ip", "x-client-ip", "true-client-ip",
        "x-proxyuser-ip", "proxy-client-ip", "wl-proxy-client-ip", "http-client-ip", "x-forwarded",
    };

    /// Accept only certificates validated by the operating system trust chain and hostname checks.
    public static bool IsCertificateTrusted(SslPolicyErrors errors) => errors == SslPolicyErrors.None;

    public static bool IsProxyHeader(string name) => ProxyHeaders.Contains(name);

    public static bool IsLeakHeader(string name) => LeakHeaders.Contains(name);

    public static async Task<string> ProbeDirectAsync(TestOptions opt, CancellationToken ct = default)
    {
        var (ip, _) = await FetchDirectEchoAsync(opt, ct).ConfigureAwait(false);
        return ip;
    }

    /// Direct request to the test target (no proxy): returns the IP seen by the target and the headers it received.
    public static async Task<(string ip, List<KeyValuePair<string, string>>? headers)> FetchDirectEchoAsync(
        TestOptions opt, CancellationToken ct = default)
    {
        (string ip, List<KeyValuePair<string, string>>? headers) direct = ("", null);
        try
        {
            using var handler = new HttpClientHandler { UseProxy = false, AllowAutoRedirect = true };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(Math.Max(1000, opt.TimeoutMs)) };
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", opt.UserAgent);
            var body = await http.GetStringAsync(opt.TestUrl, ct).ConfigureAwait(false);
            TryParseEcho(body, out var ip, out var headers);
            direct = (ip, headers);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // HttpClient is unavailable (for example, its socket setup is rejected by the OS); use a raw socket below.
        }
        if (direct.ip.Length == 0 && direct.headers == null)
            return await FetchDirectEchoRawAsync(opt, ct).ConfigureAwait(false);
        return direct;
    }

    /// Direct request over a plain socket (HTTP) or TLS, used when HttpClient cannot connect.
    private static async Task<(string ip, List<KeyValuePair<string, string>>? headers)> FetchDirectEchoRawAsync(
        TestOptions opt, CancellationToken ct)
    {
        if (!Uri.TryCreate(opt.TestUrl, UriKind.Absolute, out var target) ||
            (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
            return ("", null);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Max(1000, opt.TimeoutMs));
        var token = cts.Token;
        Stream? stream = null;
        try
        {
            var sock = await ProxyDialer.ConnectTcpAsync(target.Host, target.Port, token).ConfigureAwait(false);
            stream = new NetworkStream(sock, ownsSocket: true);
            if (target.Scheme == Uri.UriSchemeHttps)
            {
                var ssl = new SslStream(stream, leaveInnerStreamOpen: false, (_, _, _, errors) => IsCertificateTrusted(errors));
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions { TargetHost = target.Host }, token).ConfigureAwait(false);
                stream = ssl;
            }

            string path = string.IsNullOrEmpty(target.PathAndQuery) ? "/" : target.PathAndQuery;
            string hostHeader = target.IsDefaultPort ? target.Host : $"{target.Host}:{target.Port}";
            var sb = new StringBuilder();
            sb.Append("GET ").Append(path).Append(" HTTP/1.1\r\n");
            sb.Append("Host: ").Append(hostHeader).Append("\r\n");
            sb.Append("User-Agent: ").Append(opt.UserAgent).Append("\r\n");
            sb.Append("Accept: */*\r\n");
            sb.Append("Accept-Encoding: identity\r\n");
            sb.Append("Connection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);

            byte[] resp = await ReadToEndAsync(stream, 256 * 1024, token).ConfigureAwait(false);
            string respText = Encoding.UTF8.GetString(resp);
            int idx = respText.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            string head = idx >= 0 ? respText[..idx] : respText;
            string body = idx >= 0 ? respText[(idx + 4)..] : "";
            var lines = head.Split("\r\n");
            if (lines.Length == 0 || !ProxyDialer.TryParseStatus(lines[0], out int status, out _) ||
                status < 200 || status >= 400)
                return ("", null);
            body = MaybeDechunk(body, lines);
            TryParseEcho(body, out var ip, out var headers);
            return (ip, headers);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return ("", null);
        }
        finally
        {
            stream?.Dispose();
        }
    }

    public static async Task<TestResult> TestAsync(ProxyProfile p, TestOptions opt, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(p.Host) || p.Port < 1 || p.Port > 65535)
            return new TestResult(ProxyState.Dead, 0, "", "Неверный адрес");
        if (!Uri.TryCreate(opt.TestUrl, UriKind.Absolute, out var target) ||
            (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
            return new TestResult(ProxyState.Dead, 0, "", "Неверный тестовый URL");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Math.Max(500, opt.TimeoutMs));
        var token = cts.Token;
        var sw = Stopwatch.StartNew();
        Socket? sock = null;
        Stream? stream = null;

        try
        {
            sock = await ProxyDialer.ConnectTcpAsync(p.Host, p.Port, token).ConfigureAwait(false);
            stream = new NetworkStream(sock, ownsSocket: true);
            sock = null;

            bool useTls = target.Scheme == Uri.UriSchemeHttps;
            bool needTunnel = p.Kind == ProxyKind.Https || (useTls && p.Kind == ProxyKind.Http);
            bool originForm = false;

            if (p.Kind == ProxyKind.Socks4)
            {
                await ProxyDialer.Socks4HandshakeAsync(stream, target.Host, target.Port, p, token).ConfigureAwait(false);
                originForm = true;
            }
            else if (p.Kind == ProxyKind.Socks5)
            {
                await ProxyDialer.Socks5HandshakeAsync(stream, target.Host, target.Port, p, token).ConfigureAwait(false);
                originForm = true;
            }
            else if (needTunnel)
            {
                var (code, msg) = await ProxyDialer.ConnectTunnelAsync(stream, target.Host, target.Port, p, token).ConfigureAwait(false);
                if (code == 407) return new TestResult(ProxyState.Private, Elapsed(sw), "", "Требуется авторизация (407)");
                if (code != 200) return new TestResult(ProxyState.Dead, Elapsed(sw), "", $"CONNECT: {code} {msg}".Trim());
                originForm = true;
            }

            if (useTls)
            {
                var ssl = new SslStream(stream, leaveInnerStreamOpen: true, (_, _, _, errors) => IsCertificateTrusted(errors));
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions { TargetHost = target.Host }, token).ConfigureAwait(false);
                stream = ssl;
                originForm = true;
            }

            bool isProxyProtocol = p.Kind is ProxyKind.Http or ProxyKind.Https;
            string request = BuildGet(target, p, opt, absoluteForm: !originForm, proxyAuth: !originForm && isProxyProtocol);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request), token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);

            byte[] resp = await ReadToEndAsync(stream, 256 * 1024, token).ConfigureAwait(false);
            int latency = Elapsed(sw);
            string respText = Encoding.Latin1.GetString(resp);
            int idx = respText.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            string head = idx >= 0 ? respText[..idx] : respText;
            string body = idx >= 0 ? respText[(idx + 4)..] : "";

            var lines = head.Split("\r\n");
            if (lines.Length == 0 || !ProxyDialer.TryParseStatus(lines[0], out int status, out string statusMsg))
                return new TestResult(ProxyState.Dead, latency, "", "Некорректный ответ прокси");
            if (status == 407) return new TestResult(ProxyState.Private, latency, "", "Требуется авторизация (407)");
            if (status < 200 || status >= 400) return new TestResult(ProxyState.Dead, latency, "", $"HTTP {status} {statusMsg}".Trim());

            body = MaybeDechunk(body, lines);
            TryParseEcho(body, out var exitIp, out var headers);

            if (p.Kind is ProxyKind.Socks4 or ProxyKind.Socks5)
                return new TestResult(p.Kind == ProxyKind.Socks4 ? ProxyState.Socks4 : ProxyState.Socks5, latency, exitIp, "OK", headers);

            if (headers == null)
                return new TestResult(ProxyState.Alive, latency, exitIp, "OK (цель не вернула заголовки запроса)");

            bool anyProxyHeader = false;
            bool leaksRealIp = false;
            foreach (var kv in headers)
            {
                if (!ProxyHeaders.Contains(kv.Key)) continue;
                anyProxyHeader = true;
                if (opt.RealIp.Length > 0 && kv.Value.Contains(opt.RealIp, StringComparison.Ordinal))
                    leaksRealIp = true;
            }

            if (anyProxyHeader && leaksRealIp)
                return new TestResult(ProxyState.Alive, latency, exitIp, "Прозрачный: передаёт ваш IP", headers);
            if (anyProxyHeader)
                return new TestResult(ProxyState.Anonymous, latency, exitIp, "Анонимный: есть заголовки прокси", headers);
            return new TestResult(ProxyState.Elite, latency, exitIp, "Элитный: прокси не раскрывает себя", headers);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new TestResult(ProxyState.Dead, Elapsed(sw), "", "Таймаут");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ProxyAuthRequiredException)
        {
            return new TestResult(ProxyState.Private, Elapsed(sw), "", "Требуется авторизация");
        }
        catch (ProxyHandshakeException ex)
        {
            return new TestResult(ProxyState.Dead, Elapsed(sw), "", ex.Message);
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException
            or System.Security.Authentication.AuthenticationException)
        {
            return new TestResult(ProxyState.Dead, Elapsed(sw), "", Short(ex));
        }
        finally
        {
            stream?.Dispose();
            sock?.Dispose();
        }
    }

    private static int Elapsed(Stopwatch sw) => (int)sw.ElapsedMilliseconds;

    private static string Short(Exception ex)
    {
        var msg = ex.Message.Replace("\r", " ").Replace("\n", " ").Trim();
        if (ex is SocketException se) msg = se.SocketErrorCode.ToString();
        return msg.Length > 90 ? msg[..90] : msg;
    }

    private static string BuildGet(Uri target, ProxyProfile p, TestOptions opt, bool absoluteForm, bool proxyAuth)
    {
        string path = absoluteForm
            ? target.AbsoluteUri
            : (string.IsNullOrEmpty(target.PathAndQuery) ? "/" : target.PathAndQuery);
        string hostHeader = target.IsDefaultPort ? target.Host : $"{target.Host}:{target.Port}";
        var sb = new StringBuilder();
        sb.Append("GET ").Append(path).Append(" HTTP/1.1\r\n");
        sb.Append("Host: ").Append(hostHeader).Append("\r\n");
        sb.Append("User-Agent: ").Append(opt.UserAgent).Append("\r\n");
        sb.Append("Accept: */*\r\n");
        sb.Append("Accept-Encoding: identity\r\n");
        sb.Append("Connection: close\r\n");
        if (absoluteForm)
        {
            sb.Append("Proxy-Connection: close\r\n");
            if (proxyAuth && !string.IsNullOrEmpty(p.Username))
                sb.Append("Proxy-Authorization: Basic ")
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes($"{p.Username}:{p.Password}")))
                    .Append("\r\n");
        }
        sb.Append("\r\n");
        return sb.ToString();
    }

    private static async Task<byte[]> ReadToEndAsync(Stream s, int max, CancellationToken ct)
    {
        var ms = new MemoryStream();
        var buf = new byte[8192];
        while (ms.Length < max)
        {
            int n = await s.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
            if (n <= 0) break;
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    private static string MaybeDechunk(string body, string[] headLines)
    {
        bool chunked = headLines.Any(l =>
            l.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase) &&
            l.Contains("chunked", StringComparison.OrdinalIgnoreCase));
        if (!chunked) return body;
        var sb = new StringBuilder();
        int pos = 0;
        while (pos < body.Length)
        {
            int eol = body.IndexOf("\r\n", pos, StringComparison.Ordinal);
            if (eol < 0) break;
            string lenStr = body[pos..eol].Split(';')[0].Trim();
            if (!int.TryParse(lenStr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int len) || len <= 0) break;
            pos = eol + 2;
            if (pos + len > body.Length) len = body.Length - pos;
            sb.Append(body, pos, len);
            pos += len + 2;
        }
        return sb.Length > 0 ? sb.ToString() : body;
    }

    private static void TryParseEcho(string body, out string exitIp, out List<KeyValuePair<string, string>>? headers)
    {
        exitIp = "";
        headers = null;
        if (string.IsNullOrWhiteSpace(body)) return;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            string origin = "";
            if (root.TryGetProperty("origin", out var o) && o.ValueKind == JsonValueKind.String) origin = o.GetString() ?? "";
            else if (root.TryGetProperty("ip", out var ipEl) && ipEl.ValueKind == JsonValueKind.String) origin = ipEl.GetString() ?? "";
            else if (root.TryGetProperty("clientIp", out var cip) && cip.ValueKind == JsonValueKind.String) origin = cip.GetString() ?? "";
            exitIp = origin.Split(',')[0].Trim();

            if (root.TryGetProperty("headers", out var h) && h.ValueKind == JsonValueKind.Object)
            {
                headers = new List<KeyValuePair<string, string>>();
                foreach (var prop in h.EnumerateObject())
                {
                    string value = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString() ?? ""
                        : prop.Value.ToString();
                    headers.Add(new KeyValuePair<string, string>(prop.Name, value));
                }
            }
        }
        catch (JsonException)
        {
            // target did not return JSON
        }
    }
}
