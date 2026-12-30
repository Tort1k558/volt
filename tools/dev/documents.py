"""Checks how File recovery handles real documents, archives and sound (public test files of Apache POI, Tika and others).

usage: documents.py <folder with Volt.Windows.dll> [files per kind] [all]
Every file gets random data behind it, as in free space; half of it must not pass for a whole one.
Needs the .NET SDK and downloads some 100 MB to %TEMP%\\volt-documents, which stay there for the next run."""
import collections, json, pathlib, subprocess, sys, tempfile, urllib.parse, urllib.request

LIB, EACH = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 60
WORK = pathlib.Path(tempfile.gettempdir()) / 'volt-documents'
PLACES = ['apache/tika@main', 'apache/poi@trunk', 'quodlibet/mutagen@main', 'psd-tools/psd-tools@main', 'junrar/junrar@master', 'ietf-wg-cellar/flac-test-files@main']
SAME = {'oga': 'ogg', 'opus': 'ogg', 'mpeg': 'mpg', 'psb': 'psd', 'pps': 'ppt', 'dot': 'doc'}
KINDS = {'doc', 'xls', 'ppt', 'msg', 'vsd', 'msi', 'rar', 'rtf', 'psd', 'psb', 'wmv', 'wma', 'asf', 'mpg', 'mpeg', 'mp3', 'ogg', 'oga', 'opus', 'pst', 'flac'}
CODE = r'''
using Volt.Windows.Recovery;
foreach (string file in Directory.GetFiles(args[0]).Order())
{
    var real = File.ReadAllBytes(file); string own = Path.GetExtension(file)[1..].ToLowerInvariant(); if (real.Length < 64) continue;
    var mixed = new byte[real.Length + (2 << 20)]; new Random(1).NextBytes(mixed.AsSpan(real.Length)); real.CopyTo(mixed, 0);
    string? format = FileCheck.Detect(real.AsSpan(0, Math.Min(512, real.Length))); using var s = new MemoryStream(mixed); long? length = null; string kind = "-"; string error = "";
    try { length = format is null ? null : FileCheck.Measure(format, s); kind = format is null ? "-" : FileCheck.Extension(format, length is { } n ? new MemoryStream(mixed, 0, (int)n) : s); } catch (Exception e) { error = e.GetType().Name; }
    bool? complete = null, half = null; try { complete = FileCheck.Complete(own, new MemoryStream(real)); half = FileCheck.Complete(own, new MemoryStream(real, 0, real.Length / 2)); } catch (Exception e) { error += "/" + e.GetType().Name; }
    Console.WriteLine($"{own}|{format ?? "-"}|{kind}|{length?.ToString() ?? "-"}|{real.Length}|{complete?.ToString() ?? "null"}|{half?.ToString() ?? "null"}|{error}|{Path.GetFileName(file)}");
}
'''


def get(url): return urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': 'volt-tests'}), timeout=60).read()


folder = WORK / 'files'; folder.mkdir(parents=True, exist_ok=True)
if not any(folder.iterdir()):
    count = collections.Counter()
    for place in PLACES:
        name, ref = place.split('@'); tree = json.loads(get(f'https://api.github.com/repos/{name}/git/trees/{ref}?recursive=1'))['tree']
        for f in tree:
            kind = f['path'].rsplit('.', 1)[-1].lower()
            if f['type'] != 'blob' or kind not in KINDS or not 200 < f['size'] < 6 << 20 or count[kind] >= EACH: continue
            try: (folder / f"{name.split('/')[1]}-{f['path'].rsplit('/', 1)[-1]}").write_bytes(get(f'https://raw.githubusercontent.com/{name}/{ref}/{urllib.parse.quote(f["path"])}')); count[kind] += 1
            except OSError as e: print('no download:', f['path'], e)
code = WORK / 'code'; code.mkdir(exist_ok=True)
(code / 'Program.cs').write_text(CODE, encoding='utf-8')
(code / 'd.csproj').write_text(f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include="Volt.Windows"><HintPath>{LIB}\\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>', encoding='utf-8')
b = subprocess.run(['dotnet', 'build', str(code / 'd.csproj'), '-c', 'Release', '--no-incremental', '-v', 'q', '--nologo'], capture_output=True, text=True, encoding='utf-8', errors='replace')
if b.returncode: sys.exit(b.stdout[-1500:])
rows = [l.split('|') for l in subprocess.run([str(next((code / 'bin').rglob('d.exe'))), str(folder)], capture_output=True, text=True, encoding='utf-8', errors='replace').stdout.splitlines() if l.count('|') == 8]
total = collections.defaultdict(lambda: [0] * 7)
for own, form, kind, length, real, complete, half, error, name in sorted(rows):
    share = int(length) / int(real) if length != '-' else 0; good = 0.98 <= share <= 1.02; right = SAME.get(kind, kind) == SAME.get(own, own)
    c = total[own]; c[0] += 1; c[1] += length == real; c[2] += good; c[3] += right; c[4] += complete == 'False'; c[5] += half == 'True'; c[6] += bool(error)
    if not good or complete == 'False' or error or 'all' in sys.argv: print(f'{own:5} as {form:5} {kind:5} {share * 100:7.1f} % of {int(real) >> 10:5} KB  whole {complete:5} {error} {name}')
for k, (n, exact, near, right, false, half, errors) in sorted(total.items()): print(f'{k:5} {n:3} files: length exact {exact:3}, right within 2 % {near:3}, right kind {right:3}, called damaged {false}, half called whole {half}, errors {errors}')
