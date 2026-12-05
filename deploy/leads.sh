#!/usr/bin/env bash
# Xem các đăng ký nhận báo giá mới nhất (mặc định 20). Tệp đầy đủ: /var/lib/garmentstock/leads.csv (mở bằng Excel).
n=${1:-20}
f=${LEADS_FILE:-/var/lib/garmentstock/leads.jsonl}
[ -f "$f" ] || { echo "Chưa có đăng ký nào."; exit 0; }
tail -n "$n" "$f" | python3 -c '
import sys, json
for line in sys.stdin:
    r = json.loads(line)
    trial = "có" if r.get("trial") else "không"
    styles = r.get("styles") or "-"
    print(" | ".join([r["time"], r["company"], r["name"], r["phone"], r["workers"] + " CN", "mã/tháng: " + styles, "dùng thử: " + trial]))
    if r.get("note"):
        print("    " + r["note"].replace("\n", " "))
'
