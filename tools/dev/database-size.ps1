# Room an hour of recording takes. -Desktop: folder with the built Volt.dll.
param([Parameter(Mandatory)][string]$Desktop)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-db-size"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work | Out-Null
$references = -join ('Volt.Storage', 'Volt.Core' | ForEach-Object { '<Reference Include="{0}"><HintPath>{1}\{0}.dll</HintPath></Reference>' -f $_, $Desktop })
$version = ([xml](Get-Content "$PSScriptRoot\..\..\Directory.Packages.props")).SelectSingleNode("//PackageVersion[@Include='Microsoft.Data.Sqlite']").Version
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup>$references<PackageReference Include=`"Microsoft.Data.Sqlite`" Version=`"$version`"/></ItemGroup></Project>" | Set-Content "$work\s.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\database-size.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\s.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
& (Get-ChildItem "$work\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName 2>&1 | ForEach-Object { "$_" }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue