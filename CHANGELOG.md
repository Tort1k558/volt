# Changelog

All notable changes are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- Graphics test: new comparisons look for a card that calculates wrongly from the start. As long as they are not proved on real cards, they only warn.

### Fixed
- "All checks" no longer warns about healthy laptops, office PCs and virtual machines. When the Windows log cannot be read, it says so instead of reporting no crashes.
- Stability and memory test: a test that was stopped, broke off or hangs never looks like passed, and closing Volt during one is no longer taken for a crash of the PC. The verdict says how much memory was checked.
- Memory test: the last bytes of the tested memory are checked too.
- Crashes: "it helped" counts only days on which the PC ran, as far as the Windows log reaches back.
- Errors in the Windows log find their drive more often, and of two equal drives both are named.
- If a part of the memory or graphics test no longer answers, the test ends and is not taken for passed. The result says what was checked and which temperature was unknown.
- **Drive health: some sound drives were called failing or damaged.** Checked against 285,000 recorded reports of real drives ([linuxhw/SMART](https://github.com/linuxhw/SMART), CC-BY-4.0). End-to-End errors of hard disks are now reported. Impossible operating hours and temperatures are no longer shown.

### Changed
- Windows settings: four settings that brought nothing or cost protection are offered no longer (no UAC confirmation, SmartScreen off, high performance plan, transparency). What you have applied stays in the list until you undo it. Diagnostic data and its service are one switch.
- If a drive gives a number that cannot be right, Volt says that its state is not certain instead of "healthy". Used-up SSDs are recognised more often, and many false alarms from packed counters are gone.

## [1.0.0-beta.39] — 2027-01-02

### Added
- Disk space: folders moved by an older version may be open to other users of the PC. Volt says so once and closes them on a click, or leaves them as they are.
- A page for users: [what Volt changes on your PC, and how to take it back](https://github.com/Tort1k558/volt/blob/main/docs/CHANGES-ON-YOUR-PC.md).

### Changed
- After a game Volt says in one sentence whether it was smooth, what got in the way and how sure that is, and what to do. All causes are on the tab "In detail".
- "The PC is slow" also answers when the processor is completely full, names who keeps starting short programs, and tells missing memory from a slow drive.
- Graphics card: judged by the last half hour instead of single peaks. A recording names another program that took the processor from the game.
- After a crash Volt says what it was, how sure the cause is, what to do next and whether you can go on using the PC. The suspect now fits the last crash and not the whole year.
- Crashes: a Windows drive that reports errors is always mentioned, and the PC report names the same main suspect as the page.

### Fixed
- After a game: nobody is told to close the antivirus, short hitches at high FPS are noticed, and a slow game is not called almost smooth.
- **When Windows refused a new page file size, the PC could be left without a page file after the next restart.** In all versions before. Now everything stays as it was, and a maximum larger than the free room is cut to what fits.
- Saving a report, table or picture over an old one never costs the old one, even on a full drive.
- Several users of one PC can have Volt open at the same time without disturbing each other. With one and the same data folder, only one Volt opens.
- On the charts of a recording the labels of events no longer run into each other; point at a marker to see what it is.

### Tested
- The page file changed back and forth and undone on four servers, and with real restarts of Windows 11 in a virtual machine; refusals of Windows included.
- "The PC is slow" in 18 cases with known causes on servers, and a driver that holds the processor. The graphics card page only with made-up courses.
- The result after a game and the answer after a crash with 47 and 78 made-up cases, each drawn in two languages and four sizes.
- Every place where Volt deletes, moves, overwrites or changes something was listed and tried on servers as far as possible; the list is the new page for users.
- Two independent reviews; what they could show is repaired. Known: "it helped" after a crash also counts days on which the PC was off, and one dump that names a driver makes it the main suspect, although it may be only the victim.
- Not tested: real games, a real graphics card, real crashes, a page file on a real second drive, two people switching between accounts at one screen.

### По-русски
- **Файл подкачки:** если Windows не принимала новый размер, ПК после перезагрузки мог остаться вообще без него. Так было во всех прежних версиях. Теперь в этом случае ничего не меняется.
- **После игры** Volt одной фразой говорит, было ли плавно, кто или что мешало и насколько это точно, и что делать. Все причины на вкладке «Разбор».
- **После сбоя** Volt говорит, что это было, насколько ясна причина, что делать дальше и можно ли пользоваться ПК. Подозреваемый относится к последнему сбою, а не ко всему году.
- **«ПК тормозит»** отвечает и при полностью занятом процессоре, называет, кто всё время запускает короткие программы, и отличает нехватку памяти от медленного диска.
- **Видеокарта:** оценка по последним 30 минутам, а не по отдельным пикам.
- **Перенесённые папки:** если папки, перенесённые прежней версией, открыты другим пользователям ПК, Volt скажет об этом один раз и закроет их по кнопке.
- **Сохранение отчёта или таблицы** поверх старого файла больше не губит его, даже если диск полон.
- **Новая страница:** [что Volt меняет на вашем ПК и как это вернуть](https://github.com/Tort1k558/volt/blob/main/docs/CHANGES-ON-YOUR-PC.ru.md).

## [1.0.0-beta.38] — 2027-01-02

Repairs only. All three faults were found in an audit of every place where Volt deletes, moves or overwrites something.

### Fixed
- **File recovery, "copy of a drive": a copy could be called complete and be empty or partly empty.** This happened when an earlier copy had been deleted or moved away and its small note (".img.map") had stayed in the folder. If you made a copy in such a folder, do not rely on it: make it again. Other copies are not affected. In all versions since 24 December.
- **Disk space, moving folders: permissions were lost.** No content was lost, but a moved folder could be read by every user of the PC, also copies of phones. Permissions, creation dates, further streams, compression, holes and hard links inside the folder are kept now, and owners as far as Windows allows it. Moving many small files takes longer than before. Folders that have been moved already keep the permissions they have; the next version will offer to correct them.
- In a folder you had chosen for Volt's data, files of your own named like those of Volt ("recording-….log", a folder "blackbox") could be deleted at the start.
- Saving recovered files no longer deletes a file another program has put in the same place at that moment. A document that was saved only in part on a full drive does not stay as if it were whole.

### Tested
- Folders moved between two drives on a server and every file compared before and after: content, dates, attributes, permissions, streams. Volt ended by force again and again, and the drive pulled out at seven stages: no file was lost.
- An independent review of these repairs alone, with a trial of its own; what it found is repaired.
- Not tested: ReFS, real copies of phones, a copy of a really failing drive.

### По-русски
- **«Восстановление», копия диска: Volt мог назвать полной копию, в которой пусто или только часть данных.** Так бывало, если прежнюю копию удалили или перенесли, а маленький файл «.img.map» остался в папке. Если вы снимали копию в такую папку, не полагайтесь на неё и снимите заново. Остальные копии не пострадали. Ошибка была во всех версиях с 24 декабря.
- **«Место на диске», перенос папок: терялись права доступа.** Сами файлы не пострадали, но перенесённую папку могли читать все пользователи ПК, в том числе копии телефонов. Теперь сохраняются права, даты создания, дополнительные потоки, сжатие и жёсткие ссылки внутри папки, а владельцы — насколько позволяет Windows. Много мелких файлов переносится дольше, чем раньше. У папок, которые уже перенесены, права останутся прежними; исправить их предложит следующая версия.
- В папке, которую вы сами выбрали для данных Volt, при запуске могли удалиться ваши файлы, названные как файлы Volt.

## [1.0.0-beta.37] — 2027-01-02

### Fixed
- **Cleanup could delete the wrong file.** An old temporary file whose name ends in a dot or a space ("report.") led to the deletion of the one beside it ("report"). This concerned all versions before; names are taken literally now. Moving a folder with such names is refused.
- Cleanup: the Recycle Bin always looked empty. It is counted again, and sizes are what really becomes free.
- Folder map: folders whose names end in a dot or a space are measured rightly.
- Cleanup: when a folder is exchanged for a link while it is being cleaned, nothing behind the link is deleted.

### Tested
- Cleanup on a server with files made for it, the same cases on beta.36 and on this version: names with a dot or a space at the end, several names for one file, files with holes, compressed files, links and junctions, a second drive mounted in a folder, the Recycle Bin.
- All files of the server's drive C: except WinSxS, 1.13 million, listed before and after Cleanup with its preset: every planted personal file was still there. In one of three runs one file outside the named folders was gone, a log of the server's own agent.
- An independent review of this change alone; what it found is repaired.
- Known: files in use or protected are still part of what is promised, and hidden streams are not.
- Not tested: OneDrive, Docker and WSL disks, a browser that is running.

### По-русски
- **«Очистка» могла удалить не тот файл.** Если во временной папке лежал старый файл с точкой или пробелом в конце имени («report.»), вместо него удалялся соседний («report»). Такие имена редки, но ошибка была во всех прежних версиях. Теперь имена берутся буквально. Папки с такими именами Volt не переносит.
- **Корзина** всегда казалась пустой, теперь она снова учитывается. Размеры показывают, сколько места действительно освободится.

## [1.0.0-beta.36] — 2027-01-02

### Added
- The website explains what to do when ping works but the browser does not, when the router gives no address, and when a DLL is missing.

### Changed
- "Internet trouble" also recognises a wrong date, a switched-off network card, a missing or hand-entered address, a dead VPN, and sites or programs blocked on this PC; it blames the provider less readily.
- Slow start: Volt recognises many small programs that add up, and a slow drive. The time shown for a program is no longer more than it can have cost.
- "Hot or noisy" names who makes the heat: a program, even one that hangs on a single core, the graphics card's user, a stopped fan or the power plan.
- The answers under "What happened?" are shorter: the cause, one step with its button and the measured values; the rest is behind "More".
- Crashes: programs that did not start are listed with the library or .NET version they lack.
- Crashes: a single blue screen that names nobody no longer has a main suspect, and the driver named by a dump comes first.

### Fixed
- Answers on Home: a dead VPN or a company proxy is not blamed on the router, and nobody is told to close parts of Windows because of heat.
- Crashes: a driver named by Windows always stands before vague suspects, and every step into the BIOS reminds of the BitLocker key.
- When Windows does not tell the name of a program, drive or device, Volt says so in a proper sentence.

### Tested
- Answers against a known truth, on servers. Internet: 27 cases, one of them a real VPN that blocks everything beside itself; beta.35 was not right in 14 of the first 25. Programs that crash or do not start: 7 of 19 were wrong before. Slow start: 25 starts of a real Windows 11 in a virtual machine with known causes. The new version was right in these trials, but it was improved with the same cases, so this is no measure for others.
- Blue screens and sudden ends only with codes and parameters as Microsoft documents them: 9 of 20 answers were wrong before, none now. Four attempts to get real ones in a virtual machine failed.
- All 138 examples of answers on Home drawn in two languages and two window sizes; none is cut.
- Two independent reviews before the release; what they could show is repaired. Known: a line with IPv6 only is called "not connected", and with an address entered by hand the router may be blamed when the provider is down.
- Not tested: Wi-Fi, other VPN programs, laptops, real heat, a real hard disk, real faulty hardware.

### По-русски
- **Проблемы с интернетом:** Volt намного вернее называет причину. Узнаёт неверную дату, отключённую сетевую карту, отсутствующий или введённый вручную адрес, неработающий VPN, сайты и программы, заблокированные на самом ПК, и реже винит провайдера и роутер.
- **Сбои:** видны программы, которые не запустились, и чего им не хватает. Один синий экран, который ни на кого не указывает, больше не даёт главного подозреваемого, а названный в дампе драйвер стоит первым.
- **Долго включается:** Volt узнаёт много мелких программ, которые замедляют вместе, и медленный диск. Время у программы больше не завышается.
- **Греется или шумит:** называет, кто греет: программу, даже зависшую на одном ядре, того, кто занял видеокарту, остановившийся вентилятор или план питания.
- **Ответы на Главной** вдвое короче: причина, один шаг с кнопкой и измеренные значения, остальное под «Подробнее».
- На [сайте](https://tort1k558.github.io/volt/ru/) объяснено, что делать, если ping проходит, а браузер не работает, если роутер не выдал адрес и если не хватает DLL.

## [1.0.0-beta.35] — 2027-01-02

### Added
- File recovery: the finds can be shown by day, like a photo album. Before unsaved documents are written to the drive with the deleted files, Volt asks.
- Stutters: Volt sees when a driver held the processor and names it. Before, this was called a delay inside the game.
- Settings, "Report a problem" opens a short form with the versions already filled in.

### Changed
- Settings are much shorter; everything you have set stays.
- The search understands what was typed in the wrong keyboard layout and more everyday words.
- "Health check" is now called "All checks" everywhere.
- Windows settings: the largest promises were measured or taken back, every setting says what it costs, and turning off the search index is no longer offered.
- "Start or sleep" explains hibernation on PCs without sleep.
- Home is calmer: "Start recording" stands back and says what it is for, "Overlay" and "Panel" have their names in small windows too, and what could not be checked is one sentence.
- In Russian, all units are written in Russian. The demo recording no longer blames an antivirus.

### Fixed
- Numbers, dates and sizes in findings and answers follow the language of Volt.
- Stutters: Volt names the program that keeps the game's drive busy, tells missing RAM from loading, no longer blames a game on itself, and gives advice that fits Defender and other parts of Windows.
- Messages of Windows tools are readable when Volt speaks another language than Windows.

### Tested
- Causes of stutters against a known truth: a test game on a server stuttered on purpose in 16 ways, one of them with a driver made for the trial. Examined one by one, beta.34 named 5 of the first 15 wrongly; the new version named all 16 rightly in the full run. In later single runs the case "not enough memory" was wrong once in three. Without administrator rights only averages are known, and then Volt more often says that it cannot tell, and once in the later runs it named a wrong cause.
- Recording the calls of drivers: no clear difference in frame times on two servers, at most about 1 % under steady network traffic.
- Windows settings: the gains of turning off Defender and the search index and of the High performance plan, measured on one server.
- The search with 194 phrases, 101 of them real questions. Finds by day with 30 deleted photos on a virtual card.
- An independent review in two rounds; what it could show is repaired. Known: when a driver and another program hold the same processor, only the driver is named.
- Not tested: a real game, a real graphics card, real faulty drivers, PCs with very many processors, real photos, a Russian Windows.

### По-русски
- **Рывки в играх:** причина называется намного вернее. Volt видит программу, занявшую диск игры, драйвер, занявший процессор, и нехватку памяти, а советы подходят и для Защитника, и для других частей Windows.
- **Восстановление:** найденное можно смотреть по дням, как в фотоальбоме. Перед записью несохранённых документов на диск с удалёнными файлами Volt спрашивает.
- **Главная** спокойнее: «Начать запись» объясняет, зачем она, «Оверлей» и «Панель» подписаны и в небольшом окне.
- **«Настройки»** намного короче, всё настроенное сохраняется. «Сообщить о проблеме» открывает короткую форму с уже вписанными версиями.
- **«Настройка Windows»:** самые громкие обещания замерены или убраны, у каждой настройки сказано, чего она стоит. Отключение индекса поиска больше не предлагается.
- **Поиск** понимает текст, набранный в другой раскладке, и больше обычных слов. «Проверка ПК» теперь везде называется «Все проверки».
- **Числа, даты и единицы** следуют языку Volt: 1,2 ГГц, 30.12.2026, 18,7 Вт.

## [1.0.0-beta.34] — 2027-01-01

### Added
- The website has a guide for unknown devices and missing drivers.
- Drivers explains every device that does not work: what it is, what the code means, what to do and where its driver is, without internet.
- Laptops: how much the battery loses in sleep, how long a charge really lasts, and that a charge that stops early is mostly a limit set on purpose.
- Home, "Start or sleep" says why the PC does not sleep, wakes up, goes off while asleep or loses charge. In French Windows Volt now sees what keeps the PC awake.
- "No sound" recognises outputs that are switched off or unplugged, a program that keeps the output to itself, and a monitor that has taken over.

### Changed
- Driver offers say whether they are newer or older than yours. Volt asks when no restore point can be created.
- File recovery: photos are seen in the list, the most important advice stands first, and when nothing is found the page says what to do next.
- File recovery: the thorough search is offered after the quick one and keeps the earlier finds if it fails.

### Fixed
- Drivers: of two equal devices only the one that does not work is called broken.

### Tested
- File recovery on virtual drives on servers: 17 deleted photos back, and 17 after formatting with the thorough search; cancelled, pulled out in the middle, saved files identical. The quick search took 0.2 s after formatting a drive of 2 TB and 17 s with 240,000 deleted files.
- "No sound" in eleven situations built with a virtual sound cable on a server.
- Battery rules with seven real battery reports from the internet: no false warning.
- An independent review before the release; what it could show is repaired. Known: the count of black screens after waking covers 14 days and not 30, and nobody is warned when unsaved documents are saved to the drive that files are to be recovered from.
- Not tested: real memory cards, a failing drive, a laptop, real sleep, a real driver offer and its installation, HDMI monitors, Bluetooth headphones.

### По-русски
- **Восстановление:** фото видны прямо в списке, главный совет стоит первым, а если ничего не нашлось, страница подсказывает, что делать дальше. Тщательный поиск предлагается после обычного и сохраняет отмеченное.
- **Драйверы:** Volt объясняет каждое неработающее устройство: что это, что значит код, что делать и где взять драйвер. Интернет не нужен. У предложенных драйверов видно, новее они вашего или старее. Если точку восстановления создать не удалось, Volt спросит.
- **Ноутбуки:** сколько батарея теряет во сне и сколько держит на деле. Если заряд останавливается раньше, обычно это предел, поставленный намеренно.
- **Главная, «Включение или сон»:** почему ПК не засыпает, просыпается, выключается во сне или теряет заряд.
- **«Нет звука»** узнаёт отключённые и неподключённые устройства, программу, занявшую вывод целиком, и монитор, забравший звук на себя.
- На [сайте](https://tort1k558.github.io/volt/ru/) есть инструкция про неизвестные устройства и недостающие драйверы.

## [1.0.0-beta.33] — 2027-01-01

### Added
- Memory test: also lets data rest and finds addresses that end in the same place; compares your tests and says whether the speed or a module is the likely cause.
- Stability: "Load jumps" for PCs that go off in games; the verdict names the part that was wrong.
- The website has a guide for PCs that turn off in games.

### Changed
- Stability: a temperature sensor that is stuck at the start of a check stops it.
- All checks: the most important finding stands first, nothing is told twice, and findings that may belong together name each other.
- Home says what could not be checked and no longer calls missing sensors a problem. It tells of heat that lasts for a minute or more, and only as long as it lasts.
- Stability: all checks and the start button are seen together in a small window too.
- Cleanup shows how much the ticked items free; startup programs have a simple switch.
- Memory test: your earlier tests as a clear list.

### Fixed
- The buttons of findings lead to the repair, also into the settings of Windows.
- A check that hangs no longer stops the others.
- All checks: a drive that stops answering, or answers with an error, keeps its warning; free space and logged drive errors are shown all the same, and a late answer is added when it comes.

### Tested
- Memory test: errors planted into its own buffers are found by every pattern; two addresses that end in one place were made with memory mapped twice. Resting data stayed in memory on a server while another 10 GB were taken.
- "Load jumps" on servers with the processor and the software graphics adapter of Windows, not with a real graphics card.
- The buttons of about 50 kinds of findings, the startup switch, "Undo all changes" and the sums in Cleanup, pressed in real windows on servers.
- Drives that hang, fail or answer late were simulated. Two independent reviews before the release; what they could show is repaired. Known: two disks of equal size used one after the other in the same USB box are taken for one.
- Not tested: faulty memory, a weak power supply, a stuck sensor, a drive that is really dying, heat on a real PC.

### По-русски
- **Тест памяти:** даёт данным полежать и находит адреса, ведущие в одно место. Сравнивает ваши проверки и говорит, в чём вероятная причина: в скорости или в планке.
- **Стабильность:** «Скачки нагрузки» для ПК, которые гаснут в играх. Итог называет ошибшуюся часть. Если датчик температуры в начале проверки застыл, она останавливается. Все проверки и кнопка запуска видны сразу.
- **Главная и «Проверка ПК»:** самое важное стоит первым, ничто не повторяется, кнопки ведут туда, где это исправляют. Volt говорит, что проверить не удалось, и сообщает о нагреве, только если он держится.
- **Диски:** если диск перестал отвечать, его предупреждение остаётся, а свободное место и ошибки из журнала Windows видны в любом случае.
- **«Очистка»** показывает, сколько освободит отмеченное. У программ автозагрузки простой переключатель.
- На [сайте](https://tort1k558.github.io/volt/ru/) есть инструкция для ПК, который гаснет в играх.

## [1.0.0-beta.32] — 2026-12-31

### Added
- Graphics card: every card shows temperature, power and what limits it, with advice for NVIDIA and Intel. Volt notices when AMD settings made with it have been reset and names the likely reason.
- Speed says whether the PC is faster or slower than usual and what may be behind it.
- Drive speed: shows whether a large copy stays fast, and names USB 2.0, heat, a nearly full or a failing drive as the cause.
- Disks: one sentence says whether to act; Volt remembers the error counters (without serial numbers) and tells whether they grow.
- Overlay: letters with a dark edge, a size that follows the resolution of the monitor, and about half as many disturbances of the game. When a game covers it, it moves to the second monitor, or Volt says so.
- Panel: large numbers on screens of any shape, only what the PC can measure. It comes back with Volt; for a start in the tray there is a switch.
- Drive speed: a test file left on a drive that was pulled out is found and can be deleted.
- The website has two more guides: whether a drive is dying, and why copying is slow.

### Fixed
- Size check: a stick that is pulled out during the check is no longer called forged, and marks left on it can be deleted.
- Graphics card: beside a Ryzen with its own graphics the right card is tuned.
- Size check: files that a program has scrambled no longer end the check with an error.
- The overlay preview has the size of the real overlay.
- Disks: words fit into the ring.

### Changed
- Size check: when files on a drive are spoiled from some place on, Volt says what it saw and how to be certain, and no longer calls it a forgery.

### Tested
- The size check with virtual sticks on servers: honest ones pulled out while writing, between and while reading, four simulated kinds of forged ones, large clusters, foreign files beside the marks.
- The long copy on virtual drives that fill up, are pulled out or are busy with something else; reading speed against DiskSpd, the engine of CrystalDiskMark, on one server.
- The overlay with a test game on a server without a graphics card: about 3.6 slow frames a second instead of 5.7, and 1.9 without Volt. The panel with real windows on a server.
- Which AMD card is chosen: read on one real PC with a Radeon RX 6700 XT, nothing was changed there.
- Two independent reviews before the release; what they found is repaired, except for rare limits of the size check that are named in the feature list.
- Not tested: a real forged stick, a drive whose errors really grow, NVIDIA and Intel cards, a real reset by Adrenalin, a real exclusive full-screen game, two real monitors.

### По-русски
- **Проверка объёма:** флешку, вынутую во время проверки, Volt больше не называет поддельной, а оставшиеся метки можно удалить. Если на флешке есть файлы, Volt говорит, что увидел и как узнать точно, а подделкой называет только после полной проверки.
- **Скорость дисков:** видно, не падает ли скорость при долгом копировании. Среди причин теперь USB 2.0, нагрев, почти полный или неисправный диск.
- **Накопители:** одна фраза говорит, нужно ли что-то делать. Volt запоминает счётчики ошибок без серийных номеров и скажет, растут ли они.
- **Видеокарта:** у каждой карты видны температура, мощность и то, во что она упирается, есть советы для NVIDIA и Intel. Volt замечает, что сделанные в нём настройки AMD сброшены. Рядом со встроенной графикой Ryzen настраивается нужная карта.
- **Скорость:** говорит, быстрее или медленнее обычного работает ПК и в чём может быть причина.
- **Оверлей:** у букв тёмный контур, размер растёт с разрешением монитора, игре он мешает заметно реже. Если игра его закрывает, он переходит на второй монитор, а без него Volt об этом скажет.
- **Панель:** крупные цифры на экране любой формы, только то, что ПК может измерить. Открывается вместе с Volt; для запуска в трей есть переключатель.
- На [сайте](https://tort1k558.github.io/volt/ru/) ещё две инструкции: не умирает ли диск и почему медленно копируются файлы.

## [1.0.0-beta.31] — 2026-12-30

### Added
- Crackling and hitches: say "it happened just now" with a button or Ctrl+Alt+M, and Volt tells whether a driver was there, or that drivers are not the cause and where to look instead.
- Crackling and hitches: names the driver at work behind parts of Windows such as ndis.sys or dxgkrnl.sys, notices drivers that keep a core busy with many short calls, and shows the measurement before for comparison.
- The PC is slow: names the program that keeps the drive busy, the antivirus included, and recognises a failing drive, a limited power plan, a full system drive and memory held by drivers.
- Startup: shows how much work each program really makes after sign-in, where Task Manager only says "High".
- Internet trouble: recognises a dead DNS server, a network that wants a sign-in, a dead VPN and IPv6 that leads nowhere. For this the button also opens the test page of Microsoft that Windows itself uses.
- Volt warns when your processor or NVIDIA card is at its own limit and when a fan stops in the heat. A click opens the page with the answer. Each warning can be silenced for itself, serious ones for a week.
- Volt follows the contrast themes and the text size of Windows, works with the keyboard alone, and screen readers know its tabs, charts and rows.

### Changed
- First start: Volt opens at once and asks about administrator rights in its window, not before it. A "no" is remembered.
- The PC report begins with what is wrong and what to do, then the PC, temperatures and recent changes; it is readable on a phone.
- Volt installed by winget is updated by winget: the notice shows the command, and an update while Volt is running no longer leaves a broken folder.

### Fixed
- A damaged file with recordings is told and set aside also when Volt had ended properly. Before, nothing was recorded and nothing was said.
- Compare: picture and HTML always belong to the numbers shown. My PC: two graphics cards of the same name keep their own notes.
- Tables fit a narrow window.
- Closing Volt during a measurement no longer leaves a trace of Windows running.
- "Internet trouble" recognises sign-in pages in any character set and says when no name server is set.
- Fewer false alarms: fans that rest on purpose, and laptops and cards that are built to work at their limit (told once a day).
- Errors of two drives of the same model are given to the right one; where that is not possible, Volt says so.
- Damaged recordings are told and set aside also when the background recording is off.
- Recordings of a newer version in your own data folder are no longer called a missing drive.

### Tested
- The first start with an ordinary account on a server, with real clicks: "No", "Yes", a refusal in the question of Windows, and an existing installation. Nobody can agree to that question on a server, so the last step after "Yes" is not tried.
- "The PC is slow" in twelve situations built on two servers; a dead DNS server, a sign-in page and broken IPv6 set up on servers; the driver behind ndis.sys under network load.
- Installing, updating and removing with winget on a server; keyboard and contrast themes on all pages.
- Two independent reviews before the release. What they found and could show is repaired, except for small things. Known: a fan of the case that follows the graphics card can cause one false alarm after a start of Volt; with two drives of the same model a warning put off for a week may also hide one about the other drive when Windows changes their numbers.
- Not tested: a PC that really crackles, a real hotel network or VPN, a failing drive, a fan that stops, laptops, NVIDIA cards, a real screen reader.

### По-русски
- **Треск и рывки:** нажмите «Сейчас было» или Ctrl+Alt+M, когда затрещало, и Volt скажет, мешал ли в этот момент драйвер. За частями Windows вроде ndis.sys он называет настоящий драйвер.
- **ПК тормозит:** Volt называет программу, которая занимает диск, в том числе антивирус, и узнаёт неисправный или полный диск и ограничение в схеме питания.
- **Автозагрузка:** видно, сколько работы каждая программа создаёт после входа.
- **Интернет:** Volt узнаёт неработающий DNS-сервер, сеть, которая требует входа, неработающий VPN и IPv6, который никуда не ведёт. Для этого кнопка открывает ещё и проверочную страницу Microsoft, которой пользуется сама Windows.
- **Предупреждения:** процессор или карта NVIDIA дошли до своего предела, вентилятор остановился при нагреве. Каждое можно отключить отдельно, серьёзные откладываются на неделю.
- **Отчёт о ПК** начинается с того, что не так и что делать. Его удобно читать с телефона.
- **Первый запуск:** Volt сразу открывает окно и спрашивает о правах администратора в нём. Ответ «Нет» запоминается. Для уже установленных копий всё по-старому.
- **Доступность:** контрастные темы и размер текста Windows, работа с одной клавиатуры, вкладки и таблицы видны экранному диктору.
- **Исправлено:** запись событий Windows больше не остаётся работать, если закрыть Volt во время замера; о повреждённом файле записей Volt сообщает всегда.

## [1.0.0-beta.30] — 2026-12-30

### Added
- Volt has a [website](https://tort1k558.github.io/volt/) with short guides for twelve common PC problems, in English and Russian. They help without Volt too.
- Home, "Nobody hears me": finds where your voice gets lost: privacy settings, a muted, disabled or wrong microphone, or a program that listens to another one. Volt listens for five seconds, looks at the loudness only and stores nothing.
- Internet trouble: names a proxy that no longer answers, often left behind by a VPN. Before, Volt could call such a connection fine.
- All checks: a Windows update that fails again and again, with the cause when its error code has a known one.
- My PC says for every part whether it is all right and at full speed: memory, graphics card, drives, monitor, battery. "Copy in short" puts the PC into a few lines for a chat.
- Games: Ctrl+Alt+B begins and ends a test run while recording; the overlay shows its FPS, 1 % low and stutters next to those of the run before.
- Compare says first which run was better, or that there is no clear difference, and compares test runs, also two of one recording.
- Games: a result or a comparison can be copied as one picture for a chat.
- Crashes: hardware errors (WHEA) say whether the processor, the memory or a device on PCI Express reported them, and which device. Before, the processor was always blamed.
- Crashes: crashes of programs explain the error and name the other program whose library it was; about 20 more stop codes are explained; drivers are called by maker and purpose.
- Temperatures are judged by the limit of your own processor or NVIDIA card, and Sensors shows how far away it is. One number for all called a healthy Intel processor too hot and a Ryzen at its limit normal.
- Sensors have plain names, can be chosen by kind, and Volt says which are hidden and why. Empty connectors of the board are left out.
- Crashes: a plan for PCs that go off or freeze without a blue screen. Volt finds graphics card hangs, heat shutdowns and watchdog restarts, and says so when the cause cannot be known.
- Stability: a check during which the PC went down stays in the history; every result says what it does not prove.
- Games: a game Volt has not noticed is chosen from the running programs with one click, and what is no game is never recorded again. Launchers and tools in game folders are left out, common emulators are recognised.
- The list of recordings can show one game only, tells the FPS of each, and deletes everything a filter shows.
- Disk space: every large thing says whether it may go, starting with what can be cleaned at once. New: former Windows, iPhone backups, leftovers of Steam games, downloads, restore points. The folder map explains WinSxS, Installer and others.
- All checks: why documents hang in the print queue.

### Fixed
- Privacy: the PC report and the copied or saved "My PC" could contain names of Bluetooth devices that are no longer paired, for example headphones called after their owner. Such lines stay on the PC now.
- Recovery by content: MP3 files keep the cover, loudness and lyrics that music programs write behind the sound.
- Recovery by content: music in an MP4 container that is marked like a film is called ".m4a" and listed as music.
- Memory: two modules in newer Intel PCs were called single-channel, and on many AMD boards the channels were not recognised.
- A graphics card that runs with 8 of 16 lanes is no longer a warning: laptops and many boards do that on purpose, and games lose little.
- Games: on systems where PresentMon stays silent at first, an open Volt window could keep a recording without any FPS.
- Crashes: the hint to test the memory no longer appears for programs with faults of their own.
- Deleting a recording could hit another one that was opened while the question was on the screen.
- A test run is not lost when the game closes first.
- Home: the tick of "No problems found" stands on green and not on amber.
- Small windows: buttons move below their text instead of squeezing it into a column of letters, and Disks is no longer empty after Refresh.

### Changed
- One look for empty pages, fold-outs, lists and tables; titles stay in place; Settings are shorter and plainer.
- Windows settings: the print spooler setting is gone; on Windows 11 it changed nothing. Whoever has applied it can still undo it.

### Tested
- Everything new was tried with made-up data or on servers without real hardware: a virtual sound cable, a dead proxy address, update errors written into the log, paused and unreachable printers, a test game with the real PresentMon, four real crash dumps with hardware errors from public reports.
- An independent review before the release tried to break the new parts; the two faults that mattered are repaired. Known: with two graphics cards of the same name My PC shows the notes of both on each.
- Recordings of beta.29 open in this version, and new ones in beta.29.
- Not tested: a real microphone or headset, a real game with the new key, NVIDIA cards, laptops, real printers and iPhone backups.

### По-русски
- **Главная:** «Меня не слышно» находит, где теряется голос. Volt называет мёртвый прокси после VPN, обновление Windows, которое раз за разом не ставится, и причину, по которой застряла печать.
- **Мой ПК:** о каждой части видно, исправна ли она и на полной ли скорости. Температура оценивается по пределу именно вашего процессора или карты NVIDIA. У датчиков понятные названия.
- **Игры:** Ctrl+Alt+B начинает и заканчивает тестовый прогон, итог виден прямо в оверлее. «Сравнение» сначала говорит, что лучше. Результат копируется картинкой, а незамеченную игру можно выбрать одним щелчком.
- **Сбои:** план для ПК, который гаснет или зависает без синего экрана. Процессор больше не виноват по умолчанию: видно, какое устройство сообщило об ошибке. Вылеты программ объяснены.
- **Место на диске:** у каждой крупной вещи написано, можно ли её убрать.
- **Интерфейс:** единый вид страниц, маленькое окно больше не ломает текст, настройки короче.
- **Личное:** в отчёт о ПК могли попасть имена Bluetooth-устройств, которые уже не подключены. Теперь они остаются на вашем ПК.
- **Исправлено:** удаление записи могло задеть другую, открывшуюся, пока на экране был вопрос; две планки памяти в новых ПК с Intel назывались одноканальными.
- У Volt появился [сайт](https://tort1k558.github.io/volt/ru/) с инструкциями по двенадцати частым проблемам ПК.

## [1.0.0-beta.29] — 2026-12-30

### Added
- Recovery by content finds RAR archives with a password and hidden names. They do not say how long they are, so Volt takes what looks encrypted up to where something else begins.
- Recovery by content keeps what phones hang behind a photo: the film of a moving photo, the brightness of an Ultra HDR one, the second picture of two lenses. Before, a photo ended at its first end mark.

### Fixed
- Recovery by content: a raw picture of a Panasonic or Leica camera that was cut off hid the whole one behind it.
- Recovery by content: WEBM, OPUS, M4V and M4B files get their own extension.

### Tested
- Real photos of a public collection on a virtual exFAT drive whose tables were wiped before formatting. A Galaxy S8 photo with selective focus (18 MB were lost before), a moving photo of a Note 8 and photos of Nikon and DJI cameras with a second picture came back the same to the last byte. About 50 of 400 are still shorter than the original; the twelve looked at lack zeros, notes of the camera or small copies of the picture, and one (HTC One M8) probably the data of its second lens.
- Moving photos of Google and Ultra HDR photos were tested with made-up files only.
- A real RAR archive with hidden names was found with 16 zeros too many at its end. It was not unpacked.
- Not tested: a real memory card or phone.

### По-русски
- **Фото возвращаются вместе с тем, что приклеено за снимком:** роликом живого фото, вторым снимком, яркостью Ultra HDR. Раньше найденное по содержимому фото обрывалось на первой метке конца.
- **RAR с паролем и скрытыми именами** находится по содержимому.
- **Обрезанный снимок Panasonic или Leica** больше не прячет целый, лежащий за ним.
- WEBM, OPUS, M4V и M4B получают своё расширение.

## [1.0.0-beta.28] — 2026-12-30

### Fixed
- Recovery by content: workbooks and documents with macros, templates and slide shows get their own extension. Before, a workbook with macros was called ".xlsx", and Excel refuses to open it under that name although nothing is wrong with it.
- Recovery by content: Office documents with a password were called ".ole", which nothing opens. Now they are called "password-0001.docx", and the page says that the ending may have to be ".xlsx" or ".pptx".
- Recovery by content: documents of programs that write the names inside in another case or with backslashes were called ".ole" or ".zip".

### Tested
- 428 real documents (Word, Excel, PowerPoint, Outlook, Visio, OpenOffice, PDF, RTF) on a virtual exFAT drive whose tables were wiped before formatting: all came back, 420 of them the same to the last byte, the others 1 or 512 bytes shorter at the very end. 425 got the extension of their name; of the other three one has a password and two are old Word files under a wrong name.
- All 13 documents with a password of the two collections are recognised.
- Not tested: opening them in Office itself.

### По-русски
- **Документы, найденные по содержимому, получают верное расширение.** Книгу с макросами Volt называл «.xlsx», и Excel отказывался её открывать, хотя файл был цел. То же с документами Word и презентациями с макросами, шаблонами и показами.
- **Документы Office с паролем узнаваемы.** Раньше они назывались «.ole», теперь «password-0001.docx», а под просмотром есть пояснение, как их открыть.

## [1.0.0-beta.27] — 2026-12-30

### Added
- Games: when the frames of a recording come in bunches, as they often do with frame generation, Volt says so, how many FPS the game itself makes then, and that "1 % low" says little in this case.

### Fixed
- Recovery: workbooks and documents with macros, templates and slide shows (XLSM, XLSB, DOCM, DOTX, PPSX and others) are checked like their ordinary relatives and listed among the documents.
- Games: when PresentMon goes on running but tells of no frame any more, after the monitor was off for example, it is started anew. Before, no FPS were recorded until Volt was started again.

### Tested
- Bunches of 2, 3, 4 and 6 frames are recognised in made-up recordings, and ordinary ones are left alone.
- A stand-in for PresentMon that tells of one frame and then goes silent: the version before waited for ever, this one starts it anew.
- Not tested: a real game with frame generation, the real PresentMon after the monitor was off, and a real deleted XLSM file from the search to Excel.

### По-русски
- **Генерация кадров (DLSS, FSR, XeSS):** если кадры в записи идут пачками, Volt скажет об этом, назовёт, сколько FPS считает сама игра, и предупредит, что «1 % low» тогда мало говорит о плавности.
- **Запись FPS не пропадает,** если программа, считающая кадры, замолчала, например после выключения монитора. Volt запустит её заново.
- **Восстановление:** документы с макросами, шаблоны и показы (XLSM, XLSB, DOCM, DOTX, PPSX и другие) проверяются как обычные и видны в разделе «Документы».

## [1.0.0-beta.26] — 2026-12-30

### Added
- Recovery by content finds FLAC music, after a format for example. Every piece of sound is checked, so what is called whole is whole.

### Fixed
- Drives: a SATA SSD that does not tell its wear was shown with "100 % left", whatever its age. Now Volt asks the drive itself, by the page the ATA standard has for it, and says so when it could not be read.

### Tested
- 57 FLAC files of the set the makers of the format try players with, on virtual drives with exFAT, FAT32 and NTFS whose tables were wiped before formatting: all came back, the same to the last byte. (Corrected later: on NTFS a part of the table may have survived the wiping.) Of 88 files, most of them odd on purpose, 78 were measured exactly; nearly all others are broken by design.
- What a SATA SSD answers about its wear was tested with made-up answers only.
- Not tested: a real SATA SSD, a real stick with music, and FLAC files that lie on the drive in pieces, which are not found by content.

### По-русски
- **Музыка FLAC находится и без таблицы файлов,** например после форматирования. Каждый кусок звука проверяется, и файл возвращается байт в байт.
- **Износ SATA SSD:** если Windows его не знает, Volt спрашивает у самого накопителя. Раньше такой диск получал «ресурс 100 %» при любом возрасте. Если узнать не удалось, Volt так и скажет.

## [1.0.0-beta.25] — 2026-12-30

### Fixed
- Recovery from FAT32 with many small files: the search could take many minutes, because each file cost dozens of reads. Now one read serves several files.

### Tested
- FAT32 made by Windows with 60 000 deleted small files: all found in 7 seconds instead of 44. With 200 000 the version before had not ended after seven minutes; the new one was tried with that many on a card that exists only in memory, where every place was found that FAT32 has not wiped out altogether.
- A million deleted files on NTFS (16 seconds) and 200 000 on exFAT (9 seconds): all found.
- 60 000 files after a quick format: 60 000 came back from exFAT, 59 998 from FAT32 and 59 787 from NTFS, the same to the last byte.
- Not tested: a real stick with that many files.

### По-русски
- **Восстановление с флешек и карт FAT32, где много мелких файлов, стало в несколько раз быстрее:** 60 тысяч файлов за 7 секунд вместо 44. На 200 тысячах прежняя версия не справлялась и за семь минут.

## [1.0.0-beta.24] — 2026-12-30

### Changed
- Recovery: far less memory on large drives. NTFS with 8 TB: 42 MB instead of 548, with the thorough search 46 instead of 818. exFAT with 8 TB and clusters of 32 KB: 110 MB instead of more than 2300. FAT32 with 2 TB: 38 MB instead of 824.

### Fixed
- Recovery: photos taken with a phone held upright are no longer shown on their side in the preview, and neither are the small pictures inside raw files of cameras.
- Recovery: in a small window the preview shows the whole photo, with the words beside it.

### Tested
- Virtual drives of 8 TB with NTFS and exFAT, with the deleted files near the end, and of 2 TB with FAT32: 400 of 400 files came back, the same to the last byte. This is checked from now on, with a limit for the memory.
- All turns a phone writes down, and the beginnings of raw files of several makers, made for the test.
- Not tested: a real drive of several terabytes, and real raw and HEIC photos.

### По-русски
- **Восстановление на больших дисках занимает в разы меньше памяти:** NTFS на 8 ТБ около 42 МБ вместо 548, тщательный поиск 46 вместо 818. На exFAT и FAT32 так же.
- **Вертикальные фото с телефона** в просмотре больше не лежат на боку. Картинки внутри RAW-файлов фотоаппаратов тоже.
- **В небольшом окне** фото в просмотре видно целиком, пояснение стоит сбоку.

## [1.0.0-beta.23] — 2026-12-29

### Fixed
- Recovery: in a small window the names of the found files were cut off or could not be read at all. The preview stands below the list there.
- Games: in a small window a recording had one line left for its results. The list of recordings stands above it there, and the page scrolls.
- The wheel of the mouse goes on with the page when a list in it has come to its end.

### Tested
- Pages filled with data in three window sizes on Windows 11 and Windows Server: 200 000 found files, a recorded game, five blue screens, the start-up list. Of the found files only the rows that are seen are built, so memory stays as it was.
- The wheel over the list of found files in a running window: the list moves first, the page when the list has come to its end.
- Not tested: a real mouse, and a large picture in the preview below the list.

### По-русски
- **«Восстановление» в небольшом окне:** имена найденных файлов было не прочитать. Теперь они видны целиком, а просмотр файла стоит под списком.
- **«Игры» в небольшом окне:** итогам записи оставалась одна строка. Теперь список записей стоит сверху, итоги под ним во всю ширину, страница прокручивается.
- **Колесо мыши** больше не застревает в конце списка: дальше прокручивается сама страница.

## [1.0.0-beta.22] — 2026-12-29

### Added
- Search (Ctrl+K) understands plain words: "the stick will not eject", "pc is slow", other forms of a word and slips of the finger. The nine questions of the start page can be found there as well.
- Health check: a built-in drive that Windows had to ask again and again, which freezes the PC for some seconds each time. Usually it is the cable.

### Fixed
- Drives: in a window narrower than about 1000 points the page showed nothing but the name of the drive. Health, temperature and all values are there again.
- Recovery: in a low window the copies of unsaved documents lay below the edge and could not be reached. The page scrolls now.
- Start page: in a small window the names of the questions are no longer cut off.
- Windows settings and Drivers: in a small window the list had hardly any room left, or none at all. The page scrolls now.

### Tested
- Fourteen pages in three window sizes on Windows 11 and Windows Server: no cut words, and no page that loses its content.
- The search with 98 questions in plain words, 25 of them written down after the words had been chosen: 24 of those 25 lead to the right place at once.
- Not tested: a drive that really has to be asked again and again, and a long list of found files in a low window.

### По-русски
- **«Накопители» в небольшом окне:** страница была пустой, видно было только имя диска. Теперь здоровье, температура и всё остальное на месте.
- **Другие страницы в небольшом окне:** у «Драйверов» и «Настройки Windows» снова виден список, «Восстановление» прокручивается до копий несохранённых документов, подписи на главной не обрезаются.
- **Поиск (Ctrl+K) понимает обычные слова:** «флешка не извлекается», «комп тормозит», другие формы слов и опечатки. Девять вопросов с главной теперь тоже в нём.
- **«Проверка ПК»** предупреждает о внутреннем диске, который отвечает не сразу и из-за этого ПК замирает на секунды. Чаще всего виноват кабель.

## [1.0.0-beta.21] — 2026-12-29

### Added
- Health check: a USB drive whose size looks forged, exactly 1024 GB for example, is pointed out together with the way to check it.
- Health check: a USB device that keeps disconnecting and connecting again is named, with the number of times, when Volt runs in the tray. Otherwise the device that was connected last is told, for whoever has just heard the sound.
- Health check: a write-protected stick, card or drive, and which of the four causes it is: a mark on the drive, a mark on the partition, a setting of this PC, or the drive itself. In the last case the data should be copied at once.
- Disk space: "A file cannot be deleted, a stick cannot be ejected?" names the program that is in the way, also when that program only runs from there or has loaded a library. For a drive Volt reads what Windows noted when it refused. It closes nothing.
- Drive speed: the check for a forged size also works on a drive with files. Volt only reads their beginnings and finds the place behind which they are spoiled. Before, everything had to be copied elsewhere first.

### Fixed
- Drive speed: the check for a forged size is offered for all USB drives. Before, a "portable SSD" that Windows takes for an ordinary drive had no such button.
- Recovery: text files that were written over and hold only noise are shown as damaged and no longer as probably intact.

### Tested
- On Windows 11 and Windows Server: a file, a running program and a loaded library in use, a refused ejection, and a drive, a partition and a device that refuse to be written to. On Windows Server: forged sizes on exFAT, FAT32 and NTFS. All with virtual drives.
- The names of USB devices on a real PC. A drive whose front was written over, as by an image flashed onto the wrong stick: every file that was still there and has a beginning to know it by came back.
- Not tested: a real stick, card or forged drive, and a USB device that really keeps disconnecting.

### По-русски
- **Файл не удаляется, флешка не извлекается:** «Место на диске» назовёт программу, которая их держит. Сам Volt ничего не закрывает.
- **Флешка или карта защищена от записи:** «Проверка ПК» скажет, кто запрещает: отметка Windows, настройка ПК или сам накопитель. В последнем случае данные надо сразу скопировать.
- **USB-устройство само отключается:** Volt в трее считает отключения и называет устройство.
- **Поддельный объём:** Volt предупреждает о подозрительных USB-дисках, а «Проверить объём» работает и на накопителе с файлами: они только читаются. Кнопка теперь есть для всех USB-дисков, и для «портативных SSD» тоже.
- **Восстановление:** затёртые тексты больше не обещаются как «скорее всего целые».

## [1.0.0-beta.20] — 2026-12-29

### Added
- Health check and start-up: how long shutting down takes and who holds it up, as Windows has measured it. A setting that wipes the page file at every shutdown, which can take minutes, is told as well.
- "The PC is slow" on the start page: Volt watches for six seconds and names one cause, whether it is the processor and the program behind it, full memory, a busy drive, drivers or a processor that is stuck. It takes the place of "Drive at 100 %", which is one of its answers and can still be found with Ctrl+K.
- Laptops, Health check: a charger that is connected and too weak, a battery that has lost 40 % or more of its capacity, and a processor that is stuck far below its ordinary clock (the "0.39 GHz" fault). Volt measures the real clock itself, for a quarter of a second.
- Laptops, My PC: how many watts flow into the battery or out of it right now.

### Fixed
- PC report: the number of the account, which Windows puts into the names of some tasks, is cut out like the name of the user.
- Windows settings: hibernation is no longer offered on PCs that cannot hibernate; Volt could turn it off there and not on again.
- Windows settings: undoing the change of Microsoft Defender switched the real-time protection on even when somebody else had switched it off before. Exactly the former state comes back now.
- Start-up: when Windows blames something that is not in the list of start-up programs, a service or a task, Volt names it. Before, it only said that none of the listed programs was to blame. The time after the desktop appears is no longer put down to start-up programs alone.
- PCs with an ARM processor (Snapdragon): Volt advised a driver for the temperature of the processor that cannot help there. It says now that these values are out of reach. The page Speed says that Windows translates Volt there, which lowers the results.

### Changed
- In the tray Volt gives unused memory back every five minutes, unless a game, a recording or other long work is going on.
- Health check: its questions are asked at the same time, so the answer comes sooner.

### Tested
- "The PC is slow" on servers with a program that loads the whole processor, one that takes nearly all memory and one that reads the drive without a pause: each was named rightly.
- All pages, the whole test suite, five minutes of the stability check and every setting of Windows, applied and undone, on a real Windows 11 25H2 with an ARM processor. Five pages and the answers of the system on a Windows 11 in Russian.
- Tabs of Notepad 11.2609, typed and closed without saving on a real Windows 11.
- Not tested: a real laptop with its battery and charger, a processor that is really stuck, and a graphics card on ARM.

### По-русски
- **На главной кнопка «ПК тормозит»:** за шесть секунд Volt называет причину: программу, память, диск, драйверы или застрявший процессор. Она заняла место кнопки «Диск занят на 100 %».
- **Ноутбуки:** сколько ватт идёт в батарею, слабая зарядка, изношенная батарея и процессор, застрявший на низкой частоте.
- **Долгое включение и выключение:** видно, сколько длится выключение и кто его задерживает, а при включении назван и виновник, которого нет в списке автозагрузки.
- **«Проверка ПК» отвечает быстрее:** на ПК разработчика около секунды вместо 1,7.
- **ПК с процессором ARM (Snapdragon):** Volt больше не советует там драйвер, который не поможет.
- **Настройки Windows:** гибернация не предлагается там, где ПК её не умеет, а отмена отключения Защитника возвращает ровно то, что было.

## [1.0.0-beta.19] — 2026-12-29

### Added
- Drive speed, for sticks and memory cards: is the size real? Forged ones show 1 TB, hold 32 GB and spoil the rest without a word. Marks all over the empty stick show it in minutes instead of hours.
- Health check and drive speed: a USB 3 drive that is connected through USB 2.0, because of the port, a hub or the cable. It copies about ten times slower then.

### Changed
- Saving files from a dying drive: a long zone that cannot be read is no longer tried in every single piece of 4 KB. Volt looks for its end, which spares the drive hundreds of attempts of a second and more each. Sound places shorter than 16 KB (64 KB when the zone is longer than a megabyte) inside of such a zone may be passed over.

### Tested
- Size of a stick, on virtual drives: honest ones of 16 GB, 60 GB and 1 TB are called honest, and those whose marks behind 5 GB were spoiled are called forged, in about a minute each. Forged sticks that write over their own beginning are tested on a model.
- A card with 64 places that cannot be read: 2331 failed attempts while saving instead of 4481 on exFAT, and as many files back as before.
- Not tested: a real forged stick, a real USB 3 drive in an old port, and a real dying drive.

### По-русски
- **«Скорость дисков» проверяет, настоящий ли объём у флешки или карты.** Поддельные показывают 1 ТБ, хранят 32 ГБ и молча портят остальное. Флешка должна быть пустой.
- **«Проверка ПК» и «Скорость дисков» замечают диск USB 3, подключённый через USB 2.0:** из-за порта, разветвителя или кабеля он копирует примерно в десять раз медленнее.
- **Сохранение файлов с умирающего диска:** Volt вдвое реже обращается к местам, которые не читаются.

## [1.0.0-beta.18] — 2026-12-29

### Added
- Health check: which programs, drivers and services keep the PC from falling asleep at this moment. Windows tells it to administrators only.

### Fixed
- Recovery from drives with damaged places: sound files near such a place were called lost and could not be chosen, because Volt leaps over the zone while it searches and took what it had not read for empty. They are listed as probably whole now and read closely when they are saved.

### Tested
- A card used for years on which 64 to 70 places cannot be read, imitated on servers: of the files that such a place touches, 26 of 78 were not saved on exFAT before and none now, on FAT32 31 of 84 before and 4 now. On exFAT every file that no such place touches came back.
- A program on a server that really asked Windows to stay awake is noticed.
- Not tested: a real dying card, which thinks for seconds about every place it does not give, and the answer of a Windows in Russian about what keeps it awake.

### По-русски
- **Восстановление с карт и дисков с битыми местами:** целые файлы рядом с таким местом назывались потерянными, и сохранить их было нельзя. Теперь они в списке, а при сохранении Volt читает их внимательно.
- **«Проверка ПК» показывает, что прямо сейчас не даёт ПК уснуть:** программы, службы и драйверы. Нужны права администратора.

## [1.0.0-beta.17] — 2026-12-29

### Added
- Health check: who wakes the PC. A timer of Windows, the network card, or a device that wakes it right after it fell asleep, when that has happened at least three times in two weeks, and where to switch it off.
- Recovery: texts from the tabs of Notepad of Windows 11 that were never saved, next to those of Office and Notepad++. They are saved as ordinary .txt files.
- Games: Volt tells when a game ran on the graphics card inside the processor while a real one had nothing to do, and where to change that. Before, it could only say that "the graphics card" was the limit.

### Tested
- Tabs of Notepad: all public sample files of github.com/ogmini/Notepad-State-Library are read rightly, among them a text of 840000 letters and a tab with 70 changes that was never closed. Bytes spoiled one by one never led to a text that had not been there.
- Not tested: the newest versions of Notepad, a real laptop with two graphics cards, and wake-ups by a timer on a Windows in Russian.

### По-русски
- **«Восстановление» достаёт несохранённые тексты из Блокнота Windows 11** и сохраняет их обычными файлами .txt.
- **«Тормозит в играх» и запись игры говорят, если игра шла на встроенной видеокарте,** а настоящая простаивала, и где это поменять.
- **«Проверка ПК» показывает, кто будит ПК:** таймер Windows, сеть или мышь, если это случалось не меньше трёх раз за две недели.

## [1.0.0-beta.16] — 2026-12-29

### Added
- Health check and My PC: how the colors travel to the monitor. With YCbCr 4:2:0 letters get colored edges, which looks like a broken monitor and is a setting or a weak cable.

### Fixed
- Recovery from FAT32: with small clusters the rest of a deleted folder is looked for farther away as well. The last files of folders were sometimes called overwritten, because the list of the next folder behind them was not recognised as their end.
- Recovery from FAT32: photos in pieces were often not put together on cards that had been used for long, because texts deleted long ago still seemed to lie in the middle of them.

### Tested
- A card that was used for years, imitated on servers: eight rounds of taking and deleting photos, about 7000 files, everything deleted in the end. Of the files that still lie there untouched came back: exFAT 100 %, NTFS 99 %, FAT32 with clusters of 16 KB 98 % (96 before), with 4 KB 94 to 95 % (92 to 93 before). Photos in two pieces on FAT32 with 16 KB: 146 of 151, 105 before. Those in four and more pieces are hardly ever put together.
- Ordinary deletion on FAT32 with clusters of 4 KB: about 4530 of 4550 files, about 4490 before.
- Not tested: a real card with places that cannot be read any more, and a real monitor or television with reduced color.

### По-русски
- **Восстановление с карт и флешек FAT32, которыми долго пользовались:** фото, лежащие в двух кусках, теперь собираются почти всегда (146 из 151, было 105). На мелких кластерах находится и больше обычных удалённых файлов.
- **«Проверка ПК» замечает урезанный цвет монитора** (YCbCr 4:2:0): из-за него у букв появляется цветная кайма. Формат цвета виден и в «Мой ПК».

## [1.0.0-beta.15] — 2026-12-28

### Added
- Crashes: when a program or an update has asked for the last restart, Volt says who it was and when. Nothing had crashed then.
- Crashes: programs that did not respond in the last 30 days, as Windows has noted them. Volt can find out what such a program waits for, and says how.

### Fixed
- Recovery from FAT32: of two deleted folders that had grown at the same time, one could get the end of the other, and the files at its own end were missing. The end of a folder is also looked for before its beginning now, and a list that no folder claims is no longer dropped.

### Tested
- Ordinary deletion on FAT32, 4550 whole files on real drives of Windows, compared byte by byte: with clusters of 4 KB 4326 came back before and about 4490 now, with 16 KB 4354 before and about 4547 now. NTFS and exFAT gave everything back before and still do.
- A program on a server that really asked Windows for a restart, and one that really stopped responding: both are named.
- Not tested: a restart by a real update of Windows, and an old stick or card that was used for years.

### По-русски
- **Восстановление с флешек и карт FAT32:** после обычного удаления не находилось около 200 целых файлов из 4550, теперь на кластерах 16 КБ не находятся единицы, на 4 КБ около 60. Volt терял конец списка папки.
- **«Сбои» показывают, кто запросил последнюю перезагрузку:** обновление Windows или программа.
- **«Сбои» показывают, какие программы не отвечали** за последние 30 дней.

## [1.0.0-beta.14] — 2026-12-28

### Added
- Recovery: copies of documents that were never saved. Word, Excel, PowerPoint and Notepad++ keep them in hidden folders under names that no program opens; Volt lists them and saves them under usable names. Without administrator rights.

### Changed
- "Trouble with sound" names a sound device that Windows reports an error for, for example an amplifier that did not wake up after sleep, and the program that puts Bluetooth headphones into the dull mode for calls.
- "Internet lags" tells when the cable connection runs at 100 Mbit/s although the network card can do ten times as much. Mostly a cable with one damaged wire is behind it.

### Fixed
- Recovery from FAT32 cards and drives, above all after formatting: whole files were called overwritten when a newer file had begun in the gap before them.
- "Hot or noisy": a processor that is hot without any work was called "not hot". Volt says now that the cooler does not do its job.

### Tested
- Six pairs of file systems on servers, 4550 files each: formatted from one into another, then compared byte by byte with what is still untouched on the drive. NTFS into FAT32 or exFAT: all or all but one came back. FAT32 into exFAT: 132 whole files were missed before, 1 or 2 now. Searching 200000 files on FAT32 takes as long as before.
- Not tested: copies made by a real Office, real Bluetooth headphones, a really damaged network cable, and a PC whose cooler does not work.

### По-русски
- **Восстановление с карт и дисков FAT32, особенно после форматирования:** целые файлы больше не считаются затёртыми, если перед ними начинался более новый файл.
- **«Восстановление» показывает копии несохранённых документов** Word, Excel, PowerPoint и Notepad++ и сохраняет их под нормальными именами. Права администратора для этого не нужны.
- **«Проблемы со звуком»** называет звуковое устройство, которое не заработало, и программу, из-за которой Bluetooth-наушники звучат как телефон.
- **«Лагает интернет»** замечает, что кабель работает на 100 Мбит/с, хотя сетевая карта умеет больше.
- **«Греется или шумит»** больше не пишет «не горячо», если процессор горячий без нагрузки.

## [1.0.0-beta.13] — 2026-12-28

### Changed
- Stability: on processors with AVX-512 (Ryzen 7000 and later, for example) the test uses these instructions as well. Some PCs fail with them alone, in video encoders and emulators, and passed the test before.
- What keeps a drive busy: Volt tells now when an SSD itself answers slowly although its health is fine, and names the driver of its controller when it is not the one of Windows.
- Health check: memory that a driver does not give back. The Task Manager shows no culprit for it; Volt tells how much it is and, where it can, whose driver it is.
- Map of folders: without administrator rights Volt says how much of the used space it could not see, instead of leaving a gap without a word.
- "Starts slowly": the time the BIOS takes before Windows begins to load is shown as well. On some new PCs that is a minute, and no startup program is to blame.
- In the tray Volt gives memory back 20 seconds after a game has ended or its window was closed.

### Fixed
- Updates: behind a VPN or a provider that gives many people one address, GitHub refused the question for a new version with "403". Volt reads the feed of releases then.
- Updates, drivers and the comparison with other PCs: without a connection Volt says so in plain words, instead of "No such host is known" or a number.

### Tested
- On servers: an update with the usual address of GitHub blocked; 6 GB hidden in a folder of the system, which the map without rights reports as missing and with rights finds; 4 GB of memory held by Windows itself, which the health check reports; 24 loads on sound drives without a false alarm; AVX-512 on two processors for three minutes without a false error.
- Memory in the tray, old and new version packed alike: 72 and 46 MB after 20 games, 84 and 61 MB after its window had been opened 50 times. 1200 times opened and closed: no growth.
- Not tested: a driver that really loses memory, a drive that is really slow, a processor that fails with AVX-512, and a BIOS that takes a minute.

### По-русски
- **«Чем занят диск?»** отличает занятые программы от SSD, который сам отвечает медленно, и называет чужой драйвер контроллера.
- **«Проверка ПК»** замечает память, которую держат драйверы и которую не показывает ни одна программа.
- **«Карта папок»** без прав администратора говорит, сколько занятого места она не видит.
- **«Долго включается»:** видно и время, которое занял BIOS ещё до Windows.
- **«Стабильность»** проверяет и команды AVX-512, если процессор их умеет.
- В трее Volt занимает меньше памяти после игр и после закрытия окна.
- Обновление находится, даже если GitHub отказывает в ответе (VPN, общий адрес провайдера). Сетевые ошибки написаны понятными словами.

## [1.0.0-beta.12] — 2026-12-28

### Fixed
- Crashes: when the event log of Windows could not be read, the page claimed 0 blue screens and 0 crashes. It says now that nothing is known.
- Volt did not start from a folder it may not write to, for example on a write-protected stick. It starts without saving now and says so.
- History of the PC and "what has changed" of games: when Windows did not answer at one start, board, memory and drives seemed to have been taken out and put in again. Such readings are neither stored nor compared now; wrong entries of earlier versions are no longer shown.
- My PC: "0 cores" and "no hardware errors" were shown when Windows had not told. Volt says that it does not know now, and names the service that does not answer in plain words.

### Tested
- Volt itself on a server, started with a full drive, a damaged database, damaged settings, a folder that may not be written, without performance counters, and with the services for sound, updates, search, printing, hardware questions (WMI) and the event log switched off: it opens every time.
- Tests hold the history of the PC: an incomplete reading is neither stored nor compared.

### По-русски
- **«Сбои»: Volt больше не пишет «0 синих экранов», если журнал Windows не читается** (его часто отключают «ускорители» Windows). Вместо нулей он объясняет, что сказать о сбоях нельзя.
- **История ПК больше не выдумывает изменений.** Если Windows при запуске не ответила, казалось, что плату, память и диски вынули, а потом вернули. Ложные записи прежних версий тоже больше не показываются.
- **Volt запускается из папки, закрытой для записи,** например с защищённой флешки: работает без сохранения и говорит об этом.
- «Мой ПК» больше не показывает «0 ядер», если Windows их не сообщила.

## [1.0.0-beta.11] — 2026-12-28

### Fixed
- Started together with Windows as administrator, Volt had a lower priority for processor and drive. Drive speed with many requests at a time came out up to four times too low. Existing startup tasks need not be made anew.
- At the start Volt waited for every drive, also for network drives whose computer is switched off. Drives are asked in the background now, network drives not at all.

### Tested
- On a server with a network drive whose computer does not answer, twice each: 1.0.0-beta.10 showed its first picture after 21.9 s, this version after 0.86 s, as without such a drive.
- Drive speed under a startup task of the old kind, 4 KB blocks, 32 requests at a time: 28 MB/s before, 81 MB/s now, as when started by hand.
- Not tested: a real drive that is dying; a test stands in for it.

### По-русски
- **Volt больше не ждёт выключенный сетевой диск при запуске.** Если к ПК подключён NAS или папка другого компьютера, а он выключен, окно не открывалось больше 20 секунд. Теперь открывается сразу.
- **«Скорость дисков» больше не занижает результат,** если Volt запущен вместе с Windows от имени администратора: случайное чтение выходило до четырёх раз ниже настоящего. Включать автозапуск заново не нужно.

## [1.0.0-beta.10] — 2026-12-28

### Fixed
- File recovery: an MKV film that had lain in pieces between other files was called whole although only its beginning was right. Its blocks are followed now.
- File recovery: an MP4 film put together from pieces is no longer called whole when the places of the cuts were not certain.
- File recovery on exFAT: a deleted MP4 film in pieces, a few of them overwritten, made the search take five minutes longer. It is not put together a second time now.
- File recovery: beside a TS or MTS film found by its name, its pieces are no longer listed as films of their own.

### Tested
- On servers, films of 4.8 GB in 14 to 18 pieces between other files. exFAT, old and new version on the same drive, twice each: the search with an MP4 took 319 s and takes 19 s, with the same result; beside a TS film 15 scraps of it were listed and 2 are now. NTFS without the record of the film: an MKV of which 428 MB were right is called damaged, an MP4 with uncertain cuts likely.
- Known: only MP4 and MOV films are put together from pieces when nothing tells where they lay. Of MKV, AVI and TS the pieces or the beginning come back then.

### По-русски
- **Фильм, лежавший на диске кусками, больше не называется целым по ошибке:** MKV, от которого верно только начало, помечен повреждённым, а MP4 с неточными стыками — «вероятно».
- **exFAT (флешки и карты памяти):** поиск с удалённым MP4, который частично затёрт, занимает секунды, а не лишние пять минут.
- Рядом с фильмом TS или MTS, найденным по имени, больше не показываются его же обрывки.

## [1.0.0-beta.9] — 2026-12-28

### Fixed
- File recovery by content: MPG films, RAR and 7z archives longer than 8 GB came back in pieces or not at all.
- File recovery: a 7z archive whose end had been overwritten was called whole. The checksum of its list of contents is compared now.
- File recovery: what was left of a long MKV or AVI film was called whole. It is called damaged now, and the rest can still be saved.

### Tested
- Files of 9.3 GB written by FFmpeg, 7-Zip and WinRAR (MKV, AVI, TS, MTS, MPG, WMV, MP4, 7z, RAR) come back byte for byte from their content, with 200 photos beside each. The same after 40 percent had been overwritten: no search hangs, all photos are there, and no rest is called whole. This runs with every change of file recovery now.
- Known: of an overwritten WMV or AVI the rest is offered with foreign data behind it; an MP4, 7z or RAR without its end is not offered.

### По-русски
Это про поиск **по содержимому**, когда имён файлов уже не осталось.
- **Остаток длинного фильма MKV или AVI больше не называется целым.** Теперь он помечен повреждённым; сохранить его по-прежнему можно. То же с архивом 7z, у которого затёрт конец.
- **Фильмы MPG и архивы RAR и 7z больше 8 ГБ** возвращаются целиком.

## [1.0.0-beta.8] — 2026-12-28

### Fixed
- **File recovery by content could go on for hours, a fault of 1.0.0-beta.7:** in a TS film longer than 8 GB every piece was taken for the beginning of another film and measured again.
- File recovery from a drive whose file system nobody can tell (RAW): a long TS film could mislead the guess where files begin. Its own beginning was lost then, and files beside it could be missed.

### Tested
- Recordings made by FFmpeg, whose writer OBS uses for MKV: MKV, AVI, TS and WMV of 9.3 GB each come back byte for byte. With 1.0.0-beta.7 the search in the TS one had not ended after 15 minutes; now it takes one.

### По-русски
- **Исправлена ошибка беты 7:** поиск по содержимому мог идти часами, если на диске лежал фильм TS длиннее 8 ГБ (например, запись с ТВ-тюнера).
- **Диски RAW:** длинный фильм TS сбивал Volt с толку, где начинаются файлы. Терялось начало самого фильма, могли пропасть и файлы рядом.

## [1.0.0-beta.7] — 2026-12-28

### Fixed
- File recovery by content: archives with a part of more than 256 MB were lost when they had been written in one go, as macOS, browsers and cloud services do. Their ends are collected on the way now and tell where each begins.
- File recovery by content: films (MKV, AVI, TS, WMV), archives and mailboxes longer than 8 GB were not found. Such an MKV is followed block by block, as an overwritten one still claims its full length. The free room is mapped once now instead of anew for every file.

### Tested
- On servers, compared byte by byte: archives of 401 MB and 5 GB written in one go and an MKV of 10 GB, all lost before, come back whole; the thousands of pictures around them as before. Of an MKV that had been overwritten after 200 MB, 195 MB are offered and not the 15 GB its header tells of.
- Not tested at such a size: AVI, TS, WMV and Outlook files, and recordings of a real program.

### По-русски
Это про поиск **по содержимому**, когда имён файлов уже не осталось.
- **Большие архивы больше не теряются.** Архивы от macOS, браузеров и облачных сервисов с крупным файлом внутри раньше не находились.
- **Записи длиннее 8 ГБ** (например, MKV) теперь находятся. Если конец записи затёрт, Volt предложит только уцелевшую часть.

## [1.0.0-beta.6] — 2026-12-28

### Fixed
- File recovery: of several lost partitions, one that began more than a gigabyte behind the last one found was passed over without a word. The rest of the room is offered for searching now.
- File recovery in room without a partition, and in the copy of a whole disk: partitions met on the way are opened, so their files come back with names and folders and not only by their content. With several partitions each has a folder of its own.
- File recovery after formatting: NTFS drives with large records ("format /L", used for backups and very large files) gave nothing back by name.

### Tested
- On servers with virtual disks: of two deleted partitions 2.5 GB apart, the second was not mentioned before and gives back all 267 files with names and folders now; the image of a disk with two partitions gives back all 526. NTFS with records of 4096 bytes after quick formatting, 4550 files: 0.191 brought 1400 back in 951 s, this version 4403 in 14 s. Drives with sectors of 4096 bytes behave like others.
- Not tested: a real hard disk of several terabytes. Room without a partition is read as a whole there, which takes hours.

### По-русски
Всё в этом выпуске — про «Восстановление».
- **Пропавшие разделы больше не пропускаются молча.** Раздел, лежащий далеко за найденным, раньше не показывался вовсе. Теперь его место можно прочитать, и файлы вернутся с именами и папками.
- **Подходит копия всего диска,** а не только одного раздела. Файлы разных разделов не смешиваются.
- **Диски NTFS, размеченные под большие файлы** (`format /L`), после форматирования теперь возвращают файлы с именами.

## [1.0.0-beta.5] — 2026-12-28

### Fixed
- **With a graphics card of AMD, Volt could be ended by Windows when the driver was restarted,** for example after a game had crashed: just when the recording is needed. A fault of the sensor library (LibreHardwareMonitor #2721). Volt now looks before it reads, shows no values for a moment and opens the card anew.
- USB sticks are asked for their state only once, when the sensors are opened. Some drop off the PC when they are asked again and again (LibreHardwareMonitor #2698).
- The reasons for stutters were missing for the rest of a game when something, for example a second Volt, had ended the trace of Windows they come from. The trace is opened anew now.
- When PresentMon, which tells Volt of the frames, ended by itself during a game, the rest of the recording had no FPS. It is started anew now, at most every 30 seconds.
- When somebody without administrator rights enters the password of another account, Volt runs as that other person, and Windows settings, startup programs, cleanup and recordings are theirs. Volt says so now, and how to reach one's own. The start with Windows is refused there, as it would be set up for the wrong person.
- Home: the button "All checks" no longer grows over several lines.

### Tested
- With a Radeon RX 6700 XT the sensors are the same as before, 116 of 126 with values.
- On servers: reading a block of memory that was taken away ends a .NET program, and the look beforehand notices it; the trace of Windows ended twice, of seven stutters the old version kept none and this one five; a second administrator starts Volt on the desktop of somebody else and is told so. A stand-in for PresentMon that ends by itself is started anew.
- Not tested: a real restart of the AMD driver, and a USB stick that drops off when it is asked.

### По-русски
- **С видеокартой AMD Volt больше не вылетает вслед за игрой,** когда та роняет драйвер. Показания пропадают на несколько секунд, потом карта открывается заново.
- **FPS и причины рывков не пропадают до конца игры,** если упал PresentMon или оборвался журнал Windows (например, из-за второй копии Volt).
- Флешки больше не опрашиваются постоянно: некоторые от этого отключались от ПК.
- Если Volt запущен по паролю другого человека, он предупреждает, что настройки, автозагрузка и записи здесь не ваши.

## [1.0.0-beta.4] — 2026-12-27

### Added
- Cleanup shows how far it is and can be stopped. With 150000 small files it takes half a minute, and until now there was neither. Stopped, it tells what has been deleted; the rest stays.

### Fixed
- Sensors: on some PCs with several SATA drives all of them bore the name of one, a fault of the sensor library (LibreHardwareMonitor 0.9.6). Volt asks Windows for the names when one occurs twice.

### Tested
- Cleanup of 150000 files stopped twice on a server: it ended within 0.1 s, and deleted and remaining files added up to all of them. The names of drives were checked by tests with the case that had been reported; no PC with this fault was at hand.
- File recovery, thorough search, against 0.191 on the same drives of 9 GB, four runs each: FAT32 with blocks of 4 KB 290 → 34 s, 16 KB 143 → 34 s, 32 KB 18.5 → 11.3 s; exFAT is 1–2 % slower.

### По-русски
- **Очистку можно остановить,** и видно, сколько уже сделано. Остановленная, она говорит, что удалено; остальное не тронуто.
- **Датчики:** на некоторых ПК с несколькими дисками SATA все они назывались именем одного. Теперь у каждого своё имя.

## [1.0.0-beta.3] — 2026-12-27

### Added
- **The check of the PC names a drive whose hardware has reported errors to Windows** (twice and more in 90 days). Volt had left out this very entry of the log (disk 154), and the counters of the drive itself can look fine at the same time. Needs administrator rights.
- Crashes: hardware errors of the drive Windows runs from are named as evidence when blue screens point to a drive, with the advice to back it up.
- The report of the PC, and what "My PC" copies and saves, leave out the names of Bluetooth devices, which often bear the name of their owner.

### Changed
- The notification about an error of a drive names the drive and says what to do; before, it said "Disk I/O error". A stick or an external drive that was taken out is no alarm any more.

### Fixed
- Mounted image files (.vhd, .iso) no longer count as errors of a drive: Windows logs one whenever they are taken out. The report of a PC showed 206 of them as "Disk I/O error".

### Tested
- With the real log of a PC, whose system drive had reported three errors while its own counters were fine, and on a server with entries written into the log of Windows: the drive is named, a mounted image raises no alarm. The names of Bluetooth devices were checked by tests only.

### По-русски
- **Volt замечает аппаратные ошибки диска, которые Windows записала в журнал,** даже если собственные счётчики диска хорошие. Проверка ПК называет диск (нужны права администратора), а уведомление советует сделать копию.
- Отключённый образ диска или выдернутая флешка больше не считаются ошибкой диска.
- **Из отчётов убраны имена Bluetooth-устройств:** часто это имя хозяина.

## [1.0.0-beta.2] — 2026-12-27

### Fixed
- Windows settings: a service that Volt had turned off could stay off until the next restart when that was undone within a moment, because it was still stopping. Volt now waits until it has really stopped or started.
- **Startup: a script is no longer listed as a program of Microsoft.** Volt showed the publisher of PowerShell, cmd or wscript when these only ran something else, so a harmful script would have looked trustworthy. It says "through powershell" now.
- Without administrator rights some pages told that they are needed but offered no way: "Graphics card", the search for drivers and "Stability" now have the button to restart, and "Crackling and hitches" shows one clear button instead of a grey one beside it.

### Tested
- Windows Search turned off and on again at once, 20 times on a server: it stayed off 8 times before and never now.
- Every page and every button of "What happened?" of a fresh installation without administrator rights, looked at in pictures; the changed ones also with these rights.

### По-русски
- **«Настройка Windows»: отменённое отключение службы теперь действительно отменяется.** Если отменить сразу, служба (например, поиск Windows) могла остаться выключенной до перезагрузки.
- **«Автозагрузка»: скрипт больше не подписан как программа Microsoft.** Раньше Volt показывал издателя PowerShell, через который скрипт запущен, и вредный скрипт выглядел бы надёжным. Теперь там «через powershell».
- **Без прав администратора больше нет тупиков:** «Видеокарта», поиск драйверов и «Стабильность» предлагают кнопку перезапуска, а в «Треске и рывках» осталась одна понятная кнопка.

## [1.0.0-beta.1] — 2026-12-27

The first beta: Volt is meant for everyone now, and your reports decide what comes next. It has been tested mostly on one PC (Ryzen 5 3600, Radeon RX 6700 XT) and on the servers of GitHub; reports from Intel, NVIDIA and laptops are especially welcome.

### Added
- The check of the PC tells when a program keeps crashing (10 times and more within 3 days). Such programs often run in the background, and nobody notices.

### Changed
- Reasons for a freeze name programs inside of python, java, dotnet or node by their folder, like the rest of Volt.

### Fixed
- Comparison of two recordings: "stutters per minute" was cut off in some languages, and the share of the data had a point instead of a comma.

### Tested
- The check of the PC with a real log: 215 crashes of one program within 3 days. Five hours in the tray with 0.201: memory between 65 and 71 MB, no growth, no crash.

### По-русски
Первая бета: Volt теперь для всех, а что делать дальше, решат ваши отзывы. Проверяли его в основном на одном ПК, поэтому особенно нужны отчёты с Intel, NVIDIA и ноутбуков.
- **Проверка ПК предупреждает о программе, которая постоянно вылетает** (от 10 раз за 3 дня): часто это происходит в фоне, и никто не замечает.
- **В разборе подвисаний** названа сама программа, а не `python` или `java`.
- «Сравнение» двух записей: подпись больше не обрезается, проценты пишутся с запятой.

## [0.201.0-alpha.1] — 2026-12-26

### Changed
- Reasons for stutters: a program in the background that runs inside of python, java, dotnet or node is named by its folder, too, and two of them no longer count as one. The game itself is still never opened.

### Tested
- With a real process named "javaw", as a program in the background and as the game. On a PC with 270 processes, 17 of them of this kind, a look takes 2.8 to 2.9 ms as before, and the first one of a recording less than 1 ms more.

### По-русски
- **Причины рывков** тоже называют программу, а не `python` или `java`, внутри которых она работает. Две разные программы больше не считаются одной.

## [0.200.0-alpha.1] — 2026-12-26

### Fixed
- **Games that run inside of dotnet or java are told apart.** tModLoader, Minecraft and others were all recorded as "dotnet" or "javaw", and the history compared one game with another. They bear the name of their folder in Steam, Epic, GOG, Xbox or EA now, and Minecraft its own. Older recordings keep the name they have; rules made for "javaw" or "dotnet" still count.
- Programs that hold video memory or memory are named the same way: "ComfyUI (python)" instead of "python". This is shown on the PC only and is in no report.

### Tested
- A real process with the name "javaw" in a folder of a game library, and the paths of tModLoader and Minecraft. No recording of these games themselves was made.

### По-русски
- **Игры, которые работают внутри `dotnet` или `java`, больше не сливаются в одну.** tModLoader, Minecraft и другие записывались как «dotnet» или «javaw», и история сравнивала разные игры между собой. Старые записи сохраняют прежнее имя, правила для «javaw» и «dotnet» продолжают действовать.
- Программы, которые держат видеопамять или память, названы так же: «ComfyUI (python)» вместо «python».

## [0.199.0-alpha.1] — 2026-12-26

### Changed
- Crashes: a program that runs inside of dotnet, python, java or node is named by its folder, "tModLoader (dotnet.exe)" instead of "dotnet.exe". The report for others leaves the folder out, for it may bear a private name.
- Crashes: when a program ended because a library was not found, Volt says so.

### Tested
- Looked at with the real log of a PC: three crashes of a game from Steam that were listed as "dotnet.exe" bear its name, and 130 of a browser say that a library is missing.

### По-русски
- **«Сбои» называют саму программу, а не `dotnet.exe`, `python.exe` или `java.exe`**, в которых она работает: например, «tModLoader (dotnet.exe)». В отчёт для других папка не попадает.
- Если программа вылетела, потому что не нашлась библиотека (DLL), Volt так и скажет.

## [0.198.0-alpha.1] — 2026-12-26

### Changed
- Crashes: when the PC restarted without a trace, Volt now also names programs that read sensors or control fans. Fan Control 290 restarted PCs with DDR5 memory like this, and people looked for the fault in their power supply and cables. Volt itself uses an older library that does not touch the chips in question; a test keeps the faulty one out.

### Tested
- Eight real releases from 0.127 to 0.196 updated to 0.197 and went back, with recordings and settings kept. An update from 0.194 stopped at 14 different moments left a Volt that started at once every time. The programs were ended for this; the power was not really cut.

### По-русски
- **«Сбои»: если ПК перезапустился без следов, Volt напоминает и о программах, которые читают датчики.** Fan Control 290 так перезапускал ПК с памятью DDR5. Сам Volt этой ошибки не содержит.

## [0.197.0-alpha.1] — 2026-12-26

### Fixed
- **The thorough search gives up on remnants of JPEG and GIF pictures soon.** When empty space or text followed the beginning of a picture, Volt read on until some other data came, if need be for gigabytes. It now stops after 8 MB without a sign of a picture.

### Tested
- Beginnings of files of 18 formats with 8 GB of random data, text, zeros or 0xFF behind them. JPEG read more than 5 GB before it was stopped after 20 seconds, and GIF all 8; both take a few megabytes now (GIF 64 before 0xFF). RTF reads 256 MB when text follows; the others give up at once. The files that come back from the five drives of the comparison are the same.

### По-русски
- **Тщательный поиск больше не застревает на остатках фото**: за обрывком JPEG или GIF он мог читать пустое место гигабайтами.

## [0.196.0-alpha.1] — 2026-12-26

### Fixed
- **The thorough search no longer spends most of its time on remnants of PDF documents.** Behind each one whose end had been written over it read up to 512 MB in search of the end, byte by byte: 33 of them took 87 of 97 seconds. The marks are now collected while the drive is read anyway.

### Tested
- 4550 files on virtual drives of 9 GB, quickly formatted, both versions on the same server: 60 seconds with 0.191 and 15 now on NTFS, 86 and 22 on FAT32 with clusters of 32 KB, with the same files back except one on FAT32. Where there are no such remnants, as on exFAT, nothing changes. This comparison with an older version, byte by byte on five drives, is now a part of the permanent checks; it would have caught the mistake of 0.193.

### По-русски
- **Тщательный поиск до четырёх раз быстрее**, если на диске есть остатки PDF: раньше на них уходило почти всё время.

## [0.195.0-alpha.1] — 2026-12-26

### Fixed
- **File recovery on FAT32 finds the files of large folders again.** Since 0.193 the quick search gave up looking for the next part of a deleted folder after some seconds. With many files in folders on a drive with small clusters it found 2940 of 7178 files. It looks as far as before now and reads in large pieces instead. Who has searched with 0.193 or 0.194 and missed files should search again.

### Tested
- A virtual FAT32 drive of 16 GB with clusters of 4 KB, 6000 files deleted with their 20 folders and some deleted before: 7178 files found, as many as with 0.191 (7178) and not 2940 as with 0.194. It took 22 and 22 seconds on the same server where 0.191 took 58. A smaller drive like this is now a part of the permanent checks.

### По-русски
- **Исправлена серьёзная ошибка 0.193 и 0.194: быстрый поиск на FAT32 мог потерять больше половины файлов из больших папок.** Если вы искали этими версиями и чего-то не нашли, повторите поиск.

## [0.194.0-alpha.1] — 2026-12-26

> **Do not use this version for file recovery on FAT32:** its quick search can miss more than half of the files of large folders. Fixed in 0.195.

### Added
- File recovery puts documents of Word and Excel, archives and PNG pictures together from up to four pieces on FAT32, not only two. They carry checksums of their content, so a wrong piece cannot be overlooked.

### Fixed
- A PNG picture counts as intact only when its checksums are right; until now only its structure was looked at.
- File recovery on FAT32 and exFAT: when a folder had been deleted and a new one made in its place, the files of the new one came back under the name of the old one.

### Tested
- 566 documents, archives and pictures on a virtual FAT32 drive filled by Windows, some of them in the gaps of deleted ones, then all deleted; compared byte by byte. Of 48 in two to four pieces 43 come back, 28 before; none of 8 in more pieces does. All 510 in one piece come back as before. The quick search took 11.5 seconds there instead of 4.5.
- Searching 0, 2, 5, 15 and 40 seconds after deleting finds everything on FAT32, exFAT and NTFS.

### По-русски
- **«Восстановление» собирает документы Word и Excel, архивы и PNG из кусков (до четырёх)** на FAT32: 43 из 48 вместо 28.
- Файлы новой папки больше не возвращаются под именем старой, которая была на том же месте.

## [0.193.0-alpha.1] — 2026-12-26

> **Do not use this version for file recovery on FAT32:** its quick search can miss more than half of the files of large folders. Fixed in 0.195.

### Fixed
- **The quick search on FAT32 is more than twice as fast with many files.** For the next part of a large deleted folder Volt looked at up to 65536 places, for every folder anew. It now begins nearby, looks at no place twice and gives up earlier. And because FAT32 forgets half of the place of a deleted file, it read up to 30 possible places for each one; now it looks first behind the file that was written before.

### Tested
- A virtual FAT32 drive of 30 GB with 29118 deleted files in 60 folders, both versions on the same server: 152 to 163 seconds with 0.191, 58 to 70 now, and slightly more files are found intact. With 3000 files there is no clear difference. The films and pictures of the checks come back as before.

### По-русски
- **Быстрый поиск на FAT32 больше чем вдвое быстрее, когда файлов много**: около минуты вместо двух с половиной на 30 000 файлов.

## [0.192.0-alpha.1] — 2026-12-26

### Added
- **File recovery brings back pictures that were written after others had been deleted.** They lie in the gaps, in pieces, and FAT32 forgets the pieces: none of 29 such pictures on a card with 207 came back, 27 do now. Pictures that are whole are recognised by their beginning and end; a newer one has gone around them. A JPEG in up to four pieces is put together backwards from its end and accepted when its data can be followed to the last byte with all blocks, and in one way only. PNG, ZIP, Office documents and PDF are put together from two pieces by their end.

### Tested
- A virtual FAT32 drive filled by Windows with JPEG pictures, every third one deleted, the gaps filled with new ones, then everything deleted or quickly formatted: all 178 pictures in one piece come back as before, and 27 of the 29 in pieces, none before. This is a part of the permanent checks now. In a simulation of a much more broken drive all 294 pictures in two pieces were right, and 5 of 335 answers were wrong (corrected; it said "fewer than 1 %", measured with the version before). No real card was at hand.

### По-русски
- **«Восстановление» возвращает фото, записанные на место удалённых**: на FAT32 27 из 29, раньше ни одного. Так бывает на любой флешке или карте, с которой что-то удаляли и писали снова.

## [0.191.0-alpha.1] — 2026-12-26

### Fixed
- **File recovery knows the files only cameras write**: .LRV and .LRF (small copies of GoPro and DJI), .INSV, .INSP and .360 (360° cameras), .HIF (photos of Canon and Sony), .MPO and .GPR. FAT32 forgets half of the place of a deleted file, and only files of a known type are told apart from what else lies at the possible places: on a card of 32 GB none of nine .LRV films came back. They are listed as films and photos now.
- The first letter of a name that FAT has lost is a capital one again when the rest of the name is: GX010001.mp4 instead of gX010001.mp4.

### Tested
- Films with sound on virtual cards of 32 GB, written in pairs, one of them 3.7 GB in 30 pieces, as MP4 and MOV, deleted or quickly formatted: all 72 play, 69 without a wrong byte. A smaller card like this is now a part of the permanent checks. Files of real cameras were not at hand.

### По-русски
- **«Восстановление» знает файлы, которые пишут только камеры**: .LRV и .LRF (копии GoPro и DJI), .INSV, .INSP и .360, .HIF (фото Canon и Sony), .MPO и .GPR. Раньше на карте 32 ГБ после удаления не возвращалось ни одно видео .LRV.
- Первая буква имени, потерянная FAT, снова заглавная: GX010001.mp4, а не gX010001.mp4.

## [0.190.0-alpha.1] — 2026-12-26

### Fixed
- **The quick search says when it had no time for films in pieces**, how many they are, and that the thorough search takes longer for them. On a slow card they were just shown as damaged.
- Putting films together is a step of its own with a moving bar, and stops at once when the search is stopped. The bar stood still for up to 30 seconds.
- Films in one piece are recognised first, so that the search for the pieces of the others is shorter.

### Tested
- The card with 60 films from the checks: with only 0.3 seconds for it, 40 films are reported as not put together; with the usual time all 60 play, deleted as well as formatted. A slow card behind USB was not at hand.

### По-русски
- **Быстрый поиск говорит, если не успел собрать видео из кусков**, и советует тщательный.
- Сборка видео видна отдельным шагом с полоской и останавливается сразу.

## [0.189.0-alpha.1] — 2026-12-26

### Fixed
- **File recovery brings back the films of a full card.** With three pairs of films nearly all came back, with thirty pairs 12 of 60 did not: Windows puts the later pieces hundreds of megabytes away and sometimes in front of the beginning. Volt now looks in both directions and makes sure that an index belongs to the film.
- Films put together from pieces are no longer called damaged, or found twice, because two of them share a few clusters where the cut is not certain.

### Tested
- A virtual FAT32 card of 4 GB with 60 films written in pairs: 60 play after deleting and 60 after a quick format, 48 and 49 before. With every third pair kept, 37 of 40 deleted ones play. This card is now a part of the permanent checks. No card of a real camera was at hand.

### По-русски
- **«Восстановление» возвращает видео и с заполненной карты**: 60 из 60 вместо 48. Куски теперь ищутся дальше и в обе стороны.
- Собранные видео больше не помечаются повреждёнными зря и не показываются дважды.

## [0.188.0-alpha.1] — 2026-12-26

### Changed
- "Crashes" names the program behind most of the program crashes next to their number. On a real PC it said 507, which looked like a fault of the PC; 346 of them were one browser.
- "Turn off web results in Start search" is no longer recommended, only offered: it is reported to do nothing on Windows 11 26H2.
- The page of the overlay tells that G-Sync and FreeSync may stop working while it is shown. That is reported for the overlay of PresentMon, a window above the game like that of Volt; it was not measured with Volt.

### По-русски
- **«Сбои» называют программу, которая вылетает чаще всех**, а не только общее число вылетов.
- Отключение веб-результатов в «Пуске» больше не рекомендуется, только предлагается.
- Страница оверлея предупреждает, что с ним могут не работать G-Sync и FreeSync.

## [0.187.0-alpha.1] — 2026-12-26

### Fixed
- **The quick search on FAT32 is quick again when films have been written over.** Since 0.186 every such film read gigabytes in search of its index: ten films of 2 GB took 77 seconds instead of one, and on a card behind USB it would have been many minutes. Every place is now read once for all films, for 30 seconds at most, and the thorough search does it on its way.
- Where PresentMon stays silent at first, the frame rate could be missing for up to two minutes more when the first frame came at the very moment Volt gave up waiting. Found by a test that failed on a slow server.

### Tested
- Ten films of 2 GB without an index on a virtual FAT32 drive: 77 seconds with 0.186, 11 now, 1 with 0.185, which could not put films together. The films of the tests for 0.186 come back exactly as they did then: 34 of 36 deleted ones and 47 of 48 after formatting are playable.

### По-русски
- **Быстрый поиск на FAT32 снова быстрый, если видео затёрты.** В 0.186 он мог растянуться на минуты.

## [0.186.0-alpha.1] — 2026-12-26

### Added
- **File recovery puts films together that were written at the same time as another one.** Action and dash cameras write a large and a small film together, so their pieces alternate on the card. FAT32 forgets the pieces when a file is deleted, and Volt took what lay next: none of three such films came back. It now reads the index inside the film (MP4, MOV, LRV with H.264, H.265 or MPEG-4) and looks where its pictures really begin.

### Tested
- 36 films written in pairs to a virtual FAT32 drive with H.264, H.265 and MPEG-4, in blocks of 1 and 4 MB, then deleted: 6 came back playable before, 34 now, 26 of them without a single wrong byte. In the others a picture or two are damaged where two pieces meet. NTFS and exFAT remember the pieces, and all their films came back before as well. - The same after a quick format of FAT32 and exFAT, with and without the old folders, H.264 and H.265: 12 of 48 films came back playable before, 47 now, 40 of them without a wrong byte. No card of a real camera was at hand, and none was formatted by a camera.

### По-русски
- **«Восстановление» собирает видео из кусков**, если камера писала два видео одновременно, как GoPro и регистраторы. Работает после удаления на FAT32 и после быстрого форматирования.

## [0.185.0-alpha.1] — 2026-12-26

### Added
- **"Crashes" recognises blue screens caused by programs that control the brightness of monitors.** Reported for Power Display in PowerToys, Seelen UI and Windhawk: their question to the monitor makes Windows crash with 0x139. Volt took that for damaged memory and sent people to test it; it now names the kind of program. A dump is needed for this.

### Fixed
- "Crashes" no longer names the kernel of Windows as the guilty driver when it has been started under another name. Seen in a real dump: xNtKrnl.exe was blamed.

### Tested
- On 89 real dumps from public reports: one answer changed, from the kernel to a driver on the stack, and no other. A dump of a crash caused by asking a monitor was not among them; its signs come from the reports.

### По-русски
- **«Сбои» узнают синий экран из-за программ, управляющих яркостью монитора** (Power Display в PowerToys, Seelen UI, моды Windhawk), и больше не отправляют проверять память.
- Ядро Windows, запущенное под другим именем, больше не называется виновным драйвером.

## [0.184.0-alpha.1] — 2026-12-26

### Fixed
- **No more false warnings about healthy SSDs of Crucial and Micron.** Their counter 197 goes to 1 and back several times a week. On hard disks the same number means sectors about to be lost, and Volt judged it like that everywhere.
- **The memory test tells how much of the memory it has tested.** It said "passed" and how much was written altogether, but not that, say, only 11 of 24 GB were reached because the rest was in use. Before the start it now tells how much can be tested at this moment, and a test of less than 60 % is no longer called passed.

### Removed
- **"Do not let Store apps run in the background" is no longer offered.** Start search and the Snipping Tool are such apps too; users of other programs report that they stop working, and Settings then loses the switch for single apps. Whoever has turned it on with Volt still finds it there and can undo it.

### Changed
- "Turn off web results in Start search" says that it may have no effect on Windows 11 26H2, and what to do when the search stays empty.

### По-русски
- **«Тест памяти» говорит, какую часть памяти он может проверить и проверил.** Если меньше 60 %, он больше не пишет «Память прошла проверку».
- **Нет ложной тревоги об исправных SSD Crucial и Micron** из-за счётчика 197.
- «Запретить фоновую работу приложений Store» больше не предлагается: это ломает поиск в «Пуске» и «Ножницы».

## [0.183.0-alpha.1] — 2026-12-25

### Fixed
- **Updating the driver of an NVIDIA card should no longer end Volt.** The library for sensors keeps using what the old driver gave it, which is reported to end the whole program. Volt now notices that the driver has gone, leaves the card alone and opens it anew when the driver has been back for five seconds. Its sensors come back without restarting Volt.
- **The charge of a laptop battery no longer stays the same for hours.** Windows sometimes gives a battery a new tag, and the library went on asking with the old one until Volt was started again; every such question also sent a message about the power supply to all programs. Volt now looks every ten seconds and opens the battery anew.

### Tested
- On two servers of GitHub the virtual graphics card was switched off, on and restarted: every start was noticed, a look costs 0.1 ms. Neither a card of NVIDIA nor a laptop was at hand, so the crash itself and the return of the sensors were not seen.

### По-русски
- **Обновление драйвера NVIDIA больше не должно ронять Volt**: он замечает перезапуск драйвера, не трогает карту и потом открывает её заново.
- **Заряд батареи ноутбука больше не должен застывать**, когда Windows меняет её метку.

## [0.182.0-alpha.1] — 2026-12-25

### Fixed
- **Optical drives recognise a new disc while Volt runs.** The library for sensors opened the drive whenever a disc was put in or taken out, and after taking out never closed it again. Volt does not need what it finds there and no longer lets it listen. Up to 0.180 it also opened the drive every ten seconds.

### Tested
- On a server of GitHub with a virtual optical drive: 0.181 opened it when a disc was put in, this version never does. The library alone keeps 200 handles after 200 messages that a disc has been taken out, Volt none. No real optical drive was at hand.

### По-русски
- **DVD- и Blu-ray-привод видит новый диск, пока работает Volt.** Библиотека датчиков открывала привод и не закрывала его, теперь Volt ей этого не даёт.

## [0.181.0-alpha.1] — 2026-12-25

### Fixed
- **Volt no longer makes games on exFAT drives stutter.** Reading the temperature of an SSD every ten seconds also opened every volume, because the library for sensors reads the partitions anew each time. exFAT then writes out what it holds and lets no program in meanwhile. Volt now asks the drive alone.

### Tested
- A program looked at a file on an exFAT drive for a minute while another wrote to it, on two servers of GitHub, three times each in random order. With 0.180 it waited 71 to 91 ms at most and more than 30 ms five to seven times; with this version 5 to 9 ms and never. Without Volt it was 4 to 79 ms and none to two times. No real game was tried.

### По-русски
- **Volt больше не вызывает рывки в играх на дисках с exFAT.** Каждые 10 секунд опрос SSD открывал все тома, и игра застывала на десятые доли секунды.

## [0.180.0-alpha.1] — 2026-12-25

### Fixed
- **Frame rates also where PresentMon stays silent.** For Windows 11 26H2 it is reported that PresentMon starts and never tells of a frame as long as it follows them to the screen. When Volt hears nothing for 15 seconds it now starts PresentMon without that, and goes back when this does not help. The time of the graphics card and the delay to the screen are missing then, and "Sensors" says so.

### Tested
- On two servers of GitHub, where PresentMon is silent in the same way, with a game made for tests: no frame before, about 2900 in 29 seconds now, the first after 17. Their times add up to the time that has passed (0.04 % off), and a stutter of 171 ms is seen. Windows 11 26H2 itself was not at hand.

### По-русски
- **Частота кадров видна и там, где PresentMon молчит.** Так бывает на Windows 11 26H2. Volt сам переключает его в простой режим; времени видеокарты и задержки до экрана тогда нет.

## [0.179.0-alpha.1] — 2026-12-25

### Fixed
- **The time left while saving no longer promises many times too much when little files come first.** Only bytes were counted, but making a file takes time however small it is. Files that could not be saved now count as done too.

### Tested
- 100,000 little files and 24 GB of large ones saved to virtual drives on servers of GitHub. Little files first, exFAT, after a quarter of the time: 161 s were left, 1260 were told before and 232 now. Large files first, NTFS, half way: 62 s were left, 34 were told before and 57 now. It is still a rough guess and more often too short than too long, because Windows takes data into memory first and writes them later.

### По-русски
- **«Осталось около…» при сохранении больше не завышает время в несколько раз**, когда первыми идут тысячи мелких файлов. Прогноз всё ещё приблизительный.

## [0.178.0-alpha.1] — 2026-12-25

### Changed
- File recovery tells how many files fit the search. Nobody could see how many pictures a day had.
- While files are being saved, File recovery tells how long it will still take, as it does for the search. When there is not enough room, it says how much is free.
- Choosing everything among half a million finds holds the window for 31 ms instead of 120 (middle of five runs on each of three servers).

### Fixed
- **An empty preview of HEIC and AVIF photos is explained.** Windows shows them only with extensions from the Microsoft Store. Without them the place stayed empty, as if every photo of an iPhone were damaged.

### Tested
- The page was drawn on a server of GitHub with made-up finds and a real HEIC file, on a Windows without the extensions for it. The time left was drawn with made-up numbers, not measured during a long saving.
- The check of a list with half a million finds measured the first start of a fresh server and failed now and then. It now warms up first; the limit is the same. After that it found the slow choice above.

### По-русски
- **Пустой просмотр фото с iPhone (HEIC) и AVIF объясняется**: Windows нужны для них расширения из Microsoft Store, само фото может быть целым.
- Видно, сколько файлов подошло под поиск, сколько осталось до конца сохранения и сколько места свободно, если его не хватает.

## [0.177.0-alpha.1] — 2026-12-25

### Changed
- **Files found without a name and place are listed with the largest first.** They came in the order of the drive, so photos were lost among thousands of little pictures of web pages and programs, and only the first 3000 are shown.

### По-русски
- **Файлы, найденные без имени и папки, идут от больших к маленьким**: настоящие снимки больше не теряются среди тысяч картинок сайтов и программ.

## [0.176.0-alpha.1] — 2026-12-25

### Added
- **Films found by their content get the day they were taken** as well (MP4, MOV, 3GP, and raw pictures of Canon in CR3), so they can be sorted and searched by day like photos. Some cameras write their local time where the format wants universal time; the day may then be the neighbouring one.

### Tested
- With MP4, MOV and 3GP files written by ffmpeg, the date at the beginning and at the end of the file: right in six of six, and none where none was written. CR3 was not tested.

### По-русски
- **Видео, найденные без имени, тоже получают дату съёмки** (MP4, MOV, 3GP). Некоторые камеры пишут местное время вместо гринвичского, тогда день может оказаться соседним.

## [0.175.0-alpha.1] — 2026-12-25

### Added
- **File recovery finds files by a day or month**: type 2026-07-18 or 2026-07 into the search. Cameras put thousands of pictures named like IMG_2041 into one folder; the list shows the first 3000, and older ones could not be reached by their date at all.
- **Pictures found by their content get the day they were taken**, which cameras and phones write into the picture. After formatting many pictures come back without name and date; they can now be sorted and searched by day, and saved files carry that date.

### Tested
- The day is read from JPEG and TIFF pictures written by Windows, and from made-up data in both byte orders; 20,000 damaged variants do no harm. Pictures of real cameras were not at hand.

### По-русски
- **В «Восстановлении» можно искать по дню или месяцу**: 18.07.2026 или 07.2026.
- **Фотографии, найденные после форматирования без имени, получают дату съёмки** из самого снимка.

## [0.174.0-alpha.1] — 2026-12-25

### Changed
- **File recovery on exFAT is faster on sticks, cards and SSDs that do not tell what they are.** Volt read them as carefully as a hard disk, one place after the other. It now measures a dozen short reads first; only what answers as slowly as a hard disk is treated like one.
- **FAT32 is no longer read at many places at the same time**, which only slowed it down.

### Tested
- 0.173 and this version in random order, five times each, on four servers of GitHub with virtual drives; both find the same files. exFAT that does not tell its kind: 17.4 s and 12.0 s, on another server 37.5 and 13.8. FAT32 that tells it: 15.4 and 12.1. FAT32 that does not: no difference. exFAT that tells it: 13.1 and 13.7, a little slower. No real stick or card was at hand.

### По-русски
- **«Восстановление» на exFAT быстрее, если флешка, карта или SSD не сообщает свой тип**: в проверках 12 секунд вместо 17 и 14 вместо 37.
- FAT32 на дисках, которые называют себя SSD, читается примерно на пятую часть быстрее.

## [0.173.0-alpha.1] — 2026-12-25

### Fixed
- **Startup shows apps from the Microsoft Store by their names**: "Phone Link" instead of "Microsoft.YourPhone".
- The check of the PC no longer asks for administrator rights to show the time of starting when Windows keeps no such measurements at all.

### Tested
- The first reading after a start was compared with later ones on twelve servers of GitHub that had just been started: the check of the PC, drives, drivers, displays and the summary were complete every time, only slower (up to nine seconds).

### По-русски
- **Приложения из Store в автозагрузке названы по-человечески**: «Связь с телефоном» вместо «Microsoft.YourPhone».
- «Проверка ПК» не просит права администратора, если Windows вообще не измеряла время запуска.

## [0.172.0-alpha.1] — 2026-12-25

### Changed
- **"My PC" shows the characteristics sooner.** Volt asked Windows about processor, board, memory, drives, network and the rest one after the other; it now asks at the same time: on two servers of GitHub 0.6 and 0.4 s instead of 0.95 and 0.7.

### Fixed
- **Soon after a start "My PC" no longer leaves out most of the characteristics.** Windows needs longer for its first answers then, and Volt took silence for "nothing there". On six servers that had just been started the old version found 33 or 34 facts instead of 119 to 123 in three cases; the new one found all of them in six of six. The very first reading can take up to nine seconds. The lists of services and tasks are asked for in the same way.
- "Cleaning" no longer shows the same amount twice.

### По-русски
- **Сразу после включения ПК «Характеристики» больше не открываются почти пустыми.** Windows в это время отвечает медленно, а Volt принимал молчание за отсутствие данных.
- Характеристики читаются быстрее, а «Очистка» не показывает одно число дважды.

## [0.171.0-alpha.1] — 2026-12-25

### Added
- **The check of the PC says when no driver for the graphics card is installed.** Windows then uses its "Basic Display Adapter", games run on the processor, and Volt only remarked that the driver was "about 238 months old". This is common after Windows has been installed anew.

### Fixed
- **Drivers of Windows are no longer dated 2006.** Microsoft gives all of them the same date on purpose, so that a driver of the manufacturer is preferred; people took it for their age. "Drivers" now says "part of Windows". Dates of drivers were also one day early in time zones west of Greenwich.

### По-русски
- **«Проверка ПК» прямо говорит, если драйвер видеокарты не установлен.** Так бывает после переустановки Windows: картинка есть, а игры тормозят.
- **Драйверы Windows больше не выглядят драйверами 2006 года**: вместо условной даты написано «часть Windows».

## [0.170.0-alpha.1] — 2026-12-25

### Fixed
- **No more false alarms about warm NVMe drives.** Volt called every drive hot from 60 °C on, and in recordings from 70. NVMe drives tell their own limit: two on servers of GitHub say 69 and 76 °C. The check of the PC now warns 5 °C below that limit and names it, and recordings are judged by it too. For drives that tell nothing everything stays as it was.

### По-русски
- **Нет ложных тревог о тёплых NVMe-дисках**: Volt судит по границе, которую сообщает сам диск, а не по общим 60 °C, и называет её.

## [0.169.0-alpha.1] — 2026-12-25

### Changed
- **Volt in the tray no longer takes key combinations away from other programs.** It held Ctrl+Alt+M and Ctrl+Alt+O all the time, which editors like IntelliJ and PyCharm use for "Extract method" and "Optimise imports". It now takes them only while they are of use: the marker while recording, the overlay while a game runs or the overlay is shown. Finding out why a program hung is now **Ctrl+Alt+Shift+F** instead of Ctrl+Alt+F.

### Fixed
- **Ctrl+Alt+O and Ctrl+Alt+M work when Volt has started into the tray.** After a start with Windows no key worked until the window had been opened once, so the overlay could not be called from a game.
- **A page file that does not fit on the drive is refused.** Windows accepts such a size and then makes no page file or a small one, so programs have less memory than before. Volt now compares with the free room, counting what the present page file gives back, and says when the largest size could not be reached.

### Tested
- On a server of GitHub another program asked for the keys while Volt was in the tray, while a game ran, was recorded and had ended: they were taken only when they should be. 0.168 held none after a start into the tray, and all three once its window had been shown.

### По-русски
- **Ctrl+Alt+O и Ctrl+Alt+M работают, даже если Volt запустился сразу в трей**: раньше сначала нужно было открыть его окно.
- **Volt больше не отбирает эти сочетания у других программ**: занимает их только во время игры или записи. Причину зависания теперь выясняет Ctrl+Alt+Shift+F.
- Файл подкачки, который не поместится на диск, назначить нельзя.

## [0.168.0-alpha.1] — 2026-12-25

### Added
- **Startup programs now include apps from the Microsoft Store**, such as Teams, WhatsApp or Phone Link. They keep their startup in another place, so Volt did not list them, and they went on starting although everything in the list was off.

### Fixed
- **Turning off VBS or memory integrity is no longer called done when Windows does not follow.** Volt looked at the value in the registry only. When the protection still runs after a restart, because the firmware locks it, the setting is now shown as not done, as its text has always promised. Tested with a pretended refusal; a PC with such a lock was not at hand.

### Tested
- An app with a startup task was installed on a server of GitHub and switched by Volt: turned off it did not start in three of three tries, turned on it started in three of three. An app that has just been installed appears in the list after the next sign-in.

### По-русски
- **В автозагрузке видны и приложения из Microsoft Store**: Teams, WhatsApp, «Связь с телефоном» и другие. Раньше Volt их не показывал, и они запускались, даже если всё в списке выключено.
- Если Windows не отключила VBS или целостность памяти и после перезагрузки, Volt больше не пишет «выполнено».

## [0.167.0-alpha.1] — 2026-12-25

### Fixed
- **"Turn off background recording" no longer forbids recordings started by hand.** Windows has two switches, one for the capture of the last minutes and one for recording at all, and Volt used the second. It now uses the first, and says nothing when it is off already, as it is unless somebody has turned it on. Whoever has applied the old setting can undo it.
- Game Mode is on in Windows unless it has been turned off. "Windows settings" advised to turn it on although the check of the PC rightly called it on.

### Changed
- The power plan "High performance" is no longer recommended. It surely raises power and temperature at idle; that games gain from it has not been measured.

### По-русски
- **«Отключить фоновую запись Game Bar» больше не запрещает запись вручную** (Win+Alt+R). Кто применил старый вариант, может его отменить.
- Volt не советует включать игровой режим, если он и так включён, и больше не рекомендует план «Высокая производительность»: польза для игр не измерена.

## [0.166.0-alpha.1] — 2026-12-25

### Fixed
- **"Turn off tips, suggestions and recommendations" now does what it says.** It promised to stop suggestions in the Settings app but did not set the values for them. It also stops "Let's finish setting up your device" after sign-in, suggested apps that install themselves, and notifications called "Suggested". Whoever has applied it is offered it once more; undoing takes everything back. Applying and undoing is tested; that nothing is suggested any more can only be seen over weeks and has not been observed.

### По-русски
- **«Отключить советы, предложения и рекомендации» делает всё, что обещает**: теперь и в «Параметрах», а ещё убирает экран «Завершим настройку устройства» и приложения, которые ставятся сами. Кто уже применил настройку, увидит её в списке ещё раз.

## [0.165.0-alpha.1] — 2026-12-25

### Fixed
- **"Remove the startup delay for programs" works on Windows 11 24H2.** There it did nothing: Windows no longer waits a fixed time but until the PC has calmed down, and that ends only with a second value. Whoever has applied it is offered it once more; undoing takes back both. Measured on servers of GitHub from the start of the Explorer to the first program: build 20348 11.0 s and 1.0 s with the setting; build 26100 1.9 s without it and with the old one, 1.2 s with the new one. On a PC that is busy after sign-in the difference should be larger; that has not been measured.

### По-русски
- **«Убрать задержку запуска программ» теперь работает и в Windows 11 24H2**: раньше там она не давала ничего. Кто уже применил её, увидит её в списке ещё раз.

## [0.164.0-alpha.1] — 2026-12-25

### Removed
- **Eight services are no longer offered in "Windows settings"**, seven of them recommended until now: WAP push, maps, link tracking, remote registry, retail demo, sharing of Windows Media Player, fax and Xbox game saves. They do not run unless something needs them, or take one megabyte; turning them off speeds up nothing and can only break something. Whoever has turned one off with Volt still finds it there and can undo it.

### Changed
- Two settings say what they bring along: limiting diagnostic data makes Windows Settings speak of "your organisation", and stopping Store apps in the background may keep the Snipping Tool from opening.

### По-русски
- **«Настройка Windows» больше не предлагает отключить восемь служб**, от которых ПК не станет быстрее: они и так не запущены или занимают один мегабайт. Уже отключённое через Volt можно вернуть, как раньше.
- Две настройки честно предупреждают о последствиях: надпись «управляется организацией» и «Ножницы».

## [0.163.0-alpha.1] — 2026-12-25

### Changed
- **"Long untouched" on the map no longer lists Windows and parts of installed programs.** On the development PC it began with the file table and folders of Photoshop and Docker; whoever deletes those by hand breaks the program. Whole games of Steam stay in the list. Parts of programs in AppData cannot be told from leftovers; the line below the list says so.

### По-русски
- **«Давно не открывались» больше не предлагает Windows и части программ** из Program Files: удалить их вручную значит сломать программу. Давно не запущенные игры Steam остаются в списке.

## [0.162.0-alpha.1] — 2026-12-25

### Added
- **The map of folders says where the missing gigabytes are.** Windows keeps room for its updates that counts as used although no file lies there. On the development PC it is 5.3 GB, exactly what the sum of all files fell short of what Windows calls used; on drives without such a reserve both agree. The file `$MFT` is explained too: it is the list of all files.

### Fixed
- **Dates from the future are not believed on the map.** One file saved with a wrong clock gave the year 2030 to every folder above it, and could hide that nobody had opened them for years.

### По-русски
- **«Карта папок» объясняет, куда делись гигабайты**: Windows держит место для своих обновлений, оно считается занятым, хотя файлов там нет.
- **Даты из будущего больше не портят даты папок**, и забытые папки не прячутся.

## [0.161.0-alpha.1] — 2026-12-25

### Fixed
- **Cleaning finds its files faster.** Since 0.156 every folder was read twice. On the development PC, with 200,000 files in Temp, listing them takes 6.5 s instead of 13.2.

### Tested
- What cleaning promises was compared with what the files really occupy on the development PC, without deleting anything: 13,500 MB promised for Temp, 36 MB of it in use at that moment, no hard links.

### По-русски
- **«Очистка» снова быстро находит файлы**: с версии 0.156 каждая папка читалась дважды. На ПК с 200 тысячами временных файлов — 6,5 секунды вместо 13.

## [0.160.0-alpha.1] — 2026-12-25

### Changed
- **Fewer clicks to the finds in File recovery.** Folders that hold nothing but one other folder are shown as one line, like `Users\anna\Pictures`, and opened with one click.
- In the order "Newest" the list shows when a file was last changed, which is what it is sorted by. It showed the time of deletion, and looked unsorted. The top of the folders is called "Whole drive" instead of `\`.

### По-русски
- **До найденных файлов меньше щелчков**: вложенные друг в друга папки, где больше ничего нет, показаны одной строкой, например `Users\anna\Pictures`.
- В порядке «Новые» видна дата изменения, по которой список и отсортирован.

## [0.159.0-alpha.1] — 2026-12-25

### Fixed
- **"Videos" in File recovery are videos.** Texts in TypeScript end in `.ts` like films of dash cameras and television recordings, and on the PC of a programmer they filled the list by the hundred thousand. They now count as "Other"; films are told by their size. Ready-made packages of Python, Gradle, Maven and others are left out like those of Node.js.

### Changed
- When a type is chosen in File recovery, the largest folders come first: real photos take much room, the thousand little pictures of web pages hardly any. SVG drawings count as "Other".

### Tested
- On the development PC: 24 videos instead of 268,851, 226,000 finds instead of 469,000, and 195 MB of memory after the search instead of 275. What left the list was mostly overwritten for good.

### По-русски
- **В «Видео» теперь видео**, а не тексты программ TypeScript с тем же расширением `.ts`. Список короче, памяти нужно меньше.
- **Если выбран тип, сверху самые большие папки**: настоящие фотографии не теряются среди картинок сайтов.

## [0.158.0-alpha.1] — 2026-12-25

### Changed
- **File recovery gives memory back after the search.** On the development PC (470,000 finds) the program took 857 MB when the search had ended, although the finds need 226. Now it is 275 MB, and 703 instead of 856 at the peak.
- **The search on NTFS is faster on SSDs with a large file table.** Volt read a portion, worked on it and only then asked for the next, so drive and processor waited for each other. The next portions are now read meanwhile. On the development PC, whose table is 5.4 GB large, the search takes 17.3 s instead of 21.

### Tested
- Volt 0.148 stayed in the tray of a server of GitHub for five and a half hours: 57 MB after half an hour, 62 after one hour, 58 at the end, and 26 s of processor time in all. An earlier check was said to run at four times the usual pace; that was wrong, Volt never polls more often than once a second. The server has no sensors of a processor or graphics card.

### По-русски
- **«Восстановление» после поиска возвращает память**: на диске с 470 тысячами находок остаётся 275 МБ вместо 857.
- **Поиск на NTFS быстрее**, если таблица файлов большая: 17 секунд вместо 21.

## [0.157.0-alpha.1] — 2026-12-25

### Added
- **File recovery looks into the bins of all accounts on the drive.** On a drive from an old PC, or after Windows has been installed anew, deleted files lie complete in the bin of an account that no longer exists. The Explorer does not show them, and until now Volt did not either. Needs administrator rights.

### Fixed
- **File recovery shows the whole recycle bin of a failing drive.** For every deleted file Windows keeps a note with its name. When one of these notes could not be read, Volt left out everything after it. Each file now stands for itself.
- **Files in the bin whose note is lost are listed too.** The Explorer does not show them although they are complete. They appear with the name they have in the bin and the right type.

### Tested
- With bins made for the tests in the way Windows keeps them. On the development PC three bins of accounts that do not exist there were found, all empty, and two deleted things without their note.

### По-русски
- **«Восстановление» находит удалённое в корзинах всех учётных записей**, даже тех, которых уже нет: на диске от старого ПК или после переустановки Windows.
- **Показываются и файлы, у которых потерялась записка с именем**: Проводник их не видит. Одна нечитаемая записка больше не скрывает остальную корзину.

## [0.156.0-alpha.1] — 2026-12-25

### Fixed
- **Cleaning no longer fails when a program keeps a folder in Temp to itself.** One such folder ended the whole analysis with an error. It is now left alone together with what belongs to it, and the rest is cleaned.
- **Compacting the disk of Docker or WSL can be cancelled.** The button was there, but Volt ignored it until everything was finished. It is still not immediate, because Windows first ends the stage it is in: in the test 9.5 s of 11.7. The disk stays intact. Windows does not tell how far it is, and the page now says both.

### Tested
- On servers of GitHub a virtual disk is compacted, cancelled at three moments, and Volt is killed at six (`tools/dev/compact-test.ps1`): every file on it is right each time, and compacting again works. It has a Windows file system; a disk of Linux was not at hand.

### По-русски
- **«Очистка» больше не падает**, если какая-то программа держит папку в Temp: такая папка остаётся целой, остальное чистится.
- **Сжатие диска Docker и WSL можно отменить**, хотя и не мгновенно. Диск при этом остаётся целым.

## [0.155.0-alpha.1] — 2026-12-25

### Fixed
- **Moving a folder back no longer deletes a complete copy when the other drive disappears.** Volt first copies the folder back and checks it, then looks whether anything has changed on the other drive. When that drive did not answer any more, Volt took this for a change and deleted the new copy. The files were still on the other drive, but if it had died for good, they would have been lost. A complete copy now stays, whichever drive disappears.
- Before the original is deleted after a move, Volt reads from the new drive once more. If it does not answer, everything goes back to where it was.
- When a drive disappears on the way, the message says so, names the drive, and says where the files are.

### Tested
- On servers of GitHub a real volume is pulled out at seven moments of a move and of the way back (`tools/dev/move-pull.ps1`, now with every change of recovery and moving). 0.154 deleted the complete copy in two of them; this version keeps all files in all seven.

### По-русски
- **При возврате перенесённой папки готовая копия больше не удаляется, если другой диск пропал.** Если бы тот диск умер насовсем, файлы были бы потеряны.
- Перед удалением оригинала Volt ещё раз читает файлы с нового диска.

## [0.154.0-alpha.1] — 2026-12-25

### Fixed
- **Files being saved while the searched drive disappears are no longer written full of zeros.** For a moment after a drive has gone, Windows still says that it is there. Volt saved up to five files with zeros in them, called them damaged and took them off the list, so that saving again did not bring them back. After every file with holes Volt now makes sure that the drive is really there. If it is not, the file is not kept and stays on the list.

### Tested
- With 3000 deleted files on a real volume that is pulled out while they are being saved (`tools/dev/save-pull-test.ps1`, on servers of GitHub, now with every change of recovery): 0.153 left wrong files in 12 of 15 cases, this version in none of 15.

### По-русски
- **Если диск отключился во время сохранения найденных файлов, они больше не портятся**: недочитанный файл не записывается и остаётся в списке, его можно сохранить снова.

## [0.153.0-alpha.1] — 2026-12-25

### Fixed
- **Copying a failing drive no longer loses sound places when the drive disappears.** For some seconds after a drive has gone, Windows still says that it is there while every read fails. Volt could note these places as dead and never look at them again, even when the drive came back healthy. In one check 47 MB and 12 of 150 files were lost that way. Volt now reads a place that was fine a moment ago: when that fails as well, the whole drive is gone, and what failed meanwhile is read again the next time. Real damage is still not tried twice.
- **A stick locked with BitLocker is called locked.** From outside it looks like FAT32, and Volt took it for a broken drive that has to be read for hours.
- **A lost partition that was encrypted with BitLocker is recognised.** Volt called it "room without a partition" and offered to read it for hours, although nothing can be found in it while it is locked. It now says so, and what can help.

### Changed
- For a failing drive that is encrypted but unlocked, Volt advises to make the copy before the next restart: it is then readable without a key.

### Tested
- The drive is pulled out during the copy, 36 times on servers of GitHub (NTFS, FAT32, exFAT): all files are right each time. Encrypted drives are covered by tests with made-up headers only.

### По-русски
- **Копирование неисправного диска больше не теряет целые места**, если диск отключился посреди работы.
- Заблокированная флешка с BitLocker и пропавший зашифрованный раздел распознаются. Раньше Volt предлагал часами читать их впустую.

## [0.152.0-alpha.1] — 2026-12-25

### Added
- **Before any advice to change something in the BIOS, Volt now tells you to find your BitLocker recovery key** when the Windows drive is encrypted. Windows may ask for it at the next start, and whoever does not have it loses access to everything on the drive. Many PCs are encrypted without their owners knowing. The note stands in the plan on "Crashes", at the memory test and in the check of the PC.
- **"Drive speed" says why a drive is not faster.** When an NVMe drive could do PCIe 4.0 ×4 and runs at 3.0 or at two lanes, Volt names both. When a drive is slower than usual and encrypted with BitLocker, it says that this costs speed.

### Fixed
- Cleaning removes only folders it has emptied itself. A folder that was empty before takes no room, and a program may count on finding it. "Low" in the temporary folder always stays.

### Tested
- On the development PC: two encrypted drives and one without encryption are told apart, and the slower link of its NVMe drive is read. How much encryption costs has not been measured.

### По-русски
- **Перед советом менять что-то в BIOS Volt просит найти ключ восстановления BitLocker**, если диск с Windows зашифрован. Без ключа можно потерять доступ ко всем данным.
- «Скорость дисков» объясняет причину: диск подключён медленнее, чем умеет, или зашифрован.
- «Очистка» убирает только те папки, которые опустошила сама.

## [0.151.0-alpha.1] — 2026-12-25

### Changed
- **The PC report says first what matters.** For forums and support: the PC in one line, whom Volt suspects behind the crashes and why, and the problems it has found. Until now dozens of lines about caches and sockets came first, and the suspects were missing. The full configuration is folded away at the end.

### Fixed
- **Names of people and PCs are cut out of the report.** It promised to hold none, but took the names of devices as they are: a printer on the network carries the name of another PC, headphones that of their owner. Your account, your PC, personal and network folders are now replaced by "•••", printers are left out, and recordings are listed by program instead of by the name you gave them. The names of other people cannot be recognised, so have a look before you send it. The same goes for "My PC" when it is saved or copied.
- The report no longer says that there were no blue screens "in the last year" when the log of Windows only reaches back some days.

### Tested
- With a report made on the development PC: no serial numbers of its parts, no personal folder, no network path in it. The rules are covered by tests.

### По-русски
- **В отчёте о ПК сначала главное**: какой ПК, кого Volt подозревает в сбоях и почему, какие проблемы нашёл.
- **Ваше имя, имя ПК, личные и сетевые папки вырезаются из отчёта.** Чужие имена Volt не узнает, поэтому просмотрите отчёт перед отправкой.

## [0.150.0-alpha.1] — 2026-12-25

### Changed
- **Old recordings take a fifth of the room.** After the frames, the readings of the sensors are now packed as well in recordings older than 30 days: an hour at 144 fps takes 6 MB, with 0.149 it was 13 and before that 30. Again without loss, in the background, and the single readings go only after the packed ones have been read back and are the same.
- After a return to an older version, packed recordings stay in the database, but that version shows them without frames and readings until the next update.

### Tested
- With an hour of made-up data at 60, 144 and 240 fps on a server of GitHub. Values, averages and records are compared for equality; missing readings, an end in the middle, and a recording deleted by an older version are covered by tests.

### По-русски
- **Старые записи занимают в 5 раз меньше места**: теперь без потерь сжимаются и показания датчиков. Ничего не удаляется.

## [0.149.0-alpha.1] — 2026-12-25

### Changed
- **Old recordings take less than half the room.** Volt records games by itself and keeps recordings for ever unless told otherwise; at 144 fps and three hours a day that is about 2.7 GB a month. The frames of recordings older than 30 days are now packed, without loss: an hour at 144 fps takes 13 instead of 30 MB. The single frames are removed only after the packed ones have been read back and are the same. It happens in the background, not during a recording, and nothing is deleted. Long recordings also open faster.
- After a return to a version before this one, packed recordings stay in the database, but that version shows them without frames until the next update.

### Tested
- With an hour of made-up frames at 60, 144 and 240 fps on a server of GitHub: every frame is the same afterwards (`tools/dev/database-size.ps1`). An end in the middle, a cancelled run, and a recording deleted by an older version are covered by tests.

### По-русски
- **Старые записи занимают вдвое меньше места**: кадры записей старше 30 дней сжимаются без потерь, ничего не удаляется.
- Если вернуться на версию старше этой, сжатые записи сохранятся, но показывать их кадры она не сможет.

## [0.148.0-alpha.1] — 2026-12-25

### Fixed
- **Sensors that stay silent after sleep come back by themselves.** With programs on the same sensor library, temperatures and clocks of the processor often disappear after sleep, or all fans show 0, until the program is started again. Volt now remembers what worked before the sleep. If something of it is silent for 15 seconds, the processor and the board are opened anew, three times at most. Drives and graphics cards are left alone.

### Tested
- On the development PC the processor and the board were opened anew three times in a row: all 50 of their sensors came back each time, within about 0.1 s, and the memory did not grow (`volt-cli reopen`). When to do it is covered by tests. **The failure after a real sleep has not been seen here.**

### По-русски
- **Датчики, замолчавшие после сна ПК, возвращаются сами**, без перезапуска Volt. Настоящего такого сбоя под рукой не было.

## [0.147.0-alpha.1] — 2026-12-25

### Changed
- **Notifications come only when they say something new.** Heat has to last ten seconds; one reading above the limit was enough before, and processors jump over it for a moment all the time. Heat that simply stays is mentioned again after two hours instead of every ten minutes, a drive with a problem once a day, and corrected hardware errors every six hours instead of up to once a minute.
- **On battery the second graphics card of a laptop can sleep.** Asking it for its temperature every second keeps it awake; users of other monitoring programs measured 10 to 20 W for that. Volt now leaves it alone while it sleeps, and gives it breaks of half a minute while it has nothing to do. Its values are then missing. When a game wakes the card, or a load test runs, it is asked every second as before. On mains power, and with one graphics card, nothing changes.

### Tested
- The rules for both are covered by tests. The power state of the card was read on the development PC. **A laptop with two graphics cards was not at hand**, so the saving itself has not been measured. If you have one, please tell whether it helps.
- In the tray Volt 0.146 took 0.15 % of the processor and 59 MB on the development PC and wrote nothing to the drive (3.5 minutes, all sensors, without recording).

### По-русски
- **Уведомления не надоедают**: перегрев должен держаться 10 секунд, а об одном и том же Volt не напоминает каждые 10 минут.
- **На ноутбуке от батареи вторая видеокарта может спать**: Volt больше не будит её опросом датчиков. На живом ноутбуке это пока не проверено.

## [0.146.0-alpha.1] — 2026-12-25

### Fixed
- **Load tests end when the temperature can no longer be read.** The temperature limit protects nothing when the sensor falls silent during the test, and until now the load simply went on. After ten seconds without a temperature that was known before, Volt stops and says why. This applies to the processor, the graphics card and automatic tuning. Without any sensor from the beginning everything stays as it was: Volt warns and runs.
- **Old values no longer pass for present ones when reading the sensors hangs.** Volt compared the age of a value with the last reading and not with the clock, so the last temperature would have stayed "fresh" for ever, on every page and for the temperature limit. After five seconds without any reading, values now count as outdated.

### Tested
- With sensors that fall silent on purpose: the processor load really ends. For the graphics card the same rule is used, but such a run was not made. A sensor that really hangs was not at hand.

### По-русски
- **Проверки под нагрузкой останавливаются, если температура перестала читаться**: без датчика лимит перегрева не защищает.
- Если опрос датчиков завис, Volt больше не выдаёт старые значения за текущие.

## [0.145.0-alpha.1] — 2026-12-25

### Fixed
- **The memory test gives memory back when other programs need it.** The tested memory is locked, so Windows cannot move it out of the way, and whatever was opened during the test had to share the little that was left. The test now returns memory in pieces of 64 MB, goes on with the rest, and says in the result how much was not tested to the end.
- Before it begins, the test leaves room not only in the memory but also in what Windows can promise to programs. With a small page file or none it could take all of that, and other programs would have crashed.

### Tested
- On a server of GitHub with 16 GB, a program asked for 4 GB during the test: it got them after 1.3 s, with 0.144 after 7.7 s in the same run and 29.5 s in another, and after 0.4 s without any test (`tools/dev/memory-give.ps1`). The case without a page file is covered by a test of the calculation only.

### По-русски
- **«Тест памяти» возвращает память, если она понадобилась другим программам**, и честно пишет, сколько осталось не проверено.
- Если файл подкачки мал или отключён, тест больше не забирает всё, что Windows может выделить программам.

## [0.144.0-alpha.1] — 2026-12-25

### Fixed
- **The check of graphics memory no longer takes the memory of the PC away on integrated graphics.** Such graphics use ordinary memory, and the driver promises about half of it no matter how much is free. Volt took 70 % of that promise. It now leaves at least 1.5 GB or a tenth of the memory to the programs. Cards with their own memory are tested as before.
- **"Crashes" says since when program crashes are known.** It said "in 30 days", but the log of Windows holds only 20 MB, on the development PC just two days.

### Tested
- The limit is covered by tests, and the promise was measured with the software adapter of Windows on a server of GitHub: 7.3 of 16 GB. A PC with integrated graphics was not at hand.

### По-русски
- **Проверка видеопамяти на встроенной графике больше не отбирает память у остальных программ.**
- «Сбои» честно пишут, с какого дня известны вылеты программ, а не всегда «за 30 дней».

## [0.143.0-alpha.1] — 2026-12-25

### Fixed
- **A PC that could not wake from hibernation is no longer called a sudden stop.** Windows notes in its log when it cannot go on from the saved state and starts anew. Volt did not read that and spoke of a PC that had gone dark, with a drivers-or-socket advice that did not fit. Such cases stand apart now and do not count as sudden stops or as a series.
- **Blue screens from power failures (0x9F) name the driver that holds the device.** Volt had looked at the thread that noticed the failure, which has nothing to do with it, and could accuse a bystander. When the dump does not hold the request, nobody is accused.

### Tested
- The hibernation cases were found in the log of the development PC: 7 of its sudden stops were of this kind. The driver of a power failure was compared with the debugger of Microsoft on 6 dumps from one project: it names the same driver in 2 of them; in 3 it points to the network part of Windows, and in 1 neither Volt nor anybody else accuses a driver from outside.

### По-русски
- **«Не проснулся из гибернации» больше не считается внезапным выключением**: раньше Volt зря подозревал розетку и драйверы.
- В синих экранах из-за питания (0x9F) Volt называет драйвер, который держит устройство, а не случайного соседа.

## [0.142.0-alpha.1] — 2026-12-25

### Fixed
- **"Crashes" could blame Windows itself for a blue screen.** Many dumps hold the whole path of every driver instead of its name. Volt then did not recognise the parts of Windows and named `ntoskrnl.exe` as the culprit, although it promises never to do that, and passed over the driver that was really involved. It now takes the name from the path.

### Tested
- For the first time against the debugger of Microsoft, with 60 real dumps from public issues about drivers, on the servers of GitHub (`tools/dev/dumps.py`). Before: the same driver 20 times, a different one 16 times. Now: the same one 27 times, a different one twice; in 12 cases only Volt names a driver, in 10 only the debugger, mostly for double faults and power failures, where Volt rather says nothing. Nothing of the dumps is kept.

### По-русски
- **«Сбои» больше не обвиняют саму Windows в синем экране.** Для части дампов Volt называл виновником ядро `ntoskrnl.exe`, а настоящий драйвер пропускал.

## [0.141.0-alpha.1] — 2026-12-25

### Fixed
- **Copying a failing drive to a FAT32 drive no longer ends in a loop.** FAT32 takes no file above 4 GB and calls that "disk full", so Volt asked to make room, which could never help. It now says what is wrong and leaves nothing behind.
- The share of the copy counts only what was really read. A drive that disappears is leapt over in great strides at first, and Volt could say 93 % when it had read about 6 %.
- A drive that comes back is recognised by the part of its header that never changes. Whatever Windows writes to it meanwhile cannot make hours of copying begin anew.

### Tested
- On virtual disks on the servers of GitHub, now with every change of recovery: the drive is pulled out during the copy (NTFS, FAT32, exFAT), and the target runs full (NTFS, exFAT). The copy goes on where it was, and all 150 files in it are right. A drive that really fails was not at hand.

### По-русски
- **Копирование неисправного диска на FAT32 больше не заводит в тупик**: Volt объясняет, что такой диск не принимает файлы больше 4 ГБ.
- Процент копирования честный: считается только то, что действительно прочитано.

## [0.140.0-alpha.1] — 2026-12-25

### Fixed
- **The search in a copy of a failing drive shows all files.** Until now it listed only the deleted ones, as on a drive that works. But there is no other way to the ordinary files in such a copy, and when a drive is dying they matter most.
- A lost partition on a failing disk comes with the same warning as any other drive there, and a copy can be made of it first. Partitions often get lost because the disk is dying.

### Tested
- On the servers of GitHub: a deleted partition was copied into a file, and all 267 files came back from the copy in their places. The page with a lost partition was looked at. A disk that really fails was not at hand; the places that cannot be read are covered by a test.

### По-русски
- **Поиск в копии неисправного диска показывает все файлы**, а не только удалённые.
- Пропавший раздел на умирающем диске можно сначала скопировать, и Volt предупреждает о состоянии диска.

## [0.139.0-alpha.1] — 2026-12-25

### Added
- **File recovery finds lost partitions.** When a partition was deleted, or the table of partitions got lost, its files are usually all there, but Windows shows no letter for it. Volt lists it among the drives and shows all of its files with names and folders. Needs administrator rights. Volt only reads and does not put the partition itself back.

### Changed
- The map of folders on "Disk space" reads NTFS drives in about a quarter less time (a million files: 4.0 s instead of 5.4 s).
- The window no longer stands still for half a second when File recovery has found hundreds of thousands of files.

### Tested
- On real partitions on virtual disks on the servers of GitHub: NTFS, exFAT and FAT32, deleted or with the whole table gone, two on one disk, and with their first sectors overwritten. In all nine cases every file came back in its place. Not covered: disks below 4 GB emptied with "clean", where the header of the partition goes as well; there only the search by content helps. A real disk was not at hand, and an entry in the list of drives has not been looked at on the screen.

### По-русски
- **Восстановление находит пропавшие разделы.** Если раздел удалили или слетела таблица разделов, Volt покажет его в списке дисков со всеми файлами, именами и папками. Нужны права администратора.
- «Карта папок» открывается примерно на четверть быстрее.

## [0.138.0-alpha.1] — 2026-12-25

### Changed
- **File recovery on FAT32 with very many deleted files is about ten times as fast.** FAT32 forgets half of the place of a deleted file, which leaves dozens of candidates. For text and unknown types Volt read all of them, although it nearly always takes the nearest. It now begins there and stops when the choice is certain.
- **On exFAT sticks and SSDs the search is about three times as fast.** Volt opened the drive sixteen times to read in parallel, and Windows empties its caches each time, which took a second each. One opening does the same now.
- While the file table is read, the page says so. Until now it said "recycle bin" for that time, which can be most of the search.

### Tested
- On a FAT32 drive with 66,800 deleted files: 20 to 25 s instead of 178 to 202 s in three runs. The nearest place is not always the right one: 10 to 18 files more than before got other content, about 0.02 %. On an exFAT drive with 100,000 deleted files: 13 s instead of 39 s. The other checks of recovery give the same files as before. New: `tools/dev/recovery-load.ps1`, up to a million files on NTFS, exFAT and FAT32, on the servers of GitHub.

### По-русски
- **Поиск удалённых файлов быстрее:** на FAT32 с десятками тысяч файлов примерно в 8–10 раз, на exFAT примерно в 3 раза.
- Во время чтения таблицы файлов Volt так и пишет, а не показывает «Корзина».

## [0.137.0-alpha.1] — 2026-12-24

### Fixed
- **"Disk space" no longer offers a move that is refused afterwards.** Folders of models with links inside, as Hugging Face makes them, cannot be moved safely. Volt now says so at once, and how to keep new models on another drive.
- The command for the cache of uv removed only what was not used. It now clears the cache, as the text promises. For pnpm, which has no such command, the page says that less may be freed than shown.
- Disks of WSL and Docker count with the room they take and not with their length, which can be larger.

### Tested
- All seven commands that clear caches are now run for real on the servers of GitHub, and a real folder of Hugging Face is recognised there. A real disk of WSL was not at hand.

### По-русски
- **Volt не предлагает перенести папку, если перенос всё равно откажется**, например модели Hugging Face, и подсказывает, что делать.
- Команда очистки кеша uv теперь действительно очищает его.

## [0.136.0-alpha.1] — 2026-12-24

### Fixed
- **"Disk space" without administrator rights: files with holes were shown as empty.** Such are images of virtual machines and downloads that are not finished. They now count with what they really take. With administrator rights Volt reads the file table and was right before.

### Tested
- The sizes are now compared with what Windows says is gone, on a virtual drive full of awkward files, on the servers of GitHub: files with holes, reserved room, NTFS compression, several names for one file, thousands of pieces, hidden streams, links, paths of more than 1000 characters, 20,000 small files. The file table agrees in all of them. Without administrator rights hidden streams are not seen; Explorer does not see them either. The other kind of compression Windows has (CompactOS) could not be tried there.

### По-русски
- **«Место на диске» без прав администратора** верно показывает образы виртуальных машин и недокачанные файлы. Раньше они могли выглядеть пустыми.

## [0.135.0-alpha.1] — 2026-12-24

### Changed
- **Cleanup: an open browser no longer keeps the others from being cleaned.** Edge often runs in the background without anybody using it, and then the cache of Chrome, Brave, Opera, Vivaldi and Yandex could not be cleaned either. Now only the cache of the open one stays, and Volt says which one that is. Firefox has moved into the same line.

### Fixed
- Undoing a Windows setting left two small traces: a service that is started by hand lost its mark "delayed" (without effect there), and the setting for windowed games left an empty registry key.

### Tested
- Every Windows setting is now applied and undone for real on the servers of GitHub when that part of Volt changes, one by one and all together, and Windows is compared with what it was by its own tools. 27 of 34 could be tried there; not hibernation, fast startup, hardware-accelerated GPU scheduling, memory integrity and three services the server does not have.

### По-русски
- **Очистка: открытый браузер больше не мешает чистить остальные.** Остаётся только его кеш, и Volt пишет чей.
- Отмена настроек Windows возвращает всё ровно как было, без мелких следов.

## [0.134.0-alpha.1] — 2026-12-24

### Fixed
- **Moving a folder to another drive could lose a file that a program saved in the last moment**, between the final comparison and the removal of the original. That is a fraction of a second, but up to a minute when something keeps the folder busy. Volt now compares once more when no program can reach the original, and gives up the move when something is new. The same holds for the way back.
- The copy is verified by reading it from the new drive itself. Before, Windows could answer from its memory, which still held what had just been written.

### Tested
- Between two real drives on the servers of GitHub: 40 moves there and back, 36 of them killed at a random moment, no file missing or wrong. Verifying costs about 0.4 s more for 1500 small files.

### По-русски
- **Перенос папки на другой диск больше не потеряет файл**, который программа сохранила в последний момент перед удалением оригинала.
- Копия проверяется чтением с самого диска, а не из памяти Windows.

## [0.133.0-alpha.1] — 2026-12-24

### Fixed
- **File recovery refused to save to a perfectly good drive in two cases**, since 0.128: when the searched drive was attached as a folder of the other one, and when one drive was a clone of the other. The searched drive itself is still refused, also behind a share.

### Tested
- File recovery is now checked with every change on the servers of GitHub: on NTFS, FAT32 and exFAT drives made by Windows itself, deleted, formatted and without their header, and on 15 images of damaged flash drives. Less than what came back in 0.132 fails the check. That is how this mistake was found. The clone is covered by a test of the comparison only.

### По-русски
- **Восстановление больше не отказывается сохранять на исправный диск**, если диски клонированы или один подключён как папка на другом. Ошибка появилась в 0.128.

## [0.132.0-alpha.1] — 2026-12-24

### Fixed
- **"Internet lags" recognises a dead line and a dead name server.** Windows says "host not found" also when nobody could be asked, and Volt took that for a quick answer: without internet it could say that the cause is unknown, and with a broken name server that all is well. Volt now asks in a way that tells the two apart.

### Tested
- With a working and a dead name server on the servers of GitHub. A real line that is cut was not tried.

### По-русски
- **«Лагает интернет» узнаёт пропавший интернет и неработающий DNS.** Раньше Volt мог ответить, что причина неизвестна или что всё в порядке.

## [0.131.0-alpha.1] — 2026-12-24

### Fixed
- "Drivers" no longer sends owners of an unknown graphics card to the page of AMD. Without a known maker there is no button.
- A device Windows has no name for is called "Unknown device" in the list of drivers too. Its code is in the hint and can be searched for.
- "History by game" no longer advises to turn on automatic recording when it is on already.

### Tested
- All pages were drawn on the servers of GitHub and these two looked at; the hint with the code was not.

### По-русски
- **Устройства без имени** названы в списке драйверов «Неизвестное устройство», код виден в подсказке.
- Если производитель видеокарты неизвестен, Volt не отправляет на сайт AMD.

## [0.130.0-alpha.1] — 2026-12-24

### Fixed
- **Two drives of the same model are told apart.** Both could show the SMART values of one of them, so a dying drive could look healthy. Drive letters went to the first one, and Home listed only one of them. Each drive now has its own values and letters; where Volt cannot tell which values belong to which drive, it shows none.
- A drive that answers with empty counters no longer gets the green tick of an examined one, and "0 °C" is not shown as a temperature.

### Changed
- **The page "Graphics card" is of use with every card**: it speaks about the card that is there and leads to the stress test and the sensors. Before, owners of NVIDIA and Intel cards found two lines of text.
- Names of drives are no longer cut off in narrow windows.

### Tested
- On the servers of GitHub, which have two equal virtual drives. SMART of two equal real drives is covered by a test only; no such PC was at hand.

### По-русски
- **Два диска одной модели больше не путаются**: раньше у обоих могли быть показатели SMART одного из них, и умирающий диск выглядел исправным.
- Страница «Видеокарта» полезна и владельцам NVIDIA и Intel.

## [0.129.0-alpha.1] — 2026-12-24

### Fixed
- **The way to all sensors no longer ends at a grey button.** Without the PawnIO driver, which most PCs do not have, Home offered the restart as administrator even when Volt already ran as one. It now explains the driver and opens its page, and offers to restart Volt once it is installed.
- Unknown values looked like measured ones on some PCs: memory "DDR0" at "0 MT/s", a drive with a temperature limit of 255 °C.
- "Crashes" showed zero blue screens in red. A zero is calm now.
- Owners of NVIDIA and Intel cards no longer see the steps for tuning a Radeon.
- A new drive is "3 h" or "30 days" old instead of "0.0 years". A drive that does not report on self-tests says so, and its buttons are off.
- A device Windows has no name for is called "unknown device", with advice, instead of its code.

### Tested
- Found by looking at the pages drawn on the servers of GitHub, and looked at there again. The name of an unknown device was seen in a test only, and the window about the driver was not opened.

### По-русски
- **Понятно, как включить все датчики**: Volt объясняет, что нужен драйвер PawnIO, а не предлагает перезапуск по кругу.
- Неизвестные значения больше не выглядят как настоящие: «DDR0», «0 MT/s», «предел 255 °C».
- Ноль синих экранов больше не красный, а владельцам NVIDIA не показаны шаги для Radeon.

## [0.128.0-alpha.1] — 2026-12-24

### Fixed
- **File recovery could be told to save onto the very drive that was searched**, when that drive was chosen through a share of the same PC or a network letter. That overwrites the files that are to be saved. Volt now compares the number of the volume behind the path and refuses.
- A deleted file and a deleted folder of the same name both come back. Before, the content of the folder was not saved.
- The Storage card on Home follows drives that come and go. A stick plugged in later did not appear, and one that was pulled out stayed.
- A late answer on Home ("Internet lags" takes 12 seconds) no longer replaces what has been opened since, or comes back after it was closed.
- In a long game Volt explains the strongest stutters instead of the first 30.

### Tested
- Built and tested on the servers of GitHub, which now also draw all pages in both languages with every change. The share was a real one there. A network letter, a real stick and a long real game were not tried.

### По-русски
- **Восстановление больше не даёт сохранить файлы на тот же диск, где они пропали**, даже если выбрать его через сеть.
- «Накопители» на Главной замечают вставленные и вынутые флешки.
- В долгой игре Volt объясняет самые сильные рывки, а не первые 30.

## [0.127.0-alpha.1] — 2026-12-24

### Added
- **Photoshop files found by File recovery can be looked at before saving**, through the small picture inside them. Raw photos of cameras Windows does not know are shown the same way. A note says that this picture proves nothing about the file itself.

### Tested
- With 44 real raw photos of as many cameras (new: `tools/dev/previews.ps1`): Windows 11 opened all of them already. Showing the picture inside would be some twenty times faster, but with the second half of the photo overwritten 41 of 44 still looked perfect that way, while the decoder of Windows showed the damage in 38. So the slower and honest way stays the first choice.
- 5 of 6 real Photoshop files are shown now, before none; the sixth has no picture inside.

### По-русски
- **Файлы Photoshop видно до сохранения**: Volt показывает вложенную в них картинку и предупреждает, что сам файл при этом может быть повреждён.

## [0.126.0-alpha.1] — 2026-12-24

### Added
- **Photos of cameras get back the first letter of their names.** FAT writes over it when a file is deleted, and cameras store no second name, so DSC_0001.JPG came back as _SC_0001.JPG. Volt takes the letter from other numbered files of the same folder, otherwise from the names cameras use (Canon, Nikon, Sony, Fujifilm, Panasonic, GoPro, DJI). The folders of cameras (DCIM, 100CANON) get theirs as well. The explanation of such a file says where the letter came from. Names that fit no pattern stay as they are.

### Tested
- With made-up cards of eight cameras. Every second photo deleted: 80 of 80 names right, before 10. The whole card wiped: 120 of 160, before 20. Wrong there are Canon photos in the Adobe RGB colour space, which are called _MG_ and come back as IMG_, and a camera Volt does not know. No card of a real camera was at hand.

### По-русски
- **Снимкам с фотоаппаратов возвращается первая буква имени**: `DSC_0001.JPG`, а не `_SC_0001.JPG`.

## [0.125.0-alpha.1] — 2026-12-24

### Fixed
- **Recovered files can be saved to a folder on the network.** Volt asked for the free space in a way that needs a drive letter and gave up.
- "Checked and whole" is said only of files whose content was checked, and of those from the recycle bin and shadow copies. Kinds nobody can check, for example raw photos, had been counted among them when their beginning looked right.

### Changed
- **Files that came back damaged lie in a folder of their own, "Damaged".** Until now only their number was shown, and they had to be looked for among all others.
- What is recovered goes into a new folder "Recovered" with the date, unless the chosen one is empty. A "Documents" that came back is no longer mixed with the one that is there.
- The window for choosing a folder begins at the drive with the most room other than the searched one.

### Tested
- The whole way from the search to the saved files with made-up drives, one of them a FAT32 stick with a photo that was half overwritten. The network folder was the development PC itself; a real NAS was not at hand. The window for choosing was not opened.

### По-русски
- **Повреждённые файлы сохраняются отдельно**, в папке «Повреждённые», а не вперемешку с целыми.
- Найденное сохраняется в свою папку «Восстановленное» с датой и не смешивается с вашими файлами.
- Сохранять можно и в сетевую папку, раньше это не работало.

## [0.124.0-alpha.1] — 2026-12-24

### Added
- **File recovery shows when a file was deleted, and the list can begin with the latest.** NTFS does not write that time down, but it can be told from the order of changes in its table and the times of the files around. Where nothing else changed on the drive for a long time, Volt says "after" a date instead of guessing. FAT and exFAT give no such hint.
- The results can be ordered by folder, recently deleted, newest or largest. Until now there was only the view by folder.
- For the drive with Windows, Volt says that names of deleted files are gone within minutes.

### Tested
- Against the change journal of Windows, which knows the real times (new: `tools/dev/deletion-time.py`): of 1619 deletions 99.9 % were told within 10 seconds, the worst 11 seconds off, none too late. On a drive that is rarely used the times are rougher.
- 40 own files deleted on the busy development PC: after 90 seconds other files had taken all 40 entries. That cannot be undone by any program; the search by content does not need the entries.
- The search takes about 1 to 2 seconds longer on a drive with 5 million entries.

### По-русски
- **Восстановление показывает, когда файл удалён**, и может начать список с недавно удалённых.
- Список можно упорядочить: по папкам, недавно удалённые, новые, большие.

## [0.123.0-alpha.1] — 2026-12-24

### Fixed
- The table under "History per game" fits its window: dates and names were cut off, and the last column could only be reached by scrolling. The 0.1 % low stands in the recording itself.

### Changed
- "1 % low" and "0.1 % low" explain themselves when the mouse rests on them.
- The Russian texts say "процессор" and "видеокарта" everywhere instead of mixing them with CPU and GPU. The overlay and the panel keep the short forms, and so do the names of Windows features.
- Shorter labels on the cards of Stability and on the choices of Speed.

### По-русски
- **«История по играм»**: таблица помещается целиком, дата и название больше не обрезаны.
- Подсказки объясняют «1 % low», а вместо CPU и GPU в текстах «процессор» и «видеокарта».

## [0.122.0-alpha.1] — 2026-12-24

### Changed
- **Sensors in units people read**: memory in GB instead of thousands of MB, the speed of drives in MB/s instead of bytes per second, in the table, its statistics and the large charts alike. Recordings and exports keep the measured units. The device "Memory" has a name in the language of the program.
- **Crashes explains in plain words**: stop codes, addresses and part numbers moved from the sentences into a hint that appears when the mouse rests on the line.

### Tested
- Both pages looked at in both languages and themes; the choice of units and the hints are covered by tests. The hints themselves were not seen on a picture.

### По-русски
- **Датчики в понятных единицах**: память в гигабайтах, скорость дисков в МБ/с.
- **«Сбои» объясняют простыми словами**, а коды ошибок видны при наведении.

## [0.121.0-alpha.1] — 2026-12-24

### Fixed
- **Home and "PC check" name the same problems.** Sudden shutdowns, blue screens and crashes in the graphics driver were counted by Home alone, so the page of checks could show fewer problems than Home. They are checks now, also in the PC report.
- The short labels of the Memory and Processor cards from 0.120 had also got into the list of sensors, where they say little. Sensors have names of their own again.

### Changed
- **Storage**: temperature and hours of use stand there once instead of twice; the exact hours appear when the mouse rests on them. The table of SMART values is folded away and its values have names in the language of the program.
- **My PC**: shorter names of the sections, no numbers behind them, and no live values in the summary that repeat Home. Memory is shown in GB.

### Tested
- Looked at with administrator rights in the dark theme in Russian. On the development PC Home and the checks now both name the same two problems.

### По-русски
- **Главная и «Проверка ПК» теперь показывают одни и те же проблемы**: раньше внезапные выключения и синие экраны были только на Главной.
- **«Накопители» проще**: таблица SMART свёрнута, а её показатели названы по-русски.

## [0.120.0-alpha.1] — 2026-12-24

### Changed
- **The Storage card on Home shows free space**: the system drive in large, the others below. Before, it showed the total size of all drives, which never changes. Each drive has one line: its temperature, or what is wrong with it.
- The Memory card has one line, "Requested", instead of three about "commit"; an explanation appears when the mouse rests on it. Its small chart now shows the memory in use, like the number above it; before, it showed the commit charge.
- The Processor card mentions a performance limit only while Windows holds the processor back.

### Tested
- Looked at with and without administrator rights, in both languages and themes. A failing drive and a processor held back were not at hand; the line of a failing drive is covered by a test.

### По-русски
- **Карточка «Накопители» на Главной показывает свободное место**, а не общий размер дисков.
- В карточке «Память» вместо трёх строк про «commit» одна понятная, с подсказкой.

## [0.119.0-alpha.1] — 2026-12-24

### Changed
- **"What happened?" on Home is an even grid of nine**, with the most common questions first. The two entries about sound are one: Volt listens first and offers "There is sound, but it crackles" next to its answer.
- The line about polling interval and number of metrics is gone from Home.

### По-русски
- **«Что случилось?» на Главной теперь ровная сетка из девяти плиток**, частые вопросы первыми. Две плитки про звук объединены в одну.

## [0.118.0-alpha.1] — 2026-12-24

### Added
- **"Internet lags" on Home** says in 12 seconds where the delay begins: Wi-Fi or cable at home, your own traffic (with administrator rights also which program), the provider, slow look-up of names, or a VPN. It measures the router and three public servers at the same time, around any VPN, and the delay the VPN adds separately. Many VPNs answer pings themselves, on this very PC: a plain ping showed 0.5 ms here where it really was 57.
- Volt asks for this only when the button is pressed. Nothing about the PC is sent.

### Fixed
- Settings said that Volt does not use the network at all. It does at your request, and the text now says for what.

### Tested
- On the development PC with a VPN: six runs in a row agree within a few ms. The answers about Wi-Fi, a bad cable, a full line and a faulty provider are covered by tests only.

### По-русски
- **«Лагает интернет» на Главной**: за 12 секунд Volt скажет, где начинаются задержки — дома, из-за вашей загрузки, у провайдера или в VPN.

## [0.117.0-alpha.1] — 2026-12-24

### Added
- **"No sound" on Home.** Volt follows the way of the sound for 3 seconds and names the first place where it ends: the sound service, no output, muted, a program muted in the mixer, a program that plays to another output than the default one, or a virtual output from which nothing comes out. When Windows delivers the sound, Volt says so and points to the cable and the speakers. It only reads the level meters, records nothing and changes nothing; no administrator rights needed.

### Tested
- It began with a real case on the development PC: the browser played into an input of Voicemeeter while USB speakers were the default. That state is a test now. With the sound working again Volt named the right output. The other answers are covered by tests only.

### По-русски
- **«Нет звука» на Главной**: Volt слушает 3 секунды и говорит, где звук обрывается, например «браузер играет, но на другое устройство».

## [0.116.0-alpha.1] — 2026-12-24

### Fixed
- **The search by content could take minutes for every remnant of a ZIP archive or an Office document.** It looked for the end mark byte by byte, up to several GB behind each. It now goes from entry to entry by the lengths they name, and gives up at once where the archive was overwritten. Archives larger than 4 GB are measured as well.
- **"Cancel" works at any moment of the search by content.** Until now it waited for the file at hand to be read through. The progress is shown every 0.2 seconds instead of after every 64 files.
- Remnants of PNG and RTF files are given up earlier, and films in transport packets shorter than 100 KB are not listed.
- Small text files called ".msg" of many programs are no longer taken for Outlook messages.

### Tested
- On a real hard disk, only read, as if it had no file table (new: `tools/dev/content-cost.ps1`): 234 beginnings in the first 9 % of the drive were worked through in 10 seconds; before, 213 seconds were not enough. All 78 real archives at hand were measured to the byte.

### По-русски
- **Тщательный поиск больше не застревает на обломках архивов**: на каждый могли уходить минуты.
- «Отмена» срабатывает сразу, а не когда дочитается текущий файл.

## [0.115.0-alpha.1] — 2026-12-24

### Added
- **File recovery finds many more kinds of files by their content**: Office documents until 2003 (DOC, XLS, PPT, Visio), Outlook messages and data files (MSG, PST), RTF, RAR, Photoshop (PSD, PSB), MP3, OGG and Opus with voice messages, Windows Media (WMV, WMA) and MPEG of DVDs.
- MP3, OGG, MPEG and transport films found without a name are no longer called "checked and whole": they may end anywhere, and nobody can tell whether there was more.

### Fixed
- Web pages and plain text called ".doc" or ".xls" were called damaged.
- A file that was cut off claims its full length. Other files in the rest of that room are found now as well, for the kinds whose end is only claimed.

### Tested
- With 520 public test files (new: `tools/dev/documents.py`; Apache POI, Tika, mutagen, psd-tools, junrar). Made-up drives without any file table held 220 of them in three different orders: 0.114 brought back none, this version 211, 215 and 216. Missing are archives with encrypted names, RAR before 1.5, Excel 4, and MP3 shorter than a second. 200 MB of noise next to them brought up nothing. MPEG was checked only by its code, no sample was at hand.

### По-русски
- **Восстановление находит по содержимому намного больше**: старые документы Office, письма Outlook, RTF, RAR, PSD, MP3, голосовые OGG и Opus, WMV и WMA.

## [0.114.0-alpha.1] — 2026-12-24

### Added
- **File recovery finds films of dash cameras and camcorders by their content** (TS, and MTS or M2TS of AVCHD). They may end anywhere, so a recording that was cut off can be played up to that point.
- **MKV recordings that were broken off**, for example when a recording program crashed, are followed to their last complete picture instead of being passed over.

### Fixed
- Long AVI files consist of several parts, and only the first was brought back.
- MP4 files with a block of the camera's own, and QuickTime films from before 2005, were passed over.
- Sound AVI files of Samsung cameras were called damaged.

### Tested
- With 131 public test files of FFmpeg (new: `tools/dev/videos.py`), many of them odd or cut on purpose. Made-up cards without any file table held 32 films in five different orders: 0.113 brought back 14 each time, this version 31, the last one without 0.1 % at its end. MTS was made from a TS file, no original of a camcorder was at hand. An MP4 file that was never finished still cannot be brought back by content: its index is missing.

### По-русски
- **Восстановление находит ролики регистраторов и видеокамер (TS, MTS)** и оборванные записи MKV.
- Длинные AVI возвращаются целиком, а не только первая часть.

## [0.113.0-alpha.1] — 2026-12-24

### Added
- **File recovery finds raw photos by their content**: CR2 and CR3 (Canon), NEF and NRW (Nikon), ARW (Sony), RAF (Fujifilm), ORF (Olympus), RW2 (Panasonic, the usual packing), PEF (Pentax), SRW (Samsung), DNG and TIFF. After formatting a memory card they were passed over.
- Known raw photos are checked: one that is cut off is called damaged. A complete one is not called "checked and whole", because nothing in it vouches for the raw data.

### Fixed
- Photos of iPhones (HEIC) and new Canon cameras (CR3) found by content were saved as ".mp4", and MOV and M4A files as well. They get their own extension.
- **Folders kept in OneDrive are no longer moved to another drive.** OneDrive does not follow links: it would take the files for deleted and remove them online as well.

### Tested
- With 100 real photos of as many cameras (new: `tools/dev/raw-photos.py`, samples of raw.pixls.us): 98 got the right extension, 81 the exact length, the others lack padding or a few bytes; the Sony A100 is not found by content. No sound photo was called damaged. A made-up card without any file table held 40 of them: 0.112 brought back 4, none with the right extension, this version all 40. OneDrive itself was not tried.

### По-русски
- **Восстановление находит RAW-снимки камер по содержимому**: Canon, Nikon, Sony, Fujifilm, Olympus, Panasonic, Pentax, Samsung и DNG. Раньше после форматирования карты они терялись.
- Снимки iPhone (HEIC) больше не сохраняются как «.mp4».
- Папки из OneDrive Volt больше не переносит: OneDrive удалил бы их и в облаке.

## [0.112.0-alpha.1] — 2026-12-24

### Fixed
- **Volt no longer keeps hard disks awake.** Every second it asked every drive for all its SMART values, because the sensor library reads them only to tell the speed as well: about 80 requests per drive, 35 ms on a hard disk. Speed and load now come from the counters of Windows, which do not touch the drive. An SSD is asked every 10 seconds, a hard disk every minute and only when something has used it. The temperature of a disk unused for 5 minutes is shown as not up to date.
- A click on a notification opened the window twice in a row.

### Tested
- On the development PC: speeds and load agree with the performance counters of Windows; 156 instead of 376 requests per second for all sensors together. No hard disk was watched falling asleep, and whether the library or Windows itself wakes one in other ways is not known.

### По-русски
- **Volt больше не мешает жёстким дискам засыпать**: раньше он каждую секунду читал SMART всех дисков. Теперь простаивающий жёсткий диск он не трогает.

## [0.111.0-alpha.1] — 2026-12-24

### Changed
- **Opening a long recording no longer freezes the window, and it needs half the memory.** Statistics, limits and the upgrade estimate were calculated where the window is drawn; the same now holds for comparing two recordings. Everything is calculated once instead of up to four times.
- The end of a long game is worked out faster and with less memory: the recording is no longer read twice.

### Tested
- With a made-up recording of 4 hours, 126 sensors and 2 million frames (new: `tools/dev/long-game.ps1`): opening 3.9 s and 291 MB at most instead of 5.2 s and 564 MB, not counting what the window did afterwards; the end of the game 3.0 s and 194 MB instead of 4.6 s and 324 MB. The results are the same.
- 35 minutes in the tray with four times as many readings as usual (new: `tools/dev/growth.ps1`): memory settles at 68 MB after 22 minutes and stays there, handles do not grow.

### По-русски
- **Окно больше не замирает при открытии длинной записи игры**, а памяти на это нужно вдвое меньше. То же в «Сравнении».

## [0.110.0-alpha.1] — 2026-12-24

### Changed
- **Volt needs less than half the memory**: about 57 MB of its own instead of 147 while it waits in the tray. Volt.exe was compressed, and Windows had to keep everything unpacked in memory. The download is as large as before; on the drive Volt.exe takes 163 MB instead of 72.

### Fixed
- Cleanup leaves downloaded Windows updates alone while Windows waits for a restart to finish installing them. The description called them "installed", which Volt does not check.

### Tested
- Four builds, each started four times in turn with all sensors. In the tray the versions since 0.95 have not become more expensive: about 0.3 % of the processor and 1 KB/s written.

### По-русски
- **Volt занимает больше чем вдвое меньше памяти**: около 57 МБ вместо 147. Скачивать столько же, на диске файл стал больше.
- Очистка не трогает скачанные обновления Windows, пока та ждёт перезагрузки, чтобы их доустановить.

## [0.109.0-alpha.1] — 2026-12-24

### Fixed
- **Moving a folder to another drive could lose files in a power cut at the wrong moment.** Two drives write their notes independently: the original could already be half deleted while the other drive did not know the new folder yet, and at the next start Volt deleted that complete copy as an unfinished one. The new names are now on the drive before anything is deleted, and Volt recognises this state.
- After a cut Volt could leave an empty folder although the files lay next to it under another name, bring back a half deleted original, or leave a second complete copy behind without a word.
- **An interrupted move is finished at the next start** and Volt says so. Before, this waited until somebody opened Disk space, and programs missed the folder until then.

### Tested
- Eight states a power cut can leave behind, built by hand; the old code failed six. New: `tools/dev/move-kill.ps1` ended the move of 1,500 files between two real drives 55 times at random moments, and every file was right afterwards. That ends the program and not the power: a real power cut was not tried.

### По-русски
- **Перенос папки на другой диск больше не может потерять файлы, если в неудачный момент пропадёт питание.**
- **Прерванный перенос завершается при следующем запуске Volt**, а не когда вы откроете «Место на диске».

## [0.108.0-alpha.1] — 2026-12-24

### Fixed
- **The record of how Windows was set before could be lost.** When another program, such as a virus scanner, held the file while Volt started, Volt took it for empty and wrote the next change over it; earlier changes could then no longer be undone. Volt now waits, and changes nothing as long as it cannot note the way back.
- When noting a change failed, a second attempt changed Windows without the note being on the drive.
- Settings added by a newer version are kept when an older one saves its settings (from this version on).

### Tested
- The loss was shown with the code of 0.107 and a file held on purpose. No Windows setting was changed for the tests.

### По-русски
- **Журнал, по которому Volt возвращает настройки Windows, больше не может потеряться**, если в момент запуска его держит антивирус. Пока путь назад не записан, Volt ничего не меняет.

## [0.107.0-alpha.1] — 2026-12-24

### Fixed
- **"Previous version" works again when the update came from a version before 0.92.** The database had a newer number since then, and the old version refused to start with it, although the button promised that recordings stay. The number is now set back before the return; nothing is deleted, and the next update finds everything again.
- **A new version that fails to start is replaced by the previous one.** It showed a message and waited, and the guard of the update took it for merely slow. From this version on it ends at once when it is being tried out.
- From this version on Volt opens databases of newer versions as long as those only added something.

### Tested
- With the released 0.76 and a copy of a real database: updated, returned, started; the values of all recordings are the same. A new version made to fail was replaced by 0.76 by itself. A new version that Windows ends hard after it has changed the database is not covered when updating from before 0.92.

### По-русски
- **Кнопка «Вернуть прежнюю версию» снова работает после обновления с версий старше 0.92**: раньше старая версия отказывалась открывать обновлённую базу. Записи сохраняются.
- **Если новая версия не запустилась, прежняя возвращается сама.**

## [0.106.0-alpha.1] — 2026-12-24

### Changed
- **The card about a new version shows what was missed since the installed one**: the main point of the six newest versions and how many more there are. Until now it showed only the notes of the very last release.

### Fixed
- The newest version is found by its number and not by its date.
- In English the card also listed how the changes had been tested.

### Tested
- With the real releases on GitHub, as seen from 0.76, 0.103 and 0.105.

### По-русски
- **Карточка обновления показывает всё главное, что вы пропустили**, а не только заметки последней версии.

## [0.105.0-alpha.1] — 2026-12-24

### Changed
- **After a crash of the PC Volt leads straight to the answer.** The message at the next start has a button "What happened?", and Crashes begins with the latest crash of the last 7 days that was recorded: what it was, what the last minute shows and what to check first. Before, the message pointed to the recordings of games, and the answer was inside a folded card.

### Tested
- With the real sudden stop of 23 December in the log of the development PC and a made-up recording that breaks off one second before it. No real crash has been recorded yet.

### По-русски
- **После падения ПК Volt сразу ведёт к ответу**: в сообщении есть кнопка «Что случилось?», а «Сбои» начинаются с последнего сбоя, его последней минуты и первого шага.

## [0.104.0-alpha.1] — 2026-12-24

### Changed
- **The advice after a game names the program that got in the way.** Until now it asked the user to look for the most frequent one in the list, although Volt had already found it.
- The header of a recording shows only what differs from the usual. Polling interval, status and coverage appear when something is missing or was stopped early.

### Tested
- With a first recording on a clean copy: Volt recognised a small bench game by itself, lost 2 of 12,710 frames and explained four of five planned stutters correctly; for the fifth it found several causes. The same recording was shown before and after the change.

### По-русски
- **Совет после игры сразу называет программу, которая мешала**, а не просит искать её в списке.
- Над итогом записи больше нет технических строк, если всё в порядке.

## [0.103.0-alpha.1] — 2026-12-24

### Fixed
- **An error before the window appears no longer leaves an invisible Volt behind.** The process stayed, and because only one Volt runs at a time, every further start did nothing at all. Volt now shows the reason, writes it to `error.log` and ends.
- **Drives were shown as "Healthy" with a green tick although their error counters had not been read**, which needs administrator rights. Windows calls drives healthy that already lose data. The card now says "Windows: healthy" and "not examined", as the health check already did.
- "Drive at 100 %" led to a grey button without administrator rights. It now says what is missing.

### Tested
- The way of a new user on a clean copy without administrator rights. The failed start was provoked in the mode for pictures, which ends by itself now; the message for users was not seen.

### По-русски
- **Если Volt не смог запуститься, он говорит почему и закрывается.** Раньше оставался невидимый процесс, и повторный запуск ничего не делал.
- **Диски больше не называются исправными, если их счётчики ошибок не прочитаны**: без прав администратора видно только мнение Windows.

## [0.102.0-alpha.1] — 2026-12-24

### Added
- **"Drive at 100 %"** on Home, and "What keeps a drive busy?" with the drives: Volt watches for 12 seconds and names the programs, their share and the folder or file. It tells a hard disk worn out by thousands of small pieces from a full page file, where the drive is not the cause. Needs administrator rights.

### Tested
- On the development PC with a drive that really was fully busy: a large build with 15 compilers in one folder was named, with 1.4 MB per second. Windows' own counter showed 100 % as well. The shares were not compared with another program.

### По-русски
- **«Диск занят на 100 %» на Главной**: за 12 секунд Volt назовёт программу и папку, которые занимают диск, и подскажет, что делать.

## [0.101.0-alpha.1] — 2026-12-24

### Added
- **A failing drive can be copied into a file first and searched there.** The drive is read once: everything easy first, the damaged places closely afterwards. If the drive disappears in the middle, or the copy is stopped, choosing the same folder later goes on from there; places known to be dead are not tried again. The button appears only for drives that report faults or that Windows cannot open.
- **"Open a copy…"** searches in an image of a partition, also from other programs. In copies made by Volt the places that could not be read are known, so a file with holes is not called whole.

### Tested
- With a pretended drive that disappears again and again: the copy is complete in the end, exactly the unreadable sectors are missing, none was tried twice. On a real, sound drive two short runs of 25 seconds together: the second went on from the first, and 62 of 62 compared pieces agree; that was 0.35 % of the drive. No failing drive was available, and no drive was copied as a whole.

### По-русски
- **С неисправного диска можно сначала снять копию и искать в ней.** Если он пропадёт посреди работы, копирование потом продолжится с того же места.
- **«Открыть копию…»** ищет в образе раздела, в том числе из других программ.

## [0.100.0-alpha.1] — 2026-12-24

After 0.99 comes 0.100 and not 1.0: for that Volt has been tried on too few computers and with too few real games.

### Changed
- **File recovery treats a dying drive gently.** A damaged piece used to be halved down to the sector, every time anew: up to 2047 failing attempts for 4 MB, each of which can take the drive seconds. Now no place is tried twice, and large damaged zones are leapt over while searching. Damaged places are read as closely as possible only for the files being saved.
- When the drive itself reports faults, File recovery says so before the search and advises saving the most important files first.

### Tested
- With a pretended drive that has a damaged zone of 256 MB: between 60 and 130 failing attempts, 131,000 by calculation before; a second pass adds none. Around a single damaged sector the search loses 64 KB, a saved file only 4 KB. On a sound real drive speed and finds are unchanged. No failing drive was available.

### По-русски
- **Восстановление бережёт умирающий диск**: плохие места не читаются повторно, а большие плохие области при поиске пропускаются.
- Если диск сам сообщает о неисправности, Volt предупредит до начала поиска.

## [0.99.0-alpha.1] — 2026-12-24

### Fixed
- **A recovered file with places the drive could not read was called "checked and whole"** when Volt has no check for its type. The unreadable places are filled with zeros; such files are reported as damaged now.
- **A drive that is pulled out during the search or the saving** was taken for one with nothing but damaged places: files full of zeros were written. Both end now, and Volt says which drive is gone.
- **A full target drive** ends the saving at once instead of failing at every further file, and the file that did not fit leaves no stump behind.
- After an early end the files already saved are no longer selected: "Save" goes on with the rest, and nothing is written twice.
- Files larger than 4 GB, which FAT32 cannot take, are named as the reason, and the others are still saved.

### Tested
- With pretended drives, each case first shown with the old code. No real drive was pulled out or filled up.

### По-русски
- **Файл с непрочитанными местами больше не называется «проверенным и целым»**: раньше на их месте молча оказывались нули.
- **Если диск отключился или кончилось место, Volt останавливается и говорит об этом**, не оставляет обрубков, а потом продолжает с того же места.

## [0.98.0-alpha.1] — 2026-12-24

### Added
- **The thorough search can be ended early without losing the finds.** Reading a large drive takes hours, and "Stop" threw everything away. "Show what was found" stops reading, works out the files found so far and says what share of the drive was read. The other button is called "Cancel" now, because that is what it does.
- **The time left** is shown while the drive is read.

### Tested
- On a real drive, only read: ended after 25 seconds with 8.9 % read, 93,783 files were listed. The way for the interface is the same but was seen only as a picture.

### По-русски
- **Тщательный поиск можно закончить раньше, не потеряв найденное**: кнопка «Показать найденное». Раньше «Остановить» выбрасывало всё.
- Во время чтения диска видно, сколько осталось ждать.

## [0.97.0-alpha.1] — 2026-12-24

### Changed
- **Searching a large FAT32 card for deleted files is many times faster.** Windows erases half of the address when it deletes a file, and Volt looked at every place that remained possible, more than a hundred per file on a card of 256 GB. It now looks first where Windows was writing at that time, which the existing files tell, and stops when the content fits.
- Without a readable table far less is read to find where a folder goes on.

### Fixed
- A damaged header with impossible sizes could end the search with an error.

### Tested
- On a card of 256 GB with 100,000 files that exists only in memory (new: `tools/dev/large-flash.ps1`): 10,500 reads instead of 433,500 for 10,000 deleted files, on a real card about 6 seconds instead of almost 4 minutes by calculation. All 9,999 listed files were at their right place before and after. The inspection for damage takes about a second. 800 headers with random values are a test now. No real card was used.

### По-русски
- **Поиск удалённых файлов на больших картах FAT32 ускорен во много раз**: по расчёту 6 секунд вместо почти 4 минут на карте 256 ГБ.
- Повреждённый заголовок с невозможными размерами больше не прерывает поиск ошибкой.

## [0.96.0-alpha.1] — 2026-12-24

### Added
- **Damaged flash drives and memory cards (FAT32, exFAT) give their files back, and Volt says what is damaged.** Until now it silently showed only a part or nothing.
  - FAT32 keeps two copies of its table; the sound one is used, piece by piece.
  - When both are damaged, or the only one of exFAT, existing files are read on from their beginning, around the other files. That is a guess and marked as one.
  - When the main folder is gone, Volt searches the whole drive by itself and finds the other folders; those directly below it lose only their own name.
  - Existing files are listed in all these cases, because Windows can no longer open them.

### Tested
- On images built in a file, 358 existing and 162 deleted files, a tenth of them in pieces (new: `tools/dev/wounded-flash.py`). Existing files brought back whole, before and now: first table of FAT32 damaged 0 and 358, both tables 0 and 335, main folder 0 and 337 (299 with their names); exFAT table 0 and 299, 357 with the thorough search. On sound images nothing changes. No drive with real damage was available, and the images were not checked against Windows.

### По-русски
- **С повреждённых флешек и карт памяти (FAT32, exFAT) возвращаются и живые файлы**, которые Windows уже не открывает. Раньше Volt молча показывал только часть или ничего.
- На FAT32 он берёт уцелевшую вторую копию таблицы.

## [0.95.0-alpha.1] — 2026-12-24

### Changed
- **Waiting in the tray, Volt writes about a third as much to the drive.** The rolling recording was stored and trimmed every minute, which touches more than a hundred places of the database each time. It now happens every five minutes. The newest seconds go into the safety file at once, as before, so a crash costs no more than it did.

### Tested
- Three hours of the rolling recording with 126 sensors, simulated: 15 KB/s instead of about 50 once the window is full. The packaged program was ended by force before the first batch was stored; the recording came back.
- Processor time and memory in the tray against version 0.76, measured in turn: 0.28 % and 0.26 %, 142 and 144 MB, no difference beyond the usual spread.

### По-русски
- **В фоне Volt пишет на диск примерно втрое меньше.** Последние секунды по-прежнему сохраняются сразу, поэтому при сбое ничего лишнего не теряется.

## [0.94.0-alpha.1] — 2026-12-24

### Added
- **A warning when the system drive fills up while the PC is in use**: once, when less than 8 GB (a tenth on small drives) are left, and again only after space has been freed. If the page file has grown larger than the memory, Volt says so and names the program that takes most memory. A drive that is full already when Volt starts causes no message; Home shows it. Belongs to the existing switch for alerts.
- Disk space explains a grown page file in the same way.

### Tested
- The rule with made-up courses of free space. Seen on the development PC: within hours the page file went from 19 to 34 GB because of an AI program, free space from 45 to 20 GB, and back to 22 GB without a restart. The notification itself was not seen; the drive was never that full.

### По-русски
- **Volt предупредит, если на системном диске кончается место**, и скажет, если его занял выросший файл подкачки и из-за какой программы.

## [0.93.0-alpha.1] — 2026-12-24

### Added
- **When a game starts, Volt says if another program holds much of the video memory**: at least 2 GB and a quarter of the card. It is one more line in the message that recording has begun, not a message of its own, and a line in the overlay for half a minute, if the overlay is on. After the game it would be too late to close that program.

### Tested
- The rule with made-up programs and cards, the question to Windows on the development PC (about 10 ms, half a second the first time) while no program held much, and the overlay line as a picture. Not seen with a real game and a real program at the same time.

### По-русски
- **При запуске игры Volt предупредит, если другая программа держит много видеопамяти**, например нейросеть: пока её ещё можно закрыть.

## [0.92.0-alpha.1] — 2026-12-24

### Added
- **"What limited the frame rate" names the other programs on the graphics card**, with their average load and video memory, when they take a noticeable part: at least 10 % or 1 GB. Volt asks the counters behind Task Manager every five seconds while a game is recorded. Older recordings do not have this.

### Changed
- The database gets a new table. Versions before 0.92 cannot open it any more.

### Tested
- With a small program of known graphics load next to it: 7.8 % measured with about 6.5 % expected, 133 MB of video memory with 128 MB allocated. The watch costs about 0.5 % of one processor thread. A real recording by the packaged program stored the list and named a Python program that held 9.9 GB of video memory at that time; its load of 11 % was not compared with another source.

### По-русски
- **Volt называет программы, которые вместе с игрой занимали видеокарту**, и показывает, сколько видеопамяти они держали.
- База данных обновлена: версии старше 0.92 её больше не откроют.

## [0.91.0-alpha.1] — 2026-12-24

### Fixed
- **"The graphics card is the limit" also appeared when another program was using it.** The sensor counts every program: next to an AI model it showed 99 % for a game that needed 2 %, and Volt advised lowering the settings of the game. It now goes by the frames of the game itself and says when the graphics card was busy elsewhere.
- **A game held up by another program was said to be slow itself.** For PresentMon every pause between two frames is work of the game. Volt now also looks at whether a thread of the game worked during the stutter; if not, the game was waiting, and the advice is to close overlays and background programs instead of suspecting shader compilation.

### Tested
- With a real Volt recording a small game without a window whose stutters have three known causes, while a large build and a graphics card calculation were running on the PC. By averages alone 5 of 9 causes were right before and 8 of 9 now; in the ninth the processor really was full. The exact examination, which needs administrator rights, named 8 of 9. New: `tools/dev/fakegame/averages.cs.txt`. No recording of a commercial game was available.

### По-русски
- **Volt отличает игру от других программ, занявших видеокарту** (нейросети, обработка видео): раньше он советовал снизить настройки игры, хотя дело было не в ней.
- **Если игру задержала другая программа, Volt больше не винит саму игру.**

## [0.90.0-alpha.1] — 2026-12-24

### Fixed
- **Stutters caused by the graphics card were blamed on "the game was waiting".** A game prepares frames ahead, so a frame that is heavy for the graphics card holds up a later one, whose own graphics time is next to nothing. Volt now looks at the four frames before a long wait as well and names the graphics card, with advice that fits.

### Tested
- With a real PresentMon and a small game without a window whose long frames have a known cause (new: `tools/dev/spike-test.ps1`): the graphics card worked 127 to 152 ms on one frame, and the stutter came three frames later, six times out of six. Those rows are a test now; the old code got all of them wrong. Long calculations and pauses of the game itself were named correctly before and still are.
- The frame-rate cap of 0.89 measured again without interference: 97 to 99 % of the frames of capped games are alike, 25 % with a real processor limit.
- No recording of a real game was available.

### По-русски
- **Рывки из-за видеокарты больше не называются «Игра чего-то ждала»**: тяжёлый кадр задерживает не себя, а один из следующих, и теперь Volt это учитывает.

## [0.89.0-alpha.1] — 2026-12-24

### Fixed
- **"Would an upgrade help?" could advise a new processor because of a frame-rate limit.** When a game holds its frame rate itself, PresentMon counts the waiting as processor work. Volt now looks at whether a thread of the game was really busy and whether the frames are suspiciously even, and then gives no estimate but says what to switch off first.
- **"What limited the frame rate" blamed memory too easily.** Full video memory won over a graphics card at 99 %, although many games fill it just in case, and memory merely promised to programs counted as a brake, although it slows nothing down. Both now count only when neither processor nor graphics card is at its limit, and for RAM the free memory decides.
- The single-thread limit goes by the threads of the game, not by any program that fills a processor.

### Tested
- With a real PresentMon and a small game without a window (new: `tools/dev/cap-test.ps1`): capped at 60 FPS by sleeping, it showed 16.4 of 16.7 ms of processor work with 35 % of one thread used. The rules themselves were tested on made-up recordings; no recording of a real game was available. A cap that waits in a loop on a busy PC may still be missed, so the advice to check the limit is always shown before buying a processor.

### По-русски
- **Volt больше не посоветует новый процессор из-за лимита FPS в игре**: он проверяет, была ли игра действительно занята.
- **«Что ограничивало FPS» не винит зря видеопамять и оперативную память**, если на пределе видеокарта.

## [0.88.0-alpha.1] — 2026-12-24

### Fixed
- **Pages no longer contradict each other.**
  - Memory running beyond its rating was the main suspect on Crashes, but only a side note in the health check. With two or more blue screens in 90 days it is now a warning there and on Home.
  - Disk space said "Almost full" where the health check saw no problem. Both use one measure now.
- **The health check names the faulty devices** instead of counting them. A nameless leftover of a removed program, whose driver does not run, is no longer reported as a fault.

### Tested
- With the real data of the development PC, where all of these showed, and with made-up devices, drive sizes and crash counts.

### По-русски
- **Страницы больше не противоречат друг другу**: разогнанная память на ПК с синими экранами теперь предупреждение и в «Проверке ПК», и на Главной; заполненность диска оценивается везде одинаково.
- **«Проверка ПК» называет неисправные устройства по имени**, а безвредные остатки удалённых программ проблемой не считает.

## [0.87.0-alpha.1] — 2026-12-24

### Fixed
- **Disk space gave harmful advice about the page file.** It went by how much of the file was filled and said it could be made smaller, even on a PC where Windows had run out of memory more than a hundred times. Memory that has been promised to programs needs room there even if it is never written. Volt now goes by the most memory programs have asked for, and says not to touch the file when Windows has run out before.
- The size recommended for the page file covers those moments as well. Without recordings it was simply half of the memory.

### Changed
- **Windows settings shows only what can still be done.** Settings that are in place already, or do not apply to this PC, are behind one button; what Volt has changed stays visible with "Undo". Labels that repeated the button are gone.
- **Disk space**: package caches of developers are one folded card instead of one large card each.

### Tested
- Both pages before and after with the real data of the development PC, and the advice on made-up sizes and on the case found there.

### По-русски
- **Исправлен вредный совет про файл подкачки**: «Место на диске» предлагало уменьшить его даже там, где Windows не хватало памяти.
- **«Настройка Windows» показывает только то, что ещё можно сделать**, готовое спрятано за кнопкой. Кеши пакетов собраны в одну карточку.

## [0.86.0-alpha.1] — 2026-12-24

### Changed
- **Crashes is shorter.** The log of blue screens is one folded line instead of a long list, and everything said twice is gone: the most frequent codes, the counter and the switch for 30 days, "Source: Windows log" under every entry. The watch for freezes is at the end.
- The button for the Minidump folder appears only when there are dumps.

### Fixed
- The page spoke of "a year", but the log of Windows overwrites its oldest entries and often reaches back less. It now says since when.

### Tested
- The page before and after with the real log of the development PC, which begins in June.

### По-русски
- **Страница «Сбои» стала короче**: журнал синих экранов свёрнут в одну строку, повторы убраны.
- Вместо «за год» честно написано, с какого числа журнал Windows помнит события.

## [0.85.0-alpha.1] — 2026-12-24

### Fixed
- **A block of Windows Update survives a crash while drivers are being updated.** Volt lifts such a block for the search and the installation and puts it back afterwards. What it was before lay only in memory, and installing a driver is a likely moment for a blue screen: the block would have been gone for good. It is on the drive first now, and the next start with administrator rights puts it back and says so. A block that could not be put back exactly is not lifted.
- **Undoing a Windows setting is safe against a power cut.** Volt forgot the way back at once, while Windows keeps changes of the registry in memory for a while: the setting could have stayed changed with nothing left to undo. The change is now forced onto the drive first.

### Tested
- With the trace of Windows on a registry file of its own: a change alone reached the drive after 64 seconds, a forced one within 7 ms. The block was lifted, "forgotten" and put back on a branch made for the test, for all combinations of its values. The real policy, a real driver installation and a real crash were not part of it.

### По-русски
- **Ваша блокировка обновлений Windows не пропадёт, если ПК упадёт во время обновления драйверов**: при следующем запуске Volt вернёт её.
- **Отмена настроек Windows переживает отключение питания**: сначала изменение попадает на диск, потом Volt забывает прежнее значение.

## [0.84.0-alpha.1] — 2026-12-24

### Fixed
- **Cleanup deletes a file only when it really lies in the folder being cleaned.** The list is made first and worked off afterwards, by name. If a folder was exchanged for a link in between, the name led out of the temporary folder, and Volt usually runs as administrator. Now each file is opened, Windows says where it really is, and that very file is deleted. Links that already existed were never followed.
- **A single temporary file that a program has open stays**, even if the program would allow it to be deleted. Until now this was checked only for files in folders.

### Tested
- Both cases were reproduced with the old code in a temporary folder: it deleted a file outside and an open one. 6000 files take about 0.05 ms longer each. The way for FAT32 and exFAT, which know only the older kind of deletion, was not tried.
- Moving folders to another drive was reviewed as well: every copied file is forced onto the drive and compared before the original goes. Nothing had to be changed.

### По-русски
- **Очистка удаляет файл, только убедившись, что он действительно лежит в очищаемой папке.** Раньше подмена папки ссылкой во время очистки могла увести её в чужое место.
- Временный файл, открытый программой, больше не удаляется.

## [0.83.0-alpha.1] — 2026-12-24

### Added
- **The last minute before a crash shows the power drawn**: what processor and graphics card took together at the end, and the most of the recording. For a PC that went off without a trace Volt says what that means: close to the peak points to the power supply or its cables, little makes an overload unlikely. Volt does not claim to see the power supply itself: many boards do not report its voltages, and a drop of milliseconds falls between two readings.

### Tested
- With made-up recordings: off at the peak, off at idle, one jumping value, power not measured at the end. No recording of a real sudden stop exists yet. The limits (180 W and 75 % of the peak, 120 W) are a judgement, not a measurement.

### По-русски
- **В последней минуте перед сбоем видно потребление** процессора и видеокарты. Если ПК погас на пике, Volt укажет на блок питания, если в покое — на сеть и кабели.

## [0.82.0-alpha.1] — 2026-12-24

### Fixed
- **The minutes before a crash could be lost when the PC went down a second time soon afterwards.** At the next start they are moved from the safety file into the database. The file was deleted while the database was still in the cache of Windows, so for a moment the drive held neither for certain. The database is now forced onto the drive first.
- The same order now applies to the note about a memory test that the PC did not survive.
- When the database itself is damaged and set aside, the last minute of its recordings is kept with it instead of being deleted.

### Tested
- With the trace of Windows: before, the deletion came first; now the flush does, three times out of three (new: `tools/dev/flush-order.ps1`). That trace also showed that a first version of this fix did nothing, although all tests passed. No real power cut.

### По-русски
- **Запись последних минут переживает и два отключения подряд**: раньше страховочный файл удалялся чуть раньше, чем данные точно оказывались на диске.
- Если повреждена сама база, последняя минута сохраняется рядом с ней.

## [0.81.0-alpha.1] — 2026-12-24

### Added
- **Sudden ends without a blue screen are told apart.** A PC that is starting again within a minute did not simply lose its power for a while; that is now "Restarted without a trace", with advice of its own. For the others Volt says how long the PC was off.
- **Series of failures**: several blue screens or sudden ends, each within half an hour of the start before, are named together. They point to a fault that lasts rather than to an accident.
- Home says when the PC went off suddenly within the last 7 days.

### Tested
- With the real log of the development PC: 20 sudden ends in a year, two of them restarts within a minute, and several series, among them five blue screens in 43 minutes. What caused them is not known, so the advice could not be checked against a cause.

### По-русски
- **Volt различает внезапные выключения**: ПК перезапустился за секунды или долго не работал. Это разные причины, и советы теперь разные.
- **«Сбои» показывают серии**: несколько падений подряд вскоре после включения. Главная сообщает о внезапных выключениях за последние 7 дней.

## [0.80.0-alpha.1] — 2026-12-24

### Added
- **Files from damaged records of the NTFS file table get their names back** in the thorough search. The folders still know name, size and date of each file, but not its place. A file found by content gets a name only when size and type fit exactly one candidate on either side; otherwise it stays without one.
- Folders whose own record is damaged are named as well, so the files in them are listed in their place.

### Tested
- Ten different places of the table destroyed in an image: 69 files got their names, none a wrong one. Many files of the test image share the same size and stayed without a name; among 60 random personal files of the development PC, 91 % have a size of their own within their type, among 500 it is 58 %. No drive with real damage was available.

### По-русски
- **Файлам из повреждённой таблицы NTFS возвращаются имена и папки**, если размер и тип совпали однозначно. Если есть сомнение, файл остаётся без имени.

## [0.79.0-alpha.1] — 2026-12-23

### Added
- **File recovery says when a part of the NTFS file table is damaged**, and how many files have lost their record. Until now such a drive simply showed nothing. The thorough search also looks through space that is marked as in use but belongs to no readable record, and finds those files by content, without their names.

### Fixed
- **A damaged beginning of the file table no longer means reading the whole drive.** NTFS keeps a copy of the first records, which Volt now uses, and it can do without the map of free space. Only when records of files are damaged as well and Windows cannot open the drive is everything read, as before.

### Tested
- Eight kinds of damage on copies of an NTFS image: a damaged beginning brings back 535 of 535 files with names; the first 64 records destroyed, 531; 60 records in the middle destroyed, 38 of their files by content, none before. Exactly those 60 were counted, and none on two sound drives. New: `tools/dev/wounded-table.py`. No drive with real damage was available.

### По-русски
- **Восстановление сообщает, если таблица файлов NTFS повреждена**, и при тщательном поиске находит такие файлы по содержимому. Раньше оно молча ничего не показывало.
- **Испорченное начало таблицы больше не требует читать весь диск**: Volt берёт запасную копию.

## [0.78.0-alpha.1] — 2026-12-23

### Added
- **A warning before memory runs out**, while the game is still open: a notification that names the largest program that is not in front, and a line in the overlay, because Windows holds notifications back in full-screen games. It goes by how far the page file can still grow, not by the share of the present limit: on the development PC 91 % was reached while 30 GB could still be added. It comes once, until there is clearly more room, and belongs to the existing switch for alerts.

### Tested
- The possible limit calculated for the development PC, between 83 and 84 GB, agrees with the 83.4 GB Windows itself had noted there. When to warn was tested on made-up sequences; memory was not really filled up for it.

### По-русски
- **Volt предупреждает, что память кончается, пока игра ещё не закрылась**: уведомлением и строкой в оверлее.
- Ложных тревог из-за «90 %» нет: учитывается, насколько ещё может вырасти файл подкачки.

## [0.77.0-alpha.1] — 2026-12-23

### Added
- **"Windows ran out of memory" on Crashes.** Games that close "for no reason" often got no more memory although the modules are fine. Windows notes every such moment with the largest programs, but tells nobody. Volt shows how often it happened, which games and programs were the largest, and whether the page file is too small, the programs are too large, or the limit has grown since. The health check warns when it happened at least twice in the last 30 days.

### Tested
- With the real log of the development PC: 148 such moments in a year, 147 of them while the limit was 30 GB with 24 GB of memory, mostly with GTA 5, Cyberpunk 2077 and CS2 among the largest. Whether a game closed at those moments is not in the log. The warning of the health check was tested on made-up events.

### По-русски
- **«Сбои» показывают, когда Windows не хватало памяти** и какие игры в это время занимали больше всего. Из-за этого игры вылетают, даже если планки исправны.
- Volt подскажет, мал ли файл подкачки, а «Проверка ПК» предупредит, если это повторяется.

## [0.76.0-alpha.1] — 2026-12-23

### Fixed
- **Processor load on PCs with more than 64 logical processors.** Windows gives it in groups of up to 64; Volt asked for all at once, which cannot work there.

### Changed
- The rated timings of the memory modules are no longer sensors. They never change, but were read from the modules and recorded every second. On the development PC that was 34 of 150 values. My PC still shows them.

### Tested
- Sensors against other ways of asking Windows, over the same time: clock 4106 and 4092 MHz, free memory 4908 and 4905 MB, promised memory 47.0 and 46.9 GB, video memory 3268 and 3262 MB, graphics load 1.4 % both, drives equal within a degree. Temperatures of processor and graphics card have no second source here and were not compared. A PC with more than 64 logical processors was not available. New: `tools/dev/sensor-check.ps1`.

### По-русски
- **Загрузка процессора теперь читается и на ПК с более чем 64 потоками.**
- Паспортные тайминги памяти больше не записываются каждую секунду: они никогда не меняются. В «Моём ПК» они остались.

## [0.75.0-alpha.1] — 2026-12-23

### Added
- **"1 % low" explained against other programs.** The name stands for three different calculations: for the same frames with a few hitches they gave 111, 37 and 14 FPS. A recording now also shows what CapFrameX (low average) and MSI Afterburner would call it. Volt's own number stays the limit that 99 % of the frames keep, "P1" in CapFrameX, because one loading pause of 8 seconds is enough to pull the Afterburner way down to 0.1 FPS.

### Fixed
- "0.1 % low" took the slowest frame of all instead of the right one for a few lengths of recordings, for example exactly 1000 frames.

### Tested
- Average and P1 agree with a separate version of the formulas from the source of CapFrameX. The Afterburner way follows the description there and was not compared with Afterburner itself.

### По-русски
- **В записи видно, что показали бы как «1 % low» CapFrameX и MSI Afterburner**: под одним названием они считают разное.
- Исправлено редкое округление в «0,1 % low».

## [0.74.0-alpha.1] — 2026-12-23

### Fixed
- **A recording started by hand could contain the frames of another program.** Every second the program with the most frames was taken, so a video on the second monitor beat a game in its menu, and minimising the game to press "Stop" named the whole recording after whatever drew last. Volt now goes by what is in front and keeps drawing, and a recording keeps its game. If it began with another program, those frames are removed once the game is found. Recordings Volt starts by itself were not affected.
- When only the overlay was shown for a game, Volt kept waiting for the frames of that game after it had been closed.
- Wallpaper Engine, which lies in a Steam folder, is no longer taken for a game.

### Changed
- Without a game the overlay no longer shows the frame rate of a browser.

### Tested
- The choice with made-up sequences: video beside a game, minimising, starting too early, two games. A made-up game recorded automatically kept 5688 of 5690 frames. A recording by hand with a real game was not tried.

### По-русски
- **В ручную запись больше не попадают кадры чужих программ**, например видео из браузера, и она не подписывается чужим именем.
- Оверлей без игры больше не показывает FPS браузера, а Wallpaper Engine не считается игрой.

## [0.73.0-alpha.1] — 2026-12-23

### Fixed
- **The overlay appears on the monitor the game is on**, and moves along when the game changes it. It always used the main monitor. Its margin follows the scaling of that monitor.
- **The overlay no longer stays behind a game** that lays itself on top of all windows later than the overlay did.
- In a game that fills the screen the lower corners are really the corners, not the place above the hidden task bar.

### Added
- When a game asks for the exclusive full-screen mode, in which it may cover the overlay, Volt says so and what to choose instead.

### Changed
- The frame graph draws at most one bar per pixel, always the slowest frame, so stutters stay visible at high frame rates.

### Tested
- The four corners on one monitor with a fully transparent overlay; it never became the active window. A second monitor, other scaling and full-screen games were only calculated in tests or not tried at all.

### По-русски
- **Оверлей появляется на том мониторе, где идёт игра**, а не всегда на основном.
- **Оверлей больше не остаётся позади игры**, которая сама ложится поверх всех окон.
- Если игра включила исключительный полноэкранный режим, Volt подскажет, что выбрать, чтобы оверлей был виден.

## [0.72.0-alpha.1] — 2026-12-23

### Fixed
- **Long checks no longer let the PC fall asleep.** A memory test of an hour is started and left alone; with the usual sleep timer Windows ended it halfway. During checks, file recovery, disk space work, speed tests and driver installation Volt now asks Windows to stay awake and takes the request back afterwards. No setting is changed; the screen may switch off, and "Sleep" chosen by hand works as always.
- **Time asleep no longer counts as time tested.** A stability check of 20 minutes that slept through the night would have ended as passed after a few minutes of work.
- When Windows corrected its clock during a recording, a gap appeared that had never been there, and frames no longer matched the sensors.
- A game that was running while the PC slept got one "frame" of several hours, which ruined its average. Frames of half a minute and more are left out.

### Tested
- On the development PC the old clock had counted 382 hours since the start of Windows, of which 262 were awake; the new one reads the second number. Windows lists the request while it is active and no longer afterwards. The PC was not put to sleep for a test.

### По-русски
- **ПК больше не засыпает посреди долгой проверки**, например теста памяти. Настройки Windows не меняются.
- **Время сна не засчитывается в проверку**: раньше она могла «пройти» после ночи сна и пары минут работы.
- Подведённые часы больше не создают ложный разрыв в записи, а сон не портит средний FPS.

## [0.71.0-alpha.1] — 2026-12-23

### Fixed
- **Volt did not start when its drive was full**, just when "Disk space" is needed most. With less than 4 MB free it now starts without its database, says so and leaves the data alone; after making room and a restart everything is back.
- **When the drive filled up during a recording, up to a minute was lost**, although Volt said that everything had been saved. That minute stays in the safety file and is added at the next start.
- The rolling recording stopped silently on a full drive and stayed off. It says so now and returns by itself when there is room.
- On an almost full drive the detection of games was not started either.
- When the drive with a data folder of your own was not connected, Volt forgot the folder for good. It now uses the standard folder only for that time and says so.
- Free space is measured correctly for drives mounted in a folder.

### Tested
- On a virtual drive filled to the last bytes: starting with and without existing data, after a crash, and filling up during a recording (440 of 440 frames kept, 300 before). The missing data folder and the return of the rolling recording were not tried with a running Volt.

### По-русски
- **Volt запускается и на полностью забитом диске**: раньше в этот момент он выдавал ошибку.
- **Если место кончилось во время записи, последняя минута больше не пропадает.**
- Фоновая запись возвращается сама, когда место появилось, а папка данных на отключённом диске не забывается.

## [0.70.0-alpha.1] — 2026-12-23

### Fixed
- **A power cut could cost all settings.** The file was not forced onto the drive before it replaced the old one, so it could end up empty; Volt then started with the standard settings, saved them over it and said nothing. With a data folder of your own even the recordings seemed gone. Settings are now written safely, the version before is kept as a copy and used when the file is damaged, and Volt says so.
- A settings file held by another program for a moment is waited for instead of being taken for missing.

### Tested
- Zeroed, empty, cut-off and "null" files in the tests, and a zeroed file with a real start. No real power cut.
- **Update from 0.45 straight to this line of versions**: a folder with recordings, frames, freezes, game rules and changed settings lost nothing, compared row by row, and 0.45 could still open the data afterwards. The files were replaced by hand; the download inside Volt was not part of it.

### По-русски
- **Отключение питания больше не сбрасывает настройки.** Раньше файл мог оказаться пустым, и Volt молча начинал со стандартных. Теперь хранится копия.
- Проверено обновление сразу с 0.45: записи, правила игр и настройки на месте.

## [0.69.0-alpha.1] — 2026-12-23

### Fixed
- **PCs with two graphics cards, as most gaming laptops.** Volt took the first card in the list, often the one inside the processor. Overlay, tray, panel and gauges now show the card with the most memory of its own, or the other one when only that is working. A recording is judged by the card that had the most to do, and values of two cards are never mixed.
- The temperature limit of the graphics card check could watch the wrong card when Windows and the sensors write its name differently. If it stays unclear, the hottest card counts.
- The driver page names the card for games, not the first one.
- Charger, power plan and screen were read once at the start. Health check, benchmark and report now read them afresh.

### Added
- The stability check says when it ran on battery: a laptop is slower then and hides problems.

### Tested
- Only with made-up laptops in the tests. No PC with two graphics cards or a battery was available.

### По-русски
- **Ноутбуки с двумя видеокартами**: Volt брал первую по списку, часто встроенную. Теперь оверлей, трей и разбор записей смотрят на ту, что работает в игре.
- Проверка стабильности предупреждает, если шла от батареи.

## [0.68.0-alpha.1] — 2026-12-23

### Fixed
- **Graphics card check: video memory was filled and verified with commands four times larger than Direct3D allows.** What a driver does with them is undefined; one that left them out would have made the test pass without checking anything. The work is split now, and every check counts how much it has looked at, so left-out work ends the test instead of passing. The Radeon driver of the development PC probably did carry them out: the bandwidth benchmark, which was over the limit by one group, gave plausible values there.
- **Small calculation errors could heal.** The old load rounded them away again: in a simulation it hid 10 % of single flipped bits. The new one is chaotic, so errors grow, and it keeps a trace of all intermediate values.
- **Video memory is verified only after all of it has been filled**, each block with a pattern of its own. Before, every block was read back at once, and two addresses leading to the same place would not have been noticed.
- A check that could not run, for example for lack of video memory, is no longer blamed on the driver, and "no errors" is not said when no video memory was checked. The result names how much was checked.

### Tested
- Five kinds of damage, down to the lowest bit of one value in the middle of the work, are noticed on the software adapter of Windows. The new load has not run on a real graphics card yet.

### По-русски
- **Проверка видеокарты стала строже**: команды для видеопамяти были вчетверо больше разрешённых, и не каждый драйвер обязан их выполнять. Теперь Volt считает, сколько действительно проверено.
- Мелкие ошибки вычислений больше не «зарастают», а в итоге написано, какая часть видеопамяти проверена.

## [0.67.0-alpha.1] — 2026-12-23

### Fixed
- **Stability check: errors that were not reported as errors.**
  - A wrong result while the reference was being computed, on a single core at its highest clock, ended as "could not start". It is an error of the processor now.
  - An exception in the middle of a calculation took Volt down. It is counted as an error, with the core.
  - When Volt itself crashed during a check, nothing was said at the next start.
- **"No errors" no longer hides what was not tested.** Cores one by one says how many cores had their turn when the time was too short. When other programs left the test less than three quarters of the processor time, the result says so.
- Processors with more than 64 threads: the threads beyond the 64th were never loaded.
- The last memory pattern of the check was not the opposite of the one before, as intended.

### Tested
- Wrong references, exceptions and a check that was too short were produced on purpose. No unstable processor and no PC with more than 64 threads was available.

### По-русски
- **Проверка стабильности больше не прячет ошибки процессора**: сбой до начала нагрузки выглядел как «не удалось запустить», а исключение посреди вычислений роняло Volt.
- «Ядра по одному» говорит, если до части ядер очередь не дошла, а обычная проверка — если процессор был занят другими программами.

## [0.66.0-alpha.1] — 2026-12-23

### Fixed
- **Memory test: errors that come and go were dropped.** When a value was wrong, the test read it again for the report, and if it was right the second time, nothing was reported. Memory at its limit behaves exactly like that. The value that was read first now counts.
- **Memory test: "block move" compared the copy with its source** instead of with what had been written. Data damaged before the copy was wrong in both halves and passed.
- **A memory test during which the PC goes down is no longer lost.** Its state is kept on the drive every ten seconds and at every new error. At the next start Volt says how far it came and what it had found; such a run never counts as passed.

### Changed
- The result says when Windows did not let a part of the tested memory be fixed in place.

### Tested
- Both kinds of errors were produced on purpose and are reported now. The crash was tested with a note left behind as by a PC that went down, not with a real crash. The test was not run on a PC known to have faulty memory.

### По-русски
- **Тест памяти больше не пропускает мимолётные ошибки**: раньше он перечитывал неверное значение и, если во второй раз оно было верным, молчал.
- Исправлена проверка «перемещение блоков»: порчу до копирования она не замечала.
- **Если ПК упадёт посреди теста памяти, Volt скажет об этом при следующем запуске** и сохранит найденные ошибки.

## [0.65.0-alpha.1] — 2026-12-23

### Changed
- **Closing the window for the first time asks whether Volt should keep running** next to the clock. Until now the cross ended it without a word, and with it the recording of games and of the last minutes before a crash. The question comes once and can be changed in Settings; pressing the cross again simply closes.
- The notification that appeared every time the window was hidden is gone.

### По-русски
- **При первом закрытии Volt спрашивает, оставить ли его работать возле часов.** Раньше крестик молча завершал его, и игры переставали записываться. Вопрос задаётся один раз.

## [0.64.0-alpha.1] — 2026-12-23

### Fixed
- After opening Settings the entry chosen before stayed highlighted in the side bar as well.
- "Performance limit 100 %" on Home looked like a processor held back completely, but means the opposite. It is now called "Performance ceiling" and says "no limit".
- The most frequent stop codes on Crashes were cut off in a normal window.

### Changed
- Games says before the first recording that FPS and stutters need administrator rights, with a button to restart.
- The welcome card is gone. It lay below the sensors, where hardly anybody would see it, and "What happened?" at the top does its job.

### По-русски
- В боковом меню больше не подсвечиваются сразу два раздела, коды синих экранов не обрезаются.
- «Ограничение производительности 100 %» читалось наоборот. Теперь это «Потолок производительности: без ограничений».
- «Игры» сразу предупреждают, что без прав администратора FPS в записи не будет.

## [0.63.0-alpha.1] — 2026-12-23

### Added
- **Volt knows how it ended last time**: the PC went down, Windows shut down first, Volt itself crashed, or something else ended it. It notes starts and ends in `volt.log` in its data folder and compares with the logs of Windows.

### Fixed
- A recording was called "Before the crash" also when only Volt had been ended, for example in Task Manager. That is now "Before Volt stopped".
- Errors on background threads are written to `error.log` as well. A portable copy writes it to its own data folder and no longer to the user profile; the file cannot grow without limit.

### Tested
- A real Volt was killed and called it that at the next start. Another one got the messages Windows sends at shutdown and closed within 0.2 s without leaving anything behind. A crash of the PC and of Volt itself were tested on the rules only.

### По-русски
- **Volt понимает, как завершился в прошлый раз**: упал ПК, упал сам Volt, его остановили извне или Windows выключилась раньше.
- Запись «Перед сбоем» больше не появляется, если остановили только Volt.

## [0.62.0-alpha.1] — 2026-12-23

### Fixed
- **Games outside the folders of Steam, Epic and the like were not recorded.** Volt now also goes by Windows' own list of games, the one the Game Bar uses. On the development PC 44 of its 50 entries with a path lie in ordinary folders, where Volt had never looked. To keep background tools on that list from being recorded, the program needs a large visible window.
- Volt no longer asks for the right to read a program's memory just to learn its path. Programs that refuse this, as some anti-cheat protection does, could not be recognised.
- With two games open the one in front is followed.

### Changed
- Looking for games took 50 ms of processor time every five seconds and is now too short to measure. Pages nobody sees are no longer updated.

### Tested
- A made-up game in a library folder, without any hint in the settings, was recognised and recorded; 2 of 5471 frames were missing. Recognition by Windows' list was tested on the rules and by reading the real list, not by starting a real game. Games with anti-cheat were not tested.
- Against 0.45, Volt in the tray needs the same memory (about 145 MB) and processor time (a third of a percent); it writes 11 KB/s to the drive in the third minute instead of 373.

### По-русски
- **Volt не записывал игры, которые лежат не в папках Steam, Epic и других магазинов.** Теперь он узнаёт их и по списку игр самой Windows.
- Если открыты две игры, записывается та, что на экране.

## [0.61.0-alpha.1] — 2026-12-23

### Added
- **Volt notices when a game has become slower, and shows what changed then.** History by game names the day, the frame rate before and after, what the measurements point to (graphics card at a lower clock, card waiting for something else, heavier picture, …), and what changed on the PC in the same days: graphics driver, memory speed, screen, power plan, Windows and other drivers. A game that became slower within the last 30 days also appears on Home.
- It needs at least four recordings before and three after, each longer than 3 minutes, and stays silent when the difference is within the usual scatter of the game.

### Changed
- The change from the previous recording to the last one is gone: between two runs of the same game it is mostly chance.
- The rules for a game are folded.

### Tested
- Threshold chosen by simulation: over 20 recordings of an unchanged game the average FPS raises a false alarm in 1 to 4 of 100 cases, depending on the scatter; the simple rule tried first did so in up to 39. A drop of 30 % is usually noticed after three recordings, one of 20 % in a game with much scatter often only later or not at all. Real games were not available for a test, only stored made-up recordings.

### По-русски
- **Volt замечает, что игра стала работать хуже, и показывает, что изменилось в те же дни**: видеодрайвер, частота памяти, экран, план питания, Windows. Нужно хотя бы 7 записей длиннее 3 минут.

## [0.60.0-alpha.1] — 2026-12-23

### Changed
- **File recovery needs much less memory on large drives.** On a 466 GB hard disk with 6.8 million file records the peak fell from 778 MB to between 426 and 473 MB in runs directly after one another. Lists that grow to millions of entries are kept in pages instead of being copied when they grow, folder names that repeat are kept once, and files of programs (`node_modules`, `AppData`, …) are dropped as soon as their folder is known, not at the end.

### Tested
- A SATA SSD gave exactly the same numbers of files in every state, in the same time. On the hard disk other programs were writing during the runs, so its times cannot be compared, and its file counts differ slightly between runs, with the previous version as well.

### По-русски
- **Поиск удалённых файлов на больших дисках занимает почти вдвое меньше памяти**: на жёстком диске с 6,8 млн записей 426–473 МБ вместо 778.

## [0.59.0-alpha.1] — 2026-12-23

### Changed
- **File recovery is much faster on SSDs, with the same result.** To see whether a lost file still has content, Volt made 750,000 small requests on the development PC's SATA SSD. The places are now read in the order of the drive, near ones together and none twice, and the thorough search remembers which clusters it has already seen to be empty.

  | SATA SSD, 28 GB free, 94,000 files listed | 0.58 | Now |
  |---|---|---|
  | Ordinary search | 82 s | 33 s |
  | Thorough search | 176 s | 101 s |

- **On hard disks the check now gets to its end.** On a 466 GB disk it was cut off after two minutes, because Volt went back for every tiny file that lies inside the file table. These are judged while the table is read; the check takes 93 s. Reading the table of that disk (6.5 GB) still takes two and a half to three minutes and depends on the drive alone.

### Tested
- The SSD gave exactly the same numbers of whole, likely, damaged and lost files in all runs. Eleven cases on virtual disks (deleted, formatted, RAW): nothing got worse, and every file called whole was identical.

### По-русски
- **Поиск удалённых файлов на SSD стал в 2,5 раза быстрее**, 33 секунды вместо 82, а тщательный — 101 вместо 176. Результат тот же.
- На жёстком диске проверка найденного теперь доходит до конца, а не обрывается через две минуты.

## [0.58.0-alpha.1] — 2026-12-23

### Added
- **File recovery from drives that Windows cannot open** ("RAW", "You need to format the disk"). They were missing from the list. Volt first uses the spare header every NTFS, FAT32 and exFAT volume has; if that is gone as well, it reads the whole drive and works out the tables, as after formatting. All files are listed, not only deleted ones.
- A drive locked by BitLocker is called that, with the advice to unlock it, instead of being taken for a damaged one.

### Tested
- Virtual disks with 527 to 535 files, NTFS, FAT32 and exFAT, once with the header wiped and once with the spare one wiped too: every file came back with its name and folder, from a copy and from the attached disk that Windows no longer recognised. Only the headers were damaged; the file tables were intact. Drives that fail mechanically or have damaged tables were not tested, and neither was the drive list with a real RAW drive that has a letter.

### По-русски
- **Восстановление с дисков, которые Windows не открывает** (RAW, «Диск нужно отформатировать»). На пробных дисках с затёртым заголовком вернулись все файлы с именами и папками.
- Диск под BitLocker Volt называет заблокированным, а не повреждённым.

## [0.57.0-alpha.1] — 2026-12-23

### Added
- **File recovery with names also when FAT32 or exFAT was formatted with another file system.** The old folders are still there, but their cluster numbers mean nothing to the new file system. Volt now works out where the old clusters began and how large they were: a FAT folder knows its own number, and the numbers in exFAT folders are matched with the beginnings of known files. Where the old table has survived, files in several pieces come back exactly. On virtual disks with 527 files:

  | Formatted | Came back before | Now | with their own name |
  |---|---|---|---|
  | FAT32 → exFAT | 40 | 527 | 527 |
  | FAT32 → NTFS | 361 | 483 | 358 |
  | exFAT → NTFS | 341 | 446 | 212 |
  | exFAT → FAT32 | 355 | 435 | 91 |

  What is missing has been overwritten by the new file system, which writes its tables where the old folders lay.

### Tested
- Identical images were searched with 0.56 and this version: ordinary deletion and NTFS → NTFS give exactly the same. So does a real SSD with 94,000 deleted files, in the same time. Images hold fewer than 550 files on at most 1.3 GB; a real memory card was not available.

### По-русски
- **Имена возвращаются и тогда, когда флешку FAT32 или exFAT отформатировали в другую систему.** На пробном диске FAT32 → exFAT вернулись все 527 файлов с именами, раньше было 40 и без имён.

## [0.56.0-alpha.1] — 2026-12-23

### Fixed
- **No more reassurance without data.** All answers of the kind "everything is fine" were reviewed:
  - "Temperatures under load are normal" appeared even when the processor temperature was unknown. Volt now says what was not measured, and whether the graphics card had anything to do.
  - A drive whose state nobody knows was silently left out of the PC check. It is named now, and so are drives whose error counters could not be read; the summary tells how many checks are missing.
  - Hard disks no longer show "100 % life left": they have no such counter, Windows just reports 0.
  - Crackling and hitches: if Windows passes on no driver calls at all, the answer is "no answer" instead of "drivers are fine".

### Changed
- **"Hot or noisy" looks at the last half hour** instead of this second, using the background recording, so it can be asked after the game. Single peaks do not count, only what lasts 10 seconds.

### По-русски
- **Volt больше не успокаивает, если данных нет.** «Температуры в норме» он говорил, даже не зная температуры процессора, а диск с неизвестным состоянием просто пропускал.
- **«Греется или шумит» смотрит на последние полчаса**, поэтому спрашивать можно и после игры.
- У жёстких дисков больше нет выдуманного «ресурса 100 %».

## [0.55.0-alpha.1] — 2026-12-23

### Fixed
- **Drives: word, symbol and colour now agree.** The word came from Windows and the colour from Volt's own judgement, so a drive that predicts its failure could be called "Healthy" in red, inside a ring that was always green.
- An administrator is no longer told that administrator rights are missing when a drive simply reports no details.

### Changed
- Speed and Memory latency: one start button instead of two or four, and Cancel, Export and CSV appear only when there is something to cancel or save.
- Speed: the results have four columns instead of ten; range and reference value appear on pointing. The empty "Disk" score is gone, drives have their own page.
- Drivers: the table fits its page. What is wrong stands under the name of the device, unsigned drivers carry a warning sign like other problems.
- Drives: the worst delay in milliseconds since the start of Windows is gone; it says nothing about the drive. Numbers are no longer shown twice.

### По-русски
- **«Накопители» больше не противоречат себе**: диск, который сам предсказывает отказ, мог называться «Исправен», а кольцо вокруг него всегда было зелёным.
- «Скорость», «Задержки памяти» и «Драйверы» стали проще: без повторяющихся и неработающих кнопок и обрезанных столбцов.

## [0.54.0-alpha.1] — 2026-12-23

### Fixed
- **The folder map shows the space really taken.** It used to add up file lengths. Small files take whole clusters, and the lists of contents of folders take space too; both are counted now. On the system drive of the development PC the scan as administrator was 5.1 GB too low.
- **Without administrator rights a file with several names is counted once** (from 16 KB). Windows uses many of them: the Windows folder looked 9.5 GB larger than it is.

### Changed
- "What grew" starts afresh, because earlier scans held lengths and cannot be compared with the new ones.

### Tested
- Scan of the file table against the numbers of Windows: C: 423.87 GB, Windows 423.9 GB; E: 195.35 GB, Windows 195.35 GB. Explorer shows 5.3 GB more for C:, which Windows keeps in reserve and which are not files.
- Three alternating runs of the folder walk over 2.7 million files: 13.7 s before, 14.6 s now, with about 30 MB more memory. The hard disk D: and files that exist only in OneDrive were not measured.

### По-русски
- **Карта папок показывает место, которое файлы занимают на самом деле.** Раньше складывались длины файлов, и на диске C: не хватало 5 ГБ.
- Без прав администратора файл с несколькими именами больше не считается по нескольку раз: папка Windows казалась на 9,5 ГБ больше.

## [0.53.0-alpha.1] — 2026-12-23

### Fixed
- **Another kind of stutter that never happened: lost frames.** When a game leaves PresentMon no processor time for some seconds, PresentMon forgets the oldest frames, because by default it can hold only 2048 events. The hole then looks like a single frame of several seconds. Volt now gives it room for 65,536 (2 MB more memory) and a higher priority. A user of CapFrameX, which uses the same PresentMon, recently reported spikes of this size; whether the cause is the same is not known.

### Tested
- `fakegame-test.ps1 -Starve 40`: PresentMon is halted for 40 seconds while a real Volt records. 0.52 lost 962 and 888 frames and had holes of 9 seconds; this version lost 1 and 2, and its longest hole was the longest real frame.
- New bench `tools/dev/sensor-cost.ps1` after a report that reading sensors slowed a game down severely. On the development PC the cost is not distinguishable from the ordinary fluctuation. Other PCs could not be tested.

### По-русски
- **Исправлены ещё одни рывки, которых не было.** Если игра надолго занимала весь процессор, часть кадров терялась, и в записи появлялся «рывок» в несколько секунд.

## [0.52.0-alpha.1] — 2026-12-23

### Added
- **File recovery after quick formatting, with names.** Formatting writes new, empty tables but leaves the old ones lying in free space. The thorough search now finds records of an earlier NTFS file table, also under exFAT or FAT32, and earlier folders of FAT32 and exFAT. On virtual disks with about 530 files:

  | Formatted | Came back before | Now | with their own name |
  |---|---|---|---|
  | NTFS → exFAT | 46 | 535 of 535 | 535 |
  | NTFS → FAT32 | 333 | 535 of 535 | 535 |
  | NTFS → NTFS | 333 | 495 of 535 | 320 |
  | exFAT → exFAT | 365 | 515 of 527 | 445 |
  | FAT32 → FAT32 | 365 | 503 of 527 | 463 |

  Before, none had a name. The names of the main folders are lost on exFAT and FAT32 ("Folder 001"). Cards that were FAT32 or exFAT and got another file system are still searched only by content, and so are lost partitions.

### Changed
- "Also search by content" is now called "Search thoroughly, also after formatting"; it reads the free space once, as before.
- *Corrected on 2026-12-23:* this entry claimed that more deleted files come back on NTFS after new files were written (298 instead of 277). That was only a different layout of the test disk; on the same image nothing had changed.

### Tested
- The list of a real, unformatted SSD with 94,000 deleted files is exactly the same as before, in about the same time. A real formatted memory card was not available.

### По-русски
- **Восстановление после быстрого форматирования, с именами.** Если NTFS отформатировали в exFAT или FAT32, на пробном диске вернулись все 535 файлов с именами и папками, а раньше имён не было совсем. В «Восстановлении» включите «Искать тщательно».

## [0.51.0-alpha.1] — 2026-12-23

### Added
- **Crashes: sudden stops without a blue screen.** Windows notes them, but Volt did not show them. They are sorted by what Windows knows: switched off with the power button (usually a frozen PC), ended while shutting down or going to sleep, or went off without a trace, each with what to do. On the development PC there were 18 in a year next to 11 blue screens.
- **The last minute before a crash is shown with the crash**: temperatures, load and memory from the background recording, whether heat or lack of memory explains it, and a button that opens the recording. A recording is used only when it broke off together with the PC, not when just Volt had been ended.

### Tested
- Assigning recordings to crashes was tested with made-up times and the judgement with made-up data; a real crash with a recording has not happened yet.

### По-русски
- **«Сбои» показывают внезапные выключения без синего экрана**: кнопкой при зависании, при выключении или без следов, с советом для каждого случая.
- **У сбоя сразу видна последняя минута перед ним**: температуры, загрузка, память и ответ, был ли перегрев.

## [0.50.1-alpha.1] — 2026-12-23

### Fixed
- **0.50.0 lost up to a minute before a crash instead of saving it.** After the restart the background recording was turned into "Before the crash" before its log had been read, and the log was then deleted. Please update from 0.50.0.

### Tested
- New bench `tools/dev/kill-test.ps1`: a real Volt is killed and the end of its recording is compared with the clock. Lost before the end: 2.4 s with 0.49, 33.6 s with 0.50.0, and 0.5 and 1.6 s now. The test of 0.50.0 had only compared the recording with itself.

### По-русски
- **Исправлена ошибка версии 0.50.0**: из-за неё могла пропасть последняя минута перед сбоем. Теперь теряется около одной секунды.

## [0.50.0-alpha.1] — 2026-12-23

### Fixed
- **The last seconds before a blue screen or a power cut survive.** Recordings were handed to Windows every two seconds, but Windows kept them in memory for a while, so the most interesting seconds were lost. They are now written through to the drive every second in a small log, from which the recording is completed at the next start.
- **Volt writes far less to the drive.** The background recording, which is on by default, rewrote hundreds of database pages every two seconds: 543 KB/s with a full window of 30 minutes, almost 50 GB a day. Now it is 51 KB/s.
- A second Volt started next to a running one no longer marks its recording as interrupted.

### Tested
- New bench `tools/dev/powerloss-test.ps1`: a recording runs on a virtual disk, and the disk is copied sector by sector in the middle of it, which is what a power cut leaves. Before: 3.8 to 7.6 seconds lost in four cuts. Now: 0.4 to 1.2 seconds in eight. A real blue screen was not tried.

### По-русски
- **Последние секунды перед синим экраном больше не пропадают**: раньше терялось 4–8 секунд, теперь около одной.
- **Volt пишет на диск примерно в 10 раз меньше.** Фоновая запись расходовала почти 50 ГБ в сутки, теперь около 4,5 ГБ.

## [0.49.0-alpha.1] — 2026-12-23

### Fixed
- **An update survives a power loss at any moment.** For an instant there was no Volt.exe at all, and then nothing could have been started to repair it. Every file is now replaced in one step, Volt.exe last, and the new files are written through to the drive first.
- A broken connection no longer starts the download from the beginning: Volt goes on where it stopped.
- A full drive is called that instead of a network problem.

### Tested
- The replacement is cut off before every single step, and the repair as well; each time there is a program to start and it ends up whole, old or new. The power cut is simulated, a real one was not tried.

### По-русски
- **Обновление переживёт отключение света в любой момент**: раньше был миг, когда Volt.exe не было совсем.
- Если связь оборвалась, загрузка продолжается с того же места, а не с начала.
- Если на диске кончилось место, Volt так и скажет.

## [0.48.0-alpha.1] — 2026-12-23

### Fixed
- **Drive speed no longer blames a sound drive.** When another program read or wrote all the time, every run was equally slow, and Volt advised to check the slot or cable. It now measures how much others used the drive during the test, says so, and does not judge or compare such a result.

### Changed
- The black box can examine a big stutter one second after a small one instead of three, and one that falls into the saving of another no longer uses up a turn.

### По-русски
- **«Скорость дисков» больше не обвиняет исправный диск**, если во время теста им пользовалась другая программа. Volt показывает, сколько читали и писали другие, и предлагает повторить.
- Крупный рывок сразу после мелкого реже остаётся без разбора.

## [0.47.0-alpha.1] — 2026-12-23

### Fixed
- **A slow hard drive no longer stops all sensors.** Drives sometimes need seconds to report their state, and until then Volt saw neither processor nor graphics card, which left holes in recordings. Drives are now read in the background. On the development PC the longest reading took 5.1 s before and 0.17 s now, in two runs of 75 seconds each.
- Voltages without a name and the voltage of the board battery are hidden on boards the sensor library does not know: there it does not know the scale either, and a good battery appeared as 1.6 V.

### Checked
- Processor load and clock, memory, commit charge and graphics load were compared with the counters of Windows on the development PC and agree.

### По-русски
- **Медленный жёсткий диск больше не останавливает все датчики.** Раньше из-за него в записи могли появляться дыры в несколько секунд.
- Скрыты безымянные напряжения и «батарейка 1,6 В» на платах, масштаб которых неизвестен: исправная батарейка выглядела севшей.

## [0.46.0-alpha.1] — 2026-12-23

### Fixed
- **Stutters that never happened.** A game can present two pictures at once, its own and for example an overlay that changes once a second. Their frame times were thrown together, so the slow one looked like stutters of a whole second. Only the main picture counts now. Users of other frame-time tools report spikes that look like this.
- Frames drawn while the game is minimised or another window is in front no longer count, neither for FPS and 1 % low nor for stutters. A pause of three seconds or more is marked in the recording.

### Tested
- With the test game, which now draws a second picture once a second: 0.45 recorded 80 frames of more than 500 ms, this version none; the game itself had none. The game in the background was tested only by calculation, not with a real window.

### По-русски
- **Исправлено: рывки, которых не было.** Если внутри игры рисуется что-то ещё, например оверлей, Volt показывал ложные рывки по целой секунде. Теперь считается только сама игра.
- Кадры, пока игра свёрнута или вы в другом окне, больше не портят FPS и «1 % low». Такая пауза отмечена в записи.

## [0.45.0-alpha.1] — 2026-12-23

### Fixed
- **Undoing a Windows setting now brings back the state from before in these cases too:**
  - "Optimisations for windowed games": graphics settings changed later in Windows, such as Auto HDR, were lost.
  - Services: one that Volt had stopped stayed stopped until the next restart.
  - Page file: only the first of several came back, and one that had been switched off stayed on although Volt reported success.
  - Power plan: every new use added another copy of the plan. A plan that Volt created is removed again.
- Settings that already go further than Volt would (telemetry off, a menu without delay) are no longer made worse.
- The record of previous states is written to disk before anything is changed, and a damaged one is kept instead of being overwritten.

### Tested
- Every registry setting with seven different previous states, comparing the whole branch before and after, on a separate branch of the registry. Services and power plans were tested with stand-ins. Undoing the page file could not be tested, because that would change the PC.

### По-русски
- **Исправлено: отмена настроек Windows возвращала не всё.** Терялись настройки графики, изменённые позже, остановленная служба не запускалась снова, из нескольких файлов подкачки возвращался только один, копились копии плана питания.
- Volt больше не ухудшает то, что у вас уже настроено строже: например, полностью выключенную телеметрию.

## [0.44.0-alpha.1] — 2026-12-23

### Fixed
- **Cleaning temporary files could delete files that were still needed:**
  - Unpacked files keep their old date of change, so what an installer had unpacked a minute ago counted as days old. The date of creation now counts too.
  - A program running from the temporary folder lost the files next to its open ones. A folder is now cleaned as a whole or not at all: not when anything in it is new, open or running.
  - If the TEMP variable points to a whole drive or another ordinary folder, nothing there is treated as rubbish.
  - New empty folders, and folders next to the thumbnail cache, stay.

### Tested
- All of these except the TEMP variable were reproduced with the old code first. On the development PC the estimate for temporary files fell from 7012 to 6401 MB.

### По-русски
- **Исправлено: очистка временных файлов могла удалить нужное**: только что распакованные файлы установщика или часть файлов работающей программы. Теперь папка очищается целиком или не трогается совсем.
- Если переменная TEMP указывает на целый диск или обычную папку, Volt там ничего не удаляет.

## [0.43.0-alpha.1] — 2026-12-23

### Fixed
- **Blue screens could be blamed on the wrong part.**
  - Faulty memory makes the dumps name a different driver every time; that counted as evidence against "the driver". It now counts against the memory.
  - A hanging graphics driver named by a dump was listed under "Driver" instead of the graphics card.
  - Parts of Windows that merely were on the stack (win32k, tcpip, intelppm and others) and whatever ran during a hardware error are no longer named as culprits.
  - DPC_WATCHDOG_VIOLATION, BAD_POOL_CALLER and several other common codes had no suspect at all, and the 0x1000007E form used in minidumps was not recognised.
- Wrong results of a processor core were counted as memory errors.
- "The memory test passed" is said only after at least ten minutes of testing memory. Errors from before a change you marked as done no longer count.

### Tested
- Histories of PCs with a known fault. They are made up from documented codes; dumps of really faulty PCs were not available.

### По-русски
- **Исправлено: виновником синего экрана могла быть названа не та деталь.** Например, при плохой памяти подозрение падало на драйверы, а при зависании видеодрайвера — не на видеокарту.
- Части самой Windows больше не называются виновниками.
- Для частых кодов вроде DPC_WATCHDOG_VIOLATION теперь тоже есть подозреваемый и план.
- Тест памяти на несколько секунд больше не считается доказательством.

## [0.42.0-alpha.1] — 2026-12-23

### Fixed
- **The start page said "No problems found" even with a failing drive**: it never received the state of the drives. What a drive reports about itself (SMART, NVMe log, wear, unreadable data) was visible only on the Drives page. There is now one judgement for the start page, the check, the report and the Drives page, with the reasons and what to do.
- A check that could not run is listed as "not checked" instead of silently disappearing.
- **Moving a folder to another drive** no longer fails, and no longer discards the finished copy, because a virus scanner looks into a new file for a moment. A folder caught that way during the check before copying could even have stayed under a different name (".volt-old").

### Changed
- Low disk space is measured by what Windows needs, not by a share alone: 180 free GB on a large drive are no longer "low".
- Fewer false alarms about drives: high temperatures in the past and command timeouts, which cables cause, no longer count as a fault.
- New tests with PCs that have exactly one thing wrong.

### По-русски
- **Исправлено: «Главная» писала «Проблем не найдено» даже при умирающем диске.** Теперь все страницы оценивают диск одинаково, объясняют почему и говорят, что делать.
- Проверка, которая не смогла выполниться, больше не пропадает молча.
- Перенос папки на другой диск больше не срывается из-за антивируса, который на секунду заглянул в новый файл.
- «Мало места» больше не пишется про большой диск, где свободно 180 ГБ.

## [0.41.0-alpha.1] — 2026-12-23

### Fixed
- **Automatically recorded games lost their name** ("<exited>"), because it was looked up only after the game had ended. The history of a game and the comparison with its previous recording did not work for them.
- The headline about stutters could contradict the examination below it. A cause that the black box has proved now replaces the one concluded from averages everywhere.

### Changed
- The black box examines up to 30 stutters per game instead of 15, and a big stutter right after a small one is no longer skipped.
- "Waited for the drive" without a file name when Windows does not tell the file.

### Tested
- New bench `tools/dev/fakegame-test.ps1`: a game without a window is held up by a known culprit while a real Volt records it. In the last run all six examined delays were attributed correctly, among them three caused by another program. In its quiet stretches the frames after a trace was saved were no longer than usual (10 ms). A commercial game is still untested.

### По-русски
- **Исправлено: у автоматически записанных игр терялось название**, из-за этого не работали история игры и сравнение с прошлой записью.
- Вывод о рывках теперь один: доказанная причина заменяет догадку по средним значениям.
- Разбирается до 30 рывков за игру вместо 15, крупный рывок сразу после мелкого больше не пропускается.
- «Чёрный ящик» впервые проверен целиком на пробной игре с заранее известными виновниками.

## [0.40.0-alpha.1] — 2026-12-23

### Fixed
- **The graphics card stability test could not find wrong results.** The error counter was copied between buffers of different size, which Direct3D silently ignores, so it always read zero. Only a driver reset was noticed. Earlier "no errors" results for the graphics card in all versions before this one prove nothing; please repeat the check.
- Cards for which Windows reports little free video memory were passed without testing any of it.

### Added
- **Cores one by one**: tests every core alone at its highest clock, for undervolting and Curve Optimizer, and names the cores that make errors.
- If the PC goes down during a check, Volt says so after the restart, with the core that was being tested.

### Changed
- The processor check now also verifies AVX2/FMA calculations, where unstable processors usually fail first, and names the faulty core.
- Automatic checks break one bit on purpose in the processor, graphics and video memory tests and require that it is found.

### По-русски
- **Исправлена серьёзная ошибка: проверка видеокарты не могла найти неверные вычисления и ошибки видеопамяти.** Прежние результаты «ошибок нет» для видеокарты ничего не доказывают, повторите проверку.
- **Новая проверка «Ядра по одному»** для андервольта и Curve Optimizer: называет ядра, которые ошибаются.
- Если ПК выключится во время проверки, Volt после включения скажет, что именно проверялось.
- Процессор теперь проверяется и на вычислениях AVX2/FMA, где нестабильность видна раньше всего.

## [0.39.0-alpha.1] — 2026-12-23

### Changed
- **Memory test** asks one question, "Is the memory sound?", and answers it: passed or not, what to do next in order (starting with the module that runs above its rating), and how long the test still takes. The last result stays visible; settings and error details are folded away.
- The test writes and compares four words at a time and past the caches, so a pass loads the memory more densely and takes about a third less time.

### Fixed
- "Walking ones" only ever tested 8 of the 64 data lines; it now moves on with every pass and has covered all of them after eight.
- The progress bar moves steadily instead of in 24 jumps.
- New automatic check: a deliberately damaged cell must be found by every one of the six algorithms, with the right place and bit. Until now it was only checked that good memory passes.

### По-русски
- **Тест памяти** отвечает на один вопрос, «Исправна ли память?», говорит, что делать дальше по шагам, и показывает, сколько осталось.
- Тест плотнее нагружает память и проходит примерно на треть быстрее, а «бегущие единицы» теперь проверяют все биты, а не каждый восьмой.
- Доказано проверкой: испорченную ячейку находит каждый из шести алгоритмов.

## [0.38.0-alpha.1] — 2026-12-23

### Changed
- **Windows settings** has three tabs instead of seven: Settings (now including services), Startup and More (page file and maintenance).
- **Startup answers why the PC takes long to start**: how long Windows itself measured, and next to every program how much and how often it slowed the start. Programs that cost much, or do it repeatedly, are named.

### Removed
- The list of scheduled tasks: nothing could be changed there, and Windows has its own tool for it.
- "Run TRIM now": Windows does this by itself every week.

### По-русски
- В «Настройке Windows» три вкладки вместо семи.
- **«Автозагрузка» отвечает, почему ПК долго включается**: сколько это длится по замерам самой Windows и какая программа на сколько секунд это задержала.
- Убраны список задач планировщика (в нём ничего нельзя было изменить) и ручной TRIM (Windows делает его сама каждую неделю).

## [0.37.0-alpha.1] — 2026-12-23

### Changed
- The whole side bar fits on a 1366×768 screen.
- The empty Games page says what really happens: start a game, Volt records it by itself.
- One word for one thing: "recording" everywhere instead of "session" in some places. References to pages that no longer exist are corrected.
- The table in the history of a game no longer cuts off its headings.

### По-русски
- Меню целиком помещается на экране ноутбука 1366×768.
- Пустая страница «Игры» объясняет, как всё работает на самом деле: просто запустите игру.
- Везде одно слово «запись» вместо «сеанса», исправлены ссылки на разделы, которых уже нет.

## [0.36.0-alpha.1] — 2026-12-23

### Changed
- File recovery on **FAT32** (most flash drives and memory cards) is far more complete on well-filled drives. Windows removes half of a file's address when it deletes it; Volt now works the place out from the files created just before and after, and follows a large deleted folder through its scattered pieces. On the same nearly full test volume 1459 of 1466 files came back with name and folder; 0.35 managed 839. The missing seven had been written in alternating pieces, whose places FAT forgets.

### Fixed
- The recovery test put old pieces of the file system's tables back into its images, which made the FAT32 result published with 0.33 (296 of 303) look worse than it was (301 of 303).

### По-русски
- **Восстановление с флешек (FAT32)** стало намного полнее: на почти заполненном пробном диске с именами вернулись 1459 файлов из 1466, раньше 839.

## [0.35.0-alpha.1] — 2026-12-23

### Added
- **Crackling and hitches**: the measurement of driver delays now gives an answer instead of a table: which driver holds up the PC, what it is, and what to do. A driver is only blamed when long delays repeat; single ones, which nearly every PC has, are called that.

### Changed
- Memory and core latency moved behind a button in Speed.
- A device that the user has switched off is no longer counted as a problem on the Drivers page.

### По-русски
- **Треск и рывки**: вместо таблицы понятный ответ, какой драйвер задерживает ПК, что это такое и что делать. Разовые задержки, которые бывают почти у всех, виновником больше не считаются.
- Задержки памяти и ядер переехали в «Скорость».
- Устройство, которое вы сами выключили, больше не считается поломкой.

## [0.34.0-alpha.1] — 2026-12-23

### Added
- File recovery shows the result **folder by folder**; a whole folder can be ticked and saved at once. Searching by name still gives one list.
- Releases carry a **signed proof of origin** (GitHub build attestation).

### Changed
- File recovery needs far less memory on drives with millions of old records (reference drive: 1.1 GB instead of 2.3 GB) and reads a large recycle bin about three times faster.
- The window no longer freezes while a very long result is sorted or filtered.

### По-русски
- **Восстановление по папкам**: найденное открывается папка за папкой, целую папку можно вернуть сразу.
- Восстановлению нужно вдвое меньше памяти на дисках с миллионами старых записей, большая корзина читается втрое быстрее.
- У каждого выпуска есть подписанное GitHub подтверждение, что он собран из открытого кода.

## [0.33.0-alpha.1] — 2026-12-23

### Added
- **File recovery**: finds deleted files on NTFS, exFAT and FAT drives in the recycle bin, in existing shadow copies, in the records of the file system (with names and folders, also from an emptied recycle bin) and, if wanted, by content.
  - Says before the search how good the chances are: on an SSD deleted files are usually erased within seconds.
  - Every file is judged: intact, probably intact, damaged or lost. After saving, the structure of common types is checked to the end.
  - Preview of pictures and text. The searched drive is only read, and saving to it is refused.
  - Tested on virtual disks by comparing every byte: right after deleting, 324 of 324 files on NTFS, 303 of 303 on exFAT and 296 of 303 on FAT32 came back.
  - `volt-cli recover <drive or image> [target folder] [content]` does the same; `tools/dev/recovery-test.ps1` repeats the test.

### По-русски
- **Восстановление файлов**: находит удалённое в корзине, теневых копиях, записях файловой системы и по содержимому. Работает с NTFS, exFAT и FAT.
- Volt заранее говорит о шансах и честно оценивает каждый файл: целый, вероятно целый, повреждён или потерян.
- Есть предпросмотр фото и текста. Диск только читается, сохранить на него же нельзя.

## [0.32.0-alpha.1] — 2026-12-23

### Added
- **Drive speed**: the four tests of CrystalDiskMark's standard profile (large files and small pieces, many at a time and one by one), reading and writing, as MB/s, IOPS or response time. Says whether the result is normal for a drive of this kind, compares with the previous measurement and warns when the drive works unevenly.
  - Checked against Microsoft DiskSpd on the same file on an NVMe and a SATA SSD.
  - Writing is limited to two passes over the test file per run and can be turned off; Volt says how much was written.
  - Replaces the simpler drive test inside the general benchmark; `volt-cli diskspeed <folder>` does the same.

### Changed
- The update card shows what is new in Russian when Volt runs in Russian.
- The stability check stops faster on a PC that is busy with other programs.

### По-русски
- **Скорость дисков**: те же четыре теста, что в стандартном профиле CrystalDiskMark, на чтение и запись, в МБ/с, IOPS или времени отклика.
- Volt говорит, нормален ли результат для такого диска, сравнивает его с прошлым замером и предупреждает, если диск работает неровно.
- Список изменений в карточке обновления теперь на русском.

## [0.31.0-alpha.5] — 2026-12-22

### Added
- **Update with one click**: Volt downloads the new version, checks it, tries out whether it starts on this PC and restarts as the new version in the same folder. Recordings and settings are not touched; autostart and the administrator start keep working.
  - The files are replaced only after Volt has ended. If the new version does not start, the previous one comes back by itself; it can also be restored in Settings until the next update.
  - Volt asks once whether it may look for new versions daily. Without consent it goes online only when you press the button.
- **Black box**: finds out who is behind a stutter by following who waited for whom inside Windows.
  - Works by itself while a game is recorded: a long frame only saves the last seconds to a file; it is taken apart after the game. At most 15 times per game, never twice within 20 seconds, and not when less than 5 GB is free. The result is part of the recording: "Microsoft Defender: behind 8 of 11 examined stutters".
  - For ordinary programs it can be switched on in Crashes; Volt then explains windows that stop responding. Ctrl+Alt+F examines the last seconds of any program.
  - A name is given only when it explains at least half of the delay. Needs administrator rights and 64 MB of memory; a pure computation ran 1.7 % slower on the reference PC while it recorded.
  - `volt-cli blackbox` checks the recorder on delays with a known culprit.
- **What happened?** on the start page: choose the problem in plain words and get the page with the answer or a short answer right there.
- **Result after a game** as a notification: average FPS, stutters and what caused most of them.
- **Overlay page** with a live preview: choose every value (FPS, 1 % low, latency, clocks, temperatures, power, fan, memory, time …), up to eight more of any sensor, the order of the lines, one line or several, ready-made sets and warning colours. Its settings moved there from Settings.
- **What grew** (Disk space → Folder map): sizes from earlier scans of a drive are kept, and Volt shows which folders and files grew or shrank since then. Every change is listed once, where it happened.
- **Would an upgrade help?** in every game recording: the frame rate a faster graphics card or processor could reach before the other part becomes the limit. The estimate must first reproduce the recorded frame rate; with a frame cap Volt gives none.
- Automatic graphics card tuning is included but hidden: it has not been tried on enough real cards yet (`"Experimental": true` in settings.json shows it).

### Changed
- **Whole NTFS drives are read from their file table** when Volt runs as administrator. Reference PC: system SSD 9–19 s instead of 27–33 s; a small SSD takes about a second either way. Files with several names (Windows, Edge) are counted once, and NTFS's own files are visible. Read-only; folders and other file systems are scanned as before.
- **Four sections** — Home · Games · Crashes · My PC — with every tool directly below them in the side bar and Settings at the bottom.
  - *Games*: one page per recording that begins with the answer; comparing with the previous recording of the same game is one click.
  - *Crashes*: blue screens, crashed programs and programs that stopped responding on one page.
  - *Tools*: stability, memory test, graphics card, speed, latency, disk space and Windows settings are one click away; no tabs inside tabs.
  - Duplicates are gone: one memory test instead of two, cleanup is part of disk space, memory findings are part of the health check, and what limited the frame rate is shown in the recording.
- **Games are recorded automatically** (once switched on also for existing installations; can be turned off in Settings). Recordings stay on the PC.
- One accent colour for all buttons, switches and sliders.

## [0.30.0-alpha.1] — 2026-12-22

### Added
- **Causes of stutters** (Recordings → Frames): one answer for the whole recording, for example "Game was loading data: 17 of 26 stutters", with the share of every cause, advice and the worst moments. The event list shows the cause of each stutter.
  - Per-frame processor and graphics times from PresentMon tell which side made the frame long.
  - While frames are recorded, Volt samples the game and other programs five times a second: processor time, file reads, page reads. No process is opened; cost on the reference PC is about 2 % of one core with 270 processes.
  - A condition counts as a cause only if it is at least twice as common during stutters as in calm moments of the same recording; if nothing stands out, Volt says so.
  - Stutters that repeat like clockwork are pointed out.
- Older recordings are explained as far as their data allows, with a note about what is missing.

### Fixed
- Event labels no longer overlap on charts.
- A recording that stopped by itself (full disk) left frame capture running.

### Notes
- The name of the busiest other program is stored in the local database only; it is not part of HTML, JSON or CSV exports.

## [0.29.0-alpha.1] — 2026-12-22

### Added
- **Maintenance → Disk space → Helper**: recognises what fills the system drive — AI models (ComfyUI, Ollama, LM Studio, Hugging Face, Stability Matrix, GPT4All), Docker and WSL disks, page file, hibernation file, Steam games, developer caches — and offers a fitting action:
  - *Move* to another drive: every file is copied, read back and compared by SHA-256 before the original is removed; a junction keeps the old path working; can be cancelled and brought back; an interrupted move is finished or undone at the next start. System folders, folders in use and folders with links are refused.
  - *Compact* a Docker or WSL disk, *clear* unused Docker build cache, *turn off* hibernation. The page file advice uses its real peak usage.
- **Blue screens → Investigation**: suspects (memory, driver, drive, graphics card, processor, power) with evidence from stop codes, documented parameters, module ratings, running tool drivers and Volt's own tests; an ordered plan. Mark a change as done and Volt compares the quiet days with the usual gap between crashes before saying whether it helped.
- Results of the memory test are kept in the history and used by the investigation.

### Changed
- **Folder map** replaces the flat disk analysis: a real tree in which a subfolder is inside its folder, share of the parent, breadcrumbs, nested tiles, keyboard control. Lines always add up to the folder. "Long untouched" lists only the topmost folder of a branch.
- Scanning runs in parallel and is about twice as fast (reference PC, 2.6 million files: 59 → 32 s). Sparse, compressed and cloud-only files count with their size on disk.
- "Low disk space" on Overview and in the health check opens the helper.

## [0.28.0-alpha.1] — 2026-12-22

### Added
- **Stability profiles**: Quick (5 min), Full (15 min), Long (1 h), Processor, Memory and Graphics card, with one start button, live state per component and a verdict (stable, calculation errors, driver reset, temperature limit, not enough memory, stopped) with the next step. A combined check links to its recording.
- **Disk analysis** (Maintenance → Optimization): largest folders and files on a drive or in a folder, filters by size and by time without activity, drill-down and "show in Explorer". Read-only; file contents are never opened and links are not followed.
- **Task Scheduler** (Maintenance → Optimization): tasks with state, last and next run and result code, search and filters. Read-only.

### Changed
- **Health check**: filters with counters (attention, not checked, notes, OK) instead of a numeric score, and a button to the page where the finding can be handled.
- **Blue screens**: 30 days / year switch.
- **Hardware → System**: the summary is a set of cards that open the matching section; every section shows all details, so the Basic/Expert switch is gone.
- **Optimization**: settings are added to a queue with "Select" and applied together after confirmation; nothing is preselected.
- README and SPEC now describe what Volt can change on request (drivers, Windows settings, AMD graphics card tuning).

### Fixed
- If one half of a combined stability check stops early, the other half stops too instead of running on alone.
- A memory test that could not reserve any memory reports that instead of finishing without testing.

## [0.27.0-alpha.1] — 2026-12-20

### Added
- **Universal hardware reference** (offline, `Catalog` folder next to Volt.exe): 4 046 AMD/Intel processors and 2 824 graphics cards (shader units, TMU/ROP, memory type and bus, clocks, TDP, process, socket, supported memory). Exact normalized model match — suffixes (3600 vs 3600X), mobile and desktop parts are never mixed; for cards named the same with different memory, the memory size reported by the card picks the variant; otherwise nothing is shown rather than a guess. Measured values always win over reference data.
- **Basic and Expert modes** on Hardware → System. Expert adds processor topology (cores, threads, caches), memory SPD and timings through the PawnIO driver (administrator), monitor capabilities from EDID (VRR range, HDR, colour), network, audio and USB details, and a local software inventory: installed programs, processes, services, scheduled tasks, loaded libraries (shown only on this PC, never in reports).
- Sensors: per-DIMM SPD timings and temperatures, fan control percentages of graphics cards and Super I/O, storage throughput.
- Tests for catalog matching on configurations other than the reference PC (Ryzen 7000/5000/3000, mobile Ryzen, Intel 8th–13th gen, RTX 30/40, GTX 16, Radeon RX 6000).

### Fixed
- Hardware page took ~6 s to open without administrator rights: the TPM query waited 5 s for "access denied". It is skipped without rights (now ~1 s).
- Expert mode opened on "Programs" instead of the summary when the software list was ready before the hardware.

## [0.26.0-alpha.1] — 2026-12-20

### Changed
- **Sensors**: key readings first, live trend lines, device picker, search and one-click favourites. Statistics and up to four synchronised charts open on demand. Clearing the charts now persists across restarts.
- **Overview**: hardware cards above onboarding, with direct links to device readings or storage. The new toolbar keeps search, overlay and recording controls available across pages.
- **Navigation**: collapsible sidebar, refreshed light and dark palettes, compact device selection on narrow windows.

## [0.25.0-alpha.1] — 2026-12-20

### Changed
- **Settings in the Windows 11 Settings style**: one row per setting with an icon, title, short description and the control on the right; on/off switches instead of check boxes; sections General, Recording, Start and tray, Overlay, Alerts, Data, About; custom alerts folded.
- **Sessions**: every event is one line (icon, title, short message, time, severity pill, "show on charts" button) with the explanation and the next step inside; rule checks as a grid of pills.
- **Benchmark**: test categories as toggle chips; results start with a big overall score and category numbers; an empty state with a start button.
- **Latency**: empty state with a start button.
- **Disks**: each drive starts with a life ring, a health pill and the key numbers (temperature, years powered on, data written, unsafe shutdowns); health pills in the drive list.
- **Drivers**: the driver-update card is compact — status as pills (catalog, restore point, policy block, rights) with details in tooltips.
- New controls: `SettingRow`, `Switch` and `ToggleChip` styles.

## [0.24.1-alpha.1] — 2026-12-20

### Fixed
- **Crash in `atiadlxx.dll` (AMD display library)** on AMD graphics cards: the sensor library and graphics-card tuning (ADLX) called the driver library from two threads, and each ADLX open/close reset its state. All calls now go through one lock, and ADLX stays open for the whole run.
- **Sensors page was slow to open**: the table was grouped by device inside expanders, which switches off row virtualisation (all ~110 rows × 11 columns were built at once). Now a device list on the left filters a virtualised table without groups.

### Changed
- Sensors: device list with icons and counts, one-line header with search and toggle filters, fewer columns (name, current value, unit, min/avg/max); source, state and time are in the row tooltip.

## [0.24.0-alpha.1] — 2026-12-20

### Changed
- **Less text, more widgets.** New UI kit: ring gauges, status pills, expandable row cards (Windows 11 Settings style: one line with icon, title and status, details on click), stacked share bars, big-number stat tiles.
- **Health check**: score ring with counters (attention / notes / OK / not checked) and two columns of one-line rows; problems open by themselves, advice in a highlighted box inside.
- **Optimization**: each setting is one line — checkbox, title, short badges, risk and state pills; description, warning and Undo inside.
- **Overclocking → Weak link**: frame-rate limiters as a coloured share bar with a legend; findings as expandable rows.
- **Cleanup**: "can be freed" as a big number with a share bar by category; categories as compact tiles with a size bar; "what Volt never cleans" folded.
- **Stability**: four live gauges (CPU load, CPU temperature or clock, GPU load, GPU temperature) at the top; shorter introduction.
- **Blue screens**: counters (year / 30 days / program crashes) and frequent stop codes as pills; each crash is one line with the probable driver, hint and parameters inside.

## [0.23.0-alpha.1] — 2026-12-20

### Changed
- **Overview redesigned as a dashboard**: one header line with the actions (record, overlay, panel) and quick "save last minutes" chips; a single "Needs attention" card where problems and limited sensor access are chips (the yellow banner is gone); a compact welcome card; device tiles with a coloured icon badge, a large value, a load bar and a five-minute sparkline — the separate row of three charts is gone, and a click on a tile opens Sensors.
- **New palette and type**: deeper background, more contrast for cards, softer borders, Segoe UI Variable (the Windows 11 font), larger titles; colour per device (CPU blue, GPU coral, memory green, storage violet).
- Tables have a quiet header row and horizontal lines only; warning banners are softer; the recording block in the side bar has a status dot, a full-width button and a marker icon.

### Added
- `--snapshot=<dir>` (with `--snapshot-pages`, `--size`, `--theme`) renders pages to PNG off-screen without activating a window; `tools/dev/snap.ps1` uses it for design checks.

## [0.22.1-alpha.1] — 2026-12-20

### Changed
- **New logo**: a dark rounded tile with a gradient lightning bolt (cyan → violet → magenta), a soft glow and a gauge arc for monitoring; simplified bolt-only variant at 16–24 px for the tray and title bar. Drawn by `tools/dev/make_logo.py`, so it can be regenerated.

## [0.22.0-alpha.1] — 2026-12-20

### Changed
- **Navigation: 10 entries instead of 17.** Related pages became tabs of one section: **Recordings** (Sessions · Compare · Games), **Performance** (Benchmark · Latency), **Diagnostics** (Health check · Blue screens), **Hardware** (System · Disks · Drivers), **Maintenance** (Optimization · Cleanup). The side bar no longer scrolls. Search, `--page=`, links between pages and Ctrl+1…9 follow the new structure.
- **Modern look**: section header with a segmented switch; tabs inside pages with an accent underline (left-side section lists with an accent bar); side bar, lists and tables select with a soft tint of the Windows accent colour and a short accent bar instead of a solid block; larger page titles and rounder cards.

## [0.21.1-alpha.1] — 2026-12-20

### Changed
- **Portable release is now one compressed `Volt.exe`** instead of ~300 files (285 DLLs, 171 MB unpacked): the folder holds Volt.exe (72 MB), PresentMon and two small trace helpers in `amd64\`. Native libraries are unpacked to a cache on the first start. Verified: start in 1.9 s, all 112 sensors as administrator, frame capture, DPC measurement, PC report.
- `volt-cli.exe` is a separate download (`volt-cli-<version>-win-x64.zip`), also a single file.

## [0.21.0-alpha.1] — 2026-12-20

### Added
- **Overclocking page** (Tests group) with three tabs:
  - **Weak link**: memory modules from different kits, modules running above or below their rated speed, single channel, too little RAM, and what limited the frame rate in the latest game recordings (graphics card, all CPU cores, one CPU thread, video memory, system memory, other), with concrete advice; CPU overclocking guidance (PBO/Curve Optimizer, Intel power limits) — Volt deliberately does not change CPU voltages from Windows.
  - **Memory**: installed modules with the rated speed decoded from part numbers (Crucial, Micron, Samsung, SK hynix, Kingston, Corsair, G.Skill, ADATA, TeamGroup, Patriot) and a **MemTest-style RAM test** inside Windows: address, walking ones/zeros, moving inversions, random data, block move and checkerboard over most of the free memory on all cores, pages locked in RAM, flipped-bit statistics. Reference PC: 30 passes over 6.3 GB (1.1 TB checked) in 7 min 50 s, no errors.
  - **Graphics card**: AMD Radeon tuning through the driver's own ADLX interface — power limit, max GPU clock, voltage, video memory clock, undervolt and mild-overclock presets, reset to factory, step-by-step guide and a link to the GPU stress test.

## [0.20.0-alpha.1] — 2026-12-20

### Added
- **Optimization → "Security — at your own risk"**: turn off Microsoft Defender Antivirus (Tamper Protection is detected and Windows Security is opened to switch it off), Memory integrity (HVCI), virtualization-based security, SmartScreen, the UAC confirmation for administrators (UAC itself stays on) and pause Windows Update for 35 days. Never recommended, never preselected, every change reversible; states come from what Windows actually runs.
- **Always run as administrator** (Settings, on by default): the first start asks once and creates an on-demand Task Scheduler task; later starts relaunch elevated through it without a UAC prompt.
- **Drivers → Driver updates**: search the Microsoft driver catalog through the Windows Update Agent and install the selected drivers after a restore point. A policy block of Windows Update is lifted only for the operation and restored right after. A button opens the graphics vendor's driver page.

## [0.19.0-alpha.1] — 2026-12-20

### Added
- PC report includes program crashes (30 days) next to blue screens.
- Overview → Needs attention: programs that crashed inside the graphics driver in the last 30 days.

## [0.18.0-alpha.1] — 2026-12-20

### Added
- Blue screens → "Program crashes in 30 days": program crashes from the Application log grouped by program and faulting module, with a hint when the module belongs to the graphics driver.
- Health check: Windows start time (median of the last five starts, to the desktop and for startup programs) and the programs Windows itself reported as slowing the start, from the Diagnostics-Performance log (administrator). On the reference PC: 21 s + 24 s, Discord slowed 4 starts by up to 14 s.

## [0.17.0-alpha.1] — 2026-12-20

### Fixed
- Latency → Between cores: the explanation was cut off at the right edge; it now wraps and only the matrix scrolls.
- Latency → Drivers (DPC/ISR): column headers were truncated; the empty table is hidden until there are results.
- Optimization → Startup: shortcuts are shown without ".lnk" and their publisher is read from the program they point to (it was "—").

## [0.16.0-alpha.1] — 2026-12-20

### Fixed
- Blue screens: the "minidumps need administrator rights" banner never appeared, because the denied folder looked empty. Now shown when the folder cannot be listed.
- Drivers: a problem device without a name was shown as "?"; now its device id is shown without the instance part (which can be a USB serial number), e.g. `ROOT\AMDTOOLS64`.

### Added
- Blue screens: the most frequent stop codes with counts above the list.
- Drivers: search hint and wider provider column.
- Cleanup: "Largest: …" under big categories — the biggest folders inside (for browser and shader caches, the program), so 12 GB of temporary files is no longer a mystery.

### Changed
- Cleanup: a category that cannot be cleaned now (needs administrator, program running) is shown unselected.

## [0.15.0-alpha.1] — 2026-12-20

### Added
- Test that every localization key used literally in code or XAML exists in English and Russian (an audit found none missing).

### Fixed
- Starting Volt a second time opened a second copy writing to the same database. Now the running Volt is brought to the front (also from the tray) and the second start exits. A copy with another data folder (portable) and `--report=` runs are still allowed.
- The abnormal-end marker stores the owner's process id: only that process removes it, and it counts as a crash only when that process is gone.

## [0.14.0-alpha.1] — 2026-12-20

### Fixed
- Volt did not start at all when its database was damaged ("SQLite Error 26: file is not a database"). The damaged file is now kept as `volt-broken-<date>.db`, a new database is created and a banner explains what happened. After an abnormal end (detected by a `volt.running` marker) SQLite's page check also runs, so corrupt pages are caught too; normal starts skip it (337 ms on a 63 MB database).
- Damaged or wrongly typed `settings.json` was already tolerated; verified again.

### Added
- Task guide in English and Russian (`docs/GUIDE.md`, `docs/GUIDE.ru.md`): stutter in games, checking whether a change helped, shutdowns and freezes, checking a new PC, cleanup and startup, asking for help. Linked from README, F1, search and the Welcome card.

## [0.13.0-alpha.1] — 2026-12-20

### Added
- Health check: Resizable BAR / Smart Access Memory state of the graphics card (Direct3D 12 "GPU upload heap"); reported only when Windows can tell, with BIOS steps when it is off.
- Health check: "Windows is waiting for a restart" from the Windows Update and component-servicing flags (PendingFileRenameOperations is ignored as too noisy).

### Changed
- Health check cards use a masonry layout (up to three columns): short cards no longer take the height of the tallest one, so all 16 checks fit on one screen.

## [0.12.0-alpha.1] — 2026-12-20

### Added
- Benchmark → History: trend of the overall and CPU scores over saved runs with the change against the previous and the first run.

### Changed
- Trend charts label the higher point above and the lower one below, so labels no longer overlap; score trends use a scale around the values.
- Dates in benchmark, stability and compare lists are shown in local time instead of UTC.
- Games page: frame statistics are cached per recording (database migration 6). For a 4-hour recording with 1.4 million frames, reopening costs 67 ms instead of ~1.4 s and ~130 MB of memory.
- `volt-cli perf-big [seconds]` measures import, load, rules, frame statistics and report time for a synthetic long session.

## [0.11.0-alpha.1] — 2026-12-20

### Added
- Right-click any chart (sensors, sessions, compare, latency, games) → "Copy image" or "Save as PNG…" at 2× resolution.
- Rule `frozen-sensor` v1 (information): a CPU or GPU temperature, clock or power value stays exactly the same for 5 min while the matching load swings by 30+ points. Disks, boards and threshold values ("Warning/Critical Temperature") are excluded — found during a real 6.5-minute test.

### Fixed
- "Not checked" now names what is really missing: present metrics are no longer listed, and a missing configuration (for example the base clock) is named.
- `volt-cli record` stores the PC configuration in the trace, so configuration-based rules run there too.

## [0.10.0-alpha.1] — 2026-12-20

### Added
- Compare → "Save HTML…": both sessions with ranges, all comparability warnings, frame comparison and every metric in one file.
- Rule `implausible-sensor` v1: readings outside physical limits (temperature −10…125 °C, fans ≤ 12 000 RPM, load ≤ 100 %, voltage ≤ 15 V, clock ≤ 10 GHz, power ≤ 1.5 kW) mark the metric as untrustworthy.

## [0.9.0-alpha.1] — 2026-12-20

### Added
- Accessibility: read-only value fields now have screen-reader names; `tools/dev/a11y-audit.ps1` checks every page for unnamed controls (0 found).
- Sessions: filter by name, note or date and "Only with events"; advice and limits are shown once per rule instead of on every event.
- Rule `gpu-power-limit` v1 (information): GPU fully loaded at its highest power of the session with the clock at least 10 % below its best, for 10 s or more.

## [0.8.0-alpha.1] — 2026-12-20

### Added
- Direct3D 12 compute benchmark (`gpu.d3d12.fp32`): the FP32 workload through a D3D12 compute queue, next to D3D11.
- Rule `below-base-clock` v1: effective CPU clock more than 5 % below the rated base clock for at least 10 s at 80 %+ load (works without a hardware throttle flag).
- "Welcome" card on Overview with first steps (health check, recording, benchmark, all sensors, settings); can be hidden for good.

### Changed
- `gpu.fill` uses larger batches for more stable results (reference updated to 55 GPix/s).

## [0.7.0-alpha.1] — 2026-12-20

### Added
- **Game profiles** (Games page): per game choose whether to record automatically and whether to show the overlay
  (or follow Settings), plus a note for settings, mods or the driver used.
- Keyboard: Ctrl+1…Ctrl+9 open the pages of the side bar; F1 lists all shortcuts.
- Storage: keep recordings for 30/90/180/365 days or forever (older ones are deleted at start), and "Compact database".

### Fixed
- "Save last 5/30 min" stayed disabled until some other action refreshed the buttons.
- The Overview header no longer hides the background-recording buttons in narrow windows.

## [0.6.0-alpha.1] — 2026-12-20

### Added
- GPU rasterisation benchmarks: pixel fill rate (`gpu.fill`) and triangle throughput (`gpu.tris`).
- The overlay can appear automatically while a detected game runs and hide when it closes.
- The HTML session report includes frame statistics (average FPS, lows, percentiles, stutters) when frames were recorded.
- **Displays** in System (model from EDID, current mode, available refresh rates) and a health check that warns when a
  monitor runs below the highest refresh rate it supports at the current resolution (the common "still at 60 Hz" case).

## [0.5.0-alpha.1] — 2026-12-20

### Added
- **Start with Windows** minimised to the tray: per-user, or with all sensors through an elevated Task Scheduler
  logon task (one UAC prompt to set up).
- **Overlay settings**: corner, size, background opacity and a frame-time graph of the last 4 seconds.
- **My alerts**: notify when any sensor stays above or below a value for N seconds.
- **Change history** (System → Change history): Volt records the configuration at start when it changed and lists
  BIOS, memory, GPU and driver, disk, Windows and driver changes over time together with installed Windows updates.

- **Stability → Everything at once**: CPU + memory and GPU + video memory together with a recording that opens when
  the tests end — a combined check of power supply, cooling and stability.

### Fixed
- The GPU stress test now reports its end immediately; releasing gigabytes of video memory no longer blocks the UI.
- Frame-rate and ping metrics are no longer reported as "measurement gaps" when no game runs or no host is set.
- Frame capture received no frames after Volt had been killed: stale PresentMon ETW sessions are now stopped.

## [0.4.0-alpha.1] — 2026-12-20

### Added
- **Games page**: every recording with frame times grouped by game — average FPS, 1 % / 0.1 % low, stutters per minute,
  trend over time and *Compare with the previous one*.
- **Frame comparison** on the Compare page: FPS, lows, percentiles and stutters for A and B with "better/worse"
  marks (changes under 3 % are treated as noise) and a frame-time distribution chart.
- **Drive self-test**: start short or extended tests (SATA SMART, NVMe Device Self-test) and read progress and the
  last result with power-on hours from the drive's own log.
- **Search palette** (Ctrl+K / Ctrl+F): pages, sensors (with localised kinds), optimisation settings and actions.
- **PC report**: one HTML file with configuration, health check, disks and self-tests, blue screens, the latest
  benchmark, recent recordings and changes made through Volt; also `Volt.exe --report=<file>`.
- **Needs attention** strip on Overview from a background health check, with links to the right page.
- Demo sessions now include synthetic frame times.

### Fixed
- Plan names with symbols such as ™ are read through the power API instead of the console output.
- Names for stop codes 0xA0, 0x13A and others.

## [0.3.0-alpha.1] — 2026-12-20

### Added
- **Optimization page**: reversible Windows settings (games, power, interface, privacy) with recommended defaults,
  risk labels and "after restart" marks; safe services list (start type change, journaled); startup programs switched
  like Task Manager; page file configuration with a size recommendation from the recorded peak commit charge;
  maintenance (restore point, SSD TRIM, component cleanup, DNS flush, Explorer restart); undo per setting and
  *Undo all*; a restore point is created before applying when possible.

### Fixed
- The health check reported a per-drive "system managed" page file as manually sized.

## [0.2.0-alpha.1] — 2026-12-20

Large feature release: Volt now covers frame times, latency, GPU, crashes, disks, configuration checks and cleanup.

### Added
- **Redesign**: grouped navigation (Monitoring / Tests / System), tabs instead of long pages (System sections,
  session Events/Charts/Frames, Benchmark Results/History/Community/Method, Stability CPU/GPU), denser Overview dashboard.
- **Frame times** through Intel PresentMon while recording: FPS / frame time / GPU busy / display latency as sensors,
  every frame stored, average FPS, 1 % and 0.1 % low, stutter events (`frame-stutter` v1), Frames tab.
- **In-game overlay** (Ctrl+Alt+O) and **second-screen panel** with large tiles.
- **Latency page**: memory/cache latency curve with L1/L2/L3 marks, core-to-core latency matrix,
  **DPC/ISR latency per driver** through the kernel ETW provider (administrator).
- **GPU**: Direct3D 11 compute benchmarks (FP32, VRAM bandwidth, PCIe upload/download) and a **GPU compute + VRAM
  stability test** that compares every pass bit for bit.
- **Applications benchmark**: zlib compression/decompression, AES-256-GCM, SHA-256, sorting, ray tracing.
- **Health check**: memory below rated speed (XMP/EXPO), single channel / same channel, mixed kits, GPU PCIe link,
  HAGS, Game Mode, power plan, free space, page file, device problems, unsigned drivers, GPU driver age, temperatures.
- **Disks page**: NVMe health log, SATA SMART table with thresholds, Windows reliability counters, problem summary.
- **Blue screens page**: stop codes from the Windows log and minidumps with the probable driver and hints.
- **Cleanup** with analysis and preview before anything is deleted (temp files, error reports, thumbnail, browser and
  shader caches, old update downloads, Recycle Bin). Never the registry, Prefetch, cookies, passwords or history.
- **Rolling background recording** (10–120 min) that becomes a "Before the crash" session after an unexpected exit;
  *Save last 5/30 min* buttons.
- **Automatic game recording** for games from Steam, Epic, GOG, Xbox, EA, Ubisoft, Battle.net, Riot or a custom list.
- **Tray icon** with CPU temperature, alerts for high temperatures, WHEA errors, driver resets and disk warnings;
  optional close to tray.
- Rules `cpu-perf-limit` v1, `temp-high` v1, `network-loss` v1; optional ping/jitter/loss sensor.
- Driver differences (changed, added, removed) between compared sessions; battery wear in System.
- CSV export of sessions; **volt-cli** with `record`, `serve` (Prometheus on 127.0.0.1), `bench`, `latency`,
  `stress`, `gpustress`, `dpc`, `disks`, `crash`.
- *Check for updates* and *Community* benchmark comparison — online only on a button press; sharing opens a
  pre-filled GitHub issue that the user submits.

### Changed
- Volt Score references extended with the new CPU and GPU tests (reference PC unchanged).
- The test project targets `net10.0-windows`.

## [0.1.0-alpha.1] — 2026-12-20

First public alpha.

### Added
- Overview with live CPU, GPU, memory and disk state and one-button recording.
- System inventory: CPU caches and instruction sets, board and BIOS, memory modules with configured speed,
  GPUs and VRAM with driver versions, disks and volumes, Windows build, Secure Boot/VBS/HVCI, peripherals,
  hardware events from the Windows System log. Copy as text, save as HTML.
- Drivers page: installed drivers with provider, version, date and signature; devices with problem codes.
- Sensors page: all metrics with current/min/avg/max, unit, source, state, last value time; search,
  favourites, up to four synchronised charts.
- Session recording to SQLite in batches (every 2 s), crash recovery (interrupted sessions keep their data),
  automatic stop on low disk space without touching earlier sessions, sleep shown as a gap.
- Deterministic diagnostic rules: `thermal-throttle`, `commit-high`, `disk-health`, `data-gap` (all v1) and
  Windows hardware events on the session timeline; "Not checked" when required data is missing.
- Markers during recording (Ctrl+M, global Ctrl+Alt+M).
- Comparison of two sessions over independent intervals with warnings about non-comparable runs.
- Self-contained HTML report and versioned JSON export with preview; JSON import and replay.
- Benchmark (method v1): CPU integer and floating point, SIMD FMA, memory bandwidth and latency, L1/L2/L3,
  disk sequential and 4K random; Volt Score (formula v1); history.
- Stability test for CPU and RAM with result verification, time and temperature limits.
- Russian and English UI, light and dark theme, compact navigation for small windows.
- `Volt.Probe` console tool for sensor coverage reports, benchmarks and stress runs.

### Known limitations
- Without administrator rights and the PawnIO driver, CPU temperature, power, voltages and motherboard fans
  are not available, so `thermal-throttle` is usually *Not checked* on desktops.
- Verified only on one configuration so far (AMD Ryzen 5 3600 + Radeon RX 6700 XT). Intel CPUs and NVIDIA GPUs
  are untested and therefore not declared supported.
- Releases are not code-signed yet; SmartScreen may warn.

[0.1.0-alpha.1]: ../../releases/tag/v0.1.0-alpha.1
