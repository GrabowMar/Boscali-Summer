"""What the mod is made of, read from the code: modules, patches, network messages, state hubs, settings, game accessors."""

from __future__ import annotations

import re
import struct
from collections import defaultdict
from functools import cached_property

from . import csharp
from .kit import Kit, Result, capped, plural
from .navigate import _callees_of
from .repo import AVIONICS_PROJECT, TESTS, TESTS_PROJECT, BsError, Repo
from .symbols import Symbol, clip

_BINDERS = "Entry|Toggle|Switch|ClientToggle|ClientLevel|ClientChoice|Key|Shortcut|HostToggle|HostNumber|HostChoice|HostOnly"
_ROW_ID_FIRST = {"HostToggle", "HostNumber", "HostChoice"}  # these take the row id before the key
_REGISTRATION = re.compile(r"\b(AddNetMessage|AddHostCommand|AddServerBroadcast|RegisterMessage)\s*<\s*([\w.]+)\s*>")
_BIND = re.compile(r"\b(BindPort(?:Lease)?)\s*(?:<(?:[^<>()]|<[^<>]*>)+>)?\s*\(\s*(\w+)\.(\w+)\s*(?:,\s*([^;]*?))?\)\s*;")
_GAME_MEMBER = re.compile(r'nameof\(\s*([\w.]+)\s*\)|typeof\(\s*([\w.]+)\s*\)\s*,\s*"([^"]+)"|GameRefs\.([\w.]+)')


def message_id(full_name: str) -> int:
    """Mirage's 16-bit id of a message type: two messages with one id break the network."""
    value = 23
    for char in full_name:
        value = (value * 31 + ord(char)) & 0xFFFFFFFF
    return value & 0xFFFF


SETTING_WORDS = (".Section(", ".Settings(", ".Bind(")
_SECTION = re.compile(r'\b(?:SettingsSection|var)\s+(\w+)\s*=\s*[\w.()]*\.(?:Section|Settings)\(\s*"([^"]+)"|\b(\w+)\s*=\s*[\w.()]*\.(?:Section|Settings)\(\s*"([^"]+)"')
_ENTRY = re.compile(rf'(?:\.(?:Section|Settings)\(\s*"([^"]+)"\s*\)|\b(\w+))\s*\.\s*({_BINDERS})\s*(?:<[^>]+>)?\s*\(\s*')
_DIRECT = re.compile(r'\.Bind\s*(?:<[^>]+>)?\s*\(\s*"([^"]+)"\s*,\s*"([^"]+)"')


def settings_in(text: str) -> list[dict]:
    """The settings a source text binds; comments must be blanked."""
    sections = [(m.start(), m.group(1) or m.group(3), m.group(2) or m.group(4)) for m in _SECTION.finditer(text)]
    calls = []
    for m in _ENTRY.finditer(text):
        name = m.group(1) or next((s for at, variable, s in reversed(sections) if variable == m.group(2) and at < m.start()), None)
        arguments = text[m.end() :]
        if m.group(3) in _ROW_ID_FIRST:
            arguments = re.sub(r"^[^,;]*,\s*", "", arguments, count=1)
        key = re.match(r'"([^"]+)"', arguments)
        if name and key:
            calls.append((m.start(), name, key.group(1), m.group(3), arguments[key.end() :]))
    calls += [(m.start(), m.group(1), m.group(2), "Bind", text[m.end() :]) for m in _DIRECT.finditer(text)]
    found = []
    for at, name, key, binder, rest in calls:
        words = re.findall(r'"([^"]{12,})"', rest[: rest.find(");") if ");" in rest else 400])
        default = re.match(r"\s*,\s*([^,\"]+|\"[^\"]*\")", rest)
        found.append({"section": name, "key": key, "binder": binder, "default": default.group(1).strip() if default else "", "line": text.count("\n", 0, at) + 1, "help": words[0] if words else ""})
    return found


class Facts:
    def __init__(self, kit: Kit):
        self.kit = kit
        self.repo = kit.repo
        self.db = kit.index.db

    @cached_property
    def raw(self) -> dict[str, str]:
        return {p: self.repo.read(p) for p in self.repo.src_files}

    def code(self, *words: str):
        """(path, source without comments) of each file that contains one of the words."""
        for path, text in self.raw.items():
            if any(w in text for w in words):
                yield path, csharp.mask(text, keep_strings=True)

    def body(self, row) -> str:
        """Source of one declaration, comments blanked."""
        return csharp.mask("\n".join(self.kit.symbols.lines(row["path"])[row["first"] - 1 : row["last"]]), keep_strings=True)

    def types(self, where: str, *values):
        return self.db.execute(f"select * from symbols where kind = 'class' and path like 'src/%' and {where} order by path, line", values).fetchall()

    # ---- modules -----------------------------------------------------------------------------------------------

    @cached_property
    def modules(self) -> list[dict]:
        found = []
        units = [self._described(r) for r in self.types("signature like '%: ExtensionUnit%' and modifiers not like '%abstract%'")]
        for row in self.types("signature like '%: BoscaliExtension%' and modifiers not like '%abstract%'"):
            module = self._described(row)
            order = re.findall(r"\bnew\s+(\w+Unit)\s*\(", self.body(row))
            own = {u["class"]: u for u in units if u["class"] in order}
            module["units"] = [own[name] for name in order if name in own]
            found.append(module)
        return found

    def _described(self, row) -> dict:
        body = self.body(row)
        texts = dict(re.findall(r'\bstring\s+(\w+)\s*=>\s*"([^"]*)"', body))
        flags = {n for n, v in re.findall(r"\bbool\s+(\w+)\s*=>\s*(\w+)", body) if v == "true"}
        after = re.search(r"\bDependsOnUnits\s*=>[^{\[]*[{\[]([^}\]]*)", body)
        scope = "battlefield" if "AffectsBattlefield" in flags else "client only" if "ClientOnly" in flags else "client"
        return {
            "class": row["name"], "id": texts.get("Id") or texts.get("UnitId", ""), "title": texts.get("DisplayName", ""), "summary": texts.get("Summary", ""), "scope": scope,
            "description": texts.get("Description", ""), "path": row["path"], "line": row["line"], "doc": row["doc"], "after": re.findall(r'"([^"]+)"', after.group(1)) if after else [],
            "patches": sorted(p["class"] for p in self.patches if row["path"] in p["lists"]),
        }

    # ---- Harmony patches ---------------------------------------------------------------------------------------

    @cached_property
    def patches(self) -> list[dict]:
        listed: dict[str, list[str]] = defaultdict(list)
        for row in self.db.execute("select * from symbols where name in ('PatchTypes', 'OwnPatchTypes') and modifiers like '%override%' and path like 'src/%'").fetchall():
            body = self._with_shared_lists(row, set())
            for name in re.findall(r"\btypeof\(\s*(?:\w+\.)*(\w+)\s*\)", body):
                listed[name].append(row["path"])
        # Two extensions may each have a patch class of one name; a list means the one it stands next to.
        homes = defaultdict(set)
        for row in self.types("attributes like '%HarmonyPatch%'"):
            homes[row["name"]].add(self.repo.owner(row["path"]))

        def lists(row) -> list[str]:
            own = self.repo.owner(row["path"])
            return sorted(p for p in listed.get(row["name"], []) if len(homes[row["name"]]) == 1 or self.repo.owner(p) == own)

        found = []
        for row in self.types("attributes like '%HarmonyPatch%' and modifiers not like '%abstract%'"):
            methods = self.kit.symbols.members(Symbol([row]))
            found.append({
                "class": row["name"], "path": row["path"], "line": row["line"], "owner": self.repo.owner(row["path"]), "targets": self._targets(row, methods), "doc": row["doc"],
                "kinds": [m.main["name"].lower() for m in methods if m.main["name"] in ("Prefix", "Postfix", "Transpiler", "Finalizer")],
                "lists": lists(row), "listed_in": sorted({p.rsplit("/", 1)[1].removesuffix(".cs") for p in lists(row)}),
            })
        return found

    def _with_shared_lists(self, row, seen: set[int]) -> str:
        """The text of a list of patches, with the lists it takes in: '=> AresPatches.All', '=> Patches', '.. BoscaliMission.PatchTypes'."""
        if row["id"] in seen:
            return ""
        seen.add(row["id"])
        text = self.body(row)
        names = re.findall(r"\b([A-Z]\w+)\.([A-Z]\w+)\b", re.sub(r"\btypeof\([^)]*\)", "", text))
        names += [(row["container"], name) for name in re.findall(r"(?:=>|\.\.)\s*(\w+)\s*[;,]", text)]
        for holder, name in names:
            for other in self.db.execute("select * from symbols where container = ? and name = ? and path like 'src/%' and kind in ('field', 'property')", (holder, name)).fetchall():
                text += self._with_shared_lists(other, seen)
        return text

    def _targets(self, row, methods: list[Symbol]) -> list[str]:
        """Game methods a patch class changes: named in its attributes, or picked by its TargetMethod."""
        found = []
        for attributes in (row["attributes"], *(m.main["attributes"] for m in methods)):
            type_, member = "", ""
            for arguments in re.findall(r"HarmonyPatch\s*\((.*)\)\s*\]", attributes):
                type_ = (re.findall(r"typeof\(\s*([\w.]+)", arguments) or [type_])[0]
                member = (re.findall(r"nameof\(\s*(?:[\w.]+\.)?(\w+)\s*\)|\"([^\"]+)\"|MethodType\.(\w+)", arguments) or [(member,)])[0]
                member = next(filter(None, member), "")
            if type_ or member:
                found.append(f"{type_}.{member}".strip("."))
        if len(found) > 1 and "." not in found[0]:  # [HarmonyPatch(typeof(T))] on the class, the method on each patch method
            found = [f if "." in f else f"{found[0]}.{f}" for f in found[1:]]
        if not found:
            for method in methods:
                if method.main["name"] in ("TargetMethod", "TargetMethods") or "HarmonyTargetMethod" in method.main["attributes"]:
                    body = self.body(method.main)
                    for name, type_, member, ref in _GAME_MEMBER.findall(body):
                        found.append(name or (f"{type_}.{member}" if type_ else f"GameRefs.{ref}"))
                    if not found and "=>" in body:
                        found.append(clip(" ".join(body.split("=>", 1)[1].split()).rstrip(";"), 90))
        return list(dict.fromkeys(found))

    # ---- network -----------------------------------------------------------------------------------------------

    @cached_property
    def messages(self) -> list[dict]:
        found, structs = [], {}
        for row in self.db.execute("select * from symbols where kind = 'struct' and path like 'src/%'"):
            structs.setdefault(row["name"], row)
        for path, text in self.code("AddNetMessage<", "AddHostCommand<", "AddServerBroadcast<", "RegisterMessage<"):
            for m in _REGISTRATION.finditer(text):
                name = m.group(2).rsplit(".", 1)[-1]
                row = structs.get(name)
                if row is None:  # the generic plumbing in Core, not a message
                    continue
                handlers = dict(zip(("write", "read", "onServer", "onClient"), csharp.arguments(text, text.find("(", m.end()))))
                for given in list(handlers.values()):
                    named = re.match(r"(onServer|onClient)\s*:\s*(.+)", given, re.S)
                    if named:
                        handlers = {k: v for k, v in handlers.items() if v != given} | {named.group(1): named.group(2)}
                to = [side for side, key, via in (("host", "onServer", "AddHostCommand"), ("clients", "onClient", "AddServerBroadcast")) if m.group(1) == via or m.group(1) not in ("AddHostCommand", "AddServerBroadcast") and handlers.get(key, "null") != "null"]
                full = f"{row['namespace']}.{row['container'] + '+' if row['container'] else ''}{name}"
                found.append({
                    "message": name, "path": path, "line": text.count("\n", 0, m.start()) + 1, "owner": self.repo.owner(path), "via": m.group(1), "to": to, "id": message_id(full),
                    "declared": f"{row['path']}:{row['line']}", "decl": row["id"], "version": self._version(path) or self._version(row["path"]),
                    "fields": [f.main["name"] for f in self.kit.symbols.members(Symbol([row])) if f.main["kind"] == "field"],
                })
        return found

    def _version(self, path: str) -> str:
        """The protocol number a file declares, also when it takes it from another type's constant."""
        m = re.search(r"\b(?:ProtocolVersion|Protocol|WireVersion)\s*=\s*(?:(\d+)|(\w+)\.(\w+))\s*;", self.raw[path])
        if not m or m.group(1):
            return m.group(1) if m else ""
        source = self.db.execute("select files.path from decls join files on files.id = decls.file where decls.name = ? and decls.container = ? and files.path != ?", (m.group(3), m.group(2), path)).fetchone()
        return self._version(source["path"]) if source else ""

    @cached_property
    def replays(self) -> list[dict]:
        """What the host sends a player who joins a running match: each ScheduleJoinReplay call and what it leads to."""
        found = []
        names = {m["decl"]: m["message"] for m in self.messages}
        for path, text in self.code("ScheduleJoinReplay("):
            for m in re.finditer(r"\.ScheduleJoinReplay\(\s*\w+\s*,\s*(\w+)\s*,\s*([^;]*)\)\s*;", text):
                line = text.count("\n", 0, m.start()) + 1
                at = self.kit.symbols.at(path, line)
                sender = next((s for s in self.kit.symbols.resolve(f"{at.main['container']}.{m.group(1)}")), None) if at else None
                sent = []
                if sender and self.kit.linked:
                    reached = set(sender.ids)
                    _callees_of(self.kit, sender, 4, reached)
                    marks = ",".join(map(str, reached))
                    sent = sorted({names[r["target"]] for r in self.db.execute(f"select distinct target from refs where source in ({marks}) and kind in ('n','t')") if r["target"] in names})
                found.append({"by": at.name if at else path, "path": path, "line": line, "sends": sender.name if sender else m.group(1), "delays": m.group(2).strip(), "messages": sent})
        return found

    # ---- shared state ------------------------------------------------------------------------------------------

    @cached_property
    def hubs(self) -> dict[str, dict]:
        """Static state classes under Core/State, with their slots, events and who binds them."""
        registry = self.raw.get("src/Core/State/CoreStateRegistry.cs", "")
        inside = defaultdict(list)
        for m in self.db.execute("select * from symbols where path like 'src/Core/%' and container != '' order by path, line"):
            inside[m["namespace"], m["container"].split(".")[0]].append(m)
        found: dict[str, dict] = {}
        for row in self.db.execute("select * from symbols where kind = 'class' and container = '' and path like 'src/Core/%' and modifiers like '%static%' order by path"):
            if row["name"] in ("CoreStateRegistry", "StateHub"):
                continue
            members = inside[row["namespace"], row["name"]]
            slots = [{"slot": m["name"], "port": s.group(1), "path": m["path"], "line": m["line"], "id": m["id"], "binds": []} for m in members if (s := re.search(r"\bStateSlot<(.+)>\s+\w+$", m["signature"]))]
            registered = f"nameof({row['name']})" in registry
            if not (slots or registered or row["path"].startswith("src/Core/State/") and any(m["name"] in ("ResetForScene", "ClearBindings") for m in members)):
                continue
            hub = found.setdefault(row["name"], {"hub": row["name"], "files": [], "registered": registered, "doc": "", "slots": [], "events": [], "ids": []})
            hub["files"].append(row["path"])
            hub["doc"] = hub["doc"] or row["doc"]
            if len(hub["files"]) == 1:
                hub["slots"] = slots
                hub["events"] = [m["name"] for m in members if m["kind"] == "event"]
                hub["ids"] = [m["id"] for m in members]
        for path, text in self.code("BindPort"):
            for m in _BIND.finditer(text):
                for slot in found.get(m.group(2), {}).get("slots", ()):
                    if slot["slot"] == m.group(3):
                        slot["binds"].append({"owner": self.repo.owner(path), "path": path, "line": text.count("\n", 0, m.start()) + 1, "provider": " ".join((m.group(4) or "a lease the provider fills while it is active").split())})
        return found

    # ---- settings ----------------------------------------------------------------------------------------------

    @cached_property
    def settings(self) -> list[dict]:
        found = [{**s, "path": path, "owner": self.repo.owner(path)} for path, text in self.code(*SETTING_WORDS) for s in settings_in(text)]
        return sorted({(s["section"], s["key"], s["path"], s["line"]): s for s in found}.values(), key=lambda s: (s["section"], s["key"], s["path"], s["line"]))

    @cached_property
    def kit_setting_keys(self) -> set[str]:
        """Keys the private repo's settings snapshot knows, when it is here."""
        snapshot = self.repo.nomodkit and self.repo.nomodkit / "tests/BoscaliSummer.Tests/Architecture/ConfigKeys.snapshot.txt"
        return set(snapshot.read_text("utf-8").split("\n")) if snapshot and snapshot.is_file() else set()

    # ---- test coverage -----------------------------------------------------------------------------------------

    @cached_property
    def linked_in(self) -> dict[str, list[str]]:
        """Which offline projects compile each src/ file."""
        found: dict[str, list[str]] = defaultdict(list)
        for project, name in ((TESTS_PROJECT, "BoscaliSummer.Tests"), (AVIONICS_PROJECT, "AvionicsLib")):
            for path in self.repo.linked(project):
                found[path].append(name)
        return found

    def suites_for(self, paths: set[str]) -> dict[str, int]:
        """Test suites that use declarations of these files, with how often. By file name when nothing is resolved."""
        suites = {p: p.rsplit("/", 1)[1].removesuffix(".cs") for p in self.repo.files if p.startswith(f"{TESTS}/Suites/")}
        found = {suites[p]: 1 for p in paths if p in suites}
        if self.kit.linked:
            for path in paths:
                for r in self.db.execute(
                    "select files.path, count(*) n from refs join decls on decls.id = refs.target join files on files.id = refs.file "
                    "where decls.file = (select id from files where path = ?) and files.path like 'tests/%' group by files.path", (path,),
                ):
                    if r["path"] in suites:
                        found[suites[r["path"]]] = found.get(suites[r["path"]], 0) + r["n"]
        else:
            stems = [p.rsplit("/", 1)[1].split(".")[0] for p in paths]
            for path, suite in suites.items():
                hits = sum(len(re.findall(rf"\b{re.escape(s)}\b", self.repo.read(path))) for s in stems)
                if hits:
                    found[suite] = found.get(suite, 0) + hits
        return dict(sorted(found.items(), key=lambda kv: -kv[1]))


# ---- commands ----------------------------------------------------------------------------------------------------


def _matching(items: list[dict], query: str | None, *fields: str) -> list[dict]:
    words = (query or "").lower().split()
    return [i for i in items if all(any(w in str(i.get(f, "")).lower() for f in fields) for w in words)]


def modules(facts: Facts, query: str | None = None) -> Result:
    found = [m for m in facts.modules if not query or query.lower() in (m["class"].lower(), m["class"].lower().removesuffix("module"), m["id"].lower(), facts.repo.owner(m["path"]).lower())]
    if query and not found:
        found = [m for m in facts.modules if any(query.lower() in (u["class"].lower(), u["id"].lower()) for u in m["units"])]
    if not found:
        raise BsError(f"no module or unit '{query}'; modules: {', '.join(m['id'] for m in facts.modules)}")
    lines = []
    for m in found:
        lines.append(f"{m['class']} '{m['id']}' ({m['scope']}): {m['summary']}  {m['path']}:{m['line']}")
        if query:
            lines.append(f"  {m['description']}")
        for u in m["units"]:
            notes = [f"after {', '.join(u['after'])}"] if u["after"] else []
            notes += [plural(len(u["patches"]), "patch")] if u["patches"] else []
            notes += ["client only"] if u["scope"] == "client only" else []
            lines.append(f"  {u['class']:<30} '{u['id']}'" + (f" ({'; '.join(notes)})" if notes else "") + f"  {u['path']}:{u['line']}" + (f" | {clip(u['doc'], 120)}" if u["doc"] else ""))
    return Result(lines, found)


def patches(facts: Facts, query: str | None = None, limit: int = 80) -> Result:
    found = _matching([{**p, "text": " ".join([*p["targets"], *p["listed_in"]])} for p in facts.patches], query, "class", "owner", "text", "path")
    by_target = defaultdict(list)
    for p in facts.patches:
        for t in p["targets"]:
            by_target[t].append(p["class"])
    lines = [f"{plural(len(found), 'patch')}" + (f" matching '{query}'" if query else "")]
    body = []
    for p in found:
        missing = "" if p["listed_in"] else "  NOT LISTED in any PatchTypes: it never runs"
        body.append(f"{p['path']}:{p['line']}  {p['class']} -> {', '.join(p['targets'][:3]) or 'chosen at run time'}{' ...' if len(p['targets']) > 3 else ''} ({'+'.join(p['kinds'])}; listed in {', '.join(p['listed_in']) or '-'}){missing}")
    lines += capped(body, limit)
    shared = {t: c for t, c in by_target.items() if len(c) > 1 and any(p["class"] in c for p in found)}
    if shared:
        lines.append("game methods patched more than once:")
        lines += capped([f"  {t}: {', '.join(c)}" for t, c in sorted(shared.items())], limit // 2)
    return Result(lines, {"patches": found, "shared": shared})


def net(facts: Facts, query: str | None = None, limit: int = 80) -> Result:
    found = _matching(facts.messages, query, "message", "owner", "path", "declared")
    lines = [plural(len(found), "message")]
    body = []
    for m in found:
        body.append(f"{m['path']}:{m['line']}  {m['message']} to {' and '.join(m['to']) or '?'} ({m['owner']}, id {m['id']}, protocol {m['version'] or '-'}, {m['via']}; declared {m['declared']})")
        if query:
            body.append(f"    fields: {', '.join(m['fields'])}")
            if facts.kit.linked:
                sites = facts.db.execute("select distinct files.path, refs.line, refs.source from refs join files on files.id = refs.file where target = ? and kind = 'n' and files.path like 'src/%'", (m["decl"],)).fetchall()
                body += [f"    built in {facts.kit.symbols.names.get(s['source'], '')}  {s['path']}:{s['line']}" for s in sites]
    lines += capped(body, limit)
    names = {m["message"] for m in found}
    replays = [r for r in facts.replays if not query or names.intersection(r["messages"]) or query.lower() in (r["path"] + r["by"]).lower()]
    if replays:
        lines.append("sent again to a player who joins later (seconds count from when that player has loaded the map):")
        lines += [f"  {r['path']}:{r['line']}  {r['by']} -> {r['sends']} after {r['delays']}: {', '.join(r['messages']) or 'see the method'}" for r in replays]
    return Result(lines, {"messages": found, "join_replays": replays})


def state(facts: Facts, query: str | None = None) -> Result:
    found = [h for name, h in facts.hubs.items() if not query or query.lower() in name.lower() or any(query.lower() in s["slot"].lower() or query.lower() in s["port"].lower() for s in h["slots"])]
    if not found:
        raise BsError(f"no state hub, slot or port matches '{query}'; hubs: {', '.join(facts.hubs)}")
    lines, data = [], []
    for h in found:
        users = _users(facts, h)
        lines.append(f"{h['hub']}{'' if h['registered'] else ' (not in CoreStateRegistry)'}  {', '.join(h['files'])}" + (f" | {clip(h['doc'], 130)}" if h["doc"] else ""))
        if users:
            lines.append("  used by " + ", ".join(f"{a} {n}" for a, n in users.items()))
        if h["events"]:
            lines.append("  events: " + ", ".join(h["events"]))
        for s in h["slots"]:
            binds = "; ".join(f"{b['owner']} {b['path'].rsplit('/', 1)[1]}:{b['line']}" for b in s["binds"]) or "NEVER BOUND"
            lines.append(f"  slot {s['slot']}: {s['port']}, bound by {binds}")
        data.append({**{k: v for k, v in h.items() if k != "ids"}, "used_by": users})
    return Result(lines, data)


def _users(facts: Facts, hub: dict) -> dict[str, int]:
    if not facts.kit.linked:
        return {}
    marks = ",".join(map(str, hub["ids"]))
    rows = facts.db.execute(f"select files.path from refs join files on files.id = refs.file where target in ({marks}) and files.path like 'src/%'")
    counts: dict[str, int] = defaultdict(int)
    for r in rows:
        if r["path"] not in hub["files"]:
            counts[facts.repo.owner(r["path"])] += 1
    return dict(sorted(counts.items(), key=lambda kv: -kv[1]))


def trace(facts: Facts, target: str, limit: int = 60) -> Result:
    """How a piece of shared state travels: who provides or raises it, and who reads it or reacts."""
    kit = facts.kit
    name = target.rsplit(".", 1)[-1].lower()
    hub = next((h for n, h in facts.hubs.items() if n.lower() == target.lower()), None)
    slots = [(h, s) for h in facts.hubs.values() for s in h["slots"] if (hub is h) or name == s["slot"].lower() or s["port"].lower() == target.lower()]
    lines: list[str] = []
    data: dict = {"slots": [], "events": []}
    if hub:
        lines += state(facts, hub["hub"]).lines[:2]
    for h, s in slots:
        lines.append(f"slot {h['hub']}.{s['slot']}: {s['port']}  {s['path']}:{s['line']}")
        lines += [f"  bound by {b['owner']}: {b['provider']}  {b['path']}:{b['line']}" for b in s["binds"]] or ["  NEVER BOUND"]
        readers = _slot_readers(facts, h, s)
        lines += capped([f"  read by {r}" for r in readers], limit)
        data["slots"].append({**{k: v for k, v in s.items() if k != "id"}, "hub": h["hub"], "readers": readers})
    events = [Symbol([r]) for r in facts.db.execute("select * from symbols where kind = 'event' and path like 'src/%'") if (hub and r["container"].split(".")[0] == hub["hub"]) or (not slots and r["name"].lower() == name and target.lower().endswith(r["name"].lower()))]
    if "." in target and not hub:
        events = [e for e in events if e.name.lower().endswith(target.lower())]
    for event in events:
        raised, handled = event_flow(facts, event)
        lines += [f"event {event.line()}", *(f"  raised by {r}" for r in raised), *(f"  handled by {x}" for x in handled)]
        data["events"].append({"event": event.name, "raised": raised, "handled": handled})
    if not lines:
        raise BsError(f"'{target}' is no state hub, slot, port or event. For a method or property: bs refs {target}. Hubs: {', '.join(facts.hubs)}")
    return Result(lines, data)


def _slot_readers(facts: Facts, hub: dict, slot: dict) -> list[str]:
    """Code outside the hub that reads a slot, directly or through a member of the hub that forwards to it."""
    if not facts.kit.linked:
        return ["(needs a .NET SDK: bs doctor)"]
    symbols = facts.kit.symbols
    direct = [r for r in symbols.uses_of(symbols.by_ids([slot["id"]])[0], "cgrun")]
    bound = {(b["path"], b["line"]) for b in slot["binds"]}
    out: dict[str, None] = {}
    for r in direct:
        if (r["path"], r["line"]) in bound or not r["source"]:
            continue
        reader = symbols.by_ids([r["source"]])[0]
        if r["path"] not in hub["files"]:
            out[f"{facts.repo.owner(r['path'])}: {reader.name}  {r['path']}:{r['line']}"] = None
        elif reader.main["name"] not in ("ClearBindings", "ResetForScene", "Unbind"):
            for via in symbols.uses_of(reader, "cgrun"):
                if via["path"] not in hub["files"] and not via["path"].startswith("tests/"):
                    out[f"{facts.repo.owner(via['path'])}: {symbols.names.get(via['source'], '')} through {reader.main['name']}  {via['path']}:{via['line']}"] = None
    return list(out)


def event_flow(facts: Facts, event: Symbol) -> tuple[list[str], list[str]]:
    """(who raises an event, through which method; who subscribes)."""
    kit, symbols = facts.kit, facts.kit.symbols
    kit.need_links()
    raised, handled = [], []
    for r in symbols.uses_of(event, "crus"):
        text = symbols.text(r["path"], r["line"])
        where = f"{symbols.names.get(r['source'], '')}  {r['path']}:{r['line']}"
        if r["kind"] == "s":
            if "-=" not in text:
                handled.append(f"{facts.repo.owner(r['path'])}: {clip(text, 130)}  in {where}")
        elif "Invoke" in text or re.search(rf"\b{event.main['name']}\s*\(", text):
            raised.append(where)
            if r["source"]:
                raiser = symbols.by_ids([r["source"]])[0]
                raised += [f"  {facts.repo.owner(c['path'])}: {symbols.names.get(c['source'], '')} calls {raiser.main['name']}  {c['path']}:{c['line']}" for c in symbols.uses_of(raiser, "cg")]
    return raised, handled


def config(facts: Facts, query: str | None = None, limit: int = 80) -> Result:
    found = _matching(facts.settings, query, "section", "key", "owner", "path", "help")
    known = facts.kit_setting_keys
    lines = [plural(len(found), "setting")]
    lines += capped([
        f"[{s['section']}] {s['key']} = {clip(s['default'], 40)} ({s['binder']}, {s['owner']})  {s['path']}:{s['line']}" + (f" | {clip(s['help'], 140)}" if query else "") + ("  NEW: not in nomodkit's ConfigKeys.snapshot.txt" if known and f"[{s['section']}] {s['key']}" not in known else "")
        for s in found
    ], limit)
    return Result(lines, found)


def gamerefs(facts: Facts, query: str | None = None, limit: int = 60) -> Result:
    found = []
    for row in facts.db.execute("select * from symbols where path like 'src/Core/Game/GameRefs%' and kind in ('field','property','method') and container != '' order by path, line"):
        text = " ".join(facts.body(row).split())
        target = [n or (f"{t}.{m}" if t else r) for n, t, m, r in _GAME_MEMBER.findall(text)] if row["kind"] != "method" else []
        found.append({"name": f"{row['container']}.{row['name']}", "path": row["path"], "line": row["line"], "target": ", ".join(dict.fromkeys(target)), "text": text})
    targets = {g["name"].rsplit(".", 1)[-1]: g["target"] for g in found if g["target"]}
    for g in found:  # VehicleMobileRef = Reflect.FieldRef<GroundVehicle, bool>(VehicleMobile)
        built_from = re.search(r"\((\w+)\)\s*;?$", g["text"])
        if not g["target"] and built_from:
            g["target"] = targets.get(built_from.group(1), "")
    shown = _matching(found, query, "name", "target", "text")
    lines = [f"{plural(len(shown), 'accessor')} of {len(found)} in src/Core/Game/GameRefs*.cs"]
    lines += capped([f"{g['path']}:{g['line']}  {g['name']}" + (f" -> {g['target']}" if g["target"] else "") + f" | {clip(g['text'], 150)}" for g in shown], limit)
    return Result(lines, shown)


def shaders(facts: Facts, query: str | None = None) -> Result:
    path = "src/Core/Effects/ShaderIds.cs"
    found = [{"name": f"ShaderIds.{n}", "property": p} for n, p in re.findall(r'\bint\s+(\w+)\s*=\s*Shader\.PropertyToID\("([^"]+)"\)', facts.raw[path])]
    shown = _matching(found, query, "name", "property")
    return Result([f"{plural(len(shown), 'shader property id')} in {path}", *(f"  {s['name']:<34} {s['property']}" for s in shown)], shown)


def avionics(facts: Facts, query: str | None = None) -> Result:
    files = [p for p in facts.repo.linked(AVIONICS_PROJECT) if not query or query.lower() in p.lower()]
    groups: dict[str, list[str]] = defaultdict(list)
    for path in files:
        groups[path.rsplit("/", 1)[0]].append(path.rsplit("/", 1)[1])
    lines = [f"{plural(len(files), 'file')} of the game-free library (tests/AvionicsLib compiles them without any game reference)"]
    lines += [f"{folder}/: {', '.join(names)}" for folder, names in groups.items()]
    return Result(lines, dict(groups))


def tests(facts: Facts, query: str | None = None) -> Result:
    """Which suites cover a file, symbol or word, and how to run them."""
    path = facts.kit.symbols.path(query) if query else None
    if query and not path:
        named = facts.kit.symbols.resolve(query)
        path = named[0].main["path"] if named else None
    if path:
        suites = facts.suites_for({path})
        projects = facts.linked_in.get(path, [])
        lines = [f"{path}: compiled offline by {' and '.join(projects) or 'no test project; check it with bs typecheck'}"]
        lines += [f"  {s} uses it {n} times" for s, n in suites.items()] or ["  no suite uses it"]
        if suites:
            lines.append("run: " + run_suites(list(suites)))
        return Result(lines, {"path": path, "projects": projects, "suites": suites})
    names = [p.rsplit("/", 1)[1].removesuffix(".cs") for p in facts.repo.files if p.startswith(f"{TESTS}/Suites/")]
    shown = [n for n in names if not query or query.lower() in n.lower() or query.lower() in facts.repo.read(f"{TESTS}/Suites/{n}.cs").lower()]
    return Result([plural(len(shown), "suite"), *(f"  {n}" for n in shown), *(["run: " + run_suites(shown)] if query and shown else [])], shown)


def run_suites(suites: list[str]) -> str:
    return "bs test " + " ".join(suites[:8])


def bsa(facts: Facts, query: str | None = None, limit: int = 60) -> Result:
    """Entries of the asset packs in assets/."""
    found, pointers = [], []
    for pack in sorted((facts.repo.root / "assets").glob("*.bsa")):
        with pack.open("rb") as file:
            head = file.read(32)
            if head.startswith(b"version https"):
                pointers.append(pack.name)
                continue
            if head[:4] != b"BSA\0":
                raise BsError(f"{pack.name} is not an asset pack")
            start, length, count = struct.unpack_from("<QII", head, 8)
            file.seek(start)
            table, at = file.read(length), 0
            for _ in range(count):
                size = struct.unpack_from("<H", table, at)[0]
                offset, bytes_, name_size = *struct.unpack_from("<QQ", table, at + 4), struct.unpack_from("<H", table, at + 52)[0]
                found.append({"pack": pack.name, "name": table[at + 54 : at + 54 + name_size].decode("utf-8", "replace"), "bytes": bytes_, "offset": offset})
                at += 2 + size
    shown = _matching(found, query, "name", "pack")
    lines = [f"{plural(len(shown), 'asset')} match, of {len(found)} in the downloaded packs", *capped([f"  {e['pack']:<30} {e['bytes']:>10}  {e['name']}" for e in shown], limit)]
    if pointers:
        lines.append(f"{plural(len(pointers), 'pack')} not downloaded (Git LFS pointers): git lfs pull --include 'assets/<pack>.bsa'")
    return Result(lines, {"assets": shown, "not_downloaded": pointers})


# ---- graphs ------------------------------------------------------------------------------------------------------


def graph(facts: Facts, kind: str, target: str | None = None, depth: int = 2, mermaid: bool = False, limit: int = 120) -> Result:
    makers = {"areas": _area_edges, "types": _type_edges, "calls": _call_edges, "ports": _port_edges, "net": _net_edges, "units": _unit_edges}
    if kind not in makers:
        raise BsError(f"unknown graph '{kind}'; use one of {', '.join(makers)}")
    edges = makers[kind](facts, target, depth)
    if not edges:
        return Result([f"no edges in the {kind} graph" + (f" of '{target}'" if target else "")], [])
    if mermaid:
        ids: dict[str, str] = {}
        body = []
        for a, b, label in edges[: limit or None]:
            ends = [ids.setdefault(n, f"n{len(ids)}") for n in (a, b)]
            body.append(f"  {ends[0]} -->{f'|{label}|' if label else ''} {ends[1]}")
        lines = ["flowchart LR", *(f'  {i}["{n}"]' for n, i in ids.items()), *body]
        if limit and len(edges) > limit:
            lines.append(f"%% INCOMPLETE: {len(edges) - limit} more edges; add --limit 0")
        return Result(lines, edges)
    out: dict[str, list[str]] = {}
    for a, b, label in edges:
        out.setdefault(a, []).append(f"{b} ({label})" if label else b)
    return Result(capped([f"{a} -> {', '.join(to)}" for a, to in out.items()], limit), edges)


def _area_edges(facts: Facts, target: str | None, depth: int) -> list[tuple[str, str, str]]:
    """Areas that use each other. With an extension as target, its layers instead of the whole."""
    facts.kit.need_links()
    core_only = (target or "").lower() == "core"
    focus = facts.repo.area(facts.repo.scope(target) + "/x/x.cs") if target and not core_only else None

    def node(path: str, area: str) -> str:
        return f"{area}/{path.split('/')[3]}" if area == focus and path.count("/") > 3 else area

    counts: dict[tuple[str, str], int] = defaultdict(int)
    for r in facts.db.execute(
        "select a.path pa, a.area aa, b.path pb, b.area ab, count(*) n from refs join files a on a.id = refs.file join decls on decls.id = refs.target join files b on b.id = decls.file "
        "where a.path like 'src/%' and b.path like 'src/%' group by a.id, b.id"
    ):
        ends = node(r["pa"], r["aa"]), node(r["pb"], r["ab"])
        wanted = all(e.startswith("Core") for e in ends) if core_only else not focus or focus in (r["aa"], r["ab"])
        if ends[0] != ends[1] and wanted:
            counts[ends] += r["n"]
    return [(a, b, str(n)) for (a, b), n in sorted(counts.items(), key=lambda kv: (kv[0][0], -kv[1]))]


_TOP = "case when {0}.container = '' then {0}.name else substr({0}.container, 1, instr({0}.container || '.', '.') - 1) end"


def _type_edges(facts: Facts, target: str | None, depth: int) -> list[tuple[str, str, str]]:
    """Types that use each other: around one type, or inside an area."""
    facts.kit.need_links()
    if not target:
        raise BsError("name a type or an area: bs graph types WingService")
    symbols = [s for s in facts.kit.symbols.resolve(target) if s.is_type]
    query = (
        f"select {_TOP.format('s')} a, {_TOP.format('t')} b, count(*) n from refs join decls s on s.id = refs.source join decls t on t.id = refs.target "
        "join files fs on fs.id = s.file join files ft on ft.id = t.file where fs.path like 'src/%' and "
    )
    if symbols:
        name = symbols[0].name.split(".")[0]
        rows = facts.db.execute(query + "(a = ? or b = ?) and a != b group by a, b order by a != ?, n desc", (name, name, name)).fetchall()
    else:
        scope = facts.repo.scope(target).rstrip("/") + "/%"
        rows = facts.db.execute(query + "fs.path like ? and ft.path like ? and a != b group by a, b order by a, n desc", (scope, scope)).fetchall()
    return [(r["a"], r["b"], str(r["n"])) for r in rows]


def _call_edges(facts: Facts, target: str | None, depth: int) -> list[tuple[str, str, str]]:
    from .navigate import _callers_of

    if not target:
        raise BsError("name a method: bs graph calls NetHub.ScheduleJoinReplay")
    facts.kit.need_links()
    symbol = facts.kit.symbols.one(target)
    edges: list[tuple[str, str, str]] = []

    def walk(name: str, nodes: list[dict], up: bool) -> None:
        for node in nodes:
            edges.append((node["name"], name, "") if up else (name, node["name"], ""))
            walk(node["name"], node["next"], up)

    walk(symbol.name, _callers_of(facts.kit, symbol, depth, set(symbol.ids)), True)
    walk(symbol.name, _callees_of(facts.kit, symbol, depth, set(symbol.ids)), False)
    return list(dict.fromkeys(edges))


def _port_edges(facts: Facts, target: str | None, depth: int) -> list[tuple[str, str, str]]:
    """Extension that provides a port -> hub.slot -> extensions that read it."""
    edges = []
    for hub in facts.hubs.values():
        if target and target.lower() not in hub["hub"].lower() and not any(target.lower() == b["owner"].lower() for s in hub["slots"] for b in s["binds"]):
            continue
        for slot in hub["slots"]:
            name = f"{hub['hub']}.{slot['slot']}"
            edges += [(b["owner"], name, "provides") for b in slot["binds"]]
            edges += [(name, reader, "read by") for reader in sorted({r.split(":")[0] for r in _slot_readers(facts, hub, slot)})]
    return list(dict.fromkeys(edges))


def _net_edges(facts: Facts, target: str | None, depth: int) -> list[tuple[str, str, str]]:
    found = _matching(facts.messages, target, "message", "owner", "path")
    return [(m["owner"], f"{' and '.join(m['to']) or '?'}", m["message"]) for m in found]


def _unit_edges(facts: Facts, target: str | None, depth: int) -> list[tuple[str, str, str]]:
    edges = []
    for module in facts.modules:
        if target and target.lower() not in (module["id"], module["class"].lower().removesuffix("module")):
            continue
        ids = {u["id"]: u["class"] for u in module["units"]}
        for number, unit in enumerate(module["units"], 1):
            edges.append((module["class"], unit["class"], str(number)))
            edges += [(ids.get(a, a), unit["class"], "before") for a in unit["after"]]
    return edges
