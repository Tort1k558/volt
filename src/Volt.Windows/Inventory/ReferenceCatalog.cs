using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

/// <summary>Optional local reference data. Do not equate families, suffixes or mobile and desktop SKUs.</summary>
public sealed class ReferenceCatalog
{
    private readonly Dictionary<string, List<Dictionary<string, string>>> _models = new(StringComparer.Ordinal);
    public static readonly Lazy<ReferenceCatalog> Default = new(() => new(Path.Combine(AppContext.BaseDirectory, "Catalog")));

    public ReferenceCatalog(string directory)
    {
        foreach (var category in new[] { "cpu", "gpu" })
        {
            string path = Path.Combine(directory, category + ".jsonl");
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > 16_000_000) continue;
                foreach (string line in File.ReadLines(path).Take(30000))
                {
                    if (line.Length is 0 or > 8192) continue;
                    Dictionary<string, string>? row;
                    try { row = JsonSerializer.Deserialize<Dictionary<string, string>>(line); }
                    catch (JsonException) { continue; }
                    if (row == null || row.Values.Any(v => v == null || v.Length > 512 || v.Any(char.IsControl))
                        || !row.TryGetValue("name", out string? model) || !row.TryGetValue("vendor", out string? vendor)) continue;
                    string key = Key(category, vendor + " " + model);
                    if (!_models.TryGetValue(key, out var variants)) _models[key] = variants = [];
                    variants.Add(row);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            }
        }
    }

    private static string Key(string category, string model)
    {
        string name = Regex.Replace(model.ToUpperInvariant(), @"\(R\)|\(TM\)|[®™]", "");
        name = Regex.Replace(name, @"^\s*(?:\d+(?:ST|ND|RD|TH) GEN\s+)?(?:(?:AMD|INTEL|NVIDIA|ATI)\s+)+", "");
        if (category == "cpu")
        {
            name = Regex.Replace(name, @"\s+@\s*\d+(?:\.\d+)?\s*GHZ$|\s+(?:WITH|W/) RADEON\b.*$|\b(?:\d+|DUAL|TRIPLE|QUAD|SIX|EIGHT|TWELVE|SIXTEEN)-CORE\b|\b(?:CPU|PROCESSOR)\b", "");
            name = Regex.Replace(name, @"\b\d+(ST|ND|RD|TH) GEN\b", "");
        }
        else
        {
            name = Regex.Replace(name, @"\s+LAPTOP GPU$", " MOBILE");
        }
        return category + ":" + Regex.Replace(name, @"[\s\-]+", "");
    }

    public IReadOnlyDictionary<string, string>? Find(string category, string model, long vramBytes = 0) => Matches(category, model, vramBytes) is [var only] ? only : null;

    /// <summary>One value of a model. Some are listed twice, for two sockets for example; what all entries agree on is no guess.</summary>
    public string? Value(string category, string model, string field) =>
        Matches(category, model, 0).Select(r => r.GetValueOrDefault(field)).Distinct().ToList() is [{ } agreed] ? agreed : null;

    private List<Dictionary<string, string>> Matches(string category, string model, long vramBytes)
    {
        // Windows names a card "GeForce RTX 3060"; the tables may list it as "GeForce RTX 3060 12 GB". The memory size
        // the card actually reports picks that variant; without it nothing is guessed.
        if (!_models.TryGetValue(Key(category, model), out var matches))
        {
            if (category != "gpu" || vramBytes <= 0) return [];
            long gb = (long)Math.Round(vramBytes / 1073741824d);
            if (!_models.TryGetValue(Key(category, $"{model} {gb} GB"), out matches)) return [];
        }
        return matches.Where(r => vramBytes <= 0 ||
            !double.TryParse(r.GetValueOrDefault("memorySize"), CultureInfo.InvariantCulture, out double gb) ||
            Math.Abs(vramBytes / 1073741824d - gb) < 0.125).ToList();
    }

    // Treat model marks as such; they do not prove what the PCI controller is reporting.
    public static string? ChipsetMark(string board)
    {
        var match = Regex.Match(board, @"(?<![A-Z0-9])(?:X(?:370|470|570|670E?|870E?|299)|B(?:350|450|550|650E?|840|850|360|460|560|660|760|860)|A(?:320|520|620)|Z(?:170|270|370|390|490|590|690|790|890)|H(?:110|170|270|310|370|410|470|510|570|610|670|770))(?:M|I|A)?(?![A-Z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? match.Value.ToUpperInvariant().TrimEnd('M', 'I', 'A') : null;
    }
}
