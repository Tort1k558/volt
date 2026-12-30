using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>A hard disk that sleeps takes ten seconds and more to answer. "My PC" shows everything else meanwhile.</summary>
public class LateDrivesTests
{
    private static HealthItem Drive(string key, HealthLevel level) => new("storage", key, level, "Drive", "PCIe 3.0 ×4", "PCIe 4.0 ×4") { Subject = "disk:0" };
    private static readonly HealthItem Ram = new("memory", "ram.dual", HealthLevel.Ok, "2");

    private static List<InfoSection> Sections()
    {
        var summary = new InfoSection("Summary", "", "summary");
        summary.Link("ram", "Memory", "16 GB", "ram");
        summary.Link("storage", "Disk", "Drive", "disk:0");
        InfoSection ram = new("Memory", "", "ram"), storage = new("Storage", "", "storage");
        ram.Add("Total", "16 GB");
        storage.Add("Drive", "1 TB");
        return [summary, ram, storage];
    }

    /// <summary>The page itself, on a thread with a message loop like the one of the window.</summary>
    private static void OnPage(Func<SystemViewModel, Task> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            async void Run()
            {
                // The sensors have not started, and that is all the page asks its window about here.
                try { await test(new SystemViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)))); }
                catch (Exception e) { error = e; }
                finally { frame.Continue = false; }
            }
            Run();
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The page waits for the drives.");
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 1000 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private static IReadOnlyList<PartNote> NotesOf(SystemViewModel page, string part) => page.Cards.Single(c => c.Row.Part == part).Notes;

    [Fact]
    public void Everything_else_is_there_before_the_drives_answer() => OnPage(async page =>
    {
        var drives = new TaskCompletionSource<List<HealthItem>>();
        page.Source = () => (Sections(), [() => Task.FromResult<List<HealthItem>>([Ram]), () => drives.Task]);
        await page.LoadAsync();
        Assert.False(page.Loading);
        await Until(() => NotesOf(page, "ram").Count == 1);
        Assert.Empty(NotesOf(page, "disk:0")); // not "fine" before it has answered
        Assert.True(page.Judging);
        Assert.False(page.BriefCommand.CanExecute(null));

        // The user has gone on to another section: the answer neither moves the choice nor builds the page anew.
        page.Selected = page.VisibleSections.Single(s => s.Key == "storage");
        var (chosen, groups) = (page.Selected, page.Groups);
        int moved = 0;
        page.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(page.Selected) or nameof(page.VisibleSections)) moved++; };
        // The list of programs may arrive in the meantime and is no part of this.
        await Until(() => !page.ReadingSoftware);
        (moved, groups) = (0, page.Groups);
        drives.SetResult([Drive("link.slow", HealthLevel.Info)]);
        await Until(() => !page.Judging);
        Assert.Equal("link.slow", Assert.Single(page.Findings).Item.Key);
        Assert.Same(chosen, page.Selected);
        Assert.Same(groups, page.Groups);
        Assert.Equal(0, moved);
        Assert.True(page.BriefCommand.CanExecute(null) || page.Cards.Count == 0);
        page.Selected = page.VisibleSections.Single(s => s.Key == "summary");
        Assert.Single(NotesOf(page, "disk:0"));
    });

    [Fact]
    public void Cards_stay_and_only_get_their_notes() => OnPage(async page =>
    {
        var drives = new TaskCompletionSource<List<HealthItem>>();
        page.Source = () => (Sections(), [() => drives.Task]);
        await page.LoadAsync();
        await Until(() => !page.ReadingSoftware);
        var card = page.Cards.Single(c => c.Row.Part == "disk:0");
        drives.SetResult([Drive("disk.good", HealthLevel.Ok)]);
        await Until(() => !page.Judging);
        Assert.Same(card, page.Cards.Single(c => c.Row.Part == "disk:0"));
        Assert.Single(card.Notes);
    });

    [Fact]
    public void An_answer_from_before_the_refresh_is_dropped() => OnPage(async page =>
    {
        TaskCompletionSource<List<HealthItem>> first = new(), second = new();
        page.Source = () => (Sections(), [() => first.Task]);
        await page.LoadAsync();
        page.Source = () => (Sections(), [() => second.Task]);
        await page.LoadAsync();
        first.SetResult([Drive("disk.failing", HealthLevel.Problem)]);
        await Task.Delay(100);
        Assert.Empty(NotesOf(page, "disk:0"));
        Assert.True(page.Judging);
        second.SetResult([Drive("disk.good", HealthLevel.Ok)]);
        await Until(() => !page.Judging);
        Assert.Equal(HealthLevel.Ok, Assert.Single(NotesOf(page, "disk:0")).Level);
    });

    [Fact]
    public void A_drive_that_fails_to_answer_leaves_the_page_alone() => OnPage(async page =>
    {
        page.Source = () => (Sections(), [() => Task.FromException<List<HealthItem>>(new IOException()), () => Task.FromResult<List<HealthItem>>([Ram])]);
        await page.LoadAsync();
        await Until(() => !page.Judging);
        Assert.Single(NotesOf(page, "ram"));
        Assert.Empty(NotesOf(page, "disk:0"));
    });

    [Fact]
    public async Task Drives_are_not_asked_again_while_they_wake_up()
    {
        using var awake = new ManualResetEventSlim();
        int asked = 0;
        var page = new SystemViewModel((MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel)))
        {
            ReadDrives = () => { Interlocked.Increment(ref asked); awake.Wait(); return []; },
        };
        var first = page.AskDrives();
        Assert.Same(first, page.AskDrives());
        awake.Set();
        await first.WaitAsync(TimeSpan.FromSeconds(30));
        await page.AskDrives().WaitAsync(TimeSpan.FromSeconds(30)); // afterwards they are asked anew
        Assert.Equal(2, asked);
    }
}
