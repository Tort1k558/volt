using Volt.Core.Localization;
using Volt.Desktop.ViewModels;

namespace Volt.Tests;

/// <summary>What people type is taken from titles of their questions, and not from the titles of pages.</summary>
public class SearchWordsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly (string Asked, string Meant)[] Russian =
    [
        ("комп тормозит", "slow"),
        ("компьютер медленно работает", "slow"),
        ("игра лагает", "game"),
        ("фпс упал", "game overlay"),
        ("дергается игра", "game"),
        ("синий экран", "crash"),
        ("компьютер сам выключается", "crash boot"),
        ("вылетает игра", "crash game"),
        ("пропал звук", "sound"),
        ("нет звука", "sound"),
        ("трещит звук", "dpc sound"),
        ("не работает микрофон", "mic"),
        ("меня не слышат в дискорде", "mic"),
        ("сайты не открываются", "net"),
        ("принтер не печатает", "print"),
        ("документ застрял в очереди печати", "print"),
        ("не устанавливается обновление", "health"),
        ("нет места на диске", "space"),
        ("диск c забит", "space disk"),
        ("греется процессор", "heat"),
        ("шумит вентилятор", "heat"),
        ("долго грузится винда", "boot"),
        ("долго выключается", "boot"),
        ("удалил файл", "files recovery hold"),
        ("восстановить фото", "files recovery"),
        ("случайно отформатировал флешку", "files"),
        ("файл не удаляется", "hold"),
        ("папка занята другой программой", "hold"),
        ("флешка не извлекается", "hold"),
        ("извлечь флешку", "hold"),
        ("флешка защищена от записи", "readonly"),
        ("не форматируется флешка", "readonly"),
        ("отваливается мышь", "usb"),
        ("звук подключения устройства", "usb"),
        ("компьютер не засыпает", "sleep"),
        ("сам просыпается ночью", "sleep"),
        ("проверить оперативку", "memory"),
        ("тест озу", "memory"),
        ("поддельная флешка", "diskspeed"),
        ("скорость ssd", "diskspeed"),
        ("здоровье диска", "disks"),
        ("смарт", "disks"),
        ("температура процессора", "heat sensors"),
        ("почистить мусор", "cleaner"),
        ("пинг скачет", "net"),
        ("вайфай пропадает", "net"),
        ("показать фпс в игре", "overlay game"),
        ("какая у меня видеокарта", "system overclock"),
        ("андервольт", "overclock"),
        ("обновить драйвера", "drivers"),
        ("тармозит комп", "slow"),
        ("востановить файлы", "files recovery"),
        ("видиокарта греется", "heat"),
        ("устройство используется", "hold"),
        ("автозагрузка", "boot")
    ];
    private static readonly (string Asked, string Meant)[] English =
    [
        ("my pc is slow", "slow"),
        ("game stutters", "game"),
        ("low fps", "game overlay space"),
        ("blue screen", "crash"),
        ("computer keeps restarting", "crash"),
        ("no sound", "sound"),
        ("mic not working", "mic"),
        ("websites do not open", "net"),
        ("printer not printing", "print"),
        ("windows update failed", "health"),
        ("disk full", "space"),
        ("overheating", "heat"),
        ("loud fan", "heat"),
        ("slow boot", "boot"),
        ("recover deleted photos", "files recovery"),
        ("cannot delete file", "hold files"),
        ("eject usb drive", "hold"),
        ("write protected usb", "readonly"),
        ("usb keeps disconnecting", "usb"),
        ("pc wakes up by itself", "sleep"),
        ("test ram", "memory"),
        ("fake usb stick", "diskspeed"),
        ("ssd health", "disks"),
        ("undervolt gpu", "overclock"),
        ("update drivers", "drivers"),
        ("wifi drops", "net"),
        ("recovr files", "files recovery")
    ];

    /// <summary>Written down after the words had been chosen, so this is the honest number.</summary>
    private static readonly (string Asked, string Meant)[] Unseen =
    [
        ("компьютер зависает намертво", "slow crash"),
        ("наушники не слышно", "sound"),
        ("микрофон тихий", "mic"),
        ("низкий фпс в доте", "game overlay"),
        ("высокий пинг", "net"),
        ("удалилась папка с фото", "files recovery"),
        ("восстановление данных с флешки", "files recovery"),
        ("кулер шумит", "heat"),
        ("перегрев ноутбука", "heat"),
        ("как посмотреть температуру", "sensors heat"),
        ("узнать видеокарту", "system overclock"),
        ("стресс тест процессора", "stress"),
        ("очистка диска", "cleaner"),
        ("не могу удалить папку", "hold"),
        ("usb отключается", "usb"),
        ("ноут долго загружается", "boot"),
        ("диск нагружен на 100", "disk"),
        ("разгон видеокарты", "overclock"),
        ("карта памяти только для чтения", "readonly"),
        ("проверить флешку на объем", "diskspeed"),
        ("комп гаснет", "crash"),
        ("интернет обрывается", "net"),
        ("почему виснет компьютер", "slow crash"),
        ("умирает жесткий диск", "disks"),
        ("ошибка синего экрана", "crash")
    ];

    [Fact]
    public void Questions_nobody_prepared_for_are_mostly_understood()
    {
        var loc = new Localizer("ru");
        var items = SearchMatch.Known.Select(k => new SearchItem(loc[k], "", k[(k.IndexOf('.') + 1)..], "", () => { }, loc["find." + k])).ToList();
        int first = 0, three = 0;
        foreach (var (text, meant) in Unseen)
        {
            var found = SearchViewModel.Match(items, text).Select(i => i.Glyph).ToList();
            bool right = found.Count > 0 && meant.Split(' ').Contains(found[0]);
            if (right) first++; else output.WriteLine($"FIND {text} -> {string.Join(", ", found.Take(3))}, meant {meant}");
            if (found.Take(3).Any(meant.Split(' ').Contains)) three++;
        }
        output.WriteLine($"FIND unseen: {Unseen.Length} questions, first {first}, among three {three}");
        Assert.True(three >= Unseen.Length * 0.8, $"{three} of {Unseen.Length}");
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    public void What_people_type_finds_what_they_mean(string language)
    {
        var loc = new Localizer(language);
        var items = SearchMatch.Known.Select(k => new SearchItem(loc[k], "", k[(k.IndexOf('.') + 1)..], "", () => { }, loc["find." + k])).ToList();
        // Settings and sensors stand in the same list and must not push themselves forward.
        foreach (string k in Localizer.Load(language).Keys.Where(k => k.StartsWith("opt.", StringComparison.Ordinal) && k.EndsWith(".title", StringComparison.Ordinal))) items.Add(new(loc[k], loc["nav.optimization"], "-", loc["search.kind.setting"], () => { }));
        foreach (string s in new[] { "CPU Package, °C", "GPU Hot Spot, °C", "Fan #1, RPM", "Used Space, %", "Memory Used, GB" }) items.Add(new(s, "AMD Ryzen", "-", loc["search.kind.sensor"], () => { }));
        var asked = language == "ru" ? Russian : English;
        int first = 0, before = 0;
        var lost = new List<string>();
        foreach (var (text, meant) in asked)
        {
            var keys = meant.Split(' ');
            var found = SearchViewModel.Match(items, text).Select(i => i.Glyph).ToList();
            if (found.Count > 0 && keys.Contains(found[0])) first++;
            if (!found.Take(3).Any(keys.Contains)) lost.Add($"{text}: {string.Join(", ", found.Take(4))}");
            // The search as it was: every word literally, and the questions of the start page were not in it.
            if (items.Any(i => keys.Contains(i.Glyph) && !loc["trouble.title"].Equals(i.Title) && !Trouble(i.Glyph) && text.Split(' ').All(w => i.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase)))) before++;
            else if (found.Count == 0 || !keys.Contains(found[0])) output.WriteLine($"FIND {text} -> {string.Join(", ", found.Take(3))}, meant {meant}");
        }
        output.WriteLine($"FIND {language}: {asked.Length} questions, first {first}, among three {asked.Length - lost.Count}, before {before}");
        Assert.Empty(lost);
        Assert.True(first >= asked.Length * 0.85, $"{first} of {asked.Length}");
        static bool Trouble(string key) => key is "game" or "net" or "crash" or "sound" or "slow" or "space" or "heat" or "boot" or "files";
    }

    private static string Root()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>Pages and actions as the search lists them, with settings and sensors that must not push themselves forward.</summary>
    private static List<SearchItem> Everything(string language)
    {
        var loc = new Localizer(language);
        string[] others = ["nav.overview", "nav.games", "nav.latency", "search.overlay", "panel.open", "bench.run", "latency.runAll", "health.recheck", "clean.analyze", "update.check", "help.guide", "settings.demo", "overview.restartAdmin"];
        var items = SearchMatch.Known.Select(k => new SearchItem(loc[k], "", k[(k.IndexOf('.') + 1)..], "", () => { }, loc["find." + k])).ToList();
        items.AddRange(others.Select(k => new SearchItem(loc[k], "", k[(k.IndexOf('.') + 1)..], "", () => { })));
        foreach (string k in Localizer.Load(language).Keys.Where(k => k.StartsWith("opt.", StringComparison.Ordinal) && k.EndsWith(".title", StringComparison.Ordinal))) items.Add(new(loc[k], loc["nav.optimization"], "-", loc["search.kind.setting"], () => { }));
        foreach (string sensor in new[] { "CPU Package, °C", "GPU Hot Spot, °C", "Fan #1, RPM", "Used Space, %", "Memory Used, GB" }) items.Add(new(sensor, "AMD Ryzen", "sensor", loc["search.kind.sensor"], () => { }));
        return items;
    }

    /// <summary>
    /// SearchPhrases.tsv: real titles from Super User, and Russian ones that were made up. The words of the search were chosen with the first
    /// set in view; the last one ("not tuned for") was written down afterwards and is the honest number.
    /// </summary>
    [Fact]
    public void Phrases_of_real_people_lead_to_the_right_place()
    {
        var all = Localizer.Languages.ToDictionary(l => l, Everything);
        int rows = 0, three = 0, honest = 0, honestThree = 0, most = 0;
        foreach (string line in System.IO.File.ReadLines(System.IO.Path.Combine(Root(), "tests", "Volt.Tests", "SearchPhrases.tsv")).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var (language, source, text, right) = line.Split('\t') is { Length: 4 } c ? (c[0], c[1], c[2], c[3].Split(' ')) : throw new FormatException(line);
            var found = SearchMatch.Find(all[language], text).Select(i => i.Glyph).ToList();
            bool among = found.Take(3).Any(right.Contains);
            rows++; most = Math.Max(most, found.Count);
            if (among) three++;
            if (source.StartsWith("not tuned for", StringComparison.Ordinal)) { honest++; if (among) honestThree++; }
            if (found.Count == 0 || !right.Contains(found[0])) output.WriteLine($"PHRASE {text} -> {string.Join(", ", found.Take(3))}, right {string.Join(" ", right)}{(among ? "" : "  LOST")}");
            if (source.Contains("keyboard")) Assert.True(found.Count > 0 && right.Contains(found[0]), text);
        }
        output.WriteLine($"PHRASE {rows} phrases, {three} among the first three; not tuned for: {honestThree} of {honest}; longest list {most}");
        Assert.True(rows > 150 && three >= rows * 0.93, $"{three} of {rows}");
        Assert.True(honestThree >= honest * 0.85, $"{honestThree} of {honest}");
        Assert.True(most <= 12, $"{most} results are a flood");
    }

    /// <summary>"Overlay" stood twice in the list, once for the page and once for the switch.</summary>
    [Fact]
    public void Two_results_are_never_called_the_same()
    {
        foreach (string language in Localizer.Languages)
            Assert.Empty(Everything(language).Where(i => i.Glyph is not ("-" or "sensor")).GroupBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).Select(g => $"{language}: {g.Key}"));
    }

    [Fact]
    public void The_other_keyboard_is_understood_and_nonsense_finds_nothing()
    {
        Assert.Equal("нет звука", SearchMatch.OtherLayout("ytn pderf"));
        Assert.Equal("no sound", SearchMatch.OtherLayout("тщ ыщгтв"));
        foreach (string language in Localizer.Languages) foreach (string nothing in new[] { "ghbdtn", "привет", "asdfgh" }) Assert.Empty(SearchMatch.Find(Everything(language), nothing));
        // What is written in Latin letters and found stays what it is.
        Assert.Equal("sensor", SearchMatch.Find(Everything("ru"), "hot spot").First().Glyph);
    }

    [Fact]
    public void Words_alike_are_told_from_others()
    {
        Assert.True(SearchMatch.Alike("извлекается", "извлечь") > 0);
        Assert.True(SearchMatch.Alike("тармозит", "тормозит") > 0);
        Assert.True(SearchMatch.Alike("сикунд", "секунд") > 0);
        Assert.Equal(0, SearchMatch.Alike("проверка", "проводник"));
        Assert.Equal(0, SearchMatch.Alike("запись", "запах"));
        Assert.Equal(["еще", "100", "fps"], SearchMatch.Words("Ещё: 100% FPS!"));
        Assert.Empty(SearchMatch.Find([], "не"));
        SearchItem[] two = [new("Overlay", "", "", "", () => { }, "fps counter"), new("CPU fps sensor", "", "", "", () => { })];
        Assert.Equal("Overlay", Assert.Single(SearchMatch.Find(two, "terribly bad fps yesterday evening")).Title); // sensors stay out of it
        Assert.Empty(SearchMatch.Find(two, "completely different thing"));
        foreach (string k in SearchMatch.Known) foreach (string l in Localizer.Languages) Assert.True(Localizer.Load(l).ContainsKey("find." + k), $"{l} {k}");
    }
}
