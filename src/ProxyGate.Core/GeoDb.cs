namespace ProxyGate.Core;

/// Offline IP -> country database built from a CSV with lines "startIp,endIp,CC" (DB-IP IP to Country Lite).
public sealed class GeoDb
{
    private uint[] _start = Array.Empty<uint>();
    private uint[] _end = Array.Empty<uint>();
    private string[] _cc = Array.Empty<string>();

    public int Count => _start.Length;

    private static readonly Dictionary<string, string> RuNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AD"] = "Андорра", ["AE"] = "ОАЭ", ["AF"] = "Афганистан", ["AG"] = "Антигуа и Барбуда", ["AI"] = "Ангилья",
        ["AL"] = "Албания", ["AM"] = "Армения", ["AO"] = "Ангола", ["AQ"] = "Антарктида", ["AR"] = "Аргентина",
        ["AS"] = "Американское Самоа", ["AT"] = "Австрия", ["AU"] = "Австралия", ["AW"] = "Аруба", ["AX"] = "Аландские острова",
        ["AZ"] = "Азербайджан", ["BA"] = "Босния и Герцеговина", ["BB"] = "Барбадос", ["BD"] = "Бангладеш", ["BE"] = "Бельгия",
        ["BF"] = "Буркина-Фасо", ["BG"] = "Болгария", ["BH"] = "Бахрейн", ["BI"] = "Бурунди", ["BJ"] = "Бенин",
        ["BL"] = "Сен-Бартелеми", ["BM"] = "Бермуды", ["BN"] = "Бруней", ["BO"] = "Боливия", ["BQ"] = "Бонайре",
        ["BR"] = "Бразилия", ["BS"] = "Багамы", ["BT"] = "Бутан", ["BV"] = "Остров Буве", ["BW"] = "Ботсвана",
        ["BY"] = "Беларусь", ["BZ"] = "Белиз", ["CA"] = "Канада", ["CC"] = "Кокосовые острова", ["CD"] = "ДР Конго",
        ["CF"] = "ЦАР", ["CG"] = "Конго", ["CH"] = "Швейцария", ["CI"] = "Кот-д’Ивуар", ["CK"] = "Острова Кука",
        ["CL"] = "Чили", ["CM"] = "Камерун", ["CN"] = "Китай", ["CO"] = "Колумбия", ["CR"] = "Коста-Рика",
        ["CU"] = "Куба", ["CV"] = "Кабо-Верде", ["CW"] = "Кюрасао", ["CX"] = "Остров Рождества", ["CY"] = "Кипр",
        ["CZ"] = "Чехия", ["DE"] = "Германия", ["DJ"] = "Джибути", ["DK"] = "Дания", ["DM"] = "Доминика",
        ["DO"] = "Доминикана", ["DZ"] = "Алжир", ["EC"] = "Эквадор", ["EE"] = "Эстония", ["EG"] = "Египет",
        ["EH"] = "Западная Сахара", ["ER"] = "Эритрея", ["ES"] = "Испания", ["ET"] = "Эфиопия", ["FI"] = "Финляндия",
        ["FJ"] = "Фиджи", ["FK"] = "Фолклендские острова", ["FM"] = "Микронезия", ["FO"] = "Фарерские острова", ["FR"] = "Франция",
        ["GA"] = "Габон", ["GB"] = "Великобритания", ["GD"] = "Гренада", ["GE"] = "Грузия", ["GF"] = "Французская Гвиана",
        ["GG"] = "Гернси", ["GH"] = "Гана", ["GI"] = "Гибралтар", ["GL"] = "Гренландия", ["GM"] = "Гамбия",
        ["GN"] = "Гвинея", ["GP"] = "Гваделупа", ["GQ"] = "Экваториальная Гвинея", ["GR"] = "Греция", ["GS"] = "Южная Георгия",
        ["GT"] = "Гватемала", ["GU"] = "Гуам", ["GW"] = "Гвинея-Бисау", ["GY"] = "Гайана", ["HK"] = "Гонконг",
        ["HM"] = "Остров Херд", ["HN"] = "Гондурас", ["HR"] = "Хорватия", ["HT"] = "Гаити", ["HU"] = "Венгрия",
        ["ID"] = "Индонезия", ["IE"] = "Ирландия", ["IL"] = "Израиль", ["IM"] = "Остров Мэн", ["IN"] = "Индия",
        ["IO"] = "Британская территория в Индийском океане", ["IQ"] = "Ирак", ["IR"] = "Иран", ["IS"] = "Исландия", ["IT"] = "Италия",
        ["JE"] = "Джерси", ["JM"] = "Ямайка", ["JO"] = "Иордания", ["JP"] = "Япония", ["KE"] = "Кения",
        ["KG"] = "Кыргызстан", ["KH"] = "Камбоджа", ["KI"] = "Кирибати", ["KM"] = "Коморы", ["KN"] = "Сент-Китс и Невис",
        ["KP"] = "КНДР", ["KR"] = "Южная Корея", ["KW"] = "Кувейт", ["KY"] = "Каймановы острова", ["KZ"] = "Казахстан",
        ["LA"] = "Лаос", ["LB"] = "Ливан", ["LC"] = "Сент-Люсия", ["LI"] = "Лихтенштейн", ["LK"] = "Шри-Ланка",
        ["LR"] = "Либерия", ["LS"] = "Лесото", ["LT"] = "Литва", ["LU"] = "Люксембург", ["LV"] = "Латвия",
        ["LY"] = "Ливия", ["MA"] = "Марокко", ["MC"] = "Монако", ["MD"] = "Молдова", ["ME"] = "Черногория",
        ["MF"] = "Сен-Мартен", ["MG"] = "Мадагаскар", ["MH"] = "Маршалловы Острова", ["MK"] = "Северная Македония", ["ML"] = "Мали",
        ["MM"] = "Мьянма", ["MN"] = "Монголия", ["MO"] = "Макао", ["MP"] = "Северные Марианские острова", ["MQ"] = "Мартиника",
        ["MR"] = "Мавритания", ["MS"] = "Монтсеррат", ["MT"] = "Мальта", ["MU"] = "Маврикий", ["MV"] = "Мальдивы",
        ["MW"] = "Малави", ["MX"] = "Мексика", ["MY"] = "Малайзия", ["MZ"] = "Мозамбик", ["NA"] = "Намибия",
        ["NC"] = "Новая Каледония", ["NE"] = "Нигер", ["NF"] = "Норфолк", ["NG"] = "Нигерия", ["NI"] = "Никарагуа",
        ["NL"] = "Нидерланды", ["NO"] = "Норвегия", ["NP"] = "Непал", ["NR"] = "Науру", ["NU"] = "Ниуэ",
        ["NZ"] = "Новая Зеландия", ["OM"] = "Оман", ["PA"] = "Панама", ["PE"] = "Перу", ["PF"] = "Французская Полинезия",
        ["PG"] = "Папуа — Новая Гвинея", ["PH"] = "Филиппины", ["PK"] = "Пакистан", ["PL"] = "Польша", ["PM"] = "Сен-Пьер и Микелон",
        ["PN"] = "Питкэрн", ["PR"] = "Пуэрто-Рико", ["PS"] = "Палестина", ["PT"] = "Португалия", ["PW"] = "Палау",
        ["PY"] = "Парагвай", ["QA"] = "Катар", ["RE"] = "Реюньон", ["RO"] = "Румыния", ["RS"] = "Сербия",
        ["RU"] = "Россия", ["RW"] = "Руанда", ["SA"] = "Саудовская Аравия", ["SB"] = "Соломоновы Острова", ["SC"] = "Сейшелы",
        ["SD"] = "Судан", ["SE"] = "Швеция", ["SG"] = "Сингапур", ["SH"] = "Остров Святой Елены", ["SI"] = "Словения",
        ["SJ"] = "Шпицберген и Ян-Майен", ["SK"] = "Словакия", ["SL"] = "Сьерра-Леоне", ["SM"] = "Сан-Марино", ["SN"] = "Сенегал",
        ["SO"] = "Сомали", ["SR"] = "Суринам", ["SS"] = "Южный Судан", ["ST"] = "Сан-Томе и Принсипи", ["SV"] = "Сальвадор",
        ["SX"] = "Синт-Мартен", ["SY"] = "Сирия", ["SZ"] = "Эсватини", ["TC"] = "Тёркс и Кайкос", ["TD"] = "Чад",
        ["TF"] = "Французские южные территории", ["TG"] = "Того", ["TH"] = "Таиланд", ["TJ"] = "Таджикистан", ["TK"] = "Токелау",
        ["TL"] = "Восточный Тимор", ["TM"] = "Туркменистан", ["TN"] = "Тунис", ["TO"] = "Тонга", ["TR"] = "Турция",
        ["TT"] = "Тринидад и Тобаго", ["TV"] = "Тувалу", ["TW"] = "Тайвань", ["TZ"] = "Танзания", ["UA"] = "Украина",
        ["UG"] = "Уганда", ["UM"] = "Внешние малые острова США", ["US"] = "США", ["UY"] = "Уругвай", ["UZ"] = "Узбекистан",
        ["VA"] = "Ватикан", ["VC"] = "Сент-Винсент и Гренадины", ["VE"] = "Венесуэла", ["VG"] = "Британские Виргинские острова",
        ["VI"] = "Виргинские острова США", ["VN"] = "Вьетнам", ["VU"] = "Вануату", ["WF"] = "Уоллис и Футуна", ["WS"] = "Самоа",
        ["YE"] = "Йемен", ["YT"] = "Майотта", ["ZA"] = "ЮАР", ["ZM"] = "Замбия", ["ZW"] = "Зимбабве", ["ZZ"] = "Не определено",
    };

    public static string CountryName(string? iso2)
    {
        if (string.IsNullOrWhiteSpace(iso2)) return "";
        var c = iso2.Trim().ToUpperInvariant();
        return RuNames.TryGetValue(c, out var name) ? name : c;
    }

    public void CopyFrom(GeoDb other)
    {
        _start = other._start;
        _end = other._end;
        _cc = other._cc;
    }

    public void LoadFromFile(string path) => LoadFromLines(File.ReadLines(path));

    public void LoadFromCsv(string content) => LoadFromLines(content.Split('\n'));

    public void LoadFromLines(IEnumerable<string> lines)
    {
        var starts = new List<uint>(700000);
        var ends = new List<uint>(700000);
        var ccs = new List<string>(700000);
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(',');
            if (parts.Length < 3) continue;
            if (!TryParseIpv4(parts[0].Trim(), out var s) || !TryParseIpv4(parts[1].Trim(), out var e)) continue;
            var cc = parts[2].Trim().Trim('"').ToUpperInvariant();
            if (cc.Length < 2) continue;
            if (cc.Length > 2) cc = cc[..2];
            starts.Add(s);
            ends.Add(e);
            ccs.Add(cc);
        }
        int n = starts.Count;
        bool sorted = true;
        for (int i = 1; i < n; i++)
            if (starts[i] < starts[i - 1]) { sorted = false; break; }
        if (n > 0 && !sorted)
        {
            var idx = Enumerable.Range(0, n).ToArray();
            var s0 = starts; // local copies for the comparer
            Array.Sort(idx, (a, b) => s0[a].CompareTo(s0[b]));
            starts = idx.Select(i => starts[i]).ToList();
            ends = idx.Select(i => ends[i]).ToList();
            ccs = idx.Select(i => ccs[i]).ToList();
        }
        _start = starts.ToArray();
        _end = ends.ToArray();
        _cc = ccs.ToArray();
    }

    /// Returns the ISO-3166 alpha-2 country code for an IPv4 address (or empty string).
    public string Lookup(string? host)
    {
        if (_start.Length == 0 || string.IsNullOrWhiteSpace(host)) return "";
        if (!TryParseIpv4(host, out var ip)) return "";
        int lo = 0, hi = _start.Length - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (_start[mid] <= ip) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (ans < 0) return "";
        // Ranges are normally sorted and non-overlapping; also tolerate a few nested ranges.
        int stop = Math.Max(0, ans - 64);
        for (int i = ans; i >= stop; i--)
        {
            if (_start[i] <= ip && ip <= _end[i]) return _cc[i];
            if (_end[i] < ip) break;
        }
        return "";
    }

    public static bool TryParseIpv4(string? text, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('.');
        if (parts.Length != 4) return false;
        uint v = 0;
        foreach (var p in parts)
        {
            if (p.Length == 0 || p.Length > 3) return false;
            if (!byte.TryParse(p, out var b)) return false;
            v = (v << 8) | b;
        }
        value = v;
        return true;
    }

    /// Downloads a CSV database, validates it and saves it to savePath. Returns the loaded database.
    public static async Task<GeoDb> DownloadAsync(string url, string savePath, CancellationToken ct = default)
    {
        using var http = HttpClients.Create(TimeSpan.FromMinutes(3));
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ProxyGate/1.3");
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        string tmp = savePath + ".tmp";
        await using (var fs = File.Create(tmp))
        await using (var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        {
            await s.CopyToAsync(fs, ct).ConfigureAwait(false);
            await fs.FlushAsync(ct).ConfigureAwait(false);
        }
        var db = new GeoDb();
        try
        {
            db.LoadFromFile(tmp);
            if (db.Count < 1000)
                throw new InvalidDataException("Файл базы стран слишком мал или неверного формата.");
        }
        catch
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
            throw;
        }
        File.Move(tmp, savePath, overwrite: true);
        return db;
    }
}
