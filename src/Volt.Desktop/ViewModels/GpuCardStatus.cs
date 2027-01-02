using System.Text.RegularExpressions;
using Volt.Core.Analysis;
using Volt.Core.Model;
using Volt.Core.Sampling;
using Volt.Desktop.Infrastructure;

namespace Volt.Desktop.ViewModels;

/// <summary>What the sensors and the driver tell about one graphics card.</summary>
public sealed record GpuFacts(string Name)
{
    public bool Asleep { get; init; }
    public double? Temperature { get; init; }
    public double? Hottest { get; init; }
    public double? Limit { get; init; }
    public double? Power { get; init; }
    public double? MostPower { get; init; }
    /// <summary>What the driver allows in watts, and what the maker of the card has set; only NVIDIA tells.</summary>
    public double? PowerLimit { get; init; }
    public double? FactoryPower { get; init; }
    public double? MostLoad { get; init; }
    /// <summary>The last half hour second by second; null when it was not recorded. Then the highest values since the start have to do.</summary>
    public GpuCourse? Course { get; init; }

    /// <summary>What stops the card: asleep, silent, heat, power, idle, waits (something else holds it back), room or partly (it has worked, but does not tell its limits).</summary>
    public string Verdict => Asleep ? "asleep" : Temperature is null && Power is null && MostLoad is null ? "silent"
        : Course is { } c ? c.Verdict is not "full" and var known ? known : Limit is not null && PowerLimit is not null ? "room" : "partly"
        : Hottest >= Limit - 2 ? "heat" : MostLoad is not >= 50 ? "idle"
        : MostPower >= PowerLimit * 0.95 ? "power" : Limit is not null && PowerLimit is not null ? "room" : "partly";

    public bool PowerLowered => PowerLimit < FactoryPower - 1;

    /// <param name="driver">Limit and factory limit of the power in watts; asked from the driver by the caller.</param>
    public static GpuFacts Of(DeviceInfo card, IReadOnlyList<MetricInfo> metrics, LiveValue[] live, double? limit, (double? Limit, double? Factory) driver)
    {
        (double? Now, double? Most, bool Stale) Look(MetricRole role)
        {
            for (int i = 0; i < metrics.Count && i < live.Length; i++)
                if (metrics[i].Role == role && metrics[i].DeviceKey == card.Key)
                    return (live[i].Status == SampleStatus.Ok ? live[i].Value : null, live[i].OkCount > 0 ? live[i].Max : null, live[i].Status == SampleStatus.Stale);
            return default;
        }
        var (heat, power, load) = (Look(MetricRole.GpuTemperature), Look(MetricRole.GpuPower), Look(MetricRole.GpuLoad));
        return new(card.Name)
        {
            Asleep = heat.Stale || heat.Now is null && load.Stale, Temperature = heat.Now, Hottest = heat.Most, Limit = limit, Power = power.Now, MostPower = power.Most,
            PowerLimit = driver.Limit, FactoryPower = driver.Factory, MostLoad = load.Most,
        };
    }
}

/// <summary>One graphics card on its page.</summary>
public sealed class GpuCardStatus : ObservableObject
{
    private GpuFacts _facts;
    public GpuCardStatus(GpuFacts facts) => _facts = facts;
    public GpuFacts Facts { get => _facts; set { if (_facts == value) return; _facts = value; RaiseAll(); } }

    /// <summary>After a change of the language.</summary>
    public void Refresh() => RaiseAll();

    private static string N(double? v, string unit) => v is { } x ? $"{x.ToString("0", Loc.Instance.Localizer.Culture)} {Loc.Unit(unit)}" : "—";
    public string Name => _facts.Name;
    public string Title => Loc.T("gpu.state." + _facts.Verdict);
    public string Text => Loc.F($"gpu.state.{_facts.Verdict}.text", N(_facts.Limit, "°C"), N(_facts.PowerLimit, "W")) + (_facts.PowerLowered ? " " + Loc.F("gpu.state.lowered", N(_facts.PowerLimit, "W"), N(_facts.FactoryPower, "W")) : "");
    public string Kind => _facts.Verdict switch { "heat" => "warn", "power" or "room" or "partly" or "waits" => "ok", _ => "none" };
    public bool HasFigures => !_facts.Asleep && (_facts.Temperature ?? _facts.Power) is not null;
    public string Heat => N(_facts.Temperature, "°C");
    public string HeatMore => More(_facts.Hottest, _facts.Limit, "°C");
    public bool HasPower => _facts.Power is not null;
    public string Power => N(_facts.Power, "W");
    public string PowerMore => More(_facts.MostPower, _facts.PowerLimit, "W");
    private static string More(double? most, double? limit, string unit) => limit is null ? Loc.F("gpu.most", N(most, unit)) : Loc.F("gpu.mostLimit", N(most, unit), N(limit, unit));
}

/// <summary>What helps a card that Volt cannot tune, by its maker.</summary>
internal static partial class GpuHelp
{
    /// <summary>A graphics unit inside the processor. It has no memory of its own, so its speed is that of the ordinary one.</summary>
    [GeneratedRegex(@"(U?HD|Iris|Iris\(R\) Xe) Graphics|^Intel\(R\) Graphics|Arc\(TM\) Graphics$|Radeon(\(TM\))? (\d{3}M |Vega \d+ )?Graphics$|Radeon(\(TM\))? \d{3}M", RegexOptions.IgnoreCase)]
    private static partial Regex Inside();
    public static bool IsInside(string name) => Inside().IsMatch(name);

    public static string Maker(string? card) => OverclockViewModel.AdviceKey(card)["oc.gpu.other.".Length..];

    /// <summary>Text keys, the most useful first.</summary>
    public static List<string> Steps(string? card, int cards)
    {
        string maker = Maker(card);
        if (maker == "none") return [];
        var steps = new List<string> { "cap." + maker };
        if (cards > 1) steps.Add("which");
        if (IsInside(card!)) steps.Add("memory");
        else steps.Add(maker + ".limit");
        if (maker == "nvidia") steps.Add("nvidia.start");
        return steps;
    }

    /// <summary>The program of the maker (for NVIDIA the one people use instead) and its own page.</summary>
    public static (string Name, string Page)? Tool(string? card) => Maker(card) switch
    {
        "nvidia" => ("MSI Afterburner", "https://www.msi.com/Landing/afterburner/graphics-cards"),
        "amd" => ("AMD Adrenalin", "https://www.amd.com/en/support/download/drivers.html"),
        "intel" => ("Intel Graphics Software", "https://www.intel.com/content/www/us/en/download-center/home.html"),
        _ => null,
    };
}
