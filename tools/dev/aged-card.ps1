# A card used for years, see aged-card.py. Makes a virtual drive with a letter, so it runs on the servers of GitHub only. Ends with "0 wrong".
param([Parameter(Mandatory)][string]$Cli, [string]$Fs = 'fat32', [string]$Unit = '16K', [double]$AtLeast = 90, [switch]$Quick)
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This makes a drive with a letter and runs on the servers of GitHub only.' }
$ErrorActionPreference = 'Continue'; fsutil behavior set DisableDeleteNotify 1 | Out-Null; New-Item -ItemType Directory C:\p -Force | Out-Null
"create vdisk file=C:\p\card.vhd maximum=1500 type=fixed`nselect vdisk file=C:\p\card.vhd`nattach vdisk`ncreate partition primary`nformat fs=$Fs unit=$Unit quick`nassign letter=W" | Set-Content C:\p\dp.txt -Encoding ascii; diskpart /s C:\p\dp.txt | Select-Object -Last 1
python "$PSScriptRoot\aged-card.py" make; Remove-Item W:\DCIM, W:\Papers -Recurse -Force; Write-VolumeCache W; Start-Sleep 8
& $Cli recover 'W:\' C:\p\out noshadow $(if (-not $Quick) { 'content' }) 2>&1 | Where-Object { "$_" -match '^found|^saved' } | ForEach-Object { "$_".Substring(0, [Math]::Min(150, "$_".Length)) }
python "$PSScriptRoot\aged-card.py" judge C:\p\out "$Fs $Unit$(if ($Quick) { ', quick' })" $AtLeast
