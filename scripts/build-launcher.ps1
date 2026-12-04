$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root "Tools\ConquistaLauncher\Program.cs"
$outDir = Join-Path $root "Tools\ConquistaLauncher\bin"
$outExe = Join-Path $outDir "ConquistaLauncher.exe"
$csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "No se encontró el compilador C# en $csc"
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

& $csc /nologo /unsafe /target:winexe /platform:x86 /optimize+ /out:$outExe /reference:System.Windows.Forms.dll $src
if ($LASTEXITCODE -ne 0) {
    throw "Falló la compilación de ConquistaLauncher.exe"
}

Write-Host "Compilado correctamente: $outExe"
