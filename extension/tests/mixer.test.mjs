import test from "node:test";
import assert from "node:assert/strict";
import {TabMixer,defaults,gains,validatePatch} from "../mixer.mjs";
const near=(actual,expected)=>assert.ok(Math.abs(actual-expected)<1e-8,actual+" != "+expected);
function harness() {
  const streams=[],contexts=[];
  let failStream=false, suspend=false, empty=false;
  const getStream=async()=>{
    if(failStream) throw Error("capture refused");
    const track={readyState:"live",stopped:false,ended:null,stop(){this.stopped=true;this.readyState="ended";},addEventListener(_,fn){this.ended=fn;}};
    const stream={track,getAudioTracks:()=>empty?[]:[track],getTracks:()=>[track]};streams.push(stream);return stream;
  };
  const createContext=()=>{
    const nodes=[];
    const context={state:"suspended",currentTime:0,destination:{},nodes,
      async resume(){this.state=suspend?"suspended":"running";},async close(){this.state="closed";},
      createMediaStreamSource(){const node={disconnected:false,connect(){},disconnect(){this.disconnected=true;}};nodes.push(node);return node;},
      createGain(){
        const gain={
          value:1,calls:[],
          cancelAndHoldAtTime(t){this.calls.push(["hold",t]);},
          setValueAtTime(v,t){this.calls.push(["set",v,t]);this.value=v;},
          linearRampToValueAtTime(v,t){this.calls.push(["ramp",v,t]);this.value=v;}
        };
        const node={disconnected:false,gain,connect(){},disconnect(){this.disconnected=true;}};
        nodes.push(node);return node;
      }
    };contexts.push(context);return context;
  };
  const mixer=new TabMixer({createContext,getStream});
  return {mixer,streams,contexts,fail(){failStream=true;},suspend(){suspend=true;},empty(){empty=true;}};
}
test("equal-power endpoints, midpoint and constant power",()=>{
  for(let i=0;i<=100;i++){const p={...defaults(),position:i/100,master:1};const g=gains(p);near(g.A*g.A+g.B*g.B,1);}
  assert.deepEqual(gains({...defaults(),master:1,position:0}),{A:1,B:0});
  assert.deepEqual(gains({...defaults(),master:1,position:1}),{A:0,B:1});
  near(gains({...defaults(),master:1,position:.5}).A,Math.SQRT1_2);
});
test("linear curve, trims, master, and mute",()=>{
  assert.deepEqual(gains({...defaults(),position:.5,linear:true,master:.8,levelA:.5,muteB:true}),{A:.2,B:0});
});
test("reject nonfinite, out-of-range and unknown controls",()=>{
  for(const patch of [{master:NaN},{position:Infinity},{position:-1},{master:1.1},{muteA:1},{hacked:true},null,[]])
    assert.throws(()=>validatePatch(patch));
});
test("captured streams connect with correct initial gain; B starts silent",async()=>{
  const {mixer}=harness();await mixer.start("A",{tabId:1,title:"A"},"a");await mixer.start("B",{tabId:2,title:"B"},"b");
  near(mixer.decks.A.gain.gain.value,.8);near(mixer.decks.B.gain.gain.value,0);
  mixer.set({position:.5});near(mixer.decks.A.gain.gain.value,.8*Math.SQRT1_2);near(mixer.decks.B.gain.gain.value,.8*Math.SQRT1_2);
});
test("fast fader reversals replace the current ramp with a short, synchronized ramp",async()=>{
  const {mixer,contexts}=harness();
  await mixer.start("A",{tabId:1},"a");await mixer.start("B",{tabId:2},"b");
  for(const [index,position] of [1,.15,.7,0].entries()){
    const now=1+index*.003;
    contexts[0].currentTime=now;
    const result=mixer.set({position});
    for(const key of ["A","B"]){
      const recent=mixer.decks[key].gain.gain.calls.slice(-2);
      assert.deepEqual(recent[0],["hold",now]);
      assert.equal(recent[1][0],"ramp");
      near(recent[1][1],result.gains[key]);
      assert.ok(recent[1][2]>now && recent[1][2]-now<=.01);
    }
    near(mixer.decks.A.gain.gain.calls.at(-1)[2],mixer.decks.B.gain.gain.calls.at(-1)[2]);
  }
});
test("duplicate updates, muted-deck trim, and the other deck do not restart ramps",async()=>{
  const {mixer}=harness();
  mixer.set({position:.5});
  await mixer.start("A",{tabId:1},"a");await mixer.start("B",{tabId:2},"b");
  const a=mixer.decks.A.gain.gain,b=mixer.decks.B.gain.gain;
  assert.equal(a.calls.length,1);assert.equal(b.calls.length,1);
  mixer.set({levelA:.4});mixer.set({levelA:.4});
  assert.equal(a.calls.length,3);assert.equal(b.calls.length,1);
  mixer.set({muteA:true});
  assert.equal(a.calls.length,5);near(a.value,0);
  mixer.set({levelA:.6});mixer.set({position:.5});
  assert.equal(a.calls.length,5);assert.equal(b.calls.length,1);
  mixer.set({muteA:false});
  near(a.value,.6*.8*Math.SQRT1_2);assert.equal(b.calls.length,1);
});
test("duplicate tab rejected before requesting another stream",async()=>{
  const h=harness();await h.mixer.start("A",{tabId:1},"a");
  await assert.rejects(h.mixer.start("B",{tabId:1},"b"));assert.equal(h.streams.length,1);
});
test("reassigning current tab is idempotent",async()=>{
  const h=harness();await h.mixer.start("A",{tabId:1},"a");await h.mixer.start("A",{tabId:1},"a");
  assert.equal(h.streams.length,1);
});
test("failed replacement preserves existing deck and gain",async()=>{
  const h=harness();await h.mixer.start("A",{tabId:1},"a");h.fail();
  await assert.rejects(h.mixer.start("A",{tabId:2},"b"));assert.equal(h.mixer.decks.A.info.tabId,1);assert.equal(h.streams[0].track.stopped,false);
});
test("successful replacement releases old graph; stale ended event cannot clear new deck",async()=>{
  const h=harness();await h.mixer.start("A",{tabId:1},"a");const old=h.mixer.decks.A;
  await h.mixer.start("A",{tabId:2},"b");assert.equal(old.stream.track.stopped,true);assert.equal(old.source.disconnected,true);
  old.stream.track.ended();assert.equal(h.mixer.decks.A.info.tabId,2);
});
test("ended stream releases its deck",async()=>{
  const h=harness();await h.mixer.start("A",{tabId:1},"a");h.streams[0].track.ended();
  assert.equal(h.mixer.decks.A,null);assert.match(h.mixer.snapshot().error,/capture ended/);
});
test("suspended output and missing audio clean up new captures",async()=>{
  for(const mode of ["suspend","empty"]){const h=harness();h[mode]();await assert.rejects(h.mixer.start("A",{tabId:1},"a"));
    assert.equal(h.streams[0].track.stopped,true);assert.equal(h.mixer.decks.A,null);}
});
test("stop releases both tracks and closes AudioContext",async()=>{
  const h=harness();await h.mixer.start("A",{tabId:1},"a");await h.mixer.start("B",{tabId:2},"b");await h.mixer.stop();
  assert.ok(h.streams.every(s=>s.track.stopped));assert.equal(h.contexts[0].state,"closed");assert.equal(h.mixer.snapshot().output,"idle");
});
