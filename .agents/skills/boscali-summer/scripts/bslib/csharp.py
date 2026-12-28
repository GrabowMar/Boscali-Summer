"""Declarations in C# source, found without a compiler: fast, always available, and checked against Roslyn by the self-test."""

from __future__ import annotations

import re
from bisect import bisect_right
from dataclasses import dataclass

DEFINES = {"TRACE", "RELEASE", "NETSTANDARD", "NETSTANDARD2_1", "NETSTANDARD2_1_OR_GREATER"}
MODIFIERS = (
    "public|internal|private|protected|static|sealed|abstract|partial|readonly|new|unsafe|virtual|override|async|extern|volatile|const|required|ref|file|implicit|explicit"
)
_START = re.compile(r'//|/\*|\$+"""|"""|(?:\$@|@\$)"|\$"|@"|"|\'(?:\\.[^\']*|[^\'\\])\'|^[ \t]*#\w+', re.MULTILINE)
_BRACES = re.compile(r"[{}]")
_SPACE = re.compile(r"\s*")
_MODS = re.compile(rf"(?:(?:{MODIFIERS})\s+)*")
_TYPE = re.compile(r"(?P<kind>record\s+struct|record\s+class|class|struct|interface|enum|record)\s+(?P<name>[A-Za-z_]\w*)")
_DELEGATE = re.compile(r"delegate\s+[^(;]*?(?P<name>[A-Za-z_]\w*)\s*(?:<[^()]*?>)?\s*\(")
_LAST_NAME = re.compile(r"~?[A-Za-z_]\w*\s*$")
_OPERATOR = re.compile(r"\boperator\s+(?:checked\s+)?(?P<op>\S.*?)\s*$", re.DOTALL)
_NAMESPACE = re.compile(r"\bnamespace\s+([\w.]+)\s*([;{])")
_STOP = re.compile(r"[;{(\[=}]")
_CLOSERS = {"(": ")", "[": "]"}


@dataclass
class Decl:
    kind: str  # class struct interface enum record delegate | method ctor property field const event indexer operator member
    name: str
    container: str  # "Outer.Inner" for a member or nested type, "" for a top-level type
    signature: str
    modifiers: str
    line: int  # of the name
    start: int  # first line, comments and attributes included
    end: int
    doc: str
    attributes: str
    body: tuple[int, int] = (0, 0)  # character range, for reading the source or its words
    namespace: str = ""

    @property
    def is_type(self) -> bool:
        return self.kind in ("class", "struct", "interface", "enum", "record", "delegate")


def _name_at_end(header: str) -> tuple[str, int] | None:
    """The name a declaration header ends with, type parameters aside, and where it starts."""
    end = len(header.rstrip())
    if header[end - 1 : end] == ">":
        depth = 0
        for end in range(end - 1, -1, -1):
            depth += {">": 1, "<": -1}.get(header[end], 0)
            if depth == 0:
                break
    m = _LAST_NAME.search(header[:end])
    return (m.group().strip(), m.start()) if m else None


def _interpolated_end(text: str, i: int, verbatim: bool) -> int:
    """End of an interpolated string whose opening quote is at i. Holes may hold strings of their own."""
    i += 1
    depth = 0
    while i < len(text):
        c = text[i]
        if depth == 0:
            if c == '"':
                if verbatim and text[i + 1 : i + 2] == '"':
                    i += 2
                    continue
                return i + 1
            if c == "\\" and not verbatim:
                i += 2
                continue
            if c == "{":
                if text[i + 1 : i + 2] == "{":
                    i += 2
                    continue
                depth = 1
            elif c == "\n" and not verbatim:
                return i
        elif c in "{}":
            depth += 1 if c == "{" else -1
        elif c == '"' or c in "$@" and text[i + 1 : i + 2] in ('"', "$", "@"):
            m = _START.match(text, i)
            if m:
                i = _token_end(text, m)
                continue
        elif c == "'":
            m = _START.match(text, i)
            if m:
                i = m.end()
                continue
        i += 1
    return i


def _token_end(text: str, m: re.Match) -> int:
    """End of the comment, string or character that starts at m."""
    token, i = m.group(), m.end()
    if token == "//":
        end = text.find("\n", i)
        return len(text) if end < 0 else end
    if token == "/*":
        end = text.find("*/", i)
        return len(text) if end < 0 else end + 2
    if token.endswith('"""'):
        while text[i : i + 1] == '"':
            i += 1
        quotes = '"' * (i - m.start() - (len(token) - 3))
        end = text.find(quotes, i)
        return len(text) if end < 0 else end + len(quotes)
    if token == '"':
        while i < len(text) and text[i] not in '"\n':
            i += 2 if text[i] == "\\" else 1
        return min(i + 1, len(text))
    if token == '@"':
        while True:
            end = text.find('"', i)
            if end < 0:
                return len(text)
            if text[end + 1 : end + 2] != '"':
                return end + 1
            i = end + 2
    if token.startswith("'"):
        return i
    return _interpolated_end(text, i - 1, "@" in token)


def _directive(line: str, stack: list[list[bool]]) -> None:
    """Follows #if ... #endif. Each stack entry is [this branch is active, an earlier branch was]."""
    word, _, rest = line.strip()[1:].strip().partition(" ")
    if word == "if" or word == "elif":
        rest = rest.split("//")[0]
        expression = re.sub(r"[A-Za-z_]\w*", lambda m: str(m.group() in DEFINES or m.group() == "true"), rest)
        value = bool(eval(expression.replace("&&", " and ").replace("||", " or ").replace("!", " not ") or "False", {"__builtins__": {}}))
        if word == "if":
            stack.append([value, value])
        elif stack:
            stack[-1] = [value and not stack[-1][1], value or stack[-1][1]]
    elif word == "else" and stack:
        stack[-1] = [not stack[-1][1], True]
    elif word == "endif" and stack:
        stack.pop()


def mask(text: str, keep_strings: bool = False) -> str:
    """The same text with comments, strings and inactive #if branches blanked out. Offsets and lines stay the same."""
    out: list[str] = []
    pos = 0
    stack: list[list[bool]] = []

    def blank(a: int, b: int) -> None:
        piece = text[a:b]
        out.append(" " * len(piece) if "\n" not in piece else re.sub(r"[^\n]", " ", piece))

    while True:
        m = _START.search(text, pos)
        if m is None:
            break
        active = all(s[0] for s in stack)
        out.append(text[pos : m.start()]) if active else blank(pos, m.start())
        if m.group().lstrip().startswith("#"):
            end = text.find("\n", m.end())
            end = len(text) if end < 0 else end
            _directive(text[m.start() : end], stack)
        else:
            end = _token_end(text, m)
        keep = keep_strings and active and m.group() not in ("//", "/*") and not m.group().lstrip().startswith("#")
        out.append(text[m.start() : end]) if keep else blank(m.start(), end)
        pos = end
    out.append(text[pos:])
    return "".join(out)


class _Scanner:
    def __init__(self, text: str):
        self.text = text
        self.code = mask(text)
        self.newlines = [m.start() for m in re.finditer("\n", text)]
        self.match: dict[int, int] = {}
        opened: list[int] = []
        for m in _BRACES.finditer(self.code):
            if m.group() == "{":
                opened.append(m.start())
            elif opened:
                self.match[opened.pop()] = m.start()
        self.found: list[Decl] = []

    def line(self, offset: int) -> int:
        return bisect_right(self.newlines, offset - 1) + 1

    def closing(self, offset: int) -> int:
        """Offset of the bracket that closes the one at offset."""
        opener = self.code[offset]
        if opener == "{":
            return self.match.get(offset, len(self.code) - 1)
        closer, depth = _CLOSERS[opener], 0
        for m in re.compile("[" + re.escape(opener + closer) + "]").finditer(self.code, offset):
            depth += 1 if m.group() == opener else -1
            if depth == 0:
                return m.start()
        return len(self.code) - 1

    def statement_end(self, offset: int) -> int:
        """Offset just past the ';' that ends an initialiser or expression body starting at offset."""
        while True:
            m = _STOP.search(self.code, offset)
            if m is None:
                return len(self.code)
            if m.group() == ";":
                return m.end()
            if m.group() == "}":
                return m.start()
            offset = self.closing(m.start()) + 1 if m.group() in "{([" else m.end()

    def comment_before(self, since: int, offset: int) -> tuple[str, int]:
        """The comment block that touches a declaration, as plain text, with the offset where it begins."""
        lines = self.text[since:offset].split("\n")
        taken: list[str] = []
        begin = offset
        at = offset - len(lines[-1])
        for text in reversed(lines[:-1]):
            at -= len(text) + 1
            stripped = text.strip()
            if stripped.startswith("//"):
                taken.append(stripped.lstrip("/").strip())
                begin = at
            else:
                break
        doc = " ".join(reversed(taken))
        summary = re.search(r"<summary>(.*?)</summary>", doc)
        doc = summary.group(1) if summary else re.sub(r"<(remarks|param|returns|example|exception)\b.*", "", doc) or doc
        doc = re.sub(r'<(?:see|paramref|typeparamref|seealso)\s+(?:cref|name|langword|href)="(?:[A-Z]:)?([^"]*)"\s*/>', r"\1", doc)
        return re.sub(r"\s+", " ", re.sub(r"</?\w+[^>]*>", "", doc)).strip(), begin

    def add(self, kind: str, name: str, at: int, header: str, mods: str, container: str, since: int, begin: int, end: int, attributes: str) -> Decl:
        doc, first = self.comment_before(since, begin)
        decl = Decl(
            kind, name, container, re.sub(r"\s+", " ", header).strip(), mods, self.line(at), self.line(first), self.line(max(end - 1, 0)),
            doc, attributes, (begin, end), self.namespace,
        )
        self.found.append(decl)
        return decl

    # ---- structure ---------------------------------------------------------------------------------------------

    def scan(self) -> list[Decl]:
        self.namespace = ""
        spans = [(m.group(1), m.end(), len(self.code) if m.group(2) == ";" else self.match.get(m.end() - 1, len(self.code))) for m in _NAMESPACE.finditer(self.code)]
        for self.namespace, start, end in spans or [("", self.after_usings(), len(self.code))]:
            self.members(start, end, "", "namespace", "")
        return self.found

    def after_usings(self) -> int:
        last = 0
        for m in re.finditer(r"^\s*(?:global\s+)?using\s[^;]*;", self.code, re.MULTILINE):
            last = m.end()
        return last

    def members(self, pos: int, end: int, container: str, kind: str, own_name: str) -> None:
        """All declarations between two offsets that sit directly inside one namespace or type."""
        while True:
            since = pos
            pos = _SPACE.match(self.code, pos).end()
            begin = pos
            attributes: list[str] = []
            while pos < end and self.code[pos] == "[":
                close = self.closing(pos)
                attributes.append(re.sub(r"\s+", " ", self.text[pos : close + 1]))
                pos = _SPACE.match(self.code, close + 1).end()
            if pos >= end:
                return
            if self.code[pos] in ";}":
                pos += 1
                continue
            using = re.compile(r"(?:global\s+)?using\s[^;]*;").match(self.code, pos)
            if using:
                pos = using.end()
                continue
            pos = self.member(since, begin, pos, end, container, kind, own_name, "\n".join(attributes))

    def member(self, since: int, begin: int, pos: int, end: int, container: str, kind: str, own_name: str, attributes: str) -> int:
        code = self.code
        mods_end = _MODS.match(code, pos).end()
        mods = " ".join(code[pos:mods_end].split())
        inner = f"{container}.{own_name}" if container else own_name

        m = _TYPE.match(code, mods_end)
        if m:
            brace = code.find("{", m.end())
            semi = code.find(";", m.end())
            stop = brace if brace >= 0 and (semi < 0 or brace < semi) else semi
            close = self.closing(stop) + 1 if code[stop] == "{" else stop + 1
            word = m.group("kind").split()[0] if m.group("kind") != "record struct" else "struct"
            self.add(word, m.group("name"), m.start("name"), self.text[pos:stop], mods, inner, since, begin, close, attributes)
            if code[stop] == "{":
                if word == "enum":
                    self.enum_members(stop + 1, close - 1, f"{inner}.{m.group('name')}" if inner else m.group("name"))
                else:
                    self.members(stop + 1, close - 1, inner, word, m.group("name"))
            return close

        m = _DELEGATE.match(code, mods_end)
        if m:
            close = self.statement_end(self.closing(m.end() - 1) + 1)
            self.add("delegate", m.group("name"), m.start("name"), self.text[pos : close - 1], mods, inner, since, begin, close, attributes)
            return close

        # Anything else: read the header up to a body, an initialiser or the end of the statement.
        cursor, name_end, called = mods_end, None, False
        while True:
            m = _STOP.search(code, cursor)
            if m is None or m.start() >= end:
                return end
            char = m.group()
            if char == "=" and name_end is None and re.search(r"\boperator\s*[=!<>]?$", code[mods_end : m.start()]):
                cursor = code.index("(", m.start())  # operator ==, !=, <=, >=
                continue
            if char in "([":
                before = code[mods_end : m.start()].rstrip()
                # A name or operator in front makes this a parameter list; otherwise it is a tuple type.
                if name_end is None and char == "(" and before and (_name_at_end(before) or _OPERATOR.search(before)):
                    name_end, called = m.start(), True
                elif name_end is None and char == "[" and re.search(r"\bthis\s*$", before):
                    name_end = m.start()
                cursor = self.closing(m.start()) + 1
                continue
            break

        header_end = m.start()
        header = code[mods_end : name_end if name_end is not None else header_end]
        if char == "{":
            stop = self.closing(header_end) + 1
            tail = _SPACE.match(code, stop).end()
            if not called and code[tail : tail + 1] == "=" and code[tail : tail + 2] != "==":  # auto-property initialiser
                stop = self.statement_end(tail)
        elif char == "=":
            stop = self.statement_end(header_end + (2 if code[header_end : header_end + 2] == "=>" else 1))
        else:
            stop = header_end + 1
        whole = self.text[pos : header_end]
        base = mods_end

        operator = _OPERATOR.search(header) if called else None
        if operator:
            self.add("operator", operator.group("op"), base + operator.start("op"), whole, mods, inner, since, begin, stop, attributes)
            return stop
        if name_end is not None and not called:
            at = base + header.rindex("this")
            self.add("indexer", "this", at, whole, mods, inner, since, begin, stop, attributes)
            return stop

        event = re.match(r"\s*event\s", header)
        if called:
            name, at = _name_at_end(header)
            what = "ctor" if name.lstrip("~") == own_name and not header[:at].strip() else "method"
            self.add(what, name.lstrip("~"), base + at + name.startswith("~"), whole, mods, inner, since, begin, stop, attributes)
            return stop
        if char == "{" or char == "=" and code[header_end : header_end + 2] == "=>":
            named = _name_at_end(header)
            if named:
                self.add("event" if event else "property", named[0], base + named[1], whole, mods, inner, since, begin, stop, attributes)
            return stop
        self.fields(since, begin, base, header_end, stop, mods, inner, bool(event), attributes, whole)
        return stop

    def fields(self, since: int, begin: int, base: int, first_end: int, stop: int, mods: str, inner: str, event: bool, attributes: str, whole: str) -> None:
        kind = "event" if event else "const" if "const" in mods.split() else "field"
        first = self.code[base:first_end]
        # In "Dictionary<int, string> a = x, b;" only commas outside brackets and initialisers separate names.
        cut = self.split_names(first)
        head = first[: cut[0]] if cut else first
        named = _name_at_end(head)
        if not named:
            return
        # "int a = 1, b;" declares each on its own, so each gets its own signature: "int a" and "int b".
        before = whole[: len(whole) - len(first) + named[1]]
        self.add(kind, named[0], base + named[1], before + named[0], mods, inner, since, begin, stop, attributes)
        offset = base + (cut[0] if cut else len(first))
        while offset < stop - 1:
            if self.code[offset] == ",":
                m = re.compile(r"\s*(?P<name>[A-Za-z_]\w*)").match(self.code, offset + 1)
                if not m:
                    return
                self.add(kind, m.group("name"), m.start("name"), before + m.group("name"), mods, inner, since, begin, stop, attributes)
                offset = m.end()
                continue
            m = re.compile(r"[,({\[<;]").search(self.code, offset)
            if m is None or m.start() >= stop - 1:
                return
            if m.group() in "({[":
                offset = self.closing(m.start()) + 1
            elif m.group() == "<":
                generic = re.compile(r"<[\w.,<>()\[\]?\s]*>(?=\s*[(\[{.;,)>])").match(self.code, m.start())
                offset = generic.end() if generic else m.end()
            elif m.group() == ",":
                offset = m.start()
            else:
                return

    @staticmethod
    def split_names(header: str) -> list[int]:
        depth, cuts = 0, []
        for i, c in enumerate(header):
            if c in "<([":
                depth += 1
            elif c in ">)]":
                depth -= 1
            elif c == "," and depth == 0:
                cuts.append(i)
        return cuts

    def enum_members(self, pos: int, end: int, container: str) -> None:
        while pos < end:
            since = pos
            pos = _SPACE.match(self.code, pos).end()
            begin = pos
            attributes = []
            while pos < end and self.code[pos] == "[":
                close = self.closing(pos)
                attributes.append(self.text[pos : close + 1])
                pos = _SPACE.match(self.code, close + 1).end()
            m = re.compile(r"[A-Za-z_]\w*").match(self.code, pos)
            if not m or m.start() >= end:
                return
            stop = m.end()
            while stop < end and self.code[stop] != ",":
                stop = self.closing(stop) + 1 if self.code[stop] in "({[" else stop + 1
            self.add("member", m.group(), m.start(), self.text[pos:stop], "", container, since, begin, stop, "\n".join(attributes))
            pos = stop + 1


def scan(text: str) -> list[Decl]:
    """Every type and member declared in one file, in source order."""
    return _Scanner(text).scan()


def arguments(text: str, opened: int) -> list[str]:
    """The arguments of a call whose opening parenthesis is at opened, in source without comments."""
    depth, start, found, quoted = 0, opened + 1, [], False
    for i in range(opened, len(text)):
        c = text[i]
        if c == '"' and text[i - 1] != "\\":
            quoted = not quoted
        if quoted:
            continue
        depth += (c in "([{") - (c in ")]}")
        if depth == 0 or c == "," and depth == 1:
            found.append(text[start:i].strip())
            start = i + 1
        if depth == 0:
            break
    return [a for a in found if a]
