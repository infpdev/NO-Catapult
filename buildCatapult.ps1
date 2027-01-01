# buildCatapult.ps1
# Runs `dotnet build`, then prints the SHA-256 of the built DLL.
# Usage:  .\buildCatapult.ps1

$ErrorActionPreference = "Stop"

# 1. Build
Write-Host ""
Write-Host "=== dotnet build ===" -ForegroundColor Cyan
dotnet build
if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed." -ForegroundColor Red
    exit $LASTEXITCODE
}

# 2. Hash the copied DLL
$dll = "C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option\BepInEx\plugins\Catapult.dll"

if (-not (Test-Path $dll)) {
    Write-Host "DLL not found at: $dll" -ForegroundColor Red
    Write-Host "The CopyToPlugins target may not have run. Check the build output above."
    exit 1
}

$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $stream = [System.IO.File]::OpenRead($dll)
    try {
        $bytes = $sha.ComputeHash($stream)
        $hash = ([System.BitConverter]::ToString($bytes) -replace "-", "").ToLowerInvariant()
    } finally {
        $stream.Dispose()
    }
} finally {
    $sha.Dispose()
}

Write-Host ""
Write-Host "=== SHA-256 ===" -ForegroundColor Cyan
Write-Host $hash
Write-Host ""