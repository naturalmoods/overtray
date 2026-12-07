'use strict';

const STRINGS = {
  en: {
    title: 'Pair phone',
    pairing: 'Pairing…',
    missing: 'No pairing code. Create a new QR code on the PC.',
    failed: 'Pairing failed or the code expired. Create a new QR code on the PC.',
  },
  hu: {
    title: 'Telefon párosítása',
    pairing: 'Párosítás…',
    missing: 'Nincs párosítási kód. Készíts új QR-kódot a PC-n.',
    failed: 'A párosítás nem sikerült, vagy a kód lejárt. Készíts új QR-kódot a PC-n.',
  },
};

const lang = (navigator.language || '').toLowerCase().startsWith('hu') ? 'hu' : 'en';
const strings = STRINGS[lang];
const status = document.getElementById('pair-status');

document.documentElement.lang = lang;
for (const element of document.querySelectorAll('[data-i18n]')) {
  element.textContent = strings[element.dataset.i18n] ?? element.textContent;
}

const code = location.hash.slice(1);
// The code must not stay in the URL or the history after it has been used.
history.replaceState(null, '', location.pathname + location.search);

function fail(message) {
  status.textContent = message;
  status.dataset.state = 'error';
}

async function pair() {
  if (!code) {
    fail(strings.missing);
    return;
  }
  try {
    const response = await fetch('/api/pair', {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ code }),
    });
    if (response.status === 204) {
      location.replace('/');
      return;
    }
  } catch {
    // Fall through to the same failure message.
  }
  fail(strings.failed);
}

pair();
