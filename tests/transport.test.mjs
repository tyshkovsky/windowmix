import test from "node:test";
import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import vm from "node:vm";

const script = readFileSync(new URL("../src/deck-transport.js", import.meta.url), "utf8");
const mediaElement = (values = {}) => ({
  readyState: 4, paused: false, ended: false, seeking: false, playbackRate: 1,
  preservesPitch: true, currentTime: 20, duration: 180, currentSrc: "https://example.test/track?secret=not-returned",
  seekable: {length: 1, start: () => 0, end: () => 180}, ...values
});
function page(elements = [], metadata = {title: "Track", artist: "Artist"}) {
  let list = elements, advertisement = false;
  const context = vm.createContext({navigator: {mediaSession: {metadata}}, document: {
    querySelectorAll: () => list, querySelector: () => advertisement ? {} : null
  }});
  return {
    run: command => vm.runInContext(script.replaceAll("/*WINDOWMIX_COMMAND*/{}", JSON.stringify(command || {op: "sample"})), context),
    replace: elements => { list = elements; }, ad: value => { advertisement = value; }, metadata
  };
}

test("sample reports the actual selected media without altering speed", () => {
  const element = mediaElement({playbackRate: 1.1});
  const value = page([element]).run();
  assert.equal(value.ok, true); assert.equal(value.rate, 1.1);
  assert.equal(value.currentTime, 20); assert.equal(value.duration, 180);
  assert.equal(value.requestedRate, null); assert.equal(value.playing, true);
  assert.equal(JSON.stringify(value).includes("secret"), false);
});
test("speed clamps to safe range, supports key lock, and resets", () => {
  const element = mediaElement(); const view = page([element]);
  assert.equal(view.run({op: "rate", rate: 3, preservesPitch: false}).rate, 2);
  assert.equal(element.preservesPitch, false);
  assert.equal(view.run({op: "rate", rate: 0.1}).rate, 0.5);
  assert.equal(element.preservesPitch, true);
  assert.equal(view.run({op: "reset"}).rate, 1);
  assert.equal(view.run({op: "rate", rate: "1.1"}).reason, "invalid-rate");
});
test("chosen speed transfers once to a replacement media element", () => {
  const first = mediaElement(), second = mediaElement({currentSrc: "https://example.test/next"});
  const view = page([first]); view.run({op: "rate", rate: 1.15});
  view.replace([second]); assert.equal(view.run().rate, 1.15);
  assert.equal(second.playbackRate, 1.15);
  second.playbackRate = 1;
  const overridden = view.run();
  assert.equal(overridden.reason, "platform-rate-override");
  assert.equal(overridden.rateMatches, false); assert.equal(second.playbackRate, 1);
});
test("new track on same media element reapplies speed", () => {
  const element = mediaElement(); const view = page([element]);
  const before = view.run({op: "rate", rate: 1.1}).trackKey;
  element.currentSrc = "https://example.test/new-track"; element.playbackRate = 1;
  const after = view.run(); assert.equal(after.rate, 1.1); assert.notEqual(after.trackKey, before);
});
test("no media and ambiguous simultaneous playback are explicitly unsupported", () => {
  assert.equal(page([]).run({op: "rate", rate: 1.1}).reason, "no-media");
  const first = mediaElement(), second = mediaElement();
  const value = page([first, second]).run({op: "rate", rate: 1.1});
  assert.equal(value.supported, false); assert.equal(value.reason, "multiple-media");
  assert.equal(first.playbackRate, 1); assert.equal(second.playbackRate, 1);
});
test("metadata-only players expose opaque changing track identity without rate support", () => {
  const metadata = {title: "First track", artist: "Artist"};
  const view = page([], metadata);
  const first = view.run();
  assert.equal(first.reason, "no-media"); assert.equal(first.rateSupported, false);
  assert.ok(first.trackKey); assert.match(first.trackKey, /^[0-9a-f]+$/);
  metadata.title = "Second track";
  const second = view.run();
  assert.notEqual(second.trackKey, first.trackKey); assert.equal(second.supported, false);
  metadata.title = ""; metadata.artist = "";
  assert.equal(view.run().trackKey, "");
});
test("playing media is preferred over paused previews and unloaded tags", () => {
  const active = mediaElement();
  const view = page([mediaElement({paused: true}), mediaElement({readyState: 0}), active]);
  assert.equal(view.run({op: "rate", rate: 1.05}).ok, true); assert.equal(active.playbackRate, 1.05);
  active.paused = true;
  assert.equal(view.run().rate, 1.05);
});
test("known advertisements suspend transport changes, with recovery after ad", () => {
  const element = mediaElement(); const view = page([element]);
  view.run({op: "rate", rate: 1.1}); view.ad(true); element.playbackRate = 1;
  assert.equal(view.run({op: "rate", rate: 1.2}).reason, "advertisement");
  assert.equal(element.playbackRate, 1);
  assert.equal(view.run({op: "nudge", seconds: 0.1}).supported, false);
  view.ad(false); assert.equal(view.run().rate, 1.1);
});
test("rate setter rejection and silent platform override report failures", () => {
  const rejected = mediaElement();
  Object.defineProperty(rejected, "playbackRate", {get: () => 1, set: () => { throw Error("Denied"); }});
  assert.equal(page([rejected]).run({op: "rate", rate: 1.1}).reason, "rate-rejected");
  const ignored = mediaElement();
  Object.defineProperty(ignored, "playbackRate", {get: () => 1, set: () => {}});
  assert.equal(page([ignored]).run({op: "rate", rate: 1.1}).reason, "platform-rate-override");
});
test("nudge and absolute alignment use only seekable ranges", () => {
  const element = mediaElement(); const view = page([element]);
  assert.equal(view.run({op: "nudge", seconds: 0.125}).appliedTime, 20.125);
  assert.equal(view.run({op: "seek", time: 23.75}).appliedTime, 23.75);
  assert.equal(view.run({op: "nudge", seconds: 5}).reason, "invalid-seek");
  element.seekable = {length: 2, start: i => i ? 30 : 0, end: i => i ? 60 : 10};
  assert.equal(view.run({op: "seek", time: 20}).reason, "outside-seekable-range");
  assert.equal(element.currentTime, 23.75);
});
test("unseekable streams and failing seek setters do not claim alignment", () => {
  const stream = mediaElement({duration: Infinity, seekable: {length: 0}});
  const value = page([stream]).run({op: "seek", time: 10});
  assert.equal(value.duration, null); assert.equal(value.reason, "seek-unsupported");
  const rejected = mediaElement();
  Object.defineProperty(rejected, "currentTime", {get: () => 20, set: () => { throw Error("Denied"); }});
  assert.equal(page([rejected]).run({op: "seek", time: 21}).reason, "seek-rejected");
});
test("pitch support is reported honestly when absent, including legacy property", () => {
  const unsupported = mediaElement(); delete unsupported.preservesPitch;
  assert.equal(page([unsupported]).run({op: "rate", rate: 1.1}).pitchSupported, false);
  const legacy = mediaElement({webkitPreservesPitch: true}); delete legacy.preservesPitch;
  const value = page([legacy]).run({op: "rate", rate: 1.1, preservesPitch: false});
  assert.equal(value.pitchSupported, true); assert.equal(legacy.webkitPreservesPitch, false);
});

test("adaptive media exposes a stable BPM identity across stream replacements", () => {
  const track = mediaElement({currentSrc: "blob:https://example.test/first"});
  const view = page([track]);
  const first = view.run();
  track.currentSrc = "blob:https://example.test/replacement";
  const second = view.run();
  assert.equal(first.isAdaptiveMedia, true);
  assert.notEqual(first.trackKey, second.trackKey);
  assert.equal(first.mediaSessionKey, second.mediaSessionKey);
  view.metadata.title = "The next song";
  assert.notEqual(view.run().mediaSessionKey, first.mediaSessionKey);
});
