"""Ranked search over names, comments, signatures, code words, guides and the glossary."""

from __future__ import annotations

import math
import re
from functools import cached_property

from .index import split_words
from .symbols import Symbol, Symbols

_STOP = set(
    "a an and are as at be been by can did do does for from get gets has have how i if in into is it its me my of on or our that the their them then there "
    "they this to us was we were what when where which who whose why will with you your code class file method function".split()
)
# Irregular verbs, which the stemmer cannot reduce.
_IRREGULAR = dict(
    pair.split(":") for pair in
    "sent:send shown:show drawn:draw lost:lose held:hold flown:fly flew:fly shot:shoot left:leave kept:keep built:build broke:break broken:break fell:fall "
    "fallen:fall sold:sell bought:buy spent:spend thrown:throw hidden:hide chosen:choose driven:drive struck:strike stuck:stick won:win ran:run gone:go "
    "given:give taken:take spoken:speak heard:hear seen:see made:make told:tell".split()
)
# How much a word says about a declaration, by where it occurs. Weights are deliberately plain: tuning finer than this fits noise.
_COLUMNS = {"name": 5.0, "container": 4.0, "doc": 3.0, "path": 2.0, "signature": 2.0, "body": 1.2}
_KINDS = {"class": 1.5, "struct": 1.4, "interface": 1.4, "record": 1.4, "enum": 1.0, "ctor": 0.8, "term": 1.2, "task": 1.5, "section": 0.7, "property": 0.6, "field": 0.6, "const": 0.6, "member": 0.5}
_SATURATION, _LENGTH, _COVERAGE = 2.5, 0.75, 2.0
_PREFIX, _SYNONYM, _TESTS = 0.7, 0.8, 0.5


class Search:
    def __init__(self, symbols: Symbols):
        self.symbols = symbols
        self.db = symbols.db

    @cached_property
    def synonyms(self) -> dict[str, set[str]]:
        """Glossary aliases: a word it lists under _Avoid_ or _Code_ leads to the words of its term, and a term to its code names."""
        found: dict[str, set[str]] = {}
        for row in self.db.execute("select name, first, last from symbols where kind = 'term'"):
            entry = " ".join(self.symbols.lines("GLOSSARY.md")[row["first"] - 1 : row["last"]])
            term = set(_content(row["name"]))
            for label, both_ways in (("Avoid", False), ("Code", True)):
                listed = re.search(rf"_{label}_:\s*([^_]+)", entry)
                for phrase in re.split(r"[,;.]", listed.group(1)) if listed else ():
                    alias = set(_content(phrase))
                    for word in alias - term:
                        found.setdefault(word, set()).update(term)
                    for word in term - alias if both_ways else ():
                        found.setdefault(word, set()).update(alias)
        return found

    @cached_property
    def totals(self) -> tuple[int, float]:
        return tuple(self.db.execute("select count(*), avg(size) from decls").fetchone())

    def find(self, query: str, scope: str = "", kinds: set[str] | None = None, limit: int = 15) -> list[Symbol]:
        wanted, scores = "1", {}
        values: list = []
        if scope:
            wanted, values = "(path = ? or path like ?)", [scope, scope.rstrip("/") + "/%"]
        if kinds:
            wanted += f" and kind in ({','.join('?' * len(kinds))})"
            values += sorted(kinds)
        rows = {}
        for row, score in [*self._by_name(query, wanted, values), *self._by_words(query, wanted, values)]:
            score *= _KINDS.get(row["kind"], 1.0) * (_TESTS if row["path"].startswith("tests/") else 1.0)
            scores[row["id"]] = scores.get(row["id"], 0.0) + score
            rows[row["id"]] = row
        best = sorted(rows.values(), key=lambda r: (-scores[r["id"]], r["path"], r["line"]))
        return self.symbols.group(best[: limit * 4])[:limit]

    def _by_name(self, query: str, wanted: str, values: list):
        """An identifier typed as it is spelled: the exact name first, then names that contain it."""
        name = query.strip().rsplit(".", 1)[-1]
        if not re.fullmatch(r"\w{2,}", name):
            return
        for row in self.db.execute(f"select * from symbols where name = ? collate nocase and {wanted}", (name, *values)):
            yield row, 120 if row["name"] == name else 90
        like = "%" + name.replace("_", "\\_") + "%"
        for row in self.db.execute(f"select * from symbols where name like ? escape '\\' and name != ? collate nocase and {wanted} order by length(name) limit 300", (like, name, *values)):
            yield row, 40 * len(name) / len(row["name"])

    def _by_words(self, query: str, wanted: str, values: list):
        """BM25 over weighted fields: rare words count more, and a row that misses words of the query falls back fast."""
        words = list(dict.fromkeys(_content(query)))
        count, average = self.totals
        weights: list[dict[int, float]] = [self._occurrences(w) for w in words]
        rarity = [math.log(1 + (count - len(w) + 0.5) / (len(w) + 0.5)) for w in weights]
        candidates = set().union(*weights) if weights else set()
        sizes = dict(self.db.execute("select id, size from decls").fetchall()) if len(candidates) > 2000 else {i: self.db.execute("select size from decls where id = ?", (i,)).fetchone()[0] for i in candidates}
        totals = {}
        for i in candidates:
            damping = _SATURATION * (1 - _LENGTH + _LENGTH * sizes[i] / average)
            score = found = 0.0
            for occurrences, rare in zip(weights, rarity):
                weight = occurrences.get(i)
                if weight:
                    score += rare * weight / (weight + damping)
                    found += rare
            totals[i] = score * (found / sum(rarity)) ** _COVERAGE
        best = sorted(totals, key=totals.get, reverse=True)[:1500]
        for n in range(0, len(best), 500):
            chunk = best[n : n + 500]
            for row in self.db.execute(f"select * from symbols where id in ({','.join('?' * len(chunk))}) and {wanted}", (*chunk, *values)):
                yield row, totals[row["id"]]

    def _occurrences(self, word: str) -> dict[int, float]:
        """Every row the word occurs in, with the summed weight of the fields that hold it."""
        forms = {word: 1.0, _IRREGULAR.get(word, word): 1.0}
        for other in self.synonyms.get(word, ()):
            forms.setdefault(other, _SYNONYM)
        found: dict[int, float] = {}
        for column, weight in _COLUMNS.items():
            best: dict[int, float] = {}
            for form, factor in forms.items():
                for expression, part in ((f'{column}: "{form}" *', _PREFIX if len(form) > 3 else 0), (f'{column}: "{form}"', 1.0)):
                    if part:
                        for (i,) in self.db.execute("select rowid from words where words match ?", (expression,)):
                            best[i] = max(best.get(i, 0.0), factor * part)
            for i, strength in best.items():
                found[i] = found.get(i, 0.0) + weight * strength
        return found


def _content(text: str) -> list[str]:
    """The words of a query that carry meaning, humps split, in lower case."""
    words = [w.lower() for token in re.findall(r"[A-Za-z_]\w*|\d\w*", text) for w in split_words(token).split()]
    return [w for w in words if w not in _STOP] or words
