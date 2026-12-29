using System.Windows.Threading;

namespace Volt.Desktop.Services;

/// <summary>
/// Gives memory back when Volt has nothing to do. .NET keeps what it once needed as long as the PC has plenty: after a few games, or
/// after the window had been open, Volt sat in the tray with 130 MB instead of 50. A game may want them. On processors with a large
/// cache it even lets a hundred megabytes of rubbish pile up in the tray, for less than five of real data; so this is done again and again.
/// </summary>
internal sealed class TrayRest
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(20), Again = TimeSpan.FromMinutes(5);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = Soon };

    /// <param name="idle">No window, no recording, no game: tidying up stops the program for a moment.</param>
    public TrayRest(Func<bool> idle) => _timer.Tick += (_, _) =>
    {
        _timer.Interval = Again; // also when it is not quiet now: nobody tells when a game has ended
        if (idle()) _ = Task.Run(Tidy);
    };

    /// <summary>Something has just ended. Tidies up a little later, when it has really become quiet.</summary>
    public void Later()
    {
        _timer.Stop();
        _timer.Interval = Soon;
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
