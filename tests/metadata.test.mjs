import test from "node:test";
import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import vm from "node:vm";
const script=readFileSync(new URL("../src/now-playing.js",import.meta.url),"utf8");
function probe(metadata,media=[],state="none",player=null) {
 const context={navigator:{mediaSession:{metadata,playbackState:state}},location:{hostname:"music.youtube.com",protocol:"https:"},document:{baseURI:"https://music.youtube.com",querySelector:()=>player,querySelectorAll:()=>media},URL};
 return vm.runInNewContext(script,context);
}
test("media session prefers largest HTTPS artwork and returns actual track info",()=>{
 const value=probe({title:"Song",artist:"Artist",album:"Album",artwork:[{src:"https://cdn.example/small.jpg",sizes:"96x96"},{src:"https://cdn.example/large.jpg",sizes:"512x512"}]},[],"playing");
 assert.equal(value.artwork,"https://cdn.example/large.jpg");assert.equal(value.title,"Song");assert.equal(value.playing,true);
});
test("paused media does not spin even with stale session playback state",()=>{assert.equal(probe({title:"Song"},[{paused:true,ended:false,readyState:4}],"playing").playing,false);});
test("actual media playback works without session metadata",()=>{const v=probe(null,[{paused:false,ended:false,readyState:4}]);assert.equal(v.playing,true);assert.equal(v.artwork,"");});
test("unsafe schemes and credentials are ignored",()=>{
 const v=probe({artwork:[{src:"file:///secret"},{src:"https://user:pass@example.com/image"},{src:"javascript:alert(1)"}]});assert.equal(v.artwork,"");
});
test("no arbitrary page-image fallback",()=>{const v=probe(null);assert.equal(v.artwork,"");assert.equal(v.title,"");});
test("YouTube Music fallback is scoped to the current player",()=>{
 const v=probe(null,[],"paused",{querySelector:s=>s===".title"?{textContent:" Track "}:s===".byline"?{textContent:" Artist "}:{src:"https://cdn.example/current.jpg"}});
 assert.equal(v.title,"Track");assert.equal(v.artwork,"https://cdn.example/current.jpg");
});
