// Runs only in the selected web document after an explicit user command.
// No page-to-host API, captureStream, microphone, or outbound requests.
((assets) => {
  'use strict';
  const key = Symbol.for('sift.NoMusic.v2');
  const old = window[key];
  if (old?.busy) return old.status;
  const media = Array.from(document.querySelectorAll('video,audio'))
    .filter(x => !x.ended && x.readyState >= 1)
    .sort((a, b) => Number(a.paused) - Number(b.paused) || b.clientWidth - a.clientWidth)[0];
  if (!media) return 'no-player';
  if (!window.isSecureContext || !window.AudioWorkletNode || !window.AudioContext) return 'unsupported';
  if (media.mediaKeys || media.srcObject) return 'protected';
  const url = new URL(media.currentSrc || media.src || '', document.baseURI);
  if (url.origin !== location.origin && media.crossOrigin == null) return 'cross-origin';
  if (old?.status === 'on' && old.media === media) return 'on';
  const ctx = old?.ctx || new AudioContext({ sampleRate: 48000, latencyHint: 'playback' });
  const state = window[key] = old || { ctx, sources: new WeakMap(), loaded: new Set() };
  if (state.stop) state.stop();
  let live = true, connected = false, enhance, post, input;
  state.busy = true;
  state.media = media;
  state.status = 'starting';
  function bytes(text) {
    if (typeof Uint8Array.fromBase64 === 'function') return Uint8Array.fromBase64(text).buffer;
    const raw = atob(text), result = new Uint8Array(raw.length);
    for (let i = 0; i < raw.length; i++) result[i] = raw.charCodeAt(i);
    return result.buffer;
  }
  async function module(name, source) {
    if (state.loaded.has(name)) return;
    const url = URL.createObjectURL(new Blob([source], { type: 'text/javascript' }));
    try {
      await ctx.audioWorklet.addModule(url);
      state.loaded.add(name);
    } finally { URL.revokeObjectURL(url); }
  }
  function startAudio() { if (live && ctx.state === 'suspended') ctx.resume().catch(() => {}); }
  function reset() { if (live) enhance?.port.postMessage({ type: 'RESET' }); }
  // Both worklets skip their model when they have no input. Disconnect just
  // this route during a pause, leaving earlier bypassed sources playing.
  function playback() {
    if (!live || !input) return;
    const playing = !media.paused && !media.ended;
    if (playing === connected) return;
    try {
      if (playing) {
        input.connect(enhance);
        enhance.connect(post);
        post.connect(ctx.destination);
      } else {
        input.disconnect();
        enhance.disconnect();
        post.disconnect();
      }
      connected = playing;
    } catch { state.stop('error'); }
  }
  state.stop = function(reason = 'off') {
    if (!live) return state.status;
    live = false;
    state.busy = false;
    state.status = reason;
    for (const n of [enhance, post]) {
      if (!n) continue;
      n.port.postMessage({ type: 'STOP' });
      n.disconnect();
      n.port.onmessage = n.onprocessorerror = null;
    }
    if (input) {
      input.disconnect();
      input.connect(ctx.destination);
    }
    document.removeEventListener('pointerdown', startAudio, true);
    media.removeEventListener('play', startAudio);
    for (const event of ['play', 'pause', 'ended']) media.removeEventListener(event, playback);
    media.removeEventListener('seeking', reset);
    state.media = null;
    state.stop = () => state.status;
    return state.status;
  };
  function ready(node) {
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('No worklet response')), 5500);
      node.onprocessorerror = () => {
        clearTimeout(timer);
        if (live) state.stop('error');
        reject(new Error('Processor failed'));
      };
      node.port.onmessage = ({ data }) => {
        if (data?.type === 'PROCESSOR_READY') { clearTimeout(timer); resolve(); }
        if (live && data?.type === 'FLOWING') state.status = 'on';
      };
    });
  }
  function node(name, wasm) {
    return new AudioWorkletNode(ctx, name, {
      numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1],
      channelCount: 1, channelCountMode: 'explicit', channelInterpretation: 'speakers',
      processorOptions: { wasmBytes: bytes(wasm) }
    });
  }
  (async () => {
    try {
      document.addEventListener('pointerdown', startAudio, true);
      media.addEventListener('play', startAudio);
      for (const event of ['play', 'pause', 'ended']) media.addEventListener(event, playback);
      media.addEventListener('seeking', reset);
      startAudio();
      await module('fe', assets.pre);
      await module('rn', assets.post);
      if (!live) return;
      enhance = node('sift-enhance', assets.model);
      post = node('rnnoise-processor', assets.noise);
      assets = null;
      await Promise.all([ready(enhance), ready(post)]);
      if (!live) return;
      if (!media.isConnected || media.mediaKeys) return state.stop('protected');
      // Route the player only when both processors are ready. Reuse the
      // original source node on later runs to keep bypass audio reversible.
      input = state.sources.get(media);
      if (!input) {
        input = ctx.createMediaElementSource(media);
        state.sources.set(media, input);
      }
      input.disconnect();
      state.status = 'waiting';
      state.busy = false;
      playback();
    } catch (_) { if (live) state.stop('error'); }
  })();
  return state.status;
})(__NO_MUSIC_INPUTS__);
