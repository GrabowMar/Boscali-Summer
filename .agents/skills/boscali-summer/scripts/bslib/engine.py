"""The Roslyn helper in ../engine: finding a .NET SDK, building the helper once, and calling it."""

from __future__ import annotations

import hashlib
import os
import re
import shutil
import subprocess
import tempfile
from functools import cached_property
from pathlib import Path

from .repo import BsError, Repo

SOURCES = Path(__file__).resolve().parent.parent / "engine"
QUIET = {"DOTNET_NOLOGO": "1", "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE": "1"}


def find_dotnet() -> tuple[str, Path] | None:
    """The dotnet command and folder of a .NET SDK 8 or later. A runtime-only install does not count."""
    folders = [os.environ.get("DOTNET_ROOT"), Path.home() / ".dotnet", "/usr/share/dotnet", "/usr/lib/dotnet", "/usr/local/share/dotnet", r"C:\Program Files\dotnet"]
    names = [shutil.which("dotnet")] + [shutil.which("dotnet", path=str(f)) for f in folders if f]
    for name in dict.fromkeys(filter(None, names)):
        try:
            listed = subprocess.run([name, "--list-sdks"], capture_output=True, text=True, env={**os.environ, **QUIET}).stdout
        except OSError:
            continue
        found = [(tuple(map(int, m.group(1).split("."))), Path(m.group(3))) for m in re.finditer(r"^(\d+\.\d+\.\d+)(\S*) \[(.+)\]", listed, re.MULTILINE)]
        if found and max(found)[0][0] >= 8:
            return name, max(found)[1].parent
    return None


class Engine:
    def __init__(self, repo: Repo):
        self.repo = repo

    @cached_property
    def dotnet(self) -> tuple[str, Path] | None:
        return find_dotnet()

    @property
    def available(self) -> bool:
        return self.dotnet is not None

    @cached_property
    def dll(self) -> Path:
        """The built helper. Its folder is named after its sources, so an edit there means a new build."""
        digest = hashlib.sha1()
        for source in sorted(SOURCES.glob("*.cs*")):
            digest.update(source.read_bytes())
        target = self.repo.cache / "engine" / digest.hexdigest()[:12]
        if (target / "BoscaliEngine.dll").is_file():
            return target / "BoscaliEngine.dll"
        target.parent.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(dir=target.parent, ignore_cleanup_errors=True) as scratch:
            out = Path(scratch) / "out"
            done = self.run_dotnet(
                "build", str(SOURCES / "BoscaliEngine.csproj"), "-c", "Release", "-nologo", "-v", "q", "-o", str(out),
                f"-p:BaseIntermediateOutputPath={scratch}/obj/", f"-p:MSBuildProjectExtensionsPath={scratch}/obj/",
            )
            if done.returncode != 0:
                raise BsError("the Roslyn helper did not build:\n" + (done.stdout + done.stderr)[-3000:])
            try:
                out.rename(target)
            except OSError:  # another bs.py finished the same build first
                if not (target / "BoscaliEngine.dll").is_file():
                    raise
            # Keep one older build: a second process, or the branch switched from, may still use it.
            older = sorted((d for d in target.parent.iterdir() if d.is_dir() and d != target), key=lambda d: d.stat().st_mtime, reverse=True)
            for stale in older[1:]:
                shutil.rmtree(stale, ignore_errors=True)
        return target / "BoscaliEngine.dll"

    def run_dotnet(self, *args: str, cwd: Path | None = None) -> subprocess.CompletedProcess:
        if not self.dotnet:
            raise BsError("this needs a .NET SDK 8 or later: see 'bs doctor'")
        env = {**os.environ, **QUIET, "DOTNET_ROOT": str(self.dotnet[1])}
        return subprocess.run([self.dotnet[0], *args], capture_output=True, text=True, encoding="utf-8", errors="replace", cwd=cwd or self.repo.root, env=env)

    @cached_property
    def references(self) -> list[str]:
        """Reference assemblies: .NET Standard 2.1, then the game's own when it is installed, which makes results exact."""
        packages = Path(os.environ.get("NUGET_PACKAGES") or Path.home() / ".nuget/packages")
        packs = self.dotnet[1] / "packs"
        choices = [
            *packs.glob("NETStandard.Library.Ref/2.1.*/ref/netstandard2.1"),
            *packages.glob("netstandard.library.ref/2.1.*/ref/netstandard2.1"),
            *sorted(packs.glob("Microsoft.NETCore.App.Ref/*/ref/net*"), reverse=True),
        ]
        if not choices:
            raise BsError(f"no .NET Standard reference assemblies under {packs}")
        return [str(choices[0]), *(str(f) for f in self.game_folders if f.is_dir())]

    @cached_property
    def game_folders(self) -> tuple[Path, ...]:
        """Managed and BepInEx folders of the installed game, or nothing."""
        for game in game_dirs(self.repo):
            if (game / "NuclearOption_Data/Managed/Assembly-CSharp.dll").is_file():
                return game / "NuclearOption_Data/Managed", game / "BepInEx/core"
        return ()

    @cached_property
    def publicized(self) -> list[str]:
        """Game assemblies whose private members the mod's build opens up."""
        return re.findall(r'<Reference Include="([^"]+)"[^>]*\bPublicize="true"', (self.repo.root / "BoscaliSummer.csproj").read_text("utf-8-sig"))

    def call(self, command: str, files: list[str], **options: object) -> str:
        """Runs one helper command over some files and returns its tab-separated output."""
        with tempfile.TemporaryDirectory(dir=self.repo.cache, ignore_cleanup_errors=True) as scratch:
            args = [command, "--root", str(self.repo.root), "--files-from", self._list(scratch, "files", files), "--ref", *self.references]
            args += ["--publicize", *self.publicized] if self.publicized else []
            for name, value in options.items():
                flag = "--" + name.replace("_", "-")
                if isinstance(value, (list, set)):
                    args += [flag, self._list(scratch, name, sorted(value))]
                elif value is True:
                    args.append(flag)
                elif value not in (None, False):
                    args += [flag, str(value)]
            out = Path(scratch) / "out.tsv"
            done = self.run_dotnet(str(self.dll), *args, "--out", str(out))
            if done.returncode not in (0, 1) or not out.is_file():
                raise BsError((done.stderr or done.stdout).strip()[-3000:].removeprefix("error: ") or f"the Roslyn helper failed on '{command}'")
            return out.read_text("utf-8")

    @staticmethod
    def _list(folder: str, name: str, lines: list[str]) -> str:
        path = Path(folder) / f"{name}.txt"
        path.write_text("\n".join(lines) + "\n", "utf-8")
        return str(path)


def game_dirs(repo: Repo) -> list[Path]:
    """Where the game may be, in the order the project files look."""
    named = [os.environ.get("GameDir")]
    for folder in (repo.root, *repo.root.parents):
        response = folder / "Directory.Build.rsp"
        if response.is_file():
            named += re.findall(r"-p(?:roperty)?:GameDir=\"?([^\"\r\n]+)", response.read_text("utf-8", errors="replace"))
    usual = [repo.root.parent / "NuclearOption", Path.home() / "NuclearOption", Path(r"C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option")]
    return [Path(p) for p in named if p] + usual
