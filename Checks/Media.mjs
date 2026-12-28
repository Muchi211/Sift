// Offline verification using the pinned upstream files. No real video,
// external pages, speakers, microphone or captured audio are involved.
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../Core/', import.meta.url));
const script = name => fs.readFileSync(path.join(root, name), 'utf8');
const expected = JSON.parse(script('NoMusic.files.json'));
const packagePath = process.argv[2];
function upstream(name) {
  const bytes = fs.readFileSync(path.join(packagePath, name));
  assert.equal(createHash('sha256').update(bytes).digest('hex').toUpperCase(), expected[name]);
  return bytes;
}

function events() {
  const hooks = new Map();
  return {
    addEventListener(name, fn) { if (!hooks.has(name)) hooks.set(name,new Set()); hooks.get(name).add(fn); },
    removeEventListener(name, fn) { hooks.get(name)?.delete(fn); },
    emit(name) { for (const fn of hooks.get(name)??[]) fn(); },
    active() { return [...hooks.values()].reduce((count, callbacks) => count+callbacks.size, 0); }
  };
}
function youtube(host) {
  let ad = false, visible = false, clicks = 0, timer, queued, queries = 0, layouts = 0, removed = false;
  let movie = { muted: false };
  const skip = { getAttribute: () => null, getClientRects() { layouts++; return visible ? [1] : []; }, click() { clicks++; } };
  const root = {}, parentNode = {parentNode:root};
  const player = { isConnected:true, parentNode, classList: {contains: token => ad && token === 'ad-showing'},
    querySelector: selector => selector.includes('button') ? skip : movie };
  let current = player;
  const style = { remove(){removed=true;} };
  const watchers = [];
  const env = {
    location: { hostname: host }, window: events(),
    document: { ...events(), createElement: () => style, head: { appendChild(){} }, documentElement: root,
      querySelector: () => {queries++; return current;} },
    getComputedStyle: () => ({opacity: '1', visibility: 'visible', pointerEvents: 'auto', display: 'block'}),
    MutationObserver: class {
      constructor(callback) { this.targets=new Map(); this.callback=callback; watchers.push(this); }
      observe(target,options) { this.targets.set(target,options); }
      disconnect() { this.targets.clear(); }
    },
    performance,
    setInterval(fn,ms) { assert.equal(ms,450); assert.ok(!timer); timer=fn; return 1; },
    clearInterval() { timer=null; },
    setTimeout(fn) { assert.ok(!queued); queued=fn; return 2; },
    clearTimeout() { queued=null; }
  };
  vm.runInNewContext(script('YouTube.js'), env);
  if (!watchers.length) { assert.equal(host,'youtube.com.example.org'); assert.equal(queries,0); return; }
  assert.ok(style.textContent.includes('ytd-ad-slot-renderer'));
  vm.runInNewContext(script('YouTube.js'),env);
  assert.equal(watchers.length,2);
  const [classes,tree]=watchers;
  assert.equal(classes.targets.get(player).attributeFilter.join(','),'class');
  assert.ok(!tree.targets.get(root).subtree && !tree.targets.get(root).attributes);
  const baseline=queries;
  for (let i=0;i<1000;i++) { tree.callback(); classes.callback(); }
  assert.equal(queries,baseline); assert.ok(!timer && !queued);
  assert.equal(movie.muted, false);
  ad = true; classes.callback(); assert.equal(movie.muted,true); assert.equal(clicks,0);
  visible = true; skip.disabled = true; timer(); assert.equal(clicks,0);
  skip.disabled = false; timer(); const before=layouts; timer(); assert.equal(clicks,1); assert.equal(layouts,before);
  const oldMovie=movie;
  visible=false; movie={muted:false}; timer(); assert.equal(oldMovie.muted,false); assert.equal(movie.muted,true);
  ad = false; classes.callback(); assert.equal(movie.muted,false); assert.ok(!timer);
  movie.muted = true; ad = true; classes.callback(); ad = false; classes.callback(); assert.equal(movie.muted,true);
  movie.muted = false; ad = true; classes.callback();
  current=null; player.isConnected=false; tree.callback();
  assert.ok(!timer && !movie.muted);
  const start=queries;
  for (let i=0;i<1000;i++) tree.callback();
  assert.equal(queries,start); assert.ok(queued);
  current={...player,isConnected:true}; queued();
  assert.ok(timer && movie.muted && classes.targets.has(current));
  env.window.emit('pagehide'); assert.ok(!timer && !movie.muted && !tree.targets.size);
  env.window.emit('pageshow'); assert.ok(timer && movie.muted);
  env.window[Symbol.for('sift.youtube.ads.v2')].stop();
  assert.ok(!timer && !queued && !movie.muted && removed && !tree.targets.size && !classes.targets.size);
  assert.equal(env.window.active()+env.document.active(),0);
  console.log('PASS idle query budget, active ad skip, mute restore, SPA replacement and cleanup on',host);
}
for (const host of ['www.youtube.com','m.youtube.com','www.youtube-nocookie.com','youtube.com.example.org']) youtube(host);
console.log('PASS no player action outside YouTube');

{
  let sheet, init, activeObserver;
  const newHead = () => ({appendChild(style){sheet=style;style.parentNode=this;}});
  const document = {documentElement:null,
    head:newHead(),
    createElement:localName=>({localName,remove(){sheet=undefined;this.parentNode=null;}})};
  const apply = (mode,detected=0,radius=26,protocol='https:') => vm.runInNewContext(script('MediaMask.js')
    .replace('__SIFT_COVER__',String(mode))
    .replace('__SIFT_DETECTED__',String(detected))
    .replace('__SIFT_RADIUS__',String(radius)),{
    document,location:{protocol},MutationObserver:class {
      constructor(fn){init=fn;}
      observe(target,options){assert.ok(!options.subtree); activeObserver=this;}
      disconnect(){if (activeObserver===this) activeObserver=null;}
    }
  });
  apply(1); assert.equal(sheet,undefined); document.documentElement={};init();
  assert.ok(activeObserver && sheet.textContent.includes('filter:blur(26px)'));
  apply(2,0,26,'http:');assert.ok(sheet.textContent.includes('opacity:0')&&sheet.textContent.includes('video'));
  apply(0,1,48);
  assert.match(sheet.textContent,/img\.hb-blur,video\.hb-blur\{[^}]*blur\(48px\)/);
  assert.doesNotMatch(sheet.textContent,/canvas|background-image|hb-blur-temp/);
  apply(0,2);
  assert.match(sheet.textContent,/img\.hb-blur,video\.hb-blur\{[^}]*brightness\(0\)[^}]*background:#000/);
  assert.match(sheet.textContent,/img\.hb-blur-temp,video\.hb-blur-temp/);
  assert.doesNotMatch(sheet.textContent,/img,video|blur\(\d+px\)/);
  const originalStyle = sheet;
  sheet.remove(); init();
  assert.equal(sheet, originalStyle);
  document.head=newHead(); init();
  assert.equal(sheet.parentNode,document.head);
  apply(1,2,12);
  assert.match(sheet.textContent,/img,video,canvas[^}]*blur\(12px\)/);
  assert.match(sheet.textContent,/img\.hb-blur,video\.hb-blur\{[^}]*brightness\(0\)/);
  apply(2,2);
  assert.match(sheet.textContent,/opacity:0/);assert.doesNotMatch(sheet.textContent,/opacity:1/);
  apply(3,1);
  assert.match(sheet.textContent,/img,video,canvas[^}]*brightness\(0\)/);
  assert.doesNotMatch(sheet.textContent,/blur\(\d+px\)/);
  apply(0);assert.equal(sheet,undefined);assert.equal(activeObserver,null);
  for (const protocol of ['chrome-extension:', 'file:', 'about:', 'data:']) {
    apply(3,2,26,protocol);assert.equal(sheet,undefined);
  }
  console.log('PASS media cover timing, blur strength, detector markers, SPA restoration, blanket precedence, cleanup and non-web exclusion');
}

{
  const site = {}, extra = {};
  const document = { adoptedStyleSheets:[site] };
  class CSSStyleSheet { replaceSync(s) { this.css = s; } }
  function apply(mode, detected) {
    vm.runInNewContext(script('MediaMask.js').replace('__SIFT_COVER__',String(mode))
      .replace('__SIFT_DETECTED__',String(detected)).replace('__SIFT_RADIUS__','26'),
      {CSSStyleSheet,document,location:{protocol:'https:'}});
  }
  apply(0,2);
  assert.equal(document.adoptedStyleSheets[0],site);
  assert.match(document.adoptedStyleSheets[1].css,/hb-blur-temp.*brightness\(0\)/);
  document.adoptedStyleSheets.push(extra);
  apply(1,0);
  assert.equal(document.adoptedStyleSheets.length,3);
  assert.equal(document.adoptedStyleSheets[1],extra);
  assert.match(document.adoptedStyleSheets[2].css,/blur\(26px\)/);
  apply(0,0);
  assert.equal(document.adoptedStyleSheets.length,2);
  assert.equal(document.adoptedStyleSheets[0],site);
  assert.equal(document.adoptedStyleSheets[1],extra);
  console.log('PASS document styles persist across page changes, and disabling the cover preserves site styles');
}

if (!packagePath) {
  console.log('Provide a local copy of the pinned NoMusic directory for the audio tests.');
  process.exit(0);
}
const classes = {};
const notifications = [];
const env = vm.createContext({
  sampleRate: 48000, WebAssembly, console,
  AudioWorkletProcessor: class {constructor(){this.port = {postMessage(m) {notifications.push(m.type);}};}},
  registerProcessor(name, processor){ classes[name] = processor; }
});
vm.runInContext(script('Enhance.js'), env);
const post = upstream('rnnoise-worklet.js').toString();
vm.runInContext(post,env);
const denoiser = upstream('assets/rnnoise.wasm');
for (const name of ['s','t']) {
  const model = upstream('assets/fastenhancer_'+name+'.wasm');
  const fe = new classes['sift-enhance']({processorOptions:{wasmBytes:model}});
  const rn = new classes['rnnoise-processor']({processorOptions:{wasmBytes:denoiser}});
  assert.ok(rn.ready && fe.hop === 512);
  const input=new Float32Array(128), mid=new Float32Array(128), out=new Float32Array(128);
  let a=0, b=0, seed=991, peak=0;
  const before=performance.now();
  for (let frame=0;frame<1125;frame++){
    for(let i=0;i<128;i++){
      seed=(Math.imul(seed,1664525)+1013904223)>>>0;
      input[i]=frame<50?0:(seed/4294967296-0.5)*0.24;
    }
    assert.ok(fe.process([[input]],[[mid]]));
    assert.ok(rn.process([[mid]],[[out]]));
    for (let i=0;i<128;i++) {
      assert.ok(Number.isFinite(out[i])&&Number.isFinite(mid[i]));
      if (frame<50) assert.ok(Math.abs(out[i])<0.001);
      peak=Math.max(peak,Math.abs(mid[i]));
      a+=input[i]**2; b+=out[i]**2;
    }
  }
  assert.ok(peak>0 && a>0 && b<a*0.50);
  assert.ok(notifications.includes('FLOWING'));
  fe.port.onmessage({data:{type:'STOP'}});
  assert.equal(fe.process([[input]],[[mid]]),false);
  console.log('PASS real FastEnhancer '+name+' and RNNoise, 144000 samples, finite output, synthetic noise reduced, '+Math.round(performance.now()-before)+' ms');
}
const assets = {model:upstream('assets/fastenhancer_t.wasm').toString('base64'),noise:denoiser.toString('base64'),post,pre:script('Enhance.js')};
const run = script('Player.js').replace('__NO_MUSIC_INPUTS__',JSON.stringify(assets));
const links=new Set();
let sources=0;
class Node {
  constructor() { this.port={postMessage(){}}; }
  connect(n) { this.to=n;return n; }
  disconnect() { this.to=null; }
}
const fakeSource=new Node(), output=new Node();
const media={...events(),currentSrc:'blob:https://www.youtube.com/123',readyState:3,paused:false,clientWidth:600,isConnected:true};
const doc={...events(),querySelectorAll:()=>[media],baseURI:'https://www.youtube.com/watch'};
const frame={document:doc,location:{origin:'https://www.youtube.com'},URL,Blob,atob,clearTimeout,setTimeout,Symbol};
frame.window=frame;
frame.isSecureContext=true;
frame.AudioContext=class {
  constructor() {this.destination=output;this.state='running';this.audioWorklet={async addModule(blob){assert.ok(blob.startsWith('blob:'));}};}
  createMediaElementSource() {sources++;return fakeSource;}
};
frame.AudioWorkletNode=class extends Node {
  constructor(ctx,id,options) {
    super();
    assert.equal(Buffer.from(options.processorOptions.wasmBytes).toString('base64'),
      id==='sift-enhance'?assets.model:assets.noise);
    links.add(this);
    queueMicrotask(()=>this.port.onmessage?.({data:{type:'PROCESSOR_READY'}}));
  }
};
const context=vm.createContext(frame);
const execute=()=>vm.runInContext(run,context);
const state=()=>vm.runInContext("window[Symbol.for('sift.NoMusic.v2')]",context);
const tick=()=>new Promise(resolve=>setTimeout(resolve,15));
media.mediaKeys={}; assert.equal(execute(),'protected');
media.mediaKeys=null;media.currentSrc='https://unrelated.invalid/media'; assert.equal(execute(),'cross-origin');
media.currentSrc='blob:https://www.youtube.com/123'; assert.equal(execute(),'starting');
await tick();assert.equal(state().status,'waiting');assert.equal(fakeSource.to.to.to,output);
fakeSource.to.port.onmessage({data:{type:'FLOWING'}});assert.equal(state().status,'on');
const first=fakeSource.to, second=first.to;
media.paused=true;media.emit('pause');
assert.ok(!fakeSource.to&&!first.to&&!second.to);
media.paused=false;media.emit('play');media.emit('play');
assert.ok(fakeSource.to===first&&first.to===second&&second.to===output);
assert.equal(links.size,2);
media.ended=true;media.emit('ended');assert.ok(!fakeSource.to&&!first.to&&!second.to);
state().stop();assert.equal(fakeSource.to,output);assert.equal(media.active()+doc.active(),0);
vm.runInContext('Uint8Array.fromBase64=undefined',context);
media.ended=false;media.paused=true;
execute();await tick();assert.equal(sources,1);assert.equal(state().status,'waiting');assert.ok(!fakeSource.to);
media.paused=false;media.emit('play');assert.equal(fakeSource.to.to.to,output);
fakeSource.to.onprocessorerror();assert.equal(fakeSource.to,output);assert.equal(state().status,'error');
assert.equal(media.active()+doc.active(),0);
console.log('PASS player guards, WASM decoding, pause/resume, late start, cleanup, bypass and processor error recovery');
