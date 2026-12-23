using System.Drawing;
using System.Windows.Forms;

namespace ProxyGate.App;

/// Built-in short help ("Справка" on the toolbar).
internal sealed class HelpForm : Form
{
    public HelpForm()
    {
        Text = "Справка — ProxyGate";
        Font = Theme.Ui(9.5f);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 600);
        MinimumSize = new Size(640, 480);
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        var text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Panel,
            ForeColor = Theme.FgSoft,
            Font = Theme.Ui(10f),
            Text = HelpText(),
        };

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = Theme.Bg,
            Padding = new Padding(10, 10, 12, 10),
        };
        var close = new UiButton { Text = "Закрыть", Kind = UiKind.Primary, Width = 110, Height = 32, Margin = new Padding(0) };
        close.Click += (_, _) => Close();
        bottom.Controls.Add(close);

        var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 14, 10, 10), BackColor = Theme.Panel };
        pad.Controls.Add(text);

        Controls.Add(pad);
        Controls.Add(bottom);
        AcceptButton = close;
        CancelButton = close;
        Shown += (_, _) => text.SelectionStart = 0;
        Theme.StyleDialog(this);
        close.Kind = UiKind.Primary;
    }

    private static string HelpText() =>
        "ProxyGate — менеджер и переключатель прокси для Windows.\r\n\r\n" +
        "ГЛАВНОЕ ОКНО\r\n" +
        "• Заголовок: «Следующий прокси» переключает на следующий рабочий прокси, «Включить прокси» / «Выключить прокси» — главный переключатель.\r\n" +
        "• «Найти прокси» — скачать списки из включённых источников (меню «Ещё → Источники списков…»).\r\n" +
        "• «Проверить все», «Проверить выбранные», «Стоп» — проверка прокси.\r\n" +
        "• Автопереключение — прокси меняется сам через выбранный интервал (10 с … 15 мин).\r\n" +
        "• ПАПКИ слева — фильтр списка: все, рабочие, быстрые (<500 мс), элитные, избранное, добавленные вручную, HTTP/HTTPS, SOCKS4, SOCKS5, непроверенные, нерабочие.\r\n" +
        "• Поиск — по IP, стране, типу, группе, источнику. Переключатель «скрывать мёртвые» временно прячет нерабочие прокси.\r\n" +
        "• Таблица сортируется щелчком по заголовку столбца. По умолчанию — по задержке (пингу): быстрые рабочие сверху, мёртвые прокси всегда в конце списка.\r\n" +
        "• Внизу: вкладка «Журнал» и «Подробно о прокси» (сведения о выбранном прокси).\r\n" +
        "• Правая кнопка мыши в таблице: применить, проверить, в избранное, копировать адрес или ссылку, изменить, дублировать, удалить.\r\n\r\n" +
        "ГОРЯЧИЕ КЛАВИШИ\r\n" +
        "• Ctrl+Alt+P — включить / выключить прокси.\r\n" +
        "• Ctrl+Alt+N — следующий рабочий прокси.\r\n\r\n" +
        "ЕЩЁ\r\n" +
        "• Keep-Alive — следит за активным прокси и при сбое заменяет его.\r\n" +
        "• Локальный прокси-сервер (127.0.0.1) — для программ, которые не используют системный прокси Windows.\r\n" +
        "• Проверка соединения — IP, DNS и признаки утечек через активный прокси.\r\n" +
        "• Настройки — проверка, список, локальный прокси, страны, обновления, общие.\r\n\r\n" +
        "АНТИВИРУС\r\n" +
        "Массовая проверка прокси создаёт много сетевых подключений, а переключение прокси меняет настройки Windows — " +
        "Kaspersky Endpoint Security может счесть это подозрительным. ProxyGate намеренно работает медленнее и аккуратнее: " +
        "по умолчанию 8 потоков и пауза 30 мс между проверками, источники скачиваются по одному, обновление больше не запускает скрытые скрипты PowerShell.\r\n" +
        "Если антивирус всё равно блокирует программу, добавьте ProxyGate.exe в доверенную зону Kaspersky или отправьте файл " +
        "в лабораторию Касперского как ложное срабатывание.\r\n\r\n" +
        "ДАННЫЕ\r\n" +
        "%APPDATA%\\ProxyGate\\ — profiles.json, settings.json, geoip.csv.";
}
