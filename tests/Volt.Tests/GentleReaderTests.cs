using Volt.Windows.Recovery;

namespace Volt.Tests;

public class GentleReaderTests
{
    /// <summary>A pretended drive whose bytes tell their own place.</summary>
    private sealed class Dying(params (long From, long To)[] bad)
    {
        public int Failed;
        public bool Alive = true;
        public readonly Dictionary<long, int> Tried = [];
        public static byte At(long place) => (byte)(place / 512 * 31 % 251 + 1);
        public GentleReader Reader => field ??= new((offset, buffer) =>
        {
            long end = offset + buffer.Length;
            if (!Alive || bad.Any(b => offset < b.To && end > b.From))
            {
                Failed++;
                if (buffer.Length <= 4096) Tried[offset] = Tried.GetValueOrDefault(offset) + 1;
                throw new IOException("bad");
            }
            for (int i = 0; i < buffer.Length; i++) buffer[i] = At(offset + i);
        }, () => Alive);

        /// <summary>Reads a range in pieces and returns how many bytes were right.</summary>
        public long Read(long from, long to, int piece = 4 << 20)
        {
            var buffer = new byte[piece];
            long right = 0;
            for (long at = from; at < to; at += piece)
            {
                var part = buffer.AsSpan(0, (int)Math.Min(piece, to - at));
                Reader.Read(at, part);
                for (int i = 0; i < part.Length; i += 512) if (part[i] == At(at + i)) right += 512; else Assert.Equal(0, part[i]);
            }
            return right;
        }
    }

    private const long Mb = 1 << 20;

    [Fact]
    public void A_large_damaged_zone_is_leapt_over()
    {
        var drive = new Dying((40 * Mb, 296 * Mb)); // 256 MB
        long right = drive.Read(0, 400 * Mb);
        Assert.Equal(144 * Mb, right);
        // One attempt for each piece of 4 MB, and a few more to find the beginning. Halving down to the sector took 2047 for each.
        Assert.InRange(drive.Failed, 60, 130);
        int before = drive.Failed;
        Assert.Equal(144 * Mb, drive.Read(0, 400 * Mb)); // a second pass costs the drive nothing
        Assert.Equal(before, drive.Failed);
    }

    [Fact]
    public void Around_a_single_damaged_place_little_is_lost_and_a_saved_file_gets_all_there_is()
    {
        var drive = new Dying((10 * Mb + 5000, 10 * Mb + 5100));
        Assert.Equal(20 * Mb - GentleReader.Coarse, drive.Read(0, 20 * Mb));
        Assert.InRange(drive.Failed, 1, 8);
        drive.Reader.Closely = true;
        Assert.Equal(20 * Mb - 4096, drive.Read(0, 20 * Mb, 1 << 20)); // only the sector itself is missing
        int before = drive.Failed;
        Assert.Equal(20 * Mb - 4096, drive.Read(0, 20 * Mb, 1 << 20));
        Assert.Equal(before, drive.Failed);
        Assert.All(drive.Tried.Values, n => Assert.Equal(1, n)); // no place is tried twice in the smallest pieces
    }

    /// <summary>
    /// Every attempt costs a dying drive seconds. Three megabytes that it does not give were tried in 768 pieces of 4 KB and all the
    /// larger ones above them, for a file that is damaged anyway.
    /// </summary>
    [Theory]
    [InlineData(3 * 1048576, 1 << 20)]
    [InlineData(3 * 1048576, 64 << 10)]
    [InlineData(40 * 1048576, 1 << 20)]
    public void A_long_dead_zone_is_not_tried_piece_by_piece_when_a_file_is_saved(int zone, int piece)
    {
        long from = 10 * Mb + 12288, to = from + zone + 4096;
        var drive = new Dying((from, to));
        drive.Reader.Closely = true;
        Assert.Equal(60 * Mb - (to - from), drive.Read(0, 60 * Mb, piece)); // everything around it comes back, up to the last sector
        Assert.True(drive.Failed <= zone / 16384 + 48, $"{drive.Failed} attempts");
        Assert.All(drive.Tried.Values, n => Assert.Equal(1, n));
    }

    /// <summary>The first form of this called itself for ever here, and the whole program would have ended while saving.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4096)]
    [InlineData(16384)]
    public void A_dead_zone_that_ends_with_a_piece_is_left_behind(int more)
    {
        var drive = new Dying((10 * Mb, 11 * Mb + more), (11 * Mb + 40960, 11 * Mb + 45056), (12 * Mb - 4096, 12 * Mb));
        drive.Reader.Closely = true;
        Assert.Equal(19 * Mb - more - 8192, drive.Read(0, 20 * Mb, 1 << 20));
    }

    [Fact]
    public void Short_damage_with_sound_places_between_is_still_taken_apart()
    {
        var drive = new Dying([.. Enumerable.Range(0, 100).Select(i => (5 * Mb + i * 12288L, 5 * Mb + i * 12288L + 4096))]);
        drive.Reader.Closely = true;
        Assert.Equal(20 * Mb - 100 * 4096, drive.Read(0, 20 * Mb, 1 << 20));
    }

    [Fact]
    public void It_can_be_asked_what_became_of_a_place()
    {
        var drive = new Dying((10 * Mb + 5000, 10 * Mb + 5100));
        Assert.Equal(Reading.Fine, drive.Reader.How(0, 20 * Mb)); // nothing was tried yet
        drive.Read(0, 20 * Mb);
        Assert.Equal((Reading.Leapt, Reading.Leapt, Reading.Fine, Reading.Fine), (drive.Reader.How(10 * Mb, 1), drive.Reader.How(9 * Mb, 2 * Mb), drive.Reader.How(10 * Mb - 4096, 4096), drive.Reader.How(10 * Mb + GentleReader.Coarse, 4096)));
        drive.Reader.Closely = true;
        drive.Read(0, 20 * Mb);
        Assert.Equal(Reading.Dead, drive.Reader.How(10 * Mb + 4096, 4096));
    }

    [Fact]
    public void Many_scattered_places_keep_their_order()
    {
        var random = new Random(3);
        var bad = Enumerable.Range(0, 200).Select(_ => { long at = random.Next(0, 64 << 20); return (at, at + random.Next(1, 200_000)); }).ToArray();
        var drive = new Dying(bad);
        drive.Reader.Closely = true;
        long first = drive.Read(0, 64 * Mb), second = drive.Read(0, 64 * Mb, 700 * 512);
        Assert.Equal(first, second);
        long lost = Enumerable.Range(0, (int)(64 * Mb / 4096)).Count(k => bad.Any(b => b.Item1 < (k + 1) * 4096L && b.Item2 > k * 4096L)) * 4096L;
        // Sound places shorter than 16 KB inside of a long dead zone may be passed over: three sectors here, for an eighth of the attempts.
        Assert.InRange(first, 64 * Mb - lost - 5 * 4096, 64 * Mb - lost);
    }

    [Fact]
    public void A_drive_that_is_gone_is_no_damaged_place()
    {
        var drive = new Dying { Alive = false };
        Assert.Throws<DriveGoneException>(() => drive.Read(0, Mb));
        Assert.Equal(1, drive.Failed);
    }
}
