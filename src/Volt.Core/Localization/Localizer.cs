using System.Globalization;
using System.Text.Json;

namespace Volt.Core.Localization;

/// <summary>Flat key/value strings loaded from embedded JSON. English is the fallback for a missing key.</summary>
public sealed class Localizer
{
    public static IReadOnlyList<string> Languages { get; } = ["en", "ru"];

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Cache = [];
    private readonly IReadOnlyDictionary<string, string> _strings;
    private readonly IReadOnlyDictionary<string, string> _fallback;

    public Localizer(string language)
    {
        Language = Languages.Contains(language) ? language : "en";
        _strings = Load(Language);
        _fallback = Load("en");
        Culture = CultureInfo.GetCultureInfo(Language == "ru" ? "ru-RU" : "en-US");
    }

    public string Language { get; }
    public CultureInfo Culture { get; }

    public string this[string key] => Get(key);

    public string Get(string key) =>
        _strings.TryGetValue(key, out var value) ? value : _fallback.TryGetValue(key, out value) ? value : key;

    public bool Has(string key) => _strings.ContainsKey(key) || _fallback.ContainsKey(key);

    public string Format(string key, params object?[] args)
    {
        try { return string.Format(Culture, Get(key), args); }
        catch (FormatException) { return Get(key); }
    }

    /// <summary>Picks the default language from the OS UI culture.</summary>
    public static string DetectLanguage() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ru" or "be" or "uk" or "kk" ? "ru" : "en";

    public static IReadOnlyDictionary<string, string> Load(string language)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(language, out var cached)) return cached;
            var assembly = typeof(Localizer).Assembly;
            var options = new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            string suffix = $".{language}.json";
            foreach (string resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith("Volt.Strings.", StringComparison.Ordinal) && n.EndsWith(suffix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                using var stream = assembly.GetManifestResourceStream(resource)!;
                foreach (var pair in JsonSerializer.Deserialize<Dictionary<string, string>>(stream, options) ?? [])
                {
                    if (!map.TryAdd(pair.Key, pair.Value))
                        throw new InvalidOperationException($"Duplicate string key '{pair.Key}' in {resource}.");
                }
            }
            if (map.Count == 0) throw new InvalidOperationException($"Strings for '{language}' are not embedded.");
            Cache[language] = map;
            return map;
        }
    }
}
