// Dialoge – entsprechen UI/Dialogs.cs der Desktop-App.
import { el, dialog, input, confirm } from './ui.js';
import { Fmt, MonthShort, MonthLong, inGroup } from './calc.js';
import { state, api } from './state.js';

const hasTab = v => /[\t\r\n]/.test(v);

// ------------------------------------------------------------ Gruppen

export async function newGroup() {
  const d = state.data;
  const n = await input('Neue Gruppe', 'Name:', '', v => hasTab(v) ? 'Kein Tabulator erlaubt.' : d.groups.includes(v) ? `Die Gruppe „${v}“ gibt es schon.` : null, 'Anlegen');
  if (n == null) return null;
  await api('POST', 'groups', { name: n });
  return n;
}

export async function renameGroup(g) {
  const d = state.data;
  const n = await input(`Gruppe „${g}“ umbenennen`, 'Name:', g, v => hasTab(v) ? 'Kein Tabulator erlaubt.' : v !== g && d.groups.includes(v) ? `Die Gruppe „${v}“ gibt es schon.` : null, 'Umbenennen');
  if (n == null || n === g) return null;
  await api('PUT', 'groups/' + encodeURIComponent(g), { name: n });
  return n;
}

export async function deleteGroup(g) {
  const n = inGroup(state.data, g).length;
  const text = n === 0 ? 'Die Gruppe ist leer.' : `Die ${n} Kostenstelle${n === 1 ? '' : 'n'} der Gruppe ${n === 1 ? 'bleibt' : 'bleiben'} erhalten und ${n === 1 ? 'hat' : 'haben'} danach keine Gruppe.`;
  if (!await confirm(`Gruppe „${g}“ löschen?`, text, 'Löschen', true)) return false;
  await api('DELETE', 'groups/' + encodeURIComponent(g));
  return true;
}

export function groupsDialog() {
  let selIdx = state.data.groups.length ? 0 : -1;
  const tbody = el('tbody');
  const list = el('div', { class: 'list', style: { height: '240px', maxHeight: '240px' }, tabindex: '0' },
    el('table', {}, el('thead', {}, el('tr', {}, el('th', { text: 'Gruppe' }), el('th', { class: 'r', text: 'Kostenstellen' }))), tbody));
  const btn = {};
  const ref = k => b => { btn[k] = b; };
  const sel = () => (selIdx >= 0 && selIdx < state.data.groups.length ? state.data.groups[selIdx] : null);
  function fill(select) {
    const gs = state.data.groups;
    if (select !== undefined) selIdx = select == null ? Math.min(selIdx, gs.length - 1) : gs.indexOf(select);
    tbody.replaceChildren(...(gs.length ? gs.map((g, i) => {
      const tr = el('tr', { class: i === selIdx ? 'sel' : '' }, el('td', { text: g }), el('td', { class: 'r', text: inGroup(state.data, g).length }));
      tr.addEventListener('mousedown', () => { selIdx = i; fill(); });
      tr.addEventListener('dblclick', () => btn.rename.click());
      return tr;
    }) : [el('tr', {}, el('td', { class: 'empty', colspan: '2', text: 'Noch keine Gruppen' }))]));
    const has = sel() != null;
    if (btn.rename) {
      btn.rename.disabled = btn.del.disabled = !has;
      btn.up.disabled = !has || selIdx <= 0;
      btn.down.disabled = !has || selIdx >= gs.length - 1;
    }
  }
  list.addEventListener('keydown', e => {
    if (e.key === 'ArrowDown') { selIdx = Math.min(state.data.groups.length - 1, selIdx + 1); fill(); e.preventDefault(); }
    if (e.key === 'ArrowUp') { selIdx = Math.max(0, selIdx - 1); fill(); e.preventDefault(); }
    if (e.key === 'Delete') btn.del.click();
  });
  const p = dialog({
    title: 'Gruppen verwalten',
    message: 'Beim Löschen einer Gruppe bleiben ihre Kostenstellen erhalten und haben danach keine Gruppe.',
    width: 520, body: list,
    buttons: [
      { text: 'Neue Gruppe…', left: true, async onClick() { const n = await newGroup().catch(() => null); if (n) fill(n); return false; } },
      { text: 'Umbenennen…', left: true, ref: ref('rename'), async onClick() { const g = sel(); if (g) { const n = await renameGroup(g).catch(() => null); if (n) fill(n); } return false; } },
      { text: 'Löschen…', left: true, ref: ref('del'), async onClick() { const g = sel(); if (g && await deleteGroup(g).catch(() => false)) fill(null); return false; } },
      { text: '↑', left: true, ref: ref('up'), async onClick() { const g = sel(); if (g) { await api('POST', 'groups/' + encodeURIComponent(g) + '/move', { delta: -1 }); fill(g); } return false; } },
      { text: '↓', left: true, ref: ref('down'), async onClick() { const g = sel(); if (g) { await api('POST', 'groups/' + encodeURIComponent(g) + '/move', { delta: 1 }); fill(g); } return false; } },
      { text: 'Fertig', value: true, style: 'primary' },
    ],
  });
  fill();
  list.focus();
  return p;
}

// ------------------------------------------------------------ Kostenstelle

/** Neue Kostenstelle (existing = null) oder bearbeiten. Liefert die (neue) Nummer oder null. */
export async function costCenterDialog(existing, presetGroup) {
  const d = state.data;
  const suggest = () => { let max = 0; for (const k of d.costCenters) { const n = Number(k.nr); if (Number.isInteger(n)) max = Math.max(max, n); } return max > 0 ? String(max + 1) : ''; };
  const nr = el('input', { class: 'field', style: { width: '160px' }, value: existing ? existing.nr : suggest() });
  const name = el('input', { class: 'field', value: existing ? existing.name : '' });
  const grp = el('select', { class: 'pop' }, el('option', { value: '', text: 'Ohne Gruppe' }),
    d.groups.length ? el('option', { disabled: true, text: '──────────' }) : null,
    d.groups.map(g => el('option', { value: g, text: g })));
  grp.value = existing ? existing.group : (presetGroup || '');
  const body = el('div', {},
    el('label', { class: 'form-row' }, el('span', { text: 'Nummer:' }), el('div', {}, nr)),
    el('label', { class: 'form-row' }, el('span', { text: 'Name:' }), name),
    el('label', { class: 'form-row' }, el('span', { text: 'Gruppe:' }), el('div', {}, grp)));
  const title = existing ? 'Kostenstelle bearbeiten' : presetGroup ? `Neue Kostenstelle in „${presetGroup}“` : 'Neue Kostenstelle';
  return dialog({
    title, body, width: 480,
    onShown() { if (!existing && nr.value) { name.focus(); } else { nr.focus(); nr.select(); } },
    buttons: [
      { text: 'Abbrechen', value: null },
      {
        text: existing ? 'Sichern' : 'Anlegen', style: 'primary', async onClick(ctx) {
          const n = nr.value.trim();
          let msg = null;
          if (n === '') msg = 'Bitte eine Nummer eingeben.';
          else if (hasTab(n)) msg = 'Die Nummer darf keinen Tabulator enthalten.';
          else if ((!existing || existing.nr !== n) && d.byNr.has(n)) msg = `Die Kostenstelle ${n} gibt es schon.`;
          if (msg) { ctx.setError(msg); nr.focus(); return false; }
          const body2 = { nr: n, name: name.value.trim(), group: grp.value };
          try {
            if (existing) await api('PUT', 'costcenters/' + encodeURIComponent(existing.nr), body2, { quiet: true });
            else await api('POST', 'costcenters', body2, { quiet: true });
          } catch (e) { ctx.setError(e.message); return false; }
          return n;
        },
      },
    ],
  });
}

export async function deleteCostCenter(k) {
  const d = state.data;
  let vals = 0;
  for (const key of d.values.keys()) if (key.startsWith(k.nr + '|')) vals++;
  const cm = d.comments.filter(c => c.object === 'K:' + k.nr).length;
  const detail = vals === 0 && cm === 0 ? 'Es sind keine Werte erfasst.'
    : `Dabei werden ${vals} Monatswert${vals === 1 ? '' : 'e'}` + (cm > 0 ? ` und ${cm} Kommentar${cm === 1 ? '' : 'e'}` : '') + ' gelöscht. Das lässt sich nicht rückgängig machen.';
  const label = k.name ? k.nr + ' ' + k.name : k.nr;
  if (!await confirm(`Kostenstelle „${label}“ löschen?`, detail, 'Löschen', true)) return false;
  await api('DELETE', 'costcenters/' + encodeURIComponent(k.nr));
  return true;
}

// ------------------------------------------------------------ Planung

/** Jahresplan verteilen: gleichmäßig oder anteilig nach Vorjahres-Ist. Liefert die 12 Monatswerte (Index 1..12) oder null. */
export function distributeDialog(who, year, currentPlan, priorIst) {
  const pySum = priorIst.slice(1).reduce((a, b) => a + b, 0);
  const amount = el('input', { class: 'field num', style: { width: '180px' }, value: currentPlan !== 0 ? Fmt.euro(currentPlan) : '' });
  let mode = 0;
  const seg = el('div', { class: 'segmented' });
  const segBtns = ['gleichmäßig', 'nach Vorjahres-Ist'].map((t, i) => {
    const b = el('button', { type: 'button', class: i === 0 ? 'on' : '', text: t });
    b.addEventListener('click', () => { mode = i; segBtns.forEach((x, j) => x.classList.toggle('on', j === i)); update(); });
    seg.append(b);
    return b;
  });
  const preview = el('div', { class: 'preview' });
  let ctxRef = null;
  function compute() {
    const total = Fmt.parse(amount.value);
    if (total == null) return { msg: 'Bitte einen gültigen Betrag eingeben.' };
    if (mode === 1 && Math.abs(pySum) < 1e-9) return { msg: 'Im Vorjahr gibt es kein Ist – bitte gleichmäßig verteilen.' };
    const r = new Array(13).fill(0);
    let acc = 0;
    for (let m = 1; m <= 12; m++) {
      const share = mode === 0 ? 1 / 12 : priorIst[m] / pySum;
      r[m] = m < 12 ? Math.round(total * share * 100) / 100 : Math.round((total - acc) * 100) / 100;
      acc += r[m];
    }
    return { r };
  }
  function update() {
    if (ctxRef) ctxRef.setError('');
    const c = compute();
    preview.textContent = c.r ? 'Vorschau: ' + c.r.slice(1).map((v, i) => MonthShort[i + 1] + ' ' + Fmt.euro(v)).join('  ')
      : mode === 1 && Math.abs(pySum) < 1e-9 ? 'Kein Vorjahres-Ist vorhanden.' : '';
  }
  amount.addEventListener('input', update);
  update();
  return dialog({
    title: 'Jahresplan verteilen', width: 520,
    message: `${who}, ${year}: Der Jahresbetrag wird auf die 12 Monate verteilt. Vorhandene Planwerte werden ersetzt.`,
    body: el('div', {},
      el('label', { class: 'form-row' }, el('span', { text: 'Jahresbetrag:' }), el('div', {}, amount)),
      el('div', { class: 'form-row' }, el('span', { text: 'Verteilung:' }), el('div', {}, seg)),
      preview),
    onShown(ctx) { ctxRef = ctx; },
    buttons: [
      { text: 'Abbrechen', value: null },
      { text: 'Verteilen', style: 'primary', onClick(ctx) { const c = compute(); if (!c.r) { ctx.setError(c.msg); return false; } return c.r; } },
    ],
  });
}

/** Plan aus Vorjahres-Ist. Liefert die Veränderung in Prozent oder null. */
export function planFromPyDialog(who, year, priorSum, priorMonths, costCenters) {
  const pctIn = el('input', { class: 'field num', style: { width: '110px' }, value: '0' });
  const preview = el('div', { class: 'preview' });
  const parse = () => Fmt.parse(pctIn.value.replace('%', ''));
  function update() {
    const p = parse();
    if (priorMonths === 0) preview.textContent = 'Im Vorjahr gibt es kein Ist.';
    else if (p != null) preview.textContent = `Ist Vorjahr: ${Fmt.euro(priorSum)} EUR in ${priorMonths} Monat${priorMonths === 1 ? '' : 'en'}  →  Plan: ${Fmt.euro(priorSum * (1 + p / 100))} EUR`;
    else preview.textContent = '';
  }
  pctIn.addEventListener('input', update);
  update();
  return dialog({
    title: 'Plan aus Vorjahres-Ist', width: 500,
    message: `${who}: Das Ist ${year - 1} wird als Plan ${year} übernommen` + (costCenters > 1 ? ` (für ${costCenters} Kostenstellen)` : '') + '. Monate ohne Vorjahres-Ist bleiben unverändert.',
    body: el('div', {}, el('label', { class: 'form-row' }, el('span', { text: 'Veränderung %:' }), el('div', {}, pctIn)), preview),
    buttons: [
      { text: 'Abbrechen', value: null },
      {
        text: 'Übernehmen', style: 'primary', onClick(ctx) {
          if (priorMonths === 0) { ctx.setError('Im Vorjahr gibt es kein Ist.'); return false; }
          const p = parse();
          if (p == null) { ctx.setError('Bitte eine Zahl eingeben, z. B. 3 oder −2,5.'); return false; }
          return p;
        },
      },
    ],
  });
}

// ------------------------------------------------------------ Kommentar

/** Liefert {text} (leer = löschen), {reset: true} oder null. */
export function commentDialog(what, existing) {
  const box = el('textarea', { class: 'field' });
  box.value = existing ? existing.text : '';
  const buttons = [];
  if (existing) {
    buttons.push({ text: 'Löschen', left: true, value: { text: '' } });
    if (Math.abs(existing.dx) > 0.01 || Math.abs(existing.dy) > 0.01) buttons.push({ text: 'Marke an Standardposition', left: true, value: { reset: true } });
  }
  buttons.push({ text: 'Abbrechen', value: null });
  buttons.push({ text: 'Sichern', style: 'primary', onClick: () => ({ text: box.value.trim() }) });
  return dialog({
    title: existing ? 'Kommentar bearbeiten' : 'Kommentar hinzufügen', message: what, width: 520,
    body: el('div', {}, box, el('div', { class: 'note', text: 'Die Kommentarmarke lässt sich in der Grafik mit der Maus verschieben. Strg+Enter sichert.' })),
    onShown() { box.focus(); box.selectionStart = box.value.length; },
    buttons,
  });
}

// ------------------------------------------------------------ Import

export function importPreviewDialog(p) {
  const d = state.data;
  let tab = p.values.length === 0 && p.errors.length > 0 ? 2 : 0;
  const unknownCb = el('input', { type: 'checkbox' });
  const shorten = s => (s.length > 60 ? s.slice(0, 57) + '…' : s);
  const createRow = el('label', { class: 'check', style: { marginTop: '10px', display: p.unknown.length ? 'flex' : 'none' } }, unknownCb,
    `Unbekannte Kostenstellen anlegen (${p.unknown.length}: ${shorten(p.unknown.join(', '))})`);
  const seg = el('div', { class: 'segmented', style: { marginBottom: '12px' } });
  const tabs = [`Werte (${p.values.length})`, `Addiert (${p.mergedRows})`, `Fehler (${p.errors.length})`].map((t, i) => {
    const b = el('button', { type: 'button', text: t });
    b.addEventListener('click', () => { tab = i; fillList(); });
    seg.append(b);
    return b;
  });
  const list = el('div', { class: 'list', style: { height: '280px', maxHeight: '280px' } });
  const info = el('div', { class: 'note' });
  let okBtn = null;

  const planCol = x => (p.hasPlan ? [x] : []);
  function table(cols, rows, empty, rowClass) {
    const head = el('tr', {}, cols.map(c => el('th', { class: c.r ? 'r' : '', text: c.t })));
    const body = rows.length ? rows.map((r, i) => el('tr', { class: rowClass ? rowClass(i) : '' }, r.map((v, j) => el('td', { class: cols[j].r ? 'r' : '', text: v }))))
      : [el('tr', {}, el('td', { class: 'empty', colspan: String(cols.length), text: empty }))];
    return el('table', {}, el('thead', {}, head), el('tbody', {}, body));
  }
  function fillList() {
    tabs.forEach((b, i) => b.classList.toggle('on', i === tab));
    if (tab === 0) {
      list.replaceChildren(table([{ t: 'Kostenstelle' }, { t: 'Monat' }, { t: 'Jahr' }, ...planCol({ t: 'Plan', r: true }), { t: 'Ist', r: true }, { t: 'Hinweis' }],
        p.values.map(g => [g.display, MonthLong[g.month], String(g.year), ...planCol(Fmt.euro(g.plan)), Fmt.euro(g.ist), g.hint]),
        'Keine gültigen Zeilen', i => (p.values[i].known && (p.values[i].planChanges || p.values[i].istChanges) ? '' : 'dim')));
    } else if (tab === 1) {
      list.replaceChildren(table([{ t: 'Zeile', r: true }, { t: 'Kostenstelle' }, { t: 'Monat' }, { t: 'Jahr' }, ...planCol({ t: 'Plan', r: true }), { t: 'Ist', r: true }, { t: 'Summe' }],
        p.merged.map(m => [String(m.line), m.nr, MonthLong[m.month], String(m.year), ...planCol(Fmt.euro(m.plan)), Fmt.euro(m.ist), '= ' + m.sum]), 'Keine doppelten Kombinationen'));
    } else {
      list.replaceChildren(table([{ t: 'Zeile', r: true }, { t: 'Fehler' }], p.errors.map(e => [String(e.line), e.message]), 'Keine Fehler', () => 'err'));
    }
  }
  function updateInfo() {
    const usable = p.values.filter(g => g.known || unknownCb.checked);
    const plan = usable.filter(g => g.planChanges).length, ist = usable.filter(g => g.istChanges).length;
    const same = usable.filter(g => !g.planChanges && !g.istChanges).length;
    const parts = [
      `${p.rowCount} gültige Zeilen${p.headerSkipped ? ' (Kopfzeile übersprungen)' : ''}`,
      `${p.mergedRows} Zeilen zu ${p.mergedGroups} Werten addiert`,
      `${p.errors.length} fehlerhafte Zeilen werden übersprungen`,
    ];
    if (p.unknownLines > 0 && !unknownCb.checked) parts.push(`${p.unknownLines} Zeilen mit unbekannter Kostenstelle werden übersprungen`);
    info.textContent = parts.join(' · ') + '.\n' + (plan + ist === 0 ? 'Alle Werte sind schon gespeichert, es gibt nichts zu übernehmen.'
      : `Geändert werden ${p.hasPlan ? `${plan} Plan- und ${ist} Ist-Werte` : `${ist} Ist-Werte`}; ${same} Monate sind schon gleich.`) + (p.hasPlan ? ' Leere Zellen ändern nichts.' : '');
    info.style.whiteSpace = 'pre-line';
    if (okBtn) okBtn.disabled = plan + ist === 0;
  }
  unknownCb.addEventListener('change', updateInfo);
  fillList();
  void d;
  return dialog({
    title: p.valueName + ' importieren', message: p.fileName, width: 720,
    body: el('div', {}, seg, list, info, createRow),
    onShown() { updateInfo(); },
    buttons: [
      { text: 'Abbrechen', value: null },
      { text: 'Übernehmen', style: 'primary', ref: b => { okBtn = b; }, onClick: () => ({ createUnknown: unknownCb.checked }) },
    ],
  });
}

// ------------------------------------------------------------ Hilfe

export function helpDialog() {
  const rows = [
    ['Strg+1 / Strg+2', 'Erfassung / Auswertung'],
    ['Strg+I / Strg+E', 'Importieren… / Exportieren…'],
    ['Alt+N', 'Neue Kostenstelle'],
    ['Strg+G', 'Gruppen verwalten'],
    ['Strg+B', 'Seitenleiste ein-/ausblenden'],
    ['Entf', 'Zellen bzw. Kommentar löschen'],
    ['Enter / Doppelklick', 'Zelle bzw. Kommentar bearbeiten'],
    ['Strg+C / Strg+V', 'Zellen kopieren / einfügen (auch aus Excel)'],
    ['Pfeiltasten', 'Zelle bzw. Datenpunkt wechseln'],
    ['Bild↑ / Bild↓', 'Seite wechseln (Kostenstellenvergleich)'],
    ['Rechtsklick', 'Kontextmenü in Seitenleiste und Grafik'],
  ];
  const t = el('table', { class: 'help-table' }, rows.map(([k, v]) => el('tr', {}, el('td', { text: k }), el('td', { text: v }))));
  return dialog({
    title: 'Tastenkürzel', width: 520,
    message: 'Datendatei auf dem Server: ' + (state.data ? state.data.file : ''),
    body: el('div', {}, t, el('div', { class: 'note', text: 'Import: Eine exportierte Excel-Datei lässt sich bearbeiten und wieder einlesen (Spalten Kostenstelle, Jahr, Monat, Plan, Ist; leere Zellen ändern nichts). Alternativ Ist-Werte in den Spalten A Kostenstelle, B Monat, C Jahr, D Wert. Doppelte Kombinationen werden addiert, vorhandene Werte ersetzt.' })),
    buttons: [{ text: 'OK', value: true, style: 'primary' }],
  });
}
