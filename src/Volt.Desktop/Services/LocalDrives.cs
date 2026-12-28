using System.Collections.ObjectModel;
using System.IO;

namespace Volt.Desktop.Services;

/// <summary>
/// The drives of this PC for the lists on the pages. A drive that is dying, or a network drive whose computer is switched off, may take
/// half a minute to say whether it is ready. So network drives are not asked at all, and the others one beside the other and never by
/// the window itself.
/// </summary>
internal static class LocalDrives
{
    /// <summary>A sleeping hard disk needs about ten seconds.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    /// <summary>The drive of Windows, for example "C:\\". It can be shown at once: without it nothing would run.</summary>
    public static string System { get; } = Path.GetPathRoot(Environment.SystemDirectory)!;

    public static Task<List<T>> ReadAsync<T>(bool removable, Func<DriveInfo, T> read) where T : class =>
        AskAsync(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed || removable && d.DriveType == DriveType.Removable), d => d.IsReady ? read(d) : null, Patience);

    /// <summary>Adds the other drives to a list that shows the drive of Windows already; what is chosen stays chosen.</summary>
    public static async Task FillAsync(ObservableCollection<string> list, bool removable, Func<string, string> name)
    {
        var all = await ReadAsync(removable, d => name(d.Name));
        for (int i = 0; i < all.Count; i++) if (!list.Contains(all[i])) list.Insert(Math.Min(i, list.Count), all[i]);
    }

    /// <summary>What the drives answer, in their order. Who does not answer in time or with an error is left out.</summary>
    internal static async Task<List<T>> AskAsync<TDrive, T>(IEnumerable<TDrive> drives, Func<TDrive, T?> read, TimeSpan patience) where T : class
    {
        var asked = drives.Select(d => Task.Factory.StartNew(() =>
        {
            try { return read(d); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToList();
        await Task.WhenAny(Task.WhenAll(asked), Task.Delay(patience));
        return asked.Where(t => t.IsCompletedSuccessfully && t.Result is not null).Select(t => t.Result!).ToList();
    }
}
