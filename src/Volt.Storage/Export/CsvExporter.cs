using System.Globalization;
using System.Text;
using Volt.Core.Model;

namespace Volt.Storage.Export;

/// <summary>
/// Wide CSV: one row per poll, one column per metric. A missing reading is an empty cell, never zero.
/// Uses a comma separator and invariant numbers so that spreadsheets and scripts read it the same way.
/// </summary>
public static class CsvExporter
{
    public static void Export(SessionData data, TextWriter writer)
    {
        var inv = CultureInfo.InvariantCulture;
        var header = new List<string> { "offset_s", "utc" };
        header.AddRange(data.Series.Select(s =>
        {
            string unit = s.Metric.Unit.Length > 0 ? $" [{s.Metric.Unit}]" : "";
            return $"{data.DeviceName(s.Metric.DeviceKey)} / {s.Metric.Name}{unit}";
        }));
        writer.WriteLine(string.Join(",", header.Select(Escape)));

        var cursor = new int[data.Series.Count];
        var cells = new string[data.Series.Count + 2];
        for (int f = 0; f < data.FrameOffsetsMs.Length; f++)
        {
            long t = data.FrameOffsetsMs[f];
            cells[0] = (t / 1000.0).ToString("0.###", inv);
            cells[1] = DateTimeOffset.FromUnixTimeMilliseconds(data.FrameUtcMs[f]).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", inv);
            for (int s = 0; s < data.Series.Count; s++)
            {
                var series = data.Series[s];
                while (cursor[s] < series.Count && series.T[cursor[s]] < t) cursor[s]++;
                bool has = cursor[s] < series.Count && series.T[cursor[s]] == t && series.S[cursor[s]] == SampleStatus.Ok;
                cells[s + 2] = has ? series.V[cursor[s]].ToString("R", inv) : "";
            }
            writer.WriteLine(string.Join(",", cells));
        }
    }

    public static string Export(SessionData data)
    {
        var sb = new StringWriter(new StringBuilder(), CultureInfo.InvariantCulture);
        Export(data, sb);
        return sb.ToString();
    }

    private static string Escape(string text) =>
        text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
}
