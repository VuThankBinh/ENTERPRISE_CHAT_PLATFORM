#!/bin/sh
set -eu
if [ $# -ne 1 ]; then
  echo "Cách dùng: scripts/restore.sh backups/20260101-120000" >&2
  exit 1
fi
cd "$(dirname "$0")/.."
set -a
. ./.env
set +a
dump="$1/postgres.dump"
[ -f "$dump" ] || { echo "Không thấy $dump" >&2; exit 1; }
docker compose stop backend frontend
docker compose cp "$dump" postgres:/tmp/ic.dump
docker compose exec -T postgres sh -c "pg_restore -U \"$POSTGRES_USER\" -d \"$POSTGRES_DB\" --clean --if-exists --no-owner --no-acl /tmp/ic.dump"
docker compose exec -T postgres rm -f /tmp/ic.dump
if [ -d "$1/minio" ]; then rm -rf data/minio && cp -a "$1/minio" data/minio; fi
if [ -d "$1/uploads" ]; then rm -rf data/uploads && cp -a "$1/uploads" data/uploads; fi
docker compose start minio backend frontend
echo "Đã khôi phục từ $1"
