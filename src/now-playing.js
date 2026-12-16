(() => {
  const session = navigator.mediaSession;
  const metadata = session?.metadata;
  const absoluteImage = value => {
    try {
      if (location.protocol === "about:" && /^data:image\/png;base64,/i.test(value) && value.length < 5600000) return value;
      const url = new URL(value, document.baseURI);
      return url.protocol === "https:" && !url.username && !url.password ? url.href : "";
    } catch { return ""; }
  };
  const artwork = [...(metadata?.artwork || [])].map(item => ({
    src: absoluteImage(item.src),
    size: Math.max(0, ...String(item.sizes || "").split(/\s+/).map(s => Number(s.split("x")[0]) || 0))
  })).filter(item => item.src).sort((a,b) => b.size-a.size);
  let title = metadata?.title || "", artist = metadata?.artist || "", cover = artwork[0]?.src || "";
  let source = metadata ? "media-session" : "none";
  if (location.hostname === "music.youtube.com") {
    const player = document.querySelector("ytmusic-player-bar");
    if (player) {
      title ||= player.querySelector(".title")?.textContent?.trim() || "";
      artist ||= player.querySelector(".byline")?.textContent?.trim() || "";
      const img = player.querySelector("yt-img-shadow img");
      cover ||= absoluteImage(img?.currentSrc || img?.src || "");
      if (title || cover) source = "youtube-music-player";
    }
  }
  const media = [...document.querySelectorAll("audio,video")];
  const playing = media.length ? media.some(item => !item.paused && !item.ended && item.readyState >= 2)
    : session?.playbackState === "playing";
  return {title:String(title).slice(0,300),artist:String(artist).slice(0,300),
    album:String(metadata?.album||"").slice(0,300),artwork:cover,playing,source};
})()
