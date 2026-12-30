namespace Volt.Core.Analysis;

/// <param name="IsDefault">Taken by programs that do not ask for a particular one.</param>
/// <param name="ForCalls">Taken by programs for calls; Windows keeps a choice of its own for them.</param>
/// <param name="Level">Loudest swing while listening, 0..1; exactly 0 when only digital silence came, NaN when it was not listened to.</param>
public sealed record MicInput(string Id, string Name, bool IsDefault, bool ForCalls, double Volume, bool Muted, double Level)
{
    /// <summary>Why it could not be opened: denied, busy or failed; "" when it could.</summary>
    public string Refused { get; init; } = "";
    public bool Off => Muted || Volume < 0.01;
    public bool Hears => !Off && Level >= MicrophoneReport.Voice;
    /// <summary>It was listened to, and no voice arrived. Not knowing is something else.</summary>
    public bool Deaf => Off || Level < MicrophoneReport.Voice;
}

/// <param name="Closed">Which switch of the privacy settings keeps programs out: device, apps or desktop; "" when none does.</param>
/// <param name="SwitchedOff">Microphones somebody has disabled in Windows; programs do not see them.</param>
/// <param name="Listeners">Programs that listen right now, and to which input.</param>
public sealed record MicState(bool ServiceRuns, string Closed, IReadOnlyList<MicInput> Inputs, IReadOnlyList<string> SwitchedOff, IReadOnlyList<(string Program, string InputId)> Listeners);

/// <param name="Key">service, closed, none, off, muted, busy, failed, elsewhere, split, hears, other, zero or quiet.</param>
/// <param name="Name">The microphone programs for calls take.</param>
/// <param name="Other">Another one that matters for the answer.</param>
public sealed record MicVerdict(string Key, string Name = "", string Other = "", string Program = "", string Closed = "", double Volume = double.NaN);

/// <summary>Why does nobody hear me? Goes the way of the voice and names the first place where it ends.</summary>
public static class MicrophoneReport
{
    /// <summary>-40 dB. Somebody who speaks is well above it, the noise of a quiet room below.</summary>
    public const double Voice = 0.01;

    public static MicVerdict Judge(MicState s)
    {
        if (!s.ServiceRuns) return new("service");
        // Comes first: with the switch off Windows may hide the microphones altogether.
        if (s.Closed.Length > 0) return new("closed", Closed: s.Closed);
        if ((s.Inputs.FirstOrDefault(i => i.ForCalls) ?? s.Inputs.FirstOrDefault(i => i.IsDefault) ?? s.Inputs.FirstOrDefault()) is not { } main)
            return s.SwitchedOff.Count > 0 ? new("off", s.SwitchedOff[0]) : new("none");
        if (main.Refused == "denied") return new("closed", Closed: "any");
        if (main.Off) return new("muted", main.Name);
        if (main.Refused.Length > 0) return new(main.Refused == "busy" ? "busy" : "failed", main.Name);
        if (main.Hears)
        {
            foreach (var (program, id) in s.Listeners)
                if (id != main.Id && s.Inputs.FirstOrDefault(i => i.Id == id) is { Deaf: true } wrong) return new("elsewhere", main.Name, wrong.Name, program);
            return s.Inputs.FirstOrDefault(i => i.IsDefault) is { Deaf: true } usual && usual.Id != main.Id ? new("split", main.Name, usual.Name) : new("hears", main.Name);
        }
        if (s.Inputs.Where(i => i.Hears).MaxBy(i => i.Level) is { } better) return new("other", main.Name, better.Name);
        // Even a quiet room makes a little noise. Nothing but zeros means that the sound is cut off before Windows.
        return new(main.Level == 0 ? "zero" : "quiet", main.Name, Volume: main.Volume);
    }
}
