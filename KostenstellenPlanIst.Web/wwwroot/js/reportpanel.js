// Auswertung mit Steuerleiste und interaktiver Grafik – entspricht UI/ReportPanel.cs und UI/ChartView.cs.
import { el, showMenu, download, toast } from './ui.js';
import { Sel, Fmt, MonthLong, years, findComment, defaultUpTo, display, hasUngrouped } from './calc.js';
import { state, settings, api } from './state.js';
import { render, describe, contains, VIEW_NAMES } from './report.js';
import { commentDialog } from './dialogs.js';

export function createReport(root, { onSelect, onYear, onCostsChanged }) {
  const o = {
    view: Math.min(2, Math.max(0, settings.get('auswertung.ansicht', 0))),
    unit: Math.min(2, Math.max(0, settings.get('auswertung.einheit', 1))),
    costs: settings.get('auswertung.kosten', true),
    kpis: settings.get('auswertung.kennzahlen', true),
    byGroups: settings.get('auswertung.gruppen', false),
    sel: '*', year: state.year, upTo: 12, page: 0,
    interactive: true, selObject: null, selMonth: -1, selComment: null, dragComment: null, dragDelta: { x: 0, y: 0 },
  };
  let upToOverride = null;
  let last = null;

  const pop = () => el('select', { class: 'pop' });
  const sView = pop(), sSel = pop(), sYear = pop(), sUpTo = pop(), sUnit = pop();
  VIEW_NAMES.forEach((n, i) => sView.append(el('option', { value: i, text: n })));
  ['EUR', 'TEUR', 'Mio. EUR'].forEach((n, i) => sUnit.append(el('option', { value: i, text: n })));
  sUpTo.append(el('option', { value: 0, text: 'kein Ist' }));
  for (let m = 1; m <= 12; m++) sUpTo.append(el('option', { value: m, text: MonthLong[m] }));
  const check = (text, v) => { const i = el('input', { type: 'checkbox' }); i.checked = v; return [el('label', { class: 'check' }, i, text), i]; };
  const [lCosts, cCosts] = check('Kosten', o.costs);
  const [lKpis, cKpis] = check('Kennzahlen', o.kpis);
  const [lGroups, cGroups] = check('Gruppen', o.byGroups);
  lCosts.title = 'Kosten: weniger Ist als Plan ist gut (grün). Ausschalten für Erlöse o. Ä.';
  const bComment = el('button', { class: 'btn', text: '💬 Kommentar…', title: 'Kommentar zum gewählten Datenpunkt (Enter, Doppelklick)' });
  const bPng = el('button', { class: 'btn', text: 'Als PNG sichern…' });
  const pair = (label, s) => el('label', { class: 'rp-pair' }, el('span', { text: label }), s);
  const chart = el('div', { class: 'chart', tabindex: '0', 'aria-label': 'Auswertung' });
  root.append(el('div', { class: 'report' },
    el('div', { class: 'rp-controls' }, pair('Ansicht', sView), pair('Auswahl', sSel), pair('Jahr', sYear), pair('bis', sUpTo), pair('Einheit', sUnit),
      lCosts, lKpis, lGroups, el('div', { class: 'rp-btns' }, bComment, bPng)),
    chart));
  sView.value = o.view; sUnit.value = o.unit;

  sView.addEventListener('change', () => { o.view = +sView.value; o.page = 0; clearSelection(false); settings.set('auswertung.ansicht', o.view); changed(); });
  sUnit.addEventListener('change', () => { o.unit = +sUnit.value; settings.set('auswertung.einheit', o.unit); changed(); });
  sUpTo.addEventListener('change', () => { upToOverride = +sUpTo.value; o.upTo = upToOverride; changed(); });
  sYear.addEventListener('change', () => onYear(+sYear.value));
  sSel.addEventListener('change', () => onSelect(sSel.value));
  cCosts.addEventListener('change', () => { o.costs = cCosts.checked; settings.set('auswertung.kosten', o.costs); changed(); onCostsChanged(); });
  cKpis.addEventListener('change', () => { o.kpis = cKpis.checked; settings.set('auswertung.kennzahlen', o.kpis); changed(); });
  cGroups.addEventListener('change', () => { o.byGroups = cGroups.checked; o.page = 0; settings.set('auswertung.gruppen', o.byGroups); changed(); });
  bComment.addEventListener('click', commentForSelection);
  bPng.addEventListener('click', savePng);

  function changed() { updateVisibility(); draw(); }
  function updateVisibility() { lGroups.style.display = o.view === 1 && o.sel === '*' ? '' : 'none'; }

  /** Auswahl und Jahr übernehmen. */
  function show(yearChanged) {
    if (o.sel !== state.sel || o.year !== state.year) { o.page = 0; clearSelection(false); }
    if (yearChanged) upToOverride = null;
    o.sel = state.sel; o.year = state.year;
    refresh();
  }

  function refresh() {
    const d = state.data;
    if (!d) return;
    if (!Sel.isValid(d, o.sel)) o.sel = '*';
    // Auswahl
    const opts = [el('option', { value: '*', text: 'Alle Kostenstellen' })];
    if (d.groups.length || hasUngrouped(d)) {
      const og = el('optgroup', { label: 'Gruppen' });
      for (const g of d.groups) og.append(el('option', { value: 'G:' + g, text: 'Gruppe ' + g }));
      if (hasUngrouped(d)) og.append(el('option', { value: 'U', text: 'Ohne Gruppe' }));
      opts.push(og);
    }
    if (d.costCenters.length) {
      const og = el('optgroup', { label: 'Kostenstellen' });
      for (const k of d.costCenters) og.append(el('option', { value: 'K:' + k.nr, text: display(k) }));
      opts.push(og);
    }
    sSel.replaceChildren(...opts);
    sSel.value = o.sel;
    // Jahre: vorhandene ± 1 und aktuelles
    const ys = new Set(years(d)); ys.add(new Date().getFullYear()); ys.add(o.year);
    const list = [...ys].sort((a, b) => a - b);
    sYear.replaceChildren();
    for (let y = list[list.length - 1] + 1; y >= list[0] - 1; y--) sYear.append(el('option', { value: y, text: y }));
    sYear.value = o.year;
    o.upTo = upToOverride ?? defaultUpTo(d, o.sel, o.year);
    sUpTo.value = o.upTo;
    // Auswahl in der Grafik auf neuen Datenstand beziehen
    if (o.selComment) o.selComment = findComment(d, o.selComment.object, o.selComment.year, o.selComment.month);
    updateVisibility();
    draw();
  }

  // ---------------------------------------------------------- Zeichnen
  function size() { return { w: Math.max(300, Math.floor(chart.clientWidth)), h: Math.max(200, Math.floor(chart.clientHeight)) }; }
  function draw() {
    if (!state.data || !root.classList.contains('on')) return;
    const { w, h } = size();
    o.interactive = true;
    const r = render(state.data, o, w, h);
    chart.innerHTML = r.svg;
    last = r.res;
    chart.title = '';
  }
  new ResizeObserver(() => draw()).observe(chart);

  // ---------------------------------------------------------- Treffer
  const pos = e => { const b = chart.getBoundingClientRect(); return { x: e.clientX - b.left, y: e.clientY - b.top }; };
  const markerAt = p => last && [...last.markers].reverse().find(m => (p.x - m.cx) ** 2 + (p.y - m.cy) ** 2 <= (m.r + 3) ** 2);
  const footerAt = p => last && (last.footerItems.find(f => contains(f.rect, p.x, p.y)) || {}).comment;
  const pointAt = p => last && ([...last.points].reverse().find(h => contains(h.rect, p.x, p.y) && h.month > 0) || last.points.find(h => contains(h.rect, p.x, p.y)));

  function clearSelection(redraw = true) {
    o.selObject = null; o.selMonth = -1; o.selComment = null;
    if (redraw) draw();
  }

  function setPage(p) {
    if (!last) return;
    p = Math.max(0, Math.min(last.pageCount - 1, p));
    if (p === o.page) return;
    o.page = p;
    clearSelection();
  }

  let drag = null; // {comment, x0, y0, moved}
  // Doppelklick selbst erkennen: die Grafik wird nach jedem Klick neu gezeichnet, dabei geht das native dblclick verloren
  let lastDown = { t: 0, x: 0, y: 0 };
  chart.addEventListener('mousedown', e => {
    chart.focus();
    if (!last) return;
    const p = pos(e);
    const now = performance.now();
    const isDouble = e.button === 0 && now - lastDown.t < 450 && Math.abs(e.clientX - lastDown.x) < 6 && Math.abs(e.clientY - lastDown.y) < 6;
    lastDown = isDouble ? { t: 0, x: 0, y: 0 } : { t: e.button === 0 ? now : 0, x: e.clientX, y: e.clientY };
    if (isDouble) {
      e.preventDefault();
      if (o.selObject != null) editComment(o.selObject, Math.max(0, o.selMonth));
      return;
    }
    if (last.pageCount > 1 && e.button === 0) {
      if (contains(last.prevPage, p.x, p.y)) { setPage(o.page - 1); return; }
      if (contains(last.nextPage, p.x, p.y)) { setPage(o.page + 1); return; }
    }
    const m = markerAt(p);
    if (m) {
      o.selComment = m.comment; o.selObject = m.comment.object; o.selMonth = m.comment.month;
      if (e.button === 0) { drag = { comment: m.comment, x0: e.clientX, y0: e.clientY, moved: false }; e.preventDefault(); }
      draw();
      return;
    }
    const fc = footerAt(p);
    if (fc) { o.selComment = fc; o.selObject = fc.object; o.selMonth = fc.month; draw(); return; }
    const hp = pointAt(p);
    if (hp) {
      o.selObject = hp.object; o.selMonth = hp.month;
      o.selComment = findComment(state.data, hp.object, o.year, hp.month);
      draw();
      return;
    }
    clearSelection();
  });
  window.addEventListener('mousemove', e => {
    if (drag) {
      const dx = e.clientX - drag.x0, dy = e.clientY - drag.y0;
      if (!drag.moved && Math.abs(dx) + Math.abs(dy) < 3) return;
      drag.moved = true;
      o.dragComment = drag.comment;
      o.dragDelta = { x: dx, y: dy };
      chart.classList.add('drag');
      draw();
      return;
    }
    if (!last || e.target.closest('.chart') !== chart) return;
    const p = pos(e);
    const overPage = last.pageCount > 1 && (contains(last.prevPage, p.x, p.y) || contains(last.nextPage, p.x, p.y));
    chart.style.cursor = markerAt(p) ? 'move' : overPage ? 'pointer' : '';
    const hp = pointAt(p);
    chart.title = markerAt(p) ? 'Kommentarmarke verschieben · Doppelklick bearbeitet' : hp ? hp.label + ' – Doppelklick für Kommentar' : '';
  });
  window.addEventListener('mouseup', () => {
    if (!drag) return;
    const c = drag.comment, moved = drag.moved, dd = o.dragDelta;
    drag = null;
    o.dragComment = null; o.dragDelta = { x: 0, y: 0 };
    chart.classList.remove('drag');
    if (moved) {
      const dx = Math.round((c.dx + dd.x) * 10) / 10, dy = Math.round((c.dy + dd.y) * 10) / 10;
      c.dx = dx; c.dy = dy; // sofort zeigen
      draw();
      api('PUT', 'comments', { object: c.object, year: c.year, month: c.month, dx, dy }).catch(() => {});
    } else draw();
  });
  chart.addEventListener('contextmenu', e => {
    e.preventDefault();
    if (!last) return;
    const p = pos(e);
    let obj = null, month = 0;
    const m = markerAt(p), fc = footerAt(p), hp = pointAt(p);
    if (m) { obj = m.comment.object; month = m.comment.month; o.selComment = m.comment; }
    else if (fc) { obj = fc.object; month = fc.month; o.selComment = fc; }
    else if (hp) { obj = hp.object; month = hp.month; o.selComment = findComment(state.data, obj, o.year, month); }
    if (obj == null) return;
    o.selObject = obj; o.selMonth = month;
    draw();
    const c = findComment(state.data, obj, o.year, month);
    const items = [{ text: c ? 'Kommentar bearbeiten…' : 'Kommentar hinzufügen…', shortcut: 'Enter', action: () => editComment(obj, month) }];
    if (c) {
      items.push({ text: 'Kommentar löschen', shortcut: 'Entf', action: () => deleteComment(c) });
      items.push({ text: 'Marke an Standardposition', disabled: !(Math.abs(c.dx) > 0.01 || Math.abs(c.dy) > 0.01), action: () => api('PUT', 'comments', { object: c.object, year: c.year, month: c.month, dx: 0, dy: 0 }).catch(() => {}) });
    }
    showMenu(items, e.clientX, e.clientY);
  });

  chart.addEventListener('keydown', e => {
    if (!last) return;
    switch (e.key) {
      case 'Enter':
        if (o.selComment) editComment(o.selComment.object, o.selComment.month);
        else if (o.selObject != null) editComment(o.selObject, Math.max(0, o.selMonth));
        break;
      case 'Delete': case 'Backspace': {
        const c = o.selComment || (o.selObject != null ? findComment(state.data, o.selObject, o.year, Math.max(0, o.selMonth)) : null);
        if (c) deleteComment(c);
        break;
      }
      case 'PageDown': setPage(o.page + 1); break;
      case 'PageUp': setPage(o.page - 1); break;
      case 'Escape': clearSelection(); break;
      case 'ArrowLeft': case 'ArrowRight': case 'ArrowUp': case 'ArrowDown': {
        const pts = last.points;
        if (!pts.length) break;
        const fwd = e.key === 'ArrowRight' || e.key === 'ArrowDown';
        const ordered = [...pts].sort((a, b) => (o.view === 0 ? a.rect.x - b.rect.x : a.rect.y - b.rect.y));
        const oi = ordered.findIndex(p => p.object === o.selObject && p.month === o.selMonth);
        const ni = oi < 0 ? 0 : Math.max(0, Math.min(ordered.length - 1, oi + (fwd ? 1 : -1)));
        const np = ordered[ni];
        o.selObject = np.object; o.selMonth = np.month;
        o.selComment = findComment(state.data, np.object, o.year, np.month);
        draw();
        break;
      }
      default: return;
    }
    e.preventDefault();
  });

  // ---------------------------------------------------------- Kommentare
  async function deleteComment(c) {
    o.selComment = null;
    await api('PUT', 'comments', { object: c.object, year: c.year, month: c.month, text: '' }).catch(() => {});
  }

  function commentForSelection() {
    if (o.selComment) return editComment(o.selComment.object, o.selComment.month);
    if (o.selObject != null) return editComment(o.selObject, Math.max(0, o.selMonth));
    // ohne Auswahl: Jahr bzw. Summe der Auswahl
    return editComment(o.sel, 0);
  }

  async function editComment(obj, month) {
    const d = state.data;
    const c = findComment(d, obj, o.year, month);
    const r = await commentDialog(describe(d, o, obj, month), c);
    if (!r) return;
    if (r.reset && c) { await api('PUT', 'comments', { object: obj, year: o.year, month, dx: 0, dy: 0 }).catch(() => {}); return; }
    await api('PUT', 'comments', { object: obj, year: o.year, month, text: r.text }).catch(() => {});
    o.selComment = findComment(state.data, obj, o.year, month);
    o.selObject = obj; o.selMonth = month;
    draw();
    chart.focus();
  }

  // ---------------------------------------------------------- PNG
  async function savePng() {
    const d = state.data;
    const { w, h } = size();
    const copy = { ...o, interactive: false, selObject: null, selMonth: -1, selComment: null, dragComment: null };
    const W = Math.max(800, w), H = Math.max(500, h);
    const { svg } = render(d, copy, W, H);
    const scale = 2;
    const img = new Image();
    const url = URL.createObjectURL(new Blob([svg], { type: 'image/svg+xml;charset=utf-8' }));
    try {
      await new Promise((res, rej) => { img.onload = res; img.onerror = () => rej(new Error('Grafik konnte nicht gezeichnet werden.')); img.src = url; });
      const cv = document.createElement('canvas');
      cv.width = W * scale; cv.height = H * scale;
      const ctx = cv.getContext('2d');
      ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, cv.width, cv.height);
      ctx.drawImage(img, 0, 0, cv.width, cv.height);
      const blob = await new Promise(res => cv.toBlob(res, 'image/png'));
      const name = `${Sel.title(d, o.sel)} ${VIEW_NAMES[o.view]} ${o.year}`.replace(/[\\/:*?"<>|]/g, '_') + '.png';
      download(blob, name);
      toast('PNG gesichert: ' + name);
    } catch (e) {
      toast('PNG konnte nicht gesichert werden: ' + e.message, 'error');
    } finally { URL.revokeObjectURL(url); }
  }

  return {
    show, refresh, draw,
    get costs() { return o.costs; },
    describeUnit: () => Fmt.unitName(o.unit),
  };
}
