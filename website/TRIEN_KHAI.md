# Website garmentstock.net

**Bản triển khai nằm ở nhánh `website`** của kho này, gồm:
- `public/`: nội dung website
- `deploy/`: cấu hình Nginx, dịch vụ nhận form báo giá `quote_server.py`, script cập nhật

Hướng dẫn cài lên VPS nằm trong `README.md` của nhánh đó. Clone bằng lệnh:

    git clone --single-branch --branch website https://github.com/anhducp90-debug/ford.git /var/www/garmentstock

Thư mục `website/` ở nhánh này là bản làm việc của trang. Quy trình khi sửa trang:
1. Sửa trong `website/`.
2. Chép sang `public/` của nhánh `website` và đẩy lên.
3. Trên VPS chạy `sudo /var/www/garmentstock/deploy/update.sh`.

Website **không công khai giá**: khách đăng ký qua form, sau đó nhận báo giá riêng theo quy mô xưởng.
Mẫu báo giá dùng nội bộ nằm ở `sales/bao-gia.html` và `sales/bao-gia.pdf`, không đưa lên web.

> Lưu ý: kho này đang công khai nên mọi người vẫn xem được thư mục `sales/` trên GitHub.
> Muốn giữ kín giá, hãy chuyển kho sang Private (VPS khi đó cần deploy key, xem README nhánh `website`).

## Thay ảnh / video mà giữ nguyên tên file
Trình duyệt giữ ảnh, video 7 ngày. Khi thay ảnh hoặc video, tăng số `?v=…` trong `index.html`
(thay mọi `?v=` cũ bằng ngày mới), nếu không khách cũ vẫn thấy ảnh cũ.
