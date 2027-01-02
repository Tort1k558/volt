using System.Text;

namespace Volt.Core.Files;

/// <summary>
/// Saves to a file somebody has chosen. Written straight into it, a full drive or a stick pulled out in the middle cost the old file as
/// well. So the new one is made beside it, and takes its place only when all of it is on the drive.
/// </summary>
public static class WholeFile
{
    public const string Suffix = ".volt-new";

    /// <param name="mark">With the mark at the beginning by which Excel recognises UTF-8.</param>
    public static void Text(string path, string text, bool mark = false) => Write(path, to =>
    {
        using var w = new StreamWriter(to, new UTF8Encoding(mark), leaveOpen: true);
        w.Write(text);
    });

    public static void Write(string path, Action<Stream> write)
    {
        // A link stays a link; what it leads to gets the new content.
        string real = new FileInfo(path) is { Exists: true, LinkTarget: not null } link ? link.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path : path;
        string beside = $"{real}.{Guid.NewGuid().ToString("N")[..8]}{Suffix}";
        try
        {
            using (var to = new FileStream(beside, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(to);
                to.Flush(flushToDisk: true);
            }
            if (!File.Exists(real)) File.Move(beside, real);
            else
                // Keeps the permissions and dates of the old one. Some drives on the network cannot do that.
                try { File.Replace(beside, real, null, ignoreMetadataErrors: true); }
                catch (IOException) when (File.Exists(beside)) { File.Move(beside, real, overwrite: true); }
        }
        catch
        {
            // Windows may have taken the old one away already; then the new one is all there is.
            if (File.Exists(real) || !File.Exists(beside)) { try { File.Delete(beside); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
            throw;
        }
    }
}
