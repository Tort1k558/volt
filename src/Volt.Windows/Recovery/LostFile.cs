namespace Volt.Windows.Recovery;

public enum LostSource { RecycleBin, ShadowCopy, FileTable, Content }

/// <summary>What can be expected of a lost file.</summary>
public enum LostState
{
    /// <summary>All of its space is untouched and the content fits the type.</summary>
    Whole,
    /// <summary>Its space is untouched, but the type of the file gives no way to check the content.</summary>
    Likely,
    /// <summary>Parts have been overwritten, or the content does not fit the type.</summary>
    Damaged,
    /// <summary>Overwritten, or the drive returns only zeros.</summary>
    Lost,
}

/// <summary>A small file inside its record of the file table; read when it is needed.</summary>
internal sealed record RecordContent(NtfsVolume Volume, int Number, int Length)
{
    /// <summary>Whether the content begins like its type; seen while the table was read.</summary>
    public bool Fits { get; init; }
    public byte[]? Read() => Volume.InRecord(Number, Length);
}

public sealed class LostFile
{
    public required string Name { get; set; }
    /// <summary>Folder relative to the drive, "" = unknown or the root.</summary>
    public string Folder { get; set; } = "";
    /// <summary>The folder itself no longer exists in the file table.</summary>
    public bool FolderUnknown { get; set; }
    public long Size { get; init; }
    public DateTime? ModifiedUtc { get; set; }
    public DateTime? DeletedUtc { get; set; }
    public DeletionTime DeletionKnown { get; set; }
    /// <summary>Number of the last change of its record; a larger one was deleted later. 0 = not known.</summary>
    public long Change { get; init; }
    public required LostSource Source { get; init; }
    /// <summary>Not deleted: the file system as a whole cannot be opened.</summary>
    public bool Existing { get; init; }
    public LostState State { get; set; } = LostState.Likely;
    /// <summary>Share of the space that still belongs to nobody else, 0..1.</summary>
    public double Intact { get; set; } = 1;
    /// <summary>The drive returned only zeros where the content should be.</summary>
    public bool Zeros { get; set; }
    /// <summary>The pieces were guessed (FAT forgets them when a file is deleted).</summary>
    public bool Guessed { get; init; }
    /// <summary>A film put together by its own index: every piece was recognised by its pictures.</summary>
    public bool Pieced { get; init; }
    /// <summary>FAT had lost the first letter of the name; it was told from other files or from the names cameras use.</summary>
    public bool LetterTold { get; init; }
    /// <summary>An Office document with a password, found by its content: its extension is only the most likely one.</summary>
    public bool Locked { get; init; }
    /// <summary>Encrypted by Windows (EFS): the content cannot be read without the key.</summary>
    public bool Encrypted { get; init; }

    internal IBlockSource? Blocks { get; init; }
    /// <summary>Its drive could not be read at some place, be it during the search or since.</summary>
    public bool DriveFails => Blocks is { BadBytes: > 0 };
    /// <summary>To be saved. A mark here and not a set of files: choosing half a million of them happens while the window waits.</summary>
    public bool Chosen { get; set; }
    internal IReadOnlyList<Extent> Extents { get; set; } = [];
    internal RecordContent? InRecord { get; init; }
    internal long Valid { get; init; } = long.MaxValue;
    internal int CompressionUnit { get; init; }
    /// <summary>Newest date known to the file system; decides who wrote last to a place that two lost files claim.</summary>
    internal DateTime Newest { get; init; }
    /// <summary>A file that still exists (recycle bin).</summary>
    internal string? LivePath { get; init; }
    internal string? InfoPath { get; init; }

    /// <summary>Where the content begins on the drive, -1 when that is not known.</summary>
    public long Position => Extents.Count > 0 ? Extents[0].Offset : -1;
    public string Extension => ExtensionOf(Name);
    internal static string ExtensionOf(string name) => Path.GetExtension(name).TrimStart('.').ToLowerInvariant();

    /// <summary>photo, video, music, document, archive or other.</summary>
    /// <remarks>Messages of Outlook share their extension with small text files of many programs. What was found by its content is what it is called.</remarks>
    public string Kind => _kind ??= Extension == "msg" && Size >= 4096 ? "document" : Source == LostSource.Content ? KindOf(Extension) : KindOf(Extension, Size);
    private string? _kind;
    /// <summary>
    /// ".ts" and ".mts" are films, but on the PC of a programmer there are a hundred thousand texts in TypeScript for each of them.
    /// Films consist of packets of 188 or 192 bytes and are never tiny.
    /// </summary>
    internal static string KindOf(string extension, long size) =>
        extension is "ts" or "mts" && size < 1 << 20 && (size < 64 << 10 || size % 188 != 0 && size % 192 != 0) ? "other" : KindOf(extension);
    internal static string KindOf(string extension) => extension switch
    {
        "jpg" or "jpeg" or "jfif" or "png" or "gif" or "bmp" or "webp" or "heic" or "heif" or "raf" or "orf" or "rw2" or "nrw" or "sr2" or "pef" or "srw" or "tif" or "tiff" or "raw" or "cr2" or "cr3" or "nef" or "arw" or "dng" or "psd" or "psb" or "avif" or "hif" or "mpo" or "insp" or "gpr" or "rwl" => "photo",
        "mp4" or "mov" or "m4v" or "avi" or "mkv" or "webm" or "wmv" or "ts" or "mts" or "m2ts" or "3gp" or "asf" or "vob" or "mpg" or "mpeg" or "flv" or "lrv" or "lrf" or "insv" or "360" or "3g2" or "f4v" => "video",
        "mp3" or "wav" or "flac" or "m4a" or "ogg" or "oga" or "opus" or "aac" or "wma" or "mid" or "m4b" or "m4r" or "mka" => "music",
        "doc" or "docx" or "xls" or "xlsx" or "ppt" or "pptx" or "pdf" or "txt" or "rtf" or "odt" or "ods" or "odp" or "csv" or "md" or "epub" or "fb2" or "djvu" or "one" or "vsd" or "vsdx" or "pst"
            or "docm" or "dot" or "dotx" or "dotm" or "xlsm" or "xlsb" or "xlt" or "xltx" or "xltm" or "pptm" or "pps" or "ppsx" or "ppsm" or "pot" or "potx" or "potm" or "vsdm" or "odg" or "pub" or "mpp" or "ost" or "msg" => "document",
        "zip" or "7z" or "rar" or "gz" or "tar" or "bz2" or "xz" or "iso" => "archive",
        _ => "other",
    };

    public Stream Open() => LivePath is not null ? new FileStream(LivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)
        : InRecord is not null ? new MemoryStream(InRecord.Read() ?? throw new IOException("The record has been used again."), writable: false)
        : new ExtentStream(Blocks!, Extents, Size, Valid, CompressionUnit);
}

public sealed record RecoveryProgress(string Step, double Done, int Found);
