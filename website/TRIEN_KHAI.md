# Đưa website lên garmentstock.net

> **VPS:** nhánh `website` của kho này chỉ chứa website (thư mục `public/`) + cấu hình Nginx + script cập nhật.
> Clone: `git clone --single-branch --branch website <kho ford> /var/www/garmentstock` – xem README.md của nhánh đó.
> Sửa website ở thư mục này thì chép sang `public/` của nhánh `website` rồi đẩy lên; trên VPS chạy `deploy/update.sh`.

Website là trang tĩnh: chỉ cần tải nguyên thư mục này lên. Không cần máy chủ, cơ sở dữ liệu hay lập trình.

Nội dung thư mục:
- `index.html` – trang chủ
- `bao-gia.pdf` – báo giá; `bao-gia.html` là bản nguồn của báo giá
- `img/` – ảnh màn hình
- `video/` – video và ảnh bìa
- `favicon.svg`, `robots.txt`, `sitemap.xml`, `CNAME`

## Cách khuyên dùng: Cloudflare Pages (miễn phí, có HTTPS)

1. Tạo tài khoản tại dash.cloudflare.com.
2. Vào **Workers & Pages › Create › Pages › Upload assets**. Đặt tên dự án, ví dụ `garmentstock`.
3. Kéo thả **toàn bộ thư mục `website`**, hoặc tệp `website.zip` đã giải nén, rồi bấm **Deploy**. Trang chạy ngay ở địa chỉ `garmentstock.pages.dev`.
4. Mở tab **Custom domains**, thêm `garmentstock.net` và `www.garmentstock.net`.
   - Tên miền đã chuyển DNS sang Cloudflare: bản ghi được tạo tự động.
   - Tên miền vẫn quản lý ở nơi mua (Namecheap, GoDaddy, Mắt Bão…): làm theo hướng dẫn Cloudflare hiện ra. Thường là đổi nameserver sang Cloudflare, hoặc thêm bản ghi CNAME `www` → `garmentstock.pages.dev`.
5. Chờ 5–30 phút để HTTPS được cấp. Sau đó mở https://garmentstock.net để kiểm tra.

**Cập nhật trang về sau:** vào dự án › **Create deployment** › kéo thả thư mục mới.

## Cách khác

- **Netlify:** vào app.netlify.com/drop, kéo thả thư mục, rồi **Domain settings** › thêm `garmentstock.net`.
- **GitHub Pages:** tệp `CNAME` đã có sẵn. Cần kho mã công khai, hoặc gói GitHub trả phí nếu kho mã riêng tư.
- **Hosting cPanel đã mua kèm tên miền:** dùng File Manager tải toàn bộ nội dung thư mục vào `public_html`.

## Sau khi lên mạng

- Dán link vào Zalo hoặc Facebook để kiểm tra ảnh xem trước: lấy từ `video/poster.jpg`.
- Google Search Console: thêm `garmentstock.net`, rồi gửi `https://garmentstock.net/sitemap.xml`.
- Sửa giá: sửa `bao-gia.html` và phần "Bảng giá" trong `index.html`, rồi xuất lại `bao-gia.pdf` bằng cách mở `bao-gia.html` trên Chrome › In › Lưu dưới dạng PDF, khổ A4.
