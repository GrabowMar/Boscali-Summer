"""What every command gets (the repo and its index, opened on first use) and what every command returns."""

from __future__ import annotations

from dataclasses import dataclass, field
from functools import cached_property
from typing import Any

from .engine import Engine
from .index import Index
from .repo import BsError, Repo, find_root
from .search import Search
from .symbols import Symbol, Symbols


@dataclass
class Result:
    lines: list[str] = field(default_factory=list)
    data: Any = None  # what --json prints
    ok: bool = True  # False makes the exit code 1


class Kit:
    def __init__(self, root: str | None = None):
        self.repo = Repo(find_root(root))

    @cached_property
    def engine(self) -> Engine:
        return Engine(self.repo)

    @cached_property
    def index(self) -> Index:
        index = Index(self.repo, self.engine)
        index.refresh()
        return index

    @cached_property
    def symbols(self) -> Symbols:
        return Symbols(self.index)

    @cached_property
    def search(self) -> Search:
        return Search(self.symbols)

    @cached_property
    def linked(self) -> bool:
        """True once references are resolved; False on a machine without a .NET SDK."""
        return self.index.link()

    def db_types(self, path: str) -> list[Symbol]:
        """The top-level types a file declares, partial ones with all their parts."""
        rows = self.index.db.execute("select * from symbols where path = ? and container = '' and kind in ('class','struct','interface','enum','record','delegate') order by line", (path,)).fetchall()
        return [self.symbols.whole(Symbol([r])) for r in rows]

    def need_links(self) -> None:
        if not self.linked:
            raise BsError("this needs references resolved by Roslyn, and there is no .NET SDK 8 or later here: see 'bs doctor'")


def capped(lines: list[str], limit: int) -> list[str]:
    """The first lines, ending with how to get the rest. A limit of 0 keeps everything."""
    if not limit or len(lines) <= limit:
        return lines
    return [*lines[:limit], f"INCOMPLETE: {len(lines) - limit} more line(s); add --limit 0 for all"]


def plural(count: int, noun: str) -> str:
    if noun.endswith("y") and noun[-2] not in "aeo":
        noun, count = noun[:-1] + ("y" if count == 1 else "ie"), count
    return f"{count} {noun}" + ("" if count == 1 else "es" if noun.endswith(("s", "ch", "x")) else "s")
