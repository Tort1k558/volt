# How much of a recording is left when the PC goes down in the middle of it? Needs administrator rights.
# A recording runs on a small virtual disk. Reading that disk sector by sector shows what has really arrived on it, without
# the caches of Windows: exactly what a blue screen or a power cut leaves. The copy is attached as a disk of its own, Windows
# repairs its file system as after a crash, and Volt opens the database.
param([Parameter(Mandatory)][string]$Libraries, [int]$Cuts = 4, [string]$Log = "$env:TEMP\volt-powerloss.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-powerloss"; $lines = @()
function Say($t) { $script:lines += "$t"; $script:lines | Set-Content $Log -Encoding utf8 }
function DiskPartRun([string[]]$c) { $f = "$work\dp.txt"; $c | Set-Content $f -Encoding ascii; & diskpart.exe /s $f | Out-String }
function Detach($file) { DiskPartRun "select vdisk file=`"$file`"", 'detach vdisk noerr' | Out-Null }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work, "$work\m", "$work\c", "$work\p" | Out-Null
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>powerloss</AssemblyName><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Reference Include="Volt.Storage"><HintPath>LIB\Volt.Storage.dll</HintPath></Reference><Reference Include="Volt.Core"><HintPath>LIB\Volt.Core.dll</HintPath></Reference><PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.*"/></ItemGroup></Project>'.Replace('LIB', $Libraries) | Set-Content "$work\p\powerloss.csproj" -Encoding utf8
@'
using Volt.Core.Model; using Volt.Storage;
if (args[0] == "write")
{
    // Like Volt: 170 sensors once a second and 100 pictures a second.
    var db = VoltDatabase.Open(args[1]); var rec = new SessionRecorder(db); var start = DateTime.UtcNow; var clock = System.Diagnostics.Stopwatch.StartNew();
    var metrics = Enumerable.Range(0, 170).Select(i => new MetricInfo($"m{i}", "d", $"M{i}", MetricKind.Other, "", "T")).ToList();
    rec.Start(new SessionInfo { Name = "cut", StartedUtc = start, PeriodMs = 1000 }, [new DeviceInfo("d", DeviceKind.Other, "D")], metrics);
    for (int s = 0; s < int.Parse(args[2]); s++)
    {
        rec.OnFrame(new Frame { Utc = DateTime.UtcNow, OffsetMs = clock.ElapsedMilliseconds, Readings = metrics.Select((_, i) => new Reading(i, s + i, SampleStatus.Ok)).ToArray() });
        for (int k = 0; k < 20; k++) { for (int j = 0; j < 5; j++) rec.OnPresentFrame(clock.Elapsed.TotalMilliseconds, 10, 5, 20, 5); Thread.Sleep(Math.Max(0, (int)(s * 1000 + (k + 1) * 50 - clock.ElapsedMilliseconds))); }
    }
    return 0;
}
long cut = long.Parse(args[2]);
try
{
    using var d = VoltDatabase.OpenOrRecover(args[1], out var moved); d.RecoverInterrupted();
    var s = d.ListSessions().FirstOrDefault(); var data = s is null ? null : d.LoadSession(s.Id);
    if (data is null || data.FrameUtcMs.Length == 0) Console.WriteLine("nothing left of the recording" + (moved is null ? "" : ", database damaged"));
    else Console.WriteLine($"lost {(cut - data.FrameUtcMs[^1]) / 1000.0:0.0} s before the cut; {data.FrameUtcMs.Length} s kept, {d.LoadPresentFrames(s!.Id).Count} pictures{(moved is null ? "" : ", database damaged")}");
}
catch (Exception e) { Console.WriteLine("cannot be opened: " + e.Message); }
return 0;
'@ | Set-Content "$work\p\Program.cs" -Encoding utf8
$b = dotnet build "$work\p\powerloss.csproj" -c Release -v q --nologo 2>&1; $exe = (Get-ChildItem "$work\p\bin" -Recurse -Filter powerloss.exe | Select-Object -First 1).FullName
if (-not $exe) { Say ($b | Select-String ' error ' | Select-Object -First 5 | Out-String); exit 1 }
$disk = "$work\a.vhd"; $copy = "$work\b.vhd"
DiskPartRun "create vdisk file=`"$disk`" maximum=160 type=fixed", "select vdisk file=`"$disk`"", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltcut', "assign mount=`"$work\m`"" | Out-Null
$number = (Get-Disk | Where-Object { $_.Location -eq $disk }).Number
if ($null -eq $number) { Say 'no virtual disk'; exit 1 }
$random = New-Object Random 5; $snaps = @()
try {
    $w = Start-Process $exe -ArgumentList 'write', "`"$work\m\data`"", '600' -PassThru -WindowStyle Hidden
    Start-Sleep 12
    foreach ($i in 1..$Cuts) {
        Start-Sleep -Milliseconds ($random.Next(3000, 9000))
        $snap = "$work\s$i.raw"; $at = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        $from = New-Object IO.FileStream("\\.\PhysicalDrive$number", [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite); $to = [IO.File]::Create($snap); $buffer = New-Object byte[] (1MB); $left = 160MB
        while ($left -gt 0) { $n = $from.Read($buffer, 0, [Math]::Min($buffer.Length, $left)); if ($n -le 0) { break }; $to.Write($buffer, 0, $n); $left -= $n }
        $from.Close(); $to.Close(); $snaps += , @($snap, $at, ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - $at))
    }
    Stop-Process -Id $w.Id -Force; Start-Sleep 1
}
finally { Detach $disk }
# A fixed virtual disk is the raw content plus 512 bytes at the end that describe it.
$end = New-Object byte[] 512; $f = [IO.File]::OpenRead($disk); $null = $f.Seek(-512, 'End'); $null = $f.Read($end, 0, 512); $f.Close()
foreach ($s in $snaps) {
    Remove-Item $copy -Force -ErrorAction SilentlyContinue; Move-Item $s[0] $copy; $f = [IO.File]::OpenWrite($copy); $null = $f.Seek(160MB, 'Begin'); $f.Write($end, 0, 512); $f.Close()
    DiskPartRun "select vdisk file=`"$copy`"", 'attach vdisk', 'select partition 1', 'remove all noerr', "assign mount=`"$work\c`"" | Out-Null
    try { Say "cut (copied in $($s[2]) ms): $(& $exe read "$work\c\data" $s[1])" } finally { DiskPartRun "select vdisk file=`"$copy`"", 'select partition 1', 'remove all noerr' | Out-Null; Detach $copy }
}
Say "virtual disks left: $(@(Get-Disk | Where-Object BusType -eq 'File Backed Virtual').Count)"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
