#!/usr/bin/env python3
"""Finds, explains and checks the code of Boscali Summer: run `./bs` in the repo root (bs.cmd on Windows). The code is in bslib/."""

import sys
from pathlib import Path

if sys.version_info < (3, 9):
    sys.exit("bs needs Python 3.9 or later")
sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.dont_write_bytecode = True  # the repo's cleanliness check looks for stray files

from bslib.cli import main  # noqa: E402

if __name__ == "__main__":
    sys.exit(main())
