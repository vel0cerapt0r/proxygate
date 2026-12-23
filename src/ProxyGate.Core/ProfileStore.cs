using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProxyGate.Core;

public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _dir;

    public ProfileStore(string dir)
    {
        _dir = dir;
        Directory.CreateDirectory(dir);
    }

    public string ProfilesPath => Path.Combine(_dir, "profiles.json");
    public string SettingsPath => Path.Combine(_dir, "settings.json");
    public string GeoPath => Path.Combine(_dir, "geoip.csv");
    public string UpdateDir => Path.Combine(_dir, "update");

    public static string DefaultDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProxyGate");

    public List<ProxyProfile> LoadProfiles()
    {
        try
        {
            if (!File.Exists(ProfilesPath)) return new List<ProxyProfile>();
            return JsonSerializer.Deserialize<List<ProxyProfile>>(File.ReadAllText(ProfilesPath), Opts) ?? new List<ProxyProfile>();
        }
        catch
        {
            return new List<ProxyProfile>();
        }
    }

    public void SaveProfiles(IEnumerable<ProxyProfile> profiles)
    {
        try
        {
            File.WriteAllText(ProfilesPath, JsonSerializer.Serialize(profiles.ToList(), Opts));
        }
        catch
        {
            // disk errors are not critical for the UI
        }
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return ProxySourceCatalog.EnsureSources(new AppSettings());
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Opts) ?? new AppSettings();
            return ProxySourceCatalog.EnsureSources(s);
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, Opts));
        }
        catch
        {
            // disk errors are not critical for the UI
        }
    }
}
