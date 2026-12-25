import {test} from 'node:test';
import assert from 'node:assert/strict';
import {AudioEngine,waveform,exportWav,mixGains,MAX_RECORD_SECONDS} from '../dist/audio.mjs';

// A deterministic Web Audio protocol harness. It validates graph routing, source lifetime,
// exact captured PCM and time bookkeeping; it does not pretend to be a device/audio driver.
class Param {constructor(value=1){this.value=value;this.events=[];}cancelAndHoldAtTime(t){this.events.push(['hold',t]);}cancelScheduledValues(t){this.events.push(['cancel',t]);}setValueAtTime(v,t){this.events.push(['set',v,t]);this.value=v;}linearRampToValueAtTime(v,t){this.events.push(['ramp',v,t]);this.value=v;}}
class Node {constructor(ctx,kind){this.ctx=ctx;this.kind=kind;this.links=[];this.gain=new Param();this.frequency=new Param();this.Q=new Param();this.playbackRate=new Param();this.started=[];this.stopped=0;ctx.nodes.push(this);}connect(node,port=0){this.links.push({node,port});return node;}disconnect(node){this.links=node?this.links.filter(l=>l.node!==node):[];}start(...args){this.started.push(args);}stop(){this.stopped++;}getFloatTimeDomainData(data){data.fill(0);data[0]=this.peak||0;}}
class Buffer {constructor(channels,frames,rate,data){this.numberOfChannels=channels;this.length=frames;this.sampleRate=rate;this.duration=frames/rate;this.data=Array.from({length:channels},(_,i)=>data?Float32Array.from(data[i]):new Float32Array(frames));}getChannelData(c){return this.data[c];}}
class Ctx {constructor(){this.currentTime=0;this.state='suspended';this.sampleRate=100;this.nodes=[];this.destination=new Node(this,'destination');}async resume(){this.state='running';}createGain(){return new Node(this,'gain');}createBiquadFilter(){return new Node(this,'filter');}createChannelSplitter(){return new Node(this,'splitter');}createAnalyser(){return new Node(this,'analyser');}createBufferSource(){return new Node(this,'source');}createScriptProcessor(n,channels){const p=new Node(this,'capture');p.size=n;p.channels=channels;return p;}createMediaStreamSource(stream){const p=new Node(this,'microphone');p.stream=stream;return p;}createBuffer(c,n,r){return new Buffer(c,n,r);}decodeAudioData(bytes,ok){const buffer=new Buffer(1,bytes.byteLength,100);ok(buffer);return Promise.resolve(buffer);}step(t){this.currentTime+=t;}last(kind){return this.nodes.filter(n=>n.kind===kind).at(-1);}}
class Track {constructor(){this.stopped=0;this.events=new Map();}getSettings(){return {channelCount:1};}addEventListener(key,fn){this.events.set(key,fn);}removeEventListener(key,fn){if(this.events.get(key)===fn)this.events.delete(key);}stop(){this.stopped++;}}
const make=(opts={})=>{const ctx=new Ctx(),audio=new AudioEngine({contextFactory:()=>ctx,...opts});return {audio,ctx};};
const buffer=(n=1000,c=2)=>new Buffer(c,n,100);
const near=(x,y)=>assert.ok(Math.abs(x-y)<1e-8,`${x} != ${y}`);
const isLinked=(a,b)=>a.links.some(l=>l.node===b);

test('gains follow pinned desktop equal-power/linear MixMath; real waveform uses both channels',()=>{
  assert.deepEqual(mixGains(0,.8,.9,.5),{A:.4,B:0});assert.deepEqual(mixGains(1,.8,.9,.5),{A:0,B:.45});
  const mid=mixGains(.5,1,1,1);near(mid.A,Math.SQRT1_2);near(mid.B,Math.SQRT1_2);assert.deepEqual(mixGains(.5,.4,.8,.5,true,false,true),{A:0,B:.2});
  const b=new Buffer(2,4,4,[[.25,-.5,.75,.1],[-.75,.4,-.9,.2]]),w=waveform(b,2);near(w[0].min,-.75);near(w[0].max,Math.fround(.4));near(w[1].min,Math.fround(-.9));near(w[1].max,.75);assert.equal(waveform(b,20).length,4);
});
test('WAV has exact independent PCM channels and shared frame boundary',async()=>{
  const b=new Buffer(2,5,10,[[0,1,-1,.25,.5],[.5,-.5,.125,0,-.25]]),blob=exportWav(b,.1,.4),v=new DataView(await blob.arrayBuffer());
  const text=(i,n)=>String.fromCharCode(...new Uint8Array(v.buffer,i,n));assert.equal(blob.type,'audio/wav');assert.equal(text(0,4),'RIFF');assert.equal(text(8,8),'WAVEfmt ');assert.equal(text(36,4),'data');assert.equal(v.getUint16(22,true),2);assert.equal(v.getUint32(24,true),10);assert.equal(v.getUint32(40,true),12);assert.equal(v.byteLength,56);
  assert.deepEqual(Array.from({length:6},(_,i)=>v.getInt16(44+2*i,true)),[32767,-16384,-32768,4096,8192,0]);
  const a=await exportWav(b,0,.24).arrayBuffer(),c=await exportWav(b,.24,.5).arrayBuffer();assert.equal(a.byteLength+c.byteLength-88,5*4);assert.throws(()=>exportWav(b,.3,.2));assert.throws(()=>exportWav(b,0,.001));
});
test('local decoding, real graph routes, transport rate/seek/pause, stale nodes, mixer, independent stereo meter',async()=>{
  const {audio,ctx}=make();assert.equal(audio.ctx,null);const decoded=await audio.decode(new Blob([new Uint8Array(8)]));assert.equal(decoded.length,8);assert.equal(ctx.state,'suspended');await audio.ready();
  const a=buffer(),b=buffer();audio.loadDeck('A',a,'a.wav');audio.loadDeck('B',b,'b.wav');assert.equal(audio.decks.A.playing,false);
  audio.setDeck('A',{eq:[3,-2,7],volume:.4});audio.setMix({position:0,master:.5});const ga=audio._graphs.A,gb=audio._graphs.B;
  assert.deepEqual(ga.filters.map(f=>[f.type,f.frequency.value,f.gain.value]),[['lowshelf',230,3],['peaking',1100,-2],['highshelf',4300,7]]);near(ga.fader.gain.value,.4);near(gb.fader.gain.value,0);near(audio._master.gain.value,.5);near(audio.output.gain.value,.5);
  assert.ok(isLinked(ga.filters[2],ga.fader));assert.ok(isLinked(ga.fader,audio._master));assert.ok(isLinked(audio._master,ctx.destination));
  audio.playDeck('A');const first=ga.source,stale=first.onended;assert.deepEqual(first.started,[[0,0]]);assert.ok(isLinked(first,ga.filters[0]));ctx.step(2);near(audio.getDeckPosition('A'),2);audio.setDeck('A',{rate:1.5});assert.equal(ga.source,first);ctx.step(2);near(audio.getDeckPosition('A'),5);
  audio.seekDeck('A',4);const second=ga.source;assert.notEqual(first,second);assert.equal(first.stopped,1);stale();assert.equal(audio.decks.A.playing,true);ctx.step(1);near(audio.getDeckPosition('A'),5.5);audio.pauseDeck('A');ctx.step(2);near(audio.getDeckPosition('A'),5.5);
  audio.playDeck('A');ga.meters[0].peak=.2;ga.meters[1].peak=.8;near(audio.getStereoMeter('A')[0],Math.fround(.2));near(audio.getMeter('A'),Math.fround(.8));audio.setDeck('A',{muted:true});near(ga.fader.gain.value,0);audio.setMix({position:.5,linear:true,master:.8});near(gb.fader.gain.value,.5);near(audio._master.gain.value,.8);
  audio.seekDeck('A',9.95);ctx.step(1);near(audio.getDeckPosition('A'),10);assert.equal(audio.decks.A.playing,false);audio.playDeck('A');near(audio.getDeckPosition('A'),0);audio.stopAll();assert.equal(audio.getMeter('A'),0);
});
test('exact loop regions use source seconds and real preview start/stop without old callbacks',async()=>{
  const {audio,ctx}=make();await audio.ready();const b=buffer();audio.loadDeck('A',b);audio.seekDeck('A',3);audio.setDeck('A',{loop:{start:3,end:5}});audio.playDeck('A');let source=audio._graphs.A.source;assert.equal(source.loop,true);near(source.loopStart,3);near(source.loopEnd,5);
  ctx.step(3.5);near(audio.getDeckPosition('A'),4.5);audio.setDeck('A',{rate:2});ctx.step(1);near(audio.getDeckPosition('A'),4.5);audio.setDeck('A',{loop:false});assert.notEqual(source,audio._graphs.A.source);near(audio.getDeckPosition('A'),4.5);
  const p=audio.preview(b,.11,.4,.5,false,.5);assert.equal(p.started[0][0],0);near(p.started[0][1],.11);near(p.started[0][2],.29);ctx.step(.2);near(audio.getPreviewPosition(),.21);const stale=p.onended;const q=audio.preview(b,2,4,2,true,1);assert.equal(p.stopped,1);stale();assert.equal(audio.previewing,true);ctx.step(2);near(audio.getPreviewPosition(),2);audio.stopPreview();assert.equal(q.stopped,1);assert.equal(audio.getPreviewPosition(),null);
});
test('bounded actual PCM capture from pre-fader deck and post-master mix, no monitoring or destructive disconnect',async()=>{
  const {audio,ctx}=make({maxRecordSeconds:.03});assert.equal(MAX_RECORD_SECONDS,120);await audio.ready();audio.loadDeck('A',buffer());await audio.startRecord('A');const cap=ctx.last('capture'),ga=audio._graphs.A;assert.equal(audio.recording,true);assert.ok(isLinked(ga.tap,cap));assert.equal(cap.links[0].node.gain.value,0);assert.ok(isLinked(cap.links[0].node,ctx.destination));assert.ok(!isLinked(audio.output,cap));
  cap.onaudioprocess({inputBuffer:new Buffer(2,5,100,[[.1,.2,.3,.4,.5],[-.1,-.2,-.3,-.4,-.5]])});assert.equal(audio.recording,false);assert.equal(audio.hasRecording,true);near(audio.getRecordSeconds(),.03);assert.ok(isLinked(ga.tap,ga.fader));assert.ok(!isLinked(ga.tap,cap));
  const {buffer:b,name}=await audio.stopRecord();assert.equal(name,'Deck A recording');assert.equal(b.length,3);assert.deepEqual([...b.getChannelData(0)],Array.from(Float32Array.from([.1,.2,.3])));assert.deepEqual([...b.getChannelData(1)],Array.from(Float32Array.from([-.1,-.2,-.3])));assert.equal(audio.hasRecording,false);
  await audio.startRecord('mix');const mixCap=ctx.last('capture');assert.ok(isLinked(audio._master,mixCap));assert.ok(!isLinked(audio.output,mixCap));mixCap.onaudioprocess({inputBuffer:new Buffer(2,1,100,[[.25],[-.25]])});audio.stopAll();assert.ok(isLinked(audio._master,ctx.destination));assert.equal(audio.hasRecording,true);assert.equal((await audio.stopRecord()).buffer.length,1);
  // Initialising capture failure must never disconnect the audible source bus.
  ctx.createScriptProcessor=()=>{throw new Error('Processor blocked');};await assert.rejects(audio.startRecord('mix'),/Processor blocked/);assert.ok(isLinked(audio._master,ctx.destination));assert.equal(audio.hasRecording,false);
});
test('microphone permission, mono PCM and cleanup only after explicit request; cancellation/denial',async()=>{
  const track=new Track(),stream={getAudioTracks:()=>[track],getTracks:()=>[track]};let prompts=0;const {audio,ctx}=make({mediaDevices:{async getUserMedia(constraints){prompts++;assert.equal(constraints.audio.echoCancellation,false);return stream;}}});
  await audio.ready();assert.equal(prompts,0);await audio.startRecord('mic');assert.equal(prompts,1);const cap=ctx.last('capture');assert.equal(cap.channels,1);assert.ok(isLinked(ctx.last('microphone'),cap));await assert.rejects(audio.startRecord('mic'),/Finish/);cap.onaudioprocess({inputBuffer:new Buffer(1,2,100,[[.4,.6]])});const take=await audio.stopRecord();assert.equal(take.buffer.numberOfChannels,1);assert.equal(take.name,'Microphone recording');assert.equal(track.stopped,1);assert.equal(track.events.size,0);
  const denied=make({mediaDevices:{async getUserMedia(){throw Object.assign(new Error('no'),{name:'NotAllowedError'});}}}).audio;await assert.rejects(denied.startRecord('mic'),/permission was denied/i);assert.equal(denied.hasRecording,false);
  let release;const lateTrack=new Track(),pending=make({mediaDevices:{getUserMedia:()=>new Promise(r=>release=r)}}).audio;const started=pending.startRecord('mic');while(!release)await Promise.resolve();pending.stopAll();release({getAudioTracks:()=>[lateTrack],getTracks:()=>[lateTrack]});await assert.rejects(started,/cancelled/);assert.equal(lateTrack.stopped,1);assert.equal(pending.hasRecording,false);
});
