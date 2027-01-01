@echo off
rem Runs once at the end of the unattended setup (C:\OEM). Prepares the trials of step.ps1 and restarts.
mkdir C:\trial
copy C:\OEM\* C:\trial\
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
%CSC% /nologo /out:C:\trial\load.exe C:\trial\load.cs.txt > C:\trial\csc.log 2>&1
%CSC% /nologo /out:C:\trial\wait.exe /r:System.ServiceProcess.dll C:\trial\wait.cs.txt >> C:\trial\csc.log 2>&1
rem Updates would come in between and make one start slower than the others.
sc config wuauserv start= disabled
sc config UsoSvc start= disabled
powercfg /change standby-timeout-ac 0
wevtutil sl Microsoft-Windows-Diagnostics-Performance/Operational /e:true
schtasks /create /f /tn VoltTrial /sc onlogon /rl highest /tr "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\trial\step.ps1"
powershell -NoProfile -Command "$t=Get-ScheduledTask VoltTrial; $t.Settings.ExecutionTimeLimit='PT1H'; $t.Settings.DisallowStartIfOnBatteries=$false; Set-ScheduledTask -InputObject $t"
shutdown /r /t 20
