using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>A workbook with macros is a workbook: it was found by name, but neither checked nor listed among the documents.</summary>
public class RelatedTypesTests
{
    private static readonly byte[] Zip = [.. "PK\u0003\u0004"u8, .. new byte[60]], Ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[60]];

    [Theory]
    [InlineData("xlsm", "document")]
    [InlineData("xlsb", "document")]
    [InlineData("docm", "document")]
    [InlineData("dotx", "document")]
    [InlineData("ppsx", "document")]
    [InlineData("vsdx", "document")]
    [InlineData("odg", "document")]
    [InlineData("cbz", "other")]
    public void Containers_of_the_new_kind(string extension, string kind)
    {
        Assert.True(FileCheck.HeaderFits(extension, Zip));
        Assert.False(FileCheck.HeaderFits(extension, new byte[64]));
        Assert.Null(FileCheck.HeaderFits(extension, Ole)); // with a password they are kept in the old container
        Assert.Equal(kind, LostFile.KindOf(extension));
    }

    [Theory]
    [InlineData("xlt")]
    [InlineData("pub")]
    [InlineData("mpp")]
    public void Containers_of_the_old_kind(string extension)
    {
        Assert.True(FileCheck.HeaderFits(extension, Ole));
        Assert.Equal("document", LostFile.KindOf(extension));
    }

    [Theory]
    [InlineData("m4b", "music")]
    [InlineData("3g2", "video")]
    public void Sound_and_films(string extension, string kind)
    {
        Assert.True(FileCheck.HeaderFits(extension, [0, 0, 0, 0x18, .. "ftypM4B "u8, .. new byte[40]]));
        Assert.Equal(kind, LostFile.KindOf(extension));
    }
}
