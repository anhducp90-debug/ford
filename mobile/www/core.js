/* Phần lõi không phụ thuộc màn hình: đọc số kiểu Việt Nam, mã hóa, ghép kết quả đồng bộ. Dùng chung Android / iOS, chạy được bằng Node để kiểm thử. */
(function (root) {
  'use strict';
  const C = {};

  /** Đọc số cùng quy ước với phần mềm máy tính (Num.TryDec): 1.234,5 · 1,5 · 1.000 = một nghìn · 1.5 = một phẩy năm. Trả về chuỗi chuẩn "1234.5" hoặc null. */
  C.parse = function (text) {
    let t = String(text == null ? '' : text).replace(/[\s\u00a0]/g, '');
    if (!t) return null;
    const grouped = (s, sep) => new RegExp('^[1-9]\\d{0,2}(\\' + sep + '\\d{3})+$').test(s) || /^\d{1,3}$/.test(s);
    const c = t.lastIndexOf(','), d = t.lastIndexOf('.');
    if (c >= 0 && d >= 0) {
      const dec = c > d ? ',' : '.', grp = c > d ? '.' : ',', at = Math.max(c, d);
      if (t.indexOf(dec) !== at || !grouped(t.slice(0, at), grp)) return null;
      t = t.slice(0, at).split(grp).join('') + '.' + t.slice(at + 1);
    } else if (c >= 0) t = t.split(',').join('.');
    else if (/^[1-9]\d{0,2}(\.\d{3})+$/.test(t)) t = t.split('.').join('');
    if (!/^(\d+(\.\d*)?|\.\d+)$/.test(t) || t.length > 18) return null;
    let [i, f] = t.split('.');
    i = (i || '0').replace(/^0+(?=\d)/, ''); f = (f || '').replace(/0+$/, '');
    if (f.length > 4) return null;                       // máy tính hiển thị tối đa 4 số lẻ
    return f ? i + '.' + f : i;
  };
  /** "1234.5" → "1.234,5" */
  C.fmt = function (s) {
    if (s == null || s === '') return '';
    const neg = String(s)[0] === '-', [i, f] = String(s).replace('-', '').split('.');
    return (neg ? '−' : '') + i.replace(/\B(?=(\d{3})+$)/g, '.') + (f ? ',' + f : '');
  };
  const big = s => { const [i, f] = String(s).replace('-', '').split('.'); const v = BigInt(i + (f || '').padEnd(4, '0').slice(0, 4)); return String(s)[0] === '-' ? -v : v; };
  const unbig = v => { const n = v < 0n, s = (n ? -v : v).toString().padStart(5, '0'); const f = s.slice(-4).replace(/0+$/, ''); return (n ? '-' : '') + s.slice(0, -4) + (f ? '.' + f : ''); };
  C.sub = (a, b) => unbig(big(a) - big(b));
  C.sum = xs => unbig(xs.reduce((s, x) => s + big(x), 0n));
  C.cmp = (a, b) => { const x = big(a) - big(b); return x < 0n ? -1 : x > 0n ? 1 : 0; };

  /** Tìm không dấu, không phân biệt hoa thường. */
  C.plain = s => String(s).normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase();
  C.match = (q, ...xs) => { const hay = C.plain(xs.join(' ')); return C.plain(q).split(/\s+/).every(w => hay.includes(w)); };

  const enc = new TextEncoder(), dec = new TextDecoder();
  C.b64 = b => { let s = ''; for (let i = 0; i < b.length; i += 8192) s += String.fromCharCode.apply(null, b.subarray(i, i + 8192)); return btoa(s); };
  C.unb64 = s => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
  C.id = () => Array.from(crypto.getRandomValues(new Uint8Array(16)), b => b.toString(16).padStart(2, '0')).join('');
  const key = k => crypto.subtle.importKey('raw', C.unb64(k), 'AES-GCM', false, ['encrypt', 'decrypt']);
  C.seal = async function (k, text, aad) {
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const ct = new Uint8Array(await crypto.subtle.encrypt({ name: 'AES-GCM', iv, additionalData: enc.encode(aad) }, await key(k), enc.encode(text)));
    const r = new Uint8Array(12 + ct.length); r.set(iv); r.set(ct, 12); return C.b64(r);
  };
  C.open = async function (k, b64, aad) {
    const d = C.unb64(b64);
    return dec.decode(await crypto.subtle.decrypt({ name: 'AES-GCM', iv: d.slice(0, 12), additionalData: enc.encode(aad) }, await key(k), d.slice(12)));
  };

  /** Mã QR trên máy tính. null = không phải mã của GarmentStock. */
  C.readQr = function (text) {
    try {
      const q = JSON.parse(text);
      if (q.g !== 'gsk1' || !/^[0-9a-f]{16}$/.test(q.pc) || !/^[0-9a-f]{16}$/.test(q.d) || C.unb64(q.k).length !== 32 || !Array.isArray(q.h) || !(q.p > 0 && q.p < 65536)) return null;
      return { pc: q.pc, dev: q.d, key: q.k, hosts: q.h.filter(h => /^[0-9.]{7,15}$/.test(h)), port: q.p };
    } catch (e) { return null; }
  };

  /** Ghép trả lời của máy tính vào danh sách phiếu. sent = {uid: rev đã gửi trong lượt này}. */
  C.merge = function (docs, st, sent) {
    for (const d of docs) {
      const s = st[d.uid]; if (!s) continue;
      if (s.s === 'ERR') { if (sent[d.uid] === d.rev) { d.st = 'ERR'; d.why = s.why; } }
      else if (s.s === 'NONE') { if (d.st !== 'ERR') d.st = 'NEW'; }          // máy tính không có phiếu này: gửi lại
      else if (s.s === 'WAIT') {
        d.edited = !!s.ed;
        if (s.rev >= d.rev || s.ed) { d.st = 'SENT'; d.why = null; }          // rev nhỏ hơn: vừa sửa thêm trên điện thoại, lượt sau gửi tiếp
      } else { d.st = s.s; d.no = s.no; d.why = s.why; d.late = s.rev < d.rev; }
    }
    return docs;
  };
  /** Giữ mọi phiếu chưa xong; phiếu đã xong giữ 30 ngày, tối đa 200. */
  C.prune = function (docs, now) {
    let n = 0;
    return docs.filter(d => (d.st !== 'DONE' && d.st !== 'REJ') || (now - d.at < 30 * 864e5 && ++n <= 200));
  };

  root.Core = C;
  if (typeof module !== 'undefined') module.exports = C;
})(typeof window !== 'undefined' ? window : globalThis);
