using Volt.Windows.Inventory;

namespace Volt.Tests;

public class DiskTests
{
    [Fact]
    public void Nvme_health_log_is_decoded()
    {
        var log = new byte[512];
        log[0] = 0; BitConverter.GetBytes((ushort)(273 + 46)).CopyTo(log, 1); log[3] = 100; log[4] = 1; log[5] = 8;
        BitConverter.GetBytes(38_800_000UL).CopyTo(log, 48);   // data units written: 38.8M × 512 000 B ≈ 19.87 TB
        BitConverter.GetBytes(4364UL).CopyTo(log, 128);
        BitConverter.GetBytes(20UL).CopyTo(log, 144);
        var h = NvmeHealth.Parse(log);
        Assert.Equal(46, h.TemperatureC);
        Assert.Equal(8, h.PercentageUsed);
        Assert.Equal(4364, h.PowerOnHours);
        Assert.Equal(20, h.UnsafeShutdowns);
        Assert.Equal(19.87, h.DataWrittenTB, 2);
        Assert.False(h.HasCriticalWarning);
    }

    [Fact]
    public void Sata_smart_block_is_decoded_with_thresholds()
    {
        var data = new byte[512];
        var thresholds = new byte[512];
        void Attr(int slot, int id, int value, int worst, long raw, int threshold)
        {
            int o = 2 + slot * 12;
            data[o] = (byte)id; data[o + 3] = (byte)value; data[o + 4] = (byte)worst;
            for (int k = 0; k < 6; k++) data[o + 5 + k] = (byte)(raw >> (8 * k));
            thresholds[o] = (byte)id; thresholds[o + 1] = (byte)threshold;
        }
        Attr(0, 5, 100, 100, 12, 10);
        Attr(1, 9, 82, 82, 13155, 0);
        Attr(2, 1, 40, 40, 0, 51);
        var list = DiskDetails.ParseSmart(data, thresholds);
        Assert.Equal(3, list.Count);
        Assert.True(list[0].Concerning);       // reallocated sectors > 0
        Assert.Equal(13155, list[1].Raw);
        Assert.True(list[2].Failing);          // value 40 ≤ threshold 51
    }

    [Theory]
    [InlineData(@"SCSI\Disk&Ven_WDC&Prod_WDS240G2G0A-00JH\5&2b6&0", "WDC WDS240G2G0A-00JH30", true)]
    [InlineData(@"SCSI\Disk&Ven_HGST&Prod_HTS545050B7E660\5&2b6&0", "HGST HTS545050B7E660", true)]
    [InlineData(@"SCSI\Disk&Ven_HGST&Prod_HTS545050B7E660\5&2b6&0", "WDC WDS240G2G0A-00JH30", false)]
    public void Smart_instance_is_matched_to_the_model(string instance, string model, bool expected) =>
        Assert.Equal(expected, DiskDetails.Matches(instance, model));
}
