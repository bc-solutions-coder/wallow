"""Check live guides against repository inputs and the rendered DocFX site."""

import argparse
import functools
from html.parser import HTMLParser
import json
from pathlib import Path
import re
import subprocess
from urllib.parse import unquote, urljoin, urlsplit
from xml.etree import ElementTree


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def pages(root):
    content = read_json(root / "docfx.json")["build"]["content"]
    source = next(item for item in content if item["src"] == "docs")
    docs = root / source["src"]
    return {
        path.relative_to(docs).as_posix()
        for glob in source["files"] for path in docs.glob(glob)
        if path.suffix == ".md" and not any(
            path.relative_to(docs).match(pattern) or
            (pattern.endswith("/**") and path.is_relative_to(docs / pattern[:-3]))
            for pattern in source["exclude"]
        )
    }


def toc_pages(entries):
    for item in entries:
        href = item.get("href", "")
        if href.endswith(".md"):
            yield href
        yield from toc_pages(item.get("items", []))


def check_navigation(root):
    import yaml

    listed = set(toc_pages(yaml.safe_load((root / "docs/toc.yml").read_text())))
    current = pages(root)
    for path in sorted(current - listed):
        yield f"docs/toc.yml: missing page {path}"
    for path in sorted(listed - current):
        yield f"docs/toc.yml: page outside the DocFX content set: {path}"


def check_modules(root):
    import yaml

    registry = root / "api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs"
    modules = set(re.findall(r"^\s*new (\w+)Module\(", registry.read_text(), re.M))
    if not modules:
        yield f"{registry}: unable to identify registered modules"
        return
    for form in ["bug_report", "feature_request"]:
        path = root / f".github/ISSUE_TEMPLATE/{form}.yml"
        fields = yaml.safe_load(path.read_text())["body"]
        options = next(f["attributes"]["options"] for f in fields if f.get("id") == "module")
        extra = {"Shared / Infrastructure", "Other / Unknown", "New Module", "Not module-specific"}
        choices = set(options) - extra
        if choices != modules:
            yield (f"{path}: module choices differ from the registry. "
                   f"Missing {sorted(modules - choices)}, unexpected {sorted(choices - modules)}")


def guide_errors(line, target, workflows, packages, yaml_files=()):
    # repository_link handles GitHub URLs. An archived workflow path can be valid there.
    line = re.sub(r"https?://github\.com/[^\s)>`]+", "", line)
    for major in re.findall(r"(?i)(?:\.NET\s+|\bnet(?=\d+\.0)|dotnet/(?:aspnet|sdk):)(\d+)\b", line):
        if major != target:
            yield f"framework {major} differs from api/Directory.Build.props ({target})"
    # Bare YAML names also refer to Compose files, sidebars and package metadata.
    for name in re.findall(r"(?:\.github/workflows/|gh workflow run )([\w.-]+\.ya?ml)\b", line):
        if name not in workflows:
            yield f"unknown workflow {name}"
    for name in re.findall(r"`([\w.-]+\.ya?ml)`", line):
        if name not in workflows and name not in yaml_files:
            yield f"unknown YAML file {name}"
    for name in set(re.findall(r"@bc-solutions-coder/[\w-]+", line)):
        if name not in packages:
            yield f"unknown workspace package {name}"
    for selector, run, command in re.findall(
        r"\bpnpm (?:--filter ([@./\w-]+) )?(run )?([a-z][\w:-]*)", line
    ):
        if selector not in packages:
            if selector.startswith(("./packages/", "./apps/")):
                yield f"unknown workspace directory {selector}"
            continue
        if not run and command in {"exec", "add", "install", "pack", "config", "version", "workspace:"}:
            continue
        if command in packages[selector]:
            continue
        if selector or run or ":" in command or f"`pnpm {command}`" in line:
            yield f"unknown script {command} in {selector or 'root'}"


def repository_link(root, source, link):
    url = urlsplit(link)
    if url.netloc == "github.com":
        # Pinned revisions, issue links and other repositories are intentional external references.
        match = re.fullmatch(r"/bc-solutions-coder/wallow/(?:blob|tree)/main/(.+)", url.path)
        if match:
            return (root / unquote(match[1])).resolve()
    if not url.scheme and not url.netloc and url.path and "<" not in link:
        return (source.parent / unquote(url.path)).resolve()
    return None


def check_guides(root):
    framework = ElementTree.parse(root / "api/Directory.Build.props").findtext(".//TargetFramework")
    target = re.fullmatch(r"net(\d+)\.\d+", framework)[1]
    sdk = read_json(root / "api/global.json")["sdk"]["version"]
    if sdk.split(".")[0] != target:
        yield f"api/global.json: SDK {sdk} differs from target {framework}"
    packages = {"": read_json(root / "package.json")["scripts"]}
    for base in ["apps", "packages"]:
        for manifest in (root / base).glob("*/package.json"):
            package = read_json(manifest)
            packages[package["name"]] = package.get("scripts", {})
            packages["./" + manifest.parent.relative_to(root).as_posix()] = packages[package["name"]]
    workflows = {p.name for p in (root / ".github/workflows").iterdir()}
    tracked = subprocess.check_output(
        ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard",
         "*.md", ".npmrc", "*.yml", "*.yaml"], cwd=root, text=True
    ).split("\0")
    yaml_files = {Path(p).name for p in tracked if p.endswith((".yml", ".yaml")) and (root / p).is_file()}
    for name in tracked:
        if name.endswith((".yml", ".yaml")):
            continue
        if not name or Path(name).name == "CHANGELOG.md" or name.startswith(
            ("docs/plans/", "docs/audits/", "docs/agents/beads-archive/")
        ):
            continue
        path = root / name
        if not path.is_file():
            continue
        fence = None
        for n, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            if marker := re.match(r"^\s*(`{3,}|~{3,})", line):
                if not fence:
                    fence = marker[1]
                elif marker[1].startswith(fence):
                    fence = None
                continue
            for error in guide_errors(line, target, workflows, packages, yaml_files):
                yield f"{name}:{n}: {error}"
            # Check commands in code samples, but ignore Markdown template links there.
            if fence:
                continue
            for link in re.findall(r"\]\(([^\s)]+)", line):
                dest = repository_link(root, path, link)
                # The docs job generates this include and tests its rendered contents.
                # The policy job checks source links before any build has run.
                if (dest == root / ".docfx/technology-stack.md" and
                        re.fullmatch(r"\[!INCLUDE \[[^\]]*\]\([^)]+\)\]", line.strip())):
                    continue
                if dest and (not dest.is_relative_to(root) or not dest.exists()):
                    yield f"{name}:{n}: missing repository target {link}"


class Page(HTMLParser):
    def __init__(self, path):
        super().__init__()
        self.anchors = set()
        self.links = []
        self.feed(path.read_text(encoding="utf-8"))
        self.close()

    def handle_starttag(self, tag, attributes):
        attrs = dict(attributes)
        if "id" in attrs:
            self.anchors.add(attrs["id"])
        if tag == "a":
            if "name" in attrs:
                self.anchors.add(attrs["name"])
            if attrs.get("href"):
                self.links.append(attrs["href"])


def check_site(root):
    site = (root / read_json(root / "docfx.json")["build"]["dest"]).resolve()
    parse = functools.lru_cache(maxsize=None)(Page)
    for source in sorted(pages(root)):
        page = Path(source).with_suffix(".html")
        if not (site / page).is_file():
            yield f"{source}: DocFX did not render {page}"
            continue
        for link in parse(site / page).links:
            url = urlsplit(urljoin(f"https://docs.invalid/{page}", link))
            if url.netloc != "docs.invalid" or url.scheme != "https":
                continue
            target = (site / unquote(url.path).lstrip("/")).resolve()
            if url.path.endswith("/"):
                target /= "index.html"
            if not target.is_relative_to(site) or not target.is_file():
                yield f"{page}: missing rendered target {link}"
            elif url.fragment and target.suffix == ".html" and unquote(url.fragment) not in parse(target).anchors:
                yield f"{page}: missing fragment {link}"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", action="store_true", help="validate rendered guides after DocFX")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    checks = [check_site] if args.site else [check_navigation, check_modules, check_guides]
    errors = [error for check in checks for error in check(root)]
    if errors:
        raise SystemExit("\n".join(errors))
    print(f"Checked {len(pages(root))} guides ({', '.join(check.__name__ for check in checks)}).")


if __name__ == "__main__":
    main()
