using System.Net.Sockets;

namespace ProxyGate.Core;

/// Creates HttpClient instances whose TCP connect uses ProxyDialer.ConnectTcpAsync.
/// The default SocketsHttpHandler connect path fails with "Invalid argument" on some systems (for example, Wine).
public static class HttpClients
{
    public static HttpClient Create(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (ctx, ct) =>
            {
                var sock = await ProxyDialer.ConnectTcpAsync(ctx.DnsEndPoint.Host, ctx.DnsEndPoint.Port, ct).ConfigureAwait(false);
                return new NetworkStream(sock, ownsSocket: true);
            },
        };
        return new HttpClient(handler) { Timeout = timeout };
    }
}
