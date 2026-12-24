# Measures File recovery on a memory card of 256 GB that exists only in memory. No drive, no administrator rights.
# -Library: folder with Volt.Windows.dll and Volt.Core.dll. -Without: leaves out the inspection of damage, for comparison.
param([Parameter(Mandatory)][string]$Library, [string]$Kinds = 'fat32,exfat', [string]$Damage = 'sound,first,gone', [switch]$Without)
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-large-flash"; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work | Out-Null
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference></ItemGroup></Project>" | Set-Content "$work\p.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\large-flash.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\p.csproj" -c Release -v q --nologo 2>&1
if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line; exit 1 }
$a = @($Kinds, $Damage); if ($Without) { $a += 'without' }
& (Get-ChildItem "$work\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName @a
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
