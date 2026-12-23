using Volt.Bench;

/// <summary>"volt-cli diskspeed [folder] [read]": the four lines of CrystalDiskMark's default profile.</summary>
internal static class DiskSpeedCli
{
    public static int Run(string[] args)
    {
        string folder = args.Length > 0 ? args[0] : Path.GetTempPath();
        try
        {
            var r = DiskSpeed.Run(folder, new DiskSpeedOptions { Write = !args.Contains("read") });
            Console.WriteLine($"{"",-12} {"read MB/s",10} {"IOPS",9} {"us",8} | {"write MB/s",10} {"IOPS",9} {"us",8}");
            static string V(DiskSpeedValue? v) => v is null ? $"{"-",10} {"-",9} {"-",8}" : $"{v.MBps,10:0.0} {v.Iops,9:0} {v.LatencyUs,8:0.0}";
            foreach (var l in r.Lines) Console.WriteLine($"{l.Pattern.Id,-12} {V(l.Read)} | {V(l.Write)}");
            if (r.Lines.Any(l => l.Read?.Disturbed == true || l.Write?.Disturbed == true)) Console.WriteLine($"other programs used the drive meanwhile, up to {r.Lines.Max(l => Math.Max(l.Read?.OthersMBps ?? 0, l.Write?.OthersMBps ?? 0)):0} MB/s");
            Console.WriteLine($"written {r.WrittenBytes / 1e9:0.0} GB");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}