using System.Drawing;
using System.Text;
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
    private const int MaxRowsShown = 3000;
    private const string AppSubtitle = "поиск бесплатных прокси · проверка · переключение в один клик";

    private static readonly int[] IntervalSeconds = { 10, 30, 60, 120, 300, 900 };
    private static readonly string[] IntervalLabels = { "10 с", "30 с", "60 с", "2 мин", "5 мин", "15 мин" };

    private readonly ProfileStore _store;
    private List<ProxyProfile> _profiles;
    private AppSettings _settings;
    private string? _activeId;
    private SwitchMode _mode = SwitchMode.Direct;
    private string _lastRealIp = "";
    private readonly GeoDb _geo = new();
    private readonly LocalProxyServer _localProxy = new();
    private readonly DateTime _startedUtc = DateTime.UtcNow;

    // header
    private UiButton _btnNext = null!;
    private UiButton _btnToggleProxy = null!;
    private Label _lblDot = null!;
    private Label _lblHeaderState = null!;
    private Label _lblHeaderHint = null!;

    // toolbar
    private UiButton _btnCheckAll = null!;
    private UiButton _btnCheckSel = null!;
    private UiButton _btnStopBtn = null!;
    private UiToggle _toggleAuto = null!;
    private ComboBox _cmbInterval = null!;
    private bool _syncingAuto;

    // sidebar folders
    private readonly Dictionary<string, UiButton> _folderButtons = new();
    private string _folder = ProxyFolders.All;

    // main area
    private UiButton _btnFavorite = null!;
    private UiToggle _toggleHideDead = null!;
    private TextBox _search = null!;
    private ListView _list = null!;

    // bottom tabs
    private UiButton _tabLog = null!;
    private UiButton _tabDetails = null!;
    private TextBox _log = null!;
    private DetailsView _details = null!;

    // status bar
    private Label _lblStatus = null!;
    private Label _lblLocal = null!;
    private Label _lblCounts = null!;
    private UiProgress _progress = null!;

    // "Ещё" menu
    private ContextMenuStrip _moreMenu = null!;
    private ToolStripMenuItem _miKeepAlive = null!;
    private ToolStripMenuItem _miAutoSwitch = null!;
    private ToolStripMenuItem _miLocalProxy = null!;
    private ToolStripMenuItem _miDelDeadOld = null!;

    // tray
    private NotifyIcon _tray = null!;
    private ContextMenuStrip _trayMenu = null!;
    private ToolStripMenuItem _miTrayDirect = null!;
    private ToolStripMenuItem _miTrayKeep = null!;
    private ToolStripMenuItem _miTrayAuto = null!;
    private ToolStripMenuItem _miTrayLocal = null!;
    private ToolStripMenuItem _miTrayQuickSep = null!;
    private ToolStripSeparator _miTrayQuickEnd = null!;

    // timers and state
    private System.Windows.Forms.Timer _timer = null!;
    private System.Windows.Forms.Timer _filterTimer = null!;
    private System.Windows.Forms.Timer _resortTimer = null!;
    private CancellationTokenSource? _scanCts;
    private bool _keepBusy;
    private bool _autoBusy;
    private bool _exiting;
    private bool _firstShown;
    private bool _downloading;
    private bool _updating;
    private bool _geoBusy;
    private bool _refreshing;
    private int _keepTick;
    private int _autoTick;
    private int _schedTick;
    private string _sortColumn = ProxySort.DefaultColumn;
    private bool _sortAsc = true;
    private readonly Dictionary<string, ListViewItem> _rows = new();
    private int _scanTotal;

    public MainForm()
    {
        _store = new ProfileStore(ProfileStore.DefaultDir());
        _profiles = _store.LoadProfiles();
        _settings = _store.LoadSettings();

        Text = "ProxyGate — менеджер и переключатель прокси";
        Font = Theme.Ui(10f);
        BackColor = Theme.Bg;
        ForeColor = Theme.Fg;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1340, 840);
        MinimumSize = new Size(1100, 700);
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
        _filterTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            RefreshList();
        };
        _resortTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _resortTimer.Tick += (_, _) => ResortTick();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = Theme.Bg,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72f));   // header
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));   // toolbar
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));   // body
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 200f));  // bottom tabs
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));   // status bar
        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildToolbar(), 0, 1);
        root.Controls.Add(BuildBody(), 0, 2);
        root.Controls.Add(BuildBottom(), 0, 3);
        root.Controls.Add(BuildStatusBar(), 0, 4);
        Controls.Add(root);
        BuildMoreMenu();
        RefreshList();
    }

    private Control BuildHeader()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        var title = new Label
        {
            Text = "ProxyGate",
            Font = Theme.Ui(18f, FontStyle.Bold),
            ForeColor = Theme.Fg,
            BackColor = Theme.Bg,
            AutoSize = true,
            Location = new Point(18, 8),
        };
        var subtitle = new Label
        {
            Text = AppSubtitle,
            Font = Theme.Ui(9.5f),
            ForeColor = Theme.Dim,
            BackColor = Theme.Bg,
            AutoSize = true,
            Location = new Point(21, 46),
        };

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Bg,
            Padding = new Padding(0, 18, 12, 0),
        };
        _btnNext = Btn("Следующий прокси", UiKind.Normal, 150, () => SwitchToNext(_mode == SwitchMode.Direct ? SwitchMode.Manual : _mode));
        _btnNext.Margin = new Padding(8, 0, 0, 0);
        _btnToggleProxy = Btn("Включить прокси", UiKind.Green, 170, ToggleProxy);
        _btnToggleProxy.Margin = new Padding(8, 0, 0, 0);
        _lblDot = new Label
        {
            Text = "●",
            Font = Theme.Ui(18f),
            ForeColor = Theme.Grey,
            BackColor = Theme.Bg,
            AutoSize = true,
            Margin = new Padding(16, 3, 0, 0),
        };
        _lblHeaderState = new Label
        {
            Text = "Прокси выключен",
            Font = Theme.Ui(10f, FontStyle.Bold),
            ForeColor = Theme.Fg,
            BackColor = Theme.Bg,
            AutoSize = true,
            Margin = new Padding(2, 6, 0, 0),
        };
        _lblHeaderHint = new Label
        {
            Text = "трафик идёт напрямую",
            Font = Theme.Ui(9f),
            ForeColor = Theme.Dim,
            BackColor = Theme.Bg,
            AutoSize = true,
            Margin = new Padding(10, 7, 0, 0),
        };
        right.Controls.Add(_btnNext);
        right.Controls.Add(_btnToggleProxy);
        right.Controls.Add(_lblDot);
        right.Controls.Add(_lblHeaderState);
        right.Controls.Add(_lblHeaderHint);

        p.Controls.Add(title);
        p.Controls.Add(subtitle);
        p.Controls.Add(right);
        return p;
    }

    private Control BuildToolbar()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 4, 12, 4) };

        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Bg,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = false,
        };
        left.Controls.Add(Btn("Найти прокси", UiKind.Primary, 150, () => _ = DownloadSourcesAsync()));
        _btnCheckAll = Btn("Проверить все", UiKind.Normal, 122, ScanAll);
        _btnCheckSel = Btn("Проверить выбранные", UiKind.Normal, 162, ScanSelected);
        _btnStopBtn = Btn("Стоп", UiKind.Red, 82, () => _scanCts?.Cancel());
        _btnStopBtn.Enabled = false;
        _toggleAuto = new UiToggle
        {
            Text = "Автопереключение",
            Width = 172,
            Height = 32,
            Margin = new Padding(10, 3, 0, 0),
        };
        _toggleAuto.CheckedChanged += (_, _) => OnAutoToggle();
        _cmbInterval = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Panel2,
            ForeColor = Theme.Fg,
            Width = 84,
            Margin = new Padding(0, 4, 0, 0),
        };
        _cmbInterval.Items.AddRange(IntervalLabels.Cast<object>().ToArray());
        _cmbInterval.SelectedIndex = 2;
        _cmbInterval.SelectedIndexChanged += (_, _) => OnIntervalChanged();
        left.Controls.Add(_btnCheckAll);
        left.Controls.Add(_btnCheckSel);
        left.Controls.Add(_btnStopBtn);
        left.Controls.Add(_toggleAuto);
        left.Controls.Add(_cmbInterval);

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Bg,
        };
        var btnSettings = Btn("Настройки", UiKind.Ghost, 102, OpenSettings);
        var btnMore = Btn("Ещё", UiKind.Ghost, 84, ShowMoreMenu);
        right.Controls.Add(btnSettings);
        right.Controls.Add(btnMore);

        p.Controls.Add(left);
        p.Controls.Add(right);
        return p;
    }

    private Control BuildBody()
    {
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Bg,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(14, 0, 14, 8),
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 234f));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        body.Controls.Add(BuildSidebar(), 0, 0);
        body.Controls.Add(BuildMainArea(), 1, 0);
        return body;
    }

    private Control BuildSidebar()
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            Margin = new Padding(0, 0, 10, 0),
            AutoScroll = true,
        };
        var caption = new Label
        {
            Text = "ПАПКИ",
            Font = Theme.Ui(8.5f, FontStyle.Bold),
            ForeColor = Theme.Dim,
            BackColor = Theme.Panel,
            AutoSize = true,
            Location = new Point(16, 14),
        };
        card.Controls.Add(caption);

        int y = 42;
        foreach (var fid in ProxyFolders.Ids)
        {
            var b = new UiButton
            {
                Kind = UiKind.Ghost,
                Text = ProxyFolders.Title(fid),
                TextAlignment = ContentAlignment.MiddleLeft,
                CornerRadius = 6,
                Font = Theme.Ui(9.5f),
                Height = 28,
                Width = 210,
                Location = new Point(12, y),
                Margin = new Padding(0),
            };
            var captured = fid;
            b.Click += (_, _) => SetFolder(captured);
            _folderButtons[fid] = b;
            card.Controls.Add(b);
            y += 31;
        }

        var legend = new Label
        {
            Text = "Легенда: ● работает   ○ мёртв\r\n… проверка   ★ избранное",
            Font = Theme.Ui(8.5f),
            ForeColor = Theme.Dim,
            BackColor = Theme.Panel,
            AutoSize = true,
            Location = new Point(16, y + 10),
        };
        var note = new Label
        {
            Text = "IP пользователя не запрашивается автоматически",
            Font = Theme.Ui(8.5f),
            ForeColor = Theme.Dim,
            BackColor = Theme.Panel,
            AutoSize = true,
            Location = new Point(16, y + 52),
        };
        card.Controls.Add(legend);
        card.Controls.Add(note);
        card.AutoScrollMinSize = new Size(232, y + 92);
        return card;
    }

    private Control BuildMainArea()
    {
        var main = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Bg,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 42f));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        main.Controls.Add(BuildActionsRow(), 0, 0);
        main.Controls.Add(BuildSearchRow(), 0, 1);
        main.Controls.Add(BuildTable(), 0, 2);
        return main;
    }

    private Control BuildActionsRow()
    {
        var row = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };

        var left = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Bg,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = false,
        };
        left.Controls.Add(Btn("+ Добавить", UiKind.Normal, 96, AddProfile));
        left.Controls.Add(Btn("Импорт", UiKind.Normal, 80, ImportFromFile));
        left.Controls.Add(Btn("Экспорт", UiKind.Normal, 80, ExportToFile));
        _btnFavorite = Btn("В избранное ★", UiKind.Normal, 118, ToggleFavoriteSelected);
        left.Controls.Add(_btnFavorite);
        left.Controls.Add(Btn("Удалить", UiKind.Normal, 80, DeleteSelected));
        left.Controls.Add(Btn("Очистить мёртвые", UiKind.Ghost, 140, () => CleanupProfiles("dead")));

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Theme.Bg,
        };
        _toggleHideDead = new UiToggle
        {
            Text = "скрывать мёртвые",
            Width = 156,
            Height = 32,
            Margin = new Padding(0, 3, 0, 0),
        };
        _toggleHideDead.CheckedChanged += (_, _) => RefreshList();
        right.Controls.Add(_toggleHideDead);

        row.Controls.Add(left);
        row.Controls.Add(right);
        return row;
    }

    private Control BuildSearchRow()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(0, 2, 0, 6) };
        _search = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Panel,
            ForeColor = Theme.Fg,
            Font = Theme.Ui(10.5f),
            PlaceholderText = "Поиск: IP, страна, тип, группа, источник…",
        };
        _search.TextChanged += (_, _) =>
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        };
        p.Controls.Add(_search);
        return p;
    }

    private Control BuildTable()
    {
        _list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = true,
            OwnerDraw = true,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Panel,
            ForeColor = Theme.Fg,
            Font = Theme.Ui(9.5f),
            HeaderStyle = ColumnHeaderStyle.Clickable,
            UseCompatibleStateImageBehavior = false,
        };
        _list.Columns.Add("Статус", 108, HorizontalAlignment.Left);
        _list.Columns.Add("Адрес", 180, HorizontalAlignment.Left);
        _list.Columns.Add("Тип", 72, HorizontalAlignment.Center);
        _list.Columns.Add("Страна", 140, HorizontalAlignment.Left);
        _list.Columns.Add("Анонимность", 130, HorizontalAlignment.Left);
        _list.Columns.Add("Задержка", 90, HorizontalAlignment.Right);
        _list.Columns.Add("IP выхода", 120, HorizontalAlignment.Left);
        _list.Columns.Add("Группа", 90, HorizontalAlignment.Left);
        _list.Columns.Add("Источник", 160, HorizontalAlignment.Left);
        _list.Columns.Add("Проверен", 90, HorizontalAlignment.Center);
        _list.DrawColumnHeader += ListDrawColumnHeader;
        _list.DrawItem += ListDrawItem;
        _list.DrawSubItem += ListDrawSubItem;
        _list.ColumnClick += (_, e) => OnColumnClick(e.Column);
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (!_refreshing) UpdateDetails();
        };
        _list.DoubleClick += (_, _) => EditSelected();
        _list.ContextMenuStrip = BuildListMenu();
        return _list;
    }

    private Control BuildBottom()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(14, 0, 14, 0) };

        var tabs = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            BackColor = Theme.Bg,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        _tabLog = new UiButton
        {
            Text = "Журнал",
            Kind = UiKind.Ghost,
            Width = 150,
            Height = 32,
            CornerRadius = 8,
            Selected = true,
        };
        _tabLog.Click += (_, _) => ShowTab(true);
        _tabDetails = new UiButton
        {
            Text = "Подробно о прокси",
            Kind = UiKind.Ghost,
            Width = 190,
            Height = 32,
            CornerRadius = 8,
        };
        _tabDetails.Click += (_, _) => ShowTab(false);
        tabs.Controls.Add(_tabLog);
        tabs.Controls.Add(_tabDetails);

        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(10, 6, 6, 6) };
        _details = new DetailsView { Dock = DockStyle.Fill, Visible = false };
        _log = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Panel,
            ForeColor = Theme.FgSoft,
            Font = Theme.Mono(9.5f),
        };
        content.Controls.Add(_details);
        content.Controls.Add(_log);

        p.Controls.Add(content);
        p.Controls.Add(tabs);
        return p;
    }

    private Control BuildStatusBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(14, 0, 14, 0),
            Margin = new Padding(0),
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190f));
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _lblStatus = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.Dim,
            BackColor = Theme.Panel,
            Font = Theme.Ui(9f),
            AutoEllipsis = true,
            Text = "Режим: прямое соединение",
            Margin = new Padding(0),
        };
        _lblLocal = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Theme.Dim,
            BackColor = Theme.Panel,
            Font = Theme.Ui(9f),
            Text = "Лок. прокси: выкл",
            Margin = new Padding(0, 0, 18, 0),
        };
        _lblCounts = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Theme.Dim,
            BackColor = Theme.Panel,
            Font = Theme.Ui(9f),
            Text = "Всего: 0",
            Margin = new Padding(0, 0, 10, 0),
        };
        _progress = new UiProgress
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 10, 0, 10),
            Visible = false,
        };
        bar.Controls.Add(_lblStatus, 0, 0);
        bar.Controls.Add(_lblLocal, 1, 0);
        bar.Controls.Add(_lblCounts, 2, 0);
        bar.Controls.Add(_progress, 3, 0);
        return bar;
    }

    private static UiButton Btn(string text, UiKind kind, int width, Action onClick)
    {
        var b = new UiButton
        {
            Text = text,
            Kind = kind,
            Width = width,
            Height = 32,
            Margin = new Padding(0, 2, 6, 2),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static ToolStripMenuItem MenuItem(string text, Action? onClick = null, bool checkable = false)
    {
        var it = new ToolStripMenuItem(text) { ForeColor = Theme.Fg };
        if (checkable) it.CheckOnClick = false;
        if (onClick != null) it.Click += (_, _) => onClick();
        return it;
    }

    private void BuildMoreMenu()
    {
        _moreMenu = Theme.CreateMenu();
        var sources = MenuItem("Источники списков…", OpenSources);
        var connCheck = MenuItem("Проверить соединение (IP, DNS, утечки)…", OpenConnectionCheck);
        _miKeepAlive = MenuItem("Режим Keep-Alive", () => StartMode(SwitchMode.KeepAlive), true);
        _miAutoSwitch = MenuItem("Режим авто-переключения", () => StartMode(SwitchMode.AutoSwitch), true);
        _miLocalProxy = MenuItem("Локальный прокси-сервер (127.0.0.1)", ToggleLocalProxy, true);
        var delUnchecked = MenuItem("Удалить непроверенные", () => CleanupProfiles("unchecked"));
        _miDelDeadOld = MenuItem($"Удалить мёртвые старше {Math.Max(1, _settings.DeadRetentionDays)} дн.", () => CleanupProfiles("old-dead"));
        var importClip = MenuItem("Импорт из буфера обмена", ImportFromClipboard);
        var geo = MenuItem("Обновить базу стран (IP2Country)", () => _ = InitGeoAsync(force: true));
        var updates = MenuItem("Проверить обновления…", () => _ = CheckUpdatesAsync(silent: false));
        var clearLog = MenuItem("Очистить журнал", () => _log.Clear());
        var exit = MenuItem("Выход", ExitApp);
        _moreMenu.Items.AddRange(new ToolStripItem[]
        {
            sources, connCheck, new ToolStripSeparator(),
            _miKeepAlive, _miAutoSwitch, _miLocalProxy, new ToolStripSeparator(),
            delUnchecked, _miDelDeadOld, new ToolStripSeparator(),
            importClip, geo, updates, clearLog, new ToolStripSeparator(), exit,
        });
    }

    private void ShowMoreMenu()
    {
        if (_moreMenu == null) BuildMoreMenu();
        var menu = _moreMenu;
        menu?.Show(Cursor.Position);
    }

    private void BuildMoreMenuOnce()
    {
        if (_moreMenu == null) BuildMoreMenu();
    }

    private ContextMenuStrip BuildListMenu()
    {
        var cm = Theme.CreateMenu();
        cm.Items.Add(MenuItem("Применить (сделать активным)", ConnectSelected));
        cm.Items.Add(MenuItem("Проверить выбранные", ScanSelected));
        cm.Items.Add(MenuItem("В избранное / из избранного", ToggleFavoriteSelected));
        cm.Items.Add(MenuItem("Копировать адрес", CopySelectedAddress));
        cm.Items.Add(MenuItem("Копировать URL прокси", CopySelectedUrl));
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add(MenuItem("Изменить…", EditSelected));
        cm.Items.Add(MenuItem("Дублировать", DuplicateSelected));
        cm.Items.Add(MenuItem("Удалить из списка", DeleteSelected));
        return cm;
    }

    private void CopySelectedAddress()
    {
        var sel = SelectedProfiles();
        if (sel.Count == 0) return;
        CopyText(string.Join("\r\n", sel.Select(p => $"{Kinds.WireName(p.Kind)}={p.Address}")), $"Скопировано адресов: {sel.Count}.");
    }

    private void CopySelectedUrl()
    {
        var sel = SelectedProfiles();
        if (sel.Count == 0) return;
        string scheme = sel[0].Kind switch
        {
            ProxyKind.Socks4 => "socks4",
            ProxyKind.Socks5 => "socks5",
            ProxyKind.Https => "https",
            _ => "http",
        };
        CopyText(string.Join("\r\n", sel.Select(p => $"{scheme}://{p.Address}")), $"Скопировано ссылок: {sel.Count}.");
    }

    private void CopyText(string text, string logMessage)
    {
        try
        {
            Clipboard.SetText(text);
            AppendLog(logMessage);
        }
        catch (Exception ex)
        {
            AppendLog("Буфер обмена недоступен: " + ex.Message);
        }
    }

    private void BuildTray()
    {
        _trayMenu = Theme.CreateMenu();
        var open = new ToolStripMenuItem("Открыть ProxyGate") { Font = Theme.Ui(9f, FontStyle.Bold), ForeColor = Theme.Fg };
        open.Click += (_, _) => ShowMain();
        var next = MenuItem("Следующий рабочий прокси", () => SwitchToNext(SwitchMode.Manual));
        next.ShortcutKeyDisplayString = "Ctrl+Alt+N";
        var checkConn = MenuItem("Проверить соединение (IP, DNS, утечки)…", OpenConnectionCheck);
        _miTrayDirect = MenuItem("Прямое соединение (без прокси)", () => ApplyDirect(), true);
        _miTrayKeep = MenuItem("Режим Keep-Alive", () => StartMode(SwitchMode.KeepAlive), true);
        _miTrayAuto = MenuItem("Режим авто-переключения", () => StartMode(SwitchMode.AutoSwitch), true);
        _miTrayLocal = MenuItem("Локальный прокси-сервер (127.0.0.1)", ToggleLocalProxy, true);
        var download = MenuItem("Найти прокси (скачать списки)", () => _ = DownloadSourcesAsync());
        _miTrayQuickSep = new ToolStripMenuItem("Рабочие прокси:") { Enabled = false, ForeColor = Theme.Dim };
        _miTrayQuickEnd = new ToolStripSeparator();
        var exit = MenuItem("Выход", ExitApp);

        _trayMenu.Items.AddRange(new ToolStripItem[]
        {
            open, next, checkConn, new ToolStripSeparator(),
            _miTrayDirect, _miTrayKeep, _miTrayAuto, _miTrayLocal,
            new ToolStripSeparator(), download,
            new ToolStripSeparator(), _miTrayQuickSep, _miTrayQuickEnd,
            exit,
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
            _trayMenu.Items.Insert(pos, new ToolStripMenuItem("(нет проверенных рабочих прокси)") { Enabled = false, ForeColor = Theme.Dim });
            return;
        }
        foreach (var p in working)
        {
            var captured = p;
            string country = p.Country.Length > 0 ? " [" + p.Country + "]" : "";
            var it = new ToolStripMenuItem($"{p.Name}{country}  {p.LatencyMs} мс")
            {
                Checked = p.Id == _activeId,
                ForeColor = Theme.Fg,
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

    // -------------------------------------------------------------- folders, filters, table

    private void SetFolder(string folder)
    {
        if (_folder == folder) return;
        _folder = folder;
        RefreshList();
    }

    private void ToggleFavoriteSelected()
    {
        var sel = SelectedProfiles();
        if (sel.Count == 0)
        {
            AppendLog("Выберите прокси в списке.");
            return;
        }
        bool makeFavorite = sel.Any(p => !p.Favorite);
        foreach (var p in sel) p.Favorite = makeFavorite;
        SaveProfiles();
        RefreshList();
        AppendLog(makeFavorite ? $"Добавлено в избранное: {sel.Count}." : $"Убрано из избранного: {sel.Count}.");
    }

    private HashSet<string> SelectedIds()
    {
        var ids = new HashSet<string>();
        foreach (ListViewItem it in _list.SelectedItems)
            if (it.Tag is ProxyProfile p) ids.Add(p.Id);
        return ids;
    }

    private void OnColumnClick(int index)
    {
        string col = ProxySort.ColumnId(index);
        if (_sortColumn == col)
        {
            _sortAsc = !_sortAsc;
        }
        else
        {
            _sortColumn = col;
            _sortAsc = true;
        }
        RefreshList();
    }

    private static TextFormatFlags AlignFlags(HorizontalAlignment align) => align switch
    {
        HorizontalAlignment.Right => TextFormatFlags.Right,
        HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
        _ => TextFormatFlags.Left,
    };

    private void ListDrawColumnHeader(object? sender, DrawListViewColumnHeaderEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(Theme.Panel2))
            g.FillRectangle(bg, e.Bounds);
        using (var pen = new Pen(Theme.Border))
        {
            g.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            g.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 7, e.Bounds.Right - 1, e.Bounds.Bottom - 7);
        }
        string text = e.Header?.Text ?? "";
        if (e.ColumnIndex >= 0 && e.ColumnIndex < ProxySort.Columns.Length && ProxySort.Columns[e.ColumnIndex] == _sortColumn)
            text += _sortAsc ? " ↑" : " ↓";
        var align = e.Header?.TextAlign ?? HorizontalAlignment.Left;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine | AlignFlags(align);
        var rect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height);
        TextRenderer.DrawText(g, text, Theme.Ui(9f, FontStyle.Bold), rect, Theme.Dim, flags);
    }

    private void ListDrawItem(object? sender, DrawListViewItemEventArgs e)
    {
        if (e.Item == null) return;
        var p = e.Item.Tag as ProxyProfile;
        var g = e.Graphics;
        using (var bg = new SolidBrush(p != null ? RowBack(p, e.Item.Selected) : (e.Item.Selected ? Theme.Sel : Theme.Panel)))
            g.FillRectangle(bg, e.Bounds);
        if (p == null) return;
        // Column 0 (status) is also drawn here so the row stays readable even if the control
        // skips DrawSubItem for the first column.
        var (marker, label, color) = StatusDisplay(p.State);
        Color fore = e.Item.Selected ? Color.White : color;
        int w = _list.Columns.Count > 0 ? _list.Columns[0].Width : 108;
        var cell = new Rectangle(e.Bounds.Left, e.Bounds.Top, w, e.Bounds.Height);
        TextRenderer.DrawText(g, marker, Theme.Ui(9.5f),
            new Rectangle(cell.Left + 8, cell.Top, 16, cell.Height), fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, label, Theme.Ui(9.5f),
            new Rectangle(cell.Left + 24, cell.Top, Math.Max(0, cell.Width - 30), cell.Height), fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static Color RowBack(ProxyProfile p, bool selected)
    {
        if (selected) return Theme.Sel;
        return p.State switch
        {
            ProxyState.Dead => Theme.RowDead,
            ProxyState.Checking => Theme.RowChecking,
            ProxyState.Unknown => Theme.RowUnknown,
            ProxyState.Private => Theme.RowChecking,
            _ => Theme.RowAlive,
        };
    }

    private void ListDrawSubItem(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item == null) return;
        var p = e.Item.Tag as ProxyProfile;
        var g = e.Graphics;
        var bounds = e.Bounds;
        bool selected = e.Item.Selected;
        using (var bg = new SolidBrush(p != null ? RowBack(p, selected) : (selected ? Theme.Sel : Theme.Panel)))
            g.FillRectangle(bg, bounds);
        if (p == null) return;

        int col = e.ColumnIndex;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine | AlignFlags(_list.Columns[col].TextAlign);
        var rect = new Rectangle(bounds.Left + 8, bounds.Top, Math.Max(0, bounds.Width - 14), bounds.Height);

        if (col == 0)
        {
            var (marker, label, color) = StatusDisplay(p.State);
            Color fore = selected ? Color.White : color;
            TextRenderer.DrawText(g, marker, Theme.Ui(9.5f),
                new Rectangle(bounds.Left + 8, bounds.Top, 16, bounds.Height), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, label, Theme.Ui(9.5f),
                new Rectangle(bounds.Left + 24, bounds.Top, Math.Max(0, bounds.Width - 30), bounds.Height), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        string text = e.SubItem?.Text ?? "";
        Color textColor = selected ? Color.White : Theme.Fg;
        if (!selected && col == 5 && p.State != ProxyState.Dead && p.LatencyMs > 0)
            textColor = p.LatencyMs <= ProxyFolders.FastLatencyMs ? Theme.Green : Theme.Yellow;
        else if (!selected && col == 9 &&(text == "—" || text.Length == 0))
            textColor = Theme.Dim;
        TextRenderer.DrawText(g, text, Theme.Ui(9.5f), rect, textColor, flags);
    }

    private static (string marker, string label, Color color) StatusDisplay(ProxyState state) => state switch
    {
        ProxyState.Alive or ProxyState.Anonymous or ProxyState.Elite or ProxyState.Socks4 or ProxyState.Socks5 => ("●", "работает", Theme.Green),
        ProxyState.Checking => ("…", "проверка", Theme.Yellow),
        ProxyState.Dead => ("○", "мёртв", Theme.Red),
        ProxyState.Private => ("◌", "нужен пароль", Theme.Yellow),
        _ => ("·", "не проверен", Theme.Dim),
    };

    private static string AnonText(ProxyState state) => state switch
    {
        ProxyState.Elite => "Элитный",
        ProxyState.Anonymous => "Анонимный",
        ProxyState.Alive => "Живой",
        ProxyState.Socks4 => "SOCKS4",
        ProxyState.Socks5 => "SOCKS5",
        ProxyState.Private => "Нужен пароль",
        ProxyState.Checking => "—",
        _ => "—",
    };

    private static string SourceLabel(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return "вручную";
        return Uri.TryCreate(source, UriKind.Absolute, out var u) ? u.Host : source;
    }

    private static string CountryShort(ProxyProfile p) =>
        string.IsNullOrEmpty(p.Country) ? "" : $"{p.Country} {GeoDb.CountryName(p.Country)}";

    private string[] BuildValues(ProxyProfile p) => new[]
    {
        "",
        (p.Favorite ? "★ " : "") + p.Address,
        Kinds.ShortName(p.Kind),
        CountryShort(p),
        AnonText(p.State),
        p.LatencyMs > 0 && p.State != ProxyState.Dead ? $"{p.LatencyMs} мс" : "—",
        string.IsNullOrEmpty(p.ExitIp) ? "—" : p.ExitIp,
        p.Group,
        SourceLabel(p.Source),
        ProxySort.CheckedText(p.LastChecked),
    };

    private void RefreshList()
    {
        if (_list == null || _lblCounts == null) return;
        var prev = SelectedIds();
        var all = FilteredProfiles();
        var view = all.Count > MaxRowsShown ? all.Take(MaxRowsShown).ToList() : all;
        _refreshing = true;
        try
        {
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                _rows.Clear();
                foreach (var p in view)
                {
                    var it = new ListViewItem(BuildValues(p)) { Tag = p };
                    _list.Items.Add(it);
                    _rows[p.Id] = it;
                }
                if (prev.Count > 0)
                {
                    foreach (ListViewItem it in _list.Items)
                        if (it.Tag is ProxyProfile p && prev.Contains(p.Id)) it.Selected = true;
                }
            }
            finally
            {
                _list.EndUpdate();
            }
            _list.Invalidate();
        }
        finally
        {
            _refreshing = false;
        }
        UpdateStats(all.Count);
        UpdateFolderButtons();
        UpdateDetails();
    }

    private List<ProxyProfile> FilteredProfiles()
    {
        IEnumerable<ProxyProfile> query = _profiles.Where(MatchesFilter);
        return ProxySort.Order(query, _sortColumn, _sortAsc);
    }

    private bool MatchesFilter(ProxyProfile p)
    {
        if (_toggleHideDead.Checked && p.State == ProxyState.Dead) return false;
        if (!ProxyFolders.Matches(_folder, p)) return false;
        string text = _search.Text.Trim();
        if (text.Length == 0) return true;
        string hay = $"{p.Name} {p.Address} {p.Group} {p.ExitIp} {p.Country} {GeoDb.CountryName(p.Country)} {Kinds.ShortName(p.Kind)} {SourceLabel(p.Source)}".ToLowerInvariant();
        foreach (var token in text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!hay.Contains(token, StringComparison.Ordinal)) return false;
        return true;
    }

    private void RefreshRow(ProxyProfile p)
    {
        if (!_rows.TryGetValue(p.Id, out var it)) return;
        var values = BuildValues(p);
        for (int i = 0; i < values.Length && i < it.SubItems.Count; i++)
            it.SubItems[i].Text = values[i];
        _list.Invalidate();
    }

    private void ResortTick()
    {
        if (_scanCts == null)
        {
            _resortTimer.Stop();
            return;
        }
        var want = FilteredProfiles();
        int shown = Math.Min(want.Count, MaxRowsShown);
        bool same = _list.Items.Count == shown;
        if (same)
        {
            for (int i = 0; i < shown; i++)
            {
                if (_list.Items[i].Tag is not ProxyProfile q || q.Id != want[i].Id)
                {
                    same = false;
                    break;
                }
            }
        }
        if (!same) RefreshList();
        else _list.Invalidate();
    }

    private void UpdateFolderButtons()
    {
        foreach (var kv in _folderButtons)
        {
            int count = ProxyFolders.Count(_profiles, kv.Key);
            kv.Value.Text = $"{ProxyFolders.Title(kv.Key)}  ({count})";
            kv.Value.Selected = kv.Key == _folder;
        }
    }

    private void UpdateStats(int filterTotal = -1)
    {
        int total = _profiles.Count;
        int working = _profiles.Count(p => States.IsWorking(p.State));
        int dead = _profiles.Count(p => p.State == ProxyState.Dead);
        int elite = _profiles.Count(p => p.State == ProxyState.Elite);
        int srcOn = _settings.Sources.Count(s => s.Enabled);
        int srcAll = _settings.Sources.Count;
        var sb = new StringBuilder();
        sb.Append($"Всего: {total}   ·   рабочих: {working}   ·   мёртвых: {dead}   ·   элитных: {elite}");
        if (filterTotal > MaxRowsShown) sb.Append($"   ·   показаны первые {MaxRowsShown} из {filterTotal}");
        sb.Append($"   ·   источников включено: {srcOn} из {srcAll}");
        if (_lblCounts != null) _lblCounts.Text = sb.ToString();
    }

    private void UpdateDetails()
    {
        if (_details == null) return;
        var sel = SelectedProfiles();
        if (sel.Count == 0)
        {
            _details.SetMessage(
                "Выберите прокси в списке, чтобы увидеть подробности.\r\n\r\n" +
                "1. Нажмите «Найти прокси» или добавьте прокси вручную.\r\n" +
                "2. Нажмите «Проверить все» — программа определит тип, анонимность, страну и скорость.\r\n" +
                "3. Выберите рабочий прокси и нажмите «Включить прокси».\r\n\r\n" +
                "Горячие клавиши: Ctrl+Alt+P — включить/выключить прокси, Ctrl+Alt+N — следующий рабочий прокси.\r\n" +
                "Локальный прокси (для программ без системного прокси): «Ещё → Локальный прокси-сервер».");
            return;
        }
        if (sel.Count != 1)
        {
            _details.SetMessage($"Выбрано прокси: {sel.Count}");
            return;
        }
        var p = sel[0];
        string country = string.IsNullOrEmpty(p.Country) ? "—" : $"{GeoDb.CountryName(p.Country)} ({p.Country})";
        _details.SetItems(new (string, string)[]
        {
            ("Адрес", p.Address),
            ("Тип", Kinds.ShortName(p.Kind)),
            ("Статус", States.Russian(p.State)),
            ("Задержка", p.LatencyMs > 0 && p.State != ProxyState.Dead ? $"{p.LatencyMs} мс" : "—"),
            ("Анонимность", AnonText(p.State)),
            ("Группа", string.IsNullOrEmpty(p.Group) ? "—" : p.Group),
            ("IP выхода", string.IsNullOrEmpty(p.ExitIp) ? "—" : p.ExitIp),
            ("Страна", country),
            ("Источник", string.IsNullOrEmpty(p.Source) ? "вручную" : p.Source),
            ("Проверен", string.IsNullOrEmpty(p.LastChecked) ? "—" : p.LastChecked),
            ("Логин", string.IsNullOrEmpty(p.Username) ? "—" : p.Username),
            ("Имя", string.IsNullOrEmpty(p.Name) ? p.Address : p.Name),
            ("Заметка", string.IsNullOrEmpty(p.Note) ? "—" : p.Note),
        });
    }

    private void ShowTab(bool log)
    {
        _log.Visible = log;
        _details.Visible = !log;
        _tabLog.Selected = log;
        _tabDetails.Selected = !log;
    }

    private void SetProgress(int value, int max)
    {
        _progress.Maximum = Math.Max(1, max);
        _progress.Value = Math.Clamp(value, 0, _progress.Maximum);
        _progress.Visible = true;
    }

    private void HideProgress()
    {
        _progress.Visible = false;
        _progress.Value = 0;
    }

    private void ShowHelp()
    {
        using var f = new HelpForm();
        f.ShowDialog(this);
    }

    private void UpdateStatus()
    {
        if (_lblStatus == null) return;
        _lblStatus.Text = _mode switch
        {
            SwitchMode.Direct => "Режим: прямое соединение",
            SwitchMode.Manual => "Режим: прокси (вручную)",
            SwitchMode.KeepAlive => $"Режим: Keep-Alive (каждые {Math.Max(5, _settings.KeepAliveIntervalSec)} с)",
            SwitchMode.AutoSwitch => $"Режим: авто-переключение (каждые {AutoInterval()} с)",
            _ => "",
        };
        var active = ActiveProfile();
        if (_mode == SwitchMode.Direct || active == null)
        {
            _lblDot.ForeColor = Theme.Grey;
            _lblHeaderState.Text = "Прокси выключен";
            _lblHeaderHint.Text = "трафик идёт напрямую";
            _btnToggleProxy.Text = "Включить прокси";
            _btnToggleProxy.Kind = UiKind.Green;
        }
        else
        {
            _lblDot.ForeColor = Theme.Green;
            string lat = active.LatencyMs > 0 ? $" · {active.LatencyMs} мс" : "";
            string modeSuffix = _mode switch
            {
                SwitchMode.KeepAlive => " · keep-alive",
                SwitchMode.AutoSwitch => " · автопереключение",
                _ => "",
            };
            _lblHeaderState.Text = $"Активен: {active.Address}{lat}{modeSuffix}";
            _lblHeaderHint.Text = _settings.LocalProxyEnabled ? "через локальный шлюз" : "системный прокси Windows";
            _btnToggleProxy.Text = "Выключить прокси";
            _btnToggleProxy.Kind = UiKind.Red;
        }
        _btnToggleProxy.Invalidate();
        if (_miKeepAlive != null) _miKeepAlive.Checked = _mode == SwitchMode.KeepAlive;
        if (_miAutoSwitch != null) _miAutoSwitch.Checked = _mode == SwitchMode.AutoSwitch;
        if (_miLocalProxy != null) _miLocalProxy.Checked = _localProxy.IsRunning;
        _miTrayDirect.Checked = _mode == SwitchMode.Direct;
        _miTrayKeep.Checked = _mode == SwitchMode.KeepAlive;
        _miTrayAuto.Checked = _mode == SwitchMode.AutoSwitch;
        _miTrayLocal.Checked = _localProxy.IsRunning;
        SyncAutoToggle();
        UpdateLocalLabel();
    }

    private void SyncAutoToggle()
    {
        if (_toggleAuto == null || _cmbInterval == null) return;
        _syncingAuto = true;
        try
        {
            _toggleAuto.Checked = _mode == SwitchMode.AutoSwitch;
            int seconds = _mode == SwitchMode.AutoSwitch
                ? AutoInterval()
                : (_settings.AutoSwitchIntervalSec > 0 ? _settings.AutoSwitchIntervalSec : 60);
            int idx = NearestIntervalIndex(seconds);
            if (_cmbInterval.SelectedIndex != idx) _cmbInterval.SelectedIndex = idx;
        }
        finally
        {
            _syncingAuto = false;
        }
    }

    private static int NearestIntervalIndex(int seconds)
    {
        int best = 2;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < IntervalSeconds.Length; i++)
        {
            int d = Math.Abs(IntervalSeconds[i] - seconds);
            if (d < bestDiff)
            {
                bestDiff = d;
                best = i;
            }
        }
        return best;
    }

    private void OnAutoToggle()
    {
        if (_syncingAuto || _toggleAuto == null) return;
        if (_toggleAuto.Checked)
        {
            int iv = IntervalSeconds[Math.Clamp(_cmbInterval.SelectedIndex, 0, IntervalSeconds.Length - 1)];
            _settings.AutoSwitchIntervalSec = iv;
            SaveSettings();
            var cur = ActiveProfile();
            var next = cur != null && States.IsWorking(cur.State) ? cur : PickNextWorking(null);
            if (next == null)
            {
                AppendLog("Автопереключение: " + NoWorkingMessage());
                SyncAutoToggle();
                return;
            }
            _autoTick = 0;
            ConnectTo(next, SwitchMode.AutoSwitch);
        }
        else if (_mode == SwitchMode.AutoSwitch)
        {
            ApplyDirect();
        }
    }

    private void OnIntervalChanged()
    {
        if (_syncingAuto || _cmbInterval == null) return;
        int iv = IntervalSeconds[Math.Clamp(_cmbInterval.SelectedIndex, 0, IntervalSeconds.Length - 1)];
        if (_settings.AutoSwitchIntervalSec == iv) return;
        _settings.AutoSwitchIntervalSec = iv;
        SaveSettings();
        if (_mode == SwitchMode.AutoSwitch)
        {
            _autoTick = 0;
            UpdateStatus();
            AppendLog($"Интервал автопереключения: {iv} с.");
        }
    }

    private void UpdateLocalLabel()
    {
        if (_lblLocal == null) return;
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

    private int AutoInterval() => _settings.AutoSwitchIntervalSec <= 0 ? 60 : _settings.AutoSwitchIntervalSec;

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
        RefreshList();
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
        RefreshList();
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
                AppendLog("Включение прокси: " + NoWorkingMessage());
                return;
            }
            ConnectTo(next, SwitchMode.Manual);
        }
        else
        {
            ApplyDirect();
            AppendLog("Прокси выключен.");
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
                        (_settings.AllowBackgroundNetwork && _settings.AutoUpdateGeo && !string.IsNullOrWhiteSpace(_settings.GeoUrl) &&
                         (!File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(7)));

            if (need)
            {
                if (string.IsNullOrWhiteSpace(_settings.GeoUrl))
                {
                    if (force) AppendLog("URL базы стран не задан (Настройки → Страны).");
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
            // Never erase a country that is already known (for example, set for a domain host by hand).
            string c = _geo.Lookup(p.Host);
            if (c.Length > 0 && c != p.Country) p.Country = c;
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
            if (!silent) AppendLog("URL манифеста обновлений не задан (Настройки → Обновления).");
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
                    _tray.ShowBalloonTip(4000, "ProxyGate", $"Доступно обновление {manifest.Version}. Меню «Ещё → Проверить обновления».", ToolTipIcon.Info);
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
            SetProgress(0, 100);
            var progress = new Progress<double>(v =>
            {
                if (!IsDisposed) SetProgress((int)(v * 100), 100);
            });
            await Updates.DownloadFileAsync(manifest.Url, dest, manifest.Sha256, CancellationToken.None, progress);
            HideProgress();
            AppendLog("Обновление загружено и проверено. Применяю…");
            if (!UpdateInstaller.ApplyAndRestart(dest, out string err))
            {
                AppendLog("Не удалось применить обновление: " + err);
                return;
            }
            _exiting = true;
            Close();
        }
        catch (Exception ex)
        {
            HideProgress();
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
            AppendLog("Нет включённых источников списков. Добавьте их в «Ещё → Источники списков…».");
            return;
        }
        await RunDownloadAsync(sources, scheduled: false);
    }

    private Task DownloadDueSourcesAsync()
    {
        if (!_settings.AllowBackgroundNetwork || _downloading) return Task.CompletedTask;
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
        if (!_settings.AllowBackgroundNetwork || _downloading) return Task.CompletedTask;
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
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ProxyGate/1.5");

            // One request at a time with a short pause: no burst of parallel connections.
            var results = new List<SourceFetchResult>(sources.Count);
            for (int i = 0; i < sources.Count; i++)
            {
                results.Add(await ProxySourceFetcher.FetchAsync(http, sources[i]));
                if (i + 1 < sources.Count)
                    await Task.Delay(200);
            }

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
            if (ProxyDownloadPolicy.ShouldAutoCheckNew(scheduled, _settings.AllowBackgroundNetwork, _settings.AutoCheckNew, added.Count))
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
            else
            {
                RefreshList();
                UpdateStatus();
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
            if (p.Country.Length == 0) p.Country = _geo.Lookup(p.Host);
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
        copy.State = ProxyState.Unknown;
        copy.LatencyMs = 0;
        copy.ExitIp = "";
        copy.LastChecked = "";
        copy.Source = "";
        copy.MissCount = 0;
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
        RefreshList();
        BuildMoreMenuOnce();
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
            AppendLog("Список пуст — нажмите «Найти прокси» или импортируйте прокси.");
            return;
        }
        _ = ScanAsync(_profiles.ToList());
    }

    private void ScanFiltered()
    {
        var targets = FilteredProfiles();
        if (targets.Count == 0)
        {
            AppendLog("Под фильтр не попал ни один прокси.");
            return;
        }
        _ = ScanAsync(targets.Take(MaxRowsShown).ToList());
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
        _scanTotal = targets.Count;
        _btnStopBtn.Enabled = true;
        _btnCheckAll.Enabled = false;
        _btnCheckSel.Enabled = false;
        SetProgress(0, targets.Count);
        _resortTimer.Start();

        foreach (var p in targets)
        {
            p.State = ProxyState.Checking;
            p.LatencyMs = 0;
            p.ExitIp = "";
        }
        RefreshList();
        _lblStatus.Text = $"Проверка: 0 из {targets.Count}";
        AppendLog($"Проверка: {targets.Count} прокси, потоков {Math.Max(1, _settings.Threads)}, пауза {Math.Max(0, _settings.CheckDelayMs)} мс, таймаут {_settings.TimeoutMs} мс, цель {_settings.TestUrl}");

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
        int delayMs = Math.Clamp(_settings.CheckDelayMs, 0, 5000);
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
                    if (acquired)
                    {
                        if (delayMs > 0)
                        {
                            // Small pause per worker keeps the connection rate low.
                            try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
                        }
                        sem.Release();
                    }
                    int d = Interlocked.Increment(ref done);
                    if (!IsDisposed && IsHandleCreated)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (IsDisposed) return;
                                SetProgress(d, _scanTotal);
                                _lblStatus.Text = $"Проверка: {Math.Min(d, _scanTotal)} из {_scanTotal}";
                                RefreshRow(profile);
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

        _resortTimer.Stop();
        _scanCts?.Dispose();
        _scanCts = null;
        if (!IsDisposed)
        {
            _btnStopBtn.Enabled = false;
            _btnCheckAll.Enabled = true;
            _btnCheckSel.Enabled = true;
            HideProgress();
            RefreshList();
            UpdateStatus();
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
        UpdateInstaller.CleanupOld();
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
            if (_settings.DownloadOnStartup) _ = DownloadDueSourcesAsync();
            _ = InitGeoAsync(force: false);
            if (_settings.AllowBackgroundNetwork && _settings.CheckUpdatesOnStartup && !string.IsNullOrWhiteSpace(_settings.UpdateUrl))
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
