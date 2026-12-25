// Pure fretted-instrument chord study. MIDI pitch-class voicings are derived
// from the current chord notes; no arrangement, playback, network or file I/O.
const N=['C','C#','D','D#','E','F','F#','G','G#','A','A#','B'],F=['C','Db','D','Eb','E','F','Gb','G','Ab','A','Bb','B'];
const mod=n=>((n%12)+12)%12;
const tone=(pc,spelling)=> (spelling==='flat'?F:N)[mod(pc)];
const name=(midi,spelling)=>tone(midi,spelling)+(Math.floor(midi/12)-1);
const spec=(id,label,tuning,names,maxFret,positionLimit)=>Object.freeze({id,label,tuning:Object.freeze(tuning),names:Object.freeze(names),maxFret,positionLimit});
// Tuples follow physical string order (last-numbered to string 1), NOT
// sounding pitch order. Reentrant G4 is correctly higher than C4 and E4.
export const INSTRUMENTS=Object.freeze({
 guitar:spec('guitar','Guitar',[40,45,50,55,59,64],['E','A','D','G','B','e'],22,15),
 bass:spec('bass','Bass',[28,33,38,43],['E','A','D','G'],24,15),
 ukulele:spec('ukulele','Ukulele',[67,60,64,69],['G','C','E','A'],15,12)
});
// Presets and custom arrays always follow PHYSICAL string 6 → string 1.
// A tuning is not a transposition of the selected chord or MIDI export.
const guitarPreset=(id,label,pitches,spelling='sharp')=>Object.freeze({id,label,pitches:Object.freeze(pitches),openNames:Object.freeze(pitches.map(p=>name(p,spelling)))});
export const GUITAR_TUNINGS=Object.freeze(Object.fromEntries([
 guitarPreset('standard','Standard',[40,45,50,55,59,64]),
 guitarPreset('drop-d','Drop D',[38,45,50,55,59,64]),
 guitarPreset('eb-standard','Eb standard',[39,44,49,54,58,63],'flat'),
 guitarPreset('d-standard','D standard',[38,43,48,53,57,62]),
 guitarPreset('c-sharp-standard','C# standard',[37,42,47,52,56,61]),
 guitarPreset('drop-c-sharp','Drop C#',[37,44,49,54,58,63]),
 guitarPreset('c-standard','C standard',[36,41,46,51,55,60]),
 guitarPreset('drop-c','Drop C',[36,43,48,53,57,62]),
 guitarPreset('b-standard','B standard',[35,40,45,50,54,59]),
 guitarPreset('drop-b','Drop B',[35,42,47,52,56,61]),
 guitarPreset('drop-a','Drop A',[33,40,45,50,54,59]),
 guitarPreset('dadgad','DADGAD',[38,45,50,55,57,62]),
 guitarPreset('open-g','Open G',[38,43,50,55,59,62]),
 guitarPreset('open-d','Open D',[38,45,50,54,57,62]),
 guitarPreset('open-e','Open E',[40,47,52,56,59,64]),
 guitarPreset('open-c','Open C',[36,43,48,55,60,64]),
 guitarPreset('all-fourths','All fourths',[40,45,50,55,60,65])
].map(t=>[t.id,t])));
const GUITAR_MIN=24,GUITAR_MAX=88;
export function parseGuitarPitch(value){
 if(Number.isInteger(value)){if(value>=GUITAR_MIN&&value<=GUITAR_MAX)return value;throw new RangeError('Open string must be from C1 to E6 (MIDI 24–88).');}
 if(typeof value!=='string')throw new TypeError('Enter an exact pitch, such as E2 or C#3.');
 const match=/^([A-Ga-g])([#b♯♭]?)(-?\d+)$/.exec(value.trim());
 if(!match)throw new RangeError('Enter a pitch and octave, e.g. E2, Db3, or F#4.');
 const natural={C:0,D:2,E:4,F:5,G:7,A:9,B:11}[match[1].toUpperCase()], accidental=match[2]==='#'||match[2]==='♯'?1:match[2]==='b'||match[2]==='♭'?-1:0;
 const midi=12*(Number(match[3])+1)+natural+accidental;
 if(!Number.isSafeInteger(midi)||midi<GUITAR_MIN||midi>GUITAR_MAX)throw new RangeError('Open string must be from C1 to E6 (MIDI 24–88).');
 return midi;
}
function upperNoteLabel(pitch){return pitch[0].toUpperCase()+pitch.slice(1);}
export function resolveGuitarTuning(input='standard'){
 if(typeof input==='string'){const p=GUITAR_TUNINGS[input];if(!p)throw new RangeError('Choose a listed guitar tuning.');return p;}
 if(!Array.isArray(input)||input.length!==6)throw new RangeError('Enter exactly six guitar strings, from string 6 to string 1.');
 const pitches=Array.from(input,(v,i)=>{try{return parseGuitarPitch(v);}catch(e){throw new RangeError(`String ${6-i}: ${e.message}`);}});
 const openNames=Array.from(input,(v,i)=>name(pitches[i],typeof v==='string'&&/[b♭]/.test(v)?'flat':'sharp'));
 return Object.freeze({id:'custom',label:'Custom',pitches:Object.freeze(pitches),openNames:Object.freeze(openNames)});
}
const valid=m=>{if(!Number.isInteger(m)||m<0||m>127)throw new RangeError('MIDI pitches must be integers 0–127.');return m;};
function notesOf(notes){if(!Array.isArray(notes))throw new TypeError('Expected MIDI pitch array.');return [...new Set(notes.map(valid))].sort((a,b)=>a-b);}
const bits=pc=>1<<pc;
const countBits=m=>{let n=0;while(m){m&=m-1;n++;}return n;};
const pcsOf=mask=>Array.from({length:12},(_,i)=>i).filter(i=>mask&bits(i));
function chordMask(notes){return notes.reduce((mask,n)=>mask|bits(mod(n)),0);}
function instrumentOf(id,tuning){const s=INSTRUMENTS[id];if(!s)throw new RangeError('Choose guitar, bass, or ukulele.');if(id!=='guitar'){if(tuning!==undefined)throw new RangeError('Custom tuning in this editor is for guitar.');return s;}
 const t=resolveGuitarTuning(tuning===undefined?'standard':tuning);return { ...s,tuning:t.pitches,names:t.id==='standard'?s.names:t.openNames.map(n=>n.replace(/-?\d+$/,'')),openNames:t.openNames,tuningId:t.id,tuningLabel:t.label };
}
function fingerEstimate(frets){let total=0,min=Infinity;for(const f of frets)if(f>0){total++;min=Math.min(min,f);}if(total<=4)return total;const atMin=frets.reduce((a,f,i)=>(f===min?a.push(i):null,a),[]);if(atMin.length>=2){const inside=frets.slice(atMin[0],atMin.at(-1)+1);if(!inside.includes(0))total-=atMin.length-1;}return total;}
function effort(frets,instrument,required){let low=Infinity,high=0,active=0,first=-1,last=-1,interiorMutes=0,fretted=0,openCount=0;for(let i=0;i<frets.length;i++){const f=frets[i];if(f<0)continue;active++;if(first<0)first=i;last=i;if(f>0){fretted++;low=Math.min(low,f);high=Math.max(high,f);}else openCount++;}if(!active)return null;for(let i=first;i<=last;i++)if(frets[i]===-1)interiorMutes++;const span=fretted?high-low:0,fingers=fingerEstimate(frets);if(fingers>4||span>4)return null;
 const desired=required<=2?required:instrument.id==='guitar'?Math.min(6,Math.max(required,5)):instrument.id==='ukulele'?4:Math.min(required,4);
 const difficulty=high*.8+span*1.8+fingers*2.2+interiorMutes*4.5+Math.abs(active-desired)*(instrument.id==='ukulele'&&required>=3?6:3.2)+(fretted&&low>=5?openCount*4:0);
 return {low:fretted?low:0,high,span,fingers,active,interiorMutes,difficulty};}
const compare=(a,b)=>b.coverCount-a.coverCount||Number(b.bassMatches)-Number(a.bassMatches)||Number(b.rootPresent)-Number(a.rootPresent)||b.tonalPriority-a.tonalPriority||a.effort.difficulty-b.effort.difficulty||a.effort.high-b.effort.high||a.key.localeCompare(b.key);
function addPool(pool,candidate,max=6){if(pool.some(x=>x.key===candidate.key))return;if(pool.length>=max&&compare(candidate,pool.at(-1))>=0)return;pool.push(candidate);pool.sort(compare);if(pool.length>max)pool.pop();}
// A compact search over reachable 5-fret windows (open strings may ring).
// Every candidate is evaluated by real sounding MIDI, including reentrant uke.
function search(instrument,mask,bass,root){
 const all=[],mid=[],high=[],exactBass=[],required=countBits(mask),tuning=instrument.tuning,frets=Array(tuning.length).fill(-1);
 // If too many different notes fit in four strings, prefer root, defining
 // thirds/sevenths and requested bass over a redundant perfect fifth.
 const priorities=Array(4096).fill(null),weight=Array(12).fill(0);
 if(root!==null){const majorMinor=!!(mask&(bits(mod(root+3))|bits(mod(root+4))));for(let pc=0;pc<12;pc++){const rel=mod(pc-root);weight[pc]=rel===0?10:rel===3||rel===4?9:rel===10||rel===11?8:rel===7?2:(!majorMinor&&(rel===2||rel===5))?8:6;}}
 const priority=m=>{if(priorities[m]!==null)return priorities[m];let n=0;for(let pc=0;pc<12;pc++)if(m&bits(pc))n+=weight[pc];return priorities[m]=n;};
 // A dense cluster cannot be complete on these instruments; sample low,
 // mid, and upper neck windows instead of exhaustively ranking impossible chords.
 const starts=(required>=9?[0,1,3,5,7,9,12]:Array.from({length:instrument.positionLimit+1},(_,i)=>i)).filter(start=>start<=instrument.positionLimit);
 for(const start of starts){
  const end=start===0?0:Math.min(instrument.positionLimit,start+(required>=9?3:4));
  const choices=tuning.map(open=>{const out=[-1];if(mask&bits(mod(open))&&!(required>=9&&start>=5))out.push(0);if(start>0)for(let f=start;f<=end;f++)if(mask&bits(mod(open+f)))out.push(f);return out;});
  const bandPool=start>=9?high:start>=5?mid:all;
  const canHit=new Array(tuning.length+1).fill(false);for(let i=tuning.length-1;i>=0;i--)canHit[i]=canHit[i+1]||choices[i].includes(start);
  function rec(i,coverage,lowest,hasStart){
   if(start>0&&!hasStart&&!canHit[i])return;
   const potential=countBits(coverage)+tuning.length-i;
   const floor=Math.min(all[0]?.coverCount??0,bandPool[0]?.coverCount??0,exactBass[0]?.coverCount??0);
   if(potential<floor)return;
   if(i===tuning.length){if(!coverage||(start>0&&!hasStart))return;const effortInfo=effort(frets,instrument,required);if(!effortInfo)return;const cov=countBits(coverage),actualBass=mod(lowest),bassMatches=actualBass===bass,rootPresent=root===null||!!(coverage&bits(root));const candidate={key:frets.join(','),frets:[...frets],mask:coverage,lowest,coverCount:cov,bassMatches,rootPresent,tonalPriority:priority(coverage),effort:effortInfo};
    addPool(all,candidate,8);if(effortInfo.low>=5&&effortInfo.low<9)addPool(mid,candidate,5);if(effortInfo.low>=9)addPool(high,candidate,5);if(bassMatches)addPool(exactBass,candidate,5);return;}
   for(const f of choices[i]){frets[i]=f;const sounding=f<0?Infinity:tuning[i]+f;rec(i+1,f<0?coverage:coverage|bits(mod(sounding)),Math.min(lowest,sounding),hasStart||f===start);}
  }rec(0,0,Infinity,false);
 }
 return {all,mid,high,exactBass,searchedWindows:starts.length,denseLimited:required>=9};
}
function shapeObject(c,s,requestedMask,selectedBassMidi,spelling){const covered=pcsOf(c.mask),omitted=pcsOf(requestedMask&~c.mask),strings=s.tuning.map((openMidi,i)=>{const fret=c.frets[i],midi=fret<0?null:openMidi+fret;return {string:s.tuning.length-i,label:s.names[i],openMidi,openNote:s.openNames?.[i]??name(openMidi,spelling),fret,midi,pitchClass:midi===null?null:mod(midi),note:midi===null?null:name(midi,spelling),muted:fret<0};}).reverse();const position=c.effort.high===0?'Open strings':c.effort.low===c.effort.high?`Fret ${c.effort.low}`:`Frets ${c.effort.low}–${c.effort.high}`;return {key:c.key,strings,frets:[...c.frets],coverage:covered,omitted,full:omitted.length===0,bassMatches:c.bassMatches,bassMidi:c.lowest,bassPitchClass:mod(c.lowest),bassNote:name(c.lowest,spelling),selectedBassMidi,position,minFret:c.effort.low,maxFret:c.effort.high,estimatedFingers:c.effort.fingers,span:c.effort.span};}
export function exactTabPositions(input,instrument,{spelling='sharp',tuning}={}){const notes=notesOf(input),s=instrumentOf(instrument,tuning);return notes.map(midi=>({midi,note:name(midi,spelling),positions:s.tuning.map((open,i)=>({string:s.tuning.length-i,label:s.names[i],openMidi:open,openNote:s.openNames?.[i]??name(open,spelling),fret:midi-open})).filter(p=>p.fret>=0&&p.fret<=s.maxFret).reverse()}));}
const cache=new Map();
function searchCached(s,mask,bass,root){const key=[s.id,s.tuning.join(','),mask,bass,root].join(':');if(cache.has(key))return cache.get(key);const data=search(s,mask,bass,root);cache.set(key,data);if(cache.size>80)cache.delete(cache.keys().next().value);return data;}
export function getTabVoicings(input,instrument,{root=null,spelling='sharp',maxAlternatives=2,tuning}={}){
 const notes=notesOf(input),s=instrumentOf(instrument,tuning),mask=chordMask(notes),requestedPitchClasses=pcsOf(mask),selectedBassMidi=notes[0]??null,requestedBass=selectedBassMidi===null?null:mod(selectedBassMidi);
 if(root!==null&&(!Number.isInteger(root)||root<0||root>11))throw new RangeError('Root must be a pitch class 0–11 or null.');
 const result={instrument:s.id,label:s.label,tuning:[...s.tuning],tuningId:s.tuningId??null,tuningLabel:s.tuningLabel??null,requestedPitchClasses,requestedBass,selectedBassMidi,selectedNotes:notes,fullPossibleByStringCount:requestedPitchClasses.length<=s.tuning.length,shapes:[],exactPositions:exactTabPositions(notes,s.id,{spelling,tuning})};if(!mask)return result;
 const pools=searchCached(s,mask,requestedBass,root),primary=pools.all[0];if(!primary)return result;
 const selected=[primary],maximum=1+Math.max(0,Math.min(3,Number.isInteger(maxAlternatives)?maxAlternatives:2));
 function add(pool,filter=()=>true){if(selected.length>=maximum)return;const next=pool.find(c=>!selected.some(v=>v.key===c.key)&&filter(c));if(next)selected.push(next);}
 // Preserve coverage/bass across alternatives when possible. A different
 // actual bass or omitted tone is always labelled, never presented as exact.
 const comparable=c=>c.coverCount===primary.coverCount&&c.bassMatches===primary.bassMatches;
 if(!primary.bassMatches)add(pools.exactBass);
 const band=primary.effort.low<5?'low':primary.effort.low<9?'mid':'high';
 if(band!=='mid')add(pools.mid,comparable);if(band!=='high')add(pools.high,comparable);
 if(selected.length<maximum)add(pools.all,c=>comparable(c)&&Math.abs(c.effort.low-primary.effort.low)>=2);if(selected.length<maximum)add(pools.all,comparable);
 result.shapes=selected.map(c=>shapeObject(c,s,mask,selectedBassMidi,spelling));result.search={searchedWindows:pools.searchedWindows,denseLimited:pools.denseLimited};return result;
}
// The default view is conventional compact tab: one physical string label,
// fret and sounding pitch class. Octaves and MIDI positions stay in Details.
export function formatTab(shape){if(!shape||!Array.isArray(shape.strings))throw new TypeError('Expected a tab shape.');const width=Math.max(1,...shape.strings.map(s=>String(s.label).length));return shape.strings.map(s=>`${upperNoteLabel(String(s.label)).padEnd(width)} | ${s.muted?'x':`${s.fret} (${String(s.note).replace(/-?\d+$/,'')})`} |`).join('\n');}
function el(tag,cls,text){const node=document.createElement(tag);if(cls)node.className=cls;if(text!==undefined)node.textContent=text;return node;}
function summaryText(shape,spelling,requestedBass){const coverage=shape.full?'Full':`Partial ${shape.coverage.length}/${shape.coverage.length+shape.omitted.length}`;const bass=`Bass: ${tone(shape.bassPitchClass,spelling)}${shape.bassMatches?'':` (wanted ${tone(requestedBass,spelling)})`}`;return [coverage,bass].join(' · ');}
function shapeCard(shape,spelling,requestedBass,title){const card=el('div','wm-tab-shape');card.dataset.shape=shape.key;card.dataset.full=String(shape.full);card.dataset.bassMatches=String(shape.bassMatches);const heading=el('div','wm-tab-shape-head');heading.append(el('strong','',title),el('span','',shape.position));card.append(heading);const pre=el('pre','wm-tab-lines',formatTab(shape));pre.setAttribute('aria-label','Top to bottom string order. Fret and sounding note. x means mute.');card.append(pre,el('div','wm-tab-coverage',summaryText(shape,spelling,requestedBass)));if(!shape.full)card.append(el('p','wm-tab-omissions','Omitted: '+shape.omitted.map(pc=>tone(pc,spelling)).join(', ')+'.'));return card;}
// The chosen tuning belongs to this mounted chord panel. A change to the
// chord reconstructs its view but preserves the session's applied tuning.
// No storage access, no implicit change to chord pitches, no silent fallback.
const guitarSessions=new WeakMap();
function sessionFor(host){let state=guitarSessions.get(host);if(!state){state={selection:'standard',customApplied:null,draft:null,status:'',error:false};guitarSessions.set(host,state);}return state;}
function activeTuning(state){return resolveGuitarTuning(state.selection==='custom'?state.customApplied:state.selection);}
function guitarControls(host,current,options,state,active){
 const control=el('div','wm-guitar-tuning'),label=el('label','wm-tune-label','Tuning'),select=el('select','wm-tune-select');select.dataset.id='guitar-tuning';select.setAttribute('aria-label','Guitar tuning');
 const put=(value,text)=>{const option=el('option','',text);option.value=value;select.append(option);};for(const preset of Object.values(GUITAR_TUNINGS))put(preset.id,preset.label);put('custom','Custom');select.value=state.selection;label.append(select);control.append(label,el('small','wm-tab-fine','Session only'));
 const rerender=()=>renderInstrumentTabs(host,current,options);
 select.addEventListener('change',()=>{const next=select.value;if(next!=='custom'&&!Object.hasOwn(GUITAR_TUNINGS,next)){select.value=state.selection;return;}if(next==='custom'&&!state.customApplied){state.customApplied=[...active.openNames];state.draft=[...active.openNames];}state.selection=next;state.status='';state.error=false;rerender();});
 if(state.selection==='custom'){
  const editor=el('div','wm-tune-editor');editor.dataset.id='guitar-custom-editor';const heading=el('strong','wm-tune-title','Custom tuning · string 6 → 1');const hint=el('p','wm-tab-fine','Physical string order. Enter notes with octaves (e.g. C#2). Apply changes only to the tabs.');editor.append(heading,hint);
  const fields=el('div','wm-tune-inputs'),inputs=[];const draft=state.draft??[...active.openNames];state.draft=draft;
  for(let i=0;i<6;i++){const field=el('label','wm-tune-field',String(6-i)),input=el('input','wm-tune-pitch');input.type='text';input.value=String(draft[i]);input.maxLength=6;input.autocomplete='off';input.spellcheck=false;input.dataset.tuningString=String(6-i);input.setAttribute('aria-label',`Guitar string ${6-i} tuning pitch and octave`);input.addEventListener('input',()=>{state.draft[i]=input.value;});field.append(input);fields.append(field);inputs.push(input);}
  const actions=el('div','wm-tune-actions'),apply=el('button','','Apply tuning'),reset=el('button','','Reset fields');apply.type=reset.type='button';apply.dataset.id='guitar-custom-apply';reset.dataset.id='guitar-custom-reset';actions.append(apply,reset);const status=el('p','wm-tune-status',state.status||'Edits are not applied until you tap Apply tuning.');status.dataset.error=String(state.error);status.setAttribute('role','status');status.setAttribute('aria-live','polite');
  apply.addEventListener('click',()=>{state.draft=inputs.map(input=>input.value);try{const resolved=resolveGuitarTuning(state.draft);state.customApplied=[...resolved.openNames];state.draft=[...resolved.openNames];state.status='Custom tuning applied.';state.error=false;rerender();}catch(e){state.status=e.message;state.error=true;status.textContent=e.message;status.dataset.error='true';}});
  reset.addEventListener('click',()=>{state.draft=[...active.openNames];state.status='Fields restored to the applied tuning.';state.error=false;rerender();});editor.append(fields,actions,status);control.append(editor);
 }
 return control;
}
export function renderInstrumentTabs(host,notes,{root=null,spelling='sharp',chordName=''}={}){
 if(!host||typeof host.replaceChildren!=='function')throw new TypeError('Missing tablature host.');const current=notesOf(notes),previousOpen=new Set(Array.from(host.querySelectorAll?.('details[open]')||[],e=>e.dataset.detail));const group=el('div','wm-tab-grid'),session=sessionFor(host),active=activeTuning(session),options={root,spelling,chordName};host.dataset.guitarTuning=active.id;host.dataset.guitarPitches=active.pitches.join(',');
 for(const id of Object.keys(INSTRUMENTS)){
  const tuning=id==='guitar'?(session.selection==='custom'?session.customApplied:session.selection):undefined,result=getTabVoicings(current,id,{root,spelling,tuning});const s=instrumentOf(id,tuning),panel=el('article','wm-tab-instrument');panel.dataset.instrument=id;
  const head=el('div','wm-tab-heading');head.append(el('h4','',s.label));panel.append(head);if(id==='guitar'){panel.dataset.tuning=active.id;panel.append(guitarControls(host,current,options,session,active));}
  if(!result.shapes.length){panel.append(el('p','wm-tab-fine','Select notes to see a suggested voicing.'));group.append(panel);continue;}
  const primary=result.shapes[0];panel.append(shapeCard(primary,spelling,result.requestedBass,'Suggested'));
  if(result.shapes.length>1){const extra=el('details','wm-tab-details');extra.dataset.detail=id+'-alternatives';extra.open=previousOpen.has(extra.dataset.detail);extra.append(el('summary','',`Alternative shapes (${result.shapes.length-1})`));for(const sh of result.shapes.slice(1))extra.append(shapeCard(sh,spelling,result.requestedBass,'Alternative'));panel.append(extra);}
  const exact=el('details','wm-tab-details');exact.dataset.detail=id+'-exact';exact.open=previousOpen.has(exact.dataset.detail);exact.append(el('summary','','Exact MIDI pitch positions'));if(id==='ukulele')exact.append(el('p','wm-tab-fine','Reentrant high-G tuning; open G4 is higher than C4 and E4.'));if(result.search?.denseLimited)exact.append(el('p','wm-tab-fine','Dense clusters use a limited set of compact positions.'));const ol=el('ul','wm-tab-exact');for(const p of result.exactPositions){const li=el('li','');li.append(el('strong','',p.note+' · '+p.midi+': '),el('span','',p.positions.length?p.positions.map(q=>`${id==='guitar'&&s.tuningId!=='standard'?`${q.openNote} (string ${q.string})`:id==='guitar'&&q.label==='e'?'high E':id==='guitar'&&q.label==='E'?'low E':q.label} fret ${q.fret}`).join(' · '):'not available within fret '+s.maxFret+'.'));ol.append(li);}exact.append(ol);panel.append(exact);group.append(panel);
 }
 host.replaceChildren(el('p','wm-tab-fine',current.length?'Fret (note) · x = mute. Voicings may change octaves; MIDI stays exactly as edited.':'Choose notes to see the matching tabs.'),group);
}
