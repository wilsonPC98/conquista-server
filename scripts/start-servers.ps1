param(
    [string]$MariaDbDir = "C:\Users\elmae\tools\mariadb",
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$mysqld = Join-Path $MariaDbDir "bin\mariadbd.exe"
$dataDir = Join-Path $MariaDbDir "data"

& (Join-Path $PSScriptRoot "prepare-runtime.ps1") -Configuration $Configuration

$portOpen = (Test-NetConnection -ComputerName 127.0.0.1 -Port 3306 -WarningAction SilentlyContinue).TcpTestSucceeded
if (-not $portOpen) {
    Write-Host "Iniciando MariaDB..."
    Start-Process -FilePath $mysqld -ArgumentList "--datadir=`"$dataDir`"", "--port=3306", "--bind-address=127.0.0.1" -WindowStyle Minimized
    Start-Sleep -Seconds 3
}

$loginDir = Join-Path $root "LoginServer\bin\$Configuration\net8.0"
$msgDir = Join-Path $root "MsgServer\bin\$Configuration\net8.0"

Write-Host "Iniciando LoginServer..."
Start-Process -FilePath (Join-Path $loginDir "LoginServer.exe") -WorkingDirectory $loginDir

Start-Sleep -Seconds 2

Write-Host "Iniciando MsgServer..."
Start-Process -FilePath (Join-Path $msgDir "MsgServer.exe") -WorkingDirectory $msgDir

Write-Host "Servidores iniciados. LoginServer (puerto 9958) y MsgServer (puerto 5816)."
