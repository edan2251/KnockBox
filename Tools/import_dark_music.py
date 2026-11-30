"""Prepare the licensed Main menu and Combat WAVs for this local KnockBox project.

Usage: python Tools/import_dark_music.py "Main menu.wav" "Combat.wav"
Requires Python 3.12+ (standard library). Source and prepared music stay outside Git.
"""
import argparse
from array import array
import filecmp
import math
from pathlib import Path
import re
import sys
import tempfile
import uuid
import wave


RATE = 48000
PROJECT = Path(__file__).resolve().parents[1] / "Assets/_Project"
DEST = PROJECT / "LocalOnly/Resources/KnockboxMusic"


def read_source(path, seconds):
    with wave.open(str(path)) as source:
        if (source.getframerate(), source.getnchannels(), source.getsampwidth()) != (RATE, 2, 3):
            raise ValueError(f"{path} must be the original 48 kHz stereo 24-bit WAV")
        frames = RATE * seconds
        if not frames <= source.getnframes() <= frames + 15:
            raise ValueError(f"Unexpected duration for {path}, expected {seconds} seconds")
        packed = source.readframes(frames)
    if len(packed) != frames * 6:
        raise ValueError(f"Truncated audio data in {path}")
    # Left-align each signed little-endian 24-bit sample in a 32-bit integer.
    widened = bytearray(frames * 8)
    for channel_byte in range(3):
        widened[channel_byte+1::4] = packed[channel_byte::3]
    samples = array("i")
    samples.frombytes(widened)
    if sys.byteorder != "little":
        samples.byteswap()
    return samples


def master(samples, loop_entry=None):
    peak = max(abs(min(samples)), max(samples))
    if peak == 0:
        raise ValueError("The input WAV is silent")
    scale = min(1., 10**(-.65 / 20) / (peak / 2**31)) / 2**31
    pcm = array("h", (round(sample * scale * 32767) for sample in samples))
    if loop_entry is not None:
        # Return to the authentic pre-attack while preserving the loop downbeat.
        width = round(.06 * RATE)
        for frame in range(width):
            fade = .5 - .5 * math.cos(math.pi * frame / (width - 1))
            for channel in range(2):
                tail = (frame - width) * 2 + channel
                outgoing = samples[tail] * scale
                incoming = samples[loop_entry * 2 + tail] * scale
                pcm[tail] = round((outgoing * (1 - fade) + incoming * fade) * 32767)
    if sys.byteorder != "little":
        pcm.byteswap()
    return pcm


def write_clip(name, audio, importer):
    target = DEST / (name + ".wav")
    meta = Path(str(target) + ".meta")
    if name.startswith("DarkMenu"):
        # PCM preserves the samples on each side of the intro-to-loop handoff.
        importer = importer.replace("compressionFormat: 1", "compressionFormat: 0")
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "knockbox/music/" + name).hex
    if meta.exists():
        guid = re.search(r"(?m)^guid: (\w+)", meta.read_text(encoding="utf8"))[1]
    contents = re.sub(r"(?m)^guid: \w+", "guid: " + guid, importer)
    if not meta.exists() or meta.read_text(encoding="utf8") != contents:
        meta.write_text(contents, encoding="utf8")
    with tempfile.NamedTemporaryFile(dir=DEST, suffix=".tmp", delete=False) as temporary:
        path = Path(temporary.name)
    try:
        with wave.open(str(path), "wb") as output:
            output.setparams((2, 2, RATE, 0, "NONE", ""))
            output.writeframes(audio.tobytes())
        if not target.exists() or not filecmp.cmp(path, target, shallow=False):
            path.replace(target)
    finally:
        path.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("menu", type=Path)
    parser.add_argument("combat", type=Path)
    args = parser.parse_args()
    entry = 4 * 128000  # Four 4/4 bars at 90 BPM.
    menu = master(read_source(args.menu, 64), entry)
    combat = master(read_source(args.combat, 144))
    importer = (PROJECT / "Resources/KnockboxMusic/SingularityAction.ogg.meta").read_text(encoding="utf8")
    DEST.mkdir(parents=True, exist_ok=True)
    write_clip("DarkMenuIntro", menu[:entry*2], importer)
    write_clip("DarkMenuLoop", menu[entry*2:], importer)
    write_clip("DarkCombat", combat, importer)
    print(f"Prepared three game clips in {DEST}")


if __name__ == "__main__":
    main()
