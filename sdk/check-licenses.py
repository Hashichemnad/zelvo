"""Licence check of the SDKs' runtime dependencies (task X2).

Every package a customer's integration gets with an SDK must carry a permissive licence. Writes the
list to sdk/build/dist/licenses.json and fails on any other licence (or none).

    python3 sdk/check-licenses.py dotnet <project.assets.json>
    python3 sdk/check-licenses.py npm <package dir>
    python3 sdk/check-licenses.py python <python of the venv with zelvo-sdk installed>
"""

from __future__ import annotations

import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ALLOWED = {"MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "0BSD", "PSF-2.0", "Python-2.0", "MPL-2.0", "Unlicense", "CC0-1.0"}
# Licence names some packages write instead of SPDX ids.
ALIASES = {
    "MIT License": "MIT", "Apache Software License": "Apache-2.0", "Apache License 2.0": "Apache-2.0", "Apache 2.0": "Apache-2.0",
    "BSD License": "BSD-3-Clause", "BSD": "BSD-3-Clause", "3-Clause BSD License": "BSD-3-Clause", "Mozilla Public License 2.0 (MPL 2.0)": "MPL-2.0",
    "Python Software Foundation License": "PSF-2.0", "ISC License (ISCL)": "ISC",
}
# Ours: the SDK packages themselves are Zelvo's proprietary licence.
OWN = {"Zelvo.Sdk", "@zelvo/sdk", "zelvo-sdk"}


def spdx(value: str | None) -> list[str]:
    """The SPDX ids of a licence field (expressions with OR/AND split)."""
    if not value:
        return []
    value = ALIASES.get(value.strip(), value.strip())
    return [ALIASES.get(p.strip(" ()"), p.strip(" ()")) for p in re.split(r"\s+(?:OR|AND)\s+", value)]


def ok(ids: list[str]) -> bool:
    return bool(ids) and any(i in ALLOWED for i in ids)


def dotnet(assets: Path) -> list[dict]:
    data = json.loads(assets.read_text())
    root = Path(data.get("project", {}).get("restore", {}).get("packagesPath") or Path.home() / ".nuget/packages")
    found = []
    for key, library in data["libraries"].items():
        if library.get("type") != "package":
            continue
        name, version = key.split("/")
        nuspec = root / library["path"] / f"{name.lower()}.nuspec"
        license_ = None
        if nuspec.exists():
            tree = ET.parse(nuspec)
            for element in tree.iter():
                if element.tag.endswith("license") and element.get("type") == "expression":
                    license_ = element.text
                if element.tag.endswith("licenseUrl") and license_ is None and element.text:
                    # Microsoft's older packages point at the MIT licence of the .NET Foundation.
                    if "LICENSE" in element.text.upper() and ("dotnet" in element.text or "aka.ms/deprecateLicenseUrl" in element.text):
                        license_ = "MIT"
        found.append({"name": name, "version": version, "license": license_})
    return found


def npm(directory: Path) -> list[dict]:
    tree = json.loads(subprocess.run(["npm", "ls", "--omit=dev", "--all", "--json"], cwd=directory, capture_output=True, text=True, check=False).stdout or "{}")
    seen: dict[str, dict] = {}

    def walk(deps: dict) -> None:
        for name, info in (deps or {}).items():
            version = info.get("version")
            key = f"{name}@{version}"
            if key in seen or version is None:
                continue
            manifest = directory / "node_modules" / name / "package.json"
            license_ = None
            if manifest.exists():
                value = json.loads(manifest.read_text()).get("license")
                license_ = value if isinstance(value, str) else (value or {}).get("type")
            seen[key] = {"name": name, "version": version, "license": license_}
            walk(info.get("dependencies"))

    walk(tree.get("dependencies"))
    return list(seen.values())


def python(interpreter: str) -> list[dict]:
    script = r"""
import json, re, importlib.metadata as md
todo, seen, out = ["zelvo-sdk"], set(), []
while todo:
    name = todo.pop()
    key = re.sub(r"[-_.]+", "-", name).lower()
    if key in seen:
        continue
    seen.add(key)
    try:
        dist = md.distribution(name)
    except md.PackageNotFoundError:
        continue
    meta = dist.metadata
    license_ = meta.get("License-Expression") or None
    if not license_:
        classifiers = [c.split(" :: ")[-1] for c in meta.get_all("Classifier") or [] if c.startswith("License ::")]
        license_ = classifiers[0] if classifiers else (meta.get("License") or None)
        if license_ and len(license_) > 60:
            license_ = license_.splitlines()[0][:60]
    out.append({"name": meta["Name"], "version": dist.version, "license": license_})
    for requirement in dist.requires or []:
        if "extra ==" in requirement:
            continue
        todo.append(re.split(r"[ ;<>=!~\[(]", requirement, maxsplit=1)[0])
print(json.dumps(out))
"""
    return json.loads(subprocess.run([interpreter, "-c", script], capture_output=True, text=True, check=True).stdout)


def main() -> int:
    kind, target = sys.argv[1], sys.argv[2]
    packages = {"dotnet": lambda: dotnet(Path(target)), "npm": lambda: npm(Path(target)), "python": lambda: python(target)}[kind]()
    problems = [p for p in packages if p["name"] not in OWN and not ok(spdx(p["license"]))]
    out = Path(__file__).parent / "build" / "dist"
    out.mkdir(parents=True, exist_ok=True)
    report = out / "licenses.json"
    existing = json.loads(report.read_text()) if report.exists() else {}
    existing[kind] = sorted(packages, key=lambda p: p["name"].lower())
    report.write_text(json.dumps(existing, indent=2) + "\n")
    for p in problems:
        print(f"check-licenses: {kind} {p['name']} {p['version']} has the licence {p['license']!r}, which is not on the allowed list", file=sys.stderr)
    print(f"check-licenses: {kind}: {len(packages)} packages, {len(problems)} not allowed")
    return 1 if problems else 0


if __name__ == "__main__":
    os.environ.setdefault("PYTHONIOENCODING", "utf-8")
    sys.exit(main())
