using System.Buffers.Binary;

namespace Volt.Windows.Recovery;

/// <summary>
/// One pass over the free space that collects every trace of earlier files: records of an NTFS file table, folders of FAT
/// and exFAT, and beginnings of known file types. Quick formatting writes new, empty tables but leaves the old ones lying
/// in what is free space from then on.
/// </summary>
internal sealed class FreeSweep
{
    /// <summary>Clusters that begin like a file of a known type.</summary>
    public List<(long Cluster, string Format)> Starts { get; } = [];
    /// <summary>Clusters that hold folder entries of the present kind of file system.</summary>
    public List<long> Folders { get; } = [];
    /// <summary>Places on the volume that look like records of an NTFS file table, with the number inside.</summary>
    public List<(long Offset, uint Number)> Records { get; } = [];
    /// <summary>Places that look like lists of contents of NTFS folders, which name the folders inside.</summary>
    public List<long> Indexes { get; } = [];
    public int Found => Starts.Count + Folders.Count + Records.Count;

    /// <summary>The usual size of an NTFS record; drives with sectors of 4096 bytes use larger ones and are not covered.</summary>
    public const int Record = 1024;

    public static FreeSweep Run(LostVolume volume, IBlockSource source, Action<double, int> progress, CancellationToken token)
    {
        var sweep = new FreeSweep();
        int cluster = volume.Cluster, per = Math.Max(1, (4 << 20) / cluster);
        var buffer = new byte[per * cluster];
        for (long first = 0; first < volume.Clusters; first += per)
        {
            token.ThrowIfCancellationRequested();
            progress((double)first / volume.Clusters, sweep.Found);
            int count = (int)Math.Min(per, volume.Clusters - first);
            bool any = false;
            for (int i = 0; i < count && !any; i++) any = volume.IsFree(first + i);
            if (!any) continue;
            long begin = volume.ClusterBase + first * cluster;
            source.Read(begin, buffer.AsSpan(0, count * cluster));
            for (int i = 0; i < count; i++)
            {
                if (!volume.IsFree(first + i)) continue;
                var data = buffer.AsSpan(i * cluster, cluster);
                if (FileCheck.Detect(data[..16]) is { } format && FileCheck.Searchable.Contains(format)) sweep.Starts.Add((first + i, format));
                else if (volume.IsFolder(data, first + i)) sweep.Folders.Add(first + i);
            }
            for (long at = (begin + Record - 1) / Record * Record; at + Record <= begin + count * cluster; at += Record)
            {
                var data = buffer.AsSpan((int)(at - begin), Record);
                uint sign = BinaryPrimitives.ReadUInt32LittleEndian(data);
                if (sign == 0x58444E49 && volume.IsFree((at - volume.ClusterBase) / cluster)) sweep.Indexes.Add(at);
                if (sign == 0x454C4946 && BinaryPrimitives.ReadUInt32LittleEndian(data[28..]) == Record && volume.IsFree((at - volume.ClusterBase) / cluster))
                    sweep.Records.Add((at, BinaryPrimitives.ReadUInt32LittleEndian(data[44..])));
            }
        }
        return sweep;
    }
}
