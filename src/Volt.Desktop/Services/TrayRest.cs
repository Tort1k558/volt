using System.Windows.Threading;

namespace Volt.Desktop.Services;

/// <summary>
/// Gives memory back when Volt has nothing to do. .NET keeps what it once needed as long as the PC has plenty: after a few games, or
/// after the window had been open, Volt sat in the tray with 130 MB instead of 50. A game may want them.
/// </summary>
internal sealed class TrayRest
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };

    /// <param name="idle">No window, no recording, no game: tidying up stops the program for a moment.</param>
    public TrayRest(Func<bool> idle) => _timer.Tick += (_, _) =>
    {
        _timer.Stop();
        if (idle()) _ = Task.Run(Tidy);
    };

    /// <summary>Something has just ended. Tidies up a little later, when it has really become quiet.</summary>
    public void Later()
    {
        _timer.Stop();
        _timer.Start();
    }

    internal static void Tidy()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        // Windows and database connections are released by finalizers; what they held goes in a second round.
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
