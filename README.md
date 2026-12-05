# GarmentStock – website garmentstock.net

Nhánh này chỉ chứa website tĩnh (không có mã nguồn phần mềm).

```
public/    ← nội dung website (Nginx phục vụ thư mục này)
deploy/    ← cấu hình Nginx + script cập nhật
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

**6. Bật HTTPS (miễn phí, tự gia hạn)**
```bash
sudo certbot --nginx -d garmentstock.net -d www.garmentstock.net --redirect
```

## Cập nhật website về sau
```bash
sudo /var/www/garmentstock/deploy/update.sh
```
Lệnh này kéo bản mới nhất của nhánh `website` (ghi đè thay đổi sửa tay trên VPS).

## Sửa nội dung
- Trang chủ: `public/index.html`
- Báo giá: sửa `public/bao-gia.html`, xuất lại `public/bao-gia.pdf` (Chrome › In › Lưu PDF, khổ A4)
- Ảnh: `public/img/`, video: `public/video/`
