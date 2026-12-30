using System.IO;
using System.IO.Compression;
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

    private static MemoryStream Document(string folder, string? type)
    {
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (type is not null)
                using (var w = new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))
                    w.Write($"<Types><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/{folder}/main.xml\" ContentType=\"application/vnd.{type}+xml\"/></Types>");
            using (var w = new StreamWriter(zip.CreateEntry(folder + (folder.EndsWith('\\') ? "main.xml" : "/main.xml")).Open())) w.Write("<a/>");
        }
        return file;
    }

    /// <summary>Found without its name, a document needs the right one: Excel does not open a workbook with macros that is called ".xlsx".</summary>
    [Theory]
    [InlineData("xl", "openxmlformats-officedocument.spreadsheetml.sheet.main", "xlsx")]
    [InlineData("xl", "ms-excel.sheet.macroEnabled.main", "xlsm")]
    [InlineData("xl", "openxmlformats-officedocument.spreadsheetml.template.main", "xltx")]
    [InlineData("word", "openxmlformats-officedocument.wordprocessingml.document.main", "docx")]
    [InlineData("word", "ms-word.document.macroEnabled.main", "docm")]
    [InlineData("word", "openxmlformats-officedocument.wordprocessingml.template.main", "dotx")]
    [InlineData("ppt", "openxmlformats-officedocument.presentationml.slideshow.main", "ppsx")]
    [InlineData("ppt", "ms-powerpoint.presentation.macroEnabled.main", "pptm")]
    [InlineData("visio", "ms-visio.drawing.main", "vsdx")]
    [InlineData("xl", "something.new", "xlsx")]
    [InlineData("XL", "ms-excel.sheet.macroEnabled.main", "xlsm")]
    [InlineData("xl\\", "openxmlformats-officedocument.spreadsheetml.sheet.main", "xlsx")]
    [InlineData("word", null, "docx")]
    public void A_document_found_by_content_gets_its_own_extension(string folder, string? type, string expected) => Assert.Equal(expected, FileCheck.ZipKind(Document(folder, type)));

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
