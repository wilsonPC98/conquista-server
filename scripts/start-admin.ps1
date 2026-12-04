param(
    [string]$MariaDbDir = "C:\Users\elmae\tools\mariadb"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$mysqld = Join-Path $MariaDbDir "bin\mariadbd.exe"
$dataDir = Join-Path $MariaDbDir "data"

$portOpen = (Test-NetConnection -ComputerName 127.0.0.1 -Port 3306 -WarningAction SilentlyContinue).TcpTestSucceeded
if (-not $portOpen) {
    Write-Host "Iniciando MariaDB..."
    Start-Process -FilePath $mysqld -ArgumentList "--datadir=`"$dataDir`"", "--port=3306", "--bind-address=127.0.0.1" -WindowStyle Minimized
    Start-Sleep -Seconds 3
}

$dotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
$adminDir = Join-Path $root "Tools\AdminPanel\bin\Debug\net8.0"
$adminDll = Join-Path $adminDir "AdminPanel.dll"
if (-not (Test-Path $adminDll)) {
    throw "No existe $adminDll. Compila primero con dotnet build."
}

Write-Host "Iniciando Panel de Administración en http://127.0.0.1:5050 ..."
$panelOpen = (Test-NetConnection -ComputerName 127.0.0.1 -Port 5050 -WarningAction SilentlyContinue).TcpTestSucceeded
if (-not $panelOpen) {
    Start-Process -FilePath $dotnet -ArgumentList "`"$adminDll`"" -WorkingDirectory $adminDir
    Start-Sleep -Seconds 2
}
Start-Process "http://127.0.0.1:5050"
