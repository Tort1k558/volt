using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Volt.Bench;
using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Windows.Inventory;

namespace Volt.Desktop.ViewModels;

public sealed record SpeedDrive(string Letter, string Model, string Interface, string Media, long Free, int Number = -1)
{
    /// <summary>A stick, a memory card or a USB drive. "Portable SSDs" are forged as well, and Windows takes some of them for ordinary drives.</summary>
    public bool Stick { get; init; }
    public string FileSystem { get; init; } = "";
    public DriveLink? Link { get; init; }
    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    public override string ToString() => string.Join("  ·  ", new[] { Letter, Model, string.Join(" ", new[] { Media, Interface }.Where(s => s.Length > 0)), Loc.F("ds.free", ValueFormatter.Bytes(Free, C)) }.Where(s => s.Length > 0));
}

/// <summary>One cell: the number in the chosen unit and a bar compared with the fastest line of the same kind.</summary>
public sealed record SpeedCell(string Value, double Bar, bool Active, bool Uneven) : SpokenRecord;

public sealed record SpeedRow(string Title, string Hint, SpeedCell Read, SpeedCell Write) : SpokenRecord
{
    public string AccessibleName => $"{Title}: {Read.Value} / {Write.Value}";
}

/// <summary>Drive speed with the four lines people know from CrystalDiskMark.</summary>
public sealed class DiskSpeedViewModel : PageViewModel
{
    public const string RunKind = "diskspeed";
    private sealed record Stored(string Model, string Letter, DiskSpeedResult Result);

    private IReadOnlyList<DiskSpeedLine> _lines = DiskPattern.Standard.Select(p => new DiskSpeedLine(p, null, null)).ToList();
    private CancellationTokenSource? _run;
    private Task _work = Task.CompletedTask;
    private DiskSpeedProgress? _progress;
    private DiskSpeedResult? _result;
    private (DateTime At, DiskSpeedResult Result)? _previous;
    private SpeedDrive? _drive, _measured;
    private string? _wanted;
    private int _unit, _size;
    private bool _write = true;
    private string _status = "";
    private double _percent;

    public DiskSpeedViewModel(MainViewModel main) : base(main)
    {
        StartCommand = new RelayCommand(() => _ = StartAsync(), () => !Running && Drive is not null && !Main.Stress.AnyRunning && !Main.Overclock.Tune.Running && !Main.IsRecording);
        StopCommand = new RelayCommand(() => _run?.Cancel(), () => Running);
        SizeCommand = new RelayCommand(() => _ = CheckSizeAsync(), () => StartCommand.CanExecute(null) && HasStick);
        CopyCommand = new RelayCommand(Copy, () => _result is not null);
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand SizeCommand { get; }

    private static System.Globalization.CultureInfo C => Loc.Instance.Localizer.Culture;
    public List<SpeedDrive> Drives { get; private set; } = [];
    public SpeedDrive? Drive { get => _drive; set { if (value is null || !Set(ref _drive, value)) return; _capacity = null; RaiseSize(); CommandManager.InvalidateRequerySuggested(); } }

    // ---- is a stick as large as it says? ----
    private CapacityResult? _capacity;
    public bool HasStick => Drive?.Stick == true;
    public bool HasCapacity => _capacity is not null;
    public string CapacityKind => _capacity?.Verdict switch { "ok" or "seen-ok" => "ok", "forged" or "seen-forged" => "bad", _ => "warn" };
    public string CapacityTitle => _capacity is not { } c ? "" : c.Verdict switch
    {
        "ok" => Loc.F("ds.size.ok", ValueFormatter.Bytes(c.Claimed, C)),
        "forged" => Loc.F("ds.size.forged", ValueFormatter.Bytes(c.Good, C), ValueFormatter.Bytes(c.Claimed, C)),
        "seen-ok" => Loc.F("ds.size.seen-ok", c.Marks),
        "seen-forged" => Loc.F("ds.size.seen-forged", ValueFormatter.Bytes(c.Good, C)),
        "seen-broken" => Loc.F("ds.size.seen-broken", c.Failed),
        _ => Loc.T("ds.size.broken"),
    };
    public string CapacityText => _capacity is not { } c ? "" : c.Verdict == "ok" ? Loc.F("ds.size.ok.text", c.Marks) : c.Verdict == "seen-ok" ? Loc.F("ds.size.seen-ok.text", ValueFormatter.Bytes(c.Good, C)) : Loc.F($"ds.size.{c.Verdict}.text", c.Failed, c.Marks);
    private void RaiseSize() { foreach (string p in new[] { nameof(HasStick), nameof(HasCapacity), nameof(CapacityKind), nameof(CapacityTitle), nameof(CapacityText) }) Raise(p); }

    internal async Task CheckSizeAsync()
    {
        if (Drive is not { Stick: true } drive || Running) return;
        using var source = new CancellationTokenSource();
        _run = source;
        _capacity = null;
        Percent = 0;
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
        try
        {
            string root = drive.Letter + "\\";
            bool empty = await Task.Run(() => RealCapacity.Empty(root));
            // Marks need a file system that reserves room without writing it; files can be read on any.
            if (empty && drive.FileSystem is not ("FAT32" or "exFAT")) { Status = Loc.T("ds.size.format"); return; }
            Status = Loc.T(empty ? "ds.size.running" : "ds.size.looking");
            void Tell(double p) => Ui(() => Percent = p * 100);
            var work = Task.Run(() => empty ? RealCapacity.Run(root, Tell, source.Token) : FilesInPlace.Look(root, new DriveInfo(root).TotalSize, Tell, source.Token));
            _work = work;
            _capacity = await work;
            Status = _capacity is null ? Loc.T("ds.size.notEmpty") : "";
        }
        catch (OperationCanceledException) { Status = Loc.T("ds.size.stopped"); }
        catch (NotEmptyException) { Status = Loc.T("ds.size.notEmpty"); }
        catch (Exception ex) { Status = Loc.F("ds.failed", ex.Message); }
        finally
        {
            _run = null;
            RaiseAll();
            RaiseSize();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>A pretended stick for design checks; no drive is touched.</summary>
    public void ShowStick(bool seen = false)
    {
        Drives = [new("E:", "Generic Flash Disk", "USB", "", 999_900_000_000) { Stick = true, FileSystem = "exFAT" }];
        Raise(nameof(Drives));
        Drive = Drives[0];
        _capacity = seen ? new(1L << 40, 22_700_000_000, 1840, 1791, "seen-forged") : new(1_000_000_000_000, 31_000_000_000, 234, 226, "forged");
        RaiseSize();
    }
    public string[] Sizes => [ValueFormatter.Bytes(1L << 30, C), ValueFormatter.Bytes(4L << 30, C)];
    public int SizeIndex { get => _size; set { if (value >= 0) Set(ref _size, value); } }
    public bool WithWrite { get => _write; set => Set(ref _write, value); }
    /// <summary>0 = MB/s, 1 = requests per second, 2 = time of one request.</summary>
    public int Unit { get => _unit; set { if (value >= 0 && Set(ref _unit, value)) Raise(nameof(Rows)); } }
    public bool Running => _run is not null;
    public bool Idle => !Running;
    public bool HasResult => _result is not null && !Running;
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }

    private string Show(DiskSpeedValue? v) => v is null ? "—" : Unit switch
    {
        1 => v.Iops.ToString("N0", C),
        2 => v.LatencyUs >= 1000 ? Loc.F("ds.ms", (v.LatencyUs / 1000).ToString("0.0", C)) : Loc.F("ds.us", v.LatencyUs.ToString("0", C)),
        _ => v.MBps.ToString(v.MBps >= 100 ? "N0" : "0.0", C),
    };

    public List<SpeedRow> Rows => _lines.Select(l =>
    {
        // Large blocks and small ones differ by a factor of a hundred; one common scale would hide the small ones.
        var same = _lines.Where(x => x.Pattern.Random == l.Pattern.Random).SelectMany(x => new[] { x.Read, x.Write }).Where(v => v is not null).Select(v => v!.MBps).DefaultIfEmpty(1).Max();
        SpeedCell Cell(DiskSpeedValue? v, bool write) => new(Show(v), v is null ? 0 : v.MBps / same * 100, _progress is { } p && p.Pattern == l.Pattern && p.Write == write, v?.Uneven == true);
        return new SpeedRow(Loc.T("ds.row." + l.Pattern.Id.Replace(' ', '.')), l.Pattern.Id, Cell(l.Read, false), Cell(l.Write, true));
    }).ToList();

    private string Verdict => _result is null || _measured is null ? "" : DiskSpeed.Judge(_measured.Interface, _measured.Media, _result);
    public string VerdictKind => Verdict switch { "ok" => "ok", "unknown" => "info", _ => "warn" };
    public string VerdictTitle => Verdict.Length == 0 ? "" : Loc.T($"ds.verdict.{Verdict}");
    private (DriveLink? Link, bool Encrypted, bool OldUsb) _circumstances;
    /// <summary>What Windows knows about why this drive is not faster.</summary>
    internal static string Cause(string verdict, DriveLink? link, bool encrypted, bool oldUsb = false)
    {
        string text = link is { State: not LinkState.Full } l ? " " + Loc.F("ds.link", l.Can, l.Now) : "";
        if (oldUsb) text += " " + Loc.T("ds.usb");
        return text + (encrypted && verdict is "slow" or "slowSmall" && encrypted ? " " + Loc.T("ds.encrypted") : "");
    }
    public string VerdictText => Verdict.Length == 0 ? "" : Text + Cause(Verdict, _circumstances.Link, _circumstances.Encrypted, _circumstances.OldUsb);
    private string Text => Verdict == "busy" ? Loc.F("ds.verdict.busy.text", _result!.Lines.Max(l => l.Read?.OthersMBps ?? 0).ToString("N0", C)) : Loc.T($"ds.verdict.{Verdict}.text");
    public string Compared
    {
        get
        {
            if (_result is null || _previous is not { } p || _result.Lines[0].Read is not { } now || p.Result.Lines[0].Read is not { } then) return "";
            if (now.Disturbed || then.Disturbed) return ""; // the difference would be about the other programs
            double change = (now.MBps / then.MBps - 1) * 100;
            string date = p.At.ToLocalTime().ToString("d", C);
            return Math.Abs(change) < 10 ? Loc.F("ds.same", date) : Loc.F(change < 0 ? "ds.slower" : "ds.faster", date, Math.Abs(change).ToString("0", C));
        }
    }
    public string WrittenText => _result is null ? "" : Loc.F("ds.written", (_result.WrittenBytes / 1e9).ToString("0.0", C));

    /// <summary>Opens the page with the drive of the given letter.</summary>
    public void Choose(string? letter) { _wanted = letter; Select(); }
    private void Select()
    {
        if (_wanted is null || Drives.FirstOrDefault(d => d.Letter.Equals(_wanted, StringComparison.OrdinalIgnoreCase)) is not { } d) return;
        Drive = d;
        _wanted = null;
    }

    public override void OnShown() { if (!Running) _ = LoadAsync(); }

    private async Task LoadAsync()
    {
        var drives = await Task.Run(() =>
        {
            List<DiskDetail> disks;
            try { disks = DiskDetails.Read(); } catch (Exception) { disks = []; }
            return DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady).Select(d =>
            {
                string letter = d.Name[..2];
                var disk = disks.FirstOrDefault(x => x.Volumes.Any(v => v.StartsWith(letter, StringComparison.OrdinalIgnoreCase)));
                return new SpeedDrive(letter, disk?.Model ?? "", disk?.Interface ?? "", disk?.MediaType ?? "", d.AvailableFreeSpace, disk?.DiskNumber ?? -1)
                {
                    Stick = (d.DriveType == DriveType.Removable || disk?.Interface == "USB") && !letter.Equals(Environment.SystemDirectory[..2], StringComparison.OrdinalIgnoreCase),
                    FileSystem = d.DriveFormat,
                    Link = disk?.Link,
                };
            }).ToList();
        });
        if (Running) return;
        string? keep = Drive?.Letter;
        Drives = drives;
        Raise(nameof(Drives));
        _drive = null;
        Drive = Drives.FirstOrDefault(d => d.Letter == keep) ?? Drives.FirstOrDefault(d => d.Letter == Environment.SystemDirectory[..2]) ?? Drives.FirstOrDefault();
        Select();
    }

    internal async Task StartAsync()
    {
        if (Drive is not { } drive) return;
        long size = SizeIndex == 1 ? 4L << 30 : 1L << 30;
        if (new DriveInfo(drive.Letter).AvailableFreeSpace < size + DiskSpeedOptions.Reserve) { Status = Loc.F("ds.space", ValueFormatter.Bytes(size + DiskSpeedOptions.Reserve, C)); return; }
        using var source = new CancellationTokenSource();
        _run = source;
        _result = null;
        _measured = drive;
        _previous = Previous(drive, size);
        _lines = DiskPattern.Standard.Select(p => new DiskSpeedLine(p, null, null)).ToList();
        Percent = 0;
        Status = Loc.T("ds.preparing");
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
        var started = DateTime.UtcNow;
        bool write = WithWrite;
        // On the system drive ordinary users may only write to their own folders.
        bool own = !Path.GetTempPath().StartsWith(drive.Letter, StringComparison.OrdinalIgnoreCase);
        string folder = own ? drive.Letter + @"\VoltDiskTest" : Path.GetTempPath();
        var work = Task.Run(() =>
        {
            try { return DiskSpeed.Run(folder, new DiskSpeedOptions { FileBytes = size, Write = write }, report: p => Ui(() => Advance(p)), token: source.Token); }
            finally { if (own) try { Directory.Delete(folder); } catch (IOException) { /* not empty: not ours alone */ } catch (UnauthorizedAccessException) { } }
        });
        _work = work;
        try
        {
            var result = await work;
            _circumstances = await Task.Run(() => (drive.Interface == "NVMe" ? LinkOf(drive.Number, drive.Model) : drive.Link, DriveEncryption.Protected(drive.Letter + "\\") == true, drive.Interface == "USB" && OverOldUsb(drive.Number)));
            _result = result;
            _lines = _result.Lines;
            Status = "";
            try { Services.Database.SaveRun(RunKind, started, $"{drive.Model} {drive.Letter}", JsonSerializer.Serialize(new Stored(drive.Model, drive.Letter, _result))); } catch (Exception) { /* history is optional */ }
        }
        catch (OperationCanceledException) { Status = Loc.T("ds.stopped"); }
        catch (Exception ex) { Status = Loc.F("ds.failed", ex.Message); }
        finally
        {
            _run = null;
            _progress = null;
            RaiseAll();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static bool OverOldUsb(int number)
    {
        try { return UsbLink.SlowDrives().Any(d => d.Number == number); }
        catch (Exception) { return false; } // an addition to the result
    }

    /// <summary>Asked right after the measurement, while the drive is awake: at rest the link may be slower.</summary>
    private static DriveLink? LinkOf(int number, string model)
    {
        if (number < 0) return null;
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(@"\\.\root\cimv2", $"SELECT PNPDeviceID FROM Win32_DiskDrive WHERE Index={number}");
            using var found = s.Get();
            return found.Cast<System.Management.ManagementObject>().Select(o => PciLink.OfDrive(o["PNPDeviceID"]?.ToString() ?? "") is { } l ? DriveLinks.Of(l, model) : null).FirstOrDefault();
        }
        catch (System.Management.ManagementException) { return null; }
    }

    private void Advance(DiskSpeedProgress p)
    {
        if (!Running) return;
        _progress = p;
        _lines = p.Lines;
        Percent = p.Done * 100;
        if (p.Pattern is { } x) Status = Loc.F(p.Write ? "ds.writing" : "ds.reading", Loc.T("ds.row." + x.Id.Replace(' ', '.')));
        Raise(nameof(Rows));
    }

    private (DateTime, DiskSpeedResult)? Previous(SpeedDrive drive, long size)
    {
        try
        {
            foreach (var run in Services.Database.ListRuns(RunKind).OrderByDescending(r => r.StartedUtc))
                if (JsonSerializer.Deserialize<Stored>(run.Json) is { } s && s.Letter == drive.Letter && s.Model == drive.Model && s.Result.FileBytes == size) return (run.StartedUtc, s.Result);
        }
        catch (Exception) { /* an unreadable old result is no result */ }
        return null;
    }

    private void Copy()
    {
        if (_result is null || _measured is null) return;
        static string N(DiskSpeedValue? v) => (v?.MBps.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) ?? "-").PadLeft(10);
        var lines = new List<string> { $"{_measured.Model} ({_measured.Media} {_measured.Interface}), {_measured.Letter}", $"{"MB/s",-14}{"Read",10}{"Write",10}" };
        lines.AddRange(_result.Lines.Select(l => $"{l.Pattern.Id,-14}{N(l.Read)}{N(l.Write)}"));
        lines.Add($"Volt {Volt.Desktop.Services.AppServices.AppVersion.Split('+')[0]}, {_result.FileBytes >> 30} GiB");
        try { Clipboard.SetText(string.Join(Environment.NewLine, lines)); Status = Loc.T("ds.copied"); } catch (Exception) { /* another program holds the clipboard */ }
    }

    /// <summary>Numbers of the reference PC for design checks; no drive is touched.</summary>
    public void ShowExample()
    {
        DiskSpeedValue V(double mb, int block, double us, bool uneven = false) => new(mb, mb * 1e6 / block, us, us * 2, uneven);
        _measured = Drive;
        _lines = [new(DiskPattern.Standard[0], V(3710, 1 << 20, 2260), V(3259, 1 << 20, 2568)), new(DiskPattern.Standard[1], V(2133, 1 << 20, 491), V(1978, 1 << 20, 530)), new(DiskPattern.Standard[2], V(113.5, 4096, 1154), V(249.7, 4096, 525)), new(DiskPattern.Standard[3], V(34.6, 4096, 118), V(66.3, 4096, 62, true))];
        _result = new(_lines, 1L << 30, 16_700_000_000);
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    public override void OnLanguageChanged() { Status = ""; base.OnLanguageChanged(); if (!Running) _ = LoadAsync(); }

    /// <summary>The test file must be gone before Volt ends.</summary>
    public void Shutdown()
    {
        _run?.Cancel();
        try { _work.Wait(TimeSpan.FromSeconds(8)); } catch (AggregateException) { /* cancelled */ }
    }
}
