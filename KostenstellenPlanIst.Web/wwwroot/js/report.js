// Auswertungen nach IBCS als SVG – entspricht Report/ReportRenderer.cs der Desktop-App.
import { Analysis, Series, Sel, Fmt, MonthShort, MonthLong, pct, findComment, inGroup, hasUngrouped, display } from './calc.js';
import { esc, measure, FONT } from './ui.js';

// IBCS-Farben: nur Grau, Schwarz, Grün (gut) und Rot (schlecht)
export const C = {
  ink: '#1d1d1f', ac: '#404042', pl: '#404042', grey: '#808085', light: '#dedee2', yearBg: '#f2f2f4',
  good: '#2c9648', bad: '#d63027', neutral: '#a0a0a5', marker: '#262628', highlight: '#eaeaee', ring: '#0a84ff',
};

export const VIEW_NAMES = ['Monatsverlauf', 'Kostenstellenvergleich', 'Größte Abweichungen'];
export const LARGEST_TOP_N = 10;

const r4 = v => Math.round(v * 100) / 100;
const rect = (x, y, w, h) => ({ x, y, w, h });
const ltrb = (l, t, r, b) => ({ x: Math.min(l, r), y: Math.min(t, b), w: Math.abs(r - l), h: Math.abs(b - t) });
export const contains = (r, px, py) => r && px >= r.x && px <= r.x + r.w && py >= r.y && py <= r.y + r.h;

/**
 * Zeichnet die Auswertung. o: {view, sel, year, upTo, unit, costs, kpis, byGroups, page,
 * interactive, selObject, selMonth, selComment, dragComment, dragDelta}
 */
export function render(d, o, width, height) {
  const out = [];
  const res = { points: [], markers: [], footerItems: [], pageCount: 1, page: 0, prevPage: null, nextPage: null, title: '' };
  const markerRequests = [];

  // ---------------------------------------------------------- Hilfen
  const baseY = (y, px, v) => (v === 't' ? y + px * 0.93 : v === 'm' ? y + px * 0.35 : y - px * 0.28);
  function text(s, px, bold, color, x, y, h = 'l', v = 't', extra = '') {
    const anchor = h === 'c' ? 'middle' : h === 'r' ? 'end' : 'start';
    out.push(`<text x="${r4(x)}" y="${r4(baseY(y, px, v))}" font-size="${px}" ${bold ? 'font-weight="600" ' : ''}fill="${color}" text-anchor="${anchor}"${extra}>${esc(s)}</text>`);
  }
  function fit(s, px, bold, w) {
    if (w <= 0) return '';
    if (measure(s, px, bold) <= w) return s;
    let lo = 0, hi = s.length;
    while (lo < hi) {
      const mid = (lo + hi + 1) >> 1;
      if (measure(s.slice(0, mid) + '…', px, bold) <= w) lo = mid; else hi = mid - 1;
    }
    return lo > 0 ? s.slice(0, lo).trimEnd() + '…' : '';
  }
  function textBox(s, px, bold, color, r, h = 'l', v = 'm') {
    const t = fit(s, px, bold, r.w);
    if (!t) return;
    const x = h === 'c' ? r.x + r.w / 2 : h === 'r' ? r.x + r.w : r.x;
    const y = v === 'm' ? r.y + r.h / 2 : v === 't' ? r.y : r.y + r.h;
    text(t, px, bold, color, x, y, h, v);
  }
  function wrap(s, px, w) {
    const lines = [];
    for (const para of String(s).split('\n')) {
      const words = para.split(/(\s+)/);
      let line = '';
      for (const wd of words) {
        const cand = line + wd;
        if (line && measure(cand.trimEnd(), px) > w) {
          lines.push(line.trimEnd());
          line = wd.trimStart();
          while (measure(line, px) > w && line.length > 1) {
            let k = line.length;
            while (k > 1 && measure(line.slice(0, k), px) > w) k--;
            lines.push(line.slice(0, k));
            line = line.slice(k);
          }
        } else line = cand;
      }
      lines.push(line.trimEnd());
    }
    return lines;
  }
  const fill = (c, r) => { if (r.w > 0 && r.h > 0) out.push(`<rect x="${r4(r.x)}" y="${r4(r.y)}" width="${r4(r.w)}" height="${r4(r.h)}" fill="${c}"/>`); };
  const strokeRect = (c, w, r) => out.push(`<rect x="${r4(r.x)}" y="${r4(r.y)}" width="${r4(r.w)}" height="${r4(r.h)}" fill="#fff" stroke="${c}" stroke-width="${w}"/>`);
  const line = (c, w, x1, y1, x2, y2, extra = '') => out.push(`<line x1="${r4(x1)}" y1="${r4(y1)}" x2="${r4(x2)}" y2="${r4(y2)}" stroke="${c}" stroke-width="${w}"${extra}/>`);
  const circle = (c, cx, cy, r) => out.push(`<circle cx="${r4(cx)}" cy="${r4(cy)}" r="${r4(r)}" fill="${c}"/>`);

  const u = o.unit;
  const deltaColor = dv => (Fmt.isZero(dv, u) ? C.neutral : (o.costs ? dv < 0 : dv > 0) ? C.good : C.bad);
  const pctColor = p => (Fmt.isZeroPct(p) ? C.neutral : (o.costs ? p < 0 : p > 0) ? C.good : C.bad);
  const what = (o.costs ? 'Kosten' : 'Werte') + ' in ' + Fmt.unitName(u);
  const requestMarker = (obj, month, x, y) => { const c = findComment(d, obj, o.year, month); if (c) markerRequests.push({ c, x, y }); };
  const isSelComment = c => o.selComment && o.selComment.object === c.object && o.selComment.year === c.year && o.selComment.month === c.month;

  function drawMarker(cx, cy, r, n, selected) {
    if (selected) out.push(`<circle cx="${r4(cx)}" cy="${r4(cy)}" r="${r4(r + 3)}" fill="none" stroke="${C.ring}" stroke-width="2.2"/>`);
    circle(C.marker, cx, cy, r);
    text(String(n), r * 1.18, true, '#fff', cx, cy + 0.5, 'c', 'm');
  }

  // ---------------------------------------------------------- Ablauf
  out.push(`<rect x="0" y="0" width="${width}" height="${height}" fill="#fff"/>`);
  const pad = 22;
  const area = ltrb(pad, 16, width - pad, height - 14);
  const finish = () => ({
    svg: `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" font-family='${FONT}'>${out.join('')}</svg>`,
    res,
  });
  if (area.w < 200 || area.h < 160) return finish();

  if (d.costCenters.length === 0) {
    text('Noch keine Kostenstellen', 16, true, C.ink, width / 2, height / 2 - 12, 'c', 'm');
    text('Lege links mit „+“ eine Kostenstelle an oder importiere Ist-Werte.', 13, false, C.grey, width / 2, height / 2 + 12, 'c', 'm');
    return finish();
  }

  const an = Analysis.of(d, o.sel, o.year, o.upTo);
  let rows = null;
  let wer = Sel.title(d, o.sel);
  if (o.view === 1) { const r = comparisonRows(); rows = r.rows; wer = r.wer; }
  else if (o.view === 2) rows = largestRows();

  // Titelblock (IBCS: Wer, Was, Wann)
  let scen, wann;
  if (o.view === 0) { scen = an.hasAc ? 'PL, AC, ΔPL, ΔPL%' : 'PL'; wann = 'Jan–Dez ' + o.year; }
  else { scen = 'AC, PL, ΔPL, ΔPL%'; wann = (an.upTo > 0 ? Fmt.range(1, an.upTo) : 'kein Ist') + ' ' + o.year; }
  const was = what + (o.view === 1 ? ', kumuliert' : o.view === 2 ? ', größte Abweichungen kumuliert' : '');
  let y = area.y;
  text(wer, 17, true, C.ink, area.x, y); y += 24;
  text(was, 13, false, C.ink, area.x, y); y += 19;
  text(scen + ' | ' + wann, 13, false, C.ink, area.x, y); y += 19;
  res.title = wer + ' – ' + was + ' – ' + scen + ' | ' + wann;

  if (o.kpis && area.h > 420) {
    y += 10;
    drawTiles(rect(area.x, y, area.w, 96), an);
    y += 96;
  }
  y += 18;

  const areaBottom = area.y + area.h, areaRight = area.x + area.w;
  const commentCount = countComments(rows);
  const footerLine = 19;
  let footerH = 0;
  const side = rows == null && area.w > 560;
  const sideW = side ? Math.min(340, Math.max(180, area.w * 0.24)) : 0;
  if (commentCount > 0 && !side) {
    const maxLines = Math.max(1, Math.floor((areaBottom - y) * 0.28 / footerLine));
    footerH = Math.min(commentCount, maxLines) * footerLine + 14;
  }
  const chart = ltrb(area.x, y, areaRight - (side ? sideW + 24 : 0), areaBottom - footerH);
  if (rows) drawRows(chart, rows, an); else drawMonthly(chart, an);

  // Kommentarmarken nummerieren und zeichnen
  const ordered = o.view === 0
    ? markerRequests.slice().sort((a, b) => a.x - b.x || a.y - b.y)
    : markerRequests.slice().sort((a, b) => a.y - b.y || a.x - b.x);
  ordered.forEach((m, i) => {
    const c = m.c;
    let dx = c.dx, dy = c.dy;
    if (o.dragComment && isSame(o.dragComment, c)) { dx += o.dragDelta.x; dy += o.dragDelta.y; }
    const cx = m.x + dx, cy = m.y + dy, rad = 9;
    drawMarker(cx, cy, rad, i + 1, o.interactive && isSelComment(c));
    res.markers.push({ comment: c, cx, cy, defX: m.x, defY: m.y, r: rad, n: i + 1 });
  });

  // Kommentartexte rechts neben dem Diagramm (Monatsverlauf)
  if (side) {
    const px0 = areaRight - sideW;
    let py = y;
    const bottom = areaBottom;
    text('Kommentare', 12.5, true, C.ink, px0, py);
    py += 24;
    if (ordered.length === 0) {
      const leer = o.interactive ? 'Noch keine Kommentare. Mit „Kommentar…“ einen Monat kommentieren.' : 'Keine Kommentare';
      wrap(leer, 12.5, sideW).forEach((ln, i) => text(ln, 12.5, false, C.grey, px0, py + i * 17));
    }
    const tw = sideW - 26;
    for (let i = 0; i < ordered.length; i++) {
      const c = ordered[i].c;
      const lines = wrap(commentLabel(c) + c.text, 12.5, tw);
      let th = lines.length * 17;
      const last = py + Math.max(th, 18) > bottom - 20 && i < ordered.length - 1;
      if (py + 18 > bottom) break;
      if (last) { text(`… und ${ordered.length - i} weitere Kommentare`, 12.5, false, C.grey, px0 + 26, py); break; }
      const maxLines = Math.max(1, Math.floor((bottom - py) / 17));
      const shown = lines.slice(0, maxLines);
      if (lines.length > maxLines) shown[maxLines - 1] = fit(shown[maxLines - 1] + ' …', 12.5, false, tw);
      th = shown.length * 17;
      const itemRect = rect(px0 - 4, py - 3, sideW + 4, Math.max(th, 18) + 6);
      if (o.interactive && isSelComment(c)) fill(C.highlight, itemRect);
      drawMarker(px0 + 9, py + 9, 7.5, i + 1, false);
      shown.forEach((ln, k) => text(ln, 12.5, false, C.ink, px0 + 26, py + k * 17));
      res.footerItems.push({ comment: c, rect: itemRect });
      py += Math.max(th, 18) + 10;
    }
  }

  // Kommentartexte unter dem Diagramm
  if (ordered.length > 0 && !side) {
    const fy = areaBottom - footerH + 12;
    const maxLines = Math.floor((footerH - 14) / footerLine);
    for (let i = 0; i < ordered.length && i < maxLines; i++) {
      const c = ordered[i].c;
      const last = i === maxLines - 1 && ordered.length > maxLines;
      const rowRect = rect(area.x, fy + i * footerLine, area.w, footerLine);
      if (o.interactive && isSelComment(c)) fill(C.highlight, rowRect);
      drawMarker(area.x + 9, rowRect.y + footerLine / 2, 7.5, i + 1, false);
      const txt = last ? `… und ${ordered.length - maxLines + 1} weitere Kommentare` : commentLabel(c) + c.text.replace(/\n/g, ' · ');
      textBox(txt, 12.5, false, C.ink, ltrb(area.x + 24, rowRect.y, areaRight, rowRect.y + rowRect.h));
      res.footerItems.push({ comment: c, rect: rowRect });
    }
  }
  return finish();

  // ==========================================================================

  function isSame(a, b) { return a.object === b.object && a.year === b.year && a.month === b.month; }

  function commentLabel(c) {
    if (o.view === 0) return c.month === 0 ? 'Jahr: ' : MonthShort[c.month] + ': ';
    if (c.month > 0) return MonthShort[c.month] + ': ';
    if (c.object === o.sel && o.view !== 1) return 'Summe: ';
    return (Sel.kind(c.object) === 'cost' ? Sel.key(c.object) : Sel.title(d, c.object)) + ': ';
  }

  function countComments(rowsList) {
    if (rowsList == null) return d.comments.filter(c => c.object === o.sel && c.year === o.year).length;
    return rowsList.filter(r => r.object != null && findComment(d, r.object, o.year, r.month)).length;
  }

  // ---------------------------------------------------------- Kacheln
  function drawTiles(r, a) {
    const gap = 12, w = (r.w - 3 * gap) / 4;
    const range = a.upTo > 0 ? Fmt.range(1, a.upTo) : '–';
    tile(rect(r.x, r.y, w, r.h), 'AC ' + range + ' ' + o.year,
      a.hasAc ? Fmt.num(a.acCum, u) : '–',
      a.hasAc ? [['PL ' + Fmt.num(a.plCum, u) + '   ΔPL ', C.grey], [Fmt.signed(a.deltaCum, u), deltaColor(a.deltaCum)], ['   ', C.grey], [Fmt.pct(a.deltaCumPct) + ' %', pctColor(a.deltaCumPct)]]
        : [['noch keine Ist-Werte', C.grey]], null);

    tile(rect(r.x + (w + gap), r.y, w, r.h), a.upTo >= 12 ? 'AC Jahr ' + o.year : 'Erwartung Jahresende (FC)',
      Fmt.num(a.yearValue, u),
      [['PL ' + Fmt.num(a.plYear, u) + '   ΔPL ', C.grey], [Fmt.signed(a.deltaYear, u), deltaColor(a.deltaYear)], ['   ', C.grey], [Fmt.pct(a.deltaYearPct) + ' %', pctColor(a.deltaYearPct)]],
      a.upTo >= 12 ? 'volles Ist' : 'FC = AC ' + range + ' + PL ' + Fmt.range(a.upTo + 1, 12));

    if (a.restMonths > 0) {
      const dd = a.restPerMonth - a.planPerMonth;
      const c = Fmt.isZero(dd, u) ? C.neutral : (o.costs ? dd > 0 : dd < 0) ? C.good : C.bad;
      tile(rect(r.x + 2 * (w + gap), r.y, w, r.h), 'Restbudget ' + Fmt.range(a.upTo + 1, 12), Fmt.num(a.restBudget, u),
        [['je Monat ' + Fmt.num(a.restPerMonth, u) + ' · PL ' + Fmt.num(a.planPerMonth, u), C.grey]], null, [Fmt.signed(dd, u) + ' je Monat ggü. PL', c]);
    } else {
      tile(rect(r.x + 2 * (w + gap), r.y, w, r.h), 'Restbudget', Fmt.num(a.restBudget, u), [['keine Restmonate', C.grey]], null);
    }

    if (a.cmpMonths > 0) {
      const dd = a.acCmp - a.pyCmp, p = pct(dd, a.pyCmp);
      const hint = a.cmpMonths < a.acMonths ? `nur ${a.cmpMonths} von ${a.acMonths} Monaten` : `${a.cmpMonths} Monate verglichen`;
      tile(rect(r.x + 3 * (w + gap), r.y, w, r.h), 'AC gegen Vorjahr (PY ' + (o.year - 1) + ')', Fmt.num(a.acCmp, u),
        [['PY ' + Fmt.num(a.pyCmp, u) + '   ΔPY ', C.grey], [Fmt.signed(dd, u), deltaColor(dd)], ['   ', C.grey], [Fmt.pct(p) + ' %', pctColor(p)]], hint);
    } else {
      tile(rect(r.x + 3 * (w + gap), r.y, w, r.h), 'AC gegen Vorjahr (PY ' + (o.year - 1) + ')', '–',
        [[a.acMonths === 0 ? 'noch keine Ist-Werte' : 'keine Vorjahreswerte zum Vergleich', C.grey]], null);
    }
  }

  function tile(r, label, value, parts, hint, line2) {
    out.push(`<rect x="${r4(r.x + 0.5)}" y="${r4(r.y + 0.5)}" width="${r4(r.w - 1)}" height="${r4(r.h - 1)}" rx="8" fill="#fafafb" stroke="${C.light}"/>`);
    const x = r.x + 14, maxW = r.w - 24;
    let ty = r.y + 9;
    textBox(label, 12, false, C.grey, rect(x, ty, maxW, 17)); ty += 18;
    textBox(value, 21, true, C.ink, rect(x, ty, maxW, 28)); ty += 30;
    let lx = x;
    for (const [t, c] of parts) {
      if (lx > r.x + r.w - 12) break;
      textBox(t, 12, false, c, ltrb(lx, ty, r.x + r.w - 10, ty + 17));
      lx += measure(t, 12);
    }
    ty += 17;
    if (line2) textBox(line2[0], 11.5, false, line2[1], rect(x, ty, maxW, 16));
    else if (hint) textBox(hint, 11.5, false, C.grey, rect(x, ty, maxW, 16));
  }

  // ---------------------------------------------------------- Monatsverlauf
  function drawMonthly(R0, a) {
    const cur = a.cur, obj = o.sel;
    const bandH = R0.h < 320 ? 44 : 58;
    const yearRect = ltrb(R0.x, R0.y + R0.h - bandH, R0.x + R0.w, R0.y + R0.h);
    const R = ltrb(R0.x, R0.y, R0.x + R0.w, yearRect.y - 12);
    const Rb = R.y + R.h;
    const labelW = 50, monthsLeft = R.x + labelW, monthsRight = R.x + R.w - 4;
    const w = (monthsRight - monthsLeft) / 12, lh = 16, axisH = 22;

    const ac = new Array(13).fill(null), pl = new Array(13).fill(0), dl = new Array(13).fill(null), pc = new Array(13).fill(null);
    let maxCol = 0, maxDp = 0, maxDn = 0, pPos = 0, pNeg = 0;
    for (let m = 1; m <= 12; m++) {
      ac[m] = a.acMonth(m);
      pl[m] = cur.plan[m] ?? 0;
      maxCol = Math.max(maxCol, Math.max(0, pl[m]), Math.max(0, ac[m] ?? 0));
      if (ac[m] != null) {
        dl[m] = ac[m] - pl[m];
        pc[m] = pct(dl[m], pl[m]);
        maxDp = Math.max(maxDp, dl[m]); maxDn = Math.max(maxDn, -dl[m]);
        if (pc[m] != null) { pPos = Math.max(pPos, pc[m]); pNeg = Math.max(pNeg, -pc[m]); }
      }
    }
    const anyAc = a.hasAc;
    const top = R.y;
    const pinsH = anyAc ? Math.min(96, Math.max(48, R.h * 0.17)) : 0;
    const gap = anyAc ? 10 : 0;
    const rest = R.h - pinsH - gap - axisH;
    const fixedPx = anyAc ? (2 * lh + 12 + 2 * lh) : lh + 4;
    const denom = maxCol + (anyAc ? maxDp + maxDn : 0);
    let s = denom > 0 ? (rest - fixedPx) / denom : 0;
    if (s < 0) s = 0;
    const pinsTop = top, deltaTop = top + pinsH + gap;
    const deltaBase = deltaTop + lh + maxDp * s;
    const axisY = Rb - axisH;

    fill(C.yearBg, yearRect);
    res.points.push({ rect: yearRect, object: obj, month: 0, label: 'Jahr ' + o.year });

    if (o.interactive && o.selObject === obj && o.selMonth >= 1) {
      const xc = monthsLeft + (o.selMonth - 0.5) * w;
      fill(C.highlight, ltrb(xc - w / 2 + 1, R.y, xc + w / 2 - 1, Rb));
    }
    if (o.interactive && o.selObject === obj && o.selMonth === 0)
      out.push(`<rect x="${r4(yearRect.x + 1)}" y="${r4(yearRect.y + 1)}" width="${r4(yearRect.w - 2)}" height="${r4(yearRect.h - 2)}" fill="none" stroke="${C.ring}" stroke-width="1.5"/>`);

    // ΔPL%-Nadeln
    if (anyAc) {
      const avail = pinsH - 2 * lh, ptot = pPos + pNeg;
      const pBase = pinsTop + lh + (ptot > 0 ? avail * pPos / ptot : avail / 2);
      const ps = ptot > 0 ? avail / ptot : 0;
      line(C.ac, 1, monthsLeft, pBase, monthsRight, pBase);
      text('ΔPL%', 11.5, true, C.ink, R.x, pBase, 'l', 'm');
      for (let m = 1; m <= 12; m++) {
        if (pc[m] == null) continue;
        const xc = monthsLeft + (m - 0.5) * w, len = pc[m] * ps, col = pctColor(pc[m]), yEnd = pBase - len;
        line(col, 2.2, xc, pBase, xc, yEnd);
        circle(col, xc, yEnd, 3.6);
        const lbl = Fmt.pct(pc[m]);
        if (len >= 0) text(lbl, 11.5, false, C.ink, xc, yEnd - 4, 'c', 'b');
        else text(lbl, 11.5, false, C.ink, xc, yEnd + 4, 'c', 't');
      }
    }

    // ΔPL-Balken
    if (anyAc) {
      line(C.ac, 1, monthsLeft, deltaBase, monthsRight, deltaBase);
      text('ΔPL', 11.5, true, C.ink, R.x, deltaBase, 'l', 'm');
      const bw = w * 0.55;
      for (let m = 1; m <= 12; m++) {
        if (dl[m] == null) continue;
        const xc = monthsLeft + (m - 0.5) * w, h = dl[m] * s;
        let rr = ltrb(xc - bw / 2, deltaBase, xc + bw / 2, deltaBase - h);
        if (rr.h < 1 && !Fmt.isZero(dl[m], u)) rr = rect(rr.x, deltaBase - (h >= 0 ? 1 : 0), rr.w, 1);
        fill(deltaColor(dl[m]), rr);
        const lbl = Fmt.signed(dl[m], u);
        if (h >= 0) text(lbl, 11.5, false, C.ink, xc, rr.y - 2, 'c', 'b');
        else text(lbl, 11.5, false, C.ink, xc, rr.y + rr.h + 2, 'c', 't');
      }
    }

    // Säulen AC / PL
    line(C.ac, 1.2, monthsLeft, axisY, monthsRight, axisY);
    if (anyAc) { text('PL', 11.5, true, C.ink, R.x, axisY - 6, 'l', 'b'); text('AC', 11.5, true, C.ink, R.x, axisY - 6 - 15, 'l', 'b'); }
    else text('PL', 11.5, true, C.ink, R.x, axisY - 6, 'l', 'b');
    const cw = w * 0.56, off = cw * 0.2;
    for (let m = 1; m <= 12; m++) {
      const xc = monthsLeft + (m - 0.5) * w;
      const hPl = Math.max(0, pl[m]) * s;
      let topMost;
      if (ac[m] != null) {
        const hAc = Math.max(0, ac[m]) * s;
        const rp = rect(xc - cw / 2 - off, axisY - hPl, cw, hPl);
        if (hPl > 0) strokeRect(C.pl, 1.4, rp);
        const ra = rect(xc - cw / 2 + off * 0.3, axisY - hAc, cw, hAc);
        fill(C.ac, ra);
        topMost = Math.min(rp.y, ra.y);
        text(Fmt.num(ac[m], u), 11.5, false, C.ink, xc + off * 0.3, topMost - 2, 'c', 'b');
        if (cur.plan[m] != null) text(Fmt.num(pl[m], u), 11.5, false, C.grey, xc + off * 0.3, topMost - 2 - lh, 'c', 'b');
      } else {
        const rp = rect(xc - cw / 2, axisY - hPl, cw, hPl);
        if (hPl > 0) strokeRect(C.pl, 1.4, rp);
        topMost = rp.y;
        if (cur.plan[m] != null) text(Fmt.num(pl[m], u), 11.5, false, C.grey, xc, topMost - 2, 'c', 'b');
      }
      const boldM = m === a.upTo && a.upTo < 12;
      text(MonthShort[m], 12, boldM, m <= a.upTo ? C.ink : C.grey, xc, axisY + 4, 'c', 't');
      res.points.push({ rect: ltrb(xc - w / 2, R.y, xc + w / 2, Rb), object: obj, month: m, label: MonthLong[m] + ' ' + o.year });
      requestMarker(obj, m, xc + measure(MonthShort[m], 12, true) / 2 + 12, axisY + 12);
    }
    if (anyAc && a.upTo < 12) {
      const xs = monthsLeft + a.upTo * w;
      line(C.light, 1, xs, deltaTop, xs, axisY, ' stroke-dasharray="4 3"');
    }

    // Jahreswerte als Zahlen im grauen Band
    const full = a.upTo >= 12, compact = bandH < 50;
    let bx = yearRect.x + 14;
    const cy = yearRect.y + yearRect.h / 2;
    text('Jahr ' + o.year, 13.5, true, C.ink, bx, cy, 'l', 'm');
    bx += measure('Jahr ' + o.year, 13.5, true) + 28;
    const cells = [];
    if (a.hasAc) cells.push(['AC ' + Fmt.range(1, a.upTo), Fmt.num(a.acCum, u), C.ink, full]);
    if (!full) cells.push(['FC', Fmt.num(a.fc, u), C.ink, true]);
    cells.push(['PL', Fmt.num(a.plYear, u), C.ink, false]);
    cells.push(['ΔPL', Fmt.signed(a.deltaYear, u), deltaColor(a.deltaYear), true]);
    cells.push(['ΔPL%', Fmt.pct(a.deltaYearPct), pctColor(a.deltaYearPct), true]);
    const hint = full ? 'Δ: AC gegen PL' : a.hasAc ? 'FC = AC + Rest-PL · Δ: FC gegen PL' : 'FC = AC + Rest-PL';
    const hintW = measure(hint, 11.5), markerSpace = 30;
    const yr = yearRect.x + yearRect.w;
    let cellsRight = yr - markerSpace - hintW - 20;
    const widths = cells.map(([lb, val, , b]) => compact ? measure(lb, 11.5) + 6 + measure(val, 13, b) : Math.max(measure(lb, 11.5), measure(val, 14, b)));
    const sum = widths.reduce((p, c) => p + c, 0);
    const showHint = sum + (cells.length - 1) * 16 <= cellsRight - bx;
    if (!showHint) cellsRight = yr - markerSpace;
    const cellGap = cells.length > 1 ? Math.max(4, Math.min(80, (cellsRight - bx - sum) / (cells.length - 1))) : 0;
    cells.forEach(([lb, val, col, b], i) => {
      if (compact) {
        text(lb, 11.5, false, C.grey, bx, cy, 'l', 'm');
        text(val, 13, b, col, bx + measure(lb, 11.5) + 6, cy, 'l', 'm');
      } else {
        text(lb, 11.5, false, C.grey, bx, cy - 1, 'l', 'b');
        text(val, 14, b, col, bx, cy + 1, 'l', 't');
      }
      bx += widths[i] + cellGap;
    });
    if (showHint) text(hint, 11.5, false, C.grey, yr - markerSpace, cy, 'r', 'm');
    requestMarker(obj, 0, yr - 15, cy);
  }

  // ---------------------------------------------------------- Zeilenansichten
  function rowFor(label, obj, members) {
    const s = Series.of(d, members, o.year), upTo = o.upTo;
    return mkRow({ label, object: obj, ac: s.istSum(1, upTo), pl: s.planSum(1, upTo), hasAc: s.anyIst(1, upTo), hasPl: s.anyPlan(1, upTo) });
  }
  function mkRow(r) {
    const row = Object.assign({ month: 0, isTotal: false, isRest: false, bold: false }, r);
    Object.defineProperties(row, {
      delta: { get() { return this.ac - this.pl; } },
      pct: { get() { return pct(this.ac - this.pl, this.pl); } },
    });
    return row;
  }

  function comparisonRows() {
    const list = [];
    let basis = o.sel, w = Sel.title(d, o.sel);
    if (Sel.kind(o.sel) === 'cost') {
      const k = d.byNr.get(Sel.key(o.sel));
      basis = !k || !k.group ? 'U' : 'G:' + k.group;
      w = Sel.title(d, basis);
    }
    if (basis === '*' && o.byGroups) {
      for (const g of d.groups) { const mem = inGroup(d, g); list.push(rowFor(g + ' (' + mem.length + ')', 'G:' + g, mem)); }
      if (hasUngrouped(d)) { const mem = inGroup(d, ''); list.push(rowFor('Ohne Gruppe (' + mem.length + ')', 'U', mem)); }
    } else {
      for (const k of Sel.members(d, basis)) {
        const r = rowFor(display(k), 'K:' + k.nr, [k]);
        r.bold = Sel.kind(o.sel) === 'cost' && k.nr === Sel.key(o.sel);
        list.push(r);
      }
    }
    const tot = rowFor('Summe', basis, Sel.members(d, basis));
    tot.isTotal = true;
    list.push(tot);
    return { rows: list, wer: w };
  }

  function largestRows() {
    let items = [];
    if (Sel.kind(o.sel) === 'cost') {
      const s = Series.of(d, Sel.members(d, o.sel), o.year);
      for (let m = 1; m <= o.upTo; m++) {
        if (s.ist[m] == null) continue;
        items.push(mkRow({ label: MonthLong[m], object: o.sel, month: m, ac: s.ist[m], pl: s.plan[m] ?? 0, hasAc: true, hasPl: s.plan[m] != null }));
      }
    } else {
      for (const k of Sel.members(d, o.sel)) {
        const r = rowFor(display(k), 'K:' + k.nr, [k]);
        if (r.hasAc) items.push(r);
      }
    }
    items.sort((a, b) => Math.abs(b.delta) - Math.abs(a.delta) || a.label.localeCompare(b.label, 'de'));
    const list = [];
    const topN = Math.min(items.length, LARGEST_TOP_N);
    list.push(...items.slice(0, topN));
    if (items.length > topN) {
      const restItems = items.slice(topN);
      list.push(mkRow({ label: `Übrige (${restItems.length})`, object: null, isRest: true,
        ac: restItems.reduce((p, r) => p + r.ac, 0), pl: restItems.reduce((p, r) => p + r.pl, 0), hasAc: true, hasPl: true }));
    }
    const tot = rowFor('Summe', o.sel, Sel.members(d, o.sel));
    tot.isTotal = true;
    list.push(tot);
    return list;
  }

  function drawRows(R, all, a) {
    const headerH = 26, minRow = 27, maxRow = 40;
    const body = all.filter(r => !r.isTotal);
    const total = all.find(r => r.isTotal);
    const availH = R.h - headerH - 8;
    const perPage = Math.max(1, Math.floor((availH - minRow - 6) / minRow));
    const pages = Math.max(1, Math.ceil(body.length / perPage));
    const page = Math.min(Math.max(o.page, 0), pages - 1);
    res.pageCount = pages; res.page = page;
    const pageRows = body.slice(page * perPage, page * perPage + perPage);
    const rh = Math.min(maxRow, Math.max(minRow, (availH - 6) / Math.max(1, pageRows.length + 1)));
    const Rr = R.x + R.w;

    if (a.upTo <= 0) {
      text('Noch keine Ist-Werte für ' + o.year + ' – der kumulierte Vergleich braucht mindestens einen Ist-Monat.', 13, false, C.grey, R.x, R.y + 10);
      return;
    }

    let maxVal = 0, maxDp = 0, maxDn = 0, pPos = 0, pNeg = 0;
    for (const r of body) {
      maxVal = Math.max(maxVal, Math.max(0, r.ac), Math.max(0, r.pl));
      if (r.hasAc) { maxDp = Math.max(maxDp, r.delta); maxDn = Math.max(maxDn, -r.delta); }
    }
    if (body.length === 0 && total) {
      maxVal = Math.max(total.ac, total.pl);
      maxDp = Math.max(0, total.delta); maxDn = Math.max(0, -total.delta);
    }
    for (const r of all) {
      if (!r.hasAc || r.pct == null) continue;
      pPos = Math.max(pPos, r.pct); pNeg = Math.max(pNeg, -r.pct);
    }

    const labelW = Math.min(250, Math.max(130, R.w * 0.2));
    const commentW = Math.min(300, Math.max(120, R.w * 0.2));
    const pinsW = Math.min(190, Math.max(110, R.w * 0.14));
    const colGap = 14, valLbl = 62;
    const x0 = R.x + labelW + colGap;
    const x3 = Rr - commentW;
    const pinsLeft = x3 - colGap - pinsW;
    const x2 = pinsLeft - colGap;
    const w2 = x2 - x0;
    const denom = maxVal + maxDp + maxDn;
    let s = denom > 0 ? (w2 - 3 * valLbl - colGap) / denom : 0;
    if (s < 0) s = 0;
    const barsLeft = x0, barsMax = maxVal * s;
    const deltaLeft = barsLeft + barsMax + valLbl + colGap;
    const deltaAxis = deltaLeft + valLbl + maxDn * s;
    const pinsAvail = pinsW - 2 * 44, ptot = pPos + pNeg;
    const pinsAxis = pinsLeft + 44 + (ptot > 0 ? pinsAvail * pNeg / ptot : pinsAvail / 2);
    const ps = ptot > 0 ? pinsAvail / ptot : 0;

    // Kopf
    const hy = R.y + headerH / 2;
    text(a.upTo > 0 ? Fmt.range(1, a.upTo) : '', 12, false, C.grey, R.x, hy, 'l', 'm');
    let lx = barsLeft;
    fill(C.ac, rect(lx, hy - 5, 14, 10));
    text('AC', 12, true, C.ink, lx + 18, hy, 'l', 'm');
    lx += 18 + measure('AC', 12, true) + 12;
    out.push(`<rect x="${r4(lx)}" y="${r4(hy - 5)}" width="14" height="10" fill="#fff" stroke="${C.pl}" stroke-width="1.3"/>`);
    text('PL', 12, true, C.ink, lx + 18, hy, 'l', 'm');
    text('ΔPL', 12, true, C.ink, deltaAxis, hy, 'c', 'm');
    text('ΔPL%', 12, true, C.ink, pinsAxis, hy, 'c', 'm');
    text('Kommentar', 12, true, C.ink, x3 + 4, hy, 'l', 'm');
    line(C.light, 1, R.x, R.y + headerH, Rr, R.y + headerH);

    let y = R.y + headerH + 4;
    const drawList = pageRows.slice();
    if (total) drawList.push(total);
    const axisTop = y, axisBottom = y + rh * drawList.length + 6;
    line(C.ac, 1, deltaAxis, axisTop, deltaAxis, axisBottom);
    line(C.ac, 1, pinsAxis, axisTop, pinsAxis, axisBottom);

    for (const r of drawList) {
      if (r.isTotal) { y += 6; line(C.ink, 1.4, R.x, y - 3, x2, y - 3); }
      const yc = y + rh / 2;
      const rowRect = ltrb(R.x, y, Rr, y + rh);
      if (o.interactive && r.object != null && o.selObject === r.object && o.selMonth === r.month) fill(C.highlight, rowRect);
      const bold = r.isTotal || r.bold;
      textBox(r.label, 12.5, bold, r.isRest ? C.grey : C.ink, ltrb(R.x, y, R.x + labelW, y + rh));

      // AC/PL-Balken
      const bh = Math.min(rh * 0.52, 18), poff = bh * 0.28, maxLen = barsMax + valLbl * 0.6;
      let broken = false;
      const Len = v => { const l = Math.max(0, v) * s; if (l > maxLen + 1) { broken = true; return maxLen; } return l; };
      const lpl = Len(r.pl), lac = r.hasAc ? Len(r.ac) : 0;
      if (r.hasAc) {
        if (lpl > 0) strokeRect(C.pl, 1.3, rect(barsLeft, yc - bh / 2 - poff, lpl, bh));
        fill(r.isRest ? '#96969a' : C.ac, rect(barsLeft, yc - bh / 2 + poff * 0.4, lac, bh));
        if (broken) drawBreak(barsLeft + maxLen - 10, yc, bh);
        text(Fmt.num(r.ac, u), 11.5, bold, C.ink, barsLeft + Math.max(lac, lpl) + 5, yc, 'l', 'm');
      } else {
        if (lpl > 0) strokeRect(C.pl, 1.3, rect(barsLeft, yc - bh / 2, lpl, bh));
        if (broken) drawBreak(barsLeft + maxLen - 10, yc, bh);
        text(r.hasPl ? Fmt.num(r.pl, u) + ' (PL)' : '–', 11.5, false, C.grey, barsLeft + lpl + 5, yc, 'l', 'm');
      }

      // ΔPL-Balken und ΔPL%-Nadeln
      if (r.hasAc) {
        const dv = r.delta;
        let len = dv * s;
        const maxPos = x2 - deltaAxis - valLbl, maxNeg = deltaAxis - deltaLeft - valLbl * 0.2;
        let br = false;
        if (len > maxPos + 1) { len = maxPos; br = true; }
        if (-len > maxNeg + 1) { len = -maxNeg; br = true; }
        const rr = ltrb(deltaAxis, yc - bh / 2, deltaAxis + len, yc + bh / 2);
        fill(deltaColor(dv), rr);
        if (br) drawBreak(len > 0 ? rr.x + rr.w - 10 : rr.x + 4, yc, bh);
        const lbl = Fmt.signed(dv, u);
        // links der Balken endet der AC-Wert; überlappt die Beschriftung, steht sie rechts der Achse
        const acEnd = barsLeft + Math.max(lac, lpl) + 5 + measure(Fmt.num(r.ac, u), 11.5, bold) + 6;
        if (len >= 0) text(lbl, 11.5, bold, C.ink, rr.x + rr.w + 4, yc, 'l', 'm');
        else if (rr.x - 4 - measure(lbl, 11.5, bold) < acEnd) text(lbl, 11.5, bold, C.ink, deltaAxis + 4, yc, 'l', 'm');
        else text(lbl, 11.5, bold, C.ink, rr.x - 4, yc, 'r', 'm');

        const p = r.pct;
        if (p != null) {
          const plen = p * ps, col = pctColor(p);
          line(col, 2.2, pinsAxis, yc, pinsAxis + plen, yc);
          circle(col, pinsAxis + plen, yc, 3.6);
          const pt = Fmt.pct(p);
          if (plen >= 0) text(pt, 11.5, bold, C.ink, pinsAxis + plen + 6, yc, 'l', 'm');
          else text(pt, 11.5, bold, C.ink, pinsAxis + plen - 6, yc, 'r', 'm');
        }
      }

      // Kommentarspalte
      if (r.object != null) {
        const c = findComment(d, r.object, o.year, r.month);
        if (c) {
          textBox(c.text.replace(/\n/g, ' · '), 11.5, false, C.ink, ltrb(x3 + 26, y + 1, Rr, y + rh - 1));
          markerRequests.push({ c, x: x3 + 12, y: yc });
        }
        res.points.push({ rect: rowRect, object: r.object, month: r.month, label: r.label });
      }
      y += rh;
    }

    if (pages > 1) {
      const pt = `Seite ${page + 1} von ${pages}`;
      const py = R.y - 2;
      const tw = measure(pt, 12);
      const px = Rr - tw;
      if (o.interactive) {
        res.prevPage = rect(px - 52, py - 18, 22, 22);
        res.nextPage = rect(px - 26, py - 18, 22, 22);
        text('‹', 16, true, page > 0 ? C.ink : C.light, res.prevPage.x + 11, res.prevPage.y + 11, 'c', 'm');
        text('›', 16, true, page < pages - 1 ? C.ink : C.light, res.nextPage.x + 11, res.nextPage.y + 11, 'c', 'm');
      }
      text(pt, 12, false, C.grey, Rr, py - 7, 'r', 'm');
    }
  }

  function drawBreak(x, yc, h) {
    line('#fff', 2.5, x, yc + h / 2 + 2, x + 4, yc - h / 2 - 2);
    line('#fff', 2.5, x + 5, yc + h / 2 + 2, x + 9, yc - h / 2 - 2);
  }
}

/** Beschreibung eines Datenpunkts für den Kommentardialog. */
export function describe(d, o, obj, month) {
  const when = month > 0 ? MonthLong[month] + ' ' + o.year
    : o.view === 0 && obj === o.sel ? 'Jahr ' + o.year
      : 'kumuliert ' + (o.upTo > 0 ? Fmt.range(1, o.upTo) : '') + ' ' + o.year;
  return Sel.title(d, obj) + ', ' + when;
}
