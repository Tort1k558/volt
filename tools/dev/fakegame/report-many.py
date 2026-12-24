"""Did the longest stutter of a long evening get its explanation? report-many.py <work folder> <most traces at once> <traces left>"""
import json, sqlite3, sys
t, most, left = sys.argv[1], int(sys.argv[2]), int(sys.argv[3]); f = lambda s: float(s.replace(',', '.'))
v = [(f(a) / 1000, f(b), c) for a, b, c in (l.strip().split(';') for l in open(t + r'\\game.csv'))]
made = [(a, b) for a, b, c in v if c]
d = sqlite3.connect(t + r'\\volt\\data\\volt.db')
s = d.execute("select id, frames_app from sessions where kind='manual' order by id desc limit 1").fetchone()
found = [(o / 1000, json.loads(j)) for o, j in d.execute('select offset_ms, json from freezes where session_id=? order by offset_ms', (s[0],))]
print(f'recording {s}: {len(made)} stutters made, longest {max(b for _, b in made):.0f} ms at {max(made, key=lambda x: x[1])[0]:.0f} s; other frames of 50 ms and more: {sum(b >= 50 and not c for _, b, c in v)}')
print('explained:', ', '.join(f"{o:.0f} s {x['Key']} {x['TotalMs']:.0f} ms" for o, x in found))
print(f'traces on the drive at once: {most}, left at the end: {left}')
wrong = []
if len(made) < 34: wrong.append('the game did not get to its longest stutter')
if not any(x['TotalMs'] >= 350 for _, x in found): wrong.append('the longest stutter has no explanation')
if len(found) < 20: wrong.append('hardly anything was examined, the limit was not reached')
if len(found) > 30: wrong.append('more kept than allowed')
if most > 31: wrong.append('traces pile up on the drive')
if left: wrong.append('traces are left behind')
print('WRONG: ' + '; '.join(wrong) if wrong else 'all as it should be')
