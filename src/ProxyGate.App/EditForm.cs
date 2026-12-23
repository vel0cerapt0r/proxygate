using System.Drawing;
using System.Windows.Forms;
using ProxyGate.Core;

namespace ProxyGate.App;

public sealed class EditForm : Form
{
    private readonly TextBox _name = new();
    private readonly TextBox _host = new();
    private readonly NumericUpDown _port = new();
    private readonly TextBox _user = new();
    private readonly TextBox _pass = new();
    private readonly ComboBox _kind = new();
    private readonly ComboBox _group = new();
    private readonly TextBox _note = new();
    private readonly CheckBox _showPass = new();

    public ProxyProfile Profile { get; }
    private readonly bool _isNew;

    public EditForm(ProxyProfile? existing, IEnumerable<string> groups)
    {
        _isNew = existing == null;
        Profile = existing ?? new ProxyProfile();

        Text = _isNew ? "Новый прокси" : "Изменить прокси";
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(470, 345);

        int y = 14;
        AddRow("Название", _name, ref y);
        AddRow("Тип", _kind, ref y);
        AddRow("Узел (IP или домен)", _host, ref y);
        AddRow("Порт", _port, ref y);
        AddRow("Логин", _user, ref y);

        // Password row with "show" checkbox
        Controls.Add(MakeLabel("Пароль", 14, y + 4));
        _pass.Location = new Point(130, y);
        _pass.Width = 210;
        _pass.UseSystemPasswordChar = true;
        Controls.Add(_pass);
        _showPass.Text = "показать";
        _showPass.Location = new Point(348, y + 3);
        _showPass.AutoSize = true;
        _showPass.CheckedChanged += (_, _) => _pass.UseSystemPasswordChar = !_showPass.Checked;
        Controls.Add(_showPass);
        y += 32;

        AddRow("Группа", _group, ref y);

        Controls.Add(MakeLabel("Заметка", 14, y + 4));
        _note.Location = new Point(130, y);
        _note.Width = 320;
        _note.Height = 50;
        _note.Multiline = true;
        Controls.Add(_note);
        y += 58;

        var ok = new UiButton { Text = "OK", Kind = UiKind.Primary, Location = new Point(264, y), Width = 90, Height = 28 };
        var cancel = new UiButton { Text = "Отмена", Kind = UiKind.Normal, Location = new Point(360, y), Width = 90, Height = 28 };
        ok.Click += OnOk;
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        _kind.DropDownStyle = ComboBoxStyle.DropDownList;
        _kind.Items.AddRange(new object[] { "HTTP", "HTTPS (CONNECT)", "SOCKS4", "SOCKS5" });
        _port.Minimum = 1;
        _port.Maximum = 65535;
        _port.Increment = 1;

        _group.DropDownStyle = ComboBoxStyle.DropDown;
        foreach (var g in groups)
            if (!string.IsNullOrWhiteSpace(g) && !_group.Items.Contains(g))
                _group.Items.Add(g);

        // Fill fields
        _name.Text = Profile.Name;
        _host.Text = Profile.Host;
        _port.Value = Math.Clamp(Profile.Port, 1, 65535);
        _user.Text = Profile.Username;
        _pass.Text = Profile.Password;
        _group.Text = Profile.Group;
        _note.Text = Profile.Note;
        _kind.SelectedIndex = Profile.Kind switch
        {
            ProxyKind.Http => 0,
            ProxyKind.Https => 1,
            ProxyKind.Socks4 => 2,
            ProxyKind.Socks5 => 3,
            _ => 0,
        };
        Theme.StyleDialog(this);
    }

    private static Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        AutoSize = true,
    };

    private void AddRow(string label, Control ctl, ref int y)
    {
        Controls.Add(MakeLabel(label, 14, y + 4));
        ctl.Location = new Point(130, y);
        ctl.Width = 320;
        Controls.Add(ctl);
        y += 32;
    }

    private void OnOk(object? sender, EventArgs e)
    {
        string host = _host.Text.Trim();
        if (host.Length == 0)
        {
            MessageBox.Show(this, "Укажите адрес прокси.", "ProxyGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _host.Focus();
            return;
        }
        if (host.Contains(' '))
        {
            MessageBox.Show(this, "Адрес не должен содержать пробелы.", "ProxyGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _host.Focus();
            return;
        }
        int port = (int)_port.Value;
        if (port < 1 || port > 65535)
        {
            MessageBox.Show(this, "Порт должен быть от 1 до 65535.", "ProxyGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _port.Focus();
            return;
        }

        Profile.Name = string.IsNullOrWhiteSpace(_name.Text) ? $"{host}:{port}" : _name.Text.Trim();
        Profile.Kind = _kind.SelectedIndex switch
        {
            1 => ProxyKind.Https,
            2 => ProxyKind.Socks4,
            3 => ProxyKind.Socks5,
            _ => ProxyKind.Http,
        };
        Profile.Host = host;
        Profile.Port = port;
        Profile.Username = _user.Text.Trim();
        Profile.Password = _pass.Text;
        Profile.Group = _group.Text.Trim();
        Profile.Note = _note.Text.Trim();
        if (_isNew || Profile.State != ProxyState.Unknown)
        {
            Profile.State = ProxyState.Unknown;
            Profile.LatencyMs = 0;
            Profile.ExitIp = "";
            Profile.LastChecked = "";
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}
