param(
    [string]$MariaDbDir = "C:\Users\elmae\tools\mariadb",
    [int]$WaitSeconds = 20
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$binDir = Join-Path $MariaDbDir "bin"
$dataDir = Join-Path $MariaDbDir "data"
$mysqld = Join-Path $binDir "mariadbd.exe"
$mysqladmin = Join-Path $binDir "mariadb-admin.exe"

$logDir = Join-Path $root "logs-smoke"
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

$dbProc = $null
$loginProc = $null
$msgProc = $null

try {
    Write-Host "Iniciando MariaDB..."
    $dbProc = Start-Process -FilePath $mysqld -ArgumentList "--datadir=`"$dataDir`"", "--port=3306", "--bind-address=127.0.0.1" -PassThru -WindowStyle Hidden
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 500
        if ((Test-NetConnection -ComputerName 127.0.0.1 -Port 3306 -WarningAction SilentlyContinue).TcpTestSucceeded) {
            break
        }
    }

    $loginDir = Join-Path $root "LoginServer\bin\Debug\net8.0"
    $msgDir = Join-Path $root "MsgServer\bin\Debug\net8.0"

    Write-Host "Iniciando LoginServer..."
    $loginProc = Start-Process -FilePath (Join-Path $loginDir "LoginServer.exe") -WorkingDirectory $loginDir -RedirectStandardOutput (Join-Path $logDir "login.out.log") -RedirectStandardError (Join-Path $logDir "login.err.log") -PassThru -WindowStyle Hidden

    Start-Sleep -Seconds 3

    Write-Host "Iniciando MsgServer..."
    $msgProc = Start-Process -FilePath (Join-Path $msgDir "MsgServer.exe") -WorkingDirectory $msgDir -RedirectStandardOutput (Join-Path $logDir "msg.out.log") -RedirectStandardError (Join-Path $logDir "msg.err.log") -PassThru -WindowStyle Hidden

    Write-Host "Esperando hasta $WaitSeconds segundos a que MsgServer abra el puerto 5816..."
    $p5816 = $false
    for ($i = 0; $i -lt $WaitSeconds; $i++) {
        if ($msgProc.HasExited) { break }
        $p5816 = (Test-NetConnection -ComputerName 127.0.0.1 -Port 5816 -WarningAction SilentlyContinue).TcpTestSucceeded
        if ($p5816) { break }
        Start-Sleep -Seconds 1
    }

    $p9958 = (Test-NetConnection -ComputerName 127.0.0.1 -Port 9958 -WarningAction SilentlyContinue).TcpTestSucceeded
    $p9865 = (Test-NetConnection -ComputerName 127.0.0.1 -Port 9865 -WarningAction SilentlyContinue).TcpTestSucceeded

    Write-Host "=== RESULTADO PUERTOS ==="
    Write-Host "LoginServer (9958): $p9958 (Alive: $(-not $loginProc.HasExited))"
    Write-Host "Login-Game Link (9865): $p9865"
    Write-Host "MsgServer (5816): $p5816 (Alive: $(-not $msgProc.HasExited))"
}
finally {
    if ($msgProc -and (-not $msgProc.HasExited)) { Stop-Process -Id $msgProc.Id -Force -ErrorAction SilentlyContinue }
    if ($loginProc -and (-not $loginProc.HasExited)) { Stop-Process -Id $loginProc.Id -Force -ErrorAction SilentlyContinue }
    if ($dbProc -and (-not $dbProc.HasExited)) {
        & $mysqladmin -h 127.0.0.1 -P 3306 -u root "-pconquista123" shutdown 2>$null
        $dbProc.WaitForExit(10000) | Out-Null
    }
}
