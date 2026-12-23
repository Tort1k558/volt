"""Compares what the fake game did on purpose with what Volt found. report.py <work folder>"""
import json, sqlite3, sys
t = sys.argv[1]; f = lambda s: float(s.replace(',', '.'))
v = [(f(a) / 1000, f(b), c) for a, b, c in (l.strip().split(';') for l in open(t + r'\game.csv'))]
made = [(a, b, c) for a, b, c in v if c]
d = sqlite3.connect(t + r'\volt\data\volt.db')
s = d.execute("select id, frames_app, name from sessions where kind='manual' order by id desc limit 1").fetchone()
print('recording', s)
found = [(o / 1000, json.loads(j)) for o, j in d.execute('select offset_ms, json from freezes where session_id=? order by offset_ms', (s[0],))]
shift = min((made[0][0] - o for o, _ in found[:1]), default=0)
want = {'other': ('other', 'fakeantivirus.exe'), 'self': ('self', 'voltfakegame.exe'), 'disk': ('disk', None)}
for at, ms, kind in made:
    x = next((x for o, x in found if abs(o + shift - at) < 1.5), None)
    after = max((b for a, b, c in v if at + .02 < a < at + 3 and not c), default=0)
    ok = x is not None and x['Key'] == want[kind][0] and want[kind][1] in (None, x['Culprit'])
    print(f"{at:6.1f} s {kind:5} {ms:5.0f} ms -> " + ('not examined' if x is None else f"{x['Key']} {x['Culprit']} ({x['MainMs']:.0f} of {x['TotalMs']:.0f} ms) {'ok' if ok else 'DIFFERENT'}") + f"; longest frame in the next 3 s {after:.0f} ms")
own = sum(b >= 40 for _, b, _ in v)
rec = [r[0] / 1000 for r in d.execute('select frame_us from present_frames where session_id=?', (s[0],))]
print(f"frames of 40 ms and more: the game itself {own}, recorded by Volt {sum(x >= 40 for x in rec)}; of 500 ms and more: {sum(b >= 500 for _, b, _ in v)} and {sum(x >= 500 for x in rec)}; frames {len(v)} and {len(rec)}")
own = [(round(a, 1), round(b)) for a, b, c in v if b >= 25 and not c]
print(f"frames of 25 ms and more that nobody ordered: {len(own)}, together {sum(b for _, b in own)} ms, at {own[:25]}")
# Frames missing inside the recording, not before its start: the sum of the recorded frame times covers the span, the count does not.
span = d.execute('select min(offset_us), max(offset_us) from present_frames where session_id=?', (s[0],)).fetchone()
off = [r[0] / 1e6 for r in d.execute('select offset_us from present_frames where session_id=? order by offset_us', (s[0],))]
first = v[-1][0] - (off[-1] - off[0])
inside = sum(1 for a, _, _ in v if a >= first - 0.02)
print(f"inside the recording the game drew {inside} frames, recorded {len(off)}: lost {inside - len(off)}; longest hole between recorded frames {max(b - a for a, b in zip(off, off[1:])) * 1000:.0f} ms, longest frame of the game {max(b for a, b, _ in v if a >= first):.0f} ms")
