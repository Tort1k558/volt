using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.Services;

/// <summary>Something the user is told although Volt is not in front.</summary>
/// <param name="Key">The same for the same matter: "cpu", "fan:lhm/…", "event:disk-hard:model". The part before the first colon is its kind.</param>
/// <param name="Subject">Which one, for example the name of the drive; "" when there is only one.</param>
public sealed record Warning(string Key, string Text, string Subject = "")
{
    public string Name => NameOf(Key, Subject);

    /// <summary>What it is about, for the menu and the settings.</summary>
    internal static string NameOf(string key, string subject)
    {
        string kind = key.Split(':')[0];
        string name = kind != "event" ? Loc.T("warn." + kind) : key.StartsWith("event:winlog.", StringComparison.Ordinal) && !key.StartsWith("event:winlog.disk", StringComparison.Ordinal) ? Loc.T(key.Split(':')[1] + ".title") : Loc.T("warn.event");
        return subject.Length > 0 ? $"{name}: {subject}" : name;
    }

    /// <summary>The page with the answer to it, by its name in <c>MainViewModel.FindPage</c>.</summary>
    internal static string PageOf(string key) => key.Split(':') switch
    {
        ["cpu" or "gpu" or "fan" or "custom", ..] => "sensors",
        ["disk", ..] => "disks",
        ["space", ..] => "space",
        ["event", "disk-hard" or "winlog.disk-error", ..] => "health",
        _ => "crashes", // hardware errors, resets of the graphics driver, and which programs took the memory
    };
}
