"""What this machine has for working on the mod, what each missing piece costs, and how to get it."""

from __future__ import annotations

import hashlib
import io
import platform
import shutil
import sys
import urllib.request
import zipfile
from pathlib import Path

from .engine import game_dirs
from .kit import Kit, Result
from .repo import AVIONICS_PROJECT, TESTS_PROJECT, BsError

NUGET = "https://api.nuget.org/v3/index.json"
# The two assemblies the offline tests need from a game install, from their publishers, pinned by the hash of the DLL.
DEPENDENCIES = (
    ("BepInEx/core/BepInEx.dll", "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.3/BepInEx_win_x64_5.4.23.3.zip", "BepInEx/core/BepInEx.dll",
     "9fe4a88d4f949fcdb3222a05c1902fec94f99655501e5eb60408543492ce9884"),
    ("NuclearOption_Data/Managed/Newtonsoft.Json.dll", "https://api.nuget.org/v3-flatcontainer/newtonsoft.json/13.0.3/newtonsoft.json.13.0.3.nupkg", "lib/netstandard2.0/Newtonsoft.Json.dll",
     "8c1dd5c184b4e2e7ead06971ff3ebcb46783be972292d1deb1061744369b4d80"),
)


def test_game_dir(kit: Kit) -> Path | None:
    """A folder laid out like the game that holds what the offline tests need: the real game, or what --setup downloaded."""
    for folder in (*game_dirs(kit.repo), kit.repo.cache / "deps"):
        if all((folder / relative).is_file() for relative, *_ in DEPENDENCIES):
            return folder
    return None


def restored(kit: Kit, project: str) -> bool:
    return (kit.repo.root / project).parent.joinpath("obj/project.assets.json").is_file()


def doctor(kit: Kit, setup: bool = False) -> Result:
    done = _setup(kit) if setup else []
    rows: list[tuple[str, bool, str, str]] = []  # name, present, detail, remedy

    def row(name: str, present, detail: str, remedy: str) -> None:
        rows.append((name, bool(present), detail if present else "missing", remedy))

    row("Python", sys.version_info >= (3, 9), platform.python_version(), "bs needs Python 3.9 or later")
    dotnet = kit.engine.dotnet
    row(".NET SDK 8+", dotnet, f"{dotnet[0]} ({dotnet[1]})" if dotnet else "", f"no resolved references, type check or tests. Install: {_sdk_hint()}")
    game = kit.engine.game_folders
    row("game DLLs", game, str(game[0]) if game else "", "bs typecheck still finds errors in the mod's own code, but cannot judge game members it has never seen used; the plugin itself cannot be built. Set GameDir to a Nuclear Option install")
    tests = test_game_dir(kit)
    row("offline test DLLs", tests, str(tests or ""), "the offline tests cannot build. Run: bs doctor --setup")
    packages = all(restored(kit, p) for p in (TESTS_PROJECT, AVIONICS_PROJECT))
    row("test packages", packages, "restored", "the offline tests cannot build. Run: bs doctor --setup")
    packs = list((kit.repo.root / "assets").glob("*.bsa"))
    real = [p for p in packs if p.stat().st_size > 1024]
    row("asset packs", packs and len(real) == len(packs), f"{len(real)} of {len(packs)}", f"{len(packs) - len(real)} of {len(packs)} are Git LFS pointers; tests that read them are skipped. Get them (1.5 GB): git lfs pull")
    row("nomodkit", kit.repo.nomodkit, str(kit.repo.nomodkit or ""), "the private in-game tests and hooks are not beside this repo; names they use cannot be checked here")
    lines = [*done, *(f"{'ok     ' if present else 'MISSING'} {name}: {detail if present else remedy}" for name, present, detail, remedy in rows)]
    lines.append(f"cache: {kit.repo.cache}")
    return Result(lines, [{"name": n, "ok": p, "detail": d, "remedy": "" if p else r} for n, p, d, r in rows])


def _sdk_hint() -> str:
    if platform.system() == "Windows":
        return "winget install Microsoft.DotNet.SDK.8"
    if platform.system() == "Darwin":
        return "brew install dotnet@8"
    return "apt-get install -y dotnet-sdk-8.0" if shutil.which("apt-get") else "https://dot.net/v1/dotnet-install.sh --channel 8.0"


def _setup(kit: Kit) -> list[str]:
    """Fetches what the offline tests need. Safe to run again: it only does what is missing."""
    done = []
    if test_game_dir(kit) is None:
        for relative, url, member, digest in DEPENDENCIES:
            target = kit.repo.cache / "deps" / relative
            try:
                with urllib.request.urlopen(url, timeout=120) as response:
                    content = zipfile.ZipFile(io.BytesIO(response.read())).read(member)
            except OSError as error:
                raise BsError(f"could not download {url}: {error}")
            if hashlib.sha256(content).hexdigest() != digest:
                raise BsError(f"{url} does not hold the expected {member}; nothing was installed")
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
            done.append(f"downloaded {relative} from {url}")
    if kit.engine.dotnet:
        for project in (TESTS_PROJECT, AVIONICS_PROJECT):
            if not restored(kit, project):
                result = kit.engine.run_dotnet("restore", project, "-s", NUGET, f"-p:GameDir={test_game_dir(kit)}")
                if result.returncode != 0:
                    raise BsError(f"restoring {project} failed:\n{(result.stdout + result.stderr)[-1500:]}")
                done.append(f"restored packages of {project}")
    return done
