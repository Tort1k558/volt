# The drive a folder is moved to (or back from) is pulled out at every stage. No file may be lost. Detaches a virtual disk, so it
# runs on the servers of GitHub only. -Library: folder with Volt.Windows.dll.
param([Parameter(Mandatory)][string]$Library, [string]$Title = 'now')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches disks and runs on the servers of GitHub only.' }
$work = "C:\t\volt-move-pull-$Title"; New-Item -ItemType Directory $work, "$work\src", "$work\p" -Force | Out-Null; $disk = "$work\d.vhd"
"create vdisk file=`"$disk`" maximum=5000 type=expandable", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltmove', 'assign letter=V' | Set-Content "$work\dp.txt" -Encoding ascii; diskpart.exe /s "$work\dp.txt" | Out-Null
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference></ItemGroup></Project>" | Set-Content "$work\p\m.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\move-pull.cs.txt" "$work\p\Program.cs"
$b = dotnet build "$work\p\m.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 6 | ForEach-Object Line; exit 1 }
& (Get-ChildItem "$work\p\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName $disk $work 2>&1 | ForEach-Object { "$_" }
"select vdisk file=`"$disk`"", 'detach vdisk' | Set-Content "$work\dp.txt" -Encoding ascii; diskpart.exe /s "$work\dp.txt" | Out-Null; Start-Sleep 1; cmd /c rmdir /s /q "$work" 2>$null