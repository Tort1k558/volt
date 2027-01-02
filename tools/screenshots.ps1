# Makes the pictures of the README without showing a window. Needs administrator rights (temperatures, virtual disk).
# Everything in them is made up: the PC and its sensors, the crashes, the games drive and the deleted files. So a server can make them;
# its screen has to be larger than the window (Set-DisplayResolution -Width 1920 -Height 1080 -Force).
# -WithoutDisks: only the pages that need neither a virtual disk nor made-up folders.
# Usage: screenshots.ps1 -Volt <folder of a published Volt> -Python <python.exe> [-OutDir docs\screenshots]
param([Parameter(Mandatory)][string]$Volt, [Parameter(Mandatory)][string]$Python, [string]$OutDir = "$PSScriptRoot\..\docs\screenshots", [string]$Log = "$env:TEMP\volt-screenshots.log", [switch]$WithoutDisks)
$work = "$env:TEMP\volt-screenshots"; $env:VOLT_NO_ELEVATE = '1'; $env:PYTHONIOENCODING = 'utf-8'; Remove-Item $Log -ErrorAction SilentlyContinue
function Say($t) { "$t" | Add-Content $Log -Encoding utf8 }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\lost", "$work\volt-rec-mount" -Force | Out-Null
Copy-Item $Volt "$work\volt" -Recurse; Set-Content "$work\volt\portable.txt" ''; New-Item -ItemType Directory "$work\volt\data" -Force | Out-Null
[IO.File]::WriteAllText("$work\volt\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordIntroduced":true,"WelcomeDismissed":true}')
function Shot([string]$lang, [string]$pages, [string[]]$more = @()) {
    $a = @("--snapshot=$work\out-$lang", "--snapshot-pages=$pages", '--theme=dark', "--lang=$lang", '--size=1400x900') + $more
    if (-not ($more -like '--snapshot-wait=*')) { $a += '--snapshot-wait=12000' }
    $p = Start-Process "$work\volt\Volt.exe" -ArgumentList $a -PassThru -WindowStyle Hidden
    if (-not $p.WaitForExit(240000)) { Stop-Process -Id $p.Id -Force; Say "timeout: $pages" }
    if (Test-Path "$work\out-$lang\error.txt") { Say (Get-Content "$work\out-$lang\error.txt" -Raw); Remove-Item "$work\out-$lang\error.txt" }
}

if ($WithoutDisks) {
    foreach ($lang in 'ru', 'en') {
        Remove-Item "$work\volt\data\volt.db*" -Force -ErrorAction SilentlyContinue
        Shot $lang 'settings' '--demo', '--snapshot-wait=500'
        Shot $lang 'overview,stress,overlay,compare' '--snapshot-sensors'
        Shot $lang 'crashes,system' '--snapshot-example', '--snapshot-sensors', '--snapshot-wait=4000'
        Shot $lang 'sessions' '--snapshot-tab=0'
        Rename-Item "$work\out-$lang\sessions.png" 'stutters.png' -ErrorAction SilentlyContinue
        foreach ($f in Get-ChildItem "$work\out-$lang" -Filter *.png) { if ($f.BaseName -ne 'settings') { Copy-Item $f.FullName (Join-Path $OutDir "$($f.BaseName)-$lang.png") -Force; Say "$($f.BaseName)-$lang" } }
    }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
    exit
}

# A games drive. The files get their space without being written, on the drive with the most room, and are removed at the end.
$room = Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Sort-Object FreeSpace -Descending | Select-Object -First 1
$disk = "$($room.DeviceID)\volt-screenshots"; $withMap = $room.FreeSpace -gt 46GB
if (-not $withMap) { Say 'not enough room for the folder map; its pictures stay as they are' }
$sizes = [ordered]@{ 'Steam\steamapps\common\Space Explorer\world.pak' = 9.8; 'Steam\steamapps\common\Space Explorer\textures.pak' = 5.7; 'Steam\steamapps\common\Night Racer\tracks.bin' = 5.2; 'Steam\steamapps\common\Night Racer\cars.bin' = 2.9; 'Steam\steamapps\workshop\maps.zip' = 1.8
    'Epic\Island Builder\assets\main.ucas' = 6.7; 'Epic\Island Builder\assets\sound.ucas' = 1.2; 'Recordings\2026-11\race.mp4' = 2.4; 'Recordings\2026-10\boss.mp4' = 1.5; 'Emulators\images\collection.iso' = 3.6; 'Backups\saves.7z' = 0.7 }
if ($withMap) { New-Item -ItemType Directory "$disk\Games" -Force | Out-Null; foreach ($f in $sizes.Keys) { $path = "$disk\Games\$f"; New-Item -ItemType Directory (Split-Path $path) -Force | Out-Null; $s = [IO.File]::Create($path); $s.SetLength([long]($sizes[$f] * 1GB)); $s.Close() } }
$letter = 'V', 'W', 'X', 'Y' | Where-Object { -not (Test-Path "$($_):\") } | Select-Object -First 1

# Deleted holiday pictures on a small virtual flash drive.
$vhd = "$work\flash.vhd"; $dp = "$work\dp.txt"
function DiskPartRun([string[]]$c) { $c | Set-Content $dp -Encoding ascii; & diskpart.exe /s $dp | Out-Null }
@'
import os, sys, random
from PIL import Image, ImageDraw
random.seed(4); root = sys.argv[1]
def picture(path, sky, land, sun):
    im = Image.new('RGB', (1200, 800)); d = ImageDraw.Draw(im)
    for y in range(800): d.line([(0, y), (1200, y)], fill=tuple(int(a + (b - a) * y / 800) for a, b in zip(sky[0], sky[1])))
    d.ellipse([sun[0] - 60, sun[1] - 60, sun[0] + 60, sun[1] + 60], fill=(255, 236, 170))
    for k in range(3):
        pts = [(0, 800)]; h = 470 + k * 90
        for x in range(0, 1201, 100): pts.append((x, h + random.randint(-70, 70)))
        d.polygon(pts + [(1200, 800)], fill=tuple(int(c * (1 - k * 0.25)) for c in land))
    im.save(path, quality=90)
os.makedirs(root + '/Holiday'); os.makedirs(root + '/Documents')
looks = [(((40, 90, 170), (250, 190, 140)), (60, 90, 110), (820, 300)), (((90, 160, 230), (220, 240, 250)), (60, 130, 80), (300, 180)), (((30, 20, 70), (240, 120, 90)), (50, 40, 70), (600, 380))]
for i in range(18): picture(f'{root}/Holiday/IMG_{2041 + i}.jpg', *looks[i % 3])
for n, t in (('Budget.csv', 'Month;Rent;Food\n' * 400), ('Recipes.txt', 'Pancakes: 2 eggs, milk, flour\n' * 90), ('Notes.md', '# To do\n- call the bank\n' * 60)): open(f'{root}/Documents/{n}', 'w').write(t)
'@ | Set-Content "$work\lost.py" -Encoding utf8
DiskPartRun "create vdisk file=`"$vhd`" maximum=120 type=fixed", "select vdisk file=`"$vhd`"", 'attach vdisk', 'create partition primary', 'format fs=exfat quick label=voltshot', "assign mount=`"$work\volt-rec-mount`""
& $Python "$work\lost.py" "$work\volt-rec-mount" 2>&1 | ForEach-Object { Say $_ }
# Windows keeps new files in memory for a while; what is deleted before it has reached the drive cannot be recovered by anybody.
$volume = (Get-Volume | Where-Object FileSystemLabel -eq 'voltshot').Path; Write-VolumeCache -Path $volume
Remove-Item "$work\volt-rec-mount\Holiday", "$work\volt-rec-mount\Documents" -Recurse -Force; Write-VolumeCache -Path $volume; & $Python "$PSScriptRoot\dev\recovery-test.py" image "$work\volt-rec-mount" "$work\volt-rec-flash.img" 2>&1 | ForEach-Object { Say $_ }
DiskPartRun "select vdisk file=`"$vhd`"", 'detach vdisk'

# The page names this folder, and the one for temporary files has the name of the user in it.
$saved = "$env:SystemDrive\volt-recovered"; New-Item -ItemType Directory $saved -Force | Out-Null
foreach ($lang in 'ru', 'en') {
    Remove-Item "$work\volt\data\volt.db*" -Force -ErrorAction SilentlyContinue
    Shot $lang 'settings' '--demo', '--snapshot-wait=500'   # loads the two sample recordings in this language
    Shot $lang 'overview,stress,overlay,compare' '--snapshot-sensors'
    Shot $lang 'crashes,system' '--snapshot-example', '--snapshot-sensors', '--snapshot-wait=4000'
    Rename-Item "$work\out-$lang\crashes.png" 'bluescreen.png' -ErrorAction SilentlyContinue
    Shot $lang 'crashes' '--snapshot-crash=off-load', '--snapshot-wait=2000'
    Rename-Item "$work\out-$lang\crashes.png" 'poweroff.png' -ErrorAction SilentlyContinue
    Rename-Item "$work\out-$lang\bluescreen.png" 'crashes.png' -ErrorAction SilentlyContinue
    Shot $lang 'sessions' '--snapshot-tab=0'
    Rename-Item "$work\out-$lang\sessions.png" 'stutters.png' -ErrorAction SilentlyContinue
    Shot $lang 'diskspeed' '--snapshot-stick', '--snapshot-wait=1500'
    Rename-Item "$work\out-$lang\diskspeed.png" 'stick.png' -ErrorAction SilentlyContinue
    Shot $lang 'diskspeed' '--snapshot-long', '--snapshot-scroll=5000', '--snapshot-wait=1500'
    Rename-Item "$work\out-$lang\diskspeed.png" 'longcopy.png' -ErrorAction SilentlyContinue
    Shot $lang 'overclock' '--snapshot-card=nvidia', '--snapshot-wait=2000'
    Rename-Item "$work\out-$lang\overclock.png" 'gpu.png' -ErrorAction SilentlyContinue
    Shot $lang 'memory' '--snapshot-example', '--snapshot-cured', '--snapshot-wait=2000'
    Shot $lang 'drivers' '--snapshot-example', '--snapshot-wait=2000'
    Rename-Item "$work\out-$lang\overview.png" 'home.png' -ErrorAction SilentlyContinue
    Shot $lang 'overview' '--snapshot-sleep', '--snapshot-sensors', '--snapshot-wait=4000'
    Rename-Item "$work\out-$lang\overview.png" 'sleep.png' -ErrorAction SilentlyContinue
    foreach ($answer in @('net-noAddress', 'internet'), @('heat-program', 'heat'), @('slow-hoard', 'hoard')) {
        Shot $lang 'overview' "--snapshot-answer=$($answer[0])", '--snapshot-sensors', '--snapshot-wait=4000'
        Rename-Item "$work\out-$lang\overview.png" "$($answer[1]).png" -ErrorAction SilentlyContinue
    }
    Rename-Item "$work\out-$lang\home.png" 'overview.png' -ErrorAction SilentlyContinue
    Shot $lang 'dpc,disks' '--snapshot-example', '--snapshot-drive=1', '--snapshot-wait=2000'
    # Only now: the start page would show it as one more drive.
    if ($withMap) { & subst "$($letter):" $disk; Shot $lang 'space' "--snapshot-map=$($letter):\Games", '--snapshot-wait=3000'; & subst "$($letter):" /d }
    Shot $lang 'diskspeed' '--snapshot-example', '--snapshot-wait=1500'
    Shot $lang 'recovery' "--snapshot-recover=$work\volt-rec-flash.img|$saved\$lang", '--snapshot-folder=Holiday', '--snapshot-wait=2500'
    foreach ($f in Get-ChildItem "$work\out-$lang" -Filter *.png) { if ($f.BaseName -ne 'settings') { Copy-Item $f.FullName (Join-Path $OutDir "$($f.BaseName)-$lang.png") -Force; Say "$($f.BaseName)-$lang" } }
}
if ($withMap) { Remove-Item $disk -Recurse -Force -ErrorAction SilentlyContinue }
Remove-Item $work, $saved -Recurse -Force -ErrorAction SilentlyContinue
Say "left: virtual disks $(@(Get-Disk | Where-Object BusType -eq 'File Backed Virtual').Count), folder $(Test-Path $disk)"
