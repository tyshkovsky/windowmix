// WindowMix Chord Creator. Original, untimed harmony study and a single
// user-edited MIDI chord: no song melodies, playback sources or remote models.
import { renderInstrumentTabs } from './tabs.mjs';
const SHARPS=['C','C#','D','D#','E','F','F#','G','G#','A','A#','B'];
const FLATS=['C','Db','D','Eb','E','F','Gb','G','Ab','A','Bb','B'];
const mod=n=>((n%12)+12)%12;
export const CIRCLE=Object.freeze([
 ['C','Am'],['G','Em'],['D','Bm'],['A','F#m'],['E','C#m'],['B','G#m'],
 ['F#','D#m'],['Db','Bbm'],['Ab','Fm'],['Eb','Cm'],['Bb','Gm'],['F','Dm']
].map(pair=>Object.freeze(pair)));
export function pitchClass(root){
 if(Number.isInteger(root)&&root>=0&&root<12)return root;
 if(typeof root!=='string')throw new TypeError('Choose a note name or pitch class 0–11.');
 const m=/^([A-Ga-g])([#b♯♭]?)$/.exec(root.trim());if(!m)throw new TypeError('Invalid note name.');
 const base={C:0,D:2,E:4,F:5,G:7,A:9,B:11}[m[1].toUpperCase()];return mod(base+(m[2]==='#'||m[2]==='♯'?1:m[2]==='b'||m[2]==='♭'?-1:0));
}
function validMidi(n){if(!Number.isInteger(n)||n<0||n>127)throw new RangeError('MIDI pitches must be integers from 0 to 127.');return n;}
export function sortedNotes(notes){if(!Array.isArray(notes))throw new TypeError('Notes must be an array.');return [...new Set(notes.map(validMidi))].sort((a,b)=>a-b);}
export function pitchClassName(pc,spelling='sharp'){return (spelling==='flat'?FLATS:SHARPS)[mod(pc)];}
export function noteName(n,spelling='sharp'){validMidi(n);return pitchClassName(n,spelling)+(Math.floor(n/12)-1);}
export function createTriad(root,quality='major',octave=4){
 if(!Number.isInteger(octave)||octave< -1||octave>9)throw new RangeError('Choose a MIDI octave.');
 const intervals={major:[0,4,7],minor:[0,3,7],diminished:[0,3,6],augmented:[0,4,8],sus2:[0,2,7],sus4:[0,5,7]}[quality];
 if(!intervals)throw new RangeError('Unsupported chord quality.');const base=12*(octave+1)+pitchClass(root);return intervals.map(x=>validMidi(base+x));
}
// Exact pitch-class templates. Omissions are explicitly named; no impossible
// quality is fabricated. Inversions are appended using the actual lowest MIDI note.
const T=(suffix,intervals,rank=0)=>({suffix,intervals,rank});
const templates=[
 T('',[0,4,7]),T('m',[0,3,7]),T('dim',[0,3,6]),T('aug',[0,4,8]),T('sus2',[0,2,7]),T('sus4',[0,5,7]),T('5',[0,7],5),
 T('6',[0,4,7,9]),T('m6',[0,3,7,9]),T('6/9',[0,2,4,7,9]),T('m6/9',[0,2,3,7,9]),
 T('7',[0,4,7,10]),T('maj7',[0,4,7,11]),T('m7',[0,3,7,10]),T('mMaj7',[0,3,7,11]),T('dim7',[0,3,6,9]),T('m7b5',[0,3,6,10]),T('7sus4',[0,5,7,10]),T('7sus2',[0,2,7,10]),T('7b5',[0,4,6,10]),T('7#5',[0,4,8,10]),T('maj7#5',[0,4,8,11]),
 T('add9',[0,2,4,7]),T('m(add9)',[0,2,3,7]),T('add11',[0,4,5,7]),T('m(add11)',[0,3,5,7]),T('add#11',[0,4,6,7]),
 T('9',[0,2,4,7,10]),T('maj9',[0,2,4,7,11]),T('m9',[0,2,3,7,10]),T('mMaj9',[0,2,3,7,11]),T('9sus4',[0,2,5,7,10]),T('7b9',[0,1,4,7,10]),T('7#9',[0,3,4,7,10]),T('9#5',[0,2,4,8,10]),T('maj9#5',[0,2,4,8,11]),
 T('11',[0,2,4,5,7,10]),T('maj11',[0,2,4,5,7,11]),T('m11',[0,2,3,5,7,10]),T('9#11',[0,2,4,6,7,10]),T('maj9#11',[0,2,4,6,7,11]),
 T('13',[0,2,4,5,7,9,10]),T('maj13',[0,2,4,5,7,9,11]),T('m13',[0,2,3,5,7,9,10]),
 T('13(no11)',[0,2,4,7,9,10],2),T('maj13(no11)',[0,2,4,7,9,11],2),T('m13(no11)',[0,2,3,7,9,10],2),
 T('7(no5)',[0,4,10],4),T('maj7(no5)',[0,4,11],4),T('m7(no5)',[0,3,10],4),T('mMaj7(no5)',[0,3,11],4),
 T('9(no5)',[0,2,4,10],4),T('maj9(no5)',[0,2,4,11],4),T('m9(no5)',[0,2,3,10],4),T('mMaj9(no5)',[0,2,3,11],4),
 T('11(no5)',[0,2,4,5,10],4),T('maj11(no5)',[0,2,4,5,11],4),T('m11(no5)',[0,2,3,5,10],4),
 T('13(no5)',[0,2,4,5,9,10],4),T('maj13(no5)',[0,2,4,5,9,11],4),T('m13(no5)',[0,2,3,5,9,10],4),
 T('13(no5,no11)',[0,2,4,9,10],5),T('maj13(no5,no11)',[0,2,4,9,11],5),T('m13(no5,no11)',[0,2,3,9,10],5),
 T('7#11',[0,4,6,7,10]),T('maj7#11',[0,4,6,7,11])
];
const pcSet=notes=>[...new Set(notes.map(mod))].sort((a,b)=>a-b);
const eq=(a,b)=>a.length===b.length&&a.every((x,i)=>x===b[i]);
function hintPC(h){try{return pitchClass(h);}catch(_){return null;}}
function rootSpelling(root,spelling,rootHint){if(typeof rootHint==='string'&&hintPC(rootHint)===root&&/[b♭]/.test(rootHint))return 'flat';return spelling==='flat'?'flat':'sharp';}
function chordBassName(root,bass,suffix,rootName,acc,external){
 if(external)return pitchClassName(bass,acc);
 const rel=mod(bass-root),letters=['C','D','E','F','G','A','B'],naturals=[0,2,4,5,7,9,11];
 const degree=[0,1,1,suffix.includes('#9')?1:2,2,3,suffix.includes('#11')?3:4,4,4,suffix==='dim7'?6:5,6,6][rel];
 const i=(letters.indexOf(rootName[0])+degree)%7,delta=mod(bass-naturals[i]+6)-6;
 return Math.abs(delta)<=2?letters[i]+(delta<0?'b'.repeat(-delta):'#'.repeat(delta)):pitchClassName(bass,acc);
}
function nameFor(root,suffix,bass,spelling,rootHint,external){const acc=rootSpelling(root,spelling,rootHint),rn=pitchClassName(root,acc);return rn+suffix+(root===bass?'':'/'+chordBassName(root,bass,suffix,rn,acc,external));}
function exactMatches(pcs,bass,spelling,rootHint,externalBass=false){const matches=[];for(const root of pcs){const rel=pcs.map(n=>mod(n-root)).sort((a,b)=>a-b);for(const t of templates){if(eq(rel,t.intervals))matches.push({root,bass,quality:t.suffix||'major',name:nameFor(root,t.suffix,bass,spelling,rootHint,externalBass),externalBass,rank:t.rank+(externalBass?8:0),pitchClasses:[...pcs]});}}return matches;}
export function inferChord(input,{rootHint=null,spelling='sharp'}={}){
 const notes=sortedNotes(input),pcs=pcSet(notes),bassMidi=notes[0]??null,bass=bassMidi===null?null:mod(bassMidi),hint=hintPC(rootHint);
 if(pcs.length===0)return {name:'No notes',root:null,bass:null,bassMidi:null,notes,pitchClasses:pcs,alternatives:[],matches:[],recognized:false,ambiguous:false,description:'Select pitches to build a chord.'};
 if(pcs.length===1)return {name:pitchClassName(pcs[0],spelling)+' (single pitch class)',root:pcs[0],bass,bassMidi,notes,pitchClasses:pcs,alternatives:[],matches:[],recognized:false,ambiguous:false,description:notes.length===1?'One note; not a chord.':'Only one pitch class, doubled across octaves.'};
 let matches=exactMatches(pcs,bass,spelling,rootHint);
 // A genuine independent bass can sit below a recognizable upper chord.
 // Exact full-set readings take precedence; distinct slash names are alternatives.
 const upper=pcSet(notes.slice(1));if(!upper.includes(bass)&&upper.length>=3)matches.push(...exactMatches(upper,bass,spelling,rootHint,true));
 matches=matches.filter((m,i,a)=>a.findIndex(x=>x.name===m.name)===i);
 function score(m){return m.rank+(hint!==null&&m.root===hint?-3:0)+(m.root===bass?-2:0);}
 matches.sort((a,b)=>score(a)-score(b)||a.rank-b.rank||a.root-b.root||a.name.localeCompare(b.name));
 if(!matches.length)return {name:'Unclassified chord',root:null,bass,bassMidi,notes,pitchClasses:pcs,alternatives:[],matches:[],recognized:false,ambiguous:false,description:'These pitches do not fit an exact supported chord name. The MIDI notes are still editable and exportable.'};
 const primary=matches[0],alternatives=matches.slice(1).map(m=>m.name);
 return {name:primary.name,root:primary.root,rootName:pitchClassName(primary.root,rootSpelling(primary.root,spelling,rootHint)),bass,bassMidi,notes,pitchClasses:pcs,alternatives,matches,recognized:true,ambiguous:alternatives.length>0,description:alternatives.length?'Several conventional names fit these pitches. The selected root and the lowest note help choose a reading.':primary.externalBass?'Recognizable upper chord above an independent bass note.':'Exact pitch-class match; slash names use the actual bass.'};
}
// Replace one matching existing pitch class, rather than silently duplicating it.
// A bass from outside the chord is deliberately added and the name re-evaluated.
export function setBass(input,midi){const notes=sortedNotes(input);validMidi(midi);const pc=mod(midi);let index=notes.findIndex(n=>mod(n)===pc);const rest=[...notes];if(index>=0)rest.splice(index,1);if(rest.length&&midi>=rest[0])throw new RangeError('Bass must be lower than the other notes.');return sortedNotes([...rest,midi]);}
export function nextInversion(input){const notes=sortedNotes(input);if(notes.length<2)return notes;const [low,...rest]=notes;let raised=low+12;while(raised<=rest.at(-1))raised+=12;if(raised>127)throw new RangeError('This inversion exceeds the MIDI pitch range. Lower another note first.');return sortedNotes([...rest,raised]);}
export function transposeNotes(input,semitones){if(!Number.isInteger(semitones))throw new TypeError('Transpose by whole semitones.');return sortedNotes(sortedNotes(input).map(n=>validMidi(n+semitones)));}
const EXTENSIONS={
 '6':{add:[9]},'7':{add:[10],remove:[11]},'maj7':{add:[11],remove:[10]},'add9':{add:[14]},
 '9':{add:[14],seventh:10},'maj9':{add:[14,11],remove:[10]},'11':{add:[14,17],seventh:10},'#11':{add:[18]},'13':{add:[14,17,21],seventh:10},
 'sus2':{add:[2],remove:[3,4,5]},'sus4':{add:[5],remove:[2,3,4]}
};
export const extensionKinds=Object.freeze(Object.keys(EXTENSIONS));
export function addExtension(input,root,kind){let notes=sortedNotes(input);const pc=pitchClass(root),rule=EXTENSIONS[kind];if(!rule)throw new RangeError('Unsupported extension.');const anchors=notes.filter(n=>mod(n)===pc);if(!anchors.length)throw new RangeError('The extension root must be present in the chord.');const base=anchors[0];
 if(rule.remove?.length)notes=notes.filter(n=>!rule.remove.includes(mod(n-pc)));
 const adding=[...rule.add];if(rule.seventh&&!notes.some(n=>[10,11].includes(mod(n-pc))))adding.push(rule.seventh);
 for(const interval of adding){const target=base+interval;if(notes.some(n=>mod(n)===mod(target)))continue;let midi=target;while(midi>127)midi-=12;validMidi(midi);notes.push(midi);}
 return sortedNotes(notes);
}
const bytesAscii=s=>[...s].map(c=>c.charCodeAt(0));
function be16(n){return [(n>>>8)&255,n&255];}function be32(n){return [(n>>>24)&255,(n>>>16)&255,(n>>>8)&255,n&255];}
function vlq(n){if(!Number.isInteger(n)||n<0||n>0x0fffffff)throw new RangeError('Invalid MIDI tick count.');let out=[n&127];while(n>>>=7)out.unshift((n&127)|128);return out;}
export const MIDI_PPQ=480;
export function exportChordMidi(input,{ticks=960,bpm=120,velocity=80,channel=0}={}){
 const notes=sortedNotes(input);if(!notes.length)throw new RangeError('Add at least one note before exporting MIDI.');
 if(!Number.isInteger(ticks)||ticks<1||ticks>0x0fffffff)throw new RangeError('Choose a positive MIDI duration.');if(!Number.isFinite(bpm)||bpm<20||bpm>300)throw new RangeError('BPM must be between 20 and 300.');
 if(!Number.isInteger(velocity)||velocity<1||velocity>127||!Number.isInteger(channel)||channel<0||channel>15)throw new RangeError('Invalid MIDI velocity or channel.');
 const tempo=Math.round(60_000_000/bpm),track=[0,0xff,0x51,3,(tempo>>>16)&255,(tempo>>>8)&255,tempo&255];
 const label=bytesAscii('WindowMix Chord');track.push(0,0xff,0x03,...vlq(label.length),...label);
 for(const n of notes)track.push(0,0x90|channel,n,velocity);
 notes.forEach((n,i)=>track.push(...vlq(i?0:ticks),0x80|channel,n,0));track.push(0,0xff,0x2f,0);
 return Uint8Array.from([...bytesAscii('MThd'),...be32(6),0,0,0,1,...be16(MIDI_PPQ),...bytesAscii('MTrk'),...be32(track.length),...track]);
}
function clamp(n,lo,hi){return Math.max(lo,Math.min(hi,n));}
function element(tag,cls,text){const el=document.createElement(tag);if(cls)el.className=cls;if(text!==undefined)el.textContent=text;return el;}
function button(text,cls,fn){const el=element('button',cls,text);el.type='button';el.addEventListener('click',fn);return el;}
const midiOptions=[['480','1 beat'],['960','2 beats'],['1920','4 beats'],['3840','8 beats']];
const EXTENSION_HELP={'6':'Add major sixth','7':'Set minor seventh','maj7':'Set major seventh','add9':'Add ninth without forcing a seventh','9':'Add ninth and a seventh if absent','maj9':'Add major seventh and ninth','#11':'Add raised eleventh','11':'Add ninth, eleventh, and seventh if absent','13':'Add ninth, eleventh, thirteenth and seventh if absent','sus2':'Replace third with second','sus4':'Replace third with fourth'};
const extensionLabels={'6':'+6','7':'+7','maj7':'+maj7','add9':'+add9','9':'+9','maj9':'+maj9','11':'+11','#11':'+#11','13':'+13','sus2':'sus2','sus4':'sus4'};
function makeAuditioner(engine,status){let generation=0,active=null;
 function halt(){generation++;if(!active)return;const {ctx,gain,osc}=active;active=null;try{const t=ctx.currentTime;gain.gain.cancelScheduledValues(t);gain.gain.setTargetAtTime(0,t,.015);for(const o of osc)try{o.stop(t+.075);}catch(_){}setTimeout(()=>{try{gain.disconnect();}catch(_){}},120);}catch(_){try{gain.disconnect();}catch(_){}}}
 async function play(input,ticks,bpm){halt();const ticket=generation,notes=sortedNotes(input);if(!notes.length)return;try{if(!engine?.ready)throw Error('The audio engine is unavailable.');await engine.ready();if(ticket!==generation)return;const ctx=engine.ctx,out=engine.output;if(!ctx||!out)throw Error('The audio output is unavailable.');const t=ctx.currentTime,duration=clamp(ticks/MIDI_PPQ*60/bpm,.16,2),release=.12,gain=ctx.createGain(),osc=[];gain.gain.value=0;gain.connect(out);active={ctx,gain,osc};const total=.14;gain.gain.setValueAtTime(0,t);gain.gain.linearRampToValueAtTime(total/notes.length,t+.025);gain.gain.setValueAtTime(total/notes.length,t+duration);gain.gain.linearRampToValueAtTime(0,t+duration+release);
 for(const pitch of notes){const o=ctx.createOscillator();o.type='triangle';o.frequency.setValueAtTime(440*2**((pitch-69)/12),t);o.connect(gain);osc.push(o);o.start(t);o.stop(t+duration+release+.02);}
 let remaining=osc.length;for(const o of osc)o.onended=()=>{try{o.disconnect();}catch(_){}if(--remaining===0){try{gain.disconnect();}catch(_){}if(active?.gain===gain){active=null;status('Audition finished.');}}};status('Auditioning the isolated chord.');
 }catch(e){if(ticket===generation){halt();status(e?.message||'Could not start audition.');}}}
 return {play,stop:halt};
}
function filename(name){return 'WindowMix-'+String(name||'chord').replace(/[^a-zA-Z0-9#]+/g,'-').replace(/^-+|-+$/g,'')+'.mid';}
function downloadMidi(bytes,name){const blob=new Blob([bytes],{type:'audio/midi'}),url=URL.createObjectURL(blob),a=element('a');a.href=url;a.download=name;a.style.display='none';document.body.appendChild(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),1200);}
export function renderChordCreator(host,engine){
 if(!host||typeof host.replaceChildren!=='function')throw new TypeError('A Chord Creator host element is required.');
 let notes=createTriad('C'),baseRoot='C',baseQuality='major',spelling='sharp',octave=4,rollOctave=4,ticks=960,bpm=120,velocity=80;
 const root=element('section','wm-chord');root.setAttribute('aria-label','Chord Creator');
 root.innerHTML=`<div class="wm-chord-head"><div><div class="wm-chord-kicker">HARMONY STUDIO</div><h2>Chord Creator</h2><p>Choose a key, shape the voicing and export the exact pitches.</p></div><div class="wm-chord-result" aria-live="polite" aria-atomic="true"><strong data-id="name">C</strong><small data-id="bassLabel">Bass: C4</small><span data-id="alternatives"></span></div></div><div class="wm-chord-workspace"><div class="wm-chord-panel wm-circle-panel"><div class="wm-chord-label"><h3>Circle of fifths</h3><span>Major · relative minor</span></div><div class="wm-circle" data-id="circle" aria-label="Circle of fifths"><div class="wm-circle-center"><b data-id="baseLabel">C major</b><small>Base chord</small></div></div><div class="wm-chord-inline"><label>Base octave <select data-id="baseOctave" aria-label="Base chord octave"><option value="2">2</option><option value="3">3</option><option value="4" selected>4</option><option value="5">5</option></select></label><button type="button" data-id="reset">Reset to base</button><button type="button" data-id="clear">Clear notes</button></div><div class="wm-chord-caption">The outer ring makes a major triad; the inner ring its relative minor. Either replaces the current voicing.</div></div><div class="wm-chord-panel wm-chord-editor"><div class="wm-chord-label"><h3>Shape the chord</h3><span data-id="count">3 notes</span></div><div class="wm-chord-notes" data-id="notes" aria-label="Editable MIDI notes"></div><div class="wm-chord-label wm-chord-section"><h3>Extensions</h3><span data-id="extensionRoot">Relative to C</span></div><div class="wm-chord-extensions" data-id="extensions"></div><div class="wm-chord-caption">+add9 adds a note; +9 also includes a seventh if one is missing. sus replaces the third.</div><div class="wm-chord-label wm-chord-section"><h3>Bass and inversions</h3><span>Move, don't duplicate</span></div><div class="wm-chord-inline"><label>Bass pitch <select data-id="bassPitch" aria-label="Bass pitch class"></select></label><label>Octave <select data-id="bassOctave" aria-label="Bass octave"></select></label><button type="button" data-id="bassApply">Set bass</button><button type="button" data-id="invert">Next inversion</button></div><div class="wm-chord-caption">Choose an existing pitch to move it below the others. A new pitch adds an independent bass. MIDI 60 = C4.</div><div class="wm-chord-inline wm-chord-transpose"><span>Transpose</span><button type="button" data-id="down" aria-label="Transpose down one semitone">−1</button><button type="button" data-id="up" aria-label="Transpose up one semitone">+1</button><button type="button" data-id="downOct" aria-label="Transpose down an octave">−12</button><button type="button" data-id="upOct" aria-label="Transpose up an octave">+12</button></div></div></div><div class="wm-chord-panel wm-chord-roll"><div class="wm-chord-label"><h3>Piano roll</h3><span>Tap any pitch to add/remove</span></div><div class="wm-chord-inline wm-roll-header"><button type="button" data-id="rollDown" aria-label="Previous piano roll octave">◀ Octave</button><b data-id="rollLabel">C4–B5</b><button type="button" data-id="rollUp" aria-label="Next piano roll octave">Octave ▶</button></div><div class="wm-pitch-grid" data-id="roll" aria-label="Editable two-octave piano roll"></div></div><div class="wm-chord-panel wm-chord-tabs"><div class="wm-chord-label"><h3>Instrument tabs</h3><span>Guitar · Bass · Ukulele</span></div><div data-id="tabs" aria-label="Live instrument tablature"></div></div><div class="wm-chord-panel wm-chord-export"><div class="wm-chord-label"><h3>Audition and export</h3><span>One chord · no arrangement</span></div><div class="wm-chord-inline"><label>Length <select data-id="duration" aria-label="MIDI chord length"></select></label><label>Tempo <input data-id="bpm" type="number" min="20" max="300" step="1" value="120" inputmode="numeric" aria-label="Export BPM"></label><label>Velocity <input data-id="velocity" type="number" min="1" max="127" step="1" value="80" inputmode="numeric" aria-label="MIDI note velocity"></label></div><div class="wm-chord-actions"><button type="button" class="wm-chord-accent" data-id="audition">▶ Audition</button><button type="button" data-id="stop">■ Stop</button><button type="button" class="wm-chord-accent" data-id="share">Export MIDI</button><button type="button" data-id="download">Download .mid</button></div><div class="wm-chord-caption">Auditions last at most two seconds. Export contains simultaneous note-on events and the exact selected length. On phones, use Share or Download to save the MIDI file to Files and import it in your DAW.</div><div class="wm-chord-status" data-id="status" role="status" aria-live="polite">Ready.</div></div>`;
 host.replaceChildren(root);const $=id=>root.querySelector('[data-id="'+id+'"]');const say=text=>{$('status').textContent=text;};const audition=makeAuditioner(engine,say);
 const accOf=name=>/[b♭]/.test(name)?'flat':'sharp';
 const circleButtons=[];
 CIRCLE.forEach(([major,minor],i)=>{const a=i*Math.PI/6;for(const [quality,title,radius] of [['major',major,43.8],['minor',minor,29.3]]){const pcName=quality==='minor'?title.slice(0,-1):title;const el=button(title,'wm-circle-key wm-'+quality,()=>{baseRoot=pcName;baseQuality=quality;spelling=accOf(pcName);notes=createTriad(baseRoot,baseQuality,octave);rollOctave=clamp(octave,0,8);refreshAll('Base chord selected.');});el.style.left=(50+radius*Math.sin(a))+'%';el.style.top=(50-radius*Math.cos(a))+'%';el.dataset.root=pcName;el.dataset.quality=quality;el.setAttribute('aria-label',`${pcName} ${quality} triad`);circleButtons.push([el,pcName,quality]);$('circle').append(el);}});
 const extButtons=[];for(const kind of extensionKinds){const el=button(extensionLabels[kind],'',()=>{try{const r=extensionRoot();if(r===null)throw new Error('Choose a chord root present in your notes first.');notes=addExtension(notes,r,kind);refreshAll(EXTENSION_HELP[kind]+'.');}catch(e){say(e.message);}});el.title=EXTENSION_HELP[kind];el.setAttribute('aria-label',EXTENSION_HELP[kind]);$('extensions').append(el);extButtons.push(el);}
 function option(select,value,label){const opt=element('option','',label);opt.value=String(value);select.append(opt);}
 for(let pc=0;pc<12;pc++)option($('bassPitch'),pc,SHARPS[pc]===FLATS[pc]?SHARPS[pc]:SHARPS[pc]+' / '+FLATS[pc]);
 for(let o=-1;o<=9;o++)option($('bassOctave'),o,String(o));
 for(const [value,label] of midiOptions)option($('duration'),value,label);$('duration').value=String(ticks);
 function analysis(){return inferChord(notes,{rootHint:baseRoot,spelling});}
 function extensionRoot(){const a=analysis();if(a.root!==null)return a.root;const base=pitchClass(baseRoot);return notes.some(n=>mod(n)===base)?base:null;}
 function mutate(fn,message){try{const next=fn();notes=sortedNotes(next);refreshAll(message);}catch(e){say(e.message);}}
 function refreshAll(message=''){if(message)audition.stop();const a=analysis();$('name').textContent=a.name;$('bassLabel').textContent=a.bassMidi===null?'No bass note':'Bass: '+noteName(a.bassMidi,spelling)+' · MIDI '+a.bassMidi;$('alternatives').textContent=a.alternatives.length?'Also '+a.alternatives.join(' · '):a.description;$('count').textContent=notes.length+' note'+(notes.length===1?'':'s');$('baseLabel').textContent=baseRoot+' '+baseQuality;
  for(const [el,r,q] of circleButtons)el.setAttribute('aria-pressed',String(r===baseRoot&&q===baseQuality));
  const er=extensionRoot();$('extensionRoot').textContent=er===null?'Choose a root first':'Relative to '+pitchClassName(er,spelling);for(const el of extButtons)el.disabled=er===null;
  if(a.bassMidi!==null){$('bassPitch').value=String(a.bass);$('bassOctave').value=String(Math.floor(a.bassMidi/12)-1);}
  for(const id of ['audition','share','download','bassApply'])$(id).disabled=notes.length===0;$('invert').disabled=notes.length<2;
  const noteList=$('notes');noteList.replaceChildren();if(!notes.length){noteList.append(element('p','wm-chord-caption','No pitches yet. Choose the circle or tap the piano roll.'));}
  for(const n of notes){const row=element('div','wm-note-row');if(n===a.bassMidi)row.dataset.bass='true';const title=element('span','wm-note-name',noteName(n,spelling));title.append(element('small','',String(n)));const minus=button('−','wm-note-step',()=>mutate(()=>notes.map(v=>v===n?validMidi(n-1):v),'Pitch lowered.'));minus.disabled=n===0||notes.includes(n-1);minus.setAttribute('aria-label','Lower '+noteName(n,spelling)+' by one semitone');const plus=button('+','wm-note-step',()=>mutate(()=>notes.map(v=>v===n?validMidi(n+1):v),'Pitch raised.'));plus.disabled=n===127||notes.includes(n+1);plus.setAttribute('aria-label','Raise '+noteName(n,spelling)+' by one semitone');const del=button('×','wm-note-remove',()=>mutate(()=>notes.filter(v=>v!==n),'Pitch removed.'));del.setAttribute('aria-label','Remove '+noteName(n,spelling));row.append(title,minus,plus,del);noteList.append(row);}
  refreshRoll();renderInstrumentTabs($('tabs'),notes,{root:a.root,spelling:spelling==='flat'||/\/[A-G]b/.test(a.name)?'flat':'sharp',chordName:a.name});if(message)say(message);
 }
 function refreshRoll(){const start=12*(rollOctave+1),end=Math.min(start+23,127);$('rollLabel').textContent=noteName(start,spelling)+'–'+noteName(end,spelling);const grid=$('roll');grid.replaceChildren();for(let n=start;n<=end;n++){const selected=notes.includes(n),black=[1,3,6,8,10].includes(mod(n));const e=button(noteName(n,spelling),'wm-pitch '+(black?'wm-pitch-black':'wm-pitch-white'),()=>mutate(()=>selected?notes.filter(p=>p!==n):[...notes,n],selected?'Pitch removed.':'Pitch added.'));e.dataset.midi=String(n);e.setAttribute('aria-pressed',String(selected));e.setAttribute('aria-label',(selected?'Remove ':'Add ')+noteName(n,spelling)+' (MIDI '+n+')');e.append(element('small','',String(n)));grid.append(e);}$('rollDown').disabled=rollOctave<=-1;$('rollUp').disabled=rollOctave>=8;}
 $('reset').addEventListener('click',()=>mutate(()=>createTriad(baseRoot,baseQuality,octave),'Base voicing restored.'));
 $('clear').addEventListener('click',()=>mutate(()=>[],'All notes cleared.'));
 $('baseOctave').addEventListener('change',()=>{octave=Number($('baseOctave').value);rollOctave=octave;mutate(()=>createTriad(baseRoot,baseQuality,octave),'Base octave changed.');});
 $('bassPitch').addEventListener('change',()=>{const pc=Number($('bassPitch').value);const existing=notes.find(n=>mod(n)===pc),rest=notes.filter(n=>n!==existing);let midi=pc+12*(Number($('bassOctave').value)+1);while(rest.length&&midi>=rest[0]&&midi>=12)midi-=12;$('bassOctave').value=String(Math.floor(midi/12)-1);});
 $('bassApply').addEventListener('click',()=>mutate(()=>setBass(notes,12*(Number($('bassOctave').value)+1)+Number($('bassPitch').value)),'Bass changed.'));
 $('invert').addEventListener('click',()=>mutate(()=>nextInversion(notes),'Inversion changed.'));
 for(const [id,n] of [['down',-1],['up',1],['downOct',-12],['upOct',12]])$(id).addEventListener('click',()=>mutate(()=>{const shifted=transposeNotes(notes,n);baseRoot=pitchClassName(pitchClass(baseRoot)+n,spelling);if(n===12||n===-12){octave=clamp(octave+n/12,2,5);$('baseOctave').value=String(octave);rollOctave=clamp(rollOctave+n/12,-1,8);}return shifted;},'Transposed '+(n>0?'+':'')+n+' semitones.'));
 $('rollDown').addEventListener('click',()=>{rollOctave=Math.max(-1,rollOctave-1);refreshRoll();});$('rollUp').addEventListener('click',()=>{rollOctave=Math.min(8,rollOctave+1);refreshRoll();});
 $('duration').addEventListener('change',()=>{ticks=Number($('duration').value);});
 $('bpm').addEventListener('change',()=>{bpm=clamp(Math.round(Number($('bpm').value)||120),20,300);$('bpm').value=String(bpm);});
 $('velocity').addEventListener('change',()=>{velocity=clamp(Math.round(Number($('velocity').value)||80),1,127);$('velocity').value=String(velocity);});
 function currentExport(){bpm=clamp(Math.round(Number($('bpm').value)||120),20,300);velocity=clamp(Math.round(Number($('velocity').value)||80),1,127);$('bpm').value=String(bpm);$('velocity').value=String(velocity);return {bytes:exportChordMidi(notes,{ticks,bpm,velocity}),name:filename(analysis().name)};}
 $('audition').addEventListener('click',()=>{bpm=clamp(Math.round(Number($('bpm').value)||120),20,300);$('bpm').value=String(bpm);audition.play(notes,ticks,bpm);});
 $('stop').addEventListener('click',()=>{audition.stop();say('Audition stopped.');});
 $('download').addEventListener('click',()=>{try{const {bytes,name}=currentExport();downloadMidi(bytes,name);say('MIDI download requested: '+name);}catch(e){say(e.message);}});
 $('share').addEventListener('click',async()=>{try{const {bytes,name}=currentExport();if(typeof File==='function'&&typeof navigator!=='undefined'&&typeof navigator.share==='function'){const f=new File([bytes],name,{type:'audio/midi'});try{const data={files:[f]};if(typeof navigator.canShare!=='function'||navigator.canShare(data)){await navigator.share(data);say('MIDI share completed: '+name);return;}}catch(e){if(e?.name==='AbortError'){say('MIDI export cancelled.');return;}}}downloadMidi(bytes,name);say('MIDI download requested: '+name);}catch(e){say(e.message);}});
 refreshAll();return {getNotes:()=>[...notes],setNotes(value){notes=sortedNotes(value);refreshAll('Voicing updated.');},getChord:analysis,stopAudition:()=>audition.stop(),destroy(){audition.stop();root.remove();}};
}
