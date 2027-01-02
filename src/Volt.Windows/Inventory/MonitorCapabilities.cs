using Volt.Core.Localization;
using System.Management;

namespace Volt.Windows.Inventory;

public sealed partial class HardwareDetails
{
    private void ReadEdid(IReadOnlyDictionary<string, string> monitors, string scope)
    {
        Query("SELECT InstanceName FROM WmiMonitorDescriptorMethods WHERE Active=TRUE", o =>
        {
            if (o is not ManagementObject monitor) return;
            string name = monitors.GetValueOrDefault(Text(o, "InstanceName"), "EDID");
            int blocks = 1;
            var told = new HashSet<string>();
            for (byte index = 0; index < blocks; index++)
            {
                using var input = monitor.GetMethodParameters("WmiGetMonitorRawEEdidV1Block");
                input["BlockId"] = index;
                using var result = monitor.InvokeMethod("WmiGetMonitorRawEEdidV1Block", input, null);
                if (result?["BlockContent"] is not byte[] data || !ValidEdid(data)) break;
                if (index == 0)
                {
                    if (data[0] != 0 || data[1] != 255 || data[18] != 1) break;
                    blocks = Math.Min(1 + data[126], 16);
                    Add("display", name, $"EDID {data[18]}.{data[19]} · {T("edid")}: {1 + data[126]}");
                    foreach (string range in RangesOf(data)) Add("display", T("range"), ValueFormatter.Said(range, loc.Culture));
                    // Chromaticity coordinates are encoded as unsigned ten-bit fixed point.
                    string XY(int component)
                    {
                        double Coordinate(int i) => (data[27 + i] * 4 + ((data[25 + i / 4] >> (6 - 2 * (i % 4))) & 3)) / 1024d;
                        return $"{Coordinate(component):0.000} / {Coordinate(component + 1):0.000}";
                    }
                    if (data[27] != 0 && data[33] != 0)
                    {
                        Add("display", "EDID · RGB (x / y)", $"R {XY(0)} · G {XY(2)} · B {XY(4)}");
                        Add("display", "EDID · White (x / y)", XY(6));
                    }
                }
                else
                {
                    // Some monitors send the same block twice.
                    foreach (var (label, value) in CtaFields(data).Where(f => told.Add(name + f))) Add("display", name + " · " + label, ValueFormatter.Said(value, loc.Culture));
                }
            }
        }, scope);
    }

    /// <summary>
    /// What the monitor can follow, from the first block. Fast ones need more than a byte holds: since EDID 1.4 four marks say to which of the
    /// numbers 255 has to be added. Volt left all of these monitors out.
    /// </summary>
    internal static IReadOnlyList<string> RangesOf(byte[] data)
    {
        var found = new List<string>();
        for (int p = 54; p <= 108; p += 18)
        {
            if (data[p] != 0 || data[p + 1] != 0 || data[p + 2] != 0 || data[p + 3] != 0xfd) continue;
            int marks = data[p + 4];
            int Number(int at, int mark) => data[p + at] + ((marks & mark) != 0 ? 255 : 0);
            // The lower end only together with the upper one; alone it has no meaning.
            if ((marks & 3) == 1 || (marks & 12) == 4 || marks > 15) continue;
            int low = Number(5, 1), high = Number(6, 2), slow = Number(7, 4), fast = Number(8, 8);
            if (data[p + 5] > 0 && high >= low) found.Add($"{low}–{high} Hz · {slow}–{fast} kHz");
        }
        return [.. found.Distinct()];
    }

    /// <summary>
    /// The picture in centimetres; null when the monitor does not know it. Television sets and projectors write only the shape there: "16 × 9"
    /// would be a screen of seven inches.
    /// </summary>
    internal static (int Width, int Height)? SizeOf(int width, int height) =>
        width <= 0 || height <= 0 || (width, height) is (16, 9) or (16, 10) or (4, 3) or (160, 90) or (160, 100) ? null : (width, height);

    private static bool ValidEdid(byte[] data) => data.Length == 128 && data.Sum(b => (int)b) % 256 == 0;

    internal static IEnumerable<(string Label, string Value)> CtaFields(byte[] data)
    {
        if (!ValidEdid(data) || data[0] != 2 || data[2] is < 4 or > 127) yield break;
        for (int p = 4; p < data[2];)
        {
            int header = data[p++], tag = header >> 5, length = header & 31;
            if (p + length > data[2]) yield break;
            if (tag == 3 && length >= 7 && data[p] == 0x1a && data[p + 1] == 0 && data[p + 2] == 0
                && data[p + 6] > 0 && data[p + 6] >= data[p + 5])
                yield return ("FreeSync · EDID", data[p + 5] > 0 ? $"{data[p + 5]}–{data[p + 6]} Hz" : $"≤ {data[p + 6]} Hz"); // some leave the lower end open
            if (tag == 7 && length >= 3 && data[p] == 6)
            {
                var formats = new List<string>();
                if ((data[p + 1] & 4) != 0) formats.Add("PQ");
                if ((data[p + 1] & 8) != 0) formats.Add("HLG");
                if (formats.Count != 0) yield return ("HDR · EDID", string.Join(" / ", formats));
            }
            p += length;
        }
    }
}
