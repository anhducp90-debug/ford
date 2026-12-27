#!/usr/bin/env bash
# CỔNG PHÁT HÀNH – chạy trước MỖI lần đóng gói bộ cài. Một bước không đạt = không đóng gói.
#
#   tools/kiem_tra_phat_hanh.sh [thư_mục_kết_quả]
#
# Các bước (mã thoát khác 0 nếu có bước nào không đạt):
#   1. Build ứng dụng 3 bản (Khách hàng, Quản trị, Lite) và mọi công cụ kiểm thử
#   2. Test Core + Data (nghiệp vụ, số liệu)
#   3. UiSmoke ở 2 cỡ màn hình: kịch bản đầy đủ + "đi dạo" mọi màn / thẻ / danh sách chọn / khung thu gọn của cả 3 bản,
#      lưới an toàn (lỗi bất ngờ không làm tắt phần mềm, màn lỗi mở lại được), nhật ký lỗi phải trống
#   4. UiTrial: dùng thử như người dùng thật từ máy trống, nhật ký lỗi phải trống
#   5. AuditRun: đối chiếu số liệu tính tay
#   6. Nâng cấp dữ liệu cũ: mở dữ liệu do 20 mức cấu trúc đã phát hành tạo ra (tests/fixtures/nang_cap) bằng bản mới –
#      (nhóm 5 kèm bước app điện thoại: giao diện mobile/www nối với máy chủ nhận phiếu thật – mất mạng, gửi trùng, ngắt máy, quét mã)
#      bản Quản trị và bản Khách hàng (mã hóa theo máy): nâng cấp đủ, không mất dòng, toàn vẹn, sao lưu trước, đi dạo mọi màn
set -u
cd "$(dirname "$0")/.."
export PATH=/opt/dotnet:$PATH DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
OUT="${1:-$(mktemp -d -t kiem_tra_phat_hanh_XXXX)}"
mkdir -p "$OUT"
FAIL=0
RESULT=()
EXPECTED=18   # số bước phải chạy; thiếu bước nào (script hỏng, bị ngắt) cũng là KHÔNG ĐẠT

step() {   # step "tên" lệnh… – ghi nhật ký vào $OUT/<số>.log
  local name="$1"; shift
  local n=$(( ${#RESULT[@]} + 1 )); local log="$OUT/$(printf %02d "$n")_$(echo "$name" | tr ' /' '__').log"
  printf '%-58s' "[$n] $name"
  if "$@" >"$log" 2>&1; then echo "ĐẠT"; RESULT+=("ĐẠT       $name")
  else echo "KHÔNG ĐẠT (xem $log)"; RESULT+=("KHÔNG ĐẠT $name  →  $log"); FAIL=1; fi
}

build() { dotnet build "$@"; }   # mã thoát khác 0 khi có lỗi biên dịch

ui_smoke() {   # chạy lại đúng một lần nếu Skia headless văng (mã 139 – lỗi môi trường chạy không màn hình, không phải lỗi ứng dụng)
  local size="$1" dir="$OUT/smoke_$1"
  for attempt in 1 2; do
    rm -rf "$dir"
    QLNPL_SMOKE_SIZE="$size" timeout 3000 dotnet run -c Release --no-build --project tools/UiSmoke -- "$dir"; local rc=$?
    [ $rc -eq 139 ] && [ $attempt -eq 1 ] && { echo "(Skia headless văng, chạy lại)"; continue; }
    return $rc
  done
}

echo "Kết quả lưu ở: $OUT"
step "Build bản Khách hàng"            build src/QuanLyNPL.App -c Release
step "Build bản Quản trị"              build src/QuanLyNPL.App -c Release -p:Edition=Admin -o "$OUT/b_admin"
step "Build bản Lite"                  build src/QuanLyNPL.App -c Release -p:Edition=Lite -o "$OUT/b_lite"
for t in UiSmoke UiTrial AuditRun BomScreenCheck ImportCheck IssueDemo Perf PhoneRig; do
  step "Build công cụ $t"              build tools/$t -c Release
done
step "Test Core + Data"                dotnet test
# Các bước dưới không phụ thuộc nhau (mỗi bước dữ liệu tạm riêng): chạy song song theo nhóm; kết quả vẫn ghi đủ từng bước.
bg() {   # bg "tên" lệnh… – chạy nền; wait_bg ghi kết quả theo thứ tự. Bước không có mã thoát = KHÔNG ĐẠT
  local name="$1"; shift
  local n=$(( ${#RESULT[@]} + ${#BG[@]} + 1 )); local log="$OUT/$(printf %02d "$n")_$(echo "$name" | tr ' /' '__').log"
  BG+=("$n|$name|$log"); rm -f "$log.rc"
  ( "$@" >"$log" 2>&1; echo $? >"$log.rc" ) &
}
wait_bg() {
  wait
  local x n name log
  for x in "${BG[@]}"; do IFS='|' read -r n name log <<<"$x"
    printf '%-58s' "[$n] $name"
    if [ "$(cat "$log.rc" 2>/dev/null)" = "0" ]; then echo "ĐẠT"; RESULT+=("ĐẠT       $name")
    else echo "KHÔNG ĐẠT (xem $log)"; RESULT+=("KHÔNG ĐẠT $name  →  $log"); FAIL=1; fi
  done; BG=()
}
nang_cap() {   # chia tệp mẫu làm 4 phần chạy song song; mọi phần phải đạt và tổng số tệp đã kiểm phải đủ
  local d="$OUT/nang_cap" i=0 f k rc=0 pids=() total seen
  rm -rf "$d"; mkdir -p "$d"/{0,1,2,3}
  for f in $(ls tests/fixtures/nang_cap/*.db.gz | sort); do cp "$f" "$d/$(( i % 4 ))/"; i=$((i+1)); done
  total=$i
  for k in 0 1 2 3; do
    QLNPL_UPGRADE_DIR="$d/$k" QLNPL_SMOKE_SIZE=1366x768 timeout 3500 dotnet run -c Release --no-build --project tools/UiSmoke -- "$d/kq$k" >"$d/$k.log" 2>&1 & pids+=($!)
  done
  for k in "${pids[@]}"; do wait "$k" || rc=1; done
  cat "$d"/?.log
  seen=$(cat "$d"/?.log | grep -c "^đúng: nâng cấp .*toàn vẹn ok")
  echo "Đã kiểm $seen / $(( total * 2 )) lượt (tệp × 2 bản)"
  [ "$total" -gt 0 ] && [ "$seen" -eq $(( total * 2 )) ] || rc=1
  return $rc
}
BG=()
bg "UiSmoke 1366×768 (+ đi dạo 3 bản)" ui_smoke 1366x768
bg "UiSmoke 1440×900"                ui_smoke 1440x900
bg "UiTrial (dùng thử từ máy trống)" dotnet run -c Release --no-build --project tools/UiTrial -- "$OUT/trial"
bg "AuditRun (đối chiếu số liệu)"    timeout 900 dotnet run -c Release --no-build --project tools/AuditRun
bg "App điện thoại (giao diện + đồng bộ)" env RIG=Release timeout 300 node tools/PhoneRig/thu_app.js "$OUT/dien_thoai"
wait_bg
bg "Nâng cấp dữ liệu cũ (20 mức cấu trúc)" nang_cap
wait_bg

echo
echo "================ TỔNG KẾT ================"
printf '%s\n' "${RESULT[@]}"
PASSED=$(printf '%s\n' "${RESULT[@]}" | grep -c '^ĐẠT ')
if [ "${#RESULT[@]}" -ne "$EXPECTED" ] || [ "$PASSED" -ne "$EXPECTED" ]; then
  echo "Chỉ $PASSED / $EXPECTED bước đạt."; FAIL=1
fi
if [ $FAIL -eq 0 ]; then echo ">>> ĐẠT TẤT CẢ – được phép đóng gói bộ cài."; else echo ">>> CÓ BƯỚC KHÔNG ĐẠT – KHÔNG đóng gói. Sửa lỗi rồi chạy lại toàn bộ."; fi
exit $FAIL
