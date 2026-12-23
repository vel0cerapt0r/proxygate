using System.Net;
using System.Net.Sockets;
using System.Text;
using ProxyGate.Core;

// Offline check of the non-UI logic:
// 1. Text parser.
// 2. ProxyTester against local servers (HTTP proxy, SOCKS5 proxy, 407, closed port).

int failures = 0;
void Check(bool cond, string name)
{
    Console.WriteLine((cond ? "PASS " : "FAIL ") + name);
    if (!cond) failures++;
}

// ---------- parser ----------
var parsed = ProxyText.ParseList(
    "# comment line\n" +
    "1.2.3.4:8080\n" +
    "socks5=5.6.7.8:1080\n" +
    "socks=user1:pa:ss@example.org:9050\n" +
    "https://u2:p2@10.0.0.1:443\n" +
    "bad 999.1.2.3:80 and 1.2.3.4:8080 dup\n" +
    "9.9.9.9:70000\n" +
    "text 8.8.8.8:3128 trailing");

Check(parsed.Count == 5, "parser count = 5 (got " + parsed.Count + ")");
Check(parsed.Any(p => p.Kind == ProxyKind.Socks5 && p.Host == "5.6.7.8" && p.Port == 1080), "parser socks5=host:port");
var cred = parsed.FirstOrDefault(p => p.Host == "example.org");
Check(cred != null && cred.Kind == ProxyKind.Socks5 && cred.Username == "user1" && cred.Password == "pa:ss" && cred.Port == 9050, "parser socks=user:pass@host:port");
var https = parsed.FirstOrDefault(p => p.Host == "10.0.0.1");
Check(https != null && https.Kind == ProxyKind.Https && https.Username == "u2" && https.Password == "p2" && https.Port == 443, "parser https://user:pass@host:port");
Check(parsed.Any(p => p.Host == "8.8.8.8" && p.Port == 3128), "parser extracts address from free text");
Check(ProxyText.FormatPlain(parsed).Contains("socks5=5.6.7.8:1080"), "export format");
var more = ProxyText.Missing(parsed, ProxyText.ParseList("1.2.3.4:8080\n7.7.7.7:7777")).ToList();
Check(more.Count == 1 && more[0].Host == "7.7.7.7", "dedup on import");

// ---------- local test target ----------
var target = new TcpListener(IPAddress.Loopback, 0);
target.Start();
int targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
var targetTask = Task.Run(async () =>
{
    while (true)
    {
        TcpClient c;
        try { c = await target.AcceptTcpClientAsync(); } catch { break; }
        _ = Task.Run(async () =>
        {
            using (c)
            {
                var s = c.GetStream();
                var buf = new byte[8192];
                int n = await s.ReadAsync(buf);
                string req = Encoding.ASCII.GetString(buf, 0, n);
                var lines = req.Split("\r\n");
                var headers = new Dictionary<string, string>();
                foreach (var l in lines.Skip(1))
                {
                    int i = l.IndexOf(':');
                    if (i > 0) headers[l[..i]] = l[(i + 1)..].Trim();
                }
                var sb = new StringBuilder();
                sb.Append("{\"origin\":\"10.0.0.1\",\"headers\":{");
                bool first = true;
                foreach (var kv in headers)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('"').Append(kv.Key).Append("\":\"").Append(kv.Value.Replace("\"", "'")).Append('"');
                }
                sb.Append("}}");
                byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
                string head = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                await s.WriteAsync(Encoding.ASCII.GetBytes(head));
                await s.WriteAsync(body);
            }
        });
    }
});

// ---------- generic forwarding HTTP proxy ----------
// mode: "elite" (no extra header), "anon" (adds Via), "transparent" (adds X-Forwarded-For: 10.0.0.1), "auth" (needs Basic user:pass)
TcpListener StartHttpProxy(string mode)
{
    var l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    _ = Task.Run(async () =>
    {
        while (true)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(); } catch { break; }
            _ = Task.Run(async () =>
            {
                using (c)
                {
                    try
                    {
                        var s = c.GetStream();
                        var buf = new byte[8192];
                        int n = await s.ReadAsync(buf);
                        string req = Encoding.ASCII.GetString(buf, 0, n);
                        var lines = req.Split("\r\n");
                        var first = lines[0].Split(' ');
                        if (first.Length < 2 || first[0] != "GET") return;
                        if (mode == "auth")
                        {
                            bool ok = lines.Any(x => x.StartsWith("Proxy-Authorization: Basic ", StringComparison.OrdinalIgnoreCase)
                                && x.EndsWith(Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pass"))));
                            if (!ok)
                            {
                                await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"t\"\r\nContent-Length: 0\r\n\r\n"));
                                return;
                            }
                        }
                        var uri = new Uri(first[1]);
                        using var upstream = new TcpClient();
                        await upstream.ConnectAsync(IPAddress.Loopback, targetPort);
                        var us = upstream.GetStream();
                        var sb = new StringBuilder();
                        sb.Append("GET ").Append(uri.PathAndQuery).Append(" HTTP/1.1\r\n");
                        foreach (var l in lines.Skip(1))
                        {
                            if (l.Length == 0) continue;
                            if (l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)) continue;
                            sb.Append(l).Append("\r\n");
                        }
                        if (mode == "anon") sb.Append("Via: 1.1 testproxy\r\n");
                        if (mode == "transparent") sb.Append("X-Forwarded-For: 10.0.0.1\r\n");
                        sb.Append("\r\n");
                        await us.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
                        var resp = new MemoryStream();
                        var rb = new byte[8192];
                        int rn;
                        while ((rn = await us.ReadAsync(rb)) > 0) resp.Write(rb, 0, rn);
                        await s.WriteAsync(resp.ToArray());
                    }
                    catch
                    {
                        // ignore
                    }
                }
            });
        }
    });
    return l;
}

// ---------- minimal SOCKS5 proxy ----------
var socks = new TcpListener(IPAddress.Loopback, 0);
socks.Start();
int socksPort = ((IPEndPoint)socks.LocalEndpoint).Port;
_ = Task.Run(async () =>
{
    while (true)
    {
        TcpClient c;
        try { c = await socks.AcceptTcpClientAsync(); } catch { break; }
        _ = Task.Run(async () =>
        {
            using (c)
            {
                try
                {
                    var s = c.GetStream();
                    byte[] b = new byte[256];
                    int n = await s.ReadAsync(b);
                    if (b[0] != 5) return;
                    await s.WriteAsync(new byte[] { 5, 0 });
                    n = await s.ReadAsync(b);
                    // b: 5,1,0,atyp,...
                    string host;
                    int pos;
                    if (b[3] == 1) { host = new IPAddress(b.AsSpan(4, 4).ToArray()).ToString(); pos = 8; }
                    else if (b[3] == 3) { int len = b[4]; host = Encoding.ASCII.GetString(b, 5, len); pos = 5 + len; }
                    else return;
                    int port = (b[pos] << 8) | b[pos + 1];
                    using var upstream = new TcpClient();
                    await upstream.ConnectAsync(host, port);
                    await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 });
                    var us = upstream.GetStream();
                    var t1 = Task.Run(async () => { var bb = new byte[8192]; int r; try { while ((r = await s.ReadAsync(bb)) > 0) await us.WriteAsync(bb.AsMemory(0, r)); } catch { } try { upstream.Close(); } catch { } });
                    var bb2 = new byte[8192]; int r2;
                    try { while ((r2 = await us.ReadAsync(bb2)) > 0) await s.WriteAsync(bb2.AsMemory(0, r2)); } catch { }
                }
                catch
                {
                    // ignore
                }
            }
        });
    }
});

// ---------- tests ----------
var opt = new TestOptions { TestUrl = $"http://127.0.0.1:{targetPort}/get", TimeoutMs = 3000, RealIp = "10.0.0.1" };

var eliteL = StartHttpProxy("elite");
var r1 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)eliteL.LocalEndpoint).Port, Kind = ProxyKind.Http }, opt);
Check(r1.State == ProxyState.Elite && r1.ExitIp == "10.0.0.1" && r1.LatencyMs > 0, $"http elite proxy -> {r1.State} ({r1.Message})");

var anonL = StartHttpProxy("anon");
var r2 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)anonL.LocalEndpoint).Port, Kind = ProxyKind.Http }, opt);
Check(r2.State == ProxyState.Anonymous, $"http anonymous proxy -> {r2.State} ({r2.Message})");

var transL = StartHttpProxy("transparent");
var r3 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)transL.LocalEndpoint).Port, Kind = ProxyKind.Http }, opt);
Check(r3.State == ProxyState.Alive, $"http transparent proxy -> {r3.State} ({r3.Message})");

var authL = StartHttpProxy("auth");
var r4 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)authL.LocalEndpoint).Port, Kind = ProxyKind.Http }, opt);
Check(r4.State == ProxyState.Private, $"http proxy without credentials -> {r4.State} ({r4.Message})");
var r5 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)authL.LocalEndpoint).Port, Kind = ProxyKind.Http, Username = "user", Password = "pass" }, opt);
Check(r5.State == ProxyState.Elite, $"http proxy with credentials -> {r5.State} ({r5.Message})");

var r6 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = socksPort, Kind = ProxyKind.Socks5 }, opt);
Check(r6.State == ProxyState.Socks5 && r6.ExitIp == "10.0.0.1", $"socks5 proxy -> {r6.State} ({r6.Message})");

var r7 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)anonL.LocalEndpoint).Port, Kind = ProxyKind.Https }, opt);
Check(r7.State == ProxyState.Dead, $"CONNECT to non-CONNECT proxy is dead -> {r7.State} ({r7.Message})");

var closed = new TcpListener(IPAddress.Loopback, 0);
closed.Start();
int closedPort = ((IPEndPoint)closed.LocalEndpoint).Port;
closed.Stop();
var r8 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = closedPort, Kind = ProxyKind.Http }, opt);
Check(r8.State == ProxyState.Dead, $"closed port -> {r8.State} ({r8.Message})");

var r9 = await ProxyTester.TestAsync(new ProxyProfile { Host = "127.0.0.1", Port = ((IPEndPoint)anonL.LocalEndpoint).Port, Kind = ProxyKind.Http }, new TestOptions { TestUrl = "not a url", TimeoutMs = 1000 });
Check(r9.State == ProxyState.Dead, "bad test url -> dead");

var directIp = await ProxyTester.ProbeDirectAsync(opt);
Check(directIp == "10.0.0.1", "direct probe reads origin");

// store round-trip
var tmpDir = Path.Combine(Path.GetTempPath(), "pgcheck_" + Guid.NewGuid().ToString("N"));
var store = new ProfileStore(tmpDir);
store.SaveProfiles(parsed);
var loaded = store.LoadProfiles();
Check(loaded.Count == parsed.Count && loaded[0].Kind == parsed[0].Kind && loaded.Any(p => p.Password == "pa:ss"), "store round-trip");


// ---------- new: sources catalog ----------
var srcs = ProxySourceCatalog.FromLines(new[]
{
    "http|https://example.com/http.txt",
    "socks5|https://example.com/socks5.txt",
    "# comment",
    "https://example.com/plain.txt",
    "not a url",
    "http|https://example.com/http.txt",
});
Check(srcs.Count == 3 && srcs[0].Kind == ProxyKind.Http && srcs[1].Kind == ProxyKind.Socks5 && srcs[2].Kind == ProxyKind.Http && srcs[2].Name == "example.com", "legacy source lines parse/dedup");
Check(ProxySourceCatalog.Defaults.Length >= 20 && ProxySourceCatalog.DefaultSources().Count == ProxySourceCatalog.Defaults.Length, "default sources are valid");
var defs = ProxySourceCatalog.DefaultSources();
Check(defs.All(d => ProxySourceCatalog.IsValidUrl(d.Url) && d.Enabled && d.RefreshMinutes > 0 && d.Name.Length > 0 && !d.Name.Contains("://")), "built-in sources have a name and a refresh schedule");
Check(defs.Select(d => d.Kind + "|" + d.Url).Distinct().Count() == defs.Count, "built-in sources are unique");
Check(new[] { ProxyKind.Http, ProxyKind.Https, ProxyKind.Socks4, ProxyKind.Socks5 }.All(k => defs.Any(d => d.Kind == k)), "built-in sources cover all proxy kinds");
var freshSettings = ProxySourceCatalog.EnsureSources(new AppSettings());
Check(freshSettings.Sources.Count == defs.Count && freshSettings.Sources.All(s => s.RefreshMinutes > 0 && s.Enabled) && freshSettings.ProxySources == null, "fresh settings get built-in sources with a refresh schedule");
var proxiflyDefs = defs.Where(d => d.Url.Contains("/proxifly/")).ToList();
var scrapeDefs = defs.Where(d => d.Url.Contains("/proxyscrape/")).ToList();
var proxmintDefs = defs.Where(d => d.Url.Contains("/proxmint/")).ToList();
Check(proxiflyDefs.Count == 3 && proxiflyDefs.All(d => d.RefreshMinutes == 10) && scrapeDefs.Count == 4 && scrapeDefs.All(d => d.RefreshMinutes == 10) && proxmintDefs.Count == 4 && proxmintDefs.All(d => d.RefreshMinutes == 30), "built-in refresh intervals depend on the provider");
Check(defs.Any(d => d.Url == "https://spys.me/proxy.txt" && d.Kind == ProxyKind.Http) && defs.Any(d => d.Url == "https://spys.me/socks.txt" && d.Kind == ProxyKind.Socks5), "spys.me lists are built in");
var spysParsed = ProxyText.ParseList("Proxy list (#400) updated at Tue, 22 Dec 26 08:58:01 +0300\nSocks proxy=https://spys.me/socks.txt\nIP address:Port CountryCode-Anonymity-SSL\n103.18.78.229:8080 ID-N-S + \n5.6.7.8:3128 RU-H! - \n");
Check(spysParsed.Count == 2 && spysParsed[0].Host == "103.18.78.229" && spysParsed[0].Port == 8080 && spysParsed[0].Kind == ProxyKind.Http && spysParsed[1].Port == 3128, $"spys.me text format parses (count={spysParsed.Count})");
var socksPlain = ProxyText.ParseList("1.2.3.4:1080\n5.6.7.8:1080", ProxyKind.Socks5);
Check(socksPlain.Count == 2 && socksPlain.All(x => x.Kind == ProxyKind.Socks5), "default kind for plain list");

// ---------- new: custom sources (URL, Basic auth, schedule) ----------
var legacy = new AppSettings
{
    ProxySources = new List<string> { "socks5|https://example.com/s.txt", "https://example.com/p.txt" },
    Sources = new List<ProxySourceDef>(),
};
ProxySourceCatalog.EnsureSources(legacy);
Check(legacy.Sources.Count == 2 && legacy.Sources[0].Kind == ProxyKind.Socks5 && legacy.Sources[1].Kind == ProxyKind.Http && legacy.ProxySources == null, "legacy sources migrate to structured definitions");
var emptySources = new AppSettings { Sources = new List<ProxySourceDef>(), ProxySources = null };
ProxySourceCatalog.EnsureSources(emptySources);
Check(emptySources.Sources.Count == 0, "deleted sources stay deleted after reload");
var storeDir2 = Path.Combine(tmpDir, "legacy_settings");
Directory.CreateDirectory(storeDir2);
File.WriteAllText(Path.Combine(storeDir2, "settings.json"), "{\"ProxySources\":[\"socks5|https://example.com/s.txt\"]}");
var legacyLoaded = new ProfileStore(storeDir2).LoadSettings();
Check(legacyLoaded.Sources.Count == 1 && legacyLoaded.Sources[0].Url == "https://example.com/s.txt" && legacyLoaded.Sources[0].Kind == ProxyKind.Socks5, "old settings.json migrates sources");
var oldDefaults = new AppSettings
{
    ProxySources = new List<string>
    {
        "http|https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/http.txt",
        "socks5|https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/socks5.txt",
        "https://example.com/custom.txt",
    },
    Sources = new List<ProxySourceDef>(),
};
ProxySourceCatalog.EnsureSources(oldDefaults);
Check(oldDefaults.Sources.Count == 3 && oldDefaults.Sources[0].Name == "TheSpeedX HTTP" && oldDefaults.Sources[0].RefreshMinutes == 60 && oldDefaults.Sources[1].RefreshMinutes == 60, "migrated built-in sources get a name and hourly refresh");
Check(oldDefaults.Sources[2].RefreshMinutes == 0 && oldDefaults.Sources[2].Name == "example.com", "custom legacy source stays manual");

var dueDef = new ProxySourceDef { Url = "https://example.com/a.txt", RefreshMinutes = 60 };
var nowUtc = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
Check(ProxySourceCatalog.IsDue(dueDef, nowUtc), "scheduled source not loaded yet is due");
dueDef.LastLoadedUtc = nowUtc.AddMinutes(-30).ToString("O");
Check(!ProxySourceCatalog.IsDue(dueDef, nowUtc), "scheduled source not due before interval");
dueDef.LastLoadedUtc = nowUtc.AddMinutes(-60).ToString("O");
Check(ProxySourceCatalog.IsDue(dueDef, nowUtc), "scheduled source due at interval");
dueDef.RefreshMinutes = 0;
Check(!ProxySourceCatalog.IsDue(dueDef, nowUtc), "manual source is never due");
dueDef.RefreshMinutes = 60;
dueDef.Enabled = false;
Check(!ProxySourceCatalog.IsDue(dueDef, nowUtc), "disabled source is not due");
var jitDef = new ProxySourceDef { Url = "https://example.com/jitter.txt", RefreshMinutes = 60 };
int jitOff = ProxySourceCatalog.JitterOffset(jitDef, 5);
Check(jitOff >= 0 && jitOff < 5 && ProxySourceCatalog.JitterOffset(jitDef, 5) == jitOff && ProxySourceCatalog.JitterOffset(jitDef, 0) == 0, $"jitter offset is stable and in range ({jitOff})");
jitDef.LastLoadedUtc = nowUtc.AddMinutes(-(60 + jitOff - 1)).ToString("O");
Check(!ProxySourceCatalog.IsDue(jitDef, nowUtc, 5), "jitter: not due one minute before interval + offset");
jitDef.LastLoadedUtc = nowUtc.AddMinutes(-(60 + jitOff)).ToString("O");
Check(ProxySourceCatalog.IsDue(jitDef, nowUtc, 5), "jitter: due at interval + offset");
var fallbackDef = new ProxySourceDef { Url = "https://example.com/fb.txt", RefreshMinutes = 60 };
Check(ProxySourceCatalog.IsDue(fallbackDef, nowUtc), "never loaded source is due without fallback");
Check(!ProxySourceCatalog.IsDue(fallbackDef, nowUtc, 0, nowUtc.AddMinutes(-30)), "fallback: never loaded source not due before interval");
Check(ProxySourceCatalog.IsDue(fallbackDef, nowUtc, 0, nowUtc.AddMinutes(-60)), "fallback: never loaded source due at interval");
Check(ProxySourceCatalog.FormatSchedule(0) == "вручную" && ProxySourceCatalog.FormatSchedule(15) == "каждые 15 мин" && ProxySourceCatalog.FormatSchedule(60) == "каждые 1 ч" && ProxySourceCatalog.FormatSchedule(1440) == "каждые 1 сут", "schedule text");
Check(!ProxySourceCatalog.IsValidUrl("ftp://x") && !ProxySourceCatalog.IsValidUrl("not a url") && ProxySourceCatalog.IsValidUrl("https://example.com/a.txt"), "source URL validation");

var srcSrv = new TcpListener(IPAddress.Loopback, 0);
srcSrv.Start();
int srcPort = ((IPEndPoint)srcSrv.LocalEndpoint).Port;
_ = Task.Run(async () =>
{
    while (true)
    {
        TcpClient c;
        try { c = await srcSrv.AcceptTcpClientAsync(); } catch { break; }
        _ = Task.Run(async () =>
        {
            using (c)
            {
                try
                {
                    var s = c.GetStream();
                    var buf = new byte[8192];
                    int n = await s.ReadAsync(buf);
                    string req = Encoding.ASCII.GetString(buf, 0, n);
                    string expected = "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("user:pass"));
                    bool ok = req.Split("\r\n").Any(l => l.Equals(expected, StringComparison.OrdinalIgnoreCase));
                    if (ok)
                    {
                        byte[] body = Encoding.UTF8.GetBytes("# list\n1.2.3.4:8080\n5.6.7.8:3128\n");
                        string head = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
                        await s.WriteAsync(body);
                    }
                    else
                    {
                        await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                    }
                }
                catch
                {
                    // ignore
                }
            }
        });
    }
});
using var srcHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
var okFetch = await ProxySourceFetcher.FetchAsync(srcHttp, new ProxySourceDef
{
    Url = $"http://127.0.0.1:{srcPort}/http.txt", Kind = ProxyKind.Socks5, Username = "user", Password = "pass",
});
Check(okFetch.Error == "" && okFetch.List.Count == 2 && okFetch.List.All(p => p.Kind == ProxyKind.Socks5) && okFetch.List[0].Host == "1.2.3.4" && okFetch.List[0].Port == 8080, $"source fetch with basic auth -> error='{okFetch.Error}' count={okFetch.List.Count}");
var noAuthFetch = await ProxySourceFetcher.FetchAsync(srcHttp, new ProxySourceDef { Url = $"http://127.0.0.1:{srcPort}/http.txt" });
Check(noAuthFetch.Error.Contains("401") && noAuthFetch.List.Count == 0, $"source fetch without credentials -> {noAuthFetch.Error}");
var urlCredsFetch = await ProxySourceFetcher.FetchAsync(srcHttp, new ProxySourceDef { Url = $"http://user:pass@127.0.0.1:{srcPort}/http.txt" });
Check(urlCredsFetch.Error == "" && urlCredsFetch.List.Count == 2, $"source fetch with credentials in URL -> {urlCredsFetch.Error}");
srcSrv.Stop();

// ---------- new: conditional requests (ETag -> 304) ----------
var etagSrv = new TcpListener(IPAddress.Loopback, 0);
etagSrv.Start();
int etagPort = ((IPEndPoint)etagSrv.LocalEndpoint).Port;
_ = Task.Run(async () =>
{
    while (true)
    {
        TcpClient c;
        try { c = await etagSrv.AcceptTcpClientAsync(); } catch { break; }
        _ = Task.Run(async () =>
        {
            using (c)
            {
                try
                {
                    var s = c.GetStream();
                    var buf = new byte[8192];
                    int n = await s.ReadAsync(buf);
                    string req = Encoding.ASCII.GetString(buf, 0, n);
                    bool cached = req.Split("\r\n").Any(l => l.Equals("If-None-Match: \"v1\"", StringComparison.OrdinalIgnoreCase));
                    if (cached)
                    {
                        await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 304 Not Modified\r\nETag: \"v1\"\r\nConnection: close\r\n\r\n"));
                    }
                    else
                    {
                        byte[] body = Encoding.UTF8.GetBytes("1.2.3.4:8080\n");
                        string head = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nETag: \"v1\"\r\nLast-Modified: Mon, 21 Dec 2026 10:00:00 GMT\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
                        await s.WriteAsync(body);
                    }
                }
                catch
                {
                    // ignore
                }
            }
        });
    }
});
using var etagHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
var etagDef = new ProxySourceDef { Url = $"http://127.0.0.1:{etagPort}/list.txt" };
var firstFetch = await ProxySourceFetcher.FetchAsync(etagHttp, etagDef);
Check(firstFetch.Error == "" && !firstFetch.NotModified && firstFetch.List.Count == 1 && firstFetch.ETag == "\"v1\"" && firstFetch.LastModified != null, $"fetch returns validators: etag={firstFetch.ETag} lm={firstFetch.LastModified} error={firstFetch.Error}");
etagDef.ETag = firstFetch.ETag ?? "";
etagDef.LastModified = firstFetch.LastModified ?? "";
var secondFetch = await ProxySourceFetcher.FetchAsync(etagHttp, etagDef);
Check(secondFetch.Error == "" && secondFetch.NotModified && secondFetch.List.Count == 0, $"conditional fetch returns 304: notModified={secondFetch.NotModified} error={secondFetch.Error}");
etagSrv.Stop();

// ---------- new: list cleanup (stale proxies, limit, dead/unchecked) ----------
var cl = new List<ProxyProfile>
{
    new() { Host = "1.1.1.1", Port = 80, Kind = ProxyKind.Http, Source = "https://a/list.txt" },
    new() { Host = "2.2.2.2", Port = 80, Kind = ProxyKind.Http, Source = "https://a/list.txt", MissCount = 1 },
    new() { Host = "3.3.3.3", Port = 80, Kind = ProxyKind.Http, Source = "https://d/list.txt" },
    new() { Host = "4.4.4.4", Port = 80, Kind = ProxyKind.Http },
    new() { Host = "5.5.5.5", Port = 80, Kind = ProxyKind.Http, Source = "https://a/list.txt" },
};
var fetchedA = new FetchedSource("https://a/list.txt", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ProxyCleanup.Key(cl[0]) }, false);
var fetchedB = new FetchedSource("https://b/list.txt", new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ProxyCleanup.Key(cl[4]) }, false);
int missRemoved = ProxyCleanup.ApplyMisses(cl, new[] { fetchedA, fetchedB }, 2, null);
Check(missRemoved == 1 && cl.Count == 4 && cl.All(p => p.Host != "2.2.2.2"), $"stale proxy removed after N misses (removed={missRemoved}, left={cl.Count})");
Check(cl.First(p => p.Host == "1.1.1.1").MissCount == 0 && cl.First(p => p.Host == "5.5.5.5").MissCount == 0, "present proxy and proxy listed by another source reset misses");
Check(cl.First(p => p.Host == "3.3.3.3").MissCount == 0 && cl.Any(p => p.Host == "4.4.4.4"), "unfetched and manual proxies are untouched");
cl.First(p => p.Host == "3.3.3.3").Source = "https://b/list.txt";
cl.First(p => p.Host == "3.3.3.3").MissCount = 5;
int nmRemoved = ProxyCleanup.ApplyMisses(cl, new[] { new FetchedSource("https://b/list.txt", new HashSet<string>(), true) }, 2, null);
Check(nmRemoved == 0 && cl.First(p => p.Host == "3.3.3.3").MissCount == 0, "not modified source resets misses");
var act = new List<ProxyProfile> { new() { Id = "act", Host = "9.9.9.9", Port = 80, Source = "https://c/list.txt", MissCount = 9 } };
int actRemoved = ProxyCleanup.ApplyMisses(act, new[] { new FetchedSource("https://c/list.txt", new HashSet<string>(), false) }, 2, "act");
Check(actRemoved == 0 && act.Count == 1 && act[0].MissCount == 10, "active proxy survives stale cleanup");
var zeros = new List<ProxyProfile> { new() { Host = "8.8.8.8", Port = 80, Source = "https://c/list.txt" } };
Check(ProxyCleanup.ApplyMisses(zeros, new[] { new FetchedSource("https://c/list.txt", new HashSet<string>(), false) }, 0, null) == 0 && zeros.Count == 1, "stale cleanup disabled when 0");
var mix = new List<ProxyProfile>
{
    new() { Id = "w1", Host = "1.0.0.1", State = ProxyState.Elite, LatencyMs = 300 },
    new() { Id = "w2", Host = "1.0.0.2", State = ProxyState.Alive, LatencyMs = 100 },
    new() { Id = "u1", Host = "1.0.0.3", State = ProxyState.Unknown },
    new() { Id = "p1", Host = "1.0.0.4", State = ProxyState.Private },
    new() { Id = "d1", Host = "1.0.0.5", State = ProxyState.Dead, LatencyMs = 50 },
};
Check(ProxyCleanup.TrimToLimit(mix, 2, "w1") == 3 && mix.Count == 2 && mix.All(p => p.State is ProxyState.Elite or ProxyState.Alive), $"limit trims dead/private/unchecked first (left={mix.Count})");
var mixLimitActive = new List<ProxyProfile> { new() { Id = "act", State = ProxyState.Alive, LatencyMs = 500 }, new() { Id = "x", State = ProxyState.Unknown } };
Check(ProxyCleanup.TrimToLimit(mixLimitActive, 1, "act") == 1 && mixLimitActive.Count == 1 && mixLimitActive[0].Id == "act", "limit keeps the active proxy");
var mix2 = new List<ProxyProfile>
{
    new() { Id = "a", State = ProxyState.Dead, LastChecked = "2026-01-01 10:00:00" },
    new() { Id = "b", State = ProxyState.Dead, LastChecked = "2026-01-09 10:00:00" },
    new() { Id = "c", State = ProxyState.Unknown },
};
int oldDead = ProxyCleanup.RemoveDeadOlderThan(mix2, 7, new DateTime(2026, 1, 10, 12, 0, 0));
Check(oldDead == 1 && mix2.Count == 2 && mix2.All(p => p.Id != "a"), "remove dead older than N days");
Check(ProxyCleanup.RemoveDead(mix2) == 1 && mix2.Count == 1 && mix2[0].Id == "c", "remove dead");
Check(ProxyCleanup.RemoveUnchecked(mix2) == 1 && mix2.Count == 0, "remove unchecked");

// ---------- new: proxy selection rules (countries, kind, latency) ----------
Check(ProxySelector.CountryAllowed("US", "us, de", "") && ProxySelector.CountryAllowed("DE", "US DE", "") && !ProxySelector.CountryAllowed("FR", "US, DE", ""), "country allow list");
Check(ProxySelector.CountryAllowed("FR", "", "") && !ProxySelector.CountryAllowed("FR", "", "CN, FR") && ProxySelector.CountryAllowed("DE", "", "CN, FR"), "country deny list");
Check(!ProxySelector.CountryAllowed("", "US", "") && ProxySelector.CountryAllowed("", "", "") && !ProxySelector.CountryAllowed("US", "US", "US"), "empty country and deny-over-allow rules");
Check(ProxySelector.ParseKind("") == null && ProxySelector.ParseKind("SOCKS5") == ProxyKind.Socks5 && ProxySelector.ParseKind("bad") == null, "kind text");
var sel = new AppSettings();
var sp1 = new ProxyProfile { Id = "1", Country = "DE", Kind = ProxyKind.Http, State = ProxyState.Alive, LatencyMs = 0 };
var sp2 = new ProxyProfile { Id = "2", Country = "US", Kind = ProxyKind.Socks5, State = ProxyState.Elite, LatencyMs = 120 };
var sp3 = new ProxyProfile { Id = "3", Country = "US", Kind = ProxyKind.Http, State = ProxyState.Alive, LatencyMs = 250 };
var sp4 = new ProxyProfile { Id = "4", Country = "US", Kind = ProxyKind.Http, State = ProxyState.Dead, LatencyMs = 10 };
var selList = new List<ProxyProfile> { sp1, sp2, sp3, sp4 };
Check(ProxySelector.PickNext(selList, null, sel)?.Id == "2", "pick best: lowest latency first (0 ms treated as unknown)");
Check(ProxySelector.PickNext(selList, "2", sel)?.Id == "3" && ProxySelector.PickNext(selList, "3", sel)?.Id == "1" && ProxySelector.PickNext(selList, "1", sel)?.Id == "2", "pick next: round-robin in latency order");
sel.AllowedCountries = "US";
Check(ProxySelector.PickNext(selList, null, sel)?.Id == "2" && ProxySelector.PickNext(selList, "2", sel)?.Id == "3" && ProxySelector.PickNext(selList, "3", sel)?.Id == "2", "pick respects allowed countries");
sel.AllowedCountries = "";
sel.ExcludedCountries = "US";
Check(ProxySelector.PickNext(selList, null, sel)?.Id == "1", "pick respects excluded countries");
sel.ExcludedCountries = "";
sel.OnlyKind = "socks5";
Check(ProxySelector.PickNext(selList, null, sel)?.Id == "2" && ProxySelector.PickNext(selList, "2", sel) == null, "pick respects kind and returns null when only current fits");
sel.OnlyKind = "";
sel.PreferLowestLatency = false;
Check(ProxySelector.PickNext(selList, null, sel)?.Id == "1" && ProxySelector.PickNext(selList, "1", sel)?.Id == "2", "pick by list order when latency preference is off");
sel.AllowedCountries = "FR";
Check(ProxySelector.PickNext(selList, null, sel) == null, "pick returns null when no proxy matches rules");
var rulesText = ProxySelector.DescribeRules(new AppSettings { AllowedCountries = "US, DE", ExcludedCountries = "CN", OnlyKind = "socks5" });
Check(rulesText.Contains("по задержке") && rulesText.Contains("страны: DE, US") && rulesText.Contains("кроме: CN") && rulesText.Contains("тип: SOCKS5"), "rules text: " + rulesText);

// ---------- new: GeoDb ----------
var geo = new GeoDb();
geo.LoadFromCsv("start,end,country\n1.0.0.0,1.0.0.255,AU\n1.0.1.0,1.0.3.255,CN\n1.0.4.0,1.0.7.255,AU\n10.0.0.0,10.255.255.255,ZZ\n");
Check(geo.Count == 4, "geo csv parsed (got " + geo.Count + ")");
Check(geo.Lookup("1.0.1.5") == "CN" && geo.Lookup("1.0.0.1") == "AU" && geo.Lookup("1.0.7.255") == "AU", "geo lookups");
Check(geo.Lookup("8.8.8.8") == "" && geo.Lookup("not-an-ip") == "" && geo.Lookup("") == "", "geo misses");
var geoUnsorted = new GeoDb();
geoUnsorted.LoadFromCsv("10.0.4.0,10.0.7.255,DE\n10.0.0.0,10.0.3.255,FR\n");
Check(geoUnsorted.Lookup("10.0.1.1") == "FR" && geoUnsorted.Lookup("10.0.6.6") == "DE", "geo unsorted input");
Check(GeoDb.CountryName("de") == "Германия" && GeoDb.CountryName("XX") == "XX" && GeoDb.CountryName("") == "", "geo country names");

Check(ProxyTester.IsCertificateTrusted(System.Net.Security.SslPolicyErrors.None) &&
    !ProxyTester.IsCertificateTrusted(System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors) &&
    !ProxyTester.IsCertificateTrusted(System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch) &&
    !ProxyTester.IsCertificateTrusted(System.Net.Security.SslPolicyErrors.RemoteCertificateNotAvailable),
    "TLS rejects untrusted and hostname-mismatched certificates");

// ---------- new: updates ----------
Check(Updates.IsNewer("1.1.0", "1.0.0") && Updates.IsNewer("v2.0", "1.9.9") && !Updates.IsNewer("1.0.0", "1.0.0") && !Updates.IsNewer("1.0.0", "1.0.1"), "version compare");
Check(Updates.IsNewer("1.2.0-beta", "1.1.0") && !Updates.IsNewer("bad", "1.0.0"), "version compare edge cases");
var validUpdateSha = new string('A', 64);
var man = Updates.ParseManifest($"{{\"version\":\"1.2.0\",\"url\":\"https://example.com/ProxyGate.exe\",\"sha256\":\"{validUpdateSha}\",\"notes\":\"n\"}}");
Check(man != null && man.Version == "1.2.0" && man.Sha256 == validUpdateSha, "manifest parse with required sha256");
Check(Updates.ParseManifest("{\"version\":\"1.2.0\",\"url\":\"https://example.com/ProxyGate.exe\",\"sha256\":\"AB\"}") == null, "manifest rejects short sha256");
Check(Updates.ParseManifest($"{{\"version\":\"1.2.0\",\"url\":\"http://example.com/ProxyGate.exe\",\"sha256\":\"{validUpdateSha}\"}}") == null, "manifest rejects non-HTTPS update");
Check(Updates.ParseManifest("{\"version\":\"1.2.0\",\"url\":\"https://example.com/ProxyGate.exe\"}") == null, "manifest rejects missing sha256");
Check(Updates.ParseManifest("{\"version\":\"1.2.0\",\"url\":\"ftp://x\"}") == null && Updates.ParseManifest("nope") == null && Updates.ParseManifest("") == null, "manifest rejects bad input");
var tmpExe = Path.Combine(tmpDir, "sha.bin");
File.WriteAllText(tmpExe, "hello");
var sha = Updates.Sha256OfFile(tmpExe);
Check(sha == "2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824", "sha256 of file");

// ---------- new: local proxy server ----------
async Task<string> ProxyHttpGetAsync(int proxyPort, string url)
{
    using var c = new TcpClient();
    await c.ConnectAsync(IPAddress.Loopback, proxyPort);
    var st = c.GetStream();
    await st.WriteAsync(Encoding.ASCII.GetBytes($"GET {url} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"));
    using var cts = new CancellationTokenSource(5000);
    var ms2 = new MemoryStream(); var b2 = new byte[8192]; int n2;
    while ((n2 = await st.ReadAsync(b2, cts.Token)) > 0) ms2.Write(b2, 0, n2);
    return Encoding.UTF8.GetString(ms2.ToArray());
}

var local = new LocalProxyServer();
local.Start(0, 0, () => null);
int localHttp = local.HttpPort, localSocks = local.SocksPort;
string localUrl = $"http://127.0.0.1:{targetPort}/get";

var lr1 = await ProxyHttpGetAsync(localHttp, localUrl);
Check(lr1.StartsWith("HTTP/1.1 200") && lr1.Contains("\"origin\":\"10.0.0.1\"") && lr1.Contains("\"Host\":\"127.0.0.1\""), "local HTTP proxy (direct upstream) " + lr1.Split("\r\n")[0]);

// CONNECT tunnel through local proxy
{
    using var c = new TcpClient();
    await c.ConnectAsync(IPAddress.Loopback, localHttp);
    var st = c.GetStream();
    await st.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT 127.0.0.1:{targetPort} HTTP/1.1\r\nHost: 127.0.0.1:{targetPort}\r\n\r\n"));
    var head = new List<byte>();
    var one = new byte[1];
    while (head.Count < 4096)
    {
        int n = await st.ReadAsync(one.AsMemory(0, 1));
        if (n <= 0) break;
        head.Add(one[0]);
        if (head.Count >= 4 && head[^4] == 13 && head[^3] == 10 && head[^2] == 13 && head[^1] == 10) break;
    }
    string headText = Encoding.ASCII.GetString(head.ToArray());
    await st.WriteAsync(Encoding.ASCII.GetBytes("GET /get HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"));
    var ms3 = new MemoryStream(); var b3 = new byte[8192]; int n3;
    using var cts3 = new CancellationTokenSource(5000);
    while ((n3 = await st.ReadAsync(b3, cts3.Token)) > 0) ms3.Write(b3, 0, n3);
    string tunnelResp = Encoding.UTF8.GetString(ms3.ToArray());
    Check(headText.StartsWith("HTTP/1.1 200") && tunnelResp.Contains("\"origin\":\"10.0.0.1\""), "local proxy CONNECT tunnel");
}

// SOCKS5 through local server
{
    using var c = new TcpClient();
    await c.ConnectAsync(IPAddress.Loopback, localSocks);
    var st = c.GetStream();
    await st.WriteAsync(new byte[] { 5, 1, 0 });
    var g = new byte[2]; await st.ReadExactlyAsync(g); // no-auth accepted
    Check(g[0] == 5 && g[1] == 0, "local SOCKS5 greeting");
    var reqb = new List<byte> { 5, 1, 0, 1, 127, 0, 0, 1, (byte)(targetPort >> 8), (byte)(targetPort & 0xff) };
    await st.WriteAsync(reqb.ToArray());
    var rep = new byte[10]; await st.ReadExactlyAsync(rep);
    Check(rep[1] == 0, "local SOCKS5 connect reply");
    await st.WriteAsync(Encoding.ASCII.GetBytes("GET /get HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"));
    var ms4 = new MemoryStream(); var b4 = new byte[8192]; int n4;
    using var cts4 = new CancellationTokenSource(5000);
    while ((n4 = await st.ReadAsync(b4, cts4.Token)) > 0) ms4.Write(b4, 0, n4);
    string socksResp = Encoding.UTF8.GetString(ms4.ToArray());
    Check(socksResp.Contains("\"origin\":\"10.0.0.1\""), "local SOCKS5 forwards to target");
}

// local HTTP proxy with upstream HTTP proxy (anonymous) -> Via header must reach the target
local.Stop();
var local2 = new LocalProxyServer();
var anonPort = ((IPEndPoint)anonL.LocalEndpoint).Port;
local2.Start(0, 0, () => new ProxyProfile { Host = "127.0.0.1", Port = anonPort, Kind = ProxyKind.Http });
var lr2 = await ProxyHttpGetAsync(local2.HttpPort, localUrl);
Check(lr2.Contains("\"Via\":\"1.1 testproxy\"") && lr2.Contains("\"origin\":\"10.0.0.1\""), "local HTTP proxy -> upstream HTTP proxy (Via present)");
local2.Stop();

var local3 = new LocalProxyServer();
local3.Start(0, 0, () => new ProxyProfile { Host = "127.0.0.1", Port = socksPort, Kind = ProxyKind.Socks5 });
var lr3 = await ProxyHttpGetAsync(local3.HttpPort, localUrl);
Check(lr3.Contains("\"origin\":\"10.0.0.1\"") && lr3.StartsWith("HTTP/1.1 200"), "local HTTP proxy -> upstream SOCKS5");
local3.Stop();
Check(local3.BytesUp + local3.BytesDown > 0, "local proxy traffic counters");

// CONNECT through upstream SOCKS5 (used by SOCKS clients over local proxy when upstream is SOCKS)
var local4 = new LocalProxyServer();
local4.Start(0, 0, () => new ProxyProfile { Host = "127.0.0.1", Port = socksPort, Kind = ProxyKind.Socks5 });
{
    using var c = new TcpClient();
    await c.ConnectAsync(IPAddress.Loopback, local4.HttpPort);
    var st = c.GetStream();
    await st.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT 127.0.0.1:{targetPort} HTTP/1.1\r\nHost: 127.0.0.1:{targetPort}\r\n\r\n"));
    var one = new byte[1]; var head = new List<byte>();
    while (head.Count < 4096)
    {
        int n = await st.ReadAsync(one.AsMemory(0, 1));
        if (n <= 0) break; head.Add(one[0]);
        if (head.Count >= 4 && head[^4] == 13 && head[^3] == 10 && head[^2] == 13 && head[^1] == 10) break;
    }
    await st.WriteAsync(Encoding.ASCII.GetBytes("GET /get HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"));
    var ms5 = new MemoryStream(); var b5 = new byte[8192]; int n5;
    using var cts5 = new CancellationTokenSource(5000);
    while ((n5 = await st.ReadAsync(b5, cts5.Token)) > 0) ms5.Write(b5, 0, n5);
    Check(Encoding.ASCII.GetString(head.ToArray()).StartsWith("HTTP/1.1 200") && Encoding.UTF8.GetString(ms5.ToArray()).Contains("\"origin\":\"10.0.0.1\""), "local proxy CONNECT -> upstream SOCKS5");
}
local4.Stop();


// ---------- connection check: pure analysis ----------
KeyValuePair<string, string> Kv(string k, string v) => new(k, v);
var geoC = new GeoDb();
geoC.LoadFromCsv("10.0.0.0,10.0.0.255,ZZ\n8.8.8.0,8.8.8.255,US\n1.1.1.0,1.1.1.255,AU\n");
var pProxy = new ProxyProfile { Name = "p", Host = "9.9.9.9", Port = 8080, Kind = ProxyKind.Http };

var eliteRes = new TestResult(ProxyState.Elite, 120, "8.8.8.8", "ok", new List<KeyValuePair<string, string>> { Kv("Host", "x"), Kv("User-Agent", "ua") });
var rep1 = ConnectionChecker.Analyze(pProxy, eliteRes, "1.1.1.1", new[] { "192.168.1.1" }, geoC, true, true, "http://httpbin.org/get");
Check(rep1.ViaProxy && rep1.ProxyReachable && rep1.ExitCountry == "US" && rep1.DirectCountry == "AU" && rep1.ExitIp == "8.8.8.8", "conn: elite ip/countries");
Check(!rep1.HasLeaks && rep1.Summary.Contains("Утечек не найдено"), "conn: elite clean summary");
Check(rep1.Notes.Any(n => n.Contains("192.168.1.1")), "conn: local dns becomes a note when proxy dns works");
Check(ConnectionChecker.FormatReport(rep1).Contains("IP через прокси:   8.8.8.8 (США, US)"), "conn: report shows exit ip + country");

var transRes = new TestResult(ProxyState.Alive, 130, "1.1.1.1", "ok", new List<KeyValuePair<string, string>> { Kv("X-Forwarded-For", "1.1.1.1"), Kv("Via", "1.1 proxy") });
var rep2 = ConnectionChecker.Analyze(pProxy, transRes, "1.1.1.1", new[] { "8.8.8.8" }, geoC, false, true, "http://httpbin.org/get");
Check(rep2.HasLeaks && rep2.LeakWarnings.Count == 3, "conn: same ip + header leak + dns = 3 warnings (got " + rep2.LeakWarnings.Count + ")");
Check(rep2.LeakWarnings.Any(w => w.Contains("не изменился")) && rep2.LeakWarnings.Any(w => w.Contains("X-Forwarded-For: 1.1.1.1")), "conn: leak warning texts");
Check(rep2.LeakWarnings.Any(w => w.Contains("DNS через прокси не подтверждён")), "conn: dns warning");
Check(rep2.ProxyHeaderNames.Contains("Via") && rep2.ProxyHeaderNames.Contains("X-Forwarded-For"), "conn: proxy header names listed");
Check(rep2.Summary.Contains("признаки утечки: 3"), "conn: leak summary");

var anonRes = new TestResult(ProxyState.Anonymous, 90, "8.8.8.8", "ok", new List<KeyValuePair<string, string>> { Kv("Via", "1.1 p"), Kv("X-Forwarded-For", "203.0.113.9") });
var socksProxy = new ProxyProfile { Name = "s", Host = "9.9.9.9", Port = 1080, Kind = ProxyKind.Socks5 };
var rep3 = ConnectionChecker.Analyze(socksProxy, anonRes, "1.1.1.1", Array.Empty<string>(), geoC, true, false, "http://127.0.0.1/get");
Check(!rep3.HasLeaks, "conn: anonymous proxy with foreign xff has no leak warnings");
Check(rep3.Notes.Any(n => n.Contains("Via")), "conn: proxy headers go to notes");
Check(rep3.AnonymityLevel.Contains("Анонимный"), "conn: anonymity text");

var deadRes = new TestResult(ProxyState.Dead, 0, "", "Таймаут");
var rep4 = ConnectionChecker.Analyze(pProxy, deadRes, "1.1.1.1", new[] { "192.168.1.1" }, geoC, false, true, "http://httpbin.org/get");
Check(!rep4.ProxyReachable && rep4.Summary.Contains("не отвечает") && !rep4.HasLeaks, "conn: dead proxy summary");
Check(ConnectionChecker.FormatReport(rep4).Contains("прокси не отвечает"), "conn: dead report text");

var rep5 = ConnectionChecker.Analyze(null, new TestResult(ProxyState.Alive, 0, "1.1.1.1", "OK", new List<KeyValuePair<string, string>> { Kv("Host", "x") }), "1.1.1.1", new[] { "192.168.1.1" }, geoC, false, false, "http://httpbin.org/get");
Check(!rep5.ViaProxy && !rep5.HasLeaks && rep5.ExitIp == "1.1.1.1" && rep5.DirectCountry == "AU" && rep5.Summary.Contains("напрямую"), "conn: direct mode");

var rep6 = ConnectionChecker.Analyze(pProxy, new TestResult(ProxyState.Elite, 50, "192.168.5.5", "ok", new List<KeyValuePair<string, string>>()), "1.1.1.1", new[] { "8.8.8.8" }, geoC, true, true, "http://x/get");
Check(rep6.Notes.Any(n => n.Contains("частный или локальный")), "conn: private exit ip note");
Check(rep6.LeakWarnings.Count == 0, "conn: private exit ip is a note, not a leak (got " + rep6.LeakWarnings.Count + ")");

var fmt = ConnectionChecker.FormatReport(rep2);
Check(fmt.Contains("Заголовки, которые видит сайт (2)") && fmt.Contains("X-Forwarded-For: 1.1.1.1") && fmt.Contains("Признаки утечки:") && fmt.Contains("! ") && fmt.Contains("Итог:"), "conn: report text sections");

Check(ConnectionChecker.IsPrivateIp("192.168.0.1") && ConnectionChecker.IsPrivateIp("10.1.2.3") && ConnectionChecker.IsPrivateIp("172.16.0.1")
      && ConnectionChecker.IsPrivateIp("127.0.0.1") && ConnectionChecker.IsPrivateIp("169.254.1.2") && ConnectionChecker.IsPrivateIp("100.64.0.1")
      && ConnectionChecker.IsPrivateIp("fd00::1") && ConnectionChecker.IsPrivateIp("::1"), "conn: private ip detect");
Check(!ConnectionChecker.IsPrivateIp("8.8.8.8") && !ConnectionChecker.IsPrivateIp("172.32.0.1") && !ConnectionChecker.IsPrivateIp("not-an-ip") && !ConnectionChecker.IsPrivateIp(null), "conn: public/invalid ip");
Check(ConnectionChecker.IsDomainHost("http://httpbin.org/get") && !ConnectionChecker.IsDomainHost("http://127.0.0.1/get") && !ConnectionChecker.IsDomainHost("bad"), "conn: domain host detect");

// live run through the local anonymous HTTP test proxy
var optC = new TestOptions { TestUrl = $"http://127.0.0.1:{targetPort}/get", TimeoutMs = 3000 };
var anonProfile = new ProxyProfile { Name = "anon", Host = "127.0.0.1", Port = anonPort, Kind = ProxyKind.Http };
var repN = await ConnectionChecker.RunAsync(anonProfile, optC, geoC, new[] { "192.168.1.1" });
Check(repN.ViaProxy && repN.ProxyReachable && repN.ExitIp == "10.0.0.1" && repN.DirectIp == "10.0.0.1", "conn: live run ip fields");
Check(repN.Headers.Count >= 2 && repN.ProxyHeaderNames.Contains("Via") && repN.AnonymityLevel.Contains("Анонимный"), "conn: live run headers=" + repN.Headers.Count + " anonymity=" + repN.AnonymityLevel);
Check(repN.LeakWarnings.Any(w => w.Contains("не изменился")), "conn: live run flags same ip (direct == exit in test env)");
var repDirect = await ConnectionChecker.RunAsync(null, optC, geoC, new[] { "8.8.8.8" });
Check(!repDirect.ViaProxy && repDirect.ExitIp == "10.0.0.1" && repDirect.Headers.Count >= 1, "conn: live direct run");
var repDead = await ConnectionChecker.RunAsync(new ProxyProfile { Name = "dead", Host = "127.0.0.1", Port = closedPort, Kind = ProxyKind.Http }, optC, geoC, new[] { "8.8.8.8" });
Check(!repDead.ProxyReachable && !repDead.HasLeaks && repDead.Summary.Contains("не отвечает"), "conn: live dead proxy");

// ---------- new: ping sorting, dead proxies at the end, sidebar folders ----------
ProxyProfile Sp(string addr, ProxyState st, int latency, ProxyKind kind = ProxyKind.Http, bool fav = false, string source = "") =>
    new() { Name = addr, Host = addr.Split(':')[0], Port = int.Parse(addr.Split(':')[1]), State = st, LatencyMs = latency, Kind = kind, Favorite = fav, Source = source };
var sortList = new List<ProxyProfile>
{
    Sp("10.0.0.9:80", ProxyState.Dead, 5),
    Sp("10.0.0.3:80", ProxyState.Elite, 420),
    Sp("10.0.0.1:80", ProxyState.Alive, 0),
    Sp("10.0.0.4:80", ProxyState.Socks5, 90, ProxyKind.Socks5),
    Sp("10.0.0.2:80", ProxyState.Anonymous, 0, ProxyKind.Http, true),
    Sp("10.0.0.5:80", ProxyState.Alive, 180),
    Sp("10.0.0.6:80", ProxyState.Unknown, 0),
    Sp("10.0.0.7:80", ProxyState.Private, 0),
    Sp("10.0.0.8:80", ProxyState.Dead, 0),
};
var byPing = ProxySort.Order(sortList);
Check(byPing[0].Host == "10.0.0.4" && byPing[1].Host == "10.0.0.5" && byPing[2].Host == "10.0.0.3", $"sort: default column is ping ascending ({string.Join(",", byPing.Take(3).Select(p => p.LatencyMs))})");
Check(byPing[^1].State == ProxyState.Dead && byPing[^2].State == ProxyState.Dead, "sort: dead proxies are at the end");
Check(byPing.Skip(3).Take(4).All(p => p.LatencyMs == 0), "sort: proxies without latency go after measured ones");
var byPingDesc = ProxySort.Order(sortList, "latency", ascending: false);
Check(byPingDesc[0].Host == "10.0.0.3" && byPingDesc[1].Host == "10.0.0.5" && byPingDesc[2].Host == "10.0.0.4", "sort: ping descending measured first");
Check(byPingDesc[^1].State == ProxyState.Dead && byPingDesc[^2].State == ProxyState.Dead, "sort: dead proxies stay at the end in descending order");
Check(byPingDesc.Skip(3).Take(4).All(p => p.LatencyMs == 0), "sort: no-latency proxies stay before dead ones in descending order");
var byAddressDesc = ProxySort.Order(sortList, "address", ascending: false);
Check(byAddressDesc[^1].State == ProxyState.Dead && byAddressDesc[^2].State == ProxyState.Dead, "sort: dead proxies are last for any column");
Check(byAddressDesc[0].Host == "10.0.0.7", "sort: address descending keeps dead at the bottom (first is 10.0.0.7:80, got " + byAddressDesc[0].Host + ")");
var byKind = ProxySort.Order(sortList, "kind");
Check(byKind[0].Kind == ProxyKind.Http && byKind[^1].State == ProxyState.Dead, "sort: kind column");
Check(ProxySort.Columns.Length == 10 && ProxySort.ColumnId(5) == "latency" && ProxySort.ColumnIndex("latency") == 5 && ProxySort.Normalize("bogus") == "latency" && ProxySort.Normalize(null) == "latency", "sort: column ids");
Check(ProxySort.CheckedText("2026-01-05 10:11:12").EndsWith("10:11") && ProxySort.CheckedText("") == "—" && ProxySort.CheckedText("bad") == "bad", "sort: checked text");
Check(ProxyFolders.Matches(ProxyFolders.All, sortList[0]) && ProxyFolders.Matches(ProxyFolders.Alive, sortList[1]) && ProxyFolders.Matches(ProxyFolders.Fast, sortList[3]) && ProxyFolders.Matches(ProxyFolders.Fast, sortList[5]) && !ProxyFolders.Matches(ProxyFolders.Fast, sortList[4]), "folders: all/alive/fast");
Check(ProxyFolders.Matches(ProxyFolders.Elite, sortList[1]) && ProxyFolders.Matches(ProxyFolders.Favorites, sortList[4]) && ProxyFolders.Matches(ProxyFolders.Manual, sortList[0]) && !ProxyFolders.Matches(ProxyFolders.Manual, Sp("1.1.1.1:80", ProxyState.Alive, 10, ProxyKind.Http, false, "https://x/list.txt")), "folders: elite/favorites/manual");
Check(ProxyFolders.Matches(ProxyFolders.Socks5, sortList[3]) && ProxyFolders.Matches(ProxyFolders.Http, sortList[1]) && !ProxyFolders.Matches(ProxyFolders.Http, sortList[3]) && ProxyFolders.Matches(ProxyFolders.Unknown, sortList[6]) && ProxyFolders.Matches(ProxyFolders.Dead, sortList[0]) && !ProxyFolders.Matches(ProxyFolders.Dead, sortList[1]), "folders: kind/unknown/dead");
Check(ProxyFolders.Ids.Length == 11 && ProxyFolders.Count(sortList, ProxyFolders.All) == sortList.Count && ProxyFolders.Count(sortList, ProxyFolders.Dead) == 2 && ProxyFolders.Title(ProxyFolders.Fast) == "Быстрые (<500 мс)" && ProxyFolders.Title("nope") == "Все прокси", "folders: ids, titles and counts");
var cloneFav = sortList[4].Clone();
Check(cloneFav.Favorite && cloneFav.Host == sortList[4].Host && cloneFav.Id != sortList[4].Id, "clone keeps favorite flag");
Check(!ProxyDownloadPolicy.ShouldAutoCheckNew(scheduled: false, allowBackgroundNetwork: true, autoCheckNew: true, addedCount: 15),
    "manual Find Proxies downloads never start proxy checks");
Check(ProxyDownloadPolicy.ShouldAutoCheckNew(scheduled: true, allowBackgroundNetwork: true, autoCheckNew: true, addedCount: 15),
    "scheduled downloads may check new proxies only when explicitly enabled");
Check(!ProxyDownloadPolicy.ShouldAutoCheckNew(scheduled: true, allowBackgroundNetwork: false, autoCheckNew: true, addedCount: 15) &&
      !ProxyDownloadPolicy.ShouldAutoCheckNew(scheduled: true, allowBackgroundNetwork: true, autoCheckNew: false, addedCount: 15) &&
      !ProxyDownloadPolicy.ShouldAutoCheckNew(scheduled: true, allowBackgroundNetwork: true, autoCheckNew: true, addedCount: 0),
    "automatic checks require all opt-ins and newly added proxies");

var newSettings = new AppSettings();
Check(newSettings.Threads == 4 && newSettings.CheckDelayMs == 100, $"defaults: threads={newSettings.Threads} delay={newSettings.CheckDelayMs}");
Check(!newSettings.AllowBackgroundNetwork && !newSettings.DownloadOnStartup && !newSettings.AutoUpdateGeo && !newSettings.AutoCheckNew && !newSettings.CheckUpdatesOnStartup, "defaults: automatic network activity and mass checks are off");

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
Environment.Exit(failures == 0 ? 0 : 1);
