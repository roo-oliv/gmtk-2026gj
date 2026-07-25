#!/usr/bin/env python3
"""
serve-web-build.py — serve a staged web build the way itch.io serves it, so the upload can be
proven before it is public.

itch.io does not serve an HTML5 game from a domain root. It serves it from a per-build SUBPATH:

    https://html-classic.itch.zone/html/<build-id>/index.html

That single detail is the difference between a game that runs and a black screen, because every
asset Blazor fetches is resolved against <base href>. Serving the build from a local root (the
obvious `python3 -m http.server` in the stage dir) tests the one layout itch never uses, and passes
while the real upload is broken.

So this mounts the build under /html/<fake-build-id>/ and reports every 404 loudly. A clean run here
means the paths are right; it does not test itch's CDN, only our own output.

    python3 tools/serve-web-build.py artifacts/itch/html5
    python3 tools/serve-web-build.py artifacts/itch/html5 --port 8123

MIME types are set explicitly rather than left to the system: .wasm MUST be application/wasm or
WebAssembly.instantiateStreaming refuses the module, and Python's mimetypes database does not know
about .wasm on every version. itch.io does serve application/wasm correctly — this is here so a
local pass means the same thing a remote pass does.
"""

import argparse
import http.server
import os
import posixpath
import socketserver
import sys
from pathlib import Path

# The subpath shape itch uses. The id is arbitrary — what matters is that the game is NOT at /.
MOUNT = "/html/2846731/"

TYPES = {
    ".wasm": "application/wasm",   # load-bearing: instantiateStreaming validates this
    ".js": "text/javascript",
    ".mjs": "text/javascript",
    ".json": "application/json",
    ".html": "text/html",
    ".css": "text/css",
    ".png": "image/png",
    ".dat": "application/octet-stream",     # ICU data
    ".xnb": "application/octet-stream",     # built MonoGame/KNI content
    ".mdscene": "application/octet-stream",
    ".pdb": "application/octet-stream",
}


class Handler(http.server.SimpleHTTPRequestHandler):
    root: Path = Path(".")
    misses: list[str] = []

    def translate_path(self, path: str) -> str:
        # Strip the query/fragment and the mount prefix, then resolve inside the build dir only.
        path = path.split("?", 1)[0].split("#", 1)[0]
        path = posixpath.normpath(path)
        if path.startswith(MOUNT):
            rel = path[len(MOUNT):]
        elif path in (MOUNT.rstrip("/"), "/"):
            rel = ""
        else:
            # Anything outside the mount is exactly the bug this server exists to catch: a request
            # for /_framework/... means <base href> is absolute. Let it 404 and be logged.
            rel = path.lstrip("/")
        target = (self.root / rel).resolve()
        if not str(target).startswith(str(self.root.resolve())):
            return str(self.root)                      # refuse to escape the build dir
        if target.is_dir():
            target = target / "index.html"
        return str(target)

    def guess_type(self, path):
        ext = os.path.splitext(str(path))[1].lower()
        return TYPES.get(ext) or super().guess_type(path)

    def send_error(self, code, message=None, explain=None):
        if code == 404:
            Handler.misses.append(self.path)
            sys.stderr.write(f"\033[1;31m  404  {self.path}\033[0m\n")
        super().send_error(code, message, explain)

    def log_message(self, fmt, *a):
        pass                                            # only failures are interesting


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("build_dir")
    ap.add_argument("--port", type=int, default=8127)
    args = ap.parse_args()

    root = Path(args.build_dir).resolve()
    if not (root / "index.html").is_file():
        print(f"no index.html in {root}", file=sys.stderr)
        return 1

    Handler.root = root
    socketserver.TCPServer.allow_reuse_address = True
    with socketserver.TCPServer(("127.0.0.1", args.port), Handler) as httpd:
        url = f"http://127.0.0.1:{args.port}{MOUNT}index.html"
        print(f"serving {root}")
        print(f"  at an itch-like subpath:  {url}")
        print("  404s (the failure this catches) print in red below. Ctrl-C to stop.\n")
        try:
            httpd.serve_forever()
        except KeyboardInterrupt:
            print(f"\n{len(Handler.misses)} 404(s)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
