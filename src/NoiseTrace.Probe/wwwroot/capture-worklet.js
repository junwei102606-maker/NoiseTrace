// Runs on the audio thread: batches the microphone signal into chunks and passes them straight to the network worker.
// Every chunk carries the index of its first frame, so the PC can tell exactly what is missing.
const CHUNK_FRAMES = 2048;

class CaptureProcessor extends AudioWorkletProcessor {
  constructor() {
    super();
    this.sink = null;
    this.begin(0);
    this.port.onmessage = event => { this.sink = event.data.sink; };
  }

  begin(firstFrame) {
    this.data = new Float32Array(CHUNK_FRAMES);
    this.length = 0;
    this.first = firstFrame;
    this.sum = 0;
    this.peak = 0;
  }

  flush() {
    const data = this.length === CHUNK_FRAMES ? this.data : this.data.slice(0, this.length);
    this.port.postMessage({ rms: Math.sqrt(this.sum / this.length), peak: this.peak });
    if (this.sink) this.sink.postMessage({ first: this.first, rate: sampleRate, data }, [data.buffer]);
  }

  process(inputs) {
    const input = inputs[0] && inputs[0][0];
    if (!input) return true; // the microphone is not connected: the frame counter keeps running, nothing is made up
    if (this.length > 0 && currentFrame !== this.first + this.length) {
      this.flush();
      this.length = 0;
    }
    if (this.length === 0) this.begin(currentFrame);

    for (let i = 0; i < input.length; i++) {
      const value = input[i];
      const magnitude = Math.abs(value);
      if (magnitude > this.peak) this.peak = magnitude;
      this.sum += value * value;
      this.data[this.length++] = value;
      if (this.length === CHUNK_FRAMES) {
        this.flush();
        this.begin(currentFrame + i + 1);
      }
    }
    return true; // the output stays silent
  }
}

registerProcessor('noisetrace-capture', CaptureProcessor);
