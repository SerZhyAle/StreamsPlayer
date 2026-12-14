<p align="center">
  <img src="docs/assets/streamsplayer-icon-256.png" alt="StreamsPlayer icon" width="112">
</p>

<h1 align="center">STREAMS Player</h1>

<p align="center">Internet radio, live video, and RTSP for Windows.</p>

<p align="center">
  <img src="docs/assets/demo/streamsplayer-demo.gif" alt="STREAMS Player browsing the catalog and switching to a right-to-left language" width="720">
</p>

<p align="center">
  <a href="https://serzhyale.github.io/StreamsPlayer/">Website</a> ·
  <a href="https://serzhyale.github.io/StreamsPlayer/guide.html">Guide</a> ·
  <a href="https://github.com/SerZhyAle/StreamsPlayer">Source</a> ·
  <a href="https://serzhyale.github.io/StreamsPlayer/privacy.html">Privacy</a> ·
  <a href="https://serzhyale.github.io/FastMediaSorter_mob_v2/docs/media-exchange-portal/">Media exchange</a>
</p>

<p align="center">
  <strong>Language:</strong>
  <a href="README.md">English</a> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="README.uk.md">Українська</a>
</p>

> **Release status:** STREAMS Player is released and free. Run
> `StreamsPlayer-<version>-windows-x64-setup.exe` from the
> [latest GitHub Release](https://github.com/SerZhyAle/StreamsPlayer/releases/latest)
> - it installs for the current user and needs no administrator rights - or get
> it on the [Microsoft Store](https://apps.microsoft.com/detail/9NBTD5SXB8TB),
> take the portable ZIP from the same release, or use
> `winget install SerZhyAle.StreamsPlayer`. No account required, no ads, no
> telemetry; the source is MIT.
>
> The installer, the ZIP and the winget package are not code-signed, so Windows
> may show **"Windows protected your PC"** the first time you run them -
> [what that screen means and what to click](https://serzhyale.github.io/StreamsPlayer/trust.html);
> see also [guide: Install it](https://serzhyale.github.io/StreamsPlayer/guide.html#install).
>
> To update or uninstall, close STREAMS Player first - the setup asks you to if it
> is still open. A silent run (`winget`, `/VERYSILENT`) does not ask: it stops
> with exit code 1 and changes nothing.

## A calm player for the stream in front of you

| Find a channel | Keep your choices | Play the right media |
| --- | --- | --- |
| Browse a curated catalog and filter by category, topic, language, country, or media type. | Search, sort, pin, and add your own streams without an account. | Listen to radio in the main window or open live video and RTSP in a focused player window. |

STREAMS Player is an independent Windows desktop application for internet radio,
live video, and RTSP channels. It consumes the published FastMediaSorter stream
bank as an external data contract; it does not share FastMediaSorter application
code or features.

## What it does

- The toolbar adapts to the available width without shrinking its text: a filter icon opens search, quick selection, filters and sorting below it when they do not fit inline. Settings and Operations become icons with tooltips. Resizing keeps search and filter values. While this PC broadcasts, a red icon names the active sources in its localized tooltip.
- Refresh the catalog only when you choose to. There are no surprise background
  catalog downloads.
- Watch the catalog and the preview pictures arrive: both downloads show how much
  is left, and either can be stopped at any point. Stopping one leaves your
  channel list exactly as it was.
- Fill the channel list without any internet from the copy of the catalog that
  ships inside the app. It is offered once on a first launch with an empty list,
  offered again whenever an update cannot go through, and available at any time
  under **Library** in **Settings** (or from **Library settings** in the **Operations** menu). It only adds and updates channels
  - it never removes any - and the app always says the list came from the
  built-in copy and how old that copy is, so it is never mistaken for a fresh
  download. Applying it is always your choice; nothing happens on its own
  ([guide: First run](https://serzhyale.github.io/StreamsPlayer/guide.html#first-run)).
- Read the published stream bank with RFC-4180 CSV, ZIP entry-order, and optional
  favicon-atlas checks.
- Protect your `MANUAL` and `IMPORTED` rows while updating the catalog by URL.
- Keep a catalog channel you made something of, even after the catalog stops
  listing it. A row you never touched is still removed, but one carrying a pin,
  a collection, a playback mark, listening history, or an icon you chose is
  retired instead of deleted: it keeps its identity, so pins, collections, and
  history stay attached to it. Retired means kept, not offered - it leaves the
  general channel list and the **Random station** draw, because a channel the
  catalog no longer publishes must not sit among current ones as if it were
  still available, and it stays exactly where you put it, in the pinned strip
  and inside its collections. A later update that lists the address again simply
  brings the channel back.
- Search from the title line at any time, and open the filter and sorting row
  only when you need it with **Filters and sorting**. The row starts hidden,
  remembers whether you left it open, and closes from its own button without
  touching your filters; **Clear** resets the filters and keeps the row open and
  your search text intact. While the row is hidden, the button is marked and its
  tooltip counts the filters still narrowing the catalog. The broadcast-language
  filter leads with your interface language and its regional variants, and still
  starts on **All** ([guide: Find a channel](https://serzhyale.github.io/StreamsPlayer/guide.html#find)).
- Switch between watching and listening from the title line itself: three small
  buttons beside **Filters and sorting** are that same media filter in one
  click - press **video** to keep video and RTSP only, **audio** to keep radio
  only, **my channels** to keep only the ones you added or imported, and press
  the same button again for everything. A pressed button is lit and an
  unpressed one is dimmed; in a wide window the three stay in the toolbar whether the filter
  row is open or closed, narrow the pinned strip along with the list, and are
  still in force after a restart. They are the row's own **Media** filter, so
  the two can never disagree.
- Narrow the list to one **topic** - the catalog's own set of station topics,
  from News and Classical to Traffic cams. Topic names are shown in your
  interface language and sorted in its alphabet, while the catalog itself keeps
  the original English name, so a list exported from one language reads the same
  in another. A topic this version has not seen yet is shown as the catalog
  spells it rather than hidden. **General** covers about half the catalog, so it
  sits at the end of the list, below the topics that actually narrow it.
- Hide adult channels from the catalog, the filters and the **Random station**
  draw at any time using the **Hide adult channels** option in Settings.
- Reach the actions you use rarely from one **Operations** menu in the header:
  always on top, refresh previews (in grid mode), **Random station**, history,
  add stream, **Paste channel**, **Library settings**, and, set apart at the end,
  **Import channels from the internet**.
- Keep the main window or video player independently always on top, and expand
  video to a borderless full screen with the button, `F` or `F11` (`Esc` exits).
  In the video player `M` mutes, `Ctrl+Up` and `Ctrl+Down` change the volume, and
  `A` opens the audio track menu when the stream has more than one. The
  player's three-dot actions menu keeps its own always-on-top switch alongside
  pinning and adding the stream to an existing or new collection. In either
  windowed or full screen mode, the player's control panel disappears after four
  seconds without input; click the video to bring it back without interrupting
  playback, or press the pin on the panel to keep it on screen - the pin applies
  to every player window and is remembered. The player is a top-level window in its own right: minimizing or
  restoring the catalog no longer takes the picture with it, while quitting the
  catalog still closes every player.
- Switch between the list and a persisted visual grid with two icon-only header buttons.
  Their tooltips name each view and the active view is highlighted. The grid captures visible HTTP(S) video
  previews, up to four at a time, and caches the frames on disk within a 150 MB
  budget.
- Recognise a channel the catalog gave no icon instead of reading it as a failed
  load. Most published rows carry no icon at all, and the empty square they used
  to leave looked like a picture that never arrived. Such a channel now shows a
  placeholder made from its own data - initials taken from the title, a
  background colour worked out from that same title, so one station looks the
  same on every launch and on every machine, and the two-letter country code
  where the row carries one. It appears in the list and on the grid tile, in the
  light and the dark theme alike; where a captured preview frame exists, the
  frame is still what you see.
- Open Settings from the gear button in the header (or from **Library settings** in the **Operations** menu)
  to configure preferences and run maintenance actions. Eight pages are listed down the side of the window,
  each with its own coloured glyph; the page you are on carries an accent bar, and its title and a short
  description head the page. Related settings sit in named groups that you collapse one at a time, or all
  at once with the two buttons beside the search box. Each setting shows its name and a short hint with its
  control beside them, and a checkbox stays next to its caption. Type in **Search settings** to find a
  setting by its name or its hint: every result names its page and group, and choosing one - a click, or
  `Down` and `Enter` - opens that page, expands the group and puts the cursor on the setting. The pages:
  - **General**: choose the interface language (**Language**, marked with a globe; 13 languages, endonyms only), colour theme (**Follow system**, **Light**, or **Dark**), stream tile size (**Very Small**, **Small**, **Medium**, or **Large**), and animated backdrop;
  - **Library**: hide adult channels, toggle automatic thumbnail updates, import external catalog archives, apply the built-in channel snapshot, cleanly delete downloaded or imported catalogs with a confirmation, import and export M3U playlists, manage hidden channels, and configure the TV schedule;
  - **Playback**: keep the computer awake, show system media controls, resume playback on startup, choose the video engine (**VLC** or **FlyleafLib**), and download or remove FlyleafLib components;
  - **Audio**: choose the audio output device and the channel mode (stereo, reversed stereo, left, right, or Dolby Surround);
  - **Files**: choose folders for saved frames, video recordings, and radio recordings, with quick buttons to browse, reset to default, or open the folder;
  - **Exchange server**: connect an account, manage sign-in and check the connection;
  - **Broadcasting**: allow broadcasting from this PC and set network access, the link password and quality; the sources themselves are started in the Broadcast window (the **Broadcast** button in the header);
  - **About**: view product details and `YY.MMDD.HHmm` version, view the MIT licence, open documentation, source, website, privacy, and author links, and generate diagnostic log bundles with **Send logs to the author**.
  The Exchange server and Broadcasting pages show their controls directly, without collapsible groups.
  Settings apply immediately upon touch, and closing the window (or `Esc`; in the search box the first `Esc` clears the search) is the
  sole exit. Settings reopens on the page you left, with the same groups open, scrolled back to where you
  were, and at the size and position you gave it.
- Save the frame you are watching from the player's camera button: a JPEG named
  `video_frame_YYMMDD_HHmmss_<channel>` lands in the frames folder set on the **Files** page,
  or in the Frames folder inside Pictures when that is empty, and the same frame becomes the
  channel icon. A second frame in the same second gets ` (2)`; a folder that cannot be written
  sends the file to the next one - the default, then Downloads - and the message says where it went.
- Record a live broadcast with the **Record** button (or press `R` in the video player):
  losslessly captures the active live video or radio stream directly to a media file without
  interrupting playback, and shows the saved file name on stop. A video recording is named
  `stream_video_YYMMDD_HHmmss_<channel>` and goes to the Recordings folder inside Videos, a radio
  recording `stream_audio_..` to the Recordings folder inside Music, unless you chose other
  folders on the **Files** page.
  A video recording survives reconnects - each connection becomes its own file and all of
  them are reported at the end; a radio recording is named after the format the station
  really sends and follows a `.pls`/`.m3u` link to the stream, and when the station drops
  the connection you are told at once what was saved and how long it runs. In an incoming audio
  broadcast's own window, **Record** or `R` records the connection already playing, keeping one
  listener. Stopping playback, reconnecting or closing that window saves the current recording;
  after reconnecting, press **Record** again. Audio stays in its received format without transcoding:
  MP3, AAC, Ogg, Opus, FLAC or WAV. Quitting
  while recording is safe: the app waits for the file to reach the recordings folder, and
  anything it could not wait for is handed over there and announced at the next start.
- Answer a failed stream from the failure dialog - **Retry**, **Copy report**,
  **Keep**, or remove it: a catalog channel is hidden and a channel of your own is
  deleted after a confirmation. Hidden catalog channels survive a refresh and come
  back from **Hidden** on the **Library** page in **Settings**.
- Add a stream manually and keep local playback outcome marks ([guide: Open any URL directly](https://serzhyale.github.io/StreamsPlayer/guide.html#add)).
- Ask **About channel**, from a channel's three-dot menu or from the player's
  actions menu, to see one page of everything known about it: what the channel is
  and where it came from, what the catalog claims about it, and what its stream is
  actually sending - video and audio format, picture size, frame rate, sound
  channels, sample rate and the measured data rate. Opening the window connects to
  the stream once to measure it, unless that channel is already playing, in which
  case the player already knows and nothing is opened. **Copy all** puts the whole
  list on the clipboard.
- Reopen a channel from a private **Recently played** history of the last 100
  channels you played, with the last observed now-playing text when a station
  provides it. History is local only, never uploaded, and cleared on demand;
  a channel you removed stays as a non-playable label.
- See what is on a TV channel now and next from a TV schedule you choose: paste
  the address of an XMLTV guide (`.xml` or `.xml.gz`, for example one from the
  iptv-org/epg project) under **TV schedule** on the **Library** page in **Settings** and press **Download
  schedule**. The channel list then shows the current programme under each
  matched channel, and the player shows the current and next programme with
  their times, in your local time. Channels are matched by exact name; a name the
  guide uses for more than one channel matches nothing, and **TV schedule
  channel..** in a channel's three-dot menu binds it by hand or turns its
  schedule off. The guide is downloaded only when you press the button, kept for
  36 hours ahead within a fixed size limit, never updated in the background, and
  **Remove schedule** deletes it. A channel without a schedule looks and plays
  exactly as before.
- Import channels from a local `.m3u`/`.m3u8` file or an HTTP(S) playlist URL as
  `IMPORTED` rows, with an atomic preview of new, duplicate, invalid, and skipped
  counts before applying; HLS media manifests import nothing and explain why.
  Imports stop at 100,000 new channels. The preview warns when only the first
  part was read; split the playlist to import the rest.
  The preview counts playlist groups, TV guide IDs and custom HTTP headers.
  Groups become categories and can also become collections. Use the channel
  editor's **Advanced** section to set the TV guide ID, browser identity
  (User-Agent) or referring page (Referer) for a stream.
- Export your added (`MANUAL`/`IMPORTED`) channels, or just the pinned ones, to a
  UTF-8 M3U file, with a warning before writing any credential-bearing URL.
  Exports keep groups and TV guide IDs. Custom headers are stored on this PC,
  sent during playback, and included in exports only if you opt in after a
  privacy warning.
- Recommend a single channel as an ordinary chat message: **Copy share text** in a
  channel's actions menu puts one short line on the clipboard, such as
  `SPCH1 https://example.test/live`, which you paste into Telegram or anywhere else.
  The recipient chooses **Paste channel** - from the operations menu, or from the
  empty-catalog panel on a fresh install - reads what it found, and confirms before
  anything is added as an `IMPORTED` row. The line carries the address and nothing
  else: the title is derived from the address, so a password or token inside an
  address is visible to everyone who receives your message, and copying such a
  channel asks first. A channel you already have is not added twice - the app takes
  you to it, and offers to restore it if you had hidden it.
- Listen to a live audio broadcast from a phone or watch running Fast Media Sorter & Organizer for Android. Import it
  three ways: paste its barcode text (`FMSBCAST1:` ..) or its Android share link
  with **Paste channel** - scan the barcode with any scanner app and paste the decoded
  text; open a `.fmsbcast` file from the
  playlist import file dialog in **Settings (Library)**; or drag
  one `.fmsbcast` file onto the main window. The app shows the title and address
  and asks before adding; files over 64 KiB are refused. The broadcast becomes an
  `IMPORTED` row marked **Live**, and importing again from the same device updates
  that row - address, port, title - instead of adding a duplicate, so pins,
  collections and history stay; a catalog refresh never removes it. Audio and camera
  broadcasts play. A descriptor may list several ways to reach the same broadcast,
  and the app tries them in the order the device listed, starting again at the top
  on a reconnect: the LAN address first; then, when the descriptor names one, the
  stream distribution through the exchange server named in the descriptor - an HTTPS stream whose self-signed certificate is checked
  against the pin the descriptor carries, forwarded by a temporary local proxy on
  127.0.0.1 when the player engine cannot check the pin itself, and never with
  checking off; then a server connection. Video reaches the player window over RTSP or, on
  the LAN, as MPEG-TS; audio keeps its own low-latency connection. Playback takes
  a separate low-latency path
  aimed at sound within about a second and no more than two seconds behind the
  device; after a dropout it reconnects a bounded number of times and rejoins the
  live moment instead of replaying what was missed. A watch allows only four
  listeners, so the app opens exactly one connection per listening session and
  never probes the address - **About channel** does not measure it either. A
  watch that already has four listeners gets a message saying so, with no retry;
  a device that stops broadcasting gets a message that it stopped or is no longer
  reachable instead of an endless "Connecting". The app does not amplify a quiet
  microphone: the volume is whatever the device sends.
- Find out how your devices exchange media and which program does what on each of
  them - a phone, a watch, a TV, a VR headset and a Windows PC - in the
  [media exchange portal](https://serzhyale.github.io/FastMediaSorter_mob_v2/docs/media-exchange-portal/).
  STREAMS Player is its Windows player for live broadcasts; the portal's
  [live broadcast page](https://serzhyale.github.io/FastMediaSorter_mob_v2/docs/media-exchange-portal/live-broadcast.html)
  says who can go on air, how a broadcast travels and what works today. The same
  link is on the **About** page in Settings, alongside [guide: Exchange media between your devices](https://serzhyale.github.io/StreamsPlayer/guide.html#exchange).
- Sign in to an exchange server of your own in **Settings (Exchange server)**, with a login and a password or a pairing code; a limited number of guest accounts can sit beside your own account. The **My broadcasts** button in the main window then opens the list of what your other devices broadcast, grouped by device: **Play** opens a broadcast in a window of its own (video in a player window, audio in a small window with its own volume, stop and **Record**), several side by side, **Add to my channels** keeps one, and **Open by link** takes a link someone handed you without an account on that person's server. An optional Google sign-in adds the announcements your devices leave in the hidden app data of your Drive to the same list; the media never passes through Drive.
- When the exchange server will not connect, press **Check the connection** in **Settings (Exchange server)**, in the broadcast list, or on a broadcast that stopped. The check runs only when you ask: it looks at one step at a time, from this PC outward, stops at the first step that fails and says in the family's common words what happened and what to try - the same words the other programs of the family show. The server's address and port appear only under **Details**, and the check leaves one line of codes in the log, with no address, login or password.
- Keep your settings on your own exchange server: in **Settings (Exchange server)**, **Save as STANDARD** stores the appearance, playback and interface groups you tick, and **Read STANDARD** applies them on another PC. Each asks first, nothing runs on its own, and later changes stay on the PC where you make them. Folders, the audio device, window positions, history, passwords and keys never leave the PC, and the operator of the server can read the saved settings.
- Control STREAMS Player from your other devices: turn on **Listen to commands from my other devices** in **Settings (Exchange server)**. In **External control**, open **Who controls this one** and pick one device or **All devices** to set each command or group to **Never**, **Ask** or **Always** (or use **Deny everything**, **Safe only**, **Ask about everything**, **Allow everything**, **Same for all devices** and **Put it back** to undo; raising any command outside **Safe commands** to **Always** asks once first). From FastMediaSorter for Web, or an agent through its own client, permitted devices can then show the window, set the state or the full screen of a window, play, pause, resume, toggle or stop a stream, step to the next or previous station, open a broadcast resource file stored on this PC, set the volume, start or stop a broadcast of this PC (when broadcasting is allowed in Settings and that command is granted), take a screenshot that stays on this PC and close the player. The window works in both directions: under **Control others** it lists **Devices you can control** - the devices of your account that take commands - and sends them their commands, from a status query to the device verbs: lock the screen, turn it off, set the volume or the brightness, keep the device awake, show a notification, ring it, or put it to sleep, hibernate, restart or shut it down, each of those one OS action, never a program or a script. The builds downloaded from GitHub or installed with winget add one command of another sort: `device exec` runs one terminal command on the target, under that Windows account and never as administrator. It starts at **Never** for every device, its full text is kept in the target's log, and the Microsoft Store build does not contain it. A command that changes data, sends data off that device, controls its power and screen or runs terminal text there asks you first, and a power command then waits out a countdown on the target device that anyone present can cancel. Each command runs at once when granted **Always** or first asks you on this PC with 60 seconds to answer; every request is sealed end to end and listed below the switch, on this PC only. The switch is off until you turn it on, and only you, here, can turn it on.
- Broadcast what this PC captures - the screen, the camera, the microphone and the system sound - from the **Broadcast** button in the header. It opens the Broadcast window, where each source has a card that starts and stops it on its own, so several can be live at once. The card names where a live source went (the local network address, Google Drive) and has **Share** (copy the link or its password, show a QR code, save the descriptor file) and **Cast to your own device**. The button is red while anything is live, and closing the window does not stop a broadcast. The exchange server's status is the first line of the window; broadcasting is allowed, and its network, quality and link password are set, in **Settings (Broadcasting)**.
- Broadcasts that go through the exchange server are protected end to end: what this PC sends is encrypted here and opened only on the devices of your account, or by whoever holds the link you handed out, and what it receives is opened here. A broadcast whose exchange endpoints are not protected (an older program, or a device with no key yet) is not played through the server - it still plays on the same network - and the broadcast list or the window says so. A device signed in before protection existed keeps working but cannot take part until you remove the server from the list and add it again. The exchange server connects your devices, so it knows the names of your account, devices, folders and broadcasts, sees which devices are online, and how much is sent and when. It cannot open what goes through it: folders and their files, broadcasts and the clipboard are encrypted on your device and opened only on your other devices or by the people you gave access to. To look inside, whoever runs the server would have to add a device of their own to your account, and it would appear in your list of devices.
- Delete downloaded or imported catalog streams in one confirmed action from
  **Settings → Library**. Your added channels, pinned channels, channels in
  collections and channels with listening history are kept.
  **Import channels from the internet** downloads the removed bank again.
- Switch the complete interface between thirteen languages from the **Language**
  selector on the **General** page in Settings - marked with a globe - including right-to-left
  layout for Arabic and Urdu; the choice is restored on the next launch, and the
  first launch follows Windows.
- Choose whether the interface follows the Windows colour theme, stays light,
  or stays dark from the **General** page in Settings; following Windows is the
  default, an explicit choice is restored on the next launch, and the system
  choice updates in the same session when Windows changes.
- Group channels into local named collections, browse one collection at a time
  from the catalog filters, and manage them without touching pins or the catalog.
- Stop the sound without giving up the station: the bottom bar's audio button is
  a two-state transport, so **Stop audio** ends the session but keeps the station
  current and turns into **Resume audio**, which opens it again at the live edge.
  The volume slider and the sleep timer stay on the bar instead of disappearing,
  and pausing from the Windows media flyout leaves the bar in exactly the same
  state. A real stop - clicking the playing station in the list, **Stop** in the
  flyout, or starting another station - still clears the station and the controls
  with it.
- Set a sleep timer for inline radio - 15/30/45/60 minutes or a clock time - and
  watch the remaining time count down next to **Stop audio**; it survives a
  station switch and ends the session once when it expires.
- Let the catalog choose: **Random station** in the **Operations** menu draws one
  radio station from the whole catalog and plays it. The draw ignores the current
  search, the open facets and the active collection, and it never offers a
  channel you hid, an adult channel while adult channels are hidden, a video
  stream or an RTSP address. A station that refuses, or
  that connects and stays silent for ten seconds, is dropped for the next draw
  with no dialog to dismiss; after five such stations in a row the hunt stops and
  says so on the status line. Nothing in the list moves - no scroll, no filter
  reset - and pressing the command again restarts the hunt instead of starting a
  second one beside it. A station that does start plays like any other: history,
  the Windows media flyout, the sleep timer and resume on startup all apply. The
  same command sits on the compact radio panel below.
- The playing station carries a quiet animated background - drifting lines and
  particles, the same motion as the audio player of Fast Media Sorter & Organizer for Android - on its card in
  the list, on its tile in the grid (the station picture moves to a plate in the
  middle) and in the compact radio panel below. It is dimmed so the text stays
  readable, follows the light and dark theme, freezes on its last frame when you
  stop, draws nothing while it is out of sight, and pauses under Windows energy
  saver. Turn it off in **Settings** with **Animated background behind the
  playing station**.
- Shrink the catalog to a compact radio panel while a station is on. The button
  next to the transport hides the catalog and leaves a small captionless strip:
  its top line names the station and the current track, and the line below
  carries the volume, the sleep timer with its countdown, previous and next
  station, **Random station**, **Record**, stop and resume, and the panel's own
  buttons - always on top (on until you switch it off), back to the full window,
  minimize, and close. Any empty spot drags it. The two views are one application - one taskbar button, one Alt+Tab entry, one
  sound - and everything you change in one is what the other shows. Stopping the
  radio leaves the panel where it is instead of throwing the catalog back over
  your work, and so does a station that drops out. Drag it where you like: a
  panel pushed past an edge, or left on a monitor that is then switched off,
  comes back inside a screen you can see. Going back restores the full window
  exactly as you left it, scroll position, filter and selection included. The
  panel is a mode for the session: the next launch always opens the catalog.
- Store catalog state, manual entries, pins, collections, hidden catalog
  channels, listening history, cached preview frames, and the diagnostic
  logs of the last ten launches under `%LOCALAPPDATA%\StreamsPlayer` -
  `Current.log` for the running session, `Session-<date>-<time>.log` for the
  nine before it.
- Report a problem with **Send logs to the author** on the **About** page in **Settings**:
  it packs those redacted diagnostic logs plus a short count-only summary of your app
  version, Windows version and settings into a temporary archive and shows a pre-send review
  window with the filename, byte size, entry statuses, redacted preview, and privacy notice
  before any mail program opens. Cancelling the review or the mail composer discards the
  temporary archive without touching saved files. After you confirm, it opens your native
  mail composer with the archive attached, or - when native MAPI is unavailable - saves the
  archive in the **frames folder** chosen on the **Files** page (or Downloads), copies it to
  the clipboard, reveals it in its folder, and opens a prepared message only when a mail
  handler is registered. Nothing is sent automatically. The logs name the streams that were
  played, so send them only if you are comfortable sharing that ([guide: Report a problem with the logs](https://serzhyale.github.io/StreamsPlayer/guide.html#logs)).

Radio plays through the bundled LibVLC runtime in an audio-only engine, and a
FastMediaSorter broadcast takes its own low-latency path; video and RTSP use
LibVLC as well, with a 15-second live buffer - 4 seconds when a stalled stream is
re-opened - and visible buffering progress. Grid preview capture also uses
LibVLC. Live playback recovers from transient network failures and silent
stalls - including a stream that stops sending while still reporting that it is
playing, which is detected and re-opened instead of leaving a frozen picture -
with a bounded retry policy, showing a distinct Reconnecting state and the
failure dialog above when recovery is exhausted. Whenever the picture is not
running, the player writes the reason over the video - connecting, signal lost,
reconnecting with the attempt count, or switching quality - and that caption is
placed so that it stays readable after the control panel auto-hides. An HLS
stream that offers more than one quality is watched while it plays: repeated
buffer starvation settles the ceiling one rung lower, the player probes back up
when the connection allows it again, and the ceiling it settled on is remembered
per channel, so the next session opens there rather than measuring from scratch.
A station that publishes ICY metadata shows its current track beside the station
name, in the player window under the channel name, in **Recently played**, and
in the Windows media session when system media controls are on. The video player
offers audio-track and subtitle selection whenever a stream carries more than
one.

Video and RTSP can also run on a second engine, FlyleafLib, chosen
in **Settings → Playback** as a fallback for a stream that misbehaves under VLC.
It needs FFmpeg libraries that are not shipped with the application; that page
states whether they are installed, downloads them on request, and VLC
stays the default until you change it.

On an Android phone and a Wear OS watch, the same catalog and the same playlist files play in [StreamsPlayer for Android](https://serzhyale.github.io/StreamsPlayer_Android/).

## Controls

The same glyph and the same name everywhere in the portfolio - in the app, on the site and here (the shared `ICON-SET` vocabulary).

| | Control |
| --- | --- |
| <img src="docs/assets/glyphs/media.play.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/media.stop.svg" width="16" height="16" alt=""> | **Play** / **Stop** - a channel row, the radio bar, the compact panel; the live button shows what a click will do |
| <img src="docs/assets/glyphs/media.previous.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/media.next.svg" width="16" height="16" alt=""> | **Previous station** / **Next station** - the compact panel |
| <img src="docs/assets/glyphs/media.random.svg" width="16" height="16" alt=""> | **Random station** - the **Operations** menu and the compact panel |
| <img src="docs/assets/glyphs/media.record.svg" width="16" height="16" alt=""> | **Record** - the radio bar, the compact panel, the video player (`R`) |
| <img src="docs/assets/glyphs/media.sleep-timer.svg" width="16" height="16" alt=""> | **Sleep timer** - next to **Stop audio** |
| <img src="docs/assets/glyphs/media.picture-in-picture.svg" width="16" height="16" alt=""> | The compact panel - the radio bar; the panel has its own way back to the full window |
| <img src="docs/assets/glyphs/media.fullscreen.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/media.exit-fullscreen.svg" width="16" height="16" alt=""> | **Fullscreen** / **Exit fullscreen** - the video player (`F` or `F11`) |
| <img src="docs/assets/glyphs/media.mute.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/media.volume.svg" width="16" height="16" alt=""> | **Mute** / **Unmute** - the video player (`M`; `Ctrl+Up` and `Ctrl+Down` change the volume) |
| <img src="docs/assets/glyphs/nav.more.svg" width="16" height="16" alt=""> | **More actions** - a channel's menu; the **Operations** menu in the header |
| <img src="docs/assets/glyphs/app.settings.svg" width="16" height="16" alt=""> | **Settings** |
| <img src="docs/assets/glyphs/app.help.svg" width="16" height="16" alt=""> | **Help** (`F1`) - a window with help has this button near its top-right corner; it opens that window's page in your browser, with no internet needed. The pages are written in English, Russian and Ukrainian; every other interface language opens the English page |
| <img src="docs/assets/glyphs/action.filter.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/action.clear-filter.svg" width="16" height="16" alt=""> | **Filters and sorting** / **Clear** the filters |
| <img src="docs/assets/glyphs/view.list.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/view.grid.svg" width="16" height="16" alt=""> | List view / grid view of the catalog |
| <img src="docs/assets/glyphs/action.pin.svg" width="16" height="16" alt=""> | **Pin** a channel to the top of the list |
| <img src="docs/assets/glyphs/action.refresh.svg" width="16" height="16" alt=""> | **Import channels from the internet** - load the shared catalog again |
| <img src="docs/assets/glyphs/action.import.svg" width="16" height="16" alt=""> <img src="docs/assets/glyphs/action.export.svg" width="16" height="16" alt=""> | Import / export a playlist - **Settings (Library)** |

## Run from source

```powershell
./build.ps1 -Test -Deploy:$false
./run.ps1
```

`build.ps1` deploys by default: without `-Deploy:$false` it forces a Release build and copies a published
executable into the author's local folders. `run.ps1` never does that.

Or start the desktop app directly:

```powershell
dotnet run --project src/StreamsPlayer.App
```

## Launch a stream

Use a direct URL without downloading the catalog:

```powershell
StreamsPlayer.exe --url "https://example.test/live"
```

For a saved channel, open its <img src="docs/assets/glyphs/nav.more.svg" width="16" height="16" alt=""> three-dot menu and use **Copy PowerShell launch command** or
**Create desktop shortcut**. Paste the copied command into PowerShell. These entries carry the channel's persisted GUID and, when safe, its address,
so the channel is still found after a catalog refresh gives it a new GUID ([guide: Save a channel to a shortcut](https://serzhyale.github.io/StreamsPlayer/guide.html#shortcuts)):

```powershell
StreamsPlayer.exe --id "channel-guid" --url "https://example.test/live"
```

If the address contains credentials or cannot fit safely in a launch command, the shortcut or copied
command carries only the GUID. The app tells you when this happens. That entry works only while the
channel remains in your library; its address is never placed in the shortcut or command line.
Recreate shortcuts made by older versions to remove any address they already stored.

An ordinary launch without arguments starts nothing. Turn on **Resume playback on startup** on the
Playback page in Settings and a launch brings back whatever was playing when you last closed the app -
the radio station and every player window alike. It is off by default ([guide: Pick, play or receive a broadcast](https://serzhyale.github.io/StreamsPlayer/guide.html#play)).

## Command line

Scripts, scheduled tasks, shortcuts and other programs can give STREAMS Player commands. `StreamsPlayerCli.exe commands --json` lists all of them, [docs/CLI.md](docs/CLI.md) describes each one (its options, the answer it returns, its exit codes and PowerShell and cmd examples), and the [command-line section of the guide](https://serzhyale.github.io/StreamsPlayer/guide.html#command-line) summarizes how external commands work. A command is carried to the copy that is already running, and the process you start exits with the answer's exit code:

```powershell
StreamsPlayerCli.exe status
StreamsPlayerCli.exe playback stop --all
(Start-Process .\StreamsPlayer.exe -ArgumentList 'play','--url','https://example.org/live.mp3' -Wait -PassThru).ExitCode
```

`StreamsPlayerCli.exe` is the console companion that the zip, the installer and winget install beside `StreamsPlayer.exe`; it prints the answer on standard output for pipelines. The Microsoft Store package puts only `StreamsPlayer.exe` on the PATH. Commands that only control the player work at once. Commands that read your data (`playback status`, `open file`, `device screenshot`), write it (`record start`, `record stop`), control this PC's power and screen or send it off this PC (`broadcast start`, which broadcasts the microphone, the sound, the screen or a camera exactly as the Broadcast window does) are refused until you turn on **Let other programs ask STREAMS Player to work with my files, screen, clipboard or the network** in Settings. It is off by default and no command can turn it on; `broadcast start` also needs **Allow this PC to broadcast** on the Broadcasting page of Settings, which no command changes either. Thirty-five of the commands can also come from or go to your other devices through your exchange server: turn on listening in **Settings (Exchange server)** and allow the device in **External control**, and the same window lists the devices you can control in return; [docs/CLI.md](docs/CLI.md) marks them. `device exec` is accepted only from another device, never from a program on this PC.

## Development

| Area | Purpose |
| --- | --- |
| `src/StreamsPlayer.Core` | Platform-neutral catalog contracts, parsing, merge, and local persistence. |
| `src/StreamsPlayer.App` | WPF desktop application. |
| `src/StreamsPlayer.Cli` | Console companion of the command line (`StreamsPlayerCli.exe`), shipped beside the application. |
| `tests/StreamsPlayer.Core.Tests` | Unit and contract tests. |
| `tools/StreamsPlayer.CatalogHarness` | Live stream-bank diagnostic harness. |
| `docs/` | GitHub Pages product site and maintainer documentation. |

Run the fast checks - every check that takes 5 seconds or less, without a build:

```powershell
./scripts/check-fast.ps1
```

Run the release-style local check - a Release build, the whole test suite and every slower check:

```powershell
./scripts/check.ps1
```

Run the live-bank harness:

```powershell
dotnet run --project tools/StreamsPlayer.CatalogHarness -- artifacts/favicon-sample.png
```

`build.ps1` is a local Windows-app build flow: it creates a self-contained EXE
and places it in the local app folders. It does not commit, push, tag, or publish
a release. Use `-Deploy:$false` when only the ordinary solution build is needed.

Maintainer builds take the Google Desktop client's values from the process environment
`SP_DRIVE_CLIENT_ID` and `SP_DRIVE_CLIENT_SECRET`; MSBuild embeds them as assembly metadata.
Keep their source JSON outside every repository. The release workflow reads the matching GitHub
Actions secrets. A build without a client keeps Google sign-in unavailable.
For the owner's local builds, `build.ps1` also reads the Desktop client JSON from
`~/.fms-secrets/google-oauth/streamsplayer-desktop.json`, or from `-DriveClientFile` /
`SP_DRIVE_CLIENT_JSON`. Existing process values take precedence; the script restores them on exit.

## Privacy

STREAMS Player does not require an account and includes no advertising, analytics,
telemetry, or author-operated service. The optional exchange account belongs to a private server - your own, or one run by someone who invited you - never to a service of this product. Network access happens only on your
action: when you import the public catalog or accept the optional preview pack
it offers afterwards (both from GitHub); when you play, record or ask **About
channel** for a stream, or keep Grid mode active while visible video previews
refresh (all to that stream's own provider); when you listen to a
FastMediaSorter broadcast you imported (to that device on your local network, or -
when the descriptor names it and the LAN address is unreachable - through the
server named in the descriptor over TLS, forwarded by a temporary local proxy on 127.0.0.1
while it plays); and when you download the optional FFmpeg libraries in **Settings (Playback)**
(from a third-party GitHub project, `BtbN/FFmpeg-Builds`); and when you press
**Download schedule** in **Settings (Library)** (from the TV schedule address you entered
yourself). Local data leaves your device only if you
send it yourself - **Send logs to the author** prepares an archive and a message in
your own mail program, and never sends anything on its own. See the
[privacy page](https://serzhyale.github.io/StreamsPlayer/privacy.html) for details.

The optional Exchange source in Exchange server settings connects to your own server over TLS. Signing in sends your login, password or pairing code, device identity, product version and receiver capabilities; this program signs in only and never creates an account. Later connections use the device identity and device token. It holds one control connection with keepalives and reconnects while enabled; disabling it closes the connection. Import a connection string, a file or a QR picture in Exchange server settings, or paste or drop one in the main window. A connection string carries the server address and an optional certificate fingerprint, with no secret; an invitation inside it is checked and dropped, never sent or kept. Reading it only fills the form. The server's address and port are under Details in the form: check them before entering your password or pairing code; neither is kept. A supplied fingerprint must match, with no trust prompt. Without one, you approve the server fingerprint before signing in; a certificate renewed with the same key is accepted, and any other change needs your approval. Changing the account's password sends the old and the new password to your server once and keeps neither. Save as STANDARD sends the appearance, playback and interface settings you choose to your server, where its operator can read them, and Read STANDARD fetches them back; both run only when you press them, and folders, audio devices, window positions, history, passwords and keys are never sent. No local agent or second program is needed. The password and pairing code are discarded. The account, tokens and certificate pins are protected for your Windows user in separate files; signing out on this device forgets them. Diagnostic bundles omit that file and redact account values. Exchange connections begin only after your explicit source setup.

Broadcasting: the application can send four sources of this PC live - a microphone you choose, the sound the PC is playing, one whole monitor you choose and a camera you choose, the screen and the camera each optionally carrying one sound (the microphone or the system sound) in the same broadcast - to the exchange server of your own account or over your local network, only when you allow it in Settings and start each source yourself; it is off until then, nothing is captured while it is off, and the Broadcast button in the main window turns red while a source is live, and the Broadcast window, with a stop for each source, names the monitor or camera that is live. Video is H.264 up to 1280x720 at 30 frames per second, about 2 Mbit/s, made with Windows’ own encoder; no component is added. Everything on the chosen monitor is sent, including notifications and passwords, and content that Windows protects may come out blank. A PC signed in to a server only as a guest does not broadcast. Viewers and listeners connect over your local network, if you enable it, or through your exchange server. You can limit the number of viewers and listeners. Each direct viewer or listener uses this PC’s upload; through the exchange server this PC sends one copy for all of them. A broadcast link, file or QR code you hand out carries the title, addresses and keys that open the broadcast, and never the password. In Settings you choose how the password is made: a random password for each broadcast (the default), one you set (1 to 64 characters, kept only in the Windows secret store of your Windows account), or none, in which case anyone who gets the link can watch and listen. A change while you broadcast revokes the previous password at once. The Share menu of the Broadcast window copies the link, copies the password, shows the link as a QR code for a phone to scan and saves the descriptor file. Treat the link as a secret and share it only with people you choose. The account directory carries those keys in an encrypted box.

**Exchange server, broadcasting and encryption.** An exchange server is private: everyone runs their own, or uses one whose owner invited them. There is no public exchange server, and no exchange server is a service of this product. The exchange server connects your devices, so it knows the names of your account, devices, folders and broadcasts, sees which devices are online, and how much is sent and when. It cannot open what goes through it: folders and their files, broadcasts and the clipboard are encrypted on your device and opened only on your other devices or by the people you gave access to. To look inside, whoever runs the server would have to add a device of their own to your account, and it would appear in your list of devices. To sign in, this PC sends your login and your password or pairing code once, then its device identity, its device name (STREAMS Player, not the name of your PC), product, version, platform (Windows) and roles, its receiver capabilities and the public half of its encryption key. Commands from your other devices are accepted only after you turn them on in Settings (Exchange server) and allow those devices in External control: each command and its answer pass through the server sealed, so it sees that one device asked another and when, the sizes of the command and of the answer and whether an answer came, never the command, its values or its outcome. While the connection is on, the server sees that this device is online. When you broadcast, it receives the broadcast's title (for the screen and the camera it names the monitor or the camera), the fact that it is audio or video, and the audio or video itself, encrypted on this PC before it leaves; the private key never leaves this PC. Broadcasting stays off until you allow it in Settings, and you start each source yourself; only if you also turn on the option to start with the application do the sources you left chosen start again when the application starts, once the account is online. The device of a viewer or listener can record what it receives, and this program cannot prevent that. The camera of this PC is used in two ways, each for one thing only. The first is reading a connection QR when you press "Scan with the camera" in Settings: while the scan window is open, the picture is looked at in memory to find the QR; it is never stored, sent or logged, and the camera is released the moment the window closes. Where Windows reports no camera, that button is not offered. The second is broadcasting the picture from the camera you choose. You can start it from the Broadcast window or run "broadcast start --source camera" if you have allowed commands to send data in Settings. The picture is encoded on this PC and sent as that broadcast, and the camera is released when the broadcast stops. This program signs in and never creates an account. An account is deleted in Fast Media Sorter & Organizer for Android, or by asking whoever runs the server; [the exchange portal](https://serzhyale.github.io/FastMediaSorter_mob_v2/docs/media-exchange-portal/account-deletion.html) says how. Signing out on this device removes this device, not the account. See the [privacy page](https://serzhyale.github.io/StreamsPlayer/privacy.html) for the same statement in every site language.

Other users’ broadcasts need no exchange account. Each descriptor supplies its server address and optional certificate fingerprint; your own account and pin are never used for it. A broadcast protected by its own password asks for that password once, remembers it with the channel and sends it only to that broadcast’s server; a changed password is asked for again with one message, and nothing retries in the background. Any number of servers can be used over time. Up to 16 stream distribution proxies and server connection forwarders can be held open together; stopping playback releases its listener, and an idle listener closes after 30 seconds. Without a fingerprint, this PC checks the certificate. If it cannot verify it, compare the displayed fingerprint with the broadcaster before accepting it for this channel. Other channels do not inherit that trust.

This device keeps one exchange account of its own and a limited number of guest accounts beside it (Settings states the number); a guest account sees only what was given to it and announces nothing on its server. Signing in to a different own account asks first, signs the new account in, and only then leaves the current one; signing in again to the same account keeps the device identity. Signing out on this device asks the server to remove this device, then forgets the local connection even if the server is unavailable. Imported channels stay. If the server could not be notified, the app says the device may remain listed until another device removes it; it never retries in the background. When the account's password is changed elsewhere, this device is signed out, keeps the server and login, and asks for the new password; nothing retries.

Google sign-in is optional and requests only drive.appdata. Google receives the sign-in and API requests at accounts.google.com, oauth2.googleapis.com and www.googleapis.com. Only device names (fmsx-device-*) and broadcast announcements (fmsx-broadcast-*) in your hidden application data are read. This PC writes and renews its own announcements while broadcasting and removes them at the end; media never passes through Drive. The directory is polled only while its window is open and not minimized. The refresh token is protected for your Windows user. Signing out forgets it and asks Google to revoke access; a failed revocation is reported. Announcements stay in your Google account without additional end-to-end encryption.

**Commands from other programs.** STREAMS Player takes commands on its command line from scripts, scheduled tasks, shortcuts and other programs that run on this PC, in your Windows account and session only; it opens no network port for this. A command is carried to the copy that is already running, and the answer comes back to the program that asked. Commands that only control the player - show, play, pause, resume, stop, close, set the volume, add a stream, stop a broadcast, ask whether it is running - are always accepted. Commands that read your data (list what is playing now), write it (record into a folder the caller names) or send it off this PC (start a broadcast of the microphone, the sound, the screen or a camera) are refused until you turn on the Settings switch "Let other programs ask STREAMS Player to work with my files, screen, clipboard or the network". That switch is off by default and no command can turn it on. A broadcast started by a command also needs "Allow this PC to broadcast" in Settings and goes only where the Broadcast window's own start sends it - the local network and your exchange server as Settings allow; no other command sends your data off this PC. The same switch covers the commands that take a screenshot of the whole screen into your screenshots folder, open a broadcast resource file by its path, or control this PC's power and screen. A command from another device of your account takes a separate way: it is accepted only after you turn on listening and grant that device that kind of command, and a screenshot is answered with the path of the file, not with the picture. The builds downloaded from GitHub or installed with winget can also run one terminal command sent by a device you granted that kind to: it runs under your Windows account and never as administrator, its output goes back to that device sealed, and its text is kept whole in the log on this PC. The Microsoft Store build does not contain it.

## Ownership and license

STREAMS Player is independently owned and authored by
[Serhii Zhyhunenko / SerZhyAle](https://github.com/SerZhyAle).

Licensed under the [MIT License](LICENSE).
