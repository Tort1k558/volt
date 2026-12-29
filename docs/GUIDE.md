# Volt: what to do when…

Start on Home: **"What happened?"** leads from the problem to the right page. Volt changes nothing without your confirmation, and all recordings and results stay on this computer.

> **Run Volt as administrator.** Without it there are no processor temperatures, no frame times in games and no examination of stutters.

## 1. A game is slow or stutters

1. Leave Volt open or in the tray and simply play for 10–15 minutes. It notices the game and records it by itself.
2. Open **Games**. The **Summary** begins with the answer: average FPS, 1 % low, how many stutters there were and why. Stutters that could be examined are named together with their culprit.
3. **Game history…** tells whether the game has become lastingly better or worse, and what changed on the PC at that time. It needs at least 7 recordings longer than 3 minutes; bad news also appears on Home.
4. Before playing, close what calculates on the graphics card: AI programs, video exports. If such a program holds much video memory, Volt says so when the game starts.

**Before you buy a new part**, turn off the frame-rate limit and V-Sync in the game and record again. With a limit Volt cannot tell what would help.

Noticed a hitch? Press **Ctrl+Alt+M** and the recording gets a marker. Time with the game minimised does not count.

## 2. Did a change help: cooler, driver, setting?

1. Record the game **before** and **after** the change, in the same place and for about the same time.
2. Tick both recordings in Games and press **Compare selected**. Differences under 3 % are treated as noise. Volt warns when the conditions differed.

## 3. Blue screens, freezes, sudden shutdowns

1. Open **Crashes**: the main suspect, the evidence and steps in order. Sudden stops without a blue screen are listed separately.
2. Follow the steps, change one thing at a time and mark it as done: Volt tracks whether the crashes stopped.
   **Before you change anything in the BIOS, save your BitLocker recovery key** ([aka.ms/myrecoverykey](https://aka.ms/myrecoverykey) or "Manage BitLocker"). Many PCs are encrypted without their owners knowing; Windows may ask for the key after a change, and without it the data is out of reach. Volt warns you when the Windows drive is encrypted.
3. **Keep Volt running.** It remembers the last minutes, so after a crash you see temperatures, load, memory and power drawn right before it.

**The PC goes off or restarts without a blue screen?** Compare the recordings of several such cases. If it goes off at peak power, the power supply is the first suspect; if at idle, the mains, the socket and the cables.

**Games simply close?** Look for "Windows ran out of memory" on Crashes: the modules may be fine while the page file is too small.

Most often the first step is the **Memory test**: restart the PC, open nothing else, start Volt as administrator and choose at least 4 passes, better 10 overnight. The line "About … can be tested now" tells how much of the memory it will reach. A single error settles the matter. When there are none and the crashes go on, use MemTest86+ from a USB stick: it also reaches the part Windows occupies.

## 4. Check a PC after building, buying or overclocking

1. **Home → All checks**: memory speed, channels, graphics card link, monitor, drives, devices with errors.
2. **Stability → Full check**, 15 minutes. For undervolting and Curve Optimizer there is **Cores one by one**, which names the cores that make errors.
3. **Drive speed** tells whether the result is normal for that kind of drive, and names the reason when Windows knows it: a slower connection than the drive can use, or encryption.

**Bought a USB stick, a memory card or a "portable SSD"?** Check it while it is empty: Drive speed → choose it → Check the size. A forged one shows 1 TB, holds 32 GB and spoils the rest without a word. If there are files on it already, the same button only reads them and says from which place on they are spoiled. Files deleted from it may be beyond recovery afterwards.

## 5. Sound crackles, the mouse hitches

**Crackling and hitches**: press Start and do what usually causes it. Volt names the driver that holds up the PC again and again, and says what to do about it.

## 6. Files are gone

1. **Write nothing to that drive** and install nothing on it.
2. **File recovery** → choose the drive → Search. Every file is judged; pictures and text can be seen before saving.
3. **Remember the day?** Type it into the search: 2026-07-18 or 2026-07. Photos and films found without a name take the day from the file itself.
4. **Deleted just now?** Choose the order "Recently deleted": on NTFS Volt shows when a file was deleted.
5. Save to **another** drive or a folder on the network. Damaged files go into a folder of their own, "Damaged".

On an SSD deleted files are usually erased within seconds, and nobody can bring them back. On hard disks and flash drives the chances are good. **On the drive with Windows the names of deleted files are gone within minutes**, because programs write to it all the time: search at once.

**A document was not saved?** Open File recovery: at the bottom of the page are the copies that Word, Excel, PowerPoint, Notepad of Windows 11 and Notepad++ have made by themselves. No drive has to be searched. The programs delete them after a while, so do not wait.

**Formatted by mistake?** Turn on "Search thoroughly": quick formatting does not erase the files themselves. On a large drive this takes hours, but you need not wait for the end: "Show what was found" stops reading and shows what there is. Names usually come back too, but those of the main folders may be gone; such a folder is called "Folder 001". After a full (not quick) format nothing is left.

**You have written an image (Rufus, a Windows installer) onto a stick and remembered the files?** Write nothing more to it. Choose it in "Recovery" with "Search thoroughly"; if there is a line about a lost partition, search that as well. What lies under the image is gone, the rest is usually intact. NTFS gives the names back too, FAT32 and exFAT mostly only the photos, videos and documents themselves, without names and folders.

**Films or pictures of a camera, dash camera or drone are gone?** Take the card out and do not use it any more. Begin with the ordinary search; when Volt says that there was no time to put films together from their pieces, turn on the thorough one. Look through pictures and films from FAT32 that are not judged "Intact" after saving them: a frame or a part of a picture may be damaged.

**A whole partition is gone or was deleted?** Do not make a new one in its place. Start Volt as administrator: in File recovery it stands among the drives as "Lost partition". Volt lists all of its files; save them to another drive. When it is not in the list, choose "Room without a partition": Volt reads all of it and opens the partitions it meets there, which takes hours on a large drive. In a partition encrypted with BitLocker nothing can be found, and Volt says so.

**The drive disappeared while files were being saved?** Connect it and press "Save" again: what was not finished is still on the list.

**Windows wants to format the drive or calls it RAW?** Do not agree. Choose the drive in File recovery: Volt tries to read it by itself. If the drive clicks, disappears or reads very slowly, every minute may be its last: take the most important data to a professional at once. If you go on by yourself, press "Copy the drive first…": the drive is read once, and you can search in the copy as often as you like. If it disappears in the middle, choose the same folder later and the copy goes on. It needs as much room on another drive as this one is large.

## 7. No space left, slow start

1. **Disk space → Helper** recognises the big things and offers a fitting action. The **Folder map** shows where the rest went.
2. **Cleanup** first shows what it would delete and how much.
3. **Windows settings → Startup**: how long the start takes and which program delays it.

**The PC does not fall asleep, or wakes up by itself?** Home → All checks, as administrator. Volt tells what keeps it awake at this moment, and who wakes it when that has happened at least three times in two weeks. Or press Ctrl+K and start typing "asleep".

**The internet or an online game lags?** "Home → Internet lags" while it happens. In 12 seconds Volt says where the delay begins: at home, with your own traffic, at the provider or in the VPN. A plain ping can lie while a VPN is on: sometimes the VPN on your own PC answers it.

**No sound?** Start some music and press "Home → Trouble with sound". Volt listens for 3 seconds and says where the sound ends: muted, no output, or a program that plays to another output.

**Everything is slow?** "Home → The PC is slow" while it happens. In six seconds Volt names the cause: a program, the memory, the drive or drivers. When it is the drive, it finds the program and the folder in 12 more seconds, which needs administrator rights.

**A file or folder cannot be deleted because it is "open in another program"?** "Disk space → File… or Folder…". Volt names the program that is using it. A stick cannot be ejected? Try it in the usual way, and when Windows refuses press "Stick" in the same place. Volt closes nothing itself.

**A stick or card is "write-protected"?** Plug it in and open the health check. Volt says what forbids writing: a mark in Windows, a setting of this PC or the drive itself. If it is the drive itself, copy your data at once.

**Windows keeps making the sound of a connected device?** Leave Volt in the tray and look at the health check when it has happened again: it names the device that goes and comes back, and how often.

## 8. Ask for help on a forum

- **Home → All checks → PC report…** is one HTML file: what matters first, then details and the configuration. It contains no serial numbers, and your name and the name of the PC are cut out. Names of other people, for example in the name of headphones, cannot be recognised: have a look before you send it.
- Report about a game: recording → "…" → HTML. A chart: right-click → "Save as PNG…".

## Keyboard shortcuts

| Keys | Action |
|---|---|
| Ctrl+K / Ctrl+F | Search pages, sensors, settings and actions |
| Ctrl+1 … Ctrl+9 | Go to a section of the side bar |
| Alt+← | Back |
| Ctrl+Alt+Shift+F | Explain why a program just froze |
| Ctrl+R | Start / stop recording |
| Ctrl+M, Ctrl+Alt+M | Marker in the recording (the second also works from a game) |
| Ctrl+Alt+O | Overlay over the game |
| F1 | Shortcut list |

## What Volt does not prove

A coincidence in time is a hint, not a cause. A sensor value is what the device reports, not a reference measurement. When data is missing, Volt says "not checked", not "all fine".

[← Back to README](../README.md)
