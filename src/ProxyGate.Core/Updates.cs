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
            if (!IsHttpsUrl(m.Url) || !IsSha256(m.Sha256)) return null;
            return m;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task<UpdateManifest?> FetchManifestAsync(string url, CancellationToken ct = default)
    {
        if (!IsHttpsUrl(url))
            throw new ArgumentException("URL манифеста обновлений должен использовать HTTPS.", nameof(url));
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

    /// Downloads only over HTTPS and requires a complete SHA-256 digest before writing an update.
    public static async Task<string> DownloadFileAsync(string url, string destPath, string? expectedSha256 = null,
        CancellationToken ct = default, IProgress<double>? progress = null)
    {
        if (!IsHttpsUrl(url))
            throw new ArgumentException("URL обновления должен использовать HTTPS.", nameof(url));
        if (!IsSha256(expectedSha256))
            throw new ArgumentException("Для обновления требуется SHA-256 из 64 шестнадцатеричных символов.", nameof(expectedSha256));
        expectedSha256 = expectedSha256!.Trim();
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
        string actual = Sha256OfFile(destPath);
        if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(destPath); } catch { /* ignore */ }
            throw new InvalidDataException("Контрольная сумма загруженного файла не совпадает.");
        }
        return destPath;
    }

    private static bool IsHttpsUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(uri.Host);

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static HttpClient CreateHttp()
    {
        var http = HttpClients.Create(TimeSpan.FromMinutes(5));
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ProxyGate/1.3");
        return http;
    }
}
