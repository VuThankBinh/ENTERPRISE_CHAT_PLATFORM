# Dữ liệu bền vững

Docker Compose gắn các thư mục này vào container:

- `postgres/` — dữ liệu PostgreSQL
- `redis/` — AOF của Redis
- `minio/` — object storage
- `uploads/` — kho cục bộ khi `STORAGE_PROVIDER=local`

`docker compose down` không xóa các thư mục này. Không dùng `docker compose down -v` trong vận hành thường ngày.

PostgreSQL từ chối khởi tạo nếu thư mục dữ liệu đã có file lạ. Không đặt file giữ chỗ bên trong `postgres/` trước lần chạy đầu.
