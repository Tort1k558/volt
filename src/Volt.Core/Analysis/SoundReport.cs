namespace Volt.Core.Analysis;

/// <param name="Virtual">Made by a program (Voicemeeter, a virtual cable): nothing can be heard from it directly.</param>
/// <param name="Level">Loudest value while listening, 0..1.</param>
public sealed record SoundOutput(string Id, string Name, bool IsDefault, bool Virtual, double Volume, bool Muted, double Level)
{
    public bool Bluetooth { get; init; }
    public bool Usb { get; init; }
    /// <summary>The speakers of a monitor or television, by HDMI or DisplayPort. Many monitors report some and have none.</summary>
    public bool Display { get; init; }
}

/// <summary>A program that has opened an output.</summary>
public sealed record SoundStream(string Program, string OutputId, double Volume, bool Muted, double Level);

public sealed record SoundState(bool ServiceRuns, IReadOnlyList<SoundOutput> Outputs, IReadOnlyList<SoundStream> Streams)
{
    /// <summary>Sound devices that Windows reports an error for, for example an amplifier that did not wake up after sleep.</summary>
    public IReadOnlyList<string> Broken { get; init; } = [];
    /// <summary>The program that listens to the microphone of a Bluetooth headset at this moment; "" when none does.</summary>
    public string HeadsetUser { get; init; } = "";
    /// <summary>Speakers and headphones that are there but switched off in Windows; its list does not even show them.</summary>
    public IReadOnlyList<string> SwitchedOff { get; init; } = [];
    /// <summary>Known to Windows, but nothing is plugged into the socket.</summary>
    public IReadOnlyList<string> Unplugged { get; init; } = [];
    /// <summary>A program has taken the default output for itself alone, and all others are silent.</summary>
    public bool Taken { get; init; }
}

/// <param name="Key">service, none, off, unplugged, muted, elsewhere, programMuted, exclusive, broken, handsfree, virtual, monitor, arrives or silent.</param>
public sealed record SoundVerdict(string Key, string Program = "", string Output = "", string Default = "")
{
    /// <summary>Outputs that are switched off in Windows; worth a word when the sound goes to a place where nobody hears it.</summary>
    public string SwitchedOff { get; init; } = "";
}

/// <summary>
/// Why is nothing to be heard? Goes the way of the sound and names the first place where it ends. What happens behind the
/// output, in a cable or a switched off amplifier, Windows does not know.
/// </summary>
public static class SoundReport
{
    /// <summary>Below this nobody hears anything (-60 dB).</summary>
    public const double Audible = 0.001;

    public static SoundVerdict Judge(SoundState s)
    {
        var v = Find(s);
        return v.Key is "arrives" or "monitor" or "silent" or "virtual" ? v with { SwitchedOff = Names(s.SwitchedOff) } : v;
    }

    private static string Names(IEnumerable<string> all) => string.Join(", ", all.Distinct().Take(3));

    /// <summary>The one that is heard, or the only one there. Of several silent ones most are those that wait for the output.</summary>
    private static string Holder(List<SoundStream> there) => there.Where(x => x.Level >= Audible).MaxBy(x => x.Level)?.Program ?? (there.Count == 1 ? there[0].Program : "");

    private static SoundVerdict Find(SoundState s)
    {
        if (!s.ServiceRuns) return new("service");
        if (s.Outputs.FirstOrDefault(o => o.IsDefault) is not { } main) return s.Broken.Count > 0 ? new("broken", Output: s.Broken[0])
            : s.SwitchedOff.Count > 0 ? new("off", Output: Names(s.SwitchedOff)) : s.Unplugged.Count > 0 ? new("unplugged", Output: Names(s.Unplugged)) : new("none");
        if (main.Muted || main.Volume < 0.01) return new("muted", Default: main.Name);
        // A program that is muted in the mixer still sends sound; its level shows it.
        if (s.Streams.Where(x => x.OutputId == main.Id && x.Level >= Audible && (x.Muted || x.Volume < 0.01)).MaxBy(x => x.Level) is { } mute
            && !s.Streams.Any(x => x.OutputId == main.Id && x.Level >= Audible && !x.Muted && x.Volume >= 0.01)) return new("programMuted", mute.Program, main.Name, main.Name);
        // Two outputs of one device can share a meter, so where the programs play says more than the meter of the output.
        if (main.Level < Audible || !s.Streams.Any(x => x.OutputId == main.Id && x.Level >= Audible))
        {
            var other = s.Streams.Where(x => x.OutputId != main.Id && x.Level >= Audible).OrderByDescending(x => x.Level).FirstOrDefault();
            if (other is not null && s.Outputs.FirstOrDefault(o => o.Id == other.OutputId) is { } place) return new("elsewhere", other.Program, place.Name, main.Name);
        }
        if (s.Taken) return new("exclusive", Holder(s.Streams.Where(x => x.OutputId == main.Id).ToList()), Default: main.Name);
        // There is sound, but it may be faint or dull: these two are known to Windows and heard at once.
        if (s.Broken.Count > 0) return new("broken", Output: s.Broken[0], Default: main.Name);
        if (main.Bluetooth && s.HeadsetUser.Length > 0) return new("handsfree", s.HeadsetUser, Default: main.Name);
        if (main.Level >= Audible)
            return main.Virtual && !s.Outputs.Any(o => !o.Virtual && o.Level >= Audible && !o.Muted) ? new("virtual", Default: main.Name)
                // A new monitor becomes the default output by itself, and the sound is gone from the speakers.
                : main.Display && Names(s.Outputs.Where(o => !o.IsDefault && !o.Display && !o.Virtual).Select(o => o.Name)) is { Length: > 0 } others ? new("monitor", Output: others, Default: main.Name) : new("arrives", Default: main.Name);
        return new("silent", Default: main.Name);
    }
}
