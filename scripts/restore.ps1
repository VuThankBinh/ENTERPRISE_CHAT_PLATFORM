# Khôi phục từ một thư mục backup do scripts/backup.ps1 tạo.
# powershell -File scripts/restore.ps1 -BackupDir backups\20260101-120000
param(
    [Parameter(Mandatory = $true)]
    [string]$BackupDir
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$source = Resolve-Path $BackupDir
$dump = Join-Path $source "postgres.dump"
if (-not (Test-Path $dump)) { throw "Không thấy postgres.dump trong $source" }

Get-Content .env | ForEach-Object {
    if ($_ -match '^\s*#' -or $_ -notmatch '=') { return }
    $name, $value = $_.Split('=', 2)
    Set-Item -Path "Env:$($name.Trim())" -Value $value.Trim()
}

docker compose stop backend frontend
docker compose cp $dump "postgres:/tmp/ic.dump"
docker compose exec -T postgres sh -c "pg_restore -U `"$env:POSTGRES_USER`" -d `"$env:POSTGRES_DB`" --clean --if-exists --no-owner --no-acl /tmp/ic.dump"
docker compose exec -T postgres rm -f /tmp/ic.dump

foreach ($name in @("minio", "uploads")) {
    $from = Join-Path $source $name
    $to = Join-Path $root "data\$name"
    if (Test-Path $from) {
        if (Test-Path $to) { Remove-Item $to -Recurse -Force }
        Copy-Item $from $to -Recurse
    }
}

docker compose start minio backend frontend
Write-Host "Đã khôi phục từ $source"
