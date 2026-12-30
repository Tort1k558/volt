# Installs one build with winget, lets it look for updates, then updates and removes it with winget, for one user and for everybody.
# For a server only: it installs programs. -Old has to be called older than the newest release on GitHub, or Volt finds no update.
# Usage: winget-test.ps1 -Old 1.0.0-beta.29 -New 1.0.0-beta.99 [-Packages artifacts] [-Shots C:\shots]
param([Parameter(Mandatory)][string]$Old, [Parameter(Mandatory)][string]$New, [string]$Packages = "$PSScriptRoot\..\..\artifacts", [string]$Shots = 'C:\shots')
$env:VOLT_NO_ELEVATE = '1'; $script:wrong = 0; $id = 'Tort1k558.Volt'
function Check([bool]$ok, [string]$what) { if ($ok) { "  ok     $what" } else { $script:wrong++; "  WRONG  $what" } }
$site = Start-Process python -ArgumentList '-m', 'http.server', '8077', '--bind', '127.0.0.1', '-d', (Resolve-Path $Packages).Path -PassThru -WindowStyle Hidden; Start-Sleep 3
foreach ($v in $Old, $New) {
    New-Item -ItemType Directory "$Shots\m-$v" -Force | Out-Null; $zip = "Volt-$v-win-x64.zip"
    foreach ($f in Get-ChildItem "$PSScriptRoot\..\..\packaging\winget" -Filter *.yaml) {
        $t = [IO.File]::ReadAllText($f.FullName) -replace '(?m)^PackageVersion: .*$', "PackageVersion: $v" -replace '(?m)^(\s*InstallerUrl: ).*$', "`${1}http://127.0.0.1:8077/$zip" -replace '(?m)^(\s*InstallerSha256: ).*$', "`${1}$((Get-FileHash "$Packages\$zip").Hash)"
        [IO.File]::WriteAllText("$Shots\m-$v\$($f.Name)", $t)
    }
}
winget settings --enable LocalManifestFiles | Out-Null
$quiet = '--accept-source-agreements', '--disable-interactivity'
foreach ($scope in 'user', 'machine') {
    "=== $scope"
    $root = if ($scope -eq 'user') { "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" } else { "$env:ProgramFiles\WinGet\Packages" }
    winget install --manifest "$Shots\m-$Old" --scope $scope --accept-package-agreements @quiet | Out-Null; Check ($LASTEXITCODE -eq 0) "installed ($LASTEXITCODE)"
    $exe = (Get-ChildItem $root -Recurse -Filter Volt.exe -ErrorAction SilentlyContinue | Select-Object -First 1).FullName; "  $exe"
    if (-not $exe) { Check $false 'found nothing'; continue }
    $before = (Get-FileHash $exe).Hash; $o = "$Shots\$scope"
    # Not by Start-Process: Windows would ask about the unknown publisher.
    $i = New-Object Diagnostics.ProcessStartInfo $exe, "--snapshot=$o --snapshot-pages=overview --snapshot-wait=500 --snapshot-update --lang=en"; $i.UseShellExecute = $false
    $p = [Diagnostics.Process]::Start($i); if (-not $p.WaitForExit(240000)) { $p.Kill() }
    $said = Get-Content "$o\update.txt" -Raw -ErrorAction SilentlyContinue
    Check ($said -match "winget upgrade $id") "the update leads to winget: $said"
    Check ((Get-FileHash $exe).Hash -eq $before -and -not (Test-Path "$(Split-Path $exe)\.volt-update")) 'the program has not replaced itself'
    # Many people never close Volt: the update has to fail as a whole then, and not take half of the files away.
    $files = @(Get-ChildItem (Split-Path $exe) -Recurse -File).Count; $env:VOLT_START_MINIMIZED = '1'
    $i = New-Object Diagnostics.ProcessStartInfo $exe; $i.UseShellExecute = $false; $p = [Diagnostics.Process]::Start($i); Start-Sleep 15
    winget upgrade --manifest "$Shots\m-$New" --scope $scope --accept-package-agreements @quiet | Select-Object -Last 2
    Check ($LASTEXITCODE -ne 0 -and -not $p.HasExited -and @(Get-ChildItem (Split-Path $exe) -Recurse -File).Count -eq $files) "while Volt runs nothing is removed: $(@(Get-ChildItem (Split-Path $exe) -Recurse -File).Count) of $files files"
    if (-not $p.HasExited) { $p.Kill() }; Remove-Item Env:VOLT_START_MINIMIZED; Start-Sleep 3
    winget upgrade --manifest "$Shots\m-$New" --scope $scope --accept-package-agreements @quiet | Select-Object -Last 2; Check ($LASTEXITCODE -eq 0) "winget updates it ($LASTEXITCODE)"
    $now = (Get-ChildItem $root -Recurse -Filter Volt.exe -ErrorAction SilentlyContinue | Select-Object -First 1).VersionInfo.ProductVersion; Check ($now -like "$New*") "now it is $now"
    winget uninstall --manifest "$Shots\m-$New" --scope $scope @quiet | Select-Object -Last 2; Check ($LASTEXITCODE -eq 0 -and -not (Test-Path $exe)) "winget removes it ($LASTEXITCODE)"
}
Stop-Process -Id $site.Id -Force
"$script:wrong wrong"
