using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Volt.Core.Analysis;
using Volt.Core.Model;

namespace Volt.Storage.Export;

public sealed class ExportOptions
{
    /// <summary>Notes are free text and may hold personal details, so they are left out unless asked for.</summary>
    public bool IncludeNote { get; set; }
    public string AppVersion { get; set; } = "";
    /// <summary>Frame times of the session in ms (optional): adds a frame-rate section to the HTML report.</summary>
    public IReadOnlyList<double>? FrameTimesMs { get; set; }
    public string FramesApp { get; set; } = "";
}

/// <summary>
/// Versioned JSON form of a session. The same format is the trace format: an exported file can be imported
/// back and replayed without the original hardware.
/// </summary>
public static class JsonExporter
{
    public const int SchemaVersion = 1;
    public const string Format = "volt-session";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        // Keeps Cyrillic readable while still escaping <, > and & so the text is safe to embed anywhere.
        Encoder = JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };

    public sealed class Document
    {
        public string Format { get; set; } = "";
        public int SchemaVersion { get; set; }
        public string AppVersion { get; set; } = "";
        public SessionDto Session { get; set; } = new();
        public ConfigSnapshot? Snapshot { get; set; }
        public List<DeviceInfo> Devices { get; set; } = [];
        public List<MetricDto> Metrics { get; set; } = [];
        public FramesDto Frames { get; set; } = new();
        public List<SeriesDto> Series { get; set; } = [];
        public List<SessionEvent> Events { get; set; } = [];
        public List<RuleCheck> Checks { get; set; } = [];
        public CoverageDto? Coverage { get; set; }
        public List<AggregateDto>? Aggregates { get; set; }
    }

    public sealed class SessionDto
    {
        public string Name { get; set; } = "";
        public DateTime StartedUtc { get; set; }
        public long DurationMs { get; set; }
        public int PeriodMs { get; set; }
        public SessionStatus Status { get; set; }
        public string? Note { get; set; }
    }

    public sealed class MetricDto
    {
        public string Key { get; set; } = "";
        public string DeviceKey { get; set; } = "";
        public string Name { get; set; } = "";
        public MetricKind Kind { get; set; }
        public string Unit { get; set; } = "";
        public string Source { get; set; } = "";
        public MetricRole Role { get; set; }
        public int IntervalSeconds { get; set; }
    }

    public sealed class FramesDto
    {
        public long[] OffsetsMs { get; set; } = [];
        public long[] UtcMs { get; set; } = [];
    }

    /// <summary>Parallel arrays. A null value means "no valid reading"; the reason is in the status array.</summary>
    public sealed class SeriesDto
    {
        public int Metric { get; set; }
        public long[] T { get; set; } = [];
        public double?[] V { get; set; } = [];
        public int[] S { get; set; } = [];
    }

    public sealed class CoverageDto
    {
        public int Frames { get; set; }
        public long ExpectedFrames { get; set; }
        public double Share { get; set; }
    }

    public sealed class AggregateDto
    {
        public int Metric { get; set; }
        public int ValidSamples { get; set; }
        public double? Min { get; set; }
        public double? Avg { get; set; }
        public double? Max { get; set; }
        public double Coverage { get; set; }
    }

    public static Document ToDocument(SessionData data, ExportOptions options)
    {
        var range = TimeRange.Whole(data);
        int period = data.Info.PeriodMs;
        var doc = new Document
        {
            Format = Format,
            SchemaVersion = SchemaVersion,
            AppVersion = options.AppVersion,
            Session = new SessionDto
            {
                Name = data.Info.Name,
                StartedUtc = DateTime.SpecifyKind(data.Info.StartedUtc, DateTimeKind.Utc),
                DurationMs = data.Info.DurationMs,
                PeriodMs = period,
                Status = data.Info.Status,
                Note = options.IncludeNote && data.Info.Note.Length > 0 ? data.Info.Note : null,
            },
            Snapshot = data.Info.Snapshot,
            Devices = data.Devices.ToList(),
            Frames = new FramesDto { OffsetsMs = data.FrameOffsetsMs, UtcMs = data.FrameUtcMs },
            // Marker labels are free text typed by the user and follow the same rule as notes.
            Events = data.Events.Where(e => e.Kind != EventKind.Marker || options.IncludeNote).ToList(),
            Checks = data.Checks,
            Aggregates = [],
        };

        for (int i = 0; i < data.Series.Count; i++)
        {
            var s = data.Series[i];
            var m = s.Metric;
            doc.Metrics.Add(new MetricDto { Key = m.Key, DeviceKey = m.DeviceKey, Name = m.Name, Kind = m.Kind, Unit = m.Unit, Source = m.Source, Role = m.Role, IntervalSeconds = m.IntervalSeconds });
            doc.Series.Add(new SeriesDto
            {
                Metric = i,
                T = s.T,
                V = s.V.Select(x => double.IsNaN(x) ? (double?)null : x).ToArray(),
                S = s.S.Select(x => (int)x).ToArray(),
            });
            var stats = Aggregator.Compute(s, range, period);
            doc.Aggregates.Add(new AggregateDto
            {
                Metric = i, ValidSamples = stats.OkCount, Coverage = Math.Round(stats.Coverage, 4),
                Min = stats.HasData ? stats.Min : null, Avg = stats.HasData ? stats.Avg : null, Max = stats.HasData ? stats.Max : null,
            });
        }

        long expected = period > 0 ? range.LengthMs / period + 1 : data.FrameOffsetsMs.Length;
        doc.Coverage = new CoverageDto
        {
            Frames = data.FrameOffsetsMs.Length,
            ExpectedFrames = expected,
            Share = Math.Round(Aggregator.FrameCoverage(data.FrameOffsetsMs, range, period), 4),
        };
        return doc;
    }

    public static string Export(SessionData data, ExportOptions options) => JsonSerializer.Serialize(ToDocument(data, options), Options);

    public static void Export(SessionData data, ExportOptions options, Stream stream) => JsonSerializer.Serialize(stream, ToDocument(data, options), Options);

    /// <summary>Reads a session exported by this or an older schema version.</summary>
    public static SessionData Import(string json)
    {
        var doc = JsonSerializer.Deserialize<Document>(json, Options) ?? throw new InvalidDataException("Empty document.");
        if (doc.Format != Format) throw new InvalidDataException("This is not a Volt session file.");
        if (doc.SchemaVersion < 1 || doc.SchemaVersion > SchemaVersion)
            throw new InvalidDataException($"Schema version {doc.SchemaVersion} is not supported by this build (up to {SchemaVersion}).");
        if (doc.Frames.OffsetsMs.Length != doc.Frames.UtcMs.Length) throw new InvalidDataException("Frame arrays differ in length.");

        var series = new List<Series>();
        foreach (var dto in doc.Series)
        {
            if ((uint)dto.Metric >= (uint)doc.Metrics.Count) throw new InvalidDataException("A series refers to an unknown metric.");
            if (dto.T.Length != dto.V.Length || dto.T.Length != dto.S.Length) throw new InvalidDataException("Series arrays differ in length.");
            var m = doc.Metrics[dto.Metric];
            var status = dto.S.Select(x => Enum.IsDefined((SampleStatus)x) ? (SampleStatus)x : SampleStatus.ReadError).ToArray();
            var values = new double[dto.V.Length];
            for (int i = 0; i < values.Length; i++)
            {
                bool valid = dto.V[i] is { } x && double.IsFinite(x) && status[i] == SampleStatus.Ok;
                values[i] = valid ? dto.V[i]!.Value : double.NaN;
                if (!valid && status[i] == SampleStatus.Ok) status[i] = SampleStatus.ReadError;
            }
            series.Add(new Series
            {
                Metric = new MetricInfo(m.Key, m.DeviceKey, m.Name, m.Kind, m.Unit, m.Source, m.Role, m.IntervalSeconds),
                T = dto.T, V = values, S = status,
            });
        }

        return new SessionData
        {
            Info = new SessionInfo
            {
                Name = doc.Session.Name,
                StartedUtc = doc.Session.StartedUtc.ToUniversalTime(),
                DurationMs = doc.Session.DurationMs,
                PeriodMs = doc.Session.PeriodMs > 0 ? doc.Session.PeriodMs : 1000,
                Status = doc.Session.Status,
                Note = doc.Session.Note ?? "",
                AppVersion = doc.AppVersion,
                Snapshot = doc.Snapshot,
                EventCount = doc.Events.Count(e => e.Kind != EventKind.Marker),
            },
            Devices = doc.Devices,
            Series = series,
            FrameOffsetsMs = doc.Frames.OffsetsMs,
            FrameUtcMs = doc.Frames.UtcMs,
            Events = doc.Events,
            Checks = doc.Checks,
        };
    }
}
