"""Reads the log of recovery-test.ps1 or wounded-flash.py and fails when less comes back than it used to.

  recovery-floor.py <recovery.log>

The floors lie a little below what was measured with 0.132 on 24 December 2026, because Windows does not put the files at the
same place every time. A better result should raise them. "None" = nothing is expected, the search only has to end properly.
"""
import re, sys

# case -> title begins with -> (content identical, also in the right folder)
FLOORS = {
    'ntfs': {'hard disk': (252, 252), 'the same': (252, 252), 'after new': (170, 110)},
    'shadow': {'directly': None, 'with shadow': (252, 252)},
    'fat32': {'hard disk': (225, 225), 'the same': (225, 225), 'after new': (160, 115)},
    'fat32full': {'hard disk': (1060, 1060), 'the same': (1140, 1060), 'after new': (1090, 1000)},
    'exfat': {'hard disk': (231, 231), 'the same': (231, 231), 'after new': (165, 120)},
    'format-ntfs-exfat': {'formatted, search': None, 'formatted, thorough': (387, 387)},
    'format-fat32-exfat': {'formatted, search': None, 'formatted, thorough': (379, 379)},
    'format-ntfs-ntfs': {'formatted, search': None, 'formatted, thorough': (280, 150)},
    'raw-ntfs': {'raw, copy': (387, 387), 'raw, attached': (387, 387)},
    'dead-ntfs': {'dead, copy': (387, 387), 'dead, attached': (387, 387)},
    'raw-fat32': {'raw, copy': (379, 379), 'raw, attached': (379, 379)},
    'raw-exfat': {'raw, copy': (379, 379), 'raw, attached': (379, 379)},
    'dead-fat32': {'dead, copy': (379, 379), 'dead, attached': (379, 379)},
    'dead-exfat': {'dead, copy': (379, 379), 'dead, attached': (379, 379)},
    # 40 of 200 MB are gone for good. All that is still there and has a beginning to know it by came back; names only from NTFS.
    'over-fat32': {'over, copy': (195, 0), 'over, thorough': (195, 0)},
    'over-exfat': {'over, copy': (195, 0), 'over, thorough': (195, 0)},
    'over-ntfs': {'over, copy': (310, 310), 'over, thorough': (310, 310)},
}
# kind -> case -> (deleted files whole, existing files whole); the images are the same every time
IMAGES = {
    'fat32': {'healthy': (157, 0), 'boot': (157, 358), 'table1': (157, 358), 'table1start': (157, 358), 'table1noise': (157, 358), 'tables': (157, 335), 'tablesstart': (157, 353), 'root': (151, 337), 'folder': (148, 53)},
    'exfat': {'healthy': (162, 0), 'boot': (162, 358), 'table': (159, 357), 'bitmap': (162, 0), 'root': (156, 339), 'folder': (152, 53)},
}


def main():
    lines = open(sys.argv[1], encoding='utf-8-sig').read().splitlines()
    problems, checked, case, title, saved = [], 0, '', '', False
    for line in lines:
        if m := re.match(r'=== ([\w-]+)', line): case, title = m[1], ''
        elif line.startswith('--- '): title, saved = line[4:], False
        elif line.startswith('saved '): saved = True
        elif 'not mounted' in line or 'diskpart failed' in line: problems.append(f'{case}: {line}')
        elif m := re.match(r'deleted \d+: content identical (\d+), own name \d+, also folder (\d+)', line):
            checked += 1
            if not saved: problems.append(f'{case}, {title}: nothing was saved at all')
            floor = next((f for t, f in FLOORS.get(case, {}).items() if title.startswith(t)), 'missing')
            if floor == 'missing': problems.append(f'{case}, {title}: no floor known')
            elif floor and (int(m[1]) < floor[0] or int(m[2]) < floor[1]): problems.append(f'{case}, {title}: {m[1]} identical and {m[2]} in place, at least {floor} expected')
        elif m := re.match(r'(\w+) +[\d.]+ s +deleted \d+: whole +(\d+).*?existing \d+: whole +(\d+)', line):
            checked += 1
            floor = IMAGES[case][m[1]]
            if int(m[2]) < floor[0] or int(m[3]) < floor[1]: problems.append(f'image {case}, {m[1]}: {m[2]} deleted and {m[3]} existing whole, at least {floor} expected')
    if not checked: problems.append('no results in the log')
    print(f'{checked} results checked, {len(problems)} too low')
    for p in problems: print('TOO LOW:', p)
    return 1 if problems else 0


if __name__ == '__main__': sys.exit(main())
