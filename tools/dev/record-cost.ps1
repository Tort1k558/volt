# What does a game lose while Volt records it? Needs administrator rights.
# One light game without a window draws all the time with the same work for every picture. Next to it Volt is started and
# ended again and again; stretches without Volt lie between all others, so other programs disturb every kind alike.
param([Parameter(Mandatory)][string]$Volt, [int]$Rounds = 4, [int]$Quiet = 20, [int]$Settle = 25, [int]$Look = 30, [string]$Log = "$env:TEMP\volt-record-cost.log")
. "$PSScriptRoot\quiet.ps1"
$here = Split-Path $MyInvocation.MyCommand.Path; $work = "$env:TEMP\volt-record-cost"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item $Log -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\game" -Force | Out-Null
$source = [IO.File]::ReadAllText("$here\sensor-cost.ps1"); $from = $source.IndexOf("@'") + 2; $code = $source.Substring($from, $source.IndexOf("'@ | Set-Content", $from) - $from).Trim()
Set-Content "$work\game\Program.cs" $code -Encoding utf8; Copy-Item "$here\fakegame\game.csproj.txt" "$work\game\game.csproj"
$b = dotnet build "$work\game\game.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -First 4 | ForEach-Object Line | Set-Content $Log; exit 1 }
$exe = (Get-ChildItem "$work\game\bin" -Recurse -Filter voltfakegame.exe | Select-Object -First 1).FullName
Copy-Item $Volt "$work\volt" -Recurse; Set-Content "$work\volt\portable.txt" ''
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'; $marks = @()
function Now { [Diagnostics.Stopwatch]::GetTimestamp() }
$seconds = 10 + $Rounds * 2 * ($Quiet + $Settle + $Look + 6) + $Quiet
$g = Start-Process $exe -ArgumentList "$seconds", "$work\frames.csv" -PassThru -WindowStyle Hidden; $null = $g.Handle; Start-Sleep 5
for ($r = 0; $r -lt $Rounds; $r++) {
    foreach ($kind in $(if ($r % 2) { 'plain', 'full' } else { 'full', 'plain' })) {
        $a = Now; Start-Sleep $Quiet; $marks += "quiet;$a;$(Now)"
        Remove-Item "$work\volt\data" -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\volt\data" -Force | Out-Null
        [IO.File]::WriteAllText("$work\volt\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordIntroduced":true,"WelcomeDismissed":true,"BlackBoxInGames":' + $(if ($kind -eq 'full') { 'true' } else { 'false' }) + ',"ExtraGames":["voltfakegame"]}')
        $v = Start-Process "$work\volt\Volt.exe" -PassThru -WindowStyle Hidden; $null = $v.Handle; Start-Sleep $Settle; $v.Refresh(); $c = $v.TotalProcessorTime.TotalSeconds
        $a = Now; Start-Sleep $Look; $e = Now; $v.Refresh(); $pm = Get-CimInstance Win32_Process -Filter "Name='PresentMon.exe' AND ParentProcessId=$($v.Id)"
        $marks += "$kind;$a;$e;$([Math]::Round(($v.TotalProcessorTime.TotalSeconds - $c) / $Look * 100, 1));$([bool]$pm)"
        if ($pm) { Stop-Process -Id $pm.ProcessId -Force -ErrorAction SilentlyContinue }; Stop-Process -Id $v.Id -Force; Start-Sleep 1; logman stop Volt_BlackBox -ets 2>$null | Out-Null; logman query -ets | Select-String 'Volt\S*|PresentMon\S*' | ForEach-Object { logman stop $_.Matches[0].Value -ets 2>$null | Out-Null }; Start-Sleep 4
    }
}
$g.WaitForExit(); $marks | Set-Content "$work\marks.csv"
Add-Type -TypeDefinition @'
using System; using System.IO; using System.Linq; using System.Collections.Generic; using System.Globalization;
public static class RecordCost {
  public static string[] Look(string frames, string marks, long hz) {
    var f = File.ReadLines(frames).Select(l => l.Split(';')).Select(p => new { At = long.Parse(p[0]), Ms = (long.Parse(p[1]) - long.Parse(p[0])) * 1000.0 / hz }).ToList(); var o = new List<string>();
    var m = File.ReadLines(marks).Select(l => l.Split(';')).Select(p => { long a = long.Parse(p[1]), b = long.Parse(p[2]); var t = f.Where(x => x.At >= a && x.At < b).Select(x => x.Ms).OrderBy(x => x).ToArray();
      return new { Kind = p[0], Mid = t[t.Length / 2], Avg = t.Average(), P99 = t[(int)(t.Length * 0.99)], Long = t.Count(x => x > t[t.Length / 2] * 2.5) * 60.0 / ((b - a) / (double)hz), Cpu = p.Length > 3 ? p[3] : "", Pm = p.Length > 4 ? p[4] : "" }; }).ToList();
    for (int i = 0; i < m.Count; i++) o.Add(string.Format(CultureInfo.InvariantCulture, "{0,-6} median {1:0.000} ms, mean {2:0.000}, 99 % {3:0.00}, long ones per minute {4:0}{5}", m[i].Kind, m[i].Mid, m[i].Avg, m[i].P99, m[i].Long, m[i].Cpu == "" ? "" : ", Volt " + m[i].Cpu + " % of one core, recording " + m[i].Pm));
    foreach (var k in new[] { "full", "plain" }) { var d = new List<double[]>(); for (int i = 1; i < m.Count; i++) if (m[i].Kind == k) { var before = m[i - 1]; var after = i + 1 < m.Count ? m[i + 1] : before; d.Add(new[] { m[i].Mid / ((before.Mid + after.Mid) / 2) - 1, m[i].Avg / ((before.Avg + after.Avg) / 2) - 1, m[i].P99 / ((before.P99 + after.P99) / 2) - 1 }); }
      o.Add(k + " against the quiet stretches around it: median " + string.Join(" ", d.Select(x => (x[0] * 100).ToString("+0.0;-0.0", CultureInfo.InvariantCulture))) + " %; mean " + string.Join(" ", d.Select(x => (x[1] * 100).ToString("+0.0;-0.0", CultureInfo.InvariantCulture))) + " %; 99 % " + string.Join(" ", d.Select(x => (x[2] * 100).ToString("+0.0;-0.0", CultureInfo.InvariantCulture))) + " %"); }
    return o.ToArray();
  } }
'@
[RecordCost]::Look("$work\frames.csv", "$work\marks.csv", [Diagnostics.Stopwatch]::Frequency) | Set-Content $Log -Encoding utf8
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
