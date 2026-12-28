"""Turning what someone types ('WingService.Release', 'NetHub.cs:278') into declarations, and describing them."""

from __future__ import annotations

import difflib
import re
from dataclasses import dataclass
from functools import cached_property, lru_cache

from .index import Index
from .repo import BsError

TYPES = ("class", "struct", "interface", "enum", "record", "delegate")
GUIDE_KINDS = ("section", "term", "task")  # what guides and the glossary hold, not code
KINDS = {
    "c": "call", "g": "method value", "r": "read", "w": "write", "u": "read+write", "s": "subscribe", "n": "construct", "t": "mention",
    "b": "base", "o": "nameof/typeof", "a": "attribute", "v": "override", "i": "implement",
}


@dataclass
class Symbol:
    """One declared thing. A partial type has several parts, the main one first."""

    parts: list

    @property
    def main(self):
        return self.parts[0]

    @property
    def ids(self) -> list[int]:
        return [p["id"] for p in self.parts]

    @property
    def is_type(self) -> bool:
        return self.main["kind"] in TYPES

    @property
    def name(self) -> str:
        """'WingService.Release': what to type to get this symbol again."""
        return f"{self.main['container']}.{self.main['name']}" if self.main["container"] else self.main["name"]

    @property
    def where(self) -> str:
        return f"{self.main['path']}:{self.main['line']}"

    @property
    def doc(self) -> str:
        return next((p["doc"] for p in self.parts if p["doc"]), "")

    @property
    def title(self) -> str:
        """The signature with its container, short enough for one line."""
        if self.main["kind"] in GUIDE_KINDS:
            return self.main["name"]
        signature = re.sub(rf"^(?:(?:{_NOISE})\s+)*", "", self.main["signature"])
        if self.is_type:
            return clip(re.sub(rf"^(?:record |ref )?{self.main['kind']} ", "", signature).split(" where ")[0], 150)
        if self.main["kind"] == "member":
            return self.name
        return clip(re.sub(rf"(?<![\w.]){re.escape(self.main['name'])}(?=\W|$)", self.name, signature, count=1).replace("( ", "("), 170)

    def line(self) -> str:
        return f"{self.where}  {self.main['kind']} {self.title}" + (f" | {clip(self.doc, 150)}" if self.doc else "")

    def data(self) -> dict:
        return {
            "name": self.name, "kind": self.main["kind"], "path": self.main["path"], "line": self.main["line"], "first": self.main["first"],
            "last": self.main["last"], "signature": self.main["signature"], "doc": self.doc,
            **({"parts": [f"{p['path']}:{p['line']}" for p in self.parts]} if len(self.parts) > 1 else {}),
        }


_NOISE = "public|internal|private|protected|static|readonly|sealed|virtual|override|abstract|async|unsafe|new|extern|volatile|const|partial|event"


def clip(text: str, width: int) -> str:
    return text if len(text) <= width else text[: width - 3].rstrip() + "..."


def arity(row) -> int:
    generic = re.search(rf"\b{re.escape(row['name'])}\s*<([^>]*)>", row["signature"])
    return generic.group(1).count(",") + 1 if generic else 0


def parameters(signature: str) -> list[str]:
    """The parameter list of a method signature, one string each."""
    opened = signature.find("(")
    if opened < 0:
        return []
    depth, start, found = 0, opened + 1, []
    for i, c in enumerate(signature[opened:], opened):
        depth += (c in "(<[") - (c in ")>]")
        if depth == 0 or c == "," and depth == 1:
            found.append(signature[start:i].strip())
            start = i + 1
        if depth == 0:
            break
    return [p for p in found if p]


class Symbols:
    def __init__(self, index: Index):
        self.index = index
        self.repo = index.repo
        self.db = index.db

    # ---- looking up --------------------------------------------------------------------------------------------

    def group(self, rows) -> list[Symbol]:
        """Joins the parts of partial types."""
        groups: dict = {}
        for row in rows:
            key = (row["namespace"], row["container"], row["name"], arity(row)) if row["kind"] in TYPES else row["id"]
            groups.setdefault(key, []).append(row)
        for parts in groups.values():
            parts.sort(key=lambda r: (r["path"].rsplit("/", 1)[-1] != r["name"] + ".cs", not r["doc"], r["path"], r["line"]))
        return [Symbol(parts) for parts in groups.values()]

    def by_ids(self, ids) -> list[Symbol]:
        ids = list(dict.fromkeys(ids))
        rows = [r for i in range(0, len(ids), 900) for r in self.db.execute(f"select * from symbols where id in ({','.join('?' * len(ids[i:i + 900]))})", ids[i : i + 900])]
        order = {d: n for n, d in enumerate(ids)}
        return self.group(sorted(rows, key=lambda r: order[r["id"]]))

    def whole(self, symbol: Symbol) -> Symbol:
        """The same type with all its parts, when it was reached through one of them."""
        if not symbol.is_type:
            return symbol
        rows = self.db.execute("select * from symbols where name = ? and container = ? and namespace = ? and kind = ?", tuple(symbol.main[c] for c in ("name", "container", "namespace", "kind")))
        return next(s for s in self.group(rows) if symbol.main["id"] in s.ids)

    def at(self, path: str, line: int) -> Symbol | None:
        """The innermost declaration that covers a line; one declared on that very line wins."""
        row = self.db.execute(
            "select * from symbols where path = ? and first <= ? and last >= ? order by line != ?, last - first, kind in ('field','const') limit 1",
            (path, line, line, line),
        ).fetchone()
        return self.whole(Symbol([row])) if row else None

    def path(self, text: str) -> str | None:
        """The repo path a file name or path stands for, or None when it is not one."""
        text = text.replace("\\", "/").removeprefix("./")
        if text.startswith(str(self.repo.root)):
            text = text[len(str(self.repo.root)) + 1 :]
        if (self.repo.root / text).is_file():
            return text
        if "." not in text.rsplit("/", 1)[-1] or " " in text:
            return None
        hits = [r["path"] for r in self.db.execute("select path from files where path = ? or path like ? escape '\\'", (text, "%/" + text.replace("_", "\\_")))]
        if len(hits) > 1:
            raise BsError(f"'{text}' names several files:\n  " + "\n  ".join(hits))
        return hits[0] if hits else None

    def resolve(self, text: str) -> list[Symbol]:
        """All declarations a name stands for: overloads, or same-named things in several places. Empty when none."""
        text = text.strip()
        located = re.fullmatch(r"(.+\.\w+):(\d+)(?:-\d+)?", text)
        if located:
            path = self.path(located.group(1))
            if path is None:
                raise BsError(f"no file '{located.group(1)}'")
            found = self.at(path, int(located.group(2)))
            return [found] if found else []
        named = re.fullmatch(r"(?:global::)?(?P<name>[\w.~]+)(?P<generic><.*>)?(?:\((?P<parameters>.*)\))?", text)
        if not named:
            return []
        qualifier, _, name = named.group("name").rpartition(".")
        for exact in (True, False):
            rows = [r for r in self.db.execute(f"select * from symbols where name = ? collate nocase and kind not in {GUIDE_KINDS}", (name.lstrip("~"),)) if self._fits(r, qualifier, name.lstrip("~"), exact)]
            if named.group("parameters") is not None:
                rows = [r for r in rows if self._takes(r, named.group("parameters"))]
            if rows:
                types = [r for r in rows if r["kind"] != "ctor"]  # a constructor shares its type's name: the type is meant
                return self.order(self.group(types or rows))
        return []

    @staticmethod
    def _fits(row, qualifier: str, name: str, exact: bool) -> bool:
        full = ".".join(filter(None, (row["namespace"], row["container"], row["name"])))
        wanted = f"{qualifier}.{name}" if qualifier else name
        if not exact:
            full, wanted = full.lower(), wanted.lower()
        return full == wanted or full.endswith("." + wanted)

    @staticmethod
    def _takes(row, wanted: str) -> bool:
        have, want = parameters(row["signature"]), parameters(f"({wanted})")
        return len(have) == len(want) and all(re.search(rf"(?<!\w){re.escape(w.split()[0].split('.')[-1])}(?!\w)", h) for w, h in zip(want, have))

    @staticmethod
    def order(symbols: list[Symbol]) -> list[Symbol]:
        return sorted(symbols, key=lambda s: (s.main["path"].startswith("tests/"), not s.is_type, s.main["path"], s.main["line"]))

    def need(self, text: str) -> list[Symbol]:
        """resolve(), or an error that says what was probably meant. Never a silent zero."""
        found = self.resolve(text)
        if found:
            return found
        qualifier, _, name = re.sub(r"[(<].*", "", text).rpartition(".")
        if qualifier:
            inherited = [m for owner in self.resolve(qualifier) for m in self.inherited(owner, name)]
            if inherited:
                return self.order(inherited)
        names = [r["name"] for r in self.db.execute(f"select distinct name from decls where kind not in {GUIDE_KINDS}")]
        close = [n for n in names if name.lower() in n.lower()][:400] or difflib.get_close_matches(name, names, 6, 0.75)
        close = sorted(close, key=lambda n: -difflib.SequenceMatcher(None, n.lower(), name.lower()).ratio())[:8]
        hint = f"; close names: {', '.join(close)}" if close else ""
        raise BsError(f"nothing is declared as '{text}'{hint}. Try: bs find \"{' '.join(filter(None, (qualifier, name)))}\"")

    def one(self, text: str) -> Symbol:
        """need(), for commands that must know exactly which symbol is meant."""
        found = self.need(text)
        if len(found) > 1:
            raise BsError(f"'{text}' stands for {len(found)} declarations; name one by its position:\n  " + "\n  ".join(s.line() for s in found[:30]))
        return found[0]

    # ---- relations ---------------------------------------------------------------------------------------------

    def bases(self, symbol: Symbol) -> list[Symbol]:
        rows = self.db.execute(f"select target from refs where kind = 'b' and source in ({_marks(symbol.ids)})", symbol.ids)
        return [self.whole(s) for s in self.by_ids(r["target"] for r in rows)]

    def inherited(self, owner: Symbol, name: str, seen: set | None = None) -> list[Symbol]:
        """Members called name that a type gets from its base types."""
        seen = seen if seen is not None else set()
        for base in self.bases(owner):
            if base.main["id"] in seen:
                continue
            seen.add(base.main["id"])
            found = [m for m in self.members(base) if m.main["name"] == name] or self.inherited(base, name, seen)
            if found:
                return found
        return []

    def members(self, owner: Symbol) -> list[Symbol]:
        rows = self.db.execute("select * from symbols where container = ? and namespace = ? order by path, line, first", (owner.name, owner.main["namespace"]))
        return self.group(rows)

    def related(self, symbol: Symbol, kinds: str = "vi") -> tuple[list[Symbol], list[Symbol]]:
        """(members this one overrides or implements, members that override or implement this one)."""
        marks = ",".join(f"'{k}'" for k in kinds)
        up = self.db.execute(f"select target from refs where kind in ({marks}) and source in ({_marks(symbol.ids)})", symbol.ids)
        down = self.db.execute(f"select source from refs where kind in ({marks}) and target in ({_marks(symbol.ids)})", symbol.ids)
        return self.by_ids(r["target"] for r in up), self.by_ids(r["source"] for r in down)

    def uses_of(self, symbol: Symbol, kinds: str = "cgrwusntoa"):
        """References to a symbol as rows: kind, path, line, source. A type's constructors count as the type."""
        ids = list(symbol.ids)
        if symbol.is_type:
            ids += [r["id"] for r in self.db.execute("select id from decls where kind = 'ctor' and container = ? and namespace = ?", (symbol.name, symbol.main["namespace"]))]
        marks = ",".join(f"'{k}'" for k in kinds)
        return self.db.execute(
            f"select distinct refs.kind, files.path, refs.line, refs.source, files.area from refs join files on files.id = refs.file "
            f"where refs.kind in ({marks}) and target in ({_marks(ids)}) order by files.path like 'tests/%', files.path, refs.line",
            ids,
        ).fetchall()

    # ---- text --------------------------------------------------------------------------------------------------

    @lru_cache(maxsize=256)
    def lines(self, path: str) -> list[str]:
        return self.repo.read(path).split("\n")

    def text(self, path: str, line: int) -> str:
        lines = self.lines(path)
        return lines[line - 1].strip() if 0 < line <= len(lines) else ""

    @cached_property
    def names(self) -> dict[int, str]:
        """Display name of every declaration, for lists of enclosing members."""
        return {r["id"]: f"{r['container']}.{r['name']}" if r["container"] else r["name"] for r in self.db.execute("select id, container, name from decls")}


def _marks(values: list) -> str:
    return ",".join("?" * len(values))
