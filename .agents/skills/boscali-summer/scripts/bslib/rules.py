"""The repository's mechanical rules: what each one says, why, and the check for it. Those about an edit are in contracts.py.

`bs rules` prints this table, `bs check` runs it on everything and `bs review` on changed files. ArchitectureGuardTests
enforces the same rules in C#; this copy answers in a second and needs no .NET SDK.
"""

from __future__ import annotations

import re
from collections import defaultdict
from dataclasses import dataclass
from functools import cached_property
from typing import Callable, Iterator

from . import csharp
from .domain import Facts
from .repo import AVIONICS_PROJECT, LAYERS

Finding = tuple[str, int, str]  # path, line, detail


@dataclass(frozen=True)
class Rule:
    id: str
    text: str
    check: Callable
    scope: str  # "file", "repo" or "edit"
    needs: tuple[str, ...] = ()  # the check can find something only in a file that contains one of these


RULES: list[Rule] = []


def per_file(id: str, text: str, *needs: str):
    """A rule about one source file: the check yields (line, detail)."""
    return lambda check: RULES.append(Rule(id, " ".join(text.split()), check, "file", needs)) or check


def whole_repo(id: str, text: str):
    """A rule about the repo: the check yields (path, line, detail)."""
    return lambda check: RULES.append(Rule(id, " ".join(text.split()), check, "repo")) or check


def per_edit(id: str, text: str):
    """A rule about what the work changed (contracts.py has them): the check yields ("breach" or "note", path, line, detail)."""
    return lambda check: RULES.append(Rule(id, " ".join(text.split()), check, "edit")) or check


_SUBSYSTEM = re.compile(r'(?:\bAllowsModule\(|\b[sS]ubsystem(?:Id)?\s*[:=]\s*)\s*"([^"]+)"')


class Source:
    """One src/ file, with the forms of its text the checks need."""

    def __init__(self, facts: Facts, path: str):
        self.facts = facts
        self.path = path
        self.raw = facts.raw[path]

    @cached_property
    def code(self) -> str:
        """Without comments and strings, positions kept."""
        return csharp.mask(self.raw)

    @cached_property
    def with_strings(self) -> str:
        return csharp.mask(self.raw, keep_strings=True)

    @cached_property
    def is_ui(self) -> bool:
        return self.path.startswith("src/Core/Ui/") or "/Presentation/" in self.path

    @cached_property
    def hot_loops(self) -> list[tuple[str, int, str]]:
        """(name, line, code) of the methods Unity runs every frame."""
        found = []
        if re.search(r"\b(?:Update|LateUpdate|FixedUpdate)\s*\(\s*\)", self.code):
            for d in csharp.scan(self.raw):
                if d.kind == "method" and d.name in ("Update", "LateUpdate", "FixedUpdate"):
                    found.append((d.name, d.line, self.code[d.body[0] : d.body[1]]))
        return found

    def matches(self, pattern: re.Pattern, text: str | None = None) -> Iterator[tuple[int, str]]:
        text = self.code if text is None else text
        for m in pattern.finditer(text):
            yield text.count("\n", 0, m.start()) + 1, " ".join(m.group(0).split())[:100]


# ---- architecture ------------------------------------------------------------------------------------------------

_FEATURE = re.compile(r"(?:\bBoscaliSummer\.|(?<![\w.]))Features\.(\w+)")


@per_file("core-uses-extension", "Core never names an extension (BoscaliSummer.Features.*). Core defines a port or an event under src/Core/State; the extension binds it.", "Features.")
def _core_uses_extension(source: Source):
    if source.path.startswith("src/Core/"):
        yield from source.matches(_FEATURE)


@per_file("extension-uses-extension", """An extension never names another extension: each one can be switched off alone. Share state through a hub or
port in src/Core/State (bs state lists them).""", "Features.")
def _extension_uses_extension(source: Source):
    own = source.facts.repo.namespace(source.path)
    if own:
        segment = own.split(".")[2]
        for line, text in source.matches(_FEATURE):
            if text.rsplit(".", 1)[1] != segment:
                yield line, text


@per_file("namespace", "The namespace follows the folder: BoscaliSummer.Features.<Extension>[.<Layer>]. The Aircraft folder uses the segment Airframes.")
def _namespace(source: Source):
    expected = source.facts.repo.namespace(source.path)
    if expected:
        found = re.compile(r"^\s*namespace\s+([\w.]+)", re.M)
        if found.findall(source.raw) == [expected]:
            return
        declared = found.findall(source.code)
        if declared != [expected] * max(1, len(declared)):
            yield 1, f"{', '.join(declared) or 'none'}; expected {expected}"


@per_file("domain-layer", "Domain code uses no higher layer of its extension (Runtime, Presentation, Patches, Visuals), so it stays testable without the game.")
def _domain_layer(source: Source):
    parts = source.path.split("/")
    if len(parts) == 5 and parts[3] == "Domain":
        base = source.facts.repo.namespace(source.path).rsplit(".", 1)[0]
        if f"{base}." in source.raw.replace(f"{base}.Domain", ""):
            yield from source.matches(re.compile(rf"\b{re.escape(base)}\.(?:Runtime|Presentation|Patches|Visuals)\b"))


@whole_repo("extension-layout", "An extension holds <Name>Module.cs, AGENTS.md and the flat layers Domain, Runtime, Presentation, Patches and Visuals; no other folder and no nesting.")
def _extension_layout(facts: Facts):
    for name in facts.repo.extensions:
        home = facts.repo.root / "src/Features" / name
        for folder in (d for d in home.rglob("*") if d.is_dir()):
            if folder.parent != home or folder.name not in LAYERS:
                yield folder.relative_to(facts.repo.root).as_posix(), 0, "folder not allowed here"
        if not (home / f"{name}Module.cs").is_file():
            yield f"src/Features/{name}", 0, f"no {name}Module.cs"


@per_file("module-dependencies", "A module overrides no Dependencies: every extension runs without the others.", "Dependencies", "SubSystems", "LegacySubsystems")
def _module_dependencies(source: Source):
    if source.path.endswith("Module.cs"):
        yield from source.matches(re.compile(r"\boverride\s+string\s*\[\s*\]\s+Dependencies\b|\b(?:SubSystems|LegacySubsystems)\b"))


@whole_repo("patch-listed", """Every [HarmonyPatch] class is listed once, in the PatchTypes of the unit or module that owns it. An unlisted patch
silently never runs.""")
def _patch_listed(facts: Facts):
    for patch in facts.patches:
        if len(patch["lists"]) != 1:
            yield patch["path"], patch["line"], f"{patch['class']} is listed in {', '.join(patch['lists']) or 'no PatchTypes'}"


@whole_repo("unit-created", """An ExtensionUnit lives in its extension's Runtime folder (or src/Core/Modules), and its module's CreateUnits creates
it after every unit named in its DependsOnUnits.""")
def _unit_created(facts: Facts):
    created = {u["class"] for m in facts.modules for u in m["units"]}
    for row in facts.types("signature like '%: ExtensionUnit%' and modifiers not like '%abstract%'"):
        folder = row["path"].rsplit("/", 1)[0]
        if not (folder == "src/Core/Modules" or folder.startswith("src/Features/") and folder.endswith("/Runtime")):
            yield row["path"], row["line"], f"{row['name']} is in the wrong folder"
        if row["name"] not in created:
            yield row["path"], row["line"], f"no module creates {row['name']}"
    for module in facts.modules:
        before: set[str] = set()
        for unit in module["units"]:
            for needed in unit["after"]:
                if needed not in before:
                    yield unit["path"], unit["line"], f"{unit['class']} depends on '{needed}', which {module['class']} does not create before it"
            before.add(unit["id"])


@whole_repo("subsystem-id", """Core/Game/MissionProfile.cs knows every id that can be switched off: BattlefieldModules lists the extensions with
AffectsBattlefield, LegacyParentById gives each part of an extension (an aircraft, a game mode) its extension. An id it does not know
counts as switched on whatever the player chose.""")
def _subsystem_id(facts: Facts):
    path = "src/Core/Game/MissionProfile.cs"
    text = csharp.mask(facts.raw.get(path, ""), keep_strings=True)
    listed = re.search(r"\bBattlefieldModules\s*=[^{]*\{([^}]*)\}", text)
    if not listed:
        return
    battlefield, parts = set(re.findall(r'"([\w-]+)"', listed.group(1))), dict(re.findall(r'\["([\w-]+)"\]\s*=\s*"([\w-]+)"', text))
    modules = {m["id"]: m for m in facts.modules}
    for id, module in modules.items():
        if (module["scope"] == "battlefield") != (id in battlefield):
            yield module["path"], module["line"], f"'{id}' {'is missing from' if id not in battlefield else 'stands without AffectsBattlefield in'} MissionProfile.BattlefieldModules"
    for part, parent in parts.items():
        if parent not in modules:
            yield path, text.count("\n", 0, text.index(f'["{part}"]')) + 1, f"'{part}' belongs to '{parent}', which is no extension"
    for source_path, raw in facts.raw.items():
        if source_path.startswith("src/") and ("AllowsModule" in raw or "ubsystem" in raw):
            for m in _SUBSYSTEM.finditer(csharp.mask(raw, keep_strings=True)):
                if m.group(1) not in modules and m.group(1) not in parts:
                    yield source_path, raw.count("\n", 0, m.start()) + 1, f"MissionProfile does not know '{m.group(1)}'"


@whole_repo("slot-bound", "Every StateSlot is bound by an extension through ctx.BindPort or ctx.BindPortLease, so teardown releases it.")
def _slot_bound(facts: Facts):
    for hub in facts.hubs.values():
        for slot in hub["slots"]:
            if not slot["binds"]:
                yield slot["path"], slot["line"], f"{hub['hub']}.{slot['slot']} is never bound"


@whole_repo("hub-registered", "Every state hub with ResetForScene or ClearBindings is registered in CoreStateRegistry.cs. An unregistered one leaks state into the next mission.")
def _hub_registered(facts: Facts):
    for hub in facts.hubs.values():
        if not hub["registered"]:
            yield hub["files"][0], 0, f"{hub['hub']} is not in CoreStateRegistry.cs"


@per_file("narrow-bind", "A Bind method in src/Core/State takes at most 4 delegates; beyond that define a port interface and a StateSlot. (WarState and HudBus are older and exempt.)", " Bind")
def _narrow_bind(source: Source):
    name = source.path.rsplit("/", 1)[1]
    if source.path.startswith("src/Core/State/") and not name.startswith(("WarState", "HudBus")):
        for m in re.finditer(r"\bstatic\s+void\s+(Bind\w*)\s*\(([^)]*)\)", source.code):
            if len(re.findall(r"\b(?:Func|Action|Predicate)\b", m.group(2))) > 4:
                yield source.code.count("\n", 0, m.start()) + 1, m.group(1)


@whole_repo("message-id", "Mirage hashes a message's full name to 16 bits; two messages with one id break the connection. Rename the new one.")
def _message_id(facts: Facts):
    by_id = defaultdict(dict)
    for m in facts.messages:
        by_id[m["id"]].setdefault(m["message"], m)
    for clash in by_id.values():
        if len(clash) > 1:
            m = list(clash.values())[-1]
            yield m["path"], m["line"], f"{' and '.join(clash)} share id {m['id']}"


_BUDGETS = (
    (r"src/Core/BoscaliMod\.cs", 400), (r"src/Core/Game/GameRefs\.cs", 900), (r"src/Core/Game/GameRefs\..+\.cs", 700),
    (r"src/Core/Ui/MfdStrings.*\.cs", 900), (r"src/Features/[^/]+/[^/]+Module\.cs", 140),
)


@per_file("file-budget", "Size limits: a feature's *Module.cs 140 lines, BoscaliMod.cs 400, GameRefs.cs 900 and its partials 700, MfdStrings*.cs 900. Move content to a unit or a partial.")
def _file_budget(source: Source):
    for pattern, most in _BUDGETS:
        if re.fullmatch(pattern, source.path):
            lines = len(source.raw.splitlines())
            if lines > most:
                yield 1, f"{lines} lines, {most} allowed"
            break


@whole_repo("avionics-library", "Files that tests/AvionicsLib compiles use no game, Mirage, BepInEx, Harmony or extension type.")
def _avionics_library(facts: Facts):
    forbidden = re.compile(r"\b(?:BoscaliSummer\.Features|NuclearOption|Mirage|BepInEx|HarmonyLib)\b")
    for path in facts.repo.linked(AVIONICS_PROJECT):
        if path not in facts.raw:
            yield AVIONICS_PROJECT, 0, f"{path} does not exist"
            continue
        for line, text in Source(facts, path).matches(forbidden):
            yield path, line, text


# ---- code --------------------------------------------------------------------------------------------------------


@per_file("empty-catch", "A catch block reports the failure: PatchGuard.Report in patches, ModLog elsewhere.", "catch")
def _empty_catch(source: Source):
    yield from source.matches(re.compile(r"\bcatch\b(?:\s*\([^)]*\))?(?:\s*when\s*\([^)]*\))?\s*\{\s*;?\s*\}"))


@per_file("unity-null", "Compare Unity objects with == null or != null. ?., ?? and 'is null' skip Unity's check for destroyed objects.", "GetComponent", "gameObject", "transform", "rectTransform")
def _unity_null(source: Source):
    yield from source.matches(re.compile(
        r"(?:\bGetComponent(?:InChildren|InParent)?\s*<[^>]+>\s*\([^)]*\)|\.(?:gameObject|transform|rectTransform))\s*(?:\?\.|\?\?|is\s+null\b)"
    ))


@per_file("shader-name", "Name shader properties through ShaderIds (bs shaders), never as a string literal: a lookup by string costs a hash every call.", "\"_")
def _shader_name(source: Source):
    yield from source.matches(re.compile(r'\.(?:SetFloat|SetColor|SetVector|SetInt|SetTexture|GetFloat|GetColor|GetTexture|HasProperty)\s*\(\s*"_\w*'), source.with_strings)


@per_file("physics-allocation", "Use the NonAlloc physics queries with a reused buffer; the others allocate an array per call.", "Physics.")
def _physics_allocation(source: Source):
    yield from source.matches(re.compile(r"\bPhysics\.(?:RaycastAll|OverlapSphere|OverlapBox|SphereCastAll|CapsuleCastAll|BoxCastAll|OverlapCapsule)\s*\("))


@per_file("frame-search", "No Find* call in Update, LateUpdate or FixedUpdate: it walks the whole scene. Keep a list, or subscribe to spawn events.", "Find")
def _frame_search(source: Source):
    find = re.compile(r"\b(?:Object|Resources|GameObject)?\.?(?:FindObjectsOfType\w*|FindObjectOfType|FindObjectsByType|FindFirstObjectByType|FindAnyObjectByType)\s*[<(]|\bGameObject\.Find\w*\s*\(")
    for name, line, body in source.hot_loops:
        for m in find.finditer(body):
            yield line, f"{name} calls {m.group(0)}"


@per_file("ui-layout", """UI places its elements itself (AvFlow, AvTable): no LayoutGroup or ContentSizeFitter, and no ForceUpdateCanvases,
ForceRebuildLayoutImmediate or LINQ in per-frame code.""", "LayoutGroup", "ContentSizeFitter", "ForceUpdateCanvases", "ForceRebuild", "System.Linq")
def _ui_layout(source: Source):
    if source.is_ui:
        yield from source.matches(re.compile(r"\b(?:AddComponent\s*<|typeof\s*\()\s*(?:\w+\.)*(?:\w*LayoutGroup|ContentSizeFitter)\b"))
        costly = r"\bForceUpdateCanvases\s*\(|\bForceRebuildLayoutImmediate\s*\("
        if "using System.Linq" in source.code:
            costly += r"|\.(?:Where|Select|SelectMany|OrderBy|OrderByDescending|GroupBy|ToList|ToArray|ToDictionary|Any|All|First|FirstOrDefault|Last|LastOrDefault|Count|Sum|Max|Min|Aggregate|Distinct|Concat|Union)\s*\("
        for name, line, body in source.hot_loops:
            for m in re.finditer(costly, body):
                yield line, f"{name} calls {m.group(0)}"


@per_file("asset-scan", "Find assets by prefix with AssetStore.WithPrefix; AssetStore.Names walks every packed name.", "AssetStore.Names")
def _asset_scan(source: Source):
    if not source.path.startswith("src/Core/Assets/"):
        yield from source.matches(re.compile(r"\bAssetStore\.Names\b"))


@per_file("netstandard", "The mod targets netstandard2.1: no .NET 8 API and no init accessor.", "CollectionsMarshal", "Frozen", "SearchValues", "TimeProvider", "ThrowIf", "Random.Shared", "init")
def _netstandard(source: Source):
    yield from source.matches(re.compile(
        r"\b(?:CollectionsMarshal|FrozenDictionary|FrozenSet|SearchValues|TimeProvider)\b|\b(?:ArgumentNullException|ObjectDisposedException|ArgumentOutOfRangeException)\.ThrowIf\w*\s*\(|\bRandom\.Shared\b|\binit\s*;"
    ))


@per_file("core-math", "Inside src/Core write System.Math: the bare name Math means the BoscaliSummer.Core.Math namespace there.", "Math.")
def _core_math(source: Source):
    if source.path.startswith("src/Core/") and not source.path.startswith("src/Core/Math/") and not re.search(r"\busing\s+Math\s*=\s*System\.Math\s*;", source.code):
        yield from source.matches(re.compile(r"(?<![.\w])Math\.(?:Abs|Min|Max|Clamp|Round|Floor|Ceiling|Sqrt|Sin|Cos|Tan|Atan2?|Pow|Log|Exp|Sign|Sinh|Cosh|Tanh|PI|Tau|E)\b"))


@per_file("using", "No using of the file's own namespace and no using twice.")
def _using(source: Source):
    own, seen = source.facts.repo.namespace(source.path), set()
    using = re.compile(r"^[ \t]*using[ \t]+([A-Za-z_][\w.]*)[ \t]*;", re.M)
    names = using.findall(source.raw)
    if len(set(names)) == len(names) and own not in names:
        return
    for m in using.finditer(source.code):
        if m.group(1) in seen or m.group(1) == own:
            yield source.code.count("\n", 0, m.start(1)) + 1, m.group(1)
        seen.add(m.group(1))


@per_file("settings-constructor", "A *Settings constructor takes its SettingsSection first: nomodkit's settings snapshot reads the source by that shape.", "SettingsSection")
def _settings_constructor(source: Source):
    yield from source.matches(re.compile(r"\b(?:public|internal|private|protected)\s+\w*Settings\s*\([^)]*,[^)]*\bSettingsSection\b"))


@per_file("shortcut-note", "A known simplification is marked '// shortcut: <assumption>; <what makes it worth replacing>'.", "hortcut:")
def _shortcut_note(source: Source):
    if "shortcut:" in source.raw.lower():
        lines = source.raw.split("\n")
        for number, text in enumerate(lines, 1):
            m = re.match(r"\s*//(?!/).*?\bshortcut:\s*(.*)", text, re.I)
            if m:
                note, following = m.group(1), number
                while following < len(lines) and re.match(r"\s*//(?!/)\s*\S", lines[following]) and "shortcut:" not in lines[following].lower():
                    note += " " + lines[following].strip().lstrip("/ ")
                    following += 1
                if ";" not in note and not re.search(r"\b(?:if|when|once|until|unless|after|upgrade|replace)\b", note, re.I):
                    yield number, note[:100]


@per_file("debug-tag", "Temporary logging tagged [DEBUG-...] is removed before the work is done.", "[DEBUG-")
def _debug_tag(source: Source):
    yield from source.matches(re.compile(r"\[DEBUG-[^\]\n]*"), source.raw)


@per_file("scaffold-left", "Every TODO(scaffold) that bs scaffold wrote is filled in or deleted.", "TODO(scaffold)")
def _scaffold_left(source: Source):
    yield from source.matches(re.compile(r"TODO\(scaffold\)[^\"\n]*"), source.raw)


# ---- repository --------------------------------------------------------------------------------------------------


@whole_repo("root-entries", """The repo root holds no tools, reports, docs, output, scratch or tmp folder, and src holds only C#. Working files go to
.agents/.cache or outside the repo; asset sources live in nomodkit.""")
def _root_entries(facts: Facts):
    for name in ("tools", "reports", "docs", ".nomodkit", ".audition", ".claude", "output", "scratch", "tmp"):
        if (facts.repo.root / name).exists():
            yield name, 0, "not allowed in the repo root"
    for path in (facts.repo.root / "src").rglob("*"):
        if path.is_dir() and path.name in ("Editor", "Blender", "Artwork", "Previews") or path.suffix.lower() in (".py", ".ps1", ".sh", ".bat", ".cmd", ".blend", ".blend1", ".log", ".pyc"):
            yield path.relative_to(facts.repo.root).as_posix(), 0, "not allowed under src"


@whole_repo("version", "BoscaliSummer.csproj Version and AssemblyVersion equal PluginVersion and LoaderVersion in src/Plugin.cs.")
def _version(facts: Facts):
    project, plugin = facts.repo.read("BoscaliSummer.csproj"), facts.raw["src/Plugin.cs"]
    for tag, constant in (("Version", "PluginVersion"), ("AssemblyVersion", "LoaderVersion")):
        have = re.search(rf"<{tag}>([^<]+)</{tag}>", project), re.search(rf'\b{constant}\s*=\s*"([^"]+)"', plugin)
        if not all(have) or have[0].group(1) != have[1].group(1):
            yield "BoscaliSummer.csproj", 0, f"{tag} and {constant} differ"


def findings(facts: Facts, paths: set[str] | None = None, edits=None) -> list[dict]:
    """Every breach, or those in the given files. Rules about the whole repo always run, rules about an edit when it is given."""
    found: list[tuple[str, str, Finding]] = []
    sources = [Source(facts, p) for p in facts.repo.src_files if paths is None or p in paths]
    for rule in RULES:
        if rule.scope == "file":
            for source in sources:
                if not rule.needs or any(n in source.raw for n in rule.needs):
                    found += [(rule.id, "breach", (source.path, line, detail)) for line, detail in rule.check(source)]
        elif rule.scope == "repo":
            found += [(rule.id, "breach", f) for f in rule.check(facts)]
        elif edits is not None:
            found += [(rule.id, level, (path, line, detail)) for level, path, line, detail in rule.check(facts, edits)]
    found.sort(key=lambda f: (f[1], f[2][0], f[2][1], f[0]))
    return [{"rule": rule, "level": level, "path": path, "line": line, "detail": detail} for rule, level, (path, line, detail) in found]
