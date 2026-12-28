"""The checkout: its root, files, areas, project links, git state and cache folder."""

from __future__ import annotations

import hashlib
import os
import re
import subprocess
import tempfile
from functools import cached_property
from pathlib import Path

LAYERS = ("Domain", "Runtime", "Presentation", "Patches", "Visuals")
# The Aircraft folder uses another namespace segment; every other extension uses its folder name.
NAMESPACE_SEGMENT = {"Aircraft": "Airframes"}
TESTS = "tests/BoscaliSummer.Tests"
TESTS_PROJECT = TESTS + "/BoscaliSummer.Tests.csproj"
AVIONICS_PROJECT = "tests/AvionicsLib/AvionicsLib.csproj"
SKIPPED_DIRS = {"bin", "obj", ".git", ".vs", ".idea", "node_modules"}


class BsError(Exception):
    """A message for the user, without a stack trace."""


def find_root(explicit: str | None = None) -> Path:
    starts = [Path(explicit)] if explicit else [Path.cwd(), Path(__file__)]
    for start in starts:
        for folder in (start.resolve(), *start.resolve().parents):
            if (folder / "BoscaliSummer.csproj").is_file():
                return folder
    raise BsError("no BoscaliSummer.csproj in this folder or above it; pass --root")


class Repo:
    def __init__(self, root: Path):
        self.root = root

    # ---- files -------------------------------------------------------------------------------------------------

    @cached_property
    def files(self) -> list[str]:
        """Every C# file of the mod and its tests, as repo-relative paths with forward slashes."""
        found: list[str] = []
        for top in ("src", "tests"):
            for folder, dirs, names in os.walk(self.root / top):
                dirs[:] = [d for d in dirs if d not in SKIPPED_DIRS]
                found += [(Path(folder) / n).relative_to(self.root).as_posix() for n in names if n.endswith(".cs")]
        return sorted(found)

    @cached_property
    def src_files(self) -> list[str]:
        return [f for f in self.files if f.startswith("src/")]

    @cached_property
    def compiled(self) -> list[str]:
        """Files the Roslyn helper reads together. Test stubs would pose as the game's real types, so they stay out."""
        return [f for f in self.files if "Stub" not in f]

    @cached_property
    def docs(self) -> list[str]:
        """The guides, skills and glossary: everything written for whoever changes the code."""
        found = [p for p in ("AGENTS.md", "GLOSSARY.md", "llms.txt") if (self.root / p).is_file()]
        for pattern in ("src/**/AGENTS.md", "src/**/DISPLAYS.md", "tests/*/README.md", ".agents/**/*.md"):
            found += [p.relative_to(self.root).as_posix() for p in self.root.glob(pattern) if ".cache" not in p.parts]
        return sorted(set(found))

    def read(self, path: str) -> str:
        return (self.root / path).read_text("utf-8-sig", errors="replace")

    @cached_property
    def extensions(self) -> list[str]:
        return sorted(p.name for p in (self.root / "src/Features").iterdir() if p.is_dir())

    @cached_property
    def cache(self) -> Path:
        """A writable folder that git ignores. Some sandboxes make .agents read-only, hence the second choice."""
        key = hashlib.sha1(str(self.root).encode()).hexdigest()[:12]
        choices = [os.environ.get("BS_CACHE"), self.root / ".agents/.cache", Path(tempfile.gettempdir()) / f"bs-{key}"]
        for choice in filter(None, choices):
            try:
                folder = Path(choice)
                folder.mkdir(parents=True, exist_ok=True)
                probe = folder / f".probe{os.getpid()}"
                probe.write_text("")
                probe.unlink()
                return folder
            except OSError:
                continue
        raise BsError("no writable cache folder; set BS_CACHE to one")

    # ---- areas -------------------------------------------------------------------------------------------------

    @staticmethod
    def area(path: str) -> str:
        """'Theater', 'Core/Ui', 'Root' or 'tests': the unit people own and guides describe."""
        parts = path.split("/")
        if parts[0] == "tests":
            return "tests"
        if parts[:2] == ["src", "Features"] and len(parts) > 3:
            return parts[2]
        if parts[:2] == ["src", "Core"]:
            return "Core/" + parts[2] if len(parts) > 3 else "Core"
        return "Root"

    @staticmethod
    def owner(path: str) -> str:
        """The extension's name, or 'Core': what decides who may refer to whom."""
        parts = path.split("/")
        return parts[2] if parts[:2] == ["src", "Features"] and len(parts) > 3 else "Core"

    def scope(self, name: str | None) -> str:
        """Path prefix for an --in value: an extension, 'Core/Ui', 'Theater/Domain', 'tests' or a path."""
        if not name:
            return ""
        name = name.replace("\\", "/").strip("/")
        if (self.root / name).exists():
            return name
        first, _, rest = name.partition("/")
        by_lower = {e.lower(): f"src/Features/{e}" for e in self.extensions}
        by_lower.update({"airframes": "src/Features/Aircraft", "core": "src/Core", "features": "src/Features", "tests": "tests"})
        base = by_lower.get(first.lower())
        if base is None:
            raise BsError(f"unknown area '{name}'; use Core, Core/<folder>, tests, or one of {', '.join(self.extensions)}")
        for part in filter(None, rest.split("/")):
            hit = next((d.name for d in (self.root / base).iterdir() if d.name.lower() in (part.lower(), part.lower() + ".cs")), None)
            if hit is None:
                raise BsError(f"no '{part}' under {base}")
            base += "/" + hit
        return base

    def namespace(self, path: str) -> str | None:
        """The namespace an extension's file must declare; None outside src/Features."""
        parts = path.split("/")
        if parts[:2] != ["src", "Features"] or len(parts) < 4:
            return None
        base = "BoscaliSummer.Features." + NAMESPACE_SEGMENT.get(parts[2], parts[2])
        return base if len(parts) == 4 else f"{base}.{parts[3]}"

    def guides(self, path: str) -> list[str]:
        """AGENTS.md files that apply to a path, nearest first, without the root one."""
        folder, found = (self.root / path).parent, []
        while folder != self.root and self.root in folder.parents:
            if (folder / "AGENTS.md").is_file():
                found.append((folder / "AGENTS.md").relative_to(self.root).as_posix())
            folder = folder.parent
        return found

    @cached_property
    def nomodkit(self) -> Path | None:
        """The private sibling checkout with the in-game tests and hooks, when this machine has it."""
        kit = self.root.parent / "nomodkit/mods/boscalisummer"
        return kit if kit.is_dir() else None

    # ---- project files -----------------------------------------------------------------------------------------

    def linked(self, project: str) -> list[str]:
        """src/ files a test project compiles: its <Compile Include> items, globs included."""
        text = (self.root / project).read_text("utf-8-sig")
        found: set[str] = set()
        for include in (i for group in re.findall(r'<Compile\s+Include="([^"]+)"', text) for i in group.split(";")):
            path = include.replace("\\", "/").replace("$(RepoSrc)", "src").replace("../../src", "src")
            if not path.startswith("src/"):
                continue
            found.update([path] if "*" not in path else (p.relative_to(self.root).as_posix() for p in self.root.glob(path)))
        return sorted(found)

    # ---- git ---------------------------------------------------------------------------------------------------

    def git(self, *args: str) -> str | None:
        """Output of a git command, or None when it failed."""
        try:
            done = subprocess.run(["git", "-C", str(self.root), *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
        except OSError:
            return None
        return done.stdout if done.returncode == 0 else None

    @cached_property
    def default_base(self) -> str:
        for ref in ("origin/HEAD", "origin/main", "main"):
            if self.git("rev-parse", "--verify", "--quiet", ref):
                return ref
        return "HEAD"

    def merge_base(self, base: str | None = None) -> str:
        base = base or self.default_base
        found = self.git("merge-base", base, "HEAD")
        if not found:
            raise BsError(f"no common commit with '{base}'; pass --base")
        return found.strip()

    def changed(self, base: str | None = None) -> list[str]:
        """Files that differ from the commit this work started at, uncommitted and untracked ones included."""
        listed = (self.git("diff", "--name-only", "--no-renames", self.merge_base(base)) or "").splitlines()
        listed += (self.git("ls-files", "--others", "--exclude-standard") or "").splitlines()
        return sorted({p.strip('"') for p in listed if p})

    def at(self, commit: str, path: str) -> str | None:
        return self.git("show", f"{commit}:{path}")

    def branches_touching(self, paths: set[str]) -> dict[str, list[str]]:
        """Other remote branches not merged yet that change any of these files: work a careless edit would collide with."""
        refs = (self.git("for-each-ref", "--format=%(refname:short)", "refs/remotes") or "").split()
        current = (self.git("rev-parse", "--abbrev-ref", "HEAD") or "").strip()
        hits: dict[str, list[str]] = {}
        for ref in refs:
            if ref.endswith("/HEAD") or ref == self.default_base or ref.partition("/")[2] in (current, "main") or "/" not in ref:
                continue
            files = (self.git("diff", "--name-only", f"{self.default_base}...{ref}") or "").splitlines()
            both = sorted(paths.intersection(files))
            if both:
                hits[ref] = both
        return hits
