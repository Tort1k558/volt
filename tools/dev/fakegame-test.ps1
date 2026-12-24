# A game without a window that is held up by a known culprit, recorded by a real Volt. Needs administrator rights.
# -Starve <seconds>: PresentMon is halted in the middle, as if the game left it no processor time; no frame may get lost.
# -Library: nobody tells Volt about the game; it has to recognise it by its folder and its (off-screen) window.
# Shows whether the black box names the right cause and whether saving the trace disturbs the game itself.
param([Parameter(Mandatory)][string]$Volt, [Parameter(Mandatory)][string]$Python, [int]$Seconds = 190, [string]$Work = "$env:TEMP\volt-fakegame", [string]$Settings = '', [int]$Starve = 0, [switch]$Library)
. "$PSScriptRoot\quiet.ps1"
$here = "$(Split-Path $MyInvocation.MyCommand.Path)\fakegame"; $log = "$Work.log"
Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue
foreach ($p in 'game', 'culprit') {
    New-Item -ItemType Directory "$Work\$p" -Force | Out-Null
    Copy-Item "$here\$p.cs.txt" "$Work\$p\Program.cs"; Copy-Item "$here\$p.csproj.txt" "$Work\$p\$p.csproj"
    dotnet build "$Work\$p\$p.csproj" -c Release -v q --nologo | Out-Null
}
$game = (Get-ChildItem "$Work\game\bin" -Recurse -Filter voltfakegame.exe | Select-Object -First 1).FullName; $culprit = (Get-ChildItem "$Work\culprit\bin" -Recurse -Filter fakeantivirus.exe | Select-Object -First 1).FullName
if ($Library) { $place = "$Work\steamapps\common\Fake Game"; New-Item -ItemType Directory (Split-Path $place) -Force | Out-Null; Copy-Item (Split-Path $game) $place -Recurse; $game = "$place\voltfakegame.exe" }
$b = New-Object byte[] (1MB); $r = New-Object Random 1; $f = [IO.File]::Create("$Work\big.bin"); foreach ($i in 1..920) { $r.NextBytes($b); $f.Write($b, 0, $b.Length) }; $f.Close()
Copy-Item $Volt "$Work\volt" -Recurse; Set-Content "$Work\volt\portable.txt" ''; New-Item -ItemType Directory "$Work\volt\data" -Force | Out-Null
[IO.File]::WriteAllText("$Work\volt\data\settings.json", '{"CheckUpdates":false,"AlwaysAdmin":false,"AutoRecordIntroduced":true,"WelcomeDismissed":true,"ExtraGames":[' + $(if ($Library) { '' } else { '"voltfakegame"' }) + ']' + $Settings + '}')
$env:VOLT_NO_ELEVATE = '1'; $env:VOLT_START_MINIMIZED = '1'; $env:PYTHONIOENCODING = 'utf-8'
$c = Start-Process $culprit -PassThru -WindowStyle Hidden; $v = Start-Process "$Work\volt\Volt.exe" -PassThru -WindowStyle Hidden; Start-Sleep 20
$g = Start-Process $game -ArgumentList "$Seconds", "$Work\game.csv", 'x', "$Work\big.bin" -PassThru -WindowStyle Hidden
if ($Starve) {
    Add-Type -Namespace N -Name P -MemberDefinition '[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h); [DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr h);'
    Start-Sleep 20; $pm = Get-CimInstance Win32_Process -Filter "Name='PresentMon.exe' AND ParentProcessId=$($v.Id)" | ForEach-Object { Get-Process -Id $_.ProcessId }
    if ($pm) { $null = [N.P]::NtSuspendProcess($pm.Handle); Start-Sleep $Starve; $null = [N.P]::NtResumeProcess($pm.Handle) }
}
$g.WaitForExit()
Start-Sleep 40; Stop-Process -Id $v.Id, $c.Id -Force; Start-Sleep 1
& $Python "$here\report.py" $Work 2>&1 | ForEach-Object { "$_" } | Set-Content $log -Encoding utf8
Remove-Item "$Work\big.bin" -Force
