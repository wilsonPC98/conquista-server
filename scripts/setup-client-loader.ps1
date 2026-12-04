param(
    [Parameter(Mandatory = $true)]
    [string]$ClientPath
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$loaderExe = Join-Path (Split-Path -Parent $root) "conquer-loader\release\ConquerLoader.exe"
$configJson = Join-Path $root "Config\ClientLoader\config.json"

if (-not (Test-Path $ClientPath)) { throw "La carpeta del cliente no existe: $ClientPath" }
if (-not (Test-Path (Join-Path $ClientPath "Conquer.exe"))) {
    Write-Warning "No se encontró Conquer.exe en $ClientPath. Asegúrate de que sea la carpeta raíz del cliente v5517."
}
if (-not (Test-Path $loaderExe)) { throw "No se encontró ConquerLoader.exe en $loaderExe" }

Copy-Item -Path $loaderExe -Destination (Join-Path $ClientPath "ConquerLoader.exe") -Force
Copy-Item -Path $configJson -Destination (Join-Path $ClientPath "config.json") -Force

Write-Host "ConquerLoader.exe y config.json copiados a $ClientPath."
Write-Host "Abre ConquerLoader.exe desde esa carpeta para entrar al servidor 'Conquista' (127.0.0.1:9958)."
