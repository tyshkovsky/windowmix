import {defaults,gains} from "./mixer.mjs";
let queue=Promise.resolve();
const offscreenUrl=chrome.runtime.getURL("offscreen.html");
async function exists() {
  return (await chrome.runtime.getContexts({contextTypes:["OFFSCREEN_DOCUMENT"],documentUrls:[offscreenUrl]})).length>0;
}
async function ensureAudio() {
  if(!await exists()) await chrome.offscreen.createDocument({
    url:"offscreen.html",reasons:["USER_MEDIA"],
    justification:"Route user-selected tab audio through crossfader gain controls."
  });
}
function emptyState() {
  const controls=defaults(); return {controls,decks:{A:null,B:null},output:"idle",error:"",gains:gains(controls)};
}
async function audio(command) {
  const reply=await chrome.runtime.sendMessage({target:"audio",...command});
  if(!reply?.ok) throw new Error(reply?.error || "The audio engine did not respond. Reload the extension.");
  return reply.state;
}
async function updateBadge(state) {
  const count=Object.values(state.decks).filter(Boolean).length;
  await chrome.action.setBadgeText({text:count ? String(count) : ""});
  await chrome.action.setBadgeBackgroundColor({color:"#167D74"});
}
async function handle(message) {
  if(message.type==="state") return await exists() ? audio({type:"state"}) : emptyState();
  if(message.type==="assign") {
    if(!["A","B"].includes(message.deck)) throw new Error("Invalid deck.");
    const tab=await chrome.tabs.get(message.tabId);
    if(!tab.active || !/^https?:\/\//i.test(tab.url||""))
      throw new Error("Open a music website tab, click the extension icon there, then assign it.");
    await ensureAudio();
    const state=await audio({type:"state"});
    const other=message.deck==="A"?"B":"A";
    if(state.decks[other]?.tabId===tab.id) throw new Error("This tab is already assigned to the other deck.");
    if(state.decks[message.deck]?.tabId===tab.id) return state;
    const streamId=await chrome.tabCapture.getMediaStreamId({targetTabId:tab.id});
    return audio({type:"start",deck:message.deck,info:{tabId:tab.id,title:tab.title},streamId});
  }
  if(message.type==="stop") {
    if(!await exists()) return emptyState();
    const state=await audio({type:"stop"});
    await chrome.offscreen.closeDocument();
    return emptyState();
  }
  if(message.type==="set" || message.type==="release") {
    await ensureAudio();
    return audio(message.type==="set" ? {type:"set",patch:message.patch} : {type:"release",deck:message.deck});
  }
  throw new Error("Unknown mixer command.");
}
chrome.runtime.onMessage.addListener((message,sender,respond)=>{
  if(sender.id!==chrome.runtime.id || sender.url!==chrome.runtime.getURL("popup.html") || message?.target!=="worker") return;
  const job=queue.then(()=>handle(message));
  queue=job.catch(()=>{});
  job.then(state=>{
    respond({ok:true,state});
    if(["assign","release","stop"].includes(message.type)) void updateBadge(state).catch(()=>{});
  },
    error=>respond({ok:false,error:error.message}));
  return true;
});
chrome.tabs.onRemoved.addListener(tabId=>{
  const job=queue.then(async()=>{if(await exists()) await updateBadge(await audio({type:"tabClosed",tabId}));});
  queue=job.catch(()=>{});
});
