$ErrorActionPreference = 'Continue'; $share = '\\host.lan\Data'
foreach ($i in 1..60) { if (Test-Path $share) { break }; Start-Sleep 2 }
$file = 'C:\trial\at.txt'; $n = 1 + $(if (Test-Path $file) { [int](Get-Content $file) } else { 0 }); Set-Content $file $n; Write-VolumeCache C
Start-Sleep 60
"start $n at $((Get-Date).ToUniversalTime().ToString('u'))" | Set-Content "$share\start-$n.txt"
Get-ChildItem C:\Windows\Minidump -ErrorAction SilentlyContinue | ForEach-Object { Copy-Item $_.FullName "$share\$($_.Name)" }
wevtutil epl System "$share\system-$n.evtx" /ow:true
Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 41, 1001, 6008, 12 } -ErrorAction SilentlyContinue | Where-Object { $_.ProviderName -match 'Kernel-Power|WER-System|EventLog|Kernel-General' } | ForEach-Object { "$($_.TimeCreated.ToUniversalTime().ToString('u')) $($_.ProviderName) $($_.Id): $(($_.Properties | ForEach-Object { $_.Value }) -join ' ; ')" } | Set-Content "$share\log-$n.txt"
if ($n -eq 1) {
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class K { [DllImport("ntdll.dll")] public static extern int RtlAdjustPrivilege(int p, bool on, bool thread, out bool was); [DllImport("ntdll.dll")] public static extern int NtSetInformationProcess(IntPtr h, int c, ref int v, int s); }'
    $was = $false; $one = 1; $me = [Diagnostics.Process]::GetCurrentProcess()
    $a = [K]::RtlAdjustPrivilege(20, $true, $false, [ref]$was); $b = [K]::NtSetInformationProcess($me.Handle, 29, [ref]$one, 4)
    "privilege $('{0:X8}' -f $a), critical $('{0:X8}' -f $b)" | Set-Content "$share\crash-$n.txt"; Start-Sleep 3; $me.Kill()
}
else { Set-Content "$share\done.txt" ok }
