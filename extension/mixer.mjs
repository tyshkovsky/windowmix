const GAIN_RAMP_SECONDS = .008;

export const defaults = () => ({position:0,master:0.8,levelA:1,levelB:1,muteA:false,muteB:false,linear:false});
export function validatePatch(patch) {
  if (!patch || typeof patch !== "object" || Array.isArray(patch)) throw new Error("Invalid mixer controls.");
  const clean = {};
  for (const [key,value] of Object.entries(patch)) {
    if (["position","master","levelA","levelB"].includes(key)) {
      if (!Number.isFinite(value) || value < 0 || value > 1) throw new Error("Level must be between 0 and 1.");
    } else if (["muteA","muteB","linear"].includes(key)) {
      if (typeof value !== "boolean") throw new Error("Invalid switch value.");
    } else throw new Error("Unknown mixer control.");
    clean[key] = value;
  }
  return clean;
}
export function gains(p) {
  const x = p.position;
  return {
    A: p.muteA ? 0 : (x === 1 ? 0 : p.linear ? 1-x : Math.cos(x*Math.PI/2))*p.levelA*p.master,
    B: p.muteB ? 0 : (x === 0 ? 0 : p.linear ? x : Math.sin(x*Math.PI/2))*p.levelB*p.master
  };
}
export class TabMixer {
  constructor({createContext, getStream, changed = () => {}}) {
    this.createContext=createContext; this.getStream=getStream; this.changed=changed;
    this.context=null; this.decks={A:null,B:null}; this.controls=defaults(); this.error="";
  }
  snapshot() {
    return {controls:{...this.controls},decks:Object.fromEntries(["A","B"].map(key=>[key,this.decks[key]?.info ?? null])),
      output:this.context?.state ?? "idle",error:this.error,gains:gains(this.controls)};
  }
  updateControls(patch) {
    Object.assign(this.controls,validatePatch(patch));
    this.apply();
  }
  set(patch) {
    this.updateControls(patch);
    return this.snapshot();
  }
  apply() {
    if (!this.context) return;
    const values=gains(this.controls);
    const now=this.context.currentTime;
    for(const key of ["A","B"]) {
      const entry=this.decks[key], target=values[key];
      if(!entry || entry.target===target) continue;
      const param=entry.gain.gain;
      // Start at the current gain, even if a previous move is still ramping.
      param.cancelAndHoldAtTime(now);
      param.linearRampToValueAtTime(target,now+GAIN_RAMP_SECONDS);
      entry.target=target;
    }
  }
  async start(key,info,streamId) {
    if(!["A","B"].includes(key) || !Number.isInteger(info?.tabId)) throw new Error("Invalid deck.");
    const other=key==="A"?"B":"A";
    if(this.decks[other]?.info.tabId===info.tabId) throw new Error("That tab is already in the other deck. Choose a different tab.");
    if(this.decks[key]?.info.tabId===info.tabId) return this.snapshot();
    let stream,source,gain;
    try {
      stream=await this.getStream(streamId);
      if(!stream.getAudioTracks().some(track=>track.readyState==="live")) throw new Error("This tab did not provide an audio track.");
      if(!this.context || this.context.state==="closed") this.context=this.createContext();
      await this.context.resume();
      if(this.context.state!=="running") throw new Error("Audio output is suspended. Release tabs, then try again.");
      source=this.context.createMediaStreamSource(stream); gain=this.context.createGain();
      const target=gains(this.controls)[key];
      gain.gain.setValueAtTime(target,this.context.currentTime);
      source.connect(gain); gain.connect(this.context.destination);
      // Replace only after new capture succeeds. Release restores the old tab's normal sound.
      this.release(key);
      const entry={stream,source,gain,target,info:{tabId:info.tabId,title:String(info.title||"Audio tab").slice(0,200)}};
      this.decks[key]=entry;
      for(const track of stream.getAudioTracks()) track.addEventListener("ended",()=>{
        if(this.decks[key]===entry) { this.release(key); this.error="Deck "+key+" capture ended. Open the extension on that tab to reconnect."; this.changed(); }
      },{once:true});
      this.error=""; this.changed(); return this.snapshot();
    } catch(error) {
      source?.disconnect(); gain?.disconnect(); stream?.getTracks().forEach(track=>track.stop());
      this.error=error.message; this.changed(); throw error;
    }
  }
  release(key) {
    if(!["A","B"].includes(key)) throw new Error("Invalid deck.");
    const entry=this.decks[key]; this.decks[key]=null;
    if(entry) { entry.source.disconnect(); entry.gain.disconnect(); entry.stream.getTracks().forEach(track=>track.stop()); }
    return this.snapshot();
  }
  async stop() {
    this.release("A"); this.release("B");
    if(this.context) { await this.context.close(); this.context=null; }
    this.error=""; return this.snapshot();
  }
}
