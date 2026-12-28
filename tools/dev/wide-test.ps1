# Does a search bring back as many files, byte by byte, as an older version did? Every other check looks at one thing and knows what
# it expects; 0.193 passed them all and lost more than half of the files on a drive nobody had thought of.
# Makes a virtual drive with a letter, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Cli, [string]$Fs = 'fat32', [string]$Unit = '4096', [string]$Lose = 'deleted', [string]$Than = '0.191.0', [int]$MayLose = 15, [switch]$BigRecords)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes a drive with a letter and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; fsutil behavior set DisableDeleteNotify 1 | Out-Null
$large = if ((Get-PSDrive D -ErrorAction SilentlyContinue).Free -gt (Get-PSDrive C).Free) { 'D:\w' } else { 'C:\w' }; New-Item -ItemType Directory C:\p, $large -Force | Out-Null
Invoke-WebRequest "https://github.com/$env:GITHUB_REPOSITORY/releases/download/v$Than-alpha.1/volt-cli-$Than-alpha.1-win-x64.zip" -OutFile C:\p\old.zip -UseBasicParsing; Expand-Archive C:\p\old.zip C:\p\old -Force
$old = (Get-ChildItem C:\p\old -Recurse -Filter volt-cli.exe | Select-Object -First 1).FullName; if (-not $old) { 'WRONG the older version could not be fetched'; exit 1 }
"create vdisk file=$large\t.vhd maximum=9000 type=expandable`nselect vdisk file=$large\t.vhd`nattach vdisk`ncreate partition primary`nformat fs=$Fs unit=$Unit quick`nassign letter=W" | Set-Content C:\p\dp.txt -Encoding ascii; diskpart /s C:\p\dp.txt | Select-Object -Last 1
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>disable</Nullable></PropertyGroup></Project>' | Set-Content C:\p\p.csproj
@"
using System.Security.Cryptography; using System.IO.Compression;
string H(string f) { using var s = File.OpenRead(f); return Convert.ToHexString(SHA256.HashData(s)); }
if (args[0] == "make") {
    var r = new Random(4); var pool = new byte[64 << 20]; r.NextBytes(pool); for (int i = 0; i + 1 < pool.Length; i++) if (pool[i] == 0xFF) pool[i + 1] = 0; string[] kinds = ["JPG", "JPG", "docx", "nef", "txt", "mp3", "pdf", "zip"]; var map = new Dictionary<string, string>();
    string Name(int i) => @"W:\Folder " + i / 350 + (i % 3 == 0 ? @"\Inner" : "") + @"\Some file " + i.ToString("00000") + "." + kinds[i % kinds.Length];
    void Put(int i) { string f = Name(i), k = kinds[i % kinds.Length]; Directory.CreateDirectory(Path.GetDirectoryName(f)); int size = r.Next(30_000, i % 40 == 0 ? 9_000_000 : 1_300_000); byte[] b;
        if (k is "docx" or "zip") { var m = new MemoryStream(); using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) foreach (var n in k == "docx" ? new[] { "[Content_Types].xml", "word/document.xml" } : ["a.bin", "b.bin"]) { using var e = z.CreateEntry(n).Open(); e.Write(pool, r.Next(pool.Length - size), size / 2); } b = m.ToArray(); }
        else { b = pool.AsSpan(r.Next(pool.Length - size), size).ToArray(); if (k == "txt") for (int q = 0; q < b.Length; q++) b[q] = (byte)(32 + b[q] % 90); byte[] h = k switch { "JPG" => [0xFF, 0xD8, 0xFF, 0xE0], "nef" => [0x4D, 0x4D, 0, 0x2A], "mp3" => [0x49, 0x44, 0x33, 3], "pdf" => "%PDF-1.7"u8.ToArray(), _ => [] }; h.CopyTo(b, 0); if (k == "JPG") { b[^2] = 0xFF; b[^1] = 0xD9; } if (k == "pdf") "%%EOF"u8.CopyTo(b.AsSpan(b.Length - 5)); }
        File.WriteAllBytes(f, b); map[f] = Convert.ToHexString(SHA256.HashData(b)); }
    for (int i = 0; i < 4200; i++) Put(i); Thread.Sleep(8000); for (int i = 0; i < 4200; i += 4) { File.Delete(Name(i)); map.Remove(Name(i)); } Thread.Sleep(8000); for (int i = 4200; i < 5600; i++) Put(i);
    File.WriteAllLines(@"C:\p\map.txt", map.Select(x => x.Value + "|" + x.Key)); Console.WriteLine("WIDE files " + map.Count + ", used " + (new DriveInfo("W").TotalSize - new DriveInfo("W").AvailableFreeSpace >> 20) + " MB"); return; }
var want = File.ReadAllLines(@"C:\p\map.txt").Select(l => l.Split('|')).ToList(); HashSet<string> Got(string d) => Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).AsParallel().Select(H).ToHashSet() : [];
var a = Got(args[1]); var c = Got(args[2]); Console.WriteLine(want.Count + " " + want.Count(w => a.Contains(w[0])) + " " + want.Count(w => c.Contains(w[0])) + " " + want.Count(w => a.Contains(w[0]) && !c.Contains(w[0])));
"@ | Set-Content C:\p\Program.cs
Remove-Item C:\p\old.zip; dotnet build C:\p\p.csproj -c Release -v q --nologo | Select-String ' error ' | Select-Object -First 3
# "format /L" makes records of 4096 bytes. 0.191 brought 1400 of 4550 files back from such a drive and took 16 minutes, so it is not asked again.
$records = @(); if ($BigRecords) { $records = @('/L'); format.com W: /FS:$Fs /A:$Unit /L /Q /Y /V:X | Out-Null; "$(fsutil fsinfo ntfsinfo W: | Where-Object { $_ -match 'Bytes Per FileRecord' })" }
$tool = (Get-ChildItem C:\p\bin -Recurse -Filter p.exe | Select-Object -First 1).FullName; & $tool make; Write-VolumeCache W; Start-Sleep 25
# diskpart wants 1024K where format wants 1M. When format refuses, nothing is lost and a search rightly finds nothing.
if ($Lose -eq 'formatted') { $said = format.com W: /FS:$Fs /A:$($Unit -replace '^1024K$', '1M') @records /Q /Y /V:X; if ($LASTEXITCODE -or (Test-Path 'W:\Folder 0')) { "WRONG the drive was not formatted: $($said | Select-Object -Last 1)"; '1 wrong'; exit 1 } } else { Remove-Item 'W:\Folder*' -Recurse -Force }; Write-VolumeCache W; Start-Sleep 10
$time = @{}; foreach ($v in $(if ($BigRecords) { 'new' } else { 'old', 'new' })) { $o = & $(if ($v -eq 'old') { $old } else { $Cli }) recover 'W:\' "$large\$v" noshadow $(if ($Lose -eq 'formatted') { 'content' }) 2>&1 | ForEach-Object { "$_" }; $time[$v] = if ("$o" -match 'in (\d+) ms') { [int]$Matches[1] / 1000 } else { -1 } }
$all, $a, $c, $less = "$(& $tool compare "$large\old" "$large\new")" -split ' ' | ForEach-Object { [int]$_ }
$good = $all -gt 4000 -and ($a -gt 0 -or $BigRecords -and $c -gt 4000) -and $c -ge $a - $MayLose -and $less -le $MayLose; $wrong = if ($good) { 0 } else { 1 }
if ($BigRecords) { "$(if ($good) { 'ok   ' } else { 'WRONG' }) $Fs $Unit with large records, ${Lose}: of $all files this version brings $c back in $($time['new']) s" }
else { "$(if ($good) { 'ok   ' } else { 'WRONG' }) $Fs $Unit, ${Lose}: of $all files $Than brings $a back in $($time['old']) s, this version $c in $($time['new']) s; $less only the older one" }
"$wrong wrong"
