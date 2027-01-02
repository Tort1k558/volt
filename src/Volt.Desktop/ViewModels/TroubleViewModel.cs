using System.IO;
using System.Windows.Threading;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record TroubleChoice(string Key, string Glyph) : SpokenRecord
{
    public string Title => Loc.T("trouble." + Key);
}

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
        CloseCommand = new RelayCommand(() => { Forget(); Show(Answer.None); });
    }

    /// <summary>Nine in three rows; what is asked most stands first.</summary>
    public IReadOnlyList<TroubleChoice> Choices => [new("game", "\uE7FC"), new("net", "\uE774"), new("crash", "\uE783"), new("sound", "\uE767"), new("slow", "\uE9D9"), new("space", "\uEDA2"), new("heat", "\uE9CA"), new("boot", "\uE7E8"), new("files", "\uE81C")];
    public RelayCommand ChooseCommand { get; }
    public RelayCommand CloseCommand { get; }
    public Answer Answer { get; private set; } = Answer.None;
    public string Title => Answer.Title;
    public string Text => Answer.Text;
    public IReadOnlyList<TroubleAction> Actions => Answer.Actions;
    public bool HasAnswer => Title.Length > 0;
    private bool _moreOpen;
    public bool MoreOpen { get => _moreOpen; set => Set(ref _moreOpen, value); }

    private void Show(Answer answer)
    {
        Answer = answer;
        MoreOpen = false;
        Count(answer.Seconds);
        foreach (string p in new[] { nameof(Answer), nameof(Title), nameof(Text), nameof(Actions), nameof(HasAnswer) }) Raise(p);
    }

    public void Refresh() { Forget(); Show(Answer.None); Raise(nameof(Choices)); }

    // ---- while it measures ----
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private DispatcherTimer? _timer;
    public double Percent { get; private set; }
    public string Left { get; private set; } = "";

    /// <summary>A bar that moves and the seconds that are left. The last bit is not promised: a measurement may take a moment longer.</summary>
    private void Count(int seconds)
    {
        _timer?.Stop();
        _timer = null;
        if (seconds == 0) return;
        _clock.Restart();
        void Tell()
        {
            double gone = _clock.Elapsed.TotalSeconds;
            (Percent, Left) = (Math.Min(97, gone / seconds * 97), seconds - gone > 1 ? Loc.F("trouble.left", Math.Ceiling(seconds - gone)) : Loc.T("trouble.left.soon"));
            Raise(nameof(Percent));
            Raise(nameof(Left));
        }
        Tell();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Tell();
        _timer.Start();
    }

    /// <summary>The cause and its step under one key; what stands behind "More" is missing where there is nothing more to say.</summary>
    private static Answer Told(string key, params object[] args) => new(Loc.F(key, args), Loc.F(key + ".step", args)) { More = MoreOf(key, args) };
    private static string[] MoreOf(string key, params object[] args) => Loc.Instance.Localizer.Has(key + ".more") ? [Loc.F(key + ".more", args)] : [];

    private TroubleAction Go(string key, Func<MainViewModel, PageViewModel> page, bool main = false) => new(Loc.T(key), new(() => _main.Navigate(page(_main))), main);

    private CancellationTokenSource? _asked;
    /// <summary>The last measurement of the network. Two at once would end each other's trace of the traffic.</summary>
    private Task _network = Task.CompletedTask;

    private void Forget() { _asked?.Cancel(); _asked = null; }

    /// <summary>
    /// Looks something up and shows it, unless the user has closed the answer or asked something else in the meantime: a late
    /// answer must not push itself in front of what is being read.
    /// </summary>
    internal async Task AskAsync<T>(Func<CancellationToken, Task<T>> look, Action<T> show, string? failed = null, Func<Task>? again = null)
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
            if (ReferenceEquals(_asked, mine)) ShowFailure(failed!, ex.Message, again);
        }
    }

    internal void ShowFailure(string key, string why, Func<Task>? again = null) => Show(new(Loc.T(key), Loc.T("trouble.failed.step"))
    {
        More = [why],
        Actions = again is null ? [] : [new(Loc.T("trouble.slow.again"), new(() => _ = again()), true)],
    });

    private async Task ChooseAsync(string key)
    {
        Forget();
        // What was cancelled ends here: whoever comes back from the other page would find a bar that never gets done.
        if (Answer.Measuring) Show(Answer.None);
        switch (key)
        {
            case "crash": _main.Navigate(_main.Crashes); return;
            case "space": OpenSpace(); return;
            case "slow": await SlowAsync(); return;
            case "boot": await SleepAsync(); return;
            case "files": _main.Navigate(_main.Recovery); return;
            case "game": await GameAsync(); return;
            case "heat": await HeatAsync(); return;
            case "sound": await SoundAsync(); return;
            case "net": await NetworkAsync(); return;
        }
    }

    private void OpenSpace() { _main.Space.Tab = 0; _main.Navigate(_main.Space); }

    internal void ShowLooking() => Show(Told("trouble.slow.looking") with { Seconds = 7 });

    private Task SlowAsync()
    {
        ShowLooking();
        return AskAsync(token => Task.Run(() =>
        {
            var state = Volt.Windows.Inventory.BusyWatch.Look(TimeSpan.FromSeconds(6), token);
            var verdict = SlowReport.Judge(state);
            return (State: state, Verdict: verdict, About: verdict.Program is { } p ? About(p) : "");
        }, token), x => ShowSlow(x.State, x.Verdict, x.About), "trouble.slow.failed", SlowAsync);
    }

    /// <summary>What this program is: a known part of Windows, a service, or the place it lies in, by which a stranger is recognised.</summary>
    private static string About(BusyProgram p)
    {
        if (IsService(p)) return Volt.Windows.Inventory.BusyWatch.ServicesIn(p.Pid) is { Length: > 0 } services ? Loc.F("trouble.slow.service", services) : "";
        if (Known(p).Length > 0) return "";
        return Volt.Windows.ProgramNames.PathOf(p.Pid) is { } path ? Loc.F("trouble.slow.path", path) : "";
    }

    private static string Plain(BusyProgram p) => Path.GetFileNameWithoutExtension(p.Name).ToLowerInvariant();
    private static bool IsService(BusyProgram p) => Plain(p) == "svchost";
    /// <summary>What a part of Windows does and when it ends; "" for everything else.</summary>
    private static string Known(BusyProgram p) => Loc.Instance.Localizer.Has("trouble.slow.know." + Plain(p)) ? Loc.T("trouble.slow.know." + Plain(p)) : "";
    private static string NameOf(BusyProgram p) => FreezeReport.Friendly(Volt.Windows.ProgramNames.ShownFile(p.Pid, p.Name));

    /// <summary>Parts of Windows end by themselves and must not be ended by hand. For them that is the step, whatever they load.</summary>
    private static Answer Program(Answer a, BusyProgram? p, string about)
    {
        if (p is null) return a;
        var more = a.More.Append(about);
        if (Known(p) is { Length: > 0 } known) return a with { Step = known, Caution = Loc.T("trouble.windows.keep"), More = [about] };
        return IsService(p) ? a with { Step = Loc.T("trouble.windows.wait"), Caution = Loc.T("trouble.windows.keep"), More = [about] } : a with { More = [.. more] };
    }
    private static bool OfWindows(BusyProgram? p) => p is not null && (IsService(p) || Known(p).Length > 0);

    private static TroubleAction TaskManager => Open("trouble.heat.taskmgr", "taskmgr.exe", true);

    internal void ShowSlow(SlowState s, SlowVerdict v, string about)
    {
        var c = Loc.Instance.Localizer.Culture;
        string N(double x, string format = "0") => x.ToString(format, c);
        string Size(long bytes) => Volt.Core.Localization.ValueFormatter.Bytes(bytes, c).Replace(' ', '\u00A0'); // a number and its unit stay on one line
        string Share(double x) => N(x) + "\u00A0%";
        var program = v.Program;
        string name = program is null ? "" : NameOf(program);
        // Who kept the drive busy, from a trace of its requests; "by" is only what the counters of the programs say.
        string disk = v.Key != "disk" ? "" : program is not null && s.DriveUsers.Count > 0 ? "traced" : s.DriveUsers.Count > 0 ? "shared" : program is not null ? "by" : "";

        Answer a = v.Key switch
        {
            "stuck" => Told("trouble.slow.stuck", N(s.GHz, "0.0#"), N(s.RatedGHz, "0.0#")),
            "disk" => new Answer(Loc.F("trouble.slow.disk", s.Disk), disk.Length > 0 ? Loc.F("trouble.slow.disk." + disk, name) : Loc.T("trouble.slow.disk.step")) { More = MoreOf("trouble.slow.disk") },
            "dying" or "dyingAlike" => Told("trouble.slow." + v.Key, s.Disk),
            "plan" => Told("trouble.slow.plan", s.PlanPercent),
            "memory" or "paging" => new Answer(Loc.T("trouble.slow." + v.Key), Loc.F("trouble.slow.memory.step", name)) { More = MoreOf("trouble.slow.memory") },
            "hoard" => new Answer(Loc.T("trouble.slow.hoard"), Loc.T("trouble.slow.hoard.step")) { More = MoreOf("trouble.slow.hoard", Size(s.Programs.Sum(x => x.Memory)), Size(s.AllMemory - s.FreeMemory)) },
            "full" => Told("trouble.slow.full", Size(s.ShortOfSpace)),
            "short" when program is null || OfWindows(program) => Told("trouble.slow.short.unknown"),
            _ => Told("trouble.slow." + v.Key, name),
        };
        if (v.Key is "cpu" or "thread" || disk == "traced") a = Program(a, program, about);
        else if (disk == "by") a = a with { More = [.. a.More, about], Caution = OfWindows(program) ? Loc.T("trouble.windows.keep") : "" };
        if (disk == "traced" && s.DriveUsers[0].Folder is { Length: > 0 } folder) a = a with { More = [.. a.More, Loc.F("trouble.slow.disk.folder", folder)] };

        AnswerFigure[] own = v.Key switch
        {
            "memory" or "paging" when program is not null => [new(Size(program.Memory), name, true)],
            "cpu" => [new(Share(program!.Cpu), name, true)],
            "many" => [.. s.Programs.Take(3).Select(x => new AnswerFigure(Share(x.Cpu), NameOf(x), true))],
            "short" => [new(Share(s.Short), Loc.T("trouble.fig.short"), true)],
            "drivers" => [new(Share(s.Drivers), Loc.T("trouble.fig.devices"), true)],
            _ when disk is "traced" or "shared" => [.. s.DriveUsers.Take(disk == "traced" ? 1 : 3).Select(u => new AnswerFigure(Share(u.Share * 100), Loc.F("trouble.fig.ofDrive", disk == "traced" ? name : FreezeReport.Friendly(u.Name + (u.Name is "System" or "Registry" ? "" : ".exe"))), true))],
            _ when disk == "by" => [new(Size((long)program!.Moved) + Loc.T("unit.perSecond"), name)],
            _ => [],
        };
        AnswerFigure[] all = [new(Share(s.Cpu), Loc.T("trouble.fig.cpu"), s.Cpu >= 70), new(double.IsNaN(s.DiskBusy) ? "—" : Share(s.DiskBusy), Loc.T("trouble.fig.drive"), s.DiskBusy >= 90), new(Size(s.FreeMemory), Loc.T("trouble.fig.free"), v.Key is "memory" or "hoard")];

        // Work of the system itself is mostly that of a driver, and there is a page that names it.
        bool system = v is { Key: "cpu" or "thread", Program.Name: "System" };
        TroubleAction Again(bool main = false) => new(Loc.T("trouble.slow.again"), new(() => _ = SlowAsync()), main);
        var find = new TroubleAction(Loc.T("trouble.slow.disk.action"), new(() => { _main.Navigate(_main.Disks); _ = _main.Disks.FindBusyAsync(); }), true);
        TroubleAction[] actions = v.Key switch
        {
            "disk" when disk is "traced" or "shared" => disk == "traced" && OfWindows(program) ? [Again(main: true)] : [TaskManager, Again()],
            "disk" => [find, Again()],
            "drivers" => [Go("nav.dpc", m => m.DriverDelay, main: true), Again()],
            _ when system => [Go("nav.dpc", m => m.DriverDelay, main: true), Again()],
            "dying" or "dyingAlike" => [Go("nav.disks", m => m.Disks, main: true), Again()],
            "full" => [new(Loc.T("nav.space"), new(OpenSpace), true), Again()],
            "plan" => [Open("trouble.slow.plan.action", "powercfg.cpl", true), Again()],
            "stuck" or "hoard" => [Go("nav.health", m => m.Health, main: true), Again()],
            "memory" or "paging" or "many" => [TaskManager, Again()],
            "cpu" or "thread" when !OfWindows(program) => [TaskManager, Again()],
            "short" when program is not null && !OfWindows(program) => [TaskManager, Again()],
            _ => [Again(main: true)],
        };
        Show(a with { Figures = [.. own, .. all], Actions = actions });
    }

    /// <summary>Starting and sleeping share a button. Whoever means the start is one click away from it, also while the log is being read.</summary>
    private TroubleAction Boot => new(Loc.T("trouble.sleep.boot"), new(() => { _main.Optimization.SelectedTab = OptimizationViewModel.StartupTab; _main.Navigate(_main.Optimization); }), false);

    internal Task SleepAsync()
    {
        Show(Told("trouble.sleep.looking") with { Seconds = 6, Actions = [Boot] });
        return AskAsync(_ => Task.Run(() => Volt.Windows.Inventory.SleepFacts.Look(_main.Services.Snapshot().Gpus.Any(g => g.BasicDriver))), ShowSleep, "trouble.sleep.failed", SleepAsync);
    }

    internal void ShowSleep(SleepState s)
    {
        var culture = Loc.Instance.Localizer.Culture;
        string When(DateTime utc) => utc.ToLocalTime().ToString("g", culture);
        string[] waker = [s.WakerName, s.WakerTimes.ToString(culture), When(s.WakerLastUtc)];
        string kept = string.Join(", ", (s.KeptBy ?? []).Take(4));
        string night = s.LossPerHour is { } loss ? Math.Min(100, loss * 8).ToString("0", culture) : "";
        string TitleOf(string key) => key switch
        {
            "wake" => Loc.F($"health.wake.{s.WakerKind}.title", waker),
            "kept" => Loc.F("health.awake.kept.title", kept),
            "drain" => Loc.F("health.battery.sleep.title", night),
            _ => Loc.F("trouble.sleep." + key, key == "died" ? s.Died : s.Blind),
        };
        var found = SleepReport.Judge(s);
        string first = found.FirstOrDefault() ?? "fine";
        string words = "trouble.sleep." + (first == "wake" ? "wake." + s.WakerKind : first);
        bool unseen = s.CanSleep && s.KeptBy is null;

        List<string> more = [.. MoreOf(words)];
        if (first == "wake") more.Insert(0, Loc.F("trouble.sleep.waker", s.WakerName));
        if (found.Count > 1) more.Insert(0, Loc.F("trouble.sleep.also", string.Join("\n", found.Skip(1).Select(k => "• " + TitleOf(k) + (k == "wake" && s.WakerName.Length > 0 ? $" ({s.WakerName})" : "")))));
        if (s.LastWakeUtc is { } woke) more.Add(s.LastWakeBy.Length > 0 ? Loc.F("trouble.sleep.last", When(woke), s.LastWakeBy) : Loc.F("trouble.sleep.last.unknown", When(woke)));
        // "Nothing found" is only half true as long as something was not looked at.
        if (unseen && first != "fine") more.Add(Loc.T("trouble.sleep.needsAdmin"));

        var figures = new List<AnswerFigure>();
        if (s.CanSleep && s.AfterMinutes is > 0 and var after) figures.Add(new(after.ToString(culture), Loc.T("trouble.fig.after")));
        if (night.Length > 0) figures.Add(new($"{night}\u00A0%", Loc.T("trouble.fig.night"), true));

        TroubleAction Again(bool main) => new(Loc.T("trouble.sleep.again"), new(() => _ = SleepAsync()), main);
        TroubleAction? main = first switch
        {
            "driver" or "blind" => Go("nav.drivers", m => m.Drivers, main: true),
            "died" => Go("nav.crashes", m => m.Crashes, main: true),
            "hibernate" => Open("health.open.plan", "powercfg.cpl", true),
            "drain" or "never" => Open("health.open.power", "ms-settings:powersleep", true),
            "wake" => s.WakerKind == "timer" ? Open("health.open.plan", "powercfg.cpl", true) : Open("health.open.devices", "devmgmt.msc", true),
            _ => null,
        };
        TroubleAction[] admin = unseen && _main?.Services.Elevated != true ? [new(Loc.T("overview.restartAdmin"), new(() => _main!.Overview.RestartElevatedCommand.Execute(null)), false)] : [];
        Show(new(TitleOf(first), Loc.T(words + ".step"))
        {
            // These two may lead into the BIOS, and Windows can ask for the BitLocker key afterwards.
            Caution = first is "unable" or "died" ? BiosNote.Text.Trim() : first == "fine" && unseen ? Loc.T("trouble.sleep.needsAdmin") : "",
            Figures = figures, More = more, Also = Math.Max(0, found.Count - 1),
            Actions = [.. main is null ? [Again(true)] : new[] { main, Again(false) }, .. first == "fine" ? admin : [], Boot],
            MoreActions = first == "fine" ? [] : admin,
        });
    }

    internal void ShowListening() => Show(Told("trouble.nosound.listening") with { Seconds = 4, Actions = [Microphone] });

    private Task SoundAsync()
    {
        ShowListening();
        return AskAsync(_ => Task.Run(() => SoundReport.Judge(Volt.Windows.Audio.SoundCheck.Look(TimeSpan.FromSeconds(3)))), ShowSound, "trouble.nosound.failed", SoundAsync);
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
        Show(Told("trouble.mic.listening") with { Seconds = 5 });
        return AskAsync(token => Task.Run(() => MicrophoneReport.Judge(Volt.Windows.Audio.SoundCheck.ListenToMicrophones(TimeSpan.FromSeconds(5), token)), token), ShowMicrophone, "trouble.nosound.failed", MicrophoneAsync);
    }

    internal void ShowMicrophone(MicVerdict v)
    {
        string program = v.Program.Length > 0 ? FreezeReport.Friendly(v.Program + ".exe") : "";
        object[] args = [program, v.Name, v.Other, double.IsFinite(v.Volume) ? (v.Volume * 100).ToString("0", Loc.Instance.Localizer.Culture) : ""];
        TroubleAction Again(bool main) => new(Loc.T("trouble.nosound.again"), new(() => _ = MicrophoneAsync()), main);
        TroubleAction? main = v.Key switch
        {
            "closed" => Open("trouble.mic.privacy", "ms-settings:privacy-microphone", true),
            "elsewhere" => Open("trouble.nosound.mixer", "ms-settings:apps-volume", true),
            "failed" => Go("nav.drivers", m => m.Drivers, main: true),
            "service" => Open("health.open.services", "services.msc", true),
            "zero" or "busy" or "hears" => null,
            _ => Open("trouble.nosound.settings", "ms-settings:sound", true),
        };
        Answer a = v.Key == "closed" ? new(Loc.T("trouble.mic.closed"), Loc.T("trouble.mic.closed." + v.Closed)) : Told("trouble.mic." + v.Key, args);
        Show(a with { Actions = main is null ? [Again(true)] : [main, Again(false)] });
    }

    internal void ShowSound(SoundVerdict v)
    {
        string program = v.Program.Length > 0 ? FreezeReport.Friendly(v.Program + ".exe") : "";
        TroubleAction Again(bool main) => new(Loc.T("trouble.nosound.again"), new(() => _ = SoundAsync()), main);
        // The mixer holds the output of every program, the sound page the default one and its volume.
        TroubleAction? main = v.Key switch
        {
            "service" => Open("health.open.services", "services.msc", true),
            "elsewhere" or "programMuted" => Open("trouble.nosound.mixer", "ms-settings:apps-volume", true),
            "silent" => null,
            "broken" => Open("health.open.devices", "devmgmt.msc", true),
            "off" => Open("trouble.nosound.settings", "ms-settings:sound-devices", true),
            "exclusive" => Open("trouble.nosound.classic", "mmsys.cpl", true),
            _ => Open("trouble.nosound.settings", "ms-settings:sound", true),
        };
        // Windows does not always tell who holds an output. That is another sentence and another step.
        var a = Told("trouble.nosound." + (v.Key == "exclusive" && program.Length == 0 ? "exclusiveSomeone" : v.Key), program, v.Output, v.Default);
        if (v.SwitchedOff.Length > 0) a = a with { More = [.. a.More, Loc.F("trouble.nosound.also", v.SwitchedOff)] };
        TroubleAction[] crackles = v.Key is "silent" or "arrives" ? [Go("trouble.sound.crackles", m => m.DriverDelay)] : [];
        Show(a with { Actions = [.. main is null ? [Again(true)] : new[] { main, Again(false) }, .. crackles, Microphone] });
    }

    internal void ShowMeasuring() => Show(Told("trouble.net.measuring") with { Seconds = 13 });

    private Task NetworkAsync()
    {
        ShowMeasuring();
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
        }, ShowNetwork, "trouble.net.failed", NetworkAsync);
    }

    internal void ShowNetwork(NetworkState s)
    {
        var c = Loc.Instance.Localizer.Culture;
        string key = NetworkReport.Judge(s).Key;
        string Ms(double v) => double.IsFinite(v) ? Loc.F("trouble.net.ms", v.ToString(v < 10 ? "0.0" : "0", c)).Replace(' ', '\u00A0') : "—";
        string program = s.Program.Length > 0 ? FreezeReport.Friendly(s.Program + ".exe") : "";
        // A connection set up by hand without any name server is not one whose server is silent.
        string words = "trouble.net." + (key == "dnsDead" && s.NameServer.Length == 0 ? "dnsNone" : key);
        var a = Told(words, s.Tunnel, Ms(s.ThroughTunnel - s.Outside.Median), s.DeadProxy, s.NameServer, s.CardOff);
        bool load = key is "busy" or "maybeBusy";
        if (load && program.Length > 0) a = a with { Step = Loc.F(words + ".by", "", "", "", "", "", program) };

        var figures = new List<AnswerFigure>();
        if (load) figures.AddRange([new("↓\u00A0" + s.DownMbit.ToString("0", c), Loc.T("trouble.fig.in"), key == "busy"), new("↑\u00A0" + s.UpMbit.ToString("0", c), Loc.T("trouble.fig.out"), key == "busy")]);
        if (key == "clock" && s.ClockOff is { } off) figures.Add(new(Math.Round(off.Duration().TotalDays).ToString("N0", c), Loc.T(off > TimeSpan.Zero ? "trouble.fig.ahead" : "trouble.fig.behind"), true));
        if (s.Router.Answers) figures.Add(new(Ms(s.Router.Median), Loc.T("trouble.fig.router")));
        if (s.Outside.Answers) figures.AddRange([new(Ms(s.Outside.Median), Loc.T("trouble.fig.internet")), new(s.Outside.Lost.ToString(c), Loc.F("trouble.fig.lost", s.Outside.Sent), s.Outside.Lost > 0)]);
        if (double.IsFinite(s.ThroughTunnel)) figures.Add(new(Ms(s.ThroughTunnel), Loc.T("trouble.fig.vpn"), key == "tunnel"));

        // The line is fine, so what somebody misses is a single site or program, and that can be kept away by this PC itself.
        var notes = new List<string>();
        var open = new List<TroubleAction>();
        static string Some(IReadOnlyList<string> all) => string.Join(", ", all.Take(3)) + (all.Count > 3 ? " +" + (all.Count - 3) : "");
        if (key is "fine" or "far" or "unknown")
        {
            if (s.Hosts.Count > 0) { notes.Add(Loc.F("trouble.net.note.hosts", Some(s.Hosts))); open.Add(Open("trouble.net.hosts.open", "notepad.exe", false, Volt.Windows.Network.LocalBlocks.HostsFile)); }
            if (s.Blocked.Count > 0) { notes.Add(Loc.F("trouble.net.note.firewall", Some([.. s.Blocked.Select(b => FreezeReport.Friendly(b + ".exe"))]))); open.Add(Open("trouble.net.firewall.open", "wf.msc", false)); }
        }
        TroubleAction? main = key switch
        {
            "portal" => Open("trouble.net.portal.action", "http://www.msftconnecttest.com/redirect", true),
            "dnsDead" or "dns" or "addressSet" => Open("trouble.net.dns.settings", "ms-settings:network-status", true),
            "proxyHere" or "proxyAway" => Open("trouble.net.proxy.settings", "ms-settings:network-proxy", true),
            "clock" => Open("trouble.net.clock.settings", "ms-settings:dateandtime", true),
            "cardOff" => Open("trouble.net.cards", "ncpa.cpl", true),
            "slowSet" => Open("health.open.devices", "devmgmt.msc", true),
            _ => null,
        };
        TroubleAction Again(bool first) => new(Loc.T("trouble.net.again"), new(() => _ = NetworkAsync()), first);
        Show(a with { Figures = figures, More = [.. a.More, .. notes], Also = notes.Count, MoreActions = open, Actions = main is null ? [Again(true)] : [main, Again(false)] });
    }

    private Task GameAsync()
    {
        var db = _main.Services.Database;
        return AskAsync(_ => Task.Run(() =>
        {
            var last = db.ListFrameSessions().Select(s => (Session: s, Stats: db.FrameStatsCached(s.Id))).FirstOrDefault(x => x.Stats is { HasData: true });
            return (Last: last, Wrong: last.Session is { } s ? db.LoadWrongCard(s.Id) : null);
        }), x =>
        {
            if (x.Last.Session is not { } s) { ShowNoGame(_main.Services.Settings.AutoRecordGames, _main.Services.SeesFrames); return; }
            string name = s.App.Length > 0 ? s.App : s.Name;
            if (x.Wrong is { } wrong) ShowWrongCard(s.Id, name, wrong.Used, wrong.Idle);
            else ShowGame(s.Id, name, s.StartedUtc, x.Last.Stats!.Value.AverageFps, x.Last.Stats!.Value.Stutters);
        });
    }

    private TroubleAction OpenRecording(long id, bool main) => new(Loc.T("trouble.game.open"), new(() => { _main.Sessions.SelectSession(id); _main.Navigate(_main.Sessions); }), main);

    /// <param name="frames">Volt can see the frames of games. Without, ten minutes of playing would be for nothing.</param>
    internal void ShowNoGame(bool auto, bool frames = true) => Show(!frames
        ? new(Loc.T("trouble.game.none"), Loc.T("trouble.game.rights.step")) { Actions = [new(Loc.T("overview.restartAdmin"), new(() =>
            {
                // Still asked on this page: then this is the answer to it.
                if (_main.Overview.AskAdmin) _main.Overview.AdminCommand.Execute("yes"); else _main.Overview.RestartElevatedCommand.Execute(null);
            }), true)] }
        : auto
        ? Told("trouble.game.none") with { Actions = [new(Loc.T("picker.button"), new(() => { _main.Navigate(_main.Sessions); _main.Sessions.Picker.Open(); }), false)] }
        : new(Loc.T("trouble.game.none"), Loc.T("trouble.game.off.step")) { More = MoreOf("trouble.game.none"), Actions = [new(Loc.T("trouble.game.enable"), new(() => { _main.Settings.AutoRecordGames = true; _ = GameAsync(); }), true)] });

    internal void ShowWrongCard(long id, string game, string used, string idle) => Show(new(Loc.T("limits.card.title") + ": " + game, Loc.T("trouble.game.card.step"))
    {
        More = MoreOf("trouble.game.card", used, idle),
        Actions = [Open("trouble.game.card.settings", "ms-settings:display-advancedgraphics", true), OpenRecording(id, false)],
    });

    internal void ShowGame(long id, string game, DateTime startedUtc, double fps, int stutters)
    {
        var c = Loc.Instance.Localizer.Culture;
        Show(Told("trouble.game.found", game) with
        {
            FiguresFrom = startedUtc.ToLocalTime().ToString("g", c),
            Figures = [new(fps.ToString("0", c), Loc.T("trouble.fig.fps")), new(stutters.ToString("N0", c), Loc.T("trouble.fig.stutters"), stutters > 0)],
            Actions = [OpenRecording(id, true)],
        });
    }

    internal void ShowHeatLooking() => Show(Told("trouble.heat.looking") with { Seconds = 8 });

    /// <summary>Looks at the last half hour, because people ask after the game and not during it.</summary>
    private Task HeatAsync()
    {
        ShowHeatLooking();
        return AskAsync(async token =>
        {
            var report = await MeasureHeatAsync();
            var fans = _main.Services.StoppedFans;
            var work = await Task.Run(() => LookAtWork(fans, token), token);
            var cause = HeatCause.Of(report, work);
            return (report, work, cause, About: cause.Program is { } p ? await Task.Run(() => About(p), token) : "");
        }, x => ShowHeat(x.report, x.work, x.cause, x.About), "trouble.slow.failed", HeatAsync);
    }

    /// <summary>The temperatures alone do not tell who makes them.</summary>
    private static HeatWork LookAtWork(IReadOnlyList<string> fans, CancellationToken token)
    {
        var time = TimeSpan.FromSeconds(6);
        var cards = Task.Run(() => { try { return Volt.Windows.Frames.GpuUsers.Over(time, token); } catch (Exception ex) when (ex is not OperationCanceledException) { return []; } }, token);
        var state = Volt.Windows.Inventory.BusyWatch.Look(time, token);
        return new(state.Cpu, state.Programs, cards.GetAwaiter().GetResult(), fans, Volt.Windows.Inventory.BusyWatch.LeastPercent());
    }

    private TroubleAction HeatAgain(bool main) => new(Loc.T("trouble.slow.again"), new(() => _ = HeatAsync()), main);

    internal void ShowHeat(HeatReport h, HeatWork w, HeatCause cause, string about)
    {
        if (cause.Key.Length == 0) { ShowHeat(h); return; }
        var c = Loc.Instance.Localizer.Culture;
        // The desktop itself may be the greatest user of a weak card. It cannot be closed, but what makes it draw can.
        string? part = cause.Card is { } user ? FreezeReport.PartOfWindows(user.Name + ".exe") ?? FreezeReport.PartOfWindows(user.Name) : null;
        string who = cause.Program is { } p ? NameOf(p) : part is not null ? FreezeReport.Friendly(cause.Card!.Name + ".exe") : cause.Card?.Name ?? cause.Fan;
        var a = Told("trouble.heat.by." + cause.Key, who);
        if (cause.Key is "program" or "core") a = Program(a, cause.Program, about);
        if (part is not null) a = a with { Step = Loc.T("frz.advice.part." + part), Caution = Loc.T("trouble.windows.keep") };
        // Who makes the heat is one thing, that it does not get away another.
        if (h.Verdict is "hot" or "limit" && cause.Key != "fan") a = a with { More = [.. a.More, Loc.T("trouble.heat.by.toohot") + " " + Loc.T($"trouble.heat.{h.Verdict}.step")], Also = 1 };
        AnswerFigure[] own = cause.Key switch
        {
            "program" or "core" => [new(cause.Program!.Cpu.ToString(cause.Key == "core" ? "0.#" : "0", c) + "\u00A0%", who, true)],
            "card" => [new(cause.Card!.Load.ToString("0", c) + "\u00A0%", who, true)],
            "many" => [.. w.Programs.Take(3).Select(x => new AnswerFigure(x.Cpu.ToString("0", c) + "\u00A0%", NameOf(x), true))],
            _ => [],
        };
        TroubleAction[] actions = cause.Key switch
        {
            "fan" => [HeatAgain(true), Go("nav.sensors", m => m.Sensors)],
            "plan" => [Open("trouble.slow.plan.action", "powercfg.cpl", true), HeatAgain(false)],
            "program" or "core" when cause.Program!.Name == "System" => [Go("nav.dpc", m => m.DriverDelay, main: true), HeatAgain(false)],
            "program" or "core" when OfWindows(cause.Program) => [HeatAgain(true)],
            "card" when part is not null => [HeatAgain(true)],
            _ => [TaskManager, HeatAgain(false)],
        };
        Show(a with { Figures = [.. own, .. Temperatures(h)], FiguresFrom = own.Length == 0 ? From(h) : h.Minutes >= 1 ? Loc.F("trouble.fig.mixed", Math.Round(h.Minutes)) : Loc.T("trouble.fig.now"), Actions = actions });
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

    /// <summary>"Highest in the last 30 min: processor 72 °C (its limit is 95 °C), …", for the report about the PC.</summary>
    internal static string Measured(HeatReport h)
    {
        static string T(double v) => double.IsNaN(v) ? Loc.T("trouble.heat.unknown") : $"{v:0} °C";
        string cpu = double.IsFinite(h.Cpu) && double.IsFinite(h.CpuLimit) ? Loc.F("trouble.heat.of", $"{h.Cpu:0}", $"{h.CpuLimit:0}") : T(h.Cpu);
        return h.Minutes >= 1 ? Loc.F("trouble.heat.recent", cpu, T(h.Gpu), Math.Round(h.Minutes)) : Loc.F("trouble.heat.text", cpu, T(h.Gpu));
    }

    private static string From(HeatReport h) => h.Minutes >= 1 ? Loc.F("trouble.fig.highest", Math.Round(h.Minutes)) : Loc.T("trouble.fig.now");

    /// <summary>A missing temperature is told as missing: an answer about heat without it would look complete.</summary>
    private static AnswerFigure[] Temperatures(HeatReport h)
    {
        static string T(double v) => double.IsNaN(v) ? Loc.T("trouble.fig.nodata") : $"{v:0}\u00A0°C";
        return [new(T(h.Cpu), double.IsFinite(h.CpuLimit) && double.IsFinite(h.Cpu) ? Loc.F("trouble.fig.limit", $"{h.CpuLimit:0}") : Loc.T("trouble.fig.cpu"), h.Verdict == "limit" || h.Cpu >= 90),
            new(T(h.Gpu), Loc.T("trouble.fig.gpu"), h.Gpu >= 100)];
    }

    internal void ShowHeat(HeatReport h)
    {
        bool noCpu = h.Verdict == "none" || h.Verdict == "partly" && double.IsNaN(h.Cpu), arm = Volt.Desktop.Services.AppServices.Arm;
        string words = "trouble.heat." + h.Verdict;
        string step = h.Verdict switch
        {
            "none" => Loc.T(Volt.Desktop.Services.AppServices.AccessKey("trouble.heat.none.step", arm)),
            "partly" => Loc.T(noCpu ? Volt.Desktop.Services.AppServices.AccessKey("trouble.heat.partly.cpu", arm) : "trouble.heat.partly.gpu"),
            "fine" when !(h.GpuLoad >= 60) => Loc.T("trouble.heat.fine.noGpu"),
            _ => Loc.T(words + ".step"),
        };
        var card = Go("tool.gpu", m => m.Overclock);
        TroubleAction[] actions = h.Verdict switch
        {
            "restHot" or "warm" or "limit" or "hot" => [Go("nav.sensors", m => m.Sensors, main: true), HeatAgain(false)],
            "fine" when h.GpuLoad >= 60 => [card with { Main = true }, HeatAgain(false)],
            _ when noCpu && !arm => [new(Loc.T("home.unread.how"), new(() => _main.Overview.AccessCommand.Execute(null)), true), HeatAgain(false)],
            _ => [HeatAgain(true)],
        };
        string[] more = [.. MoreOf(words, $"{h.CpuAtRest:0}")];
        // The word about the BIOS stands behind "More", and so does what has to be known before.
        if (h.Verdict == "limit" && more.Length > 0) more[0] += BiosNote.Text;
        Show(new(Loc.F(words, $"{h.CpuLimit:0}"), step)
        {
            More = more, MoreActions = h.Verdict is "hot" or "idle" ? [card] : [], Actions = actions,
            Figures = h.Verdict == "none" ? [] : Temperatures(h), FiguresFrom = h.Verdict == "none" ? "" : From(h),
        });
    }
}
