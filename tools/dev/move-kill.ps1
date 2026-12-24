# Kills the move of a temporary folder between two drives at random moments. Touches only the two folders named here.
# -Library: folder with Volt.Windows.dll. -Other: an NTFS drive other than the one with %TEMP%.
param([Parameter(Mandatory)][string]$Library, [Parameter(Mandatory)][string]$Other, [int]$Rounds = 60)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-move-kill"; $target = Join-Path $Other 'volt-move-kill'
if (Test-Path $target) { "$target exists already"; exit 1 }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work, $target | Out-Null
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>" | Set-Content "$work\k.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\move-kill.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\k.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line }
else { & (Get-ChildItem "$work\bin" -Recurse -Filter k.exe | Select-Object -First 1).FullName test "$env:TEMP\volt-move-src" "$target\models" $Rounds }
$link = Get-Item "$env:TEMP\volt-move-src" -ErrorAction SilentlyContinue
if ($link -and ($link.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $link.Delete() }
Get-ChildItem $env:TEMP -Directory -Filter 'volt-move-src*' | Remove-Item -Recurse -Force
Remove-Item $work, $target -Recurse -Force -ErrorAction SilentlyContinue
"left behind: $(@(Get-ChildItem $env:TEMP -Filter 'volt-move-*').Count + [int](Test-Path $target))"
