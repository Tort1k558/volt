# Do the choices for a single game win over the general switch? A made-up game without a visible window, a hidden copy of Volt.
# Only looks whether a recording begins, so it works on a server without a graphics card, where no frames can be seen.
param([Parameter(Mandatory)][string]$Volt)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-profile"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\game" -Force | Out-Null
Copy-Item "$PSScriptRoot\fakegame\game.cs.txt" "$work\game\Program.cs"; Copy-Item "$PSScriptRoot\fakegame\game.csproj.txt" "$work\game\game.csproj"
dotnet build "$work\game\game.csproj" -c Release -v q --nologo | Out-Null
$game = (Get-ChildItem "$work\game\bin" -Recurse -Filter voltfakegame.exe | Select-Object -First 1).FullName
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'; $wrong = 0
foreach ($c in @(@('switch off, game on', 'false', 'true', $true), @('switch on, game off', 'true', 'false', $false), @('switch on, game says nothing', 'true', 'null', $true), @('switch off, game says nothing', 'false', 'null', $false))) {
    $app = "$work\app"; Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue; Copy-Item $Volt $app -Recurse; Set-Content "$app\portable.txt" ''; New-Item -ItemType Directory "$app\data" -Force | Out-Null
    [IO.File]::WriteAllText("$app\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordGames":' + $c[1] + ',"GameProfiles":{"VoltFakeGame":{"Record":' + $c[2] + ',"Note":"x"}},"AutoRecordIntroduced":true,"WelcomeDismissed":true,"ExtraGames":["voltfakegame"]}')
    $v = Start-Process "$app\Volt.exe" -PassThru -WindowStyle Hidden; Start-Sleep 20
    $g = Start-Process $game -ArgumentList '60', "$work\game.csv", 'x', 'x', 'many' -PassThru -WindowStyle Hidden; Start-Sleep 45
    # Number 1 is the rolling recording in the background, which always runs.
    $records = @(Get-ChildItem "$app\data" -Filter 'recording-*.log' | Where-Object Name -ne 'recording-1.log').Count -gt 0
    $background = Test-Path "$app\data\recording-1.log"; $lives = -not $v.HasExited -and -not $g.HasExited
    $ok = $lives -and $background -and $records -eq $c[3]; if (-not $ok) { $wrong++ }
    "$(if ($ok) { 'ok   ' } else { 'WRONG' }) $($c[0]): recorded $records, expected $($c[3]); Volt and the game run: $lives, background: $background"
    Stop-Process -Id $v.Id, $g.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 4
}
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
"$wrong wrong"