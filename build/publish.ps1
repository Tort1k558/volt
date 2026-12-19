# Builds the portable release: a self-contained x64 folder, zipped, with a SHA-256 checksum.
# Usage: pwsh build/publish.ps1 [-Version 0.1.0] [-Output artifacts]
param(
    [string]$Version = "0.1.0-alpha.1",
    [string]$Output = "artifacts"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root "$Output/Volt-$Version-win-x64"
$zip = Join-Path $root "$Output/Volt-$Version-win-x64.zip"

$numeric = $Version -replace '-.*$', ''

& (Join-Path $PSScriptRoot "fetch-presentmon.ps1")

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }

dotnet publish (Join-Path $root "src/Volt.Desktop/Volt.Desktop.csproj") `
    -c Release -r win-x64 --self-contained true `
    "-p:Version=$numeric" "-p:InformationalVersion=$Version" `
    -p:DebugType=none -p:GenerateDocumentationFile=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# Command-line companion: volt-cli.exe next to Volt.exe (framework-dependent on the bundled runtime is not possible,
# so it is published self-contained into the same folder and shares the runtime files).
dotnet publish (Join-Path $root "tools/Volt.Probe/Volt.Probe.csproj") -c Release -r win-x64 --self-contained true `
    "-p:Version=$numeric" "-p:InformationalVersion=$Version" -p:DebugType=none -o $publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish (cli) failed" }

foreach ($file in "LICENSE", "THIRD_PARTY_NOTICES.md", "README.md", "README.ru.md", "CHANGELOG.md") {
    $source = Join-Path $root $file
    if (Test-Path $source) { Copy-Item $source $publish }
}

Compress-Archive -Path "$publish/*" -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content "$zip.sha256" "$hash  $(Split-Path -Leaf $zip)" -Encoding ascii
Write-Output "Package: $zip"
Write-Output "SHA-256: $hash"
