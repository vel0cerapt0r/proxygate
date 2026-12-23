using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ProxyGate.App;

/// Palette and fonts of the dark interface (same colours as the reference app ProxySwitcherNG).
internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(0x14, 0x17, 0x22);
    public static readonly Color Panel = Color.FromArgb(0x1b, 0x1f, 0x2e);
    public static readonly Color Panel2 = Color.FromArgb(0x23, 0x28, 0x39);
    public static readonly Color Border = Color.FromArgb(0x2e, 0x34, 0x48);
    public static readonly Color Fg = Color.FromArgb(0xe7, 0xea, 0xf3);
    public static readonly Color FgSoft = Color.FromArgb(0xd3, 0xd9, 0xe6);
    public static readonly Color Dim = Color.FromArgb(0x98, 0xa1, 0xb8);
    public static readonly Color Accent = Color.FromArgb(0x4c, 0x8d, 0xff);
    public static readonly Color AccentHover = Color.FromArgb(0x3a, 0x78, 0xe0);
    public static readonly Color Green = Color.FromArgb(0x37, 0xd6, 0x7a);
    public static readonly Color GreenDark = Color.FromArgb(0x1f, 0x7a, 0x4d);
    public static readonly Color Red = Color.FromArgb(0xff, 0x5f, 0x56);
    public static readonly Color RedDark = Color.FromArgb(0x8c, 0x3a, 0x36);
    public static readonly Color Yellow = Color.FromArgb(0xff, 0xc8, 0x57);
    public static readonly Color Grey = Color.FromArgb(0x6d, 0x76, 0x89);
    public static readonly Color RowAlive = Color.FromArgb(0x17, 0x3b, 0x2b);
    public static readonly Color RowDead = Color.FromArgb(0x45, 0x23, 0x22);
    public static readonly Color RowChecking = Color.FromArgb(0x45, 0x39, 0x1e);
    public static readonly Color RowUnknown = Color.FromArgb(0x25, 0x2a, 0x38);
    public static readonly Color Sel = Color.FromArgb(0x2f, 0x4d, 0x80);

    private static readonly Dictionary<(string, float, FontStyle), Font> FontCache = new();

    public static Font Ui(float size, FontStyle style = FontStyle.Regular)
    {
        var key = ("Segoe UI", size, style);
        if (!FontCache.TryGetValue(key, out var f))
        {
            f = new Font("Segoe UI", size, style);
            FontCache[key] = f;
        }
        return f;
    }

    public static Font Mono(float size)
    {
        var key = ("Consolas", size, FontStyle.Regular);
        if (!FontCache.TryGetValue(key, out var f))
        {
            f = new Font("Consolas", size, FontStyle.Regular);
            FontCache[key] = f;
        }
        return f;
    }

    /// Dark context menu (list menu, "Ещё" menu, tray menu).
    public static ContextMenuStrip CreateMenu()
    {
        var m = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new DarkColors()),
            BackColor = Panel2,
            ForeColor = Fg,
            Font = Ui(9.5f),
            ShowImageMargin = false,
        };
        m.Opening += (_, _) =>
        {
            foreach (ToolStripItem it in m.Items)
                if (it is ToolStripMenuItem mi) mi.ForeColor = Fg;
        };
        return m;
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Panel2;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Border;
        public override Color MenuItemSelected => Border;
        public override Color MenuItemSelectedGradientBegin => Border;
        public override Color MenuItemSelectedGradientEnd => Border;
        public override Color MenuItemPressedGradientBegin => Panel;
        public override Color MenuItemPressedGradientEnd => Panel;
        public override Color ImageMarginGradientBegin => Panel2;
        public override Color ImageMarginGradientMiddle => Panel2;
        public override Color ImageMarginGradientEnd => Panel2;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
    }

    /// Applies the dark palette to a dialog with standard WinForms controls.
    public static void StyleDialog(Form f)
    {
        f.BackColor = Bg;
        f.ForeColor = Fg;
        StyleControls(f);
    }

    private static void StyleControls(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            switch (c)
            {
                case UiButton:
                case UiToggle:
                case UiProgress:
                case DetailsView:
                    break;
                case Label l:
                    l.ForeColor = SameColor(l.ForeColor, SystemColors.GrayText) ? Dim : Fg;
                    break;
                case NumericUpDown n:
                    n.BackColor = Panel2;
                    n.ForeColor = Fg;
                    n.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case TextBox tb:
                    tb.BackColor = Panel2;
                    tb.ForeColor = Fg;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ComboBox cb:
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.BackColor = Panel2;
                    cb.ForeColor = Fg;
                    break;
                case CheckBox ch:
                    ch.ForeColor = Fg;
                    ch.BackColor = Color.Transparent;
                    break;
                case ListView lv:
                    lv.BackColor = Panel;
                    lv.ForeColor = Fg;
                    lv.BorderStyle = BorderStyle.None;
                    break;
                case TabControl tc:
                    tc.DrawMode = TabDrawMode.OwnerDrawFixed;
                    tc.ItemSize = new Size(150, 30);
                    tc.SizeMode = TabSizeMode.Fixed;
                    tc.BackColor = Bg;
                    tc.ForeColor = Fg;
                    tc.DrawItem -= DrawTab;
                    tc.DrawItem += DrawTab;
                    break;
                case TabPage tp:
                    tp.BackColor = Panel;
                    tp.ForeColor = Fg;
                    break;
                case Button b:
                    b.FlatStyle = FlatStyle.Flat;
                    b.BackColor = Panel2;
                    b.ForeColor = Fg;
                    b.FlatAppearance.BorderSize = 0;
                    b.FlatAppearance.MouseOverBackColor = Border;
                    b.FlatAppearance.MouseDownBackColor = Border;
                    break;
                case FlowLayoutPanel fl:
                    fl.BackColor = Bg;
                    break;
                case Panel pnl:
                    if (SameColor(pnl.BackColor, SystemColors.Control)) pnl.BackColor = Bg;
                    break;
            }
            if (c.HasChildren) StyleControls(c);
        }
    }

    private static bool SameColor(Color a, Color b) => a.ToArgb() == b.ToArgb();

    private static void DrawTab(object? sender, DrawItemEventArgs e)
    {
        if (sender is not TabControl tc) return;
        bool sel = tc.SelectedIndex == e.Index;
        using var bg = new SolidBrush(sel ? Panel2 : Bg);
        e.Graphics.FillRectangle(bg, e.Bounds);
        if (sel)
        {
            using var pen = new Pen(Accent, 2f);
            e.Graphics.DrawLine(pen, e.Bounds.Left + 1, e.Bounds.Bottom - 1, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
        }
        string text = e.Index >= 0 && e.Index < tc.TabPages.Count ? tc.TabPages[e.Index].Text : "";
        TextRenderer.DrawText(e.Graphics, text, Ui(9.5f, sel ? FontStyle.Bold : FontStyle.Regular), e.Bounds,
            sel ? Fg : Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

internal enum UiKind
{
    Normal,
    Primary,
    Green,
    Red,
    Ghost,
}

/// Rounded owner-drawn button with the palette colours.
internal sealed class UiButton : Button
{
    private UiKind _kind = UiKind.Normal;
    private bool _hover;
    private bool _down;
    private bool _selected;
    private ContentAlignment _textAlign = ContentAlignment.MiddleCenter;

    public UiKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value) return;
            _kind = value;
            Invalidate();
        }
    }

    /// Highlighted state of sidebar folders and bottom tabs.
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    public ContentAlignment TextAlignment
    {
        get => _textAlign;
        set
        {
            if (_textAlign == value) return;
            _textAlign = value;
            Invalidate();
        }
    }

    public int CornerRadius { get; set; } = 8;

    public UiButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        FlatAppearance.BorderSize = 0;
        Font = Theme.Ui(9.5f);
        Height = 32;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 1, 6, 1);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _down = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        _down = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _down = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var parentBg = Parent?.BackColor ?? Theme.Bg;
        if (parentBg == Color.Transparent) parentBg = Theme.Bg;
        g.Clear(parentBg);

        Color back, fore, border = Color.Empty;
        if (!Enabled)
        {
            back = Theme.Panel2;
            fore = Theme.Grey;
        }
        else if (Selected)
        {
            back = _hover ? Theme.AccentHover : Theme.Accent;
            fore = Color.White;
        }
        else
        {
            switch (Kind)
            {
                case UiKind.Primary:
                    back = _down ? Theme.AccentHover : (_hover ? Theme.AccentHover : Theme.Accent);
                    fore = Color.White;
                    break;
                case UiKind.Green:
                    back = _down ? Theme.GreenDark : (_hover ? Theme.Green : Theme.GreenDark);
                    fore = Color.White;
                    break;
                case UiKind.Red:
                    back = _down ? Theme.RedDark : (_hover ? Theme.Red : Theme.RedDark);
                    fore = Color.White;
                    break;
                case UiKind.Ghost:
                    back = _hover ? Theme.Panel2 : parentBg;
                    fore = _hover ? Theme.Fg : Theme.Dim;
                    break;
                default:
                    back = _hover ? Theme.Border : Theme.Panel2;
                    fore = Theme.Fg;
                    border = Theme.Border;
                    break;
            }
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Round(rect, Math.Min(CornerRadius, Math.Max(0, Height / 2))))
        {
            using var br = new SolidBrush(back);
            g.FillPath(br, path);
            if (border != Color.Empty)
            {
                using var pen = new Pen(border, 1f);
                g.DrawPath(pen, path);
            }
        }

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine;
        flags |= TextAlignment switch
        {
            ContentAlignment.MiddleLeft => TextFormatFlags.Left,
            ContentAlignment.MiddleRight => TextFormatFlags.Right,
            _ => TextFormatFlags.HorizontalCenter,
        };
        int leftPad = TextAlignment == ContentAlignment.MiddleLeft ? 10 : 4;
        var textRect = new Rectangle(leftPad, 0, Math.Max(0, Width - leftPad - 6), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, fore, flags);
    }

    private static GraphicsPath Round(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// Pill switch with a text label ("Автопереключение", "скрывать мёртвые").
internal sealed class UiToggle : Control
{
    private bool _checked;
    private bool _hover;

    public event EventHandler? CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public UiToggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable |
                 ControlStyles.StandardClick, true);
        Font = Theme.Ui(9.5f);
        ForeColor = Theme.Fg;
        Height = 32;
        Width = 170;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) Checked = !Checked;
        base.OnMouseDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            Checked = !Checked;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var parentBg = Parent?.BackColor ?? Theme.Bg;
        if (parentBg == Color.Transparent) parentBg = Theme.Bg;
        g.Clear(parentBg);

        const int pillW = 38, pillH = 20;
        int pillX = Width - pillW - 2;
        int pillY = (Height - pillH) / 2;
        var pill = new Rectangle(pillX, pillY, pillW, pillH);

        using (var path = Rounded(pill, pillH / 2))
        {
            using var track = new SolidBrush(Checked ? Theme.Green : Theme.Panel2);
            g.FillPath(track, path);
            if (!Checked)
            {
                using var pen = new Pen(_hover ? Theme.Accent : Theme.Border, 1f);
                g.DrawPath(pen, path);
            }
        }
        int knobX = Checked ? pill.Right - pillH + 2 : pill.X + 2;
        using (var knob = new SolidBrush(Checked ? Color.White : Theme.Dim))
            g.FillEllipse(knob, knobX, pillY + 2, pillH - 4, pillH - 4);

        var textRect = new Rectangle(0, 0, Math.Max(0, pillX - 6), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? Theme.Fg : Theme.Grey,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// Thin progress bar for the status bar.
internal sealed class UiProgress : Control
{
    private int _maximum = 100;
    private int _value;

    public int Maximum
    {
        get => _maximum;
        set
        {
            _maximum = Math.Max(1, value);
            Invalidate();
        }
    }

    public int Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, 0, _maximum);
            Invalidate();
        }
    }

    public UiProgress()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Height = 8;
        Width = 180;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var parentBg = Parent?.BackColor ?? Theme.Panel;
        if (parentBg == Color.Transparent) parentBg = Theme.Panel;
        g.Clear(parentBg);
        int h = Math.Max(4, Math.Min(Height, 8));
        int y = (Height - h) / 2;
        var track = new Rectangle(0, y, Width - 1, h - 1);
        using (var tb = new SolidBrush(Theme.Panel2)) g.FillRectangle(tb, track);
        int w = (int)Math.Round(track.Width * (double)Math.Clamp(_value, 0, _maximum) / _maximum);
        if (w > 2)
        {
            using var fb = new SolidBrush(Theme.Accent);
            g.FillRectangle(fb, new Rectangle(track.X, track.Y, w, track.Height));
        }
    }
}

/// Two-column grid of "label: value" rows (the "Подробно о прокси" tab).
internal sealed class DetailsView : Control
{
    private List<(string Label, string Value)> _items = new();
    private string _message = "";

    public DetailsView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        ForeColor = Theme.Fg;
    }

    public void SetItems(IEnumerable<(string Label, string Value)> items)
    {
        _items = items.ToList();
        _message = "";
        Invalidate();
    }

    public void SetMessage(string message)
    {
        _message = message ?? "";
        _items.Clear();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        if (_items.Count == 0)
        {
            if (_message.Length == 0) return;
            var wrap = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, _message, Theme.Ui(9.5f), new Rectangle(12, 8, Math.Max(50, Width - 24), Math.Max(20, Height - 16)), Theme.Dim, wrap);
            return;
        }

        int rowH = 19;
        int half = Math.Max(160, (Width - 24) / 2);
        int labelW = Math.Min(104, half / 3);
        int maxRows = Math.Max(1, (Height - 4) / rowH);
        var cellFont = Theme.Ui(9f);
        for (int i = 0; i < _items.Count; i++)
        {
            int row = i / 2;
            int col = i % 2;
            if (row >= maxRows) break;
            int x = 12 + col * half;
            int y = 4 + row * rowH;
            var labelRect = new Rectangle(x, y, labelW, rowH);
            var valueRect = new Rectangle(x + labelW + 6, y, Math.Max(20, half - labelW - 14), rowH);
            TextRenderer.DrawText(g, _items[i].Label, cellFont, labelRect, Theme.Dim, flags | TextFormatFlags.Right);
            TextRenderer.DrawText(g, _items[i].Value, cellFont, valueRect, Theme.Fg, flags);
        }
    }
}
