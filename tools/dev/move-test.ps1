# Moves a folder with the real FolderMover of one version, ends it by force at any moment and lets another version clean up. Then every
# file, stream and name has to be there, at the old path. Also as a user without administrator rights. On the servers of GitHub only.
# -Volt: folders with a published Volt; each is combined with each. -Rounds: how often for each pair and direction.
param([Parameter(Mandatory)][string[]]$Volt, [int]$Rounds = 12)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This ends programs in the middle of moving files and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $work = 'C:\t\volt-move'; New-Item -ItemType Directory $work -Force | Out-Null; $script:bad = 0
$code = @'
using System.Reflection; using Volt.Windows.Space;
typeof(FolderMover).GetField("AllowSameDrive", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, true);
try
{
    string said = args[0] switch { "move" => $"{FolderMover.Move(args[1], args[2], default)}", "back" => $"{FolderMover.Restore(args[1], args[2], default)}", _ => $"link {FolderMover.Recover(args[1], args[2])}" };
    Console.WriteLine("DONE " + said); return 0;
}
catch (Exception e) { Console.WriteLine($"{e.GetType().Name} {e.Message}"); return 1; }
'@
$tools = @{}
foreach ($v in $Volt) {
    $n = Split-Path $v -Leaf; $p = "$work\src-$n"; New-Item -ItemType Directory $p -Force | Out-Null; Set-Content "$p\Program.cs" $code
    "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained><AssemblyName>mv</AssemblyName></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$v\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$v\Volt.Core.dll</HintPath></Reference></ItemGroup></Project>" | Set-Content "$p\mv.csproj"
    $b = dotnet build "$p\mv.csproj" -c Release -v q --nologo -o "$work\$n" 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -First 5 | ForEach-Object Line; exit 1 }
    $tools[$n] = "$work\$n\mv.exe"
}
# ---- a folder with everything ----
$seed = "$work\seed"; New-Item -ItemType Directory "$seed\sub\deep", "$seed\empty" -Force | Out-Null; $r = New-Object Random 1
1..250 | ForEach-Object { $d = New-Object byte[] ($r.Next(1, 400000)); $r.NextBytes($d); [IO.File]::WriteAllBytes("$seed\sub\$_.bin", $d) }
Set-Content "$seed\sub\1.bin" 'note' -Stream note; 1..5 | ForEach-Object { New-Item -ItemType HardLink "$seed\sub\deep\name$_" -Target "$seed\sub\7.bin" | Out-Null }; (Get-Item "$seed\sub\9.bin").IsReadOnly = $true
function State($folder) {
    $l = [Collections.Generic.List[string]]::new()
    foreach ($f in Get-ChildItem -LiteralPath $folder -Recurse -Force -File -ErrorAction SilentlyContinue) { $l.Add($f.FullName.Substring($folder.Length) + ' ' + (Get-FileHash -LiteralPath $f.FullName).Hash + $(if ($f.Name -eq '1.bin' -and (Get-Content -LiteralPath $f.FullName -Stream note -ErrorAction SilentlyContinue) -eq 'note') { ' note' })) }
    ($l | Sort-Object) -join "`n"
}
$whole = State $seed; $plain = $whole -replace ' note', ''
function Clean { cmd /c "rmdir `"$work\home\x`" 2>nul"; Remove-Item "$work\home", "$work\away" -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\home", "$work\away" -Force | Out-Null; robocopy $seed "$work\home\x" /e /copy:dat /dcopy:dat /njh /njs /nfl /ndl | Out-Null }
$from = "$work\home\x"; $to = "$work\away\x"
foreach ($one in $tools.Keys) { foreach ($two in $tools.Keys) { foreach ($way in 'move', 'back') {
    Clean; if ($way -eq 'back') { & $tools[$one] move $from $to | Out-Null }
    $c = [Diagnostics.Stopwatch]::StartNew(); $o = & $tools[$one] $way $from $to; $takes = $c.ElapsedMilliseconds
    $seen = @{}; $lost = 0
    for ($i = 0; $i -lt $Rounds; $i++) {
        Clean; if ($way -eq 'back') { & $tools[$one] move $from $to | Out-Null }
        # More often near the end, where the names change.
        $at = if ($i % 2) { [int]($takes * (0.75 + 0.3 * $i / $Rounds)) } else { [int]($takes * (0.1 + 0.9 * $i / $Rounds)) }
        $p = Start-Process $tools[$one] -ArgumentList $way, $from, $to -PassThru -WindowStyle Hidden; Start-Sleep -Milliseconds $at; $ended = $p.HasExited; if (-not $ended) { $p.Kill(); $p.WaitForExit() }
        $said = "$(& $tools[$two] recover $from $to)"
        $now = State $from; $ok = ($now -replace ' note', '') -eq $plain; $note = $now -eq $whole
        $key = "$(if ($ended) { 'had ended' } else { 'killed' }), $($said -replace ':.*', ''): $(if ($ok) { 'all there' } else { 'NOT ALL THERE' })$(if ($ok -and -not $note) { ', stream lost' })"; $seen[$key]++
        if (-not $ok) { $elsewhere = @("$from.volt-old", $to, "$from.volt-back") | Where-Object { (Test-Path $_) -and ((State $_) -replace ' note', '') -eq $plain }; "   after $at of $takes ms: $said; whole copies elsewhere: $($elsewhere -join ', ')"; if (-not $elsewhere) { $lost++; $script:bad++ } }
    }
    "KILL $way by $one, cleaned up by ${two}: $(($seen.GetEnumerator() | ForEach-Object { "$($_.Value) x $($_.Key)" }) -join '; '); files lost in $lost"
} } }
# ---- without administrator rights ----
$name = 'volttrial'; $pass = 'Tr1al-' + [Guid]::NewGuid().ToString('N').Substring(0, 12); net user $name $pass /add | Out-Null; $cred = New-Object PSCredential $name, (ConvertTo-SecureString $pass -AsPlainText -Force)
foreach ($n in $tools.Keys) {
    Clean; icacls "$work\home" /inheritance:r /grant "${name}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /t /q | Out-Null; icacls "$work\away" /grant "*S-1-5-32-545:(OI)(CI)M" /q | Out-Null
    icacls "$from\sub\3.bin" /grant '*S-1-1-0:R' /q | Out-Null; icacls "$from\sub\4.bin" /setowner '*S-1-5-18' /q | Out-Null; icacls "$from\sub\5.bin" /inheritance:r /grant "${name}:R" /q | Out-Null
    function Who($p) { (icacls $p) -join ' ' -replace [regex]::Escape($p), '' -replace '\(I\)', '' -replace 'Successfully.*', '' -replace '\s+', ' ' }
    $files = 'sub\2.bin', 'sub\3.bin', 'sub\4.bin', 'sub\5.bin', 'sub'; $before = $files | ForEach-Object { Who "$from\$_" }
    foreach ($way in 'move', 'back') {
        $p = Start-Process $tools[$n] -ArgumentList $way, $from, $to -Credential $cred -LoadUserProfile -PassThru -WorkingDirectory 'C:\' -RedirectStandardOutput "$work\said.txt"; $null = $p.Handle; $p.WaitForExit(60000) | Out-Null
        $at = if ($way -eq 'move' -and $p.ExitCode -eq 0) { $to } else { $from }; $after = $files | ForEach-Object { Who "$at\$_" }
        $other = for ($i = 0; $i -lt $files.Count; $i++) { if ($before[$i] -ne $after[$i]) { "$($files[$i]): was [$($before[$i])] is [$($after[$i])]" } }
        "USER $way by ${n}: $((Get-Content "$work\said.txt") -join ' '); $(if ((State $from) -eq $whole) { 'all there' } else { 'NOT ALL THERE' }); rules $(if ($other) { 'CHANGED ' + ($other -join ' | ') } else { 'as before' })"
    }
}
net user $name /delete | Out-Null
"$script:bad lost"
