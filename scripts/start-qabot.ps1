param(
    [string]$MariaDbDir = "C:\Users\elmae\tools\mariadb",
    [string]$Configuration = "Debug"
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

$dotnet = "C:\Users\elmae\tools\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) {
    $dotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
}

$qaDir = Join-Path $root "Tools\QaBot\bin\$Configuration\net8.0"
$qaDll = Join-Path $qaDir "QaBot.dll"
if (-not (Test-Path $qaDll)) {
    throw "No existe $qaDll. Compila primero con: $dotnet build Tools\QaBot -c $Configuration"
}

Write-Host "Iniciando Bot QA en http://127.0.0.1:5060 ..."
$panelOpen = (Test-NetConnection -ComputerName 127.0.0.1 -Port 5060 -WarningAction SilentlyContinue).TcpTestSucceeded
if (-not $panelOpen) {
    Start-Process -FilePath $dotnet -ArgumentList "`"$qaDll`"" -WorkingDirectory $qaDir
    Start-Sleep -Seconds 2
}
Start-Process "http://127.0.0.1:5060"
