# What does reading each sensor cost a game? Needs administrator rights.
# A light game without a window draws about 400 pictures a second. Next to it another process reads one device after the
# other, 100 ms apart, and notes when. Pictures drawn during a reading are compared with the quiet ones around it.
param([int]$Seconds = 90, [string]$Log = "$env:TEMP\volt-sensor-cost.log")
. "$PSScriptRoot\quiet.ps1"
$here = Split-Path $MyInvocation.MyCommand.Path; $work = "$env:TEMP\volt-sensor-cost"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\game", "$work\poll" -Force | Out-Null
Copy-Item "$here\fakegame\game.csproj.txt" "$work\game\game.csproj"
@'
using System.Diagnostics; using System.Runtime.InteropServices; using Vortice.Direct3D; using Vortice.Direct3D11; using Vortice.DXGI;
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr l);
D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out ID3D11Device dev, out ID3D11DeviceContext ctx).CheckError();
using var f = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
using var sc = f.CreateSwapChainForHwnd(dev, CreateWindowExW(0x08000080, "STATIC", "fake", 0x80000000, 0, 0, 320, 200, 0, 0, 0, 0), new SwapChainDescription1 { Width = 320, Height = 200, Format = Format.B8G8R8A8_UNorm, BufferCount = 2, BufferUsage = Usage.RenderTargetOutput, SampleDescription = new(1, 0), SwapEffect = SwapEffect.FlipDiscard });
using var rt = dev.CreateRenderTargetView(sc.GetBuffer<ID3D11Texture2D>(0));
double seconds = double.Parse(args[0]); var log = new List<(long, long)>(200000); long begin = Stopwatch.GetTimestamp(), last = begin; ulong x = 1;
while (Stopwatch.GetElapsedTime(begin).TotalSeconds < seconds)
{
    for (int i = 0; i < 1_600_000; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; } // the same work every time
    ctx.ClearRenderTargetView(rt, new Vortice.Mathematics.Color4(0.1f, 0.2f, x % 7 * 0.1f)); sc.Present(0, PresentFlags.None);
    long now = Stopwatch.GetTimestamp(); log.Add((last, now)); last = now;
}
File.WriteAllLines(args[1], log.Select(l => $"{l.Item1};{l.Item2}"));
'@ | Set-Content "$work\game\Program.cs" -Encoding utf8
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>poll</AssemblyName><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><PackageReference Include="LibreHardwareMonitorLib" Version="0.9.6"/></ItemGroup></Project>' | Set-Content "$work\poll\poll.csproj" -Encoding utf8
@'
using System.Diagnostics; using LibreHardwareMonitor.Hardware;
if (args[0] == "report")
{
    double f = Stopwatch.Frequency / 1000.0;
    var frames = File.ReadLines(args[1]).Select(l => l.Split(';')).Select(p => (A: long.Parse(p[0]), B: long.Parse(p[1]))).ToArray();
    var polls = File.ReadLines(args[2]).Select(l => l.Split(';')).Select(p => (Name: p[0], A: long.Parse(p[1]), B: long.Parse(p[2]))).ToArray();
    double normal = Median(frames.Select(x => (x.B - x.A) / f));
    Console.WriteLine($"{frames.Length} pictures, usual {normal:0.00} ms, longest {frames.Max(x => (x.B - x.A) / f):0.0} ms");
    double Median(IEnumerable<double> v) { var s = v.Order().ToArray(); return s.Length == 0 ? 0 : s[s.Length / 2]; }
    foreach (var g in polls.GroupBy(p => p.Name))
    {
        var cost = new List<double>(); var worst = new List<double>(); int i = 0;
        foreach (var p in g)
        {
            while (i < frames.Length && frames[i].B < p.A) i++;
            double extra = 0, max = 0; bool any = false;
            for (int k = i; k < frames.Length && frames[k].A < p.B; k++) { double ms = (frames[k].B - frames[k].A) / f; extra += ms - normal; max = Math.Max(max, ms); any = true; }
            if (any) { cost.Add(extra); worst.Add(max); }
        }
        if (cost.Count == 0) { Console.WriteLine($"{g.Key,-44} no picture during it"); continue; }
        Console.WriteLine($"{g.Key,-44} reading {Median(g.Select(p => (p.B - p.A) / f)),7:0.0} ms | game loses {Median(cost),6:0.00} ms per reading, average {cost.Average(),6:0.00} | longest picture: usual {Median(worst),5:0.0} ms, worst {worst.Max(),6:0.0} ms");
    }
    return;
}
var c = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsStorageEnabled = true, IsMemoryEnabled = true }; c.Open();
var all = new List<IHardware>(); void Add(IHardware h) { all.Add(h); foreach (var s in h.SubHardware) Add(s); } foreach (var h in c.Hardware) Add(h);
foreach (var h in all) h.Update();
File.WriteAllText(args[1] + ".ready", ""); var log = new List<string>(); var clock = Stopwatch.StartNew(); double seconds = double.Parse(args[0]);
while (clock.Elapsed.TotalSeconds < seconds)
{
    foreach (var h in all) { long a = Stopwatch.GetTimestamp(); h.Update(); log.Add($"{h.HardwareType} {h.Name};{a};{Stopwatch.GetTimestamp()}"); Thread.Sleep(100); }
    long q = Stopwatch.GetTimestamp(); Thread.Sleep(20); log.Add($"(nothing, for comparison);{q};{Stopwatch.GetTimestamp()}"); Thread.Sleep(100);
}
File.WriteAllLines(args[1], log); c.Close();
'@ | Set-Content "$work\poll\Program.cs" -Encoding utf8
foreach ($p in 'game', 'poll') { dotnet build "$work\$p\$p.csproj" -c Release -v q --nologo 2>&1 | Select-String ' error ' | Select-Object -First 3 | ForEach-Object Line }
$game = (Get-ChildItem "$work\game\bin" -Recurse -Filter voltfakegame.exe | Select-Object -First 1).FullName; $poll = (Get-ChildItem "$work\poll\bin" -Recurse -Filter poll.exe | Select-Object -First 1).FullName
$p = Start-Process $poll -ArgumentList "$($Seconds + 3)", "$work\polls.csv" -PassThru -WindowStyle Hidden
for ($i = 0; $i -lt 60 -and -not (Test-Path "$work\polls.csv.ready"); $i++) { Start-Sleep -Milliseconds 500 }
Start-Process $game -ArgumentList "$Seconds", "$work\frames.csv" -Wait -WindowStyle Hidden; $null = $p.WaitForExit(30000)
& $poll report "$work\frames.csv" "$work\polls.csv" | Set-Content $Log -Encoding utf8
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
