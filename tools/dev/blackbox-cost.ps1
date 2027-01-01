# What does it cost that the black box records the calls of drivers? The same light game draws all the time with the same work for every
# picture; beside it the black box records with them, without them, or not at all, in turns, and with traffic that makes drivers work.
# -Rate: MB/s of each of the three downloads; without a limit they swing so much that nothing can be compared.
# On the servers of GitHub only. -Cli: folder with volt-cli.exe. Ends by itself after -Minutes.
param([Parameter(Mandatory)][string]$Cli, [int]$Rounds = 4, [int]$Look = 24, [int]$Ring = 64, [string[]]$Loads = @('quiet', 'network', 'drive'), [int]$Rate = 25, [int]$Minutes = 45)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This loads the PC on purpose and runs on the servers of GitHub only.' }
$until = (Get-Date).AddMinutes($Minutes); $here = Split-Path $MyInvocation.MyCommand.Path; $work = 'C:\t\volt-box-cost'; New-Item -ItemType Directory "$work\game" -Force | Out-Null
$source = [IO.File]::ReadAllText("$here\sensor-cost.ps1"); $from = $source.IndexOf("@'") + 2; Set-Content "$work\game\Program.cs" $source.Substring($from, $source.IndexOf("'@ | Set-Content", $from) - $from).Trim() -Encoding utf8
Copy-Item "$here\fakegame\game.csproj.txt" "$work\game\game.csproj"; $b = dotnet build "$work\game\game.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -First 4 | ForEach-Object Line; exit 1 }
$exe = (Get-ChildItem "$work\game\bin" -Recurse -Filter voltfakegame.exe | Select-Object -First 1).FullName
Add-Type 'using System; using System.Runtime.InteropServices; public static class Busy { [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user); public static double[] Now() { long i, k, u; GetSystemTimes(out i, out k, out u); return new double[] { i / 1e7, (k + u) / 1e7 }; } }'
$hz = [Diagnostics.Stopwatch]::Frequency; $url = 'https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.100/dotnet-sdk-10.0.100-win-x64.zip'
foreach ($load in $Loads) {
    if ((Get-Date) -gt $until) { "no time left for $load"; break }
    $jobs = @(switch ($load) {
        'network' { 1..3 | ForEach-Object { Start-Process cmd.exe "/c for /l %i in (1,1,400) do curl.exe -s --limit-rate ${Rate}M -o NUL $url" -PassThru -WindowStyle Hidden } }
        'drive' { $f = [IO.File]::Create("$work\big.bin"); $p = New-Object byte[] (4MB); (New-Object Random 1).NextBytes($p); 1..300 | ForEach-Object { $f.Write($p, 0, $p.Length) }; $f.Close()
            Start-Process powershell.exe "-NoProfile -Command `"`$b = New-Object byte[] 65536; `$r = New-Object Random 2; while (`$true) { `$f = New-Object IO.FileStream('$work\big.bin', 'Open', 'Read', 'ReadWrite', 4096, 0x20000000); 1..2000 | %{ `$f.Position = `$r.Next(0, 19000) * 65536; [void]`$f.Read(`$b, 0, 65536) }; `$f.Close() }`"" -PassThru -WindowStyle Hidden }
    })
    $seconds = 15 + $Rounds * 3 * ($Look + 8); Remove-Item "$work\frames.csv" -ErrorAction SilentlyContinue
    $g = Start-Process $exe -ArgumentList "$seconds", "$work\frames.csv" -PassThru -WindowStyle Hidden; $null = $g.Handle; Start-Sleep 6; $marks = @(); $said = @()
    foreach ($r in 1..$Rounds) { foreach ($n in 0..2) { $kind = ('none', 'without', 'with')[($n + $r) % 3]; $h = $null
        if ($kind -ne 'none') { $h = Start-Process "$Cli\volt-cli.exe" -ArgumentList 'blackbox', 'hold', ($Look + 2), $kind, $Ring -PassThru -WindowStyle Hidden -RedirectStandardOutput "$work\hold.txt" }
        Start-Sleep 2; $a = [Diagnostics.Stopwatch]::GetTimestamp(); $c = [Busy]::Now(); $n0 = (Get-NetAdapterStatistics | Measure-Object ReceivedBytes -Maximum).Maximum; Start-Sleep ($Look - 1); $e = [Busy]::Now(); $net = ((Get-NetAdapterStatistics | Measure-Object ReceivedBytes -Maximum).Maximum - $n0) / ($Look - 1) / 1MB
        $marks += [pscustomobject]@{ Kind = $kind; A = $a; B = [Diagnostics.Stopwatch]::GetTimestamp(); Busy = 100 - 100 * ($e[0] - $c[0]) / ($e[1] - $c[1]); Net = $net }
        if ($h) { if (-not $h.WaitForExit(40000)) { $h.Kill(); $said += "$kind did not end" } else { $said += Get-Content "$work\hold.txt" } } else { Start-Sleep 3 } } }
    if (-not $g.WaitForExit(120000)) { $g.Kill() }; $jobs | ForEach-Object { taskkill.exe /f /t /pid $_.Id 2>$null | Out-Null }
    $frames = [IO.File]::ReadAllLines("$work\frames.csv") | ForEach-Object { $p = $_.Split(';'); , @([long]$p[0], (([long]$p[1] - [long]$p[0]) * 1000.0 / $hz)) }
    "== $load"
    foreach ($m in $marks) { $t = @($frames | Where-Object { $_[0] -ge $m.A -and $_[0] -lt $m.B } | ForEach-Object { $_[1] } | Sort-Object); $m | Add-Member Mean ($t | Measure-Object -Average).Average; $m | Add-Member P99 $t[[int]($t.Count * 0.99)]; $m | Add-Member Long (@($t | Where-Object { $_ -gt $t[[int]($t.Count / 2)] * 2.5 }).Count * 60 / ($Look - 1)) }
    foreach ($kind in 'none', 'without', 'with') { $x = @($marks | Where-Object Kind -eq $kind); function Line($what) { ($x | ForEach-Object { $_.$what.ToString('0.000') }) -join ' ' }
        "COST $load, $($kind.PadRight(7)): mean frame $([Math]::Round(($x | Measure-Object Mean -Average).Average, 3)) ms ($(Line 'Mean')); 99 % $([Math]::Round(($x | Measure-Object P99 -Average).Average, 2)) ms; long ones per minute $([Math]::Round(($x | Measure-Object Long -Average).Average)); whole processor $([Math]::Round(($x | Measure-Object Busy -Average).Average, 1)) % ($(Line 'Busy')); received $([Math]::Round(($x | Measure-Object Net -Average).Average, 1)) MB/s" }
    $said
}
