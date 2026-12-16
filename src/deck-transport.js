// Replace /*WINDOWMIX_COMMAND*/{} with a JSON command before evaluating.
// Polling sample reapplies the chosen deck speed only when the media changes.
// It never creates a Web Audio graph or reads a provider's authentication data.
(command => {
  const stateKey = "__windowMixTransportV1";
  const state = globalThis[stateKey] || (globalThis[stateKey] = {
    requestedRate: null, preservePitch: true, element: null, trackKey: "", afterAd: false,
    loop: null, loopMark: null, loopReason: ""
  });
  const finite = value => typeof value === "number" && Number.isFinite(value);
  const clampRate = value => Math.max(0.5, Math.min(2, value));
  const text = value => String(value || "").slice(0, 300);
  const metadata = navigator.mediaSession?.metadata;
  const title = text(metadata?.title);
  const artist = text(metadata?.artist);
  // Return an opaque track identity instead of exposing signed media URLs.
  const hash = value => {
    let result = 2166136261;
    for (let i = 0; i < value.length; i++) result = Math.imul(result ^ value.charCodeAt(i), 16777619);
    return (result >>> 0).toString(16);
  };
  const selectMedia = (includeEnded = null) => {
    const media = [...document.querySelectorAll("audio,video")]
      .filter(item => item.readyState >= 1 && (!item.ended || item === includeEnded));
    const playing = media.filter(item => !item.paused && !item.ended);
    const selected = playing.length === 1 ? playing[0]
      : playing.length === 0 && media.includes(state.element) ? state.element
      : playing.length === 0 && media.length === 1 ? media[0] : null;
    return {element: selected, ambiguous: playing.length > 1 || (!selected && media.length > 1)};
  };
  const isAdvert = () => Boolean(document.querySelector(".html5-video-player.ad-showing, .html5-video-player.ad-interrupting"));
  const mediaSource = item => String(item?.currentSrc || item?.src || "");
  const {element, ambiguous} = selectMedia();
  const adPlaying = isAdvert();
  const source = mediaSource(element);
  const mediaSessionKey = title ? hash("song\n" + title.trim() + "\n" + artist.trim()) : "";
  const trackKey = element ? hash(source + "\n" + title + "\n" + artist)
    : title || artist ? hash("metadata\n" + title + "\n" + artist) : "";
  const scanTrackKey = source.startsWith("blob:") && mediaSessionKey ? mediaSessionKey : trackKey;
  const op = command?.op || "sample";
  let reason = adPlaying ? "advertisement" : ambiguous ? "multiple-media" : element ? "" : "no-media";
  let ok = !reason;
  let appliedTime = null;
  const pitchProperty = element && ("preservesPitch" in element ? "preservesPitch"
    : "webkitPreservesPitch" in element ? "webkitPreservesPitch" : null);
  const rateSupported = Boolean(element && typeof element.playbackRate === "number");
  const seekableRanges = item => {
    const ranges = [];
    if (!item) return ranges;
    try {
      const seekable = item.seekable;
      for (let i = 0; i < seekable.length; i++) {
        const start = seekable.start(i), end = seekable.end(i);
        if (finite(start) && finite(end) && end >= start) ranges.push([start, end]);
      }
    } catch { /* An unloaded or protected stream can expose no seekable range. */ }
    return ranges;
  };
  const ranges = seekableRanges(element);
  const validRange = (available, start, end) => available.some(([from, to]) => start >= from && end <= to);
  const clearLoop = (status = "") => {
    state.loop?.dispose();
    state.loop = null;
    state.loopMark = null;
    state.loopReason = status;
  };
  const activeSection = state.loop || state.loopMark;
  if (activeSection && (adPlaying || activeSection.element !== element || activeSection.trackKey !== trackKey))
    clearLoop(adPlaying ? "advertisement" : "loop-track-changed");

  const setLoop = (start, end, bars = null) => {
    if (!finite(start) || !finite(end) || end - start < .15) return "loop-invalid-range";
    if (!ranges.length) return "seek-unsupported";
    if (!validRange(ranges, start, end)) return "outside-seekable-range";
    clearLoop();

    let timer = null, wrapping = false;
    const events = ["play", "playing", "pause", "timeupdate", "seeked", "ratechange", "ended"];
    const loop = {
      element, trackKey, start, end, bars,
      dispose() {
        if (timer !== null) clearTimeout(timer);
        for (const event of events) element.removeEventListener(event, check);
        element.removeEventListener("seeking", checkSeek);
        element.removeEventListener("emptied", clearLoadedMedia);
      }
    };
    const clearLoadedMedia = () => clearLoop("loop-track-changed");
    const checkSeek = () => {
      if (!wrapping && (element.currentTime < start || element.currentTime >= end))
        clearLoop("loop-seeked-outside");
    };
    function check() {
      if (state.loop !== loop) return;
      if (timer !== null) { clearTimeout(timer); timer = null; }
      const position = element.currentTime;
      const nowMetadata = navigator.mediaSession?.metadata;
      if (isAdvert()) { clearLoop("advertisement"); return; }
      if (element.isConnected === false || mediaSource(element) !== source ||
          text(nowMetadata?.title) !== title || text(nowMetadata?.artist) !== artist) {
        clearLoop("loop-track-changed"); return;
      }
      if (!element.seeking) {
        if (wrapping) {
          wrapping = false;
          if (!finite(position) || position < start - .04 || position >= end) {
            clearLoop("seek-rejected"); return;
          }
        }
        if (position >= end) {
          if (element.paused && !element.ended) return;
          if (selectMedia(element.ended ? element : null).element !== element) {
            clearLoop("loop-track-changed"); return;
          }
          if (!validRange(seekableRanges(element), start, end)) {
            clearLoop("outside-seekable-range"); return;
          }
          try {
            const restart = element.ended;
            wrapping = true;
            element.currentTime = start;
            if (!element.seeking && Math.abs(element.currentTime - start) > .04) {
              clearLoop("seek-rejected"); return;
            }
            if (restart) element.play().catch(() => { if (state.loop === loop) clearLoop("loop-play-rejected"); });
          } catch { clearLoop("seek-rejected"); return; }
        } else if (position < start - .04) {
          clearLoop("loop-seeked-outside"); return;
        }
      }
      if (!element.paused && timer === null) {
        const rate = finite(element.playbackRate) && element.playbackRate > 0 ? element.playbackRate : 1;
        const wait = element.seeking ? 70 : Math.min(110, Math.max(12, (end - element.currentTime) * 1000 / rate));
        timer = setTimeout(check, wait);
      }
    }
    state.loop = loop;
    for (const event of events) element.addEventListener(event, check);
    element.addEventListener("seeking", checkSeek);
    element.addEventListener("emptied", clearLoadedMedia);
    check();
    return state.loop ? "" : state.loopReason;
  };
  const setRate = (rate, preservePitch) => {
    if (!rateSupported) return "rate-unsupported";
    try {
      if (pitchProperty) element[pitchProperty] = preservePitch;
      element.playbackRate = rate;
      return Math.abs(element.playbackRate - rate) <= 0.001 ? "" : "platform-rate-override";
    } catch { return "rate-rejected"; }
  };
  if (adPlaying) state.afterAd = true;
  if (op === "loop-clear") {
    clearLoop();
    reason = "";
    ok = true;
  } else if (ok) {
    const changed = state.element !== element || state.trackKey !== trackKey || state.afterAd;
    state.element = element;
    state.trackKey = trackKey;
    state.afterAd = false;
    if (op === "rate" || op === "reset") {
      const requested = op === "reset" ? 1 : command.rate;
      const preservePitch = op === "reset" || command.preservesPitch !== false;
      if (!finite(requested)) reason = "invalid-rate";
      else {
        const rate = clampRate(requested);
        reason = setRate(rate, preservePitch);
        if (!reason) { state.requestedRate = rate; state.preservePitch = preservePitch; }
      }
    } else if (op === "loop-bars") {
      const {bars, bpm, expectedTrack} = command;
      if (!Number.isInteger(bars) || bars < 1 || bars > 32 || !finite(bpm) || bpm < 30 || bpm > 300)
        reason = "loop-invalid-bars";
      else if (expectedTrack && expectedTrack !== scanTrackKey) reason = "loop-track-changed";
      else if (element.seeking) reason = "loop-player-seeking";
      else {
        const start = element.currentTime;
        reason = setLoop(start, start + bars * 4 * 60 / bpm, bars);
      }
    } else if (op === "loop-in") {
      if (element.seeking) reason = "loop-player-seeking";
      else if (!finite(element.currentTime) || !validRange(ranges, element.currentTime, element.currentTime))
        reason = ranges.length ? "outside-seekable-range" : "seek-unsupported";
      else {
        clearLoop();
        state.loopMark = {element, trackKey, start: element.currentTime};
      }
    } else if (op === "loop-out") {
      if (element.seeking) reason = "loop-player-seeking";
      else if (!state.loopMark) reason = "loop-no-in";
      else reason = setLoop(state.loopMark.start, element.currentTime);
    } else if (op === "seek" || op === "nudge") {
      const input = op === "seek" ? command.time : command.seconds;
      if (!finite(input) || (op === "nudge" && Math.abs(input) > 1)) reason = "invalid-seek";
      else if (!ranges.length) reason = "seek-unsupported";
      else {
        const desired = op === "seek" ? input : element.currentTime + input;
        const duration = element.duration;
        const target = Math.max(0, finite(duration) ? Math.min(duration, desired) : desired);
        if (!finite(target) || !ranges.some(([start, end]) => target >= start && target <= end)) reason = "outside-seekable-range";
        else {
          try { element.currentTime = target; appliedTime = target; }
          catch { reason = "seek-rejected"; }
        }
      }
    } else if (op !== "sample") reason = "unknown-command";
    else if (changed && state.requestedRate !== null) reason = setRate(state.requestedRate, state.preservePitch);
    ok = !reason;
  }
  const actualRate = element && finite(element.playbackRate) ? element.playbackRate : null;
  const rateMatches = state.requestedRate === null ? null : actualRate !== null && Math.abs(state.requestedRate - actualRate) <= 0.001;
  if (ok && op === "sample" && rateMatches === false) { reason = "platform-rate-override"; ok = false; }
  return {
    ok, supported: Boolean(element) && !ambiguous && !adPlaying, reason,
    rateSupported, seekSupported: ranges.length > 0 && !adPlaying && !ambiguous,
    rate: actualRate, requestedRate: state.requestedRate, rateMatches,
    pitchSupported: Boolean(pitchProperty), preservesPitch: pitchProperty ? Boolean(element[pitchProperty]) : null,
    currentTime: element && finite(element.currentTime) ? element.currentTime : null,
    duration: element && finite(element.duration) ? element.duration : null,
    paused: element ? Boolean(element.paused) : true,
    playing: Boolean(element && !element.paused && !element.ended && element.readyState >= 2),
    seeking: Boolean(element?.seeking), appliedTime, adPlaying, title, artist, trackKey,
    mediaSessionKey, isAdaptiveMedia: source.startsWith("blob:"),
    loopStart: state.loop?.start ?? state.loopMark?.start ?? null,
    loopEnd: state.loop?.end ?? null, loopBars: state.loop?.bars ?? null, loopReason: state.loopReason || "",
    sampledAt: Date.now()
  };
})(/*WINDOWMIX_COMMAND*/{})
