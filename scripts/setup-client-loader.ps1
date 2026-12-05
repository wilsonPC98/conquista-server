param(
    [Parameter(Mandatory = $true)]
    [string]$ClientPath
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$loaderRoot = Join-Path (Split-Path -Parent $root) "conquer-loader"
$loaderExe = Join-Path $loaderRoot "release\ConquerLoader.exe"
$resourcesDir = Join-Path $loaderRoot "ConquerLoader\ConquerLoader\Resources"
$configJson = Join-Path $root "Config\ClientLoader\config.json"
$launcherExe = Join-Path $root "Tools\ConquistaLauncher\bin\ConquistaLauncher.exe"

if (-not (Test-Path $ClientPath)) { throw "La carpeta del cliente no existe: $ClientPath" }
if (-not (Test-Path (Join-Path $ClientPath "Conquer.exe"))) {
    Write-Warning "No se encontró Conquer.exe en $ClientPath. Asegúrate de que sea la carpeta raíz del cliente v5517."
}

& (Join-Path $PSScriptRoot "build-launcher.ps1")

if (-not (Test-Path $launcherExe)) { throw "No se encontró ConquistaLauncher.exe en $launcherExe" }
Copy-Item -Path $launcherExe -Destination (Join-Path $ClientPath "ConquistaLauncher.exe") -Force
Copy-Item -Path $configJson -Destination (Join-Path $ClientPath "config.json") -Force

if (Test-Path $loaderExe) {
    Copy-Item -Path $loaderExe -Destination (Join-Path $ClientPath "ConquerLoader.exe") -Force
}

$dllMappings = @(
    @{ Src = "COServerDat.dll";       Dst = "COHook.dll" },
    @{ Src = "CLHook_Legacy.dll";     Dst = "CLHook.dll" },
    @{ Src = "COFlashFixer_DLL.dll";  Dst = "COFlashFixer.dll" }
)

foreach ($map in $dllMappings) {
    $srcPath = Join-Path $resourcesDir $map.Src
    if (Test-Path $srcPath) {
        Copy-Item -Path $srcPath -Destination (Join-Path $ClientPath $map.Dst) -Force
    } else {
        Write-Warning "No se encontró DLL opcional en recursos: $srcPath"
    }
}

$versionDatPath = Join-Path $ClientPath "version.dat"
if (Test-Path $versionDatPath) {
    $verContent = (Get-Content -Path $versionDatPath -Raw).Trim()
    if ($verContent -and -not $verContent.StartsWith("#")) {
        [System.IO.File]::WriteAllText($versionDatPath, "#" + $verContent)
    }
}

$clHookIni = @"
[CLHook]
HOST=127.0.0.1
GAMEHOST=127.0.0.1
PORT=9958
GAMEPORT=5816
SERVERNAME=
ENABLE_HOSTNAME=0
HOSTNAME=
SERVER_VERSION=5517
SERVERNAME_MEMORYADDRESS=
DISABLE_AUTOFIX_FLASH=1
"@
Set-Content -Path (Join-Path $ClientPath "CLHook.ini") -Value $clHookIni -Encoding ASCII

$gameSetupPath = Join-Path $ClientPath "ini\GameSetUp.ini"
if (Test-Path $gameSetupPath) {
    $lines = Get-Content -Path $gameSetupPath
    $filtered = $lines | Where-Object { $_ -notmatch '^(FullScrType|ScreenModeRecord|ScrWidth|ScrHeight)=' }
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($line in $filtered) {
        $out.Add($line)
        if ($line.Trim() -eq '[ScreenMode]') {
            $out.Add('FullScrType=1')
            $out.Add('ScreenModeRecord=0')
            $out.Add('ScrWidth=800')
            $out.Add('ScrHeight=600')
        }
    }
    Set-Content -Path $gameSetupPath -Value $out -Encoding ASCII
}

Write-Host "Despliegue completado en $ClientPath (ConquistaLauncher.exe, DLLs y CLHook.ini)."
Write-Host "Abre ConquistaLauncher.exe desde esa carpeta para entrar al servidor 'Conquista' (127.0.0.1:9958)."

