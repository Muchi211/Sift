// Sift's mono adapters for NoMusic 3.1.1 FastEnhancer and RNNoise.
// Copyright (c) 2026 NoMusic contributors, ISC. See Notices/NoMusic-ISC.txt.
// This module follows the verified RNNoise worklet in the same local blob.
// Both nodes confirm a processed frame with real input, once per playback
// epoch. A silent output can be correct when all the noise was removed.
function confirmInput(node, samples, processed) {
  if (!node.epoch) return;
  if (!node.signal) {
    for (let i = 0; i < samples.length; i++) {
      if (Number.isFinite(samples[i]) && samples[i] !== 0) { node.signal = true; break; }
    }
  }
  if (node.signal && processed) {
    node.port.postMessage({ type: 'FLOWING', epoch: node.epoch });
    node.epoch = 0;
  }
}

class SiftEnhance extends AudioWorkletProcessor {
  constructor({ processorOptions }) {
    super();
    if (sampleRate !== 48000) throw new Error('48 kHz required');
    this.api = new WebAssembly.Instance(processorOptions.wasmBytes, {}).exports;
    this.hop = this.api.fe_hop_size();
    if (this.hop !== 512) throw new Error('Unknown hop size');
    this.channel = this.api.fe_stream_new();
    if (!this.channel) throw new Error('No stream');
    this.src = new Float32Array(this.api.memory.buffer, this.api.fe_stream_input(this.channel), this.hop);
    this.dst = new Float32Array(this.api.memory.buffer, this.api.fe_stream_output(this.channel), this.hop);
    this.cursor = 0;
    this.done = false;
    this.port.onmessage = ({ data }) => {
      if (data.type === 'STOP' && !this.done) {
        this.api.fe_stream_free(this.channel);
        this.done = true;
      } else if (data.type === 'RESET' && !this.done) {
        this.api.fe_stream_reset(this.channel);
        this.cursor = 0;
        this.src.fill(0);
        this.dst.fill(0);
        this.epoch = data.epoch;
        this.signal = false;
      }
    };
    this.port.postMessage({ type: 'PROCESSOR_READY' });
  }
  process(inputs, outputs) {
    if (this.done) return false;
    const src = inputs[0]?.[0], out = outputs[0]?.[0];
    if (!src || !out) return true;
    for (let i = 0; i < out.length; i++) {
      const n = this.cursor++;
      this.src[n] = src[i];
      out[i] = Number.isFinite(this.dst[n]) ? this.dst[n] : 0;
      if (this.cursor === this.hop) {
        this.api.fe_stream_process(this.channel, 1);
        this.cursor = 0;
      }
    }
    if (this.epoch) confirmInput(this, src, this.cursor === 0);
    return true;
  }
}
registerProcessor('sift-enhance', SiftEnhance);

class SiftNoise extends RnnoiseProcessor {
  constructor(options) {
    super(options);
    if (!this.ready) throw new Error('RNNoise setup failed');
    this.port.onmessage = ({ data }) => {
      if (data.type === 'STOP') this.alive = false;
      if (data.type !== 'RESET' || !this.alive) return;
      this.inBuf.fill(0);
      this.outBuf.fill(0);
      this.inWrite = this.outRead = this._inCount = this._gateGain = 0;
      this.outAvail = FRAME_SIZE;
      this.epoch = data.epoch;
      this.signal = false;
    };
  }
  process(inputs, outputs) {
    const keep = super.process(inputs, outputs);
    if (keep && this.epoch && inputs[0]?.[0] && outputs[0]?.[0])
      confirmInput(this, inputs[0][0], this._inCount < QUANTUM);
    return keep;
  }
}
registerProcessor('sift-rnnoise-processor', SiftNoise);
