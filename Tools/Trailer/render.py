"""Render the pilot's HyperFrames cut timeline using the offline Windows media tools."""
import argparse
from html.parser import HTMLParser
import json
from pathlib import Path
import subprocess
import tempfile


def render_muted_cuts(project, output, ffmpeg, videos, stems, fps, length):
    """Encode cuts one at a time; long 1080p edits stay within a consumer PC's memory."""
    with tempfile.TemporaryDirectory(prefix="knockbox-edit-", dir=output.parent) as scratch:
        work = Path(scratch)
        entries = ["ffconcat version 1.0"]
        for i, clip in enumerate(videos):
            frames = clip["end"] - clip["start"]
            name = f"cut-{i:02d}.mp4"
            subprocess.run([ffmpeg, "-v", "error", "-y", "-threads", "2", "-ss",
                            f"{clip['mediaStart']/fps:.9f}", "-i", str(project / clip["src"]),
                            "-an", "-frames:v", str(frames), "-c:v", "libx264", "-threads", "4",
                            "-preset", "fast", "-crf", "16", "-pix_fmt", "yuv420p", "-r", str(fps),
                            "-color_primaries", "bt709", "-colorspace", "bt709", "-color_trc", "bt709",
                            "-video_track_timescale", "60000", str(work / name)], check=True)
            entries.extend([f"file '{name}'", f"duration {frames / fps:.9f}"])
        listing = work / "cuts.ffconcat"
        listing.write_text("\n".join(entries) + "\n", "utf8")
        cmd = [ffmpeg, "-v", "error", "-y", "-f", "concat", "-safe", "1", "-i", str(listing)]
        chains = []
        for i, stem in enumerate(stems, 1):
            cmd.extend(["-i", str(project / stem["src"])])
            chain = (f"[{i}:a]aresample=48000,atrim=start_sample={round(stem['mediaStart']*48000/fps)}:"
                     f"end_sample={round((stem['mediaStart']+length)*48000/fps)},asetpts=PTS-STARTPTS,"
                     f"volume={stem['volume']}")
            if stem["fadeIn"]:
                chain += f",afade=t=in:d={stem['fadeIn']}"
            if stem["fadeOut"]:
                chain += f",afade=t=out:st={length/fps-stem['fadeOut']:.7f}:d={stem['fadeOut']}"
            chains.append(chain + f"[s{i}]")
        chains.append("".join(f"[s{i}]" for i in range(1, len(stems)+1)) +
                      f"amix=inputs={len(stems)}:duration=first:normalize=0,alimiter=limit=0.88:level=0:latency=1[a]")
        subprocess.run(cmd + ["-filter_complex", ";".join(chains), "-map", "0:v:0", "-map", "[a]",
                              "-c:v", "copy", "-video_track_timescale", "60000",
                              "-bsf:v", "h264_metadata=colour_primaries=1:transfer_characteristics=1:matrix_coefficients=1:video_full_range_flag=0",
                              "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
                              "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart+write_colr",
                              str(output)], check=True)


class Composition(HTMLParser):
    def __init__(self):
        super().__init__()
        self.root = None
        self.clips = []

    def handle_starttag(self, tag, attrs):
        values = dict(attrs)
        if "data-composition-id" in values:
            if self.root is not None:
                raise ValueError("This offline exporter supports one flat timeline")
            self.root = values
        if tag in ("audio", "video"):
            self.clips.append(dict(tag=tag, attributes=values))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--ffmpeg", default="ffmpeg")
    args = parser.parse_args()
    doc = Composition()
    doc.feed((args.project / "index.html").read_text("utf8"))
    compiler = Path(__file__).with_name("compile_timeline.mjs")
    compiled = subprocess.check_output(["node", str(compiler), str(args.project / "vendor")],
                                       input=json.dumps(dict(root=doc.root, clips=doc.clips)), text=True)
    timeline = json.loads(compiled)
    fps = timeline["fps"]
    length = timeline["frames"]
    videos = sorted((c for c in timeline["clips"] if c["tag"] == "video"), key=lambda c: c["start"])
    stems = [c for c in timeline["clips"] if c["tag"] == "audio"]
    if not videos or videos[0]["start"] != 0 or videos[-1]["end"] != length or any(
        a["end"] != b["start"] for a, b in zip(videos, videos[1:])
    ) or not stems or any((s["start"], s["end"]) != (0, length) for s in stems):
        raise ValueError("Offline export requires continuous cuts and full-length audio stems")
    if all(c["volume"] == 0 for c in videos):
        partial = args.output.with_suffix(".partial.mp4")
        render_muted_cuts(args.project, partial, args.ffmpeg, videos, stems, fps, length)
        partial.replace(args.output)
        (args.project / "timeline.json").write_text(json.dumps(timeline, indent=2), "utf8")
        print(f"{length} frames at {fps} fps: {args.output}")
        return
    if len(stems) != 1:
        raise ValueError("For separate score and effects stems, set each video's data-volume to zero")
    audio = stems[0]
    cmd = [args.ffmpeg, "-v", "error", "-y"]
    for clip in videos + [audio]:
        cmd.extend(["-threads", "2", "-i", str(args.project / clip["src"])])
    filters = []
    for i, clip in enumerate(videos):
        start = clip["mediaStart"]
        stop = start + clip["end"] - clip["start"]
        filters.append(f"[{i}:v]trim=start_frame={start}:end_frame={stop},setpts=PTS-STARTPTS[v{i}]")
        filters.append(f"[{i}:a]atrim=start_sample={round(start*48000/fps)}:end_sample={round(stop*48000/fps)},"
                       f"asetpts=PTS-STARTPTS,volume={clip['volume']}[s{i}]")
    concat = "".join(f"[v{i}][s{i}]" for i in range(len(videos)))
    filters.append(f"{concat}concat=n={len(videos)}:v=1:a=1[v][sfx]")
    music_start = audio["mediaStart"] / fps
    duration = length / fps
    music = (f"[{len(videos)}:a]atrim=start={music_start:.7f}:duration={duration:.7f},"
             f"asetpts=PTS-STARTPTS,aresample=48000,volume={audio['volume']}")
    if audio["fadeIn"]:
        music += f",afade=t=in:st=0:d={audio['fadeIn']}"
    if audio["fadeOut"]:
        music += f",afade=t=out:st={duration-audio['fadeOut']:.7f}:d={audio['fadeOut']}"
    filters.append(music + "[music]")
    filters.append("[sfx][music]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.91:level=0:latency=1[a]")
    partial = args.output.with_suffix(".partial.mp4")
    cmd.extend(["-filter_complex_threads", "2", "-filter_complex", ";".join(filters),
                "-map", "[v]", "-map", "[a]", "-c:v", "libx264", "-crf", "16", "-preset", "fast",
                "-threads", "4", "-pix_fmt", "yuv420p", "-r", str(fps), "-c:a", "aac", "-b:a", "256k",
                "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
                "-movflags", "+faststart", str(partial)])
    subprocess.run(cmd, check=True)
    partial.replace(args.output)
    (args.project / "timeline.json").write_text(json.dumps(timeline, indent=2), "utf8")
    print(f"{length} frames at {fps} fps: {args.output}")


if __name__ == "__main__":
    main()
