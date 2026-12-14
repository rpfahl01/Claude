// Zustand der Seite, Server-Aufrufe und Einstellungen (im Browser gespeichert).
import { buildData, Sel } from './calc.js';
import { message } from './ui.js';

const KEY = 'planist.einstellungen';
let saved = {};
try { saved = JSON.parse(localStorage.getItem(KEY) || '{}') || {}; } catch { saved = {}; }

export const settings = {
  get(k, def) { return k in saved ? saved[k] : def; },
  set(k, v) {
    if (saved[k] === v) return;
    saved[k] = v;
    try { localStorage.setItem(KEY, JSON.stringify(saved)); } catch { /* privat */ }
  },
};

export const state = {
  data: null,
  sel: settings.get('auswahl', '*'),
  year: settings.get('jahr', new Date().getFullYear()),
  mode: settings.get('modus', 0),
};

const listeners = [];
export const onData = fn => listeners.push(fn);

let lastSaveError = null;
function setData(snap) {
  state.data = buildData(snap);
  if (!Sel.isValid(state.data, state.sel)) { state.sel = '*'; settings.set('auswahl', '*'); }
  for (const fn of listeners) fn();
  if (snap.saveError && snap.saveError !== lastSaveError) {
    lastSaveError = snap.saveError;
    message('Speichern fehlgeschlagen', 'Die Datendatei konnte nicht gespeichert werden:\n' + snap.file + '\n\n' + snap.saveError +
      '\n\nDie Änderung ist nur im Speicher des Servers. Bitte prüfe, ob die Datei geöffnet oder schreibgeschützt ist.', 'error');
  } else if (!snap.saveError) lastSaveError = null;
}

/** Server-Aufruf. Antworten mit Datenstand werden übernommen. Fehler werden angezeigt und als Exception weitergegeben. */
export async function api(method, url, body, { quiet = false } = {}) {
  let res;
  try {
    const opt = { method, headers: {} };
    if (body instanceof FormData) opt.body = body;
    else if (body !== undefined) { opt.body = JSON.stringify(body); opt.headers['Content-Type'] = 'application/json'; }
    res = await fetch('api/' + url, opt);
  } catch (e) {
    if (!quiet) await message('Keine Verbindung zum Server', 'Der Server antwortet nicht. Läuft das Programm noch?\n\n' + e.message, 'error');
    throw e;
  }
  let json = null;
  try { json = await res.json(); } catch { /* leer */ }
  if (!res.ok) {
    const msg = (json && json.error) || ('Fehler ' + res.status);
    if (!quiet) await message('Aktion nicht möglich', msg, 'error');
    throw new Error(msg);
  }
  if (json && json.groups) setData(json);
  else if (json && json.data && json.data.groups) setData(json.data);
  return json;
}

export const load = () => api('GET', 'data');

/** Daten neu laden, wenn das Fenster wieder aktiv wird (z. B. nach Änderungen in der Desktop-App). */
export function refreshQuietly() { return api('GET', 'data', undefined, { quiet: true }).catch(() => {}); }

export function setSel(s) {
  if (!Sel.isValid(state.data, s)) s = '*';
  state.sel = s;
  settings.set('auswahl', s);
}

export function setYear(y) {
  if (y < 1900 || y > 2200) return false;
  state.year = y;
  settings.set('jahr', y);
  return true;
}
