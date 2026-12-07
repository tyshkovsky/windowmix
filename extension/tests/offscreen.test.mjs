import test from "node:test";
import assert from "node:assert/strict";

function deferred() {
  let resolve;
  const promise = new Promise(done => { resolve = done; });
  return {promise, resolve};
}

function fakeStream() {
  const track = {readyState:"live", stop(){}, addEventListener(){}};
  return {getAudioTracks:() => [track], getTracks:() => [track]};
}

test("live gain updates bypass blocked capture and accept only the extension popup", async () => {
  let listener;
  const firstReplacementRead = deferred();
  const replacementStream = deferred();
  const parameters = [];
  const url = path => "chrome-extension://test/" + path;
  const popup = {id:"test", url:url("popup.html")};
  const worker = {id:"test", url:url("background.js")};
  const globals = {
    chrome:{
      runtime:{
        id:"test",
        getURL:url,
        onMessage:{addListener:fn => { listener = fn; }}
      }
    },
    navigator:{
      mediaDevices:{
        async getUserMedia(constraints) {
          if (constraints.audio.mandatory.chromeMediaSourceId === "blocked") {
            firstReplacementRead.resolve();
            return replacementStream.promise;
          }
          return fakeStream();
        }
      }
    },
    AudioContext:class {
      state = "suspended";
      currentTime = 1;
      destination = {};
      async resume() { this.state = "running"; }
      createMediaStreamSource() { return {connect(){}, disconnect(){}}; }
      createGain() {
        const gain = {
          value:1,
          cancelAndHoldAtTime(){},
          setValueAtTime(value) { this.value = value; },
          linearRampToValueAtTime(value) { this.value = value; }
        };
        parameters.push(gain);
        return {gain, connect(){}, disconnect(){}};
      }
    }
  };
  const originals = new Map(Object.keys(globals).map(key => [key, Object.getOwnPropertyDescriptor(globalThis,key)]));
  for (const [key,value] of Object.entries(globals)) {
    Object.defineProperty(globalThis,key,{value, configurable:true, writable:true});
  }

  const call = (message, sender = worker) => new Promise(resolve => {
    listener({target:"audio", ...message},sender,resolve);
  });
  let replacement;
  try {
    await import("../offscreen.js");
    const request = (deck, tabId, streamId) => call({type:"start",deck,info:{tabId},streamId});
    assert.equal((await request("A",1,"a")).ok,true);
    assert.equal((await request("B",2,"b")).ok,true);
    replacement = request("B",3,"blocked");
    await firstReplacementRead.promise;

    let response;
    listener({target:"audio",type:"set-live",patch:{position:1}},popup,answer => { response = answer; });
    // Let other immediate work run while the existing assignment stays blocked.
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(response,{ok:true});
    assert.equal(parameters[0].value,0);
    assert.equal(parameters[1].value,.8);

    const turn = {target:"audio", type:"set-live", patch:{position:0}};
    for (const sender of [worker, {...popup, url:url("popup.html?different")}, {...popup, id:"other"}]) {
      listener(turn,sender,() => assert.fail("Untrusted sender received a live reply"));
    }
    for (const patch of [{position:Infinity},{position:-1},{muteB:1},{unexpected:true},[]]) {
      const answer = await call({type:"set-live",patch},popup);
      assert.equal(answer.ok,false);
      assert.equal(typeof answer.error,"string");
    }
    assert.equal(parameters[0].value,0);
    assert.equal(parameters[1].value,.8);

    replacementStream.resolve(fakeStream());
    const next = await replacement;
    assert.equal(next.state.decks.B.tabId,3);
    assert.equal(next.state.controls.position,1);
    assert.equal(parameters[2].value,.8);
  } finally {
    replacementStream.resolve(fakeStream());
    if (replacement) await replacement;
    for (const [key,descriptor] of originals) {
      if (descriptor) Object.defineProperty(globalThis,key,descriptor);
      else delete globalThis[key];
    }
  }
});
