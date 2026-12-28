"""Names and layouts that something outside this repo holds on to: players' config files, the other end of a connection, nomodkit.

A change to one compiles and passes every test here, and breaks out there. So the rules below compare the edited files
with the commit the work started from, and `bs context` says who else holds a name before it is changed.
"""

from __future__ import annotations

import re
from collections import defaultdict
from functools import cache

from . import csharp
from .domain import SETTING_WORDS, Facts, settings_in
from .rules import per_edit, whole_repo

# What nomodkit's in-game hooks reach by name, through reflection. Where that checkout is present bs searches it as well;
# this list speaks where it is not. Taking a name out of it means that nomodkit no longer needs it.
HELD = {
    "NetHub": "Awake Update OnDestroy", "SceneLifecycle": "OnEnable OnDisable", "CoreEffectsModules": "ImmersionCoreModule", "AssetStore": "index",
    "AvConsole": "pageNames", "AvFooter": "text", "MiscWindow": "console", "MissionPrompt": "window deck systemsPage systemsTab",
    "WarFrontMapLayer": "mapRoot staticVector countersVector animVector", "MfdMapInteractions": "ShowMenu", "ShadeField": "",
    "SessionNet": "peers PushChanges", "AceRadialMenuUi": "OnApplicationFocus StillValid", "AceRadialInputSource": "Sample", "ShotPage": "Edges", "ShotScopeFeed": "Read",
    "SelectionArea": "Commit Sample Tick", "MapHoldKey": "LateUpdate", "WarSnapshotView": "Regiments Brigades", "WarSideTally": "Regiments", "ComMapOverlay": "frontlineGraphic",
    "LogisticsMapOverlay": "Active IsKnownTransport SiteCount SupplyLinkCount TruckCount VisibleSiteCount",
    "SkylarkFlightMode": "FixedUpdate CaptureCommand Set", "SkylarkGear": "LateUpdate", "SkylarkWeapons": "Refit", "SkylarkCoilsDryPatch": "Refused", "SkylarkHangars": "IsCompatible",
    "SkylarkCockpitDetails": "", "SkylarkFlightStrip": "", "SkylarkTacticalVector": "", "Ch56CockpitLighting": "LightCount", "Ch56LiveTacScreenBinder": "IsLiveBound TacRenderer",
    "Cb43AvionicsDisplay": "", "NightjarCockpit": "", "GroundTemplate": "", "Sa74MapLayer": "", "HudBus": "",
}
# Looked up as Unity components in the running game, so they stay one whatever else moves to the core loop.
COMPONENTS = """SessionNet CompatService CommsService SquadNet ProgressionNet AirAssaultNet LandingZoneNet AceRadialMenuUi FallenAceDirector OpsCallKey
Ch56CollisionFilter SkylarkCollisionFilter""".split()


# ---- who else holds a name -----------------------------------------------------------------------------------------


def holders(facts: Facts, names: set[str]) -> list[str]:
    """Lines that say what outside this repo reaches these types or 'Type.member's, or these files."""
    lines = []
    listed = sorted(n for n in names if _listed(n))
    parts = {n.rsplit(".", 1)[-1] for n in names if "/" not in n}
    found = kit_uses(facts, parts)
    if found:
        where = sorted({f for files in found.values() for f in files})
        lines.append(f"nomodkit names {', '.join(sorted(found))} in {', '.join(where[:6])}{' ...' if len(where) > 6 else ''}: keep the name and signature, or change both repos")
    elif listed and facts.repo.nomodkit is None:
        reached = [f"{n}.{{{', '.join(HELD[n].split())}}}" if HELD.get(n) else n for n in listed]
        lines.append(f"nomodkit (not on this machine) reaches {', '.join(reached)} by name: keep it, or report that nomodkit must follow")
    stays = sorted(n for n in names if n in COMPONENTS)
    if stays:
        lines.append(f"{', '.join(stays)} must stay a MonoBehaviour: nomodkit looks it up in the running game")
    placed = [n for n in sorted(names) if "/" in n and n in _kit_projects(facts)]
    if placed:
        lines.append(f"nomodkit compiles {', '.join(placed)} from that path: do not move or split it without nomodkit")
    return lines


def _listed(name: str) -> bool:
    owner, _, member = name.rpartition(".")
    return name in HELD or name in COMPONENTS or member in HELD.get(owner, "").split()


def kit_uses(facts: Facts, names: set[str]) -> dict[str, list[str]]:
    """Files of the private nomodkit checkout that name one of these, when that checkout is here."""
    names = {n for n in names if len(n) > 3}
    if facts.repo.nomodkit is None or not names:
        return {}
    word = re.compile(r"\b(?:" + "|".join(map(re.escape, sorted(names))) + r")\b")
    found: dict[str, list[str]] = defaultdict(list)
    for path, text in _kit_texts(facts).items():
        for name in set(word.findall(text)):
            found[name].append(path)
    return {k: sorted(v) for k, v in sorted(found.items())}


@cache
def _kit_texts(facts: Facts) -> dict[str, str]:
    home = facts.repo.nomodkit
    return {p.relative_to(home).as_posix(): p.read_text("utf-8", errors="ignore") for p in home.rglob("*") if p.suffix in (".cs", ".json") and "/obj/" not in p.as_posix()}


@cache
def _kit_projects(facts: Facts) -> str:
    home = facts.repo.nomodkit
    return "\n".join(p.read_text("utf-8", errors="ignore").replace("\\", "/") for p in home.rglob("*.csproj")) if home else ""


@whole_repo("held-name", """nomodkit's in-game hooks reach some members by name and some types as Unity components (HELD and COMPONENTS in
scripts/bslib/contracts.py). Keep them, or change nomodkit and that list in the same go.""")
def _held_name(facts: Facts):
    for owner, members in HELD.items():
        types = [s for s in facts.kit.symbols.resolve(owner) if s.main["path"].startswith("src/") and not s.main["container"]]
        if not types:
            yield "src", 0, f"no type {owner}"
            continue
        have = {m.main["name"] for t in types for m in facts.kit.symbols.members(t)}
        yield from ((types[0].main["path"], types[0].main["line"], f"{owner} has no {m}") for m in members.split() if m not in have)
    for name in COMPONENTS:
        parts = [p for s in facts.kit.symbols.resolve(name) if s.main["path"].startswith("src/") for p in s.parts]
        if not any(re.search(r":\s*(?:MonoBehaviour|\w+Filter)\b", p["signature"]) for p in parts):
            yield parts[0]["path"] if parts else "src", parts[0]["line"] if parts else 0, f"{name} is no MonoBehaviour"


# ---- what an edit changes ------------------------------------------------------------------------------------------


@per_edit("config-key", """A setting keeps its section and key: players' config files hold them, and a renamed one silently falls back to its
default. To drop a setting for good, list it in RetiredConfigKeys in src/Core/Settings/SettingsRegistry.cs.""")
def _config_key(facts: Facts, edits):
    retired = set(re.findall(r'new ConfigDefinition\(\s*"([^"]+)"\s*,\s*"([^"]+)"', facts.raw.get("src/Core/Settings/SettingsRegistry.cs", "")))
    kept = {(s["section"], s["key"]) for s in facts.settings}
    for path in edits.src:
        text = edits.before[path]
        if any(w in text for w in SETTING_WORDS):
            for s in settings_in(csharp.mask(text, keep_strings=True)):
                if (s["section"], s["key"]) not in kept | retired:
                    yield "breach", path, 0, f"[{s['section']}] {s['key']} is gone"


@per_edit("message-layout", """A network message that changes its fields, or how they are written and read, raises its protocol number, which is
read and compared first: a player with another version of the mod is warned, not refused, and would read garbage.""")
def _message_layout(facts: Facts, edits):
    before, now = Wire(edits.before), Wire(edits.now)
    raised = {key: value for key, value in now.numbers.items() if before.numbers.get(key, value) != value}
    registered = {m["message"]: m for m in facts.messages}
    for name, (path, line, layout) in now.messages.items():
        if name not in before.messages or before.messages[name][2] == layout or name not in registered:
            continue
        files = now.files[name] | {registered[name]["path"]}
        used = {key: value for key, value in now.numbers.items() if key[0] in files}
        elsewhere = {value.rsplit(".", 1)[-1] for value in used.values() if "." in value}  # CommsWire.ProtocolVersion
        if used.keys() & raised.keys() or elsewhere & {constant for _, constant in raised}:
            continue
        number = registered[name]["version"]
        yield ("breach", path, line, f"{name} changed and its protocol number is still {number}") if number else ("note", path, line, f"{name} changed and has no protocol number: players on another version misread it, so the change log says that all need this one")
    for name, (path, _, _) in before.messages.items():
        if name not in now.messages and name not in registered:
            yield "note", path, 0, f"message {name} is gone: a player on an older version can still send it"


class Wire:
    """The message structs of some files with what goes over the wire for each, and the protocol numbers declared there."""

    _NUMBER = re.compile(r"\bconst\s+\w+\s+(\w*(?:Protocol|WireVersion)\w*)\s*=\s*([\w.]+)\s*;")
    _CALL = re.compile(r"\b(for|foreach|while|if|switch)\b|\b(\w+)\s*(?:<[\w.\[\]]+>)?\s*\(")

    def __init__(self, files: dict[str, str]):
        self.numbers: dict[tuple[str, str], str] = {}
        self.files: dict[str, set[str]] = defaultdict(set)  # message -> where its struct, writer and reader stand
        structs: dict[str, tuple[str, int, list[str]]] = {}
        methods: dict[str, tuple[str, str]] = {}  # name -> signature and code of what writes or reads
        for path, text in files.items():
            if not any(w in text for w in ("NetworkMessage", "NetworkWriter", "NetworkReader", "Protocol", "WireVersion")):
                continue
            code = csharp.mask(text, keep_strings=True)
            self.numbers.update({(path, m.group(1)): m.group(2) for m in self._NUMBER.finditer(code)})
            decls = csharp.scan(text)
            for d in decls:
                if d.kind == "struct" and "NetworkMessage" in d.attributes:
                    fields = [" ".join(m.signature.split()) for m in decls if m.kind == "field" and m.container.split(".")[-1] == d.name and "static" not in m.modifiers.split()]
                    structs[d.name] = path, d.line, fields
                    self.files[d.name].add(path)
                elif d.kind == "method" and ("NetworkWriter" in d.signature or "NetworkReader" in d.signature):
                    methods[f"{d.container}.{d.name}({len(methods)})"] = f"{d.container} {d.signature}", code[d.body[0] : d.body[1]]
                    for name in re.findall(r"\w+", d.signature):
                        self.files[name].add(path)
        self._by_name = defaultdict(list)
        for key, (_, body) in methods.items():
            self._by_name[key.split("(")[0].rsplit(".", 1)[-1]].append(body)
        self.messages = {}
        for name, (path, line, fields) in structs.items():
            word = re.compile(rf"\b{name}\b")
            written = sorted(tuple(self._steps(body)) for signature, body in methods.values() if word.search(signature))
            self.messages[name] = path, line, (fields, written)

    def _steps(self, body: str, depth: int = 3) -> list[str]:
        """What a writer or reader does, in order: its calls with the member they write, helpers followed, names of locals left out."""
        steps = []
        for m in self._CALL.finditer(body):
            called = m.group(2)
            if called in self._by_name and depth:
                for inner in self._by_name[called]:
                    steps += self._steps(inner, depth - 1)
            elif called and re.match(r"Write|Read", called):
                member = re.search(r"\.([\w.]+)", (csharp.arguments(body, m.end() - 1) or [""])[0])
                steps.append(f"{called} {member.group(1) if member and called.startswith('Write') else ''}".strip())
            elif m.group(1):
                steps.append(m.group(1))
        return steps
