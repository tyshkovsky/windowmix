import {test} from 'node:test';
import assert from 'node:assert/strict';
import {MediaStorage,StorageError,MAX_STORAGE_BYTES,MAX_STORAGE_RECORDS} from '../dist/storage.mjs';

// A deterministic IndexedDB event/transaction adapter. Persistent maps are shared across
// separate connections; transaction changes are staged and rollback on request or commit
// failure. It exercises actual production callbacks, not a second media-storage algorithm.
const copy=value=>value===undefined?undefined:structuredClone(value);
const error=(name,message=name)=>Object.assign(new Error(message),{name});
const turn=()=>new Promise(resolve=>setImmediate(resolve));
class FakeIDB {
  constructor(){this.databases=new Map();this.opens=0;this.closed=0;this.audit=[];this.requestFailure=null;this.commitFailure=null;this.barrier=null;this.behavior='normal';this.pending=[];this.noGetAll=false;}
  open(name,version){this.opens++;const req={};
    if(this.behavior==='hang'){this.pending.push(()=>{req.result=new FakeDB(this,{name,stores:new Map(),queue:[],running:null});req.onsuccess?.();});return req;}
    if(this.behavior==='blocked'){setImmediate(()=>{req.onblocked?.();this.pending.push(()=>{req.result=new FakeDB(this,{name,stores:new Map(),queue:[],running:null});req.onsuccess?.();});});return req;}
    setImmediate(()=>{let state=this.databases.get(name);if(state){req.result=new FakeDB(this,state);req.onsuccess?.();return;}
      state={name,stores:new Map(),queue:[],running:null,version};const db=new FakeDB(this,state);req.result=db;
      const tx=new FakeTx(this,state,[],'versionchange',()=>{this.databases.set(name,state);req.onsuccess?.();},err=>{req.error=err;req.onerror?.();});db.upgrade=tx;req.transaction=tx;tx.start();
      try{req.onupgradeneeded?.({oldVersion:0,newVersion:version});}catch(err){tx.abort(err);}
    });return req;
  }
  next(state){if(state.running||!state.queue.length)return;const tx=state.queue.shift();state.running=tx;tx.start();}
  failRequest(store,method,name='QuotaExceededError'){this.requestFailure={store,method,error:error(name)};}
  holdCommit(){let release;const promise=new Promise(resolve=>release=resolve);this.barrier=promise;return release;}
  state(name){return this.databases.get(name);}
}
class FakeDB {
  constructor(factory,state){this.factory=factory;this.state=state;this.closed=false;this.upgrade=null;}
  get objectStoreNames(){return {contains:name=>this.state.stores.has(name)};}
  createObjectStore(name,{keyPath}){assert.equal(keyPath,'id');if(!this.upgrade)throw error('InvalidStateError');this.upgrade.maps.set(name,new Map());this.upgrade.names.push(name);return this.upgrade.objectStore(name);}
  transaction(names,mode){if(this.closed)throw error('InvalidStateError');const tx=new FakeTx(this.factory,this.state,names,mode);this.state.queue.push(tx);this.factory.next(this.state);return tx;}
  close(){if(!this.closed){this.closed=true;this.factory.closed++;}}
}
class FakeTx {
  constructor(factory,state,names,mode,oncommit=null,onfail=null){this.factory=factory;this.state=state;this.names=[...names];this.mode=mode;this.oncommit=oncommit;this.onfail=onfail;this.maps=new Map();this.jobs=[];this.started=false;this.done=false;this.scheduled=false;this.error=null;}
  start(){this.started=true;for(const name of this.names){const source=this.state.stores.get(name);if(!source)throw error('NotFoundError');this.maps.set(name,new Map(Array.from(source,([k,v])=>[k,copy(v)])));}this.schedule();}
  objectStore(name){if(!this.names.includes(name))throw error('NotFoundError');return new FakeStore(this,name);}
  enqueue(store,method,id,run,req={}){if(this.done)throw error('TransactionInactiveError');this.jobs.push({store,method,id,run,req});if(this.started)this.schedule();return req;}
  schedule(){if(this.scheduled||!this.started||this.done)return;this.scheduled=true;setImmediate(()=>{this.scheduled=false;this.process();});}
  process(){if(this.done)return;const job=this.jobs.shift();if(!job){this.commit();return;}
    const {store,method,id,run,req}=job;this.factory.audit.push({store,method,id,mode:this.mode});
    try{const injected=this.factory.requestFailure;if(injected&&injected.store===store&&injected.method===method){this.factory.requestFailure=null;throw injected.error;}
      req.result=run(this.maps.get(store));req.onsuccess?.({target:req});
    }catch(err){req.error=err;req.onerror?.({target:req});this.error=err;this.onerror?.({target:req});this.abort(err);return;}
    this.schedule();
  }
  async commit(){if(this.done)return;const barrier=this.mode==='readwrite'&&this.factory.barrier;if(barrier){this.factory.barrier=null;await barrier;}
    if(this.done)return;if(this.jobs.length){this.schedule();return;}
    if(this.mode==='readwrite'&&this.factory.commitFailure){const err=this.factory.commitFailure;this.factory.commitFailure=null;this.abort(err);return;}
    this.done=true;if(this.mode!=='readonly')for(const [name,map] of this.maps)this.state.stores.set(name,map);
    this.oncomplete?.();this.oncommit?.();this.finish();
  }
  abort(err=error('AbortError')){if(this.done)throw error('InvalidStateError');this.done=true;this.error=err;setImmediate(()=>{this.onabort?.();this.onfail?.(err);this.finish();});}
  finish(){if(this.state.running===this)this.state.running=null;this.factory.next(this.state);}
}
class FakeStore {
  constructor(tx,name){this.tx=tx;this.name=name;if(tx.factory.noGetAll)this.getAll=undefined;}
  get(id){return this.tx.enqueue(this.name,'get',id,map=>copy(map.get(id)));}
  getKey(id){return this.tx.enqueue(this.name,'getKey',id,map=>map.has(id)?id:undefined);}
  getAll(){return this.tx.enqueue(this.name,'getAll',null,map=>Array.from(map.values(),copy));}
  add(value){return this.tx.enqueue(this.name,'add',value.id,map=>{if(map.has(value.id))throw error('ConstraintError');map.set(value.id,copy(value));return value.id;});}
  put(value){return this.tx.enqueue(this.name,'put',value.id,map=>{map.set(value.id,copy(value));return value.id;});}
  delete(id){return this.tx.enqueue(this.name,'delete',id,map=>{map.delete(id);});}
  openCursor(){const req={};let index=0,rows=null;const next=()=>this.tx.enqueue(this.name,'cursor',index,map=>{rows??=Array.from(map.values(),copy);if(index>=rows.length)return null;return {value:rows[index++],continue:next};},req);return next();}
}
const media=(factory,name,limitBytes=MAX_STORAGE_BYTES,extras={})=>new MediaStorage({indexedDB:factory,name,limitBytes,...extras});
const track=(values,name='same.wav',type='audio/wav')=>new File([Uint8Array.from(values)],name,{type,lastModified:12345});
const bytes=async blob=>Array.from(new Uint8Array(await blob.arrayBuffer()));
const rejects=(promise,code)=>assert.rejects(promise,e=>e instanceof StorageError&&e.code===code,`Expected ${code}`);
const takeBuffer=(channels,rate=48000)=>({length:channels[0].length,numberOfChannels:channels.length,sampleRate:rate,getChannelData:i=>channels[i]});

test('lazy metadata-only reload, exact original file bytes, distinct same-metadata IDs',async()=>{
  const idb=new FakeIDB(),a=media(idb,'test-lazy');assert.equal(a.status,'closed');assert.equal(idb.opens,0);await a.open();assert.equal(a.status,'ready');assert.deepEqual(await a.list(),[]);assert.deepEqual(await a.usage(),{bytes:0,limit:MAX_STORAGE_BYTES});
  const f1=track([1,2,3,4]),f2=track([4,3,2,1]);assert.equal(f1.size,f2.size);assert.equal(f1.name,f2.name);assert.equal(f1.lastModified,f2.lastModified);
  const m1=await a.saveTrack(f1,{duration:2,sampleRate:48000,channels:2,frames:96000}),m2=await a.saveTrack(f2);assert.notEqual(m1.id,m2.id);assert.equal(m1.name,m2.name);assert.equal(m1.createdAt<=m1.updatedAt,true);assert.equal(m1.duration,2);assert.equal(m2.duration,null);assert.equal(m1.type,'audio/wav');assert.equal(m1.lastModified,12345);assert.deepEqual(await a.usage(),{bytes:8,limit:MAX_STORAGE_BYTES});
  a.close();const b=media(idb,'test-lazy');idb.audit=[];const rows=await b.list();assert.equal(rows.length,2);assert.deepEqual(new Set(rows.map(m=>m.id)),new Set([m1.id,m2.id]));assert.ok(rows.every(m=>!('blob'in m)&&!('buffer'in m)));assert.ok(idb.audit.every(op=>op.store==='metadata'),'Metadata listing touched a payload or accounting store');
  assert.deepEqual(await bytes((await b.read(m1.id)).blob),[1,2,3,4]);assert.deepEqual(await bytes((await b.read(m2.id)).blob),[4,3,2,1]);b.close();assert.equal(idb.opens,2);
});
test('raw captured Float32 PCM bit patterns exact and copied before transaction; independent lazy reload',async()=>{
  const idb=new FakeIDB(),a=media(idb,'test-pcm'),left=new Float32Array(new Uint32Array([0x80000000,0x3eaaaaab,0x7fc07291,0xbf800000]).buffer),right=new Float32Array(new Uint32Array([0,0x00000001,0x3f800000,0x3f000000]).buffer),expected=[left,right].map(v=>Array.from(new Uint32Array(v.buffer)));const source=takeBuffer([left,right],44100);
  const promise=a.saveTake(source,{name:'Mic 01'});left.fill(.1);right.fill(.2);const m=await promise;assert.equal(m.kind,'take');assert.equal(m.channels,2);assert.equal(m.frames,4);assert.equal(m.sampleRate,44100);assert.equal(m.duration,4/44100);assert.equal(m.bytes,32);a.close();
  const b=media(idb,'test-pcm');idb.audit=[];const list=await b.list();assert.equal(list[0].id,m.id);assert.equal(list[0].frames,4);assert.ok(idb.audit.every(o=>o.store==='metadata'));const take=await b.read(m.id);assert.deepEqual(take.channels.map(v=>Array.from(new Uint32Array(v.buffer))),expected);take.channels[0].fill(42);assert.deepEqual((await b.read(m.id)).channels.map(v=>Array.from(new Uint32Array(v.buffer))),expected);assert.deepEqual(await b.usage(),{bytes:32,limit:MAX_STORAGE_BYTES});b.close();
});
test('shared transactional budget under concurrent connections; exact replacement and individual removal',async()=>{
  const idb=new FakeIDB(),a=media(idb,'race',10);await a.open();const b=media(idb,'race',10);await b.open();
  const results=await Promise.allSettled([a.saveTrack(track([1,2,3,4,5,6],'A.wav')),b.saveTrack(track([7,8,9,10,11],'B.wav'))]);assert.equal(results.filter(r=>r.status==='fulfilled').length,1);const loser=results.find(r=>r.status==='rejected');assert.equal(loser.reason.code,'quota');const old=results.find(r=>r.status==='fulfilled').value;assert.equal((await a.usage()).bytes,old.bytes);assert.equal((await b.list()).length,1);
  const replacement=await b.saveTrack(track([11,12,13],'changed.wav'),{replaceId:old.id});assert.equal(replacement.id,old.id);assert.equal(replacement.createdAt,old.createdAt);assert.equal(replacement.name,'changed.wav');assert.equal((await a.usage()).bytes,3);assert.deepEqual(await bytes((await a.read(old.id)).blob),[11,12,13]);
  await rejects(a.saveTake(takeBuffer([new Float32Array(1)]),{replaceId:old.id}),'invalid');await rejects(a.saveTrack(track([1]),{replaceId:'wm-'+'a'.repeat(32)}),'not-found');await rejects(a.saveTrack(track(Array(11).fill(1))),'quota');
  const another=await b.saveTrack(track([14,15,16,17,18,19,20]));assert.equal((await a.usage()).bytes,10);assert.equal(await a.remove(old.id),true);assert.equal(await b.remove(old.id),false);assert.equal((await a.usage()).bytes,7);assert.equal((await b.list())[0].id,another.id);await rejects(a.read(old.id),'not-found');assert.equal(await b.remove(another.id),true);assert.deepEqual(await a.usage(),{bytes:0,limit:10});a.close();b.close();
});
test('mid-request and commit quota failures rollback old bytes, metadata, account; resolves only on complete',async()=>{
  const idb=new FakeIDB(),a=media(idb,'rollback',100);const old=await a.saveTrack(track([1,2,3]),{name:'Old'});assert.equal((await a.usage()).bytes,3);
  idb.failRequest('payloads','put');await rejects(a.saveTrack(track([7,8,9,10]),{name:'Replacement',replaceId:old.id}),'quota');assert.equal((await a.list())[0].name,'Old');assert.deepEqual(await bytes((await a.read(old.id)).blob),[1,2,3]);assert.equal((await a.usage()).bytes,3);
  idb.commitFailure=error('QuotaExceededError');await rejects(a.saveTrack(track([4,5]),{name:'Not committed'}),'quota');assert.equal((await a.list()).length,1);assert.equal((await a.usage()).bytes,3);
  idb.failRequest('payloads','delete');await rejects(a.remove(old.id),'quota');assert.deepEqual(await bytes((await a.read(old.id)).blob),[1,2,3]);assert.equal((await a.usage()).bytes,3);
  const release=idb.holdCommit();let resolved=false;const pending=a.saveTrack(track([4]),{name:'Committed'}).then(v=>{resolved=true;return v;});for(let i=0;i<20;i++)await turn();assert.equal(resolved,false,'Save acknowledged before transaction commit');release();const next=await pending;assert.equal((await a.list()).length,2);assert.equal((await a.usage()).bytes,4);assert.equal(next.name,'Committed');a.close();
});
test('unsupported/blocked/timed-out/cancelled open gives explicit failure and closes late connections',async()=>{
  const unsupported=new MediaStorage({indexedDB:null,name:'unsupported'});await rejects(unsupported.list(),'unsupported');assert.equal(unsupported.status,'unavailable');
  const idb=new FakeIDB();idb.behavior='blocked';const blocked=media(idb,'blocked');await rejects(blocked.open(),'blocked');assert.equal(blocked.status,'unavailable');idb.pending.shift()();assert.equal(idb.closed,1);assert.equal(idb.databases.size,0);
  idb.behavior='hang';const hung=media(idb,'hung',1024,{openTimeoutMs:5});await rejects(hung.open(),'unavailable');assert.equal(hung.status,'unavailable');idb.pending.shift()();assert.equal(idb.closed,2);
  const cancelled=media(idb,'cancelled');const waiting=cancelled.open();cancelled.close();await rejects(waiting,'unavailable');idb.pending.shift()();assert.equal(cancelled.status,'closed');assert.equal(idb.closed,3);assert.equal(idb.databases.size,0);
  idb.behavior='normal';await cancelled.open();assert.equal(cancelled.status,'ready');assert.deepEqual(await cancelled.list(),[]);cancelled.close();
});
test('invalid metadata/PCM and corrupt stored state are not reset, and cursor-only metadata path works',async()=>{
  const idb=new FakeIDB(),a=media(idb,'corrupt'),m=await a.saveTrack(track([1,2,3]));
  await rejects(a.saveTrack(track([1]),{duration:2,sampleRate:100,frames:1}),'invalid');await rejects(a.saveTake(takeBuffer([new Float64Array(2)])),'invalid');await rejects(a.remove('bad-id'),'invalid');
  idb.noGetAll=true;idb.audit=[];assert.equal((await a.list())[0].id,m.id);assert.ok(idb.audit.every(o=>o.store==='metadata'));
  const state=idb.state('corrupt'),bad=state.stores.get('metadata').get(m.id);bad.bytes=-1;await rejects(a.list(),'failed');await rejects(a.remove(m.id),'failed');assert.equal(state.stores.get('payloads').size,1);assert.equal(state.stores.get('accounting').get('usage').bytes,3);
  bad.bytes=3;state.stores.get('accounting').get('usage').count=-1;await rejects(a.saveTrack(track([4])),'failed');assert.equal(state.stores.get('metadata').size,1);assert.deepEqual(await bytes((await a.read(m.id)).blob),[1,2,3]);a.close();assert.equal(MAX_STORAGE_RECORDS,4096);
});

test('strict transaction hint fallback and stale closed connection recovery preserve existing media',async()=>{
  const idb=new FakeIDB(),a=media(idb,'stale-recovery');await a.open();const db=a._db,original=db.transaction.bind(db);let attemptedStrict=0,fallback=0;
  db.transaction=(names,mode,options)=>{if(options){assert.equal(options.durability,'strict');attemptedStrict++;throw new TypeError('Old browser option unsupported');}if(mode==='readwrite')fallback++;return original(names,mode);};
  const m=await a.saveTrack(track([8,7,6]));assert.equal(attemptedStrict,1);assert.equal(fallback,1);db.close(); // simulate a stale handle with no close event delivered
  await rejects(a.list(),'unavailable');assert.equal(a.status,'unavailable');assert.equal(a._db,null);const reopened=await a.read(m.id);assert.equal(a.status,'ready');assert.deepEqual(await bytes(reopened.blob),[8,7,6]);assert.equal((await a.usage()).bytes,3);assert.equal(idb.opens,2);a.close();
});
