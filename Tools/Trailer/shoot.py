"""Prepare a private capture copy of a KnockBox Windows Mono build, or record one take."""
import argparse
import filecmp
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
LOCAL = ROOT / "LocalOnly/TrailerPilot"
ASSEMBLY = "Knockbox.Trailer"


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False), encoding="utf-8")


def prepare(source, player, editor):
    source = source.resolve()
    player = player.resolve()
    if player == source or source in player.parents or player in source.parents:
        raise ValueError("Source and capture player must be separate directories")
    if not (source / "MonoBleedingEdge").is_dir():
        raise ValueError("Use a Windows Mono build containing Main")
    marker = player / "trailer-copy.json"
    data_name = next(source.glob("*_Data")).name
    fingerprint = [str(source), (source / data_name / "Managed/Knockbox.Game.dll").stat().st_mtime_ns]
    if not player.exists():
        shutil.copytree(source, player)
        write_json(marker, fingerprint)
    elif not marker.is_file() or json.loads(marker.read_text("utf8"))[0] != str(source):
        raise ValueError("Choose a new capture player folder for this build revision")
    else:
        # An art-only build can keep the same game assembly timestamp.
        generated = {Path(data_name, "ScriptingAssemblies.json"), Path(data_name, "RuntimeInitializeOnLoads.json")}
        for original in source.rglob("*"):
            relative = original.relative_to(source)
            if original.is_file() and relative not in generated:
                copy = player / relative
                if not copy.is_file() or not filecmp.cmp(original, copy, shallow=False):
                    raise ValueError("Build assets changed. Choose a new --player folder.")
        # Restoring the same distribution ZIP can round file dates to two seconds.
        if json.loads(marker.read_text("utf8")) != fingerprint:
            write_json(marker, fingerprint)
    data = player / data_name
    dlls = data / "Managed"
    editor_data = editor.resolve() / "Data"
    dotnet = editor_data / "NetCoreRuntime/dotnet.exe"
    compiler = editor_data / "DotNetSdkRoslyn/csc.dll"
    # Unity's player metadata lists independent managed assemblies and their startup hooks.
    # Only the new assembly and the copied player's two load lists are written.
    output = dlls / (ASSEMBLY + ".dll")
    args = [str(dotnet), str(compiler), "-nologo", "-target:library", "-optimize+",
            "-nostdlib+", "-out:" + str(output)]
    args.extend("-r:" + str(p) for p in dlls.glob("*.dll") if p != output)
    subprocess.run(args + [str(HERE / "TrailerTake.cs"), str(HERE / "TrailerDirection.cs")], check=True)
    assembly_list = data / "ScriptingAssemblies.json"
    assemblies = json.loads((source / data_name / assembly_list.name).read_text("utf-8-sig"))
    if output.name not in assemblies["names"]:
        game_type = assemblies["types"][assemblies["names"].index("Knockbox.Game.dll")]
        assemblies["names"].append(output.name)
        assemblies["types"].append(game_type)
        write_json(assembly_list, assemblies)
    init_list = data / "RuntimeInitializeOnLoads.json"
    startup = json.loads((source / data_name / init_list.name).read_text("utf-8-sig"))
    startup["root"] = [entry for entry in startup["root"] if entry["assemblyName"] != ASSEMBLY]
    startup["root"].append(dict(assemblyName=ASSEMBLY, nameSpace=ASSEMBLY, className="TrailerTake",
                                methodName="Boot", loadTypes=0, isUnityClass=False))
    write_json(init_list, startup)
    print("Capture player:", player)


def record(args):
    output = args.out.resolve()
    shot = dict(output=str(output), map=args.map, seed=args.seed, frames=args.frames,
                stride=args.stride, width=args.width, height=args.height, lens=args.lens,
                hud=args.hud, tour=args.tour, storeTour=args.store_tour, captureName=args.capture_name,
                fixedView=args.fixed_view,
                p1=args.p1, p2=args.p2, cards1=args.cards1, cards2=args.cards2,
                spawn=args.spawn, replay=str(args.replay.resolve()) if args.replay else None,
                matchPoint=args.match_point, captureFrom=args.capture_from, preferredCard=args.preferred_card,
                ceremony=args.ceremony, storyPoint=args.story_point, holdAfterLand=args.hold_after_land,
                scoutSeeds=args.scout_seeds, rehearsePodium=args.rehearse_podium)
    if args.replay:
        original = json.loads(args.replay.with_name("shot.json").read_text("utf-8-sig"))
        for key in ("map", "seed", "cards1", "cards2", "spawn"):
            if original[key] != shot[key]:
                raise ValueError("Replay starting condition differs: " + key)
        if bool(original.get("matchPoint")) != shot["matchPoint"]:
            raise ValueError("Replay starting score differs")
        if bool(original.get("storyPoint")) != shot["storyPoint"]:
            raise ValueError("Replay story starting score differs")
    output.mkdir(parents=True, exist_ok=False)
    write_json(output / "shot.json", shot)
    exe = next(p for p in args.player.resolve().glob("*.exe") if "CrashHandler" not in p.name)
    log = output / "player.log"
    native = args.tour or (args.ceremony and (args.story_point or args.hold_after_land > 0))
    cmd = [str(exe), "-force-d3d11", "-screen-fullscreen", "0", "-screen-width", str(args.width if native else 960),
           "-screen-height", str(args.height if native else 540), "-logFile", str(log),
           "-knockbox-take", str(output / "shot.json")]
    if not (args.tour or args.ceremony):
        cmd.append("-autobots")
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = 0
    with subprocess.Popen(cmd, cwd=exe.parent, startupinfo=startup) as process:
        end = time.monotonic() + args.timeout
        while process.poll() is None:
            if time.monotonic() > end:
                process.terminate()
                raise TimeoutError("Capture deadline reached. Inspect " + str(log))
            time.sleep(.5)
    if args.scout_seeds or args.rehearse_podium:
        listing = "directed.csv" if args.rehearse_podium else "scout.csv"
        if process.returncode or not (output / listing).is_file() or not (output / "complete.txt").is_file():
            raise RuntimeError("Seed survey incomplete. Inspect " + str(log))
        return
    complete = output / "complete.txt"
    if process.returncode or not complete.exists() or int(complete.read_text()) != args.frames:
        raise RuntimeError("Capture incomplete. Inspect " + str(log))
    if len(list((output / "frames").glob("*.jpg"))) != (args.frames - args.capture_from - 1) // args.stride + 1:
        raise RuntimeError("Unexpected captured frame count")
    print(f"{args.frames} presentation frames, capture stride {args.stride}: {output}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    subs = parser.add_subparsers(dest="mode", required=True)
    prep = subs.add_parser("prepare")
    prep.add_argument("--source", type=Path, required=True)
    prep.add_argument("--player", type=Path, default=LOCAL / "Player")
    version = (ROOT / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    prep.add_argument("--editor", type=Path, default=Path(os.environ.get("ProgramFiles", "C:/Program Files")) /
                      ("Unity/Hub/Editor/" + version + "/Editor"))
    take = subs.add_parser("take")
    take.add_argument("--player", type=Path, default=LOCAL / "Player")
    take.add_argument("--out", type=Path, required=True)
    take.add_argument("--map", required=True, help="Registered MapDefinition asset name or stable ID")
    take.add_argument("--seed", type=int, default=911)
    take.add_argument("--frames", type=int, default=900)
    take.add_argument("--stride", type=int, default=1)
    take.add_argument("--width", type=int, default=1920)
    take.add_argument("--height", type=int, default=1080)
    take.add_argument("--timeout", type=int, default=420)
    take.add_argument("--lens", type=float, default=4.8)
    take.add_argument("--fixed-view", nargs=3, type=float, metavar=("X", "Y", "SIZE"),
                      help="Hold one game camera composition across a long throw; keep impact shake")
    take.add_argument("--hud", action="store_true")
    take.add_argument("--tour", action="store_true", help="Inspect Main, practice, opening picks and the real results screen")
    take.add_argument("--store-tour", action="store_true", help="With --tour, dwell on the start menu and play the practice checklist before the duel")
    take.add_argument("--capture-name", help="Korean capture profile name, in memory for this player run")
    take.add_argument("--preferred-card", type=int, default=0, help="During the frontend tour, select this card if offered")
    take.add_argument("--match-point", action="store_true", help="Start both competitors one round away from winning the match")
    take.add_argument("--story-point", action="store_true", help="Start gold at 4-3 sets, both one round from this set")
    take.add_argument("--hold-after-land", type=int, default=0, help="Wait for both landings, face each other, then release the bots after this many ticks")
    take.add_argument("--scout-seeds", type=int, default=0, help="Survey consecutive seeds in the standalone player without writing frames")
    take.add_argument("--rehearse-podium", action="store_true", help="Use a recorded match to survey normal jump/dash inputs after the podium unlocks")
    take.add_argument("--ceremony", action="store_true", help="Keep Main's results presenter and capture the full player window")
    take.add_argument("--capture-from", type=int, default=0, help="First frame saved to disk; earlier ticks still run normally")
    for slot in (1, 2):
        take.add_argument(f"--p{slot}", choices=["practice", "rush", "easy", "hard"], default="practice")
        take.add_argument(f"--cards{slot}", nargs="*", type=int)
    take.add_argument("--spawn", nargs=4, type=float, metavar=("P1X", "P1Y", "P2X", "P2Y"))
    take.add_argument("--replay", type=Path, help="Recorded inputs.csv, same map, cards, seed and spawn")
    args = parser.parse_args()
    if args.mode == "prepare":
        prepare(args.source, args.player, args.editor)
    else:
        if args.store_tour and not args.tour:
            parser.error("--store-tour requires --tour")
        if min(args.frames, args.stride, args.width, args.height) < 1:
            parser.error("Frame count, stride and resolution must be positive")
        if not 0 <= args.capture_from < args.frames:
            parser.error("First saved frame must lie inside the run")
        if (args.match_point and args.story_point) or min(args.hold_after_land,args.scout_seeds) < 0:
            parser.error("Choose one starting score and nonnegative direction settings")
        if args.rehearse_podium and (not args.replay or not args.story_point or args.scout_seeds):
            parser.error("Podium rehearsal needs a story-point replay")
        record(args)


if __name__ == "__main__":
    main()
