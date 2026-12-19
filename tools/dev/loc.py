"""Dev helper: merge UI strings into src/Volt.Core/Localization/ui.{en,ru}.json.

Usage from Python:  import loc; loc.add({"key": ("English", "Русский"), ...})
"""
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[2]


def add(strings: dict) -> None:
    for index, lang in enumerate(("en", "ru")):
        path = ROOT / "src" / "Volt.Core" / "Localization" / f"ui.{lang}.json"
        data = json.loads(path.read_text(encoding="utf-8"))
        for key, pair in strings.items():
            data[key] = pair[index]
        path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def sub(path: str, old: str, new: str) -> None:
    p = ROOT / path
    text = p.read_text(encoding="utf-8-sig")
    if old not in text:
        raise SystemExit(f"pattern not found in {path}: {old[:80]!r}")
    p.write_text(text.replace(old, new), encoding="utf-8")
