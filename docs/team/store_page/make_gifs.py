"""Make the STOVE description media from the original 60 fps game captures (Pillow)."""
import sys
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[3]
TAKES = ROOT / "LocalOnly/TrailerPilot"
OUT = TAKES / "StorePage"
SHOOT = "StorePage/raw/production-01"
SIZE = (1224, 688)
COLORS = 256
SAMPLES = 16
TARGET = 8_000_000

# Frame folders, inclusive first/last game frames, sample step, (x, y, width) or full view, source fps.
CLIPS = {
    "KB_D01_hero_loop": (f"{SHOOT}/hero-2-film/frames", 12, 144, 2, (430, 270, 1440), 60),
    "KB_D02_grab_throw_wall": (f"{SHOOT}/original-plain-film/frames", 370, 498, 2, (205, 246, 1480), 60),
    "KB_D03_headbutt_charge": (f"{SHOOT}/charge-film/frames", 14, 104, 2, (160, 166, 1620), 60),
    "KB_D04_debris_rethrow": (f"{SHOOT}/carry-8-film/frames", 60, 234, 2, (265, 173, 1600), 60),
    "KB_D05_monolith_pick": (f"{SHOOT}/practice-selection/frames", 1860, 2072, 2, None, 60),
    "KB_D07_combo_sweep_meteor": ("take-03-columns/frames", 684, 826, 2, None, 60),
    "KB_D08_combo_pierce_blink": (f"{SHOOT}/blink-3-film/frames", 12, 138, 2, None, 60),
}
COUNTER = (f"{SHOOT}/catch-film/frames", 50, 132, 2, (190, 224, 1500), 60)
STILLS = {
    "KB_D10_practice_checklist": (f"{SHOOT}/practice-selection/frames/01430.jpg", (1600, 900)),
}


def frame(folder, index, box):
    with Image.open(TAKES / folder / f"{index:05d}.jpg") as image:
        picture = image.convert("RGB")
    if box:
        x, y, width = box
        height = round(width * 9 / 16)
        if x < 0 or y < 0 or x + width > picture.width or y + height > picture.height:
            raise ValueError(f"Crop outside game frame: {box}")
        picture = picture.crop((x, y, x + width, y + height))
    return picture.resize(SIZE, Image.Resampling.LANCZOS)


def sequence(clip):
    folder, start, end, step, box, _ = clip
    return [frame(folder, n, box) for n in range(start, end + 1, step)]


def encode(frames, path, fps):
    indices = [round(i * (len(frames) - 1) / (SAMPLES - 1)) for i in range(SAMPLES)]
    # Equal representation of the first frame, impacts and the last frame in the global palette.
    sample = Image.new("RGB", (SIZE[0] // 2, (SIZE[1] // 2) * SAMPLES))
    for i, index in enumerate(indices):
        sample.paste(frames[index].resize((SIZE[0] // 2, SIZE[1] // 2), Image.Resampling.BOX), (0, i * (SIZE[1] // 2)))
    palette = sample.quantize(colors=COLORS, method=Image.Quantize.MEDIANCUT)
    indexed = [picture.quantize(palette=palette, dither=Image.Dither.NONE) for picture in frames]
    # GIF stores centiseconds. An alternating 30/40/30 ms cadence keeps native 30 fps timing.
    boundaries = [round(i * 100 / fps) * 10 for i in range(len(indexed) + 1)]
    delays = [b - a for a, b in zip(boundaries, boundaries[1:])]
    indexed[0].save(path, format="GIF", save_all=True, append_images=indexed[1:], duration=delays,
                    loop=0, disposal=1, optimize=True, palette=palette.getpalette())
    return path.stat().st_size


def make(name, clip):
    frames = sequence(clip)
    folder, start, _, step, box, source_fps = clip
    if name == "KB_D03_headbutt_charge":
        second = sequence(COUNTER)
        overlap = 3  # 0.10 seconds from the wall break to the timed catch
        mixed = [Image.blend(a, b, (i + 1) / (overlap + 1))
                 for i, (a, b) in enumerate(zip(frames[-overlap:], second[:overlap]))]
        frames = frames[:-overlap] + mixed + second[overlap:]
    # End on an actual frame just before the action that opens the loop.
    seam = 3
    for i in range(seam):
        prior = frame(folder, start - (seam - i) * step, box)
        frames[i - seam] = Image.blend(frames[i - seam], prior, (i + 1) / seam)
    path = OUT / (name + ".gif")
    temp = path.with_suffix(".partial")
    for skip in (1, 2):
        fps = source_fps / (step * skip)
        sampled = frames[::skip]
        size = encode(sampled, temp, fps)
        if size <= TARGET:
            temp.replace(path)
            print(f"{name}  {len(sampled)} samples at {fps:g} fps  {size:,} bytes", flush=True)
            return
    raise ValueError(f"{name} exceeds 8 MB at 15 fps; use a shorter native-speed take")


def still(name, path, size):
    with Image.open(TAKES / path) as picture:
        picture.convert("RGB").resize(size, Image.Resampling.LANCZOS).save(OUT / (name + ".jpg"), quality=92, subsampling=0)


if __name__ == "__main__":
    OUT.mkdir(parents=True, exist_ok=True)
    for name in sys.argv[1:] or [*CLIPS, *STILLS]:
        if name in STILLS:
            still(name, *STILLS[name])
        else:
            make(name, CLIPS[name])
