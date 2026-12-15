// Erfassung: Plan/Ist je Monat für Kostenstelle und Jahr – entspricht UI/EntryPanel.cs und UI/EntryGrid.cs.
import { el } from './ui.js';
import { Sel, Series, Analysis, Fmt, MonthShort, pct, getValue } from './calc.js';
import { state, api } from './state.js';
import { distributeDialog, planFromPyDialog } from './dialogs.js';

const ROWS = ['Plan', 'Ist', 'ΔPL', 'ΔPL %', 'Ist Vorjahr'];
const EDIT_ROWS = 2;

export function createEntry(root, { onYear, costs }) {
  const title = el('div', { class: 'entry-title' });
  const sub = el('div', { class: 'entry-sub' });
  const yearLbl = el('div', { class: 'year' });
  const prev = el('button', { class: 'tb-btn', title: 'Vorjahr', 'aria-label': 'Vorjahr', text: '‹' });
  const next = el('button', { class: 'tb-btn', title: 'Folgejahr', 'aria-label': 'Folgejahr', text: '›' });
  const btnDist = el('button', { class: 'btn', text: 'Jahresplan verteilen…' });
  const btnPy = el('button', { class: 'btn', text: 'Plan aus Vorjahres-Ist…' });
  const wrap = el('div', { class: 'grid-wrap', tabindex: '0' });
  const hint = el('div', { class: 'grid-hint' });
  const rangeLbl = el('div', { class: 'grid-range' });
  const summary = el('div', { class: 'entry-sum' });
  root.append(el('div', { class: 'entry' },
    el('div', { class: 'entry-head' }, el('div', { style: { flex: '1', minWidth: '0' } }, title, sub), el('div', { class: 'yearnav' }, prev, yearLbl, next)),
    el('div', { class: 'entry-actions' }, btnDist, btnPy),
    wrap, el('div', { class: 'grid-foot' }, hint, rangeLbl), summary));
  prev.addEventListener('click', () => onYear(state.year - 1));
  next.addEventListener('click', () => onYear(state.year + 1));
  btnDist.addEventListener('click', distribute);
  btnPy.addEventListener('click', planFromPy);

  // ---------------------------------------------------------- Tabelle (Aufbau einmalig)
  const table = el('table', { class: 'grid' });
  const colgroup = el('colgroup', {}, el('col', { style: { width: '88px' } }));
  for (let c = 1; c <= 12; c++) colgroup.append(el('col'));
  colgroup.append(el('col', { class: 'yearcol' }));
  const headRow = el('tr', {}, el('th', { text: '' }));
  for (let c = 1; c <= 12; c++) headRow.append(el('th', { text: MonthShort[c] }));
  const yearHead = el('th', { class: 'yc' });
  headRow.append(yearHead);
  const tds = [];
  const tbody = el('tbody');
  ROWS.forEach((name, r) => {
    const tr = el('tr', { class: (r < EDIT_ROWS ? 'edit' : 'ro') + (r === EDIT_ROWS - 1 ? ' lastedit' : '') }, el('td', { text: name }));
    tds[r] = [];
    for (let c = 1; c <= 13; c++) {
      const td = el('td', { class: (c === 13 ? 'yc' : '') + (r < EDIT_ROWS && c <= 12 ? ' cell' : '') });
      td.dataset.r = r; td.dataset.c = c;
      tds[r][c] = td;
      tr.append(td);
    }
    tbody.append(tr);
  });
  table.append(colgroup, el('thead', {}, headRow), tbody);
  wrap.append(table);

  let plan = [], ist = [], pyIst = [];
  let editable = false;
  let cur = { r: 0, c: 1 }, anc = { r: 0, c: 1 };
  let editor = null; // {td, input, r, c}
  let mouseSel = false;

  // ---------------------------------------------------------- Werte
  const sum = a => (a.slice(1).some(v => v != null) ? a.slice(1).reduce((p, v) => p + (v ?? 0), 0) : null);
  const rowVals = r => (r === 0 ? plan : ist);
  function value(r, m) {
    switch (r) {
      case 0: return m === 13 ? sum(plan) : plan[m];
      case 1: return m === 13 ? sum(ist) : ist[m];
      case 2:
        if (m === 13) { if (!ist.slice(1).some(v => v != null)) return null; let dd = 0; for (let i = 1; i <= 12; i++) if (ist[i] != null) dd += ist[i] - (plan[i] ?? 0); return dd; }
        return ist[m] != null ? ist[m] - (plan[m] ?? 0) : null;
      case 4: return m === 13 ? sum(pyIst) : pyIst[m];
    }
    return null;
  }
  function pctValue(m) {
    if (m === 13) {
      let p = 0, dd = 0, any = false;
      for (let i = 1; i <= 12; i++) if (ist[i] != null) { any = true; p += plan[i] ?? 0; dd += ist[i] - (plan[i] ?? 0); }
      return any ? pct(dd, p) : null;
    }
    if (ist[m] == null) return null;
    return pct(ist[m] - (plan[m] ?? 0), plan[m] ?? 0);
  }

  // ---------------------------------------------------------- Anzeige
  function refresh() {
    const d = state.data;
    if (!d) return;
    const sel = state.sel, year = state.year;
    title.textContent = Sel.title(d, sel);
    const members = Sel.members(d, sel);
    if (Sel.kind(sel) === 'cost') {
      const k = members[0];
      sub.textContent = !k ? '' : k.group ? 'Gruppe ' + k.group : 'Ohne Gruppe';
    } else sub.textContent = `${members.length} Kostenstelle${members.length === 1 ? '' : 'n'} · Summe`;
    yearLbl.textContent = year;
    yearHead.textContent = 'Jahr ' + year;
    const c = Series.of(d, members, year), py = Series.of(d, members, year - 1);
    plan = c.plan.slice(); ist = c.ist.slice(); pyIst = py.ist.slice();
    editable = Sel.kind(sel) === 'cost';
    btnDist.disabled = !editable;
    btnPy.disabled = members.length === 0;
    wrap.classList.toggle('readonly', !editable);
    paint();

    const an = Analysis.fromSeries(c, py, year, c.lastIstMonth);
    if (c.anyIst(1, 12) || c.anyPlan(1, 12)) {
      const parts = [`Plan ${year}: ${Fmt.euro(an.plYear)} EUR`];
      if (an.hasAc) {
        parts.push(`Ist ${Fmt.range(1, an.upTo)}: ${Fmt.euro(an.acCum)} EUR`);
        parts.push(`Plan ${Fmt.range(1, an.upTo)}: ${Fmt.euro(an.plCum)} EUR`);
        if (an.upTo < 12) parts.push(`Erwartung Jahresende (FC): ${Fmt.euro(an.fc)} EUR`);
      }
      summary.textContent = parts.join('   ·   ');
    } else summary.textContent = `Für ${year} sind noch keine Werte erfasst.`;
  }

  function paint() {
    const goodBad = (v, zero) => (zero ? '' : (costs() ? v < 0 : v > 0) ? 'good' : 'bad');
    const r0 = Math.min(cur.r, anc.r), r1 = Math.max(cur.r, anc.r), c0 = Math.min(cur.c, anc.c), c1 = Math.max(cur.c, anc.c);
    for (let r = 0; r < ROWS.length; r++) {
      for (let c = 1; c <= 13; c++) {
        const td = tds[r][c];
        let txt, cls = '';
        if (r === 3) {
          const p = pctValue(c);
          txt = p != null ? Fmt.pct(p) + ' %' : '';
          if (p != null) cls = goodBad(p, Fmt.isZeroPct(p));
        } else {
          const v = value(r, c);
          if (r === 2) {
            txt = v != null ? (Math.abs(v) < 0.005 ? Fmt.euro(0) : (v > 0 ? '+' : '') + Fmt.euro(v)) : '';
            if (v != null) cls = goodBad(v, Math.abs(v) < 0.5);
          } else txt = Fmt.euro(v);
        }
        td.classList.toggle('good', cls === 'good');
        td.classList.toggle('bad', cls === 'bad');
        const inSel = editable && r < EDIT_ROWS && c <= 12 && r >= r0 && r <= r1 && c >= c0 && c <= c1;
        td.classList.toggle('insel', inSel);
        td.classList.toggle('cur', editable && r === cur.r && c === cur.c && r < EDIT_ROWS);
        if (editor && editor.td === td) continue;
        if (td.textContent !== txt) td.textContent = txt;
        td.style.fontSize = '';
        td.title = '';
      }
    }
    // zu lange Zahlen verkleinern
    requestAnimationFrame(() => {
      for (let r = 0; r < ROWS.length; r++) for (let c = 1; c <= 13; c++) {
        const td = tds[r][c];
        if (editor && editor.td === td) continue;
        let px = 12.5;
        while (td.scrollWidth > td.clientWidth && px > 9) { px -= 0.5; td.style.fontSize = px + 'px'; }
        if (td.scrollWidth > td.clientWidth) td.title = td.textContent;
      }
    });
    let lastIst = 0;
    for (let m = 12; m >= 1; m--) if (ist[m] != null) { lastIst = m; break; }
    rangeLbl.textContent = lastIst > 0 && lastIst < 12 ? 'Δ ' + Fmt.range(1, lastIst) : '';
    hint.className = 'grid-hint' + (editable ? '' : ' ro');
    hint.textContent = editable
      ? 'Eingabe direkt in den Zellen · Enter/Tab übernimmt · Entf löscht · Strg+C / Strg+V kopiert und fügt ein (auch aus Excel)'
      : 'Summe der Auswahl – zur Eingabe links eine Kostenstelle wählen.';
  }

  // ---------------------------------------------------------- Speichern
  function emit(changes, target) {
    if (!changes.length) return;
    if (!target && Sel.kind(state.sel) !== 'cost') return;
    const nr = target ? target.nr : Sel.key(state.sel), year = target ? target.year : state.year;
    const same = Sel.kind(state.sel) === 'cost' && Sel.key(state.sel) === nr && state.year === year;
    if (same) for (const [r, c, v] of changes) rowVals(r)[c] = v;
    paint();
    api('PUT', 'values', { changes: changes.map(([r, c, v]) => ({ nr, year, month: c, field: r === 0 ? 'plan' : 'ist', value: v })) }).catch(() => refresh());
  }

  // ---------------------------------------------------------- Bearbeiten
  function beginEdit(initial) {
    if (!editable || cur.r >= EDIT_ROWS) return;
    anc = { ...cur };
    const td = tds[cur.r][cur.c];
    const input = el('input', { class: 'cell-edit', type: 'text', inputmode: 'decimal' });
    input.value = initial ?? Fmt.editText(rowVals(cur.r)[cur.c]);
    td.textContent = '';
    td.append(input);
    editor = { td, input, r: cur.r, c: cur.c, nr: Sel.key(state.sel), year: state.year };
    paint();
    input.focus();
    if (initial == null) input.select(); else input.setSelectionRange(input.value.length, input.value.length);
    input.addEventListener('keydown', onEditorKey);
    input.addEventListener('blur', () => { if (editor && editor.input === input) commitEdit(true); });
  }

  function commitEdit(fromBlur = false) {
    if (!editor) return true;
    const t = editor.input.value.trim();
    let v = null;
    if (t !== '') {
      const p = Fmt.parse(t);
      if (p == null) {
        editor.input.classList.add('invalid');
        if (fromBlur) { cancelEdit(); }
        return false;
      }
      v = Math.round(p * 100) / 100;
    }
    const { r, c, nr, year } = editor;
    const old = getValue(state.data, nr, year, c)[r === 0 ? 'plan' : 'ist'];
    closeEditor();
    if (old !== v) emit([[r, c, v]], { nr, year }); else paint();
    return true;
  }

  function closeEditor() {
    const ed = editor;
    editor = null;
    if (ed) { ed.input.remove(); }
  }
  function cancelEdit() { closeEditor(); paint(); }

  function onEditorKey(e) {
    const k = e.key;
    if (k === 'Enter') {
      e.preventDefault(); e.stopPropagation();
      if (commitEdit()) { wrap.focus(); if (e.shiftKey) move(-1, 0, false); else enterNext(); }
    } else if (k === 'Tab') {
      e.preventDefault(); e.stopPropagation();
      if (commitEdit()) { wrap.focus(); move(0, e.shiftKey ? -1 : 1, false, true); }
    } else if (k === 'Escape') {
      e.preventDefault(); e.stopPropagation();
      cancelEdit(); wrap.focus();
    } else if (k === 'ArrowUp' || k === 'ArrowDown') {
      e.preventDefault(); e.stopPropagation();
      if (commitEdit()) { wrap.focus(); move(k === 'ArrowUp' ? -1 : 1, 0, false); }
    } else e.stopPropagation();
  }

  function enterNext() {
    if (cur.r === EDIT_ROWS - 1) { cur = { r: 0, c: Math.min(12, cur.c + 1) }; anc = { ...cur }; paint(); }
    else move(1, 0, false);
  }

  function move(dr, dc, extend, wrapAround = false) {
    let r = cur.r + dr, c = cur.c + dc;
    if (wrapAround) {
      if (c > 12) { c = 1; r++; }
      if (c < 1) { c = 12; r--; }
      if (r >= EDIT_ROWS) { r = 0; c = Math.min(12, c + (dr > 0 ? 1 : 0)); }
      if (r < 0) r = EDIT_ROWS - 1;
    }
    cur = { r: Math.max(0, Math.min(EDIT_ROWS - 1, r)), c: Math.max(1, Math.min(12, c)) };
    if (!extend) anc = { ...cur };
    paint();
  }

  function selRange() {
    return { r0: Math.min(cur.r, anc.r), r1: Math.max(cur.r, anc.r), c0: Math.min(cur.c, anc.c), c1: Math.max(cur.c, anc.c) };
  }

  function clearSelection() {
    const { r0, r1, c0, c1 } = selRange();
    const ch = [];
    for (let r = r0; r <= r1; r++) for (let c = c0; c <= c1; c++) if (rowVals(r)[c] != null) ch.push([r, c, null]);
    emit(ch);
  }

  // ---------------------------------------------------------- Ereignisse
  function cellOf(target) {
    const td = target.closest && target.closest('td');
    if (!td || td.dataset.r == null) return null;
    return { r: +td.dataset.r, c: +td.dataset.c };
  }

  wrap.addEventListener('mousedown', e => {
    if (editor && e.target === editor.input) return;
    if (editor) commitEdit(true);
    const p = cellOf(e.target);
    if (!editable || !p || p.r >= EDIT_ROWS || p.c > 12) return;
    e.preventDefault();
    wrap.focus();
    cur = p;
    if (!e.shiftKey) anc = { ...p };
    mouseSel = e.button === 0;
    paint();
  });
  wrap.addEventListener('mousemove', e => {
    if (!mouseSel || !(e.buttons & 1)) { mouseSel = false; return; }
    const p = cellOf(e.target);
    if (p && p.r < EDIT_ROWS && p.c <= 12 && (p.r !== cur.r || p.c !== cur.c)) { cur = p; paint(); }
  });
  window.addEventListener('mouseup', () => { mouseSel = false; });
  wrap.addEventListener('dblclick', e => {
    const p = cellOf(e.target);
    if (editable && p && p.r < EDIT_ROWS && p.c <= 12) { cur = p; beginEdit(null); }
  });
  wrap.addEventListener('focus', () => paint());
  wrap.addEventListener('blur', () => paint());

  wrap.addEventListener('keydown', e => {
    if (!editable || e.target !== wrap) return;
    const sh = e.shiftKey, ctrl = e.ctrlKey || e.metaKey;
    let handled = true;
    switch (e.key) {
      case 'ArrowUp': move(-1, 0, sh); break;
      case 'ArrowDown': move(1, 0, sh); break;
      case 'ArrowLeft': move(0, -1, sh); break;
      case 'ArrowRight': move(0, 1, sh); break;
      case 'Home': cur.c = 1; if (!sh) anc = { ...cur }; paint(); break;
      case 'End': cur.c = 12; if (!sh) anc = { ...cur }; paint(); break;
      case 'Tab': move(0, sh ? -1 : 1, false, true); break;
      case 'Enter': if (sh) move(-1, 0, false); else enterNext(); break;
      case 'F2': beginEdit(null); break;
      case 'Delete': clearSelection(); break;
      case 'Backspace': beginEdit(''); break;
      default:
        if (ctrl && (e.key === 'a' || e.key === 'A')) { anc = { r: 0, c: 1 }; cur = { r: EDIT_ROWS - 1, c: 12 }; paint(); break; }
        if (!ctrl && !e.altKey && e.key.length === 1 && /[0-9,.\-+−]/.test(e.key)) { beginEdit(e.key); break; }
        handled = false;
    }
    if (handled) e.preventDefault();
  });

  document.addEventListener('copy', e => {
    if (document.activeElement !== wrap || !editable) return;
    const { r0, r1, c0, c1 } = selRange();
    const lines = [];
    for (let r = r0; r <= r1; r++) {
      const cells = [];
      for (let c = c0; c <= c1; c++) cells.push(Fmt.editText(rowVals(r)[c]));
      lines.push(cells.join('\t'));
    }
    e.clipboardData.setData('text/plain', lines.join('\r\n') + '\r\n');
    e.preventDefault();
  });
  document.addEventListener('paste', e => {
    if (document.activeElement !== wrap || !editable) return;
    const text = e.clipboardData.getData('text/plain');
    e.preventDefault();
    if (!text) return;
    const lines = text.replace(/\r\n/g, '\n').replace(/\n+$/, '').split('\n');
    const { r0, c0 } = selRange();
    const ch = [];
    for (let i = 0; i < lines.length && r0 + i < EDIT_ROWS; i++) {
      const cells = lines[i].split('\t');
      for (let j = 0; j < cells.length && c0 + j <= 12; j++) {
        const t = cells[j].trim();
        let v = null;
        if (t !== '') { const p = Fmt.parse(t); if (p == null) continue; v = Math.round(p * 100) / 100; }
        if (rowVals(r0 + i)[c0 + j] !== v) ch.push([r0 + i, c0 + j, v]);
      }
    }
    emit(ch);
  });

  // ---------------------------------------------------------- Planung
  async function distribute() {
    if (Sel.kind(state.sel) !== 'cost') return;
    const d = state.data, mem = Sel.members(d, state.sel), year = state.year;
    const c = Series.of(d, mem, year), py = Series.of(d, mem, year - 1);
    const pyArr = py.ist.map((v, m) => (m === 0 ? 0 : v ?? 0));
    const r = await distributeDialog(Sel.title(d, state.sel), year, c.planSum(1, 12), pyArr);
    if (!r) return;
    const nr = Sel.key(state.sel);
    await api('PUT', 'values', { changes: r.slice(1).map((v, i) => ({ nr, year, month: i + 1, field: 'plan', value: v })) }).catch(() => {});
  }

  async function planFromPy() {
    const d = state.data, mem = Sel.members(d, state.sel), year = state.year;
    if (!mem.length) return;
    let total = 0, months = 0;
    for (let m = 1; m <= 12; m++) {
      let any = false;
      for (const k of mem) { const v = getValue(d, k.nr, year - 1, m).ist; if (v != null) { total += v; any = true; } }
      if (any) months++;
    }
    const p = await planFromPyDialog(Sel.title(d, state.sel), year, total, months, mem.length);
    if (p == null) return;
    const f = 1 + p / 100;
    const changes = [];
    for (const k of mem) for (let m = 1; m <= 12; m++) {
      const v = getValue(d, k.nr, year - 1, m).ist;
      if (v != null) changes.push({ nr: k.nr, year, month: m, field: 'plan', value: Math.round(v * f * 100) / 100 });
    }
    if (changes.length) await api('PUT', 'values', { changes }).catch(() => {});
  }

  return { refresh, focus: () => wrap.focus(), commitPending: () => commitEdit(true) };
}
