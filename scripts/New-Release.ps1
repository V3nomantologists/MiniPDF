# New-Release.ps1 - Build MiniPDF and generate a SHA-256 checksum file for the release.
# Usage: .\scripts\New-Release.ps1 -Version 1.0.0
param(
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'

$root      = Split-Path $PSScriptRoot -Parent
$publishDir = Join-Path $root 'bin\Release\net8.0-windows\win-x64\publish'
$distDir    = Join-Path $root 'dist'

Write-Host "Building MiniPDF v$Version ..." -ForegroundColor Cyan
Push-Location $root
dotnet publish -c Release -p:Version=$Version
Pop-Location

if (-not (Test-Path (Join-Path $publishDir 'MiniPDF.exe'))) {
    Write-Error "Build failed - MiniPDF.exe not found in $publishDir"
    exit 1
}

# Copy artifacts to dist\
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
$exeDest     = Join-Path $distDir 'MiniPDF.exe'
$pdfiumDest  = Join-Path $distDir 'pdfium.dll'
Copy-Item (Join-Path $publishDir 'MiniPDF.exe')  $exeDest  -Force
Copy-Item (Join-Path $publishDir 'pdfium.dll')   $pdfiumDest -Force

# Generate SHA256SUMS.txt
$sumsFile = Join-Path $distDir 'SHA256SUMS.txt'
$lines = @()
foreach ($file in @($exeDest, $pdfiumDest)) {
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLower()
    $name = Split-Path $file -Leaf
    $lines += "$hash  $name"
}
$lines | Set-Content $sumsFile -Encoding utf8

Write-Host ""
Write-Host "Release artifacts in: $distDir" -ForegroundColor Green
Get-ChildItem $distDir | ForEach-Object { Write-Host "  $($_.Name)  ($([math]::Round($_.Length/1KB,1)) KB)" }
Write-Host ""
Write-Host "SHA256SUMS.txt:" -ForegroundColor Cyan
Get-Content $sumsFile
Write-Host ""
Write-Host "Upload MiniPDF.exe, pdfium.dll, and SHA256SUMS.txt to the GitHub release." -ForegroundColor Yellow
