# Dot-sourced by everything here that loads the PC: ends the script while somebody is playing.
# Written after builds, downloads and a measuring copy of Volt had run for more than an hour next to a game.
# A game is a program in the folder of a game store, or one on Windows' own list of games. The second part was added after
# Minecraft had been missed for an hour: it lies in no such folder. Set VOLT_BENCH_ANYWAY=1 to go on all the same.
$known = @(Get-ChildItem HKCU:\System\GameConfigStore\Children -ErrorAction SilentlyContinue | ForEach-Object { (Get-ItemProperty $_.PSPath).MatchedExeFullPath } | Where-Object { $_ })
$ordinary = 'explorer', 'chrome', 'msedge', 'msedgewebview2', 'firefox', 'opera', 'brave', 'vivaldi', 'browser', 'Discord', 'Telegram', 'Spotify', 'obs64', 'vlc', 'Code', 'Volt', 'wallpaper32', 'wallpaper64', 'steam', 'steamwebhelper'
$playing = Get-Process -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and $ordinary -notcontains $_.ProcessName -and ($known -contains $_.Path -or
    $_.Path -match '\\(steamapps\\common|Epic Games|GOG Galaxy\\Games|GOG Games|XboxGames|Riot Games|EA Games|Ubisoft Game Launcher\\games|Battle\.net\\Games)\\' -and
    $_.Path -notmatch '\\(Launcher|Epic Online Services|Riot Client|Steamworks Shared|wallpaper_engine)\\')
} | Select-Object -ExpandProperty ProcessName -Unique
if ($playing -and $env:VOLT_BENCH_ANYWAY -ne '1') {
    # Not "exit": in a dot-sourced file that ends only this file, and the script behind it goes on.
    throw "A game is running ($($playing -join ', ')): not now."
}
# Somebody's own build or render is as good a reason: added after Volt had been compiled for half an hour next to a large build.
# The servers of GitHub belong to nobody, and there the step before may still be busy.
if ($env:VOLT_BENCH_ANYWAY -ne '1' -and $env:GITHUB_ACTIONS -ne 'true') {
    $load = (1..3 | ForEach-Object { if ($_ -gt 1) { Start-Sleep -Milliseconds 700 }; (Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction SilentlyContinue).PercentProcessorTime } | Measure-Object -Average).Average
    if ($load -ge 50) { throw "The PC is busy, processor at $([int]$load) %: not now." }
}