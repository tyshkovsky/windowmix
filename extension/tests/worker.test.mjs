import test from "node:test";
import assert from "node:assert/strict";
import {TabMixer} from "../mixer.mjs";
test("worker permissions, serialization, restart, and tab cleanup",async()=>{
  let listener,tabRemoved,exists=false,creates=0,captures=0;
  let state={controls:{},decks:{A:null,B:null}};
  const tabs=new Map([[1,{id:1,active:true,url:"https://music.example",title:"Music A"}],[2,{id:2,active:true,url:"https://audio.example",title:"Music B"}],[3,{id:3,active:true,url:"chrome://settings",title:"Settings"}]]);
  const url=path=>"chrome-extension://test/"+path;
  globalThis.chrome={
    runtime:{id:"test",getURL:url,getContexts:async()=>exists?[{}]:[],onMessage:{addListener:fn=>listener=fn},
      sendMessage:async message=>{
        if(message.type==="start") state.decks[message.deck]=message.info;
        if(message.type==="stop") state.decks={A:null,B:null};
        if(message.type==="tabClosed") for(const key of ["A","B"]) if(state.decks[key]?.tabId===message.tabId) state.decks[key]=null;
        return {ok:true,state:structuredClone(state)};
      }},
    offscreen:{createDocument:async()=>{creates++;exists=true;},closeDocument:async()=>{exists=false;}},
    tabs:{get:async id=>tabs.get(id),onRemoved:{addListener:fn=>tabRemoved=fn}},
    tabCapture:{getMediaStreamId:async()=>{assert.equal(exists,true);captures++;await new Promise(r=>setTimeout(r,5));return "stream";}},
    action:{setBadgeText:async()=>{},setBadgeBackgroundColor:async()=>{}}
  };
  await import("../background.js?first");
  const call=message=>new Promise((resolve,reject)=>{
    const timeout=setTimeout(()=>reject(Error("Worker failed to respond")),1000);
    listener({target:"worker",...message},{id:"test",url:url("popup.html")},reply=>{clearTimeout(timeout);resolve(reply);});
  });
  assert.equal(listener({target:"worker",type:"stop"},{id:"other",url:url("popup.html")},()=>{}),undefined);
  assert.equal((await call({type:"assign",deck:"A",tabId:3})).ok,false);
  assert.equal(captures,0);
  assert.equal((await call({type:"assign",deck:"A",tabId:1})).ok,true);
  assert.equal((await call({type:"assign",deck:"B",tabId:1})).ok,false);
  assert.equal(captures,1);
  await call({type:"assign",deck:"B",tabId:2});
  assert.equal(creates,1);
  await import("../background.js?restart");
  const recovered=await call({type:"state"});
  assert.equal(recovered.state.decks.A.tabId,1);
  assert.equal(recovered.state.decks.B.tabId,2);
  assert.equal(captures,2);
  tabRemoved(1);
  assert.equal((await call({type:"state"})).state.decks.A,null);
  // A stop queued during assignment must execute after capture has been attached.
  await Promise.all([call({type:"assign",deck:"A",tabId:1}),call({type:"stop"})]);
  assert.equal(exists,false);
  assert.deepEqual((await call({type:"state"})).state.decks,{A:null,B:null});
  delete globalThis.chrome;
});
