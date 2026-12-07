import test from "node:test";
import assert from "node:assert/strict";
import {createControlUpdates} from "../control-updates.mjs";

const settle = () => new Promise(resolve => setImmediate(resolve));

test("the first move is immediate and a busy mixer receives the final position, not a backlog", async () => {
  const sent = [];
  let release;
  const first = new Promise(resolve => { release = resolve; });
  const controls = createControlUpdates(patch => {
    sent.push(patch);
    return sent.length === 1 ? first : Promise.resolve();
  }, assert.fail);

  controls.push({position:.05});
  assert.deepEqual(sent,[{position:.05}]);
  assert.equal(controls.active,true);
  for(let i=1;i<=200;i++) controls.push({position:i/200});
  controls.push({levelB:.6,muteA:false});
  controls.push({position:0,levelB:.8});
  assert.equal(controls.revision,203);
  assert.equal(sent.length,1);

  release();
  await settle();
  assert.deepEqual(sent,[{position:.05},{position:0,levelB:.8,muteA:false}]);
  assert.equal(controls.active,false);
});

test("a failed write does not discard a newer move or wedge the control sender", async () => {
  const sent = [], errors = [];
  let fail;
  const first = new Promise((_,reject) => { fail = reject; });
  const controls = createControlUpdates(patch => {
    sent.push(patch);
    return sent.length === 1 ? first : Promise.resolve();
  }, error => errors.push(error.message));

  controls.push({position:1});
  controls.push({position:.4});
  fail(new Error("Audio engine unavailable"));
  await settle();
  assert.deepEqual(errors,["Audio engine unavailable"]);
  assert.deepEqual(sent,[{position:1},{position:.4}]);
  assert.equal(controls.active,false);
});
