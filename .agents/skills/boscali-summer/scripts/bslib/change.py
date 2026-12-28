"""Changing code safely: what a change touches, whether it compiles, whether it keeps the rules, and which tests to run."""

from __future__ import annotations

import json
import re
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from . import contracts, csharp, docs, doctor, rules
from .domain import Facts, event_flow, run_suites
from .kit import Kit, Result, capped, plural
from .navigate import _callees_of, _callers_of, _listing, _outline_type, _tree_lines, entry_point, guide_purpose
from .repo import AVIONICS_PROJECT, TESTS_PROJECT, BsError
from .symbols import GUIDE_KINDS, TYPES, Symbol, clip

SOURCE_LINES = 70  # context prints a member in full up to this length
MEMBER_LINES = 40  # and this many members of a type


# ---- before a change ---------------------------------------------------------------------------------------------


def context(facts: Facts, target: str) -> Result:
    """All that is worth knowing before changing a symbol, a file or an area."""
    try:  # an area first: 'Theater' is an extension before it is a class
        scope = facts.repo.scope(target)
        if (facts.repo.root / scope).is_dir():
            return _area_context(facts, scope)
    except BsError:
        pass
    path = facts.kit.symbols.path(target)
    return _file_context(facts, path) if path else _symbol_context(facts, facts.kit.symbols.one(target))


def _symbol_context(facts: Facts, symbol: Symbol) -> Result:
    kit = facts.kit
    lines = [symbol.line()]
    data = {**symbol.data()}
    size = sum(p["last"] - p["first"] + 1 for p in symbol.parts)
    if symbol.is_type and size > SOURCE_LINES:
        lines += _outline_type(kit, symbol, most=MEMBER_LINES)[1:]
    else:
        for part in symbol.parts:
            source = kit.symbols.lines(part["path"])[part["first"] - 1 : part["last"]]
            lines += [f"{n:>5}  {text}" for n, text in enumerate(source[: SOURCE_LINES * 2], part["first"])]
            if len(source) > SOURCE_LINES * 2:
                lines.append(f"  ... {len(source) - SOURCE_LINES * 2} more lines: bs show {symbol.name} --full")
    if kit.linked:
        above, below = kit.symbols.related(symbol, "vib" if symbol.is_type else "vi")
        lines += [f"based on {s.line()}" for s in above] + [f"implemented by {s.line()}" for s in below[:20]]
        if symbol.is_type:
            used = [r for r in kit.symbols.uses_of(symbol) if r["path"] not in {p["path"] for p in symbol.parts}]
            members = [m for m in kit.symbols.members(symbol) if "private" not in m.main["modifiers"]]
            for member in members:
                used += [r for r in kit.symbols.uses_of(member) if r["path"] not in {p["path"] for p in symbol.parts}]
            files = Counter(r["path"] for r in used)
            lines += ["", f"used from {plural(len(files), 'other file')}:", *capped([f"  {p}  ({n})" for p, n in files.most_common()], 25)]
            data["used_from"] = dict(files)
        elif symbol.main["kind"] == "event":
            raised, handled = event_flow(facts, symbol)
            lines += ["", *(f"raised by {r}" for r in raised or ["nothing"]), *(f"handled by {h}" for h in handled or ["nothing"])]
            data.update(raised=raised, handled=handled)
        else:
            tree = _callers_of(kit, symbol, 2, set(symbol.ids))
            lines += ["", "used by (two levels):", *(capped(_tree_lines(tree, 1), 40) or ["  " + (entry_point(kit, symbol) or "nothing in code")])]
            calls = _callees_of(kit, symbol, 1, set(symbol.ids))
            if calls:
                lines += ["calls:", *capped(_tree_lines(calls, 1), 25)]
            data.update(callers=tree, callees=calls)
    paths = {p["path"] for p in symbol.parts}
    more, extra = _surroundings(facts, paths, {symbol.name})
    return Result([*lines, "", *more], {**data, **extra})


def _file_context(facts: Facts, path: str) -> Result:
    kit = facts.kit
    lines = [f"{path}  ({len(kit.symbols.lines(path))} lines)"]
    types = kit.db_types(path)
    for symbol in types:
        lines += _outline_type(kit, symbol, most=MEMBER_LINES) if len(types) <= 3 else [symbol.line()]
    if len(types) > 3:
        lines.append(f"members: bs outline {path}")
    data: dict = {"path": path, "types": [t.data() for t in types]}
    if kit.linked:
        rows = kit.index.db.execute(
            "select files.path, count(*) n from refs join decls on decls.id = refs.target join files on files.id = refs.file "
            "where decls.file = (select id from files where path = ?) and files.path != ? group by files.path order by n desc", (path, path),
        ).fetchall()
        lines += ["", f"used from {plural(len(rows), 'other file')}:", *capped([f"  {r['path']}  ({r['n']})" for r in rows], 25)]
        data["used_from"] = {r["path"]: r["n"] for r in rows}
    more, extra = _surroundings(facts, {path}, {t.main["name"] for t in types})
    return Result([*lines, "", *more], {**data, **extra})


def _surroundings(facts: Facts, paths: set[str], names: set[str]) -> tuple[list[str], dict]:
    """What applies to files whatever is changed in them: guides, wiring, tests, outside locks, branches in flight."""
    lines: list[str] = []
    data: dict = {}
    guides = list(dict.fromkeys(g for p in sorted(paths) for g in facts.repo.guides(p)))
    if guides:
        lines.append("read first: " + ", ".join(guides))
    wiring = wired(facts, paths)
    lines += [f"{label}: {', '.join(found)}" for label, found in wiring.items()]
    compiled = {p: facts.linked_in.get(p, []) for p in sorted(paths) if p.startswith("src/")}
    suites = facts.suites_for(paths)
    if suites:
        lines.append("tested by: " + ", ".join(f"{s} ({n})" for s, n in list(suites.items())[:8]) + f"; run {run_suites(list(suites))}")
    offline = [p for p, projects in compiled.items() if not projects]
    if offline:
        lines.append("no offline test compiles " + ("this file" if len(compiled) == 1 else "these files" if len(offline) == len(compiled) else ", ".join(offline)) + ": bs typecheck is the check here")
    held = contracts.holders(facts, names | {p for p in paths if p.startswith("src/")})
    lines += held
    branches = facts.repo.branches_touching(paths)
    if branches:
        lines.append("also changed on unmerged branches: " + ", ".join(sorted(branches)[:12]) + ". Keep the edit small there")
    lines.append("when done: bs check")
    data.update(guides=guides, wiring=wiring, compiled_offline=compiled, suites=suites, nomodkit=held, branches=sorted(branches))
    return lines, data


def wired(facts: Facts, paths: set[str]) -> dict[str, list[str]]:
    """Units, ports, messages, patches, settings and join replays declared or registered in these files."""
    units = [f"{u['class']} '{u['id']}' of {m['class']}" for m in facts.modules for u in m["units"] if u["path"] in paths]
    slots = [f"{h['hub']}.{s['slot']}" for h in facts.hubs.values() for s in h["slots"] if any(b["path"] in paths for b in s["binds"])]
    messages = [m["message"] for m in facts.messages if m["path"] in paths or m["declared"].split(":")[0] in paths]
    patches = [f"{p['class']} on {', '.join(p['targets'][:2])}" for p in facts.patches if p["path"] in paths]
    settings = [f"[{s['section']}] {s['key']}" for s in facts.settings if s["path"] in paths]
    replays = [r["sends"] for r in facts.replays if r["path"] in paths]
    found = {"extension unit": units, "binds port": slots, "network messages": messages, "sends to late joiners": replays, "Harmony patches": patches, "settings": settings}
    return {k: list(dict.fromkeys(v))[:12] + ([f"and {len(v) - 12} more"] if len(v) > 12 else []) for k, v in found.items() if v}


def _area_context(facts: Facts, scope: str) -> Result:
    kit = facts.kit
    prefix = scope.rstrip("/") + "/"
    paths = {p for p in facts.repo.src_files if p.startswith(prefix)}
    guide = next(iter(facts.repo.guides(prefix + "x")), "")
    lines = [f"{scope}: {plural(len(paths), 'file')}" + (f"; guide {guide}" if guide else "")]
    purpose = guide_purpose(kit, prefix + "AGENTS.md")
    if purpose:
        lines.append(purpose)
    data: dict = {"scope": scope, "files": len(paths), "guide": guide}
    owner = facts.repo.owner(prefix + "x/x.cs")
    for module in facts.modules:
        if module["path"] in paths:
            lines.append(f"{module['class']} creates, in order: " + ", ".join(f"{u['class']} '{u['id']}'" for u in module["units"]) if module["units"] else f"{module['class']}: {module['path']}")
    if kit.linked:
        marks = "files.path like ? "
        top = kit.index.db.execute(
            f"select decls.id, count(*) n from refs join decls on decls.id = refs.target join files on files.id = decls.file "
            f"where {marks} and decls.kind in ('class','struct','interface','enum') and decls.container = '' group by decls.name, decls.namespace order by n desc limit 14", (prefix + "%",),
        ).fetchall()
        lines.append("most used types:")
        lines += [f"  {s.line()}" for s in kit.symbols.by_ids(r["id"] for r in top)]
        area = facts.repo.area(prefix + "x.cs") if not scope.startswith("src/Features") else owner
        uses, used = Counter(), Counter()
        for r in kit.index.db.execute(
            "select a.area aa, b.area ab, count(*) n from refs join files a on a.id = refs.file join decls on decls.id = refs.target join files b on b.id = decls.file "
            "where a.area != b.area and (a.area = ? or b.area = ?) and a.area != 'tests' group by a.area, b.area", (area, area),
        ):
            (uses if r["aa"] == area else used)[r["ab"] if r["aa"] == area else r["aa"]] += r["n"]
        lines.append("uses " + ", ".join(f"{a} {n}" for a, n in uses.most_common(10)))
        if used:
            lines.append("used by " + ", ".join(f"{a} {n}" for a, n in used.most_common(12)))
        data.update(uses=dict(uses), used_by=dict(used))
    big = sorted(paths, key=lambda p: -len(kit.symbols.lines(p)))[:6]
    lines.append("largest files: " + ", ".join(f"{p[len(prefix):]} {len(kit.symbols.lines(p))}" for p in big))
    counts = {k: len(v) for k, v in (("bound port", [1 for h in facts.hubs.values() for s in h["slots"] for b in s["binds"] if b["path"] in paths]), ("message", [m for m in facts.messages if m["path"] in paths]), ("patch", [p for p in facts.patches if p["path"] in paths]), ("setting", [s for s in facts.settings if s["path"] in paths])) if v}
    if counts:
        lines.append(", ".join(plural(n, k) for k, n in counts.items()) + f": bs net {owner}, bs patches {owner}, bs config {owner}, bs graph ports {owner}")
    branches = facts.repo.branches_touching(paths)
    if branches:
        lines.append("unmerged branches here: " + ", ".join(f"{b} ({len(f)})" for b, f in sorted(branches.items())))
    lines.append(f"next: bs map {scope.removeprefix('src/Features/').removeprefix('src/')}, bs find \"<words>\" --in {scope.removeprefix('src/Features/').removeprefix('src/')}, bs context <symbol>")
    return Result(lines, {**data, **counts})


# ---- the edited files --------------------------------------------------------------------------------------------


class Edits:
    """What differs from the commit the work started at, down to declarations."""

    def __init__(self, facts: Facts, base: str | None = None, paths: list[str] | None = None):
        repo = facts.repo
        self.start = repo.merge_base(base)
        self.all = paths or repo.changed(base)
        self.src = [p for p in self.all if p.startswith("src/") and p.endswith(".cs")]
        self.here = [p for p in self.src if (repo.root / p).is_file()]
        self.before = {p: repo.at(self.start, p) or "" for p in self.src}
        self.now = {p: repo.read(p) if p in self.here else "" for p in self.src}
        self.everywhere = facts.raw.get("src/GlobalUsings.cs", "")

    def reach(self) -> set[str]:
        """Names whose mention in another file means that file may no longer compile."""
        names, _ = self.declarations()
        for path in self.src:  # a new member of an interface breaks the types that implement it, and those name only the interface
            for text in (self.before[path], self.now[path]):
                names |= {d.name for d in csharp.scan(text) if d.kind == "interface" and any(m.container.split(".")[-1] == d.name and m.name in names for m in csharp.scan(text))}
                names |= {d.container.split(".")[-1] for d in csharp.scan(text) if "abstract" in d.modifiers.split() and d.container and d.name in names}
        return {n for n in names if len(n) > 1}

    def gone(self, facts: Facts) -> set[str]:
        """'namespace, owner, name' of each declaration that no longer stands where its users look for it."""
        left = {(d.namespace, d.container.split(".")[-1], d.name) for text in self.before.values() for d in csharp.scan(text) if d.kind not in ("member", "ctor")}
        now = {(r["namespace"], r["container"].split(".")[-1], r["name"]) for r in facts.db.execute("select distinct namespace, container, name from symbols where path like 'src/%'")}
        return {"\t".join(key) for key in left - now}

    def saw(self, path: str, namespaces: set[str]) -> bool:
        """Whether a file could name types of one of these namespaces before the edit."""
        text = self.before[path] + self.everywhere
        inside = re.findall(r"\bnamespace\s+([\w.]+)", text)
        return bool(namespaces & {*re.findall(r"\busing\s+([\w.]+)\s*;", text), *inside, *(n[:m.start()] for n in inside for m in re.finditer(r"\.", n))})

    def declarations(self) -> tuple[set[str], list[str]]:
        """(names whose declaration changed, one line per change). Bodies do not count."""
        names: set[str] = set()
        lines = []
        for path in self.src:
            old, new = (Counter((d.namespace if d.is_type else "", d.container, d.name, d.kind, d.modifiers, d.signature) for d in csharp.scan(t) if d.kind != "member") for t in (self.before[path], self.now[path]))
            for sign, some in (("-", old - new), ("+", new - old)):
                for namespace, container, name, kind, modifiers, signature in some:
                    names.add(name)
                    if "private" not in modifiers.split() and kind not in ("const",):
                        moved = f" in {namespace}" if namespace and any(k[1:3] == (container, name) and k[0] != namespace for k in old | new) else ""
                        lines.append(f"{sign} {path}  {clip(f'{container}: ' if container else '', 60)}{clip(signature, 150)}{moved}")
        return names, lines


def impact(facts: Facts, targets: list[str], base: str | None = None) -> Result:
    """Who could notice a change to these files, or to the ones already edited."""
    paths = [p for t in targets for p in [facts.kit.symbols.path(t) or facts.kit.symbols.one(t).main["path"]]] if targets else None
    edits = Edits(facts, base, paths)
    if not edits.src:
        return Result(["no changed file under src/"], {"files": []})
    names, changes = (set(), []) if targets else edits.declarations()
    kit = facts.kit
    lines = [f"{plural(len(edits.src), 'file')}: {', '.join(edits.src[:12])}" + (" ..." if len(edits.src) > 12 else "")]
    if changes:
        lines += ["visible declarations changed:", *capped([f"  {c}" for c in changes], 40)]
    users: Counter = Counter()
    if kit.linked:
        for path in edits.here:
            for r in kit.index.db.execute(
                "select files.path from refs join decls on decls.id = refs.target join files on files.id = refs.file where decls.file = (select id from files where path = ?) and files.path != ?"
                + (f" and decls.name in ({','.join('?' * len(names))})" if names and len(names) < 900 else ""), (path, path, *(names if names and len(names) < 900 else ())),
            ):
                if r["path"] not in edits.src:
                    users[r["path"]] += 1
        areas = Counter(facts.repo.area(p) for p in users)
        lines.append(("nothing else uses what changed" if not users else f"used from {plural(len(users), 'other file')}: " + ", ".join(f"{a} {n}" for a, n in areas.most_common())))
        lines += capped([f"  {p}  ({n})" for p, n in users.most_common()], 20)
    more, extra = _surroundings(facts, set(edits.src), names or {Path(p).stem.split(".")[0] for p in edits.src})
    return Result([*lines, *more], {"files": edits.src, "declarations": changes, "used_from": dict(users), **extra})


def typecheck(facts: Facts, base: str | None = None, everything: bool = False) -> Result:
    """Compiler errors in the mod's own code. Looks at the edited files and at every file that names something they declare anew."""
    kit = facts.kit
    if not kit.engine.available:
        raise BsError("the type check needs a .NET SDK 8 or later: see 'bs doctor'")
    edits = Edits(facts, base)
    if not edits.src and not everything:
        return Result(["no changed file under src/ (--all checks everything)"], {"files": 0, "findings": []})
    names, scope = edits.reach(), set(edits.here)
    if names:
        word = re.compile(r"\b(?:" + "|".join(map(re.escape, sorted(names))) + r")\b")
        scope |= {p for p, text in facts.raw.items() if p not in scope and word.search(text)}
    if everything or len(scope) > 400 or any("global using" in edits.now[p] + edits.before[p] for p in edits.src):
        scope = set(facts.repo.src_files)
    known = {w for text in edits.before.values() for w in re.findall(r"[A-Za-z_]\w*", text)}
    out = kit.engine.call("check", facts.repo.src_files, changed_from=edits.here, known_from=known, gone_from=edits.gone(facts), only_from=scope if len(scope) < len(facts.repo.src_files) else None)
    found = [dict(zip(("verdict", "id", "path", "line", "message"), row.split("\t"))) for row in out.splitlines()]
    found = [f for f in found if not _game_type_of_the_same_name(facts, edits, f)]
    errors = [f for f in found if f["verdict"] == "error"]
    first = [f for f in found if f["verdict"] == "first-use"]
    lines = [f"types: {plural(len(errors), 'error')} in {len(scope)} files checked ({len(edits.here)} changed)"]
    lines += [f"  {f['path']}:{f['line']}  {f['id']} {f['message']}" for f in errors]
    lines += [f"  {f['path']}:{f['line']}  warning {f['id']} {f['message']}" for f in found if f["verdict"] == "warning"]
    if first:
        lines.append("names no other file uses; without the game's DLLs only you can tell a new game member from a typo:")
        lines += [f"  {f['path']}:{f['line']}  {f['message'].split(' is not declared')[0]}" for f in first]
    return Result(lines, {"files": len(scope), "findings": found}, ok=not errors)


def _game_type_of_the_same_name(facts: Facts, edits: Edits, finding: dict) -> bool:
    """A name of the mod that the file already used before the edit without being able to see the mod's type: it means the game's."""
    name = re.match(r"'(\w+)' is a type of this mod", finding["message"])
    if not name or not re.search(rf"\b{name.group(1)}\b", edits.before.get(finding["path"], "")):
        return False
    homes = {r["namespace"] for r in facts.db.execute("select namespace from symbols where name = ? and container = ''", (name.group(1),))}
    return not edits.saw(finding["path"], homes | {d.namespace for text in edits.before.values() if name.group(1) in text for d in csharp.scan(text) if d.name == name.group(1)})


def review(facts: Facts, base: str | None = None) -> Result:
    """The rules on the edited files, plus what changed in shape: the first pass of a code review."""
    edits = Edits(facts, base)
    found = rules.findings(facts, set(edits.here), edits)
    breaches = [f for f in found if f["level"] == "breach"]
    names, changes = edits.declarations()
    lines = [f"{plural(len(edits.all), 'changed file')} since {edits.start[:10]}, {len(edits.src)} under src/; {plural(len(breaches), 'rule breach')}"]
    lines += _told(found)
    if changes:
        lines += ["visible declarations changed:", *capped([f"  {c}" for c in changes], 60)]
    before, now = (sum(t.count("\n") for t in side.values()) for side in (edits.before, edits.now))
    lines.append(f"src/ lines: {before} -> {now}")
    return Result(lines, {"start": edits.start, "files": edits.all, "findings": found, "declarations": changes}, ok=not breaches)


def _told(found: list[dict]) -> list[str]:
    """Breaches and notes, each rule's reason once."""
    texts = {r.id: r.text for r in rules.RULES}
    lines, told = [], set()
    for f in found:
        lines.append(f"  {'note: ' if f['level'] == 'note' else ''}{f['path']}" + (f":{f['line']}" if f["line"] else "") + f"  [{f['rule']}] {f['detail']}")
        if f["rule"] not in told:
            told.add(f["rule"])
            lines.append(f"      {texts.get(f['rule'], '')}")
    return lines


def health(facts: Facts) -> Result:
    """The rules on the whole repo, with the figures that show where it is heavy."""
    found = rules.findings(facts)
    sizes = {p: text.count("\n") for p, text in facts.raw.items()}
    db = facts.db
    typed = db.execute(f"select count(*), sum(doc != '') from symbols where path like 'src/%' and container = '' and kind in ({','.join('?' * len(TYPES))})", TYPES).fetchone()
    slots = [s for h in facts.hubs.values() for s in h["slots"]]
    figures = {
        "files": len(sizes), "lines": sum(sizes.values()), "files over 1500 lines": sum(n > 1500 for n in sizes.values()), "top-level types": typed[0], "types with a comment": typed[1],
        "units": sum(len(m["units"]) for m in facts.modules), "patches": len(facts.patches), "messages": len({m["message"] for m in facts.messages}), "ports": len(slots), "settings": len(facts.settings),
        "src files compiled offline": len([p for p in facts.linked_in if p in facts.raw]),
    }
    lines = [f"rules: {plural(len(found), 'breach')} of {len(rules.RULES)} rules", *_told(found), *(f"  {name:<28} {value:>7}" for name, value in figures.items())]
    return Result(lines, {"findings": found, "figures": figures}, ok=not found)


def rule_list(facts: Facts) -> Result:
    return Result([f"{r.id}: {r.text}" for r in rules.RULES], [{"id": r.id, "text": r.text} for r in rules.RULES])


# ---- running the checks ------------------------------------------------------------------------------------------


def check(facts: Facts, base: str | None = None, fast: bool = False, full: bool = False, quiet: bool = True, only: list[str] | None = None) -> Result:
    """Everything this machine can check, cheapest first."""
    parts: dict[str, Result] = {}
    edits = Edits(facts, base)
    found = rules.findings(facts, edits=edits)
    breaches = sum(f["level"] == "breach" for f in found)
    parts["rules"] = Result([plural(breaches, "breach") if breaches else f"ok ({len(rules.RULES)} rules)", *_told(found)], found, ok=not breaches)
    parts["docs"] = docs.lint(facts, edits)
    if not fast:
        if facts.kit.engine.available:
            suites = _affected_suites(facts, base, full, only)
            with ThreadPoolExecutor(1) as beside:  # the tests build and run in processes of their own, so they need not wait
                tests = beside.submit(_run_affected, facts, suites, quiet)
                parts["types"] = typecheck(facts, base, everything=full)
                parts["tests"] = tests.result()
        else:
            parts["types"] = Result(["NOT CHECKED: no .NET SDK 8 or later here (bs doctor)"])
            parts["tests"] = Result(["NOT RUN: no .NET SDK 8 or later here (bs doctor)"])
    lines = []
    for name, part in parts.items():
        text = part.lines[0].removeprefix(f"{name}: ")
        lines += [f"{name}: {'' if part.ok else 'FAILED, '}{text}", *part.lines[1:]]
    ok = all(p.ok for p in parts.values())
    return Result([*lines, "all passed" if ok else "FAILED"], {k: {"ok": p.ok, "result": p.data} for k, p in parts.items()}, ok=ok)


def _affected_suites(facts: Facts, base: str | None, full: bool, only: list[str] | None) -> list[str] | None:
    """The suites an edit can break: an empty list stands for all of them, None for none."""
    if full or only:
        return only or []
    edits = Edits(facts, base)
    if any(p.startswith("tests/") and "/Suites/" not in p for p in edits.all):
        return []
    touched = {p for p in edits.all if p.endswith(".cs")}
    return list(dict.fromkeys([*facts.suites_for(touched), "ArchitectureGuardTests"])) if touched else None


def _run_affected(facts: Facts, suites: list[str] | None, quiet: bool) -> Result:
    if suites is None:
        return Result(["ok (no code changed)"], [])
    if doctor.test_game_dir(facts.kit) is None or not doctor.restored(facts.kit, TESTS_PROJECT):
        return Result(["NOT RUN: this machine lacks what they build with. Run: bs doctor --setup"])
    return test(facts, suites, quiet=quiet)


def test(facts: Facts, suites: list[str], quiet: bool = True) -> Result:
    """Builds the offline test project and runs some or all of its suites; also builds the game-free library with its analyzers."""
    kit = facts.kit
    game = doctor.test_game_dir(kit)
    if game is None or not doctor.restored(kit, TESTS_PROJECT):
        raise BsError("this machine lacks what the offline tests build with. Run: bs doctor --setup")
    common = ["-c", "Release", "-nologo", "-v", "q", "--no-restore", f"-p:GameDir={game}"]
    projects = {AVIONICS_PROJECT: ["-warnaserror"], TESTS_PROJECT: []}
    with ThreadPoolExecutor(len(projects)) as both:
        builds = list(both.map(lambda p: kit.engine.run_dotnet("build", p, *common, *projects[p]), projects))
    for project, built in zip(projects, builds):
        if built.returncode != 0:
            errors = list(dict.fromkeys(re.sub(r" \[[^\]]+\]$", "", line.strip()) for line in built.stdout.splitlines() if re.search(r"\b(?:error|warning) [A-Z]+\d+", line)))
            return Result([f"{project} does not build", *(f"  {e}" for e in errors[:40] or built.stdout.splitlines()[-20:])], {"built": False, "errors": errors}, ok=False)
    dll = next((kit.repo.root / TESTS_PROJECT).parent.glob("bin/Release/net*/BoscaliSummer.Tests.dll"))
    ran = kit.engine.run_dotnet(str(dll), *(["--quiet"] if quiet else []), *suites)
    output = (ran.stdout + ran.stderr).strip().splitlines()
    head = f"{'ok' if ran.returncode == 0 else 'failed'} ({', '.join(suites[:6]) + (' ...' if len(suites) > 6 else '') if suites else 'all suites'})"
    shown = output if not quiet or ran.returncode else [line for line in output if line.startswith(("SKIPPED", "TOTAL"))]
    return Result([head, *(f"  {line}" for line in shown)], {"suites": suites, "exit": ran.returncode, "output": output}, ok=ran.returncode == 0)


# ---- moving code -------------------------------------------------------------------------------------------------


def split(facts: Facts, target: str | None, parts: list[str], plan: str | None = None, dry: bool = False) -> Result:
    """Moves members of one type, or whole types of one file, to new files and proves that nothing else changed."""
    kit = facts.kit
    if plan:
        spec = json.loads(Path(plan).read_text("utf-8"))
    else:
        if not target or not parts:
            raise BsError("say what goes where: bs split WarNet --to WarNet.Snapshots.cs=SendSnapshot,ReceiveSnapshot..ApplySnapshot, or whole types: bs split HudZones.cs --to HudText.cs=HudText")
        source = kit.symbols.path(target) or kit.symbols.one(target).main["path"]
        named = kit.symbols.resolve(target)
        types = {t.main["name"] for t in kit.db_types(source)}
        spec = {"file": source, "parts": [], **({"type": named[0].name} if named and named[0].is_type else {})}
        for part in parts:
            file, _, names = part.partition("=")
            if not names:
                raise BsError(f"'{part}' names nothing to move: write <file>=<member>,<first>..<last>,<type>")
            chosen = [n.strip() for n in names.split(",")]
            spec["parts"].append({"file": f"{source.rsplit('/', 1)[0]}/{file.rsplit('/', 1)[-1]}", "members": [n for n in chosen if n not in types], "types": [n for n in chosen if n in types]})
    folder = kit.repo.cache / "plan.json"
    folder.write_text(json.dumps(spec), "utf-8")
    out = kit.engine.call("split", facts.repo.compiled, plan=folder, dry_run=dry)
    rows = [r.split("\t") for r in out.splitlines()]
    lines = [("would write" if dry else "wrote") + " with the same members, bodies and attributes:", *(f"  {p}  {n} lines" for p, n in rows)]
    if not dry:
        lines += _link_beside(facts, spec["file"], [p["file"] for p in spec["parts"]])
    return Result(lines, {"plan": spec, "files": rows})


def _link_beside(facts: Facts, old: str, new: list[str]) -> list[str]:
    """Test projects list files one by one: whatever compiles the old file compiles the new ones too."""
    lines, what = [], "the new file" if len(new) == 1 else f"the {len(new)} new files"
    for project in (p for p in (TESTS_PROJECT, AVIONICS_PROJECT) if old in facts.repo.linked(p)):
        path, text = facts.repo.root / project, facts.repo.read(project)
        line = re.search(rf'^[ \t]*<Compile Include="[^";*]*/{re.escape(old.split("/", 1)[1])}"[^\n]*\n', text, re.M)
        if line:
            copies = "".join(line.group().replace(old.rsplit("/", 1)[1], name.rsplit("/", 1)[1]) for name in new)
            path.write_bytes((text[: line.end()] + copies + text[line.end():]).encode("utf-8"))
            lines.append(f"  {project} compiles {what} too")
        elif not any(p in facts.repo.read(project) for p in ("/Domain/*.cs",)) or "/Domain/" not in old:
            lines.append(f"  {project} compiles {old} but not {what}: add {'it' if len(new) == 1 else 'them'} there if a test needs {'it' if len(new) == 1 else 'them'}")
    return lines


def rename(facts: Facts, target: str, new: str, dry: bool = False) -> Result:
    """Renames a declaration and every reference that resolves to it."""
    symbol = facts.kit.symbols.one(target)
    if symbol.main["kind"] in GUIDE_KINDS:
        raise BsError("only code can be renamed")
    held = contracts.holders(facts, {symbol.name})
    out = facts.kit.engine.call("rename", facts.repo.compiled, path=symbol.main["path"], line=symbol.main["line"], name=symbol.main["name"], to=new, dry_run=dry)
    rows = [r.split("\t") for r in out.splitlines()]
    edits, unsure = [r for r in rows if r[0] == "edit"], [r for r in rows if r[0] != "edit"]
    lines = [f"{'would edit' if dry else 'edited'} {plural(len(edits), 'place')} in {plural(len({r[1] for r in edits}), 'file')}", *(f"  {r[1]}:{r[2]}  {r[3]}" for r in edits)]
    if unsure:
        lines.append("NOT CHANGED, look at each: a string or a use that cannot be resolved here")
        lines += [f"  {r[1]}:{r[2]}  {r[3]}" for r in unsure]
    lines += held
    if any(symbol.main["name"] in facts.repo.read(d) for d in facts.repo.docs):
        lines.append("guides mention the old name: " + ", ".join(d for d in facts.repo.docs if re.search(rf"\b{re.escape(symbol.main['name'])}\b", facts.repo.read(d))))
    return Result(lines, {"edits": edits, "unsure": unsure})


def dead(facts: Facts, area: str | None = None, limit: int = 100) -> Result:
    """Private or internal declarations nothing refers to. Candidates: look at each before deleting it."""
    kit = facts.kit
    kit.need_links()
    scope = facts.repo.scope(area)
    rows = kit.index.db.execute(
        "select * from symbols where path like ? and kind in ('method','field','property','const','event','class','struct','enum','interface','delegate') "
        "and id not in (select target from refs) and id not in (select source from refs where kind in ('v','i')) and modifiers not like '%override%' and attributes = '' order by path, line", ((scope or "src") + "%",),
    ).fetchall()
    texts: dict[str, int] = Counter(w for text in facts.raw.values() for w in set(re.findall(r'"([A-Za-z_]\w+)"', text)))
    found = []
    for row in rows:
        symbol = Symbol([row])
        if row["name"] in texts or entry_point(kit, symbol) or row["name"] in ("Dispose", "ToString") or re.search(r"\w\.\w+\(", row["signature"]):
            continue
        if row["kind"] in TYPES and (kit.index.db.execute("select 1 from decls where container = ? and namespace = ? and id in (select target from refs) limit 1", (symbol.name, row["namespace"])).fetchone() or "partial" in row["modifiers"]):
            continue
        owner = kit.symbols.resolve(row["container"]) if row["container"] else []
        if any(w in p["attributes"] for o in owner for p in o.parts for w in ("Serializable", "HarmonyPatch")):
            continue
        if "public" in row["modifiers"] and any(_outside_bases(kit, o) for o in owner):  # it may implement a member of one
            continue
        found.append((symbol, bool(contracts.holders(facts, {symbol.name})) if len(found) < limit else False))
    lines = [f"{plural(len(found), 'declaration')} without a reference. Reflection, Unity, the game or nomodkit may still use one"]
    lines += capped([f"  {s.line()}" + ("  (named in nomodkit)" if held else "") for s, held in found], limit)
    return Result(lines, [s.data() for s, _ in found])


def _outside_bases(kit: Kit, owner: Symbol) -> list[str]:
    """Bases and interfaces of a type that this repo does not declare, Unity's component classes aside: those have no public virtuals."""
    names = [n for p in owner.parts for n in re.findall(r"[A-Za-z_]\w*(?=\s*(?:<[^{]*>)?\s*(?:,|$|where\b))", p["signature"].partition(":")[2])]
    return [n for n in names if n not in ("MonoBehaviour", "Component", "object") and not any(s.main["path"].startswith("src/") for s in kit.symbols.resolve(n))]  # test stubs do not count


def dupes(facts: Facts, tokens: int = 45, area: str | None = None) -> Result:
    """Methods with the same body, names of locals aside: candidates for one shared helper."""
    out = facts.kit.engine.call("dupes", facts.repo.src_files, min_tokens=tokens)
    scope = facts.repo.scope(area)
    groups: dict[str, list[list[str]]] = defaultdict(list)
    for row in out.splitlines():
        group, size, path, line, name = row.split("\t")
        groups[group].append([size, path, line, name])
    shown = [g for g in groups.values() if any(r[1].startswith(scope) for r in g)]
    shown.sort(key=lambda g: -int(g[0][0]) * (len(g) - 1))
    lines = [f"{plural(len(shown), 'body')} of {tokens}+ tokens written more than once"]
    for group in shown:
        lines.append(f"{group[0][0]} tokens, {len(group)} times:")
        lines += [f"  {path}:{line}  {name}" for _, path, line, name in group]
    return Result(lines, [[{"path": p, "line": int(n), "name": m} for _, p, n, m in g] for g in shown])
