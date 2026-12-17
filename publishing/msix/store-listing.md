# Microsoft Store submission profile

Everything Partner Center asks for that is **not** per-language listing copy. The copy itself lives in
`publishing/msix/listing/` - one plain-text deck per listing language, plus the shared rows, the search terms and
the forbidden-term list. See `publishing/msix/listing/README.md`, and `STORE_PUBLISHING.md` for the build and
import flow. Do not restate listing copy here: two sources of truth is how a corrected claim survives
in the live listing.

## Submission profile

- Product name (Store title, matches the reserved app name): `Streams Player`
- In-app / documentation wordmark (unchanged): `STREAMS Player`
- Publisher display name: `SerZhyAle`
- Primary category: `Entertainment`
- Optional secondary category: `Music`
- Device family: Windows Desktop, x64
- Minimum OS: Windows 10 version 1809 (`10.0.17763.0`)
- Price: Free
- License: MIT
- Website: `https://serzhyale.github.io/StreamsPlayer/`
- Support: `https://serzhyale.github.io/StreamsPlayer/support.html`
- Support email: `sza@ukr.net`
- Privacy policy: `https://serzhyale.github.io/StreamsPlayer/privacy.html`
- Source: `https://github.com/SerZhyAle/StreamsPlayer`

## Listing languages

Thirteen, matching the interface: `en-us`, `ru`, `uk`, `de`, `it`, `es`, `fr`, `pt-br`, `zh-hans`,
`hi`, `bn`, `ar`, `ur`. The list is not maintained here either - it comes from the
`InterfaceLanguages` registry in `StreamsPlayer.Core`, which every tool reads.

Each language needs a description **and** at least one screenshot to leave Incomplete.
`assets/store/app-<listing-code>.png` holds one real capture per language, produced by
`tools/store/capture-store-screenshots.ps1`. It is the lead screenshot (`DesktopScreenshot1`): the
catalog as a grid of video channels, each tile a recent frame from its stream. The same capture is the
site's lead screenshot, via `tools/site/export-site-screenshots.ps1`.

## What's new

Leave blank for a first submission. For an update, replace the version and keep the text within 1,500
characters. Written per submission, in the same three languages the release notes use elsewhere
(English, Russian, Ukrainian) - the ten machine-translated languages get the English text, because a
release note is dated prose nobody proofreads twice. Partner Center copies the previous submission's text forward
in every language, so a text left alone names an older version (STORE_PUBLISHING.md, Phase 7). The Store package
puts only `StreamsPlayer.exe` on the PATH (publishing/msix/README.md, "The console companion"), so a line about
`StreamsPlayerCli.exe` names the channels that install it: the zip, the installer and winget.

```text
Version REPLACE_VERSION

- REPLACE_USER_VISIBLE_CHANGE
- REPLACE_USER_VISIBLE_CHANGE
```

```text
Версия REPLACE_VERSION

- REPLACE_USER_VISIBLE_CHANGE
- REPLACE_USER_VISIBLE_CHANGE
```

```text
Версія REPLACE_VERSION

- REPLACE_USER_VISIBLE_CHANGE
- REPLACE_USER_VISIBLE_CHANGE
```

### Prepared for 26.1217.1751

The package with the TV guide window, the radio tray controls, the video picture controls and the sleep timer, library
backup and restore, and the fixes of the release audit of 2026-12-17. The three blocks below are the files
`publishing/msix/listing/release-notes/26.1217.1751.*.txt`.

```text
Version 26.1217.1751

- TV guide in its own window: programme data from several schedule sources, matched to your channels.
- Radio in the notification area: minimise the player and stop, resume or switch from the tray menu.
- Video: aspect ratio, deinterlacing and other picture controls, stream statistics and a sleep timer.
- Back up your library to one file and restore it on another computer, with a preview before anything changes.
- Playlists keep more channel attributes, and a channel can carry its own User-Agent and Referer.
- External control: one table shows which commands each of your devices may run.
- A video window no longer flashes white when it opens, and a command line start is handed to the running player.
```

```text
Версия 26.1217.1751

- Телепрограмма в отдельном окне: данные из нескольких источников расписания, сопоставленные с вашими каналами.
- Радио в области уведомлений: сверните плеер и останавливайте, возобновляйте и переключайте станции из меню значка.
- Видео: соотношение сторон, деинтерлейсинг и другие настройки картинки, статистика потока и таймер сна.
- Резервная копия библиотеки в один файл и восстановление на другом компьютере, с предпросмотром до любых изменений.
- Плейлисты сохраняют больше атрибутов каналов, а у канала могут быть свои User-Agent и Referer.
- Внешнее управление: одна таблица показывает, какие команды разрешены каждому вашему устройству.
- Окно видео больше не мигает белым при открытии, а запуск из командной строки передаётся уже работающему плееру.
```

```text
Версія 26.1217.1751

- Телепрограма в окремому вікні: дані з кількох джерел розкладу, зіставлені з вашими каналами.
- Радіо в області сповіщень: згорніть плеєр і зупиняйте, відновлюйте та перемикайте станції з меню значка.
- Відео: співвідношення сторін, деінтерлейсинг та інші налаштування зображення, статистика потоку й таймер сну.
- Резервна копія бібліотеки в один файл і відновлення на іншому комп'ютері, з переглядом до будь-яких змін.
- Плейлисти зберігають більше атрибутів каналів, а канал може мати власні User-Agent і Referer.
- Зовнішнє керування: одна таблиця показує, які команди дозволені кожному вашому пристрою.
- Вікно відео більше не блимає білим під час відкриття, а запуск із командного рядка передається вже запущеному плеєру.
```

### Prepared for 26.1213.0121

The package that rebuilds Settings and the smaller windows on the shared interface kit, adds the first-run choices and the
device commands of External control, and repairs what the release audit of 2026-12-13 found. Every gate ran. The three
blocks below are the files `publishing/msix/listing/release-notes/26.1213.0121.*.txt`.

```text
Version 26.1213.0121

- Settings are rebuilt: a list of pages on the left, a search that finds any option, and groups you can fold. The smaller windows share the same look.
- On the first start you choose where the channel list comes from and which topics you like; your topics come first in the catalog.
- External control does more: your other devices can also set this PC's volume, control media, show a notification, take a screenshot, lock the screen, or put the PC to sleep. Each kind of command is allowed separately, and a countdown that anyone at the PC can cancel runs before power commands.
- Signing in to your exchange account needs only a login and a password, and "won't connect" is explained step by step.
- Reports to support show what will be sent before anything leaves the PC.
- Ctrl+F jumps to the search, and windows stay sharp on displays with different scaling.
- New command line verbs for the device and the window; a repeated option is now refused.
- Fixed: the My broadcasts window opens again, recording works in the window of an incoming audio broadcast, and a renamed collection keeps its new name.
```

```text
Версия 26.1213.0121

- Настройки переделаны: список страниц слева, поиск по любой опции и сворачиваемые группы. Небольшие окна выглядят так же.
- При первом запуске вы выбираете, откуда взять список каналов и какие темы вам нравятся; в каталоге они идут первыми.
- Внешнее управление умеет больше: другие ваши устройства могут менять громкость этого компьютера, управлять медиа, показывать уведомление, делать снимок экрана, блокировать экран и усыплять компьютер. Каждый вид команд разрешается отдельно, а перед командами питания идёт отсчёт, который может отменить любой, кто сидит за компьютером.
- Для входа в учётную запись обмена нужны только логин и пароль, а причина «не подключается» объясняется по шагам.
- Отчёт в поддержку сначала показывает, что будет отправлено.
- Ctrl+F переходит к поиску, а окна остаются чёткими на экранах с разным масштабом.
- Новые команды командной строки для устройства и окна; повторённая опция теперь отклоняется.
- Исправлено: окно «Мои трансляции» снова открывается, запись работает в окне входящей звуковой трансляции, а переименованная коллекция сохраняет новое имя.
```

```text
Версія 26.1213.0121

- Налаштування перероблено: список сторінок ліворуч, пошук будь-якої опції та групи, які можна згорнути. Невеликі вікна мають такий самий вигляд.
- Під час першого запуску ви обираєте, звідки взяти список каналів і які теми вам подобаються; у каталозі вони йдуть першими.
- Зовнішнє керування вміє більше: інші ваші пристрої можуть змінювати гучність цього комп’ютера, керувати медіа, показувати сповіщення, робити знімок екрана, блокувати екран і присипляти комп’ютер. Кожен вид команд дозволяється окремо, а перед командами живлення йде відлік, який може скасувати кожен, хто сидить за комп’ютером.
- Для входу до облікового запису обміну потрібні лише логін і пароль, а причина «не підключається» пояснюється крок за кроком.
- Звіт до підтримки спершу показує, що буде надіслано.
- Ctrl+F переходить до пошуку, а вікна залишаються чіткими на екранах з різним масштабом.
- Нові команди командного рядка для пристрою та вікна; повторена опція тепер відхиляється.
- Виправлено: вікно «Мої трансляції» знову відкривається, запис працює у вікні вхідної звукової трансляції, а перейменована колекція зберігає нову назву.
```

### Prepared for 26.1127.1125

The package that adds control from the account's other devices with the External control window, the `broadcast start` and
`broadcast stop` commands, the untrusted-certificate verdict and the command-line fixes of the 26.1117 audit. Published
without the smoke, audit and test gates on the owner's decision (`release-verdicts/26.1127.1125.waiver.json`). The three
blocks below are the files `msix/listing/release-notes/26.1127.1125.*.txt`.

```text
Version 26.1127.1125

- Control StreamsPlayer from your other devices through your own exchange server: show it, play, pause, resume and stop streams, set the volume and close it. Off until you turn it on.
- The new External control window chooses which devices may send commands, which kinds run at once or ask you first, and lists recent requests.
- Scripts can start and stop a broadcast of the microphone, system sound, screen or camera. StreamsPlayerCli.exe, installed by the zip, the installer and winget, has the commands broadcast start and broadcast stop.
- A stream whose security certificate this computer does not trust now says so at once instead of retrying.
- Settings: an unavailable option says why, a narrow window moves the pages into a menu, and About links to support and downloads.
- Fixed: commands sent while the app is still loading answer "busy", a failed command no longer reports success, and a setting that cannot be saved switches back.
- Logs hide the access tokens of local broadcast links.
- The offline help (F1) has a page on External control.
```

```text
Версия 26.1127.1125

- Управляйте StreamsPlayer с других своих устройств через собственный сервер обмена: показать окно, воспроизвести, поставить на паузу, продолжить и остановить трансляцию, задать громкость и закрыть программу. Выключено, пока вы не включите.
- Новое окно «Внешнее управление»: какие устройства могут присылать команды, какие выполняются сразу, а какие сначала спрашивают вас, и список последних запросов.
- Скрипты могут запускать и останавливать трансляцию микрофона, звука системы, экрана или камеры. В StreamsPlayerCli.exe, который ставят zip, установщик и winget, появились команды broadcast start и broadcast stop.
- Если компьютер не доверяет сертификату безопасности трансляции, программа сразу говорит об этом и не повторяет попытки.
- Настройки: недоступная опция объясняет причину, в узком окне страницы уходят в меню, а в «О программе» есть ссылки на поддержку и загрузки.
- Исправлено: команды во время загрузки программы отвечают «занято», неудачная команда больше не сообщает об успехе, а настройка, которую не удалось сохранить, возвращается назад.
- В журналах скрыты ключи доступа локальных ссылок трансляций.
- Во встроенной справке (F1) есть страница о внешнем управлении.
```

```text
Версія 26.1127.1125

- Керуйте StreamsPlayer з інших своїх пристроїв через власний сервер обміну: показати вікно, відтворити, поставити на паузу, продовжити й зупинити потік, задати гучність і закрити програму. Вимкнено, доки ви не ввімкнете.
- Нове вікно «Зовнішнє керування»: які пристрої можуть надсилати команди, які виконуються одразу, а які спершу питають вас, і перелік останніх запитів.
- Скрипти можуть запускати й зупиняти трансляцію мікрофона, звуку системи, екрана або камери. У StreamsPlayerCli.exe, який встановлюють zip, інсталятор і winget, з’явилися команди broadcast start і broadcast stop.
- Якщо комп’ютер не довіряє сертифікату безпеки потоку, програма одразу про це каже й не повторює спроби.
- Налаштування: недоступна опція пояснює причину, у вузькому вікні сторінки переходять до меню, а в «Про програму» є посилання на підтримку й завантаження.
- Виправлено: команди під час завантаження програми відповідають «зайнято», невдала команда більше не повідомляє про успіх, а налаштування, яке не вдалося зберегти, повертається назад.
- У журналах приховано ключі доступу локальних посилань трансляцій.
- У вбудованій довідці (F1) є сторінка про зовнішнє керування.
```

### Prepared for 26.1117.1838

Supersedes nothing: 26.1112.1622 is prepared below. This is the package that adds the command line for scripts and other
programs with its console companion and the "Commands from other programs" settings group, the pinned section's state
triangle and the exchange page's explanation for a peer that cannot send protected content yet. The three blocks below are
the files `msix/listing/release-notes/26.1117.1838.*.txt`.

```text
Version 26.1117.1838

- Scripts, shortcuts and other programs can give StreamsPlayer commands: show and close it, play, pause, resume and stop streams, set the volume, add a stream to your list and ask about its state. A command goes to the running copy and never opens a dialog.
- StreamsPlayerCli.exe, a console companion installed beside the app, prints to a pipe and returns an exit code. StreamsPlayerCli.exe commands lists every command.
- Settings has a "Commands from other programs" group. Commands that read or write your data, such as listing what plays now or recording into a folder, are refused until you turn its switch on. The switch is off by default and only you can change it.
- The header of the pinned channels section shows a triangle that points down while the section is open and right while it is collapsed.
- When the device that has the content cannot send it protected yet, the exchange server page explains why nothing from it comes through.
- A broadcast you stopped can no longer switch back to "playing" afterwards.
- The offline help (F1) describes the new settings group.
```

```text
Версия 26.1117.1838

- Скрипты, ярлыки и другие программы могут давать StreamsPlayer команды: показать и закрыть его, воспроизвести, поставить на паузу, продолжить и остановить трансляцию, задать громкость, добавить трансляцию в ваш список и узнать состояние. Команда идёт в уже запущенную копию и никогда не открывает диалог.
- Консольный помощник StreamsPlayerCli.exe устанавливается рядом с приложением, пишет в канал и возвращает код выхода. «StreamsPlayerCli.exe commands» перечисляет все команды.
- В «Настройках» появилась группа «Команды от других программ». Команды, которые читают или пишут ваши данные, например список того, что играет сейчас, или запись в папку, отклоняются, пока вы не включите её переключатель. По умолчанию он выключен, и менять его можете только вы.
- В заголовке раздела закреплённых каналов стоит треугольник: он смотрит вниз, пока раздел открыт, и вправо, когда раздел свёрнут.
- Если устройство, у которого есть содержимое, ещё не может отправить его защищённым, страница сервера обмена объясняет, почему от него ничего не приходит.
- Остановленная вами трансляция больше не может снова стать «играет».
- Встроенная справка (F1) описывает новую группу настроек.
```

```text
Версія 26.1117.1838

- Скрипти, ярлики та інші програми можуть давати StreamsPlayer команди: показати й закрити його, відтворити, поставити на паузу, продовжити й зупинити потік, задати гучність, додати потік до вашого списку й дізнатися стан. Команда йде до вже запущеної копії й ніколи не відкриває діалог.
- Консольний помічник StreamsPlayerCli.exe встановлюється поруч із застосунком, пише в канал і повертає код виходу. «StreamsPlayerCli.exe commands» перелічує всі команди.
- У «Налаштуваннях» з’явилася група «Команди від інших програм». Команди, що читають або пишуть ваші дані, наприклад перелік того, що грає зараз, чи запис до теки, відхиляються, доки ви не ввімкнете її перемикач. За замовчуванням він вимкнений, і змінити його можете лише ви.
- У заголовку розділу закріплених каналів стоїть трикутник: він дивиться вниз, поки розділ відкритий, і праворуч, коли розділ згорнутий.
- Якщо пристрій, що має вміст, ще не може надіслати його захищеним, сторінка сервера обміну пояснює, чому від нього нічого не надходить.
- Зупинена вами трансляція більше не може знову стати «грає».
- Вбудована довідка (F1) описує нову групу налаштувань.
```

### Prepared for 26.1112.1622

Supersedes nothing: 26.1025.1927 is prepared below. This is the package that adds the Broadcast window with a card per source, the end-of-broadcast message with Reconnect, password broadcasts over the local network and through the exchange server, the standard settings saved on and read from the exchange server, the icon header with separate Exchange server and Broadcasting pages, and the fix for radio left silent by a muted video player. The three blocks below are the files
`msix/listing/release-notes/26.1112.1622.*.txt`.

```text
Version 26.1112.1622

- The Broadcast button in the header opens a Broadcast window with a card for the screen, the camera, the microphone and the system sound. Each starts and stops on its own, so several can be live at once, and each can be shared as a link, a QR code or a file.
- A broadcast that does not start says why on its card, and a start that is still waiting can be cancelled. A cast to one of your devices tells you whether it was accepted.
- A screen broadcast keeps 30 frames per second on a 4K monitor, and monitors are named with their real pixel size.
- Within seconds of the broadcaster stopping, the player says "The broadcast has ended" and offers Reconnect. A real network loss still reconnects by itself.
- A broadcast with a password plays on this PC over the local network or through your exchange server after the password is given once.
- Standard settings can be saved on your exchange server and read on another PC. Device keys, hardware paths, audio devices, ports and window positions stay on each PC.
- The header shows icons for List, Grid, Exchange server and My broadcasts, and Exchange server and Broadcasting are separate pages in Settings.
- Radio is no longer silent after a video player or a channel preview muted the app's audio.
- The built-in channel list is current (18 824 live streams as of 2026-11-11).
- The Broadcast window has its own page in the offline help (F1).
```

```text
Версия 26.1112.1622

- Кнопка «Трансляция» в шапке открывает окно трансляции с карточками экрана, камеры, микрофона и системного звука. Каждая запускается и останавливается сама, поэтому в эфире может быть несколько источников сразу, а делиться можно ссылкой, QR-кодом или файлом.
- Трансляция, которая не запустилась, называет причину на своей карточке, а запуск, который ещё ждёт, можно отменить. Передача на своё устройство сообщает, принята ли она.
- Трансляция экрана держит 30 кадров в секунду на мониторе 4K, а мониторы называются с реальным размером в пикселях.
- Через несколько секунд после остановки передающего плеер пишет «Трансляция закончилась» и предлагает «Переподключиться». Настоящая потеря сети по-прежнему переподключает сама.
- Трансляция с паролем играет на этом ПК по локальной сети или через ваш сервер обмена, когда пароль введён один раз.
- Стандартные настройки можно сохранить на вашем сервере обмена и прочитать на другом ПК. Ключи устройств, пути к оборудованию, звуковые устройства, порты и положение окон остаются на каждом ПК.
- В шапке значки «Список», «Сетка», «Сервер обмена» и «Свои трансляции», а «Сервер обмена» и «Трансляция» - отдельные страницы «Настроек».
- Радио больше не молчит после того, как видеоплеер или предпросмотр канала заглушил звук приложения.
- Встроенный список каналов актуален (18 824 активных потока от 11.11.2026).
- У окна трансляции есть своя страница во встроенной справке (F1).
```

```text
Версія 26.1112.1622

- Кнопка «Трансляція» в шапці відкриває вікно трансляції з картками екрана, камери, мікрофона й системного звуку. Кожна запускається і зупиняється сама, тож в ефірі може бути кілька джерел одночасно, а ділитися можна посиланням, QR-кодом або файлом.
- Трансляція, яка не запустилася, називає причину на своїй картці, а запуск, що ще чекає, можна скасувати. Передача на свій пристрій повідомляє, чи її прийнято.
- Трансляція екрана тримає 30 кадрів на секунду на моніторі 4K, а монітори називаються з реальним розміром у пікселях.
- Через кілька секунд після зупинки передавача плеєр пише «Трансляція закінчилася» і пропонує «Перепідключитися». Справжня втрата мережі, як і раніше, перепідключає сама.
- Трансляція з паролем грає на цьому ПК локальною мережею або через ваш сервер обміну, коли пароль уведено один раз.
- Стандартні налаштування можна зберегти на вашому сервері обміну й прочитати на іншому ПК. Ключі пристроїв, шляхи до обладнання, звукові пристрої, порти й положення вікон лишаються на кожному ПК.
- У шапці значки «Список», «Сітка», «Сервер обміну» і «Свої трансляції», а «Сервер обміну» і «Трансляція» - окремі сторінки «Налаштувань».
- Радіо більше не мовчить після того, як відеоплеєр або попередній перегляд каналу заглушив звук застосунку.
- Вбудований список каналів актуальний (18 824 активні потоки від 11.11.2026).
- Вікно трансляції має власну сторінку у вбудованій довідці (F1).
```

### Prepared for 26.1025.1927

Supersedes nothing: 26.1010.0106 is prepared below. This is the package that adds broadcasting from this PC (microphone,
system sound, a monitor, a camera), end-to-end encryption of broadcasts through the exchange server, the optional Google
sign-in, the account's broadcast list with a window per incoming broadcast, the connection check, in-app help on F1, the
adaptive toolbar and the .spres file association. The three blocks below are the files
`msix/listing/release-notes/26.1025.1927.*.txt`.

```text
Version 26.1025.1927

- Broadcast from this PC: a microphone, the system sound, a whole monitor or a camera, to your exchange server or over your local network. It is off until you allow it in Settings, and a visible indicator with a stop shows while a source is live. Share a link, file or QR code; you choose how its password is made.
- Broadcasts through your exchange server are encrypted on the sending PC and opened only on your own devices or with the link.
- Optional Google sign-in lists the broadcasts your devices announce in the hidden app data of your Drive; the media never passes through Drive.
- Sign in to an exchange server with a login and leave it again, with guest accounts beside your own; each incoming broadcast plays in its own window, and an audio broadcast can be recorded there.
- "Check the connection" finds the first step that fails and says what to try.
- F1 and a Help button on every window open that window's page, offline. The toolbar adapts to the window width, and the video player answers M, Ctrl+Up, Ctrl+Down and A.
- Double-click a .spres file saved by Fast Media Sorter to import its broadcast.
- Deleting the downloaded catalog streams in one confirmed action keeps your own channels, pins, collections and history.
- The built-in channel list is current (18 633 live streams as of 2026-10-20).
```

```text
Версия 26.1025.1927

- Трансляция с этого ПК: микрофон, звук системы, весь монитор или камера - на ваш сервер обмена или по локальной сети. Выключена, пока вы не разрешите это в «Настройках»; пока источник в эфире, виден индикатор с кнопкой остановки. Делитесь ссылкой, файлом или QR-кодом; способ создания пароля выбираете вы.
- Трансляции через сервер обмена шифруются на отправляющем ПК и открываются только на ваших устройствах или по ссылке.
- Необязательный вход через Google показывает трансляции, которые ваши устройства объявляют в скрытых данных приложения на вашем Диске; сами данные через Диск не проходят.
- Вход на сервер обмена по логину и выход с него, рядом с вашей учётной записью - гостевые; каждая входящая трансляция идёт в своём окне, а звуковую можно записать.
- «Проверить соединение» находит первый шаг, на котором сбой, и подсказывает, что делать.
- F1 и кнопка «Справка» в каждом окне открывают страницу этого окна без интернета. Панель инструментов подстраивается под ширину окна, а в видеоплеере работают M, Ctrl+Up, Ctrl+Down и A.
- Двойной щелчок по файлу .spres, сохранённому в Fast Media Sorter, импортирует его трансляцию.
- Удаление загруженных каналов каталога одним подтверждённым действием сохраняет ваши каналы, закрепления, подборки и историю.
- Встроенный список каналов актуален (18 633 активных потока от 20.10.2026).
```

```text
Версія 26.1025.1927

- Трансляція з цього ПК: мікрофон, звук системи, увесь монітор або камера - на ваш сервер обміну або локальною мережею. Вимкнена, доки ви не дозволите це в «Налаштуваннях»; поки джерело в ефірі, видно індикатор із кнопкою зупинки. Діліться посиланням, файлом або QR-кодом; спосіб створення пароля обираєте ви.
- Трансляції через сервер обміну шифруються на ПК-відправнику й відкриваються лише на ваших пристроях або за посиланням.
- Необов'язковий вхід через Google показує трансляції, які ваші пристрої оголошують у прихованих даних застосунку на вашому Диску; самі дані через Диск не проходять.
- Вхід на сервер обміну за логіном і вихід із нього, поруч із вашим обліковим записом - гостьові; кожна вхідна трансляція йде у власному вікні, а звукову можна записати.
- «Перевірити з'єднання» знаходить перший крок, на якому збій, і підказує, що робити.
- F1 і кнопка «Довідка» в кожному вікні відкривають сторінку цього вікна без інтернету. Панель інструментів підлаштовується під ширину вікна, а у відеоплеєрі працюють M, Ctrl+Up, Ctrl+Down і A.
- Подвійний клац по файлу .spres, збереженому у Fast Media Sorter, імпортує його трансляцію.
- Видалення завантажених каналів каталогу однією підтвердженою дією зберігає ваші канали, закріплення, добірки та історію.
- Вбудований список каналів актуальний (18 633 активні потоки від 20.10.2026).
```
### Prepared for 26.1010.0106

Supersedes nothing: the 26.1003.0030 tag shipped as prepared below. The Settings window that remembers its place and
follows high contrast, a pinned player panel, countries of the interface language first, FastMediaSorter broadcasts
by endpoint order (stream distribution, server connection, HTTP MPEG-TS), the optional exchange server account with its live broadcasts and
casts, a backdrop that rests on another desktop and bounded imports. The three blocks below are the files
`msix/listing/release-notes/26.1010.0106.*.txt`.

```text
Version 26.1010.0106

- Settings remembers the page, the open groups, the scroll position and the window size, has a search box and "Expand all groups" / "Collapse all groups", follows the Windows high-contrast theme, and opens at a size that fits your display.
- Pin the playback controls in the player so they stay on screen.
- The country filter lists the countries where your interface language is official first, named in your language.
- FastMediaSorter broadcasts try every address the sender lists, in its order (local network, exchange server), play HTTP MPEG-TS video, and buffer by the broadcast's own delay instead of a fixed 15 seconds.
- Optional exchange server account, off until you enrol: see which of your devices are broadcasting, play one in two clicks and accept a cast from another of your devices. Nothing listens on a port.
- The animated backdrop stops drawing while its window is on another virtual desktop.
- An M3U import takes at most 100 000 new channels and treats an address that differs only in host case or default port as the same stream; a TV guide download follows redirects only on the host you agreed to.
- The built-in channel list is current (18 502 live streams as of 2026-09-23).
```

```text
Версия 26.1010.0106

- «Настройки» помнят страницу, раскрытые группы, положение прокрутки и размер окна, получили строку поиска и команды «Развернуть все группы» и «Свернуть все группы», следуют высококонтрастной теме Windows и открываются в размере, который подходит вашему экрану.
- Закрепляйте панель управления воспроизведением в плеере, чтобы она оставалась на экране.
- Фильтр стран сначала показывает страны, где ваш язык интерфейса государственный, с названиями на вашем языке.
- Трансляции FastMediaSorter пробуют все адреса, которые перечислил отправитель, в его порядке (локальная сеть, сервер обмена, соединение через сервер), воспроизводят видео HTTP MPEG-TS и буферизуют по собственной задержке трансляции, а не по фиксированным 15 секундам.
- Необязательная учётная запись «Сервера обмена», выключена, пока вы не зарегистрируете устройство: видно, какие ваши устройства сейчас в эфире, одно из них запускается в два действия, а трансляцию с другого вашего устройства можно принять. Ни один порт не прослушивается.
- Анимированный фон перестаёт рисоваться, пока его окно находится на другом виртуальном рабочем столе.
- Импорт M3U берёт не более 100 000 новых каналов и считает одним потоком адреса, различающиеся только регистром узла или портом по умолчанию; загрузка телепрограммы следует перенаправлениям только на том узле, на который вы согласились.
- Встроенный список каналов актуален (18 502 активных потока от 23.09.2026).
```

```text
Версія 26.1010.0106

- «Налаштування» пам'ятають сторінку, розгорнуті групи, положення прокручування та розмір вікна, отримали рядок пошуку й команди «Розгорнути всі групи» та «Згорнути всі групи», дотримуються висококонтрастної теми Windows і відкриваються в розмірі, що пасує вашому екрану.
- Закріплюйте панель керування відтворенням у програвачі, щоб вона лишалася на екрані.
- Фільтр країн спершу показує країни, де ваша мова інтерфейсу державна, з назвами вашою мовою.
- Трансляції FastMediaSorter пробують усі адреси, які перелічив відправник, у його порядку (локальна мережа, сервер обміну, з’єднання через сервер), відтворюють відео HTTP MPEG-TS і буферизують за власною затримкою трансляції, а не за фіксованими 15 секундами.
- Необов'язковий обліковий запис «Сервера обміну», вимкнений, доки ви не зареєструєте пристрій: видно, які з ваших пристроїв зараз в ефірі, один із них запускається за дві дії, а трансляцію з іншого вашого пристрою можна прийняти. Жоден порт не прослуховується.
- Анімоване тло перестає малюватися, доки його вікно перебуває на іншому віртуальному робочому столі.
- Імпорт M3U бере не більше 100 000 нових каналів і вважає одним потоком адреси, що різняться лише регістром вузла чи портом за замовчуванням; завантаження телепрограми йде за перенаправленнями лише на тому вузлі, на який ви погодилися.
- Вбудований список каналів актуальний (18 502 активні потоки від 23.09.2026).
```

#### Store-only What's new for 26.1010.0106

Superseded 2026-10-10: the Partner Center export of that day shows the live submission already carries
26.1003.0030, so a Store user has seen everything before 26.1010.0106 and the right text is the per-version
notes, `msix/listing/release-notes/26.1010.0106.*.txt`, which `tools/store/write-release-notes.ps1 -Version` reads.
The accumulated blocks below are kept only for a Store that is still behind; do not paste them over the notes.
```text
Version 26.1010.0106

- One Settings window (General, Library, Playback, Audio, Files, About) that remembers its page and size, has a search box and follows the high-contrast theme; pick the audio output device and channel mode.
- Record video or radio to its own folders with a safe quit; live FastMediaSorter broadcasts from a phone or watch try each of the sender's addresses (local network, exchange server) and play HTTP MPEG-TS video.
- Optional exchange server account, off until you enrol: see which of your devices are broadcasting, play one in two clicks, accept a cast.
- See what is on a TV channel now and next from an XMLTV guide you choose.
- A calm animated background and a compact radio panel with the track, volume, sleep timer, Random station and always-on-top; pin the player's controls.
- The "now playing" line on more stations, a topic filter, countries of your language first, sharing a channel as text, resume where you left off.
- A channel the catalog drops keeps your pins, collections and history; a built-in channel list fills the catalog on a first launch with no network.
- One running copy; an error in one action no longer ends the app. Logs carry no passwords or user folder names.
- Errors name the cause; the player re-opens a stalled stream.
```

```text
Версия 26.1010.0106

- Одно окно «Настройки» со страницами «Общие», «Библиотека», «Воспроизведение», «Звук», «Файлы» и «О программе» помнит страницу и размер, ищет по настройкам и следует высококонтрастной теме; выбор устройства вывода звука и режима каналов.
- Запись видео и радио в отдельные папки с безопасным выходом; трансляции FastMediaSorter с телефона или часов пробуют все адреса отправителя (локальная сеть, сервер обмена, соединение через сервер) и воспроизводят видео HTTP MPEG-TS.
- Необязательная учётная запись «Сервера обмена», выключена, пока вы не зарегистрируете устройство: видно, какие ваши устройства в эфире, одно запускается в два действия, трансляцию с другого устройства можно принять.
- Что идёт на ТВ-канале сейчас и дальше - по гиду XMLTV, который вы выбираете.
- Спокойный анимированный фон и компактная радиопанель с треком, громкостью, таймером сна, случайной станцией и режимом «поверх окон»; закрепление панели управления плеера.
- Строка «сейчас в эфире» у большего числа станций, фильтр по темам, сначала страны вашего языка, отправка канала текстом, продолжение с места прошлого сеанса.
- Канал, который каталог убрал, сохраняет закрепления, подборки и историю; встроенный список каналов заполняет каталог при первом запуске без сети.
- Одна работающая копия; сбой в одном действии больше не завершает приложение. В журналах нет паролей и имён папок пользователя.
- Ошибки называют причину; плеер переоткрывает зависший поток.
```

```text
Версія 26.1010.0106

- Одне вікно «Налаштування» зі сторінками «Загальні», «Бібліотека», «Відтворення», «Звук», «Файли» та «Про програму» пам'ятає сторінку й розмір, шукає в налаштуваннях і дотримується висококонтрастної теми; вибір пристрою виведення звуку та режиму каналів.
- Запис відео та радіо в окремі теки з безпечним виходом; трансляції FastMediaSorter з телефона чи годинника пробують усі адреси відправника (локальна мережа, сервер обміну, з’єднання через сервер) і відтворюють відео HTTP MPEG-TS.
- Необов'язковий обліковий запис «Сервера обміну», вимкнений, доки ви не зареєструєте пристрій: видно, які з ваших пристроїв в ефірі, один запускається за дві дії, трансляцію з іншого пристрою можна прийняти.
- Що йде на ТБ-каналі зараз і далі - за гідом XMLTV, який ви обираєте.
- Спокійне анімоване тло й компактна радіопанель з треком, гучністю, таймером сну, випадковою станцією та режимом «поверх вікон»; закріплення панелі керування програвача.
- Рядок «зараз в ефірі» в більшої кількості станцій, фільтр за темами, спершу країни вашої мови, надсилання каналу текстом, продовження з місця попереднього сеансу.
- Канал, який каталог прибрав, зберігає закріплення, добірки та історію; вбудований список каналів наповнює каталог під час першого запуску без мережі.
- Одна працююча копія; збій в одній дії більше не завершує програму. У журналах немає паролів та імен тек користувача.
- Помилки називають причину; програвач перевідкриває завислий потік.
```

### Prepared for 26.1003.0030

Supersedes 26.1002.2330, whose tag failed its release job on the installer script (a brace comment closed early) and
published nothing; its lines are carried here. The 26.1001.0140 tag shipped as prepared below. One Settings window in place of Settings and
Tools, the audio output device and channel mode, radio failures that keep their cause, a "Delete downloaded" that
keeps what the user made, a non-blocking stop of a FastMediaSorter broadcast and a guarded setup wipe. The three
blocks below are the files `msix/listing/release-notes/26.1003.0030.*.txt`.

```text
Version 26.1003.0030

- Settings and Tools are now one Settings window with six pages: General, Library, Playback, Audio, Files and About. Catalog, playlists, hidden channels, the TV schedule and video components moved into it, every setting has a short hint, and a change takes effect as soon as you touch the control.
- Choose the audio output device and the channel mode (stereo, reversed stereo, left, right or Dolby Surround) for playback in Settings, on the Audio page.
- When a radio station fails, the app keeps the real cause and no longer gives up on the station because of a generic wrapper error.
- "Delete downloaded" keeps the channels you pinned, put into a collection or listened to, instead of deleting them.
- Stopping a FastMediaSorter broadcast no longer freezes the window.
- The setup wipes its install folder only when that folder holds a previous copy of STREAMS Player.
- The built-in channel list is current (18 502 live streams as of 2026-09-23).
```

```text
Версия 26.1003.0030

- «Настройки» и «Инструменты» теперь одно окно «Настройки» из шести страниц: «Общие», «Библиотека», «Воспроизведение», «Звук», «Файлы» и «О программе». Каталог, плейлисты, скрытые каналы, телепрограмма и видеокомпоненты переехали в него, у каждой настройки есть короткая подсказка, а изменение вступает в силу, как только вы тронули элемент.
- Выбирайте устройство вывода звука и режим каналов (стерео, обратное стерео, левый, правый или Dolby Surround) для воспроизведения в «Настройках» на странице «Звук».
- Когда радиостанция даёт сбой, приложение сохраняет настоящую причину и больше не отказывается от станции из-за общей ошибки-обёртки.
- «Удалить загруженные» оставляет каналы, которые вы закрепили, добавили в подборку или слушали, а не удаляет их.
- Остановка эфира FastMediaSorter больше не подвешивает окно.
- Программа установки очищает свою папку, только если в ней лежит прежняя копия STREAMS Player.
- Встроенный список каналов актуален (18 502 активных потока от 23.09.2026).
```

```text
Версія 26.1003.0030

- «Налаштування» та «Інструменти» тепер одне вікно «Налаштування» з шести сторінок: «Загальні», «Бібліотека», «Відтворення», «Звук», «Файли» та «Про програму». Каталог, плейлисти, приховані канали, телепрограма та відеокомпоненти переїхали до нього, кожне налаштування має коротку підказку, а зміна набуває чинності, щойно ви торкнулися елемента.
- Обирайте пристрій виведення звуку та режим каналів (стерео, зворотне стерео, лівий, правий чи Dolby Surround) для відтворення в «Налаштуваннях» на сторінці «Звук».
- Коли радіостанція дає збій, застосунок зберігає справжню причину й більше не відмовляється від станції через загальну помилку-обгортку.
- «Видалити завантажені» залишає канали, які ви закріпили, додали до добірки чи слухали, а не видаляє їх.
- Зупинка ефіру FastMediaSorter більше не підвішує вікно.
- Програма встановлення очищає свою теку, лише якщо в ній лежить попередня копія STREAMS Player.
- Вбудований список каналів актуальний (18 502 активні потоки від 23.09.2026).
```

#### Store-only What's new for 26.1003.0030

The Store still carries 26.0806.2225 unless Partner Center says otherwise, so this block is the accumulated one:
everything a Store user has not seen yet, folded to stay under 1 500 characters.

```text
Version 26.1003.0030

- One Settings window with pages for General, Library, Playback, Audio, Files and About; pick the audio output device and channel mode.
- Record video or radio to its own folders, with a safe quit and a clear message about what was saved; listen to a live audio broadcast from a FastMediaSorter phone or watch over your local network.
- See what is on a TV channel now and next from an XMLTV guide you choose.
- A calm animated background behind the playing station, and a compact radio panel with the track, volume, sleep timer, Random station and an always-on-top option.
- The "now playing" line on more stations, a topic filter, sharing a channel as one line of text, and playback that resumes where the last session left off.
- A channel the catalog drops keeps your pins, collections and history, and "Delete downloaded" keeps what you made; a built-in channel list fills the catalog on a first launch with no network.
- One running copy: a second launch, shortcut or media key goes to it. An error in one action no longer ends the app.
- Logs carry no passwords or user folder names; only http, https and rtsp addresses are played.
- Errors name the cause and what to do; a failed radio station keeps its real cause.
- The player says why the picture stopped, re-opens a stalled stream and remembers per channel the quality the connection holds.
```

```text
Версия 26.1003.0030

- Одно окно «Настройки» со страницами «Общие», «Библиотека», «Воспроизведение», «Звук», «Файлы» и «О программе»; выбор устройства вывода звука и режима каналов.
- Запись видео и радио в отдельные папки, безопасный выход и понятное сообщение о сохранённом; прямой звуковой эфир с телефона или часов с FastMediaSorter по локальной сети.
- Что идёт на ТВ-канале сейчас и дальше - по гиду XMLTV, который вы выбираете.
- Спокойный анимированный фон за играющей станцией и компактная радиопанель с треком, громкостью, таймером сна, случайной станцией и режимом «поверх окон».
- Строка «сейчас в эфире» у большего числа станций, фильтр по темам, отправка канала одной строкой текста и продолжение с места прошлого сеанса.
- Канал, который каталог убрал, сохраняет закрепления, подборки и историю, а «Удалить загруженные» оставляет созданное вами; встроенный список каналов заполняет каталог при первом запуске без сети.
- Одна работающая копия: повторный запуск, ярлык или медиаклавиша передаются ей. Сбой в одном действии больше не завершает приложение.
- В журналах нет паролей и имён папок пользователя; играются только адреса http, https и rtsp.
- Ошибки называют причину и что делать; сбой радиостанции сохраняет настоящую причину.
- Плеер объясняет, почему картинка остановилась, переоткрывает зависший поток и помнит для канала качество, которое тянет соединение.
```

```text
Версія 26.1003.0030

- Одне вікно «Налаштування» зі сторінками «Загальні», «Бібліотека», «Відтворення», «Звук», «Файли» та «Про програму»; вибір пристрою виведення звуку та режиму каналів.
- Запис відео та радіо в окремі теки, безпечний вихід і зрозуміле повідомлення про збережене; прямий звуковий ефір з телефона чи годинника з FastMediaSorter локальною мережею.
- Що йде на ТБ-каналі зараз і далі - за гідом XMLTV, який ви обираєте.
- Спокійне анімоване тло за станцією, що грає, і компактна радіопанель з треком, гучністю, таймером сну, випадковою станцією та режимом «поверх вікон».
- Рядок «зараз в ефірі» в більшої кількості станцій, фільтр за темами, надсилання каналу одним рядком тексту і продовження з місця попереднього сеансу.
- Канал, який каталог прибрав, зберігає закріплення, добірки та історію, а «Видалити завантажені» залишає створене вами; вбудований список каналів наповнює каталог під час першого запуску без мережі.
- Одна працююча копія: повторний запуск, ярлик чи медіаклавіша передаються їй. Збій в одній дії більше не завершує програму.
- У журналах немає паролів та імен тек користувача; відтворюються лише адреси http, https і rtsp.
- Помилки називають причину й що робити; збій радіостанції зберігає справжню причину.
- Плеєр пояснює, чому картинка зупинилась, перевідкриває завислий потік і пам'ятає для каналу якість, яку тягне з'єднання.
```

### Prepared for 26.1001.0140

Supersedes nothing: the 26.0924.1704 tag shipped as prepared below. Recording to its own folders, the TV schedule, one running copy, fault
isolation, log redaction and a refreshed snapshot. The three blocks below are the files
`msix/listing/release-notes/26.1001.0140.*.txt`.

```text
Version 26.1001.0140

- Recording is safer and clearer: video and radio recordings go to their own folders (Videos and Music, changeable on the Playback tab), a video recording survives reconnects, a radio recording is named after the format the station really sends, and you are told at once what was saved. Quitting while recording no longer loses the file.
- See what is on a TV channel now and next: paste the address of an XMLTV guide under TV schedule in Tools and press Download schedule. The list and the player show the current and next programme in your local time. Nothing is downloaded in the background.
- Saved frames have their own folder setting, and a folder that cannot be written sends the file to the next one and tells you where it went.
- Only one copy of STREAMS Player runs at a time: a second launch, a desktop shortcut or a media key is handed to the running copy instead of opening another window.
- An error inside one action no longer ends the app. The app says what stopped and keeps working; if it cannot recover it tells you where the diagnostic log is.
- Logs no longer carry passwords or your Windows user folder name, and an address that is not http, https or rtsp is refused with a clear message instead of being launched.
- Video components download with a checksum check, can be cancelled, and the previous version is restored if an update fails.
- Clearer messages when there is no network, and the catalog, radio recovery and stalled-stream detection are more reliable.
- The compact radio panel can stay on top of other windows, and Random station skips adult channels when they are hidden.
- The setup asks you to close a running copy before updating or uninstalling.
- Refreshed the built-in channel list snapshot (18 502 live streams as of 2026-09-23).
```

```text
Версия 26.1001.0140

- Запись стала надёжнее и понятнее: видео и радио пишутся в отдельные папки (Видео и Музыка, меняются на вкладке «Воспроизведение»), видеозапись переживает переподключения, радиозапись называется по формату, который станция действительно отдаёт, а о сохранённом вы узнаёте сразу. Выход во время записи больше не теряет файл.
- Что идёт на ТВ-канале сейчас и дальше: вставьте адрес гида XMLTV в разделе «Телепрограмма» окна «Инструменты» и нажмите «Загрузить программу». Список и плеер показывают текущую и следующую передачу по вашему местному времени. В фоне ничего не скачивается.
- У сохранённых кадров своя настройка папки, а если в папку писать нельзя, файл уходит в следующую, и вам сообщают куда.
- Одновременно работает одна копия STREAMS Player: повторный запуск, ярлык на рабочем столе или медиаклавиша передаются работающей копии, а не открывают второе окно.
- Сбой в одном действии больше не завершает приложение: оно сообщает, что остановилось, и продолжает работать; если восстановиться нельзя, указывает, где лежит диагностический журнал.
- В журналах больше нет паролей и имени вашей папки пользователя Windows, а адрес не из http, https или rtsp отклоняется с понятным сообщением, а не запускается.
- Видеокомпоненты скачиваются с проверкой контрольной суммы, загрузку можно отменить, а при сбое обновления возвращается предыдущая версия.
- Понятнее сообщение об отсутствии сети, надёжнее каталог, восстановление радио и обнаружение зависшего потока.
- Компактную радиопанель можно держать поверх других окон, а «Случайная станция» обходит взрослые каналы, когда они скрыты.
- Программа установки просит закрыть работающую копию перед обновлением или удалением.
- Обновлён встроенный список каналов (18 502 активных потока от 23.09.2026).
```

```text
Версія 26.1001.0140

- Запис став надійнішим і зрозумілішим: відео та радіо пишуться в окремі теки (Відео та Музика, змінюються на вкладці «Відтворення»), відеозапис переживає перепідключення, радіозапис називається за форматом, який станція справді віддає, а про збережене ви дізнаєтеся одразу. Вихід під час запису більше не губить файл.
- Що йде на ТБ-каналі зараз і далі: вставте адресу гіда XMLTV у розділі «Телепрограма» вікна «Інструменти» й натисніть «Завантажити програму». Список і плеєр показують поточну та наступну передачу за вашим місцевим часом. У фоні нічого не завантажується.
- Для збережених кадрів є власне налаштування теки, а якщо в теку писати не можна, файл іде в наступну, і вам повідомляють куди.
- Одночасно працює одна копія STREAMS Player: повторний запуск, ярлик на робочому столі або медіаклавіша передаються працюючій копії, а не відкривають друге вікно.
- Збій в одній дії більше не завершує програму: вона повідомляє, що зупинилося, і працює далі; якщо відновитися не можна, вказує, де лежить діагностичний журнал.
- У журналах більше немає паролів та імені вашої теки користувача Windows, а адреса не з http, https або rtsp відхиляється зі зрозумілим повідомленням, а не запускається.
- Відеокомпоненти завантажуються з перевіркою контрольної суми, завантаження можна скасувати, а в разі збою оновлення повертається попередня версія.
- Зрозуміліше повідомлення про відсутність мережі, надійніші каталог, відновлення радіо та виявлення завислого потоку.
- Компактну радіопанель можна тримати поверх інших вікон, а «Випадкова станція» оминає дорослі канали, коли вони приховані.
- Програма встановлення просить закрити працюючу копію перед оновленням або видаленням.
- Оновлено вбудований список каналів (18 502 активні потоки від 23.09.2026).
```

### Prepared for 26.0924.1704

Supersedes 26.0919.1523, which was stamped and never tagged, and 26.0924.1655, whose tag failed its
release job on a CRLF checkout of the vendored glyphs and published nothing: their lines are carried here. An animated
backdrop, the Tools window with plain-language failure causes, now-playing from the Icecast status page,
a retried publish window, contract-aligned icons, dark scrollbars, the install-trust page and a
refreshed snapshot. The three blocks below are the files `msix/listing/release-notes/26.0924.1704.*.txt`.

```text
Version 26.0924.1704

- A calm animated background moves behind the station that is playing - on its card, its tile and the compact panel. Switch it off in Settings.
- The "now playing" line appears on more radio stations: when a stream sends no track title, it is read from the station's status page.
- A new Tools window (Operations menu) gathers catalog import and cleanup, playlists, hidden channels, video components and sending logs to the author. Settings now changes only settings, and only when you press Save.
- When something fails, the message names the cause - network, damaged data or a file on this computer - and what to do, instead of a technical error.
- Updating the catalog no longer fails in the short moment the channel list is being republished; it waits and tries again.
- Clearer icons: every button draws one shape per meaning, the same in the app, the help and the site.
- Scrollbars follow the dark theme.
- A new page on the site explains the Windows "protected your PC" warning and how to install safely.
- The grid stops retrying a channel whose preview never arrives, and diagnostic reports stay readable through a long session.
- Refreshed the built-in channel list snapshot (18 506 live streams as of 2026-09-23).
```

```text
Версия 26.0924.1704

- За играющей станцией движется спокойный анимированный фон - на её карточке, плитке и в компактной панели. Отключается в настройках.
- Строка «сейчас в эфире» появляется у большего числа радиостанций: если поток не передаёт название трека, оно берётся со страницы состояния станции.
- Новое окно «Инструменты» (меню «Операции») собрало импорт и очистку каталога, плейлисты, скрытые каналы, видеокомпоненты и отправку журналов автору. Настройки теперь меняют только настройки и только по кнопке «Сохранить».
- При сбое сообщение называет причину - сеть, повреждённые данные или файл на этом компьютере - и что делать, а не техническую ошибку.
- Обновление каталога больше не падает в короткий момент, когда список каналов перепубликуется: оно ждёт и пробует снова.
- Понятнее значки: у каждого значения одна форма, одинаковая в приложении, справке и на сайте.
- Полосы прокрутки следуют тёмной теме.
- Новая страница сайта объясняет предупреждение Windows «Система Windows защитила ваш компьютер» и как установить приложение безопасно.
- Сетка больше не пытается снова и снова получить превью канала, который его не отдаёт, а диагностические отчёты остаются читаемыми в долгом сеансе.
- Обновлён встроенный список каналов (18 506 активных потоков от 23.09.2026).
```

```text
Версія 26.0924.1704

- За станцією, що грає, рухається спокійне анімоване тло - на її картці, плитці та в компактній панелі. Вимикається в налаштуваннях.
- Рядок «зараз в ефірі» з'являється в більшої кількості радіостанцій: якщо потік не передає назву треку, її беруть зі сторінки стану станції.
- Нове вікно «Інструменти» (меню «Операції») зібрало імпорт і очищення каталогу, плейлисти, приховані канали, відеокомпоненти та надсилання журналів авторові. Налаштування тепер змінюють лише налаштування і лише кнопкою «Зберегти».
- У разі збою повідомлення називає причину - мережа, пошкоджені дані чи файл на цьому комп'ютері - і що робити, а не технічну помилку.
- Оновлення каталогу більше не падає в короткий момент, коли список каналів перепублікується: воно чекає і пробує знову.
- Зрозуміліші значки: кожне значення має одну форму, однакову в програмі, довідці та на сайті.
- Смуги прокрутки відповідають темній темі.
- Нова сторінка сайту пояснює попередження Windows «Windows захистила ваш комп'ютер» і як безпечно встановити програму.
- Сітка більше не намагається знову й знову отримати прев'ю каналу, який його не віддає, а діагностичні звіти лишаються читабельними в довгому сеансі.
- Оновлено вбудований список каналів (18 506 активних потоків від 23.09.2026).
```

#### Store-only What's new for 26.1001.0140

The Store still carries 26.0806.2225 unless Partner Center says otherwise, so this block is the accumulated one:
everything a Store user has not seen yet, folded to stay under 1 500 characters.

```text
Version 26.1001.0140

- Record video or radio to its own folders, with a safe quit and a clear message about what was saved; listen to a live audio broadcast from a FastMediaSorter phone or watch over your local network.
- See what is on a TV channel now and next from an XMLTV guide you choose (Tools).
- A calm animated background behind the playing station, and a compact radio panel with the track, volume, sleep timer, Random station and an always-on-top option.
- The "now playing" line on more stations, a topic filter, sharing a channel as one line of text, and playback that resumes where the last session left off.
- A channel the catalog drops keeps your pins, collections and history; a built-in channel list fills the catalog on a first launch with no network.
- One running copy: a second launch, shortcut or media key goes to it. An error in one action no longer ends the app.
- Logs carry no passwords or user folder names; only http, https and rtsp addresses are played.
- A Tools window for catalog, playlist and component work; errors name the cause and what to do.
- The player says why the picture stopped, re-opens a stalled stream and remembers per channel the quality the connection holds.
```

```text
Версия 26.1001.0140

- Запись видео и радио в отдельные папки, безопасный выход и понятное сообщение о сохранённом; прямой звуковой эфир с телефона или часов с FastMediaSorter по локальной сети.
- Что идёт на ТВ-канале сейчас и дальше - по гиду XMLTV, который вы выбираете («Инструменты»).
- Спокойный анимированный фон за играющей станцией и компактная радиопанель с треком, громкостью, таймером сна, случайной станцией и режимом «поверх окон».
- Строка «сейчас в эфире» у большего числа станций, фильтр по темам, отправка канала одной строкой текста и продолжение с места прошлого сеанса.
- Канал, который каталог убрал, сохраняет закрепления, подборки и историю; встроенный список каналов заполняет каталог при первом запуске без сети.
- Одна работающая копия: повторный запуск, ярлык или медиаклавиша передаются ей. Сбой в одном действии больше не завершает приложение.
- В журналах нет паролей и имён папок пользователя; играются только адреса http, https и rtsp.
- Окно «Инструменты» для каталога, плейлистов и компонентов; ошибки называют причину и что делать.
- Плеер объясняет, почему картинка остановилась, переоткрывает зависший поток и помнит для канала качество, которое тянет соединение.
```

```text
Версія 26.1001.0140

- Запис відео та радіо в окремі теки, безпечний вихід і зрозуміле повідомлення про збережене; прямий звуковий ефір з телефона чи годинника з FastMediaSorter локальною мережею.
- Що йде на ТБ-каналі зараз і далі - за гідом XMLTV, який ви обираєте («Інструменти»).
- Спокійне анімоване тло за станцією, що грає, і компактна радіопанель з треком, гучністю, таймером сну, випадковою станцією та режимом «поверх вікон».
- Рядок «зараз в ефірі» в більшої кількості станцій, фільтр за темами, надсилання каналу одним рядком тексту і продовження з місця попереднього сеансу.
- Канал, який каталог прибрав, зберігає закріплення, добірки та історію; вбудований список каналів наповнює каталог під час першого запуску без мережі.
- Одна працююча копія: повторний запуск, ярлик чи медіаклавіша передаються їй. Збій в одній дії більше не завершує програму.
- У журналах немає паролів та імен тек користувача; відтворюються лише адреси http, https і rtsp.
- Вікно «Інструменти» для каталогу, плейлистів і компонентів; помилки називають причину й що робити.
- Плеєр пояснює, чому картинка зупинилась, перевідкриває завислий потік і пам'ятає для каналу якість, яку тягне з'єднання.
```

#### Store-only What's new for 26.0924.1704

The Store still carries 26.0806.2225, so this block is the accumulated one: everything a Store user has
not seen yet. It folds the 26.0919.1523 block into shorter lines to stay under 1 500 characters.

```text
Version 26.0924.1704

- Record the video or radio you are playing to a file, and listen to a live audio broadcast from a FastMediaSorter phone or watch over your local network.
- A calm animated background behind the playing station, and a compact radio panel with the track, volume, sleep timer and Random station.
- The "now playing" line on more stations, a topic filter, sharing a channel as one line of text, and playback that resumes where the last session left off.
- Channels without a logo carry initials and a colour from the name; a channel the catalog drops keeps your pins, collections and history.
- A built-in channel list fills the catalog on a first launch with no network.
- A Tools window for catalog, playlist and component work; Settings saves only on Save; errors name the cause and what to do.
- The player says why the picture stopped, re-opens a stalled stream and remembers per channel the quality the connection holds.
- Clearer icons, dark-theme scrollbars, and fixes to grid previews, diagnostic reports, desktop shortcuts and sleep.
```

```text
Версия 26.0924.1704

- Запись играющего видео или радио в файл и прямой звуковой эфир с телефона или часов с FastMediaSorter по локальной сети.
- Спокойный анимированный фон за играющей станцией и компактная радиопанель с треком, громкостью, таймером сна и случайной станцией.
- Строка «сейчас в эфире» у большего числа станций, фильтр по темам, отправка канала одной строкой текста и продолжение с места прошлого сеанса.
- Каналы без логотипа несут инициалы и цвет из названия; канал, который каталог убрал, сохраняет закрепления, подборки и историю.
- Встроенный список каналов заполняет каталог при первом запуске без сети.
- Окно «Инструменты» для работы с каталогом, плейлистами и компонентами; настройки сохраняются только по кнопке «Сохранить»; ошибки называют причину и что делать.
- Плеер объясняет, почему картинка остановилась, переоткрывает зависший поток и запоминает для канала качество, которое тянет соединение.
- Понятнее значки, полосы прокрутки в тёмной теме и исправления превью сетки, диагностических отчётов, ярлыков и режима сна.
```

```text
Версія 26.0924.1704

- Запис відео чи радіо, що грає, у файл і прямий звуковий ефір із телефона чи годинника з FastMediaSorter через локальну мережу.
- Спокійне анімоване тло за станцією, що грає, і компактна радіопанель із треком, гучністю, таймером сну та випадковою станцією.
- Рядок «зараз в ефірі» в більшої кількості станцій, фільтр за темами, надсилання каналу одним рядком тексту і продовження з місця минулого сеансу.
- Канали без логотипа несуть ініціали й колір із назви; канал, який каталог прибрав, зберігає закріплення, добірки та історію.
- Вбудований список каналів заповнює каталог під час першого запуску без мережі.
- Вікно «Інструменти» для роботи з каталогом, плейлистами та компонентами; налаштування зберігаються лише кнопкою «Зберегти»; помилки називають причину і що робити.
- Програвач пояснює, чому картинка зупинилася, перевідкриває завислий потік і запам'ятовує для каналу якість, яку тримає з'єднання.
- Зрозуміліші значки, смуги прокрутки в темній темі та виправлення прев'ю сітки, діагностичних звітів, ярликів і режиму сну.
```

### Prepared for 26.0919.1523 (stamped, never tagged - superseded by 26.0924.1704)

Refreshed built-in channel snapshot, a grid that stops retrying channels whose preview never arrives,
and diagnostic reports that stay readable through a long session.

```text
Version 26.0919.1523

- Refreshed the built-in channel list snapshot (18 473 live streams as of 2026-09-19).
- The grid no longer keeps retrying a channel whose preview cannot be captured, so the working ones fill in sooner.
- Diagnostic reports are readable again: a repeated engine message is written once with a count instead of thousands of times.
```

```text
Версия 26.0919.1523

- Обновлён встроенный список каналов (18 473 активных потока от 19.09.2026).
- Сетка больше не пытается снова и снова получить превью канала, который его не отдаёт, поэтому рабочие заполняются быстрее.
- Диагностические отчёты снова читаемы: повторяющееся сообщение движка пишется один раз со счётчиком, а не тысячи раз.
```

```text
Версія 26.0919.1523

- Оновлено вбудований список каналів (18 473 активних потоки від 19.09.2026).
- Сітка більше не намагається знову й знову отримати прев'ю каналу, який його не віддає, тож робочі заповнюються швидше.
- Діагностичні звіти знову читабельні: повторюване повідомлення рушія пишеться один раз із лічильником, а не тисячі разів.
```

#### Store-only What's new for 26.0919.1523

The Store still carries 26.0806.2225, so this block is the accumulated one described above: everything
a Store user has not seen yet, not only what this stamp added. It inherits the 26.0916.2054 block and
folds this release into its last line.

```text
Version 26.0919.1523

- Record the video or radio you are playing to a file (Record, or R in the player), and listen to a live audio broadcast from a FastMediaSorter phone or watch over your local network.
- Channels without a logo carry a mark of their own - initials and a colour from the name, and the country code where known.
- A channel the catalog stops publishing keeps your pins, collections and history, and returns if the catalog lists it again.
- A compact radio panel while a station plays, with the station, the track, the volume, the transport, the sleep timer and Random station.
- Play a random station from the whole catalog; hidden stations, video and RTSP are skipped.
- A built-in channel list fills the catalog on a first launch with no network. It adds and updates, never removes, and says how old it is.
- A topic filter, sharing a channel as one line of text, playback that resumes where the last session left off, and what is on air under the channel name.
- The player says why the picture stopped, re-opens a stream that stalls while pretending to play, and remembers per channel the video quality the connection holds.
- Fixed - the grid no longer keeps retrying a channel whose preview never arrives, diagnostic reports stay readable, a long station name could take the desktop shortcut down, dark-theme glyph buttons were unreadable, and a radio stream that ended kept the machine awake.
```

```text
Версия 26.0919.1523

- Запись играющего видео или радио в файл («Запись» или R в плеере) и прямой звуковой эфир с телефона или часов с FastMediaSorter по локальной сети.
- Каналы без логотипа несут собственный знак - инициалы и цвет из названия и код страны, если он известен.
- Канал, который каталог перестал публиковать, сохраняет закрепления, подборки и историю и возвращается, если каталог снова его перечислит.
- Компактная радиопанель, пока играет станция: станция, трек, громкость, управление, таймер сна и случайная станция.
- Случайная станция из всего каталога; скрытые станции, видео и RTSP пропускаются.
- Встроенный список каналов заполняет каталог при первом запуске без сети. Он добавляет и обновляет, ничего не удаляет и называет свой возраст.
- Фильтр по темам, отправка канала одной строкой текста, продолжение воспроизведения с места прошлого сеанса и трек, который сейчас в эфире, под названием канала.
- Плеер объясняет, почему картинка остановилась, переоткрывает поток, который делает вид, что играет, и запоминает для канала качество видео, которое тянет соединение.
- Исправлено - сетка больше не пытается снова и снова получить превью канала, который его не отдаёт, диагностические отчёты остаются читаемыми, длинное название станции могло уронить ярлык, кнопки-глифы в тёмной теме были нечитаемы, а завершившееся радио держало компьютер без сна.
```

```text
Версія 26.0919.1523

- Запис відео чи радіо, що грає, у файл («Запис» або R у програвачі) і прямий звуковий ефір із телефона чи годинника з FastMediaSorter через локальну мережу.
- Канали без логотипа несуть власний знак - ініціали й колір із назви та код країни, якщо він відомий.
- Канал, який каталог перестав публікувати, зберігає закріплення, добірки та історію й повертається, якщо каталог знову його перелічить.
- Компактна радіопанель, поки грає станція: станція, трек, гучність, керування, таймер сну та випадкова станція.
- Випадкова станція з усього каталогу; приховані станції, відео та RTSP пропускаються.
- Вбудований список каналів заповнює каталог під час першого запуску без мережі. Він додає та оновлює, нічого не видаляє і називає свій вік.
- Фільтр за темами, надсилання каналу одним рядком тексту, продовження відтворення з місця минулого сеансу і трек, що зараз в ефірі, під назвою каналу.
- Програвач пояснює, чому картинка зупинилася, перевідкриває потік, який вдає, що грає, і запам'ятовує для каналу якість відео, яку тримає з'єднання.
- Виправлено - сітка більше не намагається знову й знову отримати прев'ю каналу, який його не віддає, діагностичні звіти лишаються читабельними, довга назва станції могла впустити програму під час винесення ярлика, кнопки-гліфи в темній темі були нечитабельні, а радіо, що завершилося, тримало комп'ютер без сну.
```

### Prepared for 26.0916.2054

Refreshed built-in channel snapshot and improved stream playback resilience, broadcast contracts, and diagnostic reporting.

```text
Version 26.0916.2054

- Refreshed the built-in channel list snapshot (18 406 live streams as of 2026-09-15).
- Record the live video or radio you are playing to a file with the Record button (R in the player), and listen to a live audio broadcast from a FastMediaSorter phone or watch over your local network.
- Improved stream playback stability, live broadcast contracts, and diagnostic reporting.
```

```text
Версия 26.0916.2054

- Обновлён встроенный список каналов (18 406 активных потоков от 15.09.2026).
- Запись играющего видео или радио в файл кнопкой «Запись» (R в плеере) и прямой звуковой эфир с телефона или часов с FastMediaSorter по локальной сети.
- Улучшена стабильность воспроизведения потоков, контракты трансляций и диагностические отчеты.
```

```text
Версія 26.0916.2054

- Оновлено вбудований список каналів (18 406 активних потоків від 15.09.2026).
- Запис відео чи радіо, що грає, у файл кнопкою «Запис» (R у програвачі) і прямий звуковий ефір із телефона чи годинника з FastMediaSorter через локальну мережу.
- Поліпшено стабільність відтворення потоків, контракти трансляцій та діагностичні звіти.
```

#### Store-only What's new for 26.0916.2054

```text
Version 26.0916.2054

- Channels the catalog gives no logo now carry a mark of their own - initials from the name, a colour drawn from that same name, and the country code where it is known.
- A channel the catalog stops publishing keeps your pins, your collections and your history instead of vanishing, and returns on its own if the catalog lists it again.
- The catalog can shrink to a compact radio panel while a station plays - always on top, carrying the station, the current track, the volume, the transport, the sleep timer and Random station.
- Play a random station. One press picks from the whole catalog, ignoring the search and the facets, and skips hidden stations, video and RTSP. One that stays silent gives way to the next draw.
- A built-in channel list. A copy of the stream bank ships inside the app, so the catalog fills on a first launch with no network. It adds and updates, never removes, and says how old it is.
- A topic filter, sharing a channel as one line of text, playback that resumes where the last session left off, and what is on air under the channel name.
- The player says why the picture stopped, a stream that stalls while pretending to play is caught and re-opened, and video quality follows the connection and is remembered per channel.
- Fixed - a very long station name could take the desktop shortcut down with it, dark-theme glyph buttons were unreadable, and a radio stream that ended kept the machine awake.
```

```text
Версия 26.0916.2054

- Каналы, которым каталог не дал логотипа, теперь несут собственный знак - инициалы из названия, цвет, выведенный из того же названия, и код страны, если он известен.
- Канал, который каталог перестал публиковать, сохраняет ваши закрепления, подборки и историю вместо того, чтобы исчезнуть, и возвращается сам, если каталог снова его перечислит.
- Каталог умеет ужаться до компактной радиопанели, пока играет станция - поверх других окон, со станцией, текущим треком, громкостью, управлением, таймером сна и случайной станцией.
- Включить случайную станцию. Одно нажатие выбирает из всего каталога, не глядя на поиск и фасеты, и пропускает скрытые станции, видео и RTSP. Молчащая уступает место следующей.
- Встроенный список каналов. Копия банка потоков лежит внутри программы, поэтому каталог заполняется при первом запуске без сети. Он добавляет и обновляет, ничего не удаляет и называет свой возраст.
- Фильтр по темам, отправка канала одной строкой текста, продолжение воспроизведения с места прошлого сеанса и трек, который станция играет прямо сейчас, под названием канала.
- Плеер объясняет, почему картинка остановилась, поток, который делает вид, что играет, переоткрывается, а качество видео следует за соединением и запоминается для канала.
- Исправлено - очень длинное название станции могло уронить программу при выносе ярлыка, кнопки-глифы в тёмной теме были нечитаемы, а завершившееся радио держало компьютер без сна.
```

```text
Версія 26.0916.2054

- Канали, яким каталог не дав логотипа, тепер несуть власний знак - ініціали з назви, колір, виведений із тієї самої назви, і код країни, якщо він відомий.
- Канал, який каталог перестав публікувати, зберігає ваші закріплення, добірки та історію замість того, щоб зникнути, і повертається сам, якщо каталог знову його перелічить.
- Каталог уміє стиснутися до компактної радіопанелі, поки грає станція - поверх інших вікон, зі станцією, поточним треком, гучністю, керуванням, таймером сну та випадковою станцією.
- Увімкнути випадкову станцію. Одне натискання обирає з усього каталогу, не зважаючи на пошук і фасети, і пропускає приховані станції, відео та RTSP. Мовчазна поступається наступній.
- Вбудований список каналів. Копія банку потоків лежить усередині програми, тож каталог заповнюється при першому запуску без мережі. Він додає та оновлює, нічого не видаляє і називає свій вік.
- Фільтр за темами, надсилання каналу одним рядком тексту, продовження відтворення з місця минулого сеансу і трек, який станція грає просто зараз, під назвою каналу.
- Програвач пояснює, чому картинка зупинилася, потік, який вдає, що грає, перевідкривається, а якість відео йде за з'єднанням і запам'ятовується для каналу.
- Виправлено - дуже довга назва станції могла впустити програму під час винесення ярлика, кнопки-гліфи в темній темі були нечитабельні, а радіо, що завершилося, тримало комп'ютер без сну.
```

### Prepared for 26.0821.1208

**Stamped and released on GitHub on 2026-08-21, and submitted to winget the same day** as
[#422124](https://github.com/microsoft/winget-pkgs/pull/422124).

**Not submitted to the Store, by the owner's decision on 2026-08-21, and that decision is closed.**
The Store keeps 26.0806.2225. This is not a step left pending for a later run to pick up: with the
Store outside the broken set (see below), what 26.0821.1208 would carry to a Store user is a
minor-changes update, and a Partner Center submission costs a certification cycle for it. The next
Store submission is whichever version has something a Store user actually needs - it will inherit the
accumulated What's new block below, which is why that block is written and kept current even though
this version is not going out. Do not open this as an outstanding task.

Ships SP-0092 (the Inno Setup installer as a fourth delivery channel, per-user and elevation-free) and
SP-0093 (the WPF runtime pinned back from 10.0.11, which broke `MediaElement` network audio outright).

**SP-0093 is why this release matters more than its feature list - but only on two of the four
channels.** 26.0820.1828 shipped runtime 10.0.11 and plays no station at all: the failure is total,
not intermittent. GitHub serves the fix now, and the winget submission above closes the channel that
was actually resolving to the broken build. **The Store was never in that set.** It sits on
26.0806.2225, which predates 10.0.11 entirely, so a Store user's application has been playing
normally throughout - old, not broken. That is what settled the Partner Center question, and it is
worth stating explicitly, because "republish everything that is broken" reads as including the Store
until you check which runtime each channel actually carries. Checking first is what turned a
certification cycle into a decision that took one command.

The Store package exists but is **not queued for upload** - it was built to run checklist step 5, and
it stays on disk as the evidence for it, not as a submission waiting for a click:
`msix/dist/StreamsPlayer-26.0821.1208-windows-x64.msix`, 138,619,159 bytes, `NotSigned` as Partner
Center requires, sha256 `EA86D8B975BEAD9CCF6A50035A791D792A0981AB422D7B9039D9D32BEA9BFCED`. A later
Store submission should rebuild from its own tag rather than reach for this file. Step 5 was done for
real rather than skipped: the self-signed twin was installed with `Add-AppxPackage`, launched from its
`WindowsApps` location and reached `AUDIO LIVE` on a live station, which is what proves the pin
survives MSIX packaging and not only the plain publish. The test package and its machine-wide
certificate were then removed.

**Built from a clean `git worktree` at the tag, and the first attempt was thrown away.** Unlike the zip
and the installer, which `release.yml` builds from a fresh checkout of `v26.0821.1208`, an MSIX built
by `msix/build-msix.ps1` published **the working tree as it stood at the moment of the pack** - that was
the script's behaviour then. Unreleased work was in
progress in this one - SP-0094, timestamps three minutes before the pack - so the first package carried
1,502 bytes of UI that is in no release, under a version number claiming to be 26.0821.1208. It was
deleted rather than kept "for reference", because the one thing worse than no prepared package is a
prepared package nobody can tell is wrong. Since SP-0156 the script itself refuses a dirty tree and a
HEAD off the version tag, so this failure mode needs the discipline no more - but the worktree habit
(`git worktree add ../<dir> v<version>`) still spares the main tree when it is busy.

New in the release assets: `StreamsPlayer-26.0821.1208-windows-x64-setup.exe` and its `.sha256`
sidecar, beside the portable zip. The zip's name and shape are unchanged, which is what keeps the
existing winget manifest template valid.

Measured against the 1,500-character limit: 817 en, 805 ru, 798 uk. No colon-plus-space anywhere, so
one text survives the winget YAML scalar unchanged. The same three blocks live as
`msix/listing/release-notes/26.0821.1208.{en-us,ru,uk}.txt`, which is what
`tools/store/write-release-notes.ps1` reads - these fences are a copy of those files, not a second
source.

Deliberately not bulleted: the installer's internals, the runtime pin's mechanics, and the fourth tile
on the site. A user reads three sentences about what changed for them, not a build log.


```text
Version 26.0821.1208

- Radio plays again. In 26.0820.1828 every station failed the moment it was opened, on every machine - the fault was in the Windows runtime the application shipped with, not in the station or your connection. If that version played nothing for you, this one fixes it and nothing needs to be reset.
- There is now an installer. Download one file, run it, and the application installs for your account without asking for administrator rights, adds itself to the Start menu and to the list of installed applications, and uninstalls from there. The portable ZIP stays exactly as it was for anyone who prefers to unpack a folder.
- Removing the application leaves your own data alone - pinned channels, collections, history and settings survive an uninstall, and are still there if you install again.
```

```text
Версия 26.0821.1208

- Радио снова играет. В 26.0820.1828 любая станция обрывалась сразу при открытии, на любой машине - причина была в системном рантайме Windows, с которым поставлялось приложение, а не в станции и не в вашем соединении. Если та версия не играла ничего, эта чинит это, и ничего сбрасывать не нужно.
- Появился установщик. Скачайте один файл, запустите, и приложение установится для вашей учётной записи, не спрашивая прав администратора, добавится в меню «Пуск» и в список установленных программ и оттуда же удаляется. Переносимый ZIP остался ровно таким, каким был, для тех, кто предпочитает распаковать папку.
- Удаление приложения не трогает ваши данные - закреплённые каналы, подборки, история и настройки переживают удаление и остаются на месте, если вы установите приложение снова.
```

```text
Версія 26.0821.1208

- Радіо знову грає. У 26.0820.1828 будь-яка станція обривалася одразу при відкритті, на будь-якій машині - причина була в системному рантаймі Windows, з яким постачалася програма, а не в станції і не у вашому з'єднанні. Якщо та версія не грала нічого, ця це виправляє, і нічого скидати не потрібно.
- З'явився інсталятор. Завантажте один файл, запустіть, і програма встановиться для вашого облікового запису, не питаючи прав адміністратора, додасться в меню «Пуск» і до списку встановлених програм і звідти ж видаляється. Переносний ZIP лишився рівно таким, яким був, для тих, хто воліє розпакувати теку.
- Видалення програми не чіпає ваші дані - закріплені канали, добірки, історія та налаштування переживають видалення і лишаються на місці, якщо ви встановите програму знову.
```

#### Store-only What's new for 26.0821.1208

Not a second source for the release notes above - a different text for a different audience. The Store
sits on 26.0806.2225, so its user has never seen 26.0809.0022, 26.0819.0156 or 26.0820.1828. These
blocks cover all four releases and are what Partner Center gets. The ten machine-translated languages
get the English text.

**Identical to the 26.0820.1828 block except the version line, and that is correct, not lazy.** Neither
item this version actually adds is a Store item. The audio fix repairs a runtime that 26.0806.2225
never carried, so the Store user's application was never broken and has nothing to be told it is fixed
from; and the installer is a different delivery channel, which a Store listing has no business
advertising. Measured: 1454 en, 1454 ru, 1419 uk against a 1,500-character limit, so there was no room
for a fifth item either way.

```text
Version 26.0821.1208

- Channels the catalog gives no logo now carry a mark of their own - initials from the name, a colour drawn from that same name, and the country code where it is known.
- A channel the catalog stops publishing keeps your pins, your collections and your history instead of vanishing, and returns on its own if the catalog lists it again.
- The catalog can shrink to a compact radio panel while a station plays - always on top, carrying the station, the current track, the volume, the transport, the sleep timer and Random station.
- Play a random station. One press picks from the whole catalog, ignoring the search and the facets, and skips hidden stations, video and RTSP. One that stays silent gives way to the next draw.
- A built-in channel list. A copy of the stream bank ships inside the app, so the catalog fills on a first launch with no network. It adds and updates, never removes, and says how old it is.
- A topic filter, sharing a channel as one line of text, playback that resumes where the last session left off, and what is on air under the channel name.
- The player says why the picture stopped, a stream that stalls while pretending to play is caught and re-opened, and video quality follows the connection and is remembered per channel.
- Fixed - a very long station name could take the desktop shortcut down with it, dark-theme glyph buttons were unreadable, and a radio stream that ended kept the machine awake.
```

```text
Версия 26.0821.1208

- Каналы, которым каталог не дал логотипа, теперь несут собственный знак - инициалы из названия, цвет, выведенный из того же названия, и код страны, если он известен.
- Канал, который каталог перестал публиковать, сохраняет ваши закрепления, подборки и историю вместо того, чтобы исчезнуть, и возвращается сам, если каталог снова его перечислит.
- Каталог умеет ужаться до компактной радиопанели, пока играет станция - поверх других окон, со станцией, текущим треком, громкостью, управлением, таймером сна и случайной станцией.
- Включить случайную станцию. Одно нажатие выбирает из всего каталога, не глядя на поиск и фасеты, и пропускает скрытые станции, видео и RTSP. Молчащая уступает место следующей.
- Встроенный список каналов. Копия банка потоков лежит внутри программы, поэтому каталог заполняется при первом запуске без сети. Он добавляет и обновляет, ничего не удаляет и называет свой возраст.
- Фильтр по темам, отправка канала одной строкой текста, продолжение воспроизведения с места прошлого сеанса и трек, который станция играет прямо сейчас, под названием канала.
- Плеер объясняет, почему картинка остановилась, поток, который делает вид, что играет, переоткрывается, а качество видео следует за соединением и запоминается для канала.
- Исправлено - очень длинное название станции могло уронить программу при выносе ярлыка, кнопки-глифы в тёмной теме были нечитаемы, а завершившееся радио держало компьютер без сна.
```

```text
Версія 26.0821.1208

- Канали, яким каталог не дав логотипа, тепер несуть власний знак - ініціали з назви, колір, виведений із тієї самої назви, і код країни, якщо він відомий.
- Канал, який каталог перестав публікувати, зберігає ваші закріплення, добірки та історію замість того, щоб зникнути, і повертається сам, якщо каталог знову його перелічить.
- Каталог уміє стиснутися до компактної радіопанелі, поки грає станція - поверх інших вікон, зі станцією, поточним треком, гучністю, керуванням, таймером сну та випадковою станцією.
- Увімкнути випадкову станцію. Одне натискання обирає з усього каталогу, не зважаючи на пошук і фасети, і пропускає приховані станції, відео та RTSP. Мовчазна поступається наступній.
- Вбудований список каналів. Копія банку потоків лежить усередині програми, тож каталог заповнюється при першому запуску без мережі. Він додає та оновлює, нічого не видаляє і називає свій вік.
- Фільтр за темами, надсилання каналу одним рядком тексту, продовження відтворення з місця минулого сеансу і трек, який станція грає просто зараз, під назвою каналу.
- Програвач пояснює, чому картинка зупинилася, потік, який вдає, що грає, перевідкривається, а якість відео йде за з'єднанням і запам'ятовується для каналу.
- Виправлено - дуже довга назва станції могла впустити програму під час винесення ярлика, кнопки-гліфи в темній темі були нечитабельні, а радіо, що завершилося, тримало комп'ютер без сну.
```

### Prepared for 26.0820.1828

**Stamped and released on GitHub on 2026-08-20.** The winget submission and the Partner Center upload
are separate manual steps and were **not** done in the run that cut this version - see the release
checklist, steps 8 and 9.

Landed: tag `v26.0820.1828` on commit `dbb4296`, workflow run 32394456616 green in 2m24s, Release
published 16:55:02Z with `StreamsPlayer-26.0820.1828-windows-x64.zip` (140 086 557 bytes) and its
`.sha256`. The asset's SHA256, which step 8 needs for `InstallerSha256`, is

    8A149D7FD56D93F31C4795E43DA0AF06E59ACCC80EFF82350C1F44C5EDE73A27

verified after download against the published `.sha256` file, and the packaged
`StreamsPlayer.exe` reports FileVersion `26.0820.1828` and ProductVersion
`26.0820.1828+dbb42963d8a7bd5ea322cd850f781657ed1467f2`, so binary, asset name and tag agree.
`THIRD-PARTY-NOTICES.txt`, `LICENSE` and `README.md` are inside the ZIP.

winget followed on the same day as
[#421532](https://github.com/microsoft/winget-pkgs/pull/421532) - see `winget/README.md` for the
submission record and for the one checklist box that went out unticked.

**The Store package is built and waiting for a Partner Center upload.**
`msix/dist/StreamsPlayer-26.0820.1828-windows-x64.msix`, 138 614 500 bytes, sha256
`062E7AD1E76F5888907E52E1F8BF0D3497CECE550F8959929211FEC461623381`. Built by passing all three
identity values explicitly rather than relying on the script's defaults, then read back out of the
packed `AppxManifest.xml` rather than trusted from the command line - `Name` `SZA.StreamsPlayer`,
`Publisher` `CN=F98ACEDB-1E22-4C39-AF63-F9FCFE807DCD`, `PublisherDisplayName` `SZA`, all three
unchanged, which is what keeps every installed copy upgradeable. `Version` is `26.820.1828.0`: the
`YY.MMDD.HHmm` stamp int-cast per component, because the Identity Version schema forbids leading
zeros, with revision 0 and every part under 65535. It is greater than the `26.806.2225.0` the Store
currently carries. The package is **unsigned** and must stay that way - Microsoft re-signs at
certification, and `-SelfSign` produces a package that must never be uploaded. `THIRD-PARTY-NOTICES.txt`
is in the payload and `TargetDeviceFamily` MinVersion is `10.0.17763.0`, matching the winget floor.

Still to do at the console, in this order: build-store-listing-csv and write-release-notes against a
**fresh** Partner Center export, upload the MSIX, then submit. The Store-only What's new below is the
text that goes in.

**The Store is still on 26.0806.2225.** Two GitHub releases have gone past it - 26.0809.0022 and
26.0819.0156 - so a Store user moving to this version receives all three at once. That is why the
Store-only blocks below exist and are longer than the release notes; they are what Partner Center
gets, and GitHub and winget keep the three blocks above them.

Screenshots under `assets/store/` still date from 2026-07-27, so they predate the dark theme, the
consolidated header, the compact panel, the monogram placeholder and everything in this release. Not
a blocker, still the obvious next thing to regenerate.

Ships SP-0087 (the monogram a channel without a favicon draws from its own name), and the three rules
of the 2026-08-20 catalog contract amendment: SP-0088 (a build's `favicon_index` values resolve only
against the atlas that arrived in the same ZIP), SP-0089 (a row the bank stops listing is retired
rather than deleted whenever it carries anything the user made) and SP-0091 (artwork read through
`artwork-manifest.json` and the stable asset names instead of a pinned, frozen revision). Also the
catalog-snapshot offer as a modal question rather than an inline bar, and the regenerated bundled
snapshot.

Deliberately not bulleted: the memory notes and the contract text in `CLAUDE.md`, which are
maintainer-facing, and the refreshed snapshot's channel count, which is mentioned once as a date
rather than sold as a feature.

Measured against the 1,500-character limit: 1290 en, 1278 ru, 1274 uk. Written with no
colon-plus-space anywhere, which is what lets one text survive the winget YAML scalar unchanged.
The same three blocks live as `msix/listing/release-notes/26.0820.1828.{en-us,ru,uk}.txt`, which is
what `tools/store/write-release-notes.ps1` reads - these fences are a copy of those files, not a
second source.

```text
Version 26.0820.1828

- A channel the catalog gives no logo now carries a mark of its own - initials from its name, a colour drawn from that same name so it always looks the same, and its country code where the catalog knows one. Most of the channel list has no logo, and an empty square read as something that failed to load.
- A channel the catalog stops publishing no longer takes your work with it. If you pinned it, put it in a collection, played it or gave it an icon, the channel is kept and marked retired - it leaves the general list and the random station draw, stays in the pinned strip and in its collections, and comes back on its own if the catalog lists it again.
- The picture pack is checked against the publisher's own manifest before a single picture is used, so a pack rebuilt while it was being fetched can no longer put another station's picture on a channel. It also always reads the current pack instead of one frozen build.
- An update that arrives without a usable icon sheet now shows marks rather than the wrong logos, and the next update puts the real icons back.
- The built-in channel list is offered as a plain question you answer once, instead of a bar across the catalog.
- The built-in list itself was refreshed on 2026-08-20 and carries 18 010 channels.
```

```text
Версия 26.0820.1828

- Канал, которому каталог не дал логотипа, теперь несёт собственный знак - инициалы из названия, цвет, выведенный из того же названия, поэтому знак всегда одинаков, и код страны, если каталог его знает. Логотипа нет у большей части списка, а пустой квадрат читался как что-то, что не загрузилось.
- Канал, который каталог перестал публиковать, больше не уносит вашу работу с собой. Если вы его закрепили, положили в подборку, слушали или дали ему иконку, канал остаётся и помечается выведенным - он уходит из общего списка и из выбора случайной станции, остаётся в полосе закреплённых и в своих подборках и возвращается сам, если каталог снова его перечислит.
- Пакет картинок сверяется с манифестом издателя до того, как использована хотя бы одна картинка, поэтому пакет, пересобранный во время загрузки, больше не поставит на канал кадр чужой станции. И читается всегда текущий пакет, а не одна замороженная сборка.
- Обновление, пришедшее без пригодного листа иконок, теперь показывает знаки, а не чужие логотипы, и следующее обновление вернёт настоящие иконки.
- Встроенный список каналов предлагается обычным вопросом, на который вы отвечаете один раз, а не полосой поперёк каталога.
- Сам встроенный список обновлён 2026-08-20 и несёт 18 010 каналов.
```

```text
Версія 26.0820.1828

- Канал, якому каталог не дав логотипа, тепер несе власний знак - ініціали з назви, колір, виведений із тієї самої назви, тож знак завжди однаковий, і код країни, якщо каталог його знає. Логотипа немає у більшої частини списку, а порожній квадрат читався як щось, що не завантажилося.
- Канал, який каталог перестав публікувати, більше не забирає вашу роботу з собою. Якщо ви його закріпили, поклали в добірку, слухали або дали йому піктограму, канал лишається і позначається виведеним - він іде із загального списку та з вибору випадкової станції, лишається в смузі закріплених і у своїх добірках і повертається сам, якщо каталог знову його перелічить.
- Пакет картинок звіряється з маніфестом видавця до того, як використано бодай одну картинку, тож пакет, перезібраний під час завантаження, більше не поставить на канал кадр чужої станції. І читається завжди поточний пакет, а не одна заморожена збірка.
- Оновлення, що прийшло без придатного аркуша піктограм, тепер показує знаки, а не чужі логотипи, і наступне оновлення поверне справжні піктограми.
- Вбудований список каналів пропонується звичайним запитанням, на яке ви відповідаєте один раз, а не смугою впоперек каталогу.
- Сам вбудований список оновлено 2026-08-20 і він несе 18 010 каналів.
```

#### Store-only What's new for 26.0820.1828

Not a second source for the release notes above - a different text for a different audience. The Store
sits on 26.0806.2225, so its user has never seen 26.0809.0022 or 26.0819.0156. These blocks cover all
three releases and are what Partner Center gets. The ten machine-translated languages get the English
text.

```text
Version 26.0820.1828

- Channels the catalog gives no logo now carry a mark of their own - initials from the name, a colour drawn from that same name, and the country code where it is known.
- A channel the catalog stops publishing keeps your pins, your collections and your history instead of vanishing, and returns on its own if the catalog lists it again.
- The catalog can shrink to a compact radio panel while a station plays - always on top, carrying the station, the current track, the volume, the transport, the sleep timer and Random station.
- Play a random station. One press picks from the whole catalog, ignoring the search and the facets, and skips hidden stations, video and RTSP. One that stays silent gives way to the next draw.
- A built-in channel list. A copy of the stream bank ships inside the app, so the catalog fills on a first launch with no network. It adds and updates, never removes, and says how old it is.
- A topic filter, sharing a channel as one line of text, playback that resumes where the last session left off, and what is on air under the channel name.
- The player says why the picture stopped, a stream that stalls while pretending to play is caught and re-opened, and video quality follows the connection and is remembered per channel.
- Fixed - a very long station name could take the desktop shortcut down with it, dark-theme glyph buttons were unreadable, and a radio stream that ended kept the machine awake.
```

```text
Версия 26.0820.1828

- Каналы, которым каталог не дал логотипа, теперь несут собственный знак - инициалы из названия, цвет, выведенный из того же названия, и код страны, если он известен.
- Канал, который каталог перестал публиковать, сохраняет ваши закрепления, подборки и историю вместо того, чтобы исчезнуть, и возвращается сам, если каталог снова его перечислит.
- Каталог умеет ужаться до компактной радиопанели, пока играет станция - поверх других окон, со станцией, текущим треком, громкостью, управлением, таймером сна и случайной станцией.
- Включить случайную станцию. Одно нажатие выбирает из всего каталога, не глядя на поиск и фасеты, и пропускает скрытые станции, видео и RTSP. Молчащая уступает место следующей.
- Встроенный список каналов. Копия банка потоков лежит внутри программы, поэтому каталог заполняется при первом запуске без сети. Он добавляет и обновляет, ничего не удаляет и называет свой возраст.
- Фильтр по темам, отправка канала одной строкой текста, продолжение воспроизведения с места прошлого сеанса и трек, который станция играет прямо сейчас, под названием канала.
- Плеер объясняет, почему картинка остановилась, поток, который делает вид, что играет, переоткрывается, а качество видео следует за соединением и запоминается для канала.
- Исправлено - очень длинное название станции могло уронить программу при выносе ярлыка, кнопки-глифы в тёмной теме были нечитаемы, а завершившееся радио держало компьютер без сна.
```

```text
Версія 26.0820.1828

- Канали, яким каталог не дав логотипа, тепер несуть власний знак - ініціали з назви, колір, виведений із тієї самої назви, і код країни, якщо він відомий.
- Канал, який каталог перестав публікувати, зберігає ваші закріплення, добірки та історію замість того, щоб зникнути, і повертається сам, якщо каталог знову його перелічить.
- Каталог уміє стиснутися до компактної радіопанелі, поки грає станція - поверх інших вікон, зі станцією, поточним треком, гучністю, керуванням, таймером сну та випадковою станцією.
- Увімкнути випадкову станцію. Одне натискання обирає з усього каталогу, не зважаючи на пошук і фасети, і пропускає приховані станції, відео та RTSP. Мовчазна поступається наступній.
- Вбудований список каналів. Копія банку потоків лежить усередині програми, тож каталог заповнюється при першому запуску без мережі. Він додає та оновлює, нічого не видаляє і називає свій вік.
- Фільтр за темами, надсилання каналу одним рядком тексту, продовження відтворення з місця минулого сеансу і трек, який станція грає просто зараз, під назвою каналу.
- Програвач пояснює, чому картинка зупинилася, потік, який вдає, що грає, перевідкривається, а якість відео йде за з'єднанням і запам'ятовується для каналу.
- Виправлено - дуже довга назва станції могла впустити програму під час винесення ярлика, кнопки-гліфи в темній темі були нечитабельні, а радіо, що завершилося, тримало комп'ютер без сну.
```

### Prepared for 26.0819.0156

**Released on GitHub and submitted to winget on 2026-08-19.** The Partner Center upload for this
version is console work; see the gap note below before writing the Store's What's new.

**The Store is still on 26.0806.2225.** The 26.0809.0022 package was built and released on GitHub and
winget but never uploaded, so a Store user moving to this version also receives everything in
`msix/listing/release-notes/26.0809.0022.{en-us,ru,uk}.txt` - the bundled channel list, the topic
filter, sharing a channel as text, resumed playback, what is on air, the caption over the video, the
silent-freeze detection and the adaptive quality ceiling. The three blocks below are written for
GitHub and winget, which shipped 26.0809.0022 already. A Store submission needs its own What's new
covering both releases, written when the upload is actually made rather than improvised at the
console.

Screenshots under `assets/store/` still date from 2026-07-27, so they predate the dark theme, the
consolidated header, the compact panel and everything in this release. Not a blocker, still the
obvious next thing to regenerate.

Ships SP-0080 (the compact radio panel, with `ScreenPlacement` bringing it back onto a visible screen)
and SP-0086 (the random station and its silent-station hunt), plus the SP-0008 shortcut-name fix, the
click-to-position volume sliders in both windows, and the dark-theme glyph foreground.

Deliberately not bulleted: the `.gitignore` and `docs/PLAYBACK_RESILIENCE.md` housekeeping and the
regenerated catalog snapshot - the snapshot is a data refresh a user reads as the catalog simply being
current, not as a feature.

Measured against the 1,500-character limit: 1357 en, 1316 ru, 1302 uk. The same three blocks live as
`msix/listing/release-notes/26.0819.0156.{en-us,ru,uk}.txt`, which is what
`tools/store/write-release-notes.ps1` reads - these fences are a copy of those files, not a second
source.

```text
Version 26.0819.0156

- The catalog can shrink to a compact radio panel while a station plays. The small window stays above other programs and carries the station, the current track, the volume, the transport, the sleep timer with its countdown and Random station - one taskbar button, one Alt+Tab entry, one sound.
- Volume, the sleep timer and stop work the same on the panel and in the catalog, and coming back restores the full window as you left it - scroll position, filter and selection included.
- Stopping the radio, or a station that drops out, leaves the panel where it is instead of throwing the catalog over your work. Dragged anywhere, the panel returns inside a visible screen. It is a mode for the session - the next launch opens the catalog.
- Play a random station. One press picks from the whole catalog, ignoring the search, the facets and the active collection, and skips hidden stations, video and RTSP. It is on the Operations menu and on the panel.
- A drawn station that stays silent is replaced by the next draw without a dialog, and after a run of silent ones the hunt stops and says so.
- Click anywhere on a volume slider to jump straight to that level, in the catalog and in the player.
- Pin a station with a very long name to the desktop without losing the application, and glyph buttons are legible again in the dark theme.
```

```text
Версия 26.0819.0156

- Каталог умеет ужаться до компактной радиопанели, пока играет станция. Маленькое окно держится поверх других программ и несёт станцию, текущий трек, громкость, управление, таймер сна с отсчётом и «Случайную станцию» - одна кнопка на панели задач, один пункт в Alt+Tab, один звук.
- Громкость, таймер сна и остановка работают одинаково на панели и в каталоге, а возврат восстанавливает полное окно таким, каким вы его оставили - вместе с прокруткой, фильтром и выделением.
- Остановка радио или пропавшая станция оставляют панель на месте, а не бросают каталог поверх вашей работы. Куда бы вы панель ни перетащили, она вернётся в пределы видимого экрана. Это режим сеанса - следующий запуск снова открывает каталог.
- Включить случайную станцию. Одно нажатие выбирает из всего каталога, не глядя на поиск, фасеты и активную подборку, и пропускает скрытые станции, видео и RTSP. Пункт есть в меню «Операции» и на панели.
- Выпавшая станция, которая молчит, заменяется следующей без единого диалога, а после череды молчаливых перебор останавливается и говорит об этом.
- Щелчок в любом месте ползунка громкости сразу ставит этот уровень - и в каталоге, и в плеере.
- Станцию с очень длинным названием можно вынести на рабочий стол, не теряя программу, а кнопки-глифы снова читаются в тёмной теме.
```

```text
Версія 26.0819.0156

- Каталог уміє стиснутися до компактної радіопанелі, поки грає станція. Маленьке вікно тримається поверх інших програм і несе станцію, поточний трек, гучність, керування, таймер сну з відліком і «Випадкову станцію» - одна кнопка на панелі задач, один пункт в Alt+Tab, один звук.
- Гучність, таймер сну та зупинка працюють однаково на панелі й у каталозі, а повернення відновлює повне вікно таким, яким ви його лишили - разом із прокручуванням, фільтром і виділенням.
- Зупинка радіо або станція, що зникла, лишають панель на місці, а не кидають каталог поверх вашої роботи. Хоч куди ви панель перетягнете, вона повернеться в межі видимого екрана. Це режим сеансу - наступний запуск знову відкриває каталог.
- Увімкнути випадкову станцію. Одне натискання обирає з усього каталогу, не зважаючи на пошук, фасети й активну добірку, і пропускає приховані станції, відео та RTSP. Пункт є в меню «Операції» та на панелі.
- Станція, що випала і мовчить, замінюється наступною без жодного діалогу, а після низки мовчазних перебір зупиняється і каже про це.
- Клац у будь-якому місці повзунка гучності одразу ставить цей рівень - і в каталозі, і у програвачі.
- Станцію з дуже довгою назвою можна винести на робочий стіл, не втрачаючи програму, а кнопки-гліфи знову читаються в темній темі.
```

#### Store-only What's new for 26.0819.0156

Not a second source for the release notes above - a different text for a different audience. The Store
sits on 26.0806.2225, so its user has never seen 26.0809.0022. These blocks cover both releases and
are what Partner Center gets; GitHub and winget keep the blocks above. The ten machine-translated
languages get the English text.

```text
Version 26.0819.0156

- The catalog can shrink to a compact radio panel while a station plays - always on top, carrying the station, the current track, the volume, the transport, the sleep timer and Random station.
- Play a random station. One press picks from the whole catalog, ignoring the search and the facets, and skips hidden stations, video and RTSP. One that stays silent gives way to the next draw.
- A built-in channel list. A copy of the stream bank ships inside the app, so the catalog fills on a first launch with no network. It adds and updates, never removes, and says how old it is.
- A topic filter, sharing a channel as one line of text, playback that resumes where the last session left off, and what is on air under the channel name.
- The player says why the picture stopped, a stream that stalls while pretending to play is caught and re-opened, and video quality follows the connection and is remembered per channel.
- Fixed - a very long station name could take the desktop shortcut down with it, dark-theme glyph buttons were unreadable, closing the catalog over a tile could crash it, and a radio stream that ended kept the machine awake.
```

```text
Версия 26.0819.0156

- Каталог умеет ужаться до компактной радиопанели, пока играет станция - поверх других окон, со станцией, текущим треком, громкостью, управлением, таймером сна и случайной станцией.
- Включить случайную станцию. Одно нажатие выбирает из всего каталога, не глядя на поиск и фасеты, и пропускает скрытые станции, видео и RTSP. Молчащая уступает место следующей.
- Встроенный список каналов. Копия банка потоков лежит внутри программы, поэтому каталог заполняется при первом запуске без сети. Он добавляет и обновляет, ничего не удаляет и называет свой возраст.
- Фильтр по темам, отправка канала одной строкой текста, продолжение воспроизведения с места прошлого сеанса и трек, который станция играет прямо сейчас, под названием канала.
- Плеер объясняет, почему картинка остановилась, поток, который делает вид, что играет, переоткрывается, а качество видео следует за соединением и запоминается для канала.
- Исправлено - очень длинное название станции могло уронить программу при выносе ярлыка, кнопки-глифы в тёмной теме были нечитаемы, закрытие каталога над плиткой могло его уронить, а завершившееся радио держало компьютер без сна.
```

```text
Версія 26.0819.0156

- Каталог уміє стиснутися до компактної радіопанелі, поки грає станція - поверх інших вікон, зі станцією, поточним треком, гучністю, керуванням, таймером сну та випадковою станцією.
- Увімкнути випадкову станцію. Одне натискання обирає з усього каталогу, не зважаючи на пошук і фасети, і пропускає приховані станції, відео та RTSP. Мовчазна поступається наступній.
- Вбудований список каналів. Копія банку потоків лежить усередині програми, тож каталог заповнюється при першому запуску без мережі. Він додає та оновлює, нічого не видаляє і називає свій вік.
- Фільтр за темами, надсилання каналу одним рядком тексту, продовження відтворення з місця минулого сеансу і трек, який станція грає просто зараз, під назвою каналу.
- Програвач пояснює, чому картинка зупинилася, потік, що вдає, ніби грає, перевідкривається, а якість відео стежить за з'єднанням і запам'ятовується для каналу.
- Виправлено - дуже довга назва станції могла аварійно завершити програму при винесенні ярлика, кнопки-гліфи в темній темі були нечитабельні, закриття каталогу над плиткою могло її уронити, а радіо, що скінчилося, тримало комп'ютер без сну.
```

### Prepared for 26.0809.0022

**Released on GitHub and submitted to winget on 2026-08-09; the Partner Center upload is still to
happen.** The package is built and waiting at `msix/dist/StreamsPlayer-26.0809.0022-windows-x64.msix`
(139 133 279 bytes, Identity `SZA.StreamsPlayer`, Publisher `CN=F98ACEDB-1E22-4C39-AF63-F9FCFE807DCD`,
Identity Version `26.809.22.0`, x64, `runFullTrust` only, `THIRD-PARTY-NOTICES.txt` inside), and the
listing import with this version's notes in all thirteen languages is at
`msix/dist/store-listing-import.csv`, built from the owner's 2026-08-08 export. Both steps past that -
the upload and the certification submission - are console work only.

Screenshots under `assets/store/` still date from 2026-07-27 and therefore predate the dark theme, the
consolidated header and everything in this release. They were already stale for 26.0806.2225 and are
not a blocker, but they are the obvious next thing to regenerate.

Everything on `main` after 26.0806.2225, which is the Store's own previous stamp, and after
26.0806.2131 on GitHub and winget. The two channels converge again here - this one text goes to the
GitHub Release body, the three winget locale manifests and Partner Center, because it was written
with no colon-plus-space anywhere and therefore survives the winget YAML scalar unchanged.

Ships SP-0052/SP-0066 (the bundled channel list), SP-0059, SP-0061 (the topic filter), SP-0058
(sharing a channel as text), SP-0062 (playback resumes), SP-0056, then SP-0070 (silent-freeze
detection), SP-0079 (the shorter reconnect budget), SP-0071/SP-0076/SP-0077 (the adaptive quality
ceiling, remembered per channel and re-opened there), SP-0072 (the caption over the video),
SP-0073/SP-0074 (what is on air), SP-0081 (stop keeps the station), SP-0065, SP-0085, SP-0069's
memory fixes and the accessibility, resize and chrome work.

Deliberately not bulleted: SP-0054, SP-0055, SP-0057, SP-0060, SP-0064 and SP-0067 - a clock-jitter
budget, log retention, a formatter that cannot throw, a build guard, an automation name and list
virtualization are none of them a line a user would recognise as their own. SP-0078 is not bulleted
either, because the live-edge corridor only runs on the opt-in FlyleafLib engine.

Measured against the 1,500-character limit: 1466 en, 1499 ru, 1492 uk. The same three blocks live as
`msix/listing/release-notes/26.0809.0022.{en-us,ru,uk}.txt`, which is what
`tools/store/write-release-notes.ps1` reads - these fences are a copy of those files, not a second
source.

```text
Version 26.0809.0022

- A built-in channel list. A copy of the stream bank now ships inside the app, so the catalog fills on a first launch with no network - offered at the start, after a failed update, and always from Settings. It adds and updates, never removes, and says how old it is.
- A topic filter over the catalog's own topics, translated for reading while each channel keeps its original name.
- Share a channel as one short line of text, and paste one back in.
- Playback resumes where the last session left off.
- What is on air - the track the station is playing right now, under the channel name.
- Stopping the sound now keeps the station. The button becomes Resume audio, and the volume slider and the sleep timer stay where they were.
- The player says why the picture stopped - connecting, signal lost, reconnecting, switching quality - over the video, so the explanation is there after the controls hide.
- A stream that stops sending while pretending to play is caught and re-opened, and the Retry dialog now arrives in about half a minute instead of two.
- Video quality follows what the connection actually delivers, is remembered per channel, and the next play opens there.
- Minimizing the catalog no longer minimizes the player, and Settings can be resized.
- Fixed - closing the catalog with the pointer over a tile could crash it, a radio stream that ended kept the machine awake, and the player controls did not mirror in Arabic and Urdu.
```

```text
Версия 26.0809.0022

- Встроенный список каналов. Копия банка потоков лежит внутри программы, поэтому каталог заполняется при первом запуске без сети - на старте, после неудачного обновления и всегда из настроек. Он добавляет и обновляет, ничего не удаляет и называет свой возраст.
- Фильтр по темам каталога - названия тем переведены для чтения, а канал сохраняет исходное имя.
- Поделиться каналом одной короткой строкой текста и вставить такую строку обратно.
- Воспроизведение продолжается с того места, где закончился прошлый сеанс.
- Что сейчас в эфире - трек, который станция играет прямо сейчас, под названием канала.
- Остановка звука больше не сбрасывает станцию. Кнопка становится «Продолжить», а громкость и таймер сна остаются на месте.
- Плеер объясняет, почему картинка остановилась - подключение, сигнал потерян, переподключение, смена качества - надписью поверх видео, видной и после того, как панель спряталась.
- Поток, который перестал передавать, но делает вид, что играет, распознаётся и переоткрывается, а окно с кнопкой «Повторить» приходит примерно за полминуты вместо двух.
- Качество видео следует за тем, что реально выдаёт соединение, запоминается для канала, и следующее включение начинается с него.
- Свёртывание каталога больше не свёртывает плеер, а окно настроек можно менять по размеру.
- Исправлено - закрытие каталога с указателем на плитке могло уронить программу, завершившееся радио держало компьютер без сна, а панель плеера не зеркалилась в арабском и урду.
```

```text
Версія 26.0809.0022

- Вбудований список каналів. Копія банку потоків лежить усередині програми, тож каталог заповнюється при першому запуску без мережі - на старті, після невдалого оновлення і завжди з налаштувань. Він додає та оновлює, нічого не видаляє і називає свій вік.
- Фільтр за темами каталогу - назви тем перекладені для читання, а канал зберігає початкове ім'я.
- Поділитися каналом одним коротким рядком тексту і вставити такий рядок назад.
- Відтворення продовжується з того місця, де закінчився минулий сеанс.
- Що зараз в ефірі - трек, який станція грає просто зараз, під назвою каналу.
- Зупинка звуку більше не скидає станцію. Кнопка стає «Продовжити», а гучність і таймер сну лишаються на місці.
- Програвач пояснює, чому картинка зупинилася - підключення, сигнал втрачено, перепідключення, зміна якості - написом поверх відео, видним і після того, як панель сховалася.
- Потік, який перестав передавати, але вдає, що грає, розпізнається і перевідкривається, а вікно з кнопкою «Повторити» приходить приблизно за пів хвилини замість двох.
- Якість відео стежить за тим, що насправді видає з'єднання, запам'ятовується для кожного каналу, і наступне ввімкнення починається з неї.
- Згортання каталогу більше не згортає програвач, а вікно налаштувань можна змінювати за розміром.
- Виправлено - закриття каталогу з вказівником на плитці могло аварійно завершити програму, радіо, що скінчилося, тримало комп'ютер без сну, а панель програвача не дзеркалилася в арабській та урду.
```
### Prepared for 26.0806.2225 (Store only - the channels deliberately disagree)

**The Store ships 26.0806.2225 while GitHub and winget stay on 26.0806.2131.** The owner's call on
2026-08-06, after the packaging defect below was found an hour past the 26.0806.2131 release.

`VideoLAN.LibVLC.Windows.targets` keys its three copy switches off `$(Platform)`, which is `AnyCPU`
for a WPF project, so `win-x64`, `win-x86` **and** `win-arm64` all landed in the output no matter which
runtime was published. Only the tree matching the process architecture can ever be loaded, so two of
them were pure weight: the MSIX fell from 209.4 MB to 125.3 MB - **84.1 MB, about 40%** - when
`StreamsPlayer.App.csproj` started keying them off `$(RuntimeIdentifier)` instead.

That is different package content, so it cannot ship under 26.0806.2131, whose zip is already
published. Hence a second stamp for one channel. Proof that the slimming is inert at runtime:
`libvlc/win-x64` is byte-identical between the two packages - all 425 files match on name, size and
CRC32 - and the slimmed publish output was run, loaded the native engine (`VLC | module=direct3d11`,
`module=mp4`, `module=drawable` in `Current.log`) and captured a grid preview.

The bullets below therefore cover everything since **26.0728.1352**, the last version actually
submitted here, and not merely since the previous GitHub release. Written per submission, in the same
three languages the release notes use elsewhere; the ten machine-translated languages get the English
text. Measured: 1232 / 1276 / 1288 characters against the 1,500 limit.

The listing copy itself needed no import - `build-store-listing-csv.ps1` against a fresh export taken
2026-08-07 filled **0 cells across all thirteen languages**, every one `complete`. Only the
`ReleaseNotes` row had to be written, which that builder deliberately never touches.

```text
Version 26.0806.2225

- A dark interface that follows Windows and switches with it while the app runs. Settings has the final word: follow the system, always light, or always dark.
- About the channel - a new item in a channel's menu that lists its properties and reports what the stream actually sends: video and audio formats, picture size, frame rate, sound channels and sample rate, and the observed data rate.
- A calmer main window: search now sits beside the product name, the filter and sorting row appears only when you press "Filters and sorting", and the remaining header actions moved into one "Operations" menu.
- The interface language is now the first tab in Settings, marked with a globe, so it can be found without reading a word.
- The player's signal stripe is colour-coded: green while the stream is fine, yellow while it stalls or rebuffers, red when the signal is gone.
- The player's controls now hide after a short idle in a window too, not only in fullscreen.
- A fourth, smallest grid tile: the picture alone, with the name and buttons under the pointer.
- Settings, About, Send logs to the author now writes the archive to your own save folder and tells you its full path.
- About 40% smaller to download.
```

```text
Версия 26.0806.2225

- Тёмное оформление, которое следует за Windows и переключается вместе с системой прямо во время работы. Последнее слово за настройками: как в системе, всегда светлое или всегда тёмное.
- «О канале» - новый пункт в меню канала: перечисляет свойства канала и показывает, что поток передаёт на самом деле - форматы видео и звука, размер картинки, частоту кадров, число звуковых каналов и частоту дискретизации, а также измеренную скорость потока.
- Спокойнее главное окно: поиск перебрался к названию программы, строка фильтров и сортировки появляется только по кнопке «Фильтры и сортировка», а остальные действия шапки собраны в одно меню «Операции».
- Язык интерфейса стал первой вкладкой настроек и отмечен глобусом - его можно найти, не читая ни слова.
- Полоса сигнала в плеере теперь цветная: зелёная, пока поток в порядке, жёлтая при задержках и перебуферизации, красная, когда сигнала нет.
- Панель управления плеера прячется после паузы и в оконном режиме, а не только в полноэкранном.
- Четвёртый, самый мелкий размер плитки: только картинка, а название и кнопки - под указателем.
- «Настройки», «О программе», «Отправить журналы автору» теперь кладёт архив в вашу же папку сохранения и сообщает его полный путь.
- Загрузка примерно на 40% меньше.
```

```text
Версія 26.0806.2225

- Темне оформлення, яке слідує за Windows і перемикається разом із системою просто під час роботи. Останнє слово за налаштуваннями: як у системі, завжди світле або завжди темне.
- «Про канал» - новий пункт у меню каналу: перелічує властивості каналу й показує, що потік передає насправді - формати відео та звуку, розмір картинки, частоту кадрів, кількість звукових каналів і частоту дискретизації, а також виміряну швидкість потоку.
- Спокійніше головне вікно: пошук перемістився до назви програми, рядок фільтрів і сортування з'являється лише за кнопкою «Фільтри та сортування», а решта дій шапки зібрані в одне меню «Операції».
- Мова інтерфейсу стала першою вкладкою налаштувань і позначена глобусом - її можна знайти, не читаючи жодного слова.
- Смуга сигналу у програвачі тепер кольорова: зелена, поки потік у порядку, жовта під час затримок і перебуферизації, червона, коли сигналу немає.
- Панель керування програвача ховається після паузи й у віконному режимі, а не лише в повноекранному.
- Четвертий, найдрібніший розмір плитки: лише картинка, а назва та кнопки - під вказівником.
- «Налаштування», «Про програму», «Надіслати журнали авторові» тепер кладе архів у вашу ж папку збереження й повідомляє його повний шлях.
- Завантаження приблизно на 40% менше.
```

### Prepared for 26.0806.2131 (stamped, released on GitHub and winget, not submitted to the Store)

Written for everything on `main` after 26.0730.1512, which is the largest payload the product has
shipped in one release: SP-0045 (the player's signal stripe gains colour), SP-0046 (a dark interface
that follows Windows), SP-0047 (the player's controls auto-hide in a window too), SP-0048 (a fourth,
smallest grid tile), SP-0049 (the diagnostic archive lands in the user's own save folder), SP-0050 (the
consolidated header, the on-demand filter row and the language tab in Settings) and SP-0053 (About the
channel). The version was stamped from the UTC minute of this release pass into these three blocks and
`Directory.Build.props` together; the GitHub Release body and the three winget locale manifests take
the same value.

Deliberately not bulleted: the localization, documentation and site work that carries those features,
the dark-theme fix to the language list, and the packaging commits - none of them is a change a user
would recognise as its own line.

**Shipped ahead of a complete observation sheet - the owner's explicit call on 2026-08-06.** Observed
on the development machine and captured under `temp/release-26.0806/`: the consolidated header, the
operations menu in grid mode, the on-demand filter row, the dark interface across the catalog, the
player's controls hiding and returning, and the green signal state on a playing channel. Not observed:
the About-the-channel measurement end to end, the archive path from "Send logs to the author", the
smallest grid tile, the restart-persistence of the filter row, and the language tab in the dark theme
after its fix. Those five sit in `PLAN` at `BlockNeedUserTest`; the copy shipping is not the
observation happening, and this note is where the gap is recorded.

```text
Version 26.0806.2131

- A dark interface that follows Windows and switches with it while the app runs. Settings has the final word: follow the system, always light, or always dark.
- About the channel - a new item in a channel's menu that lists its properties and reports what the stream actually sends: video and audio formats, picture size, frame rate, sound channels and sample rate, and the observed data rate.
- A calmer main window: search now sits beside the product name, the filter and sorting row appears only when you press "Filters and sorting", and the remaining header actions moved into one "Operations" menu.
- The interface language is now the first tab in Settings, marked with a globe, so it can be found without reading a word.
- The player's signal stripe is colour-coded: green while the stream is fine, yellow while it stalls or rebuffers, red when the signal is gone.
- The player's controls now hide after a short idle in a window too, not only in fullscreen, and come back on a click on the picture.
- A fourth, smallest grid tile: the picture alone, with the name and the buttons appearing under the pointer.
- "Send logs to the author" writes the archive to your own save folder and tells you its full path.
```

```text
Версия 26.0806.2131

- Тёмное оформление, которое следует за Windows и переключается вместе с системой прямо во время работы. Последнее слово за настройками: как в системе, всегда светлое или всегда тёмное.
- «О канале» - новый пункт в меню канала: перечисляет свойства канала и показывает, что поток передаёт на самом деле - форматы видео и звука, размер картинки, частоту кадров, число звуковых каналов и частоту дискретизации, а также измеренную скорость потока.
- Спокойнее главное окно: поиск перебрался к названию программы, строка фильтров и сортировки появляется только по кнопке «Фильтры и сортировка», а остальные действия шапки собраны в одно меню «Операции».
- Язык интерфейса стал первой вкладкой настроек и отмечен глобусом - его можно найти, не читая ни слова.
- Полоса сигнала в плеере теперь цветная: зелёная, пока поток в порядке, жёлтая при задержках и перебуферизации, красная, когда сигнала нет.
- Панель управления плеера прячется после паузы и в оконном режиме, а не только в полноэкранном, и возвращается по щелчку на картинке.
- Четвёртый, самый мелкий размер плитки: только картинка, а название и кнопки появляются под указателем.
- «Отправить журналы автору» кладёт архив в вашу же папку сохранения и сообщает его полный путь.
```

```text
Версія 26.0806.2131

- Темне оформлення, яке слідує за Windows і перемикається разом із системою просто під час роботи. Останнє слово за налаштуваннями: як у системі, завжди світле або завжди темне.
- «Про канал» - новий пункт у меню каналу: перелічує властивості каналу й показує, що потік передає насправді - формати відео та звуку, розмір картинки, частоту кадрів, кількість звукових каналів і частоту дискретизації, а також виміряну швидкість потоку.
- Спокійніше головне вікно: пошук перемістився до назви програми, рядок фільтрів і сортування з'являється лише за кнопкою «Фільтри та сортування», а решта дій шапки зібрані в одне меню «Операції».
- Мова інтерфейсу стала першою вкладкою налаштувань і позначена глобусом - її можна знайти, не читаючи жодного слова.
- Смуга сигналу у програвачі тепер кольорова: зелена, поки потік у порядку, жовта під час затримок і перебуферизації, червона, коли сигналу немає.
- Панель керування програвача ховається після паузи й у віконному режимі, а не лише в повноекранному, і повертається за клацанням на картинці.
- Четвертий, найдрібніший розмір плитки: лише картинка, а назва та кнопки з'являються під вказівником.
- «Надіслати журнали авторові» кладе архів у вашу ж папку збереження й повідомляє його повний шлях.
```

### Prepared for 26.0730.1512 (stamped, released on GitHub, never submitted to the Store)

Written for the changes on `main` after 26.0728.1352, so the text exists before the tag rather than
being improvised during it. The version was stamped from the UTC minute of the release pass into these
three blocks and `Directory.Build.props` together; the GitHub Release body and the three winget locale
manifests take the same value whenever those legs run. The log was re-read at stamping time: `main`
carries nothing after `9742a6d` that needs its own bullet, and the playback-reachability work in
progress was parked out of this release rather than shipped unreviewed.

Covered here: `944f40b` (catalog window returns to the front) and `53a89ca` (SP-0040, send logs to
the author, which also keeps the previous session's log). Deliberately not bulleted: the richer
per-session playback records, which exist for the author reading a report and change nothing the user
sees, and the packaging and documentation commits.

**Shipped ahead of two owner observations - the owner's explicit call on 2026-07-30.** The first two
bullets describe SP-0040, whose criterion 4 is *the prepared mail seen on a configured client*. That
criterion is not merely un-run, it is **unobservable on the development machine**: the default
`mailto:` handler there is the new Outlook, never configured, so the button opens an account-setup
screen instead of a compose window. SP-0040 proved the link with unit tests for exactly that reason.
SP-0034's exit condition is likewise unobserved.

Both tickets stay at `BlockNeedUserTest` and neither was marked Verified - the copy shipping is not
the observation happening. Proven: implemented, and the release-parity gate green over it (402/402).
Not proven: a configured client actually rendering the message. The first user with a working mail
client settles it; until then this note is where the gap is recorded.

```text
Version 26.0730.1512

- Report a problem without hunting for files: Settings, About, Send logs to the author packs the diagnostic logs and opens your mail program with the message ready. Nothing is sent automatically - you attach the archive and press Send.
- The player keeps the previous session's log too, so a problem can still be reported after a restart.
- The catalog window comes back to the front when you close the last player window.
```

```text
Версия 26.0730.1512

- Сообщить о проблеме без поиска файлов: «Настройки», «О программе», «Отправить журналы автору» - приложение упакует журналы диагностики и откроет вашу почтовую программу с готовым письмом. Автоматически ничего не отправляется: архив вы прикрепите и нажмёте «Отправить» сами.
- Журнал предыдущего сеанса теперь сохраняется, поэтому о проблеме можно сообщить и после перезапуска.
- Окно каталога возвращается на передний план, когда вы закрываете последнее окно плеера.
```

```text
Версія 26.0730.1512

- Повідомити про проблему без пошуку файлів: «Налаштування», «Про програму», «Надіслати журнали авторові» - програма запакує журнали діагностики й відкриє вашу поштову програму з готовим листом. Автоматично нічого не надсилається: архів ви прикріпите й натиснете «Надіслати» самі.
- Журнал попереднього сеансу тепер зберігається, тому про проблему можна повідомити й після перезапуску.
- Вікно каталогу повертається на передній план, коли ви закриваєте останнє вікно програвача.
```

### Prepared for 26.0728.1352 (shipped)

Paste these as-is at the next Partner Center submission; the ten other languages get the English
block. Kept here rather than substituted into the template above, because the template outlives the
release. The same five bullets ship in the GitHub Release body and in the three winget locale
manifests, so any edit here has to be made there too or the surfaces disagree.

```text
Version 26.0728.1352

- The broadcast-language filter lists your interface language first, together with its regional variants.
- The header shows only the view mode you can switch to.
- Hidden channels moved into Settings, on the Playlists (M3U) tab.
- The player's camera button saves the current frame as a JPEG into a folder you choose, or Downloads.
- Local settings survive a value written by a newer build instead of resetting the catalog.
```

```text
Версия 26.0728.1352

- Фильтр языков вещания ставит язык интерфейса первым, вместе с региональными вариантами.
- В шапке показана только та кнопка режима, в который можно переключиться.
- Спрятанные каналы переехали в настройки, на вкладку «Плейлисты (M3U)».
- Кнопка с фотоаппаратом в плеере сохраняет текущий кадр в JPEG в выбранную папку или в «Загрузки».
- Локальные настройки переживают значение, записанное более новой сборкой, без сброса каталога.
```

```text
Версія 26.0728.1352

- Фільтр мов мовлення ставить мову інтерфейсу першою, разом з регіональними варіантами.
- У шапці показана лише та кнопка режиму, у який можна перемкнутися.
- Приховані канали переїхали в налаштування, на вкладку «Плейлисти (M3U)».
- Кнопка з фотоапаратом у програвачі зберігає поточний кадр у JPEG у вибрану теку або в «Завантаження».
- Локальні налаштування переживають значення, записане новішою збіркою, без скидання каталогу.
```

## Additional system requirements

Enter these as separate items without manual bullets:

```text
Windows 10 version 1809 or later, x64
Internet connection for catalog refresh, playback, and live thumbnails
Playback support varies by stream protocol, provider availability, and codec
```

## Certification notes

```text
STREAMS Player does not require an account, payment, activation, or test credentials.

Suggested test path:
1. Start the app. On the first start answer "Stream preferences" and choose Import channels from the
   internet; the same command is in the Operations menu later.
2. Search or filter the catalog and play an audio entry.
3. Switch to Grid mode to observe cached/live thumbnails for visible HTTP(S) video entries.
4. Open Settings to change tile size and disable or re-enable automatic thumbnails.
5. Open a video entry and exercise always-on-top, Fullscreen, F11, and Escape.
6. Open Settings, choose Language on the General page and switch the interface; pick Arabic or
   Urdu to see the whole layout mirror right-to-left, then switch back.

Individual third-party streams can be offline or use formats unsupported by the current media backend. This is reported in the player and does not prevent catalog browsing or another stream from being selected.

The optional Exchange source and Broadcasting need a private exchange server that belongs to the user or to someone who invited the user. Both are off by default, no step above needs them, and they can be left untested. External control is also off by default and requires explicit per-device and per-class grants; the Microsoft Store package is built with -p:StoreBuild=true and omits remote terminal command execution (device exec and the runs-code class). When used, a broadcast source (a microphone, the sound the PC plays, one whole monitor, or a camera, the last two each optionally carrying one sound) is captured only after the user allows broadcasting in Settings and starts that source, and what goes to the exchange server is encrypted on the PC before it leaves. The screen broadcast sends everything on the chosen monitor, including notifications and passwords. Reading a connection QR with the camera is optional, needs a camera, and starts only when the user presses "Scan with the camera" in Settings; the picture is looked at in memory and is never stored, sent or logged. The camera can also send its picture as a broadcast. The user can start it from the Broadcast window or by running "broadcast start --source camera" after allowing commands that send data in Settings.
```

## runFullTrust justification

```text
StreamsPlayer is a full-trust .NET WPF desktop application packaged as MSIX. runFullTrust is required to launch the desktop executable and use its Windows and LibVLC-based media and thumbnail components. An enabled Exchange source holds a TLS control connection to the user-configured server, and optional External control (off by default, per-device and per-class granted) can run playback, window, local .spres file, whole-screen screenshot (saving a PNG locally and answering with its path), and Windows power/screen commands after explicit opt-in; the Store package omits remote terminal command execution. Broadcasting captures a microphone, the sound the PC plays, one monitor or one camera only after the user allows it in Settings and starts that source, encodes video with the H.264 encoder of Windows itself, and encrypts what goes to the exchange server on the PC before it leaves. Other network requests occur for an explicit catalog refresh and the optional preview artwork the user accepts after it, selected stream playback and recording, enabled Grid thumbnail updates, a FastMediaSorter broadcast the user imported (a device on the same local network), and the optional FFmpeg libraries the user downloads from Settings. The app requires no account and has no advertising, analytics, telemetry, or author-side personal-data collection. Source code: https://github.com/SerZhyAle/StreamsPlayer
```

The optional Exchange source in Exchange server settings connects to your own server over TLS. Signing in sends your login, password or pairing code, device identity, product version and receiver capabilities; this program signs in only and never creates an account. Later connections use the device identity and device token. It holds one control connection with keepalives and reconnects while enabled; disabling it closes the connection. Import a connection string, a file or a QR picture in Exchange server settings, or paste or drop one in the main window. A connection string carries the server address and an optional certificate fingerprint, with no secret; an invitation inside it is checked and dropped, never sent or kept. Reading it only fills the form. The server's address and port are under Details in the form: check them before entering your password or pairing code; neither is kept. A supplied fingerprint must match, with no trust prompt. Without one, you approve the server fingerprint before signing in; a certificate renewed with the same key is accepted, and any other change needs your approval. Changing the account's password sends the old and the new password to your server once and keeps neither. No local agent or second program is needed. The password and pairing code are discarded. The account, tokens and certificate pins are protected for your Windows user in separate files; signing out on this device forgets them. Diagnostic bundles omit that file and redact account values. Exchange connections begin only after your explicit source setup.

## webcam capability justification

```text
The webcam capability is declared so that Windows lists StreamsPlayer in its camera privacy settings from install. The camera is used in two ways, each for one thing only. First, reading a connection QR when the user presses "Scan with the camera" in Settings, a button offered only where Windows reports a camera: the picture is looked at in memory while the scan window is open, is never stored, sent or logged, and the camera is released the moment the window closes. Second, broadcasting the picture from the camera the user chooses. The user can start it from the Broadcast window or by running "broadcast start --source camera" after allowing commands that send data in Settings. The camera can also start broadcasting when the application starts if the user left that source selected and enabled start with the application. The picture is encoded on the PC and sent as the broadcast, and the camera is released when the broadcast stops.
```

## Privacy and age-rating declarations

- Declare the network capability and answer Partner Center privacy questions from actual package behavior. Provide the privacy URL even if Partner Center considers it optional.
- Complete the IARC questionnaire accurately for an app that can open third-party live audio/video URLs and, only when the user starts it, broadcast the PC's own microphone, system sound, screen or camera to a private exchange server or the local network. Do not copy a rating from this document.
- The app supports an optional account on a private exchange server - the user's own, or one run by someone who invited the user. There is no public exchange server and none is a service of this product; the app provides no author-run account service, chat, purchases, advertising, location or content publishing.
- Data-safety answers, kept identical to the privacy page (`tools/site/copy/<code>.txt`, keys
  `privacy-network`, `privacy-exchange-*` and `privacy-local`) and to the install trust page's "never does" list (keys
  `trust-never-*`, contract `INSTALL-TRUST` rule 6): no data is collected by the author or sent to an
  author-run service. The enabled optional exchange source maintains a TLS control connection to the user-configured server. Other network destinations, each on a user action only - the catalog and the optional
  preview artwork (GitHub release assets); the stream provider of a channel the user plays, previews,
  measures or records; a FastMediaSorter device on the local network the user imported; the FFmpeg
  libraries from `github.com/BtbN` when requested in Settings; Google (`accounts.google.com`,
  `oauth2.googleapis.com`, `www.googleapis.com`) only when the user signs in with the optional Google
  sign-in, as the "Optional Google Drive source" below states. Stored locally only - catalog state,
  added and imported channels, pins, collections, hidden channels, history, playback marks, cached
  previews within 150 MB, and the diagnostic logs of the last ten launches. **Send logs to the author**
  prepares an archive and a mail message; the user sends it, the app never does. The product
  website, not the app, loads its fonts from Google Fonts and is served by GitHub Pages; it makes no
  request to `api.github.com` (the release version and download links are rendered into the page when the
  site is built); the privacy page's "This website" section (key `privacy-site`) names the only services
  the site contacts, Google Fonts and GitHub Pages.
- Exchange server, broadcasting and encryption, in the privacy page's words (keys `privacy-exchange-*`; the
  paragraph of what the server sees is the application's `ExchangeHonestText`, word for word - DEVICE-EXCHANGE
  item DE): The exchange server connects your devices, so it knows the names of your account, devices, folders and broadcasts, sees which devices are online, and how much is sent and when. It cannot open what goes through it: folders and their files, broadcasts and the clipboard are encrypted on your device and opened only on your other devices or by the people you gave access to. To look inside, whoever runs the server would have to add a device of their own to your account, and it would appear in your list of devices. Signing in sends the login and the password or pairing code once, then the device identity, the device name (STREAMS Player, not the name of the PC), product, version, platform (Windows) and roles, the receiver capabilities and the public half of the device's encryption key; the private key never leaves the PC. Broadcasting can send four sources of the PC - a microphone the user chooses, the sound the PC is playing, one whole monitor the user chooses and a camera the user chooses, the screen and the camera each optionally carrying one sound (the microphone or the system sound) - only after the user allows it in Settings and starts each source; what goes to the exchange server is encrypted on the PC before it leaves, and the server also learns the broadcast's title (for the screen and the camera it names the monitor or the camera) and that it is audio or video. Video is H.264 up to 1280x720 at 30 frames per second, about 2 Mbit/s, made with Windows' own encoder; no component is added. Everything on the chosen monitor is sent, including notifications and passwords, and content that Windows protects may come out blank. A PC signed in to a server only as a guest does not broadcast. Each direct viewer or listener uses the PC's upload; through the exchange server the PC sends one copy for all of them. The link, the file and the QR code handed to someone outside the account never contain the password: the user chooses a random password for each broadcast (the default), one the user sets (1 to 64 characters, kept only in the Windows secret store of the user's Windows account) or none, and then anyone who gets the link can watch and listen; a change on the air revokes the previous password at once. With the option to start with the application on, the sources the user left chosen start again when the application starts; the device of a viewer or listener can record what it receives. The camera of this PC is used in two ways, each for one thing only. First, reading a connection QR when the user presses "Scan with the camera" in Settings: while the scan window is open, the picture is looked at in memory to find the QR; it is never stored, sent or logged, and the camera is released the moment the window closes. Where Windows reports no camera, that button is not offered. Second, broadcasting the picture from the camera the user chooses. The user can start it from the Broadcast window or by running "broadcast start --source camera" after allowing commands that send data in Settings. The picture is encoded on the PC and sent as the broadcast, and the camera is released when the broadcast stops. The app signs in and never creates an account; an account is deleted in FastMediaSorter on the phone or by asking whoever runs the server, and the portal page "How to delete an account" says how.

The optional Exchange source in Exchange server settings connects to your own server over TLS. Signing in sends your login, password or pairing code, device identity, product version and receiver capabilities; this program signs in only and never creates an account. Later connections use the device identity and device token. It holds one control connection with keepalives and reconnects while enabled; disabling it closes the connection. Commands from the person's other devices are accepted only after the person turns them on in Exchange server settings and ticks those devices; each command and its answer pass through the server sealed, so it sees that one device asked another and when, the sizes and whether an answer came, never the command, its values or its outcome. Import a connection string, a file or a QR picture in Exchange server settings, or paste or drop one in the main window. A connection string carries the server address and an optional certificate fingerprint, with no secret; an invitation inside it is checked and dropped, never sent or kept. Reading it only fills the form. The server's address and port are under Details in the form: check them before entering your password or pairing code; neither is kept. A supplied fingerprint must match, with no trust prompt. Without one, you approve the server fingerprint before signing in; a certificate renewed with the same key is accepted, and any other change needs your approval. Changing the account's password sends the old and the new password to your server once and keeps neither. No local agent or second program is needed. The password and pairing code are discarded. The account, tokens and certificate pins are protected for your Windows user in separate files; signing out on this device forgets them. Diagnostic bundles omit that file and redact account values. Exchange connections begin only after your explicit source setup.

- Command line (the privacy page's section "Commands from other programs", key `privacy-commands`, and the README, in the same words): STREAMS Player takes commands on its command line from scripts, scheduled tasks, shortcuts and other programs that run on this PC, in your Windows account and session only; it opens no network port for this. A command is carried to the copy that is already running, and the answer comes back to the program that asked. Commands that only control the player - show, play, pause, resume, stop, close, set the volume, add a stream, stop a broadcast, ask whether it is running - are always accepted. Commands that read your data (list what is playing now, take a screenshot into your screenshots folder, or open a `.spres` file by its path), write it (record into a folder the caller names), control this PC's power and screen (`device *`), or send data off this PC (start a broadcast of the microphone, the sound, the screen or a camera) are refused until you turn on the Settings switch "Let other programs ask STREAMS Player to work with my files, screen, clipboard or the network". That switch is off by default and no command can turn it on. A broadcast started by a command also needs "Allow this PC to broadcast" in Settings and goes only where the Broadcast window's own start sends it - the local network and your exchange server as Settings allow; no other command sends your data off this PC. Commands from another device of your account take a separate way: they are accepted only after you turn on listening in External control and grant that device that kind of command, and `device screenshot` answers with the path of the saved PNG file, never with the picture. The Microsoft Store build (`-p:StoreBuild=true`) omits `device exec` and the `runs-code` class altogether; GitHub and winget builds include `device exec`, which starts at No access for every device, runs under the current Windows account and never as administrator, and keeps `--command` whole in the target's local log. The package adds no capability for the command line: the second executable, `StreamsPlayerCli.exe`, only carries a command to the running application and opens no window.

### Optional Google Drive source

Google sign-in is optional and requests only drive.appdata. Google receives the sign-in and API requests at accounts.google.com, oauth2.googleapis.com and www.googleapis.com. Only device names (fmsx-device-*) and broadcast announcements (fmsx-broadcast-*) in your hidden application data are read. This PC writes and renews its own announcements while broadcasting and removes them at the end; media never passes through Drive. The directory is polled only while its window is open and not minimized. The refresh token is protected for your Windows user. Signing out forgets it and asks Google to revoke access; a failed revocation is reported. Announcements stay in your Google account without additional end-to-end encryption.

### Imported HTTP file broadcasts

A .spres document imported from FastMediaSorter adds one private channel. Playing it probes the supplied addresses and contacts the host directly over plain HTTP; a folder plays its frozen playlist in one window. No author-run service handles the file, token or media. The document, QR code and quick link contain an access token: do not post them publicly. Channel export asks before writing a resource token; catalog refresh preserves imported rows. Tokens expire or can be revoked by the sender. Playback can use either configured video backend. This is separate from live capture and the optional Exchange source.

## Screenshot set

At least one desktop screenshot is required per listing language, and a language without one stays
Incomplete with nothing said about it. `tools/store/capture-store-screenshots.ps1` produces exactly
that set, and it is the lead image: the video-channel grid, always first. Beyond it, prepare a few
composed cards or extra captures without unrelated windows or unsupported claims:

1. Grid of video channels with live preview frames - the lead screenshot, `DesktopScreenshot1`.
2. Catalog in List mode.
3. Settings window showing pages, language, theme, tile size, version, licence and links.
4. Video player showing always-on-top and fullscreen controls.
5. Optional Add stream dialog and filtering example.

Before submission, verify every screenshot matches the uploaded version and that any visible
third-party channel artwork is appropriate for the selected markets.

## Maintainer references

- Store listing fields and limits: `https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/add-and-edit-store-listing-info`
- Store certification policies: `https://learn.microsoft.com/en-us/windows/apps/publish/store-policies`
- MSIX categories: `https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/categories-and-subcategories`
- Privacy and support declarations: `https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/support-info`
