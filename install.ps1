# MiniPDF installer - copies exe to %LocalAppData%\Programs\MiniPDF and registers .pdf association for current user.
$ErrorActionPreference = 'Stop'

$publishDir = Join-Path $PSScriptRoot 'bin\Release\net8.0-windows\win-x64\publish'
$src = Join-Path $publishDir 'MiniPDF.exe'
$pdfium = Join-Path $publishDir 'pdfium.dll'
if (-not (Test-Path $src)) {
    Write-Host "Build first:  dotnet publish -c Release" -ForegroundColor Yellow
    exit 1
}
if (-not (Test-Path $pdfium)) {
    Write-Host "pdfium.dll missing from publish folder - re-run: dotnet publish -c Release" -ForegroundColor Yellow
    exit 1
}

$dest = Join-Path $env:LOCALAPPDATA 'Programs\MiniPDF'
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item $src    (Join-Path $dest 'MiniPDF.exe')  -Force
Copy-Item $pdfium (Join-Path $dest 'pdfium.dll')   -Force
$exe = Join-Path $dest 'MiniPDF.exe'

# Register ProgID
$progId = 'MiniPDF.Document'
$root = 'HKCU:\Software\Classes'

New-Item -Path "$root\$progId" -Force | Out-Null
Set-ItemProperty -Path "$root\$progId" -Name '(default)' -Value 'PDF Document'
New-Item -Path "$root\$progId\DefaultIcon" -Force | Out-Null
Set-ItemProperty -Path "$root\$progId\DefaultIcon" -Name '(default)' -Value "`"$exe`",0"
New-Item -Path "$root\$progId\shell\open\command" -Force | Out-Null
Set-ItemProperty -Path "$root\$progId\shell\open\command" -Name '(default)' -Value "`"$exe`" `"%1`""

# Add to .pdf OpenWithProgids (so it shows in "Open with")
New-Item -Path "$root\.pdf\OpenWithProgids" -Force | Out-Null
Set-ItemProperty -Path "$root\.pdf\OpenWithProgids" -Name $progId -Value ([byte[]]@()) -Type Binary

# Register as an app
$appKey = "HKCU:\Software\Classes\Applications\MiniPDF.exe"
New-Item -Path "$appKey\shell\open\command" -Force | Out-Null
Set-ItemProperty -Path "$appKey\shell\open\command" -Name '(default)' -Value "`"$exe`" `"%1`""
New-Item -Path "$appKey\SupportedTypes" -Force | Out-Null
Set-ItemProperty -Path "$appKey\SupportedTypes" -Name '.pdf' -Value ''

Write-Host ""
Write-Host "Installed to: $exe" -ForegroundColor Green
Write-Host "To make MiniPDF the DEFAULT for .pdf:" -ForegroundColor Cyan
Write-Host "  Right-click any PDF -> Open with -> Choose another app -> MiniPDF -> Always."
Write-Host "(Windows 10/11 requires user confirmation for default app changes.)"
