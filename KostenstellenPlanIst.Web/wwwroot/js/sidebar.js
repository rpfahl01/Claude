// Seitenleiste „Kostenstellen“: Alle, Gruppen (einklappbar, mit Anzahl), Kostenstellen, Ohne Gruppe.
import { el } from './ui.js';
import { inGroup, display, Sel } from './calc.js';
import { state, settings } from './state.js';

export function createSidebar({ list, onSelect, onActivate, onContext, onDelete }) {
  const collapsed = new Set(settings.get('seitenleiste.eingeklappt', []));
  let entries = [];

  function rebuild() {
    const d = state.data;
    entries = [{ sel: '*', text: 'Alle Kostenstellen', count: d.costCenters.length, head: true }];
    for (const g of d.groups) {
      const mem = inGroup(d, g);
      const col = collapsed.has(g);
      entries.push({ sel: 'G:' + g, text: g, count: mem.length, head: true, col, key: g });
      if (!col) for (const k of mem) entries.push({ sel: 'K:' + k.nr, text: display(k), indent: true });
    }
    const un = inGroup(d, '');
    if (un.length > 0 || d.groups.length === 0) {
      const col = collapsed.has('\u0001U');
      entries.push({ sel: 'U', text: 'Ohne Gruppe', count: un.length, head: true, col, key: '\u0001U' });
      if (!col) for (const k of un) entries.push({ sel: 'K:' + k.nr, text: display(k), indent: true });
    }
    // gewählte Kostenstelle sichtbar machen (Gruppe aufklappen)
    if (Sel.kind(state.sel) === 'cost' && !entries.some(e => e.sel === state.sel)) {
      const k = d.byNr.get(Sel.key(state.sel));
      if (k && collapsed.delete(k.group || '\u0001U')) { saveCollapsed(); return rebuild(); }
    }
    render();
  }

  function saveCollapsed() { settings.set('seitenleiste.eingeklappt', [...collapsed]); }

  function render() {
    list.replaceChildren(...entries.map((e, i) => {
      const row = el('div', {
        class: 'sb-row' + (e.head ? ' head' : '') + (e.indent ? ' indent' : '') + (e.sel === state.sel ? ' sel' : ''),
        role: 'option', 'aria-selected': e.sel === state.sel ? 'true' : 'false', 'data-i': i,
      });
      if (e.head && e.sel !== '*') {
        const chev = el('span', { class: 'sb-chev' + (e.col ? ' col' : ''), text: '▼' });
        chev.addEventListener('mousedown', ev => { ev.stopPropagation(); ev.preventDefault(); toggle(e); });
        row.append(chev);
      } else if (!e.indent) row.append(el('span', { style: { width: '4px' } }));
      row.append(el('span', { class: 'sb-text', text: e.text, title: e.text }));
      if (e.count != null) row.append(el('span', { class: 'sb-count', text: e.count }));
      row.addEventListener('mousedown', ev => { if (ev.button === 0 || ev.button === 2) { select(e.sel); } });
      row.addEventListener('dblclick', () => onActivate(e.sel));
      row.addEventListener('contextmenu', ev => { ev.preventDefault(); select(e.sel); onContext(e.sel, ev.clientX, ev.clientY); });
      return row;
    }));
    const selRow = list.querySelector('.sb-row.sel');
    if (selRow) selRow.scrollIntoView({ block: 'nearest' });
  }

  function toggle(e) {
    if (collapsed.has(e.key)) collapsed.delete(e.key); else collapsed.add(e.key);
    saveCollapsed();
    rebuild();
  }

  function select(s) {
    if (s === state.sel) return;
    onSelect(s);
  }

  list.addEventListener('keydown', ev => {
    const i = entries.findIndex(e => e.sel === state.sel);
    const e = entries[i];
    switch (ev.key) {
      case 'ArrowUp': if (i > 0) select(entries[i - 1].sel); break;
      case 'ArrowDown': if (i < entries.length - 1) select(entries[i + 1].sel); break;
      case 'Home': if (entries.length) select(entries[0].sel); break;
      case 'End': if (entries.length) select(entries[entries.length - 1].sel); break;
      case 'ArrowLeft': if (e && e.head && e.key && !e.col) toggle(e); else if (e && e.indent) { for (let j = i; j >= 0; j--) if (entries[j].head) { select(entries[j].sel); break; } } break;
      case 'ArrowRight': if (e && e.head && e.key && e.col) toggle(e); break;
      case 'Enter': if (e) onActivate(e.sel); break;
      case 'Delete': case 'Backspace': onDelete(); break;
      default: return;
    }
    ev.preventDefault();
  });

  /** Nur die Markierung aktualisieren (Liste bleibt stehen, damit Doppelklicks ankommen). */
  function update() {
    if (!entries.some(e => e.sel === state.sel)) { rebuild(); return; }
    list.querySelectorAll('.sb-row').forEach(r => {
      const on = entries[+r.dataset.i].sel === state.sel;
      r.classList.toggle('sel', on);
      r.setAttribute('aria-selected', on ? 'true' : 'false');
      if (on) r.scrollIntoView({ block: 'nearest' });
    });
  }

  return { rebuild, update };
}
