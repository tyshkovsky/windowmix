/* WindowMix mobile: local-file Web Audio transport and bounded, local PCM capture.
 * Equal-power gain, EQ frequencies and ranges follow the Windows MixMath.cs / deck-eq.js.
 * No network sources, system-output tap or microphone access without an explicit request. */
const clamp=(v,min,max)=>Math.max(min,Math.min(max,v));
const finite=(value,label)=>{if(!Number.isFinite(value))throw new RangeError(`${label} must be a finite number.`);return value;};
const number=(value,min,max,label)=>clamp(finite(value,label),min,max);
const RATE_MIN=.5,RATE_MAX=2,EQ_MIN=-12,EQ_MAX=12;
const EQ_BANDS=[['lowshelf',230,1],['peaking',1100,.82],['highshelf',4300,1]];
const MAX_DECODE_BYTES=180*1024*1024,MAX_PCM_BYTES=256*1024*1024;
export const MAX_RECORD_SECONDS=120;
const assertBuffer=buffer=>{if(!buffer||!Number.isInteger(buffer.length)||buffer.length<1||!Number.isInteger(buffer.numberOfChannels)||buffer.numberOfChannels<1||buffer.numberOfChannels>32||!Number.isFinite(buffer.sampleRate)||buffer.sampleRate<=0||typeof buffer.getChannelData!=='function')throw new TypeError('An audio buffer is required.');return buffer;};
const duration=buffer=>buffer.length/buffer.sampleRate;
const mod=(n,d)=>((n%d)+d)%d;
function rangeOf(buffer,start=0,end=duration(assertBuffer(buffer))){
  assertBuffer(buffer);const total=duration(buffer);
  finite(start,'Selection start');finite(end,'Selection end');
  if(start<0||end>total+1e-8||end<=start||start>=total)throw new RangeError('Select a non-empty range inside the audio.');
  const from=clamp(Math.round(start*buffer.sampleRate),0,buffer.length),to=clamp(Math.round(end*buffer.sampleRate),0,buffer.length);
  if(to<=from)throw new RangeError('Select at least one audio frame.');return {from,to,start:from/buffer.sampleRate,end:to/buffer.sampleRate};
}
export function mixGains(position=.5,trimA=1,trimB=1,master=1,muteA=false,muteB=false,linear=false){
  const x=number(position,0,1,'Crossfader'),m=number(master,0,1,'Master');
  const a=x===1?0:linear?1-x:Math.cos(x*Math.PI/2),b=x===0?0:linear?x:Math.sin(x*Math.PI/2);
  return {A:muteA?0:a*number(trimA,0,1,'Deck A volume')*m,B:muteB?0:b*number(trimB,0,1,'Deck B volume')*m};
}
export function waveform(buffer,bins=200){
  assertBuffer(buffer);if(!Number.isInteger(bins)||bins<1||bins>16384)throw new RangeError('Waveform bins must be between 1 and 16384.');
  const count=Math.min(bins,buffer.length),channels=Array.from({length:buffer.numberOfChannels},(_,c)=>buffer.getChannelData(c)),result=[];
  for(let b=0;b<count;b++){
    const from=Math.floor(b*buffer.length/count),to=Math.floor((b+1)*buffer.length/count);let min=Infinity,max=-Infinity;
    for(const channel of channels)for(let i=from;i<to;i++){const value=channel[i];if(Number.isFinite(value)){if(value<min)min=value;if(value>max)max=value;}}
    if(!Number.isFinite(min))min=max=0;result.push({min,max,peak:Math.max(Math.abs(min),Math.abs(max))});
  }return result;
}
export function exportWav(buffer,start=0,end=duration(assertBuffer(buffer))){
  const {from,to}=rangeOf(buffer,start,end),channels=buffer.numberOfChannels,rate=buffer.sampleRate,frames=to-from,bytes=frames*channels*2;
  if(!Number.isInteger(rate)||rate>0xffffffff||rate*channels*2>0xffffffff||bytes>0xffffffff-36)throw new RangeError('This selection exceeds the WAV format limit.');
  const payload=new ArrayBuffer(44+bytes),view=new DataView(payload);let offset=0;
  const ascii=s=>{for(const ch of s)view.setUint8(offset++,ch.charCodeAt(0));};
  const u32=n=>{view.setUint32(offset,n,true);offset+=4;},u16=n=>{view.setUint16(offset,n,true);offset+=2;};
  ascii('RIFF');u32(bytes+36);ascii('WAVEfmt ');u32(16);u16(1);u16(channels);u32(rate);u32(rate*channels*2);u16(channels*2);u16(16);ascii('data');u32(bytes);
  const data=Array.from({length:channels},(_,c)=>buffer.getChannelData(c));
  for(let i=from;i<to;i++)for(let c=0;c<channels;c++){const s=data[c][i];view.setInt16(offset,Number.isFinite(s)?clamp(Math.round(s*32768),-32768,32767):0,true);offset+=2;}
  return new Blob([payload],{type:'audio/wav'});
}
const safeDisconnect=(from,to)=>{try{if(to)from?.disconnect(to);else from?.disconnect();}catch{}};
const safeStop=node=>{try{node?.stop();}catch{}};
const stopTracks=stream=>{for(const track of stream?.getTracks?.()||[])try{track.stop();}catch{}};
const deckState=()=>({buffer:null,name:'',playing:false,position:0,rate:1,loop:false,volume:1,muted:false,eq:[0,0,0]});
// Schedule smooth EQ/mixer updates without accumulating obsolete automation.
function ramp(parameter,value,now,seconds=.024){
  let held=false;try{if(typeof parameter.cancelAndHoldAtTime==='function'){parameter.cancelAndHoldAtTime(now);held=true;}}catch{}
  if(!held){const current=parameter.value;parameter.cancelScheduledValues?.(now);parameter.setValueAtTime(current,now);}
  parameter.linearRampToValueAtTime(value,now+seconds);
}
const loopPoints=(deck)=>{if(!deck.loop||!deck.buffer)return null;return deck.loop===true?{start:0,end:duration(deck.buffer)}:deck.loop;};
const normalizedLoop=(position,loop)=>loop&&position>=loop.end?loop.start+mod(position-loop.start,loop.end-loop.start):position;
const inputError=err=>err?.name==='NotAllowedError'||err?.name==='PermissionDeniedError'?'Microphone permission was denied. Allow it in your browser settings, then try again.':err?.name==='NotFoundError'?'No available microphone was found.':err?.name==='NotReadableError'?'The microphone is busy or unavailable.':err?.message||'The microphone could not be opened.';

export class AudioEngine {
  constructor(options={}){
    this.decks={A:deckState(),B:deckState()};this.mix={position:.5,master:.8,linear:false};
    this._ctx=null;this._graphs={};this._master=null;this._audition=null;this._preview=null;this._capture=null;
    this._factory=options.contextFactory||null;this._media=options.mediaDevices;
    this._maxRecordSeconds=number(options.maxRecordSeconds??MAX_RECORD_SECONDS,.01,MAX_RECORD_SECONDS,'Maximum recording time');
  }
  get ctx(){return this._ctx;}
  // Read-only local signal tap for the non-recording chord listener. Never includes
  // private audition or preview, and callers disconnect only their own analysis branch.
  analysisSource(source){
    if(source==='mix')return this._master||null;
    if(source==='A'||source==='B')return this._graphs[source]?.tap??null;
    return null;
  }
  // Snapshot effective routing/transport identity; never read audio or mutate playback.
  // The listener must refill its own analysis window after a seek/load/rate/EQ/mix change.
  analysisFingerprint(source){
    const deck=key=>{const d=this.decks[key];return [this._graphs[key]?.source??null,d.buffer,d.playing,d.rate,...d.eq];};
    if(source==='A'||source==='B')return deck(source);
    if(source==='mix')return [...deck('A'),...deck('B'),this.decks.A.volume,this.decks.B.volume,this.decks.A.muted,this.decks.B.muted,this.mix.position,this.mix.master,this.mix.linear];
    return [];
  }
  get output(){return this._audition;} // Never connect this shared bus back into a capture source.
  get recording(){return !!this._capture&&!this._capture.sealed;}
  get recordSource(){return this._capture?.kind??null;}
  get hasRecording(){return !!this._capture;}
  get recordingLimit(){return this._maxRecordSeconds;}
  getRecordSeconds(){const c=this._capture;return c?.sampleRate?c.frames/c.sampleRate:0;}
  _ensure(){
    if(this._ctx){if(this._ctx.state==='closed')throw new Error('Audio is closed. Reload WindowMix to reconnect.');return this._ctx;}
    const Context=globalThis.AudioContext||globalThis.webkitAudioContext;
    if(!this._factory&&!Context)throw new Error('This browser does not support Web Audio.');
    const ctx=this._factory?this._factory():new Context({latencyHint:'interactive'});
    this._ctx=ctx;this._master=ctx.createGain();this._audition=ctx.createGain();
    this._master.gain.value=this.mix.master;this._audition.gain.value=this.mix.master;
    this._master.connect(ctx.destination);this._audition.connect(ctx.destination);
    for(const key of ['A','B']){
      const deck=this.decks[key],filters=EQ_BANDS.map(([type,f,q],i)=>{const n=ctx.createBiquadFilter();n.type=type;n.frequency.value=f;n.Q.value=q;n.gain.value=deck.eq[i];return n;});
      filters[0].connect(filters[1]);filters[1].connect(filters[2]);
      const fader=ctx.createGain(),tap=filters[2];tap.connect(fader);fader.connect(this._master);
      // Both channels are measured separately so an anti-phase stereo signal cannot disappear from the meter.
      let meters,splitter=null;
      if(typeof ctx.createChannelSplitter==='function'){
        const stereo=ctx.createGain();stereo.channelCount=2;stereo.channelCountMode='explicit';tap.connect(stereo);
        splitter=ctx.createChannelSplitter(2);stereo.connect(splitter);meters=[0,1].map(i=>{const a=ctx.createAnalyser();a.fftSize=1024;splitter.connect(a,i);return a;});
      }else{const a=ctx.createAnalyser();a.fftSize=1024;tap.connect(a);meters=[a];}
      this._graphs[key]={filters,fader,tap,meters,meterData:meters.map(a=>new Float32Array(a.fftSize)),source:null,startedAt:0,startOffset:deck.position,splitter};
    }
    this._applyMix(false);return ctx;
  }
  async ready(){
    const ctx=this._ensure();if(ctx.state!=='running'){
      if(typeof ctx.resume!=='function')throw new Error('Audio playback is unavailable.');
      await ctx.resume();
      if(ctx.state!=='running')throw new Error('Tap Play to allow audio playback in this browser.');
    }return this;
  }
  async decode(file){
    if(!file||typeof file.arrayBuffer!=='function')throw new TypeError('Choose a local audio file.');
    if(Number.isFinite(file.size)&&file.size>MAX_DECODE_BYTES)throw new RangeError('This file is too large for the mobile preview (180 MB maximum).');
    const ctx=this._ensure(),bytes=await file.arrayBuffer();
    if(!(bytes instanceof ArrayBuffer)||bytes.byteLength<1||bytes.byteLength>MAX_DECODE_BYTES)throw new Error('Choose a non-empty local audio file below 180 MB.');
    let buffer;try{buffer=await new Promise((resolve,reject)=>{const pending=ctx.decodeAudioData(bytes,resolve,reject);if(pending?.then)pending.then(resolve,reject);});}
    catch{throw new Error('This file could not be decoded. Try a WAV, MP3 or another local format supported by your browser.');}
    assertBuffer(buffer);if(buffer.length*buffer.numberOfChannels*4>MAX_PCM_BYTES)throw new RangeError('This audio is too long to hold in the mobile preview. Choose a shorter file.');return buffer;
  }
  _deck(key){const d=this.decks[key];if(key!=='A'&&key!=='B'||!d)throw new RangeError('Select Deck A or Deck B.');return d;}
  _applyMix(smooth=true){
    if(!this._ctx)return;const {A,B}=this.decks,m=this.mix,now=this.ctx.currentTime;
    const gains=mixGains(m.position,A.volume,B.volume,1,A.muted,B.muted,m.linear);
    for(const key of ['A','B']){const p=this._graphs[key].fader.gain;if(smooth)ramp(p,gains[key],now,.024);else p.value=gains[key];}
    for(const node of [this._master,this._audition]){if(smooth)ramp(node.gain,m.master,now,.024);else node.gain.value=m.master;}
  }
  setMix(patch={}){
    const next={...this.mix};if('position'in patch)next.position=number(patch.position,0,1,'Crossfader');if('master'in patch)next.master=number(patch.master,0,1,'Master');if('linear'in patch)next.linear=!!patch.linear;
    this.mix=next;this._applyMix();return {...next};
  }
  getDeckPosition(key){
    const d=this._deck(key),g=this._graphs[key];if(!d.buffer)return 0;
    if(d.playing&&g?.source){const p=g.startOffset+Math.max(0,this.ctx.currentTime-g.startedAt)*d.rate,loop=loopPoints(d);
      d.position=loop?normalizedLoop(p,loop):Math.min(duration(d.buffer),p);
      if(!loop&&p>=duration(d.buffer)){this._haltDeck(key);d.position=duration(d.buffer);}
    }return d.position;
  }
  _haltDeck(key){const d=this._deck(key),g=this._graphs[key];d.playing=false;if(g?.source){const source=g.source;g.source=null;source.onended=null;safeStop(source);safeDisconnect(source);}}
  loadDeck(key,buffer,name='Untitled audio'){
    const d=this._deck(key);assertBuffer(buffer);this._haltDeck(key);d.buffer=buffer;d.name=typeof name==='string'&&name.trim()?name:'Untitled audio';d.position=0;d.loop=false;
    return d;
  }
  unloadDeck(key){
    const d=this._deck(key);this._haltDeck(key);d.buffer=null;d.name='';d.position=0;d.loop=false;
    const g=this._graphs[key];if(g){g.startOffset=0;g.startedAt=this.ctx.currentTime;}return d;
  }
  _startDeck(key){
    const d=this._deck(key);if(!d.buffer)throw new Error(`Load local audio on Deck ${key} first.`);
    const ctx=this._ensure(),g=this._graphs[key],total=duration(d.buffer),loop=loopPoints(d);
    d.position=normalizedLoop(d.position,loop);if(d.position>=total)d.position=loop?loop.start:0;
    const source=ctx.createBufferSource();source.buffer=d.buffer;source.playbackRate.value=d.rate;
    if(loop){source.loop=true;source.loopStart=loop.start;source.loopEnd=loop.end;}
    source.connect(g.filters[0]);g.source=source;g.startedAt=ctx.currentTime;g.startOffset=d.position;d.playing=true;
    source.onended=()=>{if(g.source!==source)return;g.source=null;d.playing=false;if(!loopPoints(d))d.position=duration(d.buffer);safeDisconnect(source);};
    try{source.start(0,d.position);}catch(err){g.source=null;d.playing=false;safeDisconnect(source);throw err;}return d;
  }
  playDeck(key){const d=this._deck(key);if(d.playing){this.getDeckPosition(key);if(d.playing)return d;}return this._startDeck(key);}
  pauseDeck(key){const d=this._deck(key);this.getDeckPosition(key);this._haltDeck(key);return d;}
  seekDeck(key,seconds){
    const d=this._deck(key);finite(seconds,'Deck position');if(!d.buffer)return 0;const was=d.playing,total=duration(d.buffer);this._haltDeck(key);
    d.position=normalizedLoop(clamp(seconds,0,total),loopPoints(d));if(was&&d.position<total)this._startDeck(key);return d.position;
  }
  setDeck(key,patch={}){
    const d=this._deck(key),next={rate:d.rate,volume:d.volume,muted:d.muted,eq:d.eq,loop:d.loop};
    if('rate'in patch)next.rate=number(patch.rate,RATE_MIN,RATE_MAX,'Playback rate');if('volume'in patch)next.volume=number(patch.volume,0,1,'Deck volume');if('muted'in patch)next.muted=!!patch.muted;
    if('eq'in patch){if(!Array.isArray(patch.eq)||patch.eq.length!==3)throw new TypeError('Equalizer needs low, mid and high gains.');next.eq=patch.eq.map((v)=>number(v,EQ_MIN,EQ_MAX,'EQ gain'));}
    if('loop'in patch){if(typeof patch.loop==='boolean')next.loop=patch.loop;else{if(!d.buffer||!patch.loop||typeof patch.loop!=='object')throw new TypeError('Choose a valid loop range.');const r=rangeOf(d.buffer,patch.loop.start,patch.loop.end);next.loop={start:r.start,end:r.end};}}
    const priorRate=d.rate,oldLoop=JSON.stringify(d.loop),oldEq=d.eq;this.getDeckPosition(key);const was=d.playing,g=this._graphs[key];
    Object.assign(d,next);
    if(g){const now=this.ctx.currentTime;for(let i=0;i<3;i++)if(oldEq[i]!==d.eq[i])ramp(g.filters[i].gain,d.eq[i],now);
      if(was&&g.source&&oldLoop!==JSON.stringify(next.loop)){this._haltDeck(key);d.position=normalizedLoop(d.position,loopPoints(d));this._startDeck(key);}
      else if(was&&g.source&&priorRate!==d.rate){g.startOffset=d.position;g.startedAt=now;g.source.playbackRate.setValueAtTime(d.rate,now);}
    }
    if('volume'in patch||'muted'in patch)this._applyMix();return d;
  }
  getStereoMeter(key){
    const d=this._deck(key),g=this._graphs[key];if(!d.playing||!g||this.ctx.state!=='running')return [0,0];
    const peaks=g.meters.map((a,i)=>{const data=g.meterData[i];let peak=0;
      if(typeof a.getFloatTimeDomainData==='function'){a.getFloatTimeDomainData(data);for(const v of data)peak=Math.max(peak,Math.abs(v)||0);}
      else{const bytes=new Uint8Array(a.fftSize);a.getByteTimeDomainData(bytes);for(const v of bytes)peak=Math.max(peak,Math.abs((v-128)/128));}return clamp(peak,0,1);});
    return [peaks[0]||0,peaks[1]??peaks[0]??0];
  }
  getMeter(key){return Math.max(...this.getStereoMeter(key));}
  preview(buffer,start=0,end=duration(assertBuffer(buffer)),rate=1,loop=false,gain=1){
    const r=rangeOf(buffer,start,end);rate=number(rate,RATE_MIN,RATE_MAX,'Preview rate');gain=number(gain,0,Math.pow(10,18/20),'Preview gain');this.stopPreview();
    const ctx=this._ensure(),source=ctx.createBufferSource(),level=ctx.createGain();source.buffer=buffer;source.playbackRate.value=rate;level.gain.value=gain;
    source.connect(level);level.connect(this._audition);if(loop){source.loop=true;source.loopStart=r.start;source.loopEnd=r.end;}
    const p={source,level,start:r.start,end:r.end,rate,loop:!!loop,startedAt:ctx.currentTime};this._preview=p;
    source.onended=()=>{if(this._preview===p)this._clearPreview(p);};
    try{if(loop)source.start(0,r.start);else source.start(0,r.start,r.end-r.start);}catch(err){this._clearPreview(p);throw err;}
    return source;
  }
  getPreviewPosition(){const p=this._preview;if(!p)return null;const length=p.end-p.start,elapsed=Math.max(0,this.ctx.currentTime-p.startedAt)*p.rate;if(!p.loop&&elapsed>=length){this.stopPreview();return null;}return p.start+(p.loop?mod(elapsed,length):elapsed);}
  get previewing(){return this.getPreviewPosition()!==null;}
  _clearPreview(p){if(this._preview===p)this._preview=null;p.source.onended=null;safeDisconnect(p.source);safeDisconnect(p.level);}
  stopPreview(){const p=this._preview;if(p){this._clearPreview(p);safeStop(p.source);}}
  async startRecord(source='mic'){
    if(!['mic','mix','A','B'].includes(source))throw new RangeError('Choose microphone, mix, Deck A or Deck B.');
    if(this._capture)throw new Error('Finish the current take before recording another.');
    if((source==='A'||source==='B')&&!this.decks[source].buffer)throw new Error(`Load local audio on Deck ${source} first.`);
    const c={kind:source,stream:null,tap:null,node:null,silent:null,chunks:[],frames:0,sampleRate:0,channels:0,limitFrames:0,sealed:false,timer:null,startedAt:0,tracks:[]};this._capture=c;
    try{
      await this.ready();if(this._capture!==c||c.sealed)throw new Error('Recording was cancelled.');const ctx=this.ctx;
      if(typeof ctx.createScriptProcessor!=='function')throw new Error('Local recording is unavailable in this browser.');
      if(source==='mic'){
        const devices=this._media??globalThis.navigator?.mediaDevices;if(!devices?.getUserMedia)throw new Error('Microphone recording needs a secure HTTPS page and browser support.');
        let stream;try{stream=await devices.getUserMedia({audio:{echoCancellation:false,noiseSuppression:false,autoGainControl:false,channelCount:{ideal:2}},video:false});}catch(err){throw new Error(inputError(err));}
        if(this._capture!==c||c.sealed){stopTracks(stream);throw new Error('Recording was cancelled.');}
        c.stream=stream;c.tap=ctx.createMediaStreamSource(stream);const tracks=stream.getAudioTracks?.()||stream.getTracks?.()||[],n=tracks[0]?.getSettings?.().channelCount;c.channels=n===1?1:2;
        if(!tracks.length)throw new Error('No available microphone audio track.');
        for(const track of tracks){const ended=()=>this._sealCapture(c);track.addEventListener?.('ended',ended);c.tracks.push([track,ended]);}
      }else{c.tap=source==='mix'?this._master:this._graphs[source].tap;c.channels=2;}
      c.sampleRate=ctx.sampleRate;c.limitFrames=Math.max(1,Math.floor(c.sampleRate*this._maxRecordSeconds));c.startedAt=ctx.currentTime;
      const processor=ctx.createScriptProcessor(2048,c.channels,1),silent=ctx.createGain();silent.gain.value=0;c.node=processor;c.silent=silent;
      processor.onaudioprocess=event=>{
        if(this._capture!==c||c.sealed)return;const b=event.inputBuffer,n=Math.min(b.length,c.limitFrames-c.frames);if(n<=0){this._sealCapture(c);return;}
        const chunk=[];for(let i=0;i<c.channels;i++){const channel=b.getChannelData(Math.min(i,b.numberOfChannels-1));chunk.push(Float32Array.from(channel.subarray(0,n)));}
        c.chunks.push(chunk);c.frames+=n;if(c.frames>=c.limitFrames)this._sealCapture(c);
      };
      c.tap.connect(processor);processor.connect(silent);silent.connect(ctx.destination);
      // The audio-frame cap is exact; wall safety guard releases microphones if the page suspends or delivery stalls.
      c.timer=setTimeout(()=>this._sealCapture(c),Math.ceil((this._maxRecordSeconds+2)*1000));c.timer?.unref?.();return true;
    }catch(error){this._sealCapture(c);if(this._capture===c)this._capture=null;throw error;}
  }
  _sealCapture(c){if(!c||c.sealed)return;c.sealed=true;clearTimeout(c.timer);if(c.node)c.node.onaudioprocess=null;
    if(c.node)safeDisconnect(c.tap,c.node);safeDisconnect(c.node);safeDisconnect(c.silent);if(c.stream)safeDisconnect(c.tap);
    for(const [track,ended] of c.tracks)track.removeEventListener?.('ended',ended);stopTracks(c.stream);c.stream=null;}
  async stopRecord(){
    const c=this._capture;if(!c)throw new Error('There is no recording to finish.');this._sealCapture(c);this._capture=null;
    if(!c.frames||!c.sampleRate)throw new Error('No audio was recorded. Try a longer take.');
    const buffer=this.ctx.createBuffer(c.channels,c.frames,c.sampleRate);let offset=0;
    for(const chunk of c.chunks){const n=chunk[0].length;for(let channel=0;channel<c.channels;channel++)buffer.getChannelData(channel).set(chunk[channel],offset);offset+=n;}
    c.chunks.length=0;const source=c.kind==='mic'?'Microphone':c.kind==='mix'?'Mix':`Deck ${c.kind}`;return {buffer,name:`${source} recording`};
  }
  exportWav(buffer,start=0,end=duration(assertBuffer(buffer))){return exportWav(buffer,start,end);}
  stopAll(){for(const key of ['A','B'])this.pauseDeck(key);this.stopPreview();if(this._capture)this._sealCapture(this._capture);}
}
