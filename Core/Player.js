// Injected only for a user-enabled NoMusic setting. All processing stays
// in this document. No host object, capture, microphone or network access.
((assets) => {
  'use strict';
  const key = Symbol.for('sift.NoMusic.v2');
  const old = window[key];
  const lite = assets.lite === true;
  if (old?.lite === lite && typeof old.refresh === 'function') return old.refresh();
  if (typeof old?.stop === 'function') old.stop();

  // Chromium permits only one source per element for its entire lifetime.
  // Preserve the dry signal path, never a model or processor, between runs.
  const shared = old?.shared || { ctx: null, sources: new WeakMap(), loaded: null };
  const state = window[key] = { shared, status: 'no-player', lite, stop, refresh };
  const encrypted = new WeakSet();
  const events = ['play', 'playing', 'pause', 'ended', 'emptied', 'loadedmetadata',
    'canplay', 'volumechange', 'seeking', 'seeked', 'encrypted', 'error'];
  let enabled = true, hidden = false, route, compiled, retry, failed, resuming;
  let ctx = shared.ctx;

  function bytes(text) {
    if (typeof Uint8Array.fromBase64 === 'function') return Uint8Array.fromBase64(text);
    const raw = atob(text), result = new Uint8Array(raw.length);
    for (let i = 0; i < raw.length; i++) result[i] = raw.charCodeAt(i);
    return result;
  }
  async function loadWorklet() {
    // Adapt the hash-verified ISC RNNoise source in memory to accept a
    // precompiled module. Avoid synchronous compilation on either thread.
    const marker = 'const wasmModule = new WebAssembly.Module(wasmBytes);';
    if (!assets.post.includes(marker)) throw new Error('Unknown RNNoise adapter');
    const source = assets.post.replace(marker, 'const wasmModule = wasmBytes;');
    const url = URL.createObjectURL(new Blob([source, '\n', assets.pre], { type: 'text/javascript' }));
    try { await ctx.audioWorklet.addModule(url); }
    finally { URL.revokeObjectURL(url); }
  }
  async function models() {
    if (!compiled) {
      compiled = Promise.all([WebAssembly.compile(bytes(assets.model)), WebAssembly.compile(bytes(assets.noise))]);
      compiled.catch(() => { compiled = null; });
    }
    return compiled;
  }
  function reason(media) {
    if (media.mediaKeys || media.srcObject || encrypted.has(media)) return 'protected';
    const src = media.currentSrc || media.src;
    if (!src || media.readyState < 1) return 'waiting';
    try {
      if (new URL(src, document.baseURI).origin !== location.origin && media.crossOrigin == null) return 'cross-origin';
    } catch { return 'cross-origin'; }
    if (!window.isSecureContext || !window.AudioWorkletNode || !window.AudioContext || !window.WebAssembly)
      return 'unsupported';
    return '';
  }
  function playing(media) {
    return media.isConnected && !media.ended && !media.error && !media.paused && !media.seeking;
  }
  function pick(target) {
    let best, rank = 0;
    for (const m of document.querySelectorAll('video,audio')) {
      if (!m.isConnected || m.ended || m.error) continue;
      let score = playing(m) ? 8 : 1;
      if (!m.muted && m.volume !== 0) score += 4;
      if (m === target) score += 2;
      else if (m === route?.media) score++;
      if (score > rank) { rank = score; best = m; }
    }
    return best;
  }
  function bypass(r) {
    if (!r.input) return;
    r.input.disconnect();
    r.input.connect(ctx.destination);
    r.first.disconnect();
    r.second.disconnect();
    r.connected = false;
  }
  function release() {
    const r = route;
    if (!r) return;
    route = null;
    clearTimeout(r.timer);
    r.watcher?.disconnect();
    try { bypass(r); } catch {}
    for (const node of [r.first, r.second]) {
      if (!node) continue;
      node.onprocessorerror = node.port.onmessage = null;
      try { node.port.postMessage({ type: 'STOP' }); node.disconnect(); } catch {}
    }
  }
  function fail(code, media = route?.media) {
    release();
    state.status = code;
    // One delayed recovery for a failed startup or renderer error. A new
    // playback or explicit reinjection can retry later without idle polling.
    const again = media && !failed && ['error', 'timeout', 'module'].includes(code);
    failed = media;
    if (again) retry = setTimeout(() => { retry = null; update(); }, 1200);
  }
  function connect(r) {
    if (r.connected || r.ready !== 3 || r !== route) return;
    if (ctx.state !== 'running' || !playing(r.media) || reason(r.media) || r.src !== r.media.currentSrc)
      return update();
    try {
      clearTimeout(r.timer);
      r.flow = 0;
      const reset = { type: 'RESET', epoch: ++r.epoch };
      r.first.port.postMessage(reset);
      r.second.port.postMessage(reset);
      r.first.connect(r.second);
      r.second.connect(ctx.destination);
      // Do this last. Before both READY messages the player is untouched.
      r.input = shared.sources.get(r.media);
      if (!r.input) {
        r.input = ctx.createMediaElementSource(r.media);
        shared.sources.set(r.media, r.input);
        shared.attached = true;
      }
      r.input.disconnect();
      r.input.connect(r.first);
      r.connected = true;
      state.status = 'waiting';
    } catch (e) { fail(e.name === 'InvalidStateError' ? 'in-use' : 'error'); }
  }
  function node(r, name, wasmBytes, bit) {
    const n = new AudioWorkletNode(ctx, name, {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1],
      channelCount: 1, channelCountMode: 'explicit', channelInterpretation: 'speakers',
      processorOptions: { wasmBytes }
    });
    n.onprocessorerror = () => { if (r === route) fail(r.connected ? 'error' : 'wasm'); };
    n.port.onmessage = ({ data }) => {
      if (route !== r) return;
      if (data?.type === 'PROCESSOR_READY') { r.ready |= bit; connect(r); }
      if (data?.type !== 'FLOWING' || !r.connected || data.epoch !== r.epoch) return;
      r.flow |= bit;
      if (r.flow === 3) { failed = null; state.status = 'on'; }
    };
    return n;
  }
  async function start(r) {
    state.status = 'starting';
    r.timer = setTimeout(() => { if (route === r) fail('timeout'); }, 9000);
    let stage = 'module';
    try {
      if (!shared.loaded) shared.loaded = loadWorklet().catch(e => { shared.loaded = null; throw e; });
      await shared.loaded;
      if (r !== route) return;
      stage = 'wasm';
      const [enhance, noise] = await models();
      if (r !== route) return;
      assets = null;
      r.first = node(r, 'sift-enhance', enhance, 1);
      r.second = node(r, 'sift-rnnoise-processor', noise, 2);
    } catch (e) {
      if (r !== route) return;
      if (e.name === 'SecurityError' || /content security policy|unsafe-eval|trustedscripturl|\bcsp\b/i.test(e.message))
        stage = 'csp';
      fail(stage);
    }
  }
  function resume() {
    if (!enabled || hidden || ctx?.state !== 'suspended') return;
    try {
      const request = resuming = ctx.resume();
      request.then(() => {
        if (resuming === request) { resuming = null; update(); }
      }, () => { if (resuming === request) resuming = null; });
    } catch { resuming = null; }
  }
  function update(target) {
    if (!enabled || hidden) return;
    let media;
    try {
      media = pick(target);
      if (route && (media !== route.media || media?.currentSrc !== route.src)) release();
      if (media !== failed) { clearTimeout(retry); failed = retry = null; }
      const why = media ? reason(media) : 'no-player';
      if (why) { release(); state.status = why; return; }
      if (!playing(media)) {
        if (route?.connected) bypass(route);
        if (route && !route.input) release();
        state.status = 'waiting';
        return;
      }
      if (retry) return;
      if (!ctx) {
        ctx = shared.ctx = new AudioContext({ sampleRate: 48000, latencyHint: 'playback' });
        ctx.addEventListener('statechange', contextChange);
      }
      if (!ctx.audioWorklet || ctx.state === 'closed') { release(); state.status = 'unsupported'; return; }
      if (ctx.sampleRate !== 48000) { release(); state.status = 'sample-rate'; return; }
      if (ctx.state !== 'running') {
        release();
        state.status = 'gesture';
        if (!resuming) resume();
        return;
      }
      if (route) { connect(route); return; }
      route = { media, src: media.currentSrc, ready: 0, epoch: 0, connected: false };
      // Detect a removed SPA subtree without observing every DOM mutation.
      route.watcher = new MutationObserver(() => { if (!media.isConnected) update(); });
      for (let el = media.parentNode; el; el = el.parentNode)
        route.watcher.observe(el, { childList: true });
      start(route);
    } catch (error) {
      fail(error?.name === 'NotSupportedError' ? 'unsupported' : 'error', media);
    }
  }
  function mediaEvent({ type, target }) {
    if (!target || (target.localName !== 'video' && target.localName !== 'audio')) return;
    if (type === 'encrypted') encrypted.add(target);
    if (type === 'emptied') {
      encrypted.delete(target);
      if (target === route?.media) release();
    }
    update(type === 'play' || type === 'playing' ? target : null);
  }
  function policy(event) {
    if (event.disposition === 'report' || !/^(blob|wasm-eval|wasm-unsafe-eval)(:|$)/.test(event.blockedURI)) return;
    if (state.status === 'starting') fail('csp');
    else if (state.status === 'module' || state.status === 'wasm') {
      clearTimeout(retry);
      retry = null;
      state.status = 'csp';
    }
  }
  function contextChange() { update(); }
  function listen(on) {
    const method = on ? 'addEventListener' : 'removeEventListener';
    for (const name of events) document[method](name, mediaEvent, true);
    document[method]('pointerdown', resume, true);
    document[method]('keydown', resume, true);
    document[method]('securitypolicyviolation', policy, true);
    ctx?.[method]('statechange', contextChange);
  }
  function hide() {
    hidden = true;
    listen(false);
    release();
    clearTimeout(retry);
    retry = failed = resuming = null;
    state.status = 'waiting';
  }
  function show() {
    if (!enabled || !hidden) return;
    hidden = false;
    listen(true);
    update();
  }
  function refresh() {
    if (!enabled) return 'off';
    clearTimeout(retry);
    retry = failed = null;
    update();
    return state.status;
  }
  function stop() {
    if (!enabled) return 'off';
    enabled = false;
    hide();
    window.removeEventListener('pagehide', hide);
    window.removeEventListener('pageshow', show);
    assets = compiled = null;
    delete state.refresh;
    state.status = 'off';
    // Close an unused context (e.g. CSP or autoplay failure) unless a
    // simultaneous model switch has claimed it. A dry path must stay live.
    if (ctx && !shared.attached) queueMicrotask(() => {
      if (window[key] !== state || shared.attached) return;
      shared.ctx = shared.loaded = null;
      ctx.close().catch(() => {});
    });
    return 'off';
  }
  window.addEventListener('pagehide', hide);
  window.addEventListener('pageshow', show);
  listen(true);
  return refresh();
})(__NO_MUSIC_INPUTS__);
