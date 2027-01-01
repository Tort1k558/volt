using System.IO;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record TroubleChoice(string Key, string Glyph) : SpokenRecord
{
    public string Title => Loc.T("trouble." + Key);
}

public sealed record TroubleAction(string Title, RelayCommand Run, bool Main) : SpokenRecord;

/// <summary>
/// "What happened?" on the start page: the user names the problem in plain words and gets either the page that already
/// holds the answer or a short answer right here.
/// </summary>
public sealed class TroubleViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public TroubleViewModel(MainViewModel main)
    {
        _main = main;
        ChooseCommand = new RelayCommand(p => { if (p is TroubleChoice c) _ = ChooseAsync(c.Key); });
        CloseCommand = new RelayCommand(() => { Forget(); Show("", "", []); });
    }

    /// <summary>Nine in three rows; what is asked most stands first.</summary>
    public IReadOnlyList<TroubleChoice> Choices => [new("game", "\uE7FC"), new("net", "\uE774"), new("crash", "\uE783"), new("sound", "\uE767"), new("slow", "\uE9D9"), new("space", "\uEDA2"), new("heat", "\uE9CA"), new("boot", "\uE7E8"), new("files", "\uE81C")];
    public RelayCommand ChooseCommand { get; }
    public RelayCommand CloseCommand { get; }
    public string Title { get; private set; } = "";
    public string Text { get; private set; } = "";
    public IReadOnlyList<TroubleAction> Actions { get; private set; } = [];
    public bool HasAnswer => Title.Length > 0;

    private void Show(string title, string text, IReadOnlyList<TroubleAction> actions)
    {
        (Title, Text, Actions) = (title, text, actions);
        foreach (string p in new[] { nameof(Title), nameof(Text), nameof(Actions), nameof(HasAnswer) }) Raise(p);
    }

    public void Refresh() { Forget(); Show("", "", []); Raise(nameof(Choices)); }

    private TroubleAction Go(string key, PageViewModel page, bool main = false) => new(Loc.T(key), new(() => _main.Navigate(page)), main);

    private CancellationTokenSource? _asked;
    /// <summary>The last measurement of the network. Two at once would end each other's trace of the traffic.</summary>
    private Task _network = Task.CompletedTask;

    private void Forget() { _asked?.Cancel(); _asked = null; }

    /// <summary>
    /// Looks something up and shows it, unless the user has closed the answer or asked something else in the meantime: a late
    /// answer must not push itself in front of what is being read.
    /// </summary>
    internal async Task AskAsync<T>(Func<CancellationToken, Task<T>> look, Action<T> show, string? failed = null)
    {
        Forget();
        var mine = _asked = new CancellationTokenSource();
        try
        {
            var found = await look(mine.Token);
            if (ReferenceEquals(_asked, mine)) show(found);
        }
        catch (Exception ex) when (failed is not null || !ReferenceEquals(_asked, mine))
        {
            if (ReferenceEquals(_asked, mine)) Show(Loc.T(failed!), ex.Message, []);
        }
    }

    private async Task ChooseAsync(string key)
    {
        Forget();
        switch (key)
        {
            case "crash": _main.Navigate(_main.Crashes); return;
            case "space": _main.Space.Tab = 0; _main.Navigate(_main.Space); return;
            case "slow": await SlowAsync(); return;
            case "boot": await SleepAsync(); return;
            case "files": _main.Navigate(_main.Recovery); return;
            case "game": await GameAsync(); return;
            case "heat": await HeatAsync(); return;
            case "sound": await SoundAsync(); return;
            case "net": await NetworkAsync(); return;
        }
    }

    private Task SlowAsync()
    {
        Show(Loc.T("trouble.slow.looking"), Loc.T("trouble.slow.looking.text"), []);
        return AskAsync(token => Task.Run(() =>
        {
            var state = Volt.Windows.Inventory.BusyWatch.Look(TimeSpan.FromSeconds(6), token);
            var verdict = SlowReport.Judge(state);
            return (State: state, Verdict: verdict, About: verdict.Program is { } p ? About(p) : "");
        }, token), x => ShowSlow(x.State, x.Verdict, x.About), "trouble.slow.failed");
    }

    /// <summary>What this program is: a known part of Windows, a service, or the place it lies in, by which a stranger is recognised.</summary>
    private static string About(BusyProgram p)
    {
        string name = Path.GetFileNameWithoutExtension(p.Name).ToLowerInvariant();
        if (name == "svchost") return Volt.Windows.Inventory.BusyWatch.ServicesIn(p.Pid) is { Length: > 0 } services ? Loc.F("trouble.slow.service", services) : "";
        if (Loc.Instance.Localizer.Has("trouble.slow.know." + name)) return Loc.T("trouble.slow.know." + name);
        return Volt.Windows.ProgramNames.PathOf(p.Pid) is { } path ? Loc.F("trouble.slow.path", path) : "";
    }

    internal void ShowSlow(SlowState s, SlowVerdict v, string about)
    {
        var c = Loc.Instance.Localizer.Culture;
        static string Name(BusyProgram p) => FreezeReport.Friendly(Volt.Windows.ProgramNames.ShownFile(p.Pid, p.Name));
        string N(double x, string format = "0") => x.ToString(format, c);
        string Size(long bytes) => Volt.Core.Localization.ValueFormatter.Bytes(bytes, c).Replace(' ', '\u00A0'); // a number and its unit stay on one line
        string name = v.Program is { } p ? Name(p) : "";
        string title = v.Key switch
        {
            "stuck" => Loc.F("trouble.slow.stuck", N(s.GHz, "0.0#"), N(s.RatedGHz, "0.0#")),
            "disk" or "dying" or "dyingAlike" => Loc.F("trouble.slow." + v.Key, s.Disk),
            "plan" => Loc.F("trouble.slow.plan", s.PlanPercent),
            _ => Loc.F("trouble.slow." + v.Key, name),
        };
        string text = v.Key switch
        {
            "memory" => Loc.F("trouble.slow.memory.text", name, Size(v.Program?.Memory ?? 0)),
            "cpu" => Loc.F("trouble.slow.cpu.text", N(v.Program!.Cpu), about),
            "many" => Loc.F("trouble.slow.many.text", string.Join(", ", s.Programs.Take(3).Select(x => $"{Name(x)} {N(x.Cpu)} %"))),
            "drivers" => Loc.F("trouble.slow.drivers.text", N(s.Drivers)),
            "thread" => Loc.F("trouble.slow.thread.text", about),
            "disk" when v.Program is not null && s.DriveUsers is [var user, ..] => Loc.F("trouble.slow.disk.traced", name, N(user.Share * 100), about, user.Folder.Length > 0 ? Loc.F("trouble.slow.disk.folder", user.Folder) : "").Replace("  ", " "),
            "disk" when s.DriveUsers.Count > 0 => Loc.F("trouble.slow.disk.shared", string.Join(", ", s.DriveUsers.Take(3).Select(u => $"{FreezeReport.Friendly(u.Name + (u.Name is "System" or "Registry" ? "" : ".exe"))} {N(u.Share * 100)} %"))),
            "disk" when v.Program is { } mover => Loc.F("trouble.slow.disk.by", name, Size((long)mover.Moved), about),
            "hoard" => Loc.F("trouble.slow.hoard.text", Size(s.Programs.Sum(x => x.Memory)), Size(s.AllMemory - s.FreeMemory)),
            "full" => Loc.F("trouble.slow.full.text", Size(s.ShortOfSpace)),
            _ => Loc.T($"trouble.slow.{v.Key}.text"),
        };
        // Work of the system itself is mostly that of a driver, and there is a page that names it.
        bool system = v is { Key: "cpu" or "thread", Program.Name: "System" };
        var again = new TroubleAction(Loc.T("trouble.slow.again"), new(() => _ = SlowAsync()), v.Key is not ("disk" or "drivers" or "stuck" or "dying" or "dyingAlike" or "hoard" or "plan" or "full") && !system);
        TroubleAction[] actions = v.Key switch
        {
            "disk" => [new(Loc.T("trouble.slow.disk.action"), new(() => { _main.Navigate(_main.Disks); _ = _main.Disks.FindBusyAsync(); }), true), again],
            "drivers" => [Go("nav.dpc", _main.DriverDelay, main: true), again],
            _ when system => [Go("nav.dpc", _main.DriverDelay, main: true), again],
            "dying" or "dyingAlike" => [Go("nav.disks", _main.Disks, main: true), again],
            "full" => [new(Loc.T("nav.space"), new(() => { _main.Space.Tab = 0; _main.Navigate(_main.Space); }), true), again],
            "plan" => [Open("trouble.slow.plan.action", "powercfg.cpl", true), again],
            "stuck" or "hoard" => [Go("nav.health", _main.Health, main: true), again],
            _ => [again],
        };
        Show(title, text.Trim() + "\n" + Loc.F("trouble.slow.measured", N(s.Cpu), N(s.DiskBusy), Size(s.FreeMemory)), actions);
    }

    /// <summary>Starting and sleeping share a button. Whoever means the start is one click away from it, also while the log is being read.</summary>
    private TroubleAction Boot => new(Loc.T("trouble.sleep.boot"), new(() => { _main.Optimization.SelectedTab = OptimizationViewModel.StartupTab; _main.Navigate(_main.Optimization); }), false);

    internal Task SleepAsync()
    {
        Show(Loc.T("trouble.sleep.looking"), "", [Boot]);
        return AskAsync(_ => Task.Run(() => Volt.Windows.Inventory.SleepFacts.Look(_main.Services.Snapshot().Gpus.Any(g => g.BasicDriver))), ShowSleep, "trouble.sleep.failed");
    }

    internal void ShowSleep(SleepState s)
    {
        var culture = Loc.Instance.Localizer.Culture;
        string When(DateTime utc) => utc.ToLocalTime().ToString("g", culture);
        string[] waker = [s.WakerName, s.WakerTimes.ToString(culture), When(s.WakerLastUtc)];
        string kept = string.Join(", ", (s.KeptBy ?? []).Take(4));
        (string Title, string Text) Words(string key) => key switch
        {
            "wake" => (Loc.F($"health.wake.{s.WakerKind}.title", waker), Loc.F($"health.wake.{s.WakerKind}.advice", waker)),
            "kept" => (Loc.F("health.awake.kept.title", kept), Loc.F("health.awake.kept.advice", kept)),
            "died" => (Loc.F("trouble.sleep.died", s.Died), Loc.T("trouble.sleep.died.text")),
            "blind" => (Loc.F("trouble.sleep.blind", s.Blind), Loc.T("trouble.sleep.blind.text")),
            "drain" => (Loc.F("health.battery.sleep.title", Math.Min(100, s.LossPerHour!.Value * 8).ToString("0", culture)), Loc.T("health.battery.sleep.advice")),
            _ => (Loc.T("trouble.sleep." + key), Loc.T($"trouble.sleep.{key}.text")),
        };
        var found = SleepReport.Judge(s);
        string first = found.FirstOrDefault() ?? "fine";
        var (title, text) = Words(first);
        // These two may lead into the BIOS, and Windows can ask for the BitLocker key afterwards.
        var lines = new List<string> { first is "unable" or "died" ? text + BiosNote.Text : text };
        if (found.Count > 1) lines.Add(Loc.F("trouble.sleep.also", string.Join("\n", found.Skip(1).Select(k => "• " + Words(k).Title + (k == "wake" ? $" ({s.WakerName})" : "")))));
        var facts = new List<string>();
        if (s.CanSleep && s.AfterMinutes is > 0 and var after) facts.Add(Loc.F("trouble.sleep.after", after));
        if (s.LastWakeUtc is { } woke) facts.Add(s.LastWakeBy.Length > 0 ? Loc.F("trouble.sleep.last", When(woke), s.LastWakeBy) : Loc.F("trouble.sleep.last.unknown", When(woke)));
        if (s.CanSleep && s.KeptBy is null) facts.Add(Loc.T("trouble.sleep.needsAdmin"));
        if (facts.Count > 0) lines.Add(string.Join(" ", facts));

        TroubleAction[] actions = first switch
        {
            "driver" or "blind" => [Go("nav.drivers", _main.Drivers, main: true)],
            "died" => [Go("nav.crashes", _main.Crashes, main: true)],
            "hibernate" => [Open("health.open.plan", "powercfg.cpl", true)],
            "drain" or "never" => [Open("health.open.power", "ms-settings:powersleep", true)],
            "wake" => [s.WakerKind == "timer" ? Open("health.open.plan", "powercfg.cpl", true) : Open("health.open.devices", "devmgmt.msc", true)],
            _ => [],
        };
        TroubleAction[] admin = s.CanSleep && s.KeptBy is null && !_main.Services.Elevated ? [new(Loc.T("overview.restartAdmin"), _main.Overview.RestartElevatedCommand, false)] : [];
        Show(title, string.Join("\n\n", lines), [.. actions, .. admin, new(Loc.T("trouble.sleep.again"), new(() => _ = SleepAsync()), false), Boot]);
    }

    private Task SoundAsync()
    {
        Show(Loc.T("trouble.nosound.listening"), "", [Microphone]);
        return AskAsync(_ => Task.Run(() => SoundReport.Judge(Volt.Windows.Audio.SoundCheck.Look(TimeSpan.FromSeconds(3)))), ShowSound, "trouble.nosound.failed");
    }

    /// <param name="change">A file of Windows that only administrators may change: Windows asks.</param>
    private static TroubleAction Open(string key, string page, bool main, string? change = null) => new(Loc.T(key), new(() =>
    {
        try { System.Diagnostics.Process.Start(change is null ? new System.Diagnostics.ProcessStartInfo(page) { UseShellExecute = true } : new System.Diagnostics.ProcessStartInfo(page, $"\"{change}\"") { UseShellExecute = true, Verb = "runas" }); } catch (Exception) { /* the page is missing in this Windows */ }
    }), main);

    private TroubleAction Microphone => new(Loc.T("trouble.mic.check"), new(() => _ = MicrophoneAsync()), false);

    /// <summary>Speaking takes a moment: five seconds are enough to begin and to say something.</summary>
    internal Task MicrophoneAsync()
    {
        Show(Loc.T("trouble.mic.listening"), Loc.T("trouble.mic.listening.text"), []);
        return AskAsync(token => Task.Run(() => MicrophoneReport.Judge(Volt.Windows.Audio.SoundCheck.ListenToMicrophones(TimeSpan.FromSeconds(5), token)), token), ShowMicrophone, "trouble.nosound.failed");
    }

    internal void ShowMicrophone(MicVerdict v)
    {
        string program = v.Program.Length > 0 ? FreezeReport.Friendly(v.Program + ".exe") : "";
        string text = v.Key == "closed" ? Loc.T("trouble.mic.closed." + v.Closed)
            : Loc.F($"trouble.mic.{v.Key}.text", program, v.Name, v.Other, double.IsFinite(v.Volume) ? (v.Volume * 100).ToString("0", Loc.Instance.Localizer.Culture) : "");
        var again = new TroubleAction(Loc.T("trouble.nosound.again"), new(() => _ = MicrophoneAsync()), v.Key is "zero" or "quiet" or "busy");
        TroubleAction[] actions = v.Key switch
        {
            "service" or "busy" => [again],
            "closed" => [Open("trouble.mic.privacy", "ms-settings:privacy-microphone", true), again],
            "elsewhere" => [Open("trouble.nosound.mixer", "ms-settings:apps-volume", true), again],
            "failed" => [Go("nav.drivers", _main.Drivers), again],
            _ => [Open("trouble.nosound.settings", "ms-settings:sound", v.Key is not ("zero" or "quiet" or "hears")), again],
        };
        Show(Loc.F("trouble.mic." + v.Key, program, v.Name, v.Other), text, actions);
    }

    internal void ShowSound(SoundVerdict v)
    {
        string program = v.Program.Length > 0 ? FreezeReport.Friendly(v.Program + ".exe") : "";
        var again = new TroubleAction(Loc.T("trouble.nosound.again"), new(() => _ = SoundAsync()), v.Key == "silent");
        // The mixer holds the output of every program, the sound page the default one and its volume.
        var crackles = Go("trouble.sound.crackles", _main.DriverDelay);
        TroubleAction[] actions = v.Key switch
        {
            "service" => [again],
            "elsewhere" or "programMuted" => [Open("trouble.nosound.mixer", "ms-settings:apps-volume", true), again],
            "silent" => [again, crackles],
            "broken" => [Go("nav.drivers", _main.Drivers), again],
            "off" => [Open("trouble.nosound.settings", "ms-settings:sound-devices", true), again],
            "exclusive" => [Open("trouble.nosound.classic", "mmsys.cpl", true), again],
            "handsfree" => [Open("trouble.nosound.settings", "ms-settings:sound", true), again],
            "arrives" => [Open("trouble.nosound.settings", "ms-settings:sound", true), crackles, again],
            _ => [Open("trouble.nosound.settings", "ms-settings:sound", true), again],
        };
        if (program.Length == 0 && v.Key == "exclusive") program = Loc.T("trouble.nosound.someone");
        string text = Loc.F($"trouble.nosound.{v.Key}.text", program, v.Output, v.Default);
        if (v.SwitchedOff.Length > 0) text += " " + Loc.F("trouble.nosound.also", v.SwitchedOff);
        Show(Loc.F("trouble.nosound." + v.Key, program, v.Output, v.Default), text, [.. actions, Microphone]);
    }

    private Task NetworkAsync()
    {
        Show(Loc.T("trouble.net.measuring"), Loc.T("trouble.net.measuring.text"), []);
        return AskAsync(token =>
        {
            var before = _network;
            var now = Task.Run(async () =>
            {
                try { await before; } catch (Exception) { /* cancelled or failed: it only has to be over */ }
                token.ThrowIfCancellationRequested();
                return await Volt.Windows.Network.NetworkCheck.LookAsync(TimeSpan.FromSeconds(12), token);
            });
            _network = now;
            return now;
        }, ShowNetwork, "trouble.net.failed");
    }

    internal void ShowNetwork(NetworkState s)
    {
        var c = Loc.Instance.Localizer.Culture;
        string key = NetworkReport.Judge(s).Key;
        string Ms(double v) => double.IsFinite(v) ? Loc.F("trouble.net.ms", v.ToString(v < 10 ? "0.0" : "0", c)) : "—";
        var measured = new List<string>();
        if (s.Router.Answers) measured.Add(Loc.F("trouble.net.router", Ms(s.Router.Median)));
        if (s.Outside.Answers) measured.Add(Loc.F("trouble.net.outside", Ms(s.Outside.Median), s.Outside.Lost, s.Outside.Sent));
        if (double.IsFinite(s.ThroughTunnel)) measured.Add(Loc.F("trouble.net.through", s.Tunnel, Ms(s.ThroughTunnel)));
        string program = s.Program.Length > 0 ? Loc.F("trouble.net.program", FreezeReport.Friendly(s.Program + ".exe")) + " " : "";
        // A connection set up by hand without any name server is not one whose server is silent.
        string words = key == "dnsDead" && s.NameServer.Length == 0 ? "dnsNone" : key;
        string text = Loc.F($"trouble.net.{words}.text", key == "busy" ? program : "", s.DownMbit.ToString("0", c), s.UpMbit.ToString("0", c), s.DeadProxy, s.NameServer);
        if (key is "maybeBusy" && program.Length > 0) text += " " + program.Trim();
        // The line is fine, so what somebody misses is a single site or program, and that can be kept away by this PC itself.
        var notes = new List<string>();
        var more = new List<TroubleAction>();
        static string Some(IReadOnlyList<string> all) => string.Join(", ", all.Take(3)) + (all.Count > 3 ? " +" + (all.Count - 3) : "");
        if (key is "fine" or "far" or "unknown")
        {
            if (s.Hosts.Count > 0) { notes.Add(Loc.F("trouble.net.note.hosts", Some(s.Hosts))); more.Add(Open("trouble.net.hosts.open", "notepad.exe", false, Volt.Windows.Network.LocalBlocks.HostsFile)); }
            if (s.Blocked.Count > 0) { notes.Add(Loc.F("trouble.net.note.firewall", Some([.. s.Blocked.Select(b => FreezeReport.Friendly(b + ".exe"))]))); more.Add(Open("trouble.net.firewall.open", "wf.msc", false)); }
        }
        string off = s.ClockOff is { } o ? Loc.F(o > TimeSpan.Zero ? "trouble.net.clock.ahead" : "trouble.net.clock.behind", Math.Round(o.Duration().TotalDays).ToString("0", c)) : "";
        if (key == "clock") text = off + " " + text;
        Show(Loc.F("trouble.net." + words, s.Tunnel, Ms(s.ThroughTunnel - s.Outside.Median), s.DeadProxy, s.NameServer, s.CardOff), string.Join("\n", [text, .. notes]) + (measured.Count > 0 ? "\n" + string.Join(" · ", measured) : ""),
            key == "portal" ? [Open("trouble.net.portal.action", "http://www.msftconnecttest.com/redirect", true), new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), false)]
                : key == "dnsDead" ? [Open("trouble.net.dns.settings", "ms-settings:network-status", true), new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), false)]
                : key is "proxyHere" or "proxyAway"
                ? [Open("trouble.net.proxy.settings", "ms-settings:network-proxy", true), new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), false)]
                : key is "clock" ? [Open("trouble.net.clock.settings", "ms-settings:dateandtime", true), new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), false)]
                : key is "cardOff" ? [Open("trouble.net.cards", "ncpa.cpl", true), new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), false)]
                : key is "addressSet" ? [Open("trouble.net.dns.settings", "ms-settings:network-status", true), new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), false)]
                : [new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), true), .. more]);
    }

    private Task GameAsync()
    {
        var db = _main.Services.Database;
        return AskAsync(_ => Task.Run(() => db.ListFrameSessions().Select(s => (Session: s, Stats: db.FrameStatsCached(s.Id))).FirstOrDefault(x => x.Stats is { HasData: true })), ShowGame);
    }

    private void ShowGame((Volt.Storage.VoltDatabase.FrameSession Session, Volt.Core.Analysis.FrameStatistics? Stats) last)
    {
        if (last.Session is not { } s)
        {
            bool auto = _main.Services.Settings.AutoRecordGames;
            Show(Loc.T("trouble.game.none"), Loc.T(auto ? "trouble.game.none.auto" : "trouble.game.none.manual"),
                auto ? [new(Loc.T("picker.button"), new(() => { _main.Navigate(_main.Sessions); _main.Sessions.Picker.Open(); }), false)]
                    : [new(Loc.T("trouble.game.enable"), new(() => { _main.Settings.AutoRecordGames = true; _ = GameAsync(); }), true)]);
            return;
        }
        if (_main.Services.Database.LoadWrongCard(s.Id) is { } wrong)
        {
            Show(Loc.T("limits.card.title") + ": " + (s.App.Length > 0 ? s.App : s.Name), Loc.F("limits.card.text", wrong.Used, wrong.Idle),
                [new(Loc.T("trouble.game.open"), new(() => { _main.Sessions.SelectSession(s.Id); _main.Navigate(_main.Sessions); }), true)]);
            return;
        }
        var stats = last.Stats!.Value;
        Show(Loc.F("trouble.game.found", s.App.Length > 0 ? s.App : s.Name), Loc.F("trouble.game.found.text", s.StartedUtc.ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture),
                stats.AverageFps.ToString("0", Loc.Instance.Localizer.Culture), stats.Stutters),
            [new(Loc.T("trouble.game.open"), new(() => { _main.Sessions.SelectSession(s.Id); _main.Navigate(_main.Sessions); }), true)]);
    }

    /// <summary>Looks at the last half hour, because people ask after the game and not during it.</summary>
    private Task HeatAsync()
    {
        Show(Loc.T("trouble.heat.looking"), Loc.T("trouble.heat.looking.text"), []);
        return AskAsync(async token =>
        {
            var report = await MeasureHeatAsync();
            var fans = _main.Services.StoppedFans;
            var work = await Task.Run(() => LookAtWork(fans, token), token);
            var cause = HeatCause.Of(report, work);
            return (report, work, cause, About: cause.Program is { } p ? await Task.Run(() => About(p), token) : "");
        }, x => ShowHeat(x.report, x.work, x.cause, x.About), "trouble.slow.failed");
    }

    /// <summary>The temperatures alone do not tell who makes them.</summary>
    private static HeatWork LookAtWork(IReadOnlyList<string> fans, CancellationToken token)
    {
        var time = TimeSpan.FromSeconds(6);
        var cards = Task.Run(() => { try { return Volt.Windows.Frames.GpuUsers.Over(time, token); } catch (Exception ex) when (ex is not OperationCanceledException) { return []; } }, token);
        var state = Volt.Windows.Inventory.BusyWatch.Look(time, token);
        return new(state.Cpu, state.Programs, cards.GetAwaiter().GetResult(), fans, Volt.Windows.Inventory.BusyWatch.LeastPercent());
    }

    /// <summary>Parts of Windows end by themselves and must not be ended by hand.</summary>
    private static bool OfWindows(BusyProgram p) => Path.GetFileNameWithoutExtension(p.Name).ToLowerInvariant() is var n && (n == "svchost" || Loc.Instance.Localizer.Has("trouble.slow.know." + n));

    internal void ShowHeat(HeatReport h, HeatWork w, HeatCause cause, string about)
    {
        if (cause.Key.Length == 0) { ShowHeat(h); return; }
        var c = Loc.Instance.Localizer.Culture;
        static string Name(BusyProgram p) => FreezeReport.Friendly(Volt.Windows.ProgramNames.ShownFile(p.Pid, p.Name));
        string who = cause.Program is { } p ? Name(p) : cause.Card?.Name ?? cause.Fan;
        string text = cause.Key switch
        {
            "program" or "core" => Loc.F("trouble.heat.by." + cause.Key + ".text", cause.Program!.Cpu.ToString(cause.Key == "core" ? "0.#" : "0", c)) + (about.Length > 0 ? "\n" + about + "\n" : " ") + Loc.T(OfWindows(cause.Program) ? "trouble.heat.by.windows" : "trouble.heat.by.close"),
            "card" => Loc.F("trouble.heat.by.card.text", cause.Card!.Load.ToString("0", c)),
            "many" => Loc.F("trouble.slow.many.text", string.Join(", ", w.Programs.Take(3).Select(x => $"{Name(x)} {x.Cpu.ToString("0", c)} %"))),
            _ => Loc.T($"trouble.heat.by.{cause.Key}.text"),
        };
        var again = new TroubleAction(Loc.T("trouble.slow.again"), new(() => _ = HeatAsync()), cause.Key == "fan");
        TroubleAction[] actions = cause.Key switch
        {
            "fan" => [again, Go("nav.sensors", _main.Sensors)],
            "plan" => [Open("trouble.slow.plan.action", "powercfg.cpl", true), again],
            "program" or "core" when cause.Program!.Name == "System" => [Go("nav.dpc", _main.DriverDelay, main: true), again],
            _ => [Open("trouble.heat.taskmgr", "taskmgr.exe", true), again],
        };
        Show(Loc.F("trouble.heat.by." + cause.Key, who), (h.Verdict == "none" ? "" : Measured(h) + "\n") + text.Replace("  ", " ").Trim(), actions);
    }

    internal async Task<HeatReport> MeasureHeatAsync()
    {
        var recent = await Task.Run(async () =>
        {
            if (_main.SensorsReady) await _main.Services.LimitsAsync();
            try { return _main.Background.Current() is { } data ? HeatReport.Of(data) : null; }
            catch (Exception) { return null; } // then this moment has to do
        });
        return _main.Services.Limits.Apply(recent is { Minutes: >= 1 } ? recent : Now(), _main.Services.Hub.Metrics);
    }

    private HeatReport Now()
    {
        var hub = _main.Services.Hub;
        var live = hub.Live.Snapshot();
        double Max(MetricRole role) => hub.Metrics.Select((m, i) => (m, i)).Where(x => x.i < live.Length && x.m.Role == role && live[x.i].Status == SampleStatus.Ok)
            .Select(x => live[x.i].Value).DefaultIfEmpty(double.NaN).Max();
        double gpu = Max(MetricRole.GpuHotspot);
        return new(Max(MetricRole.CpuTemperature), double.IsNaN(gpu) ? Max(MetricRole.GpuTemperature) : gpu, Max(MetricRole.CpuLoadTotal), Max(MetricRole.GpuLoad), 0) { GpuCore = Max(MetricRole.GpuTemperature) };
    }

    /// <summary>"Highest in the last 30 min: processor 72 °C (its limit is 95 °C), …"</summary>
    internal static string Measured(HeatReport h)
    {
        static string T(double v) => double.IsNaN(v) ? Loc.T("trouble.heat.unknown") : $"{v:0} °C";
        string cpu = double.IsFinite(h.Cpu) && double.IsFinite(h.CpuLimit) ? Loc.F("trouble.heat.of", $"{h.Cpu:0}", $"{h.CpuLimit:0}") : T(h.Cpu);
        return h.Minutes >= 1 ? Loc.F("trouble.heat.recent", cpu, T(h.Gpu), Math.Round(h.Minutes)) : Loc.F("trouble.heat.text", cpu, T(h.Gpu));
    }

    internal void ShowHeat(HeatReport h)
    {
        string measured = Measured(h);
        string text = h.Verdict == "partly" ? Loc.T(double.IsNaN(h.Cpu) ? Volt.Desktop.Services.AppServices.AccessKey("trouble.heat.partly.cpu", Volt.Desktop.Services.AppServices.Arm) : "trouble.heat.partly.gpu") : Loc.F($"trouble.heat.{h.Verdict}.text", $"{h.CpuAtRest:0}");
        if (h.Verdict == "fine" && !(h.GpuLoad >= 60)) text = Loc.T("trouble.heat.fine.noGpu");
        Show(Loc.F("trouble.heat." + h.Verdict, $"{h.CpuLimit:0}"), measured + " " + text, h.Verdict is "restHot" or "warm" or "limit" ? [Go("nav.sensors", _main.Sensors, main: true)] : [Go("tool.gpu", _main.Overclock, main: true)]);
    }
}
