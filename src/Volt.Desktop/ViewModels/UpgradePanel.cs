using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

public sealed record UpgradeStep(string Label, string Fps, string Gain, string Kind) : SpokenRecord;

/// <summary>"Is a new graphics card worth it?" for one recorded game.</summary>
public sealed class UpgradePanel(UpgradeResult result)
{
    private static System.Globalization.CultureInfo Culture => Loc.Instance.Localizer.Culture;
    private static string N(double v) => v.ToString("0", Culture);
    private bool ForCpu => result.Verdict == UpgradeVerdict.Cpu;
    private bool Known => result.Verdict is UpgradeVerdict.Gpu or UpgradeVerdict.Cpu or UpgradeVerdict.Balanced;

    /// <summary>Without per-frame times there is nothing to say; the stutter card already explains why.</summary>
    public bool Visible => result.Verdict != UpgradeVerdict.NoData;
    public string Title => Loc.T("upg.title." + result.Verdict);
    public string Text => result.Verdict switch
    {
        UpgradeVerdict.Capped => Loc.F("upg.text.Capped", N(result.Fps), N(result.ModelFps)),
        UpgradeVerdict.Held => Loc.F("upg.text.Held", N(result.Fps)),
        UpgradeVerdict.Cpu => Loc.F("upg.text.Cpu", N(result.CpuCeiling)),
        _ => Loc.F("upg.text." + result.Verdict, N(result.GpuCeiling)),
    };
    public string Note => Known ? Loc.T("upg.note") : "";
    public List<UpgradeStep> Steps { get; } = (result.Verdict == UpgradeVerdict.Cpu ? result.FasterCpu : result.FasterGpu).Select((fps, i) =>
    {
        double gain = (fps / result.Fps - 1) * 100;
        return new UpgradeStep(Loc.F(result.Verdict == UpgradeVerdict.Cpu ? "upg.cpu" : "upg.gpu", ((UpgradeEstimator.Factors[i] - 1) * 100).ToString("0", Culture)),
            Loc.F("upg.upTo", N(fps)), gain < 3 ? Loc.T("tune.same") : $"+{N(gain)} %", gain < 3 ? "none" : gain < 15 ? "info" : "ok");
    }).ToList();
}
