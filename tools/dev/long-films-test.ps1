# Does a recording longer than 8 GB, written by a real program, come back byte for byte from its content alone, and in reasonable time?
# 1.0.0-beta.7 had passed every other check and searched a long TS film for hours. FFmpeg writes the files; OBS uses the same writer.
# Needs about 40 GB, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Cli, [Parameter(Mandatory)][string]$Format, [int]$MostSeconds = 400, [switch]$Damaged)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This writes 40 GB and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $env:PYTHONIOENCODING = 'utf-8'; $w = 'D:\long'; New-Item -ItemType Directory $w -Force | Out-Null; $wrong = 0
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { choco install ffmpeg -y --no-progress 2>&1 | Out-Null }
$ff = (Get-Command ffmpeg -ErrorAction SilentlyContinue).Source; if (-not $ff) { $ff = (Get-ChildItem C:\ProgramData\chocolatey -Recurse -Filter ffmpeg.exe | Select-Object -First 1).FullName }
$raw = '-c:v', 'rawvideo', '-pix_fmt', 'yuv420p', '-c:a', 'pcm_s16le'; $mpeg = '-c:v', 'mpeg2video', '-q:v', '2', '-c:a', 'mp2'
$how = @{ mkv = $raw; avi = $raw; ts = $mpeg; mpg = $mpeg; mts = $mpeg + @('-f', 'mpegts', '-mpegts_m2ts_mode', '1'); wmv = @('-c:v', 'wmv2', '-q:v', '2', '-c:a', 'wmav2'); mp4 = @('-c:v', 'mpeg4', '-q:v', '2', '-c:a', 'aac') }[$Format]
$again = if ($Format -eq 'mts') { '-f', 'mpegts', '-mpegts_m2ts_mode', '1' } else { @() }
if ($how) { & $ff -hide_banner -loglevel error -y -f lavfi -i testsrc2=size=1920x1080:rate=30 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 10 @how "$w\short.$Format" 2>&1 | Select-Object -First 3 }
if ($how) { & $ff -hide_banner -loglevel error -y -stream_loop -1 -i "$w\short.$Format" -c copy @again -fs 9300000000 "$w\film.$Format" 2>&1 | Select-Object -First 3 }
if ($Format -in '7z', 'rar') {
    # The film as MKV in an archive, stored as it is.
    & $ff -hide_banner -loglevel error -y -f lavfi -i testsrc2=size=1920x1080:rate=30 -t 10 -c:v rawvideo -pix_fmt yuv420p "$w\short.mkv"; & $ff -hide_banner -loglevel error -y -stream_loop -1 -i "$w\short.mkv" -c copy -fs 9300000000 "$w\inside.mkv"
    if ($Format -eq '7z') { 7z a -mx0 "$w\film.7z" "$w\inside.mkv" | Out-Null }
    else { choco install winrar -y --no-progress 2>&1 | Out-Null; & 'C:\Program Files\WinRAR\rar.exe' a -m0 -idq "$w\film.rar" "$w\inside.mkv" }
    Remove-Item "$w\inside.mkv"
}
& $ff -hide_banner -loglevel error -y -f lavfi -i testsrc2=size=1280x720:rate=30 -frames:v 200 "$w\p%03d.jpg"
"film.$Format $([int]((Get-Item "$w\film.$Format").Length / 1MB)) MB"
@"
import glob, hashlib, json, os, shutil, sys
w, kind = r'D:\long', sys.argv[1]
if sys.argv[2] == 'make':
    want = {}
    with open(w + r'\disk.img', 'wb') as f:
        f.write(bytes(64 * 4096)); pics = sorted(glob.glob(w + r'\p*.jpg'))
        for p in pics[:100] + [w + '\\film.' + kind] + pics[100:]:
            want[os.path.basename(p)] = [f.tell(), os.path.getsize(p), None if 'film' in p else hashlib.sha256(open(p, 'rb').read()).hexdigest()]
            with open(p, 'rb') as s: shutil.copyfileobj(s, f, 16 << 20)
            os.remove(p); f.write(bytes(-f.tell() % 4096 + 4 * 4096))
        f.seek(10 << 30, 1); f.write(bytes(4096))
    if sys.argv[3] == 'damaged': # new data have been written over the last 40 percent of the film
        import random
        at, size, _ = want['film.' + kind]; r = random.Random(5); pool = r.randbytes(64 << 20); left = size - size * 6 // 10
        with open(w + r'\disk.img', 'rb+') as f:
            f.seek(at + size * 6 // 10)
            while left: o = r.randrange(0, 47 << 20); n = min(left, 16 << 20); f.write(pool[o:o + n]); left -= n
    json.dump(want, open(w + r'\want.json', 'w')); sys.exit()
want = json.load(open(w + r'\want.json')); files = [os.path.join(d, x) for d, _, fs in os.walk(w + r'\out') for x in fs]
got = {hashlib.sha256(open(p, 'rb').read()).hexdigest() for p in files if os.path.getsize(p) < 20 << 20}
pictures = sum(v[2] in got for v in want.values() if v[2]); at, size, _ = want['film.' + kind]; img = open(w + r'\disk.img', 'rb'); film = 'not found'
if sys.argv[3] == 'damaged':
    good = size * 6 // 10; offered = []
    for p in files:
        n = os.path.getsize(p)
        if n < 20 << 20: continue
        img.seek(at); right = 0
        with open(p, 'rb') as f:
            while (a := f.read(1 << 20)) and a == img.read(len(a)): right += len(a)
        offered.append((n >> 20, min(right, good) >> 20))
    print('of', good >> 20, 'MB that are left, offered (MB, right ones from the beginning):', offered, '; files', len(files), '; pictures', pictures, 'of 200'); sys.exit(0 if pictures == 200 else 1)
for p in files:
    if os.path.getsize(p) < 1 << 30: continue
    n = os.path.getsize(p); img.seek(at); same = True
    with open(p, 'rb') as f:
        while same and (a := f.read(16 << 20)): same = a == img.read(len(a))
    film = ('identical' if n == size else 'identical, %+d bytes' % (n - size)) if same else 'other content (%d MB)' % (n >> 20)
    if same: break
large = sum(os.path.getsize(p) > 1 << 30 for p in files)
print('film', film, '; files', len(files), '; large files', large, '; pictures', pictures, 'of 200'); sys.exit(0 if film == 'identical' and large == 1 and len(files) <= 203 and pictures == 200 else 1) # 201 files and at most two reports
"@ | Set-Content "$w\t.py" -Encoding ascii
python "$w\t.py" $Format make $(if ($Damaged) { 'damaged' } else { 'whole' }); $clock = [Diagnostics.Stopwatch]::StartNew()
$job = Start-Process $Cli -ArgumentList 'recover', "$w\disk.img", "$w\out", 'content' -PassThru -NoNewWindow -RedirectStandardOutput "$w\log.txt"; $null = $job.Handle
if (-not $job.WaitForExit($MostSeconds * 1000)) { $job.Kill(); "WRONG $Format`: not ended after $MostSeconds s"; $wrong++ }
Get-Content "$w\log.txt" | Where-Object { $_ -match '^found|^\s+Content |rror' }
if (-not $wrong) { $said = python "$w\t.py" $Format look $(if ($Damaged) { 'damaged' } else { 'whole' }); if ($LASTEXITCODE) { $wrong++ }; "$(if ($wrong) { 'WRONG' } else { 'ok   ' }) $Format in $([int]$clock.Elapsed.TotalSeconds) s with saving: $said" }
# What is left of a film must never be called whole.
if ($Damaged -and -not (Select-String "$w\log.txt" -Pattern '^\s+Content Whole: 200\s*$')) { "WRONG $Format`: the rest of the film is called whole"; $wrong++ }
"$wrong wrong"; exit $wrong