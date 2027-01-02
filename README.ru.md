<p align="center"><img src="docs/logo.png" width="104" alt="Логотип Volt"></p>

<h1 align="center">Volt</h1>

<p align="center">
  <b>Узнайте, почему ПК тормозит, греется или падает, и помогло ли то, что вы изменили.</b><br>
  Бесплатная диагностика железа для Windows 11 с открытым кодом. Без рекламы, аккаунтов и телеметрии.
</p>

<p align="center">
  <a href="../../releases"><b>⬇ Скачать</b></a> &nbsp;·&nbsp;
  <a href="https://tort1k558.github.io/volt/ru/">Сайт</a> &nbsp;·&nbsp;
  <a href="docs/GUIDE.ru.md">Как сделать…?</a> &nbsp;·&nbsp;
  <a href="docs/FEATURES.ru.md">Все возможности</a> &nbsp;·&nbsp;
  <a href="docs/CHANGES-ON-YOUR-PC.ru.md">Что он меняет на ПК</a> &nbsp;·&nbsp;
  <a href="README.md">English</a>
</p>

<p align="center">
  <a href="../../actions/workflows/ci.yml"><img alt="CI" src="../../actions/workflows/ci.yml/badge.svg"></a>
  <a href="../../releases"><img alt="Release" src="https://img.shields.io/github/v/release/Tort1k558/volt?include_prereleases&label=release&color=8b5cf6"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows%2011-x64-0b5cc4">
  <img alt="License: MPL-2.0" src="https://img.shields.io/badge/license-MPL--2.0-1e8a47">
</p>

![Обзор: процессор, видеокарта, память и накопители](docs/screenshots/overview-ru.png)

## Что это и зачем

Обычные утилиты показывают десятки чисел, а выводы оставляют вам. **Volt отвечает на вопрос «что случилось?»**: записывает, что происходило, называет вероятную причину, советует, что сделать, и прямо говорит, чего он доказать не может.

| Что случилось | Что сделает Volt |
|---|---|
| [Игра дёргается](https://tort1k558.github.io/volt/ru/game-stutters/) | Запишет игру и назовёт причину: видеопамять, другая программа, подгрузка, частоты |
| [Синий экран, ПК гаснет](https://tort1k558.github.io/volt/ru/blue-screen/) | Назовёт главного подозреваемого и даст план по шагам |
| [Пропали файлы](https://tort1k558.github.io/volt/ru/recover-deleted-files/) | Найдёт удалённое и покажет до сохранения, что цело |
| [Кончилось место](https://tort1k558.github.io/volt/ru/disk-full/) | Покажет, что его заняло, и поможет убрать или перенести |
| [Греется или шумит](https://tort1k558.github.io/volt/ru/overheating/) | Скажет, нормальны ли температуры |
| [ПК тормозит](https://tort1k558.github.io/volt/ru/slow-pc/) | Назовёт причину: программу, память, диск или драйвер |
| [Нет звука, треск](https://tort1k558.github.io/volt/ru/no-sound/) | Найдёт, где звук обрывается и какой драйвер мешает |
| [Подозрительная флешка](https://tort1k558.github.io/volt/ru/fake-usb-stick/) | Проверит, настоящий ли у неё объём |

Ссылки ведут на короткие инструкции, которые помогут и без Volt.

**Ещё он ответит,** [не умирает ли диск](https://tort1k558.github.io/volt/ru/is-my-drive-dying/), почему [медленно копируются файлы](https://tort1k558.github.io/volt/ru/copying-is-slow/), почему [ПК гаснет в играх](https://tort1k558.github.io/volt/ru/pc-turns-off-while-gaming/), почему [программа не запускается из-за DLL](https://tort1k558.github.io/volt/ru/blue-screen/#dll), почему лагает интернет или [не открываются сайты](https://tort1k558.github.io/volt/ru/pages-do-not-open/), почему [вас не слышно](https://tort1k558.github.io/volt/ru/microphone-not-working/), почему [не ставится обновление Windows](https://tort1k558.github.io/volt/ru/windows-update-fails/), почему ПК долго включается, [не засыпает или просыпается сам](https://tort1k558.github.io/volt/ru/pc-does-not-sleep/), [чем занята память, если не программами](https://tort1k558.github.io/volt/ru/memory-full-no-program/), [какой драйвер нужен неизвестному устройству](https://tort1k558.github.io/volt/ru/unknown-device-driver/), какая программа держит файл или флешку, какое USB-устройство само отключается и где документ, который вы не сохранили. → [Как сделать…?](docs/GUIDE.ru.md)

<table>
  <tr>
    <td width="50%"><a href="docs/screenshots/crashes-ru.png"><img src="docs/screenshots/crashes-ru.png" alt="Синие экраны"></a><br><b>Синие экраны</b><br>Что это был за сбой, что делать дальше и можно ли пользоваться ПК.</td>
    <td width="50%"><a href="docs/screenshots/stutters-ru.png"><img src="docs/screenshots/stutters-ru.png" alt="Рывки в играх"></a><br><b>Рывки в играх</b><br>Одна фраза после игры: было ли плавно, что мешало и что делать.</td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/screenshots/recovery-ru.png"><img src="docs/screenshots/recovery-ru.png" alt="Удалённые файлы"></a><br><b>Удалённые файлы</b><br>NTFS, exFAT, FAT32, после форматирования и на дисках RAW. Диск только читается.</td>
    <td width="50%"><a href="docs/screenshots/space-ru.png"><img src="docs/screenshots/space-ru.png" alt="Место на диске"></a><br><b>Место на диске</b><br>Дерево папок, помощник и перенос с проверкой каждого файла.</td>
  </tr>
  <tr>
    <td width="50%"><a href="docs/screenshots/compare-ru.png"><img src="docs/screenshots/compare-ru.png" alt="До и после"></a><br><b>До и после</b><br>Помог ли новый кулер, драйвер или настройка.</td>
    <td width="50%"><a href="docs/screenshots/stress-ru.png"><img src="docs/screenshots/stress-ru.png" alt="Стабильность"></a><br><b>Стабильность</b><br>Нагрузка с проверкой результатов и понятный итог.</td>
  </tr>
</table>

**А ещё:** тест памяти, оверлей с FPS, датчики, скорость дисков теми же тестами, что в CrystalDiskMark, самотесты накопителей, обновление драйверов, настройка видеокарт AMD, обратимые настройки Windows, `volt-cli`. → [Все возможности](docs/FEATURES.ru.md)

## Как начать

1. Скачайте `Volt-<версия>-win-x64.zip` со страницы [выпусков](../../releases).
2. Распакуйте куда угодно и запустите `Volt.exe`. Установщика нет, .NET ставить не нужно. Дальше Volt обновляется сам, одной кнопкой.
3. Хотите просто посмотреть? «Игры → Загрузить демо-записи» добавит две готовые записи.

**Windows может предупредить о неизвестном издателе:** выпуски пока не подписаны. Каждый выпуск собирается [публично на GitHub Actions](../../actions) из этого кода, к нему приложена контрольная сумма SHA-256.

**Права администратора необязательны.** Volt спрашивает о них один раз, на своей первой странице: они нужны части датчиков, сведениям о дисках и системным настройкам. Если отказаться, остальное работает. Для температуры и напряжений процессора нужен ещё отдельный драйвер [PawnIO](https://pawnio.eu). На ПК с процессором ARM (Snapdragon) Volt тоже запускается, но этих показателей там не будет.

## Можно ли ему доверять

- **Сам он ничего не меняет.** Настройки, драйверы и параметры видеокарты применяются только после вашего выбора и подтверждения. Настройки Windows можно отменить по журналу.
- **Происхождение можно проверить.** GitHub подписывает каждый выпуск: `gh attestation verify Volt-<версия>-win-x64.zip --repo Tort1k558/volt` подтверждает, что он собран из этого кода. Скачивайте Volt только со страницы выпусков.
- **Работает без интернета.** В сеть Volt выходит только по вашей просьбе или с вашего согласия: проверить обновления, найти драйверы, загрузить результаты сообщества, пинговать указанный вами адрес или измерить связь по кнопке «Проблемы с интернетом». Серийные номера он не читает, а ваше имя и имя ПК из отчётов вырезает.
- **Не гадает.** Недоступное значение показано как «нет прав» или «не поддерживается», а не нулём. [Правила диагностики](docs/DIAGNOSTICS.ru.md) и [методика бенчмарка](docs/BENCHMARKS.md) открыты.
- **Он написан с помощью ИИ.** Код открыт, при каждом изменении запускаются автоматические тесты. Судите по тому, что можно проверить.
- **Это бета-версия.** Пока её проверяли в основном на одном ПК (Ryzen 5 3600, Radeon RX 6700 XT). Особенно нужны отчёты с Intel и NVIDIA.

## Как помочь проекту

- ⭐ **Поставьте звезду**, чтобы проект нашли другие.
- 🖥 **Расскажите, [как Volt работает на вашем ПК](../../issues/new?template=hardware_report.yml)**, особенно если у вас Intel, NVIDIA или ноутбук. Это около трёх минут и сейчас самая полезная помощь.
- 🐞 **Что-то не так?** В Volt: «Настройки → Сообщить о проблеме» или [здесь](../../issues/new?template=bug_report.yml). Для начала хватит одного предложения.
- 💬 **Вопросы и идеи** ждём в [обсуждениях](../../discussions).
- 🛠 **Помогите кодом:** [сборка из исходников](docs/BUILDING.md), [правила участия](CONTRIBUTING.md).

## Планы

- **Потом** — лимиты процессора PPT/TDC/EDC, версия AGESA, ресурс SSD (TBW), тесты видеокарты на Vulkan и D3D12.
- **1.0** — подписанные выпуски и список совместимости по отчётам пользователей.

## Лицензия

[Mozilla Public License 2.0](LICENSE). Сторонние компоненты: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Volt не связан с производителями железа и другими программами диагностики.
