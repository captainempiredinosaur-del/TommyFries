namespace TommyFries;

static class ClawPage
{
    /// <summary>
    /// The Mail Claw view. It runs in its own empty profile with no network use; TommyFries sends it the inboxes
    /// as messages. Email text is only ever set with textContent, so nothing in an email can run in this page.
    /// </summary>
    public const string Html = """
<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>Mail Claw</title>
<style>
  :root { --bg:#17171a; --side:#1e1e22; --field:#28282e; --line:#34343a; --hover:#2a2a30; --text:#ededed; --sub:#9696a0; --fry:#f5b82e; --ketchup:#d7372f; --live:#4cc38a; }
  * { box-sizing:border-box; }
  html,body { margin:0; background:var(--bg); color:var(--text); font:14px "Segoe UI", sans-serif; }
  header { position:sticky; top:0; z-index:5; background:var(--bg); padding:18px 24px 12px; border-bottom:1px solid var(--line); }
  .title { display:flex; align-items:center; gap:12px; }
  .title h1 { margin:0; font-size:20px; font-weight:700; }
  .title h1 span { color:var(--fry); }
  .summary { color:var(--sub); font-size:12.5px; }
  .bar { display:flex; gap:8px; margin-top:12px; }
  #q { flex:1; background:var(--field); color:var(--text); border:1px solid var(--line); border-radius:8px; padding:9px 12px; font:14px "Segoe UI"; outline:none; }
  #q:focus { border-color:var(--fry); }
  button { background:var(--field); color:var(--text); border:0; border-radius:8px; padding:8px 14px; font:13px "Segoe UI"; cursor:pointer; }
  button:hover { background:var(--hover); }
  button.fry { background:var(--fry); color:#000; font-weight:600; }
  main { padding:14px 24px 40px; }
  .card { background:var(--side); border-radius:10px; margin-bottom:12px; overflow:hidden; border:1px solid transparent; }
  .card.match { border-color:var(--fry); }
  .card.dim { opacity:.45; }
  .head { display:flex; align-items:center; gap:12px; padding:12px 14px; cursor:pointer; user-select:none; }
  .head:hover { background:var(--hover); }
  .chev { color:var(--sub); width:14px; transition:transform .12s; }
  .card.collapsed .chev { transform:rotate(-90deg); }
  .badge { width:34px; height:34px; border-radius:8px; display:flex; align-items:center; justify-content:center; font-weight:700; color:#000; flex:none; }
  .who { flex:1; min-width:0; }
  .name { font-weight:600; }
  .addr { color:var(--sub); font-size:12.5px; cursor:copy; display:block; width:fit-content; max-width:100%; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; border-radius:4px; padding:0 3px; margin-left:-3px; }
  .addr:hover { color:var(--fry); background:#2f2b20; }
  .unread { background:var(--ketchup); color:#fff; border-radius:10px; padding:1px 8px; font-size:12px; font-weight:700; }
  .unread.zero { background:var(--field); color:var(--sub); }
  .state { color:var(--sub); font-size:12px; white-space:nowrap; }
  .state.bad { color:var(--ketchup); }
  .msgs { border-top:1px solid var(--line); }
  .card.collapsed .msgs { display:none; }
  .msg { display:grid; grid-template-columns:190px 1fr 80px; gap:12px; padding:8px 14px 8px 62px; border-bottom:1px solid #26262b; cursor:pointer; }
  .msg:last-child { border-bottom:0; }
  .msg:hover { background:var(--hover); }
  .msg .from, .msg .line { overflow:hidden; white-space:nowrap; text-overflow:ellipsis; }
  .msg .snip { color:var(--sub); }
  .msg .time { color:var(--sub); text-align:right; font-size:12.5px; }
  .msg.unseen .from, .msg.unseen .subj, .msg.unseen .time { font-weight:700; color:var(--text); }
  .msg.hit { background:#2f2b20; }
  .note { color:var(--sub); padding:12px 14px 14px 62px; }
  h2 { font-size:12px; letter-spacing:.08em; color:var(--sub); margin:24px 0 10px; font-weight:600; }
  .other { display:flex; align-items:center; gap:12px; background:var(--side); border-radius:10px; padding:10px 14px; margin-bottom:8px; }
  .toast { position:fixed; bottom:22px; left:50%; transform:translateX(-50%); background:var(--fry); color:#000; padding:8px 16px; border-radius:8px; font-weight:600; opacity:0; transition:opacity .15s; pointer-events:none; }
  .toast.show { opacity:1; }
  .spin { display:inline-block; animation:spin 1s linear infinite; }
  @keyframes spin { to { transform:rotate(360deg); } }
  .empty { color:var(--sub); padding:40px 0; text-align:center; }
</style></head>
<body>
<header>
  <div class="title"><h1>Mail <span>Claw</span></h1><div class="summary" id="summary"></div></div>
  <div class="bar">
    <input id="q" placeholder="Search an email address or name: matches jump to the top" autocomplete="off" spellcheck="false">
    <button id="copyall" title="Copy every saved address">Copy all addresses</button>
    <button id="refresh" class="fry">Refresh</button>
  </div>
</header>
<main id="list"></main>
<div class="toast" id="toast"></div>
<script>
  const S = { gmail: [], others: [], collapsed: new Set(), q: '', started: false };
  const $ = id => document.getElementById(id);
  const post = o => chrome.webview.postMessage(o);
  const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
  function toast(t) { const x = $('toast'); x.textContent = t; x.classList.add('show'); clearTimeout(toast.t); toast.t = setTimeout(() => x.classList.remove('show'), 1200); }
  function copy(text, what) { if (!text) return; post({ type: 'copy', text }); toast('Copied ' + (what || text)); }

  chrome.webview.addEventListener('message', e => {
    const m = e.data;
    if (m.type !== 'data') return;
    S.gmail = m.gmail; S.others = m.others; S.collapsed = new Set(m.collapsed);
    if (!S.started) { S.started = true; S.q = m.q || ''; $('q').value = S.q; }
    render();
  });

  function matches(a, q) { return q && ((a.address || '').toLowerCase().includes(q) || (a.name || '').toLowerCase().includes(q)); }

  function render() {
    const q = S.q.trim().toLowerCase();
    const list = $('list');
    list.replaceChildren();
    const unread = S.gmail.reduce((n, a) => n + (a.unread || 0), 0) + S.others.reduce((n, a) => n + (a.unread || 0), 0);
    const loading = S.gmail.filter(a => a.state === 'loading').length;
    $('summary').textContent = `${S.gmail.length + S.others.length} inboxes · ${unread} unread` + (loading ? ` · refreshing ${loading}…` : '');

    if (!S.gmail.length && !S.others.length) { list.append(el('div', 'empty', 'No email accounts yet. Add Gmail with the + on the EMAIL section.')); return; }

    const anyHit = q && S.gmail.concat(S.others).some(a => matches(a, q));
    const ordered = S.gmail.map((a, i) => ({ a, i, hit: matches(a, q) })).sort((x, y) => (y.hit - x.hit) || (x.i - y.i));
    for (const { a, hit } of ordered) {
      const card = el('div', 'card' + (S.collapsed.has(a.id) ? ' collapsed' : '') + (hit ? ' match' : anyHit ? ' dim' : ''));
      card.dataset.id = a.id;
      const head = el('div', 'head');
      head.append(el('span', 'chev', '▾'));
      const badge = el('div', 'badge', (a.name || '?').trim().charAt(0).toUpperCase());
      badge.style.background = a.color;
      head.append(badge);
      const who = el('div', 'who');
      who.append(el('div', 'name', a.name));
      const addr = el('span', 'addr', a.address || 'address not seen yet');
      addr.title = a.address ? 'Click to copy' : '';
      addr.addEventListener('click', ev => { ev.stopPropagation(); copy(a.address); });
      addr.addEventListener('contextmenu', ev => { ev.preventDefault(); ev.stopPropagation(); copy(a.address); });
      who.append(addr);
      head.append(who);
      head.append(el('span', 'unread' + (a.unread ? '' : ' zero'), String(a.unread || 0)));
      const st = el('span', 'state' + (a.state === 'signedout' || a.state === 'error' ? ' bad' : ''));
      if (a.state === 'loading') { st.append(el('span', 'spin', '↻'), document.createTextNode(' refreshing')); }
      else st.textContent = a.state === 'ok' ? 'updated ' + a.updated : a.state === 'signedout' ? 'not signed in' : a.state === 'error' ? "couldn't read" : '';
      head.append(st);
      const open = el('button', null, 'Open');
      open.addEventListener('click', ev => { ev.stopPropagation(); post({ type: 'open', id: a.id }); });
      head.append(open);
      head.addEventListener('click', () => {
        const c = !card.classList.contains('collapsed');
        card.classList.toggle('collapsed', c);
        c ? S.collapsed.add(a.id) : S.collapsed.delete(a.id);
        post({ type: 'collapse', id: a.id, collapsed: c });
      });
      card.append(head);

      const msgs = el('div', 'msgs');
      if (a.messages && a.messages.length) {
        for (const m of a.messages) {
          const hitMsg = q && ((m.from || '').toLowerCase().includes(q) || (m.fromEmail || '').toLowerCase().includes(q) || (m.subject || '').toLowerCase().includes(q));
          const row = el('div', 'msg' + (m.unread ? ' unseen' : '') + (hitMsg ? ' hit' : ''));
          const from = el('div', 'from', m.from || m.fromEmail || '(no sender)');
          if (m.fromEmail) from.title = m.fromEmail;
          const line = el('div', 'line');
          line.append(el('span', 'subj', m.subject || '(no subject)'));
          if (m.snippet) line.append(el('span', 'snip', '  ·  ' + m.snippet));
          const time = el('div', 'time', m.time || '');
          if (m.full) time.title = m.full;
          row.append(from, line, time);
          row.addEventListener('click', () => post({ type: 'open', id: a.id, thread: m.thread || '', link: m.link || '' }));
          msgs.append(row);
        }
      } else {
        msgs.append(el('div', 'note',
          a.state === 'loading' ? 'Reading this inbox…' :
          a.state === 'signedout' ? 'This account is not signed in. Open it and sign in once.' :
          a.state === 'error' ? "Couldn't read this inbox this time. Try Refresh, or Open it." : 'The inbox is empty.'));
      }
      card.append(msgs);
      list.append(card);
    }

    if (S.others.length) {
      list.append(el('h2', null, 'OTHER INBOXES'));
      const others = S.others.map((a, i) => ({ a, i, hit: matches(a, q) })).sort((x, y) => (y.hit - x.hit) || (x.i - y.i));
      for (const { a, hit } of others) {
        const row = el('div', 'other' + (hit ? ' match' : anyHit ? ' dim' : ''));
        row.dataset.id = a.id;
        const badge = el('div', 'badge', (a.name || '?').trim().charAt(0).toUpperCase());
        badge.style.background = a.color;
        const who = el('div', 'who');
        who.append(el('div', 'name', a.name + '  ·  ' + a.site));
        const addr = el('span', 'addr', a.address || 'address not seen yet');
        addr.addEventListener('click', () => copy(a.address));
        addr.addEventListener('contextmenu', ev => { ev.preventDefault(); copy(a.address); });
        who.append(addr);
        const open = el('button', null, 'Open');
        open.addEventListener('click', () => post({ type: 'open', id: a.id }));
        row.append(badge, who, el('span', 'unread' + (a.unread ? '' : ' zero'), String(a.unread || 0)), open);
        list.append(row);
      }
    }
  }

  let searchTimer;
  $('q').addEventListener('input', () => {
    S.q = $('q').value; render();
    clearTimeout(searchTimer); searchTimer = setTimeout(() => post({ type: 'search', q: S.q }), 400);
  });
  $('refresh').addEventListener('click', () => post({ type: 'refresh' }));
  $('copyall').addEventListener('click', () => {
    const all = S.gmail.concat(S.others).map(a => a.address).filter(Boolean);
    if (all.length) copy(all.join('\n'), all.length + ' addresses');
  });
  post({ type: 'ready' });
</script>
</body></html>
""";
}
