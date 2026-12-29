"""Fills a volume with files, deletes some and compares what "volt-cli recover" brings back byte by byte.

  recovery-test.py fill    <mounted folder> <state.json> [megabytes]
  recovery-test.py delete  <mounted folder> <state.json>
  recovery-test.py reuse   <mounted folder> <state.json>       writes new files over a part of the free space
  recovery-test.py image   <mounted folder> <image file>       copies the volume
  recovery-test.py compare <restored folder> <state.json>

Only ever used on virtual disks made for the test: it refuses drive roots.
"""
import hashlib, io, json, os, pathlib, random, struct, sys, zipfile, zlib

R = random.Random(20261223)


def png(n):
    w = 64
    h = max(1, n // (w * 3 + 1))
    raw = b''.join(b'\0' + R.randbytes(w * 3) for _ in range(h))
    def part(kind, data): return struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data))
    return b'\x89PNG\r\n\x1a\n' + part(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + part(b'IDAT', zlib.compress(raw, 1)) + part(b'IEND', b'')


def jpg(n):
    from PIL import Image
    side = max(16, int((n / 1.2) ** 0.5))
    out = io.BytesIO()
    Image.frombytes('RGB', (side, side), R.randbytes(side * side * 3)).save(out, 'JPEG', quality=80)
    return out.getvalue()


def docx(n):
    out = io.BytesIO()
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('[Content_Types].xml', '<Types/>')
        z.writestr('word/document.xml', '<w>' + R.randbytes(200).hex() + '</w>')
        z.writestr('word/media/image1.bin', R.randbytes(n))
    return out.getvalue()


def pdf(n):
    body = b'%PDF-1.4\n1 0 obj\n<< /Length ' + str(n).encode() + b' >>\nstream\n' + R.randbytes(n).replace(b'%%EOF', b'xxxxx') + b'\nendstream\nendobj\n'
    return body + b'xref\n0 1\n0000000000 65535 f \ntrailer << /Size 1 >>\nstartxref\n' + str(len(body)).encode() + b'\n%%EOF\n'


def mp4(n):
    def atom(kind, data): return struct.pack('>I', 8 + len(data)) + kind + data
    return atom(b'ftyp', b'isom\0\0\2\0isomiso2') + atom(b'moov', R.randbytes(3000)) + atom(b'mdat', R.randbytes(n))


def txt(n): return ('строка %d\r\n' % n).encode() * max(1, n // 20)
def raw(n): return R.randbytes(n)


KINDS = {'png': png, 'jpg': jpg, 'docx': docx, 'pdf': pdf, 'mp4': mp4, 'txt': txt, 'dat': raw}
FOLDERS = ['', 'Фото', 'Фото/Отпуск 2026', 'Документы', 'Документы/Очень длинное название папки с пробелами', 'Video']


def check_place(path):
    p = pathlib.Path(path).absolute()
    if p.parent == p or 'volt-rec' not in str(p): raise SystemExit('refused: ' + str(p))
    return p


def fill(root, megabytes, ntfs=False):
    files, total, i = {}, 0, 0
    kinds = list(KINDS)
    while total < megabytes << 20:
        kind = kinds[i % len(kinds)]
        size = R.choice([120, 600, 3000, 9000, 60000, 300000, 1500000, 5000000 if kind in ('mp4', 'dat') else 700000])
        size += R.randrange(size // 3 + 1)  # as in life: files are seldom of exactly the same size
        folder = R.choice(FOLDERS)
        name = R.choice(['снимок', 'Отчёт за год', 'file', 'IMG', 'Длинное имя файла номер']) + f' {i}.{kind}'
        data = KINDS[kind](size)
        (root / folder).mkdir(parents=True, exist_ok=True)
        (root / folder / name).write_bytes(data)
        files[(folder + '/' + name).lstrip('/')] = [hashlib.sha256(data).hexdigest(), len(data)]
        total += len(data)
        i += 1
    # files written in turns end up in many pieces
    for g in range(4):
        names = [f'Video/кусками {g}-{k}.dat' for k in range(4)]
        parts = {n: [R.randbytes(40000) for _ in range(30)] for n in names}
        for step in range(30):
            for n in names:
                with open(root / n, 'ab') as f:
                    f.write(parts[n][step]); f.flush(); os.fsync(f.fileno())
        for n in names:
            data = b''.join(parts[n]); files[n] = [hashlib.sha256(data).hexdigest(), len(data)]
    def note(name, data): files[name] = [hashlib.sha256(data).hexdigest(), len(data)]
    if ntfs:
        import subprocess
        # compressed by NTFS: text shrinks, random data stays as it is
        (root / 'Сжатое').mkdir()
        subprocess.run(['compact', '/c', str(root / 'Сжатое')], capture_output=True)
        for k in range(6):
            data = b''.join((('запись %d ' % R.randrange(50)).encode() * 9 if R.random() < .7 else R.randbytes(700)) for _ in range(3000 + 900 * k))
            (root / 'Сжатое' / f'журнал {k}.log').write_bytes(data); note(f'Сжатое/журнал {k}.log', data)
        # so many pieces that one record of the file table is not enough
        names = [f'Video/осколки {k}.dat' for k in range(2)]
        parts = {n: [] for n in names}
        handles = {n: open(root / n, 'wb', buffering=0) for n in names}
        for step in range(1500):
            for n in names:
                block = R.randbytes(4096); parts[n].append(block); handles[n].write(block); os.fsync(handles[n].fileno())
        for n in names: handles[n].close(); note(n, b''.join(parts[n]))
        # an emptied recycle bin: a single file and a folder
        sid = root / '$Recycle.Bin' / 'S-1-5-21-1-2-3-1001'
        sid.mkdir(parents=True)
        def info(path, size):
            text = (path + '\0').encode('utf-16-le')
            return struct.pack('<QQQI', 2, size, 134100000000000000, len(text) // 2) + text
        for k in range(8):
            data = R.choice([jpg, png, docx])(200000)
            place = f'Корзина/Письма {k}/важное {k}.dat'
            (sid / f'$RAB12C{k}.dat').write_bytes(data); (sid / f'$IAB12C{k}.dat').write_bytes(info('X:\\' + place.replace('/', '\\'), len(data))); note(place, data)
        inner = sid / '$RFOLDER'; (inner / 'внутри').mkdir(parents=True); (sid / '$IFOLDER').write_bytes(info('X:\\Проект', 0))
        for k in range(5):
            data = R.randbytes(30000); (inner / 'внутри' / f'часть {k}.dat').write_bytes(data); note(f'Проект/внутри/часть {k}.dat', data)
    return files


def delete_bin(root):
    import shutil
    shutil.rmtree(root / '$Recycle.Bin' / 'S-1-5-21-1-2-3-1001')


def image(root, target):
    """A plain copy. Virtual disks keep deleted data the way hard disks do; nothing is patched, because putting old data
    back would also bring back parts of the file system's own tables."""
    import ctypes
    name = ctypes.create_unicode_buffer(64)
    if not ctypes.windll.kernel32.GetVolumeNameForVolumeMountPointW(str(root) + '\\', name, 64): raise SystemExit('no volume')
    size = 0
    with open(name.value.rstrip('\\'), 'rb', buffering=0) as volume, open(target, 'wb') as out:
        while block := volume.read(1 << 20): out.write(block); size += len(block)
    print('image', size >> 20, 'MB')


def main():
    mode, folder, state = sys.argv[1], check_place(sys.argv[2]), pathlib.Path(sys.argv[3])
    if mode == 'fill':
        files = fill(folder, int(sys.argv[4]) if len(sys.argv) > 4 else 120, 'ntfs' in sys.argv)
        state.write_text(json.dumps({'files': files, 'deleted': []}), encoding='utf-8')
        print('written', len(files))
        return
    if mode == 'wound':
        # disk file, offset and size of the partition, raw|dead|over, copy of the partition
        disk, offset, size, kind, copy = check_place(sys.argv[2]), int(sys.argv[3]), int(sys.argv[4]), sys.argv[5], check_place(sys.argv[6])
        with open(disk, 'r+b') as f:
            f.seek(offset); name = f.read(512)[3:11]
            # over: somebody has written an image (Rufus, a Linux stick) over the front, 40 MB of data that look like nothing (not R: it would write the very files again)
            f.seek(offset); f.write(random.Random(20261229).randbytes(40 << 20) if kind == 'over' else bytes(512 if kind == 'raw' else 64 * 512))
            if kind == 'dead': f.seek(offset + size - 4096); f.write(bytes(4096))
            f.flush(); f.seek(offset)
            with open(copy, 'wb') as out:
                left = size
                while left > 0: block = f.read(min(1 << 20, left)); out.write(block); left -= len(block)
        print('wounded', name, kind, size >> 20, 'MB'); return
    if mode == 'survivors':
        # copy of the partition, folder with the originals, state, folder with what was saved: what is still there in one piece, and which of it was missed?
        import mmap
        kept, saved = pathlib.Path(sys.argv[3]), pathlib.Path(sys.argv[5]) / 'files'
        got = {hashlib.sha256(p.read_bytes()).hexdigest() for p in saved.rglob('*') if p.is_file()} if saved.exists() else set()
        names = json.loads(pathlib.Path(sys.argv[4]).read_text(encoding='utf-8'))['files']
        there, missed, dirs = 0, [], set()
        promises = (saved.parent / '_places.txt').read_text(encoding='utf-8-sig').splitlines() + (saved.parent / '_list.txt').read_text(encoding='utf-8-sig').splitlines()
        with open(sys.argv[2], 'rb') as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as m:
            for n in names:
                if not (kept / n).is_file(): continue
                data = (kept / n).read_bytes()
                at = m.find(data) if data else -1
                if at < 0: continue
                there += 1
                if hashlib.sha256(data).hexdigest() not in got:
                    missed.append((n, len(data)))
                    # What was promised about it, and does it lie on whole clusters?
                    if n.startswith(('Корзина', 'Сжатое', 'Video')) or len(sys.argv) > 6: print('MISSED', n, len(data), 'at', at, at % 4096, [l for l in promises if l.endswith('|' + n.rsplit('/', 1)[-1])][:3])
            # Folders of FAT begin with "." and "..".
            at = m.find(b'.          \x10')
            while at >= 0:
                if at % 512 == 0: dirs.add(at)
                at = m.find(b'.          \x10', at + 1)
        kinds = {}
        for n, size in missed: kinds.setdefault(n.rsplit('.', 1)[-1].lower(), []).append(size)
        print(f'survived {there} of {len(names)}, missed {len(missed)}: ' + ', '.join(f'{k} {len(v)} (from {min(v)} to {max(v)})' for k, v in sorted(kinds.items(), key=lambda x: -len(x[1]))[:14]) + f'; folders of FAT left {len(dirs)}')
        return
    if mode == 'all':
        # Before formatting: everything will be lost.
        state = json.loads(pathlib.Path(sys.argv[3]).read_text(encoding='utf-8'))
        state['deleted'] = [n for n in state['files'] if (pathlib.Path(folder) / n).exists()]
        pathlib.Path(sys.argv[3]).write_text(json.dumps(state, ensure_ascii=False), encoding='utf-8')
        print('all', len(state['deleted'])); return
    if mode == 'image': return image(folder, check_place(sys.argv[3]))
    s = json.loads(state.read_text(encoding='utf-8'))
    if mode == 'delete':
        special = ('Фото/Отпуск', 'Сжатое/', 'Video/осколки', 'Корзина/', 'Проект/')
        names = [n for n in s['files'] if R.random() < 0.5 or n.startswith(special)]
        for n in names:
            if not n.startswith(('Корзина/', 'Проект/')): os.remove(folder / n)
        if (folder / '$Recycle.Bin').exists() and any(n.startswith('Корзина/') for n in names): delete_bin(folder)
        os.rmdir(folder / 'Фото/Отпуск 2026')
        s['deleted'] = names
        state.write_text(json.dumps(s), encoding='utf-8')
        print('deleted', len(names), 'of', len(s['files']))
    elif mode == 'reuse':
        for i in range(25): (folder / f'new {i}.bin').write_bytes(R.randbytes(1500000))
        print('reused 37 MB')
    elif mode == 'compare':
        promise = {}
        for line in (folder / '_list.txt').read_text(encoding='utf-8-sig').splitlines():
            source, st, intact, size, place, name = line.split('|', 5)
            promise.setdefault((place.replace('\\', '/') + '/' + name).lstrip('/'), []).append((source, st))
        by_hash = {}
        for p in (folder / 'files').rglob('*') if (folder / 'files').exists() else []:
            if p.is_file(): by_hash.setdefault(hashlib.sha256(p.read_bytes()).hexdigest(), []).append(p.relative_to(folder / 'files').as_posix())
        named = content = own = 0
        missing, table = [], {}
        for n in s['deleted']:
            h = s['files'][n][0]
            got = by_hash.get(h, [])
            exact = n in got
            named += exact
            content += bool(got)
            own += any(g.split('/')[-1] == n.split('/')[-1] for g in got)
            states = promise.get(n, [('-', 'not listed')])
            table.setdefault(states[0][1], [0, 0])[0 if got else 1] += 1
            if not got: missing.append((n, s['files'][n][1], states[0][1]))
        print(f'deleted {len(s["deleted"])}: content identical {content}, own name {own}, also folder {named}')
        print('promise -> [identical, not]:', table)
        groups = {}
        for n in s['deleted']:
            g = next((x for x in ('Сжатое/', 'Video/осколки', 'Video/кусками', 'Корзина/', 'Проект/', 'Фото/Отпуск') if n.startswith(x)), 'other')
            groups.setdefault(g, [0, 0])[0 if n in by_hash.get(s['files'][n][0], []) else 1] += 1
        print('group -> [with name, not]:', groups)
        print('examples not restored:', [m for m in missing if m[2] in ('Whole', 'not listed')][:6] or missing[:4])


if __name__ == '__main__': main()
