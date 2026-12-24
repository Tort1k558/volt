# What becomes of the data when the drive is really full? Uses a small virtual drive mounted in a folder. Needs administrator rights.
param([string]$Library, [string]$Log = "$env:TEMP\volt-full.log")
. "$PSScriptRoot\quiet.ps1"
$work = "$env:TEMP\volt-full"; $disk = "$work\d.vhdx"; $m = "$work\m"; '' | Set-Content $Log -Encoding utf8
function Say([string]$s) { $s | Add-Content $Log -Encoding utf8 }
function DiskPartRun([string[]]$c) { $f = "$work\dp.txt"; $c | Set-Content $f -Encoding ascii; & diskpart.exe /s $f | Out-String }
if (Test-Path $disk) { New-Item -ItemType Directory $work -Force | Out-Null; DiskPartRun "select vdisk file=`"$disk`"", 'detach vdisk noerr' | Out-Null }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $m, "$work\p" -Force | Out-Null
try {
    $o = DiskPartRun "create vdisk file=`"$disk`" maximum=400 type=expandable", "select vdisk file=`"$disk`"", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltfull', "assign mount=`"$m`""
    if (-not (Get-Item $m).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { Say "no virtual drive: $o"; exit 1 }
    @"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>Volt.Tests</AssemblyName><ImplicitUsings>enable</ImplicitUsings><RuntimeIdentifier>win-x64</RuntimeIdentifier><SelfContained>false</SelfContained></PropertyGroup>
<ItemGroup><Reference Include="Volt.Storage"><HintPath>$Library\Volt.Storage.dll</HintPath></Reference><Reference Include="Volt.Core"><HintPath>$Library\Volt.Core.dll</HintPath></Reference><PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.16"/></ItemGroup></Project>
"@ | Set-Content "$work\p\p.csproj" -Encoding utf8
    Copy-Item "$PSScriptRoot\fulldisk.cs.txt" "$work\p\Program.cs"
    $b = dotnet build "$work\p\p.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { Say ($b | Select-String 'error' | Select-Object -First 4 | Out-String); exit 1 }
    $exe = (Get-ChildItem "$work\p\bin" -Recurse -Filter Volt.Tests.exe | Select-Object -First 1).FullName
    & $exe $m 2>&1 | ForEach-Object { Say "$_" }
}
finally { DiskPartRun "select vdisk file=`"$disk`"", 'detach vdisk noerr' | Out-Null; Start-Sleep 1; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; Say "cleaned: $(-not (Test-Path $work))" }
