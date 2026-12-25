# Downloads the pinned Intel PresentMon console build (MIT licence) into third_party/presentmon and checks its hash.
# The desktop project copies it next to Volt.exe (presentmon\PresentMon.exe) when it exists.
$ErrorActionPreference = "Stop"
$version = "2.6.1"
$sha256 = "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A"
$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root "third_party/presentmon"
$target = Join-Path $dir "PresentMon.exe"
New-Item -ItemType Directory -Force $dir | Out-Null
if ((Test-Path $target) -and ((Get-FileHash $target -Algorithm SHA256).Hash -eq $sha256)) { Write-Output "PresentMon $version already present"; return }
$url = "https://github.com/GameTechDev/PresentMon/releases/download/v$version/PresentMon-$version-x64.exe"
# A server that is overloaded for a moment must not end the build of a release.
function Get-File([string]$from, [string]$to) {
    for ($i = 1; ; $i++) {
        try { Invoke-WebRequest $from -OutFile $to -UseBasicParsing; return }
        catch { if ($i -ge 5) { throw }; Write-Host "Attempt $i failed: $($_.Exception.Message)"; Start-Sleep (5 * $i) }
    }
}

Get-File $url $target
$actual = (Get-FileHash $target -Algorithm SHA256).Hash
if ($actual -ne $sha256) { Remove-Item $target; throw "PresentMon hash mismatch: $actual" }
Get-File "https://raw.githubusercontent.com/GameTechDev/PresentMon/v$version/LICENSE.txt" (Join-Path $dir "LICENSE.txt")
Write-Output "PresentMon $version downloaded"
