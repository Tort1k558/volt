# Are the sizes on "Disk space" true? Fills a virtual NTFS drive with awkward files. Needs administrator rights and gives the
# drive a letter for a moment, so it runs on the servers of GitHub only.
param([Parameter(Mandatory)][string]$Library, [string]$Letter = 'V')
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This attaches a drive with a letter and runs on the servers of GitHub only.' }
$work = 'C:\t\volt-space'; New-Item -ItemType Directory $work -Force | Out-Null; $disk = "$work\d.vhdx"
function Run-DiskScript([string[]]$lines) { $lines | Set-Content "$work\dp.txt" -Encoding ascii; $o = diskpart.exe /s "$work\dp.txt"; if ($LASTEXITCODE) { "diskpart failed: $($o -join ' ')" } }
$management = (Select-String "$PSScriptRoot\..\..\Directory.Packages.props" -Pattern 'Include="System\.Management" Version="([^"]+)"').Matches[0].Groups[1].Value
"<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include=`"Volt.Windows`"><HintPath>$Library\Volt.Windows.dll</HintPath></Reference><Reference Include=`"Volt.Core`"><HintPath>$Library\Volt.Core.dll</HintPath></Reference><PackageReference Include=`"System.Management`" Version=`"$management`"/></ItemGroup></Project>" | Set-Content "$work\s.csproj" -Encoding utf8
Copy-Item "$PSScriptRoot\space.cs.txt" "$work\Program.cs"
$b = dotnet build "$work\s.csproj" -c Release -v q --nologo 2>&1; if ($LASTEXITCODE) { $b | Select-String ' error ' | Select-Object -Unique -First 8 | ForEach-Object Line; exit 1 }
Run-DiskScript "create vdisk file=`"$disk`" maximum=4000 type=expandable", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=voltspace', "assign letter=$Letter"
$exe = (Get-ChildItem "$work\bin" -Recurse -Filter s.exe | Select-Object -First 1).FullName
try {
    & $exe "${Letter}:\" fill "$work\truth.txt" 2>&1 | ForEach-Object { "$_" }
    Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 2
    Run-DiskScript "select vdisk file=`"$disk`"", 'attach vdisk'; Start-Sleep 4
    if (-not (Test-Path "${Letter}:\plain")) { Run-DiskScript "select vdisk file=`"$disk`"", 'select partition 1', "assign letter=$Letter"; Start-Sleep 3 }
    & $exe "${Letter}:\" check "$work\truth.txt" 2>&1 | ForEach-Object { "$_" }
}
finally { Run-DiskScript "select vdisk file=`"$disk`"", 'detach vdisk'; Start-Sleep 1; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }