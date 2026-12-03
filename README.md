# Internal Connect

Nền tảng chat nội bộ: React, ASP.NET Core, SignalR, PostgreSQL, Redis và kho đối tượng S3. Toàn bộ chạy bằng Docker Compose. Dữ liệu nằm trong `data/` và không bị xóa khi `docker compose down`.

Kho tệp dùng SeaweedFS qua API S3 (biến `MINIO_*` giữ nguyên cho backend). Ảnh `minio/minio` trên Docker Hub không còn kéo công khai được.

## Cài đặt

1. Cài Docker Desktop.
2. Sao chép môi trường:

```powershell
Copy-Item .env.example .env
```

3. Mở `.env` và đổi `POSTGRES_PASSWORD`, `MINIO_ROOT_PASSWORD`, `JWT_SECRET` (ít nhất 32 ký tự) và `ADMIN_PASSWORD` (có chữ và số, từ 8 ký tự).
4. Khởi động:

```powershell
docker compose build
docker compose up -d
docker compose ps
docker compose logs -f
```

Ứng dụng trên máy này: http://localhost:4953  
Cùng ứng dụng từ máy khác trong mạng: http://<địa-chỉ-IP-của-máy>:4953  

Cổng này khai báo bằng `WEB_PORT` trong `.env` và được gắn `0.0.0.0`, nên nhận kết nối theo IP. API đi qua cùng cổng (`/api`, `/hubs`). Cổng 5080 chỉ mở trên localhost để kiểm tra health.

Dừng mà giữ dữ liệu:

```powershell
docker compose down
```

Không dùng `docker compose down -v`. Lệnh đó không nằm trong quy trình vận hành vì có thể xóa volume.

## Tài khoản quản trị

Lần chạy đầu, hệ thống tạo đúng một tài khoản từ `ADMIN_EMAIL` và `ADMIN_PASSWORD` nếu email chưa tồn tại. Mật khẩu được băm bằng BCrypt. Tài khoản bị buộc đổi mật khẩu ngay sau khi đăng nhập. Sau lần đổi đó, giá trị `ADMIN_PASSWORD` trong `.env` không còn dùng để đăng nhập. Mật khẩu không được ghi vào log.

Không có người dùng hay tin nhắn mẫu.

## Sao lưu và khôi phục

Khi dịch vụ đang chạy:

```powershell
powershell -File scripts/backup.ps1
```

Thư mục `backups/<thời điểm>/` gồm `postgres.dump`, bản sao `minio/` và `uploads/`.

Khôi phục:

```powershell
powershell -File scripts/restore.ps1 -BackupDir backups\<thời điểm>
```

Trên Linux hoặc Git Bash dùng `scripts/backup.sh` và `scripts/restore.sh`.

`pg_dump` là bản nhất quán của database. Bản sao MinIO được chụp từ đĩa trong lúc dịch vụ chạy; để bản tệp khớp tuyệt đối với thời điểm dump, dừng backend rồi chạy backup.

Dữ liệu vẫn còn sau `docker compose down` và `docker compose up -d` vì PostgreSQL, Redis, MinIO và uploads được gắn vào `data/`.

## Cấu hình bên ngoài

- `TENOR_API_KEY`: tìm GIF. Khi để trống, nút GIF báo chưa cấu hình và không trả dữ liệu giả.
- `VAPID_PUBLIC_KEY` và `VAPID_PRIVATE_KEY`: để trống thì hệ thống sinh một lần và lưu trong bảng `SystemSettings`.
- `COOKIE_SECURE=true` khi đặt sau HTTPS.
- `MAX_UPLOAD_MB`: trần cứng của tiến trình. Quản trị viên có thể hạ giới hạn thấp hơn trong trang quản trị.

## Chạy giao diện ở máy dev

Backend trong Docker vẫn dùng được. Frontend dev:

```powershell
cd frontend
npm install
npm run dev
```

Vite phục vụ http://localhost:5173 và chuyển `/api`, `/hubs` tới http://localhost:5080.

## Phạm vi đã có trong mã nguồn

- Đăng nhập, refresh token httpOnly, đăng xuất, đổi mật khẩu, khóa phiên, khóa/mở tài khoản, vai trò Admin/User.
- Chat 1-1 và nhóm qua SignalR: gửi, sửa, thu hồi, xóa phía mình, trả lời, chuyển tiếp, ghim, yêu thích, reaction, đang nhập, online, đã xem, @All, @mention, bình chọn, tìm kiếm, tải lịch sử khi cuộn.
- Ảnh, video, PDF, Office, ZIP. Metadata trong database, nội dung trên MinIO. Đường dẫn tệp có chữ ký và kiểm tra quyền.
- Sticker hệ thống và sticker cá nhân. GIF qua Tenor khi có khóa.
- Biệt danh riêng, màu bong bóng, nền từng hội thoại, theme sáng/tối, màu chủ đạo theo từng người.
- Tiêu đề tab, favicon, âm thanh một lần mỗi tin, thông báo desktop, Web Push khi người nhận không còn kết nối SignalR, tắt tiếng từng hội thoại, không làm phiền.
- Quản trị: số liệu, tài khoản, nhóm, tệp, dung lượng, nhật ký, logo, favicon, icon menu, màu hệ thống.

## Chưa bao gồm

- Đăng nhập SSO.
- Cuộc gọi thoại hoặc video.
- GIF khi chưa có `TENOR_API_KEY`.
- Thông báo desktop và Web Push khi người dùng chưa cấp quyền trình duyệt.
