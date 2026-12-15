// Berechnungen und Zahlenformate – entspricht Model/Calc.cs und Model/Selection.cs der Desktop-App.

export const Unit = { EUR: 0, TEUR: 1, MIO: 2 };
export const MINUS = '−';
export const MonthShort = ['', 'Jan', 'Feb', 'Mär', 'Apr', 'Mai', 'Jun', 'Jul', 'Aug', 'Sep', 'Okt', 'Nov', 'Dez'];
export const MonthLong = ['', 'Januar', 'Februar', 'März', 'April', 'Mai', 'Juni', 'Juli', 'August', 'September', 'Oktober', 'November', 'Dezember'];

// ------------------------------------------------------------ Daten

/** Baut aus der Server-Antwort ein Datenobjekt mit Indizes. */
export function buildData(snap) {
  const d = {
    file: snap.file,
    saveError: snap.saveError,
    groups: snap.groups.slice(),
    costCenters: snap.costCenters.slice(),
    comments: snap.comments.slice(),
    values: new Map(), // "nr|jahr|monat" → {plan, ist}
    byYear: new Map(), // jahr → [{nr, m, plan, ist}]
    byNr: new Map(),
  };
  for (const k of d.costCenters) d.byNr.set(k.nr, k);
  for (const [nr, y, m, plan, ist] of snap.values) {
    const v = { plan: plan ?? null, ist: ist ?? null };
    d.values.set(nr + '|' + y + '|' + m, v);
    if (!d.byYear.has(y)) d.byYear.set(y, []);
    d.byYear.get(y).push({ nr, m, plan: v.plan, ist: v.ist });
  }
  return d;
}

export function getValue(d, nr, y, m) {
  return d.values.get(nr + '|' + y + '|' + m) || { plan: null, ist: null };
}

export function inGroup(d, g) {
  return d.costCenters.filter(k => (k.group || '') === (g || ''));
}

export const hasUngrouped = d => d.costCenters.some(k => !k.group);

export function years(d) {
  const s = new Set(d.byYear.keys());
  for (const c of d.comments) s.add(c.year);
  return [...s].sort((a, b) => a - b);
}

export function findComment(d, obj, year, month) {
  return d.comments.find(c => c.object === obj && c.year === year && c.month === month) || null;
}

export const display = k => (k.name ? k.nr + '  ' + k.name : k.nr);

// ------------------------------------------------------------ Auswahl

// Auswahl als Objektschlüssel wie in der Datendatei: "*", "G:Gruppe", "U", "K:Nr"
export const Sel = {
  kind(o) {
    if (!o || o === '*') return 'all';
    if (o === 'U') return 'ungrouped';
    if (o.startsWith('G:')) return 'group';
    return 'cost';
  },
  key(o) {
    if (!o || o === '*' || o === 'U') return '';
    if (o.startsWith('G:') || o.startsWith('K:')) return o.substring(2);
    return o;
  },
  norm(o) {
    const k = Sel.kind(o);
    if (k === 'cost' && !o.startsWith('K:')) return 'K:' + o;
    return k === 'all' ? '*' : o;
  },
  members(d, o) {
    const kind = Sel.kind(o), key = Sel.key(o);
    switch (kind) {
      case 'all': return d.costCenters;
      case 'group': return d.costCenters.filter(k => k.group === key);
      case 'ungrouped': return d.costCenters.filter(k => !k.group);
      default: return d.costCenters.filter(k => k.nr === key);
    }
  },
  isValid(d, o) {
    const kind = Sel.kind(o), key = Sel.key(o);
    if (kind === 'group') return d.groups.includes(key);
    if (kind === 'cost') return d.byNr.has(key);
    return true;
  },
  title(d, o) {
    const kind = Sel.kind(o), key = Sel.key(o);
    switch (kind) {
      case 'all': return 'Alle Kostenstellen';
      case 'group': return 'Gruppe ' + key;
      case 'ungrouped': return 'Ohne Gruppe';
      default: {
        const k = d.byNr.get(key);
        return !k ? key : (k.name ? k.nr + ' ' + k.name : 'Kostenstelle ' + k.nr);
      }
    }
  },
};

// ------------------------------------------------------------ Reihen und Kennzahlen

export class Series {
  constructor() {
    this.plan = new Array(13).fill(null);
    this.ist = new Array(13).fill(null);
  }
  static of(d, members, year) {
    const s = new Series();
    const nrs = new Set(members.map(k => k.nr));
    for (const v of d.byYear.get(year) || []) {
      if (!nrs.has(v.nr)) continue;
      if (v.plan != null) s.plan[v.m] = (s.plan[v.m] ?? 0) + v.plan;
      if (v.ist != null) s.ist[v.m] = (s.ist[v.m] ?? 0) + v.ist;
    }
    return s;
  }
  get lastIstMonth() { for (let m = 12; m >= 1; m--) if (this.ist[m] != null) return m; return 0; }
  planSum(a, b) { let s = 0; for (let m = a; m <= b; m++) s += this.plan[m] ?? 0; return s; }
  istSum(a, b) { let s = 0; for (let m = a; m <= b; m++) s += this.ist[m] ?? 0; return s; }
  anyIst(a, b) { for (let m = a; m <= b; m++) if (this.ist[m] != null) return true; return false; }
  anyPlan(a, b) { for (let m = a; m <= b; m++) if (this.plan[m] != null) return true; return false; }
}

export function pct(delta, base) {
  return Math.abs(base) < 1e-9 ? null : delta / Math.abs(base) * 100;
}

export class Analysis {
  static of(d, selObj, year, upTo) {
    const mem = Sel.members(d, selObj);
    return Analysis.fromSeries(Series.of(d, mem, year), Series.of(d, mem, year - 1), year, upTo);
  }
  static fromSeries(cur, prev, year, upTo) {
    const a = new Analysis();
    a.year = year; a.cur = cur; a.prev = prev;
    a.upTo = Math.max(0, Math.min(12, upTo));
    a.acCum = cur.istSum(1, a.upTo);
    a.plCum = cur.planSum(1, a.upTo);
    a.plYear = cur.planSum(1, 12);
    a.restPl = cur.planSum(a.upTo + 1, 12);
    a.fc = a.acCum + a.restPl;
    a.hasAc = cur.anyIst(1, a.upTo);
    a.acCmp = 0; a.pyCmp = 0; a.cmpMonths = 0; a.acMonths = 0;
    for (let m = 1; m <= a.upTo; m++) {
      if (cur.ist[m] == null) continue;
      a.acMonths++;
      if (prev.ist[m] != null) { a.cmpMonths++; a.acCmp += cur.ist[m]; a.pyCmp += prev.ist[m]; }
    }
    return a;
  }
  get restMonths() { return 12 - this.upTo; }
  get deltaCum() { return this.acCum - this.plCum; }
  get deltaCumPct() { return pct(this.deltaCum, this.plCum); }
  get yearValue() { return this.upTo >= 12 ? this.acCum : this.fc; }
  get deltaYear() { return this.yearValue - this.plYear; }
  get deltaYearPct() { return pct(this.deltaYear, this.plYear); }
  get restBudget() { return this.plYear - this.acCum; }
  get restPerMonth() { return this.restMonths > 0 ? this.restBudget / this.restMonths : null; }
  get planPerMonth() { return this.restMonths > 0 ? this.restPl / this.restMonths : null; }
  acMonth(m) { return m <= this.upTo ? this.cur.ist[m] : null; }
}

/** Letzter Monat mit Ist-Werten in der Auswahl (0 = keiner). */
export function defaultUpTo(d, selObj, year) {
  return Series.of(d, Sel.members(d, selObj), year).lastIstMonth;
}

// ------------------------------------------------------------ Formate (deutsch)

const nfCache = new Map();
function nf(dec) {
  if (!nfCache.has(dec)) nfCache.set(dec, new Intl.NumberFormat('de-DE', { minimumFractionDigits: dec, maximumFractionDigits: dec }));
  return nfCache.get(dec);
}

export const Fmt = {
  divisor: u => (u === 0 ? 1 : u === 1 ? 1000 : 1e6),
  decimals: u => (u === 0 ? 0 : u === 1 ? 1 : 2),
  unitName: u => (u === 0 ? 'EUR' : u === 1 ? 'TEUR' : 'Mio. EUR'),
  scaled: (v, u) => v / Fmt.divisor(u),

  /** Kaufmännisch runden (0,35 → 0,4), ohne Binärfehler. */
  R(v, d) {
    if (!isFinite(v)) return v;
    const a = Math.abs(Math.round(v * 1e9) / 1e9);
    if (a < 1e-9) return 0;
    const r = Number(Math.round(Number(a.toFixed(9) + 'e' + d)) + 'e-' + d);
    return v < 0 ? -r : r;
  },

  num(v, u) {
    let r = Fmt.R(Fmt.scaled(v, u), Fmt.decimals(u));
    if (r === 0) r = 0;
    const s = nf(Fmt.decimals(u)).format(Math.abs(r));
    return r < 0 ? MINUS + s : s;
  },

  signed(v, u) {
    const r = Fmt.R(Fmt.scaled(v, u), Fmt.decimals(u));
    const s = nf(Fmt.decimals(u)).format(Math.abs(r));
    if (r === 0) return s;
    return (r > 0 ? '+' : MINUS) + s;
  },

  pct(p) {
    if (p == null) return '–';
    const r = Fmt.R(p, 1);
    if (r === 0) return '0,0';
    return (r > 0 ? '+' : MINUS) + nf(1).format(Math.abs(r));
  },

  isZero: (v, u) => Fmt.R(Fmt.scaled(v, u), Fmt.decimals(u)) === 0,
  isZeroPct: p => p == null || Fmt.R(p, 1) === 0,

  /** Eingabewerte in Euro (Erfassung). */
  euro(v) {
    if (v == null) return '';
    const whole = Math.abs(v - Math.round(v)) < 0.005;
    const s = nf(whole ? 0 : 2).format(Math.abs(whole ? Math.round(v) : v));
    return v < -0.004 ? MINUS + s : s;
  },

  /** Zahl zum Bearbeiten (ohne Tausenderpunkte). */
  editText(v) {
    if (v == null) return '';
    if (Math.abs(v - Math.round(v)) < 0.005) return String(Math.round(v)).replace('-', '-');
    return String(Math.round(v * 100) / 100).replace('.', ',');
  },

  range(a, b) {
    if (b < a) return '–';
    return a === b ? MonthShort[a] : MonthShort[a] + '–' + MonthShort[b];
  },

  /** Robustes Einlesen von Zahlen (deutsch oder invariant). Liefert null, wenn ungültig. */
  parse(s) {
    if (s == null) return null;
    s = String(s).trim().replace(/[\s  ']/g, '').replace(/€/g, '').replace(/EUR/g, '').replaceAll(MINUS, '-');
    if (!s.length) return null;
    let neg = false;
    if (s.startsWith('(') && s.endsWith(')')) { neg = true; s = s.slice(1, -1); }
    if (s.endsWith('-')) { neg = !neg; s = s.slice(0, -1); }
    const lc = s.lastIndexOf(','), ld = s.lastIndexOf('.');
    let n;
    if (lc >= 0 && ld >= 0) n = lc > ld ? s.replaceAll('.', '').replace(',', '.') : s.replaceAll(',', '');
    else if (lc >= 0) n = (s.split(',').length - 1) > 1 ? s.replaceAll(',', '') : s.replace(',', '.');
    else if (ld >= 0 && (s.split('.').length - 1) > 1) n = s.replaceAll('.', '');
    else n = s;
    if (!/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(n)) return null;
    let v = Number(n);
    if (!isFinite(v)) return null;
    return neg ? -v : v;
  },
};
