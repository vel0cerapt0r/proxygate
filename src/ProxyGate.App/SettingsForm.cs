using System.Drawing;
using System.Windows.Forms;
using ProxyGate.Core;

namespace ProxyGate.App;

public sealed class SettingsForm : Form
{
    private readonly AppSettings _s;
    private readonly TextBox _url = new();
    private readonly NumericUpDown _timeout = new();
    private readonly NumericUpDown _threads = new();
    private readonly NumericUpDown _checkDelay = new();
    private readonly NumericUpDown _keepAlive = new();
    private readonly NumericUpDown _autoSwitch = new();
    private readonly TextBox _bypass = new();
    private readonly CheckBox _localEnabled = new();
    private readonly NumericUpDown _localHttp = new();
    private readonly NumericUpDown _localSocks = new();
    private readonly TextBox _geoUrl = new();
    private readonly CheckBox _autoGeo = new();
    private readonly TextBox _updateUrl = new();
    private readonly CheckBox _checkUpdates = new();
    private readonly CheckBox _hkToggle = new();
    private readonly CheckBox _hkNext = new();
    private readonly CheckBox _tray = new();
    private readonly CheckBox _startup = new();
    private readonly CheckBox _autoCheckNew = new();
    private readonly NumericUpDown _deadDays = new();
    private readonly NumericUpDown _maxProfiles = new();
    private readonly NumericUpDown _staleMisses = new();
    private readonly NumericUpDown _jitter = new();
    private readonly CheckBox _allowBackgroundNetwork = new();
    private readonly CheckBox _downloadOnStartup = new();
    private readonly CheckBox _preferLatency = new();
    private readonly ComboBox _onlyKind = new();
    private readonly TextBox _allowCountries = new();
    private readonly TextBox _denyCountries = new();

    public SettingsForm(AppSettings settings, string geoInfo)
    {
        _s = settings;

        Text = "Настройки";
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(600, 452);

        var tabs = new TabControl { Location = new Point(10, 10), Size = new Size(580, 392) };

        // ---------------- Проверка ----------------
        var pCheck = new TabPage("Проверка") { Padding = new Padding(10), AutoScroll = true };
        int y = 16;
        AddRow(pCheck, "Тестовый URL", _url, ref y, 410);
        ConfigureNum(_timeout, 1000, 60000, 500);
        AddRow(pCheck, "Таймаут, мс", _timeout, ref y, 130);
        ConfigureNum(_threads, 1, 128, 1);
        AddRow(pCheck, "Потоков проверки", _threads, ref y, 130);
        ConfigureNum(_checkDelay, 0, 5000, 10);
        AddRow(pCheck, "Пауза после проверки, мс", _checkDelay, ref y, 130);
        ConfigureNum(_keepAlive, 5, 3600, 1);
        AddRow(pCheck, "Keep-Alive, сек", _keepAlive, ref y, 130);
        ConfigureNum(_autoSwitch, 0, 3600, 1);
        AddRow(pCheck, "Авто-переключение, сек (0 = 60)", _autoSwitch, ref y, 130);
        AddRow(pCheck, "Исключения (без прокси)", _bypass, ref y, 410);
        var lCheck = MakeInfo(pCheck, "Цель проверки должна возвращать JSON с полем origin и объектом headers (например, httpbin.org/get) — тогда определяется уровень анонимности и IP выхода.\r\n" +
            "Меньше потоков и пауза между проверками снижают нагрузку на сеть. По умолчанию: 4 потока и пауза 100 мс.", 16, y + 4, 540, 84);
        tabs.TabPages.Add(pCheck);

        // ---------------- Список ----------------
        var pList = new TabPage("Список") { Padding = new Padding(10), AutoScroll = true };
        int ys = 16;
        _autoCheckNew.Text = "Проверять новые прокси после загрузки списков";
        _autoCheckNew.Location = new Point(16, ys);
        _autoCheckNew.AutoSize = true;
        pList.Controls.Add(_autoCheckNew);
        ys += 30;
        ConfigureNum(_deadDays, 1, 3650, 1);
        AddRow(pList, "Возраст мёртвых, дней", _deadDays, ref ys, 80);
        ConfigureNum(_maxProfiles, 0, 1000000, 1000);
        AddRow(pList, "Лимит прокси (0 = без лимита)", _maxProfiles, ref ys, 100);
        ConfigureNum(_staleMisses, 0, 100, 1);
        AddRow(pList, "Пропусков до удаления (0 = выкл)", _staleMisses, ref ys, 80);
        ConfigureNum(_jitter, 0, 60, 1);
        AddRow(pList, "Разброс обновления, мин (0 = выкл)", _jitter, ref ys, 80);
        _allowBackgroundNetwork.Text = "Разрешить фоновую сетевую активность";
        _allowBackgroundNetwork.Location = new Point(16, ys + 2);
        _allowBackgroundNetwork.AutoSize = true;
        pList.Controls.Add(_allowBackgroundNetwork);
        ys += 30;
        _downloadOnStartup.Text = "Скачивать списки при запуске (по расписанию)";
        _downloadOnStartup.Location = new Point(16, ys + 2);
        _downloadOnStartup.AutoSize = true;
        pList.Controls.Add(_downloadOnStartup);
        ys += 30;
        _preferLatency.Text = "Выбирать рабочий прокси с наименьшей задержкой";
        _preferLatency.Location = new Point(16, ys + 2);
        _preferLatency.AutoSize = true;
        pList.Controls.Add(_preferLatency);
        ys += 30;
        _onlyKind.DropDownStyle = ComboBoxStyle.DropDownList;
        _onlyKind.Items.AddRange(new object[] { "Любой", "HTTP", "HTTPS", "SOCKS4", "SOCKS5" });
        AddRow(pList, "Тип для переключения", _onlyKind, ref ys, 130);
        AddRow(pList, "Разрешённые страны (коды)", _allowCountries, ref ys, 300);
        AddRow(pList, "Запрещённые страны (коды)", _denyCountries, ref ys, 300);
        MakeInfo(pList,
            "Страны — коды через запятую, например: US, DE. Пустое поле «Разрешённые» — все страны. Запрещённые важнее разрешённых.\r\n" +
            "Прокси, которого нет в списке источника N загрузок подряд, удаляется (0 — не удалять). Автопроверка проверяет только что добавленные прокси.\r\n" +
            "При превышении лимита сначала удаляются мёртвые, затем «нужен пароль», затем непроверенные, затем самые медленные. Активный прокси не удаляется.",
            16, ys, 540, 92);
        tabs.TabPages.Add(pList);

        // ---------------- Локальный прокси ----------------
        var pLocal = new TabPage("Локальный прокси") { Padding = new Padding(10), AutoScroll = true };
        int yl = 18;
        _localEnabled.Text = "Включить локальный прокси-сервер (только 127.0.0.1)";
        _localEnabled.Location = new Point(16, yl);
        _localEnabled.AutoSize = true;
        pLocal.Controls.Add(_localEnabled);
        yl += 40;
        ConfigureNum(_localHttp, 1024, 65535, 1);
        AddRow(pLocal, "HTTP-порт", _localHttp, ref yl, 130);
        ConfigureNum(_localSocks, 1024, 65535, 1);
        AddRow(pLocal, "SOCKS5-порт", _localSocks, ref yl, 130);
        MakeInfo(pLocal,
            "Локальный прокси принимает HTTP, HTTPS (CONNECT) и SOCKS5 от любых программ на этом компьютере " +
            "и передаёт трафик через активный прокси ProxyGate (а если прокси не выбран — напрямую).\r\n\r\n" +
            "Укажите в настройках нужной программы прокси 127.0.0.1 и порт HTTP или SOCKS5. Это полезно для программ, " +
            "которые не используют системный прокси Windows.\r\n\r\n" +
            "Порты не должны совпадать. Прослушивание идёт только на 127.0.0.1, снаружи сервер недоступен. " +
            "Поддерживается только TCP (UDP в SOCKS5 не поддерживается).",
            16, yl + 4, 540, 210);
        tabs.TabPages.Add(pLocal);

        // ---------------- Страны ----------------
        var pGeo = new TabPage("Страны (IP2Country)") { Padding = new Padding(10), AutoScroll = true };
        int yg = 16;
        AddRow(pGeo, "URL базы стран (CSV)", _geoUrl, ref yg, 410);
        _autoGeo.Text = "Автоматически скачивать базу при запуске (если файла нет или он старше 7 дней)";
        _autoGeo.Location = new Point(16, yg + 4);
        _autoGeo.AutoSize = true;
        pGeo.Controls.Add(_autoGeo);
        yg += 40;
        MakeInfo(pGeo,
            "Строка " + geoInfo + ".\r\n\r\n" +
            "База: DB-IP IP to Country Lite (CC BY 4.0, https://db-ip.com) в виде CSV «начало,конец,код страны». " +
            "Файл хранится локально (geoip.csv), страна определяется по IP-адресу прокси без обращения в сеть. " +
            "Обновить вручную: меню «Вид → Обновить базу стран».",
            16, yg, 540, 200);
        tabs.TabPages.Add(pGeo);

        // ---------------- Обновления ----------------
        var pUpd = new TabPage("Обновления") { Padding = new Padding(10), AutoScroll = true };
        int yu = 16;
        AddRow(pUpd, "URL манифеста обновлений", _updateUrl, ref yu, 410);
        _checkUpdates.Text = "Проверять обновления при запуске";
        _checkUpdates.Location = new Point(16, yu + 4);
        _checkUpdates.AutoSize = true;
        pUpd.Controls.Add(_checkUpdates);
        yu += 40;
        MakeInfo(pUpd,
            "Укажите адрес JSON-манифеста обновлений. Если поле пустое, проверка обновлений выключена. " +
            "Пример манифеста:\r\n" +
            "{\r\n  \"version\": \"1.2.0\",\r\n  \"url\": \"https://example.com/proxygate/ProxyGate.exe\",\r\n" +
            "  \"sha256\": \"<хеш SHA-256 файла>\",\r\n  \"notes\": \"Что нового\"\r\n}\r\n\r\n" +
            "При установке обновления программа скачает новый файл, сверит SHA-256, переименует текущий exe " +
            "и положит новый файл на его место без скриптов и PowerShell. Нужны права на запись в папку программы (не Program Files).",
            16, yu, 540, 230);
        tabs.TabPages.Add(pUpd);

        // ---------------- Общие ----------------
        var pGen = new TabPage("Общие") { Padding = new Padding(10), AutoScroll = true };
        int yc = 20;
        _hkToggle.Text = "Горячая клавиша Ctrl+Alt+P: включить / выключить прокси";
        _hkNext.Text = "Горячая клавиша Ctrl+Alt+N: следующий рабочий прокси";
        _tray.Text = "Сворачивать в трей при закрытии окна";
        _startup.Text = "Запускать вместе с Windows";
        foreach (var cb in new[] { _hkToggle, _hkNext, _tray, _startup })
        {
            cb.AutoSize = true;
            cb.Location = new Point(16, yc);
            pGen.Controls.Add(cb);
            yc += 30;
        }
        tabs.TabPages.Add(pGen);

        Controls.Add(tabs);

        // ---------------- values ----------------
        _url.Text = _s.TestUrl;
        _timeout.Value = Math.Clamp(_s.TimeoutMs, 1000, 60000);
        _threads.Value = Math.Clamp(_s.Threads, 1, 128);
        _keepAlive.Value = Math.Clamp(_s.KeepAliveIntervalSec, 5, 3600);
        _autoSwitch.Value = Math.Clamp(_s.AutoSwitchIntervalSec, 0, 3600);
        _checkDelay.Value = Math.Clamp(_s.CheckDelayMs, 0, 5000);
        _bypass.Text = _s.BypassList;
        _localEnabled.Checked = _s.LocalProxyEnabled;
        _localHttp.Value = Math.Clamp(_s.LocalHttpPort, 1024, 65535);
        _localSocks.Value = Math.Clamp(_s.LocalSocksPort, 1024, 65535);
        _geoUrl.Text = _s.GeoUrl;
        _autoGeo.Checked = _s.AutoUpdateGeo;
        _updateUrl.Text = _s.UpdateUrl;
        _checkUpdates.Checked = _s.CheckUpdatesOnStartup;
        _hkToggle.Checked = _s.HotkeyToggle;
        _hkNext.Checked = _s.HotkeyNext;
        _tray.Checked = _s.MinimizeToTray;
        _startup.Checked = _s.StartWithWindows;
        _autoCheckNew.Checked = _s.AutoCheckNew;
        _deadDays.Value = Math.Clamp(_s.DeadRetentionDays, 1, 3650);
        _maxProfiles.Value = Math.Clamp(_s.MaxProfiles, 0, 1000000);
        _staleMisses.Value = Math.Clamp(_s.StaleMisses, 0, 100);
        _jitter.Value = Math.Clamp(_s.SourceJitterMinutes, 0, 60);
        _allowBackgroundNetwork.Checked = _s.AllowBackgroundNetwork;
        _downloadOnStartup.Checked = _s.DownloadOnStartup;
        _preferLatency.Checked = _s.PreferLowestLatency;
        var only = ProxySelector.ParseKind(_s.OnlyKind);
        _onlyKind.SelectedIndex = only.HasValue ? (int)only.Value + 1 : 0;
        _allowCountries.Text = _s.AllowedCountries;
        _denyCountries.Text = _s.ExcludedCountries;

        var ok = new UiButton { Text = "OK", Kind = UiKind.Primary, Location = new Point(406, 412), Width = 90, Height = 28, Margin = new Padding(0) };
        var cancel = new UiButton { Text = "Отмена", Kind = UiKind.Normal, Location = new Point(502, 412), Width = 90, Height = 28, Margin = new Padding(0) };
        ok.Click += OnOk;
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        Theme.StyleDialog(this);
    }

    private static Label MakeInfo(Control parent, string text, int x, int y, int w, int h)
    {
        var l = new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            ForeColor = SystemColors.GrayText,
        };
        parent.Controls.Add(l);
        return l;
    }

    private static void ConfigureNum(NumericUpDown n, int min, int max, int inc)
    {
        n.Minimum = min;
        n.Maximum = max;
        n.Increment = inc;
    }

    private static void AddRow(Control page, string label, Control ctl, ref int y, int ctlWidth)
    {
        page.Controls.Add(new Label { Text = label, Location = new Point(16, y + 4), AutoSize = true });
        ctl.Location = new Point(250, y);
        ctl.Width = ctlWidth;
        page.Controls.Add(ctl);
        y += 34;
    }

    private bool IsValidHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && !string.IsNullOrEmpty(u.Host);

    private void OnOk(object? sender, EventArgs e)
    {
        string url = _url.Text.Trim();
        if (!IsValidHttpUrl(url))
        {
            Warn("Тестовый URL должен быть корректным адресом http:// или https://.", _url);
            return;
        }
        int lp = (int)_localHttp.Value;
        int ls = (int)_localSocks.Value;
        if (lp == ls)
        {
            Warn("HTTP-порт и SOCKS5-порт локального прокси не должны совпадать.", _localHttp);
            return;
        }
        string geoUrl = _geoUrl.Text.Trim();
        if (geoUrl.Length > 0 && !IsValidHttpUrl(geoUrl))
        {
            Warn("URL базы стран должен быть корректным адресом http:// или https:// (или оставьте поле пустым).", _geoUrl);
            return;
        }
        string updUrl = _updateUrl.Text.Trim();
        if (updUrl.Length > 0 &&
            (!Uri.TryCreate(updUrl, UriKind.Absolute, out var updateUri) ||
             updateUri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(updateUri.Host)))
        {
            Warn("URL манифеста обновлений должен использовать HTTPS (или оставьте поле пустым).", _updateUrl);
            return;
        }

        _s.TestUrl = url;
        _s.TimeoutMs = (int)_timeout.Value;
        _s.Threads = (int)_threads.Value;
        _s.CheckDelayMs = (int)_checkDelay.Value;
        _s.KeepAliveIntervalSec = (int)_keepAlive.Value;
        _s.AutoSwitchIntervalSec = (int)_autoSwitch.Value;
        _s.BypassList = _bypass.Text.Trim();
        _s.LocalProxyEnabled = _localEnabled.Checked;
        _s.LocalHttpPort = lp;
        _s.LocalSocksPort = ls;
        _s.GeoUrl = geoUrl;
        _s.AutoUpdateGeo = _autoGeo.Checked;
        _s.UpdateUrl = updUrl;
        _s.CheckUpdatesOnStartup = _checkUpdates.Checked;
        _s.HotkeyToggle = _hkToggle.Checked;
        _s.HotkeyNext = _hkNext.Checked;
        _s.MinimizeToTray = _tray.Checked;
        _s.StartWithWindows = _startup.Checked;
        _s.AutoCheckNew = _autoCheckNew.Checked;
        _s.DeadRetentionDays = (int)_deadDays.Value;
        _s.MaxProfiles = (int)_maxProfiles.Value;
        _s.StaleMisses = (int)_staleMisses.Value;
        _s.SourceJitterMinutes = (int)_jitter.Value;
        _s.AllowBackgroundNetwork = _allowBackgroundNetwork.Checked;
        _s.DownloadOnStartup = _downloadOnStartup.Checked;
        _s.PreferLowestLatency = _preferLatency.Checked;
        _s.OnlyKind = _onlyKind.SelectedIndex <= 0 ? "" : Kinds.WireName((ProxyKind)(_onlyKind.SelectedIndex - 1));
        _s.AllowedCountries = _allowCountries.Text.Trim();
        _s.ExcludedCountries = _denyCountries.Text.Trim();

        DialogResult = DialogResult.OK;
        Close();
    }

    private void Warn(string message, Control focus)
    {
        MessageBox.Show(this, message, "ProxyGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        focus.Focus();
    }
}
