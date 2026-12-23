using System.Diagnostics;

namespace ProxyGate.App;

/// Applies a downloaded update without scripts or PowerShell: the running exe is renamed,
/// the new exe takes its place and starts again.
internal static class UpdateInstaller
{
    public static bool ApplyAndRestart(string downloadedExe, out string error)
    {
        error = "";
        try
        {
            string exe = Environment.ProcessPath
                         ?? throw new InvalidOperationException("Не удалось определить путь к программе.");
            string dir = Path.GetDirectoryName(exe) ?? ".";
            if (!File.Exists(downloadedExe))
                throw new FileNotFoundException("Файл обновления не найден.", downloadedExe);

            string staged = Path.Combine(dir, "ProxyGate.update.exe");
            File.Copy(downloadedExe, staged, overwrite: true);

            string backup = exe + ".old";
            try
            {
                if (File.Exists(backup)) File.Delete(backup);
            }
            catch
            {
                // the previous copy may still be in use
            }

            File.Move(exe, backup);
            try
            {
                File.Move(staged, exe);
            }
            catch
            {
                // put the original file back
                try { File.Move(backup, exe); } catch { /* ignore */ }
                throw;
            }

            try { File.Delete(downloadedExe); } catch { /* not critical */ }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// Removes the "<exe>.old" copy left after a previous update.
    public static void CleanupOld()
    {
        try
        {
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0) return;
            string old = exe + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch
        {
            // still locked by the system — remove it next time
        }
    }
}
