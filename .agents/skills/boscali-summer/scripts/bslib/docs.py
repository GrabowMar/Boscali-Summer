"""Checks that the guides still tell the truth: every link, path, name and command in them exists, and no count is cached."""

from __future__ import annotations

import re
import shlex
from functools import lru_cache

from .domain import Facts
from .kit import Result, plural
from .repo import BsError
from .symbols import GUIDE_KINDS, clip

# Characters, because every agent pays for a guide it loads. The root guide is in each session's context from the start.
BUDGETS = (("AGENTS.md", 9000), ("llms.txt", 4000), ("GLOSSARY.md", 16000), (".agents/skills/*/SKILL.md", 12000), ("src/**/AGENTS.md", 9000))
_COUNTED = "files|LOC|lines|suites|units|hubs|slots|ports|messages|patches|modules|partials|types|settings|call sites|symbols|directories"
_LIMIT = re.compile(r"(?:\b(?:most|max|maximum|under|over|above|below|limit|budget|up to|first|last|than|least|every|per|within|exceed\w*|about)|[<>≤≥=/])\s*\W*$", re.I)


def lint(facts: Facts, edits=None) -> Result:
    """Every problem, or with `edits` (change.Edits) those this work caused; the ones that were there before are one line."""
    found: list[tuple[str, int, str]] = []
    for path in facts.repo.docs:
        text = facts.repo.read(path)
        found += [(path, line, problem) for line, problem in _problems(facts, path, text)]
    found += _missing_guides(facts)
    everything = len(found)
    if edits is not None:
        gone = {row.split("\t")[2] for row in edits.gone(facts)} | {p.rsplit("/", 1)[-1] for p in edits.all if not (facts.repo.root / p).exists()}
        before = {(p, problem) for p in edits.all if p in facts.repo.docs for _, problem in _problems(facts, p, facts.repo.at(edits.start, p) or "")}
        found = [f for f in found if (f[0] in edits.all and (f[0], f[2]) not in before) or gone & {w for m in re.findall(r"[\w.-]+", f[2]) for w in (m, *m.split("."))}]
    lines = [f"docs: {plural(len(found), 'problem')}" if found else f"docs: ok ({len(facts.repo.docs)} files)"]
    lines += [f"  {p}:{n}  {problem}" for p, n, problem in found]
    if everything > len(found):
        lines.append(f"  and {plural(everything - len(found), 'older problem')} that this work did not cause: bs docs")
    return Result(lines, [{"path": p, "line": n, "problem": t} for p, n, t in found], ok=not found)


def _problems(facts: Facts, path: str, text: str):
    prose = re.sub(r"```.*?```", lambda m: "\n" * m.group(0).count("\n"), text, flags=re.S)
    folder = (facts.repo.root / path).parent

    def at(position: int) -> int:
        return prose.count("\n", 0, position) + 1

    for m in re.finditer(r"\]\(([^)#\s]+)(?:#[^)]*)?\)", prose):
        if not re.match(r"[a-z]+:", m.group(1)) and not (folder / m.group(1)).exists():
            yield at(m.start()), f"broken link: {m.group(1)}"
    for m in re.finditer(r"`([^`\n]+)`", prose):
        problem = _quoted(facts, m.group(1).strip())
        if problem:
            yield at(m.start()), problem
    for m in re.finditer(r"^\s*(?:\$ )?(?:\./)?bs (.+)$", "\n".join(re.findall(r"```(?:bash|sh|text|powershell)?\n(.*?)```", text, re.S)), re.M):
        problem = _command(m.group(1))
        if problem:
            yield 1, problem
    if path not in ("GLOSSARY.md",) and "/README" not in path and "DISPLAYS" not in path:
        for m in re.finditer(rf"(?<![\w.-])(\d[\d,]*)\+? (?:[\w`-]+ ){{0,2}}?(?:{_COUNTED})\b", prose):
            if not _LIMIT.search(prose[max(0, m.start() - 24) : m.start()]):
                yield at(m.start()), f"cached count '{m.group(0)}': it goes stale; name the command that counts (bs health, bs modules)"
    if path.endswith("/SKILL.md"):
        front = re.match(r"---\n(.*?)\n---\n", text, re.S)
        name = front and re.search(r"^name:\s*(\S+)", front.group(1), re.M)
        if not name or name.group(1) != folder.name:
            yield 1, f"front matter must give name: {folder.name}"
        if not front or not re.search(r"^description:\s*Use when", front.group(1), re.M):
            yield 1, "front matter must give a description that starts with 'Use when'"
    if re.fullmatch(r"src/(?:Features|Core)/\w+/AGENTS\.md", path) and "## Where to change what" not in text:
        yield 1, "no '## Where to change what' table"
    for pattern, most in BUDGETS:
        if (facts.repo.root / path) in facts.repo.root.glob(pattern) and len(text) > most:
            yield 1, f"{len(text)} characters, {most} allowed: move detail to where only its reader loads it"
            break


def _missing_guides(facts: Facts):
    for name in facts.repo.extensions:
        if not (facts.repo.root / f"src/Features/{name}/AGENTS.md").is_file():
            yield f"src/Features/{name}", 0, "no AGENTS.md"


def _quoted(facts: Facts, text: str) -> str | None:
    """What is wrong with one `quoted` piece of a guide, or None."""
    if re.match(r"(?:\./)?bs \w", text):
        return _command(re.sub(r"^(?:\./)?bs ", "", text))
    if re.fullmatch(r"(?:src|tests|assets|\.agents)/[\w./*{},<>-]*", text):
        return _path(facts, text)
    if re.search(r"[A-Za-z]\.(?:cs|csproj|md|json|bsa|py|props)$", text) and " " not in text and "/" not in text and "*" not in text and "<" not in text:
        return None if _file_named(facts, text) else f"no file '{text}'"
    name = re.fullmatch(r"(?:new |ctx\.|typeof\(|nameof\()?([A-Z]\w*(?:\.\w+)*)(\*?)(?:<[^>]*>)?\)?(?:\(.*\))?;?", text)
    if name and re.search(r"[a-z]", name.group(1)) and "<" not in name.group(1):
        return _name(facts, name.group(1), bool(name.group(2)))
    return None


def _path(facts: Facts, text: str) -> str | None:
    if "<" in text:
        return None
    for each in _braces(text.rstrip("/")):
        root = facts.repo.root
        if not (any(root.glob(each)) if "*" in each else (root / each).exists()):
            return f"no path '{each}'"
    return None


def _braces(text: str) -> list[str]:
    m = re.search(r"\{([^{}]*)\}", text)
    return [text] if not m else [t for part in m.group(1).split(",") for t in _braces(text[: m.start()] + part.strip() + text[m.end() :])]


def _file_named(facts: Facts, name: str) -> bool:
    if any(f.endswith("/" + name) for f in facts.repo.files):
        return True
    return any((facts.repo.root / folder / name).is_file() for folder in ("", "src", "tests/AvionicsLib", "tests/BoscaliSummer.Tests", "assets", ".agents", ".agents/skills")) or name in ("AGENTS.md", "SKILL.md", "SKILLS.md", "CLAUDE.md")


def _name(facts: Facts, text: str, prefix: bool) -> str | None:
    symbols, db = facts.kit.symbols, facts.db
    if prefix:
        known = db.execute("select 1 from decls where name like ? escape '\\' limit 1", (text.rsplit(".", 1)[-1].replace("_", "\\_") + "%",)).fetchone()
        return None if known else f"nothing in the code starts with '{text}'"
    if symbols.resolve(text):
        return None
    head, _, last = text.rpartition(".")
    if head:
        owners = [s for s in symbols.resolve(head) if s.is_type]
        if owners and facts.kit.linked:
            try:
                symbols.need(text)
                return None
            except BsError:
                bases = " ".join(o.main["signature"].partition(":")[2] for o in owners)
                if not re.search(r"\b(?:MonoBehaviour|Component|Exception|Attribute|EventArgs)\b", bases):
                    return f"'{text}': {head} has no '{last}'"
        if owners:
            return None
    return None if _outside_name(facts, last or text) else f"'{text}' is not in the code"


@lru_cache(maxsize=None)
def _outside_name(facts: Facts, name: str) -> bool:
    if facts.db.execute(f"select 1 from decls where name = ? and kind not in {GUIDE_KINDS} limit 1", (name,)).fetchone():
        return True
    if facts.db.execute("select 1 from outside where member = ? or type = ? limit 1", (name, name)).fetchone():
        return True
    word = re.compile(rf"\b{re.escape(name)}\b")
    if any(name in text and word.search(text) for text in facts.raw.values()):
        return True
    return any(word.search(facts.repo.read(p)) for p in ("BoscaliSummer.csproj", "tests/AvionicsLib/AvionicsLib.csproj", "tests/BoscaliSummer.Tests/BoscaliSummer.Tests.csproj")) or any(word.search(facts.repo.read(p)) for p in facts.repo.files if p.startswith("tests/"))


def _command(text: str) -> str | None:
    """Checks a quoted bs command against the command line's own definition."""
    from .cli import commands

    try:
        words = shlex.split(re.sub(r"<([^>]*)>", "X", re.sub(r"\[([^\]]*)\]", "", text)))
    except ValueError:
        return f"cannot read 'bs {text}'"
    known = commands()
    if not words or words[0] not in known:
        return f"no command 'bs {clip(text, 60)}'"
    unknown = [w for w in words if w.startswith("--") and w.split("=")[0] not in known[words[0]]]
    return f"'bs {words[0]}' has no option {unknown[0]}" if unknown else None
