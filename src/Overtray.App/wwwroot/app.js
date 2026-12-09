'use strict';

const STRINGS = {
  en: {
    connecting: 'Connecting…',
    live: 'Live',
    disconnected: 'Disconnected',
    empty: 'No notifications yet',
    offline: 'Disconnected. Waiting for the PC…',
    history: 'History',
    back: 'Back',
    audio: 'Audio output',
    audioUnavailable: 'Audio switching unavailable',
    audioError: 'Could not switch audio output.',
    volume: 'Volume',
    volumeError: 'Could not change the volume.',
    mute: 'Mute',
    unmute: 'Unmute',
    notPaired: 'Not paired',
    pairHint: 'Scan the QR code from the Overtray tray menu (Pair phone).',
    now: 'now',
    minutesAgo: '{n} min ago',
    hoursAgo: '{n} h ago',
    announce: 'New notification:',
    newest: 'Newest',
    muted: 'Muted',
    reconnect: 'Tap to reconnect',
  },
  hu: {
    connecting: 'Kapcsolódás…',
    live: 'Élő',
    disconnected: 'Nincs kapcsolat',
    empty: 'Még nincs értesítés',
    offline: 'Nincs kapcsolat. Várom a PC-t…',
    history: 'Előzmények',
    back: 'Vissza',
    audio: 'Hangkimenet',
    audioUnavailable: 'Hangkimenet-váltás nem elérhető',
    audioError: 'Nem sikerült átváltani a hangkimenetet.',
    volume: 'Hangerő',
    volumeError: 'Nem sikerült a hangerőt módosítani.',
    mute: 'Némítás',
    unmute: 'Feloldás',
    notPaired: 'Nincs párosítva',
    pairHint: 'Olvasd be a QR-kódot az Overtray tálcamenüjéből (Pair phone).',
    now: 'most',
    minutesAgo: '{n} perce',
    hoursAgo: '{n} órája',
    announce: 'Új értesítés:',
    newest: 'Legújabb',
    muted: 'Némítva',
    reconnect: 'Koppints az újracsatlakozáshoz',
  },
};

const lang = (navigator.language || '').toLowerCase().startsWith('hu') ? 'hu' : 'en';
const locale = lang === 'hu' ? 'hu-HU' : 'en-US';
const strings = STRINGS[lang];
const VISIBLE = 3;
const t = (key) => strings[key] ?? STRINGS.en[key] ?? key;

const app = document.getElementById('app');
const unpaired = document.getElementById('unpaired');
const connection = document.getElementById('connection');
const linkScreen = document.getElementById('link-screen');
const linkBig = document.getElementById('link-big');
const linkBigText = linkBig.querySelector('.sr-only');
const connectionText = connection.lastElementChild;
const empty = document.getElementById('empty');
const emptyText = document.getElementById('empty-text');
const latest = document.getElementById('latest');
const historyOpen = document.getElementById('history-open');
const historyPanel = document.getElementById('history');
const historyBar = document.getElementById('history-bar');
const historyClose = document.getElementById('history-close');
const historyList = document.getElementById('history-list');
const audioControls = document.getElementById('audio-controls');
const muteButton = document.getElementById('audio-mute');
const muteLabel = muteButton.querySelector('.sr-only');
const dial = document.getElementById('dial');
const dialTicks = document.getElementById('dial-ticks');
const dialPointer = document.getElementById('dial-pointer');
const dialCaption = document.getElementById('dial-caption');
const volumeValue = document.getElementById('audio-volume-value');
const outputOpen = document.getElementById('output-open');
const outputName = document.getElementById('output-name');
const outputSheet = document.getElementById('output-sheet');
const outputList = document.getElementById('output-list');
const audioUnavailable = document.getElementById('audio-unavailable');
const audioError = document.getElementById('audio-error');
const announcer = document.getElementById('announcer');

let notifications = [];
let audio = { available: false, defaultId: null, devices: [], volume: 0, muted: false };
let instanceId = null;
let live = false;
let stopped = false;
let source = null;
let reconnectTimer = 0;
let reconnectDelay = 2000;
let refreshing = false;
let refreshAgain = false;
let pendingAudioId = null;
let audioSignature = '';
let audioErrorTimer = 0;
// Slider value waiting to be sent; null when nothing is queued.
let queuedVolume = null;
let volumeSending = false;
let volumeHeld = false;
// Volume shown on the dial, 0–100. While the user turns the dial it leads the PC's value.
let volumeLevel = 0;

// The dial sweeps 270°, from -135° (0 %) to +135° (100 %); the gap sits at the bottom.
const DIAL_SWEEP = 270;
const DIAL_TICKS = 55;
const TICK_FROM = [37, 99, 235];
const TICK_TO = [147, 197, 253];

function applyI18n() {
  document.documentElement.lang = lang;
  for (const element of document.querySelectorAll('[data-i18n]')) {
    element.textContent = t(element.dataset.i18n);
  }
  historyPanel.setAttribute('aria-label', t('history'));
  dial.setAttribute('aria-label', t('volume'));
  historyOpen.title = t('history');
}

function parseJson(data) {
  try {
    return JSON.parse(data);
  } catch {
    return null;
  }
}

function normalizeAudio(value) {
  if (!value || typeof value !== 'object') return { available: false, defaultId: null, devices: [], volume: 0, muted: false };
  const volume = Number(value.volume);
  return {
    available: Boolean(value.available),
    defaultId: value.defaultId ?? null,
    devices: Array.isArray(value.devices) ? value.devices : [],
    volume: Number.isFinite(volume) ? Math.min(1, Math.max(0, volume)) : 0,
    muted: Boolean(value.muted),
  };
}

function formatTime(value) {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '';
  const diff = Math.max(0, Date.now() - date.getTime());
  if (diff < 45_000) return t('now');
  if (diff < 90 * 60_000) return t('minutesAgo').replace('{n}', String(Math.round(diff / 60_000)));
  if (diff < 22 * 3_600_000) return t('hoursAgo').replace('{n}', String(Math.round(diff / 3_600_000)));
  const sameDay = date.toDateString() === new Date().toDateString();
  return date.toLocaleString(locale, sameDay
    ? { hour: '2-digit', minute: '2-digit' }
    : { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
}

function buildCard(notification, className) {
  const card = document.createElement('article');
  card.className = className;

  const head = document.createElement('div');
  head.className = 'card-head';
  const appName = document.createElement('span');
  appName.className = 'card-app';
  appName.textContent = notification.app ?? '';
  head.append(appName, buildTime(notification.time));

  const lines = document.createElement('div');
  lines.className = 'card-lines';
  for (const line of Array.isArray(notification.lines) ? notification.lines : []) {
    const paragraph = document.createElement('p');
    paragraph.textContent = String(line);
    lines.append(paragraph);
  }

  card.append(head, lines);
  return card;
}

function buildTime(value) {
  const time = document.createElement('time');
  time.className = 'card-time';
  time.dateTime = value ?? '';
  time.textContent = formatTime(value);
  return time;
}

// Older notifications: app name and time, then one line of text under it.
function buildRow(notification) {
  const row = document.createElement('article');
  row.className = 'row-card';
  const lines = Array.isArray(notification.lines) ? notification.lines.map(String) : [];
  const head = document.createElement('div');
  head.className = 'card-head';
  const app = document.createElement('span');
  app.className = 'card-app';
  app.textContent = notification.app ?? '';
  head.append(app, buildTime(notification.time));
  const text = document.createElement('p');
  text.className = 'row-text';
  const title = document.createElement('span');
  title.className = 'row-title';
  title.textContent = lines[0] ?? '';
  const rest = document.createElement('span');
  rest.className = 'row-rest';
  rest.textContent = lines.slice(1).join(' ');
  text.append(title, rest);
  row.append(head, text);
  return row;
}

function announce(notification) {
  const firstLine = Array.isArray(notification.lines) && notification.lines.length
    ? ` – ${notification.lines[0]}`
    : '';
  const message = `${t('announce')} ${notification.app ?? ''}${firstLine}`;
  announcer.textContent = '';
  requestAnimationFrame(() => { announcer.textContent = message; });
}

function vibrate() {
  if (typeof navigator.vibrate === 'function') {
    navigator.vibrate(100);
  }
}

function renderLatest(animate) {
  const notification = notifications[0];
  latest.hidden = !notification;
  latest.replaceChildren(...notifications.slice(0, VISIBLE).map((item, index) => {
    const entry = document.createElement('li');
    entry.append(index === 0 ? buildCard(item, 'card feed-card newest') : buildRow(item));
    return entry;
  }));
  if (notification) {
    if (animate) {
      latest.querySelector('.newest').classList.add('flash');
      vibrate();
      announce(notification);
    }
  } else {
    emptyText.textContent = live ? t('empty') : t('offline');
  }
  empty.hidden = Boolean(notification);
  fitLatest();
  revealParts([...latest.children]);
  // History only adds something once there are more notifications than the stage shows.
  historyOpen.hidden = notifications.length <= VISIBLE;
}

// Older rows that do not fit completely are hidden rather than cut in half.
function fitLatest() {
  const rows = [...latest.children];
  for (const row of rows) row.hidden = false;
  if (latest.hidden) return;
  const limit = latest.getBoundingClientRect().bottom + 0.5;
  for (const row of rows.slice(1)) {
    if (row.getBoundingClientRect().bottom > limit) row.hidden = true;
  }
}

function renderHistory() {
  historyList.replaceChildren(...notifications.map((notification) => {
    const item = document.createElement('li');
    item.append(buildCard(notification, 'card history-card'));
    return item;
  }));
  if (!notifications.length) closeHistory(false);
}

// The chain closing, as one continuous motion with no pause anywhere. From red, the halves
// first pull back a little (anticipation, turning yellow) and flow straight into an S-curve
// slide together; from connecting they are already pulled back and yellow, so only the slide
// plays (slow start, fastest in the middle, slow landing). From the fastest
// point the link tips onto the diagonal, turns green and the bar grows in, and a green scan
// line sweeps the screen.
const JOIN_MS = 1200;
const JOIN_STEPS = 48;
const YELLOW = [251, 191, 36];
const GREEN = [74, 222, 128];

const sCurve = (t) => t * t * (3 - 2 * t);
const clamp01 = (t) => Math.min(1, Math.max(0, t));
// 0 at t=0 and t=1, peaks early: the pull back, already moving at t=0, never holding still.
const pullBack = (t) => 16 * t * (1 - t) ** 3;
const mix = (from, to, k) => from.map((value, index) => Math.round(value + (to[index] - value) * k));

function playJoin() {
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const icon = linkBig.querySelector('.connection-icon');
  const left = icon.querySelector('.link-left');
  const right = icon.querySelector('.link-right');
  const bar = icon.querySelector('.link-bar');
  const startX = (part) => new DOMMatrix(getComputedStyle(part).transform).m41;
  const fromLeft = startX(left);
  const fromRight = startX(right);
  const fromColor = (getComputedStyle(icon).color.match(/\d+/g) ?? YELLOW).slice(0, 3).map(Number);
  // Connecting already did the pull back; only from red does the join include it.
  const anticipate = linkBig.dataset.state !== 'connecting';

  const leftFrames = [];
  const rightFrames = [];
  const iconFrames = [];
  const barFrames = [];
  for (let step = 0; step <= JOIN_STEPS; step += 1) {
    const t = step / JOIN_STEPS;
    const travel = sCurve(t);
    const back = anticipate ? 0.9 * pullBack(t) : 0;
    leftFrames.push({ transform: `translateX(${(fromLeft * (1 - travel) - back).toFixed(3)}px)` });
    rightFrames.push({ transform: `translateX(${(fromRight * (1 - travel) + back).toFixed(3)}px)` });
    // The turn starts at the fastest point of the slide and lands with it.
    const turn = sCurve(clamp01((t - 0.45) / 0.55));
    const warm = anticipate ? clamp01(t / 0.2) : 1;
    const color = turn > 0 ? mix(YELLOW, GREEN, turn) : mix(fromColor, YELLOW, warm);
    const glow = Math.sin(Math.PI * turn) * 0.9;
    iconFrames.push({
      opacity: 1,
      transform: `rotate(${(-45 * turn).toFixed(2)}deg)`,
      color: `rgb(${color.join(' ')})`,
      filter: `drop-shadow(0 0 ${(6 * glow).toFixed(2)}px rgba(74, 222, 128, ${glow.toFixed(2)}))`,
    });
    const grow = sCurve(clamp01((t - 0.45) / 0.4));
    barFrames.push({ opacity: grow, transform: `scaleX(${grow.toFixed(3)})` });
  }
  const timing = { duration: JOIN_MS, easing: 'linear' };
  left.animate(leftFrames, timing);
  right.animate(rightFrames, timing);
  icon.animate(iconFrames, timing);
  bar.animate(barFrames, timing);
}

// After the join: as the link turns green it shrinks away (slow start, fast end). From that point
// a ring of green light grows out of the middle as an ellipse shaped like the screen, slowing as
// it reaches the edges, its soft trail lingering and fading. Each part of the page fades in and
// scales up when the ring reaches it.
const SHRINK_AT = JOIN_MS * 0.62;
const SHRINK_MS = 520;
const RING_MS = 1500; // time for the ring's edge to grow to its full size
const RING_FADE_MS = 900;
const RING_STEPS = 30;
const RING_ASPECT = 1.35; // the ellipse is this much taller than wide (wider than tall in landscape)
const REVEAL_EASE = 'cubic-bezier(0.22, 1, 0.36, 1)';
const ringGrow = (t) => 1 - (1 - t) ** 3; // fast out of the middle, easing into the edges
const ringTimeFor = (size) => 1 - Math.cbrt(1 - clamp01(size)); // inverse of ringGrow

// When the ring started (performance.now() time); parts drawn while it grows, such as the cards
// rebuilt by the first state refresh, still wait for it.
let revealRingAt = -Infinity;
// The ring's final semi-axes in pixels: just past the screen corners.
let ringRadiusX = 1;
let ringRadiusY = 1;

function sizeRing() {
  const halfWidth = window.innerWidth / 2;
  const halfHeight = window.innerHeight / 2;
  const tall = halfHeight >= halfWidth ? RING_ASPECT : 1 / RING_ASPECT;
  ringRadiusX = Math.hypot(halfWidth, halfHeight / tall) * 1.06;
  ringRadiusY = ringRadiusX * tall;
  const ring = document.getElementById('sweep-ring');
  ring.style.width = `${2 * ringRadiusX}px`;
  ring.style.height = `${2 * ringRadiusY}px`;
  ring.style.margin = `${-ringRadiusY}px 0 0 ${-ringRadiusX}px`;
}

function revealParts(parts) {
  const now = performance.now();
  if (now > revealRingAt + RING_MS + 800) return;
  const halfWidth = window.innerWidth / 2;
  const halfHeight = window.innerHeight / 2;
  for (const part of parts) {
    if (!part || part.closest('[hidden]')) continue;
    const box = part.getBoundingClientRect();
    if (!box.height) continue;
    // How far out the ring must have grown to reach the part's centre (0 middle, 1 full size).
    const centreX = box.left + box.width / 2 - halfWidth;
    const centreY = box.top + box.height / 2 - halfHeight;
    const reach = ringTimeFor(Math.hypot(centreX / ringRadiusX, centreY / ringRadiusY)) * RING_MS;
    part.animate([
      { opacity: 0, transform: 'scale(0.92)' },
      { opacity: 1, transform: 'scale(1)' },
    ], { duration: 800, delay: revealRingAt + reach + 70 - now, easing: REVEAL_EASE, fill: 'backwards' });
  }
}

function revealApp() {
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const ringStart = SHRINK_AT + SHRINK_MS * 0.85;
  sizeRing();
  linkScreen.animate([
    { transform: 'scale(1)', opacity: 1 },
    { transform: 'scale(0)', opacity: 1, offset: 0.85 },
    { transform: 'scale(0)', opacity: 0 },
  ], { duration: SHRINK_MS, delay: SHRINK_AT, easing: 'cubic-bezier(0.55, 0, 1, 0.45)', fill: 'both' });

  const total = RING_MS + RING_FADE_MS;
  const frames = [];
  for (let step = 0; step <= RING_STEPS; step += 1) {
    const t = step / RING_STEPS;
    frames.push({ offset: (t * RING_MS) / total, transform: `scale(${ringGrow(t).toFixed(4)})`, opacity: 1 });
  }
  frames.push({ offset: 1, transform: 'scale(1)', opacity: 0, easing: 'ease-out' });
  frames[frames.length - 2].easing = 'ease-out';
  document.getElementById('sweep-ring').animate(frames, { duration: total, delay: ringStart });

  revealRingAt = performance.now() + ringStart;
  revealParts([
    document.querySelector('.topbar'),
    ...latest.children,
    document.getElementById('empty'),
    dial,
    outputOpen,
    muteButton,
    audioUnavailable,
  ]);
}

// One state for both link icons (the big one on the connection screen, the small one in the
// top bar) and for the page: the page only shows while live.
function setLinkState(state) {
  const text = t({ live: 'live', down: 'disconnected', connecting: 'connecting' }[state]);
  for (const button of [connection, linkBig]) {
    button.dataset.state = state;
    // Only a lost connection is tappable: it retries right away instead of waiting for the backoff.
    button.setAttribute('aria-disabled', String(state === 'live'));
    button.title = state === 'down' ? t('reconnect') : '';
  }
  connectionText.textContent = text;
  linkBigText.textContent = text;
  document.body.dataset.link = state;
}

function setLive(value) {
  const joined = value && !live;
  const wasLive = live;
  live = value;
  if (joined) {
    playJoin();
    revealApp();
  } else if (!value && wasLive) {
    closeOutputSheet(false);
    closeHistory(false);
    linkScreen.getAnimations().forEach((animation) => animation.cancel());
    linkScreen.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 420, easing: 'ease-out' });
  }
  setLinkState(value ? 'live' : 'down');
  if (!notifications.length) emptyText.textContent = value ? t('empty') : t('offline');
}

function openHistory() {
  if (!notifications.length) return;
  renderHistory();
  app.inert = true;
  historyPanel.classList.add('open');
  historyPanel.setAttribute('aria-hidden', 'false');
  historyClose.focus({ preventScroll: true });
}

function closeHistory(refocus = true) {
  if (!historyPanel.classList.contains('open')) return;
  app.inert = false;
  historyPanel.classList.remove('open');
  historyPanel.setAttribute('aria-hidden', 'true');
  if (refocus) historyOpen.focus({ preventScroll: true });
}

function deviceName(id) {
  const device = audio.devices.find((item) => item && item.id === id);
  return device ? (device.name ?? device.id) : '';
}

function renderAudio() {
  audioUnavailable.hidden = audio.available;
  audioControls.hidden = !audio.available;
  if (!audio.available) {
    audioSignature = '';
    outputList.replaceChildren();
    closeOutputSheet(false);
    return;
  }

  const devices = audio.devices.filter((device) => device && typeof device.id === 'string');
  const signature = devices.map((device) => `${device.id}\u0000${device.name ?? ''}`).join('\u0001');
  if (signature !== audioSignature) {
    audioSignature = signature;
    outputList.replaceChildren(...devices.map((device) => {
      const item = document.createElement('li');
      const option = document.createElement('button');
      option.type = 'button';
      option.className = 'output-option';
      option.dataset.id = device.id;
      const mark = document.createElement('span');
      mark.className = 'output-mark';
      mark.setAttribute('aria-hidden', 'true');
      const name = document.createElement('span');
      name.textContent = device.name ?? device.id;
      option.append(mark, name);
      item.append(option);
      return item;
    }));
  }
  const shownId = pendingAudioId ?? audio.defaultId;
  for (const option of outputList.querySelectorAll('.output-option')) {
    const current = option.dataset.id === shownId;
    option.classList.toggle('current', current);
    option.classList.toggle('pending', option.dataset.id === pendingAudioId);
    option.setAttribute('aria-current', String(current));
    option.disabled = Boolean(pendingAudioId);
  }
  outputName.textContent = deviceName(shownId) || '—';
  outputOpen.classList.toggle('pending', Boolean(pendingAudioId));

  const hasDefault = audio.defaultId !== null;
  dial.classList.toggle('disabled', !hasDefault);
  dial.setAttribute('aria-disabled', String(!hasDefault));
  muteButton.disabled = !hasDefault;
  // While the user turns the dial or a change is in flight, the dial is the source of truth.
  if (!volumeHeld && !volumeSending) volumeLevel = Math.round(audio.volume * 100);
  renderDial();
  muteLabel.textContent = t(audio.muted ? 'unmute' : 'mute');
  muteButton.setAttribute('aria-pressed', String(audio.muted));
  muteButton.title = muteLabel.textContent;
  muteButton.classList.toggle('muted', audio.muted);
  dial.classList.toggle('muted', audio.muted);
  dialCaption.textContent = t(audio.muted ? 'muted' : 'volume');
}

function buildDialTicks() {
  const ticks = [];
  for (let index = 0; index < DIAL_TICKS; index += 1) {
    const tick = document.createElementNS('http://www.w3.org/2000/svg', 'line');
    const major = index % 9 === 0 || index === DIAL_TICKS - 1;
    tick.setAttribute('x1', '100');
    tick.setAttribute('x2', '100');
    tick.setAttribute('y1', major ? '4' : '7');
    tick.setAttribute('y2', '17');
    const angle = -DIAL_SWEEP / 2 + (DIAL_SWEEP * index) / (DIAL_TICKS - 1);
    tick.setAttribute('transform', `rotate(${angle.toFixed(2)} 100 100)`);
    tick.setAttribute('class', major ? 'tick major' : 'tick');
    ticks.push(tick);
  }
  dialTicks.replaceChildren(...ticks);
}

function tickColor(index) {
  const mix = index / (DIAL_TICKS - 1);
  const channel = (from, to) => Math.round(from + (to - from) * mix);
  return `rgb(${channel(TICK_FROM[0], TICK_TO[0])} ${channel(TICK_FROM[1], TICK_TO[1])} ${channel(TICK_FROM[2], TICK_TO[2])})`;
}

function renderDial() {
  const lit = Math.round((volumeLevel / 100) * (DIAL_TICKS - 1));
  [...dialTicks.children].forEach((tick, index) => {
    const on = volumeLevel > 0 && index <= lit;
    tick.classList.toggle('on', on);
    tick.style.stroke = on ? tickColor(index) : '';
  });
  dialPointer.style.transform = `rotate(${(-DIAL_SWEEP / 2 + (DIAL_SWEEP * volumeLevel) / 100).toFixed(1)}deg)`;
  dial.style.setProperty('--level', String(volumeLevel / 100));
  volumeValue.textContent = String(volumeLevel);
  dial.setAttribute('aria-valuenow', String(volumeLevel));
  dial.setAttribute('aria-valuetext', `${volumeLevel}%`);
}

function setVolumeLevel(value) {
  const next = Math.min(100, Math.max(0, Math.round(value)));
  if (next === volumeLevel) return;
  volumeLevel = next;
  renderDial();
  sendVolume(volumeLevel / 100);
}

// Angle of a point around the dial centre: 0° at the top, clockwise positive, -180..180.
function dialAngle(event) {
  const box = dial.getBoundingClientRect();
  const dx = event.clientX - (box.left + box.width / 2);
  const dy = event.clientY - (box.top + box.height / 2);
  return { angle: (Math.atan2(dx, -dy) * 180) / Math.PI, distance: Math.hypot(dx, dy) / (box.width / 2) };
}

function levelFromAngle(angle) {
  const half = DIAL_SWEEP / 2;
  // In the bottom gap, stick to the end the user came from instead of jumping across.
  if (angle > half || angle < -half) return volumeLevel >= 50 ? 100 : 0;
  return ((angle + half) / DIAL_SWEEP) * 100;
}

function openOutputSheet() {
  if (!audio.available || outputOpen.disabled) return;
  app.inert = true;
  outputSheet.classList.add('open');
  outputSheet.setAttribute('aria-hidden', 'false');
  (outputList.querySelector('.output-option.current') ?? outputList.querySelector('.output-option'))?.focus({ preventScroll: true });
}

function closeOutputSheet(refocus = true) {
  if (!outputSheet.classList.contains('open')) return false;
  app.inert = false;
  outputSheet.classList.remove('open');
  outputSheet.setAttribute('aria-hidden', 'true');
  if (refocus) outputOpen.focus({ preventScroll: true });
  return true;
}

function showAudioError(key = 'audioError') {
  audioError.textContent = t(key);
  audioError.hidden = false;
  clearTimeout(audioErrorTimer);
  audioErrorTimer = setTimeout(() => { audioError.hidden = true; }, 4000);
}

function postJson(url, body) {
  return fetch(url, {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
    // A hung request would otherwise stall the volume queue silently.
    signal: AbortSignal.timeout(5000),
  }).then((response) => {
    if (!response.ok) throw new Error(String(response.status));
  });
}

async function selectDevice(deviceId) {
  if (pendingAudioId || deviceId === audio.defaultId) return;
  pendingAudioId = deviceId;
  audioError.hidden = true;
  renderAudio();
  try {
    await postJson('/api/audio/default', { deviceId });
    pendingAudioId = null;
    // Keep showing the chosen device until the confirming audio event re-renders the real default.
    audio.defaultId = deviceId;
    renderAudio();
  } catch {
    pendingAudioId = null;
    showAudioError();
    renderAudio();
  }
}

// Sends slider values one request at a time, always the latest: dragging must not pile up requests.
async function sendVolume(value) {
  queuedVolume = value;
  if (volumeSending) return;
  volumeSending = true;
  while (queuedVolume !== null) {
    const volume = queuedVolume;
    queuedVolume = null;
    try {
      await postJson('/api/audio/volume', { volume });
    } catch {
      showAudioError('volumeError');
    }
  }
  volumeSending = false;
  renderAudio();
}

async function toggleMute() {
  try {
    await postJson('/api/audio/volume', { muted: !audio.muted });
  } catch {
    showAudioError('volumeError');
  }
}

function applySnapshot(snapshot) {
  // A different instanceId means the PC restarted. Rebuild silently: no flash, no vibration.
  const restarted = instanceId !== null && snapshot.instanceId !== instanceId;
  instanceId = snapshot.instanceId ?? null;
  notifications = Array.isArray(snapshot.notifications) ? snapshot.notifications.slice(0, 5) : [];
  audio = normalizeAudio(snapshot.audio);
  pendingAudioId = null;
  if (restarted) closeHistory(false);
  renderLatest(false);
  renderHistory();
  renderAudio();
}

function applyNotification(notification) {
  notifications = [notification, ...notifications.filter((item) => String(item.id) !== String(notification.id))].slice(0, 5);
  renderLatest(true);
  renderHistory();
}

function applyUpdate(notification) {
  const index = notifications.findIndex((item) => String(item.id) === String(notification.id));
  if (index === -1) return;
  notifications[index] = notification;
  renderLatest(false);
  renderHistory();
}

function showUnpaired() {
  stopped = true;
  clearTimeout(reconnectTimer);
  reconnectTimer = 0;
  if (source) {
    source.close();
    source = null;
  }
  closeHistory(false);
  app.hidden = true;
  linkScreen.hidden = true;
  unpaired.hidden = false;
}

async function refresh() {
  if (stopped) return;
  if (refreshing) {
    refreshAgain = true;
    return;
  }
  refreshing = true;
  try {
    const response = await fetch('/api/state', { credentials: 'same-origin', cache: 'no-store' });
    if (response.status === 401) {
      showUnpaired();
      return;
    }
    if (!response.ok) throw new Error(String(response.status));
    applySnapshot(await response.json());
  } catch {
    // A failed state fetch only means "disconnected" when the stream is not alive either.
    if (!source || source.readyState !== EventSource.OPEN) setLive(false);
  } finally {
    refreshing = false;
    if (refreshAgain) {
      refreshAgain = false;
      refresh();
    }
  }
}

function scheduleReconnect() {
  if (stopped || reconnectTimer) return;
  reconnectTimer = setTimeout(async () => {
    reconnectTimer = 0;
    await refresh();
    if (!stopped) connectEvents();
  }, reconnectDelay);
  reconnectDelay = Math.min(reconnectDelay * 2, 30_000);
}

// Tap on the connection icon: drop any waiting retry and connect now.
function reconnectNow() {
  if (stopped || live) return;
  clearTimeout(reconnectTimer);
  reconnectTimer = 0;
  reconnectDelay = 2000;
  if (source) {
    source.close();
    source = null;
  }
  setLinkState('connecting');
  refresh().then(() => {
    if (!stopped) connectEvents();
  });
}

function connectEvents() {
  if (stopped || source) return;
  const stream = new EventSource('/api/events');
  source = stream;

  stream.addEventListener('open', () => {
    if (source !== stream) return;
    clearTimeout(reconnectTimer);
    reconnectTimer = 0;
    reconnectDelay = 2000;
    setLive(true);
    refresh();
  });
  stream.addEventListener('error', () => {
    if (source !== stream) return;
    setLive(false);
    // A non-200 answer (502 from tailscale serve, 401 after revocation) closes the
    // EventSource for good: only a fresh one can recover, so retry with backoff.
    if (stream.readyState === EventSource.CLOSED) {
      stream.close();
      source = null;
      scheduleReconnect();
    }
  });
  stream.addEventListener('notification', (event) => {
    const notification = parseJson(event.data);
    if (notification) applyNotification(notification);
  });
  stream.addEventListener('notification-update', (event) => {
    const notification = parseJson(event.data);
    if (notification) applyUpdate(notification);
  });
  stream.addEventListener('audio', (event) => {
    const value = parseJson(event.data);
    if (value) {
      audio = normalizeAudio(value);
      renderAudio();
    }
  });
  stream.addEventListener('reset', () => {
    // New instanceId on the PC: merge nothing, rebuild from the full state.
    refresh();
  });
}

function trackSwipe(element, onSwipe) {
  let startY = null;
  element.addEventListener('pointerdown', (event) => {
    if (event.pointerType === 'mouse' && event.button !== 0) return;
    startY = event.clientY;
  });
  // Listen on window: a swipe usually ends outside the element it started on.
  window.addEventListener('pointerup', (event) => {
    if (startY === null) return;
    const delta = event.clientY - startY;
    startY = null;
    onSwipe(delta);
  });
  window.addEventListener('pointercancel', () => { startY = null; });
}

let wakeLock = null;
async function keepAwake() {
  if (!('wakeLock' in navigator) || document.visibilityState !== 'visible' || wakeLock) return;
  try {
    wakeLock = await navigator.wakeLock.request('screen');
    wakeLock.addEventListener('release', () => { wakeLock = null; });
  } catch {
    wakeLock = null;
  }
}

function init() {
  applyI18n();

  new ResizeObserver(() => fitLatest()).observe(document.getElementById('stage'));
  buildDialTicks();
  renderDial();
  muteButton.addEventListener('click', toggleMute);

  dial.addEventListener('pointerdown', (event) => {
    if (dial.classList.contains('disabled')) return;
    if (event.pointerType === 'mouse' && event.button !== 0) return;
    const { angle, distance } = dialAngle(event);
    // The centre readout is a dead zone, so a tap there does not jump the volume.
    if (distance < 0.42) return;
    event.preventDefault();
    dial.setPointerCapture(event.pointerId);
    volumeHeld = true;
    dial.classList.add('held');
    setVolumeLevel(levelFromAngle(angle));
  });
  dial.addEventListener('pointermove', (event) => {
    if (!volumeHeld || !dial.hasPointerCapture(event.pointerId)) return;
    setVolumeLevel(levelFromAngle(dialAngle(event).angle));
  });
  const releaseVolume = () => {
    if (!volumeHeld) return;
    volumeHeld = false;
    dial.classList.remove('held');
    renderAudio();
  };
  dial.addEventListener('pointerup', releaseVolume);
  dial.addEventListener('pointercancel', releaseVolume);
  dial.addEventListener('keydown', (event) => {
    if (dial.classList.contains('disabled')) return;
    const steps = { ArrowUp: 2, ArrowRight: 2, ArrowDown: -2, ArrowLeft: -2, PageUp: 10, PageDown: -10 };
    if (event.key in steps) setVolumeLevel(volumeLevel + steps[event.key]);
    else if (event.key === 'Home') setVolumeLevel(0);
    else if (event.key === 'End') setVolumeLevel(100);
    else return;
    event.preventDefault();
  });

  outputOpen.addEventListener('click', openOutputSheet);
  document.getElementById('output-scrim').addEventListener('click', () => closeOutputSheet());
  outputList.addEventListener('click', (event) => {
    const option = event.target.closest('.output-option');
    if (!option || option.disabled) return;
    selectDevice(option.dataset.id);
    closeOutputSheet();
  });
  trackSwipe(document.getElementById('output-handle').parentElement, (delta) => {
    if (delta > 60) closeOutputSheet();
  });

  connection.addEventListener('click', reconnectNow);
  linkBig.addEventListener('click', reconnectNow);
  historyOpen.addEventListener('click', openHistory);
  historyClose.addEventListener('click', () => closeHistory());
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !closeOutputSheet()) closeHistory();
  });

  trackSwipe(document.getElementById('stage'), (delta) => {
    if (delta < -60) openHistory();
  });
  trackSwipe(historyBar, (delta) => {
    if (delta > 60) closeHistory();
  });
  trackSwipe(historyList, (delta) => {
    if (delta > 60 && historyList.scrollTop <= 0) closeHistory();
  });

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') keepAwake();
  });
  keepAwake();

  // Relative times go stale; refresh them quietly, without animation.
  setInterval(() => {
    if (!notifications.length) return;
    renderLatest(false);
    renderHistory();
  }, 60_000);

  refresh().then(() => {
    if (!stopped) connectEvents();
  });
}

init();
