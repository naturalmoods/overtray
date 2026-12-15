'use strict';

const STRINGS = {
  en: {
    connecting: 'Connecting…',
    live: 'Live',
    disconnected: 'Disconnected',
    empty: 'No notifications yet',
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
    muted: 'Muted',
    reconnect: 'Tap to reconnect',
    count: '{n} notifications',
    cleared: 'cleared',
    pcActions: 'PC',
    showDesktop: 'Show desktop',
    showWindows: 'Show the windows again',
    desktopError: 'Could not reach the desktop.',
    playPause: 'Play or pause',
    play: 'Play',
    pause: 'Pause',
    screenOff: 'Turn the screen off',
    brightness: 'Monitor brightness',
    screenIsOff: 'The screen is off',
    clearOnPc: 'Clear on PC',
    previousTrack: 'Previous track',
    nextTrack: 'Next track',
    mediaError: 'Could not reach the player.',
    network: 'Network, bytes per second down and up',
    clearError: 'Could not clear the notification on the PC.',
  },
};

const t = (key) => STRINGS.en[key] ?? key;

const app = document.getElementById('app');
const unpaired = document.getElementById('unpaired');
const connection = document.getElementById('connection');
const linkScreen = document.getElementById('link-screen');
const linkBig = document.getElementById('link-big');
const linkBigText = linkBig.querySelector('.sr-only');
const connectionText = connection.lastElementChild;
const empty = document.getElementById('empty');
const latest = document.getElementById('latest');
const historyOpen = document.getElementById('history-open');
const systemLoad = document.getElementById('system-load');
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
const detailSheet = document.getElementById('detail-sheet');
const detailPanel = detailSheet.querySelector('.sheet-panel');
const detailTitle = document.getElementById('detail-title');
const detailList = document.getElementById('detail-list');
const detailClear = document.getElementById('detail-clear');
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
// Colours come from the palette in style.css (6-digit hex variables), so a palette change reaches the animations too.
const cssColor = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
const rgbOf = (name) => cssColor(name).match(/[0-9a-f]{2}/gi).map((pair) => parseInt(pair, 16));
const TICK_FROM = rgbOf('--accent-solid');
const TICK_TO = rgbOf('--accent-2');

function applyI18n() {
  for (const element of document.querySelectorAll('[data-i18n]')) {
    element.textContent = t(element.dataset.i18n);
  }
  historyPanel.setAttribute('aria-label', t('history'));
  dial.setAttribute('aria-label', t('volume'));
  historyOpen.title = t('history');
  document.getElementById('net-reading').title = t('network');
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
  return date.toLocaleString('en-US', sameDay
    ? { hour: '2-digit', minute: '2-digit' }
    : { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
}

// Icon (when the PC has the app's logo), app name, how many notifications a group holds,
// "Cleared" once they are gone from the PC, time.
function buildHead(notification, group) {
  const head = document.createElement('div');
  head.className = 'card-head';
  if (/^[0-9a-f]{16}$/.test(notification.iconId ?? '')) {
    const icon = document.createElement('img');
    icon.className = 'card-icon';
    icon.src = `/api/icons/${notification.iconId}`;
    icon.alt = '';
    icon.addEventListener('error', () => icon.remove());
    head.append(icon);
  }
  const appName = document.createElement('span');
  appName.className = 'card-app';
  appName.textContent = notification.app ?? '';
  head.append(appName);
  if (group.count > 1) {
    const count = document.createElement('span');
    count.className = 'card-count';
    count.textContent = String(group.count);
    const spoken = document.createElement('span');
    spoken.className = 'sr-only';
    spoken.textContent = ` (${t('count').replace('{n}', String(group.count))})`;
    count.append(spoken);
    head.append(count);
  }
  if (group.dismissed) {
    const cleared = document.createElement('span');
    cleared.className = 'card-cleared';
    cleared.textContent = t('cleared');
    head.append(cleared);
  }
  head.append(buildTime(notification.time));
  return head;
}

// group: how many notifications of this app the card stands for, and whether all are cleared.
function buildCard(notification, className, group = { count: 1, dismissed: Boolean(notification.dismissed) }) {
  const card = document.createElement('article');
  card.className = className;
  card.classList.toggle('dismissed', group.dismissed);
  const head = buildHead(notification, group);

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
function buildRow(notification, group) {
  const row = document.createElement('article');
  row.className = 'row-card';
  row.classList.toggle('dismissed', group.dismissed);
  const lines = Array.isArray(notification.lines) ? notification.lines.map(String) : [];
  const head = buildHead(notification, group);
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

// The notifications of one app together; groups in the order of their newest notification.
function groupByApp(list) {
  const groups = new Map();
  for (const item of list) {
    const app = item.app ?? '';
    if (!groups.has(app)) groups.set(app, []);
    groups.get(app).push(item);
  }
  return [...groups.values()];
}

function renderLatest(animate) {
  const notification = notifications[0];
  const groups = groupByApp(notifications);
  latest.hidden = !notification;
  latest.replaceChildren(...groups.map((items, index) => {
    const entry = document.createElement('li');
    const group = { count: items.length, dismissed: items.every((item) => item.dismissed) };
    const element = index === 0 ? buildCard(items[0], 'card feed-card newest', group) : buildRow(items[0], group);
    // More than one notification: one or two sheets peek out below, like a little pile.
    if (items.length > 1) entry.dataset.stack = items.length > 2 ? '2' : '1';
    // A tap opens the full text of every notification of this app.
    element.dataset.app = items[0].app ?? '';
    element.tabIndex = 0;
    element.setAttribute('role', 'button');
    element.setAttribute('aria-haspopup', 'dialog');
    entry.append(element);
    return entry;
  }));
  if (notification && animate) {
    latest.scrollTop = 0;
    latest.querySelector('.newest').classList.add('flash');
    vibrate();
    announce(notification);
  }
  empty.hidden = Boolean(notification);
  fitLatest();
  revealParts([...latest.children]);
  // History only adds something when a notification does not have a card of its own on the stage.
  historyOpen.hidden = notifications.length <= groups.length;
  if (detailSheet.classList.contains('open')) renderDetail();
}

// A list longer than its space scrolls inside it, with a fade at the bottom while more is below.
function fitLatest() {
  const scrolls = latest.scrollHeight > latest.clientHeight + 1;
  latest.classList.toggle('scrolls', scrolls);
  latest.classList.toggle('more', scrolls && latest.scrollTop + latest.clientHeight < latest.scrollHeight - 1);
}

let detailApp = '';
let detailOpener = null;

function renderDetail() {
  const items = notifications.filter((item) => (item.app ?? '') === detailApp);
  if (!items.length) {
    closeDetail(false);
    return;
  }
  detailTitle.textContent = detailApp;
  detailClear.hidden = !items.some(isClearable);
  detailList.replaceChildren(...items.map((item) => {
    const entry = document.createElement('li');
    entry.append(buildCard(item, 'card history-card'));
    return entry;
  }));
}

// Still on the PC, and a real notification rather than an "N more" summary (negative id).
const isClearable = (item) => !item.dismissed && Number(item.id) >= 0;

// The PC removes them; the dismissed events that follow dim them here.
async function clearDetail() {
  const ids = notifications.filter((item) => (item.app ?? '') === detailApp && isClearable(item)).map((item) => item.id);
  detailClear.disabled = true;
  try {
    await Promise.all(ids.map((id) => postJson(`/api/notifications/${encodeURIComponent(id)}/clear`, {})));
    vibrate();
    closeDetail();
  } catch {
    announcer.textContent = t('clearError');
  } finally {
    detailClear.disabled = false;
  }
}

function openDetail(card) {
  detailApp = card.dataset.app;
  detailOpener = card;
  renderDetail();
  detailList.scrollTop = 0;
  openSheet(detailSheet, detailPanel);
}

function closeDetail(refocus = true) {
  // The card that opened the sheet is gone when the feed was redrawn meanwhile.
  return closeSheet(detailSheet, refocus && detailOpener?.isConnected ? detailOpener : null);
}

function renderHistory() {
  historyList.replaceChildren(...notifications.map((notification) => {
    const item = document.createElement('li');
    item.append(buildCard(notification, 'card history-card'));
    return item;
  }));
  if (!notifications.length) closeHistory(false);
}

// The chain closing. Connecting is the only slow part: the halves wait pulled back, drifting
// and pulsing. On connect everything is quick and overlapping, with no pause between steps:
// the halves slide fast into each other, the turn onto the diagonal (going green, the bar filling
// in) starts while they are still sliding, and the shrink and the light start while it turns.
// From red the halves first snap back and turn yellow, flowing straight into the slide.
const PULL_MS = 200;
const SLIDE_MS = 320;
const TURN_AT = 0.55; // share of the slide after which the turn starts
const TURN_MS = 400;
const SHRINK_AT_TURN = 0.45; // share of the turn after which the shrink starts
const SLIDE_EASE = 'cubic-bezier(0.7, 0, 0.3, 1)';
const TURN_EASE = 'cubic-bezier(0.6, 0, 0.4, 1)';
const PULLED = 4;

const clamp01 = (t) => Math.min(1, Math.max(0, t));

// Plays the join on the big link and returns when the shrink should start, in ms
// (0 with reduced motion).
function playJoin() {
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return 0;
  const icon = linkBig.querySelector('.connection-icon');
  const left = icon.querySelector('.link-left');
  const right = icon.querySelector('.link-right');
  const bar = icon.querySelector('.link-bar');
  const spark = icon.querySelector('.link-spark');
  const startX = (part) => new DOMMatrix(getComputedStyle(part).transform).m41;
  const fromColor = getComputedStyle(icon).color;
  const warn = cssColor('--warn');
  const good = cssColor('--good');
  const glow = rgbOf('--good').join(', ');
  const fromRed = linkBig.dataset.state !== 'connecting';
  const slideAt = fromRed ? PULL_MS * 0.75 : 0;
  const turnAt = slideAt + SLIDE_MS * TURN_AT;

  for (const [part, sign] of [[left, -1], [right, 1]]) {
    const from = startX(part);
    if (fromRed) {
      // Snap back, already speeding up into the slide at the end.
      part.animate([
        { transform: `translateX(${from}px)` },
        { transform: `translateX(${sign * PULLED}px)` },
      ], { duration: slideAt, easing: 'cubic-bezier(0.3, 0.6, 0.6, 1)' });
    }
    part.animate([
      { transform: `translateX(${fromRed ? sign * PULLED : from}px)` },
      { transform: 'translateX(0px)' },
    ], { duration: SLIDE_MS, delay: slideAt, easing: SLIDE_EASE, fill: 'backwards' });
  }

  if (fromRed) {
    icon.animate([{ color: fromColor }, { color: warn }], { duration: slideAt, fill: 'forwards' });
    spark.animate([{ opacity: 1 }, { opacity: 0 }], { duration: slideAt });
  }
  if (!fromRed) icon.animate([{ color: warn }, { color: warn }], { duration: turnAt });
  icon.animate([
    { transform: 'rotate(0deg)', filter: `drop-shadow(0 0 0 rgba(${glow}, 0))` },
    { transform: 'rotate(-45deg)', filter: `drop-shadow(0 0 8px rgba(${glow}, 0.7))` },
  ], { duration: TURN_MS, delay: turnAt, easing: TURN_EASE, fill: 'both' });
  icon.animate([{ color: warn }, { color: good }], { duration: TURN_MS, delay: turnAt, easing: TURN_EASE, fill: 'forwards' });
  bar.animate([
    { opacity: 0, transform: 'scaleX(0)' },
    { opacity: 1, transform: 'scaleX(1)' },
  ], { duration: TURN_MS * 0.7, delay: turnAt - 40, easing: 'cubic-bezier(0.2, 0.9, 0.3, 1)', fill: 'backwards' });
  return turnAt + TURN_MS * SHRINK_AT_TURN;
}

// After the join: as the link turns green it shrinks away (slow start, fast end). From that point
// a ring of green light grows out of the middle as a soft circle, slowing as
// it reaches the edges, its soft trail lingering and fading. Each part of the page fades in and
// scales up when the ring reaches it.
const SHRINK_MS = 440;
const RING_MS = 1100; // time for the light to grow to its full size
const RING_FADE_MS = 900;
const RING_STEPS = 30;
const REVEAL_EASE = 'cubic-bezier(0.22, 1, 0.36, 1)';
const ringGrow = (t) => 1 - (1 - t) ** 2; // quick out of the middle, a light ease at the edges
const ringTimeFor = (size) => 1 - Math.sqrt(1 - clamp01(size)); // inverse of ringGrow

// When the ring started (performance.now() time); parts drawn while it grows, such as the cards
// rebuilt by the first state refresh, still wait for it.
let revealRingAt = -Infinity;
// The light circle's final radius in pixels: just past the screen corners.
let ringRadius = 1;

function sizeRing() {
  // The soft edge must clear the corners before the mask is dropped.
  ringRadius = Math.hypot(window.innerWidth / 2, window.innerHeight / 2) + REVEAL_FEATHER;
  const ring = document.getElementById('sweep-ring');
  ring.style.width = `${2 * ringRadius}px`;
  ring.style.height = `${2 * ringRadius}px`;
  ring.style.margin = `${-ringRadius}px 0 0 ${-ringRadius}px`;
}

const REVEAL_FEATHER = 110; // px of soft edge on the circular mask
const REVEAL_GAP = 70; // ms at least between two parts sliding in

function revealParts(parts) {
  const now = performance.now();
  if (now > revealRingAt + RING_MS + 800) return;
  const halfWidth = window.innerWidth / 2;
  const halfHeight = window.innerHeight / 2;
  const timed = [];
  for (const part of parts) {
    if (!part || part.closest('[hidden]')) continue;
    const box = part.getBoundingClientRect();
    if (!box.height) continue;
    // When the circle's soft edge reaches the part's centre.
    const centreX = box.left + box.width / 2 - halfWidth;
    const centreY = box.top + box.height / 2 - halfHeight;
    const distance = Math.hypot(centreX, centreY) + REVEAL_FEATHER * 0.5;
    timed.push({ part, reach: ringTimeFor(distance / ringRadius) * RING_MS });
  }
  // Staggered: in the order the circle reaches them, never two at once.
  timed.sort((a, b) => a.reach - b.reach);
  let last = -Infinity;
  for (const item of timed) {
    const reach = Math.max(item.reach, last + REVEAL_GAP);
    last = reach;
    item.part.animate([
      { opacity: 0, transform: 'translateY(22px)' },
      { opacity: 1, transform: 'translateY(0)' },
    ], { duration: 650, delay: revealRingAt + reach - now, easing: REVEAL_EASE, fill: 'backwards' });
  }
}

function revealApp(shrinkAt) {
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  // The light starts while the link is still shrinking.
  const ringStart = shrinkAt + SHRINK_MS * 0.5;
  sizeRing();
  linkScreen.animate([
    { transform: 'scale(1)', opacity: 1 },
    { transform: 'scale(0)', opacity: 1, offset: 0.85 },
    { transform: 'scale(0)', opacity: 0 },
  ], { duration: SHRINK_MS, delay: shrinkAt, easing: 'cubic-bezier(0.55, 0, 1, 0.45)', fill: 'both' });

  // The same growth drives the green glow and the page's circular mask, so the glow sits on the
  // mask's soft edge.
  const total = RING_MS + RING_FADE_MS;
  const glow = [];
  const mask = [];
  for (let step = 0; step <= RING_STEPS; step += 1) {
    const t = step / RING_STEPS;
    const grow = ringGrow(t);
    glow.push({ offset: (t * RING_MS) / total, transform: `scale(${grow.toFixed(4)})`, opacity: 1 });
    mask.push({ '--reveal-r': `${(grow * ringRadius).toFixed(1)}px` });
  }
  glow.push({ offset: 1, transform: 'scale(1)', opacity: 0, easing: 'ease-out' });
  glow[glow.length - 2].easing = 'ease-out';
  document.getElementById('sweep-ring').animate(glow, { duration: total, delay: ringStart });
  app.style.setProperty('--reveal-feather', `${REVEAL_FEATHER}px`);
  app.classList.add('revealing');
  const masking = app.animate(mask, { duration: RING_MS, delay: ringStart, fill: 'backwards' });
  masking.finished.then(() => app.classList.remove('revealing'), () => {});

  revealRingAt = performance.now() + ringStart;
  revealParts([
    document.querySelector('.topbar'),
    ...latest.children,
    document.getElementById('empty'),
    dial,
    brightnessRow,
    audioUnavailable,
  ]);
}

// One state for both link icons (the big one on the connection screen, the small one in the
// top bar) and for the page: the page only shows while live.
function setLinkState(state) {
  // Leftover join and reveal animations (some hold their end state) must not cover the new state.
  if (state !== 'live') {
    for (const animation of linkBig.getAnimations({ subtree: true })) animation.cancel();
    for (const animation of app.getAnimations()) animation.cancel();
    app.classList.remove('revealing');
  }
  const text = t({ live: 'live', down: 'disconnected', connecting: 'connecting' }[state]);
  connection.dataset.state = state;
  linkBig.dataset.state = state;
  // Tapping the big link retries right away instead of waiting for the backoff. The small one in
  // the top bar is only seen while live, so it is a plain status icon.
  linkBig.setAttribute('aria-disabled', String(state === 'live'));
  linkBig.title = state === 'down' ? t('reconnect') : '';
  connectionText.textContent = text;
  linkBigText.textContent = text;
  document.body.dataset.link = state;
}

// PC load in the top bar and the track the PC plays, asked for only while the page is live and
// on screen.
const LOAD_POLL_MS = 2000;
let loadTimer = 0;
let loadBusy = false;

async function pollLoad() {
  clearTimeout(loadTimer);
  if (loadBusy || !live || document.hidden) return;
  loadBusy = true;
  await Promise.all([readLoad(), readMedia()]);
  loadBusy = false;
  if (live && !document.hidden) loadTimer = setTimeout(pollLoad, LOAD_POLL_MS);
}

const nowPlaying = document.getElementById('now-playing');
const npArt = document.getElementById('np-art');
const npPlay = document.getElementById('np-play');

async function readMedia() {
  try {
    const response = await fetch('/api/media', { credentials: 'same-origin', cache: 'no-store' });
    if (!response.ok) return;
    const track = await response.json();
    nowPlaying.hidden = !track?.title;
    if (nowPlaying.hidden) return;
    document.getElementById('np-title').textContent = String(track.title);
    document.getElementById('np-artist').textContent = String(track.artist ?? '');
    const art = /^[0-9a-f]{16}$/.test(track.art ?? '') ? `/api/media/art/${track.art}` : '';
    if (npArt.getAttribute('src') !== art) {
      npArt.hidden = !art;
      if (art) npArt.src = art;
      else npArt.removeAttribute('src');
    }
    showOn(npPlay, Boolean(track.playing));
    showOn(pcPlayPause, Boolean(track.playing));
  } catch {
    // Offline for a moment: keep the last track.
  }
}

// Bytes per second, short: 0K, 840K, 1.2M, 35M, 1.1G.
function formatRate(bytes) {
  const short = (value, unit) => `${value < 10 ? value.toFixed(1).replace(/\.0$/, '') : Math.round(value)}${unit}`;
  if (bytes >= 1e9) return short(bytes / 1e9, 'G');
  if (bytes >= 1e6) return short(bytes / 1e6, 'M');
  return `${Math.round(bytes / 1e3)}K`;
}

async function readLoad() {
  try {
    const response = await fetch('/api/system', { credentials: 'same-origin', cache: 'no-store' });
    const load = response.ok ? await response.json() : null;
    const percent = (value) => (Number.isFinite(value) ? String(Math.round(value * 100)) : null);
    const cpu = percent(load?.cpu);
    const memory = percent(load?.memory);
    if (cpu !== null && memory !== null) {
      document.getElementById('cpu-load').textContent = cpu;
      document.getElementById('memory-load').textContent = memory;
      systemLoad.hidden = false;
    }
    // GPU is null where the driver has no GPU counters.
    const gpu = percent(load?.gpu);
    document.getElementById('gpu-reading').hidden = gpu === null;
    if (gpu !== null) document.getElementById('gpu-load').textContent = gpu;
    const net = Number.isFinite(load?.down) && Number.isFinite(load?.up);
    document.getElementById('net-reading').hidden = !net;
    if (net) document.getElementById('net-load').textContent = `↓${formatRate(load.down)} ↑${formatRate(load.up)}`;
  } catch {
    // Offline for a moment: keep the last values, the event stream reports the link itself.
  }
}

function setupNowPlaying() {
  npArt.addEventListener('error', () => { npArt.hidden = true; });
  for (const button of nowPlaying.querySelectorAll('.np-button')) {
    button.addEventListener('click', () => {
      postJson(`/api/pc/${button.dataset.action}`, {}).then(() => {
        vibrate();
        if (button === npPlay) showOn(npPlay, !npPlay.hasAttribute('data-on'));
        // The player takes a moment to switch tracks; then show the new one.
        setTimeout(readMedia, 400);
      }, () => {
        announcer.textContent = t('mediaError');
      });
    });
  }
}

function setLive(value) {
  const joined = value && !live;
  const wasLive = live;
  live = value;
  syncMeter();
  if (joined) {
    pollLoad();
    revealApp(playJoin());
  } else if (!value && wasLive) {
    closePcMenu(false);
    closeOutputSheet(false);
    closeDetail(false);
    closeHistory(false);
    linkScreen.getAnimations().forEach((animation) => animation.cancel());
    linkScreen.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 420, easing: 'ease-out' });
  }
  setLinkState(value ? 'live' : 'down');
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
  syncMeter();
  audioUnavailable.hidden = audio.available;
  audioControls.hidden = !audio.available;
  outputOpen.disabled = !audio.available;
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
  if (audio.muted) setBeatTarget(0);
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

// ---------- Level meter: the dial breathes with what the PC plays ----------
// The lit ticks reach outwards with the level, up to twice their length, each swaying at its own
// pace and fading as it stretches; the halo swells a little. Fast to rise, slower to fall, so it
// flows instead of flickering, even though the readings arrive only ~20 times a second.
const TICK_INNER = 17; // viewBox y of a tick's inner end (the ring is 200 wide)
const TICK_STRETCH_FADE = 0.55; // opacity lost at full stretch
const BEAT_RISE_MS = 50;
const BEAT_FALL_MS = 180;
const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
// Below this the meter counts as quiet: background hiss must not be blown up to full pulses.
const METER_FLOOR = 0.05;
let meter = null;
let meterPeak = METER_FLOOR;
let beat = 0;
let beatTarget = 0;
let beatFrame = 0;
let beatAt = 0;

function syncMeter() {
  const wanted = live && !document.hidden && audio.available && !reducedMotion.matches;
  if (wanted && !meter) {
    meter = new EventSource('/api/meter');
    meter.addEventListener('message', (event) => {
      const level = Number(event.data) / 100;
      if (!Number.isFinite(level)) return;
      // Auto gain: each reading is measured against the recent loudest one (fading ~10% a second
      // at 20 readings a second), so quiet and loud music both pulse over the whole range.
      meterPeak = Math.max(level, meterPeak * 0.995, METER_FLOOR);
      setBeatTarget(Math.min(1, Math.max(0, level / meterPeak)));
    });
  } else if (!wanted && meter) {
    meter.close();
    meter = null;
    setBeatTarget(0);
  }
}

function setBeatTarget(level) {
  beatTarget = audio.muted ? 0 : level;
  if (beatFrame || (beatTarget === 0 && beat === 0)) return;
  beatAt = performance.now();
  beatFrame = requestAnimationFrame(stepBeat);
}

function stepBeat(now) {
  const elapsed = Math.min(100, now - beatAt);
  beatAt = now;
  const tau = beatTarget > beat ? BEAT_RISE_MS : BEAT_FALL_MS;
  beat += (beatTarget - beat) * (1 - Math.exp(-elapsed / tau));
  // Keeps running while there is sound: the sway moves even between two readings.
  const silent = beatTarget === 0 && beat < 0.002;
  if (silent) beat = 0;
  paintBeat(now);
  beatFrame = silent ? 0 : requestAnimationFrame(stepBeat);
}

function paintBeat(now = performance.now()) {
  dial.style.setProperty('--beat', beat.toFixed(3));
  const time = now / 1000;
  [...dialTicks.children].forEach((tick, index) => {
    const outer = tick.classList.contains('major') ? 4 : 7;
    let stretch = 0; // 0 = own length, 1 = twice as long
    if (beat > 0 && tick.classList.contains('on')) {
      // Own pace and phase per tick, so the ring ripples instead of moving as one block.
      const sway = 0.5 + 0.5 * Math.sin(time * (2.3 + (index % 7) * 0.45) + index * 1.7);
      stretch = beat * (0.35 + 0.65 * sway);
    }
    tick.setAttribute('y1', (outer - stretch * (TICK_INNER - outer)).toFixed(2));
    tick.style.strokeOpacity = stretch > 0 ? (1 - stretch * TICK_STRETCH_FADE).toFixed(3) : '';
  });
}

function renderDial() {
  const lit = Math.round((volumeLevel / 100) * (DIAL_TICKS - 1));
  [...dialTicks.children].forEach((tick, index) => {
    const on = volumeLevel > 0 && index <= lit;
    tick.classList.toggle('on', on);
    tick.style.stroke = on ? tickColor(index) : '';
  });
  if (beat > 0) paintBeat();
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

// Level under a point of the ring; below 0 or above 100 in the bottom gap.
const levelAt = (angle) => ((angle + DIAL_SWEEP / 2) / DIAL_SWEEP) * 100;

// A drag turns the dial by how far the finger moved, clamped at the ends, instead of following
// the finger's position: dragging past an end and around the bottom gap must not jump the
// volume from one end of the scale to the other.
let dragAngle = 0;
let dragLevel = 0;

function dragDial(angle, distance) {
  const turn = ((angle - dragAngle + 540) % 360) - 180;
  dragAngle = angle;
  // Through the centre the angle flips; ignore that part of the move.
  if (distance < 0.42) return;
  dragLevel = Math.min(100, Math.max(0, dragLevel + (turn / DIAL_SWEEP) * 100));
  setVolumeLevel(dragLevel);
}

function openSheet(sheet, focusTarget) {
  app.inert = true;
  sheet.classList.add('open');
  sheet.setAttribute('aria-hidden', 'false');
  focusTarget?.focus({ preventScroll: true });
}

function closeSheet(sheet, focusTarget) {
  if (!sheet.classList.contains('open')) return false;
  app.inert = false;
  sheet.classList.remove('open');
  sheet.setAttribute('aria-hidden', 'true');
  focusTarget?.focus({ preventScroll: true });
  return true;
}

function openOutputSheet() {
  if (!audio.available || outputOpen.disabled) return;
  openSheet(outputSheet, outputList.querySelector('.output-option.current') ?? outputList.querySelector('.output-option'));
}

function closeOutputSheet(refocus = true) {
  // The circle that opened it has folded away; focus goes back to the menu's own button.
  return closeSheet(outputSheet, refocus ? pcToggle : null);
}

function showAudioError(key = 'audioError') {
  audioError.textContent = t(key);
  audioError.hidden = false;
  clearTimeout(audioErrorTimer);
  audioErrorTimer = setTimeout(() => { audioError.hidden = true; }, 4000);
}

// ---------- PC menu: gooey morph from a small circle in the top bar ----------
const pcMenu = document.getElementById('pc-menu');
const pcToggle = document.getElementById('pc-toggle');
const pcSatellites = [...pcMenu.querySelectorAll('.pc-sat')];
const pcBrightness = document.getElementById('pc-brightness');
const brightnessRow = document.getElementById('brightness-row');
let brightnessQueued = null;
let brightnessSending = false;
const pcDesktop = pcMenu.querySelector('[data-action="desktop"]');
const pcPlayPause = pcMenu.querySelector('[data-action="play-pause"]');
const pcScreenOff = pcMenu.querySelector('[data-action="screen-off"]');

// While the displays are off the circle is faded and cannot be pressed: a mouse move or a key
// brings them back, not the phone.
function showScreenOn(on) {
  pcScreenOff.disabled = !on;
  pcScreenOff.querySelector('.sr-only').textContent = t(on ? 'screenOff' : 'screenIsOff');
}

// A two-state circle shows what a press will do; its label follows.
function showOn(button, on, animate = false) {
  if (button.hasAttribute('data-on') === on) return;
  button.toggleAttribute('data-on', on);
  button.querySelector('.sr-only').textContent = t(on ? button.dataset.labelOn : button.dataset.labelOff);
  if (!animate) return;
  button.classList.remove('swapped');
  requestAnimationFrame(() => button.classList.add('swapped'));
}

// Asked each time the menu opens: the PC may have changed meanwhile.
async function readPcState() {
  try {
    const response = await fetch('/api/pc/state', { credentials: 'same-origin', cache: 'no-store' });
    if (!response.ok) return;
    const state = await response.json();
    showOn(pcPlayPause, Boolean(state.playing));
    showOn(pcDesktop, Boolean(state.desktopShown));
    showScreenOn(state.screenOn !== false);
    brightnessRow.hidden = typeof state.brightness !== 'number';
    if (!brightnessRow.hidden && !brightnessSending) pcBrightness.value = String(state.brightness);
  } catch {
    // Offline: the circles keep the last known state.
  }
}

function setPcMenu(open) {
  pcMenu.classList.toggle('open', open);
  document.body.classList.toggle('pc-open', open);
  pcToggle.setAttribute('aria-expanded', String(open));
  for (const button of pcSatellites) button.inert = !open;
  if (open) readPcState();
}

// DDC/CI takes a while per monitor: only the latest value waits while one is on its way.
async function sendBrightness() {
  if (brightnessSending) return;
  brightnessSending = true;
  while (brightnessQueued !== null) {
    const value = brightnessQueued;
    brightnessQueued = null;
    try {
      await postJson('/api/pc/brightness', { value });
    } catch {
      // Offline or the monitors did not answer: the next move tries again.
    }
  }
  brightnessSending = false;
}

function closePcMenu(refocus = true) {
  if (!pcMenu.classList.contains('open')) return false;
  setPcMenu(false);
  if (refocus && pcMenu.contains(document.activeElement)) pcToggle.focus({ preventScroll: true });
  return true;
}

function setupPcMenu() {
  pcBrightness.addEventListener('input', () => {
    brightnessQueued = Number(pcBrightness.value);
    sendBrightness();
  });
  pcToggle.addEventListener('click', () => setPcMenu(!pcMenu.classList.contains('open')));
  // A tap anywhere else folds the circles back in.
  document.addEventListener('pointerdown', (event) => {
    if (pcMenu.contains(event.target) || !closePcMenu(false)) return;
    // That tap only folds the menu; it must not also open the card under the finger.
    document.addEventListener('click', (click) => {
      click.stopPropagation();
      click.preventDefault();
    }, { capture: true, once: true });
  });

  outputOpen.addEventListener('click', () => {
    closePcMenu(false);
    openOutputSheet();
  });

  for (const button of pcSatellites) {
    if (!button.dataset.action) continue;
    button.addEventListener('click', () => {
      postJson(`/api/pc/${button.dataset.action}`, {}).then(() => {
        vibrate();
        // A two-state circle flips its icon first and stays a moment, so the press shows what it did.
        const flips = button.hasAttribute('data-label-on');
        if (flips) showOn(button, !button.hasAttribute('data-on'), true);
        if (button === pcScreenOff) showScreenOn(false);
        setTimeout(() => closePcMenu(), flips || button === pcScreenOff ? 650 : 250);
      }, () => {
        button.classList.remove('nudge');
        requestAnimationFrame(() => button.classList.add('nudge'));
        announcer.textContent = t('desktopError');
      });
    });
    button.addEventListener('animationend', () => button.classList.remove('nudge', 'swapped'));
  }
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

function applyDismissed(id) {
  const notification = notifications.find((item) => String(item.id) === String(id));
  if (!notification || notification.dismissed) return;
  notification.dismissed = true;
  renderLatest(false);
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
  closeOutputSheet(false);
  closeDetail(false);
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
    if (!notification) return;
    applyNotification(notification);
    lightUp();
  });
  stream.addEventListener('notification-dismissed', (event) => {
    const value = parseJson(event.data);
    if (value) applyDismissed(value.id);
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

// Evenings the page dims itself after a quiet minute; a tap or a new notification lights it again.
// A web page cannot lower the phone's backlight, so this is a near-black layer over everything.
const NIGHT_FROM_HOUR = 21;
const NIGHT_TO_HOUR = 7;
const NIGHT_IDLE_MS = 60_000;
let lastActivity = Date.now();

const isNight = (hour) => hour >= NIGHT_FROM_HOUR || hour < NIGHT_TO_HOUR;

function lightUp() {
  lastActivity = Date.now();
  document.body.classList.remove('dimmed');
}

function setupNightShade() {
  // The tap lands on the shade itself, so it only lights the page and opens nothing beneath.
  document.addEventListener('pointerdown', lightUp, { capture: true });
  setInterval(() => {
    if (isNight(new Date().getHours()) && Date.now() - lastActivity >= NIGHT_IDLE_MS) {
      document.body.classList.add('dimmed');
    }
  }, 5000);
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
  latest.addEventListener('scroll', fitLatest, { passive: true });
  buildDialTicks();
  renderDial();
  muteButton.addEventListener('click', toggleMute);

  dial.addEventListener('pointerdown', (event) => {
    if (dial.classList.contains('disabled')) return;
    if (event.pointerType === 'mouse' && event.button !== 0) return;
    const { angle, distance } = dialAngle(event);
    // The centre readout and the bottom gap are dead zones, so a tap there does not jump the volume.
    const level = levelAt(angle);
    if (distance < 0.42 || level < 0 || level > 100) return;
    event.preventDefault();
    dial.setPointerCapture(event.pointerId);
    volumeHeld = true;
    dial.classList.add('held');
    dragAngle = angle;
    dragLevel = level;
    setVolumeLevel(level);
  });
  dial.addEventListener('pointermove', (event) => {
    if (!volumeHeld || !dial.hasPointerCapture(event.pointerId)) return;
    const { angle, distance } = dialAngle(event);
    dragDial(angle, distance);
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

  linkBig.addEventListener('click', reconnectNow);
  setupPcMenu();
  setupNowPlaying();
  historyOpen.addEventListener('click', openHistory);
  historyClose.addEventListener('click', () => closeHistory());
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !closePcMenu() && !closeOutputSheet() && !closeDetail()) closeHistory();
  });

  latest.addEventListener('click', (event) => {
    const card = event.target.closest('[data-app]');
    if (card) openDetail(card);
  });
  latest.addEventListener('keydown', (event) => {
    const card = event.target.closest('[data-app]');
    if (!card || (event.key !== 'Enter' && event.key !== ' ')) return;
    event.preventDefault();
    openDetail(card);
  });
  document.getElementById('detail-scrim').addEventListener('click', () => closeDetail());
  detailClear.addEventListener('click', clearDetail);
  trackSwipe(detailPanel, (delta) => {
    if (delta > 60 && detailList.scrollTop <= 0) closeDetail();
  });

  // A scrolling list takes the swipe for itself; the history button still opens the history.
  trackSwipe(document.getElementById('stage'), (delta) => {
    if (delta < -60 && !latest.classList.contains('scrolls')) openHistory();
  });
  trackSwipe(historyBar, (delta) => {
    if (delta > 60) closeHistory();
  });
  trackSwipe(historyList, (delta) => {
    if (delta > 60 && historyList.scrollTop <= 0) closeHistory();
  });

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') {
      keepAwake();
      readPcState();
    }
    pollLoad();
    syncMeter();
  });
  keepAwake();
  setupNightShade();
  readPcState();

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
