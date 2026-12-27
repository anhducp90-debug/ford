/* GarmentStock Kho – app nhập số liệu trên điện thoại / máy tính bảng. Phiếu lưu trên máy (chờ), cùng mạng với máy tính thì tự gửi. */
(function () {
  'use strict';
  const C = Core, N = window.GSK;               // cầu nối với vỏ Android / iOS: load, save, http, discover, version
  const KIND = { NPL: 'Nhập NPL', ISSUE: 'Thực cấp', FG: 'Nhập thành phẩm', COUNT: 'Kiểm kê' };
  const ST = { NEW: ['Chờ gửi', 'w'], SENT: ['Chờ xác nhận', 'i'], DONE: ['Đã vào kho', 'o'], REJ: ['Không nhận', 'e'], ERR: ['Lỗi – cần sửa', 'e'] };
  const app = document.getElementById('app');

  // ---------- Lưu trên máy ----------
  const load = (n, d) => { try { const s = N.load(n); return s ? JSON.parse(s) : d; } catch (e) { return d; } };
  let pair = load('pair', null), cat = load('cat', null), docs = load('docs', []), form = load('form', null);
  let net = { state: 'idle', at: (cat && cat.at) || 0, err: '' }, screen = 'home', arg = null, filter = '';
  function save(name, v) {
    if (N.save(name, JSON.stringify(v))) return true;
    ask('Không lưu được', 'Điện thoại hết bộ nhớ hoặc không ghi được dữ liệu. Xóa bớt ảnh, video rồi thử lại. Đừng tắt app khi chưa lưu được.', [['Đã hiểu']]);
    return false;
  }
  const saveDocs = () => save('docs', docs);

  // ---------- Dựng giao diện (chỉ dùng textContent: tên khách, tên NPL không bao giờ chạy thành mã) ----------
  function h(tag, attrs, ...kids) {
    const e = document.createElement(tag);
    for (const k in attrs || {}) {
      const v = attrs[k];
      if (v == null || v === false) continue;
      if (k.slice(0, 2) === 'on') e.addEventListener(k.slice(2), v);
      else if (k === 'value') e.value = v; else e.setAttribute(k, v === true ? '' : v);
    }
    for (const c of kids.flat(9)) if (c != null && c !== false) e.append(c.nodeType ? c : String(c));
    return e;
  }
  /** Thay toàn bộ nội dung (không dùng hàm có sẵn của trình duyệt mới: điện thoại cũ không có). */
  function fill(e, kids) { while (e.firstChild) e.removeChild(e.firstChild); for (const c of [kids].flat(9)) if (c) e.append(c); }
  const icon = p => { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); const x = document.createElementNS('http://www.w3.org/2000/svg', 'path'); x.setAttribute('d', p); s.append(x); return s; };
  const two = n => String(n).padStart(2, '0');
  const hm = t => { const d = new Date(t); return two(d.getHours()) + ':' + two(d.getMinutes()); };
  const day = t => { const d = new Date(t), n = new Date(); return d.toDateString() === n.toDateString() ? hm(t) : hm(t) + ' ' + two(d.getDate()) + '/' + two(d.getMonth() + 1); };
  function toast(t) { document.querySelectorAll('.toast').forEach(x => x.remove()); const e = h('div', { class: 'toast', role: 'status' }, t); document.body.append(e); setTimeout(() => e.remove(), 3500); }
  let closeAsk = null;
  function ask(title, text, buttons) {
    return new Promise(res => {
      if (closeAsk) closeAsk(null);
      document.querySelectorAll('.toast').forEach(x => x.remove());
      const m = h('div', { class: 'mask' }, h('div', { class: 'sheet', role: 'dialog' }, h('h2', null, title), h('p', null, text),
        buttons.map(([t, cls], i) => h('button', { class: 'btn ' + (cls || (i ? 's' : '')), onclick: () => closeAsk(i) }, t))));
      closeAsk = v => { m.remove(); closeAsk = null; res(v); };
      document.body.append(m);
    });
  }
  function page(title, sub, body, foot, back) {
    fill(app, [h('header', null,
      back ? h('button', { class: 'ico', 'aria-label': 'Quay lại', onclick: goBack }, icon('M15 5l-7 7 7 7')) : null,
      h('div', { class: 't' }, h('h1', null, title), sub ? h('p', { id: 'sub' }, sub) : null),
      !back && pair ? h('button', { class: 'ico', 'aria-label': 'Kết nối máy tính', onclick: () => go('link') }, icon('M4 5h16v11H4zM9 20h6M12 16v4')) : null),
    h('main', null, body), foot ? h('footer', null, h('div', { class: 'in' }, foot)) : null]);
  }
  function go(s, a) { stopCam(); screen = s; arg = a; filter = ''; render(); }
  function render() { ({ home, link, scan, issues, edit, view })[screen](); }

  // ---------- Màn chính ----------
  const waiting = () => docs.filter(d => d.st === 'NEW').length;
  function banner() {
    const w = waiting(), sent = docs.filter(d => d.st === 'SENT').length, bad = docs.filter(d => d.st === 'ERR').length;
    let cls, t, s;
    if (net.state === 'bad') { cls = 'err'; t = 'Máy tính không nhận điện thoại này'; s = net.err; }
    else if (net.state === 'on') { cls = 'good'; t = w ? w + ' phiếu đang gửi' : 'Đã đồng bộ với máy tính'; s = 'Lúc ' + hm(net.at) + (sent ? ' · ' + sent + ' phiếu chờ xác nhận trên máy tính' : ''); }
    else { cls = w ? 'warn' : ''; t = w ? w + ' phiếu chờ gửi' : 'Không có phiếu chờ gửi'; s = net.state === 'busy' ? 'Đang tìm máy tính…' : 'Chưa cùng mạng với máy tính. Vẫn nhập được, phiếu tự gửi sau.'; }
    if (bad) { cls = 'err'; s = bad + ' phiếu lỗi cần sửa. ' + s; }
    return h('button', { id: 'net', class: 'card tap ' + cls, onclick: () => sync(true) }, h('b', null, t), h('span', { class: 'm' }, s));
  }
  function docCard(d) {
    const [t, k] = ST[d.st];
    return h('button', { class: 'card tap', onclick: () => go('view', d.uid) }, h('div', { class: 'row' },
      h('span', { class: 'x' }, h('b', null, KIND[d.kind]), h('span', { class: 'm' }, d.title + ' · ' + d.sum + ' · ' + day(d.at))), h('span', { class: 'chip ' + k }, t)));
  }
  function home() {
    if (!pair) return welcome();
    const c = cat && cat.cat, can = [];
    if (c && c.npl) can.push(['NPL', 'Khách giao hàng'], ['ISSUE', issueLeft().length + ' phiếu cần soạn']);
    if (c && c.tp) can.push(['FG', 'Theo chủng loại, size']);
    if (c && c.npl) can.push(['COUNT', 'Đếm tồn NPL']);
    page('GarmentStock Kho', c ? (c.org ? c.org + ' · ' : '') + 'danh mục lấy lúc ' + day(cat.at) : pair.name || '', [
      banner(),
      form ? h('div', { class: 'card warn' }, h('b', null, 'Đang nhập dở: ' + KIND[form.kind]), h('span', { class: 'm' }, 'Nhập từ ' + day(form.at) + '. Chưa lưu nên chưa gửi.'),
        h('div', { style: 'height:10px' }), h('button', { class: 'btn', onclick: () => go('edit') }, 'Nhập tiếp')) : null,
      c ? h('div', { class: 'tiles' }, can.map(([k, s]) => h('button', { class: 'tile', 'data-k': k, onclick: () => k === 'ISSUE' ? go('issues') : start(k) }, KIND[k], h('span', { class: 'm' }, s))))
        : h('div', { class: 'card' }, 'Chưa có danh mục. Đưa điện thoại vào cùng mạng Wi-Fi với máy tính đang mở phần mềm.'),
      c && !can.length ? h('div', { class: 'card' }, 'Phần mềm trên máy tính chưa có gói Kho NPL hoặc Kho thành phẩm.') : null,
      docs.length ? [h('h2', null, 'Phiếu gần đây'), docs.slice(0, 60).map(docCard)] : null]);
  }
  function welcome() {
    page('GarmentStock Kho', 'Nhập số liệu kho bằng điện thoại', [
      h('div', { class: 'card' }, ['Trên máy tính, mở GarmentStock › Tổng quan › Phiếu từ điện thoại.', 'Đưa điện thoại vào cùng mạng Wi-Fi với máy tính.', 'Bấm "Ghép điện thoại" trên máy tính, rồi quét mã QR.']
        .map((t, i) => h('div', { class: 'step' }, h('i', null, i + 1), h('span', null, t)))),
      h('button', { class: 'btn', onclick: () => go('scan') }, 'Quét mã QR')]);
  }

  // ---------- Ghép máy tính ----------
  let cam = null;
  function stopCam() { if (cam) { cam.stop = true; if (cam.stream) cam.stream.getTracks().forEach(t => t.stop()); cam = null; } }
  function scan() {
    const v = h('video', { playsinline: true, muted: true }), msg = h('p', { class: 'm' }, 'Đưa mã QR trên màn hình máy tính vào giữa khung.'); v.muted = true;
    page('Quét mã QR', 'Mã hiện ở máy tính, dùng được 10 phút', [v, msg], null, true);
    const me = cam = { stop: false }, cv = document.createElement('canvas'), g = cv.getContext('2d', { willReadFrequently: true });
    const fail = e => { msg.className = 'card err'; msg.textContent = e && e.name === 'NotAllowedError' ? 'Chưa cho phép dùng máy ảnh. Mở Cài đặt của điện thoại › Ứng dụng › GarmentStock Kho › Quyền, bật Máy ảnh.' : 'Không mở được máy ảnh. Đóng các app khác đang dùng máy ảnh rồi thử lại.'; };
    if (!navigator.mediaDevices) return fail();
    navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment', width: { ideal: 1280 } }, audio: false }).then(s => {
      if (me.stop) return s.getTracks().forEach(t => t.stop());
      me.stream = s; v.srcObject = s; v.play();
      (function tick() {
        if (me.stop) return;
        if (v.videoWidth) {
          const k = Math.min(1, 800 / Math.max(v.videoWidth, v.videoHeight)); cv.width = v.videoWidth * k; cv.height = v.videoHeight * k;
          g.drawImage(v, 0, 0, cv.width, cv.height); const im = g.getImageData(0, 0, cv.width, cv.height), r = jsQR(im.data, cv.width, cv.height, { inversionAttempts: 'dontInvert' });
          if (r && r.data) { const q = C.readQr(r.data); if (q) return void paired(q); msg.textContent = 'Đây không phải mã ghép của GarmentStock.'; }
        }
        setTimeout(tick, 150);
      })();
    }).catch(fail);
  }
  async function paired(q) {
    stopCam();
    const open = docs.filter(d => d.st !== 'DONE' && d.st !== 'REJ').length;
    if (pair && pair.pc !== q.pc && (docs.length || form)) {
      const a = await ask('Ghép với máy tính khác?', 'Đây là máy tính khác với máy đang dùng. Các phiếu trên điện thoại sẽ bị xóa' + (open ? ', trong đó có ' + open + ' phiếu CHƯA vào kho.' : '.'), [['Giữ máy tính cũ'], ['Xóa phiếu và ghép máy mới', 'd']]);
      if (a !== 1) return go('home');
      docs = []; form = null; saveDocs(); save('form', null);
    }
    const keep = pair;
    pair = { pc: q.pc, dev: q.dev, key: q.key, hosts: q.hosts, port: q.port, inst: C.id() };
    if (!keep || keep.pc !== q.pc) cat = null;
    go('home'); net = { state: 'busy', at: 0, err: '' }; render();
    while (running) await running;               // lượt đồng bộ cũ (khóa cũ) còn dở: chờ xong mới gọi bằng khóa mới
    const ok = await sync(true);
    if (ok) { save('pair', pair); toast('Đã ghép với máy tính.'); return; }
    // chưa liên lạc được: vẫn giữ mã để tự thử lại (đang ghép lần đầu) hoặc quay về máy đã ghép
    if (net.state === 'bad' || keep) { const why = net.err; pair = keep; if (keep) cat = load('cat', null); net = { state: 'idle', at: 0, err: '' }; render(); ask('Chưa ghép được', why || 'Không thấy máy tính. Kiểm tra điện thoại và máy tính cùng một mạng Wi-Fi, phần mềm đang mở, và Windows đã cho phép GarmentStock dùng mạng. Sau đó quét lại.', [['Đã hiểu']]); }
    else { save('pair', pair); ask('Chưa thấy máy tính', 'Kiểm tra điện thoại và máy tính cùng một mạng Wi-Fi, phần mềm đang mở, và Windows đã cho phép GarmentStock dùng mạng. App tự thử lại trong 10 phút.', [['Đã hiểu']]); }
  }
  function link() {
    page('Kết nối máy tính', pair.name || '', [banner(),
      h('div', { class: 'card' }, h('span', { class: 'm' }, 'Tên điện thoại trên máy tính'), h('b', null, pair.name || '(chưa đồng bộ)'), h('span', { class: 'm' }, 'Địa chỉ máy tính gần nhất'), h('b', null, (pair.hosts[0] || '?') + ':' + pair.port),
        h('span', { class: 'm' }, 'Phiên bản app'), h('b', null, N.version())),
      h('button', { class: 'btn', onclick: () => sync(true) }, 'Đồng bộ ngay'),
      h('button', { class: 'btn s', onclick: () => go('scan') }, 'Quét mã để ghép lại')], null, true);
  }

  // ---------- Lập phiếu ----------
  const lookup = () => { const c = cat.cat; return { cust: id => c.cust.find(x => x[0] === id), ord: id => c.ord.find(x => x[0] === id), mat: code => c.mat.find(x => x[0] === code), fg: id => c.fg.find(x => x.o === id), iss: id => c.iss.find(x => x.id === id) }; };
  const issueLeft = () => cat.cat.iss.filter(i => !docs.some(d => d.kind === 'ISSUE' && d.data.doc === i.id && d.st !== 'REJ'));
  function issues() {
    const left = issueLeft();
    page('Thực cấp', 'Phiếu nháp lập trên máy tính', left.length ? left.map(i => h('button', { class: 'card tap', onclick: () => start('ISSUE', i) },
      h('b', null, i.no + ' · ' + i.place), h('span', { class: 'm' }, i.order + ' · ' + i.lines.length + ' mã NPL')))
      : h('div', { class: 'card' }, 'Không có phiếu cấp nào cần soạn. Phiếu nháp lập trên máy tính sẽ hiện ở đây sau khi đồng bộ.'), null, true);
  }
  async function start(kind, iss) {
    if (form) {
      const a = await ask('Có phiếu đang nhập dở', 'Phiếu ' + KIND[form.kind] + ' từ ' + day(form.at) + ' chưa lưu.', [['Nhập tiếp phiếu đó'], ['Bỏ phiếu đó, lập phiếu mới', 'd'], ['Quay lại', 's']]);
      if (a === 0) return go('edit'); if (a !== 1) return;
    }
    const c = cat.cat, f = { kind, at: Date.now(), q: {}, d: {}, t: {} };
    if (kind === 'NPL' || kind === 'COUNT') f.cust = c.cust.length === 1 ? c.cust[0][0] : null;
    if (kind === 'ISSUE') { f.doc = iss.id; f.no = iss.no; f.place = iss.place; f.order = iss.order; f.lines = iss.lines; iss.lines.forEach(l => { if (l[4] != null) f.q[l[0]] = C.fmt(l[4]); }); }
    if (kind === 'FG') { f.order = c.fg.length === 1 ? c.fg[0].o : null; pickPlace(f); }
    form = f; go('edit');
  }
  function pickPlace(f) { const g = f.order && cat.cat.fg.find(x => x.o === f.order); f.place = g ? (g.p.find(p => p.c.some(x => C.cmp(x[2], '0') > 0)) || g.p[0]).id : null; }
  let keepTimer = 0;
  const keep = () => { clearTimeout(keepTimer); keepTimer = setTimeout(() => save('form', form), 400); };   // tắt app giữa chừng không mất số đã gõ
  function drop() { clearTimeout(keepTimer); form = null; save('form', null); }

  function qBox(id, bag, done) {
    const e = h('input', { class: 'q', inputmode: 'decimal', autocomplete: 'off', enterkeyhint: 'next', 'data-id': id, value: bag[id] || '' });
    const look = () => { const v = e.value.trim(); e.classList.toggle('bad', !!v && C.parse(v) == null); e.classList.toggle('has', !!v && C.parse(v) != null); };
    e.addEventListener('input', () => { if (e.value.trim()) bag[id] = e.value; else delete bag[id]; if (bag === form.q) form.t[id] = Date.now(); look(); done && done(); foot(); keep(); });
    e.addEventListener('blur', () => { const p = C.parse(e.value); if (p != null) { e.value = C.fmt(p); bag[id] = e.value; } });   // hiện lại theo kiểu Việt Nam: thấy ngay máy hiểu số nào
    e.addEventListener('focus', () => e.select());
    e.addEventListener('keydown', ev => { if (ev.key === 'Enter') { ev.preventDefault(); const all = [...document.querySelectorAll('main .q')], n = all[all.indexOf(e) + 1]; n ? n.focus() : e.blur(); } });
    look(); return e;
  }
  const val = s => C.parse(s) || '0';
  function select(label, items, cur, on, none) {
    return [h('label', { class: 'l' }, label), h('select', { class: 'fld', 'data-f': label, onchange: e => on(e.target.value === '' ? null : Number(e.target.value)) },
      none != null ? h('option', { value: '', selected: cur == null }, none) : null, items.map(([v, t]) => h('option', { value: v, selected: v === cur }, t)))];
  }
  /** Đổi khách / đơn khi đã gõ số: hỏi trước, không xóa âm thầm. */
  async function change(apply) {
    if (Object.keys(form.q).length && await ask('Đổi thì xóa số đã nhập', 'Đã nhập ' + Object.keys(form.q).length + ' ô số. Đổi khách hàng hoặc đơn hàng sẽ xóa các số này.', [['Giữ nguyên'], ['Đổi và xóa số đã nhập', 'd']]) !== 1) return render();
    form.q = {}; form.d = {}; form.t = {}; apply(); keep(); render();
  }
  function foot() {
    const f = document.getElementById('sum'); if (!f) return;
    const n = Object.keys(form.q).length;
    f.textContent = form.kind === 'FG' ? C.fmt(C.sum(Object.values(form.q).map(val))) + ' chiếc' : form.kind === 'ISSUE' ? n + ' / ' + form.lines.length + ' mã NPL' : n + ' mã NPL';
  }

  function edit() {
    const f = form, c = cat.cat, L = lookup(); let body = [], title = KIND[f.kind], sub = f.uid ? 'Sửa phiếu đã lưu' : '';
    if (f.kind === 'NPL' || f.kind === 'COUNT') {
      sub = sub || (f.kind === 'NPL' ? 'Gõ số thực nhận' : 'Gõ số đếm được. Mã chưa đếm để trống');
      body.push(select('Khách hàng', c.cust.map(x => [x[0], x[1] + ' – ' + x[2]]), f.cust, v => change(() => { f.cust = v; f.order = null; }), f.cust == null ? 'Chọn khách hàng' : null));
      if (f.cust != null) {
        if (f.kind === 'NPL') body.push(select('Nhập cho đơn (không bắt buộc)', c.ord.filter(o => o[4] === f.cust).map(o => [o[0], o[1] + ' · ' + o[2]]), f.order, v => { f.order = v; keep(); }, 'Không ghi, nhập chung cho khách'));
        const list = h('div');
        const draw = () => {
          const all = c.mat.filter(m => m[3] === f.cust), hit = all.filter(m => !filter || C.match(filter, m[0], m[1])), lim = 80;
          fill(list, hit.slice(0, lim).map(m => matRow(m, f)));
          if (hit.length > lim) list.append(h('div', { class: 'card' }, 'Còn ' + (hit.length - lim) + ' mã nữa. Gõ mã hoặc tên để tìm.'));
          if (!hit.length) list.append(h('div', { class: 'card' }, all.length ? 'Không thấy mã nào khớp "' + filter + '". NPL mới cần khai báo trên máy tính trước.' : 'Khách hàng này chưa có NPL trong danh mục.'));
        };
        body.push(h('input', { class: 'fld', type: 'search', placeholder: 'Tìm mã, tên NPL', autocomplete: 'off', value: filter, oninput: e => { filter = e.target.value; draw(); } }), list); draw();
      }
    } else if (f.kind === 'ISSUE') {
      sub = f.no + ' · ' + f.place;
      body.push(h('div', { class: 'card' }, h('b', null, f.no + ' · ' + f.place), h('span', { class: 'm' }, f.order)),
        h('button', { class: 'btn s', style: 'margin-bottom:12px', onclick: () => { f.lines.forEach(l => { if (!f.q[l[0]]) { f.q[l[0]] = C.fmt(l[3]); f.t[l[0]] = Date.now(); } }); keep(); render(); } }, 'Điền ô trống bằng số phải cấp'),
        f.lines.map(l => {
          const diff = h('span', { class: 'red' }), upd = () => { const v = C.parse(f.q[l[0]]), k = v == null ? 0 : C.cmp(v, l[3]); diff.textContent = k ? (k < 0 ? ' thiếu ' + C.fmt(C.sub(l[3], v)) : ' vượt ' + C.fmt(C.sub(v, l[3]))) : ''; };
          upd();
          return h('div', { class: 'card row' }, h('span', { class: 'x' }, h('b', null, l[0] + ' · ' + l[1]), h('span', { class: 'm' }, 'Phải cấp ' + C.fmt(l[3]) + ' ' + l[2], diff)), qBox(l[0], f.q, upd));
        }));
    } else {
      sub = sub || 'Gõ số chiếc từng size';
      if (!c.fg.length) body.push(h('div', { class: 'card' }, 'Chưa có đơn nào nhập được thành phẩm. Đơn phải đang mở và đã cấp NPL cho tổ.'));
      else body.push(select('Đơn hàng', c.fg.map(g => { const o = L.ord(g.o); return [g.o, o[1] + ' · ' + o[3] + ' (' + o[5] + ')']; }), f.order, v => change(() => { f.order = v; pickPlace(f); }), f.order == null ? 'Chọn đơn hàng' : null));
      const g = f.order && L.fg(f.order);
      if (f.order && !g) body.push(h('div', { class: 'card err' }, 'Đơn này đã đóng hoặc không còn nhập được thành phẩm.'));
      if (g) {
        body.push(select('Nơi giao thành phẩm', g.p.map(p => [p.id, p.n]), f.place, v => change(() => { f.place = v; })));
        const p = g.p.find(x => x.id === f.place) || g.p[0];
        body.push(g.v.filter(v => p.c.some(x => x[0] === v[0])).map(v => h('div', { class: 'card' }, h('b', null, v[1] || v[0]), h('div', { class: 'sizes' },
          g.s.map(s => p.c.find(x => x[0] === v[0] && x[1] === s)).filter(Boolean).map(x => {
            const id = x[0] + '\u0001' + x[1], left = h('span'), upd = () => { const q = C.parse(f.q[id]), over = q != null && C.cmp(q, x[2]) > 0; left.textContent = (over ? 'vượt, còn ' : 'còn ') + C.fmt(x[2]); left.className = over ? 'red' : ''; };
            upd(); return h('div', null, h('strong', null, x[1]), qBox(id, f.q, upd), left);
          })))));
      }
    }
    page(title, sub, body, [h('div', { class: 'sumline' }, h('span', null, f.kind === 'FG' ? 'Tổng lần này' : f.kind === 'COUNT' ? 'Đã đếm' : 'Đã nhập'), h('b', { id: 'sum' })), h('button', { class: 'btn', id: 'save', onclick: store }, f.uid ? 'Lưu bản sửa' : 'Lưu phiếu chờ')], true);
    foot();
  }
  function matRow(m, f) {
    if (f.kind === 'COUNT') return h('div', { class: 'card row' }, h('span', { class: 'x' }, h('b', null, m[0] + ' · ' + m[1]), h('span', { class: 'm' }, m[2])), qBox(m[0], f.q));
    const diff = h('span', { class: 'red' }), extra = h('div');
    const upd = () => { const q = C.parse(f.q[m[0]]), d = C.parse(f.d[m[0]]), x = q != null && d != null ? C.sub(q, d) : '0'; diff.textContent = x !== '0' ? ' lệch ' + (x[0] === '-' ? '' : '+') + C.fmt(x) : ''; };
    const doc = () => {
      if (f.d[m[0]] != null || extra.dataset.open) fill(extra, h('div', { class: 'row', style: 'margin-top:8px' }, h('span', { class: 'x m' }, 'Theo chứng từ của khách'), qBox(m[0], f.d, upd)));
      else fill(extra, h('button', { class: 'lnk', onclick: () => { extra.dataset.open = 1; doc(); extra.querySelector('input').focus(); } }, 'Chứng từ ghi số khác?'));
    };
    const show = () => { upd(); if (f.q[m[0]] != null || f.d[m[0]] != null) { if (!extra.childNodes.length) doc(); } else if (!extra.dataset.open) fill(extra, []); };
    const card = h('div', { class: 'card' }, h('div', { class: 'row' }, h('span', { class: 'x' }, h('b', null, m[0] + ' · ' + m[1]), h('span', { class: 'm' }, m[2], diff)), qBox(m[0], f.q, show)), extra);
    show(); return card;
  }

  async function store() {
    const f = form, stop = (t, s) => ask(t, s, [['Quay lại nhập']]), L = lookup();
    if (document.activeElement) document.activeElement.blur();
    if ((f.kind === 'NPL' || f.kind === 'COUNT') && f.cust == null) return stop('Chưa chọn khách hàng', 'Chọn khách hàng rồi nhập số.');
    if (f.kind === 'FG' && f.order == null) return stop('Chưa chọn đơn hàng', 'Chọn đơn hàng rồi nhập số chiếc.');
    const label = id => id.replace('\u0001', ' size '), ids = Object.keys(f.q);
    const bad = ids.concat(Object.keys(f.d).filter(k => C.parse(f.d[k]) == null)).filter(k => C.parse(f.q[k]) == null || (f.d[k] != null && C.parse(f.d[k]) == null));
    if (bad.length) return stop('Số chưa đúng', 'Xem lại: ' + [...new Set(bad)].map(label).join(', ') + '.');
    if (f.kind === 'ISSUE') { const miss = f.lines.filter(l => f.q[l[0]] == null).map(l => l[0]); if (miss.length) return stop('Còn ' + miss.length + ' mã chưa nhập', miss.join(', ') + '\nKhông cấp mã nào thì ghi 0.'); }
    if (f.kind === 'FG') { const odd = ids.filter(k => val(f.q[k]).includes('.')); if (odd.length) return stop('Số chiếc phải là số nguyên', odd.map(label).join(', ')); }
    const zero = f.kind === 'FG' ? ids.filter(k => val(f.q[k]) === '0') : [], use = ids.filter(k => !zero.includes(k));
    if (!use.length || (f.kind === 'NPL' && use.every(k => val(f.q[k]) === '0'))) return stop('Chưa nhập số', 'Nhập ít nhất một dòng lớn hơn 0.');
    const order = f.kind === 'ISSUE' ? f.lines.map(l => l[0]) : use;
    const lines = order.map(k => {
      const o = { q: val(f.q[k]) };
      if (f.kind === 'FG') { [o.m, o.z] = k.split('\u0001'); } else o.m = k;
      if (f.kind === 'NPL' && f.d[k] != null) o.d = val(f.d[k]);
      if (f.kind === 'ISSUE') o.s = f.lines.find(l => l[0] === k)[3];
      if (f.kind === 'COUNT') o.t = f.t[k] || f.at;
      return o;
    });
    const data = { lines };
    if (f.cust != null) data.cust = f.cust; if (f.kind === 'ISSUE') data.doc = f.doc; else if (f.order != null) data.order = f.order; if (f.kind === 'FG') data.place = f.place || null;
    const cu = f.cust != null && L.cust(f.cust), od = f.kind === 'FG' && L.ord(f.order), pl = f.kind === 'FG' && L.fg(f.order).p.find(p => p.id === f.place);
    const title = f.kind === 'ISSUE' ? f.no : f.kind === 'FG' ? od[1] : cu ? cu[1] : '';
    const sum = f.kind === 'ISSUE' ? f.place : f.kind === 'FG' ? C.fmt(C.sum(lines.map(l => l.q))) + ' chiếc từ ' + (pl ? pl.n : '?') : lines.length + ' mã';
    const names = {}; if (f.kind === 'ISSUE') f.lines.forEach(l => names[l[0]] = [l[1], l[2]]); else if (f.kind !== 'FG') lines.forEach(l => { const m = L.mat(l.m); if (m) names[l.m] = [m[1], m[2]]; }); else L.fg(f.order).v.forEach(v => names[v[0]] = [v[1], 'chiếc']);
    const old = f.uid && docs.find(d => d.uid === f.uid), before = docs;
    if (f.uid && (!old || old.st === 'DONE' || old.st === 'REJ')) { drop(); go('home'); return ask('Không sửa được nữa', 'Máy tính đã xử lý phiếu này trong lúc sửa. Bản sửa không được lưu.', [['Đã hiểu']]); }
    const d = { uid: old ? old.uid : C.id(), rev: old ? old.rev + 1 : 1, kind: f.kind, at: old ? old.at : Date.now(), data, title, sum, names, raw: { q: f.q, d: f.d, t: f.t, lines: f.lines, order: f.order, place: f.place }, st: 'NEW' };
    docs = old ? docs.map(x => x === old ? d : x) : [d].concat(docs);
    if (!saveDocs()) { docs = before; return; }     // không ghi được: giữ nguyên phiếu đang nhập
    drop(); go('home'); toast(net.state === 'on' ? 'Đã lưu, đang gửi về máy tính.' : 'Đã lưu phiếu chờ. Cùng mạng với máy tính sẽ tự gửi.'); sync();
  }

  // ---------- Xem phiếu ----------
  function reopen(d, copy) { const f = { kind: d.kind, at: Date.now(), cust: d.data.cust, order: d.raw.order, place: d.raw.place, q: Object.assign({}, d.raw.q), d: Object.assign({}, d.raw.d), t: Object.assign({}, d.raw.t), lines: d.raw.lines, doc: d.data.doc, no: d.title }; if (d.kind === 'ISSUE') f.no = d.title; if (!copy) f.uid = d.uid; form = f; save('form', form); go('edit'); }
  async function editDoc(d, copy) {
    if (form && await ask('Có phiếu đang nhập dở', 'Phiếu ' + KIND[form.kind] + ' chưa lưu sẽ bị bỏ nếu sửa phiếu này.', [['Quay lại'], ['Bỏ phiếu dở, sửa phiếu này', 'd']]) !== 1) return;
    reopen(d, copy);
  }
  function view() {
    const d = docs.find(x => x.uid === arg); if (!d) return go('home');
    const [t, k] = ST[d.st], can = d.st === 'NEW' || d.st === 'ERR' || (d.st === 'SENT' && !d.edited);
    const say = { NEW: 'Đang ở trên điện thoại, chưa về máy tính.', SENT: d.edited ? 'Máy tính đã nhận và đã sửa số. Chờ xác nhận.' : 'Máy tính đã nhận. Chờ xác nhận mới tính vào tồn kho.', DONE: 'Đã tính vào kho' + (d.no ? ', số phiếu ' + d.no : '') + '.' + (d.late ? ' Bản sửa cuối trên điện thoại gửi sau khi đã xác nhận nên KHÔNG được tính.' : ''), REJ: 'Máy tính không nhận: ' + (d.why || ''), ERR: d.why || '' }[d.st];
    page(KIND[d.kind], d.title + ' · nhập lúc ' + day(d.at), [
      h('div', { class: 'card ' + ({ e: 'err', o: d.late ? 'warn' : 'good', w: 'warn' }[k] || '') }, h('div', { class: 'row' }, h('span', { class: 'x' }, say), h('span', { class: 'chip ' + k }, t))),
      h('div', { class: 'card' }, h('b', null, d.sum)),
      d.data.lines.map(l => { const n = d.names[l.m] || ['', '']; return h('div', { class: 'card row' }, h('span', { class: 'x' }, h('b', null, (d.kind === 'FG' ? n[0] || l.m : l.m + ' · ' + n[0]) + (l.z ? ' · ' + l.z : '')),
        h('span', { class: 'm' }, n[1], l.s != null && l.s !== l.q ? ' · phải cấp ' + C.fmt(l.s) : '', l.d != null && l.d !== l.q ? ' · chứng từ ' + C.fmt(l.d) : '')), h('b', null, C.fmt(l.q))); }),
      can ? h('button', { class: 'btn s', onclick: () => editDoc(d) }, 'Sửa phiếu') : null,
      d.st === 'REJ' && d.kind !== 'ISSUE' ? h('button', { class: 'btn s', onclick: () => editDoc(d, true) }, 'Sửa và gửi lại thành phiếu mới') : null,
      (d.st === 'NEW' && !d.tried) || d.st === 'ERR' ? h('button', { class: 'btn d', onclick: async () => { if (await ask('Xóa phiếu này?', 'Phiếu chưa về máy tính, xóa là mất hẳn.', [['Giữ lại'], ['Xóa phiếu', 'd']]) === 1) { const x = docs.find(y => y.uid === d.uid); if (x && x.tried && x.st !== 'ERR') return ask('Không xóa được', 'Phiếu vừa được gửi về máy tính. Muốn bỏ thì bấm Không nhận trên máy tính.', [['Đã hiểu']]); docs = docs.filter(y => y.uid !== d.uid); saveDocs(); go('home'); } } }, 'Xóa phiếu') : null,
      d.st === 'SENT' ? h('p', { class: 'm' }, 'Muốn bỏ phiếu này thì bấm "Không nhận" trên máy tính.') : null], null, true);
  }

  // ---------- Đồng bộ ----------
  const wait = {}; let seq = 0;
  window.gskDone = (id, ok, data) => { const w = wait[id]; if (w) { delete wait[id]; w(ok ? data : null); } };
  const native = fn => new Promise(res => { const id = String(++seq); wait[id] = res; fn(id); setTimeout(() => window.gskDone(id, false), 30000); });
  let running = null, again = false;
  function sync(user) { if (running) { again = true; return running; } running = run(user).finally(() => { running = null; if (again) { again = false; setTimeout(sync, 50); } }); return running; }
  async function run(user) {
    if (!pair) return false;
    if (user) { net.state = 'busy'; refresh(); }
    const p = pair, rid = C.id(), out = docs.filter(d => d.st === 'NEW').slice(0, 50), sent = {};
    // đánh dấu "đã thử gửi" và ghi xuống máy TRƯỚC khi gửi: mất mạng giữa chừng thì không cho xóa phiếu có thể đã về máy tính
    if (out.some(d => !d.tried)) { out.forEach(d => d.tried = 1); if (!N.save('docs', JSON.stringify(docs))) return false; }
    out.forEach(d => sent[d.uid] = d.rev);
    const req = { rid, inst: p.inst, now: Date.now(), hash: cat && cat.hash, docs: out.map(d => ({ uid: d.uid, rev: d.rev, kind: d.kind, at: d.at, data: d.data })), ask: docs.slice(0, 500).map(d => d.uid) };
    let body; try { body = await C.seal(p.key, JSON.stringify(req), 'gsk1|req|' + p.dev); } catch (e) { return false; }
    let raw = null, host = null, port = p.port;
    for (const x of p.hosts) { raw = await native(id => N.http(id, x, port, p.dev, body)); if (raw != null) { host = x; break; } }
    if (raw == null) {                             // địa chỉ máy tính đã đổi: hỏi trong mạng
      const f = await native(id => N.discover(id, p.pc)), m = f && /^([0-9.]+):(\d+)$/.exec(f);
      if (m) { port = Number(m[2]); raw = await native(id => N.http(id, m[1], port, p.dev, body)); if (raw != null) host = m[1]; }
    }
    if (p !== pair) return false;
    if (raw == null) { net.state = 'off'; refresh(); return false; }
    if (raw === '403') { net = { state: 'bad', at: net.at, err: 'Điện thoại đã bị ngắt trên máy tính, hoặc mã ghép không còn dùng được. Vào biểu tượng máy tính ở góc phải để quét mã mới. Phiếu trên điện thoại vẫn còn.' }; refresh(); return false; }
    let r; try { r = JSON.parse(await C.open(p.key, raw, 'gsk1|res|' + p.dev + '|' + rid)); } catch (e) { net.state = 'off'; refresh(); return false; }
    if (r.rid !== rid) return false;
    if (!r.ok) { net = { state: 'bad', at: net.at, err: r.err || '' }; refresh(); return false; }
    if (host !== p.hosts[0] || port !== p.port || r.name !== p.name) { p.hosts = [host].concat(p.hosts.filter(x => x !== host)).slice(0, 6); p.port = port; p.name = r.name; save('pair', p); }
    const was = JSON.stringify(docs); docs = C.prune(C.merge(docs, r.st || {}, sent), Date.now()); if (JSON.stringify(docs) !== was) saveDocs();
    if (r.cat) { cat = { hash: r.hash, at: Date.now(), cat: r.cat }; save('cat', cat); }
    net = { state: 'on', at: Date.now(), err: '' }; refresh();
    if (docs.some(d => d.st === 'NEW')) again = true;
    return true;
  }
  /** Vẽ lại sau đồng bộ, không đụng màn đang gõ số. */
  function refresh() { if ((screen === 'home' || screen === 'issues' || screen === 'view' || screen === 'link') && !closeAsk) { const m = document.querySelector('main'), y = m ? m.scrollTop : 0; render(); const n = document.querySelector('main'); if (n) n.scrollTop = y; } }

  // ---------- Điều hướng ----------
  async function goBack() {
    if (closeAsk) return closeAsk(null);
    if (screen === 'edit' && form && Object.keys(form.q).length) {
      const a = await ask('Chưa lưu phiếu', 'Số đã nhập vẫn giữ trên điện thoại, chưa gửi về máy tính.', [['Nhập tiếp'], ['Để đó, làm sau', 's'], ['Bỏ phiếu này', 'd']]);
      if (a === 1) { save('form', form); return go('home'); } if (a === 2) { drop(); return go('home'); } return;
    }
    if (screen === 'edit') drop();
    go('home');
  }
  window.gskBack = () => { if (screen === 'home' && !closeAsk) return false; goBack(); return true; };
  window.gskWake = () => sync();                    // app mở lại / mạng vừa đổi
  document.addEventListener('visibilitychange', () => { if (!document.hidden) sync(); else { if (form && screen === 'edit') { clearTimeout(keepTimer); N.save('form', JSON.stringify(form)); } if (screen === 'scan' && cam && cam.stream) go('home'); } });   // đang hỏi quyền máy ảnh thì chưa có hình: ở lại màn quét
  setInterval(() => { if (!document.hidden && pair && screen !== 'scan') sync(); }, 15000);
  render(); sync();
})();
