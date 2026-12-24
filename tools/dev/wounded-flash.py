"""Builds images of FAT32 and exFAT flash drives in a file, damages them in known ways and lets "volt-cli recover" work.

  wounded-flash.py <volt-cli.exe> [fat32|exfat] [case,case] [content]

No drive, no virtual disk and no administrator rights are involved; everything stays in %TEMP%\\volt-rec-flash.
"""
import hashlib, importlib.util, os, pathlib, random, shutil, struct, subprocess, sys, time

here = pathlib.Path(__file__).parent
spec = importlib.util.spec_from_file_location('bench', here / 'recovery-test.py'); bench = importlib.util.module_from_spec(spec); spec.loader.exec_module(bench)
R = random.Random(7)
FOLDERS = ['', 'Фото', 'Фото/Отпуск', 'Documents', 'Documents/Old', 'Video']
DATE = (2026 - 1980) << 9 | 12 << 5 | 20
clock = [0]


def now():
    """Files are written one after the other, as in life: the reader uses the times."""
    clock[0] += 2; return clock[0] // 1800 % 24 << 11 | clock[0] // 30 % 60 << 5 | clock[0] % 30




def content():
    """Name, folder, data, in pieces?, deleted later?"""
    kinds = list(bench.KINDS)
    for i in range(520):
        kind = kinds[i % len(kinds)]
        size = R.choice([300, 3000, 9000, 60000, 200000, 700000 if i % 5 == 0 else 20000]); size += R.randrange(size // 3 + 1)
        folder = 'Фото' if i % 3 == 0 else R.choice(FOLDERS)  # one large folder that needs several clusters
        yield f"{R.choice(['снимок', 'IMG', 'Отчёт за год', 'file'])} {i}.{kind}", folder, bench.KINDS[kind](size), i % 11 == 0, R.random() < 0.3


class Drive:
    def __init__(self, size, cluster, clusters):
        self.data, self.cluster, self.clusters = bytearray(size), cluster, clusters
        self.fat, self.next, self.used = {}, 2, set()

    def take(self, n, pieces=False):
        got = []
        while len(got) < n:
            got.append(self.next); self.used.add(self.next); self.next += 2 if pieces and len(got) % 3 == 0 else 1
        if pieces: self.next += 3
        return got

    def link(self, chain, end):
        for a, b in zip(chain, chain[1:]): self.fat[a] = b
        if chain: self.fat[chain[-1]] = end

    def at(self, c): return self.base + (c - 2) * self.cluster

    def put(self, chain, data):
        for i, c in enumerate(chain):
            part = data[i * self.cluster:(i + 1) * self.cluster]; self.data[self.at(c):self.at(c) + len(part)] = part


class Fat32(Drive):
    name = 'fat32'

    def __init__(self):
        sectors = 330 << 11; self.reserved = 32 * 512
        super().__init__(sectors * 512, 4096, 0)
        self.fat_bytes = 700 * 512; self.base = self.reserved + 2 * self.fat_bytes; self.clusters = (len(self.data) - self.base) // 4096
        b = bytearray(512); b[0:3] = b'\xEB\x58\x90'; b[3:11] = b'MSDOS5.0'
        struct.pack_into('<HBHB', b, 11, 512, 8, 32, 2); b[21] = 0xF8; struct.pack_into('<I', b, 32, sectors); struct.pack_into('<IHHIHH', b, 36, 700, 0, 0, 2, 1, 6)
        b[66] = 0x29; b[71:82] = b'NO NAME    '; b[82:90] = b'FAT32   '; b[510:512] = b'\x55\xAA'
        self.data[0:512] = b; self.data[6 * 512:7 * 512] = b
        self.count = 0; self.dirs = {'': [self.take(1), bytearray()]}; self.link(self.dirs[''][0], 0x0FFFFFFF)

    def folder(self, path):
        if path in self.dirs: return
        parent, _, name = path.rpartition('/')
        self.folder(parent); own = self.take(1); up = 0 if parent == '' else self.dirs[parent][0][0]
        dots = bytearray(self.short(b'.          ', 0x10, own[0], 0) + self.short(b'..         ', 0x10, up, 0))
        self.dirs[path] = [own, dots]; self.link(own, 0x0FFFFFFF); self.entry(parent, name, 0x10, own[0], 0)

    @staticmethod
    def short(name, attr, start, size): t = now(); return struct.pack('<11sBBBHHHHHHHI', name, attr, 0, 0, t, DATE, DATE, start >> 16, t, DATE, start & 0xFFFF, size)

    def entry(self, folder, name, attr, start, size):
        self.count += 1; first = name[0].upper() if name[0].isascii() and name[0].isalnum() else 'F'
        ext = name.rpartition('.')[2].upper()[:3].ljust(3) if '.' in name else '   '
        s = (first + f'{self.count:07d}' + ext).encode('ascii'); check = 0
        for c in s: check = (((check & 1) << 7) + (check >> 1) + c) & 255
        raw = name.encode('utf-16le') + b'\0\0'; raw = raw.ljust((len(raw) + 25) // 26 * 26, b'\xFF'); parts = [raw[i:i + 26] for i in range(0, len(raw), 26)]
        e = bytearray()
        for k in range(len(parts), 0, -1): p = parts[k - 1]; e += bytes([k | (0x40 if k == len(parts) else 0)]) + p[:10] + bytes([15, 0, check]) + p[10:22] + b'\0\0' + p[22:26]
        chain, d = self.dirs[folder]; at = len(d); d += e + self.short(s, attr, start, size)
        while len(d) > len(chain) * 4096: chain += self.take(1); self.link(chain, 0x0FFFFFFF)
        return folder, at, len(e) + 32

    def add(self, folder, name, data, pieces):
        self.folder(folder); chain = self.take((len(data) + 4095) // 4096, pieces); self.link(chain, 0x0FFFFFFF); self.put(chain, data)
        return chain, self.entry(folder, name, 0x20, chain[0], len(data))

    def delete(self, chain, where):
        folder, at, n = where; d = self.dirs[folder][1]
        for i in range(at, at + n, 32): d[i] = 0xE5
        d[at + n - 32 + 20:at + n - 32 + 22] = b'\0\0'  # Windows clears the upper half of the start
        for c in chain: self.fat.pop(c, None)

    def finish(self):
        for chain, d in self.dirs.values(): self.put(chain, bytes(d))
        t = bytearray(self.fat_bytes); struct.pack_into('<II', t, 0, 0x0FFFFFF8, 0x0FFFFFFF)
        for c, n in self.fat.items(): struct.pack_into('<I', t, c * 4, n)
        for k in (0, 1): self.data[self.reserved + k * self.fat_bytes:self.reserved + (k + 1) * self.fat_bytes] = t

    def cases(self):
        r, n, used = self.reserved, self.fat_bytes, (self.next + 2) * 4
        def zero(d, a, b): d[a:b] = bytes(b - a)
        def boot(d): zero(d, 0, 512)
        def table1(d): zero(d, r, r + n)
        def table1start(d): zero(d, r, r + 8192)
        def table1noise(d): d[r + 4096:r + 12288] = os.urandom(8192)
        def tables(d): zero(d, r, r + 2 * n)
        def tablesstart(d): zero(d, r, r + 8192); zero(d, r + n, r + n + 8192)
        def root(d): zero(d, self.at(2), self.at(3))
        def folder(d): c = self.dirs['Documents'][0][0]; zero(d, self.at(c), self.at(c + 1))
        return {'healthy': lambda d: None, 'boot': boot, 'table1': table1, 'table1start': table1start, 'table1noise': table1noise, 'tables': tables, 'tablesstart': tablesstart, 'root': root, 'folder': folder}


class ExFat(Drive):
    name = 'exfat'

    def __init__(self):
        super().__init__(200 << 20, 16384, 0)
        self.table = 2048 * 512; self.base = 4096 * 512; self.clusters = (len(self.data) - self.base) // self.cluster
        b = bytearray(512); b[0:11] = b'\xEB\x76\x90EXFAT   '; struct.pack_into('<QQIIIII', b, 64, 0, len(self.data) // 512, 2048, 2048, 4096, self.clusters, 0); b[108], b[109], b[110], b[111] = 9, 5, 1, 0x80; b[510:512] = b'\x55\xAA'; self.boot = b
        self.map = self.take((self.clusters // 8 + self.cluster) // self.cluster); self.caps = self.take(1); caps = b''.join(struct.pack('<H', i - 32 if 97 <= i <= 122 else i) for i in range(256))
        for c in (self.map, self.caps): self.link(c, 0xFFFFFFFF)
        self.put(self.caps, caps); self.dirs = {'': [self.take(1), bytearray(), None]}; self.link(self.dirs[''][0], 0xFFFFFFFF)
        self.dirs[''][1] += struct.pack('<B19xIQ', 0x81, self.map[0], (self.clusters + 7) // 8) + struct.pack('<B3xI12xIQ', 0x82, 0, self.caps[0], len(caps))

    def folder(self, path):
        if path in self.dirs: return
        parent, _, name = path.rpartition('/')
        self.folder(parent); own = self.take(1); self.link(own, 0xFFFFFFFF); where = self.entry(parent, name, 0x10, own[0], self.cluster, False); self.dirs[path] = [own, bytearray(), where]

    @staticmethod
    def seal(s):
        x = 0
        for i, c in enumerate(s):
            if i not in (2, 3): x = ((x << 15 | x >> 1) & 0xFFFF) + c & 0xFFFF
        struct.pack_into('<H', s, 2, x); return s

    def entry(self, folder, name, attr, start, size, contiguous):
        raw = name.encode('utf-16le'); names = [raw[i:i + 30].ljust(30, b'\0') for i in range(0, len(raw), 30)]
        t = now(); s = bytearray(struct.pack('<BBHH2xHHHHHH12x', 0x85, 1 + len(names), 0, attr, t, DATE, t, DATE, t, DATE)); s = s.ljust(32, b'\0')
        s += struct.pack('<BBxBHHQ4xIQ', 0xC0, 3 if contiguous else 1, len(name), 0, 0, size, start, size)
        for n in names: s += b'\xC1\0' + n
        chain, d, _ = self.dirs[folder]; at = len(d); d += self.seal(s)
        while len(d) > len(chain) * self.cluster:
            chain += self.take(1); self.link(chain, 0xFFFFFFFF)
            if self.dirs[folder][2]: self.resize(self.dirs[folder][2], len(chain) * self.cluster)
        return folder, at, len(s)

    def resize(self, where, size):
        folder, at, n = where; d = self.dirs[folder][1]; s = bytearray(d[at:at + n]); struct.pack_into('<Q', s, 40, size); struct.pack_into('<Q', s, 56, size); d[at:at + n] = self.seal(s)

    def add(self, folder, name, data, pieces):
        self.folder(folder); chain = self.take((len(data) + self.cluster - 1) // self.cluster, pieces); whole = chain[-1] - chain[0] == len(chain) - 1
        if not whole: self.link(chain, 0xFFFFFFFF)
        self.put(chain, data); return chain, self.entry(folder, name, 0x20, chain[0], len(data), whole)

    def delete(self, chain, where):
        folder, at, n = where; d = self.dirs[folder][1]
        for i in range(at, at + n, 32): d[i] &= 0x7F
        self.used -= set(chain)

    def finish(self):
        for chain, d, _ in self.dirs.values(): self.put(chain, bytes(d))
        struct.pack_into('<I', self.boot, 96, self.dirs[''][0][0]); self.data[0:512] = self.boot; self.data[12 * 512:13 * 512] = self.boot
        t = bytearray((self.clusters + 2) * 4); struct.pack_into('<II', t, 0, 0xFFFFFFF8, 0xFFFFFFFF)
        for c, n in self.fat.items(): struct.pack_into('<I', t, c * 4, n)
        self.data[self.table:self.table + len(t)] = t; m = bytearray((self.clusters + 7) // 8)
        for c in self.used: m[(c - 2) >> 3] |= 1 << ((c - 2) & 7)
        self.put(self.map, bytes(m))

    def cases(self):
        def zero(d, a, b): d[a:b] = bytes(b - a)
        def boot(d): zero(d, 0, 512)
        def table(d): zero(d, self.table, self.table + (self.clusters + 2) * 4)
        def bitmap(d): zero(d, self.at(self.map[0]), self.at(self.map[0] + 1))
        def root(d): c = self.dirs[''][0][0]; zero(d, self.at(c), self.at(c + 1))
        def folder(d): c = self.dirs['Documents'][0][0]; zero(d, self.at(c), self.at(c + 1))
        return {'healthy': lambda d: None, 'boot': boot, 'table': table, 'bitmap': bitmap, 'root': root, 'folder': folder}


def main():
    cli = sys.argv[1]; words = sys.argv[2:]; work = pathlib.Path(os.environ['TEMP']) / 'volt-rec-flash'
    for kind in (Fat32, ExFat):
        if any(w in ('fat32', 'exfat') for w in words) and kind.name not in words: continue
        R.seed(7); bench.R.seed(7); clock[0] = 0; drive = kind(); there, gone, doomed = {}, {}, []
        for name, folder, data, pieces, deleted in content():
            chain, where = drive.add(folder, name, data, pieces); path = (folder + '/' + name).lstrip('/')
            (gone if deleted else there)[path] = (hashlib.sha256(data).hexdigest(), pieces and len(chain) > 3)
            if deleted: doomed.append((chain, where))
        for x in doomed: drive.delete(*x)
        drive.finish(); names = {h for h, _ in there.values()} | {h for h, _ in gone.values()}
        print(f'=== {kind.name}: {len(there)} files, {len(gone)} deleted; main folder {len(drive.dirs[""][0])} clusters, "Фото" {len(drive.dirs["Фото"][0])}')
        for case, damage in drive.cases().items():
            wanted = [w for w in words if w not in ('fat32', 'exfat', 'content')]
            if wanted and case not in wanted[0].split(','): continue
            d = bytearray(drive.data); damage(d); shutil.rmtree(work, ignore_errors=True); work.mkdir(); (work / 'f.img').write_bytes(d)
            began = time.time(); p = subprocess.run([cli, 'recover', str(work / 'f.img'), str(work / 'out'), 'noshadow'] + (['content'] if 'content' in words else []), capture_output=True, text=True, encoding='utf-8', errors='replace'); took = time.time() - began
            root = work / 'out' / 'files'; got = {f.relative_to(root).as_posix(): hashlib.sha256(f.read_bytes()).hexdigest() for f in root.rglob('*') if f.is_file()} if root.exists() else {}
            named = {(n.rpartition('/')[2], h) for n, h in got.items()}
            def right(files): return sum(got.get(n) == h for n, (h, _) in files.items())
            def name(files): return sum((n.rpartition('/')[2], h) in named for n, (h, _) in files.items())
            found = set(got.values()); wrong = sum(h not in names for h in got.values())
            said = next((l.split('damaged records ')[1].split(', system')[0] for l in p.stdout.splitlines() if 'table damaged' in l), ''); said = ' | ' + said.partition(', ')[2] if said else ''
            print(f'{case:12} {took:4.1f} s  deleted {len(gone)}: whole {len({h for h, _ in gone.values()} & found):3}, own name {name(gone):3}, also folder {right(gone):3};  existing {len(there)}: whole {len({h for h, _ in there.values()} & found):3}, own name {name(there):3}, also folder {right(there):3};  wrong content {wrong}{said}' + ('' if p.returncode == 0 else '  ' + (p.stderr or p.stdout)[-200:].strip()))
    shutil.rmtree(work, ignore_errors=True)


main()
