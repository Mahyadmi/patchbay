const $ = (s, root = document) => root.querySelector(s);
const $$ = (s, root = document) => [...root.querySelectorAll(s)];
const csrf = $('meta[name=csrf]')?.content;
const store = {
  get: k => { try { return localStorage.getItem(k); } catch { return null; } },
  set: (k, v) => { try { v ? localStorage.setItem(k, v) : localStorage.removeItem(k); } catch { /* blocked */ } }
};
const icon = name => `<svg class="icon" aria-hidden="true"><use href="/icons/sprite.svg#${name}"/></svg>`;
const el = (tag, props = {}, ...children) => { const e = Object.assign(document.createElement(tag), props); e.append(...children); return e; };
const wait = (fn, ms) => { let t; return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); }; };
const post = (url, data) => fetch(url, { method: 'POST', headers: { 'X-CSRF': csrf, 'Content-Type': 'application/json' }, body: JSON.stringify(data ?? {}) });

// ---------- Short messages ----------
function toast(text, bad = false) {
  const box = el('div', { className: `toast ${bad ? 'bad' : ''}`, innerHTML: icon(bad ? 'circle-alert' : 'circle-check') }, el('span', { textContent: text }));
  $('[data-toasts]').append(box);
  setTimeout(() => box.remove(), bad ? 9000 : 5000);
}
$$('.toast').forEach(t => setTimeout(() => t.remove(), t.classList.contains('bad') ? 9000 : 5000));

// ---------- Menu, theme, dialogs ----------
document.addEventListener('click', e => {
  const hit = s => e.target.closest(s);
  if (hit('[data-open-rail]')) { document.body.classList.add('rail-open'); $('#rail a')?.focus(); }
  if (hit('[data-close-rail]')) document.body.classList.remove('rail-open');
  if (hit('[data-theme-toggle]')) {
    const next = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
    document.documentElement.dataset.theme = next;
    store.set('theme', next);
  }
  const opener = hit('[data-open-dialog]');
  if (opener) $(`[data-dialog="${opener.dataset.openDialog}"]`).showModal();
  if (hit('[data-close-dialog]') || e.target.matches('dialog')) e.target.closest('dialog').close();
  if (hit('[data-copy]')) navigator.clipboard?.writeText($('[data-copy-source]').textContent).then(() => toast('Copied'));
  if (hit('[data-open-search]')) openPalette();
  const bell = $('[data-bell-list]');
  if (hit('[data-bell]')) toggleBell();
  else if (bell && !hit('[data-bell-list]')) { bell.hidden = true; $('[data-bell]').setAttribute('aria-expanded', 'false'); }
});

// ---------- Forms ----------
$$('[data-auto-submit]').forEach(f => f.addEventListener('change', () => f.requestSubmit()));
document.addEventListener('submit', e => {
  if (e.defaultPrevented) return;
  // Stops a double click from sending the same form twice.
  setTimeout(() => $$('button', e.target).forEach(b => b.disabled = true));
  setTimeout(() => $$('button', e.target).forEach(b => b.disabled = false), 4000);
});
addEventListener('pageshow', () => $$('form button').forEach(b => b.disabled = false));

$$('input[type=file]').forEach(input => {
  const label = input.closest('label').querySelector('[data-file-label]');
  input.addEventListener('change', () => { if (label) label.textContent = input.files.length ? [...input.files].map(f => f.name).join(', ') : 'Attach files'; });
  // Paste a screenshot straight into the message.
  input.form.addEventListener('paste', e => {
    const images = [...(e.clipboardData?.files ?? [])].filter(f => f.type.startsWith('image/'));
    if (!images.length) return;
    e.preventDefault();
    const all = new DataTransfer();
    [...input.files, ...images.map((f, i) => new File([f], `screenshot-${input.files.length + i + 1}.${f.type.split('/')[1].replace('jpeg', 'jpg')}`, { type: f.type }))].forEach(f => all.items.add(f));
    input.files = all.files;
    input.dispatchEvent(new Event('change'));
    toast('Screenshot attached');
  });
});

// ---------- Reply box: notes, saved replies, drafts ----------
const composer = $('[data-composer]');
if (composer) {
  const box = $('textarea', composer), key = composer.dataset.draft, send = $('[data-send]', composer);
  if (!box.value) box.value = store.get(key) ?? '';
  box.addEventListener('input', () => store.set(key, box.value));
  composer.addEventListener('submit', () => store.set(key, ''));
  box.addEventListener('keydown', e => { if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) composer.requestSubmit(send); });
  const mode = () => {
    const note = $('[name=note]:checked', composer)?.value === 'true';
    composer.classList.toggle('is-note', note);
    send.textContent = note ? 'Add note' : 'Send reply';
    $$('[data-reply-only]', composer).forEach(b => b.hidden = note);
  };
  composer.addEventListener('change', mode);
  mode();
  const canned = $('[data-canned]', composer);
  canned?.addEventListener('change', () => {
    if (canned.value) box.value = box.value ? `${box.value}\n\n${canned.value}` : canned.value;
    canned.value = '';
    box.dispatchEvent(new Event('input'));
    box.focus();
  });
}

// ---------- A new ticket started in another tool ----------
// The other tool puts the text after the # in the link. Browsers never send that part to a
// server, so nothing leaves the page until someone reads the form and raises the ticket.
const handover = {
  get: () => { try { return sessionStorage.getItem('new-ticket'); } catch { return null; } },
  set: v => { try { v ? sessionStorage.setItem('new-ticket', v) : sessionStorage.removeItem('new-ticket'); } catch { /* blocked */ } }
};
let started = null;
if (location.hash.startsWith('#ticket&')) {
  started = location.hash.slice(8);
  handover.set(started); // Kept in this tab in case the person has to sign in first.
  history.replaceState(null, '', location.pathname + location.search);
}
const newTicket = $('[data-new-ticket]');
if (newTicket && (started ??= handover.get())) {
  handover.set(null);
  const given = new URLSearchParams(started), pick = (name, test) => { const r = $$(`[name=${name}]`, newTicket).find(test); if (r) r.checked = true; };
  const title = $('[name=Title]', newTicket), details = $('[name=Description]', newTicket);
  if (!title.value && !details.value) {
    title.value = (given.get('title') ?? '').slice(0, title.maxLength);
    details.value = (given.get('details') ?? '').slice(0, details.maxLength);
    pick('Category', r => r.dataset.name === given.get('category'));
    pick('Impact', r => r.value === given.get('impact'));
    pick('Urgency', r => r.value === given.get('urgency'));
    $('[data-prefilled]').hidden = false;
    newTicket.dataset.filled = 'true';
  }
}

// ---------- Suggest guides while someone describes a problem ----------
const guideInput = $('[data-guide-search]'), guideHits = $('[data-guide-hits]');
if (guideInput) {
  const look = wait(async () => {
    const q = guideInput.value.trim();
    const hits = q.length < 4 ? [] : await fetch(`/api/guides?q=${encodeURIComponent(q)}`).then(r => r.ok ? r.json() : []).catch(() => []);
    guideHits.hidden = !hits.length;
    guideHits.replaceChildren(...(hits.length ? [el('p', { textContent: 'These guides might fix it now' })] : []),
      ...hits.map(h => el('a', { href: h.url, target: '_blank', rel: 'noopener', innerHTML: icon('book-open') }, el('span', {}, el('strong', { textContent: h.title }), el('small', { textContent: h.summary })))));
  }, 250);
  guideInput.addEventListener('input', look);
  // Text that a link filled in stays on the page until the person types or raises the ticket.
  if (guideInput.value && !newTicket?.dataset.filled) look();
}

// ---------- Ticket list: select several ----------
const bulk = $('[data-bulk]');
if (bulk && $('[data-bulk-bar]', bulk)) {
  const boxes = $$('input[name=ids]', bulk), all = $('[data-pick-all]', bulk), bar = $('[data-bulk-bar]', bulk);
  const refresh = () => {
    const n = boxes.filter(b => b.checked).length;
    bar.hidden = n === 0;
    $('[data-bulk-count]', bar).textContent = `${n} selected`;
    all.checked = n === boxes.length;
    all.indeterminate = n > 0 && n < boxes.length;
  };
  all.addEventListener('change', () => { boxes.forEach(b => b.checked = all.checked); refresh(); });
  boxes.forEach(b => b.addEventListener('change', refresh));
  refresh();
}

// ---------- Patch panel ----------
const portInfo = $('[data-port-info]');
if (portInfo) {
  const hint = portInfo.innerHTML;
  const show = p => portInfo.replaceChildren(el('strong', { textContent: `${p.dataset.ref} ${p.dataset.title}` }),
    el('span', { textContent: `${p.dataset.state === 'Paused' ? 'Waiting for a reply' : `${p.dataset.state}, ${p.dataset.left}`}. Owner: ${p.dataset.who}` }));
  $$('[data-port]').forEach(p => { p.addEventListener('pointerenter', () => show(p)); p.addEventListener('focus', () => show(p)); });
  $('.ports').addEventListener('pointerleave', () => portInfo.innerHTML = hint);
}

// ---------- Chart ----------
$$('[data-chart]').forEach(chart => {
  const cursor = $('[data-cursor]', chart), tip = $('[data-tip]', chart), svg = $('svg', chart);
  const [line, a, b] = [$('line', cursor), ...$$('circle', cursor)];
  const clear = () => { cursor.setAttribute('hidden', ''); tip.hidden = true; };
  svg.addEventListener('pointermove', e => {
    const d = e.target.closest?.('.hit')?.dataset;
    if (!d) return clear();
    cursor.removeAttribute('hidden');
    for (const at of ['x1', 'x2']) line.setAttribute(at, d.x);
    a.setAttribute('cx', d.x); a.setAttribute('cy', d.y1); b.setAttribute('cx', d.x); b.setAttribute('cy', d.y2);
    tip.hidden = false;
    tip.replaceChildren(el('strong', { textContent: d.day }), el('span', { textContent: `${d.opened} raised` }), el('span', { textContent: `${d.resolved} resolved` }));
    const left = d.x / 720 * svg.clientWidth;
    tip.style.left = `${left > svg.clientWidth - 130 ? left - tip.offsetWidth - 12 : left + 12}px`;
  });
  svg.addEventListener('pointerleave', clear);
});

// ---------- Board ----------
const board = $('[data-board]');
if (board) {
  let dragged = null;
  const names = Object.fromEntries($$('[data-lane]', board).map(l => [l.dataset.lane, l.dataset.laneName]));
  const lane = s => $(`[data-lane="${s}"]`, board);
  const allowed = (card, s) => card.dataset.next.split(',').includes(s);
  const count = () => $$('[data-lane]', board).forEach(l => $('[data-lane-count]', l).textContent = $$('[data-card]', l).length);
  const send = async (card, status, resolution) => {
    const from = card.parentElement, next = card.nextElementSibling;
    $('[data-lane-body]', lane(status)).prepend(card);
    count();
    let error = "Couldn't reach the helpdesk. The ticket was not moved.";
    try {
      const r = await post('/api/board/move', { id: +card.dataset.card, status, resolution });
      if (r.ok) { toast(`T-${card.dataset.card} moved to ${names[status].toLowerCase()}`); setTimeout(() => location.reload(), 900); return; }
      if (r.status === 422) error = (await r.json()).error;
    } catch { /* offline: use the message above */ }
    from.insertBefore(card, next); // put it back
    count();
    toast(error, true);
  };
  const move = (card, status) => {
    if (status === card.dataset.status) return;
    if (!allowed(card, status)) return toast(`This ticket can't go to ${names[status].toLowerCase()}`, true);
    if (status !== 'Resolved') return send(card, status);
    const dialog = $('[data-dialog="board-resolve"]'), form = $('form', dialog);
    form.reset();
    form.onsubmit = e => { e.preventDefault(); dialog.close(); send(card, status, form.resolution.value); };
    dialog.showModal();
  };
  board.addEventListener('dragstart', e => {
    dragged = e.target.closest?.('[data-card]');
    if (!dragged) return;
    e.dataTransfer.effectAllowed = 'move';
    e.dataTransfer.setData('text/plain', dragged.dataset.card);
    dragged.classList.add('dragging');
    $$('[data-lane]', board).forEach(l => l.classList.toggle('can-drop', allowed(dragged, l.dataset.lane)));
  });
  board.addEventListener('dragover', e => { const l = e.target.closest('[data-lane]'); if (dragged && l && allowed(dragged, l.dataset.lane)) e.preventDefault(); $$('.over', board).forEach(o => o !== l && o.classList.remove('over')); l?.classList.add('over'); });
  board.addEventListener('drop', e => { const l = e.target.closest('[data-lane]'); if (dragged && l) { e.preventDefault(); move(dragged, l.dataset.lane); } });
  board.addEventListener('dragend', () => { $$('.can-drop, .over, .dragging', board).forEach(x => x.classList.remove('can-drop', 'over', 'dragging')); dragged = null; });
  board.addEventListener('click', e => {
    const button = e.target.closest('[data-move]');
    if (!button) return;
    const card = button.closest('[data-card]'), dialog = $('[data-dialog="move"]');
    $('[data-move-options]').replaceChildren(...card.dataset.next.split(',').filter(Boolean).map(s =>
      el('button', { type: 'button', className: 'button wide', textContent: names[s], onclick: () => { dialog.close(); move(card, s); } })));
    dialog.showModal();
  });
}

// ---------- Search ----------
const palette = $('[data-palette]');
let results = [], active = 0;
function openPalette() { if (!palette || palette.open) return; palette.showModal(); $('[data-palette-input]').value = ''; draw(''); }
function select(i) {
  const links = $$('a', palette);
  if (!links.length) return;
  active = (i + links.length) % links.length;
  links.forEach((a, n) => a.classList.toggle('active', n === active));
  links[active].scrollIntoView({ block: 'nearest' });
}
function draw(q, hits = []) {
  const pages = JSON.parse($('[data-palette-pages]').textContent).filter(p => p.title.toLowerCase().includes(q.toLowerCase())).map(p => ({ ...p, group: 'Pages' }));
  results = [...hits, ...pages];
  const out = $('[data-palette-results]');
  let group = '';
  out.replaceChildren(...results.flatMap(r => {
    const link = el('a', { href: r.url, innerHTML: icon(r.icon) }, el('span', {}, el('strong', { textContent: r.title }), ...(r.detail ? [el('small', { textContent: r.detail })] : [])));
    const head = r.group !== group ? [el('h3', { textContent: r.group })] : [];
    group = r.group;
    return [...head, link];
  }));
  if (!results.length) out.append(el('p', { className: 'empty', textContent: 'Nothing matches. Try fewer words or a ticket number.' }));
  select(0);
}
if (palette) {
  const input = $('[data-palette-input]');
  let latest = 0;
  const look = wait(async () => {
    const q = input.value.trim(), mine = ++latest;
    const hits = q ? await fetch(`/api/search?q=${encodeURIComponent(q)}`).then(r => r.ok ? r.json() : []).catch(() => []) : [];
    if (mine === latest) draw(q, hits); // ignore answers that arrive late
  }, 150);
  input.addEventListener('input', look);
  palette.addEventListener('pointermove', e => { const i = $$('a', palette).indexOf(e.target.closest('a')); if (i >= 0 && i !== active) select(i); });
  palette.addEventListener('keydown', e => {
    if (e.key === 'ArrowDown') { e.preventDefault(); select(active + 1); }
    if (e.key === 'ArrowUp') { e.preventDefault(); select(active - 1); }
    if (e.key === 'Enter' && e.target === input) { e.preventDefault(); $$('a', palette)[active]?.click(); }
  });
  if (/Mac|iPhone|iPad/.test(navigator.platform)) $('[data-mod-key]').textContent = '⌘ K';
}

// ---------- Keyboard shortcuts ----------
document.addEventListener('keydown', e => {
  if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); openPalette(); return; }
  if (e.key === 'Escape') document.body.classList.remove('rail-open');
  if (!csrf || e.metaKey || e.ctrlKey || e.altKey || e.target.closest('input, textarea, select, dialog')) return;
  if (e.key === '/') { e.preventDefault(); openPalette(); }
  if (e.key === 'c') location.href = '/tickets/new';
  if (e.key === 'r' && $('[data-reply-box]')) { e.preventDefault(); $('[data-reply-box]').focus(); }
});

// ---------- Notifications ----------
function setUnread(n) { const b = $('[data-unread]'); b.textContent = n; b.hidden = !n; }
async function toggleBell() {
  const list = $('[data-bell-list]');
  list.hidden = !list.hidden;
  $('[data-bell]').setAttribute('aria-expanded', String(!list.hidden));
  if (list.hidden) return;
  const data = await fetch('/api/notifications').then(r => r.json()).catch(() => null);
  if (!data) return list.replaceChildren(el('p', { className: 'empty', textContent: "Couldn't load notifications. Try again." }));
  setUnread(data.unread);
  list.replaceChildren(
    el('header', {}, el('strong', { textContent: 'Notifications' }), ...(data.unread ? [el('button', { className: 'text-button', textContent: 'Mark all as read', onclick: async () => { await post('/api/notifications/read'); setUnread(0); list.hidden = true; } })] : [])),
    ...(data.items.length ? data.items.map(n => el('a', { href: n.url, className: n.isRead ? '' : 'unread' }, el('span', { textContent: n.text }), el('small', { textContent: n.when }))) : [el('p', { className: 'empty', textContent: 'Nothing yet.' })]),
    el('a', { href: '/notifications', className: 'all', textContent: 'See all' }));
}
if (csrf) {
  const events = new EventSource('/api/events');
  events.onmessage = e => { setUnread(+$('[data-unread]').textContent + 1); toast(e.data); };
  addEventListener('pagehide', () => events.close());
}

if ('serviceWorker' in navigator && isSecureContext) navigator.serviceWorker.register('/sw.js').catch(() => { });
