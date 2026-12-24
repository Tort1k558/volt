# Checks that a recovered recording is on the drive before its safety copy is deleted. Needs administrator rights for the
# trace of Windows; works in a temporary folder only. -Library: folder with Volt.Storage.dll and Volt.Core.dll.
param([Parameter(Mandatory)][string]$Library, [string]$Log = "$env:TEMP\volt-flush.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-flush"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory "$work\p" -Force | Out-Null
$repo = Split-Path (Split-Path $PSScriptRoot)
function Version($name) { (Select-String "$repo\Directory.Packages.props" -Pattern "$([regex]::Escape($name))`" Version=`"([^`"]+)`"").Matches[0].Groups[1].Value }
@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>false</SelfContained></PropertyGroup>
<ItemGroup><Reference Include="Volt.Storage"><HintPath>$Library\Volt.Storage.dll</HintPath></Reference><Reference Include="Volt.Core"><HintPath>$Library\Volt.Core.dll</HintPath></Reference>
<PackageReference Include="Microsoft.Data.Sqlite" Version="$(Version 'Microsoft.Data.Sqlite')"/><PackageReference Include="Microsoft.Diagnostics.Tracing.TraceEvent" Version="$(Version 'Microsoft.Diagnostics.Tracing.TraceEvent')"/></ItemGroup></Project>
"@ | Set-Content "$work\p\p.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\flush-order.cs.txt" "$work\p\Program.cs"
$b = dotnet build "$work\p\p.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String 'error' | Select-Object -First 5 | Out-String | Set-Content $Log -Encoding utf8; exit 1 }
$exe = (Get-ChildItem "$work\p\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName
& $exe $work $Log 2>&1 | Out-String | Add-Content "$Log.err" -Encoding utf8
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
