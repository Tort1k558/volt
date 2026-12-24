# How long does the window stand still when File recovery has found very many files? -Desktop: folder with the built Volt.dll.
param([Parameter(Mandatory)][string]$Desktop, [int]$Files = 500000, [int]$MostMs = 150)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-rec-list"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work | Out-Null
$references = -join ('Volt', 'Volt.Windows', 'Volt.Core' | ForEach-Object { '<Reference Include="{0}"><HintPath>{1}\{0}.dll</HintPath></Reference>' -f $_, $Desktop })
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup>$references</ItemGroup></Project>" | Set-Content "$work\l.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\recovery-list.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\l.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
& (Get-ChildItem "$work\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName $Files $MostMs 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; exit $code