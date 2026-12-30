using System.Windows.Threading;
using Volt.Core.Sampling;
using Volt.Core.Testing;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Storage;
using Volt.Windows.Frames;
using Volt.Windows.Sources;

namespace Volt.Tests;

public class CompareTimesTests
{
    /// <summary>Found in a review: whoever typed new times and copied the picture at once got the new stretch drawn under the old numbers.</summary>
    [Fact]
    public void Times_typed_without_comparing_do_not_change_what_is_copied()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            async void Run()
            {
                try { await Test(); }
                catch (Exception e) { error = e; }
                finally { frame.Continue = false; }
            }
            Run();
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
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
        long Add(int day)
        {
            long id = db.ImportSession(DemoData.Create(hot: true, durationSeconds: 60, seed: day, startUtc: new DateTime(2026, 5, day, 0, 0, 0, DateTimeKind.Utc)));
            db.AppendPresentFrames(id, Enumerable.Range(0, 3000).Select(i => new VoltDatabase.PresentRow(i * 16.0, 16, 9, 20, 5)).ToList());
            db.SetFramesApp(id, "game");
            return id;
        }
        var (a, b) = (Add(1), Add(2));
        var page = main.Compare;
        page.OnSessionsChanged();
        page.Select(a, b);
        for (int i = 0; i < 1000 && !page.HasFrames; i++) await Task.Delay(10);
        var before = page.Picture()!;
        string saved = page.BuildHtml(), end = page.ToB;
        Assert.NotEmpty(before.Rows[1].FrameMs);

        page.ToB = "0:05";
        var after = page.Picture()!;
        Assert.Equal(before.Rows[1].Values, after.Rows[1].Values);
        Assert.Equal(before.Rows[1].FrameMs.Count, after.Rows[1].FrameMs.Count);
        Assert.Equal(saved, page.BuildHtml());

        // After "Compare" everything is about the new times.
        page.CompareCommand.Execute(null);
        for (int i = 0; i < 1000 && page.Picture()!.Rows[1].FrameMs.Count == before.Rows[1].FrameMs.Count; i++) await Task.Delay(10);
        Assert.True(page.Picture()!.Rows[1].FrameMs.Count < before.Rows[1].FrameMs.Count);
        Assert.NotEqual(end, page.ToB);
        Assert.NotEqual(saved, page.BuildHtml());
        main.Shutdown();
    }
}
