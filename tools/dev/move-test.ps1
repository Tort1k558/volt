# Moves a folder with the real FolderMover of one version, ends it by force at any moment and lets another version clean up. Then every
# file, stream and name has to be there, at the old path. Also as a user without administrator rights. On the servers of GitHub only.
# -Volt: folders with a published Volt; those whose name matches -Pairs are combined with each other. -Rounds: how often for each pair and direction.
param([Parameter(Mandatory)][string[]]$Volt, [int]$Rounds = 6, [string]$Pairs = '.')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This ends programs in the middle of moving files and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; $work = 'C:\t\volt-move'; New-Item -ItemType Directory $work -Force | Out-Null; $script:bad = 0
$code = @'
// mv move|back|recover <from> <to>, or mv write <file>. VOLT_END=swap|delete+<ms>: ends itself by force at that step. VOLT_AS=name:password: with the rights of that user.
using System.Diagnostics; using System.Reflection; using System.Runtime.InteropServices; using System.Security.Principal; using Microsoft.Win32.SafeHandles; using Volt.Windows.Space;
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LogonUserW(string name, string domain, string password, int type, int provider, out SafeAccessTokenHandle token);
static void Set(string field, object value) => typeof(FolderMover).GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);
int Work()
{
    try
    {
        Set("AllowSameDrive", true);
        string end = Environment.GetEnvironmentVariable("VOLT_END") ?? "";
        if (end == "swap") Set("BeforeSwap", (Action)(() => Process.GetCurrentProcess().Kill()));
        // The names change within a few milliseconds after the copy is verified.
        if (end.StartsWith("swap+")) Set("BeforeSwap", (Action)(() => End(end)));
        if (end.StartsWith("delete+")) Set("BeforeDelete", (Action)(() => End(end)));
        static void End(string e) { var c = Stopwatch.StartNew(); double ms = double.Parse(e.Split('+')[1], System.Globalization.CultureInfo.InvariantCulture); new Thread(() => { while (c.Elapsed.TotalMilliseconds < ms) { } Process.GetCurrentProcess().Kill(); }) { Priority = ThreadPriority.Highest }.Start(); }
        if (args[0] == "write") { File.AppendAllText(args[1], "!"); Console.WriteLine("DONE written"); return 0; }
        string said = args[0] switch { "move" => $"{FolderMover.Move(args[1], args[2], default)}", "back" => $"{FolderMover.Restore(args[1], args[2], default)}", _ => $"link {FolderMover.Recover(args[1], args[2])}" };
        Console.WriteLine("DONE " + said); return 0;
    }
    catch (Exception e) { Console.WriteLine($"{e.GetType().Name} {e.Message}"); return 1; }
}
if (Environment.GetEnvironmentVariable("VOLT_AS") is not { Length: > 0 } user) return Work();
if (!LogonUserW(user.Split(':')[0], ".", user.Split(':')[1], 2, 0, out var token)) { Console.WriteLine($"no logon: {Marshal.GetLastWin32Error()}"); return 2; }
return WindowsIdentity.RunImpersonated(token, Work);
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
$paired = @($tools.Keys | Where-Object { $_ -match $Pairs })
foreach ($one in $paired) { foreach ($two in $paired) { foreach ($way in 'move', 'back') {
    Clean; if ($way -eq 'back') { & $tools[$one] move $from $to | Out-Null }
    $c = [Diagnostics.Stopwatch]::StartNew(); $o = & $tools[$one] $way $from $to; $takes = $c.ElapsedMilliseconds
    $seen = @{}; $lost = 0
    $exact = @('swap') + (1, 2, 4, 7, 11, 16, 25 | ForEach-Object { "swap+$_" }) + $(if ($way -eq 'move') { 0, 3, 10, 20 | ForEach-Object { "delete+$_" } })
    for ($i = 0; $i -lt $Rounds + $exact.Count; $i++) {
        Clean; if ($way -eq 'back') { & $tools[$one] move $from $to | Out-Null }
        # More often near the end, where the names change.
        $at = if ($i % 2) { [int]($takes * (0.75 + 0.3 * $i / $Rounds)) } else { [int]($takes * (0.1 + 0.9 * $i / $Rounds)) }
        $env:VOLT_END = if ($i -ge $Rounds) { $exact[$i - $Rounds] } else { '' }; $p = Start-Process $tools[$one] -ArgumentList $way, $from, $to -PassThru -WindowStyle Hidden; $null = $p.Handle
        if ($env:VOLT_END) { $p.WaitForExit(); $ended = $p.ExitCode -eq 0; $at = $env:VOLT_END } else { Start-Sleep -Milliseconds $at; $ended = $p.HasExited; if (-not $ended) { $p.Kill(); $p.WaitForExit() } }; $env:VOLT_END = ''
        $left = "$(if (Test-Path "$from.volt-old") { 'old ' })$(if (Test-Path "$from.volt-back") { 'back ' })$(if (-not (Test-Path $from)) { 'no folder ' })"
        $said = "$(& $tools[$two] recover $from $to)"
        $now = State $from; $ok = ($now -replace ' note', '') -eq $plain; $note = $now -eq $whole
        $key = "$(if ($ended) { 'had ended' } else { 'killed' }) $left, $($said -replace ':.*', ''): $(if ($ok) { 'all there' } else { 'NOT ALL THERE' })$(if ($ok -and -not $note) { ', stream lost' })"; $seen[$key]++
        if (-not $ok) { $elsewhere = @("$from.volt-old", $to, "$from.volt-back") | Where-Object { (Test-Path $_) -and ((State $_) -replace ' note', '') -eq $plain }; "   after $at of $takes ms: $said; whole copies elsewhere: $($elsewhere -join ', ')"; if (-not $elsewhere) { $lost++; $script:bad++ } }
    }
    "KILL $way by $one, cleaned up by ${two}: $(($seen.GetEnumerator() | ForEach-Object { "$($_.Value) x $($_.Key)" }) -join '; '); files lost in $lost"
} } }
# ---- who may do what afterwards ----
$name = 'volttrial'; $pass = 'Tr1al-' + [Guid]::NewGuid().ToString('N').Substring(0, 12); New-LocalUser $name -Password (ConvertTo-SecureString $pass -AsPlainText -Force) | Out-Null; Add-LocalGroupMember -SID S-1-5-32-545 -Member $name -ErrorAction SilentlyContinue
function Who($p) { ((icacls $p) -join ' ' -replace [regex]::Escape($p), '' -replace '\(I\)', '' -replace 'Successfully.*', '' -replace '\s+', ' ').Trim() }
function As($tool, $arguments) { $env:VOLT_AS = "${name}:$pass"; $o = "$(& $tool @arguments)"; $env:VOLT_AS = ''; $o }
foreach ($n in $tools.Keys) {
    # Volt without administrator rights, in the folder of this user.
    Clean; icacls "$work\home" /inheritance:r /grant "${name}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /q | Out-Null; icacls "$work\home\*" /reset /t /q | Out-Null; icacls "$work\away" /grant '*S-1-5-32-545:(OI)(CI)M' /q | Out-Null
    icacls "$from\sub\3.bin" /grant '*S-1-1-0:R' /q | Out-Null; icacls "$from\sub\4.bin" /setowner '*S-1-5-18' /q | Out-Null; icacls "$from\sub\5.bin" /inheritance:r /grant "${name}:R" '*S-1-5-32-544:F' /q | Out-Null; icacls "$from\sub\6.bin" /deny '*S-1-5-32-546:R' /q | Out-Null
    $files = 'sub\2.bin', 'sub\3.bin', 'sub\4.bin', 'sub\5.bin', 'sub\6.bin', 'sub'; $before = $files | ForEach-Object { Who "$from\$_" }
    foreach ($way in 'move', 'back') {
        $said = As $tools[$n] @($way, $from, $to); $at = if ($way -eq 'move' -and $said -like 'DONE*') { $to } else { $from }; $after = $files | ForEach-Object { Who "$at\$_" }
        $other = for ($i = 0; $i -lt $files.Count; $i++) { if ($before[$i] -ne $after[$i]) { "$($files[$i]): was [$($before[$i])] is [$($after[$i])]" } }
        "USER $way by ${n}: $said; $(if ((State $from) -eq $whole) { 'all there' } else { 'NOT ALL THERE' }); rules $(if ($other) { 'CHANGED ' + ($other -join ' | ') } else { 'as before' })"
    }
    # Volt with them, in a folder as in C:\ProgramData: all may read, and whoever makes a file may change it.
    Clean; icacls "$work\home" /inheritance:r /grant '*S-1-5-32-545:(OI)(CI)(RX,WD)' '*S-1-3-0:(OI)(CI)(IO)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /q | Out-Null; icacls "$work\home\*" /reset /t /q | Out-Null
    $made = As $tools[$n] @('write', "$from\mine.txt"); $again = As $tools[$n] @('write', "$from\mine.txt"); $rules = Who "$from\mine.txt"
    $said = "$(& $tools[$n] move $from $to)"; $then = As $tools[$n] @('write', "$from\mine.txt")
    "MAKER by ${n}: made $made, changed $again; $said; changes it after the move: $then; was [$rules] is [$(Who "$to\mine.txt")]"
}
net user $name /delete | Out-Null
"$script:bad lost"
