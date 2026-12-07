import {createControlUpdates} from "./control-updates.mjs";

const $=id=>document.getElementById(id);
let tabId=null, busy=false, state=null, refreshing=false, actionRevision=0;
const numeric=["position","master","levelA","levelB"], switches=["muteA","muteB","linear"];
function status(text,error=false) { $("status").textContent=text; $("status").classList.toggle("error",error); }
async function call(type,extra={}) {
  const reply=await chrome.runtime.sendMessage({target:"worker",type,...extra});
  if(!reply?.ok) throw new Error(reply?.error||"Audio engine unavailable. Reopen the extension.");
  return reply.state;
}
async function audioRequest(type, extra, fallback) {
  // The audio document already exists while tabs are assigned. Send gain
  // updates straight there, and use the worker only if it must open the engine.
  const reply=await chrome.runtime.sendMessage({target:"audio",type,...extra}).catch(()=>undefined);
  if(!reply) return fallback();
  if(!reply.ok) throw new Error(reply.error||"The audio engine did not accept the change.");
  return reply.state;
}
const controls=createControlUpdates(
  patch=>audioRequest("set-live",{patch},()=>call("set",{patch})),
  error=>status(error.message,true)
);
function render(next, revision=controls.revision) {
  state=next;
  // A read started before the user's latest input can still return afterward.
  // Leave the live controls alone until the input has reached the mixer.
  if(revision===controls.revision && !controls.active) {
    for(const key of numeric) if(document.activeElement!==$(key)) $(key).value=next.controls[key];
    for(const key of switches) $(key).checked=next.controls[key];
  }
  for(const key of ["A","B"]) {
    $("title"+key).textContent=next.decks[key]?.title||"No tab assigned";
    $("release"+key).disabled=busy||!next.decks[key];
    $("assign"+key).disabled=busy||tabId===null;
  }
  labels();
  if(next.error) status(next.error,true);
}
function labels() { $("outA").value=Math.round($("levelA").value*100)+"%"; $("outB").value=Math.round($("levelB").value*100)+"%"; $("outMaster").value=Math.round($("master").value*100)+"%"; }
async function perform(type,extra={}) {
  busy=true;
  actionRevision++;
  const revision=controls.revision;
  if(state) render(state,revision);
  try {
    render(await call(type,extra),revision);
    status(type==="assign"?"Tab connected. Start both tracks, then move the crossfader.":type==="stop"?"Released. Both tabs now use normal browser audio.":"Mixer updated.");
  } catch(error) { status(error.message,true); }
  finally { busy=false; if(state) render(state,revision); }
}
async function refresh() {
  if(busy || refreshing || controls.active) return;
  refreshing=true;
  const revision=controls.revision;
  const action=actionRevision;
  try {
    const snapshot=await audioRequest("state-live",{},()=>call("state"));
    if(action===actionRevision && !busy) render(snapshot,revision);
  } catch(error) { status(error.message,true); }
  finally { refreshing=false; }
}
for(const key of numeric) $(key).addEventListener("input",()=>{labels();controls.push({[key]:Number($(key).value)});});
for(const key of switches) $(key).addEventListener("change",()=>controls.push({[key]:$(key).checked}));
for(const key of ["A","B"]) {
  $("assign"+key).addEventListener("click",()=>perform("assign",{deck:key,tabId}));
  $("release"+key).addEventListener("click",()=>perform("release",{deck:key}));
}
for(const [id,value] of [["left",0],["center",.5],["right",1]]) $(id).addEventListener("click",()=>{$("position").value=value;controls.push({position:value});});
$("stop").addEventListener("click",()=>perform("stop"));
try {
  const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  if(tab && /^https?:\/\//i.test(tab.url||"")) tabId=tab.id;
  $("current").textContent=tab?.title||"Open a music website tab";
  await refresh();
  if(tabId===null) status("Open a music website tab and click the extension icon to assign it.");
} catch(error) { status(error.message,true); }
setInterval(refresh,700);
