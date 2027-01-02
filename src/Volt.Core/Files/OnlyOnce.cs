using System.Security.Cryptography;
using System.Text;

namespace Volt.Core.Files;

/// <summary>
/// Something only one Volt on this PC may do at a time, whoever started it. Two people can be signed in at once, each with a Volt of their
/// own. Windows forgets the mark when the program ends, however it ends.
/// </summary>
public sealed class OnlyOnce : IDisposable
{
    private readonly List<Mutex> _marks = [];
    private OnlyOnce() { }

    /// <summary>Null when another Volt is at one of these already.</summary>
    /// <param name="what">Names or paths; upper and lower case are the same.</param>
    public static OnlyOnce? Take(params string[] what)
    {
        var mine = new OnlyOnce();
        foreach (string w in what.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var mark = new Mutex(false, NameOf(w), out bool isNew);
                mine._marks.Add(mark);
                if (isNew) continue;
            }
            catch (UnauthorizedAccessException) { /* there is one, and it belongs to somebody else */ }
            catch (WaitHandleCannotBeOpenedException) { }
            mine.Dispose();
            return null;
        }
        return mine;
    }

    /// <summary>A path may hold a name, and every program can read these marks.</summary>
    private static string NameOf(string what) => @"Global\Volt-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(what.ToUpperInvariant())))[..24];

    public void Dispose()
    {
        foreach (var m in _marks) m.Dispose();
        _marks.Clear();
    }
}
