// Network worker: owns the WebSocket, the handshake, the resend buffer and the clock used for all time stamps.
// Audio arrives directly from the audio thread, so a busy page cannot stall the stream.
// The protocol is described in docs/PROBE_PROTOCOL.md.
'use strict';

const PROTO = 1;
const SUBPROTOCOL = 'noisetrace-probe.v1';
const HEADER_BYTES = 32;
const RING_SECONDS = 10;            // audio kept for resending after a reconnect
const MAX_SOCKET_BYTES = 128 * 1024; // do not queue more than this in the socket; the rest waits in the ring
const BACKLOG_INT16_SECONDS = 1;    // a backlog above this that is not shrinking halves the data rate
const FLOAT_RETURN_SECONDS = 10;    // time without a backlog before switching back
const SILENCE_TIMEOUT_MS = 10000;   // the PC pings every 2 s; silence for this long means the link is dead
const CONNECT_TIMEOUT_MS = 10000;
const RETRY_DELAYS_MS = [250, 500, 1000, 2000];

const clockId = base64url(randomBytes(12)); // identifies this worker's performance.now() timeline
const encoder = new TextEncoder();

let socket = null;
let socketReady = false;   // handshake done
let credentials = null;    // { mode: 'pair', key } or { mode: 'resume', key, session }
let clientNonce = null;
let serverNonce = null;
let confirmed = false;
let hadSession = false;
let graceMs = 60000;
let lostAt = 0;
let retry = 0;
let retryTimer = 0;
let lastHeard = 0;
let connectStarted = 0;
let inbox = Promise.resolve();
let maxChunkFrames = 8192;

let epoch = 0;             // counts capture starts on this page
let epochBase = 0;         // added on the wire, so that numbers keep rising after a page reload
let droppedFrames = 0;     // frames lost since the last chunk that was sent
let capture = null;        // settings reported by the page, null while capture is off
let hidden = false;
let gapBeforeNext = false;
let interrupted = false;   // the system muted the microphone: the browser then delivers made-up silence

let ring = [];             // { epoch, first, rate, time, gap, hidden, data }
let cursor = 0;            // index in ring of the first chunk not handed to the socket yet
let format = 'f32';
let previousBacklog = 0;
let calmSince = 0;
const stats = { seconds: 0, bytes: 0, dropped: 0, reconnects: 0 };

// ------------------------------------------------------------------ helpers

function randomBytes(count) { return crypto.getRandomValues(new Uint8Array(count)); }

function base64url(bytes) {
  let text = '';
  for (const b of new Uint8Array(bytes)) text += String.fromCharCode(b);
  return btoa(text).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

function fromBase64url(text) {
  const raw = atob(text.replace(/-/g, '+').replace(/_/g, '/'));
  return Uint8Array.from(raw, c => c.charCodeAt(0));
}

/** HMAC-SHA256(key, label || 0x00 || serverNonce || clientNonce) */
async function mac(key, label) {
  const name = encoder.encode(label);
  const message = new Uint8Array(name.length + 1 + serverNonce.length + clientNonce.length);
  message.set(name, 0);
  message.set(serverNonce, name.length + 1);
  message.set(clientNonce, name.length + 1 + serverNonce.length);
  const imported = await crypto.subtle.importKey('raw', key, { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  return new Uint8Array(await crypto.subtle.sign('HMAC', imported, message));
}

function sendJson(message) {
  if (socket && socket.readyState === WebSocket.OPEN) socket.send(JSON.stringify(message));
}

function report(state, extra) { postMessage({ type: 'link', state, ...extra }); }

// ------------------------------------------------------------------ connection

function connect() {
  clearTimeout(retryTimer);
  retryTimer = 0;
  closeSocket();
  const ws = new WebSocket('wss://' + location.host + '/ws', SUBPROTOCOL);
  ws.binaryType = 'arraybuffer';
  socket = ws;
  socketReady = false;
  inbox = Promise.resolve();
  connectStarted = lastHeard = performance.now();

  ws.onopen = () => {
    clientNonce = randomBytes(16);
    const hello = { type: 'hello', proto: PROTO, mode: credentials.mode, nonce: base64url(clientNonce), clock: clockId };
    if (credentials.session) hello.session = credentials.session;
    sendJson(hello);
  };
  ws.onmessage = event => {
    const received = performance.now();
    if (ws !== socket || typeof event.data !== 'string') return;
    lastHeard = received;
    const message = JSON.parse(event.data);
    if (message.type === 'ping') {
      ws.send(JSON.stringify({ type: 'pong', id: message.id, t2: received, t3: performance.now() }));
      return;
    }
    // Some messages need asynchronous cryptography; keep them in order.
    inbox = inbox.then(() => (ws === socket ? handle(message) : undefined)).catch(error => end('protocol', String(error)));
  };
  ws.onclose = () => { if (ws === socket) inbox.then(() => { if (ws === socket) onLost(); }); };
}

function closeSocket() {
  const ws = socket;
  socket = null;
  socketReady = false;
  if (!ws) return;
  ws.onopen = ws.onmessage = ws.onclose = null;
  ws.close();
}

function onLost() {
  closeSocket();
  if (!hadSession) { end('unreachable'); return; }
  if (!confirmed) { end('expired'); return; }
  const now = performance.now();
  if (!lostAt) { lostAt = now; retry = 0; }
  if (now - lostAt > graceMs) { end('expired'); return; }
  report('reconnecting');
  retryTimer = setTimeout(connect, RETRY_DELAYS_MS[Math.min(retry++, RETRY_DELAYS_MS.length - 1)]);
}

function end(reason, detail) {
  clearTimeout(retryTimer);
  retryTimer = 0;
  closeSocket();
  credentials = null;
  confirmed = hadSession = false;
  lostAt = 0;
  ring = [];
  cursor = droppedFrames = 0;
  report('ended', { reason, detail });
}

async function handle(message) {
  switch (message.type) {
    case 'challenge': {
      serverNonce = fromBase64url(message.nonce);
      const label = credentials.mode === 'pair' ? 'noisetrace-probe/1 pair' : 'noisetrace-probe/1 resume';
      sendJson({ type: 'auth', mac: base64url(await mac(credentials.key, label)) });
      return;
    }
    case 'welcome': {
      const proof = base64url(await mac(credentials.key, 'noisetrace-probe/1 server'));
      if (proof !== message.proof) { end('auth-failed'); return; }
      let code = null;
      if (credentials.mode === 'pair') {
        const digest = await mac(credentials.key, 'noisetrace-probe/1 confirm');
        code = String(new DataView(digest.buffer).getUint32(0) % 10000).padStart(4, '0');
        credentials = { mode: 'resume', key: fromBase64url(message.resume), session: message.session };
      } else if (hadSession) {
        stats.reconnects++;
      }
      if (!hadSession && message.epoch !== undefined) epochBase = message.epoch; // the page was reloaded
      hadSession = true;
      confirmed = message.confirmed === true;
      graceMs = message.graceSeconds * 1000;
      maxChunkFrames = message.maxChunkFrames || maxChunkFrames;
      lostAt = 0;
      retry = 0;
      rewind(message);
      socketReady = true;
      sendCaptureInfo();
      report(confirmed ? 'connected' : 'awaiting',
        { code, resume: { session: credentials.session, secret: base64url(credentials.key) } });
      postMessage({ type: 'positions', positions: message.positions, active: message.position });
      pump();
      return;
    }
    case 'confirmed':
      confirmed = true;
      report('connected');
      return;
    case 'positions':
      postMessage({ type: 'positions', positions: message.positions, active: message.position });
      return;
    case 'position':
      postMessage({ type: 'position', active: message.id });
      return;
    case 'bye':
      end(message.reason);
      return;
  }
}

/** After a resume: continue with the first chunk the PC does not have. */
function rewind(welcome) {
  cursor = 0;
  if (welcome.nextFrame === undefined) return;
  while (cursor < ring.length) {
    const chunk = ring[cursor];
    const chunkEpoch = epochBase + chunk.epoch;
    if (chunkEpoch > welcome.epoch) break;
    if (chunkEpoch === welcome.epoch && chunk.first + chunk.data.length > welcome.nextFrame) break;
    cursor++;
  }
}

function sendCaptureInfo() {
  if (!socketReady) return;
  if (capture) sendJson({ type: 'capture', ...capture });
  sendJson({ type: 'status', state: capture ? 'capturing' : 'idle', hidden });
}

// ------------------------------------------------------------------ audio

function startCapture(settings, port) {
  const own = ++epoch;
  capture = settings;
  gapBeforeNext = interrupted = false;
  port.onmessage = event => {
    if (own === epoch && capture) onChunk(event.data, own);
  };
  sendCaptureInfo();
}

function onChunk(chunk, chunkEpoch) {
  const time = performance.now();
  if (!confirmed) return; // nothing is kept or sent before the PC user confirmed
  if (interrupted) { gapBeforeNext = true; return; } // a gap, not silence
  ring.push({ epoch: chunkEpoch, first: chunk.first, rate: chunk.rate, time, gap: gapBeforeNext, hidden, data: chunk.data });
  gapBeforeNext = false;

  const capacity = Math.ceil(RING_SECONDS * chunk.rate / chunk.data.length);
  while (ring.length > capacity) {
    const oldest = ring.shift();
    if (cursor > 0) { cursor--; continue; }
    // Never sent: the PC will see the jump in the frame index. Mark it as well, so that nothing is joined silently.
    stats.dropped += oldest.data.length / oldest.rate;
    droppedFrames += oldest.data.length;
    if (ring.length > 0) ring[0].gap = true;
  }
  pump();
}

function pump() {
  if (!socketReady || !confirmed || socket.readyState !== WebSocket.OPEN) return;
  while (cursor < ring.length && socket.bufferedAmount < MAX_SOCKET_BYTES) {
    const message = encode(ring[cursor]);
    if (droppedFrames > 0) {
      sendJson({ type: 'gap', frames: droppedFrames, reason: 'overflow' });
      droppedFrames = 0;
    }
    socket.send(message);
    stats.seconds += ring[cursor].data.length / ring[cursor].rate;
    stats.bytes += message.byteLength;
    cursor++;
  }
}

function encode(chunk) {
  const frames = chunk.data.length;
  const int16 = format === 's16';
  const buffer = new ArrayBuffer(HEADER_BYTES + frames * (int16 ? 2 : 4));
  const view = new DataView(buffer);
  view.setUint8(0, 1);
  view.setUint8(1, int16 ? 1 : 2);
  view.setUint8(2, 1);
  view.setUint8(3, (chunk.gap ? 1 : 0) | (int16 ? 2 : 0) | (chunk.hidden ? 4 : 0));
  view.setUint32(4, epochBase + chunk.epoch, true);
  view.setUint32(8, chunk.first % 4294967296, true);
  view.setUint32(12, Math.floor(chunk.first / 4294967296), true);
  view.setUint32(16, frames, true);
  view.setUint32(20, chunk.rate, true);
  view.setFloat64(24, chunk.time, true);
  if (int16) {
    // Triangular dither keeps quiet tones free of quantisation distortion.
    for (let i = 0, at = HEADER_BYTES; i < frames; i++, at += 2) {
      const value = Math.round(chunk.data[i] * 32768 + Math.random() - Math.random());
      view.setInt16(at, Math.max(-32768, Math.min(32767, value)), true);
    }
  } else {
    new Float32Array(buffer, HEADER_BYTES).set(chunk.data); // every platform with a browser is little-endian
  }
  return buffer;
}

/** Once per second: pick the sample format, detect a dead link, report numbers to the page. */
function everySecond() {
  const now = performance.now();
  if (socket && !socketReady && now - connectStarted > CONNECT_TIMEOUT_MS) onLost();
  else if (socketReady && now - lastHeard > SILENCE_TIMEOUT_MS) onLost();

  let backlog = 0;
  for (let i = cursor; i < ring.length; i++) backlog += ring[i].data.length / ring[i].rate;
  if (socketReady) {
    if (backlog > BACKLOG_INT16_SECONDS && backlog >= previousBacklog) format = 's16';
    if (backlog > 0.2) calmSince = now;
    else if (format === 's16' && now - calmSince > FLOAT_RETURN_SECONDS * 1000) format = 'f32';
  }
  previousBacklog = backlog;
  pump();
  postMessage({ type: 'stats', format, backlog, ...stats });
}
setInterval(everySecond, 1000);

// ------------------------------------------------------------------ commands from the page

onmessage = event => {
  const command = event.data;
  switch (command.type) {
    case 'connect':
      credentials = command.session
        ? { mode: 'resume', key: fromBase64url(command.secret), session: command.session }
        : { mode: 'pair', key: fromBase64url(command.token) };
      hadSession = confirmed = false;
      lostAt = 0;
      report('connecting');
      connect();
      break;
    case 'capture-start':
      startCapture(command.settings, command.port);
      break;
    case 'capture-stop':
      capture = null;
      sendCaptureInfo();
      break;
    case 'interrupted':
      interrupted = command.value;
      if (interrupted) gapBeforeNext = true;
      break;
    case 'visibility':
      hidden = command.hidden;
      if (socketReady) sendCaptureInfo();
      // Coming back to the foreground: do not wait for the next retry.
      if (!hidden && retryTimer) connect();
      break;
    case 'position':
      sendJson({ type: 'position', id: command.id });
      break;
    case 'bye':
      sendJson({ type: 'bye' });
      end('left');
      break;
  }
};
