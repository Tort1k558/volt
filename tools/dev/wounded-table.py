"""Damages the file table of an NTFS image in several ways and lets "volt-cli recover" bring the files back.

  wounded-table.py <raw image from recovery-test (raw-ntfs, VOLT_KEEP_IMAGE)> <its .json> <volt-cli.exe> [case,case] [thorough]

Works on copies in %TEMP%\\volt-rec-wound only; no drive is touched and no administrator rights are needed.
"""
import os, pathlib, shutil, struct, subprocess, sys, time

image, state, cli = pathlib.Path(sys.argv[1]), sys.argv[2], sys.argv[3]
base = pathlib.Path(os.environ['TEMP']) / 'volt-rec-wound'
shutil.rmtree(base, ignore_errors=True); base.mkdir()
data = bytearray(image.read_bytes())
if not any(data[:512]): data[:512] = data[-512:]  # the bench has wiped the header; the spare one is in the last sector
assert data[3:7] == b'NTFS'
cluster = struct.unpack_from('<H', data, 11)[0] * data[13]
table, mirror = struct.unpack_from('<q', data, 48)[0] * cluster, struct.unpack_from('<q', data, 56)[0] * cluster
print('cluster', cluster, 'table at', table, 'mirror at', mirror)
R = 1024


def records(d, first, count): d[table + first * R:table + (first + count) * R] = bytes(count * R)


def start(d): records(d, 0, 4)
def bitmap(d): records(d, 6, 1)
def start_and_mirror(d): records(d, 0, 4); d[mirror:mirror + 4 * R] = bytes(4 * R)
def first64(d): records(d, 0, 64)
def middle(d): records(d, 80, 60)
def noise(d): d[table + 20 * R:table + 60 * R] = os.urandom(40 * R)
def torn(d): d[table + 510] ^= 0x55  # one sector of the first record was not written completely
def healthy(d): pass


cases = {f.__name__: f for f in (healthy, torn, start, bitmap, start_and_mirror, first64, middle, noise)}
for name in (sys.argv[4].split(',') if len(sys.argv) > 4 and sys.argv[4] != 'thorough' else cases):
    d = bytearray(data); cases[name](d)
    img, out = base / 'volt-rec-w.img', base / 'out'
    img.write_bytes(d); shutil.rmtree(out, ignore_errors=True)
    began = time.time()
    p = subprocess.run([cli, 'recover', str(img), str(out), 'noshadow'] + (['content'] if 'thorough' in sys.argv else []), capture_output=True, text=True, encoding='utf-8', errors='replace')
    took = time.time() - began
    c = subprocess.run([sys.executable, str(pathlib.Path(__file__).with_name('recovery-test.py')), 'compare', str(out), state], capture_output=True, text=True, encoding='utf-8', errors='replace', env={**os.environ, 'PYTHONIOENCODING': 'utf-8'})
    line = next((l for l in c.stdout.splitlines() if l.startswith('deleted')), (c.stderr or p.stderr or p.stdout)[-300:])
    note = next((l.split('damaged records ')[1].split(',')[0] for l in p.stdout.splitlines() if 'damaged records ' in l), '-')
    print(f'{name:17} {took:5.1f} s  damaged records {note:4}  {line}')
shutil.rmtree(base, ignore_errors=True)
