using System.Drawing;
using System.Windows.Forms;
using ProxyGate.Core;

namespace ProxyGate.App;

public sealed class SourcesForm : Form
{
    private readonly List<ProxySourceDef> _sources;
    private readonly ListView _list = new();

    public List<ProxySourceDef> Sources => _sources;

    public SourcesForm(IEnumerable<ProxySourceDef> sources)
    {
        _sources = sources.Select(s => s.Clone()).ToList();

        Text = "Источники списков прокси";
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(660, 420);

        var info = new Label
        {
            Text = "Один источник — один URL со списком прокси (IP:port). Расписание проверяется раз в минуту.",
            Location = new Point(12, 10),
            Size = new Size(636, 20),
        };

        _list.Location = new Point(12, 36);
        _list.Size = new Size(636, 326);
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.MultiSelect = false;
        _list.GridLines = true;
        _list.Columns.Add("Название", 130);
        _list.Columns.Add("Тип", 50);
        _list.Columns.Add("URL", 200);
        _list.Columns.Add("Логин", 60);
        _list.Columns.Add("Обновление", 90);
        _list.Columns.Add("Последний раз", 85);
        _list.DoubleClick += (_, _) => EditSelected();

        var add = new UiButton { Text = "Добавить…", Kind = UiKind.Normal, Location = new Point(12, 374), Width = 100, Height = 28, Margin = new Padding(0) };
        add.Click += (_, _) => AddSource();
        var edit = new UiButton { Text = "Изменить…", Kind = UiKind.Normal, Location = new Point(120, 374), Width = 100, Height = 28, Margin = new Padding(0) };
        edit.Click += (_, _) => EditSelected();
        var del = new UiButton { Text = "Удалить", Kind = UiKind.Normal, Location = new Point(228, 374), Width = 90, Height = 28, Margin = new Padding(0) };
        del.Click += (_, _) => DeleteSelected();
        var defaults = new UiButton { Text = "Стандартные", Kind = UiKind.Normal, Location = new Point(326, 374), Width = 110, Height = 28, Margin = new Padding(0) };
        defaults.Click += (_, _) => AddDefaults();
        var ok = new UiButton { Text = "OK", Kind = UiKind.Primary, Location = new Point(462, 374), Width = 90, Height = 28, Margin = new Padding(0) };
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        var cancel = new UiButton { Text = "Отмена", Kind = UiKind.Normal, Location = new Point(558, 374), Width = 90, Height = 28, Margin = new Padding(0) };
        cancel.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { info, _list, add, edit, del, defaults, ok, cancel });
        AcceptButton = ok;
        CancelButton = cancel;

        foreach (var s in _sources) AddRow(s);
        if (_list.Items.Count > 0) _list.Items[0].Selected = true;
        Theme.StyleDialog(this);
    }

    private ProxySourceDef? Selected =>
        _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as ProxySourceDef : null;

    private void AddRow(ProxySourceDef s)
    {
        var it = new ListViewItem(new[] { "", "", "", "", "", "" }) { Tag = s };
        FillRow(it, s);
        _list.Items.Add(it);
    }

    private static void FillRow(ListViewItem it, ProxySourceDef s)
    {
        it.SubItems[0].Text = s.DisplayName;
        it.SubItems[1].Text = Kinds.ShortName(s.Kind);
        it.SubItems[2].Text = s.Url;
        it.SubItems[3].Text = s.Username;
        it.SubItems[4].Text = ProxySourceCatalog.FormatSchedule(s.RefreshMinutes);
        it.SubItems[5].Text = ProxySourceCatalog.FormatLastRun(s.LastLoadedUtc);
    }

    private void AddSource()
    {
        using var f = new SourceEditForm(new ProxySourceDef { Name = "Новый источник" }, "Новый источник");
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _sources.Add(f.Source);
        AddRow(f.Source);
        var it = _list.Items[_list.Items.Count - 1];
        it.Selected = true;
        it.EnsureVisible();
    }

    private void EditSelected()
    {
        var s = Selected;
        if (s == null) return;
        using var f = new SourceEditForm(s, "Источник списка");
        if (f.ShowDialog(this) != DialogResult.OK) return;
        int idx = _sources.IndexOf(s);
        if (idx < 0) return;
        _sources[idx] = f.Source;
        foreach (ListViewItem it in _list.Items)
        {
            if (!ReferenceEquals(it.Tag, s)) continue;
            it.Tag = f.Source;
            FillRow(it, f.Source);
            break;
        }
    }

    private void DeleteSelected()
    {
        var s = Selected;
        if (s == null) return;
        int idx = _sources.IndexOf(s);
        if (idx < 0) return;
        _sources.RemoveAt(idx);
        _list.Items.RemoveAt(idx);
        if (_list.Items.Count > 0) _list.Items[Math.Min(idx, _list.Items.Count - 1)].Selected = true;
    }

    private void AddDefaults()
    {
        foreach (var d in ProxySourceCatalog.DefaultSources())
        {
            if (_sources.Any(x => x.Kind == d.Kind && string.Equals(x.Url, d.Url, StringComparison.OrdinalIgnoreCase)))
                continue;
            _sources.Add(d);
            AddRow(d);
        }
    }
}

/// Modal dialog that edits one source and validates its URL before OK.
internal sealed class SourceEditForm : Form
{
    private readonly TextBox _name = new();
    private readonly TextBox _url = new();
    private readonly ComboBox _kind = new();
    private readonly TextBox _user = new();
    private readonly TextBox _pass = new();
    private readonly NumericUpDown _interval = new();
    private readonly CheckBox _enabled = new();

    public ProxySourceDef Source { get; }

    public SourceEditForm(ProxySourceDef source, string title)
    {
        Source = source.Clone();

        Text = title;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(470, 360);

        int y = 14;
        AddRow("Название:", _name, ref y);
        AddRow("URL списка:", _url, ref y);
        _kind.DropDownStyle = ComboBoxStyle.DropDownList;
        _kind.Items.AddRange(new object[] { "HTTP", "HTTPS", "SOCKS4", "SOCKS5" });
        AddRow("Тип прокси:", _kind, ref y);
        AddRow("Логин:", _user, ref y);
        _pass.UseSystemPasswordChar = true;
        AddRow("Пароль:", _pass, ref y);
        _interval.Minimum = 0;
        _interval.Maximum = 43200;
        _interval.Increment = 5;
        AddRow("Обновление, мин (0 = вручную):", _interval, ref y);

        _enabled.Text = "Источник включён";
        _enabled.AutoSize = true;
        _enabled.Location = new Point(180, y + 4);
        Controls.Add(_enabled);

        var info = new Label
        {
            Text = "Логин и пароль передаются при скачивании списка (HTTP Basic).\r\n" +
                   "Если в URL уже есть user:pass@, поля можно не заполнять.\r\n" +
                   "Обновление: 60 = раз в час, 1440 = раз в сутки.",
            Location = new Point(16, y + 40),
            Size = new Size(438, 58),
            ForeColor = SystemColors.GrayText,
        };
        Controls.Add(info);

        var ok = new UiButton { Text = "OK", Kind = UiKind.Primary, Location = new Point(270, 322), Width = 90, Height = 28, Margin = new Padding(0) };
        ok.Click += OnOk;
        var cancel = new UiButton { Text = "Отмена", Kind = UiKind.Normal, Location = new Point(366, 322), Width = 90, Height = 28, Margin = new Padding(0) };
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        _name.Text = Source.Name;
        _url.Text = Source.Url;
        _kind.SelectedIndex = (int)Source.Kind;
        _user.Text = Source.Username;
        _pass.Text = Source.Password;
        _interval.Value = Math.Clamp(Source.RefreshMinutes, 0, (int)_interval.Maximum);
        _enabled.Checked = Source.Enabled;
        Theme.StyleDialog(this);
    }

    private void AddRow(string label, Control ctl, ref int y)
    {
        Controls.Add(new Label { Text = label, Location = new Point(16, y + 4), AutoSize = true });
        ctl.Location = new Point(180, y);
        ctl.Width = 274;
        Controls.Add(ctl);
        y += 34;
    }

    private void OnOk(object? sender, EventArgs e)
    {
        string url = _url.Text.Trim();
        if (!ProxySourceCatalog.IsValidUrl(url))
        {
            MessageBox.Show(this, "Укажите полный URL списка: http:// или https://.", "ProxyGate",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _url.Focus();
            return;
        }
        Source.Name = _name.Text.Trim();
        if (Source.Name.Length == 0) Source.Name = ProxySourceDef.HostOf(url);
        if (!string.Equals(Source.Url, url, StringComparison.OrdinalIgnoreCase))
        {
            // A new URL is a new list: load it on the next schedule check and do not send old validators.
            Source.LastLoadedUtc = "";
            Source.ETag = "";
            Source.LastModified = "";
        }
        Source.Url = url;
        Source.Kind = (ProxyKind)Math.Clamp(_kind.SelectedIndex, 0, 3);
        Source.Username = _user.Text.Trim();
        Source.Password = _pass.Text;
        Source.RefreshMinutes = (int)_interval.Value;
        Source.Enabled = _enabled.Checked;
        DialogResult = DialogResult.OK;
        Close();
    }
}
