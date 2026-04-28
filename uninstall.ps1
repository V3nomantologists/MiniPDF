$ErrorActionPreference = 'SilentlyContinue'
Remove-Item -Recurse -Force "$env:LOCALAPPDATA\Programs\MiniPDF"
Remove-Item -Recurse -Force "HKCU:\Software\Classes\MiniPDF.Document"
Remove-Item -Recurse -Force "HKCU:\Software\Classes\Applications\MiniPDF.exe"
Remove-ItemProperty -Path "HKCU:\Software\Classes\.pdf\OpenWithProgids" -Name 'MiniPDF.Document'
Write-Host "MiniPDF uninstalled (settings in %LocalAppData%\MiniPDF kept)." -ForegroundColor Green
