"""Tests of this tool, run on a copy of the repo: python scripts/bs.py check --self-test. Needed after changing the tool, not the mod."""

from __future__ import annotations

import os
import random
import re
import shutil
import sqlite3
import tempfile
import time
from collections import defaultdict
from concurrent.futures import ProcessPoolExecutor
from contextlib import closing
from pathlib import Path

from . import change, csharp, docs, domain, rules, scaffold
from .domain import Facts
from .index import Index
from .kit import Kit, Result
from .repo import SKIPPED_DIRS

HOME = "src/Features/World/"
# rule: (file, text put into it). A file that does not exist is created; "+" adds to the end of one that does.
BREACHES = {
    "core-uses-extension": ("src/Core/Util/SeedA.cs", "namespace BoscaliSummer.Core.Util;\ninternal static class SeedA { internal static BoscaliSummer.Features.World.WorldModule M; }\n"),
    "extension-uses-extension": (HOME + "Runtime/SeedB.cs", "using BoscaliSummer.Features.Wing.Runtime;\nnamespace BoscaliSummer.Features.World.Runtime;\n"),
    "namespace": (HOME + "Runtime/SeedC.cs", "namespace BoscaliSummer.Features.World;\n"),
    "domain-layer": (HOME + "Domain/SeedD.cs", "using BoscaliSummer.Features.World.Runtime;\nnamespace BoscaliSummer.Features.World.Domain;\n"),
    "extension-layout": (HOME + "Helpers/SeedE.cs", "namespace BoscaliSummer.Features.World.Helpers;\n"),
    "module-dependencies": (HOME + "WorldModule.cs", "+internal class SeedF { protected override string[] Dependencies => null; }\n"),
    "patch-listed": (HOME + "Patches/SeedG.cs", "namespace BoscaliSummer.Features.World.Patches;\n[HarmonyLib.HarmonyPatch(typeof(Aircraft), \"X\")]\ninternal static class SeedG { static void Postfix() { } }\n"),
    "unit-created": (HOME + "Runtime/SeedH.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal sealed class SeedH : ExtensionUnit { public override string UnitId => \"seed\"; public override void Install(ModuleContext ctx) { } }\n"),
    "subsystem-id": (HOME + "Runtime/SeedHa.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedHa { internal const string Subsystem = \"seeded\"; }\n"),
    "slot-bound": ("src/Core/State/SeedIState.cs", "namespace BoscaliSummer.Core.State;\ninternal static class SeedIState { internal static readonly StateSlot<string> Slot = new StateSlot<string>(\"SeedI\"); }\n"),
    "hub-registered": ("src/Core/State/SeedJState.cs", "namespace BoscaliSummer.Core.State;\ninternal static class SeedJState { internal static void ResetForScene() { } }\n"),
    "narrow-bind": ("src/Core/State/SeedKState.cs", "namespace BoscaliSummer.Core.State;\ninternal static class SeedK { internal static void Bind(System.Action a, System.Action b, System.Action c, System.Func<int> d, System.Func<int> e) { } }\n"),
    "file-budget": (HOME + "WorldModule.cs", "+" + "// more\n" * 150),
    "avionics-library": ("src/Core/Math/Vec3.cs", "+namespace BoscaliSummer.Core.Math { internal static class SeedM { internal static Mirage.NetworkServer S; } }\n"),
    "empty-catch": (HOME + "Runtime/SeedN.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedN { static void F() { try { } catch (System.Exception) { } } }\n"),
    "unity-null": (HOME + "Runtime/SeedO.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedO { static void F(UnityEngine.GameObject g) { g.transform?.DetachChildren(); } }\n"),
    "shader-name": (HOME + "Runtime/SeedP.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedP { static void F(UnityEngine.Material m) { m.SetFloat(\"_Seed\", 1f); } }\n"),
    "physics-allocation": (HOME + "Runtime/SeedQ.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedQ { static void F() { UnityEngine.Physics.OverlapSphere(default, 1f); } }\n"),
    "frame-search": (HOME + "Runtime/SeedR.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal class SeedR : UnityEngine.MonoBehaviour { void Update() { var a = UnityEngine.Object.FindObjectOfType<Aircraft>(); } }\n"),
    "ui-layout": (HOME + "Presentation/SeedS.cs", "namespace BoscaliSummer.Features.World.Presentation;\ninternal static class SeedS { static void F(UnityEngine.GameObject g) { g.AddComponent<UnityEngine.UI.VerticalLayoutGroup>(); } }\n"),
    "asset-scan": (HOME + "Runtime/SeedT.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedT { static object F() => BoscaliSummer.Core.Assets.AssetStore.Names; }\n"),
    "netstandard": (HOME + "Runtime/SeedU.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal class SeedU { int N { get; init; } }\n"),
    "core-math": ("src/Core/Util/SeedV.cs", "namespace BoscaliSummer.Core.Util;\ninternal static class SeedV { static float F(float x) => (float)Math.Abs(x); }\n"),
    "using": (HOME + "Runtime/SeedW.cs", "using BoscaliSummer.Features.World.Runtime;\nnamespace BoscaliSummer.Features.World.Runtime;\n"),
    "settings-constructor": (HOME + "Runtime/SeedX.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal class SeedXSettings { public SeedXSettings(int first, SettingsSection s) { } }\n"),
    "shortcut-note": (HOME + "Runtime/SeedY.cs", "namespace BoscaliSummer.Features.World.Runtime;\n// shortcut: fixed size\ninternal static class SeedY { }\n"),
    "debug-tag": (HOME + "Runtime/SeedZ.cs", "namespace BoscaliSummer.Features.World.Runtime;\n// [DEBUG-1234] left over\n"),
    "scaffold-left": (HOME + "Runtime/SeedZa.cs", "namespace BoscaliSummer.Features.World.Runtime;\n// TODO(scaffold): fill in\n"),
    "root-entries": ("tools/seed.cs", "\n"),
    "version": ("src/Plugin.cs", r'(PluginVersion\s*=\s*")', r"\g<1>9"),
    "message-id": (HOME + "Runtime/SeedZb.cs", None),
    "held-name": ("src/Core/Lifecycle/SceneLifecycle.cs", r"\bvoid OnEnable\b", "void OnEnableX"),
    "config-key": ("src/Features/Theater/TheaterSettings.cs", r'"CampsPerZone"', '"CampsPerZoneX"'),
    "message-layout": ("src/Features/Multiplayer/Runtime/SessionNet.cs", r"public long Content;", "public long Content; public int Seeded;"),
}
# (what is wrong, file, pattern, replacement, what the finding must say). Taken by pattern, so that ordinary edits do not break them.
MISTAKES = (
    ("a call of a misspelt method", "src/Features/Theater/Runtime/TrenchNet.cs", r"\bSendState\(player, lines", "SendStat(player, lines", "SendStat"),
    ("a wrong argument type", "src/Features/Theater/Runtime/TrenchNet.cs", r"manager\.ReceiveRemoved\(message\.LineId", 'manager.ReceiveRemoved("x"', "string"),
    ("a port member no provider has", "src/Core/State/SessionPorts.cs", r"int Peers \{ get; \}", "int Peers { get; } int Seeded { get; }", "Seeded"),
    ("a renamed method whose callers stay behind", "src/Core/Net/NetChannels.cs", r"\bstatic bool TryResolveSender\(", "static bool TryResolveSenderX(", "TryResolveSender"),
    ("a renamed type whose users stay behind", "src/Core/Net/SenderThrottle.cs", r"\bclass NetText\b", "class NetTextX", "NetText"),
    ("a type moved out of its users' sight", "src/Core/Util/TextClean.cs", r"\bnamespace BoscaliSummer\.Core\.Util;", "namespace BoscaliSummer.Core.Utils;", "TextClean"),
    ("a renamed method of a Unity component whose callers stay behind", "src/Features/Theater/Runtime/TrenchManager.cs", r"\bvoid ReceiveGeometry\(", "void ReceiveGeometryX(", "'ReceiveGeometry'"),
    ("a renamed method that its own type still calls", "src/Features/Multiplayer/Runtime/SessionNet.cs", r"\bvoid EvictOldestPeer\(", "void EvictOldestPeerX(", "'EvictOldestPeer'"),
    ("a missing return", "src/Core/State/SessionPorts.cs", r"\Z", "\ninternal static class SeedReturn { internal static int F(bool b) { if (b) return 1; } }\n", "not all code paths"),
)
# What someone might ask, and a name that must be among the first ten answers.
QUESTIONS = (("trench late join replay", "TrenchNet"), ("local player takes over a vehicle", "UnitControl"), ("limit how often a client may send", "SenderThrottle"), ("SetMissionPatch", "SetMissionPatch"))


def run(facts: Facts) -> Result:
    names = [name for name in globals() if name.startswith("test_")]
    facts.kit.symbols  # builds the index once, so that the copies start with it
    lines, failed = [], 0
    with ProcessPoolExecutor(max(1, min(len(names), (os.cpu_count() or 2) - 1))) as pool:
        for name, (problems, seconds) in zip(names, pool.map(_one, names, [str(facts.repo.root)] * len(names))):
            failed += bool(problems)
            lines.append(f"{'FAILED' if problems else 'ok    '} {(globals()[name].__doc__ or name).splitlines()[0]} ({seconds:.0f} s)")
            lines += [f"    {p}" for p in problems[:20]]
    return Result([*lines, f"self-test: {failed} failed" if failed else "self-test: ok"], {"failed": failed, "lines": lines}, ok=not failed)


def _one(name: str, root: str) -> tuple[list[str], float]:
    """Runs one test in a process of its own."""
    started = time.time()
    with tempfile.TemporaryDirectory(prefix="bs-selftest-", ignore_cleanup_errors=True) as folder:
        return list(globals()[name](Facts(Kit(root)), Path(folder) / "copy")), time.time() - started


def _copy(facts: Facts, target: Path) -> Kit:
    """A repo of its own with the current files, so that a test may break it."""
    root = facts.repo.root
    ignore = shutil.ignore_patterns(*SKIPPED_DIRS, ".cache", "__pycache__")
    for name in ("src", "tests", ".agents"):
        shutil.copytree(root / name, target / name, ignore=ignore)
    for path in root.iterdir():
        if path.is_file() and path.name != ".git":
            shutil.copy2(path, target / path.name)
    kit = Kit(str(target))
    for args in (("init", "-q", "-b", "main"), ("add", "-A"), ("-c", "user.name=bs", "-c", "user.email=bs@localhost", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=.none", "commit", "-q", "-m", "start")):
        if kit.repo.git(*args) is None:
            raise RuntimeError(f"git {args[0]} failed in the copy")
    built = facts.repo.cache / "engine"
    if built.is_dir():
        shutil.copytree(built, kit.repo.cache / "engine")
    with closing(sqlite3.connect(kit.repo.cache / "index.sqlite")) as index:
        facts.kit.index.db.backup(index)
    return kit


def _write(kit: Kit, path: str, text: str) -> None:
    target = kit.repo.root / path
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(text.encode("utf-8"))


def test_repo_is_clean(facts: Facts, _: Path):
    """The rules find nothing in the repo itself, and the docs check nothing that this work brought in."""
    yield from (f"{f['path']}:{f['line']} [{f['rule']}] {f['detail']}" for f in rules.findings(facts))
    result = docs.lint(facts, change.Edits(facts))
    yield from [] if result.ok else result.lines[1:]


def test_docs_bite(facts: Facts, folder: Path):
    """The guide check fails on what the work broke, in the guide or behind it, and on nothing that was there before."""
    kit = _copy(facts, folder)
    guide, unit, module = HOME + "AGENTS.md", HOME + "Runtime/WeatherUnit.cs", HOME + "WorldModule.cs"
    start = {p: kit.repo.read(p) for p in (guide, unit, module)}
    renamed = {p: start[p].replace("WeatherUnit", "WeatherUnitX") for p in (unit, module)}
    named = start[guide] + "\n`WeatherUnit` is named here.\n"
    for what, texts, said in (
        ("nothing", {}, None),
        ("a harmless line", {guide: start[guide] + "\nA harmless line.\n"}, None),
        ("a broken link", {guide: start[guide] + "\nSee [x](nope.md).\n"}, "nope.md"),
        ("a type that is not there", {guide: start[guide] + "\nSee `NoSuchType`.\n"}, "NoSuchType"),
        ("a renamed type that a guide names", {guide: named, **renamed}, "WeatherUnit"),
    ):
        for path, text in {**start, **texts}.items():
            _write(kit, path, text)
        after = Facts(Kit(str(folder)))
        result = docs.lint(after, change.Edits(after))
        if result.ok != (said is None) or said and not any(said in line for line in result.lines[1:]):
            yield f"wrong about {what}: {'; '.join(result.lines)[:300]}"


def test_rules_bite(facts: Facts, folder: Path):
    """Every rule finds its seeded breach."""
    kit = _copy(facts, folder)
    for path, text, *replacement in BREACHES.values():
        if replacement:  # a pattern in the file as it is
            _write(kit, path, re.sub(text, replacement[0], kit.repo.read(path)))
        else:
            _write(kit, path, _clashing_messages() if text is None else kit.repo.read(path) + text[1:] if text.startswith("+") else text)
    fired = defaultdict(set)
    seeded = Facts(Kit(str(folder)))
    for f in rules.findings(seeded, edits=change.Edits(seeded)):
        fired[f["rule"]].add(f["path"])
    for rule in rules.RULES:
        if rule.id not in BREACHES:
            yield f"no seeded breach for the rule '{rule.id}'"
        elif not fired[rule.id]:
            yield f"'{rule.id}' did not find {BREACHES[rule.id][0]}"


def _clashing_messages() -> str:
    """Two message structs whose names hash to the same id."""
    seen: dict[int, str] = {}
    for n in range(100000):
        name = f"SeedMessage{n}"
        other = seen.setdefault(domain.message_id(f"BoscaliSummer.Features.World.Runtime.{name}"), name)
        if other != name:
            calls = "".join(f"ctx.AddNetMessage<{x}>(null, null, null, null); " for x in (other, name))
            return f"namespace BoscaliSummer.Features.World.Runtime;\ninternal struct {other} {{ }}\ninternal struct {name} {{ }}\ninternal static class SeedZb {{ static void F(ModuleContext ctx) {{ {calls}}} }}\n"
    raise RuntimeError("no clash found")


def test_scaffolds(facts: Facts, folder: Path):
    """Every scaffold compiles, and the rules name the wiring it still needs."""
    kit = _copy(facts, folder)
    for number, kind in enumerate(scaffold.KINDS):
        if any(path for path, _ in scaffold.KINDS[kind].files):
            scaffold.scaffold(Facts(kit), kind, f"Seeded{chr(65 + number)}", "World", write=True)
    facts = Facts(Kit(str(folder)))
    if facts.kit.engine.available:
        checked = change.typecheck(facts)
        yield from (line for line in checked.lines[1:] if "ArchitectureGuard" not in line)
    left = {f["rule"] for f in rules.findings(facts)}
    for rule in ("scaffold-left", "unit-created", "patch-listed", "slot-bound", "hub-registered"):
        if rule not in left:
            yield f"nothing reminds of the step behind '{rule}'"
    yield from (f"a scaffold breaks '{rule}'" for rule in sorted(left - {"scaffold-left", "unit-created", "patch-listed", "slot-bound", "hub-registered"}))


def test_typecheck(facts: Facts, folder: Path):
    """The type check finds seeded mistakes, and nothing else."""
    if not facts.kit.engine.available:
        return
    kit = _copy(facts, folder)
    for what, path, pattern, replacement, _ in MISTAKES:
        text, count = re.subn(pattern, lambda m: replacement, kit.repo.read(path), count=1)
        if not count:
            yield f"cannot seed {what}: {path} no longer has {pattern}"
        _write(kit, path, text)
    result = change.typecheck(Facts(Kit(str(folder))))
    messages = [f["message"] for f in result.data["findings"] if f["verdict"] != "warning"]
    for what, _, _, _, said in MISTAKES:
        if not any(said in m for m in messages):
            yield f"missed {what}"
    yield from (f"unexpected: {m}" for m in messages if not any(said in m for *_, said in MISTAKES))


def test_index_follows_edits(facts: Facts, folder: Path):
    """After edits, new files and deletions the index equals one built from nothing."""
    kit = _copy(facts, folder)
    kit.index.link() if kit.engine.available else None
    pick = random.Random(7)
    files = pick.sample(kit.repo.src_files, 30)
    for path in files[:10]:
        text = kit.repo.read(path)
        at = pick.choice([m.end() for m in re.finditer(r"\n", text)])
        _write(kit, path, text[:at] + "// moved down\n" + text[at:])
    for path in files[10:14]:
        (kit.repo.root / path).unlink()
    _write(kit, HOME + "Runtime/SeedIndex.cs", "namespace BoscaliSummer.Features.World.Runtime;\ninternal static class SeedIndex { internal static bool F() => GameAccess.IsServer(); }\n")
    followed_kit = Kit(str(folder))
    followed = _content(followed_kit)
    followed_kit.index.db.close()
    kit.index.db.close()
    shutil.rmtree(kit.repo.cache / "none", ignore_errors=True)
    for old in kit.repo.cache.glob("index.sqlite*"):
        old.rename(old.with_name("old-" + old.name))
    fresh_kit = Kit(str(folder))
    fresh = _content(fresh_kit)
    fresh_kit.index.db.close()
    for table in followed:
        for sign, rows in (("missing", fresh[table] - followed[table]), ("left over", followed[table] - fresh[table])):
            yield from (f"{table}: {sign} {row}" for row in sorted(rows, key=str)[:3])


def _content(kit: Kit) -> dict[str, set]:
    index: Index = kit.index
    if kit.engine.available:
        index.link()
    found = {"decls": set(map(tuple, index.db.execute("select path, line, last, kind, container, name, signature, doc from symbols")))}
    found["refs"] = set(map(tuple, index.db.execute(
        "select f.path, r.line, r.kind, t.path, t.container, t.name, t.line, coalesce(s.name, '') from refs r join files f on f.id = r.file join symbols t on t.id = r.target left join decls s on s.id = r.source")))
    found["outside"] = set(map(tuple, index.db.execute("select f.path, o.line, o.kind, o.type, o.member from outside o join files f on f.id = o.file")))
    return found


def test_scanner_agrees_with_roslyn(facts: Facts, _: Path):
    """The quick scanner sees the declarations Roslyn sees."""
    if not facts.kit.engine.available:
        return
    paths, seen = {}, defaultdict(set)
    for row in facts.kit.engine.call("refs", facts.repo.compiled).splitlines():
        cells = row.split("\t")
        if cells[0] == "F":
            paths[cells[1]] = cells[2]
        elif cells[0] == "D":
            seen[paths[cells[2]]].add((cells[4], int(cells[3])))
    for path, wanted in seen.items():
        mine = {(d.name, d.line) for d in csharp.scan(facts.repo.read(path))}
        yield from (f"{path}:{line} {name} not seen" for name, line in sorted(wanted - mine, key=lambda x: x[1])[:3])


def test_answers(facts: Facts, _: Path):
    """Search finds what it must."""
    for question, wanted in QUESTIONS:
        names = [s.name for s in facts.kit.search.find(question, limit=10)]
        if not any(wanted in n for n in names):
            yield f"'{question}' gives {', '.join(names[:5])}, not {wanted}"
