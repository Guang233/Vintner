#!/usr/bin/env python3
"""Writes THIRD-PARTY-NOTICES.txt: the packages a published Vintner contains, with their licenses.

Usage: notices.py <publish directory> <output file>
"""
import glob
import html
import json
import os
import re
import sys

publish, output = sys.argv[1:3]
packages = os.environ.get("NUGET_PACKAGES") or os.path.join(os.path.expanduser("~"), ".nuget", "packages")
with open(os.path.join(publish, "Vintner.deps.json"), encoding="utf-8") as file:
    libraries = json.load(file)["libraries"]

# Not stated in their packages.
KNOWN = {"SukiUI": "MIT", "AvaloniaUI.DiagnosticsSupport": None}
parts = [
    "Vintner contains the following third-party software.\n"
    "Vintner itself is licensed under the GNU General Public License, version 3 or later (see LICENSE).\n"
    "The user interface uses the Inter font (SIL Open Font License 1.1, https://rsms.me/inter/)\n"
    "and Material Design Icons (Apache License 2.0, https://pictogrammers.com/library/mdi/).\n"
]
texts, missing = {}, []
for key, library in sorted(libraries.items(), key=lambda item: item[0].lower()):
    name, version = key.split("/")
    if library["type"] == "project":
        continue
    runtime = name.startswith("runtimepack.")
    folder = os.path.join(packages, name.removeprefix("runtimepack.").lower(), version.lower())
    specs = glob.glob(os.path.join(folder, "*.nuspec"))
    spec = open(specs[0], encoding="utf-8-sig").read() if specs else ""

    def field(tag):
        match = re.search(rf"<{tag}(?: [^>]*)?>(.*?)</{tag}>", spec, re.S)
        return html.unescape(match[1].strip()) if match else None

    own = [path for path in glob.glob(os.path.join(folder, "**", "*"), recursive=True)
           if re.match(r"(licen[sc]e|third-?party-?notices?|notice)(\.txt|\.md)?$", os.path.basename(path), re.I)]
    declared = KNOWN.get(name, field("license"))
    if not declared and not own and not runtime:
        missing.append(key)
    lines = [f"{name.removeprefix('runtimepack.')} {version}", f"License: {declared or 'see below'}"]
    lines += [value for value in (field("copyright") or field("authors"), field("projectUrl")) if value]
    parts.append("\n".join(lines) + "\n")
    for path in own:
        text = open(path, encoding="utf-8-sig", errors="replace").read().strip()
        texts.setdefault(text, []).append(name.removeprefix("runtimepack."))

if missing:
    sys.exit(f"No license known for: {', '.join(missing)}")

here = os.path.dirname(os.path.abspath(__file__))
for license_name in ("MIT", "Apache-2.0"):
    with open(os.path.join(here, "licenses", license_name + ".txt"), encoding="utf-8") as file:
        texts.setdefault(file.read().strip(), []).append(f"packages under {license_name}")
rule = "\n" + "=" * 78 + "\n"
for text, names in texts.items():
    parts.append(f"{rule}{', '.join(sorted(set(names)))}{rule}\n{text}\n")
with open(output, "w", encoding="utf-8", newline="\n") as file:
    file.write("\n".join(parts))
print(f"{output}: {len(libraries)} packages")
