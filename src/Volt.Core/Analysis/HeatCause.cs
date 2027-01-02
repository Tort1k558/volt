namespace Volt.Core.Analysis;

/// <summary>What makes heat at this moment.</summary>
/// <param name="Cpu">Percent of the whole processor.</param>
/// <param name="Programs">The greatest first.</param>
/// <param name="Cards">Who uses a graphics card, the greatest first.</param>
/// <param name="StoppedFans">Fans that stand still although it is hot.</param>
/// <param name="LeastPercent">The least clock the power plan allows, in percent; 100 = never slower.</param>
public sealed record HeatWork(double Cpu, IReadOnlyList<BusyProgram> Programs, IReadOnlyList<GpuUser> Cards, IReadOnlyList<string> StoppedFans, int LeastPercent)
{
    public static readonly HeatWork Nothing = new(0, [], [], [], 0);
}

/// <param name="Key">fan, program, core, card, many, plan, or "" when only the temperatures can be told.</param>
public sealed record HeatCause(string Key, BusyProgram? Program = null, GpuUser? Card = null, string Fan = "")
{
    /// <summary>From here on a program is heard: a laptop turns its fan up at a fifth of its processor.</summary>
    private const double MuchCpu = 15, MuchCard = 25, ManyCpu = 30;

    /// <summary>
    /// "Clean out the dust" was the answer to a program that hangs at full speed in the background. So first who works is looked for, and
    /// the cooler is only to blame for heat that nobody makes.
    /// </summary>
    public static HeatCause Of(HeatReport h, HeatWork w)
    {
        // Without air everything gets hot, whoever works.
        if (w.StoppedFans.Count > 0) return new("fan", Fan: w.StoppedFans[0]);
        // The heat was measured at rest, and a program that has started a moment ago did not make it.
        if (h.Verdict == "restHot") return new("");
        bool tooHot = h.Verdict is "hot" or "limit";
        bool cardIsHot = h.Gpu >= 100 || h.GpuCore >= h.GpuLimit - 2;
        var card = w.Cards.Where(c => c.Load >= MuchCard).MaxBy(c => c.Load);
        var top = w.Programs.MaxBy(p => p.Cpu);
        // It was hot during a game that has ended since: who works a little now has nothing to do with it.
        if (tooHot && card is not null && card.Load < h.GpuLoad / 2) card = null;
        bool worksNow = !tooHot || w.Cpu >= h.CpuLoad / 2;
        // The hot card is not cooled by closing a program that only computes.
        if (tooHot && cardIsHot) return card is null ? new("") : new("card", Card: card);
        // A game loads both, and its card takes several times the power of the processor.
        if (card is not null && !(top is not null && top.Cpu > card.Load)) return new("card", Card: card);
        if (worksNow && top is not null)
        {
            if (top.Cpu >= MuchCpu && top.Cpu >= w.Cpu * 0.4) return new("program", top);
            if (w.Cpu >= ManyCpu) return new("many", top);
            // One core at its highest clock heats a laptop, although the Task Manager shows six percent.
            if (!tooHot && w.Programs.Where(p => p.OneCore >= 0.8).MaxBy(p => p.OneCore) is { } one) return new("core", one);
        }
        // Some degrees and some noise are all it can cost: eighty without work are the cooler.
        return !tooHot && h.Verdict != "warm" && w.LeastPercent >= 100 && !(h.CpuLoad >= 60 || h.GpuLoad >= 60) ? new("plan") : new("");
    }
}
