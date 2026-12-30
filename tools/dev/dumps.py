"""Does Volt read real crash dumps right? Takes dumps people have attached to public issues about drivers and asks the debugger
of Microsoft for its opinion. Meant for the servers of GitHub: nothing of the dumps is kept or printed but codes and driver names.

  dumps.py <volt-cli.exe> [most] [code, for example 9f: only these]
"""
import collections, io, json, os, pathlib, re, shutil, subprocess, sys, tempfile, time, urllib.parse, urllib.request, zipfile

REPOS = ['maharmstone/btrfs', 'openzfsonwindows/openzfs', 'openzfsonwindows/ZFSin', 'winfsp/winfsp', 'dokan-dev/dokany', 'virtio-win/kvm-guest-drivers-windows', 'microsoft/WSL',
         'nefarius/ViGEmBus', 'nefarius/HidHide', 'nefarius/DsHidMini', 'amnezia-vpn/amnezia-client', 'WireGuard/wireguard-windows', 'OpenVPN/ovpn-dco-win', 'basil00/WinDivert', 'henrypp/simplewall',
         'tenclass/mvisor-win-vgpu-driver', 'ge9/IddSampleDriver', 'VirtualDrivers/Virtual-Display-Driver', 'namazso/PawnIO.Setup', 'LibreHardwareMonitor/LibreHardwareMonitor', 'Rem0o/FanControl.Releases', 'coolstar/crostouchpad', 'eclipse-ee4j/none']
HEAD = {'Authorization': 'Bearer ' + os.environ['GITHUB_TOKEN'], 'User-Agent': 'volt-tests', 'Accept': 'application/vnd.github+json'}


def ask(url, headers=HEAD):
    for wait in (0, 20, 60):
        time.sleep(wait)
        try: return urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60).read()
        except urllib.error.HTTPError as e:
            if e.code not in (403, 429): return None
        except OSError: pass
    return None


def links():
    seen = {}
    for repo in REPOS:
        for words in ('DRIVER_POWER_STATE_FAILURE', 'minidump', 'BSOD dmp'):
            d = ask('https://api.github.com/search/issues?per_page=40&q=' + urllib.parse.quote(f'repo:{repo} is:issue {words}')); time.sleep(2.2)
            for i in json.loads(d)['items'] if d else []:
                texts = [i.get('body') or '']
                if i['comments'] and i['comments'] < 60:
                    c = ask(i['comments_url'] + '?per_page=60'); texts += [x['body'] or '' for x in json.loads(c)] if c else []
                for t in texts:
                    for l in re.findall(r'https://github\.com/(?:user-attachments/files|[\w.-]+/[\w.-]+/files)/\d+/[^\s)\]"<>]+', t):
                        if re.search(r'\.(zip|dmp)(\.zip)?$', l, re.I): seen.setdefault(l, repo)
    return seen


def dumps(url):
    d = ask(url, {'User-Agent': 'volt-tests'})
    if not d or len(d) > 60 << 20: return
    if d[:8] == b'PAGEDU64': yield d
    elif d[:2] == b'PK':
        try:
            z = zipfile.ZipFile(io.BytesIO(d))
            for n in z.namelist()[:40]:
                if n.lower().endswith('.dmp') and z.getinfo(n).file_size < 16 << 20:
                    b = z.read(n)
                    if b[:8] == b'PAGEDU64': yield b
        except Exception: return


def main():
    cli, most = sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 60; only = int(sys.argv[3], 16) if len(sys.argv) > 3 else None
    cdb = next((str(p) for p in pathlib.Path(r'C:\Program Files (x86)\Windows Kits\10\Debuggers\x64').glob('cdb.exe')), None)
    print('debugger:', cdb or 'NOT THERE'); work = pathlib.Path(tempfile.mkdtemp()); sources = {}; hashes = set()
    found = links(); print(len(found), 'attachments in', len(set(found.values())), 'projects')
    per = collections.Counter()
    for url, repo in found.items():
        if len(sources) >= most: break
        if per[repo] >= 16: continue
        for b in dumps(url):
            if only and int.from_bytes(b[0x38:0x3C], 'little') & 0x0FFFFFFF != only: continue
            if hash(b) in hashes or len(sources) >= most or per[repo] >= 16: continue
            hashes.add(hash(b)); per[repo] += 1; name = f'{len(sources):03}.dmp'; (work / name).write_bytes(b); sources[name] = repo
    print(len(sources), 'dumps:', dict(per))
    volt = {}
    for l in subprocess.run([cli, 'crash', str(work)], capture_output=True, text=True, encoding='utf-8', errors='replace').stdout.splitlines():
        if m := re.match(r'(\d+\.dmp): (\S*) .*driver=(\S*) stack=\[(.*?)\]', l): volt[m[1]] = (m[2], m[3], m[4])
    tally = collections.Counter()
    for name, repo in sources.items():
        ms = {}
        if cdb:
            try:
                o = subprocess.run([cdb, '-z', str(work / name), '-y', r'srv*C:\symbols*https://msdl.microsoft.com/download/symbols', '-c', '!analyze -v; q'], capture_output=True, text=True, errors='replace', timeout=240).stdout
                for k in ('IMAGE_NAME', 'MODULE_NAME', 'BUGCHECK_CODE', 'FAILURE_BUCKET_ID'):
                    if m := re.search(rf'^{k}: +(\S+)', o, re.M): ms[k] = m[1]
            except subprocess.TimeoutExpired: ms['IMAGE_NAME'] = '(too slow)'
        code, driver, stack = volt.get(name, ('(not read)', '', ''))
        image = ms.get('IMAGE_NAME', ms.get('MODULE_NAME', '')); a, b = pathlib.Path(image).stem.lower(), pathlib.Path(driver).stem.lower()
        ntos = a in ('', 'ntkrnlmp', 'ntoskrnl', 'nt', 'hardware', 'authenticamd', 'genuineintel', 'memory_corruption', 'unknown_image', 'unknown_module', 'pte_corruption')
        if not code.startswith('0x'): verdict = 'unread'
        elif ms.get('BUGCHECK_CODE') and int(ms['BUGCHECK_CODE'], 16) & 0x0FFFFFFF != int(code, 16): verdict = 'other code'
        else: verdict = ''
        # For a power failure the image is the bus or Windows' part of the stack; the driver stands in the whole verdict: 0x9F_3_<driver>_...
        verdict = verdict or ('same' if b and (a == b or code.endswith('9F') and f'_{b}_' in ms.get('FAILURE_BUCKET_ID', '').lower().replace('.sys', '') + '_') else 'both none' if ntos and not b else 'only volt' if ntos else 'only debugger' if not b else 'different')
        tally[verdict] += 1; print(f'{verdict:14} {repo:44} Microsoft {ms.get("BUGCHECK_CODE", "?"):>6} {image:24} Volt {code} {driver:18} stack [{stack[:80]}] verdict {ms.get("FAILURE_BUCKET_ID", "")}')
    print('SUMMARY', dict(tally)); shutil.rmtree(work, ignore_errors=True)
    # Windows itself must never be blamed, every dump must be read, and where both name a driver it is mostly the same.
    core = [n for n, v in volt.items() if re.search(r'(ntoskrnl|ntkrnlmp|hal|fltmgr|Wdf01000)\.(exe|dll|sys)$', v[1], re.I)]
    wrong = []
    if len(sources) < (3 if only else 30): wrong.append('too few dumps')
    if core: wrong.append(f'{len(core)} dumps blame Windows itself')
    if tally['unread'] or tally['other code']: wrong.append('dumps not read or with another code')
    if not only and tally['same'] < 2 * tally['different']: wrong.append('too often another driver than the debugger says')
    print('WRONG: ' + '; '.join(wrong) if wrong else 'as it should be'); sys.exit(1 if wrong else 0)


if __name__ == '__main__': main()