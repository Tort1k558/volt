using System.Text;

namespace Volt.Windows.Recovery;

/// <summary>The drive is encrypted and nobody has unlocked it; its content looks like noise.</summary>
public sealed class LockedVolumeException : IOException
{
    public LockedVolumeException() : base("The drive is locked by BitLocker.") { }

    private static readonly byte[] Mark = new Guid("4967d63b-2e29-4ad8-8399-f6a339e3d001").ToByteArray();

    /// <summary>
    /// The first sector of a drive encrypted with BitLocker. Sticks (BitLocker To Go) pretend to be FAT32 with a small program
    /// inside, so that old versions of Windows can open them; only the mark further on tells the truth.
    /// </summary>
    public static bool Begins(ReadOnlySpan<byte> sector) => sector.Slice(3, 8).SequenceEqual("-FVE-FS-"u8) || sector.Slice(3, 8).SequenceEqual("MSWIN4.1"u8) && sector.Slice(424, 16).SequenceEqual(Mark);
}

/// <summary>
/// A volume whose file system nobody can tell any more ("RAW"). Nothing is known to be in use, so everything is searched
/// for tables and files.
/// </summary>
internal sealed class UnknownVolume(IBlockSource source) : LostVolume(source)
{
    private long _base;
    public override int Cluster => 4096;
    public override long ClusterBase => _base;
    public override long Clusters => (Source.Length - _base) / Cluster;
    public override bool IsFree(long c) => c >= 0 && c < Clusters;
    public override List<LostFile> Deleted(Action<double> progress, CancellationToken token) => [];

    /// <summary>Files begin at the same distance from the grid of 4096 bytes; the present one is only a guess.</summary>
    public void Align(FreeSweep sweep)
    {
        if (sweep.Heads.Count == 0) return;
        // A film of packets, or music, seems to begin again every few kilobytes. Each of them has one vote, that of its first place.
        const long near = 256 << 10;
        var last = new Dictionary<string, long>();
        var votes = new List<long>();
        foreach (var (offset, format) in sweep.Heads)
        {
            if (!FileCheck.OpenEnded(format) || !last.TryGetValue(format, out long before) || offset - before > near) votes.Add(offset % Cluster);
            last[format] = offset;
        }
        _base = votes.GroupBy(v => v).MaxBy(g => g.Count())!.Key;
        sweep.Starts.Clear();
        sweep.Starts.AddRange(sweep.Heads.Where(h => h.Offset >= _base && (h.Offset - _base) % Cluster == 0).Select(h => ((h.Offset - _base) / Cluster, h.Format)));
    }
}

/// <summary>Opens a volume whose first sector is damaged.</summary>
internal static class DamagedVolume
{
    /// <summary>By the spare header, or null. Every file is listed then, because Windows can no longer reach any of them.</summary>
    public static LostVolume? BySpareHeader(IBlockSource source)
    {
        // FAT32 and exFAT keep it near the beginning, NTFS in the last sector. In this order an old one of another file
        // system is not taken by mistake: formatting writes over the beginning, but seldom over the end.
        foreach (long at in new[] { 12 * 512L, 12 * 4096L, 6 * 512L, 6 * 4096L, source.Length - 512, source.Length - 4096 })
        {
            if (at <= 0) continue;
            var header = new byte[512];
            source.Read(at, header);
            if (header[510] != 0x55 || header[511] != 0xAA) continue;
            try
            {
                LostVolume? volume = Encoding.ASCII.GetString(header, 3, 8) switch
                {
                    "EXFAT   " => new ExFatVolume(source, header),
                    "NTFS    " => new NtfsVolume(source, header),
                    _ => FatVolume.Looks(header) ? new FatVolume(source, header) : null,
                };
                if (volume is null) continue;
                volume.AlsoExisting = true;
                return volume;
            }
            catch (IOException) { /* the tables are damaged as well */ }
        }
        return null;
    }
}
