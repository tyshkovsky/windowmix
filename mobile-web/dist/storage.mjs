/* WindowMix Mobile durable media: IndexedDB, local to this browser origin.
 * Metadata and payloads are separate. Writes include a shared accounting record in the
 * same transaction; an unsuccessful transaction never evicts or replaces older audio. */
export const DB_NAME='windowmix-mobile-media-v2';
export const DB_VERSION=1;
export const MAX_STORAGE_BYTES=256*1024*1024;
export const MAX_STORAGE_RECORDS=4096;
const META='metadata',PAYLOAD='payloads',ACCOUNT='accounting',USAGE='usage';
const STORES=[META,PAYLOAD,ACCOUNT],ID_RE=/^wm-[0-9a-f]{32}$/;
const METADATA_KEYS=['id','kind','name','bytes','createdAt','updatedAt','duration','sampleRate','channels','frames','type','lastModified'];
const isObject=v=>!!v&&typeof v==='object'&&!Array.isArray(v);
const int=(v,min,max)=>Number.isSafeInteger(v)&&v>=min&&v<=max;
const isBlob=v=>typeof Blob==='function'&&v instanceof Blob || !!v&&['[object Blob]','[object File]'].includes(Object.prototype.toString.call(v))&&typeof v.slice==='function'&&typeof v.arrayBuffer==='function';
const isFloat32=v=>ArrayBuffer.isView(v)&&Object.prototype.toString.call(v)==='[object Float32Array]';
const optional=(v,check)=>v===null||check(v);
const validName=v=>typeof v==='string'&&v===v.trim()&&v.length>=1&&v.length<=512&&!/[\x00-\x1f\x7f]/.test(v);
const validType=v=>typeof v==='string'&&v.length<=255&&!/[^\x20-\x7e]/.test(v);
const validId=v=>typeof v==='string'&&ID_RE.test(v);
const validDuration=v=>Number.isFinite(v)&&v>0&&v<=1e7;
const validRate=v=>int(v,1,768000),validChannels=v=>int(v,1,32),validFrames=v=>int(v,1,MAX_STORAGE_BYTES/4);
export class StorageError extends Error {
  constructor(code,message,cause){super(message);this.name='StorageError';this.code=code;if(cause!==undefined)this.cause=cause;}
}
const invalid=message=>new StorageError('invalid',message);
const damaged=()=>new StorageError('failed','Saved media could not be verified. Existing saved records have not been changed.');
const notFound=()=>new StorageError('not-found','That saved audio item was not found.');
function classify(error){
  if(error instanceof StorageError)return error;
  if(error?.name==='QuotaExceededError')return new StorageError('quota','Browser storage is full. Existing saved media were not changed; keep this item in the current session or remove a saved item.',error);
  if(['SecurityError','NotAllowedError','InvalidStateError','VersionError','NotSupportedError'].includes(error?.name))return new StorageError('unavailable','Saved media storage is unavailable in this browser right now. Current-session audio still works.',error);
  return new StorageError('failed','Saved media could not be accessed or changed. Current-session audio still works.',error);
}
function quota(limit){return new StorageError('quota',`Saved media has reached its ${Math.round(limit/1024/1024*10)/10} MiB or ${MAX_STORAGE_RECORDS}-item limit. Remove a saved item, or keep this audio in the current session.`);}
function normalName(value,fallback){const name=(value===undefined||value===null?fallback:value);if(typeof name!=='string')throw invalid('Use a valid local audio name.');const trimmed=name.trim();if(!validName(trimmed))throw invalid('Use a non-empty audio name of at most 512 characters.');return trimmed;}
function freshId(){
  const bytes=new Uint8Array(16);
  try{if(!globalThis.crypto?.getRandomValues)throw new Error('random unavailable');globalThis.crypto.getRandomValues(bytes);}
  catch{for(let i=0;i<bytes.length;i++)bytes[i]=Math.floor(Math.random()*256);}
  // Database store.add is the final collision guard. IDs cannot silently replace existing media.
  return 'wm-'+Array.from(bytes,v=>v.toString(16).padStart(2,'0')).join('');
}
function checkId(id){if(!validId(id))throw invalid('Use a valid saved media identifier.');return id;}
function asNullable(value,check,label){if(value===undefined||value===null)return null;if(!check(value))throw invalid(`Invalid ${label} for saved media.`);return value;}
function checkMetadata(m){
  if(!isObject(m)||Object.keys(m).length!==METADATA_KEYS.length||!METADATA_KEYS.every(key=>Object.prototype.hasOwnProperty.call(m,key))||!validId(m.id)||!['track','take'].includes(m.kind)||!validName(m.name)||!int(m.bytes,1,MAX_STORAGE_BYTES)||!int(m.createdAt,0,Number.MAX_SAFE_INTEGER)||!int(m.updatedAt,m.createdAt,Number.MAX_SAFE_INTEGER)||!optional(m.duration,validDuration)||!optional(m.sampleRate,validRate)||!optional(m.channels,validChannels)||!optional(m.frames,validFrames)||!validType(m.type)||!optional(m.lastModified,v=>int(v,0,Number.MAX_SAFE_INTEGER)))return false;
  if(m.kind==='take'&&(!validRate(m.sampleRate)||!validChannels(m.channels)||!validFrames(m.frames)||m.bytes!==m.frames*m.channels*4||m.duration!==m.frames/m.sampleRate||m.lastModified!==null||m.type!=='application/x-windowmix-float32'))return false;
  if(m.kind==='track'&&m.duration!==null&&m.sampleRate!==null&&m.frames!==null&&Math.abs(m.duration-m.frames/m.sampleRate)>1/m.sampleRate+1e-8)return false;
  return true;
}
function checkedMetadata(value){if(!checkMetadata(value))throw damaged();return {...value};}
function checkedUsage(value){if(!isObject(value)||value.id!==USAGE||!int(value.bytes,0,MAX_STORAGE_BYTES)||!int(value.count,0,MAX_STORAGE_RECORDS)||(value.bytes===0)!==(value.count===0)||value.bytes<value.count)throw damaged();return value;}
function verifyPayload(meta,payload){
  if(!isObject(payload)||payload.id!==meta.id||payload.kind!==meta.kind)throw damaged();
  if(meta.kind==='track'){if(!isBlob(payload.blob)||payload.blob.size!==meta.bytes||payload.blob.type!==meta.type)throw damaged();return {meta,blob:payload.blob};}
  if(!Array.isArray(payload.channels)||payload.channels.length!==meta.channels||payload.channels.some(c=>!isFloat32(c)||c.length!==meta.frames))throw damaged();
  return {meta,channels:payload.channels};
}
const hasStore=(db,name)=>typeof db.objectStoreNames?.contains==='function'?db.objectStoreNames.contains(name):Array.from(db.objectStoreNames||[]).includes(name);

export class MediaStorage {
  constructor(options={}){
    this._provided=Object.prototype.hasOwnProperty.call(options,'indexedDB')?options.indexedDB:undefined;
    this._name=options.name??DB_NAME;this._limit=options.limitBytes??MAX_STORAGE_BYTES;this._timeout=options.openTimeoutMs??8000;
    if(typeof this._name!=='string'||!this._name.trim()||this._name.length>200||!int(this._limit,1,MAX_STORAGE_BYTES)||!int(this._timeout,1,30000))throw invalid('Invalid saved media storage configuration.');
    this._db=null;this._opening=null;this._cancelOpen=null;this._generation=0;this._status='closed';
  }
  get status(){return this._status;}
  get limitBytes(){return this._limit;}
  open(){
    if(this._db&&this._status==='ready')return Promise.resolve(this);
    if(this._opening)return this._opening;
    let factory;try{factory=this._provided===undefined?globalThis.indexedDB:this._provided;}catch(error){this._status='unavailable';return Promise.reject(classify(error));}
    if(!factory||typeof factory.open!=='function'){this._status='unavailable';return Promise.reject(new StorageError('unsupported','This browser cannot save audio between sessions. Audio still works during the current session.'));}
    const generation=++this._generation;this._status='opening';
    const opening=new Promise((resolve,reject)=>{
      let request,finished=false,timer;
      const finish=(error,db)=>{
        if(finished){try{db?.close();}catch{}return;}
        finished=true;clearTimeout(timer);
        if(this._generation!==generation){try{db?.close();}catch{}reject(new StorageError('unavailable','Saved media storage was closed.'));return;}
        this._cancelOpen=null;
        if(error){this._status='unavailable';reject(classify(error));return;}
        if(!db||!STORES.every(name=>hasStore(db,name))){try{db?.close();}catch{}this._status='unavailable';reject(damaged());return;}
        this._db=db;this._status='ready';
        const disconnected=()=>{try{db.close();}catch{}if(this._db===db){this._db=null;this._status='unavailable';}};
        db.onversionchange=disconnected;db.onclose=()=>{if(this._db===db){this._db=null;this._status='unavailable';}};
        resolve(this);
      };
      this._cancelOpen=()=>finish(new StorageError('unavailable','Saved media storage was closed.'));
      try{request=factory.open(this._name,DB_VERSION);}catch(error){finish(error);return;}
      request.onupgradeneeded=event=>{
        // If a blocked/timed-out/cancelled request wakes later, do not perform a late migration.
        if(finished||generation!==this._generation){try{request.transaction?.abort();}catch{}return;}
        try{
          if(event.oldVersion!==0)throw new StorageError('unavailable','This saved-media database version is not supported. Existing records were not reset.');
          const db=request.result;
          db.createObjectStore(META,{keyPath:'id'});db.createObjectStore(PAYLOAD,{keyPath:'id'});
          db.createObjectStore(ACCOUNT,{keyPath:'id'}).add({id:USAGE,bytes:0,count:0});
        }catch(error){try{request.transaction?.abort();}catch{}finish(error);}
      };
      request.onsuccess=()=>{let db;try{db=request.result;}catch(error){finish(error);return;}finish(null,db);};
      request.onerror=()=>finish(request.error||new Error('IndexedDB open failed.'));
      request.onblocked=()=>finish(new StorageError('blocked','Saved media is blocked by another open WindowMix tab. Close that tab and retry; current-session audio still works.'));
      timer=setTimeout(()=>finish(new StorageError('unavailable','Saved media storage did not respond. Current-session audio still works.')),this._timeout);
    });
    this._opening=opening;
    const clear=()=>{if(this._opening===opening)this._opening=null;};opening.then(clear,clear);
    return opening;
  }
  close(){
    if(this._cancelOpen)this._cancelOpen();this._cancelOpen=null;this._generation++;this._opening=null;
    const db=this._db;this._db=null;try{db?.close();}catch{}this._status='closed';
  }
  async _transaction(names,mode,operation){
    await this.open();const db=this._db;if(!db)throw new StorageError('unavailable','Saved media storage is closed.');
    return new Promise((resolve,reject)=>{
      let tx;try{
        if(mode==='readwrite'){
          // Prefer the browser's strict durable commit hint when supported, without treating it
          // as immunity from browser-managed eviction. Older WebKit may not accept the option.
          try{tx=db.transaction(names,mode,{durability:'strict'});}catch(error){if(error?.name!=='TypeError')throw error;tx=db.transaction(names,mode);}
        }else tx=db.transaction(names,mode);
      }catch(error){
        if(['InvalidStateError','VersionError'].includes(error?.name)&&this._db===db){this._db=null;this._status='unavailable';try{db.close();}catch{}}
        reject(classify(error));return;
      }
      let result,hasResult=false,failure=null,finished=false;
      const rejectOnce=error=>{if(!finished){finished=true;reject(classify(error));}};
      const fail=error=>{if(!failure)failure=classify(error);try{tx.abort();}catch{rejectOnce(failure);}};
      const setResult=value=>{result=value;hasResult=true;};
      const request=(req,onSuccess=()=>{})=>{
        req.onsuccess=()=>{try{onSuccess(req.result);}catch(error){fail(error);}};
        req.onerror=()=>{if(!failure)failure=classify(req.error);}; // leave default transaction abort in place
        return req;
      };
      tx.oncomplete=()=>{if(finished)return;if(failure||!hasResult){rejectOnce(failure||new Error('Transaction finished without a result.'));return;}finished=true;resolve(result);};
      tx.onabort=()=>rejectOnce(failure||tx.error||new Error('IndexedDB transaction aborted.'));
      tx.onerror=event=>{if(!failure)failure=classify(event?.target?.error||tx.error);};
      try{operation({store:name=>tx.objectStore(name),request,setResult,fail});}catch(error){fail(error);}
      // Requests are issued in their IndexedDB callbacks, not after promises/microtasks that can
      // leave a transaction inactive in Safari. The returned promise resolves only on commit.
    });
  }
  async list(){
    return this._transaction([META],'readonly',({store,request,setResult})=>{
      const values=[],m=store(META),finish=rows=>setResult(rows.map(checkedMetadata).sort((a,b)=>b.updatedAt-a.updatedAt||b.createdAt-a.createdAt||a.id.localeCompare(b.id)));
      if(typeof m.getAll==='function')request(m.getAll(),finish);
      else request(m.openCursor(),cursor=>{if(!cursor){finish(values);return;}values.push(cursor.value);cursor.continue();});
    });
  }
  async usage(){return this._transaction([ACCOUNT],'readonly',({store,request,setResult})=>request(store(ACCOUNT).get(USAGE),value=>setResult({bytes:checkedUsage(value).bytes,limit:this._limit})));}
  async saveTrack(file,options={}){
    if(!isBlob(file)||!int(file.size,1,Number.MAX_SAFE_INTEGER))throw invalid('Choose a non-empty local audio File or Blob.');
    if(file.size>this._limit)throw quota(this._limit);if(!isObject(options))throw invalid('Invalid saved track options.');
    const name=normalName(options.name,typeof file.name==='string'&&file.name.trim()?file.name:'Local audio');
    const type=file.type||'';if(!validType(type))throw invalid('Invalid local audio file type.');
    const lastModified=asNullable(file.lastModified, n=>int(n,0,Number.MAX_SAFE_INTEGER),'last modified time');
    const m={kind:'track',name,bytes:file.size,duration:asNullable(options.duration,validDuration,'duration'),sampleRate:asNullable(options.sampleRate,validRate,'sample rate'),channels:asNullable(options.channels,validChannels,'channel count'),frames:asNullable(options.frames,validFrames,'frame count'),type,lastModified};
    if(m.duration!==null&&m.sampleRate!==null&&m.frames!==null&&Math.abs(m.duration-m.frames/m.sampleRate)>1/m.sampleRate+1e-8)throw invalid('Decoded track duration does not match its frame count and sample rate.');
    // Blob.slice does not decode or re-encode. File identity metadata is recorded separately.
    let blob;try{blob=file.slice(0,file.size,type);}catch(error){throw classify(error);}
    if(!isBlob(blob)||blob.size!==file.size||blob.type!==type)throw invalid('This local file could not be copied.');
    return this._write(m,{kind:'track',blob},options.replaceId);
  }
  async saveTake(buffer,options={}){
    if(!isObject(buffer)||!validFrames(buffer.length)||!validChannels(buffer.numberOfChannels)||!validRate(buffer.sampleRate)||typeof buffer.getChannelData!=='function')throw invalid('Choose a valid decoded or recorded AudioBuffer.');
    if(!isObject(options))throw invalid('Invalid saved take options.');
    const frames=buffer.length,channels=buffer.numberOfChannels,sampleRate=buffer.sampleRate,bytes=frames*channels*4;
    if(bytes>this._limit)throw quota(this._limit);
    const name=normalName(options.name,'Local take'),pcm=[];
    for(let i=0;i<channels;i++){
      let source;try{source=buffer.getChannelData(i);}catch(error){throw invalid('The take has unavailable PCM channel data.');}
      if(!isFloat32(source)||source.length!==frames)throw invalid('The take has invalid Float32 PCM channel data.');
      // Copy the actual bytes, retaining all Float32 bit patterns including signed zero.
      try{pcm.push(new Float32Array(source.buffer.slice(source.byteOffset,source.byteOffset+source.byteLength)));}catch(error){throw classify(error);}
    }
    const m={kind:'take',name,bytes,duration:frames/sampleRate,sampleRate,channels,frames,type:'application/x-windowmix-float32',lastModified:null};
    return this._write(m,{kind:'take',channels:pcm},options.replaceId);
  }
  async _write(fields,body,replaceId){
    const replacing=replaceId!==undefined&&replaceId!==null,id=replacing?checkId(replaceId):freshId();
    return this._transaction(STORES,'readwrite',({store,request,setResult})=>{
      const metadata=store(META),payloads=store(PAYLOAD),account=store(ACCOUNT);
      request(metadata.get(id),old=>{
        if(replacing&&!old)throw notFound();if(!replacing&&old)throw new StorageError('failed','A saved media identifier collided. Retry saving this item.');
        if(old){checkedMetadata(old);if(old.id!==id)throw damaged();if(old.kind!==fields.kind)throw invalid('Replace an audio item only with the same media kind.');}
        request(account.get(USAGE),raw=>{
          const u=checkedUsage(raw),previous=old?.bytes??0;
          if(previous>u.bytes||(old&&u.count<1))throw damaged();const bytes=u.bytes-previous+fields.bytes,count=u.count+(old?0:1);
          if(bytes>this._limit||count>MAX_STORAGE_RECORDS)throw quota(this._limit);checkedUsage({id:USAGE,bytes,count});
          const now=Date.now(),m={id,...fields,createdAt:old?.createdAt??now,updatedAt:Math.max(now,old?.updatedAt??now)};
          if(!checkMetadata(m))throw invalid('Saved media metadata is invalid.');
          const commit=()=>{
            request(old?metadata.put(m):metadata.add(m));
            request(old?payloads.put({id,...body}):payloads.add({id,...body}));
            request(account.put({id:USAGE,bytes,count}));
            setResult({...m});
          };
          // Verify that a known old record has a payload without loading multi-megabyte bytes.
          if(old)this._exists(payloads,id,request,exists=>{if(!exists)throw damaged();commit();});else commit();
        });
      });
    });
  }
  _exists(store,id,request,then){
    if(typeof store.getKey==='function')request(store.getKey(id),key=>then(key===id));
    else if(typeof store.count==='function')request(store.count(id),n=>then(n===1));
    else request(store.get(id),value=>then(value!==undefined));
  }
  async read(id){
    checkId(id);
    return this._transaction([META,PAYLOAD],'readonly',({store,request,setResult})=>{
      request(store(META).get(id),m=>request(store(PAYLOAD).get(id),p=>{
        if(!m&&!p)throw notFound();if(!m||!p)throw damaged();const meta=checkedMetadata(m);if(meta.id!==id)throw damaged();setResult(verifyPayload(meta,p));
      }));
    });
  }
  async remove(id){
    checkId(id);
    return this._transaction(STORES,'readwrite',({store,request,setResult})=>{
      const metadata=store(META),payloads=store(PAYLOAD),account=store(ACCOUNT);
      request(metadata.get(id),m=>{
        if(!m){this._exists(payloads,id,request,exists=>{if(exists)throw damaged();setResult(false);});return;}
        const old=checkedMetadata(m);if(old.id!==id)throw damaged();
        request(account.get(USAGE),raw=>{
          const u=checkedUsage(raw);if(u.bytes<old.bytes||u.count<1)throw damaged();
          const bytes=u.bytes-old.bytes,count=u.count-1;checkedUsage({id:USAGE,bytes,count});
          this._exists(payloads,id,request,exists=>{
            if(!exists)throw damaged();request(metadata.delete(id));request(payloads.delete(id));request(account.put({id:USAGE,bytes,count}));setResult(true);
          });
        });
      });
    });
  }
}
