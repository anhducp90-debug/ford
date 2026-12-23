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
#      bản Quản trị và bản Khách hàng (mã hóa theo máy): nâng cấp đủ, không mất dòng, toàn vẹn, sao lưu trước, đi dạo mọi màn
set -u
cd "$(dirname "$0")/.."
export PATH=/opt/dotnet:$PATH DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
OUT="${1:-$(mktemp -d -t kiem_tra_phat_hanh_XXXX)}"
mkdir -p "$OUT"
FAIL=0
RESULT=()
EXPECTED=16   # số bước phải chạy; thiếu bước nào (script hỏng, bị ngắt) cũng là KHÔNG ĐẠT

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
for t in UiSmoke UiTrial AuditRun BomScreenCheck ImportCheck IssueDemo Perf; do
  step "Build công cụ $t"              build tools/$t -c Release
done
step "Test Core + Data"                dotnet test
step "UiSmoke 1366×768 (+ đi dạo 3 bản)" ui_smoke 1366x768
step "UiSmoke 1440×900"                ui_smoke 1440x900
step "UiTrial (dùng thử từ máy trống)" dotnet run -c Release --no-build --project tools/UiTrial -- "$OUT/trial"
step "AuditRun (đối chiếu số liệu)"    timeout 900 dotnet run -c Release --no-build --project tools/AuditRun
step "Nâng cấp dữ liệu cũ (20 mức cấu trúc)" env QLNPL_UPGRADE_DIR="$PWD/tests/fixtures/nang_cap" QLNPL_SMOKE_SIZE=1366x768 \
                                       timeout 3500 dotnet run -c Release --no-build --project tools/UiSmoke -- "$OUT/nang_cap"

echo
echo "================ TỔNG KẾT ================"
printf '%s\n' "${RESULT[@]}"
PASSED=$(printf '%s\n' "${RESULT[@]}" | grep -c '^ĐẠT ')
if [ "${#RESULT[@]}" -ne "$EXPECTED" ] || [ "$PASSED" -ne "$EXPECTED" ]; then
  echo "Chỉ $PASSED / $EXPECTED bước đạt."; FAIL=1
fi
if [ $FAIL -eq 0 ]; then echo ">>> ĐẠT TẤT CẢ – được phép đóng gói bộ cài."; else echo ">>> CÓ BƯỚC KHÔNG ĐẠT – KHÔNG đóng gói. Sửa lỗi rồi chạy lại toàn bộ."; fi
exit $FAIL
