using System.Drawing;
using System.Net.NetworkInformation;
using System.Windows.Forms;
using ProxyGate.Core;

namespace ProxyGate.App;

/// Shows a connection check through the active proxy: exit IP, country, DNS, headers and leak signs.
public sealed class ConnectionCheckForm : Form
{
    private readonly ProxyProfile? _proxy;
    private readonly TestOptions _opt;
    private readonly GeoDb _geo;
    private readonly TextBox _report = new();
    private readonly Label _status = new();
    private readonly UiButton _btnRun = new();
    private readonly UiButton _btnCopy = new();
    private readonly UiButton _btnClose = new();
    private ConnectionReport? _last;
    private CancellationTokenSource? _cts;
    private bool _running;

    public ConnectionReport? Result => _last;

    public ConnectionCheckForm(ProxyProfile? proxy, TestOptions opt, GeoDb geo)
    {
        _proxy = proxy;
        _opt = opt;
        _geo = geo;

        Text = "Проверка соединения — ProxyGate";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(780, 620);
        MinimumSize = new Size(640, 480);
        ShowInTaskbar = false;
        MinimizeBox = false;

        _status.Dock = DockStyle.Top;
        _status.Height = 36;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(10, 0, 0, 0);
        _status.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        _status.Text = "Проверка…";

        _report.Dock = DockStyle.Fill;
        _report.Multiline = true;
        _report.ReadOnly = true;
        _report.ScrollBars = ScrollBars.Both;
        _report.WordWrap = false;
        _report.Font = new Font("Consolas", 9f);
        _report.BackColor = SystemColors.Window;
        _report.BorderStyle = BorderStyle.FixedSingle;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 46,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8, 9, 8, 9),
        };
        _btnClose.Text = "Закрыть";
        _btnClose.Kind = UiKind.Normal;
        _btnClose.Width = 90;
        _btnClose.Height = 28;
        _btnClose.Click += (_, _) => Close();
        _btnCopy.Text = "Копировать отчёт";
        _btnCopy.Kind = UiKind.Normal;
        _btnCopy.Width = 140;
        _btnCopy.Height = 28;
        _btnCopy.Click += OnCopy;
        _btnRun.Text = "Повторить";
        _btnRun.Kind = UiKind.Primary;
        _btnRun.Width = 100;
        _btnRun.Height = 28;
        _btnRun.Click += async (_, _) => await RunAsync();
        _btnClose.Margin = new Padding(6, 0, 0, 0);
        _btnCopy.Margin = new Padding(6, 0, 0, 0);
        _btnRun.Margin = new Padding(6, 0, 0, 0);
        buttons.Controls.AddRange(new Control[] { _btnClose, _btnCopy, _btnRun });
        buttons.BackColor = Theme.Bg;

        var spacer = new Panel { Dock = DockStyle.Top, Height = 6, BackColor = Theme.Bg };

        Controls.Add(_report);
        Controls.Add(buttons);
        Controls.Add(spacer);
        Controls.Add(_status);
        CancelButton = _btnClose;
        Theme.StyleDialog(this);
        _status.ForeColor = Theme.Fg;
        _report.BackColor = Theme.Panel;
        _report.ForeColor = Theme.FgSoft;
        buttons.BackColor = Theme.Bg;

        Shown += async (_, _) => await RunAsync();
        FormClosed += (_, _) =>
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
        };
    }

    public static List<string> GetSystemDns()
    {
        var res = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var props = ni.GetIPProperties();
                foreach (var dns in props.DnsAddresses)
                {
                    string s = dns.ToString();
                    if (!res.Contains(s)) res.Add(s);
                }
            }
        }
        catch
        {
            // no network information available
        }
        return res;
    }

    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        _btnRun.Enabled = false;
        _status.Text = _proxy == null
            ? "Проверка выполняется напрямую (активный прокси не выбран)…"
            : $"Проверка через прокси {_proxy.Address}…";
        _status.ForeColor = Theme.Fg;
        _report.Text = "Выполняется проверка. Это может занять несколько секунд…\r\n";
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            // Let the window paint first, and keep all network work off the UI thread.
            await Task.Yield();
            var dns = await Task.Run(async () =>
            {
                List<string> list;
                try
                {
                    list = await Task.Run(GetSystemDns, token).WaitAsync(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    list = new List<string>();
                }
                return list;
            }, token).ConfigureAwait(true);
            var rep = await Task.Run(() => ConnectionChecker.RunAsync(_proxy, _opt, _geo, dns, token), token)
                .ConfigureAwait(true);
            _last = rep;
            _report.Text = ConnectionChecker.FormatReport(rep);
            if (!rep.ViaProxy)
            {
                _status.Text = "Прокси не выбран — проверка выполнена напрямую";
                _status.ForeColor = Theme.Yellow;
            }
            else if (!rep.ProxyReachable)
            {
                _status.Text = "Прокси не отвечает: " + rep.Error;
                _status.ForeColor = Theme.Red;
            }
            else if (rep.HasLeaks)
            {
                _status.Text = $"Обнаружены признаки утечки: {rep.LeakWarnings.Count}";
                _status.ForeColor = Theme.Yellow;
            }
            else
            {
                _status.Text = "Утечек не найдено";
                _status.ForeColor = Theme.Green;
            }
        }
        catch (OperationCanceledException)
        {
            // window closed
        }
        catch (Exception ex)
        {
            _report.Text = "Ошибка проверки: " + ex.Message;
            _status.Text = "Ошибка проверки";
            _status.ForeColor = Theme.Red;
        }
        finally
        {
            _running = false;
            if (!IsDisposed) _btnRun.Enabled = true;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OnCopy(object? sender, EventArgs e)
    {
        if (_report.TextLength == 0) return;
        try
        {
            Clipboard.SetText(_report.Text);
        }
        catch
        {
            // clipboard is busy or unavailable
        }
    }
}
