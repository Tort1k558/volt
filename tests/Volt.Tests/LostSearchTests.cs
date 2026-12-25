using System.Globalization;
using Volt.Windows.Recovery;

namespace Volt.Tests;

public class LostSearchTests
{
    private static LostFile Photo(string name, DateTime? local) => new() { Name = name, Folder = @"DCIM\100CANON", Source = LostSource.FileTable, ModifiedUtc = local?.ToUniversalTime() };

    [Theory]
    [InlineData("18.07.2026", "evening morning")]
    [InlineData("18.7.2026", "evening morning")]
    [InlineData("2026-07-18", "evening morning")]
    [InlineData("07.2026", "evening morning next")]
    [InlineData("2026-07", "evening morning next")]
    [InlineData("canon 18.07.2026", "evening morning")]
    [InlineData("18.07.2026 even", "evening")]
    [InlineData("19.08.2026", "IMG_19.08.2026")] // the date may stand in the name
    [InlineData("45.07.2026", "")]
    [InlineData("100", "IMG_19.08.2026 evening morning next nodate")]
    [InlineData("", "IMG_19.08.2026 evening morning next nodate")]
    public void Pictures_are_found_by_their_day_or_month(string text, string expected)
    {
        LostFile[] files = [Photo("morning", new(2026, 7, 18, 0, 0, 0, DateTimeKind.Local)), Photo("evening", new(2026, 7, 18, 23, 59, 59, DateTimeKind.Local)),
            Photo("next", new(2026, 7, 19, 0, 0, 0, DateTimeKind.Local)), Photo("nodate", null), Photo("IMG_19.08.2026", new(2020, 1, 1, 0, 0, 0, DateTimeKind.Local))];
        var search = new LostSearch(text, CultureInfo.GetCultureInfo("ru-RU"));
        Assert.Equal(expected, string.Join(" ", files.Where(search.Fits).Select(f => f.Name).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void Days_are_understood_as_they_are_written_here() =>
        Assert.True(new LostSearch("7/18/2026", CultureInfo.GetCultureInfo("en-US")).Fits(Photo("a", new(2026, 7, 18, 12, 0, 0, DateTimeKind.Local))));
}
