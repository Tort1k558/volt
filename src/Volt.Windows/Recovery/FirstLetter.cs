using System.Text.RegularExpressions;

namespace Volt.Windows.Recovery;

/// <summary>
/// FAT marks a deleted file by writing over the first letter of its short name. Windows and phones keep the whole name in a
/// second entry, but cameras write short names only: DSC_0001.JPG comes back as ?SC_0001.JPG. The letter can be told from
/// other numbered files of the same folder, otherwise from the names cameras use. Everything else stays without its letter.
/// </summary>
internal static partial class FirstLetter
{
    /// <param name="Headless">The first character is only a placeholder.</param>
    public readonly record struct Name(string Text, bool Folder, bool Headless);

    /// <summary>The missing letter for every name of one folder, or null where nobody can tell.</summary>
    public static char?[] Find(IReadOnlyList<Name> names)
    {
        var seen = new Dictionary<string, char>();
        foreach (var n in names)
            if (!n.Folder && !n.Headless && Numbered(n.Text) is { } tail && !char.IsAsciiDigit(n.Text[0]))
                // Two names that differ only in their first letter: then neither says anything about a third.
                seen[tail] = !seen.TryGetValue(tail, out char other) || other == char.ToUpperInvariant(n.Text[0]) ? char.ToUpperInvariant(n.Text[0]) : '\0';
        var found = new char?[names.Count];
        for (int i = 0; i < found.Length; i++)
        {
            var n = names[i];
            if (!n.Headless) continue;
            char letter = n.Folder ? CameraFolder(n.Text) : Numbered(n.Text) is { } tail && seen.TryGetValue(tail, out char known) ? known : Camera(n.Text);
            if (letter != '\0') {
                // "GX010001.mp4": the case of the name counts, and that of the ending only when the name has no letters.
                int dot = n.Text.LastIndexOf('.');
                string own = dot > 1 ? n.Text[1..dot] : n.Text[1..];
                if (!own.Any(char.IsAsciiLetter)) own = n.Text;
                found[i] = own.Any(char.IsAsciiLetterLower) ? char.ToLowerInvariant(letter) : letter;
            }
        }
        return found;
    }

    /// <summary>The name without its first letter and with every digit alike, for names of eight characters with a number; else null.</summary>
    private static string? Numbered(string name)
    {
        int dot = name.LastIndexOf('.');
        if (dot != 8 || name.AsSpan(1, 7).ToArray().Count(char.IsAsciiDigit) < 3) return null;
        return string.Concat(name.Skip(1).Select(c => char.IsAsciiDigit(c) ? '#' : char.ToUpperInvariant(c)));
    }

    private static char Camera(string name)
    {
        if (LostFile.KindOf(LostFile.ExtensionOf(name)) is not ("photo" or "video") || name.LastIndexOf('.') != 8) return '\0';
        string tail = name[1..8].ToUpperInvariant();
        return Nikon().IsMatch(tail) ? 'D' // DSC_0001, DSC00001, DSCF0001, DSCN0001, DJI_0001
            : Canon().IsMatch(tail) ? 'I' // IMG_0001, IMAG0001
            : CanonFilm().IsMatch(tail) ? 'M' // MVI_0001
            : GoPro().IsMatch(tail) ? 'G' // GOPR0001, GH010001, GX010001, GL010001
            : Panasonic().IsMatch(tail) ? 'P' : '\0'; // P1010001
    }

    /// <summary>The folders every camera makes: DCIM and in it 100CANON, 101MSDCF and so on.</summary>
    private static char CameraFolder(string name) => name.Length == 4 && name.EndsWith("CIM", StringComparison.OrdinalIgnoreCase) ? 'D' : Dcf().IsMatch(name[1..].ToUpperInvariant()) ? '1' : '\0';

    [GeneratedRegex(@"^(SC(_|\d|F|N)\d{4}|JI_\d{4})$")] private static partial Regex Nikon();
    [GeneratedRegex(@"^(MG_|MAG)\d{4}$")] private static partial Regex Canon();
    [GeneratedRegex(@"^VI_\d{4}$")] private static partial Regex CanonFilm();
    [GeneratedRegex(@"^(OPR\d{4}|[HLX]\d{6})$")] private static partial Regex GoPro();
    [GeneratedRegex(@"^1\d{6}$")] private static partial Regex Panasonic();
    [GeneratedRegex(@"^\d\d[A-Z0-9_]{5}$")] private static partial Regex Dcf();
}
