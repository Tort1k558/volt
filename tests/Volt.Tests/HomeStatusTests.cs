using System.Windows.Threading;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Frames;
using Volt.Windows.Inventory;
using Volt.Windows.Sources;

namespace Volt.Tests;

/// <summary>What Home says about the PC, on the page itself: "no problems" only when everything was looked at.</summary>
public class HomeStatusTests
{
    [Fact]
    public void Home_says_what_was_not_checked_and_shows_the_worst_first() => InWindow(Test);

    /// <summary>It was said twice, in a button and below it. What can be turned on comes first, beside its link.</summary>
    [Fact]
    public void What_was_not_checked_is_one_sentence()
    {
        Assert.Equal(".", OverviewViewModel.MoreOf(named: true, ""));
        Assert.Equal(", drives, print.", OverviewViewModel.MoreOf(named: true, "drives, print"));
        Assert.Equal(". " + Loc.F("home.notChecked", "drives"), OverviewViewModel.MoreOf(named: false, "drives"));
        Assert.Equal(".", OverviewViewModel.MoreOf(named: false, ""));
    }

    [Theory]
    [InlineData(1280, false, false, true)]
    [InlineData(1028, false, false, true)]
    [InlineData(900, false, false, true)]
    [InlineData(584, true, false, true)]
    [InlineData(584, true, true, false)] // the time and the marker need the room
    [InlineData(1028, false, true, true)]
    [InlineData(900, false, true, false)]
    public void The_overlay_and_the_panel_have_words_where_they_fit(double width, bool compact, bool recording, bool words) => Assert.Equal(words, Volt.Desktop.MainWindow.WordsFit(width, compact, recording));

    /// <summary>On a thread with a message loop, like the one of the window.</summary>
    internal static void InWindow(Func<Task> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            async void Run()
            {
                try { await test(); }
                catch (Exception e) { error = e; }
                finally { frame.Continue = false; }
            }
            Run();
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(120)));
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    private static async Task Test()
    {
        using var dir = new TempDir();
        var db = VoltDatabase.Open(dir.Path); // closed by the services
        var capture = new PresentMonCapture { Find = () => null };
        var settings = new AppSettings { DataDirectory = dir.Path, AutoRecordIntroduced = true, AutoRecordGames = false, BackgroundRecording = false, CheckUpdates = false };
        using var services = new AppServices(settings, db, new SensorHub([]), new LhmSource(), capture, new FrameSource(capture));
        var main = new MainViewModel(services);
        var home = main.Overview;
        static HealthFindings.Result Of(params HealthItem[] items) => new(items, DateTime.UtcNow, true);
        Assert.Equal(Loc.T("home.checking"), home.StatusTitle);

        home.Show(Of(new HealthItem("crashes", "crash.none", HealthLevel.Ok)));
        Assert.Equal((Loc.T("home.fine"), ""), (home.StatusTitle, home.Unchecked));
        Assert.Equal(home.Unchecked, home.UncheckedAlone);

        home.Show(Of([.. HealthOrder.Finish([new("storage", "disk.noCounters", HealthLevel.NotChecked, "SSD"), new("temperature", "temp.unavailable", HealthLevel.NotChecked), new("system", "late", HealthLevel.NotChecked, HealthCheck.Named("print"))], elevated: false)]));
        Assert.Equal(Loc.T("home.partly"), home.StatusTitle);
        foreach (string check in new[] { "drives", "cpuheat", "print" }) Assert.Contains(Loc.T("health.check." + check), home.Unchecked);

        home.Show(Of([.. HealthViewModel.Example(elevated: false)]));
        Assert.Equal(Loc.T("overview.attention.title"), home.StatusTitle);
        Assert.Equal(OverviewViewModel.MostShown, home.Attention.Count);
        Assert.Contains("HDD", home.Attention[0].Text);
        Assert.Same(main.Disks, home.Attention[0].Target);
        Assert.Contains("5", home.AllChecksText); // ten findings, five of them in the list only

        // One run for both pages; "Check again" really asks again, and Home learns of it.
        var first = await services.Findings.AskAsync(sensors: false);
        Assert.Same(first, await services.Findings.AskAsync(sensors: false));
        var (one, two) = (services.Findings.AskAsync(false, again: true), services.Findings.AskAsync(false, again: true));
        Assert.Same(one, two);
        Assert.NotSame(first, await one);
        Assert.NotEqual(OverviewViewModel.MostShown.ToString(System.Globalization.CultureInfo.InvariantCulture), home.AllChecksText);
        Assert.DoesNotContain(home.Attention, a => a.Text.Contains("Example", StringComparison.Ordinal));

        // Heat comes and goes on Home by itself, and no check is asked again for it.
        var before = services.Findings.Last!;
        services.Findings.Replace([new("temperature", "temp.cpuLimit", HealthLevel.Warning, "95")]);
        Assert.Contains(home.Attention, a => a.Text == Loc.F("health.temp.cpuLimit.title", "95"));
        Assert.Equal(before.AtUtc, services.Findings.Last!.AtUtc);
        services.Findings.Replace([]);
        Assert.DoesNotContain(home.Attention, a => a.Text.Contains("95 °C", StringComparison.Ordinal));
        Assert.Equal(before.AtUtc, services.Findings.Last!.AtUtc);
        main.Shutdown();
    }
}
