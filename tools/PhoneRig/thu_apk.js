// Thử APK trên máy ảo Android đang chạy: node tools/PhoneRig/thu_apk.js <adb> <thư mục ảnh>   (APK dựng bằng DEBUG=1 mobile/android/build.sh)
const { spawn, execFileSync } = require('child_process'), path = require('path'), fs = require('fs');
const [adb, out] = process.argv.slice(2), root = path.join(__dirname, '../..'), pkg = 'app.garmentstock.kho'; fs.mkdirSync(out, { recursive: true });
const run = a => execFileSync(adb, a, { timeout: 90000, maxBuffer: 5e7 }), sh = (...a) => { try { return run(a); } catch (e) { if (e.code !== 'ETIMEDOUT') throw e; return run(a); } },   // máy ảo không có KVM rất chậm: thử lại một lần
  nap = ms => new Promise(r => setTimeout(r, ms)); let bad = 0; const ok = (c, t) => { if (!c) bad++; console.log((c ? '✓ ' : '✗ ') + t); };
const p = spawn('dotnet', [path.join(__dirname, 'bin/Debug/net8.0/PhoneRig.dll'), path.join(root, 'tests/fixtures/nang_cap/2.24.0_m30.db.gz')], { stdio: ['pipe', 'pipe', 'inherit'] });
const q = []; let buf = ''; const ready = new Promise(r => q.push(r)); p.stdout.on('data', d => { buf += d; let i; while ((i = buf.indexOf('\n')) >= 0) { q.shift()(JSON.parse(buf.slice(0, i))); buf = buf.slice(i + 1); } });
const cmd = (...a) => new Promise(r => { q.push(r); p.stdin.write(a.join('\t') + '\n'); });
let ws, id = 0; const wait = {};
async function attach() {
  for (let i = 0; i < 40; i++) {
    try {
      const pid = sh('shell', 'pidof ' + pkg).toString().trim(); sh('forward', 'tcp:9333', 'localabstract:webview_devtools_remote_' + pid);
      const l = await (await fetch('http://127.0.0.1:9333/json', { signal: AbortSignal.timeout(8000) })).json(), t = l.find(x => x.type === 'page'); if (!t) throw 0;
      ws = new WebSocket(t.webSocketDebuggerUrl); await new Promise((r, e) => { ws.onopen = r; ws.onerror = e; });
      ws.onmessage = m => { const x = JSON.parse(m.data); if (wait[x.id]) { wait[x.id](x.result); delete wait[x.id]; } }; if (await js('!!document.querySelector("header")')) return;
    } catch (e) { } await nap(1500);
  } throw new Error('không nối được WebView');
}
const js = e => new Promise((r, x) => { const i = ++id; wait[i] = v => r(v.result.value); ws.send(JSON.stringify({ id: i, method: 'Runtime.evaluate', params: { expression: e, awaitPromise: true, returnByValue: true } })); setTimeout(() => x(new Error('chậm: ' + e.slice(0, 60))), 30000); });
const until = async (t, s = 40) => { for (let i = 0; i < s; i++) { if (await js(`document.body.innerText.includes(${JSON.stringify(t)})`)) return true; await nap(1000); } console.log('   đang thấy: ' + (await js('document.body.innerText')).slice(0, 300).replace(/\n/g, ' | ')); return false; };
const tap = t => js(`[...document.querySelectorAll('button')].find(b=>b.innerText.includes(${JSON.stringify(t)})).click()`);
const type = (k, v) => js(`(()=>{const e=document.querySelector('.q[data-id="${k}"]');e.value='${v}';e.dispatchEvent(new Event('input'))})()`);
const shot = n => fs.writeFileSync(path.join(out, n + '.png'), sh('exec-out', 'screencap', '-p'));
const start = async () => { sh('shell', `am start -n ${pkg}/.MainActivity`); await attach(); };
(async () => {
  const port = (await ready).ready; sh('shell', 'logcat -c'); sh('shell', 'pm clear ' + pkg); await start();
  ok(await until('Quét mã QR'), 'APK mở được, hiện màn ghép (WebView ' + (await js('navigator.userAgent')).match(/Chrome\/\d+/) + ')'); shot('1_mo_app');
  await tap('Quét mã QR'); let box = null;   // lần đầu Android hỏi quyền máy ảnh: bấm nút cho phép như người dùng
  for (let i = 0; i < 12 && !box; i++) { await nap(2000); box = /permission_allow[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"/.exec(sh('shell', 'uiautomator dump /sdcard/u.xml >/dev/null 2>&1; cat /sdcard/u.xml').toString()); }
  ok(!!box, 'Android hỏi quyền dùng máy ảnh'); if (box) sh('shell', `input tap ${(+box[1] + +box[3]) >> 1} ${(+box[2] + +box[4]) >> 1}`); let v = 0; for (let i = 0; i < 20 && !v; i++) { await nap(1000); v = await js('(document.querySelector("video")||{}).videoWidth||0'); } ok(v > 0, 'máy ảnh mở được trong app (' + v + ' px)'); await js('gskBack()'); await nap(4000);
  const pr = await cmd('pair', 'Điện thoại máy ảo', '10.0.2.2'); const s = { pc: pr.pc, dev: pr.d, key: pr.k, hosts: pr.h, port: pr.p };
  await js(`GSK.save('pair',JSON.stringify(Object.assign(${JSON.stringify(s)},{inst:Core.id()})))`); sh('shell', 'am force-stop ' + pkg); await start();
  ok(await until('Đã đồng bộ'), 'APK gọi được máy tính qua mạng, lấy danh mục'); shot('3_chinh');
  await cmd('down'); await tap('Nhập NPL'); await js(`(()=>{const s=document.querySelector('select');s.value='1';s.dispatchEvent(new Event('change'))})()`); await type('NUT', '1.500'); await tap('Lưu phiếu chờ');
  await tap('phiếu'); ok(await until('1 phiếu chờ gửi') && await until('Chưa cùng mạng'), 'máy tính tắt: phiếu nằm chờ'); shot('4_cho_gui');
  sh('shell', 'am force-stop ' + pkg); await start(); ok(await until('1 phiếu chờ gửi') , 'tắt hẳn app rồi mở lại: phiếu còn nguyên');
  await cmd('up'); ok(await until('Chờ xác nhận', 50), 'máy tính mở lại: app tự gửi (không bấm gì)');
  const d = await cmd('docs'); ok(d.length === 1 && d[0].lines[0].Qty === 1500, 'số về máy tính đúng 1.500'); const a = (await cmd('stock', 'NUT')).q; await cmd('ok', d[0].Id); ok((await cmd('stock', 'NUT')).q === a + 1500, 'xác nhận: vào tồn'); ok(await until('Đã vào kho', 50), 'app tự hiện "Đã vào kho"'); shot('5_da_vao_kho');
  sh('shell', 'input keyevent 4'); await nap(2500); ok(!/mResumed=true/.test(sh('shell', `dumpsys activity ${pkg}/.MainActivity`).toString()), 'nút Back ở màn chính: thoát ra ngoài');
  const err = sh('shell', 'logcat -d').toString().split('\n').filter(l => /FATAL EXCEPTION|chromium.*Uncaught/.test(l)); ok(!err.length, 'không lỗi trong nhật ký Android ' + err.slice(0, 2));
  p.stdin.write('quit\n'); console.log(bad ? 'KHÔNG ĐẠT ' + bad : 'ĐẠT'); process.exit(bad ? 1 : 0);
})().catch(e => { console.error('✗ LỖI', e.message); try { shot('loi'); } catch { } p.kill(); process.exit(1); });
