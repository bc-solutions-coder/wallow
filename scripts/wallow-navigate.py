#!/usr/bin/env python3
"""Resolve Wallow's generated HTTP clients and convention-based Wolverine handlers."""

import argparse
import json
import os
import re
import subprocess
import sys
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SPEC = Path("packages/sdk/openapi/v1.json")
SDK = Path("packages/sdk/src/generated/sdk.gen.ts")
QUERY = Path("packages/sdk/src/generated/@tanstack/react-query.gen.ts")


@dataclass
class Operation:
    key: str
    route: str
    aliases: set[str]
    lines: list[tuple[str, str]]
    errors: list[str]
    entries: list[tuple[str, str, str]]


def sources(*folders):
    paths = subprocess.check_output(
        ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", *folders]
    )
    for path in sorted(set(os.fsdecode(paths).split("\0"))):
        file = Path(path)
        if file.suffix not in {".cs", ".ts", ".tsx"} or not file.is_file() or file.is_symlink():
            continue
        if {"generated", "Migrations", "fixtures"} & set(file.parts) or ".gen." in file.name:
            continue
        # Preserve line numbers and omit examples in documentation comments.
        text = re.sub(
            r"^[ \t]*/\*.*?\*/",
            lambda m: "\n" * m[0].count("\n"),
            file.read_text(),
            flags=re.MULTILINE | re.DOTALL,
        )
        yield file, re.sub(r"^[ \t]*//.*", "", text, flags=re.MULTILINE)


def location(file, text, pos):
    line = text.count("\n", 0, pos) + 1
    return f"{file}:{line}"


def message_matches(text, name):
    """Distinguish the first handler parameter from a message sent inside a handler."""
    token = re.escape(name)
    rules = {
        "contract": rf"\b(?:record(?: class)?|class|struct)\s+{token}\b",
        "mapper": rf"public static {token} Map\(",
        "validator": rf"\bAbstractValidator\s*<\s*{token}\s*>",
        "handler": rf"^[ \t]*public\s+(?:static\s+)?(?:async\s+)?[\w<>,.? \t]+\s+"
        rf"(?:Handle(?:Async)?|Start)\s*\(\s*(?:\w+\.)*{token}\s+\w+",
    }
    for role, pattern in rules.items():
        for hit in re.finditer(pattern, text, re.MULTILINE):
            yield role, hit.start()

    # Direct construction, typed locals (including target-typed new) and retries
    # that publish a modified copy of the incoming command.
    for call in re.finditer(
        r"\b(PublishAsync|InvokeAsync|SendAsync|ScheduleAsync|CommitAndPublishAsync|"
        r"SaveChangesAndPublishAsync)(?:<[^;()]+>)?\s*\(\s*(new\s+(?:\w+\.)*)?(\w+)\b",
        text,
    ):
        verb, constructed, arg = call.groups()
        if constructed:
            matched = arg == name
        else:
            scope = text[text.rfind("\n    }", 0, call.start()) + 1 : call.start()]
            matched = re.search(rf"\b{token}\s+{arg}\b|\bvar\s+{arg}\s*=\s*new\s+{token}\b", scope)
        if matched:
            yield verb, call.start()


def message(name, files):
    if not re.fullmatch(r"[A-Za-z_]\w*", name):
        raise ValueError("Use an unqualified C# message type.")
    found = defaultdict(list)
    files = list(files)
    # A typed mapper produces the record that a command passes to the transactional writer.
    mappers = {
        file.stem
        for file, text in files
        if file.name.endswith("Mapper.cs") and f"public static {name} Map(" in text
    }
    for file, text in files:
        if mappers and "EventWriter.CommitAsync(" in text and file.is_relative_to("api/src"):
            for call in re.finditer(r"\b\w+EventWriter\.CommitAsync\([^;]+?\b(\w+Mapper)\.Map\(", text):
                if call[1] in mappers:
                    found["CommitAsync"].append(location(file, text, call.start()))
            # A notice can capture a mapped event before passing the same local
            # to the outbox. Match the mapper and the actual writer argument.
            for call in re.finditer(r"\b\w+EventWriter\.CommitAsync\(([^;]+)\);", text):
                scope = text[text.rfind("\n    }", 0, call.start()) + 1 : call.start()]
                for assignment in re.finditer(
                    rf"\b{name}\s+(\w+)\s*=\s*(\w+Mapper)\.Map\(", scope
                ):
                    if assignment[2] in mappers and re.search(
                        rf",\s*{assignment[1]}\s*,", call[1]
                    ):
                        found["CommitAsync"].append(location(file, text, call.start()))
                        break
        if name not in text:
            continue
        ref = re.search(rf"\b{name}\b", text)
        if not ref:
            continue
        if file.is_relative_to("api/tests"):
            found["test"].append(location(file, text, ref.start()))
            continue
        matches = list(message_matches(text, name))
        for role, pos in matches or [("reference", ref.start())]:
            found[role].append(location(file, text, pos))
    if not found:
        raise ValueError(f"No source references for {name}.")
    print(name)
    for role in sorted(found):
        for link in found[role]:
            print(f"  {role:14} {link}")
    publishers = {"PublishAsync", "CommitAndPublishAsync", "SaveChangesAndPublishAsync", "CommitAsync"}
    if name.endswith("Event") and not publishers.intersection(found):
        print("  Publication unverified. No matching publisher found in the source.")
    if not found["handler"]:
        print("  No matching first-parameter handler found. Check indirect dispatch and aliases.")


def actions(files):
    """Join a partial controller's method to the base route declared in another file."""
    prefixes = {}
    methods = defaultdict(list)
    for file, text in files:
        if "Controller" not in file.name:
            continue
        cls = re.search(r"\bclass\s+(\w+)Controller\b", text)
        if not cls:
            continue
        controller = cls[1]
        prefix = re.search(r'\[Route\("([^"]+)"\)\]', text[: cls.start()])
        if prefix:
            prefixes[controller] = prefix[1].replace("{version:apiVersion}", "1")
        for attr in re.finditer(r'\[Http(Get|Post|Put|Delete|Patch)(?:\("([^"]*)"\))?\]', text):
            method = re.search(
                r"^    public [\w<>,.? ]+? (\w+)\(", text[attr.end() :], re.MULTILINE
            )
            if not method:
                continue
            pos = attr.end() + method.start()
            body = text[pos:].split("\n    }", 1)[0]
            # Wallow.Api TransformOperationId uses ControllerName + MethodInfo.Name.
            methods[controller + method[1]].append(
                (
                    controller,
                    method[1],
                    attr[1].upper(),
                    attr[2] or "",
                    location(file, text, pos),
                    body,
                )
            )
    return prefixes, methods


def argument_type(body, offset):
    """Resolve only visible constructions and typed locals, never a folder or method name."""
    arg = re.match(r"\s*(?:new\s+([\w.]+)|(\w+)\s*(?=[,)]))", body[offset:])
    if not arg:
        return None
    if arg[1]:
        return arg[1].split(".")[-1]
    declaration = re.search(
        rf"\b(?:var\s+{arg[2]}\s*=\s*new\s+([\w.]+)|([A-Z]\w*)\s+{arg[2]}\b)", body[:offset]
    )
    if declaration:
        return (declaration[1] or declaration[2]).split(".")[-1]
    return None


def service_candidates(files, contract, method):
    """Find implementations by declared interface, including methods in another partial."""
    classes = {contract}
    for _, text in files:
        if contract in text:
            classes.update(re.findall(rf"\bclass\s+(\w+)[^;{{}}]*:[^;{{}}]*\b{contract}\b", text))
    for file, text in files:
        if method not in text:
            continue
        for cls in re.finditer(r"\bclass\s+(\w+)(.*?)(?=\bclass\s+|\Z)", text, re.DOTALL):
            if cls[1] in classes:
                for match in re.finditer(rf"\bpublic\s+[\w<>,.? \t]+\s+{method}\s*\(", cls[2]):
                    yield location(file, text, cls.start(2) + match.start())


def action_trace(files, controller, link, body):
    """Source calls are observable. DI resolution and Wolverine registration are candidates."""
    injected = {}
    for _, text in files:
        if controller not in text:
            continue
        for ctor in re.finditer(rf"\bclass\s+{controller}\s*\(([^)]*)\)", text):
            for contract, name in re.findall(r"\b(\w+)(?:<[^>]+>)?\s+(\w+)\b", ctor[1]):
                injected[name] = contract

    # Ignore comments and quoted examples without changing source line numbers.
    body = re.sub(
        r'//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"',
        lambda m: "\n" * m[0].count("\n"),
        body,
        flags=re.DOTALL,
    )
    for request in re.findall(r"\[FromBody\]\s+(\w+)", body):
        yield "HTTP body", request
    path, line = link.rsplit(":", 1)
    seen = set()
    for call in re.finditer(r"\b(\w+)\.(\w+)(?:<[^;()]+>)?\s*\(", body):
        receiver, method = call.groups()
        contract = injected.get(receiver)
        if not contract and not method.endswith("Async"):
            continue
        symbol = f"{receiver}.{method}"
        number = int(line) + body.count("\n", 0, call.start())
        site = f"{path}:{number}"
        if contract == "IMessageBus":
            seen.add(symbol)
            request = argument_type(body, call.end())
            yield "bus call", f"{symbol}  {site}"
            if not request:
                yield "unresolved", f"{symbol} message type"
                continue
            yield "message", request
            seen.add(request)
            candidates = [
                location(file, text, pos)
                for file, text in files
                if request in text
                for role, pos in message_matches(text, request)
                if role == "handler"
            ]
            for candidate in candidates:
                yield "handler candidate", candidate
            if not candidates:
                yield "unresolved", f"no first-parameter handler for {request}"
        elif symbol not in seen:
            seen.add(symbol)
            yield "direct call", f"{symbol}  {site}"
            candidates = list(service_candidates(files, contract, method)) if contract else []
            for candidate in candidates:
                yield "service candidate", f"{contract}  {candidate}"
            if not candidates:
                yield "unresolved", f"{contract or receiver}.{method} implementation"
    hints = re.findall(r"\b(?!FromQuery\b)[A-Z]\w+(?:Command|Query|Event)\b|\b\w+\.\w+Async\b", body)
    for reference in dict.fromkeys(hints):
        if reference not in seen:
            yield "reference only", reference
    if not seen:
        yield "unresolved", "check local helpers and indirect calls"


def feature_tests(action, source, shared):
    """Use the same mirrors and shared scenarios as the architecture tests."""
    tests = Path("api/tests")
    if action in shared:
        target = shared[action]
        path = tests / target["Path"]
        text = path.read_text()
        match = re.search(rf"\b{re.escape(target['Method'])}\s*\(", text)
        if match:
            yield location(path, text, match.start())
        return
    parts = source.parts
    if "Features" not in parts:
        return
    module = parts[parts.index("Modules") + 1]
    mirror = tests / "Modules" / module / f"Wallow.{module}.Tests"
    directory = mirror.joinpath(*parts[parts.index("Features") : -1])
    for path in sorted(directory.glob("*.cs")):
        text = path.read_text()
        match = re.search(r"\[(?:Fact|Theory)\b", text)
        if match:
            yield location(path, text, match.start())


def operations(backend=None):
    shared = json.loads(
        Path("api/tests/Wallow.Architecture.Tests/Modules/SharedFeatureTests.json").read_text()
    )
    snapshot = SPEC.read_text()
    sdk = SDK.read_text()
    query = QUERY.read_text()
    prefixes, methods = actions(backend if backend is not None else sources("api/src/Modules"))
    functions = {
        m[1]: m
        for m in re.finditer(r"^export const (\w+) = .*?^\}\);", sdk, re.MULTILINE | re.DOTALL)
    }
    helpers = {
        m[1]: location(QUERY, query, m.start())
        for m in re.finditer(r"^export const (\w+) =", query, re.MULTILINE)
    }
    spec_links = {
        m[1]: location(SPEC, snapshot, m.start())
        for m in re.finditer(r'"operationId"\s*:\s*"(\w+)"', snapshot)
    }
    seen = set()
    for path, entries in json.loads(snapshot)["paths"].items():
        for verb, operation in entries.items():
            if verb not in {"get", "put", "post", "patch", "delete", "head", "options", "trace"}:
                continue
            key = operation.get("operationId")
            if key not in spec_links:
                raise ValueError(f"Missing or unsupported operation ID for {verb} {path}")
            if key in seen:
                raise ValueError(f"Duplicate operation ID {key}")
            seen.add(key)
            fn = key[0].lower() + key[1:]
            route = f"{verb.upper()} {path}"
            aliases = {key, fn, path, route}
            lines = [("OpenAPI", spec_links[key])]
            errors = []
            for suffix in (
                "Mutation",
                "Options",
                "QueryKey",
                "InfiniteOptions",
                "InfiniteQueryKey",
            ):
                if fn + suffix in helpers:
                    aliases.add(fn + suffix)
                    lines.append((fn + suffix, helpers[fn + suffix]))
            generated = functions.get(fn)
            if generated:
                lines.append((fn, location(SDK, sdk, generated.start())))
            if (
                not generated
                or f".{verb}<" not in generated[0]
                or f"url: '{path}'" not in generated[0]
            ):
                errors.append("SDK function missing or verb/path mismatch")
            if len(methods[key]) != 1:
                errors.append(f"expected one controller action, found {len(methods[key])}")
            entries = []
            for cls, method, http, tail, link, body in methods[key]:
                action = f"{cls}Controller.{method}"
                lines.append((action, link))
                source = Path(link.rsplit(":", 1)[0])
                tests = list(feature_tests(action, source, shared))
                if not tests:
                    errors.append(f"no feature or shared test for {action}")
                lines.extend(("C# test", test) for test in tests)
                aliases.add(action)
                url = ("/" + prefixes.get(cls, "") + "/" + tail).rstrip("/")
                url = re.sub(r":\w+\}", "}", url)
                if f"{http} {url}" != route:
                    errors.append(f"controller declares {http} {url}")
                entries.append((f"{cls}Controller", link, body))
            yield Operation(key, route, aliases, lines, errors, entries)


def http(term):
    files = dict(sources("apps", "packages"))
    by_file = term.endswith((".ts", ".tsx"))
    if by_file and Path(term) not in files:
        raise ValueError("Use a repository-relative, non-generated TypeScript path.")
    symbols = set(re.findall(r"\b\w+\b", files[Path(term)])) if by_file else {term.casefold()}
    matches = []
    backend = list(sources("api/src"))
    for op in operations(backend):
        if symbols & (op.aliases if by_file else {a.casefold() for a in op.aliases}):
            matches.append(op)
    if not matches:
        raise ValueError(
            "No match. Use an SDK symbol, app file, operation ID, action or OpenAPI path template."
        )
    if not by_file and len(matches) > 1:
        for op in matches:
            print(op.route, op.key)
        raise ValueError("Specify the verb or operation ID.")
    failures = []
    for op in matches:
        print(op.route, op.key)
        pattern = (
            r"\b(?:"
            + "|".join(re.escape(a) for a in sorted(op.aliases) if a.isidentifier())
            + r")\b"
        )
        for file, text in files.items():
            ref = re.search(pattern + r"\s*\(", text) or re.search(pattern, text)
            if ref:
                role = "test" if re.search(r"\.(test|spec)\.", file.name) else "TS reference"
                print(f"  {role}  {location(file, text, ref.start())}")
        for label, value in op.lines:
            print(f"  {label}  {value}")
        for entry in op.entries:
            for label, value in action_trace(backend, *entry):
                print(f"  {label}  {value}")
        failures.extend(f"{op.key}: {error}" for error in op.errors)
    if failures:
        raise ValueError("\n".join(failures))


def check():
    failures = []
    count = 0
    for op in operations():
        count += 1
        failures.extend(f"{op.key}: {error}" for error in op.errors)
    if failures or not count:
        raise ValueError("\n".join(failures) or "No HTTP operations found.")
    print(f"{count} OpenAPI operations match generated SDK functions and C# action routes.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("message", help="Wolverine publishers and handlers").add_argument("type")
    commands.add_parser(
        "http", help="SDK symbol, TS file, operation ID, controller action or route"
    ).add_argument("operation", nargs="+")
    commands.add_parser("check", help="Verify every OpenAPI operation against SDK and C#")
    args = parser.parse_args()
    os.chdir(ROOT)
    if args.command == "message":
        message(args.type, sources("api/src", "api/tests"))
    elif args.command == "http":
        http(" ".join(args.operation))
    else:
        check()


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
