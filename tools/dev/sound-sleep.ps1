# Servers only, by hand: builds the usual troubles of sound with two virtual outputs and compares Volt's answer with the truth; then what keeps
# the PC awake and the time until sleep. CHANGES sound and power settings. Needs a virtual sound cable and administrator rights.
# -Library: folder with Volt.Windows.dll and Volt.Core.dll.
param([Parameter(Mandatory)][string]$Library)
if (-not $env:GITHUB_ACTIONS) { 'For servers only: it changes the sound and power settings of the PC.'; exit 1 }
$work = "$env:TEMP\volt-sound"; New-Item -ItemType Directory $work -Force | Out-Null
$packages = (Get-Content "$PSScriptRoot\..\..\Directory.Packages.props") -join "`n"
function Package($name) { $v = [regex]::Match($packages, "Include=`"$([regex]::Escape($name))`" Version=`"([^`"]+)`"").Groups[1].Value; "<PackageReference Include=`"$name`" Version=`"$v`"/>" }
$references = 'Volt.Windows', 'Volt.Core' | ForEach-Object { "<Reference Include=`"$_`"><HintPath>$Library\$_.dll</HintPath></Reference>" }
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup><ItemGroup>$references$(Package 'System.Management')$(Package 'System.Diagnostics.EventLog')</ItemGroup></Project>" | Set-Content "$work\soundtrial.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\sound-sleep.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\soundtrial.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 10 | ForEach-Object Line; exit 1 }
& (Get-ChildItem "$work\bin" -Recurse -Filter soundtrial.exe | Select-Object -First 1).FullName
