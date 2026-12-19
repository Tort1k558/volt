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
Invoke-WebRequest $url -OutFile $target -UseBasicParsing
$actual = (Get-FileHash $target -Algorithm SHA256).Hash
if ($actual -ne $sha256) { Remove-Item $target; throw "PresentMon hash mismatch: $actual" }
Invoke-WebRequest "https://raw.githubusercontent.com/GameTechDev/PresentMon/v$version/LICENSE.txt" -OutFile (Join-Path $dir "LICENSE.txt") -UseBasicParsing
Write-Output "PresentMon $version downloaded"
