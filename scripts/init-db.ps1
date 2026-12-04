param(
    [string]$MariaDbDir = "C:\Users\elmae\tools\mariadb",
    [string]$RootPassword = "conquista123"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$binDir = Join-Path $MariaDbDir "bin"
$dataDir = Join-Path $MariaDbDir "data"
$installDb = Join-Path $binDir "mariadb-install-db.exe"
$mysqld = Join-Path $binDir "mariadbd.exe"
$mysql = Join-Path $binDir "mariadb.exe"

if (-not (Test-Path $mysqld)) { throw "No se encontró MariaDB en $MariaDbDir" }

if (-not (Test-Path (Join-Path $dataDir "mysql"))) {
    Write-Host "Inicializando carpeta de datos MariaDB en $dataDir..."
    & $installDb --datadir="$dataDir" --password="$RootPassword"
    if ($LASTEXITCODE -ne 0) { throw "mariadb-install-db.exe falló con código $LASTEXITCODE" }
}

$portOpen = (Test-NetConnection -ComputerName 127.0.0.1 -Port 3306 -WarningAction SilentlyContinue).TcpTestSucceeded
$startedHere = $false
$proc = $null
if (-not $portOpen) {
    Write-Host "Iniciando MariaDB temporalmente en puerto 3306..."
    $proc = Start-Process -FilePath $mysqld -ArgumentList "--datadir=`"$dataDir`"", "--port=3306", "--bind-address=127.0.0.1" -PassThru -WindowStyle Hidden
    $startedHere = $true
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        if ((Test-NetConnection -ComputerName 127.0.0.1 -Port 3306 -WarningAction SilentlyContinue).TcpTestSucceeded) {
            break
        }
    }
}

try {
    Write-Host "Creando bases de datos accountzf y zf..."
    $initSql = "CREATE DATABASE IF NOT EXISTS accountzf CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci; CREATE DATABASE IF NOT EXISTS zf CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;"
    & $mysql -h 127.0.0.1 -P 3306 -u root "-p$RootPassword" --default-character-set=utf8mb4 -e $initSql
    if ($LASTEXITCODE -ne 0) { throw "Error creando bases de datos." }

    $accountSql = (Join-Path $root "Database\accountzf.sql").Replace("\", "/")
    $zfSql = (Join-Path $root "Database\zf.sql").Replace("\", "/")
    $fixExpSql = (Join-Path $root "Database\fix_cq_levexp.sql").Replace("\", "/")
    $actionModSql = (Join-Path $root "Database\cq_action_mod.sql").Replace("\", "/")

    Write-Host "Importando accountzf.sql..."
    & $mysql -h 127.0.0.1 -P 3306 -u root "-p$RootPassword" --default-character-set=utf8mb4 accountzf -e "SOURCE $accountSql;"
    if ($LASTEXITCODE -ne 0) { throw "Error importando accountzf.sql" }

    Write-Host "Importando zf.sql (puede tardar unos segundos)..."
    & $mysql -h 127.0.0.1 -P 3306 -u root "-p$RootPassword" --default-character-set=utf8mb4 zf -e "SOURCE $zfSql;"
    if ($LASTEXITCODE -ne 0) { throw "Error importando zf.sql" }

    Write-Host "Aplicando fix_cq_levexp.sql y cq_action_mod.sql..."
    & $mysql -h 127.0.0.1 -P 3306 -u root "-p$RootPassword" --default-character-set=utf8mb4 zf -e "SOURCE $fixExpSql;"
    if ($LASTEXITCODE -ne 0) { throw "Error aplicando fix_cq_levexp.sql" }
    & $mysql -h 127.0.0.1 -P 3306 -u root "-p$RootPassword" --default-character-set=utf8mb4 zf -e "SOURCE $actionModSql;"
    if ($LASTEXITCODE -ne 0) { throw "Error aplicando cq_action_mod.sql" }

    Write-Host "Base de datos inicializada e importada correctamente."
}
finally {
    if ($startedHere -and $proc -and (-not $proc.HasExited)) {
        Write-Host "Deteniendo instancia temporal de MariaDB..."
        $mysqladmin = Join-Path $binDir "mariadb-admin.exe"
        & $mysqladmin -h 127.0.0.1 -P 3306 -u root "-p$RootPassword" shutdown
        $proc.WaitForExit(10000) | Out-Null
    }
}
