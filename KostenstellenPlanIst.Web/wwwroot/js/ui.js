// Kleine Bausteine der Oberfläche: Elemente, Dialoge, Menüs, Hinweise.

export function el(tag, attrs = {}, ...children) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k === 'class') e.className = v;
    else if (k === 'style' && typeof v === 'object') Object.assign(e.style, v);
    else if (k.startsWith('on') && typeof v === 'function') e.addEventListener(k.substring(2), v);
    else if (k === 'text') e.textContent = v;
    else if (k === 'html') e.innerHTML = v;
    else e.setAttribute(k, v === true ? '' : v);
  }
  for (const c of children.flat()) {
    if (c == null || c === false) continue;
    e.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return e;
}

export const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

// ------------------------------------------------------------ Dialoge

let openDialogs = 0;
export const dialogOpen = () => openDialogs > 0 || !!document.querySelector('.menu');

/**
 * Modaler Dialog. buttons: [{text, value, style: 'primary'|'danger', left, onClick(ctx) → false hält offen}]
 * Liefert ein Promise mit dem Wert des gedrückten Buttons (Escape/Abbrechen: null).
 */
export function dialog({ title, message, body, buttons, width = 440, icon, onShown, enterValue }) {
  return new Promise(resolve => {
    openDialogs++;
    const prevFocus = document.activeElement;
    const back = el('div', { class: 'dlg-back' });
    const box = el('div', { class: 'dlg', role: 'dialog', 'aria-modal': 'true', style: { width: width + 'px' } });
    const errorLine = el('div', { class: 'dlg-error' });
    const head = el('div', { class: 'dlg-head' },
      icon ? el('div', { class: 'dlg-icon ' + icon }, icon === 'warn' ? '!' : icon === 'error' ? '×' : '') : null,
      el('div', { class: 'dlg-titles' }, el('div', { class: 'dlg-title', text: title }), message ? el('div', { class: 'dlg-msg', text: message }) : null));
    const left = el('div', { class: 'dlg-btns-left' });
    const right = el('div', { class: 'dlg-btns-right' });
    const ctx = {
      box,
      setError(t) { errorLine.textContent = t || ''; errorLine.style.display = t ? 'block' : 'none'; },
      close(v) { finish(v); },
    };
    function finish(v) {
      document.removeEventListener('keydown', onKey, true);
      back.remove();
      openDialogs--;
      if (prevFocus && prevFocus.focus) prevFocus.focus();
      resolve(v);
    }
    let primary = null;
    for (const b of buttons || [{ text: 'OK', value: true, style: 'primary' }]) {
      const btn = el('button', { class: 'btn' + (b.style ? ' ' + b.style : ''), type: 'button', text: b.text, disabled: b.disabled });
      btn.addEventListener('click', async () => {
        if (b.onClick) {
          const r = await b.onClick(ctx);
          if (r === false) return;
          finish(r === undefined ? b.value : r);
          return;
        }
        finish(b.value);
      });
      if (b.style === 'primary') primary = btn;
      if (b.ref) b.ref(btn);
      (b.left ? left : right).append(btn);
    }
    function onKey(e) {
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); finish(null); return; }
      if (e.key === 'Enter' && primary && !primary.disabled) {
        const t = e.target;
        if (t.tagName === 'TEXTAREA' && !(e.ctrlKey || e.metaKey)) return;
        if (t.tagName === 'BUTTON' && t !== primary) return;
        e.preventDefault(); e.stopPropagation();
        primary.click();
        return;
      }
      e.stopPropagation();
    }
    document.addEventListener('keydown', onKey, true);
    box.append(head);
    if (body) box.append(el('div', { class: 'dlg-body' }, body));
    errorLine.style.display = 'none';
    box.append(errorLine, el('div', { class: 'dlg-btns' }, left, right));
    back.append(box);
    back.addEventListener('mousedown', e => { if (e.target === back) e.preventDefault(); });
    document.body.append(back);
    const first = box.querySelector('input:not([type=checkbox]),textarea,select');
    if (first) { first.focus(); if (first.select && first.tagName === 'INPUT') first.select(); }
    else if (primary) primary.focus();
    if (onShown) onShown(ctx);
    void enterValue;
  });
}

export const message = (title, text, icon) => dialog({ title, message: text, icon, buttons: [{ text: 'OK', value: true, style: 'primary' }] });

export const confirm = (title, text, okText = 'OK', danger = false) =>
  dialog({
    title, message: text, icon: danger ? 'warn' : null,
    buttons: [{ text: 'Abbrechen', value: false }, { text: okText, value: true, style: danger ? 'danger' : 'primary' }],
  }).then(v => v === true);

/** Eingabedialog mit Prüfung. validate(v) → Fehlertext oder null. */
export function input(title, label, initial, validate, okText = 'OK') {
  const inp = el('input', { class: 'field', type: 'text', value: initial || '' });
  const row = el('label', { class: 'form-row' }, el('span', { text: label }), inp);
  return dialog({
    title, body: row,
    buttons: [
      { text: 'Abbrechen', value: null },
      {
        text: okText, style: 'primary', onClick(ctx) {
          const v = inp.value.trim();
          const msg = v === '' ? 'Bitte einen Wert eingeben.' : validate ? validate(v) : null;
          if (msg) { ctx.setError(msg); inp.focus(); return false; }
          return v;
        },
      },
    ],
  });
}

// ------------------------------------------------------------ Menüs

/** items: [{text, shortcut, action, checked, disabled, items (Untermenü)} | 'sep'] */
export function showMenu(items, x, y, opts = {}) {
  closeMenus();
  const m = buildMenu(items, 0);
  document.body.append(m);
  place(m, x, y, opts.above);
  setTimeout(() => {
    document.addEventListener('mousedown', outside, true);
    document.addEventListener('keydown', onKey, true);
    window.addEventListener('blur', closeMenus);
  });
  function outside(e) { if (!e.target.closest('.menu')) closeMenus(); }
  function onKey(e) { if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closeMenus(); } }
  menuCleanup = () => {
    document.removeEventListener('mousedown', outside, true);
    document.removeEventListener('keydown', onKey, true);
    window.removeEventListener('blur', closeMenus);
  };
}

let menuCleanup = null;
export function closeMenus() {
  document.querySelectorAll('.menu').forEach(m => m.remove());
  if (menuCleanup) { menuCleanup(); menuCleanup = null; }
}

function place(m, x, y, above) {
  const r = m.getBoundingClientRect();
  if (above) y = y - r.height;
  x = Math.min(x, window.innerWidth - r.width - 6);
  y = Math.min(y, window.innerHeight - r.height - 6);
  m.style.left = Math.max(4, x) + 'px';
  m.style.top = Math.max(4, y) + 'px';
}

function buildMenu(items, level) {
  const m = el('div', { class: 'menu', role: 'menu' });
  for (const it of items) {
    if (it === 'sep') { m.append(el('div', { class: 'menu-sep' })); continue; }
    const row = el('div', { class: 'menu-item' + (it.disabled ? ' disabled' : '') + (it.items ? ' has-sub' : ''), role: 'menuitem' },
      el('span', { class: 'menu-check', text: it.checked ? '✓' : '' }),
      el('span', { class: 'menu-text', text: it.text }),
      el('span', { class: 'menu-key', text: it.items ? '›' : (it.shortcut || '') }));
    if (it.items) {
      let sub = null;
      row.addEventListener('mouseenter', () => {
        m.querySelectorAll(':scope > .menu-sub').forEach(s => s.remove());
        sub = buildMenu(it.items, level + 1);
        sub.classList.add('menu-sub');
        document.body.append(sub);
        const r = row.getBoundingClientRect();
        place(sub, r.right - 4, r.top - 5);
        m._sub && m._sub.remove();
        m._sub = sub;
      });
    } else {
      row.addEventListener('mouseenter', () => { if (m._sub) { m._sub.remove(); m._sub = null; } });
      if (!it.disabled) row.addEventListener('click', () => { closeMenus(); it.action && it.action(); });
    }
    m.append(row);
  }
  return m;
}

// ------------------------------------------------------------ Hinweis unten

let toastTimer = null;
export function toast(text, kind = '') {
  let t = document.querySelector('.toast');
  if (!t) { t = el('div', { class: 'toast' }); document.body.append(t); }
  t.className = 'toast show ' + kind;
  t.textContent = text;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.classList.remove('show'), kind === 'error' ? 6000 : 3000);
}

// ------------------------------------------------------------ Textbreite

const canvas = document.createElement('canvas');
const mctx = canvas.getContext('2d');
export const FONT = '"Segoe UI", system-ui, -apple-system, BlinkMacSystemFont, "Helvetica Neue", Arial, sans-serif';
const wcache = new Map();
export function measure(text, px, bold = false) {
  const key = px + (bold ? 'b' : '') + '|' + text;
  let w = wcache.get(key);
  if (w === undefined) {
    mctx.font = (bold ? '600 ' : '400 ') + px + 'px ' + FONT;
    w = mctx.measureText(text).width;
    if (wcache.size > 20000) wcache.clear();
    wcache.set(key, w);
  }
  return w;
}

export function download(blob, name) {
  const a = el('a', { href: URL.createObjectURL(blob), download: name });
  document.body.append(a);
  a.click();
  setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
}
