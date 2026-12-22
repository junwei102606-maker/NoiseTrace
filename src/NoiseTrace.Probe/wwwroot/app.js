// The phone page: microphone, level meter, status. Networking lives in worker.js, audio batching in capture-worklet.js.

const $ = id => document.getElementById(id);
const LEVEL_FLOOR = -90;
const SILENCE_WARNING_MS = 3000;
const RESUME_KEY = 'noisetrace.resume';
const LANGUAGE_KEY = 'noisetrace.language';

const worker = new Worker('worker.js');

// ------------------------------------------------------------------ language

const tables = {};
let language = pickLanguage();

function pickLanguage() {
  const stored = sessionStorage.getItem(LANGUAGE_KEY);
  if (stored === 'en' || stored === 'zh-CN') return stored;
  return (navigator.language || 'en').toLowerCase().startsWith('zh') ? 'zh-CN' : 'en';
}

async function loadTable(code) {
  tables[code] ??= await (await fetch(`strings.${code}.json`)).json();
}

function t(key, values = {}) {
  const text = tables[language]?.[key] ?? key;
  return text.replace(/\{(\w+)\}/g, (whole, name) => (name in values ? values[name] : whole));
}

async function setLanguage(code) {
  await loadTable(code);
  language = code;
  document.documentElement.lang = code;
  document.title = 'NoiseTrace ' + t('page.subtitle');
  for (const element of document.querySelectorAll('[data-i18n]')) element.textContent = t(element.dataset.i18n);
  $('language').textContent = code === 'en' ? '中文' : 'English';
  $('language').lang = code === 'en' ? 'zh-CN' : 'en';
  render();
}

// ------------------------------------------------------------------ state

let token = readToken();
let resume = readResume();
let link = 'idle';        // idle | connecting | awaiting | connected | reconnecting | ended
let endReason = null;
let code = null;
let capture = 'off';      // off | starting | on | interrupted
let problem = null;       // { key, detail }
let positions = [];
let activePosition = null;
let settings = null;      // what getSettings() reports, plus the context's sample rate
let stats = null;

let context = null;
let stream = null;
let node = null;
let wakeLock = null;
let level = { rms: 0, peak: 0, held: LEVEL_FLOOR, silentSince: 0, clippedAt: -Infinity };

/** The token is taken out of the address bar at once, so it does not end up in the history or in a screenshot. */
function readToken() {
  const found = location.hash.slice(1).split('.')[0]; // what follows the token is for the native app
  if (location.hash) history.replaceState(null, '', location.pathname);
  return /^[A-Za-z0-9_-]{22}$/.test(found) ? found : null;
}

function readResume() {
  try {
    const stored = JSON.parse(sessionStorage.getItem(RESUME_KEY));
    return stored && stored.session && stored.secret ? stored : null;
  } catch {
    return null;
  }
}

function storeResume(value) {
  resume = value;
  if (value) sessionStorage.setItem(RESUME_KEY, JSON.stringify(value));
  else sessionStorage.removeItem(RESUME_KEY);
}

const isLinked = () => link === 'connecting' || link === 'awaiting' || link === 'connected' || link === 'reconnecting';

function connect() {
  endReason = null;
  code = null;
  if (token) worker.postMessage({ type: 'connect', token });
  else if (resume) worker.postMessage({ type: 'connect', ...resume });
}

// ------------------------------------------------------------------ microphone

function missingFeature() {
  if (!window.isSecureContext) return 'secure context';
  if (!navigator.mediaDevices?.getUserMedia) return 'getUserMedia';
  if (typeof AudioWorkletNode === 'undefined') return 'AudioWorklet';
  if (!crypto.subtle) return 'WebCrypto';
  return null;
}

async function startCapture() {
  problem = null;
  const missing = missingFeature();
  if (missing) {
    problem = { key: 'problem.unsupported', detail: missing };
    render();
    return false;
  }

  capture = 'starting';
  render();
  const own = context = new AudioContext(); // the device's own rate; created inside the tap so that it may run
  try {
    const running = own.resume();
    const media = await navigator.mediaDevices.getUserMedia({
      audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false, channelCount: { ideal: 1 } },
    });
    if (context !== own) { // the PC ended the session while the permission prompt was open
      for (const track of media.getTracks()) track.stop();
      return false;
    }
    stream = media;
    await own.audioWorklet.addModule('capture-worklet.js');
    await running;
    if (context !== own) return false;
  } catch (error) {
    if (context !== own) return false;
    stopCapture();
    problem = { key: microphoneProblem(error), detail: `${error.name}: ${error.message}` };
    render();
    return false;
  }

  const track = stream.getAudioTracks()[0];
  const reported = track.getSettings();
  settings = {
    sampleRate: context.sampleRate,
    channelCount: reported.channelCount,
    echoCancellation: reported.echoCancellation,
    noiseSuppression: reported.noiseSuppression,
    autoGainControl: reported.autoGainControl,
    latencyMs: typeof reported.latency === 'number' ? reported.latency * 1000 : undefined,
  };

  // "discrete" with one channel takes the first microphone only: mixing two spaced microphones would comb-filter.
  node = new AudioWorkletNode(context, 'noisetrace-capture', {
    numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1],
    channelCount: 1, channelCountMode: 'explicit', channelInterpretation: 'discrete',
  });
  const channel = new MessageChannel();
  node.port.postMessage({ sink: channel.port1 }, [channel.port1]);
  worker.postMessage({ type: 'capture-start', settings, port: channel.port2 }, [channel.port2]);
  node.port.onmessage = event => onLevel(event.data);
  context.createMediaStreamSource(stream).connect(node);
  node.connect(context.destination); // silent; keeps the graph running

  level = { rms: 0, peak: 0, held: LEVEL_FLOOR, silentSince: 0, clippedAt: -Infinity };
  track.onended = () => {
    stopCapture();
    problem = { key: 'problem.ended' };
    render();
  };
  track.onmute = track.onunmute = context.onstatechange = updateInterruption;
  capture = 'on';
  updateInterruption();
  holdScreen();
  requestAnimationFrame(drawLevel);
  return true;
}

function microphoneProblem(error) {
  switch (error.name) {
    case 'NotAllowedError':
    case 'SecurityError': return 'problem.denied';
    case 'NotFoundError': return 'problem.notFound';
    case 'NotReadableError':
    case 'AbortError': return 'problem.busy';
    default: return 'problem.other';
  }
}

function stopCapture() {
  if (stream) {
    for (const track of stream.getTracks()) {
      track.onended = track.onmute = track.onunmute = null;
      track.stop();
    }
  }
  if (context) {
    context.onstatechange = null;
    context.close().catch(() => { });
  }
  if (capture !== 'off') worker.postMessage({ type: 'capture-stop' });
  stream = context = node = settings = null;
  capture = 'off';
  wakeLock?.release().catch(() => { });
  wakeLock = null;
}

/** A call, another app or the system can pause the microphone. That becomes a gap on the PC, not recorded silence. */
function updateInterruption() {
  if (!context || capture === 'starting') return;
  const interrupted = context.state !== 'running' || stream.getAudioTracks()[0].muted;
  worker.postMessage({ type: 'interrupted', value: interrupted });
  capture = interrupted ? 'interrupted' : 'on';
  render();
}

async function holdScreen() {
  if (!('wakeLock' in navigator) || document.hidden || capture === 'off') return;
  try {
    wakeLock = await navigator.wakeLock.request('screen');
  } catch {
    wakeLock = null; // battery saver: the notes on the page already ask to keep the screen on
  }
}

document.addEventListener('visibilitychange', () => {
  worker.postMessage({ type: 'visibility', hidden: document.hidden });
  if (document.hidden) return;
  if (context && context.state !== 'running') context.resume().catch(() => { });
  holdScreen();
});

// ------------------------------------------------------------------ level meter

const toDb = value => (value > 0 ? Math.max(-160, 20 * Math.log10(value)) : -160);
const toScale = db => Math.min(1, Math.max(0, (db - LEVEL_FLOOR) / -LEVEL_FLOOR));
let numberShownAt = 0;

function onLevel({ rms, peak }) {
  const now = performance.now();
  level.rms = rms;
  level.peak = peak;
  level.held = Math.max(toDb(peak), level.held - 0.6);
  if (peak >= 0.999) level.clippedAt = now;
  if (peak > 0) level.silentSince = 0;
  else if (!level.silentSince) level.silentSince = now;
}

function drawLevel(now) {
  const active = capture === 'on';
  const db = toDb(level.rms);
  $('fill').style.transform = `scaleX(${active ? toScale(db) : 0})`;
  $('peak').style.transform = `translateX(${active ? (toScale(level.held) - 1) * 100 : -101}%)`;
  const clipping = active && now - level.clippedAt < 1500;
  const silent = active && level.silentSince > 0 && now - level.silentSince > SILENCE_WARNING_MS;
  $('track').classList.toggle('clipping', clipping);
  if (!active || now - numberShownAt > 250) {
    numberShownAt = now;
    const text = active && level.rms > 0 ? db.toFixed(1).replace('-', '−') : '—';
    $('level').textContent = text;
    $('track').setAttribute('aria-label', `${t('meter.title')}: ${text} dBFS`);
    $('meter-note').hidden = !clipping && !silent;
    $('meter-note').textContent = clipping ? t('meter.clipping') : silent ? t('meter.silent') : '';
  }
  if (capture !== 'off') requestAnimationFrame(drawLevel);
}

// ------------------------------------------------------------------ messages from the network worker

worker.onmessage = ({ data }) => {
  switch (data.type) {
    case 'link':
      link = data.state;
      if (data.code) code = data.code;
      if (data.resume) {
        token = null; // used up
        storeResume(data.resume);
      }
      if (link === 'ended') {
        endReason = data.reason;
        code = null;
        positions = [];
        if (endReason !== 'unreachable') {
          token = null;
          storeResume(null);
        }
        stopCapture();
        if (data.detail) problem = { key: 'problem.other', detail: data.detail };
      }
      break;
    case 'positions':
      positions = data.positions;
      activePosition = data.active;
      break;
    case 'position':
      activePosition = data.active;
      break;
    case 'stats':
      stats = data;
      renderFacts();
      return;
  }
  render();
};

worker.onerror = event => {
  problem = { key: 'problem.other', detail: event.message || 'worker' };
  render();
};

// ------------------------------------------------------------------ buttons

$('start').onclick = async () => {
  if (capture !== 'off') {
    stopCapture();
    drawLevel(performance.now());
    render();
    return;
  }
  if (await startCapture() && !isLinked()) connect();
};

$('disconnect').onclick = () => worker.postMessage({ type: 'bye' });
$('language').onclick = () => {
  const next = language === 'en' ? 'zh-CN' : 'en';
  sessionStorage.setItem(LANGUAGE_KEY, next);
  setLanguage(next);
};
$('position-none').onclick = () => worker.postMessage({ type: 'position', id: null });

// Scanning a new code while the page is open only changes the fragment.
window.addEventListener('hashchange', () => {
  const found = readToken();
  if (!found) return;
  token = found;
  storeResume(null);
  problem = null;
  if (!isLinked()) {
    link = 'idle';
    endReason = null;
  }
  render();
});

// ------------------------------------------------------------------ rendering

function describeStatus() {
  if (link === 'connecting') return ['info', 'status.connecting'];
  if (link === 'awaiting') return ['info', 'status.awaiting'];
  if (link === 'reconnecting') return ['attention', 'status.reconnecting'];
  if (link === 'connected') {
    if (capture === 'on') return ['accent', 'status.streaming'];
    if (capture === 'interrupted') return ['attention', 'status.interrupted'];
    return ['info', 'status.paused'];
  }
  if (link === 'ended') return [endReason === 'left' ? 'neutral' : 'attention', `end.${endReason}`];
  return token || resume ? ['neutral', 'status.ready'] : ['neutral', 'status.scan'];
}

function render() {
  if (!tables[language]) return;
  const [tone, key] = describeStatus();
  $('status').dataset.tone = tone;
  $('status-title').textContent = t(`${key}.title`);
  $('status-text').textContent = t(`${key}.text`);

  $('code-panel').hidden = link !== 'awaiting' || !code;
  $('code').textContent = code ?? '';

  $('problem').hidden = !problem;
  if (problem) {
    $('problem-title').textContent = t(`${problem.key}.title`);
    $('problem-text').textContent = t(`${problem.key}.text`);
    $('problem-detail').textContent = problem.detail ?? '';
  }

  const start = $('start');
  start.textContent = t(capture === 'off' ? 'action.start' : capture === 'starting' ? 'action.starting' : 'action.stop');
  start.classList.toggle('stop', capture === 'on' || capture === 'interrupted');
  start.disabled = capture === 'starting' || (capture === 'off' && !token && !resume && !isLinked());
  $('disconnect').hidden = !isLinked() || link === 'connecting';

  renderPositions();
  renderFacts();
}

function renderPositions() {
  const visible = link === 'connected' && positions.length > 0;
  $('positions-panel').hidden = !visible;
  $('position-none').hidden = activePosition === null;
  $('positions').replaceChildren(...(visible ? positions : []).map(position => {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = position.label;
    button.setAttribute('aria-pressed', String(position.id === activePosition));
    button.onclick = () => worker.postMessage({ type: 'position', id: position.id });
    return button;
  }));
}

function renderFacts() {
  if (!tables[language]) return;
  $('facts-panel').hidden = !settings;
  if (!settings) return;
  const number = new Intl.NumberFormat(language, { maximumFractionDigits: 1 });
  const onOff = value => t(value === true ? 'facts.on' : value === false ? 'facts.off' : 'facts.unknown');
  const rows = [
    ['facts.sampleRate', `${number.format(settings.sampleRate)} Hz`],
    ['facts.echoCancellation', onOff(settings.echoCancellation)],
    ['facts.noiseSuppression', onOff(settings.noiseSuppression)],
    ['facts.autoGainControl', onOff(settings.autoGainControl)],
  ];
  if (stats && link === 'connected') {
    rows.push(['facts.format', t(stats.format === 's16' ? 'facts.int16' : 'facts.float32')],
      ['facts.sent', `${number.format(stats.seconds)} s`],
      ['facts.lost', `${number.format(stats.dropped)} s`],
      ['facts.reconnects', number.format(stats.reconnects)]);
  }
  $('facts').replaceChildren(...rows.flatMap(([key, value]) => {
    const term = document.createElement('dt');
    const description = document.createElement('dd');
    term.textContent = t(key);
    description.textContent = value;
    return [term, description];
  }));
  const processed = settings.echoCancellation || settings.noiseSuppression || settings.autoGainControl;
  $('processing-note').hidden = !processed;
  $('processing-note').textContent = processed ? t('facts.processed') : '';
}

// ------------------------------------------------------------------ start

await setLanguage(language);
if (!token && resume) connect(); // the page was reloaded during a session
