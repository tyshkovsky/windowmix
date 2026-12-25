import {test} from 'node:test';
import assert from 'node:assert/strict';
import {AudioEngine} from '../dist/audio.mjs';
import {estimateChord,ChordStabilizer,ChordListener} from '../dist/chord-listener.mjs';

// Original isolated note/chord exercises only, additive oscillator fixtures with guitar-like
// decaying partials, optional note strum offsets and reproducible broadband noise.
const SR=48000,N=32768,frequency=m=>440*Math.pow(2,(m-69)/12),pc=m=>((m%12)+12)%12;
const PARTIALS=[1,.5,.31,.2,.13,.08,.04];
function fixture(notes,{sampleRate=SR,length=N,partials=PARTIALS,amplitudes=[],detune=0,noise=0,strum=0,decay=0,phase=0}={}){
  const out=new Float32Array(length),spec=notes.map((m,i)=>({f:frequency(m)*Math.pow(2,detune/1200),amp:.105*(amplitudes[i]??1),delay:i*strum,phase:phase+i*.31}));let seed=1234567;
  for(let i=0;i<length;i++){const t=i/sampleRate;let value=0;for(const note of spec){const local=t-note.delay;if(local<0)continue;const env=Math.exp(-decay*local);for(let h=0;h<partials.length;h++)value+=note.amp*env*partials[h]*Math.sin(2*Math.PI*note.f*(h+1)*local+note.phase+h*.17);}seed=(seed*1664525+1013904223)>>>0;out[i]=value+noise*(seed/2**32*2-1);}
  return out;
}
const assertChord=(result,name)=>{assert.equal(result.status,'chord',`${name}: ${JSON.stringify(result)}`);assert.equal(result.name,name);assert.ok(result.confidence>=.69);assert.equal(result.stable,false);};

test('isolated harmonic-rich major/minor triads across all roots and two registers',()=>{
  let count=0;for(let root=40;root<64;root++)for(const type of ['major','minor']){
    const notes=[root,root+(type==='major'?4:3),root+7],r=estimateChord(fixture(notes),SR);
    assert.equal(r.status,'chord',`${notes}: ${JSON.stringify(r)}`);assert.equal(r.root,pc(root));assert.equal(r.quality,type);assert.equal(r.bassMidi,root);assert.deepEqual(r.pitchClasses,notes.map(pc).sort((a,b)=>a-b));assert.equal(r.stable,false);count++;
  }assert.equal(count,48);
});
test('guitar-like strummed voicings, inversions/extension and explicit harmonic-set ambiguity',()=>{
  for(const [name,notes] of [['E',[40,47,52,56,59,64]],['Em',[40,47,52,55,59,64]],['G',[43,47,50,55,59,67]],['D',[50,57,62,66]],['Am',[45,52,57,60,64]],['C',[48,52,55,60,64]],['C/E',[52,55,60]],['C/G',[43,48,52]],['C7',[48,52,55,58]],['Cmaj7',[48,52,55,59]],['Cadd9',[48,52,55,62]]]){
    const r=estimateChord(fixture(notes,{strum:.013,decay:1.5,noise:.003}),SR);assertChord(r,name);
  }
  const minor7=estimateChord(fixture([45,48,52,55]),SR);assert.equal(minor7.status,'uncertain');assert.equal(minor7.name,'Am7');assert.ok(minor7.alternatives.includes('C6/A'));assert.equal(minor7.stable,false);
  const aug=estimateChord(fixture([48,52,56]),SR);assert.equal(aug.status,'uncertain');assert.ok(aug.alternatives.length>=2);
});
test('quiet, DC, broadband noise, octave-rich single note, missing fundamental and power chord never assert a chord',()=>{
  assert.equal(estimateChord(new Float32Array(N),SR).status,'silence');assert.equal(estimateChord(new Float32Array(N).fill(.25),SR).status,'silence');
  const noise=estimateChord(fixture([],{noise:.3}),SR);assert.equal(noise.status,'no-chord');assert.equal(noise.name,null);
  const dyad=estimateChord(fixture([40,47]),SR);assert.equal(dyad.status,'no-chord');assert.equal(dyad.pitchClasses.length,2);
  const one=estimateChord(fixture([40],{partials:[1,.8,.67,.5,.4,.3,.2,.1]}),SR);assert.equal(one.status,'no-chord');assert.deepEqual(one.pitchClasses,[4]);
  const missing=estimateChord(fixture([36],{partials:[0,1,.6,.4,.3,.2]}),SR);assert.notEqual(missing.status,'chord');assert.equal(missing.name,null);
  let cases=0;for(let midi=26;midi<=80;midi+=2)for(const partials of [[1,.8,.6,.4,.35,.2,.17,.1],[.05,1,.8,.6,.4,.3],[0,0,1,.9,.7,.5,.3,.2],[1,1.3,1.1,.8,.7,.55]]){
    const r=estimateChord(fixture([midi],{partials,noise:.008,detune:20}),SR);assert.notEqual(r.status,'chord',`single ${midi}: ${JSON.stringify(r)}`);cases++;
  }assert.equal(cases,112);
  const cluster=estimateChord(fixture([48,49,51,54,57,59]),SR);assert.notEqual(cluster.status,'chord');
  const overlap=estimateChord(fixture([48,52,55,50,53,57],{amplitudes:[1,1,1,.8,.8,.8]}),SR);assert.notEqual(overlap.status,'chord');
});
test('bounded analysis across audio rates, modest detuning and stereo anti-phase',()=>{
  for(const sampleRate of [22050,44100,48000,96000]){
    for(const [name,notes] of [['Dm',[26,29,33]],['D',[26,30,33]],['Em',[28,31,35]],['Em',[40,47,52,55,59,64]],['C',[48,52,55]],['C/E',[52,55,60]],['C7',[48,52,55,58]],['Cmaj7',[48,52,55,59]]])assertChord(estimateChord(fixture(notes,{sampleRate}),sampleRate),name);
    assert.equal(estimateChord(fixture([26],{sampleRate}),sampleRate).status,'no-chord');
  }
  assertChord(estimateChord(fixture([48,52,55],{detune:25,noise:.02}),SR),'C');
  const left=fixture([48,52,55]),right=Float32Array.from(left,x=>-x);assertChord(estimateChord([left,right],SR),'C');
  assertChord(estimateChord([fixture([48,52]),fixture([55])],SR),'C');
  assert.equal(estimateChord(new Float32Array(4000),SR).status,'uncertain');
});
test('temporal agreement is required; changed, silent and ambiguous observations remove stale chord',()=>{
  const s=new ChordStabilizer(),C=estimateChord(fixture([48,52,55]),SR),G=estimateChord(fixture([43,47,50]),SR),silence=estimateChord(new Float32Array(N),SR);
  let r=s.push(C);assert.equal(r.status,'uncertain');assert.equal(r.stable,false);r=s.push(C);assert.equal(r.status,'chord');assert.equal(r.stable,true);
  r=s.push(G);assert.equal(r.status,'uncertain');assert.notEqual(r.name,'C');assert.equal(r.stable,false);assert.equal(s.push(G).stable,true);
  r=s.push(silence);assert.equal(r.status,'silence');assert.equal(r.name,null);assert.equal(r.stable,false);assert.equal(s.push(G).stable,false);
  const ambiguous=estimateChord(fixture([45,48,52,55]),SR);assert.equal(s.push(ambiguous).status,'uncertain');assert.equal(s.push(ambiguous).stable,false);assert.equal(s.push(G).stable,false);
});

// Actual AudioEngine graph API with a deterministic Web Audio protocol harness. The fixture
// supplies isolated PCM to the analyser methods; it does not claim a browser or hardware run.
class Param {constructor(value=1){this.value=value;}cancelAndHoldAtTime(){}cancelScheduledValues(){}setValueAtTime(v){this.value=v;}linearRampToValueAtTime(v){this.value=v;}}
class Node {constructor(ctx,kind){this.ctx=ctx;this.kind=kind;this.links=[];this.gain=new Param();this.frequency=new Param();this.Q=new Param();this.playbackRate=new Param();this.onended=null;ctx.nodes.push(this);}connect(node,port=0){this.links.push({node,port});return node;}disconnect(node){this.links=node?this.links.filter(l=>l.node!==node):[];}start(){}stop(){}getFloatTimeDomainData(out){out.fill(0);if(this.fixture)out.set(this.fixture.subarray(0,out.length));}}
class FakeContext {constructor(){this.currentTime=0;this.state='suspended';this.sampleRate=SR;this.nodes=[];this.destination=new Node(this,'destination');}async resume(){this.state='running';}createGain(){return new Node(this,'gain');}createBiquadFilter(){return new Node(this,'filter');}createChannelSplitter(){return new Node(this,'splitter');}createAnalyser(){return new Node(this,'analyser');}createBufferSource(){return new Node(this,'source');}createMediaStreamSource(stream){const p=new Node(this,'microphone');p.stream=stream;return p;}createScriptProcessor(){return new Node(this,'recorder');}step(t){this.currentTime+=t;}}
class Track {constructor(){this.stops=0;this.handlers=new Map();}stop(){this.stops++;}getSettings(){return{channelCount:1};}addEventListener(key,fn){this.handlers.set(key,fn);}removeEventListener(key,fn){if(this.handlers.get(key)===fn)this.handlers.delete(key);}}
const micStream=track=>({getTracks:()=>[track],getAudioTracks:()=>[track]});
const buffer=()=>({length:5*SR,numberOfChannels:1,sampleRate:SR,getChannelData:()=>new Float32Array(5*SR)});
const linked=(a,b)=>a.links.some(l=>l.node===b),make=(mediaDevices)=>{const ctx=new FakeContext(),engine=new AudioEngine({contextFactory:()=>ctx,mediaDevices});return {ctx,engine};};
const setPCM=(listener,pcm)=>{for(const a of listener._run.analysers)a.fixture=pcm;};

test('real engine deck/mix tap, stable windows, transport discontinuity resets, stop leaves deck audio intact',async()=>{
  const {ctx,engine}=make();await engine.ready();engine.loadDeck('A',buffer(),'A');engine.playDeck('A');engine.loadDeck('B',buffer(),'B');engine.playDeck('B');const updates=[];
  const listener=new ChordListener(engine,{onResult:r=>updates.push(r),pollMs:2000});assert.equal(listener.active,false);await listener.start('A');assert.equal(listener.active,true);
  const run=listener._run,tap=engine.analysisSource('A'),fader=engine._graphs.A.fader;assert.equal(run.source,tap);assert.ok(linked(tap,run.stereo));assert.ok(linked(tap,fader));assert.equal(run.analysers.length,2);assert.ok(run.analysers.every(a=>linked(a,run.silent)));assert.equal(run.silent.gain.value,0);assert.ok(linked(run.silent,ctx.destination));assert.ok(!linked(engine.output,run.stereo));
  setPCM(listener,fixture([48,52,55]));ctx.step(.7);let r=listener.sampleNow();assert.equal(r.status,'uncertain');assert.equal(r.name,'C');assert.equal(listener.sampleNow().stable,false);ctx.step(.26);r=listener.sampleNow();assert.equal(r.status,'chord');assert.equal(r.stable,true);
  engine.seekDeck('A',.15);setPCM(listener,fixture([43,47,50]));r=listener.sampleNow();assert.equal(r.status,'listening');assert.equal(r.name,null);ctx.step(.35);assert.equal(listener.sampleNow().status,'listening');ctx.step(.35);assert.equal(listener.sampleNow().status,'uncertain');ctx.step(.26);r=listener.sampleNow();assert.equal(r.name,'G');assert.equal(r.stable,true);
  engine.pauseDeck('A');assert.equal(listener.sampleNow().status,'silence');assert.equal(listener.result.name,null);engine.playDeck('A');assert.equal(listener.sampleNow().status,'listening');
  listener.stop();assert.equal(listener.active,false);assert.ok(!linked(tap,run.stereo));assert.ok(linked(tap,fader));assert.equal(engine.decks.B.playing,true);assert.equal(engine.decks.A.playing,true);assert.equal(listener.result.status,'stopped');
  await listener.start('mix');const mixRun=listener._run;assert.equal(mixRun.source,engine.analysisSource('mix'));assert.ok(linked(engine._master,mixRun.stereo));assert.ok(!linked(engine.output,mixRun.stereo));setPCM(listener,fixture([48,52,55]));ctx.step(.7);listener.sampleNow();ctx.step(.26);assert.equal(listener.sampleNow().stable,true);engine.setMix({position:1});assert.equal(listener.sampleNow().status,'listening');assert.equal(listener.result.name,null);listener.stop();assert.ok(linked(engine._master,ctx.destination));engine.stopAll();assert.ok(updates.some(r=>r.status==='chord'));
});
test('mic explicit permission/denial, no feedback, stop and stale permission; actual recorder conflict gate',async()=>{
  let prompts=0;const track=new Track(),devices={async getUserMedia(){prompts++;return micStream(track);}};const {ctx,engine}=make(devices),listener=new ChordListener(engine,{mediaDevices:devices,pollMs:2000});
  assert.equal(prompts,0);await engine.ready();assert.equal(prompts,0);await listener.start('mic');assert.equal(prompts,1);const run=listener._run;assert.equal(run.source.kind,'microphone');assert.deepEqual(run.source.links.map(l=>l.node),[run.stereo]);assert.equal(run.silent.gain.value,0);assert.ok(!linked(run.source,engine.output));setPCM(listener,fixture([48,52,55]));ctx.step(.7);listener.sampleNow();ctx.step(.26);assert.equal(listener.sampleNow().stable,true);listener.stop();assert.equal(track.stops,1);assert.equal(track.handlers.size,0);
  const deniedDevices={async getUserMedia(){throw Object.assign(new Error('denied'),{name:'NotAllowedError'});}},denied=make(deniedDevices),deniedListener=new ChordListener(denied.engine,{mediaDevices:deniedDevices});await assert.rejects(deniedListener.start('mic'),/permission was denied/i);assert.equal(deniedListener.active,false);assert.equal(deniedListener.result.status,'error');
  let release;const delayedTrack=new Track(),delayedDevices={getUserMedia:()=>new Promise(resolve=>{release=resolve;})},delayed=make(delayedDevices),delayedListener=new ChordListener(delayed.engine,{mediaDevices:delayedDevices,pollMs:2000});
  const pending=delayedListener.start('mic');while(!release)await Promise.resolve();delayed.engine.loadDeck('B',buffer(),'B');await delayedListener.start('B');release(micStream(delayedTrack));await assert.rejects(pending,/cancelled/i);assert.equal(delayedTrack.stops,1);assert.equal(delayedListener.source,'B');assert.equal(delayedListener.active,true);delayedListener.stop();
  const recordTrack=new Track(),recordDevices={async getUserMedia(){return micStream(recordTrack);}},record=make(recordDevices);await record.engine.startRecord('mic');const conflict=new ChordListener(record.engine,{mediaDevices:recordDevices});await assert.rejects(conflict.start('mic'),/Stop microphone recording/);assert.equal(record.engine.recording,true);record.engine.stopAll();await assert.rejects(record.engine.stopRecord(),/No audio/);assert.equal(recordTrack.stops,1);
});
test('browser visibility/interrupt stops active microphone and late granted microphone stays inactive',async()=>{
  const original=globalThis.document;const events=new Map(),doc={hidden:false,addEventListener:(k,fn)=>events.set(k,fn),removeEventListener:(k,fn)=>{if(events.get(k)===fn)events.delete(k);}};globalThis.document=doc;
  try{
    const track=new Track(),dev={async getUserMedia(){return micStream(track);}},a=make(dev),listener=new ChordListener(a.engine,{mediaDevices:dev,pollMs:2000});await listener.start('mic');doc.hidden=true;events.get('visibilitychange')();assert.equal(listener.active,false);assert.equal(track.stops,1);assert.equal(listener.result.status,'stopped');assert.equal(events.size,0);doc.hidden=false;
    let release;const pendingTrack=new Track(),delay={getUserMedia:()=>new Promise(r=>release=r)},b=make(delay),late=new ChordListener(b.engine,{mediaDevices:delay});const pending=late.start('mic');while(!release)await Promise.resolve();doc.hidden=true;events.get('visibilitychange')();release(micStream(pendingTrack));await assert.rejects(pending,/cancelled/i);assert.equal(pendingTrack.stops,1);assert.equal(late.active,false);assert.equal(late.result.status,'stopped');doc.hidden=false;
    const interruptedTrack=new Track(),interruptDevices={async getUserMedia(){return micStream(interruptedTrack);}},c=make(interruptDevices),interrupted=new ChordListener(c.engine,{mediaDevices:interruptDevices,pollMs:2000});await interrupted.start('mic');c.ctx.state='suspended';assert.equal(interrupted.sampleNow().status,'error');assert.equal(interruptedTrack.stops,1);assert.equal(interrupted.active,false);
  }finally{if(original===undefined)delete globalThis.document;else globalThis.document=original;}
});
