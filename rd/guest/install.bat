@echo off
mkdir C:\trial
copy C:\OEM\* C:\trial\
sc config wuauserv start= disabled
sc config UsoSvc start= disabled
powercfg /change standby-timeout-ac 0
powercfg /change monitor-timeout-ac 0
reg add HKLM\SYSTEM\CurrentControlSet\Control\CrashControl /v CrashDumpEnabled /t REG_DWORD /d 3 /f
reg add HKLM\SYSTEM\CurrentControlSet\Control\CrashControl /v AutoReboot /t REG_DWORD /d 1 /f
bcdedit /set {default} recoveryenabled no
bcdedit /set {default} bootstatuspolicy ignoreallfailures
schtasks /create /f /tn VoltTrial /sc onlogon /rl highest /tr "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\trial\step.ps1"
shutdown /r /t 20
