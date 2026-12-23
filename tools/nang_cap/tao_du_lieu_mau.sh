#!/usr/bin/env bash
# Tạo tệp dữ liệu mẫu của MỘT bản đã phát hành để kiểm tra nâng cấp (bản mới mở dữ liệu cũ).
#
#   tools/nang_cap/tao_du_lieu_mau.sh <commit> <phiên_bản>     vd. tools/nang_cap/tao_du_lieu_mau.sh ba0e4d8 2.21.1
#
# Cách làm: lấy mã nguồn đúng bản đó (git worktree), chạy UiSmoke CỦA CHÍNH BẢN ĐÓ (kịch bản đủ khách hàng, NPL, BOM,
# đơn, nhập, cấp phát, trả, cân đối, quyết toán, thành phẩm… tùy bản), lấy tệp dữ liệu nó tạo ra (bản Quản trị, không mã hóa),
# gộp WAL, nén → tests/fixtures/nang_cap/<phiên_bản>_m<số migration>.db.gz. Dữ liệu là dữ liệu thử, không có dữ liệu khách thật.
# Khi phát hành bản có thêm migration: chạy script này cho bản đó, rồi commit tệp mới.
set -euo pipefail
h="$1"; v="$2"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WORK="${NANG_CAP_WORK:-$(mktemp -d -t nang_cap_XXXX)}"; W="$WORK/$v"
export PATH=/opt/dotnet:$PATH DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
rm -rf "$W"; git -C "$ROOT" worktree add -q --detach "$W" "$h"
mkdir -p "$W/_tmp"
( cd "$W" && TMPDIR="$W/_tmp" QLNPL_SMOKE_SIZE=1366x768 timeout 3000 dotnet run -c Release --project tools/UiSmoke -- "$W/_shots" > "$W/_smoke.log" 2>&1 ) || echo "($v: UiSmoke của bản cũ kết thúc với mã lỗi – vẫn lấy dữ liệu đã tạo)"
python3 -I - "$W/_tmp" "$ROOT/tests/fixtures/nang_cap" "$v" <<'PY'
import sqlite3, sys, os, glob, shutil, gzip, tempfile
src, dst, ver = sys.argv[1:4]
best = None
for f in glob.glob(os.path.join(src, "**", "data.db"), recursive=True):
    with open(f, "rb") as fh:
        if fh.read(16) != b"SQLite format 3\x00": continue   # bỏ tệp mã hóa (bản Lite / Khách hàng)
    try:
        c = sqlite3.connect(f); n = c.execute("SELECT COUNT(*) FROM stock_doc").fetchone()[0]; c.close()
    except Exception: continue
    if best is None or n > best[1]: best = (f, n)
if best is None: sys.exit(f"{ver}: không thấy tệp dữ liệu")
f = best[0]
c = sqlite3.connect(f); c.execute("PRAGMA wal_checkpoint(TRUNCATE)")
uv = c.execute("PRAGMA user_version").fetchone()[0]
tmp = tempfile.mktemp(suffix=".db"); c.execute(f"VACUUM INTO '{tmp}'"); c.close()
c = sqlite3.connect(tmp); c.execute(f"PRAGMA user_version={uv}"); c.commit(); c.close()
out = os.path.join(dst, f"{ver}_m{uv}.db.gz")
with open(tmp, "rb") as i, gzip.open(out, "wb", 9) as o: shutil.copyfileobj(i, o)
os.remove(tmp)
print(f"{ver}: {out} (migration {uv}, {best[1]} phiếu kho, {os.path.getsize(out)//1024} KB)")
PY
git -C "$ROOT" worktree remove --force "$W"
