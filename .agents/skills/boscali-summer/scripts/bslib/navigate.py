"""Finding and reading code: find, show, outline, map, refs, callers, callees, uses."""

from __future__ import annotations

import re
from collections import Counter, defaultdict

from .kit import Kit, Result, capped, plural
from .repo import LAYERS, BsError
from .symbols import KINDS, TYPES, Symbol, clip

UNITY_MESSAGES = set(
    "Awake Start OnEnable OnDisable OnDestroy Update LateUpdate FixedUpdate OnGUI OnRenderObject OnPreRender OnPostRender OnWillRenderObject "
    "OnTriggerEnter OnTriggerExit OnTriggerStay OnCollisionEnter OnCollisionExit OnCollisionStay OnBecameVisible OnBecameInvisible OnValidate "
    "OnApplicationQuit OnApplicationFocus OnApplicationPause OnParticleCollision OnTransformParentChanged OnRectTransformDimensionsChange".split()
)
HARMONY_METHODS = set("Prefix Postfix Transpiler Finalizer Prepare Cleanup TargetMethod TargetMethods ReversePatch".split())


def find(kit: Kit, query: str, area: str | None = None, kinds: list[str] | None = None, limit: int = 15) -> Result:
    hits = kit.search.find(query, kit.repo.scope(area), set(kinds) if kinds else None, limit or 200)
    if not hits:
        return Result([f"nothing matches '{query}'. Try other words, or rg for exact text."], [], ok=False)
    return Result([h.line() for h in hits], [h.data() for h in hits])


def show(kit: Kit, target: str, full: bool = False, limit: int = 160) -> Result:
    lines, data = [], []
    symbols = kit.symbols.need(target)
    if len(symbols) > 6:
        kit.symbols.one(target)
    for symbol in symbols:
        size = sum(p["last"] - p["first"] + 1 for p in symbol.parts)
        if symbol.is_type and size > limit and not full:
            lines += [*_outline_type(kit, symbol), f"({size} lines; --full prints the source, or show one member)"]
            data.append(symbol.data())
            continue
        for part in symbol.parts:
            source = kit.symbols.lines(part["path"])[part["first"] - 1 : part["last"]]
            lines.append(f"{part['path']}:{part['first']}-{part['last']}  {symbol.name}")
            lines += [f"{n:>5}  {text}" for n, text in enumerate(source, part["first"])]
            data.append({**symbol.data(), "path": part["path"], "first": part["first"], "last": part["last"], "source": "\n".join(source)})
    return Result(lines, data)


def outline(kit: Kit, target: str, types_only: bool = False) -> Result:
    path = kit.symbols.path(target)
    if path:
        rows = kit.index.db.execute("select * from symbols where path = ? order by first, line", (path,)).fetchall()
        rows = [r for r in rows if not types_only or r["kind"] in TYPES]
        lines = [f"{path}  ({len(kit.symbols.lines(path))} lines, {kit.repo.area(path)})"]
        for row in rows:
            depth = row["container"].count(".") + 1 if row["container"] else 0
            lines.append(_member_line(row, "  " * depth))
        return Result(lines, [Symbol([r]).data() for r in rows])
    symbols = [s for s in kit.symbols.need(target)]
    types = [s for s in symbols if s.is_type] or symbols
    lines = [line for s in types for line in (_outline_type(kit, s) if s.is_type and not types_only else [s.line()])]
    return Result(lines, [{**s.data(), "members": [m.data() for m in kit.symbols.members(s)]} for s in types])


def _outline_type(kit: Kit, symbol: Symbol, most: int = 0) -> list[str]:
    """A type's members, file by file. With a limit, those that other files use most."""
    lines = [symbol.line()]
    parts = {p["path"]: p for p in symbol.parts}
    members = kit.symbols.members(symbol)
    shown = members
    if most and len(members) > most:
        count = lambda m: sum(r["path"] != m.main["path"] for r in kit.symbols.uses_of(m)) if kit.linked else 0
        visible = [m for m in members if "private" not in m.main["modifiers"]]
        best = {m.main["id"] for m in sorted(visible, key=count, reverse=True)[:most]}
        shown = [m for m in visible if m.main["id"] in best]
    used = {m.main["path"] for m in shown}
    for path, part in parts.items():
        if len(parts) > 1:
            lines.append(f"  {path}" + (f" | {clip(part['doc'], 150)}" if part["doc"] and part["doc"] != symbol.main["doc"] else ""))
        if path in used:
            lines += [_member_line(m.main, "  ") for m in shown if m.main["path"] == path]
    if len(shown) < len(members):
        lines.append(f"  the {len(shown)} of {len(members)} members that other files use most; all of them: bs outline {symbol.name}")
    return lines


def _member_line(row, indent: str) -> str:
    text = clip(row["signature"] if row["kind"] != "member" else row["name"], 170)
    return f"{row['line']:>5}{indent}{text}" + (f" | {clip(row['doc'], 110)}" if row["doc"] else "")


# ---- map ---------------------------------------------------------------------------------------------------------


def map_(kit: Kit, area: str | None = None) -> Result:
    if not area:
        return _map_root(kit)
    scope = kit.repo.scope(area)
    files = [f for f in kit.repo.files if f == scope or f.startswith(scope.rstrip("/") + "/")]
    groups: dict[str, list[str]] = defaultdict(list)
    for f in files:
        groups[f.rsplit("/", 1)[0]].append(f)
    guides = kit.repo.guides(scope + "/x")
    lines = [f"{scope}: {plural(len(files), 'file')}" + (f"; read {guides[0]} first" if guides else "")]
    data = []
    for folder in sorted(groups, key=lambda f: (f.count("/"), LAYERS.index(f.rsplit("/", 1)[1]) if f.rsplit("/", 1)[1] in LAYERS else 9, f)):
        lines.append(f"{folder}/")
        for path in groups[folder]:
            purpose = kit_purpose(kit, path)
            lines.append(f"  {path.rsplit('/', 1)[1]:<38} {len(kit.symbols.lines(path)):>5}  {purpose}")
            data.append({"path": path, "lines": len(kit.symbols.lines(path)), "purpose": purpose})
    return Result(lines, data)


def _map_root(kit: Kit) -> Result:
    counts = Counter(r["area"] for r in kit.index.db.execute("select area from files where path like '%.cs'"))
    lines, data = ["area                 files  what it is"], []
    order = sorted(counts, key=lambda a: (not a.startswith("Core"), a in ("Root", "tests"), a))
    for area in order:
        folder = {"Root": "src", "tests": "tests/BoscaliSummer.Tests"}.get(area) or (f"src/{area}" if area.startswith("Core") else f"src/Features/{area}")
        purpose = guide_purpose(kit, f"{folder}/AGENTS.md")
        lines.append(f"{area:<20} {counts[area]:>5}  {purpose}")
        data.append({"area": area, "files": counts[area], "purpose": purpose})
    return Result([*lines, "", "Next: bs map <area>, bs context <area|symbol|path>, bs find \"<words>\""], data)


def guide_purpose(kit: Kit, path: str) -> str:
    """The first sentence of a guide's opening paragraph."""
    if not (kit.repo.root / path).is_file():
        return ""
    body = re.sub(r"\A#[^\n]*\n+", "", kit.repo.read(path))
    paragraph = " ".join(body.split("\n\n")[0].split())
    paragraph = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", paragraph).replace("`", "").replace("**", "")
    return clip(re.split(r"(?<=[.!?])\s+(?=[A-Z])", paragraph)[0], 170)


def kit_purpose(kit: Kit, path: str) -> str:
    """One line on a file: the comment on its main type, or else the names of its types."""
    rows = kit.index.db.execute(f"select * from symbols where path = ? and container = '' and kind in ({','.join('?' * len(TYPES))}) order by line", (path, *TYPES)).fetchall()
    stem = path.rsplit("/", 1)[1].split(".")[0]
    main = next((r for r in rows if r["name"] == stem), None) or next((r for r in rows if r["doc"]), None) or (rows[0] if rows else None)
    if main is None:
        return ""
    return clip(main["doc"], 150) if main["doc"] else clip(", ".join(dict.fromkeys(r["name"] for r in rows)), 110)


# ---- references --------------------------------------------------------------------------------------------------


def refs(kit: Kit, target: str, area: str | None = None, kinds: str = "", limit: int = 300) -> Result:
    if not kit.linked:
        return _text_refs(kit, target, area, limit)
    try:
        symbols = kit.symbols.need(target)
    except BsError:
        if "." in target and _outside(kit, target):
            return uses(kit, target, area, limit)
        raise
    if len({(s.main["namespace"], s.main["container"]) for s in symbols}) > 1:
        kit.symbols.one(target)
    lines, data = [], []
    scope = kit.repo.scope(area)
    for symbol in symbols:
        rows = _within(kit.symbols.uses_of(symbol, kinds or "cgrwusntoa"), scope)
        lines.append(symbol.line())
        lines += _listing(kit, rows, limit)
        data.append({**symbol.data(), "references": _rows_data(kit, rows)})
        above, below = kit.symbols.related(symbol)
        for base in above:
            through = _within(kit.symbols.uses_of(base, kinds or "cgrwusntoa"), scope)
            lines.append(f"also reached through {base.line()}")
            lines += _listing(kit, through, limit)
            data[-1].setdefault("through", []).append({**base.data(), "references": _rows_data(kit, through)})
        if below:
            lines.append(f"implemented or overridden by {plural(len(below), 'member')}:")
            lines += [f"  {s.line()}" for s in below]
            data[-1]["implemented_by"] = [s.data() for s in below]
        if symbol.is_type:
            _, derived = kit.symbols.related(symbol, "b")
            if derived:
                lines.append(f"base of {plural(len(derived), 'type')}:")
                lines += [f"  {s.line()}" for s in derived]
                data[-1]["derived"] = [s.data() for s in derived]
        note = entry_point(kit, symbol)
        if note and not rows:
            lines.append(f"no reference in code, and that is normal: {note}")
    return Result(lines, data)


def _within(rows, scope: str) -> list:
    return [r for r in rows if not scope or r["path"] == scope or r["path"].startswith(scope.rstrip("/") + "/")]


def _listing(kit: Kit, rows: list, limit: int) -> list[str]:
    """'12 references: 9 call, 3 read', then each place under its file."""
    counts = Counter(KINDS[r["kind"]] for r in rows)
    total = f"{plural(len(rows), 'reference')}" + (": " + ", ".join(f"{n} {k}" for k, n in counts.most_common()) if rows else "")
    lines, current = [], None
    for r in rows:
        if r["path"] != current:
            current = r["path"]
            lines.append(current)
        inside = kit.symbols.names.get(r["source"], "")
        lines.append(f"  {r['line']:>5} {KINDS[r['kind']]} in {inside}: {clip(kit.symbols.text(r['path'], r['line']), 200)}")
    return [total, *capped(lines, limit)]


def _rows_data(kit: Kit, rows: list) -> list[dict]:
    return [{"path": r["path"], "line": r["line"], "kind": KINDS[r["kind"]], "in": kit.symbols.names.get(r["source"], ""), "text": kit.symbols.text(r["path"], r["line"])} for r in rows]


def _text_refs(kit: Kit, target: str, area: str | None, limit: int) -> Result:
    """Word matches, for a machine without a .NET SDK. Says so, because they are not resolved."""
    name = re.sub(r"[(<].*", "", target).rsplit(".", 1)[-1]
    word = re.compile(rf"\b{re.escape(name)}\b")
    lines, data = [], []
    for path in _files_within(kit, area):
        text = kit.repo.read(path)
        if not word.search(text):
            continue
        found = [(n, t.strip()) for n, t in enumerate(text.split("\n"), 1) if word.search(t)]
        lines += [path, *(f"  {n:>5} {clip(t, 200)}" for n, t in found)]
        data += [{"path": path, "line": n, "text": t} for n, t in found]
    head = f"{plural(len(data), 'line')} with the word '{name}'. TEXT MATCHES ONLY: without a .NET SDK 8 (bs doctor) other things of that name are in here too."
    return Result([head, *capped(lines, limit)], data)


def _files_within(kit: Kit, area: str | None) -> list[str]:
    scope = kit.repo.scope(area)
    return [f for f in kit.repo.files if not scope or f == scope or f.startswith(scope.rstrip("/") + "/")]


def _outside(kit: Kit, target: str) -> list:
    """Uses of something this repo does not declare: a game, Unity, Mirage or BepInEx type or member."""
    owner, _, member = re.sub(r"[(<].*", "", target).rpartition(".")
    base = ("select outside.*, files.path, files.area from outside join files on files.id = outside.file where ", " order by files.path, outside.line")
    if owner:
        rows = kit.index.db.execute(base[0] + "type = ? and member = ?" + base[1], (owner.rsplit(".", 1)[-1], member)).fetchall()
        if rows:
            return rows
    return kit.index.db.execute(base[0] + "type = ?" + base[1], (member,)).fetchall()


def uses(kit: Kit, target: str, area: str | None = None, limit: int = 300) -> Result:
    """Where the mod touches a type or member of the game or of a library."""
    kit.need_links()
    rows = _within(_outside(kit, target), kit.repo.scope(area))
    member = re.sub(r"[(<].*", "", target).rpartition(".")[2]
    if not rows:
        own = kit.symbols.resolve(target)
        if own:
            raise BsError(f"'{target}' is declared in this repo: use bs refs {target}")
        known = [r["type"] for r in kit.index.db.execute("select type, count(*) n from outside where type like ? group by type order by n desc limit 8", (f"%{member}%",))]
        raise BsError(f"no use of '{target}'" + (f"; types with such a name: {', '.join(known)}" if known else ""))
    lines = [f"{target} (not declared here): {plural(len(rows), 'use')} in {plural(len({r['path'] for r in rows}), 'file')}"]
    whole_type = all(r["type"] == member for r in rows)
    if whole_type:
        counts = Counter(r["member"] for r in rows if r["member"])
        lines.append("members: " + ", ".join(f"{m} {n}" for m, n in counts.most_common(60)))
        by_file = Counter(r["path"] for r in rows)
        lines += capped([f"  {p}: {n}" for p, n in sorted(by_file.items())], limit)
        lines.append(f"One member, line by line: bs uses {member}.<member>")
    else:
        lines += _listing(kit, rows, limit)[1:]
    unknown = [] if whole_type else _within(kit.index.db.execute(
        "select outside.*, files.path, files.area from outside join files on files.id = outside.file where type = '?' and member = ? order by files.path, outside.line", (member,)
    ).fetchall(), kit.repo.scope(area))
    if unknown:
        lines.append(f"and {plural(len(unknown), 'use')} of '.{member}' on a value whose type cannot be told without the game's DLLs:")
        lines += _listing(kit, unknown, limit)[1:]
    return Result(lines, {"uses": _rows_data(kit, rows), "unknown_receiver": _rows_data(kit, unknown)})


# ---- calls -------------------------------------------------------------------------------------------------------


def entry_point(kit: Kit, symbol: Symbol) -> str:
    """Why a member runs although no code calls it, or ''."""
    if symbol.is_type or not symbol.main["container"]:
        return "the patch class is listed in a PatchTypes" if "HarmonyPatch" in symbol.main["attributes"] else ""
    owner = kit.index.db.execute(
        "select attributes, signature from decls where name = ? and namespace = ? and kind in ('class','struct') and file in (select file from decls where id = ?)",
        (symbol.main["container"].rsplit(".", 1)[-1], symbol.main["namespace"], symbol.main["id"]),
    ).fetchone()
    name = symbol.main["name"]
    if (owner and "HarmonyPatch" in owner["attributes"] and name in HARMONY_METHODS) or "Harmony" in symbol.main["attributes"]:
        return "Harmony runs it as part of a patch"
    if name in UNITY_MESSAGES and symbol.main["kind"] == "method":
        return "Unity calls it by name"
    return ""


def callers(kit: Kit, target: str, depth: int = 1, limit: int = 200) -> Result:
    return _calls(kit, target, depth, limit, up=True)


def callees(kit: Kit, target: str, depth: int = 1, limit: int = 200) -> Result:
    return _calls(kit, target, depth, limit, up=False)


def _calls(kit: Kit, target: str, depth: int, limit: int, up: bool) -> Result:
    kit.need_links()
    symbols = kit.symbols.need(target)
    if len({(s.main["namespace"], s.main["container"]) for s in symbols}) > 1:
        kit.symbols.one(target)
    lines, data = [], []
    for symbol in symbols:
        lines.append(symbol.line())
        seen = set(symbol.ids)
        tree = _callers_of(kit, symbol, depth, seen) if up else _callees_of(kit, symbol, depth, seen)
        body = _tree_lines(tree, 1)
        lines += capped(body, limit) if body else ["  " + ((entry_point(kit, symbol) or "nothing calls it") if up else "calls nothing declared here")]
        if not up:
            game = kit.index.db.execute(f"select type, member, count(*) n from outside where source in ({','.join('?' * len(symbol.ids))}) and kind in ('c','n','g') group by type, member order by n desc", symbol.ids).fetchall()
            if game:
                lines.append("  game and library calls: " + clip(", ".join(f"{r['type']}.{r['member']}" for r in game), 600))
        data.append({**symbol.data(), "callers" if up else "callees": tree})
    return Result(lines, data)


def _tree_lines(tree: list[dict], depth: int) -> list[str]:
    lines = []
    for node in tree:
        at = ",".join(map(str, node["lines"][:8])) + (",..." if len(node["lines"]) > 8 else "")
        lines.append(f"{'  ' * depth}{node['name']}  {node['path']}:{at}" + (f"  ({node['note']})" if node["note"] else ""))
        lines += _tree_lines(node["next"], depth + 1)
    return lines


def _callers_of(kit: Kit, symbol: Symbol, depth: int, seen: set[int]) -> list[dict]:
    """Who calls a member, also through the interface or base member it implements."""
    above, _ = kit.symbols.related(symbol)
    places: dict[int, tuple[str, list[int]]] = {}
    for reached in [symbol, *above]:
        for r in kit.symbols.uses_of(reached, "cgnsrwu" if reached.main["kind"] in ("property", "field", "event", "const", "indexer") else "cgn"):
            if r["source"]:
                places.setdefault(r["source"], (r["path"], []))[1].append(r["line"])
    nodes = []
    for caller in kit.symbols.by_ids(places):
        path, at = places[caller.main["id"]]
        again = caller.main["id"] in seen
        node = {"name": caller.name, "path": path, "lines": sorted(set(at)), "note": "shown above" if again else entry_point(kit, caller), "next": []}
        if not again:
            seen.add(caller.main["id"])
            if depth > 1:
                node["next"] = _callers_of(kit, caller, depth - 1, seen)
        nodes.append(node)
    return nodes


def _callees_of(kit: Kit, symbol: Symbol, depth: int, seen: set[int]) -> list[dict]:
    """What a member calls in this repo. For a call through an interface, its implementations follow."""
    places: dict[int, list[int]] = {}
    for r in kit.index.db.execute(f"select target, line from refs where kind in ('c','g','n') and source in ({','.join('?' * len(symbol.ids))}) order by line", symbol.ids):
        places.setdefault(r["target"], []).append(r["line"])
    nodes = []
    for callee in kit.symbols.by_ids(places):
        again = callee.main["id"] in seen
        node = {"name": callee.name, "path": callee.main["path"], "lines": [callee.main["line"]], "note": "shown above" if again else "", "next": []}
        if not again:
            seen.add(callee.main["id"])
            _, below = kit.symbols.related(callee)
            if below:
                node["note"] = "implemented by " + clip(", ".join(b.name for b in below), 160)
            if depth > 1:
                node["next"] = _callees_of(kit, callee, depth - 1, seen)
        nodes.append(node)
    return nodes
