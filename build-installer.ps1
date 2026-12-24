param(
    [string]$Iscc = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$version = "5.0.0"
$publish = Join-Path $root "bin\Release\net11.0-windows\win-x64\publish"
$script = Join-Path $root "EmojiPicker.iss"
$dist = Join-Path $root "dist"
$setup = Join-Path $dist "EmojiPicker-Setup-$version.exe"
$portable = Join-Path $dist "EmojiPicker-Portable-$version.zip"

if (-not $Iscc) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 7\ISCC.exe"),
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 7\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 7\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
    )
    $Iscc = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    if (-not $Iscc) {
        $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if ($cmd) { $Iscc = $cmd.Source }
    }
}
if (-not $Iscc -or -not (Test-Path -LiteralPath $Iscc)) {
    throw "Inno Setup compiler (ISCC.exe) was not found. Install Inno Setup 7 or pass -Iscc with its path."
}
if (-not (Test-Path -LiteralPath (Join-Path $publish "EmojiPicker.exe"))) {
    throw "Published app was not found. Run: dotnet publish EmojiPicker.csproj -c Release -r win-x64 --self-contained true"
}

New-Item -ItemType Directory -Path $dist -Force | Out-Null
& $Iscc $script
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with exit code $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $setup)) { throw "Expected installer was not created: $setup" }

# Optional portable distribution: the complete self-contained publish folder, unchanged.
if (Test-Path -LiteralPath $portable) { Remove-Item -LiteralPath $portable -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($publish, $portable, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$portableHash = (Get-FileHash -LiteralPath $portable -Algorithm SHA256).Hash.ToLowerInvariant()
$sums = "$hash  $(Split-Path $setup -Leaf)`n$portableHash  $(Split-Path $portable -Leaf)"
Set-Content -LiteralPath (Join-Path $dist "SHA256SUMS.txt") -Value $sums -Encoding ascii -NoNewline

Write-Host ""
Write-Host "Installer : $setup"
Write-Host "Portable  : $portable"
Write-Host "SHA-256   : $hash"
Write-Host "Portable  : $portableHash"
