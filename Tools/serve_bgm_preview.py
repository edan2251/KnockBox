"""Serve the KnockBox listening room and its named local audio files on loopback."""
import argparse
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import re
from urllib.parse import urlsplit


ROOT = Path(__file__).resolve().parents[1]
PAGE = ROOT / "Tools/bgm-preview.html"
ASSETS = ROOT / "Assets/_Project"
MENU = ASSETS / "LocalOnly/Resources/KnockboxMusic"
ARCHIVE = ROOT / "LocalOnly/Audio/Archive"
SFX = ("uiConfirm peerEnter ready stageRise cardWake cardLight cardSlam cardAbsorb countdown "
       "go grab land throw wallBreak hitWeak boundary charge1 charge2 charge3 hitStrong jump guard score scoreHook")
FILES = [PAGE, MENU / "DarkMenuIntro.wav", MENU / "DarkMenuLoop.wav",
         *(MENU / name for name in ("LowScramble.wav", "BankShot.wav", "Switchback.wav")),
         ASSETS / "Resources/KnockboxMusic/SingularityCalm.ogg",
         *(ASSETS / "Audio/Sfx" / (cue + ".wav") for cue in SFX.split()),
         *(ARCHIVE / name for name in ("DarkDnB_1.ogg", "DarkCombat.wav", "SimpleActionBeat.ogg"))]
ROUTES = {"/" + path.relative_to(ROOT).as_posix(): path for path in FILES}
ROUTES["/"] = PAGE


class PlayerHandler(SimpleHTTPRequestHandler):
    def send_head(self):
        path = ROUTES.get(urlsplit(self.path).path)
        if self.headers.get("Host") not in self.server.allowed_hosts or path is None or not path.is_file():
            self.send_error(404)
            return None
        length = path.stat().st_size
        first, last = 0, length - 1
        requested = self.headers.get("Range")
        if requested:
            match = re.fullmatch(r"bytes=(\d*)-(\d*)", requested)
            if match and any(match.groups()):
                start, end = match.groups()
                first = int(start) if start else max(0, length - int(end))
                last = min(last, int(end)) if start and end else last
            else:
                first = length
            if first > last:
                self.send_response(416)
                self.send_header("Content-Range", f"bytes */{length}")
                self.end_headers()
                return None
        stream = path.open("rb")
        stream.seek(first)
        self.remaining = last - first + 1
        self.send_response(206 if requested else 200)
        self.send_header("Content-Type", self.guess_type(str(path)))
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Content-Length", str(self.remaining))
        if requested:
            self.send_header("Content-Range", f"bytes {first}-{last}/{length}")
        self.end_headers()
        return stream

    def copyfile(self, source, output):
        try:
            while self.remaining:
                block = source.read(min(self.remaining, 64 * 1024))
                if not block:
                    break
                output.write(block)
                self.remaining -= len(block)
        except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
            pass  # Seeking and changing scenes both cancel outstanding media requests.

    def end_headers(self):
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        self.send_header("Cache-Control", "no-cache")
        super().end_headers()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=8742)
    port = parser.parse_args().port
    with ThreadingHTTPServer(("127.0.0.1", port), partial(PlayerHandler, directory=ROOT)) as server:
        port = server.server_port
        server.allowed_hosts = {f"127.0.0.1:{port}", f"localhost:{port}"}
        print(f"http://127.0.0.1:{port}/Tools/bgm-preview.html", flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
