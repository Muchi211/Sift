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

function youtube(host) {
  let ad = false, visible = false, clicks = 0, timer;
  const movie = { muted: false };
  const skip = { getAttribute: () => null, getClientRects: () => visible ? [1] : [], click() { clicks++; } };
  const player = { classList: {contains: token => ad && token === 'ad-showing'},
    querySelector: selector => selector.includes('button') ? skip : movie };
  const style = { remove(){} };
  const env = {
    location: { hostname: host }, window: {addEventListener(){}},
    document: { createElement: () => style, head: { appendChild(){} }, documentElement: {}, querySelector: () => player },
    getComputedStyle: () => ({opacity: '1', visibility: 'visible', pointerEvents: 'auto', display: 'block'}),
    MutationObserver: class { observe(){} disconnect(){} },
    performance, setInterval: fn => {timer = fn; return 1;}, clearInterval(){}
  };
  vm.runInNewContext(script('YouTube.js'), env);
  if (!timer) { assert.equal(host,'youtube.com.example.org'); return; }
  assert.ok(style.textContent.includes('ytd-ad-slot-renderer'));
  assert.equal(movie.muted, false);
  ad = true; timer(); assert.equal(movie.muted,true); assert.equal(clicks,0);
  visible = true; skip.disabled = true; timer(); assert.equal(clicks,0);
  skip.disabled = false; timer(); timer(); assert.equal(clicks,1);
  ad = false; timer(); assert.equal(movie.muted,false);
  movie.muted = true; ad = true; timer(); ad = false; timer(); assert.equal(movie.muted,true);
  console.log('PASS ad mute, visible Skip, duplicate prevention and prior mute state on',host);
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
const media={currentSrc:'blob:https://www.youtube.com/123',readyState:3,paused:false,clientWidth:600,isConnected:true,addEventListener(){},removeEventListener(){}};
const doc={querySelectorAll:()=>[media],baseURI:'https://www.youtube.com/watch',addEventListener(){},removeEventListener(){}};
const frame={document:doc,location:{origin:'https://www.youtube.com'},URL,Blob,atob,clearTimeout,setTimeout,Symbol};
frame.window=frame;
frame.isSecureContext=true;
frame.AudioContext=class {
  constructor() {this.destination=output;this.state='running';this.audioWorklet={async addModule(blob){assert.ok(blob.startsWith('blob:'));}};}
  createMediaElementSource() {sources++;return fakeSource;}
};
frame.AudioWorkletNode=class extends Node {
  constructor(ctx,id) {
    super();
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
state().stop();assert.equal(fakeSource.to,output);
execute();await tick();assert.equal(sources,1);
fakeSource.to.onprocessorerror();assert.equal(fakeSource.to,output);assert.equal(state().status,'error');
console.log('PASS protected and unrelated players skipped, local start, bypass, reuse and processor error recovery');
