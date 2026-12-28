# A card that was used for years: photos are taken, some deleted, more taken, again and again; in the end everything is deleted.
# Every file ever written is remembered with its place. What still lies there untouched in the end should come back, also when it
# was deleted in the first round. "make" writes to W:, "judge <folder> <file system> <at least %>" compares with what a search brought back.
import sys, os, io, ctypes, struct, hashlib, random, zipfile, collections, json
from ctypes import wintypes as w
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.CreateFileW.restype = w.HANDLE; k.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE]
k.DeviceIoControl.argtypes = [w.HANDLE, w.DWORD, w.LPVOID, w.DWORD, w.LPVOID, w.DWORD, ctypes.POINTER(w.DWORD), w.LPVOID]; k.CloseHandle.argtypes = [w.HANDLE]
BOOK = r'C:\p\aged.json'
def ask(path, code, data, room):
    h = k.CreateFileW(path, 0x80000000, 7, None, 3, 0x02000000, None); out = ctypes.create_string_buffer(room); got = w.DWORD()
    ok = k.DeviceIoControl(h, code, data, len(data), out, room, ctypes.byref(got), None); k.CloseHandle(h)
    return out.raw[:got.value] if ok else b''
def layout():
    a, b, c, d = (w.DWORD() for _ in range(4)); k.GetDiskFreeSpaceW('W:\\', *(ctypes.byref(x) for x in (a, b, c, d)))
    base = ask('\\\\.\\W:', 0x90234, b'', 8)
    return a.value * b.value, struct.unpack('<q', base)[0] * b.value if base else 0
def places(path, cluster, base):
    o = ask(path, 0x90073, struct.pack('<q', 0), 1 << 16)
    if not o: return []
    n, at = struct.unpack_from('<I', o)[0], struct.unpack_from('<q', o, 8)[0]; out = []
    for i in range(n):
        to, lcn = struct.unpack_from('<qq', o, 16 + i * 16); out.append((base + lcn * cluster, (to - at) * cluster)); at = to
    return out
if sys.argv[1] == 'make':
    from PIL import Image
    r = random.Random(11); cluster, base = layout(); book, alive, number = [], [], 0
    def content(kind):
        b = io.BytesIO()
        if kind == 'DOCX':
            with zipfile.ZipFile(b, 'w', zipfile.ZIP_DEFLATED) as z: z.writestr('[Content_Types].xml', '<Types/>'); z.writestr('word/document.xml', r.randbytes(r.randrange(20000, 300000)))
        elif kind == 'TXT': b.write(''.join(r.choice('abcdefghij klmnop\n') for _ in range(r.randrange(2000, 90000))).encode())
        else: Image.effect_noise((r.randrange(700, 1700), r.randrange(600, 1300)), r.randrange(40, 90)).convert('RGB').save(b, 'JPEG', quality=r.randrange(80, 95))
        return b.getvalue()
    free = lambda: ctypes.c_ulonglong()
    total = ctypes.c_ulonglong(); left = ctypes.c_ulonglong()
    for turn in range(8):
        while True:
            k.GetDiskFreeSpaceExW('W:\\', ctypes.byref(left), ctypes.byref(total), None)
            if left.value < total.value * 0.12: break
            kind = r.choice(['JPG'] * 7 + ['DOCX', 'TXT']); folder = f'W:\\DCIM\\{100 + number // 400}CANON' if kind == 'JPG' else f'W:\\Papers\\{turn}'
            os.makedirs(folder, exist_ok=True); path = f'{folder}\\IMG_{number:04}.JPG' if kind == 'JPG' else f'{folder}\\Letter to {number:04}.{kind.lower()}'; number += 1
            data = content(kind); open(path, 'wb').write(data); alive.append((path, len(data), hashlib.sha256(data).hexdigest(), turn))
        h = k.CreateFileW('\\\\.\\W:', 0xC0000000, 3, None, 3, 0, None); k.FlushFileBuffers(w.HANDLE(h)); k.CloseHandle(h)
        for p, size, sha, t in alive:
            if t == turn: book.append((p[3:], size, sha, t, places(p, cluster, base)))
        # Some shots here and there, and now and then a whole row of them.
        gone = {a[0] for a in alive if r.random() < 0.22}; i = r.randrange(len(alive)); gone |= {a[0] for a in alive[i:i + len(alive) // 5]}
        for p in gone: os.remove(p)
        alive = [a for a in alive if a[0] not in gone]
    json.dump(book, open(BOOK, 'w')); print(f'AGED {number} files written in 8 rounds, {len(alive)} left before everything is deleted, clusters of {cluster}')
else:
    got = set(); names = {}
    for d, _, fs in os.walk(sys.argv[2]):
        for f in fs: h = hashlib.sha256(open(os.path.join(d, f), 'rb').read()).hexdigest(); got.add(h); names.setdefault(h, f)
    v = open('\\\\.\\W:', 'rb', buffering=0); count = collections.Counter()
    for name, size, sha, turn, e in json.load(open(BOOK)):
        s = hashlib.sha256(); left = size
        for at, length in e:
            v.seek(at); n = min(length, (left + 4095) // 4096 * 4096); b = b''
            while len(b) < n: b += v.read(n - len(b))
            s.update(b[:left]); left -= min(left, length)
        if not e or left > 0 or s.hexdigest() != sha: continue
        kind = (name[-3:].lower(), 'one piece' if len(e) == 1 else 'pieces', 'last round' if turn == 7 else 'older'); count[kind, 'whole'] += 1; count['all', 'whole'] += 1
        if sha in got: count[kind, 'back'] += 1; count['all', 'back'] += 1; count['all', 'named'] += names[sha].lower() == name.split('\\')[-1].lower()
        elif count[kind, 'shown'] < 3: count[kind, 'shown'] += 1; print(f'AGED missed {name}, round {turn}, {size} bytes in {len(e)} pieces at {e[:3]}')
    for (kind, what) in sorted((x for x in count if x[1] == 'whole' and x[0] != 'all'), key=str): print(f'AGED {" ".join(kind)}: {count[kind, "whole"]} whole, {count[kind, "back"]} back')
    share = 100 * count['all', 'back'] / max(1, count['all', 'whole']); good = share >= float(sys.argv[4]) and count['all', 'whole'] > 300
    print(f'{"ok   " if good else "WRONG"} aged {sys.argv[3]}: {count["all", "whole"]} files are untouched on the drive, {count["all", "back"]} came back ({share:.1f} %), {count["all", "named"]} with their names')
    print(f'{0 if good else 1} wrong')
