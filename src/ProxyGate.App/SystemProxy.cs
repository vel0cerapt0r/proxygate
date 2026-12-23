using System.Runtime.InteropServices;
using Microsoft.Win32;
using ProxyGate.Core;

namespace ProxyGate.App;

internal static class NativeMethods
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

internal static class SystemProxy
{
    private const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "ProxyGate";

    private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
    private const int INTERNET_OPTION_REFRESH = 37;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    public static void SetDirect()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsKey, writable: true);
        if (key == null) return;
        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
        Notify();
    }

    public static void SetProxy(ProxyProfile p, string bypassList)
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsKey, writable: true)
                        ?? Registry.CurrentUser.CreateSubKey(SettingsKey);
        if (key == null) throw new InvalidOperationException("Нет доступа к настройкам Windows.");

        string server = p.Kind is ProxyKind.Socks4 or ProxyKind.Socks5
            ? $"socks={p.Host}:{p.Port}"
            : $"{p.Host}:{p.Port}";

        key.SetValue("ProxyServer", server, RegistryValueKind.String);
        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        if (!string.IsNullOrWhiteSpace(bypassList))
            key.SetValue("ProxyOverride", bypassList, RegistryValueKind.String);
        try
        {
            key.SetValue("AutoDetect", 0, RegistryValueKind.DWord);
        }
        catch
        {
            // some Windows builds do not allow this value
        }
        // Remove the PAC URL so it does not override our server.
        try
        {
            key.DeleteValue("AutoConfigURL", throwOnMissingValue: false);
        }
        catch
        {
            // ignore
        }
        Notify();
    }

    public static bool IsProxyEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            var v = key?.GetValue("ProxyEnable");
            return v is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    public static void SetStartup(bool enable, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return;
            if (enable) key.SetValue(RunValue, $"\"{exePath}\"", RegistryValueKind.String);
            else key.DeleteValue(RunValue, throwOnMissingValue: false);
        }
        catch
        {
            // not critical
        }
    }

    private static void Notify()
    {
        InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
    }
}
