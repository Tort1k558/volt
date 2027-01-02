namespace Volt.Windows.Inventory;

/// <summary>
/// Names exactly as they are on the drive. Windows drops dots and spaces at the end of a name on the way to the drive, so asking for
/// "report." opens, or deletes, the file "report" beside it. Only behind this prefix a name is taken literally.
/// </summary>
internal static class RawPath
{
    private const string Prefix = @"\\?\", Network = @"\\?\UNC\";

    public static string Of(string path)
    {
        if (path.StartsWith(Prefix, StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
        // Behind the prefix nothing is worked out any more, so that has to happen before.
        // Only for whole parts "." and "..": a folder may be called "..." or "..cache", and working it out would lose dots again.
        if (!Path.IsPathFullyQualified(path) || path.Contains('/') || path.Split('\\').Any(p => p is "." or "..")) path = Path.GetFullPath(path);
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? Network + path[2..] : Prefix + path;
    }

    /// <summary>The way people write it.</summary>
    public static string Plain(string path) =>
        path.StartsWith(Network, StringComparison.Ordinal) ? @"\\" + path[Network.Length..] : path.StartsWith(Prefix, StringComparison.Ordinal) ? path[Prefix.Length..] : path;

    /// <summary>A name most programs cannot reach.</summary>
    public static bool IsOdd(string name) => name.Length > 0 && name[^1] is '.' or ' ';
}
