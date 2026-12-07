"""Prepare the three accepted Suno downloads for KnockBox. Requires FFmpeg."""
import argparse
import filecmp
from pathlib import Path
import re
import subprocess
import tempfile
import uuid


ROOT = Path(__file__).resolve().parents[1]
LOCAL = ROOT / "LocalOnly/Audio"
PROJECT = ROOT / "Assets/_Project"
DEST = PROJECT / "LocalOnly/Resources/KnockboxMusic"
# Official MP3, Unity resource, first/last seconds to keep, constant loudness trim.
TRACKS = [
    ("Low Scramble", "LowScramble", .39, 156.9335, -1.53),
    ("Bank Shot", "BankShot", .11, 91.2135, -1.25),
    ("Switchback", "Switchback", .15, 175.94, -2.16),
]


def install(staged, target):
    if not target.exists() or not filecmp.cmp(staged, target, shallow=False):
        staged.replace(target)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("originals", nargs="?", type=Path, default=LOCAL / "Suno")
    parser.add_argument("--ffmpeg", default="ffmpeg")
    args = parser.parse_args()
    template = (PROJECT / "Resources/KnockboxMusic/SingularityCalm.ogg.meta").read_text(encoding="utf8")
    template = template.replace("loadType: 0", "loadType: 1").replace("quality: 0.86", "quality: 0.9")
    LOCAL.mkdir(exist_ok=True, parents=True)
    with tempfile.TemporaryDirectory(dir=LOCAL) as temp:
        stage = Path(temp)
        for title, stem, start, end, gain in TRACKS:
            # Keep the original performance and dynamics. Taper the last 12 ms for clean handoffs.
            filters = (f"atrim=start={start}:end={end},asetpts=PTS-STARTPTS,volume={gain}dB,"
                       f"afade=t=out:st={end-start-.012:.6f}:d=0.012")
            subprocess.run([args.ffmpeg, "-nostdin", "-v", "error", "-i", str(args.originals / (title + ".mp3")),
                            "-map", "0:a:0", "-map_metadata", "-1", "-af", filters, "-ar", "48000",
                            "-ac", "2", "-c:a", "pcm_s16le", str(stage / (stem + ".wav"))], check=True)
            meta = DEST / (stem + ".wav.meta")
            original = meta.read_text(encoding="utf8") if meta.exists() else None
            guid = (re.search(r"(?m)^guid: (\w+)", original)[1] if original else
                    uuid.uuid5(uuid.NAMESPACE_URL, "knockbox/music/" + stem).hex)
            (stage / meta.name).write_text(re.sub(r"(?m)^guid: \w+", "guid: " + guid, template), encoding="utf8")
        DEST.mkdir(exist_ok=True, parents=True)
        for _, stem, *_ in TRACKS:
            for suffix in (".wav.meta", ".wav"):
                name = stem + suffix
                install(stage / name, DEST / name)
            print(DEST / (stem + ".wav"))


if __name__ == "__main__":
    main()
