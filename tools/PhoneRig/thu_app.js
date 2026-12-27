// Chạy giao diện app (mobile/www) với máy chủ C# thật: node tools/PhoneRig/thu_app.js <thư mục ảnh>
const { chromium } = require('playwright'), { spawn } = require('child_process'), fs = require('fs'), path = require('path'), net = require('net');
const root = path.join(__dirname, '../..'), out = process.argv[2] || '/tmp/gsk_shots', www = path.join(root, 'mobile/www'); fs.mkdirSync(out, { recursive: true });
const C = require(path.join(www, 'core.js')); let bad = 0, n = 0;
const ok = (c, t) => { n++; if (!c) bad++; console.log((c ? '✓ ' : '✗ ') + t); };
function rig(port) {
  const p = spawn('dotnet', [path.join(__dirname, `bin/${process.env.RIG || 'Debug'}/net8.0/PhoneRig.dll`), path.join(root, 'tests/fixtures/nang_cap/2.24.0_m30.db.gz'), String(port)], { stdio: ['pipe', 'pipe', 'inherit'] });
  const q = []; let buf = ''; const ready = new Promise(r => q.push(r));
  p.stdout.on('data', d => { buf += d; let i; while ((i = buf.indexOf('\n')) >= 0) { q.shift()(JSON.parse(buf.slice(0, i))); buf = buf.slice(i + 1); } });
  return { ready, cmd: (...a) => new Promise(r => { q.push(r); p.stdin.write(a.join('\t') + '\n'); }), end: () => p.stdin.write('quit\n') };
}
function post(host, port, dev, b64, lose) {
  return new Promise(res => {
    const b = Buffer.from(b64, 'base64'), s = net.connect(port, host), a = []; s.setTimeout(8000, () => { s.destroy(); res(null); }); s.on('error', () => res(null));
    s.on('connect', () => { s.write(`POST /gsk/1 HTTP/1.1\r\nHost: x\r\nX-GSK-Device: ${dev}\r\nContent-Length: ${b.length}\r\n\r\n`); s.write(b); });
    s.on('data', d => a.push(d)); s.on('end', () => { const x = Buffer.concat(a), e = x.indexOf('\r\n\r\n'), h = x.slice(0, 12).toString(); if (lose) return res(null); res(h.endsWith('403') ? '403' : h.endsWith('200') ? x.slice(e + 4).toString('base64') : null); });
  });
}
(async () => {
  const r = rig(47640 + Math.floor(Math.random() * 300)); const port = (await r.ready).ready;
  // Đọc số: app và phần mềm máy tính phải hiểu giống nhau
  const nums = ['1', '0', '007', '1,5', '1.5', '1.000', '1.234,5', '1,234.5', '12.345.678', '1.23.456', '0.500', '0,500', ',5', '.5', '5,', '5.', '1 000', '1.00', '1000.000', '01.000', '1..5', '1,,5', '-3', 'abc', '1e3', '12a', '1.000,', '1,000', '1.234.567,89', '1234,5678', '999999999'];
  const pc = await r.cmd('num', nums.join('\u0001'));
  nums.forEach((t, i) => { const a = C.parse(t); if (a !== pc[i] && !(a == null)) ok(false, `đọc số "${t}": app ${a}, máy tính ${pc[i]}`); else if (a == null && pc[i] != null) console.log(`  (app chặn "${t}", máy tính hiểu ${pc[i]})`); });
  ok(true, `đọc số: ${nums.length} cách viết đã so`);
  ok(C.sub('0.1', '0.3') === '-0.2' && C.fmt('1234567.5') === '1.234.567,5' && C.fmt('-0.25') === '−0,25' && C.sum(['0.1', '0.2']) === '0.3', 'cộng trừ, viết số không sai lẻ');

  const br = await chromium.launch(); let mode = 'on', slow = 0;
  async function phone(size, name, b) {
    const cx = await (b || br).newContext({ viewport: size, deviceScaleFactor: 1, hasTouch: true, isMobile: true }), pg = await cx.newPage(), errs = [];
    pg.on('pageerror', e => errs.push(e.message)); pg.on('console', m => m.type() === 'error' && errs.push(m.text()));
    await pg.route('**/*', q => { const f = path.join(www, new URL(q.request().url()).pathname); fs.existsSync(f) && fs.statSync(f).isFile() ? q.fulfill({ path: f }) : q.fulfill({ status: 404 }); });
    await pg.exposeFunction('__http', async (h, p, d, b) => { if (slow) await new Promise(r => setTimeout(r, slow)); return mode === 'off' ? null : post(h, p, d, b, mode === 'lose'); });
    await pg.addInitScript(() => { window.GSK = { load: k => localStorage.getItem(k), save: (k, v) => { if (window.__full) return false; localStorage.setItem(k, v); return true; }, version: () => '1.0.0', http: (i, h, p, d, b) => { __http(h, p, d, b).then(x => gskDone(i, x != null, x)); }, discover: i => setTimeout(() => gskDone(i, false), 10) }; });
    await pg.goto('https://appassets.garmentstock.app/index.html');
    const A = {
      pg, errs, t: () => pg.innerText('body'), tap: t => pg.locator('button:visible', { hasText: t }).first().click(),
      shot: k => pg.screenshot({ path: `${out}/${name}_${k}.png` }), type: async (id, v) => { await pg.locator(`.q[data-id="${id}"]`).first().fill(v); },
      sync: async () => { await pg.evaluate(() => gskWake()); await pg.waitForTimeout(400); }, has: async t => (await pg.innerText('body')).includes(t),
      pair: async q => { await pg.evaluate(async q => { const p = Core.readQr(JSON.stringify(q)); localStorage.setItem('pair', JSON.stringify({ pc: p.pc, dev: p.dev, key: p.key, hosts: p.hosts, port: p.port, inst: Core.id() })); }, q); await pg.reload(); await pg.waitForTimeout(700); },
      wide: async w => { const x = await pg.evaluate(() => [document.documentElement.scrollWidth - innerWidth, [...document.querySelectorAll('button,input,select')].filter(e => e.offsetHeight && e.offsetHeight < 36).length]); ok(x[0] <= 0 && !x[1], `${name}/${w}: không tràn ngang, nút đủ to`); }
    };
    return A;
  }
  const a = await phone({ width: 390, height: 800 }, 'dt');
  await a.shot('00_chua_ghep'); ok(await a.has('Quét mã QR'), 'chưa ghép: hướng dẫn quét mã');
  await a.pair(await r.cmd('pair', 'Điện thoại Kho 1'));
  ok(await a.has('Đã đồng bộ với máy tính') && await a.has('Xưởng may mẫu'), 'ghép xong lấy được danh mục'); await a.shot('01_chinh'); await a.wide('chính');

  // Nhập NPL lúc mất mạng
  mode = 'off'; const vai0 = (await r.cmd('stock', 'VAI_DO')).q;
  await a.tap('Nhập NPL'); await a.pg.selectOption('[data-f="Khách hàng"]', '1');
  await a.type('VAI_DO', '1.234,5'); await a.pg.locator('.card', { hasText: 'VAI_DO' }).getByText('Chứng từ ghi số khác?').click();
  await a.pg.locator('.card', { hasText: 'VAI_DO' }).locator('.q').nth(1).fill('1250'); await a.type('CHI', '0,5');
  ok(await a.has('lệch −15,5'), 'nhập NPL: hiện lệch so với chứng từ'); await a.shot('02_nhap_npl'); await a.wide('nhập NPL');
  await a.pg.locator('input[type=search]').fill('khoa keo'); ok(await a.pg.locator('.card .q').count() === 1, 'tìm không dấu'); await a.pg.locator('input[type=search]').fill('');
  ok(await a.pg.locator('.q[data-id="VAI_DO"]').first().inputValue() === '1.234,5', 'tìm xong số đã gõ vẫn còn');
  await a.pg.waitForTimeout(600); await a.pg.reload(); ok(await a.has('Đang nhập dở: Nhập NPL'), 'tắt app giữa chừng: phiếu dở vẫn còn'); await a.shot('03_nhap_do'); await a.tap('Nhập tiếp');
  await a.type('CHI', 'abc'); await a.pg.click('#save'); ok(await a.has('Số chưa đúng'), 'số sai: chặn lưu'); await a.tap('Quay lại nhập'); await a.type('CHI', '0,5');
  await a.pg.evaluate(() => window.__full = 1); await a.pg.click('#save'); ok(await a.has('Không lưu được'), 'hết bộ nhớ: báo, không mất số'); await a.pg.evaluate(() => { window.__full = 0; gskBack(); });
  await a.pg.click('#save'); await a.sync(); ok(await a.has('1 phiếu chờ gửi') && await a.has('Chờ gửi'), 'mất mạng: phiếu chờ trên điện thoại'); await a.shot('04_cho_gui');
  ok((await r.cmd('docs')).length === 0, 'máy tính chưa có phiếu nào');
  mode = 'lose'; await a.sync(); await a.sync(); ok((await r.cmd('docs')).length === 1 && await a.has('Chờ gửi'), 'mất mạng lúc nhận trả lời: gửi 2 lần, máy tính vẫn 1 phiếu');
  mode = 'on'; await a.sync(); ok(await a.has('Chờ xác nhận') && !await a.has('Chờ gửi'), 'có mạng lại: tự gửi');
  let d = (await r.cmd('docs'))[0]; ok(d.lines.find(l => l.Code === 'VAI_DO').Qty === 1234.5 && d.lines.find(l => l.Code === 'VAI_DO').Compare === 1250, 'số về máy tính đúng');
  ok((await r.cmd('stock', 'VAI_DO')).q === vai0, 'chưa xác nhận: tồn kho không đổi');
  // sửa trên điện thoại khi máy tính chưa xác nhận
  await a.pg.locator('.card.tap', { hasText: 'Nhập NPL' }).last().click(); await a.shot('05_xem_phieu'); await a.tap('Sửa phiếu'); await a.type('CHI', '2'); await a.pg.click('#save'); await a.pg.waitForTimeout(500);
  d = await r.cmd('docs'); ok(d.length === 1 && d[0].lines.find(l => l.Code === 'CHI').Qty === 2, 'sửa trên điện thoại: máy tính nhận bản mới, không thêm phiếu');
  const no = (await r.cmd('ok', d[0].Id)).no; await a.sync(); ok(await a.has('Đã vào kho') && (await r.cmd('stock', 'VAI_DO')).q === vai0 + 1234.5, `xác nhận ${no}: vào tồn kho, điện thoại hiện "Đã vào kho"`);

  // Thực cấp
  await a.tap('Thực cấp'); await a.shot('06_ds_phieu_cap'); await a.tap('PX-0004'); await a.type('CHI', '2,5'); await a.pg.click('#save'); ok(await a.has('Còn 1 mã chưa nhập'), 'thực cấp: thiếu dòng thì chặn'); await a.tap('Quay lại nhập');
  await a.tap('Điền ô trống bằng số phải cấp'); ok(await a.has('thiếu 0,5') && await a.pg.locator('.q[data-id="CHI"]').inputValue() === '2,5', 'điền ô trống không đè số đã gõ'); await a.shot('07_thuc_cap'); await a.wide('thực cấp');
  await a.pg.click('#save'); await a.pg.waitForTimeout(500); d = (await r.cmd('docs'))[0]; ok(d.Kind === 'ISSUE' && d.check !== 'bad', 'phiếu thực cấp về máy tính: ' + d.check + ' ' + d.text);
  const chi0 = (await r.cmd('stock', 'CHI')).q; const e1 = await r.cmd('ok', d.Id); ok((await r.cmd('stock', 'CHI')).q === chi0 - 2.5, 'xác nhận thực cấp trừ đúng tồn ' + JSON.stringify(e1));
  // Thành phẩm vượt
  await a.tap('Nhập thành phẩm'); await a.pg.selectOption('[data-f="Đơn hàng"]', '3'); await a.type('QUAN_TT\u0001110/56', '12'); ok(await a.has('vượt, còn 10') && await a.has('12 chiếc'), 'thành phẩm: báo vượt ngay lúc gõ'); await a.shot('08_thanh_pham'); await a.wide('thành phẩm');
  await a.pg.click('#save'); await a.pg.waitForTimeout(500); d = (await r.cmd('docs'))[0]; ok(d.Kind === 'FG' && d.check === 'over', 'máy tính đòi quản lý duyệt phần vượt'); await r.cmd('no', d.Id, 'Đếm nhầm');
  await a.sync(); ok(await a.has('Không nhận'), 'bị từ chối: điện thoại hiện'); await a.pg.locator('.card.tap', { hasText: 'Không nhận' }).click(); ok(await a.has('Đếm nhầm'), 'thấy lý do'); await a.shot('09_khong_nhan');
  await a.tap('Sửa và gửi lại'); await a.type('QUAN_TT\u0001110/56', '10'); await a.pg.click('#save'); await a.pg.waitForTimeout(500); d = (await r.cmd('docs'))[0]; ok(d.check === 'ok' && !!(await r.cmd('ok', d.Id)).no, 'gửi lại thành phiếu mới, xác nhận được');
  // Kiểm kê
  await a.tap('Kiểm kê'); await a.pg.selectOption('[data-f="Khách hàng"]', '1'); await a.type('NUT', '0'); await a.type('KHOA', '1.000'); ok(await a.has('2 mã NPL'), 'kiểm kê: đếm 0 vẫn là đã đếm'); await a.shot('10_kiem_ke');
  await a.pg.click('#save'); await a.pg.waitForTimeout(500); d = (await r.cmd('docs'))[0]; ok(d.lines.length === 2 && d.lines.some(l => l.Code === 'NUT' && l.Qty === 0), 'mã chưa đếm không gửi'); await r.cmd('fix', d.Id, 0, '5');
  await a.sync(); await a.pg.locator('.card.tap', { hasText: 'Kiểm kê' }).last().click(); ok(await a.has('đã sửa số') && !await a.has('Sửa phiếu'), 'máy tính đã sửa: điện thoại không đè'); await a.pg.evaluate(() => gskBack()); const e2 = await r.cmd('ok', d.Id); const want = Object.fromEntries(d.lines.map((l, i) => [l.Code, i ? l.Qty : 5])); ok((await r.cmd('stock', 'KHOA')).q === want.KHOA && (await r.cmd('stock', 'NUT')).q === want.NUT, 'chốt kiểm kê: tồn = số đếm (dòng sửa trên máy tính lấy số sửa) ' + JSON.stringify([e2, want]));
  // đổi khách khi đã gõ
  await a.tap('Nhập NPL'); await a.pg.selectOption('[data-f="Khách hàng"]', '1'); await a.type('CHI', '9'); await a.pg.selectOption('[data-f="Khách hàng"]', '2'); ok(await a.has('Đổi thì xóa số đã nhập'), 'đổi khách: hỏi trước khi xóa số'); await a.shot('11_hoi_doi_khach'); await a.tap('Giữ nguyên'); ok(await a.pg.locator('.q[data-id="CHI"]').first().inputValue() === '9', 'giữ nguyên số');
  await a.pg.evaluate(() => gskBack()); await a.tap('Bỏ phiếu này');
  // điện thoại thứ hai (máy tính bảng), tên dài / ký tự lạ, ngắt máy
  const t = await phone({ width: 1024, height: 768 }, 'mtb'); await t.pair(await r.cmd('pair', 'Máy tính bảng <b>Kho 2</b>')); await t.shot('01_chinh'); await t.wide('chính');
  await t.tap('Nhập thành phẩm'); await t.pg.selectOption('[data-f="Đơn hàng"]', '1'); await t.shot('02_thanh_pham'); await t.wide('thành phẩm'); await t.pg.evaluate(() => gskBack());
  await t.tap('Nhập NPL'); await t.pg.selectOption('[data-f="Khách hàng"]', '1'); await t.type('NUT', '7'); await t.pg.click('#save'); await t.pg.waitForTimeout(500); ok((await r.cmd('docs')).some(x => x.Device === 'Máy tính bảng <b>Kho 2</b>'), 'hai máy cùng gửi');
  await r.cmd('revoke'); await a.sync(); ok(await a.has('không nhận điện thoại này'), 'bị ngắt: báo rõ, phiếu vẫn còn'); await a.shot('12_bi_ngat');
  await a.tap('Nhập NPL'); await a.pg.selectOption('[data-f="Khách hàng"]', '1'); await a.type('NUT', '3'); await a.pg.click('#save'); const q = await r.cmd('pair', 'Điện thoại Kho 1'); await a.pair(q); ok((await r.cmd('docs')).length === 2 && !await a.has('Chờ gửi'), 'ghép lại: phiếu chờ gửi tiếp, phiếu cũ không gửi lại');
  // máy khác dùng lại mã QR đã dùng
  const z = await phone({ width: 390, height: 800 }, 'la'); await z.pair(q); ok(await z.has('không nhận điện thoại này') && !await z.has('Xưởng may mẫu'), 'mã QR đã dùng: máy thứ hai không vào được');
  const h = await phone({ width: 320, height: 560 }, 'nho'); await h.pair(await r.cmd('pair', 'Máy nhỏ')); await h.wide('chính 320 px'); await h.tap('Nhập NPL'); await h.pg.selectOption('[data-f="Khách hàng"]', '1'); await h.shot('02'); await h.wide('nhập NPL 320 px');
  // Quét mã QR bằng máy ảnh (máy ảnh giả chiếu ảnh mã QR hơi nghiêng, nền phòng)
  const qf = path.join(out, 'qr'); await r.cmd('qr', qf + '.png', JSON.stringify(await r.cmd('pair', 'Máy quét mã')));
  const cv = await h.pg.evaluate(async b => { const i = new Image(); i.src = 'data:image/png;base64,' + b; await i.decode(); const c = document.createElement('canvas'); c.width = 1280; c.height = 720; const g = c.getContext('2d'); g.fillStyle = '#7a746a'; g.fillRect(0, 0, 1280, 720); g.translate(640, 360); g.rotate(.12); g.drawImage(i, -230, -230, 460, 460); return c.toDataURL('image/jpeg', .8).split(',')[1]; }, fs.readFileSync(qf + '.png').toString('base64'));
  fs.writeFileSync(qf + '.mjpeg', Buffer.from(cv, 'base64'));
  const b2 = await chromium.launch({ args: ['--use-fake-ui-for-media-stream', '--use-fake-device-for-media-stream', '--use-file-for-fake-video-capture=' + qf + '.mjpeg'] });
  const s = await phone({ width: 390, height: 800 }, 'quet', b2); await s.tap('Quét mã QR'); await s.pg.waitForFunction(() => document.body.innerText.includes('Đã đồng bộ'), null, { timeout: 15000 }).catch(() => {}); await s.shot('01'); ok(await s.has('Đã đồng bộ với máy tính'), 'quét mã QR bằng máy ảnh: ghép và đồng bộ ngay'); await s.pg.locator('header .ico').click(); ok(await s.has('Máy quét mã'), 'tên điện thoại đúng'); await s.shot('02_ket_noi');
  // ghép lại đúng lúc một lượt đồng bộ còn dở (mạng chậm)
  await r.cmd('qr', qf + '.png', JSON.stringify(await r.cmd('pair', 'Máy ghép lại'))); fs.writeFileSync(qf + '.mjpeg', Buffer.from(await h.pg.evaluate(async b => { const i = new Image(); i.src = 'data:image/png;base64,' + b; await i.decode(); const c = document.createElement('canvas'); c.width = 1280; c.height = 720; const g = c.getContext('2d'); g.fillStyle = '#7a746a'; g.fillRect(0, 0, 1280, 720); g.drawImage(i, 410, 130, 460, 460); return c.toDataURL('image/jpeg', .8).split(',')[1]; }, fs.readFileSync(qf + '.png').toString('base64')), 'base64'));
  slow = 6000; await s.pg.evaluate(() => { gskWake(); }); await s.pg.waitForTimeout(300); slow = 0; await s.tap('Quét mã để ghép lại'); await s.pg.waitForTimeout(9000); ok(!await s.has('Chưa ghép được') && await s.has('Đã đồng bộ'), 'ghép lại lúc đang đồng bộ dở: vẫn ghép được'); await s.pg.locator('header .ico').click().catch(() => {}); ok(await s.has('Máy ghép lại'), 'tên mới đúng');
  ok(!s.errs.length, 'quét mã: không lỗi JavaScript ' + s.errs.join(' | ')); await b2.close();
  for (const x of [a, t, z, h]) ok(!x.errs.length, 'không lỗi JavaScript ' + x.errs.join(' | '));
  await br.close(); r.end(); console.log(bad ? `KHÔNG ĐẠT ${bad}/${n}` : `ĐẠT ${n}/${n}`); process.exit(bad ? 1 : 0);
})().catch(e => { console.error('✗ LỖI', e.message.split('\n').slice(0, 6).join('\n')); process.exit(1); });
