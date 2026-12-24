"""How well can the time of a deletion be told from the file table of NTFS alone?

Every record of the table carries the number of its last change (LSN), which only grows, and for a deleted file that change
is usually the deletion. Every record also carries the time of its last change of description. So a deletion cannot be older
than the newest such time among all records with a smaller number. This compares that estimate with the change journal of
Windows, which knows the real time, and with own small files that are deleted at known times.

A record is known by the number inside it and never by its place: a table in many pieces is described in several records,
and this script reads only the pieces named in the first one (it says how much that is).

usage (administrator): deletion-time.py <drive, e.g. C:> <report file>      only reads the drive, prints numbers and no names"""
import ctypes, os, pathlib, random, shutil, struct, sys, time
from ctypes import wintypes as w
import numpy as np

DRIVE, OUT = sys.argv[1].rstrip('\\'), open(sys.argv[2], 'w', encoding='utf-8')
EPOCH = 116444736000000000
say = lambda *a: (print(*a, file=OUT, flush=True))
k = ctypes.WinDLL('kernel32', use_last_error=True)
k.CreateFileW.restype = w.HANDLE
k.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE]
k.DeviceIoControl.argtypes = [w.HANDLE, w.DWORD, w.LPVOID, w.DWORD, w.LPVOID, w.DWORD, w.LPVOID, w.LPVOID]


def own_files():
    """Deletes small files of our own, a second apart; returns {file number: time}."""
    folder = pathlib.Path(os.path.expanduser('~')) / 'volt-deletion-time'
    if folder.drive.upper() != DRIVE.upper(): return {}
    shutil.rmtree(folder, ignore_errors=True); folder.mkdir(); times = {}
    try:
        files = [folder / f'voltdel{i:02}.jpg' for i in range(30)]
        for f in files: f.write_bytes(random.randbytes(20000))
        ids = [os.stat(f).st_ino for f in files]; time.sleep(5)
        for f, i in zip(files, ids): os.remove(f); times[i] = time.time(); time.sleep(1)
        time.sleep(10)
    finally: shutil.rmtree(folder, ignore_errors=True)
    return times


def table():
    with open('\\\\.\\' + DRIVE, 'rb', buffering=0) as f:
        boot = f.read(4096); cluster = struct.unpack_from('<H', boot, 11)[0] * boot[13]
        f.seek(struct.unpack_from('<q', boot, 48)[0] * cluster); first = f.read(4096)[:1024]
        at, runs = struct.unpack_from('<H', first, 20)[0], []
        while True:
            kind, length = struct.unpack_from('<II', first, at)
            if kind == 0xFFFFFFFF: break
            if kind == 0x80:
                p, place, size = at + struct.unpack_from('<H', first, at + 32)[0], 0, struct.unpack_from('<q', first, at + 48)[0]
                while first[p]:
                    a, b = first[p] & 15, first[p] >> 4
                    n = int.from_bytes(first[p + 1:p + 1 + a], 'little'); place += int.from_bytes(first[p + 1 + a:p + 1 + a + b], 'little', signed=True)
                    runs.append((place * cluster, n * cluster)); p += 1 + a + b
            at += length
        say(f'table of {size >> 20} MB, {sum(l for _, l in runs) >> 20} MB of it read')
        for place, length in runs:
            f.seek(place)
            while length:
                part = f.read(min(length, 8 << 20)); length -= len(part)
                yield np.frombuffer(part, np.uint8)[:len(part) // 1024 * 1024].reshape(-1, 1024)


def journal():
    h = k.CreateFileW('\\\\.\\' + DRIVE, 0x80000000, 3, None, 3, 0, None); got = w.DWORD(); info = ctypes.create_string_buffer(80)
    if not k.DeviceIoControl(h, 0x000900F4, None, 0, info, 80, ctypes.byref(got), None): return None
    ident, first, nxt = struct.unpack_from('<Qqq', info.raw); at, deleted = first, {}
    buf = ctypes.create_string_buffer(1 << 20)
    while at < nxt:
        ask = ctypes.create_string_buffer(struct.pack('<qIIQQQ', at, 0x200, 0, 0, 0, ident))
        if not k.DeviceIoControl(h, 0x000900BB, ask, 40, buf, len(buf), ctypes.byref(got), None) or got.value <= 8: break
        d, p = buf.raw[:got.value], 8
        while p + 60 <= len(d):
            length = struct.unpack_from('<I', d, p)[0]
            frn, _, _, stamp = struct.unpack_from('<QQqq', d, p + 8); deleted[frn] = stamp; p += length
        if struct.unpack_from('<q', d)[0] == at: break
        at = struct.unpack_from('<q', d)[0]
    k.CloseHandle(h)
    return deleted


mine = own_files()
t0 = time.time(); parts = []
for r in table():
    ok = (r[:, :4] == np.frombuffer(b'FILE', np.uint8)).all(1); r = r[ok]
    if not len(r): continue
    u = lambda at, kind, n: np.ascontiguousarray(r[:, at:at + n]).view(kind).ravel()
    start = u(20, '<u2', 2).astype(int); std = np.zeros(len(r), np.int64)
    for s in np.unique(start):
        if s + 48 > 1024: continue
        rows = np.flatnonzero(start == s); part = r[rows]
        good = np.ascontiguousarray(part[:, s:s + 4]).view('<u4').ravel() == 0x10
        std[rows[good]] = np.ascontiguousarray(part[good][:, s + 40:s + 48]).view('<i8').ravel()
    parts.append((u(44, '<u4', 4).astype(np.int64), u(8, '<u8', 8).copy(), std, u(22, '<u2', 2).copy(), u(16, '<u2', 2).copy()))
number, lsn, changed, flags, seq = map(np.concatenate, zip(*parts))
now = int(time.time() * 1e7) + EPOCH
say(f'{len(number)} records in {time.time() - t0:.1f} s, deleted files {(flags == 0).sum()}, times in the future {(changed > now).sum()}')
use = (lsn > 0) & (changed > 0) & (changed <= now); order = np.argsort(lsn[use], kind='stable'); keys, peak = lsn[use][order], np.maximum.accumulate(changed[use][order])
say(f'different times on the way: {(np.diff(peak) > 0).sum() + 1} (all that has to be remembered)')
row = np.full(int(number.max()) + 1, -1); row[number] = np.arange(len(number))


def before(numbers):
    i = np.searchsorted(keys, numbers, side='right') - 1
    return np.where(i >= 0, peak[np.maximum(i, 0)], 0)


def compare(real, title):
    """real: {file number: time of deletion in units of 100 ns}"""
    rec = np.array([f & 0xFFFFFFFFFFFF for f in real]); s = np.array([f >> 48 for f in real]); t = np.array(list(real.values()))
    fits = rec < len(row); rec, s, t = row[rec[fits]], s[fits], t[fits]; fits = rec >= 0; rec, s, t = rec[fits], s[fits], t[fits]
    fits = (flags[rec] == 0) & (seq[rec] == (s + 1) % 65536); n = int(((flags[rec] & 1) == 1).sum()); rec, t = rec[fits], t[fits]; d = (t - before(lsn[rec])) / 1e7
    say(f'{title}: {len(real)} deletions, {len(rec)} still in the table, record in use by another file or not yet written {n}')
    if len(d):
        say('  real time minus estimate in s: ' + ', '.join(f'{p} % {np.percentile(d, p):.1f}' for p in (0, 1, 5, 25, 50, 75, 90, 95, 99, 100)))
        say(f'  estimate later than the truth by more than 1 s: {(d < -1).sum()}; within 10 s {(abs(d) <= 10).mean():.1%}, a minute {(abs(d) <= 60).mean():.1%}, an hour {(abs(d) <= 3600).mean():.1%}')


if mine: compare({f: int(t * 1e7) + EPOCH for f, t in mine.items()}, 'own files')
real = journal()
if real is None: say('no change journal on this drive')
else: say(f'the journal reaches back {(now - min(real.values())) / 36e9:.1f} h'); compare(real, 'journal')
gone = (flags == 0) & (lsn > 0); e = before(lsn[gone]); ages = (now - e) / 864e9
say('estimated age of all deletions in days: ' + ', '.join(f'{p} % {np.percentile(ages, p):.1f}' for p in (0, 5, 25, 50, 75, 95, 100)))
OUT.close()
