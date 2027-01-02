"""Check the exact Finbuckle source build, dependency graph and deployed bytes."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

API = Path(__file__).resolve().parents[2] / "api"
VENDOR = API / "vendor/finbuckle"
PIN = "5e95b5c05b0025f824ad2e113410ff88394e06053647af415be30450f79b0ce2"
NAMES = {"Finbuckle.MultiTenant" + suffix for suffix in
         ("", ".Abstractions", ".AspNetCore", ".EntityFrameworkCore")}


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify_inputs():
    manifest = VENDOR / "SHA256SUMS"
    require(digest(manifest) == PIN, "Unreviewed source manifest")
    expected = {}
    for line in manifest.read_text().splitlines():
        checksum, name = line.split("  ")
        path = VENDOR / name
        require(not path.is_symlink() and digest(path) == checksum, f"Modified input {name}")
        expected[path] = checksum
    actual = {p for p in (VENDOR / "src").rglob("*") if p.is_file()
              and not {"bin", "obj"}.intersection(p.relative_to(VENDOR).parts)}
    require(actual | {VENDOR / "LICENSE"} == expected.keys(), "Unexpected source input")
    return len(expected)


def providers(libraries):
    found = set()
    for key, value in libraries.items():
        name = key.split("/")[0]
        if name.lower().startswith("finbuckle"):
            require(value["type"] == "project" and name in NAMES, f"Untrusted dependency {key}")
            found.add(name)
    return found


def verify_graph():
    projects = [API / node.attrib["Path"] for node in ET.parse(API / "Wallow.slnx").iter("Project")]
    for project in projects:
        assets = json.loads((project.parent / "obj/project.assets.json").read_text())
        found = providers(assets["libraries"])
        if project.stem in ("Wallow.Api", "Wallow.MigrationService", "Wallow.SeederService"):
            require(found == NAMES, f"Incomplete source graph in {project}")
        if VENDOR not in project.parents:
            for node in ET.parse(project).iter("ProjectReference"):
                path = (project.parent / node.attrib["Include"].replace(chr(92), "/")).resolve()
                if "finbuckle" in str(path.relative_to(API)).lower():
                    require(project == API / "src/Shared/Wallow.Shared.Infrastructure.Core/Wallow.Shared.Infrastructure.Core.csproj"
                            and path.stem in {"Finbuckle.MultiTenant.AspNetCore", "Finbuckle.MultiTenant.EntityFrameworkCore"}
                            and path == VENDOR / "src" / path.stem / path.name, f"Unexpected reference in {project}")
    for glob in ("*.cs", "*.csproj", "*.props", "*.targets", ".editorconfig"):
        for path in API.rglob(glob):
            if VENDOR not in path.parents and not {"bin", "obj"}.intersection(path.parts):
                require(not re.search(r"FBMT0001", path.read_text(encoding="utf-8-sig"), re.I),
                        f"Finbuckle diagnostic override in {path}")
    return len(projects)


def verify_publish(output):
    deps = list(output.glob("Wallow.*.deps.json"))
    require(len(deps) == 1 and providers(json.loads(deps[0].read_text())["libraries"]) == NAMES,
            "Missing or untrusted deployment graph")
    require({p.stem for p in output.glob("Finbuckle*.dll")} == NAMES, "Unexpected deployed providers")
    for name in sorted(NAMES):
        source = VENDOR / "src" / name / "bin/Release/net11.0" / (name + ".dll")
        require(digest(source) == digest(output / source.name), f"Different build of {name}")
        print(digest(source), source.name)
    for name in ("LICENSE", "PROVENANCE.md", "SHA256SUMS"):
        require(digest(VENDOR / name) == digest(output / "licenses/finbuckle" / name), f"Incorrect {name}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--publish", type=Path, action="append", default=[])
    args = parser.parse_args()
    print(verify_inputs(), "pinned inputs")
    for name in sorted(NAMES):
        subprocess.run(["dotnet", "restore", VENDOR / "src" / name, "--locked-mode"], check=True, cwd=API)
    print(verify_graph(), "projects checked")
    for directory in args.publish:
        verify_publish(directory)
