param(
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$loginOut = Join-Path $root "LoginServer\bin\$Configuration\net8.0"
$msgOut = Join-Path $root "MsgServer\bin\$Configuration\net8.0"

if (-not (Test-Path $loginOut)) { throw "No existe $loginOut. Compila la solución primero." }
if (-not (Test-Path $msgOut)) { throw "No existe $msgOut. Compila la solución primero." }

Copy-Item -Path (Join-Path $root "Config\LoginServer\Login.cfg") -Destination $loginOut -Force
Copy-Item -Path (Join-Path $root "Config\MsgServer\*") -Destination $msgOut -Force

$req = Join-Path $root "RequiredFiles"
Copy-Item -Path (Join-Path $req "GameMap.dat") -Destination $msgOut -Force
Copy-Item -Path (Join-Path $req "ini") -Destination $msgOut -Recurse -Force
Copy-Item -Path (Join-Path $req "Maps") -Destination $msgOut -Recurse -Force

Write-Host "Archivos de runtime preparados correctamente en $loginOut y $msgOut."
