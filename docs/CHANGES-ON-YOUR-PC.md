# What Volt changes on your PC, and how to take it back

*[По-русски](CHANGES-ON-YOUR-PC.ru.md)*

Measuring, recording and checking change nothing in Windows. Volt writes its own data into one folder, and that is all. Everything below happens only when you press a button for it.

**Where your data lies:** `%LOCALAPPDATA%\Volt`, or the folder you have chosen in Settings. It is not sent anywhere by itself. Delete the folder, and all recordings and settings are gone.

## Your files

| What | Does Volt ask? | Can it be taken back? |
| --- | --- | --- |
| **Cleanup** deletes temporary files and caches. Files in use stay, and so do files outside of the listed folders. | Yes, with names and sizes | No. Programs make these files again |
| **Cleanup, Recycle Bin**: empties it on all drives together, for the account Volt runs with. Off by default. | Yes | No |
| **Moving a folder** to another drive. A link stays in the old place, so programs still find it. The original is deleted only after every file has been read back from the copy and compared. | Yes | Yes: "Bring back" on the same page |
| **Saving recovered files** or unsaved documents. Volt makes new files and writes over none. | You choose the folder | Delete the new files |
| **Copy of a failing drive** into a file. The drive itself is only read. | You choose the folder | Delete the file |
| **Exports** (report, table, picture). When you replace a file, the old one stays until the new one is complete. | The window of Windows asks | No |
| **Real size of a USB stick**: writes test files to a stick that is empty, and deletes them. A stick with files on it is only read. | You press the button | Nothing stays |
| **Drive speed**: writes one test file and deletes it. After a power cut it may stay; Volt deletes it the next time. | You press Start | Nothing stays |
| **Compacting a WSL or Docker disk**: gives free room inside back to Windows. Linux is shut down for it. | Yes | Not needed, no data is deleted |
| **Docker build cache**: is cleared by Docker itself. | Yes | No. Docker builds it again |

## Windows

| What | Does Volt ask? | Can it be taken back? |
| --- | --- | --- |
| **Windows settings** (registry, services, and so on) | Yes, with a list. A restore point can be made first | Yes, one by one or all. Volt notes the old values before it changes anything. A setting that is offered no longer stays in the list until you have undone it |
| **Startup programs** | No, it is a switch | Yes, the same switch. The Task Manager shows it too |
| **Page file** | Yes | Yes, "Undo". Takes effect after a restart |
| **Hibernation** | Yes | Yes. What was saved in the file is gone |
| **Driver updates** from Microsoft | Yes. A restore point is made first; when that fails, Volt asks again | Yes: the gear beside the device, "Driver", "Roll Back Driver" |
| **Block of Windows Update**: if you have one, it is lifted while drivers are searched or installed | Yes | It comes back by itself, after a power cut at the next start of Volt with administrator rights |
| **Component cleanup**: Windows removes former versions of its parts | You press the button | No. Installed updates can then not be removed any more |
| **Clearing the DNS cache**: Windows looks up the addresses of websites anew | You press the button | Not needed |
| **Restarting Explorer** | You press the button | Not needed. Open folder windows close |
| **Start with Windows**, always as administrator: makes a scheduled task | It is a switch | Yes, the same switch |

## Graphics card (AMD)

| What | Does Volt ask? | Can it be taken back? |
| --- | --- | --- |
| **Voltage, power limit, clocks** | Yes | Yes, "Reset to factory" |
| **Automatic search** for a lower voltage | Yes | Yes. If the PC freezes, the card is set back to factory settings at your next sign-in |

Volt never changes voltages or clocks of the processor or the memory, and never the BIOS.

## Volt itself

- **Updates** replace the files of Volt only. The version before is kept, and comes back if the new one does not start.
- **A damaged database** is set aside under another name and not deleted.
- **PawnIO**, the driver for some sensors, is never installed by Volt. You install it yourself if you want it.

## What can go wrong

- A restore point of Windows does not hold your own files. Keep a copy of what matters to you.
- After changes in the BIOS an encrypted drive may ask for its BitLocker key. Volt reminds you where it names such a step.
- Moving a folder does not keep the date of last access and some extras that Linux programs use. Encrypted files (EFS) are not moved.

## How we check this

Each row was compared with the code. Many of them are tried on servers again and again, where nothing can be lost: [changes-truth.ps1](../tools/dev/changes-truth.ps1) (Recycle Bin, page file, saving, two users at once), [disk-truth.ps1](../tools/dev/disk-truth.ps1) (Cleanup), [move-kill.ps1](../tools/dev/move-kill.ps1) and [move-pull.ps1](../tools/dev/move-pull.ps1) (moving, cut off in the middle), [compact-test.ps1](../tools/dev/compact-test.ps1). Hibernation and a page file across restarts are tried in a virtual machine: [vm.sh](../tools/dev/changes/vm.sh).

Not tried by us: the graphics card settings after a real freeze, installing and rolling back a real driver.

If you change what Volt deletes, moves or sets, please change this page too, and add a test.
