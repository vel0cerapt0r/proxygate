using System.Diagnostics;
using System.Text;

namespace ProxyGate.App;

/// Replaces the running exe with a downloaded one after the app exits, then starts it again.
internal static class UpdateInstaller
{
    public static bool Launch(string downloadedExe, string updateDir, out string error)
    {
        error = "";
        try
        {
            Directory.CreateDirectory(updateDir);
            string exe = Environment.ProcessPath
                         ?? throw new InvalidOperationException("Не удалось определить путь к программе.");
            string ps1 = Path.Combine(updateDir, "apply-update.ps1");
            string esc(string s) => s.Replace("'", "''");

            string script =
                "$ErrorActionPreference = 'SilentlyContinue'\r\n" +
                "Start-Sleep -Seconds 2\r\n" +
                "$src = '" + esc(downloadedExe) + "'\r\n" +
                "$dst = '" + esc(exe) + "'\r\n" +
                "for ($i = 0; $i -lt 40; $i++) {\r\n" +
                "  try { Move-Item -LiteralPath $src -Destination $dst -Force -ErrorAction Stop; break } catch { Start-Sleep -Milliseconds 500 }\r\n" +
                "}\r\n" +
                "Start-Process -FilePath $dst\r\n" +
                "Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force\r\n";

            File.WriteAllText(ps1, script, new UTF8Encoding(true));
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{ps1}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
