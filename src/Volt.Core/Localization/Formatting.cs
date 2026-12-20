using System.Globalization;
using Volt.Core.Model;

namespace Volt.Core.Localization;

public static class ValueFormatter
{
    public const string Missing = "—";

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
            : $"{Number(value, metric.Kind, culture)} {metric.Unit}";

    /// <summary>Signed difference; a plus sign is always shown so that direction does not depend on colour.</summary>
    public static string Delta(double value, MetricKind kind, CultureInfo culture)
    {
        if (double.IsNaN(value)) return Missing;
        string text = Number(Math.Abs(value), kind, culture);
        return value > 0 ? "+" + text : value < 0 ? "−" + text : text;
    }

    public static string Megabytes(double megabytes, CultureInfo culture) =>
        double.IsNaN(megabytes) ? Missing : megabytes >= 1024
            ? (megabytes / 1024).ToString("0.0", culture) + " GB"
            : megabytes.ToString("0", culture) + " MB";

    public static string Bytes(long bytes, CultureInfo culture)
    {
        if (bytes <= 0) return Missing;
        double gb = bytes / (1024.0 * 1024 * 1024);
        double mb = bytes / (1024.0 * 1024);
        if (gb >= 1) return gb.ToString(gb >= 100 ? "0" : "0.#", culture) + " GB";
        if (mb >= 1) return mb.ToString(mb >= 100 ? "0" : "0.#", culture) + " MB";
        return (bytes / 1024.0).ToString("0", culture) + " KB";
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
        EventKind.System => loc.Has(ev.RuleId + ".title") ? loc[ev.RuleId + ".title"] : loc.Format("winlog.generic.title", Fact(ev, "provider"), Fact(ev, "id")),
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
                ? loc.Format("rule.thermal-throttle.message.temp", deviceName, Fact(ev, "samples"), Fact(ev, "maxTemperature"), Fact(ev, "source"))
                : loc.Format("rule.thermal-throttle.message", deviceName, Fact(ev, "samples"), Fact(ev, "source")),
            "commit-high" => loc.Format("rule.commit-high.message", Fact(ev, "maxPercent"), Fact(ev, "maxCommit"), Fact(ev, "limit"), Fact(ev, "unit"), Fact(ev, "thresholdPercent")),
            "frozen-sensor" => loc.Format("rule.frozen-sensor.message", deviceName, Fact(ev, "metric"), Fact(ev, "value"), Fact(ev, "unit"), Fact(ev, "minutes")),
            "implausible-sensor" => loc.Format("rule.implausible-sensor.message", deviceName, Fact(ev, "metric"), Fact(ev, "value"), Fact(ev, "unit"), Fact(ev, "count"), Fact(ev, "total"), Fact(ev, "min"), Fact(ev, "max")),
            "gpu-power-limit" => loc.Format("rule.gpu-power-limit.message", deviceName, Fact(ev, "power"), Fact(ev, "clock"), Fact(ev, "maxClock"), Fact(ev, "seconds")),
            "below-base-clock" => loc.Format("rule.below-base-clock.message", deviceName, Fact(ev, "avg"), Fact(ev, "min"), Fact(ev, "base"), Fact(ev, "seconds")),
            "cpu-perf-limit" => loc.Format("rule.cpu-perf-limit.message", deviceName, Fact(ev, "minLimit"), Fact(ev, "seconds")),
            "temp-high" => loc.Format("rule.temp-high.message", deviceName, Fact(ev, "sensor"), Fact(ev, "max"), Fact(ev, "threshold"), Fact(ev, "seconds")),
            "network-loss" => loc.Format("rule.network-loss.message", Fact(ev, "maxLoss"), Fact(ev, "maxPing")),
            "frame-stutter" => loc.Format("rule.frame-stutter.message", Fact(ev, "frames"), Fact(ev, "worstMs"), Fact(ev, "medianMs")),
            "disk-health" => loc.Format("rule.disk-health.message", deviceName, loc["diskhealth." + Fact(ev, "status")], Fact(ev, "source")),
            "data-gap" => Fact(ev, "scope") == "all"
                ? loc.Format("rule.data-gap.message.all", Fact(ev, "missingSeconds"))
                : loc.Format("rule.data-gap.message.device", deviceName, Fact(ev, "missingSeconds"), Fact(ev, "metrics"), Fact(ev, "example"), StatusName(Fact(ev, "status"), loc)),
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

    private static string Fact(SessionEvent ev, string key) => ev.Facts.TryGetValue(key, out var value) ? value : "?";
}
