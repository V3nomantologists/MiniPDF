# Security Policy

## Supported Versions

| Version | Supported |
|---------|-----------|
| 1.x     | Yes       |

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for security vulnerabilities.

Instead, report them privately via GitHub's built-in private vulnerability reporting:
1. Go to the repository on GitHub
2. Click **Security** tab
3. Click **Report a vulnerability**

Include:
- Description of the vulnerability
- Steps to reproduce
- A sample PDF file if the issue involves PDF parsing (attach privately)
- Potential impact

You will receive a response within **72 hours**. If a fix is needed, a patched release will be published and you will be credited in the release notes unless you prefer to remain anonymous.

## Security Design

MiniPDF is a local desktop application. It:

- Makes **no network requests** of any kind
- Stores **no user data** remotely (settings live only in `%LocalAppData%\MiniPDF\`)
- Executes **no JavaScript** from PDF files (PDFium JS is disabled)
- Does **not** shell out to external processes
- Does **not** accept remote connections or expose any ports

### PDF Parsing

PDF files are parsed by [PDFium](https://pdfium.googlesource.com/pdfium/) (the same engine used in Google Chrome). Malformed or malicious PDFs that cause a parse error are caught and displayed as an error message — they cannot execute code or access the filesystem beyond what MiniPDF explicitly opens.

### Verifying Release Integrity

Every release includes a `SHA256SUMS.txt` file. Before running a downloaded `MiniPDF.exe`, verify it:

```powershell
# Download both MiniPDF.exe and SHA256SUMS.txt, then run:
$expected = (Get-Content SHA256SUMS.txt).Split(" ")[0]
$actual   = (Get-FileHash MiniPDF.exe -Algorithm SHA256).Hash
if ($expected -eq $actual) { "OK - file is genuine" } else { "MISMATCH - do not run this file" }
```
