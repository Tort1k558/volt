using System.Globalization;
using Volt.Core.Model;

namespace Volt.Core.Analysis;

/// <summary>A part of a recording the player has measured on purpose, by a key at its beginning and its end.</summary>
public sealed record MeasuredRun(int Number, long FromMs, long ToMs);

/// <summary>Runs are kept as markers with a span, so older versions and every export understand them.</summary>
public static class MeasuredRuns
{
    public const string Fact = "run";
    /// <summary>Shorter ones are a slip of the finger.</summary>
    public const double LeastMs = 10_000;

    public static SessionEvent Marker(int number, string label, long fromMs, long toMs) => new()
    {
        Kind = EventKind.Marker, RuleId = Diagnostics.RuleIds.Marker, Severity = Severity.Info, StartMs = fromMs, EndMs = toMs,
        Facts = { [Fact] = number.ToString(CultureInfo.InvariantCulture), ["label"] = label },
    };

    public static List<MeasuredRun> Of(SessionData data) => data.Events
        .Where(e => e.Kind == EventKind.Marker && e.EndMs > e.StartMs && e.Facts.ContainsKey(Fact))
        .Select(e => new MeasuredRun(int.TryParse(e.Facts[Fact], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0, e.StartMs, e.EndMs))
        .Where(r => r.Number > 0).OrderBy(r => r.FromMs).ToList();
}
