# Builds the portable release: Volt.exe as one compressed self-contained file (plus PresentMon and two trace helpers),
# zipped with a SHA-256 checksum; volt-cli.exe goes into a separate ZIP.
# Usage: pwsh build/publish.ps1 [-Version 0.1.0] [-Output artifacts]
param(
    [string]$Version = "0.1.0-alpha.1",
    [string]$Output = "artifacts"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root "$Output/Volt-$Version-win-x64"
$zip = Join-Path $root "$Output/Volt-$Version-win-x64.zip"
$cliDir = Join-Path $root "$Output/volt-cli-$Version-win-x64"
$cliZip = Join-Path $root "$Output/volt-cli-$Version-win-x64.zip"
# One compressed executable instead of ~300 runtime files; native libraries are unpacked to a cache on first start.
$single = @("-p:PublishSingleFile=true", "-p:EnableCompressionInSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
    # The single-file publish restore adds the trimming tasks package; it must not rewrite the committed lock files.
    "-p:RestorePackagesWithLockFile=false")

$numeric = $Version -replace '-.*$', ''

& (Join-Path $PSScriptRoot "fetch-presentmon.ps1")

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
if (Test-Path $cliDir) { Remove-Item $cliDir -Recurse -Force }
if (Test-Path $cliZip) { Remove-Item $cliZip -Force }

dotnet publish (Join-Path $root "src/Volt.Desktop/Volt.Desktop.csproj") `
    -c Release -r win-x64 --self-contained true @single `
    "-p:Version=$numeric" "-p:InformationalVersion=$Version" `
    -p:DebugType=none -p:GenerateDocumentationFile=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# Command-line companion for scripts and automation, in its own ZIP.
dotnet publish (Join-Path $root "tools/Volt.Probe/Volt.Probe.csproj") -c Release -r win-x64 --self-contained true @single `
    "-p:Version=$numeric" "-p:InformationalVersion=$Version" -p:DebugType=none -o $cliDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish (cli) failed" }
foreach ($file in "LICENSE", "THIRD_PARTY_NOTICES.md") { Copy-Item (Join-Path $root $file) $cliDir -ErrorAction SilentlyContinue }
Compress-Archive -Path "$cliDir/*" -DestinationPath $cliZip -CompressionLevel Optimal
$cliHash = (Get-FileHash $cliZip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content "$cliZip.sha256" "$cliHash  $(Split-Path -Leaf $cliZip)" -Encoding ascii

foreach ($file in "LICENSE", "THIRD_PARTY_NOTICES.md", "README.md", "README.ru.md", "CHANGELOG.md") {
    $source = Join-Path $root $file
    if (Test-Path $source) { Copy-Item $source $publish }
}

Compress-Archive -Path "$publish/*" -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content "$zip.sha256" "$hash  $(Split-Path -Leaf $zip)" -Encoding ascii
Write-Output "Package: $zip"
Write-Output "SHA-256: $hash"
