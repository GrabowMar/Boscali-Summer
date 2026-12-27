#!/usr/bin/env python3
"""bs.py — Zero-dependency LLM agent shortcut CLI for Boscali Summer.

Subcommands:
  map [area] [--budget N] [--json]       Ponytail-style C# symbol map per directory
  find <query> [--in area] [--limit N]   Ranked symbol/file/member search with file:line
  owner <symbol-or-path> [--json]        Owner module, project links, tests, SimHooks locks
  patches [filter] [--json]              Harmony patches -> target methods + owner/unregistered checks
  net [filter] [--json]                  Network messages, ProtocolVersion, disconnect eviction
  state [filter] [--json]                Core/State hubs, CoreStateRegistry check, feature readers/writers
  gamerefs [query] [--json]              GameRefs members (highlighting zero-boxing *Ref/*Fn/*Getter)
  shaders [query] [--json]               ShaderIds fields (search by C# name or "_Prop")
  avionics [query] [--json]              AvionicsLib files by tier + AvionicsBootstrap seams
  tests [query] [--json]                 Test suites, linked sources, exact <Compile> snippet for src files
  bsa [prefix-or-query] [--limit N]      Pure-Python .bsa v1 TOC inspector (flags BSC3 assets)
  outline <target> [--no-methods]        Struct/class/method spans (L<start>-L<end>) for large C# files
  config [query] [--json]                .cfg keys (Section/Key) cross-checked with nomodkit snapshot
  impact [paths...] [--staged]           Changed-file module, compile tier, suites, and SimHooks impact
  refs <symbol> [--in area] [--no-nomodkit] [--limit N]  Exact word-bounded refs across src, tests, and nomodkit
  modules [module] [--json]              Extension dashboard (metadata, flat layers, patches, net, synergies)
  scaffold <kind> <Name> [--feature F]   Clean Ponytail C# 12/netstandard2.1 templates to stdout
  health [--json]                        Static architecture health scorecard and budget check (exit 1 on breach)
  deps [area] [--json]                   Core sub-namespace graph (+ 2-cycles) or intra-feature layer deps
  trace <PortOrHub> [--limit N] [--json] End-to-end trace for a Core/State hub, I*Port, or *Slot
  review [--base main] [--json]          Fast pre-PR static diff reviewer against --base (exit 1 on findings)
  check [--fast | --full | --self-test] [--filter F] [--quiet]  Cleanliness, guards, docs, cross-repo sync, builds/tests
"""

from __future__ import annotations

import argparse
import json
import os
import re
import struct
import subprocess
import sys
from collections import defaultdict
from pathlib import Path
from typing import Any

# Keep aligned with nomodkit ModuleBoundaryTests.VerifyModRepoCleanliness
FORBIDDEN_ROOT_ENTRIES = (
    "tools",
    "reports",
    "docs",
    ".nomodkit",
    ".audition",
    ".claude",
    "output",
    "scratch",
    "tmp",
)
FORBIDDEN_SRC_DIRS = {"Editor", "Blender", "Artwork", "Previews"}
FORBIDDEN_SRC_EXTENSIONS = {
    ".py", ".ps1", ".sh", ".bat", ".cmd", ".blend", ".blend1", ".log", ".pyc"
}

CORE_PRIORITY = (
    "src/Core/Modules",
    "src/Core/Lifecycle",
    "src/Core/Contracts",
    "src/Core/State",
    "src/Core/Net",
    "src/Core/Game",
    "src/Core/Avionics",
    "src/Core/Assets",
    "src/Core/Effects",
    "src/Core/Math",
    "src/Core/Ui",
    "src/Core/Ai",
    "src/Core/Settings",
    "src/Core/Diagnostics",
    "src/Core/Storage",
    "src/Core/Util",
)

STRING_SHADER_RE = re.compile(
    r'\.(?:SetFloat|SetColor|SetVector|SetInt|SetTexture|GetFloat|GetColor|GetTexture|HasProperty)\s*\(\s*"_'
)
ALLOC_PHYSICS_RE = re.compile(
    r"\bPhysics\.(?:RaycastAll|OverlapSphere|OverlapBox|SphereCastAll)\s*\("
)
ASSET_NAMES_RE = re.compile(r"\bAssetStore\.Names\b")
EMPTY_CATCH_RE = re.compile(r"\bcatch\b(?:\s*\([^)]*\))?\s*\{\s*;?\s*\}")

DECL_RE = re.compile(
    r"^[ \t]*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|new|unsafe)\s+)*"
    r"(class|struct|interface|enum|record)\s+([A-Za-z_]\w*)",
    re.MULTILINE,
)
METHOD_RE = re.compile(
    r"^[ \t]*(?:(?:public|internal|private|protected|static|virtual|override|abstract|sealed|async|new|unsafe)\s+)+"
    r"(?:[\w<>\[\].,\s\?]+?)\s+([A-Za-z_]\w*)\s*\(([^;\n]*)\)",
    re.MULTILINE,
)
PATCH_ATTR_RE = re.compile(
    r"\[HarmonyPatch\s*\(((?:[^\[\]()\"']|\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'|\[[^\]]*\]|\([^)]*\))*)\)\]"
)
NET_ADD_RE = re.compile(r"\b(?:AddNetMessage|RegisterMessage)\s*<\s*(\w+)\s*>")
NET_HOST_RE = re.compile(r"\bAddHostCommand\s*<\s*(\w+)\s*>")
NET_BCAST_RE = re.compile(r"\bAddServerBroadcast\s*<\s*(\w+)\s*>")
NET_MSG_ATTR_RE = re.compile(r"\[NetworkMessage\]\s*(?:\[[^\]]+\]\s*)*(?:public|internal|private)?\s*(?:readonly\s+)?struct\s+(\w+)")
PROTO_VER_RE = re.compile(r"\bProtocolVersion\s*=\s*(\d+)")
AVIONICS_FORBIDDEN_RE = re.compile(r"\b(?:BoscaliSummer\.Features|NuclearOption|Mirage|BepInEx|HarmonyLib)\b")
CORE_FEATURE_REF_RE = re.compile(r"\bBoscaliSummer\.Features\b|(?<![A-Za-z0-9_.])Features\.[A-Za-z0-9_]+")
CROSS_FEATURE_QUAL_RE = re.compile(r"\bBoscaliSummer\.Features\.([A-Za-z0-9_]+)\b")
CROSS_FEATURE_REL_RE = re.compile(r"(?<![A-Za-z0-9_.])Features\.([A-Za-z0-9_]+)\b")
PLAIN_USING_RE = re.compile(r"^[ \t]*using[ \t]+([A-Za-z_][A-Za-z0-9_.]*)[ \t]*;[ \t]*$", re.MULTILINE)
NET8_ONLY_RE = re.compile(
    r"\b(?:CollectionsMarshal|FrozenDictionary|FrozenSet|SearchValues|TimeProvider)\b"
    r"|\b(?:ArgumentNullException|ObjectDisposedException|ArgumentOutOfRangeException)\.ThrowIf[A-Za-z]*\s*\("
    r"|\bRandom\.Shared\b|\binit\s*;"
)
MATH_ALIAS_RE = re.compile(r"\busing\s+Math\s*=\s*System\.Math\s*;")
UNQUAL_MATH_RE = re.compile(
    r"(?<![.\w])Math\.(?:Abs|Min|Max|Clamp|Round|Floor|Ceiling|Sqrt|Sin|Cos|Atan2|Pow|Log|Exp|Sign|PI|Tau)\b"
)
UNITY_NULL_COND_RE = re.compile(
    r"(?:\bGetComponent(?:InChildren|InParent)?\s*<[^>]+>\s*\([^)]*\)\s*\?\.|\.(?:gameObject|transform|rectTransform)\s*\?\.)"
)
UNITY_REVIEW_NULL_RE = re.compile(
    r"(?:\bGetComponent(?:InChildren|InParent)?\s*<[^>]+>\s*\([^)]*\)\s*(?:\?\.|\?\?|is\s+null\b)"
    r"|\.(?:gameObject|transform|rectTransform)\s*(?:\?\.|\?\?|is\s+null\b))"
)
DEBUG_TAG_RE = re.compile(r"\[DEBUG-")
STATE_SLOT_RE = re.compile(r"\bStateSlot<\s*([^;\n]+?)\s*>\s+(\w+)\s*(?:=|;)")
WIDE_BIND_RE = re.compile(r"\b(?:public|internal)\s+static\s+void\s+(Bind\w*)\s*\(([^)]*)\)", re.DOTALL)
DELEGATE_PARAM_RE = re.compile(r"\b(?:Func|Action|Predicate)\b")
SETTINGS_SEC_PARAM2_RE = re.compile(r"\b(?:public|internal|private|protected)\s+\w*Settings\s*\([^)]*,[^)]*\bSettingsSection\b")
BIND_PORT_CALL_RE = re.compile(
    r"\b(BindPort(?:Lease)?)\s*(?:<(?:[^<>]|<[^<>]*>)+>)?\s*\(\s*([A-Za-z_]\w*)\.([A-Za-z_]\w*)\s*[,)]"
)
UNIT_CLASS_RE = re.compile(r"\bclass\s+(\w+)\s*:\s*ExtensionUnit\b")
HIGHER_LAYERS = ("Runtime", "Presentation", "Patches", "Visuals")
FEATURE_LAYERS = ("Domain", "Runtime", "Presentation", "Patches", "Visuals")
WIDE_BIND_EXEMPT_PREFIXES = ("WarState", "HudBus")

_COMMENTS_STRINGS_RE = re.compile(
    r"//[^\n]*|/\*[\s\S]*?\*/|@\"(?:\"\"|[^\"])*\"|\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'"
)
_COMMENTS_ONLY_RE = re.compile(r"//[^\n]*|/\*[\s\S]*?\*/")


def strip_comments_and_strings(text: str) -> str:
    def repl(m: re.Match[str]) -> str:
        s = m.group(0)
        return "\n" * s.count("\n")

    return _COMMENTS_STRINGS_RE.sub(repl, text)


def strip_comments(text: str) -> str:
    def repl(m: re.Match[str]) -> str:
        s = m.group(0)
        if s.startswith("//") or s.startswith("/*"):
            return "\n" * s.count("\n")
        return s

    return re.sub(
        r"//[^\n]*|/\*[\s\S]*?\*/|@\"(?:\"\"|[^\"])*\"|\"(?:\\.|[^\"\\])*\"|'(?:\\.|[^'\\])*'",
        repl,
        text,
    )


def find_repo_root(explicit: str | None = None) -> Path:
    starts = [Path(explicit).resolve()] if explicit else [Path.cwd().resolve(), Path(__file__).resolve().parent]
    for start in starts:
        cur = start
        for _ in range(12):
            if (cur / "BoscaliSummer.csproj").is_file():
                return cur
            if cur.parent == cur:
                break
            cur = cur.parent
    raise SystemExit("error: could not locate BoscaliSummer.csproj (pass --root <path>)")


def find_nomodkit(root: Path) -> Path | None:
    for cand in (root.parent / "nomodkit", Path("/tmp/nomodkit")):
        if (cand / "mods" / "boscalisummer").is_dir():
            return cand.resolve()
    return None


def relpath(root: Path, path: Path) -> str:
    return path.resolve().relative_to(root.resolve()).as_posix()


def iter_src_files(root: Path, area: str = "all") -> list[Path]:
    src = root / "src"
    a = area.lower()
    if a in ("all", ""):
        base = src
    elif a == "core":
        base = src / "Core"
    elif a == "avionics":
        return parse_avionics_files(root)
    else:
        feat_dir = next(
            (d for d in (src / "Features").iterdir() if d.is_dir() and d.name.lower() == a),
            None,
        )
        if feat_dir is None:
            raise SystemExit(f"error: unknown area '{area}' (expected all, core, avionics, or a feature name)")
        base = feat_dir
    return sorted(base.rglob("*.cs"))


def parse_csproj_compiles(csproj: Path, repo_root: Path) -> list[str]:
    if not csproj.is_file():
        return []
    text = csproj.read_text("utf-8", errors="ignore")
    out: list[str] = []
    for inc in re.findall(r'<Compile\s+Include="([^"]+)"', text):
        norm = inc.replace("\\", "/")
        if norm.startswith("$(RepoSrc)/"):
            out.append("src/" + norm[len("$(RepoSrc)/") :])
        elif norm.startswith("../../src/"):
            out.append("src/" + norm[len("../../src/") :])
        elif norm.startswith("src/"):
            out.append(norm)
    return sorted(set(out))


def parse_avionics_files(root: Path) -> list[Path]:
    rels = parse_csproj_compiles(root / "tests" / "AvionicsLib" / "AvionicsLib.csproj", root)
    return [root / r for r in rels if (root / r).is_file()]


def feature_metadata(root: Path) -> dict[str, dict[str, Any]]:
    info: dict[str, dict[str, Any]] = {}
    for mod in sorted((root / "src" / "Features").glob("*/*Module.cs")):
        feat = mod.parent.name
        txt = mod.read_text("utf-8", errors="ignore")
        ns_m = re.search(r"namespace\s+([\w.]+)", txt)
        id_m = re.search(r'\bId\s*=>\s*"([^"]+)"', txt)
        deps_m = re.search(r"\bDependencies\s*=>\s*([^;]+);", txt)
        info[feat] = {
            "feature": feat,
            "module_path": relpath(root, mod),
            "namespace": ns_m.group(1) if ns_m else "",
            "id": id_m.group(1) if id_m else feat.lower(),
            "client_only": "ClientOnly => true" in txt,
            "deps": deps_m.group(1).strip() if deps_m else "none",
            "subsystems": re.findall(r'Subsystem\(\s*"([^"]+)"', txt),
        }
    return info


def emit(data: Any, text: str, as_json: bool) -> None:
    if as_json:
        print(json.dumps(data, indent=2))
    else:
        print(text)


# ---------------------------------------------------------------------------
# Subcommands
# ---------------------------------------------------------------------------


def cmd_map(args: argparse.Namespace, root: Path) -> int:
    files = iter_src_files(root, args.area)
    dirs: dict[str, list[tuple[str, list[str]]]] = defaultdict(list)
    for f in files:
        rel = relpath(root, f)
        txt = _COMMENTS_ONLY_RE.sub("", f.read_text("utf-8", errors="ignore"))
        names: list[str] = []
        for m in DECL_RE.finditer(txt):
            n = m.group(2)
            if n not in names:
                names.append(n)
        d = str(Path(rel).parent.as_posix())
        dirs[d].append((f.name, names))

    def sort_key(d: str) -> tuple[int, int, str]:
        for idx, pref in enumerate(CORE_PRIORITY):
            if d == pref or d.startswith(pref + "/"):
                return (0, idx, d)
        if d.startswith("src/Core"):
            return (1, 0, d)
        return (2, 0, d)

    ordered = sorted(dirs.keys(), key=sort_key)
    rows: list[dict[str, Any]] = []
    lines: list[str] = []
    used = 0
    skipped = 0
    for d in ordered:
        entries = dirs[d]
        per_file_cap = 1 if len(entries) > 8 else 3
        uniq: list[str] = []
        for _, names in entries:
            for n in names[:per_file_cap]:
                if n not in uniq:
                    uniq.append(n)
        label = f"{d}/ ({len(entries)}f): " + (", ".join(uniq[:24]) if uniq else "(no top-level decls)")
        if len(uniq) > 24:
            label += f", +{len(uniq) - 24} more"
        rows.append({"dir": d, "files": len(entries), "symbols": uniq[:24], "total_symbols": len(uniq)})
        if args.budget > 0 and used + len(label) + 1 > args.budget and lines:
            skipped += 1
            continue
        lines.append(label)
        used += len(label) + 1

    header = f"Boscali Summer map [area={args.area}, files={len(files)}, dirs={len(ordered)}]"
    text = header + "\n" + "\n".join(lines)
    if skipped:
        text += f"\n({skipped} more dirs omitted; pass --budget 0 or narrow area)"
    emit({"area": args.area, "files": len(files), "dirs": rows, "skipped": skipped}, text, args.json)
    return 0


def cmd_find(args: argparse.Namespace, root: Path) -> int:
    q = args.query
    ql = q.lower()
    files = iter_src_files(root, args.area)
    hits: list[tuple[int, str, int, str, str]] = []
    for f in files:
        rel = relpath(root, f)
        if ql in f.name.lower():
            hits.append((100 if f.stem.lower() == ql else 70, rel, 1, "file", f.name))
        raw = f.read_text("utf-8", errors="ignore")
        if ql not in raw.lower():
            continue
        clean = strip_comments(raw)
        for m in DECL_RE.finditer(clean):
            name = m.group(2)
            if ql in name.lower():
                line = clean.count("\n", 0, m.start()) + 1
                score = 120 if name.lower() == ql else 85
                hits.append((score, rel, line, m.group(1), f"{m.group(1)} {name}"))
        if rel == "src/Core/Game/GameRefs.cs" or rel == "src/Core/Effects/ShaderIds.cs":
            for i, ln in enumerate(raw.splitlines(), 1):
                if ql in ln.lower() and ("static readonly" in ln or "public static" in ln):
                    hits.append((90, rel, i, "ref", ln.strip()[:110]))
        for m in METHOD_RE.finditer(clean):
            name = m.group(1)
            if ql in name.lower() and name not in ("if", "for", "foreach", "while", "switch", "catch", "using", "lock"):
                line = clean.count("\n", 0, m.start()) + 1
                score = 95 if name.lower() == ql else 55
                sig = f"{name}({m.group(2).strip()[:60]})"
                hits.append((score, rel, line, "method", sig))

    # Deduplicate same (rel, line, kind)
    seen: set[tuple[str, int, str]] = set()
    uniq: list[tuple[int, str, int, str, str]] = []
    for item in sorted(hits, key=lambda x: (-x[0], x[1], x[2])):
        key = (item[1], item[2], item[3])
        if key not in seen:
            seen.add(key)
            uniq.append(item)
    top = uniq[: args.limit]
    data = [{"path": p, "line": ln, "kind": k, "sig": s, "score": sc} for sc, p, ln, k, s in top]
    lines = [f"{p}:{ln}  [{k}]  {s}" for _, p, ln, k, s in top]
    text = f"find '{q}' [area={args.area}]: {len(top)} of {len(uniq)} matches\n" + (
        "\n".join(lines) if lines else "  (no matches)"
    )
    emit({"query": q, "total": len(uniq), "results": data}, text, args.json)
    return 0


def cmd_owner(args: argparse.Namespace, root: Path) -> int:
    target = args.target.replace("\\", "/")
    fmeta = feature_metadata(root)
    av_set = set(parse_csproj_compiles(root / "tests" / "AvionicsLib" / "AvionicsLib.csproj", root))
    ts_set = set(parse_csproj_compiles(root / "tests" / "BoscaliSummer.Tests" / "BoscaliSummer.Tests.csproj", root))

    matched_files: list[str] = []
    symbol = Path(target).stem if target.endswith(".cs") else target
    sym_re = re.compile(r"\b" + re.escape(symbol) + r"\b")

    if (root / target).is_file():
        matched_files.append(relpath(root, root / target))
    else:
        for f in iter_src_files(root, "all"):
            rel = relpath(root, f)
            if target.lower() in rel.lower():
                matched_files.append(rel)
                continue
            raw = f.read_text("utf-8", errors="ignore")
            if symbol not in raw:
                continue
            txt = strip_comments_and_strings(raw)
            if any(m.group(2) == symbol for m in DECL_RE.finditer(txt)):
                matched_files.append(rel)

    owners: list[dict[str, Any]] = []
    for rel in matched_files[:10]:
        parts = rel.split("/")
        if len(parts) >= 3 and parts[0] == "src" and parts[1] == "Features":
            m = fmeta.get(parts[2], {"feature": parts[2]})
            owner_str = f"Feature:{parts[2]} ({m.get('namespace', '')}, id={m.get('id', '?')})"
            mod_path = m.get("module_path", "")
            deps = m.get("deps", "none")
        elif rel.startswith("src/Core/"):
            owner_str = "Core"
            mod_path = "src/Core/BoscaliMod.cs"
            deps = "none (Core cannot reference Features)"
        else:
            owner_str = "Root"
            mod_path = rel
            deps = "composition root"
        owners.append(
            {
                "path": rel,
                "owner": owner_str,
                "module_path": mod_path,
                "deps": deps,
                "in_avionics_lib": rel in av_set,
                "in_offline_tests": rel in ts_set,
            }
        )

    suites_dir = root / "tests" / "BoscaliSummer.Tests" / "Suites"
    test_refs: list[str] = []
    if suites_dir.is_dir():
        for sf in sorted(suites_dir.glob("*.cs")):
            if sym_re.search(sf.read_text("utf-8", errors="ignore")):
                test_refs.append(relpath(root, sf))

    nomodkit = find_nomodkit(root)
    simhooks_hits: list[str] = []
    mono_locks: list[str] = []
    if nomodkit:
        kit_mod = nomodkit / "mods" / "boscalisummer"
        scan_roots = [
            kit_mod / "BoscaliSummer.SimHooks",
            kit_mod / "tests" / "BoscaliSummer.PatchProbe",
            *kit_mod.glob("aircraft/*/hooks"),
            *kit_mod.glob("vehicles/*/hooks"),
        ]
        comp_re = re.compile(
            r"(?:RuntimeComponent|FindObjectOfType|FindFirstObjectByType|FindObjectsOfTypeAll|GetComponent)\s*<\s*[\w.]*"
            + re.escape(symbol)
            + r"\s*>"
        )
        for sroot in scan_roots:
            if not sroot.exists():
                continue
            for cf in sorted(sroot.rglob("*.cs")):
                txt = cf.read_text("utf-8", errors="ignore")
                if sym_re.search(txt):
                    simhooks_hits.append(cf.relative_to(nomodkit).as_posix())
                    if comp_re.search(txt):
                        mono_locks.append(cf.relative_to(nomodkit).as_posix())

    data = {
        "target": target,
        "symbol": symbol,
        "matches": owners,
        "test_suites": test_refs,
        "nomodkit_found": nomodkit is not None,
        "simhooks_refs": simhooks_hits[:20],
        "simhooks_total": len(simhooks_hits),
        "monobehaviour_locks": mono_locks,
    }
    lines = [f"owner '{target}' (symbol={symbol}):"]
    if not owners:
        lines.append("  no matching file or top-level declaration in src/")
    for o in owners:
        flags = []
        if o["in_avionics_lib"]:
            flags.append("AvionicsLib")
        if o["in_offline_tests"]:
            flags.append("BoscaliSummer.Tests")
        flag_s = f" [{', '.join(flags)}]" if flags else " [game-build only]"
        lines.append(f"  {o['path']}{flag_s}")
        lines.append(f"    owner: {o['owner']}  module: {o['module_path']}  deps: {o['deps']}")
    lines.append(f"  test suites referencing '{symbol}': {', '.join(test_refs) if test_refs else 'none'}")
    if nomodkit:
        lines.append(
            f"  nomodkit SimHooks/PatchProbe refs ({len(simhooks_hits)}): "
            + (", ".join(simhooks_hits[:8]) if simhooks_hits else "none")
            + (f" (+{len(simhooks_hits) - 8} more)" if len(simhooks_hits) > 8 else "")
        )
        if mono_locks:
            lines.append("  WARNING MonoBehaviour/Component lock (keep `: MonoBehaviour`): " + ", ".join(mono_locks))
    else:
        lines.append("  nomodkit: not found (skipped SimHooks check)")
    emit(data, "\n".join(lines), args.json)
    return 0


def _owner_for_path(rel: str) -> str:
    parts = rel.split("/")
    if len(parts) >= 3 and parts[0] == "src" and parts[1] == "Features":
        return parts[2]
    return "Core"


def _parse_patch_target(arg_str: str) -> str:
    t_match = re.search(r"typeof\s*\(\s*([^)]+?)\s*\)", arg_str)
    m_match = re.search(r'nameof\s*\(\s*([^)]+?)\s*\)|"([^"]+)"', arg_str)
    t_name = t_match.group(1).strip() if t_match else ""
    if m_match:
        m_name = (m_match.group(1) or m_match.group(2) or "").split(".")[-1].strip()
    else:
        m_name = ""
    if t_name and m_name:
        return f"{t_name}.{m_name}"
    return t_name or arg_str.strip()[:50] or "(TargetMethod)"


def _discover_unit_files(root: Path) -> list[Path]:
    found: list[Path] = []
    for base in (root / "src" / "Features", root / "src" / "Core"):
        if not base.is_dir():
            continue
        for f in sorted(base.rglob("*.cs")):
            raw = f.read_text("utf-8", errors="ignore")
            if "ExtensionUnit" in raw and UNIT_CLASS_RE.search(strip_comments_and_strings(raw)):
                found.append(f)
    return found


_PATCH_CLASS_HDR_RE = re.compile(
    r"\s*(?:public|internal|private|protected|static|sealed|abstract|partial|\s)+class\s+(\w+)"
)


def _match_attr_block(text: str, start: int) -> int | None:
    if start >= len(text) or text[start] != "[":
        return None
    depth = 0
    i = start
    n = len(text)
    while i < n:
        ch = text[i]
        if ch == "[":
            depth += 1
        elif ch == "]":
            depth -= 1
            if depth == 0:
                return i + 1
        elif ch in ('"', "'"):
            quote = ch
            i += 1
            while i < n and text[i] != quote:
                if text[i] == "\\":
                    i += 1
                i += 1
        i += 1
    return None


def _extract_patch_classes(clean: str) -> list[tuple[int, str, str]]:
    out: list[tuple[int, str, str]] = []
    pos = 0
    n = len(clean)
    while True:
        idx = clean.find("[HarmonyPatch", pos)
        if idx == -1:
            break
        nxt = idx + len("[HarmonyPatch")
        if nxt < n and clean[nxt] not in " \t\r\n(]":
            pos = nxt
            continue
        cur = idx
        attr_blocks: list[str] = []
        ok = True
        while True:
            end = _match_attr_block(clean, cur)
            if end is None:
                ok = False
                break
            attr_blocks.append(clean[cur:end])
            j = end
            while j < n and clean[j] in " \t\r\n":
                j += 1
            if j < n and clean[j] == "[":
                cur = j
            else:
                cm = _PATCH_CLASS_HDR_RE.match(clean, j)
                if cm:
                    hdr = clean[j : cm.end()]
                    if "abstract " not in hdr:
                        line = clean.count("\n", 0, idx) + 1
                        out.append((line, cm.group(1), "\n".join(attr_blocks)))
                    pos = cm.end()
                else:
                    pos = j
                break
        if not ok:
            pos = nxt
    return out


def cmd_patches(args: argparse.Namespace, root: Path) -> int:
    flt = (args.filter or "").lower()
    # Collect registered typeof() tokens across modules, ExtensionUnits & known Core/helper patch lists
    registered_by: dict[str, list[str]] = defaultdict(list)
    reg_sources = list((root / "src" / "Features").glob("*/*Module.cs")) + _discover_unit_files(root) + [
        root / "src/Core/Effects/CoreEffectsModules.cs",
        root / "src/Core/Modules/MissionProfileModule.cs",
        root / "src/Core/Game/BoscaliMission.cs",
        root / "src/Core/Game/MissionContentPatches.cs",
        root / "src/Core/Game/AiPilotPatches.cs",
        root / "src/Features/Mission/Patches/GamemodePatches.cs",
        root / "src/Features/Mission/Patches/PmcPatches.cs",
        root / "src/Features/Mission/Patches/SpooktoberPatches.cs",
        root / "src/Features/Mission/Patches/AresPatches.cs",
        root / "src/Features/Aircraft/Runtime/Vanguard2OrdnanceWiring.cs",
        root / "src/Features/Aircraft/Runtime/Vanguard2EwWiring.cs",
        root / "src/Features/Aircraft/Runtime/Vanguard2GroundWiring.cs",
    ]
    seen_sources: set[Path] = set()
    for src_file in reg_sources:
        if not src_file.is_file() or src_file in seen_sources:
            continue
        seen_sources.add(src_file)
        label = src_file.stem
        t = strip_comments_and_strings(src_file.read_text("utf-8", errors="ignore"))
        for m in re.finditer(r"typeof\s*\(\s*([\w.]+)\s*\)", t):
            tok = m.group(1).split(".")[-1]
            if label not in registered_by[tok]:
                registered_by[tok].append(label)

    entries: list[dict[str, Any]] = []
    by_target: dict[str, list[str]] = defaultdict(list)
    for f in iter_src_files(root, "all"):
        raw = f.read_text("utf-8", errors="ignore")
        if "[HarmonyPatch" not in raw:
            continue
        rel = relpath(root, f)
        owner = _owner_for_path(rel)
        clean = strip_comments(raw)
        for line, cls, attrs in _extract_patch_classes(clean):
            t_parts = [_parse_patch_target(pm.group(1)) for pm in PATCH_ATTR_RE.finditer(attrs)]
            target_str = " + ".join(t_parts) if t_parts else "(TargetMethod)"
            reg_list = registered_by.get(cls, [])
            entry = {
                "path": rel,
                "line": line,
                "class": cls,
                "target": target_str,
                "owner": owner,
                "registered": bool(reg_list),
                "registered_by": reg_list,
            }
            entries.append(entry)
            if target_str != "(TargetMethod)":
                by_target[target_str].append(f"{owner}:{cls}")

    if flt:
        shown = [
            e
            for e in entries
            if flt in e["owner"].lower()
            or flt in e["class"].lower()
            or flt in e["target"].lower()
            or flt in e["path"].lower()
            or any(flt in rb.lower() for rb in e["registered_by"])
        ]
    else:
        shown = entries

    dups = {t: cs for t, cs in by_target.items() if len(cs) > 1}
    if flt:
        dups = {t: cs for t, cs in dups.items() if flt in t.lower() or any(flt in c.lower() for c in cs)}
    unreg = [e for e in shown if not e["registered"]]

    lines = [
        f"patches [filter='{flt or '*'}']: {len(shown)}/{len(entries)} patches, {len(dups)} shared targets, {len(unreg)} not seen in static typeof() scan"
    ]
    for e in shown[:60]:
        flag = "" if e["registered"] else "  [UNREG?]"
        via = f", via: {','.join(e['registered_by'])}" if e["registered_by"] and any(r.endswith("Unit") for r in e["registered_by"]) else ""
        lines.append(f"  {e['path']}:{e['line']}  {e['class']} -> {e['target']}  (owner: {e['owner']}{via}){flag}")
    if len(shown) > 60:
        lines.append(f"  ... ({len(shown) - 60} more; pass a narrower filter)")
    if dups and (flt or len(dups) <= 15):
        lines.append("Shared targets:")
        for t, cs in sorted(dups.items())[:15]:
            lines.append(f"  {t}: {', '.join(cs)}")
    emit({"total": len(entries), "shown": len(shown), "patches": shown, "shared_targets": dups}, "\n".join(lines), args.json)
    return 0


def mirage_message_id(full_name: str) -> int:
    h = 23
    for ch in full_name:
        h = ((h * 31) + ord(ch)) & 0xFFFFFFFF
    if h & 0x80000000:
        h -= 0x100000000
    return h & 0xFFFF


def cmd_net(args: argparse.Namespace, root: Path) -> int:
    flt = (args.filter or "").lower()
    rows: list[dict[str, Any]] = []
    struct_full: dict[str, str] = {}
    all_files = iter_src_files(root, "all")
    ns_re = re.compile(r"^\s*namespace\s+([\w.]+)", re.MULTILINE)
    st_re = re.compile(r"\bstruct\s+([A-Za-z_]\w*)\b")
    net_files: list[tuple[Path, str]] = []
    for f in all_files:
        raw = f.read_text("utf-8", errors="ignore")
        if "struct " in raw:
            clean_st = _COMMENTS_ONLY_RE.sub("", raw)
            ns_m = ns_re.search(clean_st)
            ns = ns_m.group(1) if ns_m else ""
            for sm in st_re.finditer(clean_st):
                name = sm.group(1)
                if name not in struct_full:
                    struct_full[name] = f"{ns}.{name}" if ns else name
        if any(k in raw for k in ("AddNetMessage<", "AddHostCommand<", "AddServerBroadcast<", "RegisterMessage<", "[NetworkMessage]")):
            net_files.append((f, raw))

    for f, raw in net_files:
        rel = relpath(root, f)
        owner = _owner_for_path(rel)
        clean = strip_comments(raw)
        msgs: list[tuple[str, str, int]] = []
        for kind, rx in (
            ("AddNetMessage", NET_ADD_RE),
            ("AddHostCommand", NET_HOST_RE),
            ("AddServerBroadcast", NET_BCAST_RE),
            ("NetworkMessage", NET_MSG_ATTR_RE),
        ):
            for m in rx.finditer(clean):
                msgs.append((kind, m.group(1), clean.count("\n", 0, m.start()) + 1))
        pv_m = PROTO_VER_RE.search(clean)
        pv = int(pv_m.group(1)) if pv_m else None
        has_disc = "BindPeerDisconnect" in clean or "PeerDisconnected" in clean
        has_replay = "ScheduleJoinReplay" in clean or "BindPeerAuth" in clean or "ClientAuthenticated" in clean
        uses_ac_net = "AircraftSystemNet<" in clean or "AircraftSystemNet." in clean
        for kind, msg, ln in msgs:
            if flt and not (flt in msg.lower() or flt in rel.lower() or flt in owner.lower()):
                continue
            full_name = struct_full.get(msg)
            mid = mirage_message_id(full_name) if full_name else None
            rows.append(
                {
                    "path": rel,
                    "line": ln,
                    "owner": owner,
                    "kind": kind,
                    "message": msg,
                    "full_name": full_name,
                    "mirage_id": mid,
                    "protocol_version": pv,
                    "disconnect_evict": has_disc,
                    "join_replay": has_replay,
                    "aircraft_system_net": uses_ac_net,
                }
            )

    lines = [f"net [filter='{flt or '*'}']: {len(rows)} registrations/structs"]
    for r in rows[:80]:
        tags = []
        if r["mirage_id"] is not None:
            tags.append(f"id={r['mirage_id']}")
        if r["protocol_version"] is not None:
            tags.append(f"v{r['protocol_version']}")
        if r["aircraft_system_net"]:
            tags.append("AircraftSystemNet")
        if r["disconnect_evict"]:
            tags.append("disc-evict")
        if r["join_replay"]:
            tags.append("join-replay")
        tag_s = f"  [{', '.join(tags)}]" if tags else ""
        lines.append(f"  {r['path']}:{r['line']}  {r['kind']}<{r['message']}>  ({r['owner']}){tag_s}")
    if len(rows) > 80:
        lines.append(f"  ... ({len(rows) - 80} more; pass a narrower filter)")
    emit({"count": len(rows), "items": rows}, "\n".join(lines), args.json)
    return 0


def cmd_state(args: argparse.Namespace, root: Path) -> int:
    flt = (args.filter or "").lower()
    state_dir = root / "src" / "Core" / "State"
    reg_txt = (state_dir / "CoreStateRegistry.cs").read_text("utf-8", errors="ignore")
    all_state_files = [
        f for f in sorted(state_dir.glob("*.cs"))
        if f.name not in ("CoreStateRegistry.cs", "StateHub.cs")
    ]
    # Group partial hub files (e.g. WarState.Ops.cs) under their base hub (WarState)
    hub_groups: dict[str, list[Path]] = defaultdict(list)
    port_files: list[Path] = []
    for f in all_state_files:
        if f.stem.endswith("Ports"):
            port_files.append(f)
            continue
        base_hub = f.stem.split(".", 1)[0]
        hub_groups[base_hub].append(f)

    # Collect ctx.BindPort/BindPortLease(...) call sites across src/
    hub_bind_sites: dict[str, list[dict[str, Any]]] = defaultdict(list)
    feat_txt: dict[str, str] = {}
    for cf in iter_src_files(root, "all"):
        raw_cf = cf.read_text("utf-8", errors="ignore")
        if "BindPort" not in raw_cf:
            continue
        rel_cf = relpath(root, cf)
        owner_cf = _owner_for_path(rel_cf)
        clean_cf = strip_comments(raw_cf)
        for bm in BIND_PORT_CALL_RE.finditer(clean_cf):
            ln = clean_cf.count("\n", 0, bm.start()) + 1
            hub_bind_sites[bm.group(2)].append({
                "feature": owner_cf,
                "kind": bm.group(1),
                "slot": bm.group(3),
                "file": cf.name,
                "path": rel_cf,
                "line": ln,
            })
    for feat_dir in sorted((root / "src" / "Features").iterdir()):
        if not feat_dir.is_dir():
            continue
        feat_txt[feat_dir.name] = "\n".join(
            cf.read_text("utf-8", errors="ignore") for cf in sorted(feat_dir.rglob("*.cs"))
        )

    rows: list[dict[str, Any]] = []
    for hub in sorted(hub_groups):
        files = sorted(hub_groups[hub], key=lambda p: (0 if p.stem == hub else 1, p.name))
        if flt and flt not in hub.lower() and not any(flt in p.stem.lower() for p in files):
            continue
        combined = "\n".join(p.read_text("utf-8", errors="ignore") for p in files)
        primary = files[0]
        partials = [p.name for p in files if p.stem != hub]
        has_reset = "void ResetForScene(" in combined
        has_clear = "void ClearBindings(" in combined
        in_reg = f"nameof({hub})" in reg_txt
        binds = re.findall(r"\b(?:public|internal)\s+static\s+void\s+(Bind\w*|Unbind\w*)\s*\(", combined)
        slots = [
            {"name": sm.group(2), "port_type": sm.group(1).strip()}
            for sm in STATE_SLOT_RE.finditer(strip_comments(combined))
        ]
        bind_sites = hub_bind_sites.get(hub, [])
        hub_re = re.compile(r"\b" + re.escape(hub) + r"\b")
        users = [fn for fn, ft in feat_txt.items() if hub in ft and hub_re.search(ft)]
        rows.append(
            {
                "hub": hub,
                "kind": "hub",
                "path": relpath(root, primary),
                "partials": partials,
                "in_registry": in_reg,
                "reset_for_scene": has_reset,
                "clear_bindings": has_clear,
                "slots": slots,
                "bind_ports": bind_sites,
                "bind_methods": sorted(set(binds))[:12],
                "features": users,
            }
        )

    port_rows: list[dict[str, Any]] = []
    for pf in port_files:
        if flt and flt not in pf.stem.lower():
            continue
        raw = strip_comments(pf.read_text("utf-8", errors="ignore"))
        ifaces = re.findall(r"\binternal\s+interface\s+(\w+)", raw)
        port_rows.append({
            "hub": pf.stem,
            "kind": "ports",
            "path": relpath(root, pf),
            "interfaces": ifaces,
        })

    total_slots = sum(len(r["slots"]) for r in rows)
    total_binds = sum(len(r["bind_ports"]) for r in rows)
    lines = [
        f"state [filter='{flt or '*'}']: {len(rows)} hubs, {len(port_rows)} port files, {total_slots} StateSlots, {total_binds} BindPort/BindPortLease sites"
    ]
    for r in rows:
        status = "REG" if r["in_registry"] else ("no-lifecycle" if not (r["reset_for_scene"] or r["clear_bindings"]) else "MISSING-REG!")
        extra = ""
        if r["partials"]:
            extra += f"  partials={len(r['partials'])}"
        if r["slots"]:
            extra += f"  slots={len(r['slots'])}"
        lines.append(f"  {r['hub']:26s} [{status:12s}]  features={','.join(r['features']) or 'Core-only'}{extra}")
        if flt and r["partials"]:
            lines.append(f"    partials: {', '.join(r['partials'])}")
        if flt and r["slots"]:
            lines.append(f"    slots: {', '.join(s['name'] + '<' + s['port_type'] + '>' for s in r['slots'])}")
        if flt and r["bind_ports"]:
            lines.append(
                "    BindPort: "
                + ", ".join(f"{b['feature']}({b['file']}:{b['line']}->{b['slot']})" for b in r["bind_ports"])
            )
        if flt and r["bind_methods"]:
            lines.append(f"    hooks: {', '.join(r['bind_methods'])}")
    for pr in port_rows:
        lines.append(f"  {pr['hub']:26s} [{'ports':12s}]  interfaces={','.join(pr['interfaces']) or 'none'}")
    emit({"count": len(rows), "hubs": rows, "port_files": port_rows}, "\n".join(lines), args.json)
    return 0


def cmd_gamerefs(args: argparse.Namespace, root: Path) -> int:
    q = (args.query or "").lower()
    p = root / "src" / "Core" / "Game" / "GameRefs.cs"
    lines_raw = p.read_text("utf-8", errors="ignore").splitlines()
    cur_cls = "(root)"
    rows: list[dict[str, Any]] = []
    for i, ln in enumerate(lines_raw, 1):
        cm = re.match(r"^\s*(?:public|internal)\s+static\s+class\s+(\w+)", ln)
        if cm:
            cur_cls = cm.group(1)
            continue
        if "static readonly" in ln or "static FieldRef" in ln or re.search(r"static\s+(?:Func|Action)<", ln):
            s = ln.strip()
            if q and q not in s.lower() and q not in cur_cls.lower():
                continue
            zero_box = bool(re.search(r"\b\w+(?:Ref|Fn|Getter|Setter)\b|FieldRef<|Func<|Action<", s))
            rows.append({"line": i, "group": cur_cls, "zero_boxing": zero_box, "decl": s[:120]})

    out = [f"gamerefs [query='{q or '*'}']: {len(rows)} members in src/Core/Game/GameRefs.cs"]
    for r in rows[:60]:
        tag = "0-box" if r["zero_boxing"] else "meta "
        out.append(f"  L{r['line']:<4d} [{tag}] {r['group']}: {r['decl']}")
    if len(rows) > 60:
        out.append(f"  ... ({len(rows) - 60} more; narrow query)")
    emit({"count": len(rows), "members": rows}, "\n".join(out), args.json)
    return 0


def cmd_shaders(args: argparse.Namespace, root: Path) -> int:
    q = (args.query or "").lower()
    p = root / "src" / "Core" / "Effects" / "ShaderIds.cs"
    rows: list[dict[str, Any]] = []
    rx = re.compile(r'public\s+static\s+readonly\s+int\s+(\w+)\s*=\s*Shader\.PropertyToID\("([^"]+)"\)')
    for i, ln in enumerate(p.read_text("utf-8", errors="ignore").splitlines(), 1):
        m = rx.search(ln)
        if not m:
            continue
        name, prop = m.group(1), m.group(2)
        if q and q not in name.lower() and q not in prop.lower():
            continue
        rows.append({"line": i, "field": f"ShaderIds.{name}", "property": prop})
    out = [f"shaders [query='{q or '*'}']: {len(rows)} IDs in src/Core/Effects/ShaderIds.cs"]
    for r in rows:
        out.append(f"  L{r['line']:<3d} {r['field']:36s} \"{r['property']}\"")
    emit({"count": len(rows), "ids": rows}, "\n".join(out), args.json)
    return 0


def cmd_avionics(args: argparse.Namespace, root: Path) -> int:
    q = (args.query or "").lower()
    rels = parse_csproj_compiles(root / "tests" / "AvionicsLib" / "AvionicsLib.csproj", root)
    tiers: dict[str, list[str]] = defaultdict(list)
    for rel in rels:
        if q and q not in rel.lower():
            continue
        sub = "/".join(rel.split("/")[:4]) if rel.startswith("src/Core/Ui/") or rel.startswith("src/Core/Ai/") else "/".join(rel.split("/")[:3])
        tiers[sub].append(Path(rel).name)
    boot = root / "src" / "Core" / "Avionics" / "AvionicsBootstrap.cs"
    seams = []
    if boot.is_file():
        for ln in boot.read_text("utf-8", errors="ignore").splitlines():
            if "Provider =" in ln or "ReadLiveTheme =" in ln or "ReadViewport =" in ln or "KeyboardGuard." in ln or "TabCaptionResolver =" in ln:
                seams.append(ln.strip())
    out = [f"avionics [query='{q or '*'}']: {sum(len(v) for v in tiers.values())}/{len(rels)} zero-game-dependency files"]
    for t in sorted(tiers):
        names = tiers[t]
        out.append(f"  {t}/ ({len(names)}): " + ", ".join(names[:20]) + (f", +{len(names) - 20} more" if len(names) > 20 else ""))
    if not q and seams:
        out.append("Host delegate seams (src/Core/Avionics/AvionicsBootstrap.cs):")
        for s in seams:
            out.append("  " + s)
    emit({"total": len(rels), "tiers": dict(tiers), "seams": seams}, "\n".join(out), args.json)
    return 0


def cmd_tests(args: argparse.Namespace, root: Path) -> int:
    q = (args.query or "").replace("\\", "/")
    ql = q.lower()
    csproj = root / "tests" / "BoscaliSummer.Tests" / "BoscaliSummer.Tests.csproj"
    linked = set(parse_csproj_compiles(csproj, root))
    av_linked = set(parse_csproj_compiles(root / "tests" / "AvionicsLib" / "AvionicsLib.csproj", root))
    suites_dir = root / "tests" / "BoscaliSummer.Tests" / "Suites"
    suites = sorted(suites_dir.glob("*.cs")) if suites_dir.is_dir() else []

    if q and (q.startswith("src/") or q.endswith(".cs")) and (root / q).is_file():
        rel = relpath(root, root / q)
        sub_rel = rel[4:] if rel.startswith("src/") else rel
        ts_xml = f'<Compile Include="$(RepoSrc)/{sub_rel}" Link="{sub_rel}" />'
        av_xml = f'<Compile Include="../../{rel}" Link="{sub_rel}" />'
        data = {
            "path": rel,
            "in_boscali_tests": rel in linked,
            "in_avionics_lib": rel in av_linked,
            "tests_xml": ts_xml,
            "avionics_xml": av_xml,
        }
        lines = [
            f"tests '{rel}':",
            f"  BoscaliSummer.Tests.csproj: {'LINKED' if rel in linked else 'NOT LINKED -> add: ' + ts_xml}",
            f"  AvionicsLib.csproj:         {'LINKED' if rel in av_linked else 'NOT LINKED -> add: ' + av_xml}",
        ]
        emit(data, "\n".join(lines), args.json)
        return 0

    matched_suites = [
        relpath(root, sf)
        for sf in suites
        if not ql or ql in sf.name.lower() or ql in sf.read_text("utf-8", errors="ignore").lower()
    ]
    matched_links = [r for r in sorted(linked) if ql and ql in r.lower()]
    lines = [f"tests [query='{q or '*'}']: {len(matched_suites)}/{len(suites)} suites, {len(linked)} linked src files"]
    for s in matched_suites[:40]:
        lines.append(f"  {s}")
    if len(matched_suites) > 40:
        lines.append(f"  ... ({len(matched_suites) - 40} more)")
    if matched_links:
        lines.append("Matching linked src files:")
        for r in matched_links[:20]:
            lines.append(f"  {r}")
    emit({"suites": matched_suites, "linked_count": len(linked), "matched_links": matched_links}, "\n".join(lines), args.json)
    return 0


def _read_bsa_entries(bsa_file: Path) -> list[tuple[str, int, int, int]]:
    """Returns (name, offset, length, kind) matching BsaIndex.cs v1 layout."""
    out: list[tuple[str, int, int, int]] = []
    size = bsa_file.stat().st_size
    if size < 32:
        return out
    with bsa_file.open("rb") as fh:
        header = fh.read(32)
        if len(header) != 32 or header[:4] != b"BSA\x00":
            return out
        major = struct.unpack_from("<H", header, 4)[0]
        if major != 1:
            return out
        toc_offset = struct.unpack_from("<Q", header, 8)[0]
        toc_length = struct.unpack_from("<I", header, 16)[0]
        count = struct.unpack_from("<I", header, 20)[0]
        if toc_offset < 32 or toc_offset > size or size - toc_offset != toc_length:
            return out
        fh.seek(toc_offset)
        toc = fh.read(toc_length)
        at = 0
        for _ in range(count):
            if at + 2 > toc_length:
                break
            rec_len = struct.unpack_from("<H", toc, at)[0]
            body = at + 2
            if rec_len < 52 or body + rec_len > toc_length:
                break
            kind = toc[body]
            offset = struct.unpack_from("<Q", toc, body + 2)[0]
            length = struct.unpack_from("<Q", toc, body + 10)[0]
            name_len = struct.unpack_from("<H", toc, body + 50)[0]
            if name_len == 0 or 52 + name_len > rec_len:
                break
            name = toc[body + 52 : body + 52 + name_len].decode("utf-8", errors="replace")
            out.append((name, offset, length, kind))
            at = body + rec_len
    return out


def cmd_bsa(args: argparse.Namespace, root: Path) -> int:
    q = args.query or ""
    ql = q.lower()
    assets_dir = root / "assets"
    if not assets_dir.is_dir():
        emit({"packs": 0, "entries": []}, "no assets/ directory", args.json)
        return 0
    bsas = sorted(assets_dir.glob("*.bsa"))
    hits: list[dict[str, Any]] = []
    total_entries = 0
    for pack in bsas:
        entries = _read_bsa_entries(pack)
        total_entries += len(entries)
        for name, off, length, kind in entries:
            if q and not (name.startswith(q) or ql in name.lower() or ql in pack.name.lower()):
                continue
            hits.append({"pack": pack.name, "name": name, "offset": off, "bytes": length, "kind": kind, "bsc3": False})

    # Peek magic for top displayed entries to flag BSC3 pre-baked DXT5 textures
    shown = hits[: args.limit]
    open_packs: dict[str, Any] = {}
    try:
        for h in shown:
            if h["bytes"] >= 4 and h["kind"] != 1:
                fh = open_packs.get(h["pack"])
                if fh is None:
                    fh = (assets_dir / h["pack"]).open("rb")
                    open_packs[h["pack"]] = fh
                fh.seek(h["offset"])
                if fh.read(4) == b"BSC3":
                    h["bsc3"] = True
    finally:
        for fh in open_packs.values():
            fh.close()

    lines = [f"bsa [query='{q or '*'}']: {len(hits)} of {total_entries} entries across {len(bsas)} packs"]
    for h in shown:
        tag = "BSC3" if h["bsc3"] else ("BUNDLE" if h["kind"] == 1 else "raw")
        lines.append(f"  [{tag:6s}] {h['bytes']:>9d}B  {h['pack']:28s}  {h['name']}")
    if len(hits) > len(shown):
        lines.append(f"  ... ({len(hits) - len(shown)} more; pass --limit N or a tighter prefix)")
    emit({"packs": len(bsas), "total_entries": total_entries, "matches": len(hits), "entries": shown}, "\n".join(lines), args.json)
    return 0


def _ns_for_feature(feature: str) -> str:
    seg = "Airframes" if feature.lower() == "aircraft" else feature
    return f"BoscaliSummer.Features.{seg}"


def _resolve_cs_file(root: Path, target: str) -> tuple[Path | None, list[str]]:
    norm = target.replace("\\", "/")
    direct = root / norm
    if direct.is_file() and direct.suffix.lower() == ".cs":
        return direct.resolve(), []

    all_cs = sorted((root / "src").rglob("*.cs")) + sorted((root / "tests").rglob("*.cs"))
    stem_target = Path(norm).stem.lower()
    exact_stem = [p for p in all_cs if p.stem.lower() == stem_target]
    if len(exact_stem) == 1:
        return exact_stem[0], []
    if len(exact_stem) > 1:
        return None, [relpath(root, p) for p in exact_stem[:20]]

    sub_match = [p for p in all_cs if norm.lower() in relpath(root, p).lower()]
    if len(sub_match) == 1:
        return sub_match[0], []
    if len(sub_match) > 1:
        return None, [relpath(root, p) for p in sub_match[:20]]

    sym_re = re.compile(
        r"\b(?:class|struct|interface|enum)\s+" + re.escape(Path(norm).stem) + r"\b"
    )
    decl_hits = []
    for p in all_cs:
        raw = p.read_text("utf-8", errors="ignore")
        if Path(norm).stem in raw and sym_re.search(_COMMENTS_ONLY_RE.sub("", raw)):
            decl_hits.append(p)
    if len(decl_hits) == 1:
        return decl_hits[0], []
    return None, [relpath(root, p) for p in decl_hits[:20]]


def cmd_outline(args: argparse.Namespace, root: Path) -> int:
    path, cands = _resolve_cs_file(root, args.target)
    if path is None:
        if cands:
            text = f"outline '{args.target}': ambiguous ({len(cands)} candidates):\n" + "\n".join(
                f"  {c}" for c in cands
            )
            emit({"target": args.target, "ambiguous": cands}, text, args.json)
        else:
            emit({"target": args.target, "error": "not found"}, f"error: no C# file found matching '{args.target}'", args.json)
        return 1

    rel = relpath(root, path)
    raw = path.read_text("utf-8", errors="ignore")
    raw_lines = raw.splitlines()
    clean = strip_comments_and_strings(raw)
    clean_lines = clean.splitlines()
    # Pad clean_lines if trailing newline differs
    while len(clean_lines) < len(raw_lines):
        clean_lines.append("")

    av_set = set(parse_csproj_compiles(root / "tests" / "AvionicsLib" / "AvionicsLib.csproj", root))
    ts_set = set(parse_csproj_compiles(root / "tests" / "BoscaliSummer.Tests" / "BoscaliSummer.Tests.csproj", root))
    flags = []
    if rel in av_set:
        flags.append("AvionicsLib")
    if rel in ts_set:
        flags.append("BoscaliSummer.Tests")
    tier = ", ".join(flags) if flags else "game-build only"
    ns_m = re.search(r"^\s*namespace\s+([\w.]+)", clean, re.MULTILINE)
    ns = ns_m.group(1) if ns_m else "(global)"
    owner = _owner_for_path(rel) if rel.startswith("src/") else "Tests"

    type_line_re = re.compile(
        r"^[ \t]*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|new|unsafe)\s+)*"
        r"(class|struct|interface|enum)\s+([A-Za-z_]\w*)"
    )
    meth_line_re = re.compile(
        r"^[ \t]*(?:(?:public|internal|private|protected|static|virtual|override|abstract|sealed|async|new|unsafe)\s+)+"
        r"(?:[\w<>\[\].,\s\?]+?)\s+([A-Za-z_]\w*)\s*\(([^;\n]*)"
    )
    skip_names = {"if", "for", "foreach", "while", "switch", "catch", "using", "lock", "return", "new"}
    region_re = re.compile(r"^\s*(?:#region\s+(.+)|//\s*[-=]{3,}\s*([^=\-].*?)\s*[-=]*\s*)$")

    items: list[dict[str, Any]] = []
    open_blocks: list[dict[str, Any]] = []
    pending: dict[str, Any] | None = None
    depth = 0
    file_ns = bool(re.search(r"^\s*namespace\s+[\w.]+\s*;", clean, re.MULTILINE))
    base_type_depth = 0 if file_ns else 1

    for idx, (rline, cline) in enumerate(zip(raw_lines, clean_lines), 1):
        rm = region_re.match(rline)
        if rm:
            label = (rm.group(1) or rm.group(2) or "").strip()
            if label:
                items.append({"kind": "section", "name": label, "start": idx, "end": idx, "depth": 0})

        sline = cline.strip()
        if pending is None and sline and not sline.startswith("["):
            tm = type_line_re.match(cline)
            if tm:
                pending = {
                    "kind": tm.group(1),
                    "name": tm.group(2),
                    "start": idx,
                    "end": idx,
                    "depth": max(0, depth - base_type_depth),
                }
            elif not args.no_methods and open_blocks:
                mm = meth_line_re.match(cline)
                if mm and mm.group(1) not in skip_names and not sline.startswith("delegate "):
                    sig_rest = mm.group(2).split(")")[0].strip()[:48]
                    sig = f"{mm.group(1)}({sig_rest})"
                    if "=>" in sline and sline.endswith(";"):
                        items.append({"kind": "method", "name": sig, "start": idx, "end": idx, "depth": len(open_blocks)})
                    else:
                        pending = {
                            "kind": "method",
                            "name": sig,
                            "start": idx,
                            "end": idx,
                            "depth": len(open_blocks),
                        }

        # Walk braces on cleaned line
        for ch in cline:
            if ch == "{":
                depth += 1
                if pending is not None:
                    pending["open_depth"] = depth
                    items.append(pending)
                    open_blocks.append(pending)
                    pending = None
            elif ch == "}":
                while open_blocks and open_blocks[-1]["open_depth"] == depth:
                    blk = open_blocks.pop()
                    blk["end"] = idx
                depth = max(0, depth - 1)
        if pending is not None and ";" in cline and "{" not in cline:
            pending = None

    items.sort(key=lambda x: (x["start"], 0 if x["kind"] != "method" else 1))
    text_lines = [f"{rel} ({len(raw_lines)} LOC)  ns={ns}  owner={owner}  [{tier}]"]
    for it in items:
        indent = "  " * (it["depth"] + 1)
        span = f"L{it['start']}" if it["start"] == it["end"] else f"L{it['start']}-L{it['end']}"
        if it["kind"] == "section":
            text_lines.append(f"  -- {span:<12} {it['name']}")
        else:
            text_lines.append(f"{indent}{span:<12} [{it['kind']}] {it['name']}")
    if len(text_lines) == 1:
        text_lines.append("  (no types or methods found)")
    emit({"path": rel, "lines": len(raw_lines), "namespace": ns, "owner": owner, "tier": tier, "items": items}, "\n".join(text_lines), args.json)
    return 0


def cmd_config(args: argparse.Namespace, root: Path) -> int:
    flt = (args.query or "").lower()
    snapshot: set[str] = set()
    nomodkit = find_nomodkit(root)
    snap_path = (
        nomodkit / "mods" / "boscalisummer" / "tests" / "BoscaliSummer.Tests" / "Architecture" / "ConfigKeys.snapshot.txt"
        if nomodkit else None
    )
    if snap_path and snap_path.is_file():
        for ln in snap_path.read_text("utf-8", errors="ignore").splitlines():
            s = ln.strip()
            if s and not s.startswith("#"):
                snapshot.add(s)

    binders = "Entry|Toggle|Switch|ClientToggle|ClientLevel|ClientChoice|Key|Shortcut|HostToggle|HostNumber|HostChoice|HostOnly"
    host_row_binders = {"HostToggle", "HostNumber", "HostChoice"}
    var_sec_re = re.compile(r'\bSettingsSection\s+(\w+)\s*=\s*[\w.]+\.(?:Section|Settings)\(\s*"([^"]+)"\s*\)')
    inline_re = re.compile(
        r'\.(?:Section|Settings)\(\s*"([^"]+)"\s*\)\s*\.\s*(' + binders + r')\s*(?:<[^>]+>)?\s*\(([^;\n)]*)'
    )
    var_call_re = re.compile(
        r'\b(\w+)\s*\.\s*(' + binders + r')\s*(?:<[^>]+>)?\s*\(([^;\n)]*)'
    )
    direct_bind_re = re.compile(r'\.Bind\s*(?:<[^>]+>)?\s*\(\s*"([^"]+)"\s*,\s*"([^"]+)"\s*,')
    str_lit_re = re.compile(r'"([^"]+)"')

    def _extract_key(binder: str, arg_text: str) -> str | None:
        if binder in host_row_binders:
            parts = arg_text.split(",", 2)
            if len(parts) < 2:
                return None
            m = str_lit_re.search(parts[1])
            return m.group(1) if m else None
        m = str_lit_re.search(arg_text.split(",", 1)[0])
        return m.group(1) if m else None

    rows: list[dict[str, Any]] = []
    seen: set[tuple[str, str, str, int]] = set()
    for f in iter_src_files(root, "all"):
        raw = f.read_text("utf-8", errors="ignore")
        if not any(tok in raw for tok in (".Section(", ".Settings(", ".Bind(")):
            continue
        rel = relpath(root, f)
        owner = _owner_for_path(rel)
        clean = strip_comments(raw)
        sec_vars = [(m.start(), m.group(1), m.group(2)) for m in var_sec_re.finditer(clean)]

        def _add(sec: str, key: str, binder: str, pos: int) -> None:
            ln = clean.count("\n", 0, pos) + 1
            sig = (sec, key, rel, ln)
            if sig in seen:
                return
            seen.add(sig)
            snap_key = f"[{sec}] {key}"
            in_snap = snap_key in snapshot if snapshot else None
            hay = f"{sec} {key} {binder} {owner} {rel}".lower()
            if flt and flt not in hay:
                return
            rows.append(
                {
                    "section": sec,
                    "key": key,
                    "binder": binder,
                    "owner": owner,
                    "path": rel,
                    "line": ln,
                    "in_snapshot": in_snap,
                }
            )

        for m in inline_re.finditer(clean):
            key = _extract_key(m.group(2), m.group(3))
            if key:
                _add(m.group(1), key, m.group(2), m.start())

        if sec_vars:
            for m in var_call_re.finditer(clean):
                var = m.group(1)
                nearest = None
                for vpos, vname, vsec in sec_vars:
                    if vname == var and vpos < m.start():
                        nearest = vsec
                if nearest:
                    key = _extract_key(m.group(2), m.group(3))
                    if key:
                        _add(nearest, key, m.group(2), m.start())

        for m in direct_bind_re.finditer(clean):
            _add(m.group(1), m.group(2), "Bind", m.start())

    rows.sort(key=lambda r: (r["section"], r["key"], r["path"]))
    snap_note = f", snapshot={len(snapshot)} keys" if snapshot else ""
    lines = [f"config [query='{flt or '*'}']: {len(rows)} keys{snap_note}"]
    for r in rows[:80]:
        tag = " [SNAP]" if r["in_snapshot"] else (" [NEW]" if r["in_snapshot"] is False else "")
        lines.append(f"  [{r['section']}] {r['key']:<32} ({r['binder']})  {r['path']}:{r['line']}{tag}")
    if len(rows) > 80:
        lines.append(f"  ... ({len(rows) - 80} more; pass a narrower query)")
    emit({"count": len(rows), "snapshot_loaded": bool(snapshot), "items": rows}, "\n".join(lines), args.json)
    return 0


def cmd_impact(args: argparse.Namespace, root: Path) -> int:
    raw_paths: list[str] = []
    if args.paths:
        raw_paths = [p.replace("\\", "/") for p in args.paths]
    elif args.staged:
        proc = subprocess.run(["git", "diff", "--name-only", "--cached"], cwd=root, capture_output=True, text=True)
        raw_paths = [ln.strip().replace("\\", "/") for ln in proc.stdout.splitlines() if ln.strip()]
    else:
        proc = subprocess.run(["git", "status", "--porcelain"], cwd=root, capture_output=True, text=True)
        for ln in proc.stdout.splitlines():
            if len(ln) < 4:
                continue
            entry = ln[3:].strip()
            if " -> " in entry:
                entry = entry.split(" -> ", 1)[1].strip()
            raw_paths.append(entry.strip('"').replace("\\", "/"))

    targets = [p for p in dict.fromkeys(raw_paths) if p.startswith(("src/", "tests/"))]
    if not targets:
        text = "impact: no src/ or tests/ files in target set."
        emit({"files": [], "modules": [], "suites": [], "recommended_command": None}, text, args.json)
        return 0

    av_set = set(parse_csproj_compiles(root / "tests" / "AvionicsLib" / "AvionicsLib.csproj", root))
    ts_set = set(parse_csproj_compiles(root / "tests" / "BoscaliSummer.Tests" / "BoscaliSummer.Tests.csproj", root))
    suites_dir = root / "tests" / "BoscaliSummer.Tests" / "Suites"
    suite_texts: dict[str, str] = {}
    if suites_dir.is_dir():
        for sf in sorted(suites_dir.glob("*.cs")):
            suite_texts[sf.stem] = sf.read_text("utf-8", errors="ignore")

    modules: set[str] = set()
    matched_suites: set[str] = {"ArchitectureGuardTests"}
    unlinked_domain: list[str] = []
    file_rows: list[dict[str, Any]] = []
    stems: set[str] = set()
    game_dep_re = re.compile(r"\b(?:NuclearOption|Mirage|UnityEngine|HarmonyLib|BepInEx)\b")

    for rel in targets:
        if rel.startswith("src/"):
            owner = _owner_for_path(rel)
            modules.add(owner)
            if rel in av_set:
                modules.add("AvionicsLib")
            if rel.startswith("tests/"):
                tier = "Tests"
            else:
                flags = []
                if rel in av_set:
                    flags.append("AvionicsLib")
                if rel in ts_set:
                    flags.append("BoscaliSummer.Tests")
                tier = ", ".join(flags) if flags else "game-build only"
            stem = Path(rel).stem
            if len(stem) >= 4:
                stems.add(stem)
                for sname, stxt in suite_texts.items():
                    if stem in stxt:
                        matched_suites.add(sname)
            full = root / rel
            if (
                rel.startswith("src/Features/")
                and "/Domain/" in rel
                and rel.endswith(".cs")
                and rel not in ts_set
                and full.is_file()
            ):
                clean = _COMMENTS_ONLY_RE.sub("", full.read_text("utf-8", errors="ignore"))
                if not game_dep_re.search(clean):
                    sub = rel[len("src/") :]
                    unlinked_domain.append(f'<Compile Include="$(RepoSrc)/{sub}" Link="{sub}" />')
        else:
            tier = "Tests"
            owner = "Tests"
            if rel.startswith("tests/BoscaliSummer.Tests/Suites/") and rel.endswith(".cs"):
                matched_suites.add(Path(rel).stem)
            elif rel.startswith("tests/AvionicsLib/"):
                modules.add("AvionicsLib")
        file_rows.append({"path": rel, "owner": owner, "tier": tier})

    simhooks_hits: list[str] = []
    nomodkit = find_nomodkit(root)
    if nomodkit and stems:
        kit_mod = nomodkit / "mods" / "boscalisummer"
        scan_roots = [
            kit_mod / "BoscaliSummer.SimHooks",
            kit_mod / "tests" / "BoscaliSummer.PatchProbe",
            *kit_mod.glob("aircraft/*/hooks"),
            *kit_mod.glob("vehicles/*/hooks"),
        ]
        stem_re = re.compile(r"\b(?:" + "|".join(re.escape(s) for s in sorted(stems)) + r")\b")
        for sroot in scan_roots:
            if not sroot.exists():
                continue
            for cf in sorted(sroot.rglob("*.cs")):
                if stem_re.search(cf.read_text("utf-8", errors="ignore")):
                    simhooks_hits.append(cf.relative_to(nomodkit).as_posix())

    ordered_suites = sorted(matched_suites)
    filter_args = " ".join(f"--filter {s}" for s in ordered_suites[:8])
    rec_cmd = (
        f"dotnet run --project tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj -c Release --no-restore -- --quiet {filter_args}"
    )

    lines = [
        f"impact: {len(file_rows)} file(s), modules={', '.join(sorted(modules)) or 'Tests'}, {len(ordered_suites)} matching suite(s)"
    ]
    for r in file_rows[:25]:
        lines.append(f"  [{r['tier']}]  {r['path']}")
    if len(file_rows) > 25:
        lines.append(f"  ... ({len(file_rows) - 25} more)")
    lines.append(f"  suites: {', '.join(ordered_suites[:12])}" + (f" (+{len(ordered_suites) - 12} more)" if len(ordered_suites) > 12 else ""))
    if simhooks_hits:
        lines.append(f"  nomodkit SimHooks refs ({len(simhooks_hits)}): {', '.join(simhooks_hits[:6])}")
    if unlinked_domain:
        lines.append("  WARNING unlinked pure Domain/ file(s) not in BoscaliSummer.Tests.csproj:")
        for xml in unlinked_domain[:5]:
            lines.append(f"    {xml}")
    lines.append(f"  run: {rec_cmd}")
    emit(
        {
            "files": file_rows,
            "modules": sorted(modules),
            "suites": ordered_suites,
            "simhooks_refs": simhooks_hits[:20],
            "unlinked_domain": unlinked_domain,
            "recommended_command": rec_cmd,
        },
        "\n".join(lines),
        args.json,
    )
    return 0


def _refs_bucket(rel: str) -> str:
    if rel.startswith("src/Core/"):
        return "src/Core"
    if rel.startswith("src/Features/"):
        parts = rel.split("/")
        return f"src/Features/{parts[2]}" if len(parts) >= 3 else "src/Features"
    if rel.startswith("src/"):
        return "src"
    if rel.startswith("tests/"):
        return "tests"
    if rel.startswith("nomodkit/SimHooks"):
        return "nomodkit/SimHooks"
    return "nomodkit/tests"


def cmd_refs(args: argparse.Namespace, root: Path) -> int:
    sym = args.symbol
    sym_re = re.compile(r"\b" + re.escape(sym) + r"\b")
    grouped: dict[str, list[dict[str, Any]]] = defaultdict(list)

    def scan_file(path: Path, display_rel: str, is_cs: bool = True) -> None:
        raw = path.read_text("utf-8", errors="ignore")
        if sym not in raw:
            return
        scanned = strip_comments(raw) if is_cs else raw
        raw_lines = raw.splitlines()
        for idx, line in enumerate(scanned.splitlines(), 1):
            if sym_re.search(line):
                snippet = (raw_lines[idx - 1] if idx - 1 < len(raw_lines) else line).strip()[:120]
                grouped[_refs_bucket(display_rel)].append({"path": display_rel, "line": idx, "text": snippet})

    for f in iter_src_files(root, args.area):
        scan_file(f, relpath(root, f), is_cs=True)

    tests_dir = root / "tests" / "BoscaliSummer.Tests"
    if tests_dir.is_dir():
        for f in sorted(tests_dir.rglob("*.cs")):
            fp = f.as_posix()
            if "/obj/" in fp or "/bin/" in fp:
                continue
            scan_file(f, relpath(root, f), is_cs=True)

    nomodkit = None if args.no_nomodkit else find_nomodkit(root)
    if nomodkit:
        kit_mod = nomodkit / "mods" / "boscalisummer"
        hook_roots = [
            (kit_mod / "BoscaliSummer.SimHooks", "nomodkit/SimHooks", (".cs",)),
            *[(p, f"nomodkit/SimHooks/{p.parent.name}", (".cs",)) for p in sorted(kit_mod.glob("aircraft/*/hooks"))],
            *[(p, f"nomodkit/SimHooks/{p.parent.name}", (".cs",)) for p in sorted(kit_mod.glob("vehicles/*/hooks"))],
            (kit_mod / "tests", "nomodkit/tests", (".cs", ".json", ".csproj")),
        ]
        for hroot, prefix, exts in hook_roots:
            if not hroot.exists():
                continue
            for f in sorted(hroot.rglob("*")):
                if not f.is_file() or f.suffix.lower() not in exts:
                    continue
                fp = f.as_posix()
                if "/obj/" in fp or "/bin/" in fp:
                    continue
                rel = f"{prefix}/{f.relative_to(hroot).as_posix()}"
                scan_file(f, rel, is_cs=(f.suffix.lower() == ".cs"))

    total = sum(len(v) for v in grouped.values())
    bucket_order = sorted(grouped.keys())
    shown = 0
    lines = [
        f"refs '{sym}' [area={args.area}, nomodkit={'off' if args.no_nomodkit else ('on' if nomodkit else 'missing')}]: "
        f"{total} match(es) across {len(bucket_order)} bucket(s)"
    ]
    out_buckets: dict[str, list[dict[str, Any]]] = {}
    for bucket in bucket_order:
        items = grouped[bucket]
        out_buckets[bucket] = items
        if shown >= args.limit:
            lines.append(f"  [{bucket}] ({len(items)} matches omitted by --limit)")
            continue
        lines.append(f"  [{bucket}] ({len(items)})")
        bucket_shown = 0
        for it in items:
            if shown >= args.limit:
                lines.append(f"    ... ({len(items) - bucket_shown} more)")
                break
            lines.append(f"    {it['path']}:{it['line']}  {it['text']}")
            shown += 1
            bucket_shown += 1

    emit({"symbol": sym, "total": total, "buckets": out_buckets}, "\n".join(lines), args.json)
    return 0


def _extract_module_prop(text: str, prop: str) -> str:
    m = re.search(rf'\bpublic\s+override\s+string\s+{prop}\s*=>\s*"([^"]*)"', text)
    return m.group(1) if m else ""


def _extract_module_bool(text: str, prop: str) -> bool:
    return bool(re.search(rf"\bpublic\s+override\s+bool\s+{prop}\s*=>\s*true\b", text))


def _extract_patch_info(text: str) -> tuple[int, list[str]]:
    m = re.search(
        r"\bPatchTypes\s*=>\s*(?:\[([^\]]*)\]|new\s*\[\s*\]\s*\{([^}]*)\}|new\s+Type\s*\[\s*\]\s*\{([^}]*)\}|(\w+))",
        text,
        re.DOTALL,
    )
    if not m:
        return 0, []
    body = next((g for g in m.groups()[:3] if g is not None), None)
    if body is not None:
        direct = len(re.findall(r"\btypeof\s*\(", body))
        spreads = re.findall(r"\.\.\s*([\w.]+)", body)
        return direct, spreads
    arr_name = m.group(4)
    if arr_name:
        am = re.search(rf"\b{re.escape(arr_name)}\s*=\s*(?:\[([^\]]*)\]|{{([^}}]*)}})", text, re.DOTALL)
        if am:
            ab = am.group(1) or am.group(2) or ""
            return len(re.findall(r"\btypeof\s*\(", ab)), re.findall(r"\.\.\s*([\w.]+)", ab)
    return 0, []


def _extract_patch_count(text: str) -> int:
    count, _ = _extract_patch_info(text)
    return count


def cmd_modules(args: argparse.Namespace, root: Path) -> int:
    src = root / "src"
    state_dir = src / "Core" / "State"
    hub_names = (
        sorted(
            f.stem
            for f in state_dir.glob("*.cs")
            if f.stem not in ("CoreStateRegistry", "StateHub") and f.stem.endswith("State")
        )
        if state_dir.is_dir()
        else []
    )
    hub_re = re.compile(r"\b(" + "|".join(re.escape(h) for h in hub_names) + r")\b") if hub_names else None

    features_root = src / "Features"
    feat_hubs: dict[str, set[str]] = defaultdict(set)
    feat_net: dict[str, int] = defaultdict(int)
    feat_ui: dict[str, list[str]] = defaultdict(list)
    layers = ("Domain", "Runtime", "Presentation", "Patches", "Visuals")
    ui_re = re.compile(r"\bAdd(MfdPage|MiscTab|RadialPage|HangarPage)\s*\(")

    rows: list[dict[str, Any]] = []
    for feat_dir in sorted(d for d in features_root.iterdir() if d.is_dir()):
        name = feat_dir.name
        mod_file = feat_dir / f"{name}Module.cs"
        mod_raw = mod_file.read_text("utf-8", errors="ignore") if mod_file.is_file() else ""
        mod_clean = strip_comments(mod_raw)
        layer_counts = {ly: len(list((feat_dir / ly).glob("*.cs"))) if (feat_dir / ly).is_dir() else 0 for ly in layers}
        total_files = len(list(feat_dir.rglob("*.cs")))
        patch_count = 0
        units: list[dict[str, Any]] = []
        bound_ports: list[str] = []
        for cf in sorted(feat_dir.rglob("*.cs")):
            raw_cf = cf.read_text("utf-8", errors="ignore")
            txt = strip_comments_and_strings(raw_cf)
            if hub_re:
                for hm in hub_re.findall(txt):
                    feat_hubs[name].add(hm)
            feat_net[name] += len(NET_ADD_RE.findall(txt)) + len(NET_HOST_RE.findall(txt)) + len(NET_BCAST_RE.findall(txt))
            for um in ui_re.findall(txt):
                feat_ui[name].append(um)
            if "[HarmonyPatch" in raw_cf:
                patch_count += len(_extract_patch_classes(strip_comments(raw_cf)))
            if "BindPort" in raw_cf:
                for _, bhub, bslot in BIND_PORT_CALL_RE.findall(strip_comments(raw_cf)):
                    bound_ports.append(f"{bhub}.{bslot}")
            if "ExtensionUnit" in raw_cf:
                cf_clean = strip_comments(raw_cf)
                um_cls = UNIT_CLASS_RE.search(cf_clean)
                if um_cls:
                    p_direct, p_spreads = _extract_patch_info(cf_clean)
                    units.append({
                        "class": um_cls.group(1),
                        "unit_id": _extract_module_prop(cf_clean, "UnitId") or um_cls.group(1),
                        "client_only": _extract_module_bool(cf_clean, "ClientOnly"),
                        "patches": p_direct,
                        "spreads": p_spreads,
                        "path": relpath(root, cf),
                    })

        mod_id = _extract_module_prop(mod_clean, "Id") or name.lower()
        battlefield = _extract_module_bool(mod_clean, "AffectsBattlefield")
        client_only = _extract_module_bool(mod_clean, "ClientOnly")
        scope = "Battlefield" if battlefield else ("ClientOnly" if client_only else "Client")
        unit_patch_sum = sum(u["patches"] for u in units)
        rows.append({
            "name": name,
            "id": mod_id,
            "display_name": _extract_module_prop(mod_clean, "DisplayName") or name,
            "summary": _extract_module_prop(mod_clean, "Summary"),
            "description": _extract_module_prop(mod_clean, "Description"),
            "namespace": _ns_for_feature(name),
            "scope": scope,
            "affects_battlefield": battlefield,
            "client_only": client_only,
            "files": total_files,
            "layers": layer_counts,
            "units": units,
            "unit_count": len(units),
            "bound_ports": sorted(set(bound_ports)),
            "patches": patch_count or unit_patch_sum or _extract_patch_count(mod_clean),
            "net_regs": feat_net[name],
            "ui_regs": len(feat_ui[name]),
            "ui_kinds": sorted(set(feat_ui[name])),
            "hubs": sorted(feat_hubs[name]),
        })

    hub_to_feats: dict[str, list[str]] = defaultdict(list)
    for r in rows:
        for h in r["hubs"]:
            hub_to_feats[h].append(r["name"])
    for r in rows:
        peers: set[str] = set()
        shared: dict[str, list[str]] = {}
        for h in r["hubs"]:
            others = [p for p in hub_to_feats[h] if p != r["name"]]
            if others:
                peers.update(others)
                shared[h] = others
        r["synergy_peers"] = sorted(peers)
        r["shared_hubs"] = shared

    core_fx_file = src / "Core" / "Effects" / "CoreEffectsModules.cs"
    core_rows: list[dict[str, Any]] = []
    if core_fx_file.is_file():
        cfx_txt = strip_comments(core_fx_file.read_text("utf-8", errors="ignore"))
        for m in re.finditer(
            r"class\s+(\w+CoreModule)\s*:\s*BoscaliExtension\s*\{([\s\S]*?)(?=\n    private sealed class |\Z)",
            cfx_txt,
        ):
            cname, body = m.group(1), m.group(2)
            cid = _extract_module_prop(body, "Id") or cname
            bf = _extract_module_bool(body, "AffectsBattlefield")
            co = _extract_module_bool(body, "ClientOnly")
            core_rows.append({
                "name": cname,
                "id": cid,
                "display_name": _extract_module_prop(body, "DisplayName") or cname,
                "summary": _extract_module_prop(body, "Summary"),
                "scope": "Core/Battlefield" if bf else ("Core/ClientOnly" if co else "Core"),
                "patches": _extract_patch_count(body),
            })

    filt = (args.module or "").strip().lower()
    if filt:
        match = next((r for r in rows if r["name"].lower() == filt or r["id"].lower() == filt), None)
        if not match:
            cmatch = next((r for r in core_rows if r["name"].lower() == filt or r["id"].lower() == filt), None)
            if cmatch:
                text = (
                    f"{cmatch['name']} (id={cmatch['id']}, scope={cmatch['scope']}, patches={cmatch['patches']})\n"
                    f"  summary: {cmatch['summary']}"
                )
                emit(cmatch, text, args.json)
                return 0
            raise SystemExit(f"error: unknown module '{args.module}' (try: {', '.join(r['name'] for r in rows)})")
        lc = match["layers"]
        lines = [
            f"{match['name']}  (id={match['id']}, ns={match['namespace']}, scope={match['scope']})",
            f"  summary:     {match['summary']}",
            f"  description: {match['description']}",
            f"  files:       {match['files']}  (Domain={lc['Domain']}, Runtime={lc['Runtime']}, Presentation={lc['Presentation']}, Patches={lc['Patches']}, Visuals={lc['Visuals']})",
            f"  surfaces:    units={match['unit_count']}, patches={match['patches']}, ports={len(match['bound_ports'])}, net_regs={match['net_regs']}, ui_regs={match['ui_regs']} ({', '.join(match['ui_kinds']) or 'none'})",
            f"  synergies:   {', '.join(match['synergy_peers']) or 'none'} (via Core/State hubs)",
        ]
        if match["units"]:
            lines.append("  units:")
            for u in match["units"]:
                sp = f" + {', '.join(u['spreads'])}" if u["spreads"] else ""
                co = " [ClientOnly]" if u["client_only"] else ""
                lines.append(f"    {u['class']:<28} id={u['unit_id']:<22} patches={u['patches']}{sp}{co}")
        if match["bound_ports"]:
            lines.append(f"  bound_ports: {', '.join(match['bound_ports'])}")
        if match["shared_hubs"]:
            lines.append("  shared hubs:")
            for h, peers in sorted(match["shared_hubs"].items()):
                lines.append(f"    {h}: {', '.join(peers)}")
        emit(match, "\n".join(lines), args.json)
        return 0

    total_units = sum(r["unit_count"] for r in rows)
    total_ports = sum(len(r["bound_ports"]) for r in rows)
    lines = [
        f"Boscali Summer extensions ({len(rows)} feature modules, {total_units} ExtensionUnits, {total_ports} BindPorts + {len(core_rows)} CoreEffectsModules, 0 inter-extension dependencies)"
    ]
    lines.append(
        f"  {'Module':<12} {'Id':<12} {'Scope':<12} {'Files':>5}  {'D/R/P/Pa/V':<17} {'Unt':>3} {'Prt':>3} {'Ptch':>4} {'Net':>3} {'UI':>2}  Synergy Hubs"
    )
    for r in rows:
        lc = r["layers"]
        lstr = f"{lc['Domain']}/{lc['Runtime']}/{lc['Presentation']}/{lc['Patches']}/{lc['Visuals']}"
        u_str = str(r["unit_count"]) if r["unit_count"] else "-"
        p_str = str(len(r["bound_ports"])) if r["bound_ports"] else "-"
        lines.append(
            f"  {r['name']:<12} {r['id']:<12} {r['scope']:<12} {r['files']:>5}  {lstr:<17} "
            f"{u_str:>3} {p_str:>3} {r['patches']:>4} {r['net_regs']:>3} {r['ui_regs']:>2}  {len(r['shared_hubs'])} shared ({len(r['synergy_peers'])} peers)"
        )
    if core_rows:
        lines.append("  CoreEffectsModules:")
        for cr in core_rows:
            lines.append(f"    {cr['name']:<26} id={cr['id']:<22} {cr['scope']:<16} patches={cr['patches']}")
    emit({"features": rows, "core_effects": core_rows}, "\n".join(lines), args.json)
    return 0


def cmd_scaffold(args: argparse.Namespace, root: Path) -> int:
    kind = args.kind.lower()
    name = args.name
    feat = args.feature or "Wing"
    ns = _ns_for_feature(feat)
    sub = feat.lower()
    unit_cls = name if name.endswith("Unit") else f"{name}Unit"
    unit_stem = unit_cls[:-4] or name
    unit_id = re.sub(r"(?<!^)(?=[A-Z])", "-", unit_stem).lower()
    port_stem = name
    if len(port_stem) > 1 and port_stem[0] == "I" and port_stem[1].isupper():
        port_stem = port_stem[1:]
    if port_stem.endswith("Port") and len(port_stem) > 4:
        port_stem = port_stem[:-4]
    port_iface = f"I{port_stem}Port"
    port_slot = f"{port_stem}Slot"
    templates = {
        "unit": f"""using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Settings;
using BoscaliSummer.Core.State;

namespace {ns}.Runtime;

// Instantiate inside {feat}Module.CreateUnits(): new {unit_cls}(),
internal sealed class {unit_cls} : ExtensionUnit
{{
    public override string UnitId => "{unit_id}";

    public override Type[] PatchTypes =>
    [
        // typeof(MyPatch),
    ];

    protected override void ConfigureSettings(SettingsRegistry settings)
    {{
        // Use literal settings.Section("...").Entry("...", ...) for ConfigKeyTripwireTests.
    }}

    protected override bool IsEnabled(SettingsRegistry settings) => true;

    public override void Install(ModuleContext ctx)
    {{
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        // var service = ctx.AddRunner(new MyRunner(), TickMask.Frame, NetRole.Any, resetOrder: 50);
        // ctx.BindPort<IMyPort>(MyState.MySlot, service);
    }}
}}
""",
        "port": f"""namespace BoscaliSummer.Core.State;

// Declare on the owning hub (e.g. <Hub>State.cs):
//   internal static readonly StateSlot<{port_iface}> {port_slot} = new StateSlot<{port_iface}>("<Hub>.{port_stem}");
// Bind in feature Install(ModuleContext ctx):
//   ctx.BindPort(<Hub>State.{port_slot}, provider);
// Keep netstandard2.1 + zero BoscaliSummer.Features.* references.
internal interface {port_iface}
{{
    bool Available {{ get; }}
}}
""",
        "extension": f"""using System;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Settings;

namespace BoscaliSummer.Features.{name};

// Flat canonical layout:
//   src/Features/{name}/{{AGENTS.md,{name}Module.cs,Domain/,Runtime/,Presentation/,Patches/,Visuals/}}
// Register in src/FeatureRegistry.cs; zero Dependencies overrides; share synergies via Core/State/*.
internal sealed class {name}Module : BoscaliExtension
{{
    private static readonly Type[] Patches =
    {{
        // typeof(MyPatch),
    }};

    public override string Id => "{name.lower()}";
    public override string DisplayName => "{name}";
    public override string Summary => "Short 4-6 word summary";
    public override string Description => "One-sentence description shown in MissionPrompt.";
    public override bool AffectsBattlefield => false;
    public override Type[] PatchTypes => Patches;

    protected override void ConfigureSettings(SettingsRegistry settings)
    {{
        // Use literal settings.Section("...").Entry("...", ...) for ConfigKeyTripwireTests.
    }}

    public override void Install(ModuleContext ctx)
    {{
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        EnsureSettings(ctx.Registry);
        // Bind state, runners, net messages, and UI via ctx.* so Rollback() cleans up automatically.
    }}
}}
""",
        "patch": f"""using System;
using System.Reflection;
using HarmonyLib;

namespace {ns}.Patches;

[HarmonyPatch]
internal static class {name}
{{
    private static bool Prepare() => TargetMethod() != null;

    private static MethodBase TargetMethod() => null; // TODO: return GameRefs.<Group>.<Member>

    private static void Postfix()
    {{
        try
        {{
            // TODO: patch logic (use == null / != null on UnityEngine.Object, ShaderIds.*, *NonAlloc)
        }}
        catch (Exception ex)
        {{
            PatchGuard.Report("{name}", ex);
        }}
    }}
}}
// Reminder: add typeof({name}) to {feat}Module.PatchTypes!
""",
        "runner": f"""using BoscaliSummer.Core.Lifecycle;

namespace {ns}.Runtime;

// Register in {feat}Module.Install: ctx.AddRunner(new {name}(), TickMask.Frame, NetRole.Server, "{sub}", resetOrder: 50);
internal sealed class {name} : ITickRunner, ISceneService
{{
    public void Tick(float deltaTime)
    {{
        // Zero-alloc tick body driven by CoreLoop.
    }}

    public void ResetForScene()
    {{
        // Clear per-mission state here.
    }}
}}
""",
        "net-msg": f"""using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;

namespace {ns}.Runtime;

public struct {name}Message
{{
    public byte Protocol;
    public byte Action;
}}

internal static class {name}Net
{{
    public const byte ProtocolVersion = 1;
    private static readonly SenderThrottle Throttle = new SenderThrottle(64);

    // Keeps literal ctx.AddNetMessage<{name}Message> for nomodkit NetworkWireTripwireTests!
    public static void Register(ModuleContext ctx)
    {{
        ctx.BindPeerDisconnect(peer => Throttle.Remove(NetChannels.PeerKey(peer)));
        var onServer = NetChannels.HostCommandHandler<{name}Message>(
            ctx,
            0.25f,
            (player, msg) =>
            {{
                if (msg.Protocol != ProtocolVersion) return;
                // TODO: host-authoritative mutation
            }},
            subsystem: "{sub}");
        var onClient = NetChannels.ServerBroadcastHandler<{name}Message>(
            "{name}Net",
            msg =>
            {{
                if (msg.Protocol != ProtocolVersion) return;
                // TODO: apply replicated state on client
            }},
            subsystem: "{sub}");
        ctx.AddNetMessage<{name}Message>(Write, Read, onServer, onClient);
    }}

    private static void Write(NetworkWriter w, {name}Message m)
    {{
        w.WriteByte(m.Protocol);
        w.WriteByte(m.Action);
    }}

    private static {name}Message Read(NetworkReader r) => new {name}Message
    {{
        Protocol = r.ReadByte(),
        Action = r.ReadByte(),
    }};
}}
""",
        "aircraft-net": f"""using System.Collections.Generic;
using Mirage.Serialization;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;

namespace {ns}.Runtime;

public struct {name}Intent {{ public byte Protocol, Action, Value; }}
public struct {name}State {{ public byte Protocol; public uint AircraftId; public byte Value; }}

// Keeps literal ctx.AddNetMessage<{name}Intent/State> for nomodkit NetworkWireTripwireTests!
internal static class {name}Net
{{
    public const byte ProtocolVersion = 1;
    internal static readonly List<Aircraft> Active = new List<Aircraft>();
    private static readonly AircraftSystemNet<Aircraft, {name}Intent, {name}State> Channel =
        new AircraftSystemNet<Aircraft, {name}Intent, {name}State>(
            subsystem: "{sub}",
            protocolVersion: ProtocolVersion,
            activeList: Active,
            ownerOf: ac => ac,
            isValidAircraft: ac => ac != null && !ac.disabled,
            actionInterval: (_, _) => 0.1f,
            packIntent: (p, a, v) => new {name}Intent {{ Protocol = p, Action = a, Value = v }},
            unpackIntent: (m, out byte p, out byte a, out byte v) => {{ p = m.Protocol; a = m.Action; v = m.Value; }},
            buildState: (ac, out {name}State s) => {{ s = new {name}State {{ Protocol = ProtocolVersion, AircraftId = ac.persistentID.Id }}; return true; }},
            unpackStateHeader: (m, out byte p, out uint id) => {{ p = m.Protocol; id = m.AircraftId; }},
            applyServerIntent: (ac, action, value) => {{ /* TODO */ }},
            applyClientState: (ac, msg) => {{ /* TODO */ }});

    public static void Register(ModuleContext ctx)
    {{
        Channel.BindLifecycle(ctx);
        ctx.AddNetMessage<{name}Intent>(
            (w, m) => AircraftSystemNet.WriteByteIntent(w, m.Protocol, m.Action, m.Value),
            r => AircraftSystemNet.ReadByteIntent(r, ProtocolVersion, p => new {name}Intent {{ Protocol = p }}, (p, a, v) => new {name}Intent {{ Protocol = p, Action = a, Value = v }}),
            onServer: Channel.ReceiveIntent);
        ctx.AddNetMessage<{name}State>(
            (w, m) => {{ w.WriteByte(m.Protocol); w.WriteUInt32(m.AircraftId); w.WriteByte(m.Value); }},
            r => new {name}State {{ Protocol = r.ReadByte(), AircraftId = r.ReadUInt32(), Value = r.ReadByte() }},
            onClient: Channel.ReceiveState);
    }}
}}
""",
        "map-layer": f"""using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace {ns}.Presentation;

// Register in {feat}Module.Install (if !Application.isBatchMode): ctx.AddSceneService<{name}>(75);
internal sealed class {name} : TacticalMapLayerBase, ISceneService
{{
    protected override string LayerObjectName => "Boscali {name}";
    protected override int VectorCapacity => 512;
    protected override bool AllowInReliefProjection => true;
    protected override float AnimatedRedrawIntervalSeconds => 0.1f;

    protected override bool ShouldDisplay => true; // TODO: gate on active data
    protected override int DataRevision => 0;

    protected override void Populate(in TacticalMapViewport viewport, AvQuadBuffer buf)
    {{
        // viewport.DrawWorldRing(buf, worldX, worldZ, radiusM, 1.5f, new Rgba(255, 200, 90, 220), 32);
        // AddCallout(viewport, worldX, worldZ, "LABEL", new Rgba(255, 200, 90, 255));
    }}
}}
""",
        "mfd-page": f"""using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace {ns}.Presentation;

// Register in {feat}Module.Install (if !Application.isBatchMode): ctx.AddMfdPage(new {name}());
internal sealed class {name} : MfdPage
{{
    public {name}()
        : base(MfdSlots.Rad, "{name.upper()}", "Boscali.{name}", false, MfdMount.Wrap,
            (AvIcon.Radio, "PRIMARY"))
    {{
        Rail = new MfdRailInfo("{name.upper()}", AvIcon.Radio, MfdRailGroup.System, 2);
    }}

    protected override void Compose(AvConsole console)
    {{
        AvFlow page = console.Page(0);
        var card = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STATUS"));
        var row = card.Flow.Add(new AvRow(card.Flow.Content, OnSelect));
        AvTip.Set(row.Rect, "Describe what clicking this row does.");
        console.Footer.Set("Ready.");
    }}

    private void OnSelect() {{ }}
}}
""",
        "state-hub": f"""using System;

namespace BoscaliSummer.Core.State;

// Register in CoreStateRegistry.cs: StateHub.Register(nameof({name}State), {name}State.ResetForScene, {name}State.ClearBindings);
internal static class {name}State
{{
    private static Func<int> readCount;

    public static void Bind(Func<int> countReader) => readCount = countReader;

    public static int ReadCount() => readCount != null ? readCount() : 0;

    public static void ResetForScene() {{ }}

    public static void ClearBindings()
    {{
        readCount = null;
    }}
}}
""",
        "domain-test": f"""namespace BoscaliSummer.Tests.Suites;

// 1. Add <Compile Include="$(RepoSrc)/Features/{feat}/Domain/<File>.cs" Link="Features/{feat}/Domain/<File>.cs" /> to tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj
// 2. Call Suites.{name}Tests.Run(); inside tests/BoscaliSummer.Tests/Program.cs
internal static class {name}Tests
{{
    public static void Run()
    {{
        TestRunner.BeginSuite("{name}");
        TestRunner.Run("placeholder invariant", () =>
        {{
            TestRunner.Assert(true, "replace with real assertion");
        }});
    }}
}}
""",
    }
    if kind not in templates:
        raise SystemExit(f"error: unknown scaffold kind '{kind}' (expected: {', '.join(sorted(templates))})")
    print(templates[kind], end="")
    return 0


def _count_lines(path: Path) -> int:
    return len(path.read_text("utf-8", errors="ignore").splitlines())


def _file_size_budget(rel: str) -> tuple[int, str] | None:
    if rel == "src/Core/BoscaliMod.cs":
        return 400, "BoscaliMod.cs"
    if rel == "src/Core/Game/GameRefs.cs":
        return 900, "GameRefs.cs"
    if rel.startswith("src/Core/Game/GameRefs.") and rel.endswith(".cs"):
        return 700, "GameRefs.*.cs"
    if rel.startswith("src/Core/Ui/MfdStrings") and rel.endswith(".cs"):
        return 900, "MfdStrings*.cs"
    if re.fullmatch(r"src/Features/[^/]+/[^/]+Module\.cs", rel):
        return 140, "*Module.cs"
    return None


def _find_domain_higher_leaks(root: Path, subset: set[str] | None = None) -> list[dict[str, Any]]:
    feat_root = root / "src" / "Features"
    if not feat_root.is_dir():
        return []
    leaks: list[dict[str, Any]] = []
    for feat_dir in sorted(d for d in feat_root.iterdir() if d.is_dir()):
        dom_dir = feat_dir / "Domain"
        if not dom_dir.is_dir():
            continue
        base_ns = _ns_for_feature(feat_dir.name)
        leak_re = re.compile(
            rf"\b{re.escape(base_ns)}\.(?:{'|'.join(HIGHER_LAYERS)})\b"
        )
        for cf in sorted(dom_dir.glob("*.cs")):
            rel = relpath(root, cf)
            if subset is not None and rel not in subset:
                continue
            clean = strip_comments_and_strings(cf.read_text("utf-8", errors="ignore"))
            for m in leak_re.finditer(clean):
                ln = clean.count("\n", 0, m.start()) + 1
                leaks.append({"path": rel, "line": ln, "ref": m.group(0)})
    return leaks


def _find_wide_binds(root: Path) -> list[dict[str, Any]]:
    state_dir = root / "src" / "Core" / "State"
    if not state_dir.is_dir():
        return []
    wide: list[dict[str, Any]] = []
    for cf in sorted(state_dir.glob("*.cs")):
        if cf.stem.startswith(WIDE_BIND_EXEMPT_PREFIXES):
            continue
        clean = strip_comments_and_strings(cf.read_text("utf-8", errors="ignore"))
        for m in WIDE_BIND_RE.finditer(clean):
            cnt = len(DELEGATE_PARAM_RE.findall(m.group(2)))
            if cnt > 4:
                ln = clean.count("\n", 0, m.start()) + 1
                wide.append({
                    "path": relpath(root, cf),
                    "line": ln,
                    "method": m.group(1),
                    "delegate_params": cnt,
                })
    return wide


def _collect_units_and_orphans(root: Path) -> tuple[dict[str, list[str]], list[str]]:
    by_feat: dict[str, list[str]] = defaultdict(list)
    orphans: list[str] = []
    mod_txts: dict[str, str] = {}
    for mf in (root / "src" / "Features").glob("*/*Module.cs"):
        mod_txts[mf.parent.name] = strip_comments_and_strings(mf.read_text("utf-8", errors="ignore"))
    for uf in _discover_unit_files(root):
        rel = relpath(root, uf)
        clean = strip_comments_and_strings(uf.read_text("utf-8", errors="ignore"))
        m = UNIT_CLASS_RE.search(clean)
        if not m:
            continue
        cls_name = m.group(1)
        if rel.startswith("src/Features/"):
            feat = rel.split("/")[2]
            by_feat[feat].append(cls_name)
            mt = mod_txts.get(feat, "")
            if not re.search(rf"\bnew\s+{re.escape(cls_name)}\b", mt):
                orphans.append(f"{rel} ({cls_name})")
        else:
            by_feat["Core"].append(cls_name)
    return dict(sorted(by_feat.items())), orphans


def _compute_slot_coverage(
    state_texts: dict[str, str], src_texts: dict[str, str]
) -> tuple[list[tuple[str, str]], int, list[str]]:
    declared: list[tuple[str, str]] = []
    for fname, raw in sorted(state_texts.items()):
        hub = Path(fname).stem.split(".", 1)[0]
        clean = strip_comments(raw)
        for sm in STATE_SLOT_RE.finditer(clean):
            declared.append((hub, sm.group(2)))
    bound_pairs: set[tuple[str, str]] = set()
    call_sites = 0
    for raw in src_texts.values():
        if "BindPort" not in raw:
            continue
        clean = strip_comments(raw)
        for bm in BIND_PORT_CALL_RE.finditer(clean):
            call_sites += 1
            bound_pairs.add((bm.group(2), bm.group(3)))
    bypassed = sorted(f"{hub}.{slot}" for hub, slot in declared if (hub, slot) not in bound_pairs)
    return declared, call_sites, bypassed


def cmd_health(args: argparse.Namespace, root: Path) -> int:
    breaches: list[str] = []
    mod_rows: list[dict[str, Any]] = []
    for mf in sorted((root / "src" / "Features").glob("*/*Module.cs")):
        loc = _count_lines(mf)
        ok = loc <= 140
        mod_rows.append({"module": mf.parent.name, "path": relpath(root, mf), "loc": loc, "budget": 140, "ok": ok})
        if not ok:
            breaches.append(f"{relpath(root, mf)}: {loc} LOC > 140")

    core_budgets: list[dict[str, Any]] = []
    for p in [
        root / "src/Core/BoscaliMod.cs",
        *sorted((root / "src/Core/Game").glob("GameRefs*.cs")),
        *sorted((root / "src/Core/Ui").glob("MfdStrings*.cs")),
    ]:
        if not p.is_file():
            continue
        rel = relpath(root, p)
        spec = _file_size_budget(rel)
        if not spec:
            continue
        budget, _ = spec
        loc = _count_lines(p)
        ok = loc <= budget
        core_budgets.append({"path": rel, "loc": loc, "budget": budget, "ok": ok})
        if not ok:
            breaches.append(f"{rel}: {loc} LOC > {budget}")
        if rel == "src/Core/Game/GameRefs.cs" and "ValidateStartup(" not in p.read_text("utf-8", errors="ignore"):
            breaches.append("src/Core/Game/GameRefs.cs missing ValidateStartup()")

    units_by_feat, orphan_units = _collect_units_and_orphans(root)
    total_units = sum(len(v) for v in units_by_feat.values())
    if orphan_units:
        breaches.append(f"uninstantiated ExtensionUnit(s): {', '.join(orphan_units)}")

    state_texts: dict[str, str] = {}
    for sf in sorted((root / "src/Core/State").glob("*.cs")):
        if sf.name in ("CoreStateRegistry.cs", "StateHub.cs"):
            continue
        state_texts[sf.name] = sf.read_text("utf-8", errors="ignore")

    src_texts: dict[str, str] = {}
    debug_tags: list[str] = []
    for cf in sorted((root / "src").rglob("*.cs")):
        raw = cf.read_text("utf-8", errors="ignore")
        rel = relpath(root, cf)
        src_texts[rel] = raw
        if "[DEBUG-" in raw:
            for ln_no, ln in enumerate(raw.splitlines(), 1):
                if DEBUG_TAG_RE.search(ln):
                    debug_tags.append(f"{rel}:{ln_no}")
    if debug_tags:
        breaches.append(f"[DEBUG- tag(s): {', '.join(debug_tags[:5])}")

    declared_slots, bind_port_calls, bypassed_slots = _compute_slot_coverage(state_texts, src_texts)
    state_slots = len(declared_slots)
    bound_state_slots = state_slots - len(bypassed_slots)
    if bypassed_slots:
        breaches.append(
            f"bypassed StateSlot(s) without BindPort/BindPortLease ({len(bypassed_slots)}): {', '.join(bypassed_slots[:10])}"
        )

    leaks = _find_domain_higher_leaks(root)
    if leaks:
        breaches.append(f"Domain->Higher leak(s): {len(leaks)}")

    wide_binds = _find_wide_binds(root)
    if wide_binds:
        breaches.append(f"wide Bind* method(s) (>4 delegates): {len(wide_binds)}")

    ok = not breaches
    data = {
        "ok": ok,
        "modules": mod_rows,
        "core_budgets": core_budgets,
        "extension_units": total_units,
        "units_by_feature": {k: len(v) for k, v in units_by_feat.items()},
        "orphan_units": orphan_units,
        "state_slots": state_slots,
        "bound_state_slots": bound_state_slots,
        "bypassed_state_slots": bypassed_slots,
        "bind_port_calls": bind_port_calls,
        "domain_higher_leaks": leaks,
        "debug_tags": debug_tags,
        "wide_binds": wide_binds,
        "breaches": breaches,
    }
    max_mod = max((m["loc"] for m in mod_rows), default=0)
    lines = [
        f"health: {'PASS' if ok else 'FAIL'} ({len(breaches)} breach(es))",
        f"  Feature *Module.cs:  max {max_mod}/140 LOC  "
        + "  ".join(f"{m['module']}:{m['loc']}{'!' if not m['ok'] else ''}" for m in mod_rows),
        "  Core budgets:        "
        + "  ".join(f"{Path(c['path']).name}:{c['loc']}/{c['budget']}{'!' if not c['ok'] else ''}" for c in core_budgets),
        f"  ExtensionUnits:      {total_units} ({', '.join(f'{k}={len(v)}' for k, v in units_by_feat.items())}, orphans={len(orphan_units)})",
        f"  Typed seams:         {bound_state_slots}/{state_slots} StateSlots ({len(bypassed_slots)} bypassed), {bind_port_calls} BindPort/BindPortLease call sites",
        f"  Domain->Higher:      {len(leaks)} leak(s)",
        f"  [DEBUG- tags:        {len(debug_tags)} hit(s)",
        f"  Wide Bind* (>4 del): {len(wide_binds)} (excl. WarState*, HudBus)",
    ]
    for b in breaches:
        lines.append(f"  BREACH: {b}")
    emit(data, "\n".join(lines), args.json)
    return 0 if ok else 1


def cmd_deps(args: argparse.Namespace, root: Path) -> int:
    area = (args.area or "core").strip().lower()
    if area == "core":
        core_dir = root / "src" / "Core"
        subs = sorted(d.name for d in core_dir.iterdir() if d.is_dir())
        edges: dict[str, set[str]] = {s: set() for s in subs}
        ns_re = re.compile(r"\bBoscaliSummer\.Core\.([A-Za-z_]\w*)\b|\b(?<![\w.])Core\.([A-Za-z_]\w*)\b")
        for s in subs:
            for cf in (core_dir / s).rglob("*.cs"):
                clean = strip_comments_and_strings(cf.read_text("utf-8", errors="ignore"))
                for m in ns_re.finditer(clean):
                    tgt = m.group(1) or m.group(2)
                    if tgt in edges and tgt != s:
                        edges[s].add(tgt)
        incoming: dict[str, int] = {s: 0 for s in subs}
        for s, tgts in edges.items():
            for t in tgts:
                incoming[t] += 1
        cycles = sorted({tuple(sorted((a, b))) for a in edges for b in edges[a] if a in edges[b]})
        out_edges = {s: sorted(v) for s, v in edges.items()}
        lines = [
            f"deps [core]: {len(subs)} sub-namespaces, {sum(len(v) for v in edges.values())} edges, {len(cycles)} 2-cycle(s)"
        ]
        for s in subs:
            outs = ", ".join(out_edges[s]) if out_edges[s] else "-"
            lines.append(f"  {s:<12} in={incoming[s]:<2} out={len(out_edges[s]):<2} -> {outs}")
        if cycles:
            lines.append("  2-cycles: " + ", ".join(f"{a}<->{b}" for a, b in cycles))
        emit({"area": "core", "edges": out_edges, "incoming": incoming, "cycles_2": [list(c) for c in cycles]}, "\n".join(lines), args.json)
        return 0

    feat_root = root / "src" / "Features"
    if area == "all":
        feats = sorted(d for d in feat_root.iterdir() if d.is_dir())
    else:
        match = next((d for d in feat_root.iterdir() if d.is_dir() and d.name.lower() == area), None)
        if not match:
            raise SystemExit(f"error: unknown deps area '{args.area}' (expected core, all, or a feature name)")
        feats = [match]

    results: list[dict[str, Any]] = []
    total_leaks = 0
    lines: list[str] = []
    for fd in feats:
        base_ns = _ns_for_feature(fd.name)
        layer_re = re.compile(rf"\b{re.escape(base_ns)}\.({'|'.join(FEATURE_LAYERS)})\b")
        f_edges: dict[str, set[str]] = {}
        f_leaks: list[str] = []
        for ly in FEATURE_LAYERS:
            ld = fd / ly
            if not ld.is_dir():
                continue
            tgts: set[str] = set()
            for cf in ld.glob("*.cs"):
                clean = strip_comments_and_strings(cf.read_text("utf-8", errors="ignore"))
                for m in layer_re.finditer(clean):
                    tgt = m.group(1)
                    if tgt != ly:
                        tgts.add(tgt)
                        if ly == "Domain" and tgt in HIGHER_LAYERS:
                            f_leaks.append(f"{relpath(root, cf)}->{tgt}")
            f_edges[ly] = tgts
        total_leaks += len(f_leaks)
        results.append({
            "feature": fd.name,
            "edges": {k: sorted(v) for k, v in f_edges.items()},
            "domain_leaks": sorted(set(f_leaks)),
        })
        if len(feats) == 1:
            lines.append(f"deps [{fd.name}]: {len(set(f_leaks))} Domain->Higher leak(s)")
            for ly, tgts in f_edges.items():
                mark = "  [LEAK!]" if ly == "Domain" and any(t in HIGHER_LAYERS for t in tgts) else ""
                lines.append(f"  {ly:<13} -> {', '.join(sorted(tgts)) or '-'}{mark}")
        else:
            dom_tgts = sorted(f_edges.get("Domain", set()))
            dom_mark = " [LEAK!]" if any(t in HIGHER_LAYERS for t in dom_tgts) else ""
            edge_cnt = sum(len(v) for v in f_edges.values())
            lines.append(f"  {fd.name:<12} edges={edge_cnt:<2} Domain->{','.join(dom_tgts) or '-'}{dom_mark}")
    if len(feats) > 1:
        lines.insert(0, f"deps [all features]: {len(feats)} features, {total_leaks} Domain->Higher leak(s)")
    emit({"area": area, "features": results, "domain_leaks": total_leaks}, "\n".join(lines), args.json)
    return 0


def cmd_trace(args: argparse.Namespace, root: Path) -> int:
    q = args.target.strip()
    ql = q.lower()
    state_dir = root / "src" / "Core" / "State"
    state_files = [
        f for f in sorted(state_dir.glob("*.cs"))
        if f.name not in ("CoreStateRegistry.cs", "StateHub.cs")
    ]

    hub_groups: dict[str, list[Path]] = defaultdict(list)
    port_ifaces: list[dict[str, Any]] = []
    all_slots: list[dict[str, Any]] = []
    iface_re = re.compile(r"\b(?:public|internal)\s+interface\s+(\w+)")

    for sf in state_files:
        rel = relpath(root, sf)
        clean = strip_comments(sf.read_text("utf-8", errors="ignore"))
        if sf.stem.endswith("Ports"):
            for m in iface_re.finditer(clean):
                port_ifaces.append({"name": m.group(1), "path": rel, "line": clean.count("\n", 0, m.start()) + 1})
        else:
            base = sf.stem.split(".", 1)[0]
            hub_groups[base].append(sf)
            for m in iface_re.finditer(clean):
                port_ifaces.append({"name": m.group(1), "path": rel, "line": clean.count("\n", 0, m.start()) + 1})
        hub_name = sf.stem.split(".", 1)[0]
        for sm in STATE_SLOT_RE.finditer(clean):
            all_slots.append({
                "hub": hub_name,
                "name": sm.group(2),
                "port_type": sm.group(1).strip(),
                "path": rel,
                "line": clean.count("\n", 0, sm.start()) + 1,
            })

    kind = ""
    sym = q
    decl_files: list[str] = []
    slots: list[dict[str, Any]] = []
    hub_names_for_bind: set[str] = set()
    slot_names_for_bind: set[str] = set()

    hub_match = next((h for h in sorted(hub_groups) if h.lower() == ql), None)
    iface_match = next((p for p in port_ifaces if p["name"].lower() == ql), None)
    qualified_slots: list[dict[str, Any]] = []
    if "." in q:
        q_hub, q_slot = (part.strip().lower() for part in q.split(".", 1))
        qualified_slots = [
            s for s in all_slots
            if s["hub"].lower() == q_hub and s["name"].lower() == q_slot
        ]
    slot_matches = [s for s in all_slots if s["name"].lower() == ql]

    if hub_match:
        kind = "hub"
        sym = hub_match
        decl_files = [relpath(root, p) for p in hub_groups[hub_match]]
        slots = [s for s in all_slots if s["hub"] == hub_match]
        hub_names_for_bind.add(hub_match)
        slot_names_for_bind.update(s["name"] for s in slots)
    elif iface_match:
        kind = "port"
        sym = iface_match["name"]
        decl_files = [f"{iface_match['path']}:{iface_match['line']}"]
        slots = [s for s in all_slots if sym in s["port_type"]]
        hub_names_for_bind.update(s["hub"] for s in slots)
        slot_names_for_bind.update(s["name"] for s in slots)
    elif qualified_slots:
        kind = "slot"
        sym = f"{qualified_slots[0]['hub']}.{qualified_slots[0]['name']}"
        slots = qualified_slots
        decl_files = [f"{s['path']}:{s['line']}" for s in slots]
        hub_names_for_bind.update(s["hub"] for s in slots)
        slot_names_for_bind.update(s["name"] for s in slots)
    elif slot_matches:
        kind = "slot"
        sym = slot_matches[0]["name"]
        slots = slot_matches
        decl_files = [f"{s['path']}:{s['line']}" for s in slots]
        hub_names_for_bind.update(s["hub"] for s in slots)
        slot_names_for_bind.add(sym)
    else:
        emit({"target": q, "error": "not found"}, f"error: no Core/State hub, port interface, or StateSlot matching '{q}'", args.json)
        return 1

    # Find BindPort and legacy Bind* providers across src/
    providers: list[dict[str, Any]] = []
    call_tokens = {sym, *slot_names_for_bind}
    if kind == "hub":
        call_tokens.add(f"{sym}.Bind")
    bind_method_re = re.compile(
        r"\b(" + "|".join(re.escape(h) for h in sorted(hub_names_for_bind)) + r")\.(?:\w+\.)*(Bind\w*)\s*\("
    ) if hub_names_for_bind else None
    decl_set = {d.split(":", 1)[0] for d in decl_files}
    sym_re = re.compile(r"\b" + re.escape(sym) + r"\b")
    consumer_tokens = {sym, *(s["name"] for s in slots)} if kind != "hub" else {sym}
    cons_re = re.compile(r"\b(?:" + "|".join(re.escape(t) for t in sorted(consumer_tokens)) + r")\b")
    consumers: dict[str, list[dict[str, Any]]] = defaultdict(list)

    for cf in iter_src_files(root, "all"):
        rel = relpath(root, cf)
        raw = cf.read_text("utf-8", errors="ignore")
        if not any(t in raw for t in call_tokens) and not any(h in raw for h in hub_names_for_bind):
            continue
        clean = strip_comments(raw)
        raw_lines = raw.splitlines()
        if "BindPort" in clean:
            for bm in BIND_PORT_CALL_RE.finditer(clean):
                bkind, bhub, bslot = bm.group(1), bm.group(2), bm.group(3)
                slot_hit = (
                    (bhub in hub_names_for_bind and bslot in slot_names_for_bind)
                    if qualified_slots
                    else (bhub in hub_names_for_bind and (not slot_names_for_bind or bslot in slot_names_for_bind))
                    or bslot in slot_names_for_bind
                )
                if slot_hit:
                    ln = clean.count("\n", 0, bm.start()) + 1
                    providers.append({
                        "kind": bkind,
                        "owner": _owner_for_path(rel),
                        "path": rel,
                        "line": ln,
                        "slot": f"{bhub}.{bslot}",
                        "text": raw_lines[ln - 1].strip()[:110],
                    })
        if bind_method_re and rel not in decl_set:
            for mm in bind_method_re.finditer(clean):
                if mm.group(2) in ("BindPort", "BindPortLease"):
                    continue
                ln = clean.count("\n", 0, mm.start()) + 1
                providers.append({
                    "kind": mm.group(2),
                    "owner": _owner_for_path(rel),
                    "path": rel,
                    "line": ln,
                    "slot": mm.group(1),
                    "text": raw_lines[ln - 1].strip()[:110],
                })
        if rel not in decl_set:
            for idx, line in enumerate(clean.splitlines(), 1):
                if cons_re.search(line):
                    consumers[_refs_bucket(rel)].append({"path": rel, "line": idx, "text": raw_lines[idx - 1].strip()[:100]})

    # Scan tests/ and nomodkit/
    tests_dir = root / "tests" / "BoscaliSummer.Tests"
    scan_ext: list[tuple[Path, str, bool]] = []
    if tests_dir.is_dir():
        for cf in sorted(tests_dir.rglob("*.cs")):
            fp = cf.as_posix()
            if "/obj/" not in fp and "/bin/" not in fp:
                scan_ext.append((cf, relpath(root, cf), True))
    nomodkit = find_nomodkit(root)
    if nomodkit:
        km = nomodkit / "mods" / "boscalisummer"
        for sroot, pref, exts in [
            (km / "BoscaliSummer.SimHooks", "nomodkit/SimHooks", (".cs",)),
            (km / "tests", "nomodkit/tests", (".cs", ".json", ".csproj")),
        ]:
            if sroot.exists():
                for cf in sorted(sroot.rglob("*")):
                    if cf.is_file() and cf.suffix.lower() in exts and "/obj/" not in cf.as_posix() and "/bin/" not in cf.as_posix():
                        scan_ext.append((cf, f"{pref}/{cf.relative_to(sroot).as_posix()}", cf.suffix.lower() == ".cs"))
    for cf, drel, is_cs in scan_ext:
        raw = cf.read_text("utf-8", errors="ignore")
        if not any(t in raw for t in consumer_tokens):
            continue
        scanned = strip_comments(raw) if is_cs else raw
        raw_lines = raw.splitlines()
        for idx, line in enumerate(scanned.splitlines(), 1):
            if cons_re.search(line) or sym_re.search(line):
                consumers[_refs_bucket(drel)].append({"path": drel, "line": idx, "text": raw_lines[idx - 1].strip()[:100]})

    total_cons = sum(len(v) for v in consumers.values())
    lines = [
        f"trace '{sym}' [{kind}]: {len(slots)} slot(s), {len(providers)} provider(s), {total_cons} consumer hit(s) across {len(consumers)} bucket(s)",
        f"  declared: {', '.join(decl_files)}",
    ]
    if slots:
        lines.append("  slots:")
        for s in slots:
            lines.append(f"    {s['hub']}.{s['name']} : StateSlot<{s['port_type']}>  ({s['path']}:{s['line']})")
    if providers:
        lines.append("  providers:")
        for pv in providers[:25]:
            lines.append(f"    [{pv['kind']}] {pv['path']}:{pv['line']}  ({pv['owner']})  {pv['text']}")
        if len(providers) > 25:
            lines.append(f"    ... ({len(providers) - 25} more)")
    else:
        lines.append("  providers: none found statically")
    lines.append("  consumers:")
    shown = 0
    for bucket in sorted(consumers):
        items = consumers[bucket]
        lines.append(f"    [{bucket}] ({len(items)})")
        for it in items:
            if shown >= args.limit:
                break
            lines.append(f"      {it['path']}:{it['line']}  {it['text']}")
            shown += 1
    emit(
        {
            "target": q,
            "symbol": sym,
            "kind": kind,
            "declared": decl_files,
            "slots": slots,
            "providers": providers,
            "consumer_total": total_cons,
            "consumers": {k: v for k, v in sorted(consumers.items())},
        },
        "\n".join(lines),
        args.json,
    )
    return 0


def cmd_review(args: argparse.Namespace, root: Path) -> int:
    base = args.base
    chk = subprocess.run(["git", "rev-parse", "--verify", base], cwd=root, capture_output=True, text=True)
    if chk.returncode != 0:
        msg = f"error: git base ref '{base}' not found"
        emit({"base": base, "ok": False, "error": msg}, msg, args.json)
        return 1

    changed: set[str] = set()
    diff_proc = subprocess.run(["git", "diff", "--name-only", f"{base}...HEAD"], cwd=root, capture_output=True, text=True)
    for ln in diff_proc.stdout.splitlines():
        s = ln.strip().replace("\\", "/")
        if s.startswith("src/") and s.endswith(".cs"):
            changed.add(s)
    st_proc = subprocess.run(["git", "status", "--porcelain"], cwd=root, capture_output=True, text=True)
    for ln in st_proc.stdout.splitlines():
        if len(ln) < 4:
            continue
        entry = ln[3:].strip()
        if " -> " in entry:
            entry = entry.split(" -> ", 1)[1].strip()
        s = entry.strip('"').replace("\\", "/")
        if s.startswith("src/") and s.endswith(".cs"):
            changed.add(s)

    live_changed = sorted(rel for rel in changed if (root / rel).is_file())
    findings: list[dict[str, Any]] = []
    allowed_layers = set(FEATURE_LAYERS)

    def add(rel: str, rule: str, line: int, detail: str) -> None:
        findings.append({"path": rel, "rule": rule, "line": line, "detail": detail})

    leak_map = {(lk["path"], lk["line"], lk["ref"]) for lk in _find_domain_higher_leaks(root, set(live_changed))}
    for path, ln, ref in sorted(leak_map):
        add(path, "domain-higher-leak", ln, ref)

    for rel in live_changed:
        fp = root / rel
        raw = fp.read_text("utf-8", errors="ignore")
        loc = len(raw.splitlines())
        budget = _file_size_budget(rel)
        if budget and loc > budget[0]:
            add(rel, "size-budget", 1, f"{loc} LOC > {budget[0]} ({budget[1]})")
        if "[DEBUG-" in raw:
            for ln_no, line in enumerate(raw.splitlines(), 1):
                if DEBUG_TAG_RE.search(line):
                    add(rel, "debug-tag", ln_no, line.strip()[:90])
        no_cmt = strip_comments(raw)
        for m in STRING_SHADER_RE.finditer(no_cmt):
            add(rel, "string-shader", no_cmt.count("\n", 0, m.start()) + 1, m.group(0))
        clean = strip_comments_and_strings(raw)
        for rx, rule in (
            (EMPTY_CATCH_RE, "empty-catch"),
            (UNITY_REVIEW_NULL_RE, "unity-null-cond"),
            (ALLOC_PHYSICS_RE, "alloc-physics"),
            (SETTINGS_SEC_PARAM2_RE, "settings-section-param2"),
        ):
            for m in rx.finditer(clean):
                add(rel, rule, clean.count("\n", 0, m.start()) + 1, m.group(0).strip()[:90])

        # Duplicate / self-referencing plain usings for feature files
        parts = rel.split("/")
        expected_ns: str | None = None
        if len(parts) >= 3 and parts[0] == "src" and parts[1] == "Features":
            base_ns = _ns_for_feature(parts[2])
            if len(parts) == 4:
                expected_ns = base_ns
            elif len(parts) == 5 and parts[3] in allowed_layers:
                expected_ns = f"{base_ns}.{parts[3]}"
        seen_u: set[str] = set()
        for um in PLAIN_USING_RE.finditer(clean):
            u = um.group(1)
            ln = clean.count("\n", 0, um.start()) + 1
            if expected_ns and u == expected_ns:
                add(rel, "self-using", ln, u)
            elif u in seen_u:
                add(rel, "duplicate-using", ln, u)
            else:
                seen_u.add(u)

    findings.sort(key=lambda f: (f["path"], f["line"], f["rule"]))
    ok = not findings
    lines = [
        f"review [base={base}]: {len(live_changed)} changed src/**/*.cs file(s) — "
        + ("PASS (0 findings)" if ok else f"FAIL ({len(findings)} finding(s))")
    ]
    for f in findings[:60]:
        lines.append(f"  {f['path']}:{f['line']}  [{f['rule']}]  {f['detail']}")
    if len(findings) > 60:
        lines.append(f"  ... ({len(findings) - 60} more)")
    emit({"base": base, "files_checked": len(live_changed), "ok": ok, "findings": findings}, "\n".join(lines), args.json)
    return 0 if ok else 1


def _run_fast_checks(root: Path) -> list[str]:
    issues: list[str] = []
    for entry in FORBIDDEN_ROOT_ENTRIES:
        p = root / entry
        if p.exists():
            issues.append(f"forbidden root entry exists (nomodkit ModuleBoundaryTests): {entry}")
    src = root / "src"
    for f in src.rglob("*"):
        if f.is_dir() and f.name in FORBIDDEN_SRC_DIRS:
            issues.append(f"forbidden dir under src/: {relpath(root, f)}")
        if f.is_file() and f.suffix.lower() in FORBIDDEN_SRC_EXTENSIONS:
            issues.append(f"forbidden extension under src/: {relpath(root, f)}")

    # Version parity
    csproj = (root / "BoscaliSummer.csproj").read_text("utf-8", errors="ignore")
    plugin = (root / "src" / "Plugin.cs").read_text("utf-8", errors="ignore")
    ver = re.search(r"<Version>([^<]+)</Version>", csproj)
    aver = re.search(r"<AssemblyVersion>([^<]+)</AssemblyVersion>", csproj)
    pver = re.search(r'PluginVersion\s*=\s*"([^"]+)"', plugin)
    lver = re.search(r'LoaderVersion\s*=\s*"([^"]+)"', plugin)
    if not (ver and aver and pver and lver and ver.group(1) == pver.group(1) and aver.group(1) == lver.group(1)):
        issues.append("version mismatch between BoscaliSummer.csproj and src/Plugin.cs")

    for f in sorted(src.rglob("*.cs")):
        raw = f.read_text("utf-8", errors="ignore")
        rel = relpath(root, f)
        no_cmt = strip_comments(raw)
        if STRING_SHADER_RE.search(no_cmt):
            issues.append(f"string-literal shader call: {rel}")
        clean = strip_comments_and_strings(raw)
        if ALLOC_PHYSICS_RE.search(clean):
            issues.append(f"allocating multi-hit Physics.* call: {rel}")
        if not rel.endswith("Core/Effects/AssetStore.cs") and ASSET_NAMES_RE.search(clean):
            issues.append(f"external AssetStore.Names scan: {rel}")
        if EMPTY_CATCH_RE.search(clean):
            issues.append(f"empty catch block: {rel}")
        if NET8_ONLY_RE.search(clean):
            m = NET8_ONLY_RE.search(clean)
            issues.append(f"netstandard2.1-incompatible token '{m.group(0)}': {rel}")
        if UNITY_NULL_COND_RE.search(clean):
            m = UNITY_NULL_COND_RE.search(clean)
            issues.append(f"Unity Object null-conditional (?.) call '{m.group(0)}': {rel}")
        if rel.startswith("src/Core/") and not rel.startswith("src/Core/Math/"):
            if CORE_FEATURE_REF_RE.search(clean):
                issues.append(f"Core -> Features reference: {rel}")
            if not MATH_ALIAS_RE.search(clean) and UNQUAL_MATH_RE.search(clean):
                m = UNQUAL_MATH_RE.search(clean)
                issues.append(f"unqualified Math.* in Core/ (use System.Math.*): {rel} ({m.group(0)})")

    features_root = src / "Features"
    allowed_layers = {"Domain", "Runtime", "Presentation", "Patches", "Visuals"}
    ns_decl_re = re.compile(r"^\s*namespace\s+([A-Za-z0-9_.]+)\s*[;{]", re.MULTILINE)
    if features_root.is_dir():
        for feat_dir in sorted(d for d in features_root.iterdir() if d.is_dir()):
            feat_name = feat_dir.name
            own_ns = _ns_for_feature(feat_name)
            own_seg = own_ns.rsplit(".", 1)[1]
            for layer_dir in sorted(d for d in feat_dir.iterdir() if d.is_dir()):
                if layer_dir.name not in allowed_layers:
                    issues.append(f"unexpected feature folder (allowed: {','.join(sorted(allowed_layers))}): {relpath(root, layer_dir)}")
                for nested in sorted(d for d in layer_dir.rglob("*") if d.is_dir()):
                    issues.append(f"nested subdirectory inside feature layer folder: {relpath(root, nested)}")

            mod_file = feat_dir / f"{feat_name}Module.cs"
            if mod_file.is_file():
                mod_clean = strip_comments_and_strings(mod_file.read_text("utf-8", errors="ignore"))
                if re.search(r"\boverride\s+string\s*\[\s*\]\s+Dependencies\b", mod_clean):
                    issues.append(f"feature module must not override Dependencies: {relpath(root, mod_file)}")
                if re.search(r"\b(?:SubSystems|LegacySubsystems)\b", mod_clean):
                    issues.append(f"feature module must not define/reference SubSystems or LegacySubsystems: {relpath(root, mod_file)}")

            for cs_file in sorted(feat_dir.rglob("*.cs")):
                rel_parts = cs_file.relative_to(feat_dir).parts
                if len(rel_parts) == 1:
                    expected_ns = own_ns
                elif len(rel_parts) == 2 and rel_parts[0] in allowed_layers:
                    expected_ns = f"{own_ns}.{rel_parts[0]}"
                else:
                    continue
                cs_clean = strip_comments_and_strings(cs_file.read_text("utf-8", errors="ignore"))
                cs_rel = relpath(root, cs_file)
                decls = ns_decl_re.findall(cs_clean)
                if not decls:
                    issues.append(f"missing namespace declaration (expected '{expected_ns}'): {cs_rel}")
                else:
                    for declared in decls:
                        if declared != expected_ns:
                            issues.append(f"non-canonical namespace '{declared}' (expected '{expected_ns}'): {cs_rel}")
                for qm in CROSS_FEATURE_QUAL_RE.finditer(cs_clean):
                    if qm.group(1) != own_seg:
                        issues.append(f"cross-feature reference '{qm.group(0)}': {cs_rel}")
                for rm in CROSS_FEATURE_REL_RE.finditer(cs_clean):
                    if rm.group(1) != own_seg:
                        issues.append(f"cross-feature relative reference '{rm.group(0)}': {cs_rel}")
                seen_usings: set[str] = set()
                for um in PLAIN_USING_RE.finditer(cs_clean):
                    u = um.group(1)
                    if u == expected_ns:
                        issues.append(f"self-referencing using '{u}': {cs_rel}")
                    elif u in seen_usings:
                        issues.append(f"duplicate using '{u}': {cs_rel}")
                    else:
                        seen_usings.add(u)

    for av in parse_avionics_files(root):
        if not av.is_file():
            issues.append(f"AvionicsLib missing file: {relpath(root, av)}")
            continue
        clean = strip_comments_and_strings(av.read_text("utf-8", errors="ignore"))
        m = AVIONICS_FORBIDDEN_RE.search(clean)
        if m:
            issues.append(f"AvionicsLib forbidden reference '{m.group(0)}': {relpath(root, av)}")
    return issues


def _run_self_tests(root: Path) -> list[str]:
    issues = _run_fast_checks(root)
    # 1. Validate workspace skill frontmatters
    skills_dir = root / ".agents" / "skills"
    if not skills_dir.is_dir():
        issues.append("missing .agents/skills/")
    else:
        for sk in sorted(skills_dir.glob("*/SKILL.md")):
            txt = sk.read_text("utf-8", errors="ignore")
            m = re.match(r"^---\n([\s\S]*?)\n---\n", txt)
            if not m:
                issues.append(f"missing YAML frontmatter: {relpath(root, sk)}")
                continue
            fm = m.group(1)
            nm = re.search(r"^name:\s*(\S+)", fm, re.MULTILINE)
            ds = re.search(r"^description:\s*(.+)", fm, re.MULTILINE)
            if not nm or not ds or not ds.group(1).strip().startswith("Use when"):
                issues.append(f"invalid name/description (must start with 'Use when'): {relpath(root, sk)}")
            if nm and nm.group(1) != sk.parent.name:
                issues.append(f"skill name '{nm.group(1)}' != folder '{sk.parent.name}'")

    # 2. Validate every repo-relative markdown link across docs/AGENTS/SKILL/llms.txt
    doc_files = [root / "llms.txt", root / "AGENTS.md", root / "GLOSSARY.md", root / "tests/AvionicsLib/README.md"]
    doc_files += sorted((root / "src").rglob("AGENTS.md"))
    doc_files += sorted(skills_dir.glob("*/SKILL.md")) if skills_dir.is_dir() else []
    link_re = re.compile(r"\]\(([^)#\s]+)(?:#[^)]*)?\)")
    for df in doc_files:
        if not df.is_file():
            issues.append(f"missing expected doc file: {relpath(root, df)}")
            continue
        txt = df.read_text("utf-8", errors="ignore")
        for m in link_re.finditer(txt):
            target = m.group(1)
            if "://" in target or target.startswith("mailto:"):
                continue
            resolved = (df.parent / target).resolve()
            if not resolved.exists():
                issues.append(f"broken link in {relpath(root, df)} -> {target}")

    # 3. Smoke-test all bs.py subcommands
    script = str(Path(__file__).resolve())
    smoke_cmds = [
        ["map", "core", "--budget", "800"],
        ["find", "CoreLoop", "--limit", "5"],
        ["owner", "Sa74MapLayer"],
        ["patches", "ControlsFilter"],
        ["patches", "Aircraft"],
        ["net", "Cb43"],
        ["state", "WarState"],
        ["gamerefs", "TargetCam"],
        ["shaders", "_Metallic"],
        ["shaders", "_Metallic", "--json"],
        ["avionics", "Math"],
        ["tests", "src/Core/Math/Vec3.cs"],
        ["bsa", "NOAvionics.", "--limit", "5"],
        ["outline", "WarSpineService"],
        ["config", "Terrain"],
        ["impact", "src/Features/World/WorldModule.cs"],
        ["modules"],
        ["modules", "support"],
        ["modules", "aircraft"],
        ["modules", "--json"],
        ["refs", "ProgressionState", "--limit", "5"],
        ["refs", "ProgressionState", "--json"],
        ["scaffold", "extension", "DemoExt"],
        ["scaffold", "unit", "Demo", "--feature", "Wing"],
        ["scaffold", "port", "Demo"],
        ["scaffold", "map-layer", "DemoMapLayer", "--feature", "Support"],
        ["health"],
        ["health", "--json"],
        ["deps", "core"],
        ["deps", "wing"],
        ["trace", "WarState"],
        ["trace", "WarState.OpsSlot"],
        ["trace", "RadioState.RemoteSlot"],
        ["trace", "IWarOpsPort", "--json"],
        ["review", "--base", "main"],
    ]
    for sc in smoke_cmds:
        proc = subprocess.run([sys.executable, "-B", script, "--root", str(root), *sc], capture_output=True, text=True)
        if proc.returncode != 0 or not proc.stdout.strip():
            issues.append(f"smoke failed for {sc}: rc={proc.returncode} err={proc.stderr.strip()}")
            continue
        if "--json" in sc:
            try:
                json.loads(proc.stdout)
            except json.JSONDecodeError as ex:
                issues.append(f"invalid JSON output for {sc}: {ex}")

    # 3b. Synthetic unit self-tests for scanner regexes & StateSlot coverage gate
    lease_sample = (
        "PortLease<IRadioRemotePort> r = ctx.BindPortLease(RadioState.RemoteSlot);\n"
        "ctx.BindPort<Func<bool>>(WeatherState.ActiveSlot, CloudVolumeView.ActiveDelegate);"
    )
    lease_hits = BIND_PORT_CALL_RE.findall(lease_sample)
    if lease_hits != [
        ("BindPortLease", "RadioState", "RemoteSlot"),
        ("BindPort", "WeatherState", "ActiveSlot"),
    ]:
        issues.append(f"self-test failed: BIND_PORT_CALL_RE unexpected hits {lease_hits}")

    bracket_patch_sample = (
        '[HarmonyPatch(typeof(ServerObjectManager), "SpawnSceneObjects", new Type[0])]\n'
        "internal static class SpawnSceneObjectsPatch { }\n"
        "[HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnUnit), new[] { typeof(UnitDefinition),\n"
        "    typeof(Vector3) })]\n"
        "internal static class MultiLinePatch { }\n"
    )
    bp_classes = [cls for _, cls, _ in _extract_patch_classes(bracket_patch_sample)]
    bp_attrs = [m.group(1) for m in PATCH_ATTR_RE.finditer(bracket_patch_sample)]
    if bp_classes != ["SpawnSceneObjectsPatch", "MultiLinePatch"] or len(bp_attrs) != 2:
        issues.append(f"self-test failed: bracketed HarmonyPatch classes={bp_classes} attrs={len(bp_attrs)}")

    if not SETTINGS_SEC_PARAM2_RE.search("public FooSettings(string id, SettingsSection sec)"):
        issues.append("self-test failed: SETTINGS_SEC_PARAM2_RE missed non-compliant ctor")
    for ok_helper in (
        "internal static void BindSettings(string id, SettingsSection sec)",
        "private void ApplySettings(int mode, SettingsSection sec)",
    ):
        if SETTINGS_SEC_PARAM2_RE.search(ok_helper):
            issues.append(f"self-test failed: SETTINGS_SEC_PARAM2_RE false-positived on '{ok_helper}'")

    fake_state = {
        "DemoState.cs": (
            "internal static readonly StateSlot<IDemoPort> BoundSlot = new StateSlot<IDemoPort>(\"Demo.Bound\");\n"
            "internal static readonly StateSlot<IDemoPort> UnboundSlot = new StateSlot<IDemoPort>(\"Demo.Unbound\");\n"
        )
    }
    _, _, fake_bypassed = _compute_slot_coverage(fake_state, {"Demo.cs": "ctx.BindPortLease(DemoState.BoundSlot);"})
    if fake_bypassed != ["DemoState.UnboundSlot"]:
        issues.append(f"self-test failed: negative slot coverage expected ['DemoState.UnboundSlot'], got {fake_bypassed}")
    _, _, live_bypassed = _compute_slot_coverage(
        {p.name: p.read_text("utf-8", errors="ignore") for p in sorted((root / "src/Core/State").glob("*.cs")) if p.name not in ("CoreStateRegistry.cs", "StateHub.cs")},
        {relpath(root, p): p.read_text("utf-8", errors="ignore") for p in sorted((root / "src").rglob("*.cs"))},
    )
    if live_bypassed:
        issues.append(f"self-test failed: live repo has bypassed StateSlot(s): {live_bypassed}")

    # 4. Cross-repo nomodkit canonical namespace & wire snapshot check (when sibling nomodkit is present)
    nomodkit = find_nomodkit(root)
    if nomodkit:
        sync_script = nomodkit / "mods" / "boscalisummer" / "tools" / "Sync-CanonicalNamespaces.py"
        if sync_script.is_file():
            proc = subprocess.run(
                [sys.executable, "-B", str(sync_script), "--check", "--mod-root", str(root)],
                capture_output=True,
                text=True,
            )
            if proc.returncode != 0:
                detail = (proc.stdout + "\n" + proc.stderr).strip().splitlines()
                issues.append(f"nomodkit Sync-CanonicalNamespaces.py --check failed: {detail[0] if detail else proc.returncode}")
    return issues


def cmd_check(args: argparse.Namespace, root: Path) -> int:
    if args.self_test:
        issues = _run_self_tests(root)
        label = "self-test"
    else:
        issues = _run_fast_checks(root)
        run_tests = bool(args.full or args.filter)
        label = "full" if args.full else (f"filter:{args.filter}" if args.filter else "fast")
        if run_tests and not issues:
            test_args = ["--"]
            if args.quiet:
                test_args.append("--quiet")
            if args.filter:
                test_args.extend(["--filter", args.filter])
            test_run_cmd = [
                "dotnet", "run", "--project", "tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj",
                "-c", "Release", "--no-build", "--no-restore",
            ] + (test_args if len(test_args) > 1 else [])
            if args.full:
                cmds = [
                    ["dotnet", "msbuild", "BoscaliSummer.csproj", "-t:CheckPluginVersionMatchesCsproj", "-nologo"],
                    ["dotnet", "build", "tests/AvionicsLib/AvionicsLib.csproj", "-c", "Release", "-nologo", "--no-restore", "-warnaserror"],
                    ["dotnet", "build", "tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj", "-c", "Release", "-nologo", "--no-restore", "-warnaserror"],
                    test_run_cmd,
                ]
            else:
                cmds = [
                    ["dotnet", "build", "tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj", "-c", "Release", "-nologo", "--no-restore", "-warnaserror"],
                    test_run_cmd,
                ]
            for c in cmds:
                p = subprocess.run(c, cwd=root)
                if p.returncode != 0:
                    issues.append(f"command failed (exit {p.returncode}): {' '.join(c)}")
                    break

    ok = len(issues) == 0
    text = f"check --{label}: {'PASS (0 issues)' if ok else f'FAIL ({len(issues)} issue(s))'}"
    if issues:
        text += "\n" + "\n".join(f"  - {x}" for x in issues)
    emit({"mode": label, "ok": ok, "issues": issues}, text, args.json)
    return 0 if ok else 1


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="bs.py", description="Boscali Summer LLM agent shortcut CLI")
    p.add_argument("--root", default=None, help="Explicit repo root (defaults to auto-detect)")
    p.add_argument("--json", action="store_true", help="Emit JSON output")
    sub_common = argparse.ArgumentParser(add_help=False)
    sub_common.add_argument("--root", default=argparse.SUPPRESS, help=argparse.SUPPRESS)
    sub_common.add_argument("--json", action="store_true", default=argparse.SUPPRESS, help="Emit JSON output")
    sub = p.add_subparsers(dest="cmd", required=True)

    sp = sub.add_parser("map", parents=[sub_common], help="Ponytail-style C# symbol map per directory")
    sp.add_argument("area", nargs="?", default="all")
    sp.add_argument("--budget", type=int, default=3600)
    sp.set_defaults(fn=cmd_map)

    sp = sub.add_parser("find", parents=[sub_common], help="Ranked symbol/file/member search")
    sp.add_argument("query")
    sp.add_argument("--in", dest="area", default="all")
    sp.add_argument("--limit", type=int, default=25)
    sp.set_defaults(fn=cmd_find)

    sp = sub.add_parser("owner", parents=[sub_common], help="Owner module, links, tests, and SimHooks locks")
    sp.add_argument("target")
    sp.set_defaults(fn=cmd_owner)

    sp = sub.add_parser("patches", parents=[sub_common], help="Harmony patches and shared targets")
    sp.add_argument("filter", nargs="?", default="")
    sp.set_defaults(fn=cmd_patches)

    sp = sub.add_parser("net", parents=[sub_common], help="Network messages, Mirage IDs, ProtocolVersion, disconnect/replay hygiene")
    sp.add_argument("filter", nargs="?", default="")
    sp.set_defaults(fn=cmd_net)

    sp = sub.add_parser("state", parents=[sub_common], help="Core/State hubs and CoreStateRegistry checks")
    sp.add_argument("filter", nargs="?", default="")
    sp.set_defaults(fn=cmd_state)

    sp = sub.add_parser("gamerefs", parents=[sub_common], help="Search GameRefs.cs (highlights zero-boxing accessors)")
    sp.add_argument("query", nargs="?", default="")
    sp.set_defaults(fn=cmd_gamerefs)

    sp = sub.add_parser("shaders", parents=[sub_common], help="Search ShaderIds.cs by field or '_Prop'")
    sp.add_argument("query", nargs="?", default="")
    sp.set_defaults(fn=cmd_shaders)

    sp = sub.add_parser("avionics", parents=[sub_common], help="List AvionicsLib files and AvionicsBootstrap seams")
    sp.add_argument("query", nargs="?", default="")
    sp.set_defaults(fn=cmd_avionics)

    sp = sub.add_parser("tests", parents=[sub_common], help="Search suites or print <Compile> snippet for a src/ file")
    sp.add_argument("query", nargs="?", default="")
    sp.set_defaults(fn=cmd_tests)

    sp = sub.add_parser("bsa", parents=[sub_common], help="Inspect assets/*.bsa v1 TOC entries (flags BSC3)")
    sp.add_argument("query", nargs="?", default="")
    sp.add_argument("--limit", type=int, default=40)
    sp.set_defaults(fn=cmd_bsa)

    sp = sub.add_parser("outline", parents=[sub_common], help="List type/method spans (L<start>-L<end>) for large C# files")
    sp.add_argument("target")
    sp.add_argument("--no-methods", action="store_true", help="Show sections and type spans only")
    sp.set_defaults(fn=cmd_outline)

    sp = sub.add_parser("config", parents=[sub_common], help="Search .cfg keys cross-checked with nomodkit snapshot")
    sp.add_argument("query", nargs="?", default="")
    sp.set_defaults(fn=cmd_config)

    sp = sub.add_parser("impact", parents=[sub_common], help="Analyze module, compile tier, suites, and SimHooks impact")
    sp.add_argument("paths", nargs="*")
    sp.add_argument("--staged", action="store_true", help="Inspect git staged paths instead of working tree status")
    sp.set_defaults(fn=cmd_impact)

    sp = sub.add_parser("refs", parents=[sub_common], help="Word-bounded symbol refs across src, tests, and nomodkit")
    sp.add_argument("symbol")
    sp.add_argument("--in", dest="area", default="all")
    sp.add_argument("--no-nomodkit", action="store_true", help="Skip sibling nomodkit hooks/tests scan")
    sp.add_argument("--limit", type=int, default=40)
    sp.set_defaults(fn=cmd_refs)

    sp = sub.add_parser("modules", parents=[sub_common], help="Extension dashboard (metadata, layers, patches, net, synergies)")
    sp.add_argument("module", nargs="?", default=None)
    sp.set_defaults(fn=cmd_modules)

    sp = sub.add_parser(
        "scaffold",
        parents=[sub_common],
        help="Print Ponytail template (extension, unit, port, patch, runner, net-msg, aircraft-net, map-layer, mfd-page, state-hub, domain-test)",
    )
    sp.add_argument("kind")
    sp.add_argument("name")
    sp.add_argument("--feature", default="Wing")
    sp.set_defaults(fn=cmd_scaffold)

    sp = sub.add_parser("health", parents=[sub_common], help="Static architecture health scorecard and budget check (exit 1 on breach)")
    sp.set_defaults(fn=cmd_health)

    sp = sub.add_parser("deps", parents=[sub_common], help="Core sub-namespace graph (+ 2-cycles) or intra-feature layer deps")
    sp.add_argument("area", nargs="?", default="core")
    sp.set_defaults(fn=cmd_deps)

    sp = sub.add_parser("trace", parents=[sub_common], help="End-to-end trace for a Core/State hub, I*Port, or *Slot")
    sp.add_argument("target")
    sp.add_argument("--limit", type=int, default=30)
    sp.set_defaults(fn=cmd_trace)

    sp = sub.add_parser("review", parents=[sub_common], help="Fast pre-PR static diff reviewer against --base (exit 1 on findings)")
    sp.add_argument("--base", default="main")
    sp.set_defaults(fn=cmd_review)

    sp = sub.add_parser("check", parents=[sub_common], help="Run fast guards, full builds/tests, or self-tests")
    g = sp.add_mutually_exclusive_group()
    g.add_argument("--fast", action="store_true")
    g.add_argument("--full", action="store_true")
    g.add_argument("--self-test", action="store_true")
    sp.add_argument("--filter", default="", help="Run only matching BoscaliSummer.Tests suites")
    sp.add_argument("--quiet", action="store_true", help="Pass --quiet to BoscaliSummer.Tests")
    sp.set_defaults(fn=cmd_check)
    return p


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    root = find_repo_root(args.root)
    return args.fn(args, root)


if __name__ == "__main__":
    raise SystemExit(main())
