#!/usr/bin/env python3
"""
Nhận form "Đăng ký nhận báo giá" của garmentstock.net.

- Chỉ dùng thư viện chuẩn của Python 3 (không cần pip).
- Nginx chuyển /api/ về đây (127.0.0.1:8088).
- Mỗi đăng ký được ghi thêm vào DATA_DIR/leads.csv (mở bằng Excel) và leads.jsonl.
- Báo ngay qua Telegram và/hoặc email nếu khai báo trong /etc/garmentstock/quote.env (không bắt buộc).
- Chống spam: ô bẫy ẩn, giới hạn 5 lần / giờ / IP, giới hạn kích thước.

Biến môi trường:
  DATA_DIR            thư mục lưu (mặc định /var/lib/garmentstock)
  PORT                cổng (mặc định 8088)
  TELEGRAM_BOT_TOKEN, TELEGRAM_CHAT_ID
  SMTP_HOST, SMTP_PORT (465 = SSL, 587 = STARTTLS), SMTP_USER, SMTP_PASS, MAIL_FROM, MAIL_TO
  STATIC_DIR          (chỉ để chạy thử trên máy: phục vụ luôn website)
"""
import csv
import json
import os
import re
import smtplib
import ssl
import threading
import time
import urllib.parse
import urllib.request
from collections import defaultdict, deque
from datetime import datetime
from email.message import EmailMessage
from http.server import BaseHTTPRequestHandler, SimpleHTTPRequestHandler, ThreadingHTTPServer

DATA_DIR = os.environ.get("DATA_DIR", "/var/lib/garmentstock")
PORT = int(os.environ.get("PORT", "8088"))
STATIC_DIR = os.environ.get("STATIC_DIR")
MAX_BODY = 8192
RATE_MAX, RATE_WINDOW = 5, 3600

FIELDS = [  # (khóa, nhãn, bắt buộc, độ dài tối đa)
    ("name", "Họ tên", True, 100),
    ("company", "Xưởng / công ty", True, 150),
    ("phone", "Điện thoại", True, 30),
    ("email", "Email", False, 120),
    ("workers", "Số công nhân", True, 30),
    ("styles", "Mã hàng mới / tháng", False, 30),
    ("products", "Mặt hàng chính", False, 150),
    ("city", "Tỉnh / thành", False, 80),
    ("note", "Nhu cầu", False, 1500),
]
WORKERS = {"Dưới 30", "30 – 50", "51 – 100", "Trên 100"}
CSV_HEAD = ["Thời gian", "IP"] + [f[1] for f in FIELDS] + ["Dùng thử"]

_lock = threading.Lock()
_hits = defaultdict(deque)


def clean(v, n):
    v = "" if v is None else str(v)
    v = re.sub(r"[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]", "", v).strip()
    return v[:n]


def csv_safe(v):
    # chặn công thức khi mở bằng Excel (=, +, -, @)
    return "'" + v if v[:1] in ("=", "+", "-", "@") else v


def rate_ok(ip):
    now = time.time()
    with _lock:
        q = _hits[ip]
        while q and now - q[0] > RATE_WINDOW:
            q.popleft()
        if len(q) >= RATE_MAX:
            return False
        q.append(now)
        return True


def save(rec):
    os.makedirs(DATA_DIR, exist_ok=True)
    with _lock:
        path = os.path.join(DATA_DIR, "leads.csv")
        new = not os.path.exists(path)
        with open(path, "a", newline="", encoding="utf-8-sig" if new else "utf-8") as f:
            w = csv.writer(f)
            if new:
                w.writerow(CSV_HEAD)
            w.writerow([rec["time"], rec["ip"]] + [csv_safe(rec[k]) for k, *_ in FIELDS] + ["Có" if rec["trial"] else "Không"])
        with open(os.path.join(DATA_DIR, "leads.jsonl"), "a", encoding="utf-8") as f:
            f.write(json.dumps(rec, ensure_ascii=False) + "\n")


def summary(rec):
    lines = [f"Đăng ký nhận báo giá – {rec['time']}"]
    lines += [f"{label}: {rec[k]}" for k, label, *_ in FIELDS if rec[k]]
    lines.append("Dùng thử 1 mã hàng: " + ("Có" if rec["trial"] else "Không"))
    return "\n".join(lines)


def notify(rec):
    text = summary(rec)
    tok, chat = os.environ.get("TELEGRAM_BOT_TOKEN"), os.environ.get("TELEGRAM_CHAT_ID")
    if tok and chat:
        try:
            data = urllib.parse.urlencode({"chat_id": chat, "text": text}).encode()
            urllib.request.urlopen(f"https://api.telegram.org/bot{tok}/sendMessage", data=data, timeout=10).read()
        except Exception as e:  # noqa: BLE001
            print("Telegram lỗi:", e, flush=True)
    host, to = os.environ.get("SMTP_HOST"), os.environ.get("MAIL_TO")
    if host and to:
        try:
            m = EmailMessage()
            m["Subject"] = f"[garmentstock.net] Báo giá: {rec['company']} ({rec['workers']})"
            m["From"] = os.environ.get("MAIL_FROM", os.environ.get("SMTP_USER", to))
            m["To"] = to
            if rec["email"]:
                m["Reply-To"] = rec["email"]
            m.set_content(text)
            port = int(os.environ.get("SMTP_PORT", "587"))
            ctx = ssl.create_default_context()
            s = smtplib.SMTP_SSL(host, port, context=ctx, timeout=15) if port == 465 else smtplib.SMTP(host, port, timeout=15)
            with s:
                if port != 465:
                    s.starttls(context=ctx)
                if os.environ.get("SMTP_USER"):
                    s.login(os.environ["SMTP_USER"], os.environ.get("SMTP_PASS", ""))
                s.send_message(m)
        except Exception as e:  # noqa: BLE001
            print("Email lỗi:", e, flush=True)


Base = SimpleHTTPRequestHandler if STATIC_DIR else BaseHTTPRequestHandler


class Handler(Base):
    server_version = "garmentstock-quote"

    def __init__(self, *a, **kw):
        if STATIC_DIR:
            kw["directory"] = STATIC_DIR
        super().__init__(*a, **kw)

    def log_message(self, fmt, *args):
        print("%s %s" % (self.client_ip(), fmt % args), flush=True)

    def client_ip(self):
        return self.headers.get("X-Real-IP") or self.client_address[0]

    def reply(self, code, obj):
        body = json.dumps(obj, ensure_ascii=False).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path == "/api/health":
            return self.reply(200, {"ok": True})
        if STATIC_DIR:
            return super().do_GET()
        self.reply(404, {"ok": False, "error": "Không tìm thấy"})

    def do_POST(self):
        if self.path != "/api/quote":
            return self.reply(404, {"ok": False, "error": "Không tìm thấy"})
        try:
            n = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            n = 0
        if n <= 0 or n > MAX_BODY:
            return self.reply(413, {"ok": False, "error": "Dữ liệu quá lớn"})
        raw = self.rfile.read(n).decode("utf-8", "replace")
        ctype = self.headers.get("Content-Type", "")
        try:
            if "application/json" in ctype:
                data = json.loads(raw)
            else:
                data = {k: v[0] for k, v in urllib.parse.parse_qs(raw).items()}
            if not isinstance(data, dict):
                raise ValueError
        except ValueError:
            return self.reply(400, {"ok": False, "error": "Dữ liệu không hợp lệ"})

        if clean(data.get("website"), 200):        # ô bẫy: người thật không thấy ô này
            return self.reply(200, {"ok": True})
        ip = self.client_ip()
        if not rate_ok(ip):
            return self.reply(429, {"ok": False, "error": "Gửi quá nhiều lần, vui lòng thử lại sau"})

        rec = {"time": datetime.now().strftime("%Y-%m-%d %H:%M:%S"), "ip": ip}
        for k, label, required, maxlen in FIELDS:
            rec[k] = clean(data.get(k), maxlen)
            if required and not rec[k]:
                return self.reply(400, {"ok": False, "error": f"Thiếu {label.lower()}"})
        if len(re.sub(r"\D", "", rec["phone"])) < 8:
            return self.reply(400, {"ok": False, "error": "Số điện thoại chưa đúng"})
        if rec["email"] and not re.fullmatch(r"[^@\s]+@[^@\s]+\.[^@\s]+", rec["email"]):
            return self.reply(400, {"ok": False, "error": "Email chưa đúng"})
        if rec["workers"] not in WORKERS:
            return self.reply(400, {"ok": False, "error": "Số công nhân chưa đúng"})
        rec["trial"] = data.get("trial") in (True, "true", "on", "1", 1)

        try:
            save(rec)
        except OSError as e:
            print("Lưu lỗi:", e, flush=True)
            return self.reply(500, {"ok": False, "error": "Máy chủ chưa lưu được"})
        threading.Thread(target=notify, args=(rec,), daemon=True).start()
        self.reply(200, {"ok": True})


if __name__ == "__main__":
    print(f"garmentstock quote server: 127.0.0.1:{PORT}, lưu tại {DATA_DIR}", flush=True)
    ThreadingHTTPServer(("127.0.0.1", PORT), Handler).serve_forever()
