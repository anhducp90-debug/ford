# GarmentStock – website garmentstock.net

Nhánh này chỉ chứa website tĩnh (không có mã nguồn phần mềm).

```
public/    ← nội dung website (Nginx phục vụ thư mục này)
deploy/    ← cấu hình Nginx, dịch vụ nhận form báo giá, script cập nhật
```

## Cài lên VPS (Ubuntu / Debian) – làm một lần

**1. Trỏ tên miền** (ở nơi quản lý DNS của garmentstock.net):

| Loại | Tên | Giá trị |
|---|---|---|
| A | `@` | IP của VPS |
| A | `www` | IP của VPS |

**2. Cài Nginx, Git, Certbot**
```bash
sudo apt update && sudo apt install -y nginx git certbot python3-certbot-nginx
```

**3. (Chỉ khi kho `ford` để Private) Khóa đọc kho (deploy key)** – kho công khai thì bỏ qua bước này, sang bước 4 dùng lệnh HTTPS.
```bash
sudo ssh-keygen -t ed25519 -N "" -f /root/.ssh/garmentstock_deploy -C "vps garmentstock"
sudo cat /root/.ssh/garmentstock_deploy.pub
```
Chép dòng vừa hiện vào GitHub: kho **anhducp90-debug/ford › Settings › Deploy keys › Add deploy key**, đặt tên "VPS website", **không** tick "Allow write access".

Rồi cho SSH dùng khóa này với GitHub:
```bash
sudo tee -a /root/.ssh/config >/dev/null <<'CFG'
Host github-garmentstock
    HostName github.com
    User git
    IdentityFile /root/.ssh/garmentstock_deploy
    IdentitiesOnly yes
CFG
sudo ssh -o StrictHostKeyChecking=accept-new -T github-garmentstock   # thấy "successfully authenticated" là được
```

**4. Clone chỉ nhánh website**

Kho công khai:
```bash
sudo git clone --single-branch --branch website https://github.com/anhducp90-debug/ford.git /var/www/garmentstock
```
Kho riêng tư (đã làm bước 3):
```bash
sudo git clone --single-branch --branch website github-garmentstock:anhducp90-debug/ford.git /var/www/garmentstock
```

**5. Bật Nginx**
```bash
sudo cp /var/www/garmentstock/deploy/nginx-garmentstock.conf /etc/nginx/sites-available/garmentstock
sudo ln -sf /etc/nginx/sites-available/garmentstock /etc/nginx/sites-enabled/garmentstock
sudo rm -f /etc/nginx/sites-enabled/default
sudo nginx -t && sudo systemctl reload nginx
```
Mở http://garmentstock.net để kiểm tra.

**6. Dịch vụ nhận form "Đăng ký nhận báo giá"** (Python 3 có sẵn trên Ubuntu, không cần cài thêm)
```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin garmentstock || true
sudo install -d -o garmentstock -g garmentstock -m 750 /var/lib/garmentstock
sudo install -d -m 755 /etc/garmentstock
sudo install -m 600 /var/www/garmentstock/deploy/quote.env.example /etc/garmentstock/quote.env   # điền Telegram / email nếu muốn được báo ngay
sudo cp /var/www/garmentstock/deploy/garmentstock-quote.service /etc/systemd/system/
sudo systemctl daemon-reload && sudo systemctl enable --now garmentstock-quote
curl -s http://127.0.0.1:8088/api/health        # {"ok": true}
```
- Đăng ký lưu ở `/var/lib/garmentstock/leads.csv` (mở bằng Excel) và `leads.jsonl`.
- Xem nhanh: `sudo /var/www/garmentstock/deploy/leads.sh` (20 đăng ký mới nhất).
- Sửa `/etc/garmentstock/quote.env` xong: `sudo systemctl restart garmentstock-quote`.

**7. Bật HTTPS (miễn phí, tự gia hạn)**
```bash
sudo certbot --nginx -d garmentstock.net -d www.garmentstock.net --redirect
```

## Cập nhật website về sau
```bash
sudo /var/www/garmentstock/deploy/update.sh
```
Lệnh này kéo bản mới nhất của nhánh `website` (ghi đè thay đổi sửa tay trên VPS) và khởi động lại dịch vụ form nếu có thay đổi.

## Sửa nội dung
- Trang chủ: `public/index.html`
- Website không công khai giá; báo giá gửi riêng cho từng xưởng (tệp báo giá nằm ở thư mục `sales/` của nhánh phát triển, không đưa lên web).
- Ảnh: `public/img/`, video: `public/video/`
