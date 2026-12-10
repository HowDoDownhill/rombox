# RomBox

A couch-friendly game library for your emulated games. Browse with a controller, pick a game, and
play it. RomBox installs and sets up the emulator for you.

Your games can come from a [RomM](https://github.com/rommapp/romm) server or from folders on your
computer. With RomM, your saves sync back to the server.

RomBox is free and open source under the GPL-3.0. It is an independent project with no
affiliation to or endorsement from the RomM project. Until version 1.2.2 it was called RomM
Frontend.

![Carousel view](docs/images/carousel-view.jpg)

| Grid view | List view |
|---|---|
| ![Grid view](docs/images/grid-view.jpg) | ![List view](docs/images/list-view.jpg) |

## Contents

- [What it does](#what-it-does)
- [Install](#install)
- [First launch](#first-launch)
- [Controls](#controls)
- [Playing games](#playing-games)
- [Systems and emulators](#systems-and-emulators)
- [Saves and BIOS](#saves-and-bios)
- [Play together](#play-together)
- [Recomps](#recomps)
- [Controllers](#controllers)
- [Steam](#steam)
- [Settings](#settings)
- [Files](#files)
- [Troubleshooting](#troubleshooting)

## What it does

- **One press to play.** The first press of **A** installs the emulator, downloads the game and
  starts it.
- **RomM or local folders.** Sign in to a RomM server, or point RomBox at a games folder laid out
  the way ES-DE, EmuDeck or RetroArch do it.
- **Save sync** with RomM, and BIOS files fetched from RomM's firmware section.
- **Play together by streaming.** The host runs the game and guests join from RomBox or from a web
  browser. Guests need no game files and no emulator.
- **Controllers that work in every emulator** when RomBox runs from Steam with Steam Input.
- **Emulator settings in one place.** Resolution, renderer, widescreen and more for each system,
  set with a controller.
- **Recomps** through RecompLauncher (test builds).
- **Portable.** Everything RomBox downloads stays in its own folder.

## Install

You need a 64-bit PC running Windows 10/11 or Linux.

1. Download `rombox-windows.zip` or `rombox-linux.zip` from
   [Releases](https://github.com/HowDoDownhill/rombox/releases/latest).
2. Extract it to any folder you can write to.
3. Run `rombox.exe` on Windows or `rombox.sh` on Linux.

Nothing else needs installing. Updates are offered in the app when a new release is out.

**Test builds** carry new features before they are finished and may have problems. Turn on
**Settings > General Settings > Get Test Builds Early** to be offered them. This page marks
features that are only in test builds so far. Turn the switch off and RomBox offers to go back to
the latest full release.

## First launch

A new install opens a short setup that works with a controller, keyboard or mouse:

1. **Look**: style, theme, game list view, game details layout and interface sounds.
2. **Where your games are**: a RomM server or a folder on your computer.
3. **Steam or controllers**: add RomBox to your Steam library, or choose how to set up controllers.

For RomM, enter your server details. All four are needed:

- **Server Address**: the full URL, such as `https://romm.example.com` or `http://192.168.1.50:8080`.
- **Username** and **Password**: your RomM login.
- **API Key**: create one in RomM under your profile, then **Client API Tokens**.

They are saved for next time. Your library, cover art and BIOS files then download in the
background.

For local games, choose the folder that has a folder for each console inside it, like `snes` or
`psx`. Starting from nothing? **Create Console Folders** makes them for you. RomBox leaves your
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
| Play, download or confirm | A | Enter |
| Back | B | Escape (in menus) |
| Previous or next system | LB or RB | Page Up or Page Down |
| Pick a system from a list | Hold RB | |
| Jump to the next letter | Left or Right (carousel and list views) | Left or Right |
| Show installed games only | B | |
| Downloads | Y | Backspace |
| Delete a downloaded game | X, then hold to confirm | Delete |
| Start menu | Start, or LB and RB together | Escape (from the game list) |
| Quick Actions ring | LT and RT together | F5 |
| Switch between systems and collections | View | Tab |
| Search | | Type while the game list is selected |
| Close a running emulator | Hold View for 2 seconds | |

The mouse works too: click a game to select it and double-click to play it.

The **Quick Actions ring** holds Random Game, Downloads, Settings and Installed Only. Point the
stick or D-pad at one and press **A**.

## Playing games

Select a game and press **A**. The first press does whatever is needed next: install the
emulator, download the game, then play it. Progress shows on the Downloads page (**Y**).

To leave a game, hold **View** for two seconds. You can change this combination in
**Settings > Input Settings**.

The **Start** menu slides in from the right with everything else, under four headings:

- **Emulator**: launch, update or uninstall the current system's emulator, and choose its BIOS.
- **Library**: favorites, a random game, refreshing your library, **Open ROMs Folder**, and
  recomps.
- **Play Together**: host or join a session, and assign controllers to players.
- **RomBox**: **Settings**, a shortcut to the current system's settings page (test builds), and
  **Quit**.

Deleting a game or uninstalling an emulator asks first, and you hold the button to confirm. Your
saves stay.

## Systems and emulators

RomBox installs the emulator a system needs the first time you play one of its games.

| Systems | Emulator | Alternative |
|---|---|---|
| NES, SNES, Game Boy, GBC, GBA, DS, PS1, Genesis, Master System, Sega CD, 32X | RetroArch | Snes9x, mGBA, melonDS, DuckStation, ares |
| Saturn, Arcade, Neo Geo, Atari, PC Engine, MSX, C64, Amiga, WonderSwan, 3DO and more | RetroArch | |
| Nintendo 64 | gopher64 | RetroArch |
| GameCube, Wii | Dolphin | |
| 3DS | Azahar | |
| PlayStation 2 | PCSX2 | |
| PlayStation 3 (test builds) | RPCS3 | |
| Xbox (test builds) | xbased | xemu |
| Xbox 360 (test builds) | Xenia Canary | Xenia Canary through Proton (Linux) |
| PC games (test builds) | none needed | |
| PSP | PPSSPP | RetroArch |
| Dreamcast | Flycast | RetroArch |

Each system's settings page lets you switch emulators and, for RetroArch, cores. In test builds
the page also starts with a note on how much computer the system needs.

PlayStation 3 needs Sony's system software file and, for encrypted disc images, disc keys. RomBox
installs both for you once they are in your library.
[Advanced configuration](docs/ADVANCED.md#playstation-3-rpcs3) explains where to put them and
which kinds of PS3 game copy work.

Xbox games start in xbased, which needs no BIOS files. xemu is the alternative and needs two files
from a console. Xbox 360 games start signed in to a profile RomBox makes for you, and their saves
sync with RomM.
[Advanced configuration](docs/ADVANCED.md#xbox) covers all three.

**PC games** need no emulator. Keep each game as one `.zip` or `.7z` of its folder under the
Windows platform. **Install** downloads and unpacks it, and **Play** starts it. On Linux and Steam
Deck it runs through the Proton that Steam installed. See
[Advanced configuration](docs/ADVANCED.md#pc-games).

## Saves and BIOS

**Saves** sync with RomM automatically. Before a game starts, any newer save on the server is
downloaded. When the emulator closes, changed saves are uploaded. All saves live in the `saves`
folder, so reinstalling an emulator leaves them alone and one folder is your whole backup.

**BIOS files** are downloaded from RomM's firmware section. With a local library, put them in the
`bios` folder under the system's name. If a system has more than one, choose it from
**Start > Select Bios For Emulator**.

## Play together

One player hosts and RomBox streams their game to everyone else. Guests see and hear the game and
play with their own controllers. Only the host needs the game and the emulator, and it works for
every system.

1. The host selects a game and chooses **Start > Host Session**. A join code is copied to the
   clipboard.
2. Guests with RomBox choose **Start > Join Session**. Players on the same home network are found
   automatically. Anyone else types or pastes the host's code.
3. Guests without RomBox can join from Chrome, Edge or Firefox. The host presses
   **Copy Browser Link** in the lobby and sends them the link. A browser guest with no controller
   can play on the keyboard.
4. The host presses **Start Game**.

**Settings > Session Settings** sets the picture quality (5 to 50 Mbit/s), the picture size (720p
up to 4K) and how a game wider than 16:9 is sent.

Good to know:

- **Windows hosts need the ViGEmBus driver.** RomBox explains it and asks before installing it the
  first time you host. Guests need no driver.
- **Across the internet**, the host's router has to open UDP ports 55440, 55450 and 55451. RomBox
  asks the router to do it. If the router refuses, forward those ports to the host.
- **Browser guests** need a host on Windows 11 or Linux, and should join before the host presses
  Start Game. Phones and tablets have no on-screen buttons yet.
- **Linux guests** need FFmpeg installed (the `ffmpeg` package).
- Higher picture quality and larger sizes need more upload speed from the host.

## Recomps

*Test builds.* A recomp is a console game rebuilt as its own PC program. RomBox works with
[RecompLauncher](https://github.com/elripalda/RecompLauncher), which finds, installs and updates
them.

- **Start > Install RecompLauncher** downloads it into RomBox's folder.
- An installed recomp appears under its console with a **Recomp** badge, and **A** starts it with
  no emulator.
- A game in your library that has a recomp carries a **Recomp Available** badge. Choose
  **Start > Get the Recomp of This Game** to see the list and open one in RecompLauncher.

[Advanced configuration](docs/ADVANCED.md#recomps) has the details.

## Controllers

Any controller your PC recognises works in the app. For games:

- **Windows**: start the app from Steam with Steam Input on, and the app points each emulator at
  every player's controller. At first startup the app asks how to set up controllers:
  - **Steam Input** (recommended). Outside Steam, this choice adds RomBox to your Steam library
    and restarts it from there.
  - **Manual**, to set up each emulator yourself.

  Steam sets player order. [Controller setup](docs/CONTROLLERS.md) has a guide for each method.
- **Linux**: emulators use your controller directly, and the app points Dolphin and gopher64 at
  each player's controller when a game starts.
- **Wii** games use real Wii Remotes over Bluetooth. Press 1+2 on the remote while the game runs.

In test builds, system settings pages add more controller options:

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

RomBox is free and adds itself to your Steam library as a non-Steam game. On Windows and Linux,
when RomBox starts outside Steam and finds Steam installed, it offers to do this and restart from
Steam. That gets you:

- **Steam Input**: every controller works, and each emulator gets the right one for every player.
- **Steam Deck Game Mode and Big Picture**, with full controller navigation.
- **The Steam overlay, Remote Play and Steam Link.**

If you skip it, games work the same and you set up controllers in each emulator yourself.
**Don't Ask Again** stops the offer. **Settings > Input Settings > Steam Library** has the same
button.

Steam only reads new library entries when it starts, so RomBox closes Steam if it is open, adds
its shortcut with library artwork and Steam Input turned on, and starts itself again through
Steam. If you move the RomBox folder, the offer comes back to fix the shortcut.

In test builds, **Fix Steam Entry and Restart Steam** on the same settings row writes the Steam
library entry again with its artwork and reopens Steam. Use it when the entry lost its artwork or
its Steam Input setting.

## Settings

Open **Start > Settings**.

- **Game List Settings**: Carousel, Grid or List view, the **Large Image** or **Box Art** game
  details layout, hiding games without cover art, and showing empty systems. With local folders,
  this is also where you turn off **Download Box Art** and **Download Game Info**.
- **General Settings**: your library and **Run Setup Again**, which switches between RomM and local
  folders; style, app theme, background style, interface size (useful on a TV or a
  handheld), interface sounds, **Get Test Builds Early**, and on Windows a preference for the
  dedicated GPU. **Glass** has animated backgrounds and frosted panels. **Simple** uses flat
  colours and redraws the screen only when something changes, which is easier on laptops and
  handhelds.
- **Input Settings**: the combination that closes an emulator and how long to hold it, the Steam
  Library row, and on Windows the Controller Setup method.
- **Session Settings**: picture quality and size when you host, and smoothing and connection
  details when you join.
- **Each system**: which emulator it uses and that emulator's options under headings such as
  Display, System and Controllers. Depending on the emulator these cover resolution, aspect ratio,
  VSync, and for RetroArch the core. Test builds add renderer, texture filtering, widescreen
  patches, an FPS counter and more.

## Files

Everything lives in the app folder.

| Folder | Contents |
|---|---|
| `roms` | Downloaded games |
| `saves` | All saves, one folder per emulator |
| `bios` | BIOS and firmware |
| `emulators` | Installed emulators |
| `recomplauncher` | RecompLauncher, when RomBox installed it |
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
- **Guests can watch but can't play**: on a Windows host, install the ViGEmBus driver when RomBox
  offers it. Browser guests have to join before the game starts.
- **Report a problem**: open an
  [issue](https://github.com/HowDoDownhill/rombox/issues) and include
  `rombox.console.exe` output on Windows, or the terminal output of `rombox.sh`
  on Linux.

## For emulator authors and tinkerers

[Advanced configuration](docs/ADVANCED.md) covers `config.cfg`, choosing emulators per system,
adding a new emulator and its settings, and custom themes.
