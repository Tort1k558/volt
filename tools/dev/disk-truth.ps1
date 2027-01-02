# Does "Cleanup" free what it promises, and does it delete only what it says? Fills temporary folders on a virtual drive with awkward
# files, cleans them with the code of Volt and compares with what Windows says is free and with a list of all files before and after.
# Then it cleans the server itself the same way. It DELETES files of the PC it runs on, so it runs on the servers of GitHub only.
# RIGHT, PROMISED WRONG (the size before), WRONG (the size afterwards), or DELETED TOO MUCH.
# -CasesOnly: leave the PC itself alone.
param([string]$Letter = 'V', [switch]$CasesOnly)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This deletes files and runs on the servers of GitHub only.' }
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path; $work = 'C:\t\volt-truth'; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\p" -Force | Out-Null
Copy-Item "$PSScriptRoot\disk-truth.cs.txt" "$work\p\Program.cs"
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><UseWPF>true</UseWPF><AllowUnsafeBlocks>true</AllowUnsafeBlocks><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>true</SelfContained><ValidateExecutableReferencesMatchSelfContained>false</ValidateExecutableReferencesMatchSelfContained></PropertyGroup><ItemGroup><ProjectReference Include=`"$repo\src\Volt.Desktop\Volt.Desktop.csproj`"/></ItemGroup></Project>" | Set-Content "$work\p\truth.csproj" -Encoding utf8
$b = dotnet publish "$work\p\truth.csproj" -c Release -o "$work\out" -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 10 | ForEach-Object Line; exit 1 }
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
Run-DiskScript "create vdisk file=`"$work\d.vhdx`" maximum=6000 type=expandable", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=volttruth', "assign letter=$Letter"
New-Item -ItemType Directory "${Letter}:\mounted\Temp\volume" -Force | Out-Null
Run-DiskScript "create vdisk file=`"$work\e.vhdx`" maximum=200 type=expandable", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=other', "assign mount=${Letter}:\mounted\Temp\volume"
try {
    '---- awkward files'; & "$work\out\truth.exe" "${Letter}:\" cases mounted 2>&1 | ForEach-Object { "$_" }
    if (-not $CasesOnly) { '---- this PC'; & "$work\out\truth.exe" "${Letter}:\" pc 2>&1 | ForEach-Object { "$_" } }
}
finally { Run-DiskScript "select vdisk file=`"$work\e.vhdx`"", 'detach vdisk'; Run-DiskScript "select vdisk file=`"$work\d.vhdx`"", 'detach vdisk' }
exit 0
