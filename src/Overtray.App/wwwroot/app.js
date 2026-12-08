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
const deviceSelect = document.getElementById('audio-device');
const muteButton = document.getElementById('audio-mute');
const volumeSlider = document.getElementById('audio-volume');
const volumeValue = document.getElementById('audio-volume-value');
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

function applyI18n() {
  document.documentElement.lang = lang;
  for (const element of document.querySelectorAll('[data-i18n]')) {
    element.textContent = t(element.dataset.i18n);
  }
  historyPanel.setAttribute('aria-label', t('history'));
  volumeSlider.setAttribute('aria-label', t('volume'));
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
  const time = document.createElement('time');
  time.className = 'card-time';
  time.dateTime = notification.time ?? '';
  time.textContent = formatTime(notification.time);
  head.append(appName, time);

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
    const card = buildCard(item, index === 0 ? 'card feed-card newest' : 'card feed-card');
    if (index === 0) {
      const badge = document.createElement('span');
      badge.className = 'newest-badge';
      badge.textContent = t('newest');
      card.firstElementChild.insertBefore(badge, card.querySelector('.card-time'));
    }
    entry.append(card);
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
  // History only adds something once there are more notifications than the stage shows.
  historyOpen.hidden = notifications.length <= VISIBLE;
}

function renderHistory() {
  historyList.replaceChildren(...notifications.map((notification) => {
    const item = document.createElement('li');
    item.append(buildCard(notification, 'card history-card'));
    return item;
  }));
  if (!notifications.length) closeHistory(false);
}

function setLive(value) {
  live = value;
  connection.dataset.state = value ? 'live' : 'down';
  connectionText.textContent = value ? t('live') : t('disconnected');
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

function renderAudio() {
  audioUnavailable.hidden = audio.available;
  audioControls.hidden = !audio.available;
  if (!audio.available) {
    audioSignature = '';
    deviceSelect.replaceChildren();
    return;
  }

  const devices = audio.devices.filter((device) => device && typeof device.id === 'string');
  const signature = devices.map((device) => `${device.id}\u0000${device.name ?? ''}`).join('\u0001');
  if (signature !== audioSignature) {
    audioSignature = signature;
    deviceSelect.replaceChildren(...devices.map((device) => new Option(device.name ?? device.id, device.id)));
  }
  if (!pendingAudioId) deviceSelect.value = audio.defaultId ?? '';
  deviceSelect.disabled = Boolean(pendingAudioId);

  const hasDefault = audio.defaultId !== null;
  volumeSlider.disabled = !hasDefault;
  muteButton.disabled = !hasDefault;
  // While the user drags or a change is in flight, the slider is the source of truth.
  if (!volumeHeld && !volumeSending) volumeSlider.value = String(Math.round(audio.volume * 100));
  volumeValue.textContent = `${volumeSlider.value}%`;
  muteButton.textContent = t(audio.muted ? 'unmute' : 'mute');
  muteButton.classList.toggle('muted', audio.muted);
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
    // Keep showing the chosen device; the confirming audio event re-renders the real default.
    deviceSelect.disabled = false;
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

  deviceSelect.addEventListener('change', () => selectDevice(deviceSelect.value));
  muteButton.addEventListener('click', toggleMute);
  volumeSlider.addEventListener('input', () => {
    volumeValue.textContent = `${volumeSlider.value}%`;
    sendVolume(Number(volumeSlider.value) / 100);
  });
  volumeSlider.addEventListener('pointerdown', () => { volumeHeld = true; });
  const releaseVolume = () => {
    if (!volumeHeld) return;
    volumeHeld = false;
    renderAudio();
  };
  window.addEventListener('pointerup', releaseVolume);
  window.addEventListener('pointercancel', releaseVolume);

  historyOpen.addEventListener('click', openHistory);
  historyClose.addEventListener('click', () => closeHistory());
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape') closeHistory();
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
