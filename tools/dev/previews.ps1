# Which found pictures can be looked at before saving? Runs the preview of File recovery over real files, without a window.
# -Files: a folder with pictures, for example what raw-photos.py leaves in %TEMP%\volt-raw\files.
param([Parameter(Mandatory)][string]$Desktop, [Parameter(Mandatory)][string]$Files, [string]$Log = "$env:TEMP\volt-previews.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-previews"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work | Out-Null; Remove-Item $Log -ErrorAction SilentlyContinue
$references = -join ('Volt', 'Volt.Windows', 'Volt.Core' | ForEach-Object { '<Reference Include="{0}"><HintPath>{1}\{0}.dll</HintPath></Reference>' -f $_, $Desktop })
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup>$references</ItemGroup></Project>" | Set-Content "$work\p.csproj" -Encoding utf8
@'
using System.Diagnostics; using System.IO; using System.Windows.Media.Imaging; using Volt.Desktop.ViewModels; using Volt.Windows.Recovery;
using var o = new StreamWriter(args[1]) { AutoFlush = true }; var sums = new SortedDictionary<string, (int All, int Old, int New, double OldMs, double NewMs)>();
foreach (string path in Directory.GetFiles(args[0]).Order())
{
    byte[] data = File.ReadAllBytes(path); string name = Path.GetFileName(path), kind = Path.GetExtension(path)[1..].ToLowerInvariant();
    var file = new LostFile { Name = name, Size = data.Length, Source = LostSource.FileTable, Blocks = new MemorySource(data), Extents = [new(0, data.Length)] };
    // What it was until 0.126: the codecs of Windows alone.
    var w = Stopwatch.StartNew(); string before; try { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 640; i.StreamSource = new MemoryStream(data); i.EndInit(); before = $"{i.PixelWidth}x{i.PixelHeight}"; } catch (Exception e) { before = e.GetType().Name.Replace("Exception", ""); }
    double a = w.Elapsed.TotalMilliseconds; w.Restart(); var (picture, _) = RecoveryViewModel.Load(file); double b = w.Elapsed.TotalMilliseconds;
    var s = sums.GetValueOrDefault(kind); sums[kind] = (s.All + 1, s.Old + (before.Contains('x') && char.IsDigit(before[0]) ? 1 : 0), s.New + (picture is null ? 0 : 1), s.OldMs + a, s.NewMs + b);
    o.WriteLine($"{kind,-5} before {before,-14} {a,6:0} ms | now {(picture is null ? "none" : $"{picture.PixelWidth}x{picture.PixelHeight}"),-9} {b,5:0} ms | {name}");
}
foreach (var (k, s) in sums) o.WriteLine($"{k,-5} {s.All} files: before {s.Old} shown, {s.OldMs / s.All:0} ms each; now {s.New} shown, {s.NewMs / s.All:0} ms each");
o.WriteLine($"all: before {sums.Values.Sum(s => s.Old)}, now {sums.Values.Sum(s => s.New)} of {sums.Values.Sum(s => s.All)}");
'@ | Set-Content "$work\Program.cs" -Encoding utf8
$b = dotnet build "$work\p.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line | Set-Content $Log }
else { & (Get-ChildItem "$work\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName $Files $Log 2>&1 | Out-Null }
Get-Content $Log -Encoding UTF8; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
