using System.Globalization;
using System.Text.RegularExpressions;
using Volt.Core.Model;

namespace Volt.Core.Localization;

public static partial class ValueFormatter
{
    public const string Missing = "—";

    /// <summary>
    /// Units as they are written in Russian. Only for what is shown: recordings, CSV, JSON, settings and everything a program reads or compares
    /// keep the units of <see cref="Units"/>. "FPS" and "%" are the same in both languages.
    /// </summary>
    private static readonly Dictionary<string, string> Russian = new(StringComparer.Ordinal)
    {
        ["KB"] = "КБ", ["MB"] = "МБ", ["GB"] = "ГБ", ["TB"] = "ТБ", ["MiB"] = "МиБ", ["GiB"] = "ГиБ",
        ["B/s"] = "Б/с", ["KB/s"] = "КБ/с", ["MB/s"] = "МБ/с", ["GB/s"] = "ГБ/с", ["Mbit/s"] = "Мбит/с", ["Gbit/s"] = "Гбит/с", ["MT/s"] = "МТ/с",
        ["Hz"] = "Гц", ["kHz"] = "кГц", ["MHz"] = "МГц", ["GHz"] = "ГГц", ["RPM"] = "об/мин",
        ["W"] = "Вт", ["V"] = "В", ["mV"] = "мВ", ["A"] = "А", ["mWh"] = "мВт·ч", ["L/h"] = "л/ч", ["dBA"] = "дБА",
        ["ns"] = "нс", ["µs"] = "мкс", ["ms"] = "мс", ["s"] = "с", ["bit"] = "бит", ["nm"] = "нм", ["ch"] = "кан.",
        ["GFLOPS"] = "ГФлопс", ["GPix/s"] = "Гпикс/с", ["GTri/s"] = "Гтреуг/с", ["M items/s"] = "млн элем./с", ["M iter/s"] = "млн итер./с", ["M rays/s"] = "млн лучей/с",
    };

    /// <summary>A unit alone; a space in front of it stays.</summary>
    public static string Unit(string unit, CultureInfo culture) =>
        culture.TwoLetterISOLanguageName == "ru" && Russian.TryGetValue(unit.TrimStart(' '), out var said) ? unit[..^unit.TrimStart(' ').Length] + said : unit;

    [GeneratedRegex(@"(?:(?<=\d[ \u00A0])|(?<=, )(?=\S+$))(?:[KMG]T/s|[KMG]?B/s|[MG]bit/s|[KMGT]B|[MG]iB|[kMG]?Hz|RPM|mWh|mV|W|V|ns|µs|ms|bit|nm|ch)(?![\w/·-])", RegexOptions.CultureInvariant)]
    private static partial Regex Measured();

    /// <summary>
    /// The units in a finished piece of text: behind a number ("16 GB, 3200 MT/s") or alone at its end ("Core clock, MHz"). Not for the names of
    /// devices: "RTX 3060 12 GB" is called like that in every language.
    /// </summary>
    public static string Said(string text, CultureInfo culture) => culture.TwoLetterISOLanguageName != "ru" ? text : Measured().Replace(text, m => Unit(m.Value, culture));

    public static string Number(double value, MetricKind kind, CultureInfo culture)
    {
        if (double.IsNaN(value)) return Missing;
        string format = kind switch
        {
            MetricKind.Voltage => "0.000",
            MetricKind.Frequency or MetricKind.FanSpeed or MetricKind.Data or MetricKind.Flag or MetricKind.State => "0",
            _ => "0.0",
        };
        return value.ToString(format, culture);
    }

    public static string WithUnit(double value, MetricInfo metric, CultureInfo culture) =>
        double.IsNaN(value) ? Missing : string.IsNullOrEmpty(metric.Unit)
            ? Number(value, metric.Kind, culture)
            : $"{Number(value, metric.Kind, culture)} {Unit(metric.Unit, culture)}";

    /// <summary>Signed difference; a plus sign is always shown so that direction does not depend on colour.</summary>
    public static string Delta(double value, MetricKind kind, CultureInfo culture)
    {
        if (double.IsNaN(value)) return Missing;
        string text = Number(Math.Abs(value), kind, culture);
        return value > 0 ? "+" + text : value < 0 ? "−" + text : text;
    }

    public static string Megabytes(double megabytes, CultureInfo culture) =>
        double.IsNaN(megabytes) ? Missing : megabytes >= 1024
            ? (megabytes / 1024).ToString("0.0", culture) + " " + Unit("GB", culture)
            : megabytes.ToString("0", culture) + " " + Unit("MB", culture);

    public static string Bytes(long bytes, CultureInfo culture)
    {
        if (bytes <= 0) return Missing;
        double gb = bytes / (1024.0 * 1024 * 1024);
        double mb = bytes / (1024.0 * 1024);
        if (gb >= 1) return gb.ToString(gb >= 100 ? "0" : "0.#", culture) + " " + Unit("GB", culture);
        if (mb >= 1) return mb.ToString(mb >= 100 ? "0" : "0.#", culture) + " " + Unit("MB", culture);
        return (bytes / 1024.0).ToString("0", culture) + " " + Unit("KB", culture);
    }

    /// <summary>Elapsed time as m:ss or h:mm:ss.</summary>
    public static string Duration(long ms)
    {
        if (ms < 0) ms = 0;
        var span = TimeSpan.FromMilliseconds(ms);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
    }

    /// <summary>Parses m:ss, h:mm:ss or plain seconds. Returns false for anything else.</summary>
    public static bool TryParseDuration(string? text, out long ms)
    {
        ms = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split(':');
        if (parts.Length > 3) return false;
        long total = 0;
        foreach (var part in parts)
        {
            if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long n)) return false;
            total = total * 60 + n;
        }
        ms = total * 1000;
        return true;
    }
}

/// <summary>Turns a stored event (ids and measured facts) into text. Text is never stored, only produced here.</summary>
public static class EventText
{
    public static string Title(SessionEvent ev, Localizer loc) => ev.Kind switch
    {
        EventKind.Marker => ev.Facts.TryGetValue("label", out var label) && label.Length > 0 ? loc.Format("event.marker.named", label) : loc["event.marker"],
        EventKind.System => loc.Has(ev.RuleId + ".title") ? loc[ev.RuleId + ".title"] : loc.Format("winlog.generic.title", Fact(ev, "provider", loc), Fact(ev, "id", loc)),
        _ => loc[$"rule.{ev.RuleId}.title"],
    };

    /// <summary>What was observed, with the measured values.</summary>
    public static string Message(SessionEvent ev, Localizer loc, string deviceName)
    {
        switch (ev.Kind)
        {
            case EventKind.Marker:
                return loc["event.marker.message"];
            case EventKind.System:
                return loc.Has(ev.RuleId + ".message") ? loc[ev.RuleId + ".message"] : loc["winlog.generic.message"];
        }

        return ev.RuleId switch
        {
            "thermal-throttle" => ev.Facts.ContainsKey("maxTemperature")
                ? loc.Format("rule.thermal-throttle.message.temp", deviceName, Fact(ev, "samples", loc), Fact(ev, "maxTemperature", loc), Fact(ev, "source", loc))
                : loc.Format("rule.thermal-throttle.message", deviceName, Fact(ev, "samples", loc), Fact(ev, "source", loc)),
            "commit-high" => loc.Format("rule.commit-high.message", Fact(ev, "maxPercent", loc), Fact(ev, "maxCommit", loc), Fact(ev, "limit", loc), ValueFormatter.Unit(Fact(ev, "unit", loc), loc.Culture), Fact(ev, "thresholdPercent", loc)),
            "frozen-sensor" => loc.Format("rule.frozen-sensor.message", deviceName, Fact(ev, "metric", loc), Fact(ev, "value", loc), ValueFormatter.Unit(Fact(ev, "unit", loc), loc.Culture), Fact(ev, "minutes", loc)),
            "implausible-sensor" => loc.Format("rule.implausible-sensor.message", deviceName, Fact(ev, "metric", loc), Fact(ev, "value", loc), ValueFormatter.Unit(Fact(ev, "unit", loc), loc.Culture), Fact(ev, "count", loc), Fact(ev, "total", loc), Fact(ev, "min", loc), Fact(ev, "max", loc)),
            "gpu-power-limit" => loc.Format("rule.gpu-power-limit.message", deviceName, Fact(ev, "power", loc), Fact(ev, "clock", loc), Fact(ev, "maxClock", loc), Fact(ev, "seconds", loc)),
            "below-base-clock" => loc.Format("rule.below-base-clock.message", deviceName, Fact(ev, "avg", loc), Fact(ev, "min", loc), Fact(ev, "base", loc), Fact(ev, "seconds", loc)),
            "cpu-perf-limit" => loc.Format("rule.cpu-perf-limit.message", deviceName, Fact(ev, "minLimit", loc), Fact(ev, "seconds", loc)),
            "temp-high" => loc.Format("rule.temp-high.message", deviceName, Fact(ev, "sensor", loc), Fact(ev, "max", loc), Fact(ev, "threshold", loc), Fact(ev, "seconds", loc)),
            "network-loss" => loc.Format("rule.network-loss.message", Fact(ev, "maxLoss", loc), Fact(ev, "maxPing", loc)),
            "frame-stutter" => loc.Format("rule.frame-stutter.message", Fact(ev, "frames", loc), Fact(ev, "worstMs", loc), Fact(ev, "medianMs", loc)),
            "disk-health" => loc.Format("rule.disk-health.message", deviceName, loc["diskhealth." + Fact(ev, "status", loc)], Fact(ev, "source", loc)),
            "data-gap" => Fact(ev, "scope", loc) == "all"
                ? loc.Format("rule.data-gap.message.all", Fact(ev, "missingSeconds", loc))
                : loc.Format("rule.data-gap.message.device", deviceName, Fact(ev, "missingSeconds", loc), Fact(ev, "metrics", loc), Fact(ev, "example", loc), StatusName(Fact(ev, "status", loc), loc)),
            _ => ev.RuleId,
        };
    }

    public static string NextStep(SessionEvent ev, Localizer loc) => ev.Kind switch
    {
        EventKind.Marker => "",
        EventKind.System => loc.Has(ev.RuleId + ".next") ? loc[ev.RuleId + ".next"] : "",
        _ => loc[$"rule.{ev.RuleId}.next"],
    };

    /// <summary>What the event does not prove.</summary>
    public static string Limits(SessionEvent ev, Localizer loc) => ev.Kind switch
    {
        EventKind.Marker => "",
        EventKind.System => loc.Has(ev.RuleId + ".limits") ? loc[ev.RuleId + ".limits"] : loc["winlog.generic.limits"],
        _ => loc.Format($"rule.{ev.RuleId}.limits", ev.Facts.TryGetValue("thresholdPercent", out var threshold) ? threshold : "90"),
    };

    public static string SeverityName(Severity severity, Localizer loc) => loc["severity." + severity.ToString().ToLowerInvariant()];

    public static string StatusName(string status, Localizer loc) =>
        loc.Has("status." + status) ? loc["status." + status] : status;

    public static string StatusName(SampleStatus status, Localizer loc) => loc["status." + status];

    /// <summary>Facts are stored in one form for all languages; "16.7" becomes "16,7" where that is how one writes it.</summary>
    private static string Fact(SessionEvent ev, string key, Localizer loc) => !ev.Facts.TryGetValue(key, out var value) ? "?"
        : value.Contains('.') && double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _) ? value.Replace(".", loc.Culture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal) : value;
}
