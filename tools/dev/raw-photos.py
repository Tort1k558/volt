"""Checks how File recovery handles real raw photos of many cameras (CC0 samples of raw.pixls.us).

usage: raw-photos.py <folder with Volt.Windows.dll> [files per kind]
Every picture gets random data behind it, as in the free space of a memory card. Its real length and extension must come out.
Needs the .NET SDK and downloads a few hundred MB to %TEMP%\\volt-raw, which stay there for the next run."""
import collections, hashlib, html, http.client, json, pathlib, re, subprocess, sys, tempfile, urllib.parse, urllib.request

LIB, EACH = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 3
WORK = pathlib.Path(tempfile.gettempdir()) / 'volt-raw'
KINDS = ['cr2', 'cr3', 'nef', 'nrw', 'arw', 'sr2', 'dng', 'raf', 'orf', 'pef', 'srw', 'rw2']
CODE = r'''
using Volt.Windows.Recovery;
foreach (string file in Directory.GetFiles(args[0]).Order())
{
    var real = File.ReadAllBytes(file); var mixed = new byte[real.Length + (4 << 20)]; new Random(1).NextBytes(mixed.AsSpan(real.Length)); real.CopyTo(mixed, 0);
    string own = Path.GetExtension(file)[1..].ToLowerInvariant(); string? format = FileCheck.Detect(real); using var s = new MemoryStream(mixed);
    long? length = format is null ? null : FileCheck.Measure(format, s); string kind = format is null ? "-" : FileCheck.Extension(format, s); using var alone = new MemoryStream(real); bool? complete = FileCheck.Complete(own, alone);
    using var cut = new MemoryStream(real, 0, real.Length / 2); bool? half = FileCheck.Complete(own, cut);
    string verdict = length is null ? "NOT FOUND" : length == real.Length ? "exact" : length < real.Length ? $"SHORT by {real.Length - length:N0}" : $"longer by {length - real.Length:N0}";
    Console.WriteLine($"{own}|{(kind == own ? "ok" : kind)}|{verdict}|{complete?.ToString() ?? "null"}|{half?.ToString() ?? "null"}|{real.Length >> 20} MB|{Path.GetFileName(file)}");
}
'''


def catalogue():
    text = urllib.request.urlopen(urllib.request.Request('https://raw.pixls.us/json/getrepository.php?set=all', headers={'User-Agent': 'volt-tests'}), timeout=60).read()
    for row in json.loads(text)['data']:
        m = re.search(r"href='([^']+)'", row[7]); size = re.search(r'\((\d+(?:\.\d+)?)MB\)', row[7]); sha = re.search(r'>([0-9a-f]{64})<', row[7])
        if m and size and sha: yield row[0], row[1], html.unescape(m[1]), float(size[1]), sha[1]


def main():
    folder = WORK / 'files'; folder.mkdir(parents=True, exist_ok=True)
    chosen, makes = collections.defaultdict(list), collections.Counter()
    for make, model, url, size, sha in sorted(catalogue(), key=lambda x: x[3]):
        kind = url.rsplit('.', 1)[-1].lower()
        if kind not in KINDS or size < 1.5 or len(chosen[kind]) >= EACH or any(m == model for _, m, *_ in chosen[kind]) or kind == 'dng' and any(k == make for k, *_ in chosen[kind]): continue
        chosen[kind].append((make, model, url, sha))
    for kind, items in chosen.items():
        for make, model, url, sha in items:
            path = folder / f'{re.sub(r"[^A-Za-z0-9]+", "-", make + " " + model)}.{kind}'
            if path.exists(): continue
            part = urllib.parse.urlsplit(url); url = f'{part.scheme}://{part.netloc}{urllib.parse.quote(urllib.parse.unquote(part.path))}'
            try: data = urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'volt-tests'}), timeout=120).read()
            except (OSError, http.client.HTTPException) as e: print('no download:', path.name, e); continue
            if hashlib.sha256(data).hexdigest() != sha: print('wrong checksum:', path.name); continue
            path.write_bytes(data)
    code = WORK / 'code'; code.mkdir(exist_ok=True)
    (code / 'Program.cs').write_text(CODE, encoding='utf-8')
    (code / 'raw.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include="Volt.Windows"><HintPath>{LIB}\\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>', encoding='utf-8')
    b = subprocess.run(['dotnet', 'build', str(code / 'raw.csproj'), '-c', 'Release', '--no-incremental', '-v', 'q', '--nologo'], capture_output=True, text=True, encoding='utf-8', errors='replace')
    if b.returncode: print(b.stdout[-1500:]); return
    exe = next((code / 'bin').rglob('raw.exe'))
    rows = [l.split('|') for l in subprocess.run([str(exe), str(folder)], capture_output=True, text=True, encoding='utf-8', errors='replace').stdout.splitlines() if l.count('|') == 6]
    print(f'{"kind":5}{"named":8}{"length":26}{"whole":7}{"half":7}{"size":7}camera')
    for r in sorted(rows): print(f'{r[0]:5}{r[1]:8}{r[2]:26}{r[3]:7}{r[4]:7}{r[5]:7}{r[6]}')
    print(f'{len(rows)} photos: right name {sum(r[1] == "ok" for r in rows)}, exact length {sum(r[2] == "exact" for r in rows)}, not found {sum(r[2] == "NOT FOUND" for r in rows)}, sound ones called broken {sum(r[3] == "False" for r in rows)}, halves not noticed {sum(r[4] != "False" for r in rows)}')


main()
