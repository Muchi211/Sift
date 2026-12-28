// Sift's mono adapter for the NoMusic 3.1.1 FastEnhancer streaming ABI.
// Copyright (c) 2026 NoMusic contributors, ISC. See Notices/NoMusic-ISC.txt.
class SiftEnhance extends AudioWorkletProcessor {
  constructor({ processorOptions }) {
    super();
    if (sampleRate !== 48000) throw new Error('48 kHz required');
    const compiled = new WebAssembly.Module(processorOptions.wasmBytes);
    this.api = new WebAssembly.Instance(compiled, {}).exports;
    this.hop = this.api.fe_hop_size();
    if (this.hop !== 512) throw new Error('Unknown hop size');
    this.channel = this.api.fe_stream_new();
    if (!this.channel) throw new Error('No stream');
    this.src = new Float32Array(this.api.memory.buffer, this.api.fe_stream_input(this.channel), this.hop);
    this.dst = new Float32Array(this.api.memory.buffer, this.api.fe_stream_output(this.channel), this.hop);
    this.cursor = this.count = 0;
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
        if (++this.count === 4) this.port.postMessage({ type: 'FLOWING' });
      }
    }
    return true;
  }
}
registerProcessor('sift-enhance', SiftEnhance);
