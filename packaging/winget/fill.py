"""Fills the winget manifests in for a release: python packaging/winget/fill.py [1.0.0-beta.29]

Without a version it takes the newest release. Nothing is submitted anywhere. The checksum comes from the file beside the ZIP
and has to be the same as the one GitHub has calculated itself, so that a wrong one is noticed here and not by a user.
"""
import json
import os
import re
import sys
import urllib.request
from pathlib import Path

API = "https://api.github.com/repos/Tort1k558/volt/releases"


def get(url):
    headers = {"User-Agent": "volt"}
    if url.startswith(API) and os.environ.get("GITHUB_TOKEN"):
        headers["Authorization"] = "Bearer " + os.environ["GITHUB_TOKEN"]
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as answer:
        return answer.read().decode("utf-8")


def values(release):
    """What changes with every release. Stops when something does not fit together."""
    version = release["tag_name"].removeprefix("v")
    name = f"Volt-{version}-win-x64.zip"
    assets = {a["name"]: a for a in release["assets"]}
    if release["draft"] or name not in assets or name + ".sha256" not in assets:
        sys.exit(f"{version}: a draft, or {name} and its .sha256 are missing")
    told = get(assets[name + ".sha256"]["browser_download_url"]).split()
    if len(told) != 2 or not re.fullmatch("[0-9a-f]{64}", told[0]) or told[1] != name:
        sys.exit(f"{version}: the .sha256 file is not understood")
    digest = assets[name].get("digest") or ""
    if digest != "sha256:" + told[0]:
        sys.exit(f"{version}: the .sha256 file says {told[0]}, GitHub says {digest or 'nothing'}")
    return {
        "PackageVersion": version,
        "ReleaseDate": release["published_at"][:10],
        "InstallerUrl": assets[name]["browser_download_url"],
        "InstallerSha256": told[0].upper(),
        "ReleaseNotesUrl": release["html_url"],
    }


def fill(text, new):
    for key, value in new.items():
        text = re.sub(rf"(?m)^(\s*{key}: ).*$", lambda m: m[1] + value, text)
    return text


if __name__ == "__main__":
    wanted = sys.argv[1].removeprefix("v") if len(sys.argv) > 1 else None
    if wanted:
        found = json.loads(get(f"{API}/tags/v{wanted}"))
    else:
        found = max(json.loads(get(API)), key=lambda r: r["published_at"] or "")
    new = values(found)
    for file in sorted(Path(__file__).parent.glob("*.yaml")):
        file.write_text(fill(file.read_text(encoding="utf-8"), new), encoding="utf-8", newline="\n")
    print(*(f"{k}: {v}" for k, v in new.items()), sep="\n")
