using Volt.Desktop.ViewModels;

namespace Volt.Tests;

public class SearchTests
{
    private static readonly SearchItem[] Items =
    [
        new("CPU Package, °C", "AMD Ryzen · температура", "", "sensor", () => { }),
        new("GPU Hot Spot, °C", "AMD Radeon · температура", "", "sensor", () => { }),
        new("Package", "AMD Ryzen · мощность", "", "sensor", () => { }),
        new("Turn off hibernation", "Optimization · Power", "", "setting", () => { }),
    ];

    [Fact]
    public void All_words_must_match_and_title_matches_rank_first()
    {
        var r = SearchViewModel.Match(Items, "темп gpu").ToList();
        Assert.Single(r);
        Assert.StartsWith("GPU", r[0].Title);
        var p = SearchViewModel.Match(Items, "package").ToList();
        Assert.Equal("Package", p[0].Title); // exact start and shorter title first
        Assert.Equal(2, p.Count);
        Assert.Empty(SearchViewModel.Match(Items, "nothing-like-this"));
    }
}
