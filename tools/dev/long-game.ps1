# Time and memory for the end and the opening of a long recording. No game, no administrator rights; about 500 MB in %TEMP%.
# -Library: folder with Volt.Storage.dll and Volt.Core.dll.
param([Parameter(Mandatory)][string]$Library, [double]$Hours = 4, [int]$Fps = 144, [switch]$Keep)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-long-game"; New-Item -ItemType Directory "$work\src", "$work\data" -Force | Out-Null
$sqlite = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'Microsoft\.Data\.Sqlite" Version="([^"]+)"').Matches[0].Groups[1].Value
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><AssemblyName>longgame</AssemblyName><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Storage`"><HintPath>$Library\Volt.Storage.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference><PackageReference Include=`"Microsoft.Data.Sqlite`" Version=`"$sqlite`"/></ItemGroup></Project>" | Set-Content "$work\src\l.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\long-game.cs.txt" "$work\src\Program.cs" -Force
$b = dotnet build "$work\src\l.csproj" -c Release --no-incremental -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line; exit 1 }
$exe = (Get-ChildItem "$work\src\bin" -Recurse -Filter longgame.exe | Select-Object -First 1).FullName; $h = $Hours.ToString([Globalization.CultureInfo]::InvariantCulture)
if (-not (Test-Path "$work\data\volt.db")) { & $exe "$work\data" $h $Fps make }
foreach ($s in 'session', 'frames', 'end', 'open') { & $exe "$work\data" $h $Fps $s }
if (-not $Keep) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
