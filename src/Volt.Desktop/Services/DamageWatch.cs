using Volt.Storage;

namespace Volt.Desktop.Services;

/// <summary>
/// Damaged recordings show up wherever something is read or written first. Only the background recording told of them, so with that one
/// off every start and every recording failed again, and the file was never set aside.
/// </summary>
/// <param name="checkAtNextStart">See <see cref="VoltDatabase.CheckAtNextStart"/>.</param>
internal sealed class DamageWatch(Action checkAtNextStart)
{
    private int _found;
    public bool Found => _found != 0;

    /// <summary>True for the first error that means damage; from any thread.</summary>
    public bool Notice(Exception error)
    {
        if (!VoltDatabase.IsDamage(error) || Interlocked.Exchange(ref _found, 1) != 0) return false;
        checkAtNextStart();
        return true;
    }
}
