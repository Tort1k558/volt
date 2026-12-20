using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Matching against the shipped reference tables with names as Windows reports them on other PCs.</summary>
public class ReferenceCatalogTests
{
    private static readonly Lazy<ReferenceCatalog> Catalog = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return new ReferenceCatalog(Path.Combine(dir!.FullName, "src", "Volt.Desktop", "Catalog"));
    });

    [Theory]
    [InlineData("AMD Ryzen 5 3600 6-Core Processor", "Ryzen 5 3600")]
    [InlineData("AMD Ryzen 7 5800X3D 8-Core Processor", "Ryzen 7 5800X3D")]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", "Ryzen 9 7950X")]
    [InlineData("AMD Ryzen 7 5800H with Radeon Graphics", "Ryzen 7 5800H")]
    [InlineData("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", "i7-8700K")]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13600K", "i5-13600K")]
    [InlineData("Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz", "i5-10400F")]
    public void Processors_from_other_pcs_are_found(string reported, string expectedPart)
    {
        var row = Catalog.Value.Find("cpu", reported);
        Assert.NotNull(row);
        Assert.Contains(expectedPart, row!["name"], StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("AMD Radeon RX 6700 XT", 12, "RX 6700 XT")]
    [InlineData("NVIDIA GeForce RTX 4090", 24, "RTX 4090")]
    [InlineData("NVIDIA GeForce GTX 1660 SUPER", 6, "GTX 1660 SUPER")]
    [InlineData("NVIDIA GeForce RTX 3060", 12, "RTX 3060")]
    public void Graphics_cards_from_other_pcs_are_found(string reported, int vramGb, string expectedPart)
    {
        var row = Catalog.Value.Find("gpu", reported, vramGb * 1073741824L);
        Assert.NotNull(row);
        Assert.Contains(expectedPart, row!["name"], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Memory_size_picks_the_variant_named_with_it()
    {
        Assert.Contains("12 GB", Catalog.Value.Find("gpu", "NVIDIA GeForce RTX 3060", 12L << 30)!["name"]);
        Assert.Contains("8 GB", Catalog.Value.Find("gpu", "NVIDIA GeForce RTX 3060", 8L << 30)!["name"]);
        Assert.Null(Catalog.Value.Find("gpu", "NVIDIA GeForce RTX 3060"));
    }

    [Fact]
    public void Suffixes_are_never_mixed_up()
    {
        var plain = Catalog.Value.Find("cpu", "AMD Ryzen 5 3600 6-Core Processor");
        var x = Catalog.Value.Find("cpu", "AMD Ryzen 5 3600X 6-Core Processor");
        Assert.NotNull(plain);
        if (x is not null) Assert.NotEqual(plain!["name"], x["name"]);
        Assert.DoesNotContain("3600X", plain!["name"], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unknown_or_ambiguous_models_give_no_answer()
    {
        Assert.Null(Catalog.Value.Find("cpu", "Totally Unknown CPU 9000"));
        Assert.Null(Catalog.Value.Find("gpu", "Microsoft Basic Display Adapter"));
    }
}
