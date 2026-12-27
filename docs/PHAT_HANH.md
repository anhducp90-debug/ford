# Phát hành bản mới – quy trình chống lỗi đến tay khách

Mục tiêu: khách **không** phải đi vòng "dùng → thấy lỗi → báo → chờ sửa → cài bản mới".
Ba lớp, lớp sau đỡ lớp trước:

## Lớp 1 – Chặn lỗi trước khi phát hành (bắt buộc)
Chạy **`tools/kiem_tra_phat_hanh.sh`** trước MỖI lần đóng gói. Các bước không phụ thuộc nhau chạy song song (bước nâng cấp chia 4 phần, đếm đủ số tệp). Một bước không đạt = **không đóng gói**.
Script tự kiểm: đủ 18 bước đã chạy và đều đạt (thiếu bước, script hỏng hay bị ngắt cũng là KHÔNG ĐẠT).

| Bước | Bắt được gì |
|---|---|
| Build 3 bản (Khách hàng, Quản trị, Lite) + 7 công cụ | lỗi biên dịch ở bản ít dùng |
| Test Core + Data (356 test) | sai nghiệp vụ, sai số liệu |
| UiSmoke 1366×768 và 1440×900 | kịch bản đầy đủ mọi chức năng; tràn khung; lệch hàng |
| ↳ **Đi dạo** cả 3 bản (~1.050 thao tác) | mở mọi màn, mọi thẻ con; bấm mọi nút chuyển kiểu xem; mở/đóng mọi khung thu gọn; chọn mục đầu/giữa/cuối của mọi danh sách chọn; chọn mọi nút chọn một; dựng lại màn – lỗi ở chỗ chưa có kịch bản riêng |
| ↳ Chuyển thẻ con đi tới – đi lùi – dựng lại | lỗi "already has a visual parent" (12/2026) |
| ↳ **Nhật ký lỗi phải trống** | mọi lỗi bất ngờ phần mềm tự ghi, kể cả lỗi không hiện ra màn hình |
| ↳ Lưới an toàn | nút lỗi không làm tắt phần mềm; màn lỗi có nút Mở lại màn hình và mở lại được |
| UiTrial | dùng thử như người thật từ máy trống; nhật ký lỗi phải trống |
| AuditRun (122 mục) | đối chiếu số liệu tính tay giữa các màn / báo cáo |
| **Nâng cấp dữ liệu cũ** (20 tệp mẫu × 2 bản) | mở dữ liệu do từng mức cấu trúc đã phát hành tạo ra (1.2.0 → 2.21.1) bằng bản mới, đúng đường khởi động thật (`App.OpenData`): nâng cấp đủ, có sao lưu trước nâng cấp, không mất dòng nào, SQLite toàn vẹn, không khóa ngoại hỏng, tự kiểm tra số liệu không lỗi, mở khóa PIN cũ, đi dạo mọi màn – cả bản Quản trị và bản Khách hàng (mã hóa tệp cũ theo máy) |

Đã thử cố ý đưa lại lỗi 12/2026: cổng báo KHÔNG ĐẠT ở 3 chỗ độc lập (bài chuyển thẻ, đi dạo, nhật ký lỗi).

### Dữ liệu mẫu nâng cấp (`tests/fixtures/nang_cap`)
Mỗi tệp là dữ liệu do UiSmoke **của chính bản đã phát hành** tạo ra (dữ liệu thử, không có dữ liệu khách thật), một tệp cho mỗi mức cấu trúc.
Phát hành bản có **thêm migration** → sau khi phát hành chạy `tools/nang_cap/tao_du_lieu_mau.sh <commit> <phiên bản>` và commit tệp mới.

Lần chạy đầu (12/2026) tìm ra 2 lỗi thật ở chế độ **chỉ xem** (dữ liệu chép sang máy khác), đã sửa và có test:
- Sao lưu (tự động khi mở phần mềm, sao lưu tay) **không tạo được bản sao** vì ghi nhật ký thao tác bị chặn.
- Đổi tỉ lệ hiển thị báo lỗi (bản cũ chưa có lưới an toàn: tắt phần mềm).

## Lớp 2 – Khách vẫn làm tiếp được khi có lỗi lọt qua
- Mọi nút (`Ui.Btn`) và mọi thao tác giao diện khác (chọn danh sách, gõ ô…) có lưới bắt lỗi: lỗi bất ngờ → hộp thoại báo,
  ghi `logs/loi_YYYYMM.log` trong thư mục dữ liệu, **phần mềm không tắt**.
- Màn dựng lỗi: báo lỗi + nút **Mở lại màn hình** (tạo màn mới hoàn toàn) – không phải thoát phần mềm, không mất dữ liệu.
- `Ui.Col` / `Ui.Row` / thẻ con tự gỡ điều khiển khỏi khung cũ trước khi gắn: loại lỗi "already has a visual parent" không thể xảy ra.

## Lớp 3 – Khi sửa lỗi: thêm bài kiểm tra trước, sửa sau
1. Viết bài kiểm tra tái hiện lỗi (UiSmoke / UiTrial / test Data) – chạy trên mã cũ phải **KHÔNG ĐẠT**.
2. Sửa lỗi – bài kiểm tra **ĐẠT**.
3. Tìm cùng loại lỗi trên toàn hệ thống, không chỉ chỗ được báo.
4. Chạy cổng phát hành đầy đủ rồi mới đóng gói.
Bài kiểm tra ở lại mãi trong bộ kiểm thử: lỗi đã sửa không quay lại.

## Đóng gói (chỉ sau khi cổng ĐẠT)
1. Tăng `<Version>` trong `src/QuanLyNPL.App/QuanLyNPL.App.csproj`.
2. `dotnet publish src/QuanLyNPL.App -c Release -r win-x64 --self-contained true -p:DebugType=none [-p:Edition=Admin|Lite] -o <thư mục>`
3. Chép `app.ico`, `HUONG_DAN.txt` (Lite: `HUONG_DAN_LITE.txt` đổi tên) vào thư mục.
4. `makensis -DVERSION=<v> [-DADMIN|-DLITE] -DSRC=<thư mục> -DOUT=<tệp .exe> installer/QuanLyNPL.nsi`
5. Kiểm tra không có tệp khóa ký riêng (.pem) trong bộ cài. Bộ cài Quản trị không gửi khách.

## App điện thoại (APK)

1. `tools/PhoneRig/thu_app.js` nằm trong cổng phát hành (cần Node + Playwright).
2. Thử trên máy ảo Android: `DEBUG=1 … mobile/android/build.sh` rồi `node tools/PhoneRig/thu_apk.js <adb> <thư mục ảnh>`. Bắt buộc khi sửa `mobile/`: trình duyệt máy tính không lộ lỗi của WebView cũ.
3. Đóng gói: `ANDROID_HOME=… KEYSTORE=… KEYPASS_FILE=… mobile/android/build.sh <phiên bản> <tệp apk>`; tăng phiên bản mỗi lần gửi khách.
4. Khóa ký không nằm trong repo, chủ dự án giữ. Mọi bản sau phải ký bằng đúng khóa này thì mới cài đè được.
