using System.Text;
using Volt.Windows.Recovery;

namespace Volt.Tests;

/// <summary>After an image had been flashed over a drive, texts that were nothing but noise were listed as "probably intact".</summary>
public class TextNoiseTests
{
    [Fact]
    public void Noise_is_told_from_text()
    {
        var random = new Random(1);
        int Told(int length)
        {
            int told = 0;
            for (int i = 0; i < 500; i++) { var noise = new byte[length]; random.NextBytes(noise); if (FileCheck.IsNoise("txt", noise)) told++; }
            return told;
        }
        Assert.Equal(500, Told(4096));
        Assert.InRange(Told(200), 475, 500); // so little says less, and in doubt nothing is called damaged
        Assert.False(FileCheck.IsNoise("dat", new byte[4096])); // nothing is known about such files
        Assert.False(FileCheck.IsNoise("txt", new byte[4096])); // zeros are judged elsewhere
    }

    [Fact]
    public void A_good_text_is_never_called_damaged()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string russian = string.Concat(Enumerable.Repeat("ПРИВЕТ, Мир! Ёжик и ЩУКА: счёт № 5, 100 % ЯБЛОК\r\n\t", 90)), english = string.Concat(Enumerable.Repeat("Hello world, 100 % of it. \r\n", 160)), other = string.Concat(Enumerable.Repeat("日本語のテキスト、한국어, ελληνικά, עברית, العربية\n", 90));
        foreach (string text in new[] { russian, english, other })
            foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.GetEncoding(866), Encoding.GetEncoding(1251), Encoding.GetEncoding(932) })
                foreach (int length in new[] { 64, 129, 500, 4096 })
                    foreach (int from in new[] { 0, 1 })
                    {
                        var bytes = encoding.GetBytes(text); // without the mark at the beginning, the hardest case
                        Assert.False(FileCheck.IsNoise("txt", bytes.AsSpan(from, Math.Min(length, bytes.Length - from))), $"{encoding.WebName} {length}: {text[..12]}");
                    }
        // Colours of a terminal, a page break, the end mark of DOS, and a list with separators no one sees.
        Assert.False(FileCheck.IsNoise("txt", Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("\x1b[31mred\x1b[0m line\f\n", 60)) + "\x1a")));
        Assert.False(FileCheck.IsNoise("csv", Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("a\x01b\x02c\n", 200)))));
        var random = new Random(2);
        var binary = new byte[4096];
        random.NextBytes(binary);
        Assert.False(FileCheck.IsNoise("log", binary)); // the journals of Windows' own databases look like this
    }
}
