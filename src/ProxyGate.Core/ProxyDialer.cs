using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ProxyGate.Core;

/// Low-level connections used by both the proxy tester and the local proxy server.
public static class ProxyDialer
{
    public static async Task<Socket> ConnectTcpAsync(string host, int port, CancellationToken ct)
    {
        IPAddress[] addrs = IPAddress.TryParse(host, out var ip)
            ? new[] { ip }
            : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        Exception? last = null;
        foreach (var a in addrs)
        {
            var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await s.ConnectAsync(new IPEndPoint(a, port), ct).ConfigureAwait(false);
                return s;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                s.Dispose();
                last = ex;
            }
        }
        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }

    public static async Task<Stream> OpenDirectAsync(string host, int port, CancellationToken ct)
    {
        var sock = await ConnectTcpAsync(host, port, ct).ConfigureAwait(false);
        return new NetworkStream(sock, ownsSocket: true);
    }

    /// Opens a raw TCP stream to the proxy itself (used for plain HTTP proxying with absolute-form requests).
    public static async Task<Stream> OpenProxyTcpAsync(ProxyProfile p, CancellationToken ct)
    {
        var sock = await ConnectTcpAsync(p.Host, p.Port, ct).ConfigureAwait(false);
        return new NetworkStream(sock, ownsSocket: true);
    }

    /// Opens a tunnel to host:port through the proxy: CONNECT for HTTP/HTTPS proxies, SOCKS4/5 handshake for SOCKS.
    public static async Task<Stream> OpenViaProxyAsync(ProxyProfile p, string host, int port, CancellationToken ct)
    {
        var sock = await ConnectTcpAsync(p.Host, p.Port, ct).ConfigureAwait(false);
        Stream s = new NetworkStream(sock, ownsSocket: true);
        try
        {
            if (p.Kind == ProxyKind.Socks4)
            {
                await Socks4HandshakeAsync(s, host, port, p, ct).ConfigureAwait(false);
            }
            else if (p.Kind == ProxyKind.Socks5)
            {
                await Socks5HandshakeAsync(s, host, port, p, ct).ConfigureAwait(false);
            }
            else
            {
                var (code, msg) = await ConnectTunnelAsync(s, host, port, p, ct).ConfigureAwait(false);
                if (code == 407) throw new ProxyAuthRequiredException();
                if (code != 200) throw new ProxyHandshakeException($"CONNECT: {code} {msg}".Trim());
            }
            return s;
        }
        catch
        {
            s.Dispose();
            throw;
        }
    }

    public static async Task<(int code, string msg)> ConnectTunnelAsync(Stream s, string host, int port, ProxyProfile p, CancellationToken ct)
    {
        string hostPort = $"{host}:{port}";
        var sb = new StringBuilder();
        sb.Append("CONNECT ").Append(hostPort).Append(" HTTP/1.1\r\n");
        sb.Append("Host: ").Append(hostPort).Append("\r\n");
        sb.Append("Proxy-Connection: keep-alive\r\n");
        if (!string.IsNullOrEmpty(p.Username))
            sb.Append("Proxy-Authorization: Basic ")
                .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes($"{p.Username}:{p.Password}")))
                .Append("\r\n");
        sb.Append("\r\n");
        await s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()), ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);

        string head = await ReadHeaderBlockAsync(s, 32 * 1024, ct).ConfigureAwait(false);
        string first = head.Split("\r\n")[0];
        if (!TryParseStatus(first, out int code, out string msg))
            throw new ProxyHandshakeException("Прокси вернул некорректный ответ на CONNECT");
        return (code, msg);
    }

    public static async Task Socks5HandshakeAsync(Stream s, string host, int port, ProxyProfile p, CancellationToken ct)
    {
        bool hasCreds = !string.IsNullOrEmpty(p.Username);
        byte[] greeting = hasCreds ? new byte[] { 5, 2, 0, 2 } : new byte[] { 5, 1, 0 };
        await s.WriteAsync(greeting, ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);

        var resp = await ReadExactAsync(s, 2, ct).ConfigureAwait(false);
        if (resp[0] != 5) throw new ProxyHandshakeException("SOCKS5: неверный ответ");
        if (resp[1] == 0xFF)
        {
            if (hasCreds) throw new ProxyAuthRequiredException();
            throw new ProxyHandshakeException("SOCKS5: метод не согласован");
        }
        if (resp[1] == 2)
        {
            if (!hasCreds) throw new ProxyAuthRequiredException();
            var ub = Encoding.UTF8.GetBytes(p.Username);
            var pb = Encoding.UTF8.GetBytes(p.Password);
            var auth = new byte[3 + ub.Length + pb.Length];
            auth[0] = 1;
            auth[1] = (byte)ub.Length;
            ub.CopyTo(auth, 2);
            auth[2 + ub.Length] = (byte)pb.Length;
            pb.CopyTo(auth, 3 + ub.Length);
            await s.WriteAsync(auth, ct).ConfigureAwait(false);
            await s.FlushAsync(ct).ConfigureAwait(false);
            var ar = await ReadExactAsync(s, 2, ct).ConfigureAwait(false);
            if (ar[1] != 0) throw new ProxyAuthRequiredException();
        }
        else if (resp[1] != 0)
        {
            throw new ProxyHandshakeException("SOCKS5: метод не поддержан");
        }

        using var ms = new MemoryStream();
        ms.WriteByte(5);
        ms.WriteByte(1);
        ms.WriteByte(0);
        if (IPAddress.TryParse(host, out var tip) && tip.AddressFamily == AddressFamily.InterNetwork)
        {
            ms.WriteByte(1);
            ms.Write(tip.GetAddressBytes());
        }
        else
        {
            var hb = Encoding.ASCII.GetBytes(IdnMappingFor(host));
            if (hb.Length > 255) throw new ProxyHandshakeException("SOCKS5: слишком длинное имя узла");
            ms.WriteByte(3);
            ms.WriteByte((byte)hb.Length);
            ms.Write(hb);
        }
        ms.WriteByte((byte)(port >> 8));
        ms.WriteByte((byte)(port & 0xff));
        await s.WriteAsync(ms.ToArray(), ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);

        var rep = await ReadExactAsync(s, 4, ct).ConfigureAwait(false);
        if (rep[1] != 0) throw new ProxyHandshakeException($"SOCKS5: соединение отклонено (код {rep[1]})");
        int skip;
        if (rep[3] == 1) skip = 4 + 2;
        else if (rep[3] == 4) skip = 16 + 2;
        else if (rep[3] == 3)
        {
            var lb = await ReadExactAsync(s, 1, ct).ConfigureAwait(false);
            skip = lb[0] + 2;
        }
        else throw new ProxyHandshakeException("SOCKS5: неизвестный тип адреса");
        await ReadExactAsync(s, skip, ct).ConfigureAwait(false);
    }

    public static async Task Socks4HandshakeAsync(Stream s, string host, int port, ProxyProfile p, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(4);
        ms.WriteByte(1);
        ms.WriteByte((byte)(port >> 8));
        ms.WriteByte((byte)(port & 0xff));
        bool isIp = IPAddress.TryParse(host, out var tip) && tip.AddressFamily == AddressFamily.InterNetwork;
        if (isIp) ms.Write(tip!.GetAddressBytes());
        else ms.Write(new byte[] { 0, 0, 0, 1 });
        ms.Write(Encoding.UTF8.GetBytes(p.Username));
        ms.WriteByte(0);
        if (!isIp)
        {
            ms.Write(Encoding.ASCII.GetBytes(IdnMappingFor(host)));
            ms.WriteByte(0);
        }
        await s.WriteAsync(ms.ToArray(), ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);

        var rep = await ReadExactAsync(s, 8, ct).ConfigureAwait(false);
        if (rep[0] != 0 || rep[1] != 90)
            throw new ProxyHandshakeException($"SOCKS4: запрос отклонён (код {rep[1]})");
    }

    private static string IdnMappingFor(string host)
    {
        try
        {
            return new IdnMapping().GetAscii(host);
        }
        catch
        {
            return host;
        }
    }

    public static async Task<byte[]> ReadExactAsync(Stream s, int count, CancellationToken ct)
    {
        var buf = new byte[count];
        int read = 0;
        while (read < count)
        {
            int n = await s.ReadAsync(buf.AsMemory(read, count - read), ct).ConfigureAwait(false);
            if (n <= 0) throw new ProxyHandshakeException("Соединение закрыто прокси");
            read += n;
        }
        return buf;
    }

    public static async Task<string> ReadHeaderBlockAsync(Stream s, int max, CancellationToken ct)
    {
        var ms = new MemoryStream();
        var one = new byte[1];
        while (ms.Length < max)
        {
            int n = await s.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n <= 0) break;
            ms.WriteByte(one[0]);
            int len = (int)ms.Length;
            if (len >= 4)
            {
                var arr = ms.GetBuffer();
                if (arr[len - 4] == 13 && arr[len - 3] == 10 && arr[len - 2] == 13 && arr[len - 1] == 10)
                    break;
            }
        }
        return Encoding.Latin1.GetString(ms.ToArray());
    }

    public static bool TryParseStatus(string line, out int code, out string msg)
    {
        code = 0;
        msg = "";
        if (string.IsNullOrEmpty(line) || !line.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = line.Split(' ', 3);
        if (parts.Length < 2 || !int.TryParse(parts[1], out code)) return false;
        if (parts.Length == 3) msg = parts[2].Trim();
        return true;
    }
}
