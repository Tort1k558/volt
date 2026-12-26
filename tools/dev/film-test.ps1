# Do films come back whose pieces alternate with those of another film, as action and dash cameras write them? And does the quick
# search stay quick when films have lost their index? 0.186 answered the first question well and took 77 seconds for the second.
# Makes a virtual drive with a letter, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Cli, [string]$Letter = 'W', [int]$MostSeconds = 45)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes a drive with a letter and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue' # ffprobe complains about damaged pictures, which are to be expected here
$work = "$(if ((Get-PSDrive D -ErrorAction SilentlyContinue).Free -gt (Get-PSDrive C).Free) { 'D:' } else { 'C:' })\t\volt-film"; $disk = "$work\d.vhd"; $wrong = 0
# On the second drive of some servers a formatted virtual disk comes back full of zeros, like an SSD; the fixed ones lie on C:.
$fixed = 'C:\t\volt-film'; New-Item -ItemType Directory $fixed -Force | Out-Null
New-Item -ItemType Directory "$work\films", "$work\tool" -Force | Out-Null
foreach ($try in 1..3) { if (Get-Command ffmpeg -ErrorAction SilentlyContinue) { break }; choco install ffmpeg -y --no-progress | Out-Null; $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ";$env:Path" }
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { 'ffmpeg could not be installed'; exit 1 }
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>' | Set-Content "$work\tool\p.csproj"
@"
FileStream New(string path) => new(path, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough);
if (args[0] == "pairs") // from, to, KB at once: both films grow at the same time, each as fast as its size demands
    foreach (string i in Directory.GetFiles(args[1], "GX*.MP4").Order().Select(f => Path.GetFileNameWithoutExtension(f)[2..]))
    {
        using var a = File.OpenRead(Path.Combine(args[1], "GX" + i + ".MP4")); using var b = File.OpenRead(Path.Combine(args[1], "GL" + i + ".LRV"));
        using var x = New(Path.Combine(args[2], "GX" + i + ".MP4")); using var y = New(Path.Combine(args[2], "GL" + i + ".LRV"));
        long block = long.Parse(args[3]) << 10; var p = new byte[block]; var q = new byte[(int)Math.Max(65536, block * b.Length / a.Length / 65536 * 65536)]; int n, m;
        do { n = a.Read(p); x.Write(p, 0, n); m = b.Read(q); y.Write(q, 0, m); } while (n + m > 0);
    }
else // to: ten films of 2 GB that tell where their index should be, and it is not there
{
    var d = new byte[4 << 20]; new Random(1).NextBytes(d); var h = (byte[])d.Clone(); const long size = 2L << 30;
    new byte[] { 0, 0, 0, 16 }.CopyTo(h, 0); "ftypavc1\0\0\0\0"u8.CopyTo(h.AsSpan(4)); System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(16), (uint)(size - 100016)); "mdat"u8.CopyTo(h.AsSpan(20));
    for (int i = 0; i < 10; i++) { using var f = new FileStream(Path.Combine(args[1], "F" + i + ".MP4"), FileMode.Create, FileAccess.Write, FileShare.None, 1); f.Write(h); for (int k = 1; k < 512; k++) f.Write(d); }
}
"@ | Set-Content "$work\tool\Program.cs"
dotnet build "$work\tool" -c Release -v q --nologo | Select-String ' error ' | Select-Object -First 3
$tool = (Get-ChildItem "$work\tool\bin" -Recurse -Filter p.exe | Select-Object -First 1).FullName; $folder = "${Letter}:\DCIM\100GOPRO"
function New-Drive([int]$megabytes, [string]$kind, [string]$unit = '') { $script:disk = "$(if ($kind -eq 'fixed') { $fixed } else { $work })\d.vhd"; Run-DiskScript "create vdisk file=`"$disk`" maximum=$megabytes type=$kind", "select vdisk file=`"$disk`"", 'attach vdisk', 'create partition primary', "format fs=fat32 $unit quick", "assign letter=$Letter"; New-Item -ItemType Directory $folder -Force | Out-Null }
function Remove-Drive { Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $disk -Force -ErrorAction SilentlyContinue }
try {
    foreach ($codec in 'libx264', 'libx265') {
        foreach ($i in 1..3) {
            ffmpeg -loglevel error -y -f lavfi -i "testsrc2=size=1280x720:rate=30:duration=20,noise=alls=40:allf=t:all_seed=$i" -c:v $codec -preset ultrafast -b:v 24M "$work\films\GX01000$i.MP4"
            ffmpeg -loglevel error -y -f lavfi -i "testsrc2=size=640x360:rate=30:duration=20,noise=alls=40:allf=t:all_seed=$(10 + $i)" -c:v $codec -preset ultrafast -b:v 4M -f mp4 "$work\films\GL01000$i.LRV"
        }
        foreach ($case in @('deleted', 4096), @('deleted', 1000), @('formatted', 4096)) {
            New-Drive 1500 'fixed'; & $tool pairs "$work\films" $folder $case[1]; Write-VolumeCache $Letter; Start-Sleep 2
            if ($case[0] -eq 'deleted') { Remove-Item "$folder\*" } else { format.com "${Letter}:" /FS:FAT32 /Q /Y /V:X | Out-Null }; Write-VolumeCache $Letter; Start-Sleep 2
            $o = & $Cli recover "${Letter}:\" "$work\out" noshadow $(if ($case[0] -eq 'formatted') { 'content' }) 2>&1 | ForEach-Object { "$_" }
            $plays = 0; foreach ($f in Get-ChildItem "$work\out\files" -Recurse -File -ErrorAction SilentlyContinue) { $n = "$(ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of csv=p=0 $f.FullName 2>$null)" -replace '\D', ''; if ($n -and [int]$n -ge 590) { $plays++ } }
            # Every film once: a surplus is a film that was found twice.
            $good = $plays -ge $(if ($case[1] -lt 4096) { 5 } else { 6 }) -and ($o -match '^found 6 '); if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) $codec, $($case[0]), $($case[1]) KB at once: $plays of 6 films play; $(($o | Where-Object { $_ -match '^found' }) -replace '; trim.*', '')"
            Remove-Drive; Remove-Item "$work\out" -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
    # A card of 32 GB: clusters of 32 KB and sound. FAT32 forgets half of the place there, and 0.190 found no .LRV film again.
    Remove-Item "$work\films\*"
    foreach ($i in 10..15) {
        ffmpeg -loglevel error -y -f lavfi -i "testsrc2=size=1280x720:rate=30:duration=20,noise=alls=60:allf=t:all_seed=$i" -f lavfi -i "anoisesrc=duration=20:sample_rate=48000:seed=$i" -c:v libx264 -preset ultrafast -b:v 60M -c:a aac "$work\films\GX0100$i.mp4"
        ffmpeg -loglevel error -y -f lavfi -i "testsrc2=size=640x360:rate=30:duration=20,noise=alls=40:allf=t:all_seed=$(100 + $i)" -f lavfi -i "anoisesrc=duration=20:sample_rate=48000:seed=$(100 + $i)" -c:v libx264 -preset ultrafast -b:v 4M -c:a aac -f mp4 "$work\films\GL0100$i.LRV"
    }
    New-Drive 31000 'expandable' 'unit=32k'; & $tool pairs "$work\films" $folder 4096; Write-VolumeCache $Letter; Start-Sleep 2; Remove-Item "$folder\*"; Write-VolumeCache $Letter; Start-Sleep 2
    $o = & $Cli recover "${Letter}:\" "$work\out" noshadow 2>&1 | ForEach-Object { "$_" }; $back = @(Get-ChildItem "$work\out\files" -Recurse -File -ErrorAction SilentlyContinue)
    $plays = 0; foreach ($f in $back) { $n = "$(ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of csv=p=0 $f.FullName 2>$null)" -replace '\D', ''; if ($n -and [int]$n -ge 590) { $plays++ } }
    $good = $plays -eq 12 -and @($back | Where-Object { $_.Name -cmatch '^GX0100\d\d\.mp4$|^GL0100\d\d\.LRV$' }).Count -eq 12; if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) card of 32 GB, deleted: $plays of 12 films play; $(($o | Where-Object { $_ -match '^found' }) -replace '; trim.*', ''); $(($back | Select-Object -First 3 | ForEach-Object Name) -join ', ')"
    Remove-Drive; Remove-Item "$work\out" -Recurse -Force -ErrorAction SilentlyContinue
    # A full card: Windows puts the later pieces far away, also in front of the beginning. 0.187 brought 48 of these 60 back.
    Remove-Item "$work\films\*"
    foreach ($i in 10..39) {
        $s = 5 + ($i * 7) % 17
        ffmpeg -loglevel error -y -f lavfi -i "testsrc2=size=1280x720:rate=30:duration=$s,noise=alls=40:allf=t:all_seed=$i" -c:v libx264 -preset ultrafast -b:v 24M "$work\films\GX0100$i.MP4"
        ffmpeg -loglevel error -y -f lavfi -i "testsrc2=size=640x360:rate=30:duration=$s,noise=alls=40:allf=t:all_seed=$(100 + $i)" -c:v libx264 -preset ultrafast -b:v 4M -f mp4 "$work\films\GL0100$i.LRV"
    }
    foreach ($how in 'deleted', 'formatted') {
        New-Drive 4000 'fixed'; & $tool pairs "$work\films" $folder 4096; Write-VolumeCache $Letter; Start-Sleep 2
        if ($how -eq 'deleted') { Remove-Item "$folder\*" } else { format.com "${Letter}:" /FS:FAT32 /Q /Y /V:X | Out-Null }; Write-VolumeCache $Letter; Start-Sleep 2
        if ($how -eq 'deleted') {
            # Without enough time it has to say so; every film is either in one piece, put together or counted.
            $o = & $Cli recover "${Letter}:\" noshadow hurry 2>&1 | ForEach-Object { "$_" }; $left = if ("$o" -match 'films left (\d+)') { [int]$Matches[1] } else { -1 }
            $good = $left -gt 0 -and $left -lt 60; if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) full card in a hurry: $left films left; $(($o | Where-Object { $_ -match '^found' }) -replace '; trim.*', '')"
        }
        $o = & $Cli recover "${Letter}:\" "$work\out" noshadow $(if ($how -eq 'formatted') { 'content' }) 2>&1 | ForEach-Object { "$_" }
        $plays = 0; foreach ($f in Get-ChildItem "$work\out\files" -Recurse -File -ErrorAction SilentlyContinue) { $n = "$(ffprobe -v error -count_frames -select_streams v:0 -show_entries stream=nb_read_frames -of csv=p=0 $f.FullName 2>$null)" -replace '\D', ''; if ($n -and [int]$n -ge 145) { $plays++ } }
        $good = $plays -ge 57 -and ($o -match '^found 60 '); if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) full card, ${how}: $plays of 60 films play; $(($o | Where-Object { $_ -match '^found' }) -replace '; trim.*', ''); $((($o | Where-Object { $_ -match '^\s+(FileTable|Content) ' }) | ForEach-Object { $_.Trim() }) -join ', ')"
        Remove-Drive; Remove-Item "$work\out" -Recurse -Force -ErrorAction SilentlyContinue
    }
    New-Drive 30000 'expandable'; & $tool lost $folder; Remove-Item "$folder\*"; Write-VolumeCache $Letter; Start-Sleep 2
    $w = [Diagnostics.Stopwatch]::StartNew(); $o = & $Cli recover "${Letter}:\" noshadow 2>&1 | ForEach-Object { "$_" }; $s = [Math]::Round($w.Elapsed.TotalSeconds, 1)
    $good = $s -le $MostSeconds -and ($o -match '^found 10 '); if (-not $good) { $wrong++ }; "$(if ($good) { 'ok   ' } else { 'WRONG' }) ten films of 2 GB without an index: $s s, at most $MostSeconds; $(($o | Where-Object { $_ -match '^found' }) -replace '; trim.*', '')"
}
finally { Remove-Drive; Remove-Item $work, $fixed -Recurse -Force -ErrorAction SilentlyContinue }
"$wrong wrong"