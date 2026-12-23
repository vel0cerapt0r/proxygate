using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ProxyGate.Core;

/// Local HTTP proxy (with CONNECT) and SOCKS5 server bound to 127.0.0.1.
/// Traffic goes through the upstream proxy returned by the callback, or directly when it returns null.
public sealed class LocalProxyServer : IDisposable
{
    private TcpListener? _httpListener;
    private TcpListener? _socksListener;
    private CancellationTokenSource? _cts;
    private Func<ProxyProfile?>? _getUpstream;
    private long _bytesUp;
    private long _bytesDown;
    private int _active;

    public int HttpPort { get; private set; }
    public int SocksPort { get; private set; }
    public bool IsRunning => _cts != null;
    public long BytesUp => Interlocked.Read(ref _bytesUp);
    public long BytesDown => Interlocked.Read(ref _bytesDown);
    public int ActiveConnections => Volatile.Read(ref _active);

    public void Start(int httpPort, int socksPort, Func<ProxyProfile?> getUpstream)
    {
        if (IsRunning) throw new InvalidOperationException("Локальный прокси уже запущен.");
        _getUpstream = getUpstream;
        Interlocked.Exchange(ref _bytesUp, 0);
        Interlocked.Exchange(ref _bytesDown, 0);
        var cts = new CancellationTokenSource();
        TcpListener? h = null;
        TcpListener? k = null;
        try
        {
            h = new TcpListener(IPAddress.Loopback, httpPort);
            h.Start(128);
            k = new TcpListener(IPAddress.Loopback, socksPort);
            k.Start(128);
        }
        catch
        {
            try { h?.Stop(); } catch { /* ignore */ }
            try { k?.Stop(); } catch { /* ignore */ }
            cts.Dispose();
            throw;
        }
        _httpListener = h;
        _socksListener = k;
        _cts = cts;
        HttpPort = ((IPEndPoint)h.LocalEndpoint).Port;
        SocksPort = ((IPEndPoint)k.LocalEndpoint).Port;
        var token = cts.Token;
        _ = Task.Run(() => AcceptLoopAsync(h, HandleHttpClientAsync, token));
        _ = Task.Run(() => AcceptLoopAsync(k, HandleSocksClientAsync, token));
    }

    public void Stop()
    {
        var cts = _cts;
        if (cts == null) return;
        _cts = null;
        try { cts.Cancel(); } catch { /* ignore */ }
        try { _httpListener?.Stop(); } catch { /* ignore */ }
        try { _socksListener?.Stop(); } catch { /* ignore */ }
        _httpListener = null;
        _socksListener = null;
        cts.Dispose();
    }

    public void Dispose() => Stop();

    private ProxyProfile? Upstream()
    {
        var p = _getUpstream?.Invoke();
        if (p == null || string.IsNullOrWhiteSpace(p.Host) || p.Port < 1 || p.Port > 65535) return null;
        return p;
    }

    private async Task AcceptLoopAsync(TcpListener listener, Func<TcpClient, CancellationToken, Task> handler, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested) break;
                continue;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await handler(client, ct).ConfigureAwait(false);
                }
                catch
                {
                    try { client.Dispose(); } catch { /* ignore */ }
                }
            });
        }
    }

    // ------------------------------------------------------------ HTTP proxy

    private async Task HandleHttpClientAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        Interlocked.Increment(ref _active);
        try
        {
            var clientStream = client.GetStream();
            var (headBytes, leftover) = await ReadHeaderWithLeftoverAsync(clientStream, 64 * 1024, ct).ConfigureAwait(false);
            if (headBytes.Length == 0) return;
            string headText = Encoding.Latin1.GetString(headBytes);
            var lines = headText.Split("\r\n");
            var requestLine = lines[0].Split(' ');
            if (requestLine.Length < 3)
            {
                await SendStatusAsync(clientStream, "400 Bad Request", "Некорректный запрос.", ct).ConfigureAwait(false);
                return;
            }
            string method = requestLine[0];
            string target = requestLine[1];
            var upstream = Upstream();

            if (method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
            {
                var (host, port) = SplitHostPort(target, 443);
                if (host.Length == 0)
                {
                    await SendStatusAsync(clientStream, "400 Bad Request", "Некорректный адрес.", ct).ConfigureAwait(false);
                    return;
                }
                Stream up;
                try
                {
                    up = await DialogAsync(upstream, host, port, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    await SendStatusAsync(clientStream, "502 Bad Gateway", "Не удалось подключиться: " + ex.Message, ct).ConfigureAwait(false);
                    return;
                }
                using (up)
                {
                    await clientStream.WriteAsync(
                        Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\nProxy-Agent: ProxyGate\r\n\r\n"), ct).ConfigureAwait(false);
                    await RelayAsync(clientStream, up, ct).ConfigureAwait(false);
                }
                return;
            }

            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(uri.Host))
            {
                await SendStatusAsync(clientStream, "400 Bad Request",
                    "ProxyGate — локальный HTTP-прокси. Укажите полный адрес http://... или используйте CONNECT.", ct).ConfigureAwait(false);
                return;
            }

            bool absoluteForm = upstream != null && (upstream.Kind == ProxyKind.Http || upstream.Kind == ProxyKind.Https);
            Stream up2;
            try
            {
                if (upstream == null) up2 = await ProxyDialer.OpenDirectAsync(uri.Host, uri.Port, ct).ConfigureAwait(false);
                else if (absoluteForm) up2 = await ProxyDialer.OpenProxyTcpAsync(upstream, ct).ConfigureAwait(false);
                else up2 = await ProxyDialer.OpenViaProxyAsync(upstream, uri.Host, uri.Port, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await SendStatusAsync(clientStream, "502 Bad Gateway", "Не удалось подключиться: " + ex.Message, ct).ConfigureAwait(false);
                return;
            }

            using (up2)
            {
                var sb = new StringBuilder();
                string path = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
                sb.Append(method).Append(' ').Append(absoluteForm ? target : path).Append(" HTTP/1.1\r\n");
                foreach (var l in lines.Skip(1))
                {
                    if (l.Length == 0) continue;
                    if (l.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (l.StartsWith("Keep-Alive:", StringComparison.OrdinalIgnoreCase)) continue;
                    sb.Append(l).Append("\r\n");
                }
                sb.Append("Connection: close\r\n");
                if (absoluteForm)
                {
                    sb.Append("Proxy-Connection: close\r\n");
                    if (!string.IsNullOrEmpty(upstream!.Username))
                        sb.Append("Proxy-Authorization: Basic ")
                            .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes($"{upstream.Username}:{upstream.Password}")))
                            .Append("\r\n");
                }
                sb.Append("\r\n");
                await up2.WriteAsync(Encoding.Latin1.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
                if (leftover.Length > 0)
                    await up2.WriteAsync(leftover, ct).ConfigureAwait(false);
                await up2.FlushAsync(ct).ConfigureAwait(false);
                await RelayAsync(clientStream, up2, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    // ------------------------------------------------------------ SOCKS5

    private async Task HandleSocksClientAsync(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        Interlocked.Increment(ref _active);
        try
        {
            var s = client.GetStream();
            var hello = await ProxyDialer.ReadExactAsync(s, 2, ct).ConfigureAwait(false);
            if (hello[0] != 5) return;
            int nmethods = hello[1];
            var methods = await ProxyDialer.ReadExactAsync(s, nmethods, ct).ConfigureAwait(false);
            if (!methods.Contains((byte)0))
            {
                await s.WriteAsync(new byte[] { 5, 0xFF }, ct).ConfigureAwait(false);
                return;
            }
            await s.WriteAsync(new byte[] { 5, 0 }, ct).ConfigureAwait(false);

            var req = await ProxyDialer.ReadExactAsync(s, 4, ct).ConfigureAwait(false);
            if (req[0] != 5) return;
            if (req[1] != 1)
            {
                // only CONNECT is supported
                await s.WriteAsync(new byte[] { 5, 7, 0, 1, 0, 0, 0, 0, 0, 0 }, ct).ConfigureAwait(false);
                return;
            }
            string host;
            if (req[3] == 1)
            {
                var a = await ProxyDialer.ReadExactAsync(s, 4, ct).ConfigureAwait(false);
                host = new IPAddress(a).ToString();
            }
            else if (req[3] == 3)
            {
                var lb = await ProxyDialer.ReadExactAsync(s, 1, ct).ConfigureAwait(false);
                var name = await ProxyDialer.ReadExactAsync(s, lb[0], ct).ConfigureAwait(false);
                host = Encoding.ASCII.GetString(name);
            }
            else if (req[3] == 4)
            {
                var a = await ProxyDialer.ReadExactAsync(s, 16, ct).ConfigureAwait(false);
                host = new IPAddress(a).ToString();
            }
            else
            {
                await s.WriteAsync(new byte[] { 5, 8, 0, 1, 0, 0, 0, 0, 0, 0 }, ct).ConfigureAwait(false);
                return;
            }
            var pb = await ProxyDialer.ReadExactAsync(s, 2, ct).ConfigureAwait(false);
            int port = (pb[0] << 8) | pb[1];
            if (host.Length == 0 || port < 1)
            {
                await s.WriteAsync(new byte[] { 5, 1, 0, 1, 0, 0, 0, 0, 0, 0 }, ct).ConfigureAwait(false);
                return;
            }

            Stream up;
            try
            {
                up = await DialogAsync(Upstream(), host, port, ct).ConfigureAwait(false);
            }
            catch
            {
                await s.WriteAsync(new byte[] { 5, 5, 0, 1, 0, 0, 0, 0, 0, 0 }, ct).ConfigureAwait(false);
                return;
            }
            using (up)
            {
                await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, (byte)(port >> 8), (byte)(port & 0xff) }, ct).ConfigureAwait(false);
                await RelayAsync(s, up, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (ProxyHandshakeException) { }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    // ------------------------------------------------------------ helpers

    private static Task<Stream> DialogAsync(ProxyProfile? upstream, string host, int port, CancellationToken ct) =>
        upstream == null
            ? ProxyDialer.OpenDirectAsync(host, port, ct)
            : ProxyDialer.OpenViaProxyAsync(upstream, host, port, ct);

    private async Task RelayAsync(Stream client, Stream upstream, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var t1 = PumpAsync(client, upstream, cts, countAsUp: true);
        var t2 = PumpAsync(upstream, client, cts, countAsUp: false);
        await Task.WhenAll(t1, t2).ConfigureAwait(false);
    }

    private async Task PumpAsync(Stream from, Stream to, CancellationTokenSource cts, bool countAsUp)
    {
        var buf = new byte[32768];
        try
        {
            while (!cts.IsCancellationRequested)
            {
                int n = await from.ReadAsync(buf.AsMemory(0, buf.Length), cts.Token).ConfigureAwait(false);
                if (n <= 0) break;
                await to.WriteAsync(buf.AsMemory(0, n), cts.Token).ConfigureAwait(false);
                if (countAsUp) Interlocked.Add(ref _bytesUp, n);
                else Interlocked.Add(ref _bytesDown, n);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
        finally
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private static async Task<(byte[] head, byte[] leftover)> ReadHeaderWithLeftoverAsync(Stream s, int max, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int searchFrom = 0;
        while (ms.Length < max)
        {
            int n = await s.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
            if (n <= 0) break;
            ms.Write(buf, 0, n);
            var arr = ms.GetBuffer();
            int len = (int)ms.Length;
            for (int i = searchFrom; i + 3 < len; i++)
            {
                if (arr[i] == 13 && arr[i + 1] == 10 && arr[i + 2] == 13 && arr[i + 3] == 10)
                {
                    int headLen = i + 4;
                    var head = new byte[headLen];
                    Array.Copy(arr, head, headLen);
                    var leftover = new byte[len - headLen];
                    Array.Copy(arr, headLen, leftover, 0, leftover.Length);
                    return (head, leftover);
                }
            }
            searchFrom = Math.Max(0, len - 3);
        }
        return (Array.Empty<byte>(), Array.Empty<byte>());
    }

    private static (string host, int port) SplitHostPort(string target, int defaultPort)
    {
        if (string.IsNullOrEmpty(target)) return ("", 0);
        if (target.StartsWith('['))
        {
            int close = target.IndexOf(']');
            if (close < 0) return ("", 0);
            string h = target[1..close];
            if (close + 1 < target.Length && target[close + 1] == ':' && int.TryParse(target[(close + 2)..], out int p6) && p6 is > 0 and <= 65535)
                return (h, p6);
            return (h, defaultPort);
        }
        int idx = target.LastIndexOf(':');
        if (idx < 0) return (target, defaultPort);
        string host = target[..idx];
        if (!int.TryParse(target[(idx + 1)..], out int port) || port < 1 || port > 65535) return ("", 0);
        return (host, port);
    }

    private static async Task SendStatusAsync(Stream s, string status, string message, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(message + "\r\n");
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await s.WriteAsync(head, ct).ConfigureAwait(false);
        await s.WriteAsync(body, ct).ConfigureAwait(false);
    }
}
