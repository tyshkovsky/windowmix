import {TabMixer} from "./mixer.mjs";
const mixer=new TabMixer({
  createContext:()=>new AudioContext({latencyHint:"interactive"}),
  getStream:id=>navigator.mediaDevices.getUserMedia({audio:{mandatory:{chromeMediaSource:"tab",chromeMediaSourceId:id}},video:false})
});
const popupUrl=chrome.runtime.getURL("popup.html");
let queue=Promise.resolve();
chrome.runtime.onMessage.addListener((message,sender,respond)=>{
  if(sender.id!==chrome.runtime.id || message?.target!=="audio") return;
  // Fader movement must not wait for a tab to finish connecting or releasing.
  if(message.type==="set-live" || message.type==="state-live") {
    if(sender.url!==popupUrl) return;
    try {
      if(message.type==="set-live") {
        mixer.updateControls(message.patch);
        respond({ok:true});
      } else {
        respond({ok:true,state:mixer.snapshot()});
      }
    } catch(error) { respond({ok:false,error:error.message}); }
    return;
  }
  const job=queue.then(async()=>{
    switch(message.type) {
      case "state": return mixer.snapshot();
      case "start": return mixer.start(message.deck,message.info,message.streamId);
      case "set": return mixer.set(message.patch);
      case "release": return mixer.release(message.deck);
      case "stop": return mixer.stop();
      case "tabClosed":
        for(const key of ["A","B"]) if(mixer.decks[key]?.info.tabId===message.tabId) mixer.release(key);
        return mixer.snapshot();
      default: throw new Error("Unknown audio command.");
    }
  });
  queue=job.catch(()=>{});
  job.then(state=>respond({ok:true,state}),error=>respond({ok:false,error:error.message}));
  return true;
});
