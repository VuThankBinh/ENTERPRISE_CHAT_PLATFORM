# Sao lưu PostgreSQL, MinIO và thư mục uploads.
# Chạy từ thư mục gốc repo: powershell -File scripts/backup.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not (Test-Path ".env")) { throw "Thiếu file .env" }

Get-Content .env | ForEach-Object {
    if ($_ -match '^\s*#' -or $_ -notmatch '=') { return }
    $name, $value = $_.Split('=', 2)
    Set-Item -Path "Env:$($name.Trim())" -Value $value.Trim()
}

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$dest = Join-Path $root "backups\$stamp"
New-Item -ItemType Directory -Force -Path $dest | Out-Null

docker compose exec -T postgres sh -c "pg_dump -U `"$env:POSTGRES_USER`" -d `"$env:POSTGRES_DB`" -Fc --no-owner --no-acl -f /tmp/ic.dump"
docker compose cp "postgres:/tmp/ic.dump" (Join-Path $dest "postgres.dump")
docker compose exec -T postgres rm -f /tmp/ic.dump

foreach ($name in @("minio", "uploads")) {
    $source = Join-Path $root "data\$name"
    if (Test-Path $source) {
        Copy-Item $source (Join-Path $dest $name) -Recurse -Force
    }
}

Write-Host "Đã sao lưu vào $dest"
Write-Host "Bản sao tệp được chụp khi dịch vụ đang chạy. Để nhất quán tuyệt đối, dừng backend trước khi sao lưu MinIO."
