using System.Drawing;
using System.Windows.Forms;
using ProxyGate.Core;

namespace ProxyGate.App;

public enum SwitchMode
{
    Direct,
    Manual,
    KeepAlive,
    AutoSwitch,
}

public sealed class MainForm : Form
{
    private const int HotkeyToggleId = 1;
    private const int HotkeyNextId = 2;

    private readonly ProfileStore _store;
    private List<ProxyProfile> _profiles;
    private AppSettings _settings;
    private string? _activeId;
    private SwitchMode _mode = SwitchMode.Direct;
    private string _lastRealIp = "";
    private readonly GeoDb _geo = new();
    private readonly LocalProxyServer _localProxy = new();

    private MenuStrip _menu = null!;
    private ToolStrip _tool = null!;
    private ToolStripButton _btnStop = null!;
    private SplitContainer _split = null!;
    private ListView _list = null!;
    private TextBox _details = null!;
    private TextBox _log = null!;
    private StatusStrip _status = null!;
    private ToolStripStatusLabel _lblMode = null!;
    private ToolStripStatusLabel _lblStats = null!;
    private ToolStripStatusLabel _lblLocal = null!;
    private ToolStripStatusLabel _lblActive = null!;
    private ToolStripProgressBar _progress = null!;
    private NotifyIcon _tray = null!;
    private ContextMenuStrip _trayMenu = null!;
    private ToolStripMenuItem _miTrayDirect = null!;
    private ToolStripMenuItem _miTrayKeep = null!;
    private ToolStripMenuItem _miTrayAuto = null!;
    private ToolStripMenuItem _miTrayLocal = null!;
    private ToolStripMenuItem _miTrayQuickSep = null!;
    private ToolStripSeparator _miTrayQuickEnd = null!;
    private ToolStripMenuItem _miTrayExit = null!;
    private ToolStripMenuItem _miModeDirect = null!;
    private ToolStripMenuItem _miKeepAlive = null!;
    private ToolStripMenuItem _miAutoSwitch = null!;
    private ToolStripMenuItem _miLocalProxy = null!;
    private ToolStripMenuItem _miStop = null!;
    private System.Windows.Forms.Timer _timer = null!;

    private CancellationTokenSource? _scanCts;
    private bool _keepBusy;
    private bool _autoBusy;
    private int _keepTick;
    private int _autoTick;
    private bool _exiting;
    private bool _firstShown;
    private bool _downloading;
    private bool _updating;
    private bool _geoBusy;
    private int _schedTick;
    private TextBox _search = null!;
    private ComboBox _filterKind = null!;
    private ComboBox _filterState = null!;
    private ComboBox _filterCountry = null!;
    private System.Windows.Forms.Timer _filterTimer = null!;
    private readonly List<string> _countryCodes = new() { "" };
    private readonly Dictionary<string, ListViewItem> _rows = new();
    private bool _filterUpdating;
    private int _sortColumn = -1;
    private bool _sortAsc = true;
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private ToolStripMenuItem _miDelDeadOld = null!;

    public MainForm()
    {
        _store = new ProfileStore(ProfileStore.DefaultDir());
        _profiles = _store.LoadProfiles();
        _settings = _store.LoadSettings();

        Text = "ProxyGate — менеджер и переключатель прокси";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1120, 720);
        MinimumSize = new Size(920, 560);
        Icon = LoadAppIcon();

        BuildUi();
        BuildTray();
        RestoreState();

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += async (_, _) => await OnTimerTickAsync();
        _timer.Start();
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var ic = Icon.ExtractAssociatedIcon(exe);
                if (ic != null) return ic;
            }
        }
        catch
        {
            // fall back to a system icon
        }
        return SystemIcons.Shield;
    }

    private static string CurrentVersion() => (Application.ProductVersion ?? "0.0.0").Split('+')[0];

    // ------------------------------------------------------------------ UI

    private void BuildUi()
    {
        _menu = new MenuStrip();

        var file = new ToolStripMenuItem("Файл");
        file.DropDownItems.Add("Импорт из файла…", null, (_, _) => ImportFromFile());
        file.DropDownItems.Add("Импорт из буфера обмена", null, (_, _) => ImportFromClipboard());
        file.DropDownItems.Add("Экспорт списка в файл…", null, (_, _) => ExportToFile());
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add("Выход", null, (_, _) => ExitApp());

        var edit = new ToolStripMenuItem("Правка");
        edit.DropDownItems.Add("Добавить прокси…", null, (_, _) => AddProfile());
        edit.DropDownItems.Add("Изменить…", null, (_, _) => EditSelected());
        edit.DropDownItems.Add("Дублировать", null, (_, _) => DuplicateSelected());
        edit.DropDownItems.Add("Удалить", null, (_, _) => DeleteSelected());
        edit.DropDownItems.Add(new ToolStripSeparator());
        edit.DropDownItems.Add("Удалить мёртвые", null, (_, _) => CleanupProfiles("dead"));
        edit.DropDownItems.Add("Удалить непроверенные", null, (_, _) => CleanupProfiles("unchecked"));
        _miDelDeadOld = new ToolStripMenuItem($"Удалить мёртвые старше {Math.Max(1, _settings.DeadRetentionDays)} дн.", null, (_, _) => CleanupProfiles("old-dead"));
        edit.DropDownItems.Add(_miDelDeadOld);
        edit.DropDownItems.Add(new ToolStripSeparator());
        edit.DropDownItems.Add("Выделить все", null, (_, _) =>
        {
            foreach (ListViewItem it in _list.Items) it.Selected = true;
        });

        var proxy = new ToolStripMenuItem("Прокси");
        proxy.DropDownItems.Add("Подключиться к выбранному", null, (_, _) => ConnectSelected());
        proxy.DropDownItems.Add("Проверить соединение (IP, DNS, утечки)…", null, (_, _) => OpenConnectionCheck());
        proxy.DropDownItems.Add(new ToolStripSeparator());
        _miModeDirect = new ToolStripMenuItem("Прямое соединение (без прокси)");
        _miModeDirect.Click += (_, _) => ApplyDirect();
        _miKeepAlive = new ToolStripMenuItem("Режим Keep-Alive");
        _miKeepAlive.Click += (_, _) => StartMode(SwitchMode.KeepAlive);
        _miAutoSwitch = new ToolStripMenuItem("Режим авто-переключения");
        _miAutoSwitch.Click += (_, _) => StartMode(SwitchMode.AutoSwitch);
        _miLocalProxy = new ToolStripMenuItem("Локальный прокси-сервер (127.0.0.1)");
        _miLocalProxy.Click += (_, _) => ToggleLocalProxy();
        proxy.DropDownItems.Add(_miModeDirect);
        proxy.DropDownItems.Add(_miKeepAlive);
        proxy.DropDownItems.Add(_miAutoSwitch);
        proxy.DropDownItems.Add(new ToolStripSeparator());
        proxy.DropDownItems.Add(_miLocalProxy);
        proxy.DropDownItems.Add(new ToolStripSeparator());
        proxy.DropDownItems.Add("Скачать списки прокси", null, (_, _) => _ = DownloadSourcesAsync());
        proxy.DropDownItems.Add("Источники списков…", null, (_, _) => OpenSources());
        proxy.DropDownItems.Add(new ToolStripSeparator());
        proxy.DropDownItems.Add("Проверить выбранные", null, (_, _) => ScanSelected());
        proxy.DropDownItems.Add("Проверить все", null, (_, _) => ScanAll());
        proxy.DropDownItems.Add("Проверить отфильтрованные", null, (_, _) => ScanFiltered());
        _miStop = new ToolStripMenuItem("Остановить проверку", null, (_, _) => _scanCts?.Cancel());
        _miStop.Enabled = false;
        proxy.DropDownItems.Add(_miStop);

        var view = new ToolStripMenuItem("Вид");
        view.DropDownItems.Add("Настройки…", null, (_, _) => OpenSettings());
        view.DropDownItems.Add("Обновить базу стран (IP2Country)", null, (_, _) => _ = InitGeoAsync(force: true));
        view.DropDownItems.Add("Проверить обновления…", null, (_, _) => _ = CheckUpdatesAsync(silent: false));
        view.DropDownItems.Add("Очистить журнал", null, (_, _) => _log.Clear());

        _menu.Items.AddRange(new ToolStripItem[] { file, edit, proxy, view });

        _tool = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, RenderMode = ToolStripRenderMode.System };
        _tool.Items.Add(MakeButton("Добавить", () => AddProfile()));
        _tool.Items.Add(MakeButton("Изменить", () => EditSelected()));
        _tool.Items.Add(MakeButton("Удалить", () => DeleteSelected()));
        _tool.Items.Add(new ToolStripSeparator());
        _tool.Items.Add(MakeButton("Импорт", () => ImportFromFile()));
        _tool.Items.Add(MakeButton("Экспорт", () => ExportToFile()));
        _tool.Items.Add(MakeButton("Скачать", () => _ = DownloadSourcesAsync()));
        _tool.Items.Add(new ToolStripSeparator());
        _tool.Items.Add(MakeButton("Подключить", () => ConnectSelected()));
        _tool.Items.Add(MakeButton("Без прокси", () => ApplyDirect()));
        _tool.Items.Add(MakeButton("Соединение", () => OpenConnectionCheck()));
        _tool.Items.Add(new ToolStripSeparator());
        _tool.Items.Add(MakeButton("Проверить", () => ScanSelected()));
        _btnStop = MakeButton("Стоп", () => _scanCts?.Cancel());
        _btnStop.Enabled = false;
        _tool.Items.Add(_btnStop);

        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = true,
            GridLines = true,
            BorderStyle = BorderStyle.None,
        };
        _list.Columns.Add("Имя", 135);
        _list.Columns.Add("Тип", 62);
        _list.Columns.Add("Узел", 118);
        _list.Columns.Add("Порт", 48);
        _list.Columns.Add("Страна", 105);
        _list.Columns.Add("Состояние", 92);
        _list.Columns.Add("Задержка", 66);
        _list.Columns.Add("IP выхода", 105);
        _list.Columns.Add("Группа", 80);
        _list.SelectedIndexChanged += (_, _) => UpdateDetails();
        _list.DoubleClick += (_, _) => EditSelected();
        _list.ColumnClick += ListColumnClick;
        _list.ContextMenuStrip = BuildListMenu();

        _details = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.Window,
        };
        _log = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = SystemColors.Window,
            Font = new Font("Consolas", 9f),
        };

        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(6),
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 185f));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        right.Controls.Add(_details, 0, 0);
        right.Controls.Add(_log, 0, 1);

        _split = new SplitContainer
        {
            // Set a large enough size first: min sizes are validated against the current width.
            Size = new Size(1120, 640),
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            Panel1MinSize = 300,
            Panel2MinSize = 240,
            SplitterWidth = 6,
        };
        _split.SplitterDistance = 760;
        var filterBar = BuildFilterBar();
        _split.Panel1.Controls.Add(_list);
        _split.Panel1.Controls.Add(filterBar);
        _split.Panel2.Controls.Add(right);

        _status = new StatusStrip();
        _lblMode = new ToolStripStatusLabel { Text = "Режим: прямое соединение", Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        _lblStats = new ToolStripStatusLabel { Text = "Всего: 0 | рабочих: 0" };
        _lblLocal = new ToolStripStatusLabel { Text = "Лок. прокси: выкл" };
        _progress = new ToolStripProgressBar { Visible = false, Width = 140 };
        _lblActive = new ToolStripStatusLabel { Text = "Активный прокси: нет" };
        _status.Items.AddRange(new ToolStripItem[] { _lblMode, _lblStats, _lblLocal, _progress, _lblActive });

        Controls.Add(_split);
        Controls.Add(_status);
        Controls.Add(_tool);
        Controls.Add(_menu);
        MainMenuStrip = _menu;

        RefreshList();
    }

    private static ToolStripButton MakeButton(string text, Action onClick)
    {
        var b = new ToolStripButton(text)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            AutoSize = true,
            Margin = new Padding(2, 1, 2, 1),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private ContextMenuStrip BuildListMenu()
    {
        var cm = new ContextMenuStrip();
        cm.Items.Add("Подключиться к выбранному", null, (_, _) => ConnectSelected());
        cm.Items.Add("Проверить выбранные", null, (_, _) => ScanSelected());
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add("Изменить…", null, (_, _) => EditSelected());
        cm.Items.Add("Дублировать", null, (_, _) => DuplicateSelected());
        cm.Items.Add("Удалить", null, (_, _) => DeleteSelected());
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add("Копировать адрес", null, (_, _) =>
        {
            var sel = SelectedProfiles();
            if (sel.Count == 0) return;
            try
            {
                Clipboard.SetText(string.Join("\r\n", sel.Select(p => $"{Kinds.WireName(p.Kind)}={p.Address}")));
                AppendLog($"Скопировано адресов: {sel.Count}.");
            }
            catch (Exception ex)
            {
                AppendLog("Буфер обмена недоступен: " + ex.Message);
            }
        });
        return cm;
    }

    private void BuildTray()
    {
        _trayMenu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Открыть ProxyGate");
        open.Font = new Font(open.Font, FontStyle.Bold);
        open.Click += (_, _) => ShowMain();
        var next = new ToolStripMenuItem("Следующий рабочий прокси");
        next.ShortcutKeyDisplayString = "Ctrl+Alt+N";
        next.Click += (_, _) => SwitchToNext(SwitchMode.Manual);
        var checkConn = new ToolStripMenuItem("Проверить соединение (IP, DNS, утечки)…");
        checkConn.Click += (_, _) => OpenConnectionCheck();
        _miTrayDirect = new ToolStripMenuItem("Прямое соединение (без прокси)");
        _miTrayDirect.Click += (_, _) => ApplyDirect();
        _miTrayKeep = new ToolStripMenuItem("Режим Keep-Alive");
        _miTrayKeep.Click += (_, _) => StartMode(SwitchMode.KeepAlive);
        _miTrayAuto = new ToolStripMenuItem("Режим авто-переключения");
        _miTrayAuto.Click += (_, _) => StartMode(SwitchMode.AutoSwitch);
        _miTrayLocal = new ToolStripMenuItem("Локальный прокси-сервер (127.0.0.1)");
        _miTrayLocal.Click += (_, _) => ToggleLocalProxy();
        var download = new ToolStripMenuItem("Скачать списки прокси");
        download.Click += (_, _) => _ = DownloadSourcesAsync();
        _miTrayQuickSep = new ToolStripMenuItem("Рабочие прокси:") { Enabled = false };
        _miTrayQuickEnd = new ToolStripSeparator();
        _miTrayExit = new ToolStripMenuItem("Выход");
        _miTrayExit.Click += (_, _) => ExitApp();

        _trayMenu.Items.AddRange(new ToolStripItem[]
        {
            open, next, checkConn, new ToolStripSeparator(),
            _miTrayDirect, _miTrayKeep, _miTrayAuto, _miTrayLocal,
            new ToolStripSeparator(), download,
            new ToolStripSeparator(), _miTrayQuickSep, _miTrayQuickEnd,
            _miTrayExit,
        });
        _trayMenu.Opening += (_, _) => RebuildTrayQuickList();

        _tray = new NotifyIcon
        {
            Text = "ProxyGate — переключатель прокси",
            Icon = Icon,
            Visible = true,
            ContextMenuStrip = _trayMenu,
        };
        _tray.DoubleClick += (_, _) => ShowMain();
    }

    private void RebuildTrayQuickList()
    {
        int sepIdx = _trayMenu.Items.IndexOf(_miTrayQuickSep);
        int endIdx = _trayMenu.Items.IndexOf(_miTrayQuickEnd);
        for (int i = endIdx - 1; i > sepIdx; i--)
            _trayMenu.Items.RemoveAt(i);

        var working = _profiles
            .Where(p => States.IsWorking(p.State))
            .OrderBy(p => p.LatencyMs > 0 ? p.LatencyMs : int.MaxValue)
            .Take(12)
            .ToList();

        int pos = sepIdx + 1;
        if (working.Count == 0)
        {
            _trayMenu.Items.Insert(pos, new ToolStripMenuItem("(нет проверенных рабочих прокси)") { Enabled = false });
            return;
        }
        foreach (var p in working)
        {
            var captured = p;
            string country = p.Country.Length > 0 ? " [" + p.Country + "]" : "";
            var it = new ToolStripMenuItem($"{p.Name}{country}  {p.LatencyMs} мс")
            {
                Checked = p.Id == _activeId,
            };
            it.Click += (_, _) => ConnectTo(captured, SwitchMode.Manual);
            _trayMenu.Items.Insert(pos++, it);
        }
    }

    // -------------------------------------------------------------- state

    private void RestoreState()
    {
        _mode = _settings.Mode switch
        {
            "manual" => SwitchMode.Manual,
            "keepalive" => SwitchMode.KeepAlive,
            "auto" => SwitchMode.AutoSwitch,
            _ => SwitchMode.Direct,
        };
        var saved = string.IsNullOrEmpty(_settings.ActiveId)
            ? null
            : _profiles.FirstOrDefault(p => p.Id == _settings.ActiveId);

        // Restoring the last mode and active proxy does not switch the
        // Windows system proxy: that happens only on an explicit user action.
        if (_mode != SwitchMode.Direct && saved != null)
        {
            _activeId = saved.Id;
        }
        else if (_mode != SwitchMode.Direct)
        {
            _mode = SwitchMode.Direct;
        }
        if (_mode != SwitchMode.Direct)
            AppendLog("Восстановлен режим (прокси выбран в приложении). Системный прокси не изменён.");
        UpdateStatus();
        RefreshList();
    }

    private ProxyProfile? ActiveProfile() =>
        _activeId == null ? null : _profiles.FirstOrDefault(p => p.Id == _activeId);

    private TestOptions BuildOptions() => new()
    {
        TestUrl = _settings.TestUrl,
        TimeoutMs = _settings.TimeoutMs,
        RealIp = _lastRealIp,
    };

    private void SaveProfiles() => _store.SaveProfiles(_profiles);

    private void SaveSettings()
    {
        _settings.ActiveId = _activeId ?? "";
        _settings.Mode = _mode switch
        {
            SwitchMode.Manual => "manual",
            SwitchMode.KeepAlive => "keepalive",
            SwitchMode.AutoSwitch => "auto",
            _ => "direct",
        };
        _store.SaveSettings(_settings);
    }

    private void AppendLog(string text)
    {
        if (IsDisposed) return;
        _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");
    }

    private void ShowMain()
    {
        if (!Visible) Show();
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    // -------------------------------------------------------------- list

    private Panel BuildFilterBar()
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = 62, Padding = new Padding(4, 4, 4, 2) };
        var lblSearch = new Label { Text = "Поиск:", Location = new Point(4, 10), AutoSize = true };
        _search = new TextBox { Location = new Point(50, 6), Width = 200 };
        _search.TextChanged += (_, _) =>
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        };
        var lblKind = new Label { Text = "Тип:", Location = new Point(258, 10), AutoSize = true };
        _filterKind = new ComboBox
        {
            Location = new Point(292, 5), Width = 78, DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _filterKind.Items.AddRange(new object[] { "Все", "HTTP", "HTTPS", "SOCKS4", "SOCKS5" });
        _filterKind.SelectedIndex = 0;
        _filterKind.SelectedIndexChanged += (_, _) => OnFilterChanged();
        var lblState = new Label { Text = "Состояние:", Location = new Point(378, 10), AutoSize = true };
        _filterState = new ComboBox
        {
            Location = new Point(446, 5), Width = 112, DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _filterState.Items.AddRange(new object[] { "Все", "Рабочие", "Мёртвые", "Непроверенные", "Нужен пароль" });
        _filterState.SelectedIndex = 0;
        _filterState.SelectedIndexChanged += (_, _) => OnFilterChanged();
        var lblCountry = new Label { Text = "Страна:", Location = new Point(4, 40), AutoSize = true };
        _filterCountry = new ComboBox
        {
            Location = new Point(50, 35), Width = 190, DropDownStyle = ComboBoxStyle.DropDownList,
        };
        _filterCountry.Items.Add("Все страны");
        _filterCountry.SelectedIndex = 0;
        _filterCountry.DropDown += (_, _) => FillCountryFilter();
        _filterCountry.SelectedIndexChanged += (_, _) => OnFilterChanged();
        var hint = new Label
        {
            Text = "Сортировка — щелчок по заголовку столбца.",
            Location = new Point(250, 40),
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
        };
        _filterTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            RefreshList();
        };
        bar.Controls.AddRange(new Control[]
        {
            lblSearch, _search, lblKind, _filterKind, lblState, _filterState, lblCountry, _filterCountry, hint,
        });
        return bar;
    }

    private void RefreshList()
    {
        var view = FilteredProfiles().ToList();
        _rows.Clear();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var p in view)
        {
            var it = new ListViewItem(new[]
            {
                p.Name,
                Kinds.ShortName(p.Kind),
                p.Host,
                p.Port.ToString(),
                CountryShort(p),
                States.Russian(p.State),
                p.LatencyMs > 0 ? $"{p.LatencyMs} мс" : "",
                p.ExitIp,
                p.Group,
            })
            {
                Tag = p,
            };
            ApplyRowStyle(it, p);
            _list.Items.Add(it);
            _rows[p.Id] = it;
        }
        _list.EndUpdate();
        UpdateStats();
        UpdateDetails();
    }

    private IEnumerable<ProxyProfile> FilteredProfiles()
    {
        IEnumerable<ProxyProfile> query = _profiles.Where(MatchesFilter);
        if (_sortColumn < 0) return query;
        var cmp = Comparer<ProxyProfile>.Create((a, b) => CompareProfiles(a, b, _sortColumn));
        return _sortAsc ? query.OrderBy(p => p, cmp) : query.OrderByDescending(p => p, cmp);
    }

    private bool MatchesFilter(ProxyProfile p)
    {
        if (_filterKind.SelectedIndex > 0 && (int)p.Kind != _filterKind.SelectedIndex - 1) return false;
        switch (_filterState.SelectedIndex)
        {
            case 1 when !States.IsWorking(p.State): return false;
            case 2 when p.State != ProxyState.Dead: return false;
            case 3 when p.State != ProxyState.Unknown: return false;
            case 4 when p.State != ProxyState.Private: return false;
        }
        string country = SelectedCountryCode();
        if (country.Length > 0 && !string.Equals(p.Country, country, StringComparison.OrdinalIgnoreCase)) return false;
        string text = _search.Text.Trim();
        if (text.Length == 0) return true;
        string hay = $"{p.Name} {p.Address} {p.Group} {p.ExitIp} {p.Country} {GeoDb.CountryName(p.Country)} {Kinds.ShortName(p.Kind)}".ToLowerInvariant();
        foreach (var token in text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!hay.Contains(token, StringComparison.Ordinal)) return false;
        return true;
    }

    private string SelectedCountryCode()
    {
        int i = _filterCountry.SelectedIndex;
        return i >= 0 && i < _countryCodes.Count ? _countryCodes[i] : "";
    }

    private void FillCountryFilter()
    {
        string current = SelectedCountryCode();
        int oldIndex = _filterCountry.SelectedIndex;
        var codes = _profiles
            .Select(p => p.Country)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => GeoDb.CountryName(c), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        bool same = codes.Count == _countryCodes.Count - 1 &&
                    codes.Select((c, i) => string.Equals(c, _countryCodes[i + 1], StringComparison.OrdinalIgnoreCase)).All(x => x);
        if (same) return;
        _filterUpdating = true;
        _countryCodes.Clear();
        _countryCodes.Add("");
        _countryCodes.AddRange(codes);
        _filterCountry.Items.Clear();
        _filterCountry.Items.Add("Все страны");
        foreach (var c in codes) _filterCountry.Items.Add($"{c} — {GeoDb.CountryName(c)}");
        int idx = _countryCodes.FindIndex(c => c.Equals(current, StringComparison.OrdinalIgnoreCase));
        _filterCountry.SelectedIndex = idx >= 0 ? idx : 0;
        _filterUpdating = false;
        if (_filterCountry.SelectedIndex != oldIndex) RefreshList();
    }

    private void OnFilterChanged()
    {
        if (_filterUpdating) return;
        RefreshList();
    }

    private void ListColumnClick(object? sender, ColumnClickEventArgs e)
    {
        if (_sortColumn == e.Column) _sortAsc = !_sortAsc;
        else
        {
            _sortColumn = e.Column;
            _sortAsc = true;
        }
        RefreshList();
    }

    private static int CompareProfiles(ProxyProfile a, ProxyProfile b, int col)
    {
        int c = col switch
        {
            0 => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
            1 => ((int)a.Kind).CompareTo((int)b.Kind),
            2 => string.Compare(a.Host, b.Host, StringComparison.OrdinalIgnoreCase),
            3 => a.Port.CompareTo(b.Port),
            4 => string.Compare(CountrySortKey(a), CountrySortKey(b), StringComparison.CurrentCultureIgnoreCase),
            5 => string.Compare(States.Russian(a.State), States.Russian(b.State), StringComparison.CurrentCultureIgnoreCase),
            6 => LatencyRank(a).CompareTo(LatencyRank(b)),
            7 => string.Compare(a.ExitIp, b.ExitIp, StringComparison.OrdinalIgnoreCase),
            8 => string.Compare(a.Group, b.Group, StringComparison.CurrentCultureIgnoreCase),
            _ => 0,
        };
        if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        return c;
    }

    private static string CountrySortKey(ProxyProfile p) =>
        string.IsNullOrEmpty(p.Country) ? "" : GeoDb.CountryName(p.Country) + " " + p.Country;

    private static int LatencyRank(ProxyProfile p) => p.LatencyMs > 0 ? p.LatencyMs : int.MaxValue;

    private static string CountryShort(ProxyProfile p) =>
        string.IsNullOrEmpty(p.Country) ? "" : $"{p.Country} {GeoDb.CountryName(p.Country)}";

    private static void ApplyRowStyle(ListViewItem it, ProxyProfile p)
    {
        it.ForeColor = p.State switch
        {
            ProxyState.Dead or ProxyState.Private => Color.Gray,
            ProxyState.Alive or ProxyState.Anonymous or ProxyState.Elite or ProxyState.Socks4 or ProxyState.Socks5 => Color.FromArgb(0, 110, 40),
            ProxyState.Checking => Color.FromArgb(30, 80, 170),
            _ => SystemColors.WindowText,
        };
    }

    private void RefreshRow(ProxyProfile p)
    {
        if (!_rows.TryGetValue(p.Id, out var it)) return;
        it.SubItems[4].Text = CountryShort(p);
        it.SubItems[5].Text = States.Russian(p.State);
        it.SubItems[6].Text = p.LatencyMs > 0 ? $"{p.LatencyMs} мс" : "";
        it.SubItems[7].Text = p.ExitIp;
        ApplyRowStyle(it, p);
    }

    private void UpdateStats()
    {
        int working = _profiles.Count(p => States.IsWorking(p.State));
        int shown = _list.Items.Count;
        _lblStats.Text = shown == _profiles.Count
            ? $"Всего: {_profiles.Count} | рабочих: {working}"
            : $"Всего: {_profiles.Count} | показано: {shown} | рабочих: {working}";
    }

    private void UpdateDetails()
    {
        var sel = SelectedProfiles();
        if (sel.Count != 1)
        {
            _details.Text = sel.Count == 0
                ? "Выберите прокси в списке, чтобы увидеть подробности.\r\n\r\n" +
                  "1. Нажмите «Скачать» или добавьте прокси вручную.\r\n" +
                  "2. Нажмите «Проверить» — программа определит тип, анонимность, страну и скорость.\r\n" +
                  "3. Выберите рабочий прокси и нажмите «Подключить».\r\n\r\n" +
                  "Горячие клавиши: Ctrl+Alt+P — включить/выключить прокси, Ctrl+Alt+N — следующий рабочий прокси.\r\n" +
                  "Локальный прокси (для программ без системного прокси): меню «Прокси → Локальный прокси-сервер»."
                : $"Выбрано прокси: {sel.Count}";
            return;
        }
        var p = sel[0];
        string country = string.IsNullOrEmpty(p.Country) ? "—" : $"{GeoDb.CountryName(p.Country)} ({p.Country})";
        _details.Text =
            $"Имя: {p.Name}\r\n" +
            $"Адрес: {p.Address}\r\n" +
            $"Тип: {Kinds.ShortName(p.Kind)}\r\n" +
            $"Логин: {(string.IsNullOrEmpty(p.Username) ? "—" : p.Username)}\r\n" +
            $"Страна: {country}\r\n" +
            $"Группа: {(string.IsNullOrEmpty(p.Group) ? "—" : p.Group)}\r\n" +
            $"Состояние: {States.Russian(p.State)}{(p.LatencyMs > 0 ? $" ({p.LatencyMs} мс)" : "")}\r\n" +
            $"IP выхода: {(string.IsNullOrEmpty(p.ExitIp) ? "—" : p.ExitIp)}\r\n" +
            $"Последняя проверка: {(string.IsNullOrEmpty(p.LastChecked) ? "—" : p.LastChecked)}\r\n" +
            (string.IsNullOrEmpty(p.Source) ? "" : $"Источник: {p.Source}\r\n") +
            $"Заметка: {(string.IsNullOrEmpty(p.Note) ? "—" : p.Note)}";
    }

    private void UpdateStatus()
    {
        _lblMode.Text = _mode switch
        {
            SwitchMode.Direct => "Режим: прямое соединение",
            SwitchMode.Manual => "Режим: прокси (вручную)",
            SwitchMode.KeepAlive => $"Режим: Keep-Alive (каждые {Math.Max(5, _settings.KeepAliveIntervalSec)} с)",
            SwitchMode.AutoSwitch => $"Режим: авто-переключение (каждые {AutoInterval()} с)",
            _ => "",
        };
        var active = ActiveProfile();
        _lblActive.Text = active != null ? $"Активный прокси: {active.Name} [{active.Address}]" : "Активный прокси: нет";
        _miModeDirect.Checked = _mode == SwitchMode.Direct;
        _miKeepAlive.Checked = _mode == SwitchMode.KeepAlive;
        _miAutoSwitch.Checked = _mode == SwitchMode.AutoSwitch;
        _miTrayDirect.Checked = _mode == SwitchMode.Direct;
        _miTrayKeep.Checked = _mode == SwitchMode.KeepAlive;
        _miTrayAuto.Checked = _mode == SwitchMode.AutoSwitch;
        _miLocalProxy.Checked = _localProxy.IsRunning;
        _miTrayLocal.Checked = _localProxy.IsRunning;
        UpdateLocalLabel();
    }

    private void UpdateLocalLabel()
    {
        if (_localProxy.IsRunning)
        {
            _lblLocal.Text =
                $"Лок. прокси :{_localProxy.HttpPort}/:{_localProxy.SocksPort} · соед. {_localProxy.ActiveConnections} · " +
                $"↑{FmtBytes(_localProxy.BytesUp)} ↓{FmtBytes(_localProxy.BytesDown)}";
        }
        else
        {
            _lblLocal.Text = "Лок. прокси: выкл";
        }
    }

    private static string FmtBytes(long b) =>
        b < 1024 ? $"{b} Б" : b < 1048576 ? $"{b / 1024.0:0.0} КБ" : $"{b / 1048576.0:0.0} МБ";

    private int AutoInterval() => _settings.AutoSwitchIntervalSec <= 0 ? 10 : _settings.AutoSwitchIntervalSec;

    private List<ProxyProfile> SelectedProfiles()
    {
        var res = new List<ProxyProfile>();
        foreach (ListViewItem it in _list.SelectedItems)
            if (it.Tag is ProxyProfile p) res.Add(p);
        return res;
    }

    private ProxyProfile? SingleSelected()
    {
        var sel = SelectedProfiles();
        return sel.Count == 1 ? sel[0] : null;
    }

    // -------------------------------------------------------------- actions

    private void ConnectSelected()
    {
        var sel = SelectedProfiles();
        if (sel.Count == 0)
        {
            AppendLog("Выберите прокси в списке.");
            return;
        }
        ConnectTo(sel[0], SwitchMode.Manual);
    }

    private void ConnectTo(ProxyProfile p, SwitchMode mode, bool switchSystemProxy = true)
    {
        if (switchSystemProxy)
        {
            try
            {
                SystemProxy.SetProxy(p, _settings.BypassList);
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось изменить системный прокси: " + ex.Message);
                return;
            }
        }
        _activeId = p.Id;
        _mode = mode;
        SaveSettings();
        string suffix = mode switch
        {
            SwitchMode.KeepAlive => " (Keep-Alive)",
            SwitchMode.AutoSwitch => " (авто-переключение)",
            _ => "",
        };
        AppendLog($"Активен прокси {p.Name} [{p.Address}]{suffix}.");
        try
        {
            _tray.ShowBalloonTip(2000, "ProxyGate", $"Активен прокси: {p.Address}", ToolTipIcon.Info);
        }
        catch
        {
            // balloon tips may be disabled by the system
        }
        UpdateStatus();
        UpdateDetails();
    }

    private void ApplyDirect(bool switchSystemProxy = true)
    {
        if (switchSystemProxy)
        {
            try
            {
                SystemProxy.SetDirect();
            }
            catch (Exception ex)
            {
                AppendLog("Не удалось отключить прокси: " + ex.Message);
                return;
            }
        }
        bool wasActive = _mode != SwitchMode.Direct;
        _activeId = null;
        _mode = SwitchMode.Direct;
        SaveSettings();
        if (wasActive) AppendLog("Прямое соединение (без прокси).");
        UpdateStatus();
    }

    private ProxyProfile? PickNextWorking(string? excludeId) =>
        ProxySelector.PickNext(_profiles, excludeId, _settings);

    private string NoWorkingMessage() =>
        _profiles.Any(p => States.IsWorking(p.State))
            ? "Нет рабочих прокси по правилам выбора: " + ProxySelector.DescribeRules(_settings) + "."
            : "Нет проверенных рабочих прокси для переключения. Сначала выполните проверку.";

    private void SwitchToNext(SwitchMode mode, bool switchSystemProxy = true)
    {
        var cur = ActiveProfile();
        var next = PickNextWorking(cur?.Id);
        if (next == null)
        {
            AppendLog(NoWorkingMessage());
            return;
        }
        ConnectTo(next, mode, switchSystemProxy);
    }

    private void StartMode(SwitchMode mode)
    {
        var cur = ActiveProfile();
        if (cur != null && States.IsWorking(cur.State))
        {
            ConnectTo(cur, mode);
            return;
        }
        var next = PickNextWorking(null);
        if (next == null)
        {
            AppendLog(NoWorkingMessage());
            UpdateStatus();
            return;
        }
        ConnectTo(next, mode);
    }

    private void ToggleProxy()
    {
        if (_mode == SwitchMode.Direct)
        {
            var cur = ActiveProfile();
            var next = cur != null && States.IsWorking(cur.State) ? cur : PickNextWorking(null);
            if (next == null)
            {
                AppendLog("Ctrl+Alt+P: " + NoWorkingMessage());
                return;
            }
            ConnectTo(next, SwitchMode.Manual);
        }
        else
        {
            ApplyDirect();
            AppendLog("Ctrl+Alt+P: прокси выключен.");
        }
    }

    // -------------------------------------------------------------- connection check

    private void OpenConnectionCheck()
    {
        var active = ActiveProfile();
        using var f = new ConnectionCheckForm(active, BuildOptions(), _geo);
        f.ShowDialog(this);
        if (f.Result != null)
        {
            string who = active != null ? $"через {active.Address}" : "напрямую";
            AppendLog($"Проверка соединения ({who}): {f.Result.Summary}");
            foreach (var w in f.Result.LeakWarnings)
                AppendLog("  Утечка: " + w);
        }
    }

    // -------------------------------------------------------------- local proxy

    private void ToggleLocalProxy()
    {
        _settings.LocalProxyEnabled = !_settings.LocalProxyEnabled;
        SaveSettings();
        ApplyLocalProxySetting();
    }

    private void ApplyLocalProxySetting()
    {
        if (_settings.LocalProxyEnabled)
        {
            if (_localProxy.IsRunning &&
                _localProxy.HttpPort == _settings.LocalHttpPort &&
                _localProxy.SocksPort == _settings.LocalSocksPort)
            {
                UpdateStatus();
                return;
            }
            StopLocalProxy();
            StartLocalProxy();
        }
        else
        {
            StopLocalProxy();
        }
        UpdateStatus();
    }

    private void StartLocalProxy()
    {
        try
        {
            _localProxy.Start(_settings.LocalHttpPort, _settings.LocalSocksPort, ActiveProfile);
            AppendLog($"Локальный прокси запущен: HTTP 127.0.0.1:{_localProxy.HttpPort}, SOCKS5 127.0.0.1:{_localProxy.SocksPort}.");
        }
        catch (Exception ex)
        {
            _settings.LocalProxyEnabled = false;
            SaveSettings();
            AppendLog($"Не удалось запустить локальный прокси (порты {_settings.LocalHttpPort}/{_settings.LocalSocksPort}): {ex.Message}");
        }
        UpdateStatus();
    }

    private void StopLocalProxy()
    {
        if (_localProxy.IsRunning)
        {
            _localProxy.Stop();
            AppendLog("Локальный прокси остановлен.");
        }
        UpdateStatus();
    }

    // -------------------------------------------------------------- geo / updates

    private async Task InitGeoAsync(bool force)
    {
        if (_geoBusy)
        {
            if (force) AppendLog("Операция с базой стран уже идёт.");
            return;
        }
        _geoBusy = true;
        string path = _store.GeoPath;
        try
        {
            if (!force && _geo.Count == 0 && File.Exists(path))
            {
                try
                {
                    await Task.Run(() => _geo.LoadFromFile(path));
                }
                catch
                {
                    // treat a broken cache file as empty; it will be re-downloaded below
                }
            }

            bool need = force ||
                        (_settings.AutoUpdateGeo && !string.IsNullOrWhiteSpace(_settings.GeoUrl) &&
                         (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(7)));

            if (need)
            {
                if (string.IsNullOrWhiteSpace(_settings.GeoUrl))
                {
                    if (force) AppendLog("URL базы стран не задан (Вид → Настройки → Страны).");
                }
                else
                {
                    AppendLog(force ? "Обновление базы стран (IP2Country)…" : "Загрузка базы стран (IP2Country)…");
                    var db = await GeoDb.DownloadAsync(_settings.GeoUrl, path);
                    _geo.CopyFrom(db);
                    AppendLog($"База стран готова: {_geo.Count} диапазонов IP.");
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog("База стран: " + ex.Message);
        }
        finally
        {
            _geoBusy = false;
        }
        ApplyCountriesAndRefresh();
    }

    private void ApplyCountriesAndRefresh()
    {
        if (_profiles.Count == 0) return;
        foreach (var p in _profiles)
        {
            string c = _geo.Lookup(p.Host);
            if (c != p.Country) p.Country = c;
        }
        if (!IsDisposed && IsHandleCreated) RefreshList();
    }

    private string GeoInfoText()
    {
        string path = _store.GeoPath;
        if (_geo.Count == 0) return "База стран не загружена";
        string date = File.Exists(path) ? File.GetLastWriteTime(path).ToString("dd.MM.yyyy") : "—";
        return $"База стран: {_geo.Count} диапазонов IP, файл от {date}";
    }

    private async Task CheckUpdatesAsync(bool silent)
    {
        if (_updating) return;
        if (string.IsNullOrWhiteSpace(_settings.UpdateUrl))
        {
            if (!silent) AppendLog("URL манифеста обновлений не задан (Вид → Настройки → Обновления).");
            return;
        }
        _updating = true;
        try
        {
            var manifest = await Updates.FetchManifestAsync(_settings.UpdateUrl);
            if (manifest == null)
            {
                AppendLog("Манифест обновлений пуст или некорректен.");
                return;
            }
            string current = CurrentVersion();
            if (!Updates.IsNewer(manifest.Version, current))
            {
                AppendLog($"Обновлений нет. Установлена версия {current} — последняя.");
                return;
            }
            AppendLog($"Доступно обновление {manifest.Version} (установлена {current}). {manifest.Notes}");
            if (silent)
            {
                try
                {
                    _tray.ShowBalloonTip(4000, "ProxyGate", $"Доступно обновление {manifest.Version}. Меню «Вид → Проверить обновления».", ToolTipIcon.Info);
                }
                catch
                {
                    // balloon tips may be disabled
                }
                return;
            }
            var answer = MessageBox.Show(this,
                $"Доступна версия {manifest.Version} (сейчас {current}).\r\n{manifest.Notes}\r\n\r\n" +
                "Скачать и установить сейчас? Программа закроется, обновит себя и запустится снова.",
                "ProxyGate — обновление", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            Directory.CreateDirectory(_store.UpdateDir);
            string dest = Path.Combine(_store.UpdateDir, "ProxyGate.new.exe");
            AppendLog("Загрузка обновления…");
            _progress.Visible = true;
            _progress.Maximum = 100;
            _progress.Value = 0;
            var progress = new Progress<double>(v =>
            {
                if (!IsDisposed) _progress.Value = Math.Min(100, (int)(v * 100));
            });
            await Updates.DownloadFileAsync(manifest.Url, dest, manifest.Sha256, CancellationToken.None, progress);
            _progress.Visible = false;
            AppendLog("Обновление загружено и проверено. Перезапуск…");
            if (!UpdateInstaller.Launch(dest, _store.UpdateDir, out string err))
            {
                AppendLog("Не удалось запустить установку обновления: " + err);
                return;
            }
            _exiting = true;
            Close();
        }
        catch (Exception ex)
        {
            _progress.Visible = false;
            AppendLog("Ошибка проверки обновлений: " + ex.Message);
        }
        finally
        {
            _updating = false;
        }
    }

    // -------------------------------------------------------------- download sources

    private async Task DownloadSourcesAsync()
    {
        if (_downloading)
        {
            AppendLog("Загрузка списков уже идёт.");
            return;
        }
        var sources = _settings.Sources.Where(s => s.Enabled && ProxySourceCatalog.IsValidUrl(s.Url)).ToList();
        if (sources.Count == 0)
        {
            AppendLog("Нет включённых источников списков. Добавьте их в «Прокси → Источники списков…».");
            return;
        }
        await RunDownloadAsync(sources, scheduled: false);
    }

    private Task DownloadDueSourcesAsync()
    {
        if (_downloading) return Task.CompletedTask;
        // With "do not download at startup" a never loaded source waits for its interval from the program start.
        DateTime? fallback = _settings.DownloadOnStartup ? null : _startedUtc;
        int jitter = Math.Max(0, _settings.SourceJitterMinutes);
        var due = _settings.Sources
            .Where(s => ProxySourceCatalog.IsDue(s, DateTime.UtcNow, jitter, fallback))
            .ToList();
        return due.Count == 0 ? Task.CompletedTask : RunDownloadAsync(due, scheduled: true);
    }

    /// Downloads enabled scheduled sources that were never loaded (for example, right after they were added).
    private Task LoadNewSourcesAsync()
    {
        if (_downloading) return Task.CompletedTask;
        var fresh = _settings.Sources
            .Where(s => s.Enabled && s.RefreshMinutes > 0 && string.IsNullOrWhiteSpace(s.LastLoadedUtc) &&
                        ProxySourceCatalog.IsValidUrl(s.Url))
            .ToList();
        return fresh.Count == 0 ? Task.CompletedTask : RunDownloadAsync(fresh, scheduled: false);
    }

    private async Task RunDownloadAsync(List<ProxySourceDef> sources, bool scheduled)
    {
        _downloading = true;
        AppendLog(scheduled
            ? $"Плановая загрузка списков прокси из {sources.Count} источников…"
            : $"Загрузка списков прокси из {sources.Count} источников…");
        try
        {
            using var http = HttpClients.Create(TimeSpan.FromSeconds(30));
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ProxyGate/1.4");
            var results = await Task.WhenAll(sources.Select(s => ProxySourceFetcher.FetchAsync(http, s)));

            int totalFound = 0, totalAdded = 0, notModified = 0;
            string now = DateTime.UtcNow.ToString("O");
            var added = new List<ProxyProfile>();
            var fetched = new List<FetchedSource>();
            foreach (var r in results)
            {
                var src = r.Source;
                src.LastLoadedUtc = now;
                if (r.ETag != null) src.ETag = r.ETag;
                if (r.LastModified != null) src.LastModified = r.LastModified;
                string label = $"{src.DisplayName} ({Kinds.ShortName(src.Kind)})";
                if (r.Error.Length > 0)
                {
                    AppendLog($"Источник {label}: ошибка — {r.Error}");
                    continue;
                }
                if (r.NotModified)
                {
                    notModified++;
                    fetched.Add(new FetchedSource(src.Url, new HashSet<string>(StringComparer.OrdinalIgnoreCase), true));
                    AppendLog($"Источник {label}: список не изменился (HTTP 304).");
                    continue;
                }
                totalFound += r.List.Count;
                var add = ProxyText.Missing(_profiles, r.List).ToList();
                foreach (var p in add)
                {
                    p.Source = src.Url;
                    p.MissCount = 0;
                }
                if (add.Count > 0)
                {
                    _profiles.AddRange(add);
                    added.AddRange(add);
                }
                totalAdded += add.Count;
                fetched.Add(new FetchedSource(src.Url,
                    new HashSet<string>(r.List.Select(ProxyCleanup.Key), StringComparer.OrdinalIgnoreCase), false));
                AppendLog($"Источник {label}: найдено {r.List.Count}, новых {add.Count}.");
            }
            int stale = ProxyCleanup.ApplyMisses(_profiles, fetched, _settings.StaleMisses, _activeId);
            if (stale > 0)
                AppendLog($"Удалены устаревшие прокси (нет в списках {Math.Max(1, _settings.StaleMisses)} загрузок подряд): {stale}.");
            int trimmed = ProxyCleanup.TrimToLimit(_profiles, _settings.MaxProfiles, _activeId);
            if (trimmed > 0)
                AppendLog($"Список сокращён до лимита {_settings.MaxProfiles}: удалено {trimmed}.");
            SaveSettings();
            SaveProfiles();
            foreach (var p in _profiles)
            {
                if (p.Country.Length == 0)
                {
                    string c = _geo.Lookup(p.Host);
                    if (c.Length > 0) p.Country = c;
                }
            }
            RefreshList();
            AppendLog($"Загрузка завершена: найдено {totalFound}, добавлено новых {totalAdded}" +
                      (notModified > 0 ? $", без изменений {notModified}" : "") + $". Всего в списке: {_profiles.Count}.");
            if (_settings.AutoCheckNew && added.Count > 0)
            {
                var alive = new HashSet<string>(_profiles.Select(p => p.Id));
                var toCheck = added.Where(p => alive.Contains(p.Id)).ToList();
                if (toCheck.Count == 0) { }
                else if (_scanCts != null)
                    AppendLog($"Автопроверка новых прокси пропущена: уже идёт проверка ({toCheck.Count} новых не проверены).");
                else
                {
                    AppendLog($"Автопроверка новых прокси: {toCheck.Count}.");
                    _ = ScanAsync(toCheck);
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка загрузки списков: " + ex.Message);
        }
        finally
        {
            _downloading = false;
        }
    }

    private void OpenSources()
    {
        using var f = new SourcesForm(_settings.Sources);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _settings.Sources = f.Sources;
        SaveSettings();
        int enabled = _settings.Sources.Count(s => s.Enabled);
        AppendLog($"Источников списков: {_settings.Sources.Count} (включено {enabled}).");
        _ = LoadNewSourcesAsync();
    }

    // -------------------------------------------------------------- timer

    private async Task OnTimerTickAsync()
    {
        if (_localProxy.IsRunning) UpdateLocalLabel();
        _schedTick++;
        if (_schedTick >= 60)
        {
            _schedTick = 0;
            try
            {
                await DownloadDueSourcesAsync();
            }
            catch (Exception ex)
            {
                AppendLog("Ошибка плановой загрузки списков: " + ex.Message);
            }
        }
        if (_mode == SwitchMode.Direct) return;
        try
        {
            if (_mode == SwitchMode.KeepAlive)
            {
                _autoTick = 0;
                _keepTick++;
                int iv = Math.Max(5, _settings.KeepAliveIntervalSec);
                if (_keepTick >= iv && !_keepBusy)
                {
                    _keepTick = 0;
                    await KeepAliveCheckAsync();
                }
            }
            else if (_mode == SwitchMode.AutoSwitch)
            {
                _keepTick = 0;
                _autoTick++;
                int iv = AutoInterval();
                if (_autoTick >= iv && !_autoBusy && _scanCts == null)
                {
                    _autoTick = 0;
                    _autoBusy = true;
                    try
                    {
                        SwitchToNext(SwitchMode.AutoSwitch, switchSystemProxy: false);
                    }
                    finally
                    {
                        _autoBusy = false;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка фонового режима: " + ex.Message);
        }
    }

    private async Task KeepAliveCheckAsync()
    {
        var active = ActiveProfile();
        if (active == null) return;
        _keepBusy = true;
        try
        {
            var res = await ProxyTester.TestAsync(active, BuildOptions());
            if (_mode != SwitchMode.KeepAlive || _activeId != active.Id) return;
            active.State = res.State;
            active.LatencyMs = res.LatencyMs;
            active.ExitIp = res.ExitIp;
            active.LastChecked = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            RefreshRow(active);
            UpdateStats();
            UpdateDetails();
            if (!States.IsWorking(res.State))
            {
                AppendLog($"Keep-Alive: {active.Address} не отвечает ({States.Russian(res.State)}: {res.Message}). Ищу замену…");
                var next = PickNextWorking(active.Id);
                if (next != null)
                {
                    // Automatic mode transition: the app-level active proxy changes,
                    // but the Windows system proxy is switched only on an explicit user action.
                    ConnectTo(next, SwitchMode.KeepAlive, switchSystemProxy: false);
                }
                else
                {
                    AppendLog("Keep-Alive: рабочих прокси больше нет. Включено прямое соединение.");
                    ApplyDirect(switchSystemProxy: false);
                }
            }
        }
        catch (Exception ex)
        {
            AppendLog("Keep-Alive: ошибка проверки: " + ex.Message);
        }
        finally
        {
            _keepBusy = false;
            SaveProfiles();
        }
    }

    // -------------------------------------------------------------- editing

    private void AddProfile()
    {
        using var f = new EditForm(null, ExistingGroups());
        if (f.ShowDialog(this) != DialogResult.OK) return;
        ApplyEdited(f.Profile, isNew: true);
    }

    private void EditSelected()
    {
        var p = SingleSelected();
        if (p == null)
        {
            AppendLog("Выберите один прокси для изменения.");
            return;
        }
        using var f = new EditForm(p, ExistingGroups());
        if (f.ShowDialog(this) == DialogResult.OK)
            ApplyEdited(p, isNew: false);
    }

    private void ApplyEdited(ProxyProfile p, bool isNew)
    {
        if (isNew)
        {
            p.Country = _geo.Lookup(p.Host);
            _profiles.Add(p);
        }
        else if (_activeId == p.Id)
        {
            // Editing the active proxy does not switch the system proxy.
            // The system proxy is changed only by an explicit user action.
            AppendLog($"Активный прокси обновлён: {p.Address}.");
        }
        SaveProfiles();
        RefreshList();
        if (isNew) AppendLog($"Добавлен прокси {p.Name} [{p.Address}].");
    }

    private IEnumerable<string> ExistingGroups() =>
        _profiles.Select(p => p.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().OrderBy(g => g);

    private void DuplicateSelected()
    {
        var p = SingleSelected() ?? SelectedProfiles().FirstOrDefault();
        if (p == null)
        {
            AppendLog("Выберите прокси для копирования.");
            return;
        }
        var copy = p.Clone();
        copy.Name = p.Name + " (копия)";
        copy.Country = p.Country;
        _profiles.Add(copy);
        SaveProfiles();
        RefreshList();
        AppendLog($"Создана копия: {copy.Name} [{copy.Address}].");
    }

    private void DeleteSelected()
    {
        var sel = SelectedProfiles();
        if (sel.Count == 0)
        {
            AppendLog("Выберите прокси для удаления.");
            return;
        }
        bool activeDeleted = sel.Any(p => p.Id == _activeId);
        var answer = MessageBox.Show(this,
            $"Удалить выбранные прокси ({sel.Count})?" + (activeDeleted ? "\r\nАктивный прокси будет снят." : ""),
            "ProxyGate", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        var ids = new HashSet<string>(sel.Select(p => p.Id));
        _profiles.RemoveAll(p => ids.Contains(p.Id));
        if (activeDeleted)
        {
            // The active proxy is dropped from the app state only.
            // The Windows system proxy is switched only on an explicit user action.
            _activeId = null;
            _mode = SwitchMode.Direct;
        }
        SaveProfiles();
        RefreshList();
        UpdateStatus();
        AppendLog($"Удалено прокси: {sel.Count}.");
    }

    private void CleanupProfiles(string mode)
    {
        int days = Math.Max(1, _settings.DeadRetentionDays);
        var now = DateTime.Now;
        Func<ProxyProfile, bool> match;
        string what;
        switch (mode)
        {
            case "dead":
                match = p => p.State == ProxyState.Dead;
                what = "мёртвые";
                break;
            case "unchecked":
                match = p => p.State == ProxyState.Unknown;
                what = "непроверенные";
                break;
            default:
                match = p => p.State == ProxyState.Dead && ProxyCleanup.IsOlderThan(p, days, now);
                what = $"мёртвые старше {days} дн.";
                break;
        }
        int count = _profiles.Count(p => p.Id != _activeId && match(p));
        if (count == 0)
        {
            AppendLog($"Удалять нечего: подходящих прокси нет ({what}).");
            return;
        }
        bool activeMatches = ActiveProfile() is { } ap && match(ap);
        var answer = MessageBox.Show(this,
            $"Удалить прокси ({what}): {count}?" + (activeMatches ? "\r\nАктивный прокси не будет удалён." : ""),
            "ProxyGate", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        int removed = ProxyCleanup.Remove(_profiles, match, _activeId);
        if (removed == 0)
        {
            AppendLog("Прокси для удаления не найдены.");
            return;
        }
        SaveProfiles();
        RefreshList();
        UpdateStats();
        AppendLog($"Удалено прокси ({what}): {removed}.");
    }

    private void ImportFromFile()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Текстовые файлы (*.txt)|*.txt|Все файлы (*.*)|*.*",
            Title = "Импорт списка прокси",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ImportText(File.ReadAllText(dlg.FileName));
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось прочитать файл: " + ex.Message);
        }
    }

    private void ImportFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                AppendLog("В буфере обмена нет текста.");
                return;
            }
            ImportText(Clipboard.GetText());
        }
        catch (Exception ex)
        {
            AppendLog("Буфер обмена недоступен: " + ex.Message);
        }
    }

    private void ImportText(string text)
    {
        var parsed = ProxyText.ParseList(text);
        if (parsed.Count == 0)
        {
            AppendLog("В тексте не найдено адресов вида IP:PORT (или host:port).");
            return;
        }
        var add = ProxyText.Missing(_profiles, parsed).ToList();
        if (add.Count == 0)
        {
            AppendLog($"Найдено адресов: {parsed.Count}. Все они уже есть в списке.");
            return;
        }
        foreach (var p in add) p.Country = _geo.Lookup(p.Host);
        _profiles.AddRange(add);
        SaveProfiles();
        RefreshList();
        AppendLog($"Импорт: найдено {parsed.Count}, добавлено {add.Count}, пропущено дубликатов {parsed.Count - add.Count}.");
    }

    private void ExportToFile()
    {
        if (_profiles.Count == 0)
        {
            AppendLog("Список пуст — нечего экспортировать.");
            return;
        }
        using var dlg = new SaveFileDialog
        {
            Filter = "Текстовые файлы (*.txt)|*.txt",
            FileName = "proxies.txt",
            Title = "Экспорт списка прокси",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dlg.FileName, ProxyText.FormatPlain(_profiles));
            AppendLog($"Экспортировано прокси: {_profiles.Count} → {dlg.FileName}");
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось сохранить файл: " + ex.Message);
        }
    }

    private void OpenSettings()
    {
        using var f = new SettingsForm(_settings, GeoInfoText());
        if (f.ShowDialog(this) != DialogResult.OK) return;
        SaveSettings();
        try
        {
            var exe = Environment.ProcessPath ?? "";
            SystemProxy.SetStartup(_settings.StartWithWindows, exe);
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось изменить автозапуск: " + ex.Message);
        }
        ApplyLocalProxySetting();
        RegisterHotKeys();
        UpdateStatus();
        _miDelDeadOld.Text = $"Удалить мёртвые старше {Math.Max(1, _settings.DeadRetentionDays)} дн.";
        AppendLog("Выбор прокси: " + ProxySelector.DescribeRules(_settings) + ".");
        AppendLog("Настройки сохранены.");
    }

    // -------------------------------------------------------------- scanning

    private void ScanSelected()
    {
        var sel = SelectedProfiles();
        if (sel.Count == 0)
        {
            AppendLog("Не выбран ни один прокси. Выделите строки или используйте «Проверить все».");
            return;
        }
        _ = ScanAsync(sel);
    }

    private void ScanAll()
    {
        if (_profiles.Count == 0)
        {
            AppendLog("Список пуст — нажмите «Скачать» или импортируйте прокси.");
            return;
        }
        _ = ScanAsync(_profiles.ToList());
    }

    private void ScanFiltered()
    {
        var targets = FilteredProfiles().ToList();
        if (targets.Count == 0)
        {
            AppendLog("Под фильтр не попал ни один прокси.");
            return;
        }
        _ = ScanAsync(targets);
    }

    private async Task ScanAsync(List<ProxyProfile> targets)
    {
        if (_scanCts != null)
        {
            AppendLog("Проверка уже идёт. Дождитесь окончания или нажмите «Стоп».");
            return;
        }
        if (targets.Count == 0) return;

        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        _btnStop.Enabled = true;
        _miStop.Enabled = true;
        _progress.Visible = true;
        _progress.Maximum = targets.Count;
        _progress.Value = 0;

        foreach (var p in targets)
        {
            p.State = ProxyState.Checking;
            p.LatencyMs = 0;
            p.ExitIp = "";
        }
        RefreshList();
        AppendLog($"Проверка: {targets.Count} прокси, потоков {Math.Max(1, _settings.Threads)}, таймаут {_settings.TimeoutMs} мс, цель {_settings.TestUrl}");

        var opt = BuildOptions();
        try
        {
            opt.RealIp = await ProxyTester.ProbeDirectAsync(opt, ct);
            if (opt.RealIp.Length > 0)
            {
                _lastRealIp = opt.RealIp;
                AppendLog("Ваш IP (без прокси): " + opt.RealIp);
            }
            else
            {
                AppendLog("Не удалось узнать ваш IP напрямую — уровень анонимности определяется без сравнения с вашим IP.");
            }
        }
        catch (OperationCanceledException)
        {
            // user pressed Stop before the probe finished
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось проверить прямой доступ: " + ex.Message);
        }

        int done = 0;
        int alive = 0;
        using var sem = new SemaphoreSlim(Math.Max(1, _settings.Threads));
        var tasks = new List<Task>(targets.Count);
        foreach (var p in targets)
        {
            var profile = p;
            tasks.Add(Task.Run(async () =>
            {
                bool acquired = false;
                try
                {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    acquired = true;
                    var r = await ProxyTester.TestAsync(profile, opt, ct).ConfigureAwait(false);
                    profile.State = r.State;
                    profile.LatencyMs = r.LatencyMs;
                    profile.ExitIp = r.ExitIp;
                    profile.LastChecked = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    if (States.IsWorking(profile.State)) Interlocked.Increment(ref alive);
                }
                catch (OperationCanceledException)
                {
                    if (profile.State == ProxyState.Checking) profile.State = ProxyState.Unknown;
                }
                catch (Exception)
                {
                    if (profile.State == ProxyState.Checking) profile.State = ProxyState.Dead;
                }
                finally
                {
                    if (acquired) sem.Release();
                    int d = Interlocked.Increment(ref done);
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (IsDisposed) return;
                                if (d <= _progress.Maximum) _progress.Value = Math.Min(d, _progress.Maximum);
                                RefreshRow(profile);
                                UpdateStats();
                                UpdateDetails();
                            }));
                        }
                        catch (InvalidOperationException)
                        {
                            // form is closing or its handle is gone
                        }
                    }
                }
            }, ct));
        }

        try
        {
            await Task.WhenAll(tasks);
            AppendLog($"Проверка завершена. Рабочих: {alive} из {targets.Count}.");
        }
        catch (OperationCanceledException)
        {
            AppendLog($"Проверка остановлена. Успели проверить {Math.Min(done, targets.Count)} из {targets.Count}.");
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка проверки: " + ex.Message);
        }

        _scanCts?.Dispose();
        _scanCts = null;
        if (!IsDisposed)
        {
            _btnStop.Enabled = false;
            _miStop.Enabled = false;
            _progress.Visible = false;
            RefreshList();
        }
        SaveProfiles();
    }

    // -------------------------------------------------------------- hotkeys

    private void RegisterHotKeys()
    {
        if (!IsHandleCreated) return;
        NativeMethods.UnregisterHotKey(Handle, HotkeyToggleId);
        NativeMethods.UnregisterHotKey(Handle, HotkeyNextId);
        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
        if (_settings.HotkeyToggle &&
            !NativeMethods.RegisterHotKey(Handle, HotkeyToggleId, mods, (uint)Keys.P))
            AppendLog("Не удалось зарегистрировать Ctrl+Alt+P (клавиша занята другой программой).");
        if (_settings.HotkeyNext &&
            !NativeMethods.RegisterHotKey(Handle, HotkeyNextId, mods, (uint)Keys.N))
            AppendLog("Не удалось зарегистрировать Ctrl+Alt+N (клавиша занята другой программой).");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312) // WM_HOTKEY
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyToggleId) ToggleProxy();
            else if (id == HotkeyNextId) SwitchToNext(SwitchMode.Manual);
            return;
        }
        base.WndProc(ref m);
    }

    // -------------------------------------------------------------- lifecycle

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RegisterHotKeys();
        AppendLog($"ProxyGate {CurrentVersion()} запущен. Файлы данных: {ProfileStore.DefaultDir()}");
        if (SystemProxy.IsProxyEnabled())
            AppendLog("Внимание: системный прокси сейчас включён.");
        ApplyLocalProxySetting();
        AppendLog("Выбор прокси: " + ProxySelector.DescribeRules(_settings) + ".");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_firstShown)
        {
            _firstShown = true;
            try
            {
                _split.SplitterDistance = Math.Max(300, (int)(_split.Width * 0.64));
            }
            catch
            {
                // layout not ready
            }
            if (_settings.DownloadOnStartup) _ = DownloadDueSourcesAsync();
            _ = InitGeoAsync(force: false);
            if (_settings.CheckUpdatesOnStartup && !string.IsNullOrWhiteSpace(_settings.UpdateUrl))
                _ = CheckUpdatesAsync(silent: true);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && _settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            try
            {
                _tray.ShowBalloonTip(1500, "ProxyGate", "Программа свёрнута в трей. Прокси продолжает работать.", ToolTipIcon.Info);
            }
            catch
            {
                // ignore
            }
            return;
        }
        _exiting = true;
        try { _scanCts?.Cancel(); } catch { /* ignore */ }
        NativeMethods.UnregisterHotKey(Handle, HotkeyToggleId);
        NativeMethods.UnregisterHotKey(Handle, HotkeyNextId);
        try { _localProxy.Stop(); } catch { /* ignore */ }
        SaveSettings();
        SaveProfiles();
        _tray.Visible = false;
        _tray.Dispose();
        base.OnFormClosing(e);
    }
}
