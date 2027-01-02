using System.IO;
using System.Windows;
using System.Windows.Threading;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;

namespace Volt.Desktop;

public partial class App : Application
{
    private AppServices? _services;
    private MainViewModel? _main;

    /// <summary>Resizable BAR on the first discrete graphics card (only reported when Windows can tell).</summary>
    private static IEnumerable<Volt.Windows.Inventory.HealthItem> ResizableBarCheck()
    {
        var adapter = Volt.Gpu.GpuDevice.Enumerate().FirstOrDefault();
        if (adapter is null) yield break;
        switch (Volt.Gpu.GpuFeatures.ResizableBar(adapter))
        {
            case true: yield return new("graphics", "rebar.on", Volt.Windows.Inventory.HealthLevel.Ok, adapter.Name); break;
            case false: yield return new("graphics", "rebar.off", Volt.Windows.Inventory.HealthLevel.Info, adapter.Name); break;
        }
    }

    private static async Task PressAllAsync(Window window, MainViewModel main, AppServices services, string file)
    {
        string[] keys = [.. Volt.Core.Localization.Localizer.Load("en").Keys.Where(k => k.StartsWith("health.", StringComparison.Ordinal) && k.EndsWith(".title", StringComparison.Ordinal)).Select(k => k[7..^6]).Order(StringComparer.Ordinal)];
        // What the page is asking for itself at this moment would come on top of the made-up findings.
        while (main.Health.Busy) await Task.Delay(200);
        foreach (string key in keys.Where(k => k != "crash.none"))
        {
            var item = new Volt.Windows.Inventory.HealthItem("system", key, Volt.Windows.Inventory.HealthLevel.Warning, "1", "2", "3", "4", "5");
            if (HealthAction.Of(item) is not { } action) continue;
            if (action.Target == "access") { File.AppendAllText(file, $"{key} | {action.Target} | not pressed: asks Windows for rights\n"); continue; }
            services.Findings.Show(new([item], DateTime.UtcNow, true));
            main.Navigate(main.Health);
            main.Health.Filter = 0;
            await Task.Delay(700);
            if (Parts<System.Windows.Controls.Button>(window).FirstOrDefault(b => b.IsVisible && b.CommandParameter as string == action.Target) is not { } button) { File.AppendAllText(file, $"{key} | {action.Target} | NO BUTTON\n"); continue; }
            string text = button.Content as string ?? "";
            ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(button)).Invoke();
            await Task.Delay(action.Target.StartsWith("nav.", StringComparison.Ordinal) || action.Target is "startup" or "pagefile" ? 900 : 6000);
            File.AppendAllText(file, $"{key} | {action.Target} | \"{text}\" | {main.CurrentPage.GetType().Name} {(main.CurrentPage == main.Optimization ? "tab " + main.Optimization.SelectedTab : main.CurrentPage is HubViewModel hub ? hub.Selected.Page.GetType().Name : "")} | {main.Banner}\n");
        }
    }

    private static IEnumerable<T> Parts<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Parts<T>(child)) yield return deeper;
        }
    }

    private static readonly List<string> Marks = [];
    /// <summary>Notes how long after the start of the process a step was finished; written out by snapshots ("timing.txt").</summary>
    private static void Mark(string step) => Marks.Add($"{(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds,6:0} ms  {step}");

    private System.Threading.Mutex? _instance;
    private Volt.Core.Files.OnlyOnce? _folder;
    private bool _elevationDeclined;
    private System.Threading.EventWaitHandle? _showSignal;

    private bool _ready;

    /// <summary>
    /// An error before there is a window must end the program. Otherwise it stays as a process nobody sees, and since only one
    /// Volt runs at a time, every further start would do nothing at all.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        Infrastructure.WheelGoesOn.Register();
        try { Start(e); _ready = true; }
        catch (Exception ex) { FailStart(ex, e.Args); }
    }

    private void FailStart(Exception error, string[] args)
    {
        LogError(error);
        // The guard of an update waits for this process to end and then brings the previous version back, which tells the user.
        // A message here would keep it waiting until it takes the new version for merely slow.
        bool trial = false;
        try { trial = UpdateFiles.OnTrial(Updater.AppFolder); } catch (Exception) { /* no update under way */ }
        if (trial)
        {
            try { if (ViewModels.UpdateViewModel.NeedsOlderDatabase(UpdateFiles.PreviousVersion(Updater.AppFolder))) Volt.Storage.VoltDatabase.PrepareForOlderBuild(_dataDirectory); }
            catch (Exception ex) { LogError(ex); }
            Shutdown(1);
            return;
        }
        if (args.FirstOrDefault(a => a.StartsWith("--snapshot=", StringComparison.Ordinal)) is { } snapshot)
        {
            string dir = snapshot["--snapshot=".Length..].Trim('"');
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "error.txt"), error.ToString());
        }
        else if (!args.Any(a => a.StartsWith("--report=", StringComparison.Ordinal)))
        {
            // The texts themselves may be what is broken.
            string text;
            try { text = error.GetBaseException() is Volt.Storage.NewerDatabaseException ? Loc.T("app.startFailed.newer") : Loc.F("app.startFailed", error.GetBaseException().Message); }
            catch (Exception) { text = "Volt could not start / Volt не удалось запустить:\n" + error.GetBaseException().Message; }
            MessageBox.Show(text, "Volt", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        Shutdown(1);
    }

    private void Start(StartupEventArgs e)
    {
        // The Volt that has started this one is still ending. Without waiting this one would take it for a running Volt and leave too.
        if (int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith(ElevatedLauncher.AfterArgument, StringComparison.Ordinal))?[ElevatedLauncher.AfterArgument.Length..], out int before))
            try { using var old = System.Diagnostics.Process.GetProcessById(before); old.WaitForExit(30_000); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { /* gone already */ }
        Volt.Windows.TaskPriority.Restore();
        Volt.Windows.Inventory.HealthCheck.ExtraChecks.Add(ResizableBarCheck);
        // Elevated helper mode: change autostart and exit without showing anything.
        if (e.Args.FirstOrDefault(a => a.StartsWith(Services.Autostart.HelperArgument, StringComparison.Ordinal)) is { } helper)
        {
            int code = 0;
            try { Services.Autostart.Set(Enum.Parse<Services.AutostartMode>(helper[Services.Autostart.HelperArgument.Length..], ignoreCase: true), elevated: true); }
            catch (Exception) { code = 1; }
            Shutdown(code);
            return;
        }
        // Started by Windows after a freeze during graphics card tuning: reset the card and exit without a window.
        if (e.Args.FirstOrDefault(a => a.StartsWith(Volt.Gpu.GpuTuneGuard.RecoverArgument, StringComparison.Ordinal)) is { } recover)
        {
            string marker = recover[Volt.Gpu.GpuTuneGuard.RecoverArgument.Length..];
            Shutdown(!File.Exists(marker) || Volt.Gpu.GpuTuneGuard.Recover(marker, TimeSpan.FromSeconds(60)) ? 0 : 1);
            return;
        }
        // Update: a new version proves that it starts, the replaced one watches over the first start.
        if (e.Args.FirstOrDefault(a => a.StartsWith(Updater.SelfCheckArgument, StringComparison.Ordinal)) is { } check)
        {
            Shutdown(Updater.SelfCheck(check[Updater.SelfCheckArgument.Length..]));
            return;
        }
        if (e.Args.FirstOrDefault(a => a.StartsWith(Updater.WatchArgument, StringComparison.Ordinal)) is { } watch)
        {
            try { Updater.Watch(watch[Updater.WatchArgument.Length..]); } catch (Exception) { /* the new version simply runs unguarded */ }
            Shutdown(0);
            return;
        }
        try { UpdateFiles.Recover(Updater.AppFolder); } catch (Exception) { /* the next start tries again */ }
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        // On other threads an error ends the program; it can only be written down.
        AppDomain.CurrentDomain.UnhandledException += (_, x) => LogError(x.ExceptionObject);
        Mark("program code runs");

        var settings = AppSettings.Load();
        _dataDirectory = settings.EffectiveDataDirectory;

        // "--snapshot=<dir>" renders pages to PNG off-screen without activating a window (design checks), then exits.
        string? snapshotDir = e.Args.FirstOrDefault(a => a.StartsWith("--snapshot=", StringComparison.Ordinal))?["--snapshot=".Length..].Trim('"');
        bool reportOnly = snapshotDir is not null || e.Args.Any(a => a.StartsWith("--report=", StringComparison.Ordinal));
        string instanceId = "Volt-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(settings.EffectiveDataDirectory.ToUpperInvariant())))[..16];
                // "Always as administrator": restart elevated through the launcher task (no UAC prompt after the first time).
        bool noElevate = e.Args.Contains(Services.ElevatedLauncher.NoElevateArgument) || Environment.GetEnvironmentVariable("VOLT_NO_ELEVATE") == "1";
        bool isReport = reportOnly;
        if (e.Args.Contains(Services.ElevatedLauncher.CreateArgument))
        {
            try { Services.ElevatedLauncher.CreateTask(); } catch (Exception) { /* the app still runs elevated now */ }
        }
        else if (settings.WantsAdmin && !noElevate && !isReport && !Services.ElevatedLauncher.IsElevated())
        {
            // Volt already runs (elevated): bring it to the front instead of starting the task again.
            if (System.Threading.Mutex.TryOpenExisting(@"Local\" + instanceId, out var running))
            {
                running.Dispose();
                try { using var show = System.Threading.EventWaitHandle.OpenExisting(@"Local\" + instanceId + "-show"); show.Set(); } catch (Exception) { }
                Shutdown(0);
                return;
            }
            if (Services.ElevatedLauncher.Relaunch()) { Shutdown(0); return; }
            _elevationDeclined = true;
        }

        // One window per data folder: a second start brings the running Volt to the front and exits. A report run
        // ("--report=") may work next to it. The name includes the data folder, so a portable copy is separate.
if (!reportOnly)
        {
            _instance = new System.Threading.Mutex(true, @"Local\" + instanceId, out bool first);
            _showSignal = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, @"Local\" + instanceId + "-show");
            if (!first)
            {
                _showSignal.Set();
                Shutdown(0);
                return;
            }
            // Another user of this PC may have a Volt with the same folder open. Each would write its settings over those of the other and take
            // the other's run for one that had crashed. After a restart the one before may need a moment to end.
            for (int i = 0; i < 20 && (_folder = Volt.Core.Files.OnlyOnce.Take("data " + settings.EffectiveDataDirectory)) is null; i++) System.Threading.Thread.Sleep(250);
            if (_folder is null)
            {
                Loc.Instance.SetLanguage(string.IsNullOrEmpty(settings.Language) ? Localizer.DetectLanguage() : settings.Language);
                // Started with Windows, a question on the screen at every sign-in would be worse than no Volt.
                if (!e.Args.Contains("--minimized")) MessageBox.Show(Loc.F("app.otherUser", settings.EffectiveDataDirectory), "Volt", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }
            try { WingetCopy.HoldFiles(AppSettings.DefaultDirectory, settings.EffectiveDataDirectory); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* only a precaution */ }
        }
        if (snapshotDir is not null && e.Args.Contains("--snapshot-failstart")) throw new InvalidOperationException("asked for");
        if (Environment.GetEnvironmentVariable("VOLT_TEST_FAILSTART") == AppServices.AppVersion.Split('+')[0]) { using (Volt.Storage.VoltDatabase.Open(_dataDirectory)) { } throw new InvalidOperationException("asked for"); }
        // "--lang=en" overrides the language for this run only (used for screenshots).
        string? langArg = e.Args.FirstOrDefault(a => a.StartsWith("--lang=", StringComparison.Ordinal))?[7..];
        Loc.Instance.SetLanguage(langArg ?? (string.IsNullOrEmpty(settings.Language) ? Localizer.DetectLanguage() : settings.Language));
        // Numbers and dates woven into texts follow the language of Volt and not that of Windows; on all threads.
        void Speak() => System.Globalization.CultureInfo.DefaultThreadCurrentCulture = Loc.Instance.Localizer.Culture;
        Speak();
        Loc.Instance.LanguageChanged += Speak;
        // "--theme=light|dark" overrides the theme for this run only (snapshots of both themes).
        string? themeArg = e.Args.FirstOrDefault(a => a.StartsWith("--theme=", StringComparison.Ordinal))?[8..];
        ThemeService.Apply(themeArg == "light" ? ThemeChoice.Light : themeArg == "dark" ? ThemeChoice.Dark : settings.Theme);

        Mark("language and theme");
        try
        {
            // "--snapshot-sensors": the sensors of a made-up PC.
            _services = AppServices.Create(settings, snapshotDir is not null && e.Args.Contains("--snapshot-sensors"), e.Args.Contains("--snapshot-answer=slow-hoard"));
        }
        catch (Exception ex)
        {
            FailStart(ex, e.Args);
            return;
        }

        Mark("services and database");
        if (!reportOnly)
        {
            _runLog = new RunLog(settings.EffectiveDataDirectory);
            _runLog.Begin(AppServices.AppVersion.Split('+')[0], _services.Elevated);
            SessionEnding += (_, _) => { _endReason = "windows"; if (MainWindow is MainWindow w) w.ExitRequested = true; };
        }
        _main = new MainViewModel(_services) { RunLog = _runLog };
        var forCard = _services;
        Volt.Windows.Inventory.HealthCheck.ExtraChecks.Add(() => OverclockViewModel.LossCheck(forCard));
        Mark("pages");
        var window = new MainWindow { DataContext = _main };
        Mark("window created");
        MainWindow = window;
        if (snapshotDir is null)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                try { if (UpdateFiles.Confirm(Updater.AppFolder)) _main?.ShowBanner(Loc.F("update.done", AppServices.AppVersion.Split('+')[0])); } catch (Exception) { /* asked again at the next start */ }
                if (e.Args.Contains(Updater.FailedArgument)) _main?.ShowBanner(Loc.T("update.rolledBack"), error: true);
            });
        // "--minimized" (autostart): keep the window hidden; the tray icon opens it.
        // VOLT_START_MINIMIZED: tests of the update, whose restart cannot be given arguments.
        bool minimized = (e.Args.Contains(Services.Autostart.MinimizedArgument) || Environment.GetEnvironmentVariable("VOLT_START_MINIMIZED") == "1") && _services.Settings.TrayIcon;
        if (snapshotDir is not null)
        {
            var size = (e.Args.FirstOrDefault(a => a.StartsWith("--size=", StringComparison.Ordinal))?[7..] ?? "1400x900").Split('x');
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -32000;
            window.Top = 0;
            window.Width = double.Parse(size[0], System.Globalization.CultureInfo.InvariantCulture);
            window.Height = double.Parse(size[1], System.Globalization.CultureInfo.InvariantCulture);
            // "--snapshot-text=<percent>": the text size of Windows for this run only.
            if (int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-text=", StringComparison.Ordinal))?[16..], out int percent)) window.SetTextSize(percent / 100.0);
            window.Show();
            Mark("window shown");
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Mark("first picture complete"));
            string[] pages = (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-pages=", StringComparison.Ordinal))?["--snapshot-pages=".Length..] ?? "overview").Split(',', StringSplitOptions.RemoveEmptyEntries);
            bool demo = e.Args.Contains("--demo");
            _ = Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    if (demo) await _main.Settings.LoadDemoAsync();
                    await _main.StartSensorsAsync();
                    Mark("sensors deliver");
                    Directory.CreateDirectory(snapshotDir);
                    File.WriteAllLines(Path.Combine(snapshotDir, "timing.txt"), Marks);
                    // "--snapshot-record=<seconds>": a real recording first, to check the whole path from capture to the page.
                    if (int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-record=", StringComparison.Ordinal))?[18..], out int seconds))
                    {
                        await _main.StartRecordingAsync("Snapshot check");
                        await Task.Delay(seconds * 1000);
                        // "--snapshot-testrun": two test runs as with the key, what was said about them goes into testrun.txt.
                        if (e.Args.Contains("--snapshot-testrun"))
                            for (int run = 0; run < 2; run++)
                            {
                                _main.ToggleRun();
                                await Task.Delay(12_000);
                                _main.ToggleRun();
                                await Task.Delay(7000);
                                File.AppendAllText(Path.Combine(snapshotDir, "testrun.txt"), _services.RunResult.Text + "\n");
                            }
                        await _main.StopRecordingAsync();
                    }
                    // "--snapshot-name=<program>": calls a running program a game as with the button and follows it to its end; what was said goes into named.txt.
                    if (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-name=", StringComparison.Ordinal))?[16..] is { } named)
                    {
                        var said = new List<string> { $"noticed before {_main.GameRuns}" };
                        _main.Navigate(_main.Sessions);
                        _main.Sessions.Picker.Open();
                        await Task.Delay(3000);
                        said.AddRange(_main.Sessions.Picker.Rows.Select(r => $"row {r.Name} '{r.State}'"));
                        if (_main.Sessions.Picker.Rows.FirstOrDefault(r => r.Name == named) is { } found) _main.Sessions.Picker.GameCommand.Execute(found);
                        said.Add(_main.Banner);
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (!_main.IsRecording && clock.Elapsed.TotalSeconds < 40) await Task.Delay(200);
                        said.Add($"recording {_main.IsRecording} after {clock.Elapsed.TotalSeconds:0} s");
                        await Task.Delay(30_000);
                        _main.ToggleRun();
                        while (_main.IsRecording && clock.Elapsed.TotalSeconds < 200) await Task.Delay(200);
                        await Task.Delay(8000);
                        said.Add(_services.RunResult.Text);
                        said.AddRange(_main.Sessions.Sessions.Select(s => $"listed {s.Title} | {s.FpsText}"));
                        File.WriteAllLines(Path.Combine(snapshotDir, "named.txt"), said);
                    }
                    foreach (string p in pages)
                    {
                        if (_main.FindPage(p) is { } target) _main.Navigate(target);
                        if (p == "compare" && e.Args.Contains("--snapshot-testrun")) _main.Sessions.CompareRunsCommand.Execute(null);
                        if (p == "compare" && e.Args.Contains("--snapshot-swap")) { await Task.Delay(3000); _main.Compare.SwapCommand.Execute(null); }
                        // "--snapshot-opt=<n>": tab of Windows settings.
                        if (p == "optimization" && int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-opt=", StringComparison.Ordinal))?[15..], out int optTab)) _main.Optimization.SelectedTab = optTab;
                        if (p == "optimization" && e.Args.Contains("--snapshot-example")) { await Task.Delay(500); while (_main.Optimization.Busy) await Task.Delay(200); _main.Optimization.SelectedTab = OptimizationViewModel.StartupTab; _main.Optimization.ShowStartExample(); }
                        // "--snapshot-freeze": the real recorder on whatever window is in front.
                        if (p == "freeze" && e.Args.Contains("--snapshot-freeze"))
                        {
                            _main.Freeze.Enabled = true;
                            await Task.Delay(8000);
                            await _main.Freeze.CaptureForegroundAsync();
                        }
                        // "--snapshot-example": a made-up freeze on its page.
                        if (p == "freeze" && e.Args.Contains("--snapshot-example")) _main.Freeze.ShowExample();
                        if (p == "memory" && e.Args.Contains("--snapshot-example")) { await Task.Delay(1500); if (e.Args.Contains("--snapshot-cut")) _main.Memory.ShowInterrupted(); else if (e.Args.Contains("--snapshot-stopped")) _main.Memory.ShowStopped(e.Args.Contains("--snapshot-hung")); else _main.Memory.ShowExample(e.Args.Contains("--snapshot-cured")); }
                        if (p == "crashes" && e.Args.Contains("--snapshot-example")) { await Task.Delay(9000); _main.Crashes.ShowExample(e.Args.Contains("--snapshot-stops"), e.Args.Contains("--snapshot-once")); }
                        // "--snapshot-heat": the answer to "hot or noisy" on the start page.
                        if (p == "overview" && e.Args.Contains("--snapshot-net")) { await Task.Delay(1500); _main.Trouble.ChooseCommand.Execute(new TroubleChoice("net", "")); await Task.Delay(20_000); }
                        // "--snapshot-open": a folder moved by an older version that others can read.
                        if (p == "space" && e.Args.Contains("--snapshot-open")) { await Task.Delay(500); while (_main.Space.Busy) await Task.Delay(200); _main.Space.ShowOpenExample(); }
                        if (p == "space" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-held=")) is { } held) await (held.EndsWith("=eject", StringComparison.Ordinal) ? _main.Space.Holders.AskEjectAsync() : _main.Space.Holders.AskAsync(held["--snapshot-held=".Length..]));
                    if (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-find=")) is { } find) { _main.Search.Open(); _main.Search.Query = find["--snapshot-find=".Length..]; await Task.Delay(1500); }
                    if (p == "overview" && e.Args.Contains("--snapshot-slow")) { await Task.Delay(1500); _main.Trouble.ChooseCommand.Execute(new TroubleChoice("slow", "")); await Task.Delay(9000); }
                    if (p == "overview" && e.Args.Contains("--snapshot-mic")) { await Task.Delay(1500); await _main.Trouble.MicrophoneAsync(); }
                    if (p == "overview" && e.Args.Contains("--snapshot-nosound")) { await Task.Delay(1500); _main.Trouble.ChooseCommand.Execute(new TroubleChoice("sound", "")); await Task.Delay(5000); }
                        if (p == "overview" && e.Args.Contains("--snapshot-heat")) { await Task.Delay(75_000); _main.Trouble.ChooseCommand.Execute(new TroubleChoice("heat", "")); await Task.Delay(3000); }
                        if (e.Args.Contains("--snapshot-memorylow")) { _services.MemoryLow = true; _services.Notice = (Infrastructure.Loc.F("overlay.gpuHeld", "python", "7.9"), DateTime.UtcNow.AddMinutes(5)); await Task.Delay(700); }
                        // "--snapshot-panelstart=<left,top,right,bottom>": the panel as at the start, with a second monitor at this place; what came of it goes into panel.txt.
                        if (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-panelstart=", StringComparison.Ordinal))?["--snapshot-panelstart=".Length..] is { } area)
                        {
                            var screens = Views.PanelWindow.Monitors().Where(m => m.First).ToList();
                            var n = area.Split(',').Select(int.Parse).ToArray();
                            Services.PixelRect second = new(n[0], n[1], n[2], n[3]), place = new(n[0] + 10, n[1] + 10, n[0] + 410, n[1] + 310);
                            // As the second one it comes first, for a check on a PC with a single monitor.
                            _main.PanelMonitors = () => [(second, second, false), .. screens];
                            var said = new List<string>();
                            Views.PanelWindow? Panel() => Windows.OfType<Views.PanelWindow>().FirstOrDefault();
                            async Task Try(string what, bool full, bool tray, bool wanted, Services.PixelRect at)
                            {
                                (settings.PanelOpen, settings.PanelFull, settings.PanelInTray, settings.PanelPlace, _main.StartedInTray) = (true, full, wanted, Services.PanelLayout.Text(at), tray);
                                var before = Views.PanelWindow.Front();
                                _main.PanelAtStart();
                                await Task.Delay(1500);
                                var panel = Panel();
                                said.Add($"{what}: {(panel is null ? "closed" : Services.PanelLayout.Text(panel.Here()))}, focus {(before == Views.PanelWindow.Front() && panel is not { IsActive: true } ? "kept" : "taken")}, open {settings.PanelOpen}");
                                if (e.Args.Contains("--snapshot-panelstay")) await Task.Delay(8000);
                                panel?.Close();
                            }
                            await Try("full on the second", true, false, false, place);
                            await Try("window on the second", false, false, false, place);
                            if (!e.Args.Contains("--snapshot-panelstay"))
                            {
                                await Try("in the tray", true, true, false, place);
                                await Try("in the tray, wanted", true, true, true, place);
                                await Try("its monitor is off", true, false, false, new(-60_000, 0, -59_000, 500));
                                _main.PanelMonitors = () => [(second, second, true)];
                                await Try("full on the only one", true, false, false, place);
                                _main.MakePanel = () => throw new InvalidOperationException("asked for");
                                await Try("it cannot be opened", true, false, false, place);
                                said.Add($"told: {_main.Banner}");
                            }
                            File.WriteAllLines(Path.Combine(snapshotDir, "panel.txt"), said);
                        }
                        // "--snapshot-look": the overlay on a bright and a dark picture at usual resolutions, and the panel on screens of any shape.
                        if (e.Args.Contains("--snapshot-look"))
                        {
                            foreach (var (tall, scaling) in new[] { (1080, 1.0), (1440, 1.0), (2160, 1.0), (2160, 1.5) })
                                foreach (double opacity in new[] { 0.67, 0 })
                                {
                                    settings.OverlayOpacity = opacity;
                                    var both = new System.Windows.Controls.Grid();
                                    foreach (bool bright in new[] { true, false })
                                    {
                                        var panel = new Controls.OverlayPanel(_services, preview: true) { Margin = new Thickness(12 * scaling) };
                                        panel.Enlarge(Services.OverlayPlace.AutoSize(new(0, 0, tall * 16 / 9, tall), scaling));
                                        panel.Apply();
                                        if (scaling != 1) panel.LayoutTransform = new System.Windows.Media.ScaleTransform(scaling * ((System.Windows.Media.ScaleTransform)panel.LayoutTransform).ScaleX, scaling * ((System.Windows.Media.ScaleTransform)panel.LayoutTransform).ScaleY);
                                        System.Windows.Controls.Grid.SetColumn(panel, bright ? 0 : 1);
                                        both.ColumnDefinitions.Add(new());
                                        var back = new System.Windows.Controls.Border { Background = bright ? new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Colors.White, System.Windows.Media.Color.FromRgb(190, 225, 250), 60) : new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(8, 10, 14), System.Windows.Media.Color.FromRgb(40, 34, 30), 60) };
                                        System.Windows.Controls.Grid.SetColumn(back, bright ? 0 : 1);
                                        both.Children.Add(back);
                                        both.Children.Add(panel);
                                    }
                                    Services.Snapshot.Render(both, System.Windows.Media.Brushes.Black, tall * 16 / 9, tall, Path.Combine(snapshotDir, $"look-{tall}-{scaling * 100:0}-{opacity * 100:0}.png"));
                                }
                            foreach (var (w, h, game, poor) in new[] { (900, 520, true, false), (1920, 1080, true, false), (1920, 480, true, false), (480, 320, false, false), (480, 1920, true, false), (1280, 800, false, true) })
                            {
                                var panel = new Views.PanelWindow(_services);
                                var content = (FrameworkElement)panel.Content;
                                panel.Content = null;
                                panel.ShowExample(game, poor);
                                panel.Fit(w - 12, h - 12);
                                for (int again = 0; again < 2; again++) { Services.Snapshot.Render(content, panel.Background, w, h, Path.Combine(snapshotDir, $"panel-{w}x{h}.png")); panel.Refresh(); } // the bars need the width of their tiles
                            }
                        }
                        // "--snapshot-overlay": the overlay in every corner, fully transparent; its places go into overlay.txt.
                        if (e.Args.Contains("--snapshot-overlay"))
                        {
                            _main.OverlayOpacity = 0;
                            _main.ToggleOverlay();
                            var lines = new List<string>();
                            for (int corner = 0; corner < 4; corner++)
                            {
                                settings.OverlayCorner = corner;
                                _main.ApplyOverlaySettings();
                                await Task.Delay(700);
                                var w = _main.OverlayWindow!;
                                lines.Add($"corner {corner}: {w.Left:0},{w.Top:0} size {w.ActualWidth:0}x{w.ActualHeight:0} active {w.IsActive}");
                            }
                            File.WriteAllLines(Path.Combine(snapshotDir, "overlay.txt"), lines);
                            _main.ToggleOverlay();
                        }
                        // "--snapshot-close[=tray]": the cross of the window, and the answer to the question.
                        if (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-close", StringComparison.Ordinal)) is { } close)
                        {
                            window.Close();
                            await Task.Delay(300);
                            if (close.EndsWith("=tray", StringComparison.Ordinal))
                            {
                                bool asked = _main.AskClose;
                                _main.CloseAnswerCommand.Execute("tray");
                                await Task.Delay(300);
                                File.WriteAllText(Path.Combine(snapshotDir, "close.txt"), $"asked {asked}, then visible {window.IsVisible}, to tray {settings.CloseToTray}, answered {settings.CloseAsked}");
                                window.Show();
                                window.Close();
                                File.AppendAllText(Path.Combine(snapshotDir, "close.txt"), $"; second time asked {_main.AskClose}, visible {window.IsVisible}");
                                window.Show();
                            }
                        }
                        if (p == "sessions" && e.Args.Contains("--snapshot-picker")) _main.Sessions.Picker.ShowExample();
                        // "--snapshot-delete": the Del key in the boxes and in the list, as Windows would send it; what came of it goes into delete.txt.
                        if (p == "sessions" && e.Args.Contains("--snapshot-delete"))
                        {
                            await Task.Delay(3000);
                            // With two recordings there is no filter, unless one is set: its box belongs to what is checked.
                            _main.Sessions.OnlyWithEvents = true;
                            if (_main.Sessions.Selected is { } shown) _main.Sessions.SelectSession(shown.Id);
                            await Task.Delay(2000);
                            var recordings = Parts<System.Windows.Controls.ListBox>(window).First(x => x.Name == "List");
                            var boxes = Parts<System.Windows.Controls.TextBox>(window).Where(x => x.IsVisible).ToList();
                            int asked = 0;
                            bool answer = false;
                            _main.Sessions.Ask = _ => { asked++; return answer; };
                            async Task<string> Press(string what, UIElement on)
                            {
                                asked = 0;
                                var selected = _main.Sessions.Selected?.Id;
                                on.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, System.Windows.Input.Key.Delete) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                                await Task.Delay(1500);
                                var there = _services.Database.ListSessions();
                                return $"{what}: asked {asked}, left {there.Count}, selected one {(there.Any(s => s.Id == selected) ? "there" : "gone")}";
                            }
                            UIElement Row() => (UIElement)recordings.ItemContainerGenerator.ContainerFromItem(recordings.SelectedItem);
                            var said = new List<string>();
                            answer = true; // a question from a box would be answered with yes
                            foreach (var box in boxes) said.Add(await Press("box", box));
                            answer = false;
                            said.Add(await Press("list, no", Row()));
                            answer = true;
                            said.Add(await Press("list, yes", Row()));
                            File.WriteAllLines(Path.Combine(snapshotDir, "delete.txt"), said);
                        }
                        // "--snapshot-sleep": the answer about sleep for a made-up laptop, with "--snapshot-real" that of this PC; "--snapshot-monitor": sound that went to a made-up monitor.
                        if (p == "overview" && e.Args.Contains("--snapshot-sleep"))
                        {
                            await Task.Delay(1500);
                            if (e.Args.Contains("--snapshot-real")) await _main.Trouble.SleepAsync();
                            else _main.Trouble.ShowSleep(new() { AfterMinutes = 15, KeptBy = [], LossPerHour = 4.1, WakerKind = "timer", WakerName = @"Microsoft\Windows\UpdateOrchestrator\Reboot", WakerTimes = 5, WakerLastUtc = DateTime.UtcNow.AddHours(-9), LastWakeUtc = DateTime.UtcNow.AddHours(-2) });
                        }
                        if (p == "overview" && e.Args.Contains("--snapshot-monitor")) { await Task.Delay(1500); _main.Trouble.ShowSound(new("monitor", Output: "Speakers (Example Audio)", Default: "Example 27Q (HDMI)") { SwitchedOff = "Headphones (Example Audio)" }); }
                        // "--snapshot-netcase=clock|late|hosts|address": the answer about the internet for a made-up line.
                        if (p == "overview" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-netcase=", StringComparison.Ordinal))?[19..] is { } line)
                        {
                            await Task.Delay(1500);
                            static Volt.Core.Analysis.NetworkPath Way(double ms, int late) => Volt.Core.Analysis.NetworkPath.Of([.. Enumerable.Repeat(ms, 80 - late), .. Enumerable.Repeat(ms + 260, late)], 80);
                            var calm = new Volt.Core.Analysis.NetworkState(true, false, Way(1.2, 0), Way(21, 0), "", double.NaN, 25, 0.2, 0.1, "");
                            _main.Trouble.ShowNetwork(line switch
                            {
                                "clock" => calm with { ClockOff = TimeSpan.FromDays(-3652) },
                                "late" => calm with { Outside = Way(24, 14), UpMbit = 2.6, Program = "cloud-backup" },
                                "address" => calm with { Connected = false, NoAddress = true },
                                _ => calm with { Hosts = ["www.example.com", "store.example.net"], Blocked = ["example-launcher"] },
                            });
                        }
                        // "--snapshot-answer=heat-core": one of them on the whole page, for the website.
                        if (p == "overview" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-answer=", StringComparison.Ordinal))?[18..] is { } oneAnswer)
                        {
                            await Task.Delay(1500);
                            ViewModels.AnswerExamples.All().First(a => a.Name == oneAnswer).Show(_main.Trouble);
                        }
                        // "--snapshot-answers": every answer to "What happened?" as a picture of its own, and what is cut in it.
                        if (p == "overview" && e.Args.Contains("--snapshot-answers"))
                        {
                            await Task.Delay(1500);
                            string answers = Directory.CreateDirectory(Path.Combine(snapshotDir, "answers")).FullName;
                            foreach (var (name, show) in ViewModels.AnswerExamples.All())
                            {
                                show(_main.Trouble);
                                await Task.Delay(120);
                                DependencyObject at = Parts<System.Windows.Controls.TextBlock>(window).First(x => x.IsVisible && x.Text == _main.Trouble.Title);
                                while (at is not System.Windows.Controls.Border { CornerRadius.TopLeft: 10 }) at = System.Windows.Media.VisualTreeHelper.GetParent(at);
                                var card = (System.Windows.Controls.Border)at;
                                card.BringIntoView();
                                await Task.Delay(120);
                                var place = card.TransformToAncestor(window).TransformBounds(new Rect(card.RenderSize));
                                Services.Snapshot.Render(window, Path.Combine(answers, name + ".png"));
                                if (_main.Trouble.Answer.HasMore)
                                {
                                    _main.Trouble.MoreOpen = true;
                                    await Task.Delay(120);
                                    Services.Snapshot.Render(window, Path.Combine(answers, name + "+more.png"));
                                }
                                File.AppendAllLines(Path.Combine(snapshotDir, "answers.txt"), [$"{name}|{place.X:0},{place.Y:0},{place.Width:0},{place.Height:0}|{string.Join(" ;; ", Infrastructure.CutText.Find(card))}"]);
                            }
                        }
                        // "--snapshot-trouble": the answer to "a game stutters" while there is no recording.
                        if (p == "overview" && e.Args.Contains("--snapshot-trouble")) { await Task.Delay(1500); _main.Trouble.ChooseCommand.Execute(new TroubleChoice("game", "")); await Task.Delay(1500); }
                        // "--snapshot-many": sixty recordings of four games.
                        if (p == "sessions" && e.Args.Contains("--snapshot-many")) await _main.Settings.LoadManyAsync();
                        if (p == "games" && e.Args.Contains("--snapshot-example")) { await Task.Delay(1500); _main.Games.ShowExample(); }
                        if (p == "recovery" && e.Args.Contains("--snapshot-example")) { await Task.Delay(6000); _main.Recovery.ShowExample(e.Args.Contains("--snapshot-locked")); }
                        if (p == "recovery" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-list=", StringComparison.Ordinal)) is { } list) { await Task.Delay(1500); await _main.Recovery.ShowListAsync(list[16..], e.Args.Contains("--snapshot-many") ? RecoveryViewModel.ManyFiles(200_000) : null); if (e.Args.Contains("--snapshot-photo")) { await Task.Delay(1500); _main.Recovery.ShowPicture(); } }
                        if (p == "recovery" && e.Args.Contains("--snapshot-running")) { _main.Recovery.ShowRunning(); await Task.Delay(400); }
                        if (p == "benchmark" && e.Args.Contains("--snapshot-example")) _main.Benchmark.ShowExample();
                        if (p == "latency" && e.Args.Contains("--snapshot-example")) { await Task.Delay(1000); _main.Latency.ShowExample(); }
                        if (p == "disks" && e.Args.Contains("--snapshot-busy")) { await Task.Delay(4000); await _main.Disks.FindBusyAsync(); await Task.Delay(300); }
                        if (p == "disks" && e.Args.Contains("--snapshot-example")) { await Task.Delay(6000); _main.Disks.ShowExample(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-drive=", StringComparison.Ordinal))?[17..]); }
                        if (p == "dpc" && e.Args.Contains("--snapshot-example")) _main.DriverDelay.ShowExample(e.Args.Contains("--snapshot-elsewhere"));
                        if (p == "dpc" && e.Args.Contains("--snapshot-measure")) 
                        {
                            // Once to the end with two moments pointed out, then a second time for a picture while it runs.
                            var measuring = _main.DriverDelay.MeasureAsync(TimeSpan.FromSeconds(25));
                            foreach (int _ in Enumerable.Range(0, 2)) { await Task.Delay(8000); _main.AddMarker(); }
                            await measuring;
                            if (e.Args.Contains("--snapshot-running")) { _ = _main.DriverDelay.MeasureAsync(TimeSpan.FromSeconds(60)); await Task.Delay(9000); _main.AddMarker(); }
                        }
                        if (p == "diskspeed" && e.Args.Contains("--snapshot-long")) { await Task.Delay(2500); _main.DiskSpeed.ShowLong(); }
                        if (p == "diskspeed" && e.Args.Contains("--snapshot-example")) { await Task.Delay(2500); _main.DiskSpeed.ShowExample(); }
                    if (p == "diskspeed" && e.Args.Contains("--snapshot-stick")) { await Task.Delay(2500); _main.DiskSpeed.ShowStick(e.Args.Contains("--snapshot-seen")); }
                        // "--snapshot-recover=<image>|<folder>": searches the image of a volume and saves everything.
                        if (p == "recovery" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-recover=", StringComparison.Ordinal))?[19..].Split('|') is { Length: 2 } recover)
                        {
                            await _main.Recovery.ScanAsync(recover[0]);
                            // "--snapshot-deeper": and then the thorough search, as the page offers it.
                            if (e.Args.Contains("--snapshot-deeper")) await _main.Recovery.ScanAsync(thorough: true);
                            _main.Recovery.SelectAll();
                            await _main.Recovery.SaveAsync(recover[1]);
                            if (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-folder=", StringComparison.Ordinal)) is { } inner) await _main.Recovery.ShowAsync(inner[18..]);
                            // "--snapshot-days": the finds by day; "--snapshot-days=2026-07-18": that day opened.
                            if (e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-days", StringComparison.Ordinal)) is { } day)
                            {
                                _main.Recovery.Order = _main.Recovery.OrderChoices.ToList().FindIndex(o => o.Key == "days");
                                if (day.Length > 16) await _main.Recovery.ShowAsync(day[16..]);
                            }
                            await Task.Delay(1500);
                        }
                        // "--snapshot-diskspeed=E:": a real measurement, reading only.
                        if (p == "diskspeed" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-diskspeed=", StringComparison.Ordinal))?[21..] is { } speedDrive)
                        {
                            await Task.Delay(3000);
                            _main.DiskSpeed.Choose(speedDrive);
                            _main.DiskSpeed.WithWrite = false;
                            await _main.DiskSpeed.StartAsync();
                        }
                        // "--snapshot-plays": the page with every kind of result a recording can have. Needs "--demo", so that there is a list.
                        if (p == "sessions" && e.Args.Contains("--snapshot-plays"))
                        {
                            await Task.Delay(2500);
                            string plays = Directory.CreateDirectory(Path.Combine(snapshotDir, "plays")).FullName;
                            foreach (var (name, play) in ViewModels.PlayExamples.All())
                            {
                                _main.Sessions.Put(play);
                                await Task.Delay(350);
                                Services.Snapshot.Render(window, Path.Combine(plays, name + ".png"));
                                var card = Parts<Views.AnswerView>(window).First(x => x.IsVisible);
                                double top = card.TranslatePoint(default, window).Y, bottom = top + card.ActualHeight, high = ((FrameworkElement)window.Content).ActualHeight;
                                File.AppendAllLines(Path.Combine(snapshotDir, "plays.txt"), [$"{name}|{top:0},{bottom:0},{high:0}|{string.Join(" ;; ", Infrastructure.CutText.Find(card))}"]);
                                if (bottom > high)
                                {
                                    card.BringIntoView();
                                    await Task.Delay(200);
                                    Services.Snapshot.Render(window, Path.Combine(plays, name + "+seen.png"));
                                }
                            }
                        }
                        // "--snapshot-crash=off-load": one of them, for the website.
                        if (p == "crashes" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-crash=", StringComparison.Ordinal))?[17..] is { } oneCrash)
                        {
                            await Task.Delay(1500);
                            for (int i = 0; i < 120 && _main.Crashes.Busy; i++) await Task.Delay(500);
                            _main.Crashes.Put(ViewModels.CrashExamples.All().First(c => c.Name == oneCrash).Case);
                        }
                        // "--snapshot-verdicts": every end of a stability check.
                        if (p == "stress" && e.Args.Contains("--snapshot-verdicts"))
                        {
                            string verdicts = Directory.CreateDirectory(Path.Combine(snapshotDir, "verdicts")).FullName;
                            foreach (var (name, end) in ViewModels.StabilityExamples.All(_main.Stress.Profiles))
                            {
                                _main.Stress.ShowExample(end);
                                await Task.Delay(200);
                                Services.Snapshot.Render(window, Path.Combine(verdicts, name + ".png"));
                                File.AppendAllLines(Path.Combine(snapshotDir, "verdicts.txt"), [$"{name}|{string.Join(" ;; ", Infrastructure.CutText.Find((FrameworkElement)window.Content))}"]);
                            }
                        }
                        // "--snapshot-crashes": the page with every kind of answer, for made-up PCs.
                        if (p == "crashes" && e.Args.Contains("--snapshot-crashes"))
                        {
                            await Task.Delay(1500);
                            for (int i = 0; i < 120 && _main.Crashes.Busy; i++) await Task.Delay(500);
                            string crashes = Directory.CreateDirectory(Path.Combine(snapshotDir, "crashes")).FullName;
                            foreach (var (name, made) in ViewModels.CrashExamples.All())
                            {
                                Volt.Windows.Inventory.DriveEncryption.Assumed = name is "blue-cpu" or "blue-hardware-unknown" ? true : null; // the word about the BitLocker key
                                _main.Crashes.Put(made);
                                await Task.Delay(200);
                                Services.Snapshot.Render(window, Path.Combine(crashes, name + ".png"));
                                var card = Parts<Views.AnswerView>(window).First(x => x.IsVisible);
                                double top = card.TranslatePoint(default, window).Y, high = ((FrameworkElement)window.Content).ActualHeight;
                                File.AppendAllLines(Path.Combine(snapshotDir, "crashes.txt"), [$"{name}|{top:0},{top + card.ActualHeight:0},{high:0}|{string.Join(" ;; ", Infrastructure.CutText.Find(card))}"]);
                                if (name is "blue-gpu" or "blue-memory" or "app-gpu")
                                {
                                    _main.Crashes.Result!.MoreOpen = true;
                                    await Task.Delay(200);
                                    Services.Snapshot.Render(window, Path.Combine(crashes, name + "+more.png"));
                                    _main.Crashes.Result!.MoreOpen = false;
                                    _main.Crashes.PlanOpen = true;
                                    await Task.Delay(300);
                                    Services.Snapshot.Render(window, Path.Combine(crashes, name + "+plan.png"));
                                    _main.Crashes.PlanOpen = false;
                                }
                            }
                        }
                        // "--snapshot-marks": the charts of a recording with 1, 5, 26 and 200 markers. Needs "--demo", so that there is a list.
                        if (p == "sessions" && e.Args.Contains("--snapshot-marks"))
                        {
                            await Task.Delay(2500);
                            foreach (int count in new[] { 1, 5, 26, 200 })
                                foreach (bool charts in new[] { false, true })
                                {
                                    _main.Sessions.Put(ViewModels.PlayExamples.Marked(count));
                                    if (charts) _main.Sessions.DetailTab = ViewModels.SessionsViewModel.ChartsTab;
                                    await Task.Delay(500);
                                    var chart = Parts<Controls.ChartView>(window).First(x => x.IsVisible && x.ActualWidth > 0);
                                    chart.BringIntoView();
                                    await Task.Delay(300);
                                    Services.Snapshot.Render(window, Path.Combine(snapshotDir, $"marks-{count}{(charts ? "-charts" : "")}.png"));
                                    if (count != 26 || charts) continue;
                                    chart.CursorX = _main.Sessions.Bands[8].From; // as if somebody pointed at it
                                    await Task.Delay(200);
                                    Services.Snapshot.Render(window, Path.Combine(snapshotDir, "marks-26-pointed.png"));
                                    chart.CursorX = double.NaN;
                                }
                        }
                        // "--snapshot-tab=<n>": tab of the opened recording.
                        if (p == "sessions" && int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-tab=", StringComparison.Ordinal))?[15..], out int tab))
                        {
                            await Task.Delay(2500);
                            _main.Sessions.DetailTab = tab;
                        }
                        // "--snapshot-card=nvidia|amd": the graphics card page of a made-up PC.
                        if (p == "overclock" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-card=", StringComparison.Ordinal))?[16..] is { } madeUp) { await Task.Delay(1500); _main.Overclock.ShowExample(madeUp); }
                        // "--snapshot-tune=<ms per step>": graphics card tab with a simulated tuning run.
                        if (p == "overclock" && int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-tune=", StringComparison.Ordinal))?[16..], out int stepMs))
                        {
                            await Task.Delay(3000);
                            _ = _main.Overclock.Tune.SimulateAsync(TimeSpan.FromMilliseconds(stepMs));
                        }
                        // "--snapshot-map=<folder>": show the disk map of that folder with its first branch open; "--snapshot-select=<name>": closed, with this line selected.
                        if (p == "space" && e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-map=", StringComparison.Ordinal))?[15..] is { } mapRoot)
                        {
                            _main.Space.Tab = SpaceViewModel.MapTab;
                            _main.Space.Map.Root = mapRoot;
                            await _main.Space.Map.ScanAsync();
                            if (int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-mode=", StringComparison.Ordinal))?[16..], out int mapMode)) _main.Space.Map.Mode = mapMode;
                            string? wanted = e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-select=", StringComparison.Ordinal))?[18..];
                            foreach (int _ in Enumerable.Range(0, wanted is null ? 3 : 0))
                                if (_main.Space.Map.Rows.LastOrDefault(r => r.Expanded) is var open && _main.Space.Map.Rows.FirstOrDefault(r => r.CanExpand && !r.Expanded && r.Depth > (open?.Depth ?? -1)) is { } row)
                                    _main.Space.Map.Toggle(row);
                            _main.Space.Map.Selected = _main.Space.Map.Rows.FirstOrDefault(r => wanted is null ? r.Expanded && r.Depth == 1 : r.Name == wanted);
                        }
                        // "--snapshot-noaccess": the made-up PC as somebody without administrator rights sees it.
                        if (p == "sensors" && e.Args.Contains("--snapshot-example")) { _main.Sensors.ShowExample(access: !e.Args.Contains("--snapshot-noaccess")); if (e.Args.Contains("--snapshot-noaccess")) _main.Sensors.KindIndex = 1; }
                        // "--snapshot-heatby": a task that hangs in the background, and who it is.
                        if (p == "overview" && e.Args.Contains("--snapshot-heatby"))
                        {
                            Volt.Core.Analysis.BusyProgram hanging = new("updater.exe", 6.3, 1, 1, 0);
                            Volt.Core.Analysis.HeatReport warm = new(81, 44, 9, 1, 30) { CpuLimit = 95 };
                            Volt.Core.Analysis.HeatWork work = new(9, [hanging], [], [], 5);
                            _main.Trouble.ShowHeat(warm, work, Volt.Core.Analysis.HeatCause.Of(warm, work), Volt.Desktop.Infrastructure.Loc.F("trouble.slow.path", @"C:\Program Files\Example\updater.exe"));
                        }
                        if (p == "overview" && e.Args.Contains("--snapshot-limit")) _main.Trouble.ShowHeat(new(89, 78, 95, 40, 12) { CpuLimit = 90 });
                        if (p == "settings" && e.Args.Contains("--snapshot-example")) _main.Settings.ShowExample();
                        if (p == "system") for (int i = 0; i < 80 && (_main.SystemPage.Loading || _main.SystemPage.Judging); i++) await Task.Delay(500);
                        // "--snapshot-section=<key>": a part of the made-up PC instead of its summary.
                        if (p == "drivers" && e.Args.Contains("--snapshot-example")) { await Task.Delay(500); while (_main.Drivers.Loading) await Task.Delay(200); _main.Drivers.ShowExample(); }
                        if (p == "system" && e.Args.Contains("--snapshot-example")) _main.SystemPage.ShowExample(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-section=", StringComparison.Ordinal))?[19..]);
                        // "--snapshot-findings": a made-up PC with ten findings on Home and in the list of checks; with "--snapshot-noaccess" without administrator rights.
                        if (p is "health" or "overview" && e.Args.Contains("--snapshot-findings"))
                        {
                            await _main.Overview.CheckAttentionAsync();
                            _services.Findings.Show(new(HealthViewModel.Example(elevated: !e.Args.Contains("--snapshot-noaccess")), DateTime.UtcNow, true));
                        }
                        // "--snapshot-buttons": presses the button of every finding there can be; what it has opened goes into buttons.txt.
                        if (p == "health" && e.Args.Contains("--snapshot-buttons")) { await PressAllAsync(window, _main, _services, Path.Combine(snapshotDir, "buttons.txt")); return; }
                        if (p == "health") for (int i = 0; i < 80 && (_main.Health.Busy || _main.Health.Rows.Count == 0); i++) await Task.Delay(500); // a picture of "Checking…" shows nothing
                        // "--snapshot-expand": open what is folded and fold what is open; "--snapshot-scroll=<px>": look further down.
                        if (e.Args.Contains("--snapshot-expand")) { await Task.Delay(800); foreach (var x in Parts<System.Windows.Controls.Expander>(window).ToList()) x.IsExpanded = !x.IsExpanded; }
                        if (int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-scroll=", StringComparison.Ordinal))?[18..], out int down)) { await Task.Delay(600); foreach (var x in Parts<System.Windows.Controls.ScrollViewer>(window).ToList()) x.ScrollToVerticalOffset(down); }
                        await Task.Delay(int.TryParse(e.Args.FirstOrDefault(a => a.StartsWith("--snapshot-wait=", StringComparison.Ordinal))?[16..], out int wait) ? wait : 5000);
                        // "--snapshot-update": finds and really installs the newest release, to test the whole way from the button.
                        if (p == "overview" && e.Args.Contains("--snapshot-revert")) { _main.Update.RevertNow(); return; }
                        bool update = p == "overview" && e.Args.Contains("--snapshot-update");
                        if (update) await _main.Update.CheckAsync(quiet: false);
                        // "--snapshot-wheel": turns the wheel over the list of found files, as Windows would do it, and notes what has moved.
                        if (p == "recovery" && e.Args.Contains("--snapshot-wheel"))
                        {
                            var page = Parts<System.Windows.Controls.ScrollViewer>(window).First(x => x.Name == "Page");
                            var files = Parts<System.Windows.Controls.ScrollViewer>(Parts<System.Windows.Controls.ListBox>(window).First(x => x.Name == "List")).First();
                            async Task<string> Turn(string what, int delta)
                            {
                                var over = Parts<System.Windows.Controls.ListBoxItem>(files).First();
                                (double inFiles, double onPage) = (files.VerticalOffset, page.VerticalOffset);
                                foreach (var kind in new[] { UIElement.PreviewMouseWheelEvent, UIElement.MouseWheelEvent })
                                {
                                    var turn = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = kind };
                                    over.RaiseEvent(turn);
                                    if (turn.Handled) break;
                                }
                                await Task.Delay(300);
                                return $"{what}: list {Math.Sign(files.VerticalOffset - inFiles)}, page {Math.Sign(page.VerticalOffset - onPage)}";
                            }
                            var said = new List<string> { await Turn("down at the top", -120), await Turn("up again", 120) };
                            files.ScrollToEnd();
                            await Task.Delay(300);
                            said.Add(await Turn("down at the end", -120));
                            files.ScrollToTop();
                            await Task.Delay(300);
                            said.Add(await Turn("up at the top", 120));
                            File.WriteAllLines(Path.Combine(snapshotDir, "wheel.txt"), said);
                        }
                        // "--snapshot-fit": words that do not fit go into fit.txt.
                        if (e.Args.Contains("--snapshot-fit")) File.AppendAllLines(Path.Combine(snapshotDir, "fit.txt"), Infrastructure.CutText.Find(window).Concat(Infrastructure.CutText.Below(window)).Append($"texts {Infrastructure.CutText.Count(window)}").Select(line => $"{p}: {line}"));
                        Services.Snapshot.Render(window, Path.Combine(snapshotDir, p + ".png"));
                        // "--snapshot-picture": what "Copy as picture" would put on the clipboard.
                        if (e.Args.Contains("--snapshot-picture") && (p == "sessions" ? _main.Sessions.Picture() : p == "compare" ? _main.Compare.Picture() : null) is { } picture)
                            Controls.ResultPicture.Save(picture, Path.Combine(snapshotDir, p + "-picture.png"));
                        if (update)
                        {
                            await _main.Update.InstallAsync();
                            File.WriteAllText(Path.Combine(snapshotDir, "update.txt"), _main.Update.Status);
                        }
                    }
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(snapshotDir, "error.txt"), ex.ToString()); }
                finally { window.ExitRequested = true; window.Close(); }
            });
            return;
        }
        if (!minimized) window.Show();
        // Without a handle nobody receives the keys that work everywhere: started into the tray, Volt did not answer to them until its window was opened once.
        else new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        _main.Tray = new TrayService(_services,
            open: () => { window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); },
            toggleRecording: _main.ToggleRecording,
            addMarker: () => _main.AddMarker(),
            saveLast: () => _ = _main.SaveLastAsync(5),
            exit: () => { window.ExitRequested = true; window.Close(); },
            show: w => { window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); _main.ShowWarning(w); });
        if (_showSignal is { } signal)
        {
            // Wait for "show" requests from later starts on a background thread.
            var listener = new System.Threading.Thread(() =>
            {
                while (signal.WaitOne())
                    Dispatcher.BeginInvoke(() => { window.Show(); if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal; window.Activate(); });
            }) { IsBackground = true, Name = "Volt single instance" };
            listener.Start();
        }
        if (_elevationDeclined) _main.ShowBanner(Loc.T("admin.declined"), false, Loc.T("admin.declined.never"), () => _main.Settings.AlwaysAdmin = false);
        _main.StartedInTray = minimized;
        var sensors = _main.StartSensorsAsync();
        // "--report=<file>" writes the PC report after sensors start and exits (for scripts and support).
        if (e.Args.FirstOrDefault(a => a.StartsWith("--report=", StringComparison.Ordinal)) is { } reportArg)
        {
            string path = System.IO.Path.GetFullPath(reportArg["--report=".Length..].Trim('"'));
            _ = Dispatcher.InvokeAsync(async () =>
            {
                await sensors;
                await Task.Delay(2000);
                try { await System.IO.File.WriteAllTextAsync(path, await Services.PcReport.BuildAsync(_main), new System.Text.UTF8Encoding(false)); }
                finally { window.ExitRequested = true; window.Close(); }
            });
        }

        // "--demo" loads the demo sessions on start (used for screenshots and first-time exploration).
        if (e.Args.Contains("--demo")) _ = _main.Settings.LoadDemoAsync();
        if (e.Args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.Ordinal)) is { } page)
        {
            if (_main.FindPage(page[7..]) is { } target) _main.Navigate(target);
        }
    }

    private RunLog? _runLog;
    private string _endReason = "closed";
    private static string _dataDirectory = AppSettings.DefaultDirectory;

    private static void LogError(object error)
    {
        try
        {
            string log = Path.Combine(_dataDirectory, "error.log");
            Directory.CreateDirectory(_dataDirectory);
            // The same error again and again must not fill the drive.
            if (File.Exists(log) && new FileInfo(log).Length > 512 << 10) File.Delete(log);
            File.AppendAllText(log, $"{DateTime.UtcNow:O} {AppServices.AppVersion} {error}\n\n");
        }
        catch (Exception) { /* nothing else to do */ }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (!_ready && _main is null) { FailStart(e.Exception, Environment.GetCommandLineArgs()); return; }
        LogError(e.Exception);
        _main?.ShowBanner(Loc.F("app.error", e.Exception.Message), error: true);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _main?.Tray?.Dispose();
        _main?.Shutdown();
        _services?.Dispose();
        _runLog?.End(_endReason);
        base.OnExit(e);
    }
}
