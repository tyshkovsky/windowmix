// Replace /*WINDOWMIX_COMMAND*/{} with a JSON command before evaluating.
// Polling sample reapplies the chosen deck speed only when the media changes.
// It never creates a Web Audio graph or reads a provider's authentication data.
(command => {
  const stateKey = "__windowMixTransportV1";
  const state = globalThis[stateKey] || (globalThis[stateKey] = {
    requestedRate: null, preservePitch: true, element: null, trackKey: "", afterAd: false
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
  const media = [...document.querySelectorAll("audio,video")].filter(item => item.readyState >= 1 && !item.ended);
  const playing = media.filter(item => !item.paused);
  let element = playing.length === 1 ? playing[0]
    : playing.length === 0 && media.includes(state.element) ? state.element
    : playing.length === 0 && media.length === 1 ? media[0] : null;
  const ambiguous = playing.length > 1 || (!element && media.length > 1);
  const adPlaying = Boolean(document.querySelector(".html5-video-player.ad-showing, .html5-video-player.ad-interrupting"));
  const source = String(element?.currentSrc || element?.src || "");
  const mediaSessionKey = title ? hash("song\n" + title.trim() + "\n" + artist.trim()) : "";
  const trackKey = element ? hash(source + "\n" + title + "\n" + artist)
    : title || artist ? hash("metadata\n" + title + "\n" + artist) : "";
  const op = command?.op || "sample";
  let reason = adPlaying ? "advertisement" : ambiguous ? "multiple-media" : element ? "" : "no-media";
  let ok = !reason;
  let appliedTime = null;
  const pitchProperty = element && ("preservesPitch" in element ? "preservesPitch"
    : "webkitPreservesPitch" in element ? "webkitPreservesPitch" : null);
  const rateSupported = Boolean(element && typeof element.playbackRate === "number");
  const ranges = [];
  if (element) {
    try {
      for (let i = 0; i < element.seekable.length; i++) {
        const start = element.seekable.start(i), end = element.seekable.end(i);
        if (finite(start) && finite(end) && end >= start) ranges.push([start, end]);
      }
    } catch { /* An unloaded or protected stream can expose no seekable range. */ }
  }
  const setRate = (rate, preservePitch) => {
    if (!rateSupported) return "rate-unsupported";
    try {
      if (pitchProperty) element[pitchProperty] = preservePitch;
      element.playbackRate = rate;
      return Math.abs(element.playbackRate - rate) <= 0.001 ? "" : "platform-rate-override";
    } catch { return "rate-rejected"; }
  };
  if (adPlaying) state.afterAd = true;
  if (ok) {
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
    sampledAt: Date.now()
  };
})(/*WINDOWMIX_COMMAND*/{})
