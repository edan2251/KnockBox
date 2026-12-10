"""Make full-length 60 fps rushes with the sounds actually triggered by Main."""
import argparse
import csv
import json
from pathlib import Path
import shutil
import subprocess
import wave

import numpy as np

RATE = 48000


def read_clip(clip):
    with wave.open(str(clip), "rb") as stream:
        if stream.getsampwidth() != 2:
            raise ValueError(f"Expected PCM16 in {clip}")
        samples = np.frombuffer(stream.readframes(stream.getnframes()), "<i2")
        return samples.reshape(-1, stream.getnchannels()).astype(np.float32) / 32768, stream.getframerate()


def sound_stem(take, frames, sfx_root, destination, first_frame=0):
    mix = np.zeros((frames * RATE // 60, 2), dtype=np.float32)
    cache = {}
    for row in csv.DictReader((take / "sounds.csv").open(encoding="utf8")):
        name = row["clip"]
        if name not in cache:
            cache[name] = read_clip(sfx_root / (name + ".wav"))
        source, source_rate = cache[name]
        at = int(row["frame"]) * RATE // 60
        step = float(row["pitch"]) * source_rate / RATE
        fractions = np.arange(0, len(source) - 1, step)
        fractions = fractions[:len(mix) - at]
        left = fractions.astype(np.intp)
        phase = (fractions - left).astype(np.float32)[:, None]
        sound = source[left] * (1 - phase) + source[left + 1] * phase
        mix[at:at + len(sound)] += sound * float(row["gain"])
    # Preserve relative take levels and leave headroom when several impact voices coincide.
    pcm = (np.clip(mix[first_frame * RATE // 60:], -.98, .98) * 32767).astype("<i2")
    with wave.open(str(destination), "wb") as out:
        out.setparams((2, 2, RATE, len(pcm), "NONE", "PCM"))
        out.writeframes(pcm.tobytes())


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--ffmpeg", default="ffmpeg")
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--sfx", type=Path, default=Path("Assets/_Project/Audio/Sfx"))
    p.add_argument("takes", nargs="+", type=Path)
    args = p.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    for take in args.takes:
        shot = json.loads((take / "shot.json").read_text("utf-8-sig"))
        count = int((take / "complete.txt").read_text())
        first = int(shot.get("captureFrom", 0))
        images = sorted((take / "frames").glob("*.jpg"))
        if (shot["stride"] != 1 or count != shot["frames"] or not 0 <= first < count
                or len(images) != count - first
                or any(int(image.stem) != first + i for i, image in enumerate(images))):
            raise ValueError(f"Expected a complete consecutive capture from frame {first} in {take}")
        output = args.out / take.name
        output.mkdir(exist_ok=True)
        stem = output / "sfx.wav"
        sound_stem(take, count, args.sfx, stem, first)
        partial = output / "game.partial.mp4"
        subprocess.run([args.ffmpeg, "-hide_banner", "-v", "error", "-y", "-threads", "2",
                        "-framerate", "60", "-start_number", str(first), "-i", str(take / "frames/%05d.jpg"), "-i", str(stem),
                        "-map", "0:v", "-map", "1:a", "-frames:v", str(count - first),
                        "-vf", "scale=in_range=pc:out_range=tv:in_color_matrix=bt601:out_color_matrix=bt709,format=yuv420p,setsar=1",
                        "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
                        "-c:v", "libx264", "-crf", "14", "-preset", "veryfast", "-threads", "4",
                        "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart", str(partial)], check=True)
        partial.replace(output / "game.mp4")
        for name in ("events.csv", "sounds.csv", "inputs.csv", "phases.csv"):
            if not (take / name).is_file():
                continue
            shutil.copyfile(take / name, output / name)
        shot["output"] = "."
        shot["replay"] = None
        shot["first_media_frame"] = first
        (output / "shot.json").write_text(json.dumps(shot, ensure_ascii=False, indent=2), "utf8")
        print(take.name, count - first, "frames", flush=True)


if __name__ == "__main__":
    main()
