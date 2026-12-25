/* WindowMix live chord estimate. Local, short-window pitch-class analysis only.
 * It does not record, transcribe a progression, export audio, or contact a service.
 * Isolated, pitched instruments/voices are its intended inputs; uncertainty is a result. */
const NAMES=['C','C#','D','D#','E','F','F#','G','G#','A','A#','B'];
const MIN_MIDI=26,MAX_MIDI=88,MAX_FFT=32768,MIN_FFT=8192;
const clamp=(v,l,h)=>Math.max(l,Math.min(h,v)),mod=n=>((n%12)+12)%12;
const equal=(a,b)=>a.length===b.length&&a.every((v,i)=>v===b[i]);
const newResult=(patch={})=>({status:'uncertain',name:null,root:null,bass:null,bassMidi:null,quality:null,pitchClasses:[],notes:[],confidence:0,confidenceLabel:'low',alternatives:[],detail:'No stable chord estimate yet.',stable:false,rms:0,...patch});
// Deliberately small vocabulary. Exact alternatives remain explicit (e.g. C6 / Am7).
const TEMPLATES=[
 {suffix:'',quality:'major',intervals:[0,4,7]}, {suffix:'m',quality:'minor',intervals:[0,3,7]},
 {suffix:'7',quality:'dominant7',intervals:[0,4,7,10]}, {suffix:'maj7',quality:'major7',intervals:[0,4,7,11]},
 {suffix:'m7',quality:'minor7',intervals:[0,3,7,10]}, {suffix:'6',quality:'major6',intervals:[0,4,7,9]},
 {suffix:'m6',quality:'minor6',intervals:[0,3,7,9]}, {suffix:'m7b5',quality:'half-diminished7',intervals:[0,3,6,10]},
 {suffix:'mMaj7',quality:'minor-major7',intervals:[0,3,7,11]},
 {suffix:'sus2',quality:'sus2',intervals:[0,2,7]}, {suffix:'sus4',quality:'sus4',intervals:[0,5,7]},
 {suffix:'dim',quality:'diminished',intervals:[0,3,6]}, {suffix:'aug',quality:'augmented',intervals:[0,4,8]},
 {suffix:'add9',quality:'add9',intervals:[0,2,4,7]}, {suffix:'madd9',quality:'minor-add9',intervals:[0,2,3,7]},
];
const planCache=new Map();
function fftPlan(n){
  if(planCache.has(n))return planCache.get(n);
  const bits=Math.log2(n),reverse=new Uint32Array(n),window=new Float64Array(n),cos=new Float64Array(n/2),sin=new Float64Array(n/2);
  for(let i=0;i<n;i++){
    let x=i,y=0;for(let b=0;b<bits;b++){y=y*2+(x&1);x>>>=1;}reverse[i]=y;window[i]=.5-.5*Math.cos(2*Math.PI*i/(n-1));
    if(i<n/2){cos[i]=Math.cos(-2*Math.PI*i/n);sin[i]=Math.sin(-2*Math.PI*i/n);}
  }
  const plan={reverse,window,cos,sin};if(planCache.size>=4)planCache.delete(planCache.keys().next().value);planCache.set(n,plan);return plan;
}
function channelSpectrum(channels,n,maxBin){
  const {reverse,window,cos,sin}=fftPlan(n),power=new Float64Array(maxBin+1),re=new Float64Array(n),im=new Float64Array(n);let sumSquares=0;
  for(const channel of channels){
    const offset=channel.length-n;let mean=0;for(let i=0;i<n;i++){const x=channel[offset+i];mean+=Number.isFinite(x)?x:0;}mean/=n;
    im.fill(0);for(let i=0;i<n;i++){const x=(Number.isFinite(channel[offset+i])?channel[offset+i]:0)-mean;sumSquares+=x*x;re[reverse[i]]=x*window[i];}
    for(let half=1;half<n;half*=2){const stride=n/(half*2);for(let base=0;base<n;base+=half*2){for(let j=0;j<half;j++){
      const a=base+j,b=a+half,c=cos[j*stride],s=sin[j*stride],tr=re[b]*c-im[b]*s,ti=re[b]*s+im[b]*c;
      re[b]=re[a]-tr;im[b]=im[a]-ti;re[a]+=tr;im[a]+=ti;
    }}}
    for(let k=0;k<=maxBin;k++)power[k]+=(re[k]*re[k]+im[k]*im[k])/(n*n*channels.length);
  }
  return {power,rms:Math.sqrt(sumSquares/(channels.length*n))};
}
const median=values=>{if(!values.length)return 0;values.sort((a,b)=>a-b);return values[Math.floor(values.length/2)];};
function interpolatePeak(mag,k,binWidth){
  const a=Math.log(Math.max(mag[k-1],1e-20)),b=Math.log(Math.max(mag[k],1e-20)),c=Math.log(Math.max(mag[k+1],1e-20));
  const d=a-2*b+c,x=d?clamp(.5*(a-c)/d,-.5,.5):0,frequency=(k+x)*binWidth;
  const tone=69+12*Math.log2(frequency/440),midi=Math.round(tone);
  return {bin:k,f:frequency,amp:Math.exp(b-.25*(a-c)*x),midi,cents:(tone-midi)*100};
}
function harmonic(parent,child,binWidth){
  const h=Math.round(child.f/parent.f);if(h<2||h>16)return false;
  // Use a tight *frequency* relation, not the nearest equal-tempered note. A true
  // harmonic of one note is not an independent chord tone. The tolerance reflects
  // interpolated-bin precision; exact harmonic overlap is inherently ambiguous.
  return Math.abs(child.f-parent.f*h)<=Math.max(binWidth*(.30+.075*h),child.f*.0025);
}
function singleHarmonicFamily(peaks,binWidth){
  const loudest=peaks.reduce((m,p)=>Math.max(m,p.amp),0),strong=peaks.filter(p=>p.amp>=loudest*.075&&p.f<=5000).slice(0,40);
  if(strong.length<3)return false;
  const total=strong.reduce((s,p)=>s+p.amp*p.amp,0),low=strong[0];
  // Also reject a likely missing fundamental: one instrument's partials need not
  // include its first partial. Do not force a chord from the harmonics themselves.
  for(let divisor=1;divisor<=6;divisor++){
    const f=low.f/divisor;if(f<30||f>800)continue;let energy=0,matched=0;
    for(const p of strong){const h=Math.round(p.f/f);if(h>=1&&h<=32&&Math.abs(p.f-f*h)<=Math.max(binWidth*.37,p.f*.0023)){energy+=p.amp*p.amp;matched++;}}
    if(matched>=3&&energy/total>.93)return true;
  }return false;
}
function matchTemplates(pcs,bass){
  const matches=[];for(let root=0;root<12;root++)for(const template of TEMPLATES){
    const shape=template.intervals.map(i=>mod(i+root)).sort((a,b)=>a-b);if(!equal(shape,pcs))continue;
    const name=NAMES[root]+template.suffix+(bass===root||bass===null?'':'/'+NAMES[bass]);matches.push({root,name,quality:template.quality,rooted:bass===root});
  }
  matches.sort((a,b)=>Number(b.rooted)-Number(a.rooted)||a.root-b.root||a.name.localeCompare(b.name));return matches;
}
const levelLabel=confidence=>confidence>=.83?'high':confidence>=.68?'moderate':'low';
/** Estimate one current, isolated chord from actual PCM. No note timing is produced. */
export function estimateChord(samples,sampleRate){
  if(!Number.isFinite(sampleRate)||sampleRate<8000||sampleRate>192000)throw new RangeError('Unsupported analysis sample rate.');
  // Accept one typed PCM channel or a list of independent typed PCM channels.
  const channels=Array.isArray(samples)&&samples.length&&typeof samples[0]!=='number'?samples:[samples];
  if(channels.length<1||channels.length>2||channels.some(c=>!c||typeof c.length!=='number'||c.length===0))throw new TypeError('Provide mono or stereo PCM samples.');
  const available=Math.min(...channels.map(c=>c.length)),n=Math.min(MAX_FFT,2**Math.floor(Math.log2(available)),2**Math.floor(Math.log2(sampleRate*.85)));
  if(n<MIN_FFT||n/sampleRate<.17)return newResult({status:'uncertain',detail:'Need a longer audio window for a chord estimate.'});
  const binWidth=sampleRate/n,maxBin=Math.min(n/2-2,Math.ceil(5500/binWidth)+1),minBin=Math.max(2,Math.floor(35/binWidth));
  if(maxBin<=minBin+3)return newResult({detail:'The audio window does not resolve enough pitched frequencies.'});
  const {power,rms}=channelSpectrum(channels,n,maxBin);if(rms<.0012)return newResult({status:'silence',detail:'Listening, but no audible pitched signal.',rms});
  const mag=Float64Array.from(power,Math.sqrt),noise=[];let maximum=0,total=0;
  for(let k=minBin;k<maxBin;k++){maximum=Math.max(maximum,mag[k]);total+=power[k];if(k%2===0)noise.push(mag[k]);}
  const floor=median(noise),threshold=Math.max(maximum*.022,floor*5.5,1e-8),peaks=[];
  for(let k=minBin;k<maxBin;k++)if(mag[k]>=threshold&&mag[k]>mag[k-1]&&mag[k]>=mag[k+1])peaks.push(interpolatePeak(mag,k,binWidth));
  // Fraction of spectral power concentrated around resolved local spectral peaks.
  const used=new Uint8Array(maxBin+1);for(const p of peaks)for(let k=Math.max(minBin,p.bin-2);k<=Math.min(maxBin-1,p.bin+2);k++)used[k]=1;
  let tonalPower=0;for(let k=minBin;k<maxBin;k++)if(used[k])tonalPower+=power[k];const tonalness=total>0?tonalPower/total:0;
  if(!peaks.length||tonalness<.46)return newResult({status:'no-chord',detail:'No clear pitched signal. Noise or a transient is not a chord.',rms});
  const fundamentalFloor=Math.max(maximum*.045,floor*6.5),independent=[];
  for(const p of peaks){
    if(p.amp<fundamentalFloor||p.midi<MIN_MIDI||p.midi>MAX_MIDI||Math.abs(p.cents)>38)continue;
    if(independent.some(lower=>harmonic(lower,p,binWidth)))continue;
    independent.push(p);
  }
  if(!independent.length)return newResult({status:'uncertain',detail:'Pitched energy detected, but the fundamentals are unclear.',rms});
  const highest=independent.reduce((m,p)=>Math.max(m,p.amp),0),prominent=independent.filter(p=>p.amp>=highest*.11);
  const weights=new Float64Array(12);for(const p of prominent)weights[mod(p.midi)]=Math.max(weights[mod(p.midi)],p.amp);
  const pcs=Array.from({length:12},(_,i)=>i).filter(i=>weights[i]>0),notes=[...new Set(prominent.map(p=>p.midi))].sort((a,b)=>a-b),bassMidi=notes[0]??null,bass=bassMidi===null?null:mod(bassMidi);
  const evidence={pitchClasses:pcs,notes,bass,bassMidi,rms};
  if(pcs.length<3)return newResult({...evidence,status:'no-chord',detail:pcs.length===1?'One independent pitch class; harmonics and octaves do not make a chord.':'Two independent pitch classes (an interval or power chord), not enough to determine a chord quality.'});
  if(singleHarmonicFamily(peaks,binWidth))return newResult({...evidence,status:'uncertain',detail:'These frequencies could be partials of one harmonic source. No chord is asserted.'});
  if(pcs.length>4)return newResult({...evidence,status:'uncertain',detail:'Several simultaneous pitched sounds; the chord is unclear.'});
  const matches=matchTemplates(pcs,bass);
  if(!matches.length)return newResult({...evidence,status:'uncertain',detail:'Prominent pitches do not fit a clear supported chord.'});
  const primary=matches[0],mean=pcs.reduce((s,p)=>s+weights[p],0)/pcs.length,min=Math.min(...pcs.map(p=>weights[p])),balance=min/mean;
  const quality=clamp(.43+.37*tonalness+.20*Math.min(1,balance),0,.96),alternatives=matches.slice(1).map(m=>m.name);
  const found={...evidence,name:primary.name,root:primary.root,quality:primary.quality,alternatives};
  if(alternatives.length)return newResult({...found,status:'uncertain',confidence:Math.min(.67,quality),confidenceLabel:'low',detail:'Several chord names fit these detected pitches. The displayed candidate uses the measured bass where possible.'});
  if(quality<.69)return newResult({...found,status:'uncertain',confidence:quality,confidenceLabel:'low',detail:'Possible chord, but the pitch evidence is not strong enough.'});
  return newResult({...found,status:'chord',confidence:quality,confidenceLabel:levelLabel(quality),detail:'Estimated from simultaneous prominent pitches. Best on an isolated pitched instrument.'});
}

/** A changing or silent input clears the previous result; no frozen stale chord. */
export class ChordStabilizer {
  constructor(required=2){if(!Number.isInteger(required)||required<2||required>5)throw new RangeError('Use two to five agreeing observations.');this.required=required;this.reset();}
  reset(){this._key=null;this._count=0;this._minimum=1;}
  push(result){
    if(result?.status!=='chord'||!result.name){this.reset();return {...result,stable:false};}
    if(result.name===this._key){this._count++;this._minimum=Math.min(this._minimum,result.confidence);}else{this._key=result.name;this._count=1;this._minimum=result.confidence;}
    if(this._count<this.required)return {...result,status:'uncertain',stable:false,confidenceLabel:'low',detail:'Possible chord; waiting for a second agreeing audio window.'};
    const confidence=Math.min(result.confidence,this._minimum);return {...result,stable:true,confidence,confidenceLabel:levelLabel(confidence)};
  }
}

const disconnect=(a,b)=>{try{if(b)a?.disconnect(b);else a?.disconnect();}catch{}};
const stopStream=stream=>{for(const t of stream?.getTracks?.()||[])try{t.stop();}catch{}};
function micError(error){if(['NotAllowedError','PermissionDeniedError'].includes(error?.name))return new Error('Microphone permission was denied. Allow it in your browser settings to listen.');if(error?.name==='NotFoundError')return new Error('No microphone was found.');if(error?.name==='NotReadableError')return new Error('The microphone is busy or unavailable.');return new Error(error?.message||'The microphone could not be opened.');}
const ALLOWED=['mic','A','B','mix'];
/** Connect a non-recording analysis branch to the real engine. Explicit start only. */
export class ChordListener {
  constructor(engine,options={}){
    if(!engine||typeof engine.ready!=='function')throw new TypeError('A WindowMix audio engine is required.');
    this.engine=engine;this._onResult=typeof options.onResult==='function'?options.onResult:()=>{};this._media=options.mediaDevices;
    this._fft=options.fftSize??MAX_FFT;if(![8192,16384,32768].includes(this._fft))throw new RangeError('Unsupported listener FFT size.');
    this._pollMs=options.pollMs??260;if(!Number.isFinite(this._pollMs)||this._pollMs<120||this._pollMs>2000)throw new RangeError('Unsupported listener refresh interval.');
    this._run=null;this._generation=0;this._stabilizer=new ChordStabilizer();this._result={...newResult({status:'stopped',detail:'Tap Listen to estimate a current chord.'}),source:null};
  }
  get active(){return !!this._run?.started;}
  get starting(){return !!this._run&&!this._run.started;}
  get source(){return this._run?.kind??null;}
  get result(){return this._result;}
  _publish(result,source){this._result={...result,source};try{this._onResult(this._result);}catch{}return this._result;}
  async start(source='mic'){
    if(!ALLOWED.includes(source))throw new RangeError('Choose microphone, Deck A, Deck B or Mix.');
    if(this._run)this.stop();
    if(source==='mic'&&this.engine.hasRecording&&this.engine.recordSource==='mic'){
      const error=new Error('Stop microphone recording before starting microphone listening.');this._publish(newResult({status:'error',detail:error.message}),source);throw error;
    }
    if((source==='A'||source==='B')&&!this.engine.decks?.[source]?.buffer){const error=new Error(`Load audio on Deck ${source} first.`);this._publish(newResult({status:'error',detail:error.message}),source);throw error;}
    const run={kind:source,id:++this._generation,started:false,stream:null,source:null,stereo:null,splitter:null,analysers:[],samples:[],silent:null,tracks:[],timer:null,lastTime:null,startedAt:null,fftSize:0,fingerprint:null,visibility:null,hide:null};this._run=run;this._stabilizer.reset();
    this._publish(newResult({status:'listening',detail:source==='mic'?'Waiting for microphone permission…':'Connecting to local audio…'}),source);
    // Register the lifecycle guard before awaiting permission; a delayed grant in a
    // backgrounded tab must not silently activate the microphone afterward.
    run.visibility=()=>{if(globalThis.document?.hidden&&this._run===run)this.stop();};run.hide=()=>{if(this._run===run)this.stop();};
    globalThis.document?.addEventListener?.('visibilitychange',run.visibility);globalThis.addEventListener?.('pagehide',run.hide);
    try{
      await this.engine.ready();if(this._run!==run||globalThis.document?.hidden)throw new Error('Listening was cancelled.');const ctx=this.engine.ctx;
      if(!ctx||ctx.state!=='running')throw new Error('Enable local audio before listening.');
      if(!Number.isFinite(ctx.sampleRate)||ctx.sampleRate<16000||ctx.sampleRate>96000)throw new Error('This audio sample rate is outside the live chord listener range.');
      run.fftSize=Math.min(this._fft,2**Math.floor(Math.log2(ctx.sampleRate*.85)));
      if(run.fftSize<MIN_FFT||run.fftSize/ctx.sampleRate<.17)throw new Error('This audio format cannot provide a reliable analysis window.');
      if(source==='mic'){
        const devices=this._media??globalThis.navigator?.mediaDevices;if(!devices?.getUserMedia)throw new Error('Microphone listening requires HTTPS and browser microphone support.');let stream;
        try{stream=await devices.getUserMedia({audio:{echoCancellation:false,noiseSuppression:false,autoGainControl:false,channelCount:{ideal:2}},video:false});}catch(error){throw micError(error);}
        if(this._run!==run||globalThis.document?.hidden){stopStream(stream);throw new Error('Listening was cancelled.');}
        if(this.engine.hasRecording&&this.engine.recordSource==='mic'){stopStream(stream);throw new Error('Stop microphone recording before starting microphone listening.');}
        run.stream=stream;const tracks=stream.getAudioTracks?.()||stream.getTracks?.()||[];if(!tracks.length)throw new Error('No microphone audio track available.');
        run.source=ctx.createMediaStreamSource(stream);
        for(const track of tracks){const ended=()=>{if(this._run===run){this.stop();this._publish(newResult({status:'error',detail:'Microphone disconnected.'}),source);}};track.addEventListener?.('ended',ended);run.tracks.push([track,ended]);}
      }else{
        run.source=this.engine.analysisSource?.(source);if(!run.source)throw new Error('That local audio analysis route is unavailable.');
      }
      run.silent=ctx.createGain();run.silent.gain.value=0;run.silent.connect(ctx.destination);
      // Explicitly split speaker-mixed stereo. An anti-phase chord must not vanish
      // merely because both channels were summed before the FFT.
      if(typeof ctx.createChannelSplitter==='function'){
        run.stereo=ctx.createGain();run.stereo.channelCount=2;run.stereo.channelCountMode='explicit';run.source.connect(run.stereo);run.splitter=ctx.createChannelSplitter(2);run.stereo.connect(run.splitter);
        for(let i=0;i<2;i++){const a=ctx.createAnalyser();a.fftSize=run.fftSize;run.splitter.connect(a,i);a.connect(run.silent);run.analysers.push(a);run.samples.push(new Float32Array(run.fftSize));}
      }else{throw new Error('Independent stereo listening is not available in this browser.');}
      run.started=true;run.startedAt=ctx.currentTime;run.fingerprint=source==='mic'?null:this.engine.analysisFingerprint?.(source)||null;this._publish(newResult({status:'listening',detail:'Listening to the current local signal…'}),source);
      run.timer=globalThis.setInterval(()=>{if(this._run===run)this.sampleNow();},this._pollMs);run.timer?.unref?.();return true;
    }catch(error){
      this._cleanup(run);if(this._run===run){this._run=null;this._stabilizer.reset();this._publish(newResult({status:'error',detail:error?.message||'Could not listen to this source.'}),source);}throw error;
    }
  }
  sampleNow(){
    const run=this._run;if(!run?.started)return this._result;const source=run.kind,ctx=this.engine.ctx;
    if(!ctx||ctx.state!=='running'){this.stop();return this._publish(newResult({status:'error',detail:'Audio was interrupted. Tap Listen again to reconnect.'}),source);}
    if(source==='mic'&&this.engine.hasRecording&&this.engine.recordSource==='mic'){this.stop();return this._publish(newResult({status:'error',detail:'Microphone recording started. Microphone listening was stopped.'}),source);}
    if(source!=='mic'&&typeof this.engine.analysisFingerprint==='function'){
      const fingerprint=this.engine.analysisFingerprint(source),old=run.fingerprint;
      if(!old||old.length!==fingerprint.length||fingerprint.some((v,i)=>!Object.is(v,old[i]))){
        run.fingerprint=fingerprint;run.startedAt=ctx.currentTime;run.lastTime=null;this._stabilizer.reset();
      }
    }
    if(((source==='A'||source==='B')&&!this.engine.decks?.[source]?.playing)||(source==='mix'&&!this.engine.decks?.A?.playing&&!this.engine.decks?.B?.playing)){
      this._stabilizer.reset();run.startedAt=ctx.currentTime;run.lastTime=null;return this._publish(newResult({status:'silence',detail:'The selected local deck or mix is not playing.'}),source);
    }
    if(run.lastTime!==null&&ctx.currentTime<=run.lastTime)return this._result;run.lastTime=ctx.currentTime;
    if(ctx.currentTime-run.startedAt+1e-8<run.fftSize/ctx.sampleRate)return this._publish(newResult({status:'listening',detail:'Waiting for a full fresh audio window…'}),source);
    try{
      for(let i=0;i<run.analysers.length;i++){
        const a=run.analysers[i],samples=run.samples[i];if(typeof a.getFloatTimeDomainData==='function')a.getFloatTimeDomainData(samples);else if(typeof a.getByteTimeDomainData==='function'){const bytes=new Uint8Array(samples.length);a.getByteTimeDomainData(bytes);for(let j=0;j<bytes.length;j++)samples[j]=(bytes[j]-128)/128;}else throw new Error('This browser cannot read local audio analysis samples.');
      }
      return this._publish(this._stabilizer.push(estimateChord(run.samples,ctx.sampleRate)),source);
    }catch(error){this.stop();return this._publish(newResult({status:'error',detail:error?.message||'Local analysis failed.'}),source);}
  }
  _cleanup(run){
    if(!run)return;globalThis.clearInterval(run.timer);run.timer=null;
    globalThis.document?.removeEventListener?.('visibilitychange',run.visibility);globalThis.removeEventListener?.('pagehide',run.hide);
    if(run.stereo)disconnect(run.source,run.stereo);disconnect(run.stereo);disconnect(run.splitter);for(const a of run.analysers)disconnect(a);disconnect(run.silent);
    if(run.stream)disconnect(run.source);for(const [track,ended] of run.tracks)track.removeEventListener?.('ended',ended);stopStream(run.stream);
    run.stream=null;run.source=null;run.analysers=[];run.samples=[];run.started=false;run.tracks=[];
  }
  stop(){const run=this._run;this._run=null;this._generation++;this._cleanup(run);this._stabilizer.reset();return this._publish(newResult({status:'stopped',detail:'Listening stopped. No audio retained.'}),null);}
}
