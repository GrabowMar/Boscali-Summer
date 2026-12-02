"""Build modern trench textures, 11 segment meshes (3 LODs), and showcase renders via Blender Lab MCP."""

import argparse
import json
from pathlib import Path
import socket
import subprocess
import time


DEFAULT_BLENDER = Path("C:/Program Files/Blender Foundation/Blender 5.3/blender.exe")


def connect(process, port, deadline):
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"Blender exited with code {process.returncode}")
        try:
            return socket.create_connection(("127.0.0.1", port), timeout=0.4)
        except OSError:
            time.sleep(0.25)
    raise TimeoutError(f"Blender MCP bridge never accepted a connection on port {port}")


def request(connection, code):
    connection.settimeout(300)
    command = {"type": "execute", "strict_json": True, "code": code}
    connection.sendall(json.dumps(command).encode() + b"\0")
    response = bytearray()
    while not response.endswith(b"\0"):
        part = connection.recv(65536)
        if not part:
            raise RuntimeError("Blender MCP bridge closed before returning a result")
        response.extend(part)
    result = json.loads(response[:-1])
    if result["status"] != "ok":
        raise RuntimeError(result["message"])
    return result["result"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--blender", type=Path, default=DEFAULT_BLENDER)
    parser.add_argument("--port", type=int, default=19883)
    parser.add_argument("--no-render", action="store_true")
    args = parser.parse_args()

    here = Path(__file__).resolve().parent
    tex_script = (here / "trench_textures.py").resolve()
    kit_script = (here / "trench_kit.py").resolve()
    log_path = here / "trench_mcp.blender.log"

    code = (
        "import sys\n"
        f"tex_ns = {{'__file__': {str(tex_script)!r}, '__name__': 'trench_textures'}}\n"
        f"exec(compile(open({str(tex_script)!r}, encoding='utf-8').read(), {str(tex_script)!r}, 'exec'), tex_ns)\n"
        "tex_res = tex_ns['generate_all']()\n"
        f"kit_ns = {{'__file__': {str(kit_script)!r}, '__name__': 'trench_kit'}}\n"
        f"exec(compile(open({str(kit_script)!r}, encoding='utf-8').read(), {str(kit_script)!r}, 'exec'), kit_ns)\n"
        f"kit_res = kit_ns['build_all'](render={not args.no_render!r})\n"
        "result = {'textures': tex_res, 'kit': kit_res}\n"
    )

    with log_path.open("wb") as log:
        process = subprocess.Popen(
            [str(args.blender), "--command", "blender_mcp", "--host", "127.0.0.1", "--port", str(args.port)],
            stdout=log,
            stderr=subprocess.STDOUT,
        )
        try:
            with connect(process, args.port, time.monotonic() + 25) as connection:
                output = request(connection, code)
                print(json.dumps(output, indent=2))
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait(timeout=10)


if __name__ == "__main__":
    main()
