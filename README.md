# GillCube

A couch-friendly game library for your emulated games. Browse with a controller, pick a game, and
play it. GillCube installs and sets up the emulator for you.

Your games can come from a [RomM](https://github.com/rommapp/romm) server or from folders on your
computer. With RomM, your saves sync back to the server.

GillCube is free and open source under the GPL-3.0. It is an independent project with no
affiliation to or endorsement from the RomM project. It used to be called RomBox,
and RomM Frontend before that.

![Carousel view](docs/images/carousel-view.jpg)

| Grid view | List view |
|---|---|
| ![Grid view](docs/images/grid-view.jpg) | ![List view](docs/images/list-view.jpg) |
| **The menu** | **System settings** |
| ![The menu, sliding in from the right](docs/images/menu.jpg) | ![PlayStation 2 settings](docs/images/system-settings.jpg) |

## Contents

- [What it does](#what-it-does)
- [Install](#install)
- [First launch](#first-launch)
- [Controls](#controls)
- [Playing games](#playing-games)
- [Systems and emulators](#systems-and-emulators)
- [Saves and BIOS](#saves-and-bios)
- [Play together](#play-together)
- [Request a game](#request-a-game)
- [Ports](#ports)
- [Controllers](#controllers)
- [Steam](#steam)
- [Settings](#settings)
- [Files](#files)
- [Troubleshooting](#troubleshooting)

## What it does

- **One press to play.** The first press of **A** installs the emulator, downloads the game and
  starts it.
- **RomM or local folders.** Sign in to a RomM server, or point GillCube at a games folder laid out
  the way ES-DE, EmuDeck or RetroArch do it.
- **Save sync** with RomM, and BIOS files fetched from RomM's firmware section.
- **Play together by streaming.** The host runs the game and guests join from GillCube or from a web
  browser. Guests need no game files and no emulator.
- **Controllers that work in every emulator** when GillCube runs from Steam with Steam Input.
- **Emulator settings in one place.** Resolution, renderer, widescreen and more for each system,
  set with a controller.
- **Ports**: console games rebuilt as PC programs, installed and set up for you when your RomM
  server offers them.
- **Portable.** Everything GillCube downloads stays in its own folder.

## Install

You need a 64-bit PC running Windows 10/11 or Linux.

1. Download `gillcube-windows.zip` or `gillcube-linux.zip` from
   [Releases](https://github.com/HowDoDownhill/rombox/releases/latest).
2. Extract it to any folder you can write to.
3. Run `gillcube.exe` on Windows or `gillcube.sh` on Linux.

Nothing else needs installing. When a new release is out, GillCube offers to install it, and your
games, saves and settings stay.

## First launch

A new install opens a short setup that works with a controller, keyboard or mouse:

1. **Look**: style, theme, game list view, game details layout and interface sounds.
2. **Where your games are**: a RomM server or a folder on your computer.
3. **Steam or controllers**: add GillCube to your Steam library, or choose how to set up controllers.

For RomM, enter your server details. All four are needed:

- **Server Address**: the full URL, such as `https://romm.example.com` or `http://192.168.1.50:8080`.
- **Username** and **Password**: your RomM login.
- **API Key**: create one in RomM under your profile, then **Client API Tokens**.

They are saved for next time. Your library, cover art and BIOS files then download in the
background.

For local games, choose the folder that has a folder for each console inside it, like `snes` or
`psx`. Starting from nothing? **Create Console Folders** makes them for you. GillCube leaves your
game files as they are.

Box art, logos and screenshots for local games come from
[libretro's thumbnail collection](https://github.com/libretro-thumbnails/libretro-thumbnails). The
game you select is identified by its file hash through [Hasheous](https://hasheous.org), which
supplies its publisher and year. Both can be turned off in Game List Settings. Save sync and
collections need a RomM library.

To go through setup again, choose **Settings > General Settings > Run Setup Again**.

## Controls

Button names follow an Xbox controller. The bar at the bottom of the screen always shows what
each button does right now.

| Action | Controller | Keyboard |
|---|---|---|
| Move | D-pad or left stick | Arrow keys |
| Play, install or confirm | A | Enter |
| Choose between emulator and ports | Hold A on a game with a port | |
| Port settings | Hold Start on a game with a port that is set up | |
| Back | B | Escape (in menus) |
| Previous or next system | LB or RB | Page Up or Page Down |
| Pick a system from a list | Hold RB | |
| Jump to the next letter | Left or Right (carousel and list views) | Left or Right |
| Show installed games only | B | |
| Installs | Y | Backspace |
| Delete a downloaded game | X, then hold to confirm | Delete |
| Start menu | Start, or LB and RB together | Escape (from the game list) |
| Switch between systems and collections | View | Tab |
| Search | | Type while the game list is selected |
| GillCube menu during a game (Windows) | Hold in both sticks (L3 and R3) for a second | |
| Close a running emulator | Hold View for 2 seconds | |

The mouse works too: click a game to select it and double-click to play it.

## The menu during a game

*Windows.* Hold in both sticks for a second while a game runs, and GillCube's menu opens over the
game. A note in the corner says so for a few seconds each time a game starts. The menu has:

- **Back to the Game**. **B** or **Start** also go back.
- **Upload Saves Now** sends the save the game last wrote to RomM, so another device can pick it
  up without you quitting.
- **Take a Screenshot** saves a picture of the game in GillCube's `screenshots` folder.
- **Copy Join Code** and **Copy Browser Link** while you host a session, with who's playing.
- **Quit Game** closes the game and uploads its saves. "Quitting..." shows until it has closed.

The menu takes the focus while it's open, and the game gets it back when you return. Dolphin and
RetroArch have **Pause When You Switch Away** in their settings pages, to pause the game while the
menu is open. Dolphin starts in borderless fullscreen so the menu can show over it.

## Playing games

Select a game and press **A**. GillCube installs the emulator if it is missing, then downloads the
game. Press **A** again to play. Progress shows on the Installs page (**Y**).

A game with a port asks whether to use the emulator or the port. Hold **A** to choose again.

To leave a game, hold **View** for two seconds. You can change this combination in
**Settings > Input Settings**.

The **Start** menu slides in from the right with everything else, under these headings:

- **Emulator**: launch, update or uninstall the current system's emulator, choose its BIOS, and
  download the system's BIOS files from RomM again.
- **Library**: favorites, a random game, refreshing your library, and **Open ROMs Folder**.
- **Ports**: get, update, remove and report on ports, and open a port's own launcher, when your
  server offers them.
- **Play Together**: host or join a session, and assign controllers to players.
- **GillCube**: **Settings**, a shortcut to the current system's settings page,
  **Report a Problem**, and **Quit**.

Deleting a game or uninstalling an emulator asks first, and you hold the button to confirm. Your
saves stay.

## Systems and emulators

GillCube installs the emulator a system needs the first time you play one of its games.

| Systems | Emulator | Alternative |
|---|---|---|
| NES, SNES, Game Boy, GBC, GBA, DS, PS1, Genesis, Master System, Sega CD, 32X | RetroArch | Snes9x, mGBA, melonDS, DuckStation, ares |
| Saturn, Arcade, Neo Geo, Atari, PC Engine, MSX, C64, Amiga, WonderSwan, 3DO and more | RetroArch | |
| Nintendo 64 | gopher64 | RetroArch |
| GameCube, Wii | Dolphin | |
| Wii U | Cemu | |
| Nintendo Switch | Eden | |
| 3DS | Azahar | |
| PlayStation 2 | PCSX2 | |
| PlayStation 3 | RPCS3 | |
| PlayStation 4 | shadPS4 | |
| Xbox | xbased | xemu |
| Xbox 360 | Xenia Canary | Xenia Canary through Proton (Linux) |
| PC games | none needed | |
| PSP | PPSSPP | RetroArch |
| Dreamcast | Flycast | RetroArch |

Each system's settings page lets you switch emulators and, for RetroArch, cores. The page also
starts with a note on how much computer the system needs.

PlayStation 3 needs Sony's system software file and, for encrypted disc images, disc keys. GillCube
installs both for you once they are in your library.
[Advanced configuration](docs/ADVANCED.md#playstation-3-rpcs3) explains where to put them and
which kinds of PS3 game copy work.

Wii U games play best as `.wua` archives, which need no keys. Disc images need a `keys.txt`.
[Advanced configuration](docs/ADVANCED.md#wii-u-cemu) explains where to put it and which kinds of
Wii U game copy work.

Nintendo Switch games start in Eden. Eden needs your console's keys and system files: add the
keys and the firmware to the Nintendo Switch platform's firmware in RomM, each as a zip or as loose
files. Update and add-on files kept in the game's folder load with the game.
[Advanced configuration](docs/ADVANCED.md#nintendo-switch-eden) explains the files, saves and
controllers.

PlayStation 4 games start in shadPS4, an early emulator that runs a limited set of games. Each
game is an extracted game folder; shadPS4 has no way to open a `.pkg` file.
[Advanced configuration](docs/ADVANCED.md#playstation-4-shadps4) explains the game format, the
system files some games need and where saves go.

Xbox games start in xbased, which needs no BIOS files, and their saves sync with RomM. xemu is the
alternative and needs two files from a console; it keeps every save in one disk image, so those
saves stay on this computer. Xbox 360 games start signed in to a profile GillCube makes for you, and
their saves sync with RomM.
[Advanced configuration](docs/ADVANCED.md#xbox) covers all three.

**PC games** need no emulator. Keep each game as one `.zip` or `.7z` of its folder under the
Windows platform. **Install** downloads and unpacks it, and **Play** starts it. On Linux and Steam
Deck it runs through the Proton that Steam installed. See
[Advanced configuration](docs/ADVANCED.md#pc-games).

## Saves and BIOS

**Saves** sync with RomM automatically. Before a game starts, any newer save on the server is
downloaded. When the emulator closes, changed saves are uploaded. All saves live in the `saves`
folder, so reinstalling an emulator leaves them alone and one folder is your whole backup.
With RomM 5.5 or later, RomM keeps the last 10 versions of each save, and its Save data tab can go
back to an earlier one. If a save changed on two devices, the newer one is kept and the other
stays in RomM's history.
With RomM 5.5 or later, a game whose only save on RomM came from a different emulator gets that
save converted for yours the first time you play it, on the systems RomM can convert (Game Boy,
GBA, DS, PS1, PS2, PSP, GameCube, 3DS, Mega Drive, Master System, 32X and others). PSP saves also move between
PPSSPP and RetroArch. DuckStation finds a converted save only when the game's file name matches
DuckStation's own title for the game.

**BIOS files** are downloaded from RomM's firmware section. With a local library, put them in the
`bios` folder under the system's name. If a system has more than one, choose it from
**Start > Select Bios For Emulator**. After a BIOS file changes on RomM, choose
**Start > Update BIOS Files** on that system to download it again. Games use the new files the
next time they start.

## Play together

One player hosts and GillCube streams their game to everyone else. Guests see and hear the game and
play with their own controllers. Only the host needs the game and the emulator, and it works for
every system.

1. The host chooses **Start > Host Session**, then **Choose a Game** in the lobby. A join code is
   copied to the clipboard.
2. Guests with GillCube choose **Start > Join Session**. Players on the same home network are found
   automatically. Anyone else types or pastes the host's code.
3. Guests without GillCube can join from Chrome, Edge or Firefox. The host chooses
   **Browser Link** in the lobby, which copies the link, and sends them the link. A browser guest with no controller
   can play on the keyboard.
4. The host presses **Start Game**.

**LAN games.** With **Mode** in the lobby set to **LAN**, everyone plays their own copy of the game
and GillCube connects the copies as if they were on one network, also across the internet. No driver
is needed. The lobby's main button installs what a player is missing, and the lobby says what to
choose in the game. It works with:

- **Original Xbox games with System Link**, such as Halo. Everyone needs their own copy of the game
  and [xbased](https://github.com/crazyriddler/xbased), up to 9 players.
- **GameCube games with a LAN mode:** Mario Kart: Double Dash, Kirby Air Ride and 1080 Avalanche.
  Everyone needs their own copy of the game and Dolphin. Double Dash wants a very quick connection,
  so it suits players who live near each other.
- **PSP games with an Ad Hoc mode.** Everyone needs their own copy of the game and PPSSPP 2.0 or
  newer. Up to 16 players, if the game allows it.
- **Ports with LAN play.** Mario Kart World, Halo: Combat Evolved, Halo 3 and MechAssault have it.
  Every player needs the port, built from their own copy, in the same version.

**Friends.** **Start > Friends** shows who else on your RomM server is using GillCube: who is online, what
they play and who is hosting. Choose a friend who is hosting to send a request to join. They
accept or decline, and a request ends after two minutes. Your own status is a small public note on the server
that everyone with an account there can read. When you accept someone, the note carries your join code
encrypted, and only that player can open it. Turn off **Show When I'm Online** in the settings to
remove the note.

**Settings > Session Settings** sets the picture quality (5 to 50 Mbit/s), the picture size (720p
up to 4K) and how a game wider than 16:9 is sent.

Good to know:

- **Windows hosts need the ViGEmBus driver.** GillCube explains it and asks before installing it the
  first time you host. Guests need no driver.
- **Across the internet**, the host's router has to open UDP ports 55440, 55450 and 55451, and
  55470 for LAN games. GillCube asks the router to do it. If the router refuses, forward those ports to the host.
- **Browser guests** need a host on Windows 11 or Linux, and should join before the host presses
  Start Game. Phones and tablets have no on-screen buttons yet.
- **Linux guests** need FFmpeg installed (the `ffmpeg` package).
- Higher picture quality and larger sizes need more upload speed from the host.

## Request a game

With a [GG Requestz](https://github.com/XTREEMMAK/ggrequestz) server set up in **Settings > Game
Requests**, **Start > Request a Game** lets you look up a game that isn't in your library and ask
for it.

![Discover, with popular games and new releases](docs/images/requests.jpg)

- **Discover** shows your requests, popular games and new releases. **Search** fills in as you type.
- Pick a game, press **Request** and choose its console.
- **My Requests** shows where each request stands. The game appears in your library once it's added.

## Ports

A port is a console game rebuilt as its own PC program, such as Zelda 64: Recompiled or
Star Fox 64 Recompiled. GillCube finds, installs, sets up and updates them.

Ports come from the RomM server you sign in to, and GillCube shows them only when that server
offers them. On any other server, or with a local games folder, nothing about ports appears. A port
you already installed stays on your computer and shows again when you sign back in to its server.
[Offering ports from your own server](docs/SERVER-RECOMPS.md) explains how a server offers them.

On a server with ports:

- A game in your library that has a port carries a **Port Available** badge. Choose
  **Start > Get a Port** to see the choices and install one. Only ports that passed a virus
  check are offered, and each download is checked before it's installed.
- Each choice says what setting it up takes. **Works with a controller** means you never need
  anything else. **Needs a mouse and keyboard to set up** means the first start, or the
  port's installer, has steps a controller can't do. Ports that work with a controller are
  listed first.
- A few ports only come as an installer. GillCube opens it with GillCube's folder already filled
  in. Click through it without changing the folder, and GillCube finishes the rest.
- An installed port shows on its game's card with a **Port** badge. The first time you press
  **A**, GillCube asks whether to use the emulator or the port, and remembers.
  **Start > Play With** changes it.
- Ports that still have problems are hidden. **Settings > Game List Settings > Show Experimental
  Ports** lists them, marked Experimental, and GillCube says what goes wrong before you install one.
- GillCube gives the port your copy of the game, fills in its settings and starts it fullscreen.
  N64 ports get a link to your ROM file, which takes no extra space.
- A port with its own launcher has a button for it in the **Start** menu.
- **Start > Get a Port** offers updates, and **Start > Remove a Port** removes one. Deleting a game
  removes its port as well. The port's saves and settings stay every time.
- **Start > Report on This Port** tells your server how a port runs. Answers show under
  **Start > Report Replies**.
- A game on a console GillCube has no emulator for yet, such as the Switch 2 or the PS5, is listed
  when it has a port. Its button says **Get a Port**, and once one is installed, **Play**
  starts it. The game's own file is never downloaded to play.

Port saves stay on this computer for now. A port needs a copy of its game in your library.

[Advanced configuration](docs/ADVANCED.md#recomps) has the details.

## Controllers

Any controller your PC recognises works in the app. For games:

- **Windows**: start the app from Steam with Steam Input on, and the app points each emulator at
  every player's controller. At first startup the app asks how to set up controllers:
  - **Steam Input** (recommended). Outside Steam, this choice adds GillCube to your Steam library
    and restarts it from there.
  - **Manual**, to set up each emulator yourself.

  Steam sets player order. [Controller setup](docs/CONTROLLERS.md) has a guide for each method.
- **Linux**: emulators use your controller directly, and the app points Dolphin and gopher64 at
  each player's controller when a game starts.
- **Wii** games use real Wii Remotes over Bluetooth. Press 1+2 on the remote while the game runs.
- **Ports and PC games**: if a controller's buttons come out wrong, choose **Map a Controller** in
  **Settings > Input Settings** and press each button as it's shown. Guitars work too.

System settings pages have more controller options:

- **Show Controller Mappings** on GameCube, Wii, PlayStation and PlayStation 2 changes which
  controller button does each console button. It needs Steam Input.
- **Multitap** on PlayStation and PlayStation 2 allows up to four controllers.
- **Use a Wii Bluetooth Adapter for Wii Remotes** hands a USB Bluetooth adapter to Dolphin, so Wii
  Remotes connect as they do to a console. Use a second adapter for this, so your computer keeps
  its own Bluetooth. On Windows, install the WinUSB driver for that one adapter with
  [Zadig](https://zadig.akeo.ie/) first. Windows then leaves that adapter to Dolphin.
  [Advanced configuration](docs/ADVANCED.md#wii-bluetooth-adapter-dolphin) has the steps for
  Windows and Linux.

## Steam

GillCube is free and adds itself to your Steam library as a non-Steam game. On Windows and Linux,
when GillCube starts outside Steam and finds Steam installed, it offers to do this and restart from
Steam. That gets you:

- **Steam Input**: every controller works, and each emulator gets the right one for every player.
- **Steam Deck Game Mode and Big Picture**, with full controller navigation.
- **The Steam overlay, Remote Play and Steam Link.**

If you skip it, games work the same and you set up controllers in each emulator yourself.
**Don't Ask Again** stops the offer. **Settings > Input Settings > Steam Library** has the same
button.

Steam only reads new library entries when it starts, so GillCube closes Steam if it is open, adds
its shortcut with library artwork and Steam Input turned on, and starts itself again through
Steam. If you move the GillCube folder, the offer comes back to fix the shortcut.

**Fix Steam Entry and Restart Steam** on the same settings row writes the Steam
library entry again with its artwork and reopens Steam. Use it when the entry lost its artwork or
its Steam Input setting.

## Settings

Open **Start > Settings**.

- **Game List Settings**: Carousel, Grid or List view, the **Large Image** or **Box Art** game
  details layout, hiding games without cover art, and showing empty systems. With local folders,
  this is also where you turn off **Download Box Art** and **Download Game Info**.
- **General Settings**: your library and **Run Setup Again**, which switches between RomM and local
  folders; style, app theme, background style, interface size (useful on a TV or a
  handheld), interface sounds, and on Windows a preference for the dedicated GPU. The styles
  are **Glass**, **Crystal**, **Neon**, **Outline**, **Retro** and **Simple**. **Simple** uses flat
  colours and redraws the screen only when something changes, which is easier on laptops and
  handhelds. The others have animated backgrounds. The **Cover Wall** background is made of your own
  games' covers, **Artwork** shows the selected game's fan art when your RomM server has it, and
  **Wallpaper** shows a picture you pick.
- **Input Settings**: the combination that closes an emulator and how long to hold it, the Steam
  Library row, and on Windows the Controller Setup method.
- **Session Settings**: picture quality and size when you host, and smoothing and connection
  details when you join.
- **Each system**: which emulator it uses and that emulator's options under headings such as
  Display, System and Controllers. Depending on the emulator these cover resolution, aspect ratio,
  VSync, renderer, texture filtering, widescreen patches, an FPS counter, and for RetroArch the
  core.

## Files

Everything lives in the app folder.

| Folder | Contents |
|---|---|
| `roms` | Downloaded games |
| `saves` | All saves, one folder per emulator |
| `bios` | BIOS and firmware |
| `emulators` | Installed emulators |
| `recomps` | Ports GillCube installed, with their settings and saves |
| `screenshots` | Screenshots taken from the menu during a game, by system |
| `config.cfg` | Your settings and login. It holds your password in plain text, so keep it private. |

To move games, saves, BIOS or emulators to another drive, see
[Advanced configuration](docs/ADVANCED.md).

## Troubleshooting

- **Can't log in**: check the server address includes `http://` or `https://` and the port,
  and that the API key is still valid in RomM.
- **A game won't start**: open the system's settings and try reinstalling its emulator, or pick
  a different one. Some systems (PS1, PS2, PS3) need a BIOS or system software file.
- **Wrong buttons or no controller in a game**: on Windows, check **Controller Setup** in
  **Settings > Input Settings** matches how you started the app. See
  [Controller setup](docs/CONTROLLERS.md#when-a-controller-does-not-work).
- **Guests can't connect to a session**: check the host's router allows UDP ports 55440, 55450
  and 55451, or forward them to the host.
- **Guests can watch but can't play**: on a Windows host, install the ViGEmBus driver when GillCube
  offers it. Browser guests have to join before the game starts.
- **Report a problem**: choose **Start > Report a Problem**. If your server offers ports, the
  report goes to the person who runs it as a private note, with GillCube's recent log. Known names,
  addresses and codes are taken out first. Answers show under **Start > Report Replies**.
  Otherwise GillCube saves a report file and opens GitHub, where you can attach it. You can also
  open an [issue](https://github.com/HowDoDownhill/rombox/issues) yourself and include
  `gillcube.console.exe` output on Windows, or the terminal output of `gillcube.sh`
  on Linux.

## For emulator authors and tinkerers

[Advanced configuration](docs/ADVANCED.md) covers `config.cfg`, choosing emulators per system,
adding a new emulator and its settings, and custom themes.
