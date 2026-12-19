"""Dev helper: run a SQL query against a Volt database. Usage: python dbq.py <db path> "<sql>" """
import sqlite3
import sys

db = sqlite3.connect(sys.argv[1])
for row in db.execute(sys.argv[2]).fetchall():
    print(row)
