# Starts with a known cause

`start-trial.sh` installs the evaluation edition of Windows 11 in a virtual machine on a Linux server of GitHub (needs `/dev/kvm`), and
`step.ps1` restarts it through its cases. Windows measures every start itself (log Diagnostics-Performance); a second measurement says when
the processor came to rest. A trial takes about two hours. Never run `install.bat` or `step.ps1` on a real PC: they restart it again and again.

Measured on 1 January 2027, Windows 11, three threads, 6 GB. "Cost" is the time above a start without any cause (27.5 s).

| Case | To the desktop + after it | Cost | Blamed by Windows | Volt before | Volt now |
| --- | --- | --- | --- | --- | --- |
| nothing (8 starts) | 7.7 + 20 s | | now and then the antivirus, 2 s | fine; twice the antivirus counts as blamed | fine |
| one program, two threads, 30 s | 7.9 + 48.8 s | 28 s | 54 s, its name is a space | named, "up to 54 s"; in All checks without a name | named, up to 33 s |
| twelve programs, 3 s each | 7.6 + 62.7 s | 43 s | nobody | "None of the programs has slowed it down" | twelve together, about 37 s |
| a program that only waits for 60 s | 7.5 + 20.8 s | 0 | nobody | fine | fine |
| a program that reads 3 GB | 7.7 + 37.5 s | 19 s | 13 s | named, 13 s | named, 13 s |
| a service that needs 40 s to start | 7.4 + 19.6 s | 0 | nobody | fine | fine |
| a service that needs 40 s to stop | shutdown 7.6 s instead of 3 s | 4.5 s | the service, 1 s | not slow | not slow |
| a drive as slow as a hard disk (2 starts) | 73 and 61 + 120 s | over 150 s | Explorer, 15 and 17 s | "Windows blames: Windows Explorer" | the drive |

Windows ends its count 120 s after the desktop, and the time at the sign-in screen is not part of it. The numbers of this table are the
tests in `tests/Volt.Tests/KnownStartTests.cs`. Made up there, because this machine cannot show them: the end of an update, old blame, a slow
driver. Not tried: a slow BIOS, Fast Startup.
