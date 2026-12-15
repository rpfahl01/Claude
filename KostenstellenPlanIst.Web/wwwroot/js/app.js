// Hauptseite: Titelleiste, Seitenleiste, Erfassung / Auswertung – entspricht UI/MainForm.cs.
import { showMenu, dialogOpen, message, dialog, el, download, toast } from './ui.js';
import { Sel } from './calc.js';
import { state, settings, api, load, refreshQuietly, setSel, setYear, onData } from './state.js';
import { createSidebar } from './sidebar.js';
import { createEntry } from './entry.js';
import { createReport } from './reportpanel.js';
import * as D from './dialogs.js';

const $ = id => document.getElementById(id);
const entryRoot = $('entry'), reportRoot = $('report');

const sidebar = createSidebar({
  list: $('sbList'),
  onSelect: s => selectSel(s),
  onActivate: s => {
    if (Sel.kind(s) === 'cost') editCostCenter(state.data.byNr.get(Sel.key(s)));
    else if (Sel.kind(s) === 'group') renameGroup(Sel.key(s));
  },
  onContext: (s, x, y) => sidebarMenu(s, x, y),
  onDelete: () => deleteSelected(),
});
const entry = createEntry(entryRoot, { onYear: y => changeYear(y), costs: () => report.costs });
const report = createReport(reportRoot, {
  onSelect: s => selectSel(s),
  onYear: y => changeYear(y),
  onCostsChanged: () => entry.refresh(),
});

// ------------------------------------------------------------ Zustand

function selectSel(s) {
  entry.commitPending();
  setSel(s);
  sidebar.update();
  entry.refresh();
  report.show(false);
  updateContext();
}

function changeYear(y) {
  if (y === state.year) return;
  entry.commitPending();
  if (!setYear(y)) return;
  entry.refresh();
  report.show(true);
}

function setMode(m) {
  state.mode = m === 1 ? 1 : 0;
  settings.set('modus', state.mode);
  document.querySelectorAll('#modeSwitch button').forEach(b => b.classList.toggle('on', +b.dataset.mode === state.mode));
  entryRoot.classList.toggle('on', state.mode === 0);
  reportRoot.classList.toggle('on', state.mode === 1);
  if (state.mode === 0) entry.refresh(); else report.refresh();
}

let sidebarHidden = settings.get('seitenleiste.ausgeblendet', false);
function applySidebar() {
  document.body.classList.toggle('sb-hidden', sidebarHidden);
  $('sidebarToggle').classList.toggle('active', !sidebarHidden);
  document.documentElement.style.setProperty('--sidebar-w', settings.get('seitenleiste.breite', 270) + 'px');
  updateContext();
}
function toggleSidebar() {
  sidebarHidden = !sidebarHidden;
  settings.set('seitenleiste.ausgeblendet', sidebarHidden);
  applySidebar();
  if (!sidebarHidden) $('sbList').focus();
}

function updateContext() {
  if (!state.data) return;
  const t = Sel.title(state.data, state.sel);
  $('contextText').textContent = sidebarHidden ? t : '';
  document.title = 'Kostenstellen Plan-Ist – ' + t;
  const k = Sel.kind(state.sel);
  $('sbRemove').disabled = !(k === 'cost' || k === 'group');
}

onData(() => {
  sidebar.rebuild();
  entry.refresh();
  report.show(false);
  updateContext();
});

// ------------------------------------------------------------ Kostenstellen & Gruppen

function presetGroup() {
  const k = Sel.kind(state.sel);
  if (k === 'group') return Sel.key(state.sel);
  if (k === 'cost') return state.data.byNr.get(Sel.key(state.sel))?.group || '';
  return '';
}

async function newCostCenter(group) {
  const nr = await D.costCenterDialog(null, group);
  if (nr) selectSel('K:' + nr);
}

async function editCostCenter(k) {
  if (!k) return;
  const wasSel = state.sel === 'K:' + k.nr;
  const nr = await D.costCenterDialog(k, null);
  if (nr && wasSel) selectSel('K:' + nr);
}

async function renameGroup(g) {
  const n = await D.renameGroup(g).catch(() => null);
  if (n && state.sel === 'G:' + g) selectSel('G:' + n);
}

function deleteSelected() {
  const k = Sel.kind(state.sel);
  if (k === 'cost') D.deleteCostCenter(state.data.byNr.get(Sel.key(state.sel))).catch(() => {});
  else if (k === 'group') D.deleteGroup(Sel.key(state.sel)).catch(() => {});
}

const manageGroups = () => D.groupsDialog();

function addMenu() {
  const g = presetGroup();
  const r = $('sbAdd').getBoundingClientRect();
  showMenu([
    { text: g ? `Neue Kostenstelle in „${g}“…` : 'Neue Kostenstelle…', shortcut: 'Alt+N', action: () => newCostCenter(g) },
    { text: 'Neue Gruppe…', action: () => D.newGroup().catch(() => {}) },
    'sep',
    { text: 'Gruppen verwalten…', shortcut: 'Strg+G', action: manageGroups },
  ], r.left, r.top - 4, { above: true });
}

function sidebarMenu(s, x, y) {
  const d = state.data;
  const kind = Sel.kind(s);
  let items;
  if (kind === 'cost') {
    const k = d.byNr.get(Sel.key(s));
    if (!k) return;
    const assign = (g) => api('PUT', 'costcenters/' + encodeURIComponent(k.nr), { group: g }).catch(() => {});
    const sub = [{ text: 'Ohne Gruppe', checked: !k.group, action: () => assign('') }];
    if (d.groups.length) sub.push('sep');
    for (const g of d.groups) sub.push({ text: g, checked: k.group === g, action: () => assign(g) });
    sub.push('sep', { text: 'Neue Gruppe…', action: async () => { const n = await D.newGroup().catch(() => null); if (n) assign(n); } });
    items = [
      { text: 'Bearbeiten…', shortcut: 'Enter', action: () => editCostCenter(k) },
      { text: 'Löschen…', shortcut: 'Entf', action: () => D.deleteCostCenter(k).catch(() => {}) },
      { text: 'Gruppe zuordnen', items: sub },
      'sep',
      k.group ? { text: `Neue Kostenstelle in „${k.group}“…`, action: () => newCostCenter(k.group) } : { text: 'Neue Kostenstelle…', shortcut: 'Alt+N', action: () => newCostCenter('') },
    ];
  } else if (kind === 'group') {
    const g = Sel.key(s);
    items = [
      { text: `Neue Kostenstelle in „${g}“…`, shortcut: 'Alt+N', action: () => newCostCenter(g) },
      'sep',
      { text: 'Gruppe umbenennen…', action: () => renameGroup(g) },
      { text: 'Gruppe löschen…', shortcut: 'Entf', action: () => D.deleteGroup(g).catch(() => {}) },
      'sep',
      { text: 'Gruppen verwalten…', shortcut: 'Strg+G', action: manageGroups },
    ];
  } else {
    items = [
      { text: 'Neue Kostenstelle…', shortcut: 'Alt+N', action: () => newCostCenter('') },
      { text: 'Neue Gruppe…', action: () => D.newGroup().catch(() => {}) },
      'sep',
      { text: 'Gruppen verwalten…', shortcut: 'Strg+G', action: manageGroups },
    ];
  }
  showMenu(items, x, y);
}

// ------------------------------------------------------------ Import / Export

function importIst() { $('importFile').value = ''; $('importFile').click(); }

$('importFile').addEventListener('change', async () => {
  const f = $('importFile').files[0];
  if (!f) return;
  const fd = new FormData();
  fd.append('file', f, f.name);
  let p;
  try { p = await api('POST', 'import/preview', fd, { quiet: true }); }
  catch (e) {
    await message('Datei kann nicht gelesen werden', e.message + '\n\nErwartet werden die Spalten A Kostenstelle, B Monat, C Jahr, D Wert. Ist die Datei noch in Excel geöffnet?', 'error');
    return;
  }
  const r = await D.importPreviewDialog(p);
  if (!r) return;
  const res = await api('POST', 'import/apply', { token: p.token, createUnknown: r.createUnknown }).catch(() => null);
  if (!res) return;
  const v = await dialog({
    title: 'Import abgeschlossen', message: res.message, icon: 'ok',
    buttons: [{ text: 'Bericht sichern…', value: 'report', left: true }, { text: 'OK', value: true, style: 'primary' }],
  });
  if (v === 'report') download(new Blob([res.report], { type: 'text/plain;charset=utf-8' }), 'Importbericht ' + p.fileName.replace(/\.[^.]+$/, '') + '.txt');
});

async function exportXlsx() {
  try {
    const res = await fetch('api/export');
    if (!res.ok) throw new Error('Fehler ' + res.status);
    const blob = await res.blob();
    const cd = res.headers.get('Content-Disposition') || '';
    const m = /filename\*=UTF-8''([^;]+)/i.exec(cd) || /filename="?([^";]+)"?/i.exec(cd);
    const name = m ? decodeURIComponent(m[1]) : 'Kostenstellen PlanIst.xlsx';
    download(blob, name);
    const d = state.data;
    toast(`${d.values.size} Monatswerte von ${d.costCenters.length} Kostenstellen exportiert: ${name}`);
  } catch (e) {
    message('Export fehlgeschlagen', e.message, 'error');
  }
}

// ------------------------------------------------------------ Titelleiste, Tastenkürzel, Splitter

$('sidebarToggle').addEventListener('click', toggleSidebar);
document.querySelectorAll('#modeSwitch button').forEach(b => b.addEventListener('click', () => setMode(+b.dataset.mode)));
$('importBtn').addEventListener('click', importIst);
$('exportBtn').addEventListener('click', exportXlsx);
$('helpBtn').addEventListener('click', () => D.helpDialog());
$('sbAdd').addEventListener('click', addMenu);
$('sbRemove').addEventListener('click', deleteSelected);

document.addEventListener('keydown', e => {
  if (dialogOpen()) return;
  const ctrl = e.ctrlKey || e.metaKey;
  const k = e.key.toLowerCase();
  let done = true;
  if (ctrl && !e.shiftKey && !e.altKey && (k === '1' || e.code === 'Numpad1')) setMode(0);
  else if (ctrl && !e.shiftKey && !e.altKey && (k === '2' || e.code === 'Numpad2')) setMode(1);
  else if (ctrl && !e.shiftKey && k === 'i') importIst();
  else if (ctrl && !e.shiftKey && k === 'e') exportXlsx();
  else if (ctrl && !e.shiftKey && k === 'g') manageGroups();
  else if (ctrl && !e.shiftKey && k === 'b') toggleSidebar();
  else if (e.altKey && !ctrl && (k === 'n' || e.code === 'KeyN')) newCostCenter(presetGroup());
  else done = false;
  if (done) e.preventDefault();
});

(() => {
  const sp = $('splitter');
  let x0 = 0, w0 = 0, on = false;
  sp.addEventListener('mousedown', e => { on = true; x0 = e.clientX; w0 = settings.get('seitenleiste.breite', 270); e.preventDefault(); document.body.style.cursor = 'ew-resize'; });
  window.addEventListener('mousemove', e => {
    if (!on) return;
    const w = Math.max(200, Math.min(520, w0 + e.clientX - x0));
    document.documentElement.style.setProperty('--sidebar-w', w + 'px');
    sp.dataset.w = w;
  });
  window.addEventListener('mouseup', () => {
    if (!on) return;
    on = false; document.body.style.cursor = '';
    if (sp.dataset.w) settings.set('seitenleiste.breite', +sp.dataset.w);
  });
})();

// Änderungen von außen (z. B. Desktop-App) beim Zurückkehren übernehmen
window.addEventListener('focus', () => { if (!dialogOpen()) refreshQuietly(); });

// ------------------------------------------------------------ Start

applySidebar();
setMode(state.mode);
// Aktuelles Datum in der Kopfzeile (aktualisiert sich nach Mitternacht von selbst)
function showToday() {
  const d = new Date(), t = $('todayDate');
  t.textContent = d.toLocaleDateString('de-DE', { weekday: 'long', day: '2-digit', month: '2-digit', year: 'numeric' });
  t.dateTime = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
showToday();
setInterval(showToday, 60000);

load().then(() => { setMode(state.mode); if (!sidebarHidden) $('sbList').focus(); }).catch(() => {
  document.querySelector('.content').append(el('div', { style: { padding: '40px', color: '#6e6e73' }, text: 'Die Daten konnten nicht geladen werden. Läuft der Server?' }));
});
