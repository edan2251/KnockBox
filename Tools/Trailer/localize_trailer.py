"""Re-film the approved KnockBox trailer using its archived game, inputs, camera and edit."""
import argparse
import csv
import hashlib
import itertools
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def check_kit(kit):
    for line in (kit / "checksums.sha256").read_text("utf8").splitlines():
        expected, relative = line.split("  ", 1)
        if digest(kit / relative) != expected:
            raise ValueError(f"Archive file has changed: {relative}")


def compare_tape(reference, take, first, camera_playback):
    # Some older camera logs lack later diagnostic columns. Compare all recorded fields.
    for name in ("inputs.csv", "events.csv", "phases.csv", "camera.csv", "exposures.csv"):
        if not (reference / name).exists():
            continue
        applied = name == "camera.csv" and camera_playback
        capture = take / ("applied-camera.csv" if applied else name)
        with (reference / name).open(encoding="utf-8-sig", newline="") as ref, \
             capture.open(encoding="utf-8-sig", newline="") as actual:
            expected = csv.DictReader(ref)
            if name == "camera.csv":
                expected = (row for row in expected if int(row["frame"]) >= first)
            elif name == "exposures.csv":
                expected = (row for row in expected if int(row["gameFrame"]) >= first)
            for i, (a, b) in enumerate(itertools.zip_longest(expected, csv.DictReader(actual))):
                if a is not None and b is not None:
                    if applied:
                        if (a["frame"] == b["frame"] and a["mediaFrame"] == b["mediaFrame"] and
                            all(abs(float(a[k]) - float(b[k])) <= 0.000002 for k in ("x", "y", "halfHeight"))):
                            continue
                    elif all(b.get(key) == value for key, value in a.items()):
                        continue
                raise ValueError(f"Native replay diverged: {reference.name}/{name}, row {i + 2}")


def record(kit, name, first, target, lang, text_file, camera_playback=False):
    source = kit / "rushes" / name
    reference = read_json(source / "shot.json")
    target.parent.mkdir(parents=True, exist_ok=True)
    if not target.exists():
        env = dict(os.environ, KNOCKBOX_CAPTURE_LANGUAGE=lang)
        env.pop("KNOCKBOX_CAPTURE_TEXT", None)
        if text_file is not None:
            env["KNOCKBOX_CAPTURE_TEXT"] = str(text_file)
        env.pop("KNOCKBOX_CAPTURE_CAMERA", None)
        if camera_playback:
            env["KNOCKBOX_CAPTURE_CAMERA"] = str(source / "camera.csv")
        subprocess.run([sys.executable, "-X", "utf8", str(kit / "capture/replay_shot.py"),
                        str(source), str(kit / "Player"), str(target), "--first", str(first)],
                       env=env, cwd=kit, check=True)
    done = target / "complete.txt"
    if not done.is_file():
        raise ValueError(f"Incomplete take at {target}. Use a fresh output folder or move the incomplete take aside.")
    settings = read_json(target / "shot.json")
    if (target / "capture-language.txt").read_text("utf-8-sig").strip() != lang:
        raise ValueError(f"Wrong language on {name}")
    start = settings["captureFrom"]
    if start > first or int(done.read_text()) != reference["frames"]:
        raise ValueError(f"The recorded take does not cover the edit: {name}")
    compare_tape(source, target, start, camera_playback)
    end = reference["frames"]
    if reference.get("overcrank"):
        a, b, count = reference["overcrank"]
        end += (b-a)*(count-1)
    if any(not (target / "frames" / f"{i:05d}.jpg").is_file() for i in range(start, end)):
        raise ValueError(f"Missing camera frames: {name}")
    print(f"{lang} {name}: replay matches the approved input, events, and camera", flush=True)


def frame_count(ff, path):
    probe = str(Path(ff).with_name("ffprobe" + Path(ff).suffix))
    result = subprocess.check_output([probe, "-v", "error", "-select_streams", "v:0",
                                      "-show_entries", "stream=nb_frames", "-of", "csv=p=0", str(path)])
    return int(result.strip())


def replace_native_ui(ff, reference, target, take, first):
    """Keep complete approved GOPs up to a known IDR, then insert the native localized take."""
    shot = read_json(reference / "shot.json")
    lead = first - shot["first_media_frame"]
    end = shot["last_media_frame_exclusive"]
    tail = end - first
    def run(*args):
        subprocess.run([ff, "-nostdin", "-v", "error", "-y", *map(str, args)], check=True)
    with tempfile.TemporaryDirectory(prefix="localized-ui-", dir=target.parent) as folder:
        scratch = Path(folder)
        head = scratch / "head.mp4"
        localized = scratch / "localized.mp4"
        run("-i", reference / "game.mp4", "-map", "0:v:0", "-an", "-frames:v", lead,
            "-c:v", "copy", "-video_track_timescale", 60000, head)
        run("-threads", 2, "-framerate", 60, "-start_number", first, "-i", take / "frames/%05d.jpg",
            "-frames:v", tail, "-vf", "scale=in_range=pc:out_range=tv:in_color_matrix=bt601:out_color_matrix=bt709,format=yuv420p,setsar=1",
            "-an", "-c:v", "libx264", "-preset", "veryfast", "-crf", 14, "-threads", 4,
            "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
            "-video_track_timescale", 60000, localized)
        if (frame_count(ff, head), frame_count(ff, localized)) != (lead, tail):
            raise ValueError("Native UI splice has an unexpected length")
        cuts = scratch / "join.ffconcat"
        cuts.write_text(f"ffconcat version 1.0\nfile 'head.mp4'\nduration {lead/60:.9f}\n"
                        f"file 'localized.mp4'\nduration {tail/60:.9f}\n", "ascii")
        joined = scratch / "rush.mp4"
        run("-f", "concat", "-safe", 1, "-i", cuts, "-i", reference / "game.mp4",
            "-map", "0:v:0", "-map", "1:a:0?", "-c", "copy", "-video_track_timescale", 60000,
            "-movflags", "+faststart+write_colr", joined)
        if frame_count(ff, joined) != lead + tail:
            raise ValueError("Localized rush duration differs from the approved one")
        joined.replace(target)


def copy_edit(kit, edit, cfg):
    edit.mkdir(exist_ok=True)
    for name in ("music", "rushes", "picture"):
        shutil.copytree(kit / name, edit / name, dirs_exist_ok=True)
    for name in (cfg["blender"], "rebuild.py", "README.md"):
        shutil.copy2(kit / name, edit / name)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--kit", type=Path, default=Path(__file__).resolve().parent)
    p.add_argument("--check", action="store_true", help="Verify every archived file and exit")
    p.add_argument("--language", choices=["ko", "en", "ja", "zh-Hans"])
    p.add_argument("--out", type=Path, help="A separate folder for this language and its editable timeline")
    p.add_argument("--take", help="Re-film one complete original take instead of exporting a language edition")
    p.add_argument("--text", type=Path, help="Use a trailer-only card translation table. Default: the shipped game text.")
    p.add_argument("--ffmpeg", default="ffmpeg")
    args = p.parse_args()
    kit = args.kit.resolve()
    cfg = read_json(kit / "reshoot.json")
    check_kit(kit)
    if args.check:
        print("Verified the capture player, all source takes, editable tracks and approved film.")
        return
    if args.language is None or args.out is None:
        p.error("--language and --out are required for recording")
    out = args.out.resolve()
    if out == kit or out in kit.parents or kit in out.parents:
        p.error("--out must be separate from the source archive")
    if args.take and args.take not in cfg["takes"]:
        p.error("Unknown take. Available: " + ", ".join(cfg["takes"]))
    text_file = args.text.resolve() if args.text else None
    job = {"master": cfg["master_sha256"], "language": args.language, "card_text": digest(text_file) if text_file else "game"}
    out.mkdir(parents=True, exist_ok=True)
    tag = out / "reshoot-job.json"
    if tag.is_file():
        if read_json(tag) != job:
            p.error("This folder belongs to a different edit, language, or card text")
    elif any(out.iterdir()):
        p.error("Choose an empty folder for a new language edit")
    else:
        tag.write_text(json.dumps(job, ensure_ascii=False, indent=2), "utf8")
    native = out / "takes"
    if args.take:
        source = kit / "rushes" / args.take
        first = read_json(source / "shot.json")["captureFrom"]
        record(kit, args.take, first, native / args.take, args.language, text_file,
               args.take in cfg["recorded_camera"])
        return
    dest = out / f"KnockBox_Cliffside_Feint_{args.language}_1080p60.mp4"
    delivered_edit = out / "Edit"
    if delivered_edit.exists() or dest.exists():
        p.error("An export or editable project already exists here. Choose a new output folder.")
    baseline = kit / cfg["master"]
    cuts = [] if args.language == "ko" else cfg["localized_cuts"]
    for item in cuts:
        name, first = item["take"], item["first_native_frame"]
        record(kit, name, first, native / name, args.language, text_file)
    with tempfile.TemporaryDirectory(prefix="localized-master-", dir=out) as tmp:
        edit = Path(tmp) / "Edit"
        copy_edit(kit, edit, cfg)
        if not cuts:
            shutil.copy2(baseline, Path(tmp) / "final.mp4")
            edit.rename(delivered_edit)
            (Path(tmp) / "final.mp4").replace(dest)
            print(dest)
            return
        for item in cuts:
            name, first = item["take"], item["first_native_frame"]
            replace_native_ui(args.ffmpeg, kit / "rushes" / name, edit / "rushes" / name / "game.mp4",
                              native / name, first)
        subprocess.run([sys.executable, str(edit/"picture/build_picture.py"), "--ffmpeg", args.ffmpeg,
                        "--only", *(item["shot"] for item in cuts)], cwd=edit, check=True)
        rendered = Path(tmp) / "film.mp4"
        subprocess.run([sys.executable, str(edit/"rebuild.py"), "--ffmpeg", args.ffmpeg,
                        "--output", str(rendered)], cwd=edit, check=True)
        final = Path(tmp) / "final.mp4"
        subprocess.run([args.ffmpeg, "-nostdin", "-v", "error", "-y", "-i", str(rendered), "-i", str(baseline),
                        "-map", "0:v:0", "-map", "1:a:0", "-c", "copy", "-video_track_timescale", "60000",
                        "-movflags", "+faststart+write_colr", str(final)], check=True)
        if frame_count(args.ffmpeg, final) != cfg["frames"]:
            raise ValueError("Localized output duration differs from the approved film")
        edit.rename(delivered_edit)
        final.replace(dest)
    print(f"{dest}\nBlender edit: {delivered_edit / cfg['blender']}", flush=True)


if __name__ == "__main__":
    main()
