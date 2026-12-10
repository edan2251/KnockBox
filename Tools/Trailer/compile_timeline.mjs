// Run with Node 24+. Use the unmodified, pinned HyperFrames source shipped with the edit.
import { readFile } from "node:fs/promises";
import { stripTypeScriptTypes } from "node:module";
import { join } from "node:path";

const vendor = process.argv[2];
const loadSource = async (name) => stripTypeScriptTypes(
  await readFile(join(vendor, name + ".ts"), "utf8"), { mode: "transform" });
const asModule = (source) => "data:text/javascript;base64," + Buffer.from(source).toString("base64");
const contractModule = asModule(await loadSource("compositionContract"));
const { readClipTiming } = await import(contractModule);
const mediaSource = (await loadSource("mediaDuration")).replace('"./compositionContract.js"', JSON.stringify(contractModule));
const { readMediaOffsetSeconds, readPlaybackRate } = await import(asModule(mediaSource));
const { exportClipWindow } = await import(asModule(await loadSource("parityContract")));
let input = "";
for await (const chunk of process.stdin) input += chunk;
const { root, clips } = JSON.parse(input);
const fps = Number(root["data-fps"]);
const duration = Number(root["data-duration"]);
const frame = (seconds) => Math.round(seconds * fps);
const compiled = clips.map(({ tag, attributes }) => {
  const getAttribute = (name) => attributes[name] ?? null;
  const timing = readClipTiming({ getAttribute });
  if (timing.diagnostics.length || timing.start === null || timing.duration === null)
    throw Error("Invalid HyperFrames clip " + attributes.id + ": " + JSON.stringify(timing.diagnostics));
  const range = exportClipWindow(timing.start, timing.start + timing.duration, fps);
  if (readPlaybackRate(getAttribute) !== 1) throw Error("This native export supports normal-speed clips");
  return { tag, id: attributes.id, src: attributes.src, start: frame(range.start), end: frame(range.end),
    mediaStart: frame(readMediaOffsetSeconds(getAttribute)), volume: Number(attributes["data-volume"] ?? 1),
    fadeIn: Number(attributes["data-fade-in"] ?? 0), fadeOut: Number(attributes["data-fade-out"] ?? 0) };
});
process.stdout.write(JSON.stringify({ width: Number(root["data-width"]), height: Number(root["data-height"]),
  fps, frames: frame(duration), clips: compiled }));
