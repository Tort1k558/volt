using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Volt.Desktop.Services;

/// <summary>
/// Volt goes online only when the user presses a button or has agreed to it. Here: checking GitHub for a newer release and
/// downloading the public community benchmark table. Elsewhere: drivers from Windows Update, the address to ping from the
/// settings, and "Internet lags" on Home (NetworkCheck). Nothing about the PC is sent.
/// </summary>
public static class OnlineService
{
    public const string Repository = "Tort1k558/volt";
    public const string CommunityUrl = $"https://raw.githubusercontent.com/{Repository}/main/community/results.json";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Volt-update-check");
        return client;
    }

    public sealed record ReleaseInfo(
        [property: JsonPropertyName("tag_name")] string Tag,
        [property: JsonPropertyName("html_url")] string Url,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("published_at")] DateTime Published,
        [property: JsonPropertyName("body")] string? Notes = null,
        [property: JsonPropertyName("assets")] List<ReleaseAsset>? Assets = null);

    public sealed record ReleaseAsset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string Url,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest);

    /// <summary>Releases newer than <paramref name="current"/>, newest first (pre-releases only while Volt itself is one). Null when there are no releases at all.</summary>
    public static async Task<List<ReleaseInfo>?> NewerReleasesAsync(string current)
    {
        var list = await Http.GetFromJsonAsync<List<ReleaseInfo>>($"https://api.github.com/repos/{Repository}/releases?per_page=100");
        return list is not { Count: > 0 } ? null : Newer(list, current);
    }

    internal static List<ReleaseInfo> Newer(IEnumerable<ReleaseInfo> all, string current) =>
        all.Where(r => (current.Contains('-') || !r.Prerelease) && CompareVersions(r.Tag, current) > 0)
            .OrderByDescending(r => r.Tag, Comparer<string>.Create(CompareVersions)).ToList();

    /// <summary>Compares "v0.2.0-alpha.1" style versions; pre-release suffixes sort before the release.</summary>
    public static int CompareVersions(string a, string b)
    {
        static (Version V, string Pre) Parse(string s)
        {
            s = s.TrimStart('v', 'V');
            int dash = s.IndexOf('-');
            string core = dash >= 0 ? s[..dash] : s, pre = dash >= 0 ? s[(dash + 1)..] : "";
            int plus = pre.IndexOf('+');
            if (plus >= 0) pre = pre[..plus];
            plus = core.IndexOf('+');
            if (plus >= 0) core = core[..plus];
            return (Version.TryParse(core, out var v) ? v : new Version(0, 0), pre);
        }
        var (va, pa) = Parse(a);
        var (vb, pb) = Parse(b);
        int c = va.CompareTo(vb);
        if (c != 0) return c;
        if (pa.Length == 0 || pb.Length == 0) return pa.Length == 0 ? (pb.Length == 0 ? 0 : 1) : -1;
        var xa = pa.Split('.');
        var xb = pb.Split('.');
        for (int i = 0; i < Math.Max(xa.Length, xb.Length); i++)
        {
            if (i >= xa.Length) return -1;
            if (i >= xb.Length) return 1;
            bool na = int.TryParse(xa[i], out int ia), nb = int.TryParse(xb[i], out int ib);
            c = na && nb ? ia.CompareTo(ib) : string.CompareOrdinal(xa[i], xb[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    public sealed class CommunityResult
    {
        public string Cpu { get; set; } = "";
        public string Gpu { get; set; } = "";
        public string Memory { get; set; } = "";
        public int Method { get; set; }
        public Dictionary<string, double> Scores { get; set; } = [];
        public Dictionary<string, double> Tests { get; set; } = [];
        public string Submitted { get; set; } = "";
    }

    public static async Task<List<CommunityResult>> CommunityAsync()
    {
        var json = await Http.GetStringAsync(CommunityUrl);
        return JsonSerializer.Deserialize<List<CommunityResult>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
    }
}
