#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
set -a
. ./.env
set +a
stamp=$(date +%Y%m%d-%H%M%S)
dest="backups/$stamp"
mkdir -p "$dest"
docker compose exec -T postgres sh -c "pg_dump -U \"$POSTGRES_USER\" -d \"$POSTGRES_DB\" -Fc --no-owner --no-acl -f /tmp/ic.dump"
docker compose cp postgres:/tmp/ic.dump "$dest/postgres.dump"
docker compose exec -T postgres rm -f /tmp/ic.dump
cp -a data/minio "$dest/minio" 2>/dev/null || true
cp -a data/uploads "$dest/uploads" 2>/dev/null || true
echo "Đã sao lưu vào $dest"
