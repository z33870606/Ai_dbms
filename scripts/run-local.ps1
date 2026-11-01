# 不用 Docker 的本機展示環境：PostgreSQL 臨時叢集 + 關閉登入的 API（Development）。
# 用法：powershell -ExecutionPolicy Bypass -File scripts/run-local.ps1 [-Port 5080] [-PgPort 5433]
# 關閉登入時所有人共用預設工作區且都是 admin，只能用於本機展示與驗收。
param(
    [int]$Port = 5080,
    [int]$PgPort = 5433,
    [string]$PgBin = "C:\Program Files\PostgreSQL\18\bin",
    [string]$DataDir = "$env:LOCALAPPDATA\TableMintTools\pgdata"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not (Test-Path $DataDir)) {
    & "$PgBin\initdb.exe" -D $DataDir -U tablemint --auth=trust -E UTF8 --locale=C | Out-Null
}
& "$PgBin\pg_isready.exe" -h localhost -p $PgPort | Out-Null
if ($LASTEXITCODE -ne 0) {
    Start-Process -FilePath "$PgBin\pg_ctl.exe" -ArgumentList @('-D', $DataDir, '-o', "-p $PgPort", '-l', "$DataDir\..\pg.log", 'start') -WindowStyle Hidden
    Start-Sleep -Seconds 3
}
$exists = & "$PgBin\psql.exe" -h localhost -p $PgPort -U tablemint -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname='tablemint'"
if ("$exists".Trim() -ne '1') {
    & "$PgBin\psql.exe" -h localhost -p $PgPort -U tablemint -d postgres -c "CREATE DATABASE tablemint;" | Out-Null
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = "http://localhost:$Port"
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=$PgPort;Database=tablemint;Username=tablemint"
$env:Authgear__Enabled = 'false'
$env:Database__ApplyMigrationsOnStartup = 'true'
$env:SeedData__Enabled = 'true'
dotnet run --project "$root\TableMint.WebApi" --no-launch-profile
