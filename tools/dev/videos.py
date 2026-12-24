"""Checks how File recovery handles real videos (the public test samples of FFmpeg, partly odd on purpose).

usage: videos.py <folder with Volt.Windows.dll> [all]
Every file gets random data behind it, as in free space. MKV files are also tried as if the recording had been broken off.
Needs the .NET SDK and downloads some 100 MB to %TEMP%\\volt-video, which stay there for the next run."""
import pathlib, re, subprocess, sys, tempfile, urllib.request

LIB = sys.argv[1]
WORK = pathlib.Path(tempfile.gettempdir()) / 'volt-video'
PLACES = ['https://fate-suite.ffmpeg.org/' + d for d in ('mpegts/', 'ac3/', 'h264/', 'hevc/', 'mkv/', 'mov/', 'heif/', 'avi/')] + ['https://samples.ffmpeg.org/' + d for d in ('AVCHD/', 'mts/', 'HDTV/', 'MPEG2/', 'avi/', 'Matroska/', 'V-codecs/h264/', 'mov/dslr/', 'camera-raw/')]
TYPES = ('ts', 'mts', 'm2ts', 'avi', 'mkv', 'webm', 'mp4', 'mov', 'heic', 'heif', 'avif')
CODE = r'''
using Volt.Windows.Recovery;
foreach (string file in Directory.GetFiles(args[0]).Order())
{
    var real = File.ReadAllBytes(file); string own = Path.GetExtension(file)[1..].ToLowerInvariant();
    void Try(byte[] data, string name)
    {
        var mixed = new byte[data.Length + (3 << 20)]; new Random(1).NextBytes(mixed.AsSpan(data.Length)); data.CopyTo(mixed, 0);
        string? format = data.Length < 512 ? null : FileCheck.Detect(data.AsSpan(0, 512)); using var s = new MemoryStream(mixed); long? length = format is null ? null : FileCheck.Measure(format, s);
        using var alone = new MemoryStream(data); bool? complete = FileCheck.Complete(own, alone);
        Console.WriteLine($"{own}|{format ?? "-"}|{(format is null ? "-" : FileCheck.Extension(format, s))}|{length?.ToString() ?? "-"}|{data.Length}|{complete?.ToString() ?? "null"}|{name}");
    }
    Try(real, Path.GetFileName(file));
    if (own is not ("mkv" or "webm")) continue;
    for (int i = 4; i < Math.Min(real.Length - 12, 4096); i++) if (real[i] == 0x18 && real[i + 1] == 0x53 && real[i + 2] == 0x80 && real[i + 3] == 0x67)
    {
        int bytes = System.Numerics.BitOperations.LeadingZeroCount((uint)real[i + 4]) - 24 + 1; var broken = real[..(real.Length * 3 / 4)]; broken[i + 4] = (byte)((1 << (8 - bytes)) | (0xFF >> bytes)); for (int k = 1; k < bytes; k++) broken[i + 4 + k] = 0xFF;
        Try(broken, "BROKEN OFF " + Path.GetFileName(file)); break;
    }
}
'''


def get(url): return urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'volt-tests'}), timeout=90).read()


folder = WORK / 'files'; folder.mkdir(parents=True, exist_ok=True)
if not any(folder.iterdir()):
    for place in PLACES:
        try: page = get(place).decode('utf-8', 'replace')
        except OSError as e: print('no list:', place, e); continue
        found = re.findall(r'href="([^"?/]+\.(\w+))"[^\n]*?\s([\d.]+)([KMG]?)\s', page); taken = 0
        for name, kind, n, unit in found:
            size = float(n) * {'': 1, 'K': 1 << 10, 'M': 1 << 20, 'G': 1 << 30}[unit]
            if kind.lower() not in TYPES or not 20_000 < size < 25 << 20 or taken > 90 << 20: continue
            try: (folder / urllib.request.unquote(name)).write_bytes(get(place + name)); taken += size
            except OSError as e: print('no download:', name, e)
code = WORK / 'code'; code.mkdir(exist_ok=True)
(code / 'Program.cs').write_text(CODE, encoding='utf-8')
(code / 'v.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include="Volt.Windows"><HintPath>{LIB}\\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>', encoding='utf-8')
b = subprocess.run(['dotnet', 'build', str(code / 'v.csproj'), '-c', 'Release', '--no-incremental', '-v', 'q', '--nologo'], capture_output=True, text=True, encoding='utf-8', errors='replace')
if b.returncode: sys.exit(b.stdout[-1500:])
rows = [l.split('|') for l in subprocess.run([str(next((code / 'bin').rglob('v.exe'))), str(folder)], capture_output=True, text=True, encoding='utf-8', errors='replace').stdout.splitlines() if l.count('|') == 6]
total = {}
for own, form, kind, length, real, complete, name in sorted(rows):
    broken = name.startswith('BROKEN'); share = int(length) / int(real) if length != '-' else 0
    good = 0.98 <= share <= 1.001 or broken and share > 0.5
    c = total.setdefault(('broken off ' if broken else '') + own, [0, 0, 0]); c[0] += 1; c[1] += good; c[2] += complete == 'False' and not broken
    if not good or complete == 'False' and not broken or 'all' in sys.argv: print(f'{own:5} as {form:5} {kind:5} {share * 100:6.1f} % of {int(real) >> 10:6} KB  whole {complete:5} {name}')
for k, (n, g, f) in sorted(total.items()): print(f'{k:16} {n:3} files, length right {g:3}, called damaged {f}')
