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
    emit(name, event={}) { for (const fn of hooks.get(name)??[]) fn(event); },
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
const post = upstream('rnnoise-worklet.js').toString();
const noise = upstream('assets/rnnoise.wasm').toString('base64');
const scripts = ['s','t'].map(id => {
  const model = upstream('assets/fastenhancer_'+id+'.wasm').toString('base64');
  const json = JSON.stringify({ model, noise, post, pre: script('Enhance.js'), lite: id === 't' });
  return new vm.Script(script('Player.js').replace('__NO_MUSIC_INPUTS__', () => json));
});

function fixture() {
  const media = () => ({localName:'video', currentSrc:'blob:https://www.youtube.com/123',
    readyState:3, paused:false, isConnected:true, parentNode:{}});
  const player = media(), players = [player], blobs = new Map(), sources = new Map();
  const options = { state:'running', rate:48000 }, observers = new Set(), processors = [];
  const document = {...events(), baseURI:'https://www.youtube.com/watch', querySelectorAll:() => players};
  const frame = {...events(), document, location:{origin:'https://www.youtube.com'},
    isSecureContext:true, WebAssembly, Blob, atob, clearTimeout, setTimeout, queueMicrotask, Symbol};
  const output = {};
  let ctx, moduleCount = 0;
  frame.window = frame;
  frame.URL = class extends URL {
    static createObjectURL(blob) { const url = 'blob:https://www.youtube.com/worklet'; blobs.set(url,blob); return url; }
    static revokeObjectURL(url) { blobs.delete(url); }
  };
  frame.MutationObserver = class {
    constructor(callback) {this.callback=callback;}
    observe() {observers.add(this);}
    disconnect() {observers.delete(this);}
  };
  class Node {
    connect(to) { assert.ok(!this.to); this.to=to; return to; }
    disconnect() { this.to=null; }
  }
  const classes = {};
  let port;
  const worklet = vm.createContext({
    sampleRate:48000, console, WebAssembly,
    AudioWorkletProcessor: class { constructor(){ this.port=port; } },
    registerProcessor(name, processor) { assert.ok(!classes[name]); classes[name]=processor; }
  });
  frame.AudioContext = class {
    constructor({sampleRate}) {
      assert.equal(sampleRate,48000);
      assert.ok(!ctx || ctx.state==='closed');
      Object.assign(this,events());
      ctx=this;
      this.sampleRate=options.rate;
      this.state=options.state;
      this.destination=output;
      this.audioWorklet = {async addModule(url) {
        const source = await blobs.get(url).text();
        if (options.moduleError) throw options.moduleError;
        assert.doesNotMatch(source,/new WebAssembly\.Module\(/);
        moduleCount++;
        vm.runInContext(source,worklet);
      }};
    }
    async close() { this.state='closed'; }
    async resume() {
      if (!options.allowResume) throw new Error('Needs a gesture');
      this.state='running';
      this.emit('statechange');
    }
    createMediaElementSource(m) {
      assert.equal(this.state,'running');
      if (options.siteOwned) throw new DOMException('Already connected','InvalidStateError');
      assert.ok(!sources.has(m));
      const node = new Node();
      sources.set(m,node);
      return node;
    }
  };
  frame.AudioWorkletNode = class extends Node {
    constructor(context,id,params) {
      super();
      assert.equal(ctx,context);
      assert.ok(params.processorOptions.wasmBytes instanceof WebAssembly.Module);
      this.port={postMessage:data=>this.processor.port.onmessage({data})};
      port={postMessage:data=>queueMicrotask(()=> {
        if (!options.holdReady || data.type !== 'PROCESSOR_READY') this.port.onmessage?.({data});
      })};
      this.processor=new classes[id](params);
      processors.push(this.processor);
    }
  };
  const context=vm.createContext(frame);
  const state=()=>vm.runInContext("window[Symbol.for('sift.NoMusic.v2')]",context);
  const inject=(lite=false)=>scripts[Number(lite)].runInContext(context);
  const emit=(name,target=player)=>document.emit(name,{type:name,target});
  const stop=()=>{
    assert.equal(state().stop(),'off');
    assert.equal(state().status,'off');
    assert.equal(document.active()+frame.active()+(ctx?.active()??0)+observers.size,0);
    for (const source of sources.values()) assert.equal(source.to,output);
  };
  const wait=async status=>{
    const limit=performance.now()+3000;
    while (performance.now()<limit && state().status!==status)
      await new Promise(resolve=>setTimeout(resolve,5));
    assert.equal(state().status,status);
    assert.equal(blobs.size,0);
  };
  return {frame,options,player,players,media,inject,state,wait,stop,emit,output,sources,
    observers,processors,context,get ctx(){return ctx;},get moduleCount(){return moduleCount;}};
}

async function exercise(f, id) {
  const route=f.sources.get(f.player);
  const fe=route.to.processor, rn=route.to.to.processor;
  assert.ok(rn.ready && fe.hop===512 && route.to.to.to===f.output);
  const input=new Float32Array(128), mid=new Float32Array(128), out=new Float32Array(128);
  let a=0,b=0,seed=991,peak=0;
  const before=performance.now();
  for (let frame=0;frame<1125;frame++) {
    for(let i=0;i<128;i++){
      seed=(Math.imul(seed,1664525)+1013904223)>>>0;
      input[i]=frame<50?0:(seed/4294967296-0.5)*0.24;
    }
    assert.ok(fe.process([[input]],[[mid]]));
    if (frame===51) {
      await Promise.resolve();
      assert.equal(fe.epoch,0);
      assert.notEqual(rn.epoch,0);
      assert.equal(f.state().status,'waiting');
    }
    assert.ok(rn.process([[mid]],[[out]]));
    for(let i=0;i<128;i++) {
      assert.ok(Number.isFinite(mid[i])&&Number.isFinite(out[i]));
      if(frame<50) assert.ok(Math.abs(out[i])<0.001);
      peak=Math.max(peak,Math.abs(mid[i]));
      a+=input[i]**2; b+=out[i]**2;
    }
    if(frame===49){ await Promise.resolve();assert.equal(f.state().status,'waiting'); }
  }
  assert.ok(peak>0 && a>0 && b<a*0.50);
  await Promise.resolve();
  assert.equal(f.state().status,'on');
  console.log('PASS actual injected FastEnhancer '+id+' and RNNoise, 144000 samples, both flowing, finite output, synthetic noise reduced, '+Math.round(performance.now()-before)+' ms');
}

{
  const f=fixture(), m=f.player;
  f.players.length=0;
  assert.equal(f.inject(),'no-player');
  f.players.push(m);
  m.paused=true;f.emit('loadedmetadata');
  assert.equal(f.state().status,'waiting');assert.ok(!f.ctx);
  m.mediaKeys={};m.paused=false;f.emit('play');
  assert.equal(f.state().status,'protected');
  m.mediaKeys=null;m.currentSrc='https://unrelated.invalid/media';f.emit('canplay');
  assert.equal(f.state().status,'cross-origin');assert.ok(!f.ctx);
  f.options.state='suspended';
  m.currentSrc='blob:https://www.youtube.com/123';f.emit('playing');
  await Promise.resolve();
  assert.equal(f.state().status,'gesture');assert.equal(f.sources.size,0);
  f.options.allowResume=true;f.frame.document.emit('pointerdown');
  await f.wait('waiting');
  assert.equal(f.state().lite,false);
  const route=f.sources.get(m), first=route.to, second=first.to;
  await exercise(f,'s');
  assert.equal(f.inject(),'on');
  assert.equal(f.processors.length,2);
  m.paused=true;f.emit('pause');
  assert.equal(f.state().status,'waiting');
  assert.ok(route.to===f.output && !first.to && !second.to);
  m.paused=false;f.emit('play');f.emit('playing');
  assert.ok(route.to===first && first.to===second && second.to===f.output);
  m.seeking=true;f.emit('seeking');assert.equal(route.to,f.output);
  m.seeking=false;f.emit('seeked');
  for(const n of [first,second]) n.port.onmessage({data:{type:'FLOWING',epoch:1}});
  assert.equal(f.state().status,'waiting');
  assert.equal(f.processors.length,2);
  assert.equal(first.processor.epoch,3);
  assert.equal(second.processor.epoch,3);
  vm.runInContext('Uint8Array.fromBase64=undefined',f.context);
  assert.equal(f.inject(true),'starting');
  assert.equal(route.to,f.output);
  assert.ok(first.processor.done && !second.processor.alive);
  await f.wait('waiting');
  assert.equal(f.state().lite,true);
  assert.equal(f.sources.size,1);assert.equal(f.moduleCount,1);
  await exercise(f,'t');
  f.frame.emit('pagehide');assert.equal(route.to,f.output);
  assert.equal(f.frame.document.active(),0);
  f.frame.emit('pageshow');await f.wait('waiting');
  const replacement=f.media();
  m.isConnected=false;f.players.push(replacement);
  for(const observer of [...f.observers]) observer.callback();
  assert.equal(route.to,f.output);
  await f.wait('waiting');
  const other=f.sources.get(replacement);
  assert.equal(other.to.to.to,f.output);
  assert.equal(f.sources.size,2);
  other.to.to.onprocessorerror();
  assert.equal(other.to,f.output);
  assert.equal(f.state().status,'error');
  await f.wait('waiting');
  assert.equal(other.to.to.to,f.output);
  f.emit('encrypted',replacement);assert.equal(other.to,f.output);
  assert.equal(f.state().status,'protected');
  replacement.ended=true;f.emit('ended',replacement);
  assert.equal(f.state().status,'no-player');
  m.isConnected=true;f.emit('play');await f.wait('waiting');
  f.stop();
  f.emit('play');f.frame.emit('pageshow');
  assert.equal(f.state().status,'off');assert.equal(route.to,f.output);
  assert.equal(f.inject(true),'starting');await f.wait('waiting');
  f.stop();
  console.log('PASS late/suspended player, cross-origin, protected, pause/seek, stale messages, live switch, SPA, retry, page lifecycle, stop and re-enable');
}

{
  const f=fixture();
  f.options.moduleError=new DOMException('Blocked','SecurityError');
  f.inject(); await f.wait('csp');assert.equal(f.sources.size,0);
  f.options.moduleError=new DOMException('Unable to load','AbortError');
  f.inject();await f.wait('module');assert.equal(f.sources.size,0);
  f.frame.document.emit('securitypolicyviolation',{blockedURI:'blob'});
  assert.equal(f.state().status,'csp');
  f.options.moduleError=null;f.options.siteOwned=true;
  f.inject();await f.wait('in-use');assert.equal(f.sources.size,0);
  f.stop();
}
{
  const f=fixture();
  f.options.rate=44100;assert.equal(f.inject(),'sample-rate');
  assert.equal(f.sources.size,0);f.stop();
}
{
  const f=fixture();
  f.frame.WebAssembly={compile:async()=>{throw new Error('Compile failure');}};
  f.inject();await f.wait('wasm');assert.equal(f.sources.size,0);f.stop();
}
{
  const f=fixture();
  assert.equal(f.inject(),'starting');assert.equal(f.inject(true),'starting');
  f.options.holdReady=true;
  const limit=performance.now()+3000;
  while (f.processors.length<2 && performance.now()<limit) await new Promise(resolve=>setTimeout(resolve,5));
  assert.equal(f.processors.length,2);
  assert.equal(f.moduleCount,1);
  assert.equal(f.sources.size,0);
  f.stop();
  await Promise.resolve();
  assert.equal(f.ctx.state,'closed');
  assert.ok(f.processors[0].done && !f.processors[1].alive);
  f.options.holdReady=false;
  assert.equal(f.inject(),'starting');f.stop();
  await new Promise(resolve=>setTimeout(resolve,30));
  assert.equal(f.sources.size,0);
  assert.equal(f.state().status,'off');
}
console.log('PASS CSP, module, sample rate, site-owned, WASM, in-flight switch and cancellation preserve native audio');
