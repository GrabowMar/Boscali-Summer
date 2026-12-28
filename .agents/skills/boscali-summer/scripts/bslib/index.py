"""The index: every declaration, the words around it, and who uses what, kept fresh in one SQLite file."""

from __future__ import annotations

import hashlib
import re
import sqlite3
import sys
from contextlib import contextmanager
from functools import lru_cache
from pathlib import Path

from . import csharp
from .engine import Engine
from .repo import Repo

_SCHEMA = """
create table files(id integer primary key, path text unique, size int, mtime int, digest text, area text, linked int default 0);
create table decls(id integer primary key, file int, key text, kind text, name text, container text, namespace text,
                   signature text, modifiers text, attributes text, doc text, line int, first int, last int, size int);
create index decls_name on decls(name collate nocase);
create index decls_file on decls(file, line);
create index decls_container on decls(container, namespace);
create virtual table words using fts5(name, doc, container, signature, path, body, tokenize='porter unicode61', detail=column);
create table refs(kind text, source int, file int, line int, target int);
create index refs_target on refs(target);
create index refs_source on refs(source);
create index refs_file on refs(file);
create table outside(kind text, source int, file int, line int, type text, member text);
create index outside_name on outside(member, type);
create index outside_type on outside(type);
create index outside_source on outside(source);
create index outside_file on outside(file);
create table appeared(name text);
create view symbols as select decls.*, files.path, files.area from decls join files on files.id = decls.file;
"""
_COLUMNS = "file,key,kind,name,container,namespace,signature,modifiers,attributes,doc,line,first,last,size"
_WORD = re.compile(r"[A-Za-z_]\w*|\d+")
_HUMPS = re.compile(r"[A-Z]+(?![a-z])\d*|[A-Z][a-z]+\d*|[a-z]+\d*|\d+[A-Za-z]*")
_HEADING = re.compile(r"^(#{1,6})\s+(.+?)\s*$", re.MULTILINE)
_TERM = re.compile(r"^\*\*([^*]+)\*\*[^\n]*(?:\n(?!\*\*|#).+)*", re.MULTILINE)
_TASKS = "Where to change what"  # the heading whose table rows are answers of their own
_ROW = re.compile(r"^\|(?!\s*:?-)\s*(.+?)\s*\|\s*(.+?)\s*\|\s*$", re.MULTILINE)


@lru_cache(maxsize=None)
def split_words(identifier: str) -> str:
    """'OnServerAuthenticated' becomes 'on server authenticated onserverauthenticated', so both spellings are found."""
    humps = _HUMPS.findall(identifier.replace("_", " "))
    return " ".join(humps + [identifier]) if len(humps) > 1 else identifier


def words_of(text: str) -> str:
    return " ".join(map(split_words, dict.fromkeys(_WORD.findall(text))))


def _code_rows(path: str, text: str) -> list[tuple[tuple, tuple]]:
    """(declaration columns without the file, search columns) for each declaration of a C# file."""
    rows, seen = [], {}
    where = words_of(path.removeprefix("src/").removesuffix(".cs"))
    for d in csharp.scan(text):
        key = f"{d.namespace}|{d.container}|{d.name}|{d.signature}"
        seen[key] = seen.get(key, 0) + 1
        key = hashlib.sha1(f"{key}|{seen[key]}".encode()).hexdigest()[:16]
        body = "" if d.is_type and d.kind not in ("delegate", "enum") else words_of(text[d.body[0] : d.body[1]])
        search = (split_words(d.name), words_of(d.doc), words_of(d.container), words_of(d.signature), where, body)
        columns = (key, d.kind, d.name, d.container, d.namespace, d.signature, d.modifiers, d.attributes, d.doc, d.line, d.start, d.end, sum(map(len, search)))
        rows.append((columns, search))
    return rows


def _plain(markdown: str) -> str:
    return " ".join(re.sub(r"[`*]|\]\([^)]*\)|\[", "", markdown).split())


def _doc_rows(path: str, text: str) -> list[tuple[tuple, tuple]]:
    """The same for a guide: a row per section, per glossary term and per line of a "Where to change what" table."""
    pattern, kind = (_TERM, "term") if path == "GLOSSARY.md" else (_HEADING, "section")
    marks = list(pattern.finditer(text))
    rows = []
    for i, m in enumerate(marks):
        end = m.end() if kind == "term" else marks[i + 1].start() if i + 1 < len(marks) else len(text)
        name = m.group(1) if kind == "term" else m.group(2)
        body = text[m.start() : end]
        line = text.count("\n", 0, m.start()) + 1
        if name == _TASKS:
            for row in list(_ROW.finditer(body))[1:]:  # the first is the table's head
                task, place, at = _plain(row.group(1)), _plain(row.group(2)), line + body.count("\n", 0, row.start())
                search = (words_of(task), words_of(place), "", "", words_of(path), "")
                rows.append(((f"{task}|{at}", "task", task, "", "", task, "", "", place, at, at, at, sum(map(len, search))), search))
            body = _ROW.sub("", body)
        summary = _plain(body[len(m.group().split("\n")[0]) if kind == "section" else 0 :])[:240]
        search = (words_of(name), words_of(summary), "", "", words_of(path), words_of(body))
        rows.append(((f"{name}|{line}", kind, name, "", "", name, "", "", summary, line, line, line + body.rstrip().count("\n"), sum(map(len, search))), search))
    return rows


class Index:
    def __init__(self, repo: Repo, engine: Engine):
        self.repo = repo
        self.engine = engine
        code = b"".join(p.read_bytes() for p in (Path(__file__), Path(csharp.__file__)))
        version = int.from_bytes(hashlib.sha1(code).digest()[:3], "big")
        path = repo.cache / "index.sqlite"
        self.db = self._open(path)
        if self.db.execute("pragma user_version").fetchone()[0] != version:
            with self._writing():
                if self.db.execute("pragma user_version").fetchone()[0] != version:
                    for kind, name in self.db.execute("select type, name from sqlite_master where name not like 'words_%' and name not like 'sqlite_%'").fetchall():
                        self.db.execute(f"drop {kind} if exists {name}")
                    for statement in _SCHEMA.split(";\n"):
                        self.db.execute(statement)
                    self.db.execute(f"pragma user_version = {version}")
        self._fresh = False

    @staticmethod
    def _open(path: Path) -> sqlite3.Connection:
        db = sqlite3.connect(path, timeout=300, isolation_level=None)
        db.row_factory = sqlite3.Row
        db.execute("pragma journal_mode = wal")
        db.execute("pragma synchronous = off")  # a cache: a crash costs one rebuild
        return db

    @contextmanager
    def _writing(self):
        """One writer at a time; others wait here and then find the work done."""
        self.db.execute("begin immediate")
        try:
            yield
        except BaseException:
            self.db.execute("rollback")
            raise
        self.db.execute("commit")

    # ---- declarations and words --------------------------------------------------------------------------------

    def refresh(self) -> None:
        """Brings declarations and search words up to date with the files on disk."""
        if self._fresh:
            return
        self._fresh = True
        if self._stale():
            with self._writing():
                stale = self._stale()
                if len(stale) > 300:
                    print("indexing the source tree, a few seconds, once ...", file=sys.stderr, flush=True)
                self._update(stale)

    def _stale(self) -> dict[str, tuple[int, int] | None]:
        """Paths whose size or time changed, with the new values; None for a deleted file."""
        known = {r["path"]: (r["size"], r["mtime"]) for r in self.db.execute("select path, size, mtime from files")}
        stale: dict[str, tuple[int, int] | None] = {}
        for path in [*self.repo.files, *self.repo.docs]:
            stat = (self.repo.root / path).stat()
            if known.pop(path, None) != (stat.st_size, stat.st_mtime_ns):
                stale[path] = (stat.st_size, stat.st_mtime_ns)
        stale.update(dict.fromkeys(known))
        return stale

    def _update(self, stale: dict[str, tuple[int, int] | None]) -> None:
        first_run = self.db.execute("select 1 from files limit 1").fetchone() is None
        jobs, digests = [], {}
        for path, stat in stale.items():
            row = self.db.execute("select id, digest from files where path = ?", (path,)).fetchone()
            if stat is None:
                self._replace(row["id"], path, [], first_run)
                self.db.execute("delete from refs where file = ?", (row["id"],))
                self.db.execute("delete from outside where file = ?", (row["id"],))
                self.db.execute("delete from files where id = ?", (row["id"],))
                continue
            text = self.repo.read(path)
            digests[path] = hashlib.sha1(text.encode("utf-8", "replace")).hexdigest()
            if row and row["digest"] == digests[path]:
                self.db.execute("update files set size = ?, mtime = ? where id = ?", (*stat, row["id"]))
            else:
                jobs.append((path, text))
        for path, text in jobs:
            self.db.execute(
                "insert into files(path, size, mtime, digest, area) values(?,?,?,?,?) on conflict(path) do update "
                "set size = excluded.size, mtime = excluded.mtime, digest = excluded.digest, linked = 0",
                (path, *stale[path], digests[path], self.repo.area(path)),
            )
            file = self.db.execute("select id from files where path = ?", (path,)).fetchone()[0]
            self._replace(file, path, _code_rows(path, text) if path.endswith(".cs") else _doc_rows(path, text), first_run)

    def _replace(self, file: int, path: str, rows: list[tuple[tuple, tuple]], first_run: bool) -> None:
        """Swaps a file's declarations, keeping the ids of those that did not change so references to them stay valid."""
        old = {} if first_run else {r["key"]: r for r in self.db.execute("select id, key, kind from decls where file = ?", (file,))}
        for columns, search in rows:
            kept = old.pop(columns[0], None)
            if kept:
                self.db.execute("update decls set attributes = ?, doc = ?, line = ?, first = ?, last = ?, size = ? where id = ?", (*columns[7:], kept["id"]))
                self.db.execute("delete from words where rowid = ?", (kept["id"],))
                decl = kept["id"]
            else:
                decl = self.db.execute(f"insert into decls({_COLUMNS}) values({','.join('?' * 14)})", (file, *columns)).lastrowid
                if not first_run and path.endswith(".cs"):
                    self.db.execute("insert into appeared values(?)", (columns[2],))
            self.db.execute("insert into words(rowid, name, doc, container, signature, path, body) values(?,?,?,?,?,?,?)", (decl, *search))
        for gone in old.values():
            # What used a vanished declaration may now mean something else, and a changed type header can rebind anything.
            if gone["kind"] in ("class", "struct", "interface", "record"):
                self.db.execute("update files set linked = 0")
            self.db.execute("update files set linked = 0 where id in (select file from refs where target = ?)", (gone["id"],))
            self.db.execute("delete from refs where target = ? or source = ?", (gone["id"], gone["id"]))
            self.db.execute("delete from outside where source = ?", (gone["id"],))
            self.db.execute("delete from decls where id = ?", (gone["id"],))
            self.db.execute("delete from words where rowid = ?", (gone["id"],))

    # ---- who uses what -----------------------------------------------------------------------------------------

    def link(self) -> bool:
        """Brings references up to date through the Roslyn helper. False when this machine has no .NET SDK."""
        self.refresh()
        if not self._unlinked():
            return True
        if not self.engine.available:
            return False
        with self._writing():
            dirty = self._unlinked()
            names = {r["name"] for r in self.db.execute("select distinct name from appeared")}
            if len(dirty) > 300:
                print("resolving references with Roslyn, about 20 seconds, once ...", file=sys.stderr, flush=True)
            elif names:
                word = re.compile(r"\b(?:" + "|".join(map(re.escape, names)) + r")\b")
                dirty |= {p for p in self.repo.compiled if p not in dirty and word.search(self.repo.read(p))}
            if dirty:
                self._link(dirty)
            self.db.execute("delete from appeared")
        return True

    def _unlinked(self) -> set[str]:
        compiled = set(self.repo.compiled)
        return {r["path"] for r in self.db.execute("select path from files where linked = 0")} & compiled

    def _link(self, dirty: set[str]) -> None:
        everything = len(dirty) > 0.7 * len(self.repo.compiled)
        found = self.engine.call("refs", self.repo.compiled, only_from=None if everything else dirty)
        ids = {r["path"]: r["id"] for r in self.db.execute("select path, id from files")}
        if everything:
            self.db.execute("delete from refs")
            self.db.execute("delete from outside")
        else:
            self.db.executemany("delete from refs where file = ?", [(ids[p],) for p in dirty])
            self.db.executemany("delete from outside where file = ?", [(ids[p],) for p in dirty])
        at = {(r["file"], r["line"], r["name"]): r["id"] for r in self.db.execute("select id, file, line, name from decls")}
        files: dict[str, int] = {}
        decls: dict[str, int | None] = {}
        refs, outside = [], []
        for line in found.splitlines():
            c = line.split("\t")
            if c[0] == "R":
                refs.append((c[1], c[2], files[c[3]], int(c[4]), c[5]))
            elif c[0] == "X":
                outside.append((c[1], c[2], files[c[3]], int(c[4]), c[5], c[6]))
            elif c[0] == "D":
                decls[c[1]] = at.get((files[c[2]], int(c[3]), c[4]))
            else:
                files[c[1]] = ids[c[2]]
        self.db.executemany("insert into refs values(?,?,?,?,?)", ((k, decls.get(s), f, l, decls[t]) for k, s, f, l, t in refs if decls.get(t)))
        self.db.executemany("insert into outside values(?,?,?,?,?,?)", ((k, decls.get(s), f, l, t, m) for k, s, f, l, t, m in outside))
        self.db.executemany("update files set linked = 1 where path = ?", [(p,) for p in dirty])
