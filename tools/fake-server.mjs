#!/usr/bin/env node
// Dev-only fake of the Overtray web API. Serves src/Overtray.App/wwwroot.
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { createHash, randomBytes } from 'node:crypto';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..', 'src', 'Overtray.App', 'wwwroot');
const PORT = Number(process.argv[2] ?? 47801);
const HOST = process.env.HOST ?? '127.0.0.1';
const CSP = "default-src 'self'";
const COOKIE = 'overtray_session';

const STATIC = new Map([
  ['/', ['index.html', 'text/html; charset=utf-8']],
  ['/index.html', ['index.html', 'text/html; charset=utf-8']],
  ['/pair', ['pair.html', 'text/html; charset=utf-8']],
  ['/pair.html', ['pair.html', 'text/html; charset=utf-8']],
  ['/app.js', ['app.js', 'text/javascript; charset=utf-8']],
  ['/pair.js', ['pair.js', 'text/javascript; charset=utf-8']],
  ['/style.css', ['style.css', 'text/css; charset=utf-8']],
  ['/manifest.json', ['manifest.json', 'application/manifest+json']],
  ['/fonts/Geist-Variable.woff2', ['fonts/Geist-Variable.woff2', 'font/woff2']],
  ['/fonts/GeistMono-Variable.woff2', ['fonts/GeistMono-Variable.woff2', 'font/woff2']],
  ['/icons/icon-180.png', ['icons/icon-180.png', 'image/png']],
  ['/icons/icon-192.png', ['icons/icon-192.png', 'image/png']],
  ['/icons/icon-512.png', ['icons/icon-512.png', 'image/png']],
]);

// Dev-only control panel (buttons for the /dev endpoints), served from tools/.
const TOOLS = dirname(fileURLToPath(import.meta.url));
const DEV_STATIC = new Map([
  ['/dev', ['dev-panel.html', 'text/html; charset=utf-8']],
  ['/dev-panel.js', ['dev-panel.js', 'text/javascript; charset=utf-8']],
  ['/dev-panel.css', ['dev-panel.css', 'text/css; charset=utf-8']],
]);

let instanceId = randomBytes(16).toString('hex');
let seq = 0;
let nextNotificationId = 1;
let notifications = [];
let audioAvailable = true;
const devices = [
  { id: 'speakers', name: 'Speakers (Realtek)' },
  { id: 'headphones', name: 'Headphones (WH-1000XM4)' },
  { id: 'hdmi', name: 'HDMI (Dell U2720Q)' },
];
let defaultId = devices[0].id;
let volume = 0.64;
let muted = false;
let fakePlaying = true;
let fakeBrightness = 70;
const TRACKS = [
  { title: 'Midnight City', artist: 'M83', hue: 280 },
  { title: 'Teardrop', artist: 'Massive Attack', hue: 200 },
  { title: 'A Very Long Track Title That Does Not Fit On One Line', artist: 'Someone With A Long Name', hue: 30 },
];
let fakeTrack = 0;
const TRACK_SECONDS = 240;
let fakeDesktop = false;
let fakeScreenOffUntil = 0;
let buffer = [];
const clients = new Set();
let sessionToken = randomBytes(16).toString('hex');
let sessionActive = true;
let downUntil = 0;
let sample = 0;
const SAMPLES = [
  { app: 'Discord', lines: ['Anna', "are you coming tonight? we're meeting at 8 at the usual place"] },
  { app: 'Outlook', lines: ['Invoice #2231', 'Your payment was received. Thank you for your order.'] },
  { app: 'Spotify', lines: ['Now playing', 'Midnight City – M83'] },
  { app: 'Windows Security', lines: ['Scan complete', 'No threats found.'] },
  { app: 'Steam', lines: ['Download complete', 'Your game is ready to play.'] },
];

const audioState = () => audioAvailable
  ? { available: true, defaultId, devices, volume, muted }
  : { available: false, defaultId: null, devices: [] };

function send(res, status, body = '', type = 'text/plain; charset=utf-8', extra = {}) {
  res.writeHead(status, {
    'Content-Type': type,
    'Content-Security-Policy': CSP,
    'Cache-Control': 'no-store',
    ...extra,
  });
  res.end(body);
}

function sendJson(res, status, value) {
  send(res, status, JSON.stringify(value), 'application/json; charset=utf-8');
}

function formatEvent(event) {
  return `id: ${event.seq}\nevent: ${event.type}\ndata: ${JSON.stringify(event.data)}\n\n`;
}

function publish(type, data) {
  seq += 1;
  const event = { seq, type, data };
  buffer.push(event);
  if (buffer.length > 200) buffer.shift();
  for (const client of clients) client.write(formatEvent(event));
  return event;
}

function readJson(req) {
  return (async () => {
    let body = '';
    for await (const chunk of req) body += chunk;
    try {
      return body ? JSON.parse(body) : {};
    } catch {
      return {};
    }
  })();
}

function authed(req) {
  if (!sessionActive) return false;
  return (req.headers.cookie ?? '').split(';').some((part) => {
    const [name, value] = part.trim().split('=');
    return name === COOKIE && Boolean(value);
  });
}

function closeStreams() {
  for (const client of clients) {
    if (!client.destroyed) client.destroy();
  }
  clients.clear();
}

function streamEvents(req, res) {
  res.writeHead(200, {
    'Content-Type': 'text/event-stream',
    'Cache-Control': 'no-cache, no-transform',
    Connection: 'keep-alive',
    'Content-Security-Policy': CSP,
  });
  res.write('retry: 2000\n\n');

  const lastHeader = req.headers['last-event-id'];
  if (lastHeader !== undefined) {
    const last = Number(lastHeader);
    if (Number.isFinite(last)) {
      if (last > seq) {
        res.write(`event: reset\ndata: ${JSON.stringify({ instanceId })}\n\n`);
      } else {
        for (const event of buffer) {
          if (event.seq > last) res.write(formatEvent(event));
        }
      }
    }
  }

  clients.add(res);
  const keepalive = setInterval(() => res.write(': keepalive\n\n'), 20000);
  req.on('close', () => {
    clearInterval(keepalive);
    clients.delete(res);
  });
}

async function route(req, res) {
  const url = new URL(req.url, 'http://localhost');
  const path = url.pathname;

  if (path === '/healthz') return send(res, 200);
  if (path === '/favicon.ico') return send(res, 204);

  if ((path === '/api/state' || path === '/api/events') && Date.now() < downUntil) {
    return send(res, 502, 'bad gateway');
  }

  if (path.startsWith('/api/') && path !== '/api/pair' && !authed(req)) {
    return send(res, 401, 'unauthorized');
  }

  if (req.method === 'GET' && path === '/api/state') {
    return sendJson(res, 200, { instanceId, seq, notifications, audio: audioState() });
  }

  if (req.method === 'GET' && path === '/api/events') {
    return streamEvents(req, res);
  }

  if (req.method === 'POST' && path === '/api/pair') {
    const body = await readJson(req);
    if (body.code !== 'testcode') return send(res, 400, 'bad code');
    sessionToken = randomBytes(16).toString('hex');
    sessionActive = true;
    return send(res, 204, '', undefined, {
      'Set-Cookie': `${COOKIE}=${sessionToken}; HttpOnly; Path=/; SameSite=Strict; Max-Age=31536000`,
    });
  }

  if (req.method === 'POST' && path === '/api/audio/default') {
    const body = await readJson(req);
    if (!audioAvailable) return send(res, 409, 'audio unavailable');
    if (!devices.some((device) => device.id === body.deviceId)) return send(res, 400, 'unknown device');
    const deviceId = body.deviceId;
    setTimeout(() => {
      defaultId = deviceId;
      publish('audio', audioState());
    }, 300);
    return send(res, 202);
  }

  if (req.method === 'POST' && path === '/api/audio/volume') {
    const body = await readJson(req);
    if (!audioAvailable) return send(res, 409, 'audio unavailable');
    if (typeof body.volume === 'number' && Number.isFinite(body.volume)) volume = Math.min(1, Math.max(0, body.volume));
    if (typeof body.muted === 'boolean') muted = body.muted;
    setTimeout(() => publish('audio', audioState()), 60);
    return send(res, 202);
  }

  if (req.method === 'POST' && path === '/dev/notify') {
    const body = await readJson(req);
    const notification = {
      id: nextNotificationId++,
      app: typeof body.app === 'string' && body.app ? body.app : SAMPLES[sample % SAMPLES.length].app,
      // minutesAgo backdates the notification, for screenshots with realistic times.
      time: new Date(Date.now() - (Number(body.minutesAgo) || 0) * 60_000).toISOString(),
      lines: Array.isArray(body.lines) ? body.lines.map(String) : SAMPLES[sample % SAMPLES.length].lines,
      dismissed: false,
    };
    // Like the app: an id derived from the app name. noIcon leaves it out, to see the page without one.
    notification.iconId = body.noIcon ? null : createHash('sha256').update(notification.app).digest('hex').slice(0, 16);
    sample += 1;
    notifications = [notification, ...notifications].slice(0, 30);
    publish('notification', notification);
    return sendJson(res, 202, notification);
  }

  // Cleared from the phone: like the app, the dismissed event follows a poll later.
  const clear = path.match(/^\/api\/notifications\/(-?\d+)\/clear$/);
  if (req.method === 'POST' && clear) {
    const notification = notifications.find((item) => item.id === Number(clear[1]));
    if (!notification || Number(clear[1]) < 0) return send(res, 503);
    setTimeout(() => {
      if (notification.dismissed) return;
      notification.dismissed = true;
      publish('notification-dismissed', { id: notification.id });
    }, 300);
    return send(res, 204);
  }

  // Closed on the PC: the newest notification that is still there, or ?id=.
  if (req.method === 'POST' && path === '/dev/dismiss') {
    const id = Number(url.searchParams.get('id'));
    const notification = notifications.find((item) => (id ? item.id === id : !item.dismissed));
    if (!notification || notification.dismissed) return send(res, 404, 'nothing to dismiss');
    notification.dismissed = true;
    publish('notification-dismissed', { id: notification.id });
    return sendJson(res, 200, { id: notification.id });
  }

  // A stand-in logo per app: its initial on a colour taken from its name, so apps look apart.
  if (req.method === 'GET' && path.startsWith('/api/icons/')) {
    const owner = notifications.find((item) => item.iconId && path === `/api/icons/${item.iconId}`);
    if (!owner) return send(res, 404, 'unknown icon');
    const name = owner.app ?? '';
    const hue = [...name].reduce((sum, char) => (sum * 31 + char.charCodeAt(0)) % 360, 7);
    const initial = /^[A-Za-z0-9]/.test(name) ? name[0].toUpperCase() : '?';
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect width="64" height="64" rx="14" fill="hsl(${hue} 42% 40%)"/><text x="32" y="44" font-family="sans-serif" font-size="32" font-weight="700" fill="#fff" text-anchor="middle">${initial}</text></svg>`;
    return send(res, 200, svg, 'image/svg+xml');
  }

  // Show desktop on the PC: nothing to do here, the page only needs the answer.
  if (req.method === 'GET' && path === '/api/pc/state') return sendJson(res, 200, { playing: fakePlaying, desktopShown: fakeDesktop, screenOn: Date.now() > fakeScreenOffUntil, brightness: fakeBrightness });
  if (req.method === 'POST' && path === '/api/pc/brightness') {
    const body = await readJson(req);
    if (!Number.isInteger(body.value) || body.value < 0 || body.value > 100) return send(res, 400);
    fakeBrightness = body.value;
    console.log('brightness', fakeBrightness);
    return send(res, 204);
  }
  // A made-up track; /dev/no-media hides it.
  if (req.method === 'GET' && path === '/api/media') {
    if (fakeTrack < 0) return sendJson(res, 200, null);
    const track = TRACKS[fakeTrack % TRACKS.length];
    return sendJson(res, 200, { title: track.title, artist: track.artist, playing: fakePlaying, art: `${String(fakeTrack % TRACKS.length).padStart(16, '0')}`, progress: { position: (Date.now() / 1000) % TRACK_SECONDS, duration: TRACK_SECONDS } });
  }
  if (req.method === 'GET' && path.startsWith('/api/media/art/')) {
    const track = TRACKS[Number(path.slice('/api/media/art/'.length))];
    if (!track) return send(res, 404);
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><rect width="64" height="64" fill="hsl(${track.hue} 45% 35%)"/><circle cx="32" cy="32" r="18" fill="hsl(${track.hue} 60% 60%)"/></svg>`;
    return send(res, 200, svg, 'image/svg+xml');
  }
  if (req.method === 'POST' && path === '/dev/no-media') {
    fakeTrack = fakeTrack < 0 ? 0 : -1;
    return sendJson(res, 200, { track: fakeTrack });
  }
  if (req.method === 'POST' && ['/api/pc/next', '/api/pc/previous'].includes(path)) {
    if (fakeTrack >= 0) fakeTrack = (fakeTrack + (path.endsWith('next') ? 1 : TRACKS.length - 1)) % TRACKS.length;
    return send(res, 204);
  }

  if (req.method === 'POST' && ['/api/pc/desktop', '/api/pc/screen-off', '/api/pc/play-pause'].includes(path)) {
    console.log('pc action', path.slice('/api/pc/'.length));
    if (path === '/api/pc/play-pause') fakePlaying = !fakePlaying;
    if (path === '/api/pc/desktop') fakeDesktop = !fakeDesktop;
    // The fake screen comes back on by itself after 15 s, like a nudged mouse.
    if (path === '/api/pc/screen-off') fakeScreenOffUntil = Date.now() + 15000;
    return send(res, 204);
  }

  // A made-up output level, 20 readings a second: a beat on top of a slow swell, like music.
  if (req.method === 'GET' && path === '/api/meter') {
    res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache' });
    res.write(': open\n\n');
    const started = Date.now();
    const timer = setInterval(() => {
      const t = (Date.now() - started) / 1000;
      const kick = Math.exp(-((t * 2) % 1) * 6);
      const level = 0.08 + 0.06 * Math.sin(t / 3) + 0.3 * kick + Math.random() * 0.05;
      res.write(`data: ${Math.round(Math.min(1, Math.max(0, level)) * 100)}\n\n`);
    }, 50);
    req.on('close', () => clearInterval(timer));
    return;
  }

  // A made-up PC load that drifts a little between polls.
  if (req.method === 'GET' && path === '/api/system') {
    const drift = (base, spread) => Math.round((base + (Math.random() - 0.5) * spread) * 1000) / 1000;
    const rate = (base) => Math.round(base * (0.5 + Math.random()));
    return sendJson(res, 200, { cpu: drift(0.18, 0.2), memory: drift(0.47, 0.04), gpu: drift(0.32, 0.2), down: rate(2_400_000), up: rate(180_000) });
  }

  if (req.method === 'POST' && path === '/dev/reset') {
    instanceId = randomBytes(16).toString('hex');
    seq = 0;
    buffer = [];
    notifications = [];
    const message = `event: reset\ndata: ${JSON.stringify({ instanceId })}\n\n`;
    for (const client of clients) client.write(message);
    return sendJson(res, 200, { instanceId });
  }

  if (req.method === 'POST' && path === '/dev/audio-unavailable') {
    audioAvailable = !audioAvailable;
    defaultId = audioAvailable ? devices[0].id : null;
    publish('audio', audioState());
    return sendJson(res, 200, audioState());
  }

  if (req.method === 'POST' && path === '/dev/down') {
    const requested = Number(url.searchParams.get('seconds') ?? 10);
    const seconds = Number.isFinite(requested) ? Math.min(Math.max(requested, 0), 600) : 10;
    downUntil = Date.now() + seconds * 1000;
    closeStreams();
    return sendJson(res, 200, { downForSeconds: seconds });
  }

  if (req.method === 'POST' && path === '/dev/revoke') {
    sessionActive = false;
    closeStreams();
    return sendJson(res, 200, { paired: false });
  }

  const devFile = DEV_STATIC.get(path);
  if (req.method === 'GET' && devFile) {
    return send(res, 200, await readFile(join(TOOLS, devFile[0])), devFile[1]);
  }

  const file = STATIC.get(path);
  if (req.method === 'GET' && file) {
    try {
      return send(res, 200, await readFile(join(ROOT, file[0])), file[1]);
    } catch {
      return send(res, 404, 'not found');
    }
  }

  return send(res, 404, 'not found');
}

const server = createServer((req, res) => {
  route(req, res).catch(() => {
    if (!res.headersSent) send(res, 500, 'server error');
    else res.end();
  });
});

server.listen(PORT, HOST, () => {
  console.log(`Overtray fake server: http://${HOST}:${PORT}/`);
  console.log(`Phone page (pairs on open): http://${HOST}:${PORT}/pair#testcode`);
  console.log(`Control panel:              http://${HOST}:${PORT}/dev`);
});
