namespace Volt.Core.Analysis;

/// <param name="Virtual">Made by a program (Voicemeeter, a virtual cable): nothing can be heard from it directly.</param>
/// <param name="Level">Loudest value while listening, 0..1.</param>
public sealed record SoundOutput(string Id, string Name, bool IsDefault, bool Virtual, double Volume, bool Muted, double Level);

/// <summary>A program that has opened an output.</summary>
public sealed record SoundStream(string Program, string OutputId, double Volume, bool Muted, double Level);

public sealed record SoundState(bool ServiceRuns, IReadOnlyList<SoundOutput> Outputs, IReadOnlyList<SoundStream> Streams);

/// <param name="Key">service, none, muted, elsewhere, programMuted, virtual, arrives or silent.</param>
public sealed record SoundVerdict(string Key, string Program = "", string Output = "", string Default = "");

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
        if (!s.ServiceRuns) return new("service");
        if (s.Outputs.FirstOrDefault(o => o.IsDefault) is not { } main) return new("none");
        if (main.Muted || main.Volume < 0.01) return new("muted", Default: main.Name);
        // A program that is muted in the mixer still sends sound; its level shows it.
        if (s.Streams.Where(x => x.OutputId == main.Id && x.Level >= Audible && (x.Muted || x.Volume < 0.01)).MaxBy(x => x.Level) is { } mute
            && !s.Streams.Any(x => x.OutputId == main.Id && x.Level >= Audible && !x.Muted && x.Volume >= 0.01)) return new("programMuted", mute.Program, main.Name, main.Name);
        if (main.Level >= Audible)
            return main.Virtual && !s.Outputs.Any(o => !o.Virtual && o.Level >= Audible && !o.Muted) ? new("virtual", Default: main.Name) : new("arrives", Default: main.Name);
        var other = s.Streams.Where(x => x.OutputId != main.Id && x.Level >= Audible).OrderByDescending(x => x.Level).FirstOrDefault();
        if (other is not null && s.Outputs.FirstOrDefault(o => o.Id == other.OutputId) is { } place) return new("elsewhere", other.Program, place.Name, main.Name);
        return new("silent", Default: main.Name);
    }
}
