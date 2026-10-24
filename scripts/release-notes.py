"""Checks that package.json matches the release tag and writes the release notes from CHANGELOG.md.

Usage: python scripts/release-notes.py v0.20.0 [notes.md]
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
tag = sys.argv[1]
out = Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "notes.md"
version = tag[1:] if tag.startswith("v") else tag

pkg = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))
if pkg["version"] != version:
    sys.exit(f"package.json has version {pkg['version']}, but the tag is {tag}")

changelog = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
m = re.search(rf"^## \[{re.escape(version)}\][^\n]*\n(.*?)(?=^## |\Z)", changelog, re.S | re.M)
if not m or not m.group(1).strip():
    sys.exit(f"CHANGELOG.md has no entry for {version}")

notes = m.group(1).strip() + f"""

## Install / update

Download `{pkg['name']}-{version}.vsix` below and install it in VS Code: Extensions view (`Ctrl+Shift+X`) → `···` → **Install from VSIX…**, or drag the file onto the Extensions view. Updating works the same way.
"""
out.write_text(notes, encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8")   # the console of Windows runners is not UTF-8 by default
print(notes)
