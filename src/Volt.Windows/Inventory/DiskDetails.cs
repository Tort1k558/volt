using System.Globalization;
using System.Management;

namespace Volt.Windows.Inventory;

/// <param name="Prefail">At its limit it announces a failure. Without this mark the limit only says "as old as planned": starts, hours, unloads.</param>
public sealed record SmartAttribute(int Id, string Name, int Value, int Worst, int Threshold, long Raw, bool Prefail = true)
{
    /// <summary>Normalised value at or below the vendor threshold means the drive itself considers the attribute failed.</summary>
    public bool Failing => Threshold > 0 && Value > 0 && Value <= Threshold;
    /// <summary>Raw counters that should stay zero on a healthy drive. Not 188 (command timeouts): cables cause it, and some makers pack several numbers into it.</summary>
    public bool Concerning => Raw > 0 && Id is 5 or 196 or 197 or 198 or 187;
}

public sealed class DiskDetail
{
    public string Model { get; set; } = "";
    public string Interface { get; set; } = "";
    public string MediaType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Health { get; set; } = "";
    public string Firmware { get; set; } = "";
    public int? Temperature { get; set; }
    public int? TemperatureMax { get; set; }
    public int? WearPercent { get; set; }
    public long? PowerOnHours { get; set; }
    /// <summary>The same number as the drive tells it, in whatever unit. Good only for telling whether it is still the same drive.</summary>
    public long? CounterHours { get; set; }
    public long? StartStopCycles { get; set; }
    public long? ReadErrorsUncorrected { get; set; }
    public long? WriteErrorsUncorrected { get; set; }
    public long? ReadErrorsTotal { get; set; }
    public bool? PredictFailure { get; set; }
    public List<SmartAttribute> Smart { get; set; } = [];
    public List<string> Volumes { get; set; } = [];
    public bool ReliabilityAvailable { get; set; }
    /// <summary>The drive's own counters of errors and wear were read. Without them there is only the word of Windows, which calls drives healthy that already lose data.</summary>
    public bool CountersRead => ReliabilityAvailable && (PowerOnHours ?? ReadErrorsTotal ?? ReadErrorsUncorrected ?? WriteErrorsUncorrected ?? WearPercent) is not null || Nvme is not null || Smart.Count > 0;
    public NvmeHealthLog? Nvme { get; set; }
    public int DiskNumber { get; set; } = -1;
    /// <summary>How the drive is connected; null when nobody tells.</summary>
    public DriveLink? Link { get; set; }
    /// <summary>What has become of the error counters since Volt knows the drive; null when it does not.</summary>
    public DriveTrend? Trend { get; set; }
    /// <summary>A part of the counters is from this earlier moment, because the drive no longer tells them; null when all are of now.</summary>
    public DateTime? ToldAt { get; set; }
}

/// <summary>
/// Disk details from Windows Storage (health, reliability counters) and, for SATA drives, the raw SMART table.
/// Reliability counters and SMART need administrator rights; without them only the basic data is filled.
/// Serial numbers are not read.
/// </summary>
public static class DiskDetails
{
    private const string Storage = @"\\.\root\Microsoft\Windows\Storage";

    /// <summary>
    /// Only flash memory wears out by writing. Windows says 0 for hard disks, and also for every SSD that does not tell its wear in a way
    /// Windows knows. "100 % left" would be a promise nobody has made. The drives are asked themselves then, see <see cref="SataWear"/> and
    /// <see cref="NvmeHealth"/>; there 0 is real.
    /// </summary>
    internal static int? WearOf(string mediaType, int? wear) => mediaType is "SSD" or "SCM" && wear > 0 ? wear : null;

    public static List<DiskDetail> Read()
    {
        // The tables of all SATA drives come in one question, and it may be answered while the drives are asked for the rest.
        var tables = Task.Factory.StartNew(ReadSmart, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var ids = DeviceIds();
        using var searcher = new ManagementObjectSearcher(Storage, "SELECT * FROM MSFT_PhysicalDisk");
        using var disks = searcher.Get();
        // Side by side: three sleeping hard disks need the time of one to wake up.
        var list = SideBySide(disks.Cast<ManagementObject>().ToList(), disk =>
        {
            using (disk)
            {
                var d = new DiskDetail
                {
                    Model = (disk["FriendlyName"]?.ToString() ?? "").Trim(),
                    SizeBytes = Convert.ToInt64(disk["Size"] ?? 0L, CultureInfo.InvariantCulture),
                    Interface = Convert.ToInt32(disk["BusType"] ?? 0, CultureInfo.InvariantCulture) switch { 7 => "USB", 8 => "RAID", 11 => "SATA", 17 => "NVMe", 10 => "SAS", 3 => "ATA", _ => "" },
                    MediaType = Convert.ToInt32(disk["MediaType"] ?? 0, CultureInfo.InvariantCulture) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "" },
                    Health = Convert.ToInt32(disk["HealthStatus"] ?? 5, CultureInfo.InvariantCulture) switch { 0 => "healthy", 1 => "warning", 2 => "critical", _ => "unknown" },
                    Firmware = (disk["FirmwareVersion"]?.ToString() ?? "").Trim(),
                    DiskNumber = int.TryParse(disk["DeviceId"]?.ToString(), out int number) ? number : -1,
                };
                if (d.Interface == "NVMe" && d.DiskNumber >= 0)
                {
                    try
                    {
                        d.Nvme = NvmeHealth.Read(d.DiskNumber);

                    }
                    catch (Exception) { /* needs administrator rights */ }
                }
                try
                {
                    foreach (ManagementObject r in disk.GetRelated("MSFT_StorageReliabilityCounter"))
                    {
                        using (r)
                        {
                            d.ReliabilityAvailable = true;
                            d.Temperature = PlausibleHeat(Int(r["Temperature"]));
                            d.TemperatureMax = PlausibleLimit(Int(r["TemperatureMax"]));
                            d.WearPercent = WearOf(d.MediaType, Int(r["Wear"]));
                            d.PowerOnHours = Long(r["PowerOnHours"]);
                            d.StartStopCycles = Long(r["StartStopCycleCount"]);
                            d.ReadErrorsUncorrected = Long(r["ReadErrorsUncorrected"]);
                            d.WriteErrorsUncorrected = Long(r["WriteErrorsUncorrected"]);
                            d.ReadErrorsTotal = Long(r["ReadErrorsTotal"]);
                        }
                    }
                }
                catch (ManagementException) { /* needs administrator rights */ }
                catch (UnauthorizedAccessException) { }

                if (d is { WearPercent: null, MediaType: "SSD", Interface: "SATA" or "ATA", DiskNumber: >= 0 })
                {
                    try { d.WearPercent = SataWear.Read(d.DiskNumber); } catch (Exception) { /* then it stays unknown */ }
                }

                if (d.Nvme is { } n)
                {
                    d.PowerOnHours = n.PowerOnHours;
                    d.WearPercent = n.PercentageUsed;
                    d.Temperature ??= PlausibleHeat(n.TemperatureC);
                }

                try { d.Link = DriveLinks.Read(d, ids.GetValueOrDefault(d.DiskNumber)); } catch (Exception) { /* then it stays unknown */ }

                return d;
            }
        });
        AttachSmart(list, tables.GetAwaiter().GetResult(), ids);
        foreach (var d in list) (d.CounterHours, d.PowerOnHours) = (d.PowerOnHours, HoursOf(d.PowerOnHours, d.Model, d.MediaType));
        AttachVolumes(list);
        lock (Told) Remember(list, d => ids.GetValueOrDefault(d.DiskNumber), DateTime.UtcNow, Told);
        DriveMemory.Note(list);
        return list;
    }

    /// <summary>Each on a thread of its own, the results in the order of the questions. The first error is thrown.</summary>
    internal static List<TOut> SideBySide<TIn, TOut>(IReadOnlyList<TIn> all, Func<TIn, TOut> ask) =>
        [.. Task.WhenAll(all.Select(one => Task.Factory.StartNew(() => ask(one), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))).GetAwaiter().GetResult()];

    /// <summary>What each drive has told last, as long as Volt runs. By the name Windows has for the device; it never leaves the memory.</summary>
    private static readonly Dictionary<string, (DiskDetail Disk, DateTime At)> Told = [];

    /// <summary>
    /// Errors while reading the counters are swallowed above, because most drives lack one kind of them or the rights are missing. But what
    /// a drive has told a while ago it can tell: when it is missing now, the drive has a fault, and its old numbers stay with their time.
    /// </summary>
    internal static void Remember(IReadOnlyList<DiskDetail> disks, Func<DiskDetail, string?> device, DateTime nowUtc, Dictionary<string, (DiskDetail Disk, DateTime At)> told)
    {
        foreach (var d in disks)
        {
            if (device(d) is not { Length: > 0 } id) continue;
            if (told.TryGetValue(id, out var last) && last.Disk is var old && Same(old, d))
            {
                bool lost = false;
                if (old.Smart.Count > 0 && d.Smart.Count == 0) { (d.Smart, d.PredictFailure, lost) = (old.Smart, old.PredictFailure, true); }
                if (old.Nvme is not null && d.Nvme is null) { (d.Nvme, lost) = (old.Nvme, true); }
                if (old.ReliabilityAvailable && !d.ReliabilityAvailable)
                {
                    (d.ReliabilityAvailable, lost) = (true, true);
                    (d.ReadErrorsUncorrected, d.WriteErrorsUncorrected, d.ReadErrorsTotal) = (old.ReadErrorsUncorrected, old.WriteErrorsUncorrected, old.ReadErrorsTotal);
                }
                if (old.Health != "unknown" && d.Health == "unknown") { (d.Health, lost) = (old.Health, true); }
                if (lost)
                {
                    d.WearPercent ??= old.WearPercent;
                    d.PowerOnHours ??= old.PowerOnHours;
                    d.CounterHours ??= old.CounterHours;
                    (d.Trend, d.ToldAt) = (old.Trend, last.At);
                    // With what it did tell this time: when that is missing as well at the next look, the newer and worse word counts.
                    told[id] = (d, last.At);
                    continue;
                }
            }
            told[id] = (d, nowUtc);
        }
    }

    /// <summary>A box for hard disks has one name for whatever is put into it, so the size has to fit too; a dying drive may not know it any more.</summary>
    private static bool Same(DiskDetail old, DiskDetail now) => old.Model == now.Model && (old.SizeBytes == now.SizeBytes || old.SizeBytes == 0 || now.SizeBytes == 0);

    /// <summary>
    /// SMART instance names look like "SCSI\Disk&amp;Ven_WDC&amp;Prod_WDS240G2G0A-00JH\5&amp;..."; the product id is truncated
    /// to 16 characters, so the model must contain it.
    /// </summary>
    internal static bool Matches(string instance, string model)
    {
        static string Compact(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        int p = instance.IndexOf("Prod_", StringComparison.OrdinalIgnoreCase);
        if (p < 0) return false;
        string product = instance[(p + 5)..];
        int end = product.IndexOfAny(['\\', '&']);
        if (end >= 0) product = product[..end];
        string key = Compact(product);
        return key.Length >= 4 && Compact(model).Contains(key, StringComparison.Ordinal);
    }

    private static int? Int(object? o) => o is null ? null : Convert.ToInt32(o, CultureInfo.InvariantCulture);
    private static long? Long(object? o) => o is null ? null : Convert.ToInt64(o, CultureInfo.InvariantCulture);

    private sealed record SmartTable(List<SmartAttribute> Attributes, bool? Predict);

    private static Dictionary<string, SmartTable> ReadSmart()
    {
        var result = new Dictionary<string, SmartTable>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var thresholds = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            using (var s = new ManagementObjectSearcher(@"\\.\root\wmi", "SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictThresholds"))
            using (var c = s.Get())
                foreach (ManagementObject o in c) using (o) thresholds[o["InstanceName"]?.ToString() ?? ""] = (byte[])o["VendorSpecific"];
            var predict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            using (var s = new ManagementObjectSearcher(@"\\.\root\wmi", "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"))
            using (var c = s.Get())
                foreach (ManagementObject o in c) using (o) predict[o["InstanceName"]?.ToString() ?? ""] = o["PredictFailure"] is true;
            using (var s = new ManagementObjectSearcher(@"\\.\root\wmi", "SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData"))
            using (var c = s.Get())
            {
                foreach (ManagementObject o in c)
                {
                    using (o)
                    {
                        string name = o["InstanceName"]?.ToString() ?? "";
                        var data = (byte[])o["VendorSpecific"];
                        thresholds.TryGetValue(name, out var t);
                        result[name] = new SmartTable(ParseSmart(data, t), predict.TryGetValue(name, out bool p) ? p : null);
                    }
                }
            }
        }
        catch (ManagementException) { /* not elevated, or no SATA drives */ }
        catch (UnauthorizedAccessException) { }
        return result;
    }

    /// <summary>0 and below is "not known", and so are 127 and 255, the largest numbers of a byte. A drive at 0 degrees was shown as such.</summary>
    internal static int? PlausibleHeat(int? celsius) => celsius is > 0 and < 127 ? celsius : null;

    /// <summary>
    /// Hours, when they can be hours. Old hard disks of some makers count minutes, half minutes or seconds here, and some SSDs begin at a
    /// number far beyond their age; "run for 5900 years" is worse than "not known". SATA and NVMe are not 23 years old.
    /// </summary>
    internal static long? HoursOf(long? told, string model, string mediaType) =>
        told is not (>= 0 and <= 200_000) || mediaType != "SSD" && OtherUnits.IsMatch(model) ? null : told;
    private static readonly System.Text.RegularExpressions.Regex OtherUnits = new(@"^(TOSHIBA )?MK\d|^MAXTOR \d|^SAMSUNG S[PV]\d|^(HITACHI[ _])?DK2", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Parses the 512-byte ATA SMART data block: 30 entries of 12 bytes starting at offset 2.</summary>
    internal static List<SmartAttribute> ParseSmart(byte[] data, byte[]? thresholds)
    {
        var list = new List<SmartAttribute>();
        for (int i = 0; i < 30; i++)
        {
            int o = 2 + i * 12;
            if (o + 12 > data.Length) break;
            int id = data[o];
            if (id == 0) continue;
            long raw = 0;
            for (int k = 5; k >= 0; k--) raw = (raw << 8) | data[o + 5 + k];
            int threshold = 0;
            if (thresholds is not null)
                for (int j = 0; j < 30; j++)
                {
                    int to = 2 + j * 12;
                    if (to + 2 <= thresholds.Length && thresholds[to] == id) { threshold = thresholds[to + 1]; break; }
                }
            list.Add(new SmartAttribute(id, AttributeName(id), data[o + 3], data[o + 4], threshold, raw, (data[o + 1] & 1) != 0));
        }
        return list;
    }

    /// <summary>Some drives answer 255 for "not known". No drive is allowed to get that hot.</summary>
    internal static int? PlausibleLimit(int? limit) => limit is >= 40 and <= 120 ? limit : null;

    public static string AttributeName(int id) => id switch
    {
        1 => "Raw Read Error Rate", 2 => "Throughput Performance", 3 => "Spin-Up Time", 4 => "Start/Stop Count",
        5 => "Reallocated Sectors Count", 7 => "Seek Error Rate", 8 => "Seek Time Performance", 9 => "Power-On Hours",
        10 => "Spin Retry Count", 12 => "Power Cycle Count", 160 => "Uncorrectable Sector Count", 161 => "Valid Spare Blocks",
        163 => "Initial Bad Blocks", 164 => "Total Erase Count", 165 => "Max Erase Count", 166 => "Min Erase Count",
        167 => "Average Erase Count", 168 => "Max NAND Erase Count", 169 => "Remaining Life", 170 => "Available Reserved Space",
        171 => "Program Fail Count", 172 => "Erase Fail Count", 173 => "Wear Leveling Count", 174 => "Unexpected Power Loss",
        175 => "Power Loss Protection Failure", 177 => "Wear Range Delta", 180 => "Unused Reserved Blocks", 181 => "Program Fail Count",
        182 => "Erase Fail Count", 183 => "Runtime Bad Blocks", 184 => "End-to-End Error", 187 => "Reported Uncorrectable Errors",
        188 => "Command Timeout", 189 => "High Fly Writes", 190 => "Airflow Temperature", 191 => "G-Sense Error Rate",
        192 => "Power-off Retract Count", 193 => "Load/Unload Cycle Count", 194 => "Temperature", 195 => "Hardware ECC Recovered",
        196 => "Reallocation Event Count", 197 => "Current Pending Sectors", 198 => "Offline Uncorrectable", 199 => "UDMA CRC Error Count",
        200 => "Write Error Rate", 202 => "Percent Lifetime Remaining", 206 => "Flying Height", 220 => "Disk Shift",
        222 => "Loaded Hours", 223 => "Load Retry Count", 224 => "Load Friction", 226 => "Load-in Time", 230 => "Drive Life Protection",
        231 => "SSD Life Left", 232 => "Endurance Remaining", 233 => "Media Wearout Indicator", 234 => "Average Erase Count",
        235 => "Good Block Count", 240 => "Head Flying Hours", 241 => "Total LBAs Written", 242 => "Total LBAs Read",
        244 => "Average Erase Count", 245 => "Max Erase Count", 246 => "Total Erase Count", 248 => "Remaining Life",
        _ => "Vendor specific",
    };

    /// <summary>
    /// Windows names a drive by its place in the PC, and SMART by the same name with "_0" behind it. Used here only to
    /// tell drives apart and to find their slot, and forgotten afterwards: for USB drives the name may contain a serial number.
    /// </summary>
    private static Dictionary<int, string> DeviceIds()
    {
        var ids = new Dictionary<int, string>();
        try
        {
            using var s = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Index, PNPDeviceID FROM Win32_DiskDrive");
            using var drives = s.Get();
            foreach (ManagementObject o in drives) using (o) if (o["PNPDeviceID"]?.ToString() is { Length: > 0 } id) ids[Convert.ToInt32(o["Index"], CultureInfo.InvariantCulture)] = id;
        }
        catch (ManagementException) { }
        return ids;
    }

    private static void AttachSmart(List<DiskDetail> disks, Dictionary<string, SmartTable> smart, Dictionary<int, string> ids)
    {
        if (smart.Count == 0) return;
        foreach (var d in disks)
        {
            if (InstanceOf([.. smart.Keys], ids.GetValueOrDefault(d.DiskNumber), d.Model, disks.Count(x => x.Model == d.Model)) is not { } instance) continue;
            d.Smart = smart[instance].Attributes;
            d.PredictFailure = smart[instance].Predict;
            if (d.PowerOnHours is null && d.Smart.FirstOrDefault(a => a.Id == 9) is { } hours) d.PowerOnHours = hours.Raw & 0xFFFFFFFF;
        }
    }

    /// <summary>
    /// Which SMART table belongs to a drive. By model alone two equal drives would both show the first one's, and a dying drive
    /// would look healthy. The model decides only where it leaves no doubt; otherwise nothing is shown.
    /// </summary>
    internal static string? InstanceOf(IReadOnlyList<string> instances, string? deviceId, string model, int sameModel)
    {
        if (deviceId is not null && instances.FirstOrDefault(i => i.Equals(deviceId, StringComparison.OrdinalIgnoreCase) || i.StartsWith(deviceId + "_", StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        var alike = instances.Where(i => Matches(i, model)).ToList();
        return sameModel == 1 && alike.Count == 1 ? alike[0] : null;
    }

    private static void AttachVolumes(List<DiskDetail> disks)
    {
        try
        {
            using var s = new ManagementObjectSearcher(Storage, "SELECT DriveLetter, DiskNumber FROM MSFT_Partition WHERE DriveLetter <> 0");
            using var parts = s.Get();
            foreach (ManagementObject p in parts)
            {
                using (p)
                {
                    char letter = Convert.ToChar(p["DriveLetter"], CultureInfo.InvariantCulture);
                    int number = Convert.ToInt32(p["DiskNumber"], CultureInfo.InvariantCulture);
                    if (letter == '\0') continue;
                    disks.FirstOrDefault(d => d.DiskNumber == number)?.Volumes.Add($"{letter}:");
                }
            }
        }
        catch (ManagementException) { }
    }
}
