# Dot-sourced by everything here that loads the PC: ends the script while somebody is playing.
# Written after builds, downloads and a measuring copy of Volt had run for more than an hour next to a game.
# A game is a program in the folder of a game store. Set VOLT_BENCH_ANYWAY=1 to go on all the same.
$playing = Get-Process -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -match '\\(steamapps\\common|Epic Games|GOG Galaxy\\Games|GOG Games|XboxGames|Riot Games|EA Games|Ubisoft Game Launcher\\games|Battle\.net\\Games)\\' -and
    $_.Path -notmatch '\\(Launcher|Epic Online Services|Riot Client|Steamworks Shared|wallpaper_engine)\\'
} | Select-Object -ExpandProperty ProcessName -Unique
if ($playing -and $env:VOLT_BENCH_ANYWAY -ne '1') {
    # Not "exit": in a dot-sourced file that ends only this file, and the script behind it goes on.
    throw "A game is running ($($playing -join ', ')): not now."
}
