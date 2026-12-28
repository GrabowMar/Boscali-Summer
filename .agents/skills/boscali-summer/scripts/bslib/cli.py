"""The command line: one table of commands, and how results reach the terminal."""

from __future__ import annotations

import argparse
import json
import sys

from . import change, docs, doctor, domain, navigate, scaffold, selftest
from .kit import Kit, Result
from .repo import BsError

# name: (group, help, arguments, function(kit, facts, options)). An argument is (flags..., options for argparse).
_AREA = ("--in", dict(dest="area", metavar="AREA", help="only here: an extension (Theater), Core, Core/Ui, Theater/Domain, tests, or a path"))
_BASE = ("--base", dict(help="commit or branch the work started from (default: where it left origin/main)"))


def _limit(default: int):
    return ("--limit", dict(type=int, default=default, metavar="N", help=f"lines to print, 0 for all (default {default})"))


def _one(name: str, text: str):
    return (name, dict(help=text))


def _maybe(name: str, text: str):
    return (name, dict(nargs="?", help=text))


def _flag(name: str, text: str):
    return (name, dict(action="store_true", help=text))


def _former(name: str, **more: object):
    """An option of the first version of this tool that has no effect any more: accepted, not advertised."""
    return (name, dict(help=argparse.SUPPRESS, **(more or {"action": "store_true"})))


COMMANDS = {
    # ---- find ----
    "context": ("find", "everything to know before changing a symbol, file or area", [_one("target", "symbol, path or area")], lambda k, f, o: change.context(f, o.target)),
    "find": ("find", "search code, comments, guides and glossary by meaning or name", [("query", dict(nargs="+", help="what the code does, or part of a name")), _AREA, ("--kind", dict(action="append", help="class, method, property, field, enum, term, section, ...")), _limit(15)],
             lambda k, f, o: navigate.find(k, " ".join(o.query), o.area, o.kind, o.limit)),
    "map": ("find", "areas, or the files of one area with their purpose", [_maybe("area", "extension, Core/<folder> or path"), _former("--budget", type=int)], lambda k, f, o: navigate.map_(k, o.area)),
    "outline": ("find", "declarations of a type or file with line numbers", [_one("target", "type or path"), _flag("--no-methods", "types only")], lambda k, f, o: navigate.outline(k, o.target, o.no_methods)),
    "show": ("find", "source of a declaration", [_one("target", "symbol or file.cs:line"), _flag("--full", "print large types whole")], lambda k, f, o: navigate.show(k, o.target, o.full)),
    # ---- relations ----
    "refs": ("relations", "every reference to a symbol, resolved by the compiler", [_one("symbol", "Type, Type.Member, Type.Member(ParamType) or file.cs:line"), _AREA, _flag("--reads", "only reads"), _flag("--writes", "only writes"), _flag("--calls", "only calls"), _former("--no-nomodkit"), _limit(300)],
             lambda k, f, o: navigate.refs(k, o.symbol, o.area, "".join(c for on, c in ((o.reads, "ru"), (o.writes, "wu"), (o.calls, "cg")) if on), o.limit)),
    "callers": ("relations", "who calls a member, as a tree", [_one("symbol", "member"), ("--depth", dict(type=int, default=1)), _limit(200)], lambda k, f, o: navigate.callers(k, o.symbol, o.depth, o.limit)),
    "callees": ("relations", "what a member calls, as a tree", [_one("symbol", "member"), ("--depth", dict(type=int, default=1)), _limit(200)], lambda k, f, o: navigate.callees(k, o.symbol, o.depth, o.limit)),
    "uses": ("relations", "where the mod uses a game, Unity or library type or member", [_one("symbol", "GroundVehicle or GroundVehicle.rb"), _AREA, _limit(300)], lambda k, f, o: navigate.uses(k, o.symbol, o.area, o.limit)),
    "graph": ("relations", "dependency graphs as text or Mermaid", [("kind", dict(choices=["areas", "types", "calls", "ports", "net", "units"])), _maybe("target", "area, type, member or hub to centre on"), ("--depth", dict(type=int, default=2)), _flag("--mermaid", "print a Mermaid flowchart"), _limit(120)],
              lambda k, f, o: domain.graph(f, o.kind, o.target, o.depth, o.mermaid, o.limit)),
    # ---- the mod ----
    "modules": ("the mod", "extensions and the units they create, in order", [_maybe("query", "extension or unit")], lambda k, f, o: domain.modules(f, o.query)),
    "trace": ("the mod", "a port or event from provider to every reader", [_one("target", "hub, slot, port interface or event"), _limit(60)], lambda k, f, o: domain.trace(f, o.target, o.limit)),
    "state": ("the mod", "state hubs, their slots, events and users", [_maybe("query", "hub, slot or port")], lambda k, f, o: domain.state(f, o.query)),
    "net": ("the mod", "network messages, direction, ids and what late joiners are sent", [_maybe("query", "message, extension or path"), _limit(100)], lambda k, f, o: domain.net(f, o.query, o.limit)),
    "patches": ("the mod", "Harmony patches and game methods patched twice", [_maybe("query", "class, game method or extension"), _limit(80)], lambda k, f, o: domain.patches(f, o.query, o.limit)),
    "config": ("the mod", "settings with key, default and binder", [_maybe("query", "section, key or extension"), _limit(80)], lambda k, f, o: domain.config(f, o.query, o.limit)),
    "gamerefs": ("the mod", "accessors for private game members", [_maybe("query", "accessor or game member"), _limit(60)], lambda k, f, o: domain.gamerefs(f, o.query, o.limit)),
    "shaders": ("the mod", "shared shader property ids", [_maybe("query", "name or _Property")], lambda k, f, o: domain.shaders(f, o.query)),
    "avionics": ("the mod", "files of the game-free library", [_maybe("query", "part of a path")], lambda k, f, o: domain.avionics(f, o.query)),
    "bsa": ("the mod", "entries of the asset packs", [_maybe("query", "part of a name"), _limit(60)], lambda k, f, o: domain.bsa(f, o.query, o.limit)),
    # ---- change ----
    "scaffold": ("change", "a starting point for new code, with its wiring steps", [("kind", dict(choices=sorted(scaffold.KINDS))), _one("name", "PascalCase name"), ("--in", dict(dest="feature", metavar="EXTENSION", help="extension it belongs to")), ("--feature", dict(dest="feature", help=argparse.SUPPRESS)), _flag("--write", "create the file instead of printing it")],
                 lambda k, f, o: scaffold.scaffold(f, o.kind, o.name, o.feature, o.write)),
    "rename": ("change", "rename a declaration and every resolved reference", [_one("symbol", "what to rename"), _one("new", "new name"), _flag("--dry-run", "only show the edits")], lambda k, f, o: change.rename(f, o.symbol, o.new, o.dry_run)),
    "split": ("change", "move members or whole types to new files, proven to change nothing else", [_maybe("target", "type or file"), ("--to", dict(action="append", default=[], metavar="FILE=NAMES", help="new file and what moves there: War.Orders.cs=Issue,Accept..Cancel")), ("--plan", dict(help="JSON plan instead of --to")), _flag("--dry-run", "only show the result")],
              lambda k, f, o: change.split(f, o.target, o.to, o.plan, o.dry_run)),
    "dead": ("change", "declarations nothing refers to", [_AREA, _limit(100)], lambda k, f, o: change.dead(f, o.area, o.limit)),
    "dupes": ("change", "method bodies written more than once", [("--tokens", dict(type=int, default=45, help="smallest body to report")), _AREA], lambda k, f, o: change.dupes(f, o.tokens, o.area)),
    # ---- check ----
    "check": ("check", "rules, docs, types and affected tests for the edited files", [_flag("--fast", "rules and docs only, no .NET needed"), _flag("--full", "check every file and run every suite"), _flag("--self-test", "test this tool"), ("--filter", dict(action="append", metavar="SUITE", help="run these suites instead")), ("--quiet", dict(action="store_true", help=argparse.SUPPRESS)), _BASE],
              lambda k, f, o: selftest.run(f) if o.self_test else change.check(f, o.base, o.fast, o.full, only=o.filter)),
    "typecheck": ("check", "compiler errors in the mod's own code, without the game", [_flag("--all", "every file, not only what the edit can reach"), _BASE], lambda k, f, o: change.typecheck(f, o.base, o.all)),
    "test": ("check", "build and run offline suites", [("suites", dict(nargs="*", help="parts of suite names; none means all")), _flag("--verbose", "print every test")], lambda k, f, o: change.test(f, o.suites, quiet=not o.verbose)),
    "tests": ("check", "which suites cover a file or symbol", [_maybe("query", "path, symbol or word")], lambda k, f, o: domain.tests(f, o.query)),
    "impact": ("check", "who could notice the current edit, or a change to a file", [("targets", dict(nargs="*", help="paths or symbols; none means the edited files")), _former("--staged"), _BASE], lambda k, f, o: change.impact(f, o.targets, o.base)),
    "review": ("check", "rules and declaration changes of the edited files", [_BASE], lambda k, f, o: change.review(f, o.base)),
    "health": ("check", "rules on the whole repo, with figures", [], lambda k, f, o: change.health(f)),
    "rules": ("check", "the mechanical rules and their reasons", [], lambda k, f, o: change.rule_list(f)),
    "docs": ("check", "links, paths, names, commands and counts in the guides", [], lambda k, f, o: docs.lint(f)),
    "doctor": ("check", "what this machine has for building and testing", [_flag("--setup", "download and restore what the offline tests need")], lambda k, f, o: doctor.doctor(k, o.setup)),
}
# Names from the first version of this tool, kept so that notes and habits still work.
ALIASES = {"owner": "context", "deps": "graph"}


def commands() -> dict[str, set[str]]:
    """Every command with its options, for the docs check."""
    return {name: {"--json", "--root", *(flag for argument in arguments for flag in argument[:-1] if flag.startswith("--"))} for name, (_, _, arguments, _) in COMMANDS.items()}


def _parser() -> argparse.ArgumentParser:
    groups: dict[str, list[str]] = {}
    for name, (group, text, _, _) in COMMANDS.items():
        groups.setdefault(group, []).append(f"  {name:<10} {text}")
    overview = "\n".join(f"{group}:\n" + "\n".join(lines) for group, lines in groups.items())
    common = argparse.ArgumentParser(add_help=False)
    common.add_argument("--json", action="store_true", default=argparse.SUPPRESS, help="print data instead of text")
    common.add_argument("--root", default=argparse.SUPPRESS, help=argparse.SUPPRESS)
    parser = argparse.ArgumentParser(prog="bs", parents=[common], formatter_class=argparse.RawDescriptionHelpFormatter, usage="bs <command> [options]", description="Finds, explains and checks the code of Boscali Summer.", epilog=overview + "\n\nbs <command> --help lists its options. Start with: bs context <symbol|path|area>")
    subs = parser.add_subparsers(dest="command", metavar="<command>", help=argparse.SUPPRESS)
    for name, (_, text, arguments, run) in COMMANDS.items():
        sub = subs.add_parser(name, parents=[common], description=text[0].upper() + text[1:] + ".")
        for *flags, options in arguments:
            sub.add_argument(*flags, **options)
        sub.set_defaults(run=run)
    return parser


def main(argv: list[str] | None = None) -> int:
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")
    argv = list(sys.argv[1:] if argv is None else argv)
    argv = _modernized(argv)
    parser = _parser()
    options = parser.parse_args(argv)
    if not options.command:
        parser.print_help()
        return 0
    try:
        kit = Kit(getattr(options, "root", None))
        result: Result = options.run(kit, domain.Facts(kit), options)
    except BsError as error:
        print(f"error: {error}", file=sys.stderr)
        return 2
    try:
        if getattr(options, "json", False):
            print(json.dumps({"ok": result.ok, "data": result.data}, indent=1, ensure_ascii=False, default=str))
        else:
            print("\n".join(result.lines))
    except BrokenPipeError:  # piped into head
        sys.stderr.close()
    return 0 if result.ok else 1


def _modernized(argv: list[str]) -> list[str]:
    for at, word in enumerate(argv):
        if word in ALIASES:
            return [*argv[:at], ALIASES[word], *(["areas"] if word == "deps" else []), *argv[at + 1 :]]
        if not word.startswith("-"):
            break
    return argv
