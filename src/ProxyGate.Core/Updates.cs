using System.Security.Cryptography;
using System.Text.Json;

namespace ProxyGate.Core;

public sealed class UpdateManifest
{
    public string Version { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string Notes { get; set; } = "";
}

public static class Updates
{
    public static bool IsNewer(string? remoteVersion, string? currentVersion)
    {
        var r = ParseVersion(remoteVersion);
        var c = ParseVersion(currentVersion);
        for (int i = 0; i < 4; i++)
            if (r[i] != c[i]) return r[i] > c[i];
        return false;
    }

    private static int[] ParseVersion(string? v)
    {
        var res = new int[4];
        if (string.IsNullOrWhiteSpace(v)) return res;
        string s = v.Trim().TrimStart('v', 'V');
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) s = s[..cut];
        var parts = s.Split('.');
        for (int i = 0; i < 4 && i < parts.Length; i++)
            int.TryParse(parts[i], out res[i]);
        return res;
    }

    public static UpdateManifest? ParseManifest(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var m = JsonSerializer.Deserialize<UpdateManifest>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (m == null || string.IsNullOrWhiteSpace(m.Version) || string.IsNullOrWhiteSpace(m.Url)) return null;
            if (!Uri.TryCreate(m.Url, UriKind.Absolute, out var u) ||
                (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return null;
            return m;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task<UpdateManifest?> FetchManifestAsync(string url, CancellationToken ct = default)
    {
        using var http = CreateHttp();
        using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseManifest(json);
    }

    public static string Sha256OfFile(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs));
    }

    /// Downloads url to destPath. When expectedSha256 is set, the file is checked and deleted on mismatch.
    public static async Task<string> DownloadFileAsync(string url, string destPath, string? expectedSha256 = null,
        CancellationToken ct = default, IProgress<double>? progress = null)
    {
        using var http = CreateHttp();
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? -1;
        await using (var fs = File.Create(destPath))
        await using (var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            string actual = Sha256OfFile(destPath);
            if (!actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(destPath); } catch { /* ignore */ }
                throw new InvalidDataException("Контрольная сумма загруженного файла не совпадает.");
            }
        }
        return destPath;
    }

    private static HttpClient CreateHttp()
    {
        var http = HttpClients.Create(TimeSpan.FromMinutes(5));
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ProxyGate/1.3");
        return http;
    }
}
