# Advanced configuration

For players who want to edit files by hand, and for anyone adding an emulator. Everything
here can be left alone in normal use.

- [config.cfg](#configcfg)
- [Choosing emulators per system](#choosing-emulators-per-system)
- [Adding an emulator](#adding-an-emulator)
- [Emulator settings](#emulator-settings)
- [Controller bindings](#controller-bindings)
- [PlayStation 3 (RPCS3)](#playstation-3-rpcs3)
- [PlayStation 4 (shadPS4)](#playstation-4-shadps4)
- [Nintendo Switch (Eden)](#nintendo-switch-eden)
- [Wii U (Cemu)](#wii-u-cemu)
- [Custom themes](#custom-themes)

## config.cfg

Created in the app folder on first run (on a Mac, `~/Library/Application Support/GillCube`).
Close the app before editing it.

### `[Paths]`

| Key | Default | Contents |
|---|---|---|
| `RomsPath` | `roms/` | Downloaded games |
| `BiosPath` | `bios/` | BIOS and firmware |
| `EmulatorsPath` | `emulators/` | Installed emulators |
| `SavesPath` | `saves/` | All saves, one folder per emulator |

These four can point anywhere, for example another drive. Downloads, install scripts, tools and
cached art always stay in the app folder.

Each emulator's own save folder is a link into `SavesPath`, so the emulator writes where it
always does and the data lands in the store.

### `[RomM]`

`Host`, `Username`, `Password`, `ApiKey`, and `ValidLoginLastUsed`.

> [!WARNING]
> `Password` is stored in plain text.

### `[UI]`

| Key | Values |
|---|---|
| `GameListView` | `Carousel`, `Grid`, `List` |
| `AppTheme` | Any theme listed in the app, `Match System`, or one from `themes.json`. New installs start on `Dark` |
| `AppStyle` | `Glass`, `Crystal`, `Neon`, `Outline`, `Retro` (animated backgrounds) or `Simple` (flat colours, redraws only on change) |
| `AppBackground` | `Flow`, `Mesh`, `Silk`, `Horizon`, `Blobs`, `Waves`, `Aurora`, `Bokeh`, `Grid`, `Gradient`, `Solid`, `Stars`, `Nebula`, `Ribbon`, `Contours`, `Water`, `Hexagons`, `Facets`, `Sunset`, `Rain`, `Embers`, `Snow`, `Cover Wall`, `Artwork`, `Wallpaper`. Every style except Simple |
| `AppWallpaper` | The picture the `Wallpaper` background shows |
| `DetailsLayout` | `Hero` (large image) or `Box` (box art and a list of facts) |
| `UiSounds` | `true` plays interface sounds |
| `InterfaceSize` | `Auto`, `85%`, `100%`, `115%`, `130%`, `150%` |
| `HideGamesWithoutBoxArt` | `true` or `false` |
| `ShowAllSystems` | `true` also lists the consoles GillCube has no emulator for, with every game on them |

### `[Library]` and `[Setup]`

| Key | Contents |
| --- | --- |
| `Library/Source` | `RomM` or `Local` |
| `Library/LocalPath` | The root of a local library, holding one folder per system |
| `Library/ScrapeArtwork` | `true` downloads art for a local library from libretro's thumbnail server |
| `Library/ScrapeGameInfo` | `true` sends the selected local game's file hash to Hasheous to identify it |
| `Setup/Complete` | `false` shows the setup wizard at the next start |

### `[Input]`

| Key | Meaning |
|---|---|
| `EmulatorCloseHotkeys` | Godot `JoyButton` numbers held together to close an emulator. Default `[4]`, the View button. |
| `EmulatorCloseHotkeyCount` | How many of them must be held |
| `EmulatorCloseHoldSeconds` | How long to hold them. Default `2.0`. |

## Choosing emulators per system

The easiest way is each system's page in **Settings**. That choice is stored under
`[PreferredEmulators]` in `config.cfg`.

`emulators/EmulatorMap.json` lists which emulators can run each system, first entry as the
default. It is created on first run:

| Systems | Default | Alternative |
|---|---|---|
| NES, SNES, Game Boy, GBC, GBA, DS, PS1, Genesis, Master System, Sega CD, 32X | RetroArch | the standalone emulator |
| Saturn, Arcade, Neo Geo, Atari, PC Engine, MSX, C64, Amiga, WonderSwan, 3DO and more | RetroArch | |
| Famicom Disk System, PC Engine CD, SuperGrafx, Neo Geo CD, CD-i, CD32, Odyssey 2, MS-DOS, the home computers and every other console in [Consoles RetroArch plays](#consoles-retroarch-plays) | RetroArch | |
| GameCube, Wii | Dolphin | |
| Wii U | Cemu | |
| Nintendo Switch | Eden | |
| N64 | gopher64 | RetroArch |
| 3DS (`3ds` and `new-nintendo-3ds`) | Azahar | |
| PS2 / PS3 / PS4 | PCSX2 / RPCS3 / shadPS4 | |
| Xbox | xbased | xemu |
| Xbox 360 | Xenia Canary | Xenia Canary through Proton (Linux) |
| PC (Windows) | none: games run directly, or through Proton on Linux | |
| PSP, PSP minis | PPSSPP | RetroArch |
| Dreamcast, NAOMI, NAOMI 2, NAOMI GD-ROM, Atomiswave | Flycast | RetroArch |

Keys are RomM platform slugs and values are emulator folder names under `install_scripts/`:

```json
{
  "snes": ["retroarch", "snes9x"],
  "ps2": ["pcsx2"]
}
```

## Adding an emulator

Each emulator is a folder under `install_scripts/` with a `meta.json`, and optionally a
`default_config/` folder copied into the install on setup.

```json
{
  "name": "My Emulator",
  "executable_name": {
    "windows": "my_emulator.exe",
    "linux": "my_emulator-x86_64.AppImage"
  },
  "emulator_dir_name": { "windows": "my_emulator_win", "linux": "my_emulator_linux" },
  "emulator_bios_path": { "windows": "bios", "linux": "bios" },
  "relative_save_path": { "default": "saves", "ps2": "memcards" },
  "preserve_on_reinstall": ["config.ini"],
  "launch_args_with_game": "-fullscreen \"{rom_path}\"",
  "launch_args_without_game": "",
  "install_recipe": {
    "windows": {
      "type": "github_release",
      "repo": "developer/my_emulator",
      "asset_regex": ".*windows-x64\\.zip$",
      "extract": true
    },
    "linux": {
      "type": "direct_url",
      "url": "https://example.com/my_emulator.AppImage",
      "extract": false
    }
  }
}
```

### Fields

| Field | Meaning |
|---|---|
| `name` | Name shown in the app |
| `executable_name` | Executable per OS. Use `executable_regex` when the name contains a version. |
| `android_name` | Name shown on Android when the Android app is called something else, such as ARMSX2 for PCSX2 |
| `android_package` | The emulator's Android package name, such as `com.flycast.emulator`. On Android the app is installed from an APK and detected by this name; give it an `android` entry in `emulator_dir_name` and `install_recipe` too. |
| `android_play_store` | The emulator is on Google Play. Play is used when the recipe has no `android` APK entry, or to update a copy that came from Play. |
| `android_alternate_packages` | Other package names for the same emulator, such as a GitHub build that differs from the Play one. |
| `android_launch` | How a game is opened: `activity`, optional `action`, `game` (`document`, `document_extra:<name>` or `extra:<name>`), `extras` and `restart_task`. Without it, games for this emulator cannot be launched on Android. |
| `android_system_cores` | RetroArch only: a system's core list on Android, in place of `system_cores`, such as a core that runs without a BIOS |
| `emulator_dir_name` | Install folder per OS, under `emulators/` |
| `emulator_bios_path` | Where the chosen BIOS is copied inside the install |
| `emulator_bios_include` | File name patterns, such as `*.dkey`. Only matching files from the system's BIOS folder are copied. Without it every file is copied. |
| `emulator_bios_refresh` | File name patterns, such as `keys.txt`. A file the emulator already has is normally kept. A matching file is copied again before each launch whenever the copy in the system's BIOS folder differs from the emulator's. Cemu uses it for `keys.txt`. After **Update BIOS Files**, every file is treated this way once. |
| `emulator_bios_subfolder` | A folder inside `emulator_bios_path` per system slug, for an emulator that looks for one system's BIOS files in a folder of their own, such as `"neo-geo-cd": "neocd"` for RetroArch |
| `emulator_bios_archive` | A file name, such as `xboxdash.xbe`, or a pattern, such as `*.nca`. A zip in the system's BIOS folder that holds a matching file is unpacked into `emulator_bios_path`, folders included. Files already there are kept. |
| `emulator_bios_archives` | More zips of the same kind, for an emulator that keeps them in separate folders. Each entry has `file`, a name or pattern as above, and `path`, the folder inside the install per OS that its zip is unpacked into. Eden uses one entry for the keys zip and one for the firmware zip. |
| `default_config_keeps_existing` | `true` for an emulator whose `default_config` files are a starting point the player changes inside the emulator. A file already in the install is kept when the emulator is updated. Without it the shipped files replace the installed ones on every update. |
| `game_folder_config` | For an emulator that loads extra files from the game's folder. `config_file_relative_path` is the config file, per OS, and `config_section` its section. Before a game starts, the keys and values in `with_folder` are written for a game that has a folder of its own, with `{game_folder}` as that folder, and those in `without_folder` for a game that is one file. |
| `relative_save_path` | Save folder inside the install, per system slug or `default`. A string or an array; `{system_slug}` is replaced. Either can also be an object keyed by OS with a `default` entry, for an emulator that keeps saves somewhere else on one OS. |
| `converted_saves` | Per system slug: which of RomM's save `layout`s fits this emulator, the `options` to ask for with it, and the `file_name` the emulator opens (`{game_id}` allowed). Only needed where RomM's name for the emulator and its standard options don't fit. |
| `sync_save_path` | The folder whose items are uploaded as a game's saves, per system slug, when it is narrower than `relative_save_path`. `*` and `?` match folder names. A folder named outright, with no `*` or `?`, is made before the game starts, so a save from RomM can be put there on the game's first launch. |
| `preserve_on_reinstall` | Files kept when the emulator is reinstalled or updated |
| `launch_args_with_game` | Arguments with `{rom_path}`, `{bios_path}`, `{system}` and `{settings}` |
| `launch_args_without_game` | Arguments when opened from the start menu without a game |
| `launch_env` | Environment variables per OS; `{emulator_dir}` is replaced |
| `firmware_install` | For an emulator that unpacks firmware into its own folder. `args` is the command line, with `{bios_path}` as the system's firmware file. `installed_marker` is a file inside the install, per OS, that exists once firmware is in place. The command runs before a launch while that file is missing. `file_pattern`, such as `*.pup`, picks the firmware out of a BIOS folder that holds other files too. |
| `firmware_file_config` | For an emulator whose config names firmware files by full path. `config_file_relative_path` is the config file, and each of `entries` writes one path to `config_section` and `config_key` before every launch: either `value`, with `{emulator_dir}` replaced, or the first file in the emulator's BIOS folder matching `file_pattern` and, when given, one of `size_bytes`. |
| `system_flags` | Text substituted for `{system}` per system slug, so one emulator can pick a core or machine per system. A missing slug removes `{system}`. |

### Updating BIOS files

When GillCube starts with a RomM library, it downloads each firmware file it has no file of that
name for yet. A file that changed on the server under the same name stays as it was on the device.

**Start > Update BIOS Files** fetches the current system's files again. It asks RomM for that
platform's firmware list and downloads each file into `bios/<slug>/` over the copy there. A
download that fails leaves the old file in place. Files under 1 MB are always downloaded. A larger
file is kept when its size and MD5 match RomM's record, so a firmware of several hundred megabytes
is fetched only when it changed. RomM updates that record when it scans, so scan the platform after
replacing a large file on the server.

The option is disabled while a game is open, and when RomM holds no firmware for the system. A
local library has no such option, because its `bios/<slug>/` folders are where you put the files.

After an update, the next launch of each of the system's emulators brings the emulator's own folder
in line:

- every file copied into `emulator_bios_path` is replaced when it differs from the copy in the
  BIOS folder, with or without `emulator_bios_refresh`;
- zips named by `emulator_bios_archive` and `emulator_bios_archives` are unpacked again over the
  files already there;
- `firmware_install` runs again when the firmware file itself changed.

GillCube keeps its notes for this in `bios/<slug>/.update/`: `request.txt` for the latest update,
and one `applied-<emulator>.txt` per emulator that has taken it in.

### Install recipes

`install_recipe` is keyed by OS (`windows`, `linux`, `macos`, `android`). A key such as
`macos-arm64` or `macos-x86_64` serves only that processor and wins over the plain OS key, and
`{arch}` in a URL or `asset_regex` becomes `arm64` or `x86_64`. An emulator with no recipe for the
running OS and processor is not offered. Every type accepts `extract` and an optional
`extract_folder_regex` naming a folder inside the archive to take. `extra_downloads` lists more
files to fetch into the install, each with `url`, `destination`, `extract`, and `keep_existing`
for a file that must survive updates, such as a disk image holding saves.

On macOS, `executable_name` is the path to the binary inside the bundle, such as
`Dolphin.app/Contents/MacOS/Dolphin`, and `executable_regex` matches that whole path. Zips, disk
images (`.dmg`) and tarballs all unpack. The app's data folder on a Mac is
`~/Library/Application Support/GillCube`, so keep the emulator's data inside its install with
a launch argument, a portable marker in `default_config/`, or `launch_env` setting `HOME` to
`{emulator_dir}/home`. A `default_config/macos/` folder is copied over the shared one on a Mac, as
`default_config/linux/` is on Linux.

| Type | Fields | Use for |
|---|---|---|
| `github_release` | `repo`, `asset_regex`, optional `latest_release_only` | Projects attaching builds to GitHub releases. Set `latest_release_only` for a repository whose release list is out of date order, such as RPCS3's; only the newest build is offered. |
| `forgejo_release` | `host`, `repo`, `asset_regex`, optional `latest_release_only` | Projects attaching builds to releases on their own Forgejo or Gitea server, such as `"host": "git.eden-emu.dev"` |
| `github_tags` | `repo`, `tag_regex`, `url_template` with `{version}` | Projects that tag releases without assets |
| `web_scrape` | `list_url`, then `version_regex` with `url_template`, or `link_regex` | Projects hosting builds on their own site |
| `direct_url` | `url` | A fixed link |

## Emulator settings

`settings_fields` in `meta.json` become controls on the system's settings page. Each change is
applied as a launch argument or written into the emulator's config file.

```json
{
  "id": "internal_res",
  "label": "Internal Resolution",
  "type": "dropdown",
  "default_value_string": "1",
  "config_file_relative_path": "config.ini",
  "config_section": "Graphics",
  "config_key": "ResolutionScale",
  "options": { "Native (1x)": "1", "2x": "2", "4x": "4" }
}
```

| Field | Meaning |
|---|---|
| `id`, `label` | Identifier and on-screen name |
| `category` | Heading the setting sits under on the settings page, such as `Display`, `System` or `Controllers`. Settings with the same category are shown together. |
| `type` | `boolean`, `dropdown`, `hidden`, or `usb_bluetooth_adapter` for a list of USB Bluetooth adapters whose choice fills `{vid}` and `{pid}` in `launch_arg_format` (both `-1` for Automatic) |
| `default_value_bool`, `default_value_string` | Defaults; strings accept macros such as `{game_id}` |
| `launch_arg_true`, `launch_arg_false` | Arguments for a boolean |
| `launch_arg_format` | Argument for a dropdown, such as `-res {value}` |
| `config_file_relative_path` | Config file inside the install; may be keyed by OS, with a `default` entry for the rest. `{home}` is the user's home folder, for a file the emulator keeps there. |
| `config_section`, `config_key` | Where to write; nest sections with `/` or `.` for JSON and BML |
| `operating_systems` | Only show the setting on these OSes. Without it a setting shows everywhere except Android, which needs `android` listed. |
| `apply_on_launch` | Rewrite the value before every launch, in case the emulator changed it |
| `create_missing_file` | With `apply_on_launch`, start the config file and its folder when they are missing, such as a RetroArch core's options file before that core has ever run |

Supported config formats: INI, CFG and TOML, JSON, BML, and YAML (`.yml`, one section deep).

## Controller bindings

Most emulators ship a controller config in `install_scripts/<emulator>/default_config/`. With
Controller Setup set to Steam Input and the app started from Steam (Windows), the app also points each emulator at every
player's controller on every launch; see [Controller setup](CONTROLLERS.md). Dolphin identifies pads by name: if yours shows as disconnected,
select it once in Dolphin's own controller settings.

### Multitap

DuckStation and PCSX2 have a **Multitap** setting on the system's settings page: Off, In Port 1 or
In Port 2. Pick the port the game expects its multitap in. With a multitap in port 1, players 1 to
4 sit on its four slots. With one in port 2, player 1 stays in port 1 and players 2 to 4 sit on the
multitap. GillCube plays up to four controllers.

In `meta.json` this is `port_layouts` inside `controller_config`. `setting_id` names the dropdown
in `settings_fields`, and each of its values has a layout: `ports` lists the port number each
player gets, in player order, and `config_values` are `Section/Key` entries written to the
controller config file before every launch.

### GameCube LAN games (Dolphin)

Mario Kart: Double Dash, Kirby Air Ride and 1080 Avalanche have a LAN mode. Host a session, set **Mode**
in the lobby to **LAN** and choose one of them. GillCube starts Dolphin for everyone with its network
adapter on, for that game only, and carries the traffic between the players. Then choose LAN Mode in
the game's menu. Dolphin's adapter normally needs the XLink Kai program; GillCube takes its place, so
there is nothing to install. All players need GillCube 1.6.42 or newer.

### PSP LAN games (PPSSPP)

PSP games with an Ad Hoc mode can be played over the lobby. Host a session, set **Mode** in the lobby to
**LAN** and choose the game. GillCube starts PPSSPP for everyone with its ad hoc settings filled in, for
that game only, and the host's PPSSPP runs the ad hoc server. Then choose Ad Hoc in the game's menu.
PPSSPP doesn't save setting changes made during a LAN game. All players need GillCube 1.6.43 or newer
and PPSSPP 2.0 or newer.

### Wii Bluetooth adapter (Dolphin)

**Use a Wii Bluetooth Adapter for Wii Remotes** hands a USB Bluetooth adapter to Dolphin, such as
a Wii or Wii U Bluetooth module on a USB adapter board. Wii Remotes then connect as they do to a
console, with their speaker and add-ons working. It is offered on Windows and Linux.

**Wii Bluetooth Adapter to Use** picks which adapter Dolphin takes. Automatic lets Dolphin take the
first one it can open. The list shows the Bluetooth adapters GillCube finds when the settings page
opens, so plug the adapter in before starting GillCube. On Windows the list also shows adapters that
were set up before and are unplugged now.

Set the adapter up once before turning it on:

- Windows: install the WinUSB driver for the adapter with [Zadig](https://zadig.akeo.ie/). In
  Zadig, choose **Options > List All Devices**, pick the adapter you are giving to Dolphin, and
  replace its driver with WinUSB. Windows stops using that adapter for its own Bluetooth, so use a
  second adapter for this and leave your computer's usual one alone. Headphones and other
  Bluetooth devices keep working through the usual adapter.
- Linux: add a udev rule that gives your user access to the adapter.

Dolphin's [Bluetooth Passthrough guide](https://wiki.dolphin-emu.org/index.php?title=Bluetooth_Passthrough)
has the steps for both. To pair a remote, open Dolphin with **Start > Launch Current Emulator**,
open **Controllers**, press **Sync**, then press the red button on the remote.

## Consoles RetroArch plays

These consoles play in RetroArch. Keys are RomM's platform slugs. ROMarr files some of them under
other names, given in brackets; GillCube reads RomM's slug, so those games play once RomM lists them
under its own slug.

BIOS files go in the platform's firmware on RomM, or in `bios/<slug>/` for a local library. GillCube
copies them into RetroArch's `system` folder before each launch, or into the folder named below.
The cores themselves come with RetroArch on Windows and Linux and download on first use on a Mac.
All of them are on the libretro build server for Windows, Linux, Mac (Intel and Apple) and Android.

| Console | Slug | Core | BIOS files | Saves |
|---|---|---|---|---|
| Famicom | `famicom` | Mesen | none | As the NES |
| Super Famicom | `sfam` | Snes9x | none | As the SNES |
| Famicom Disk System | `fds` | Mesen, or FCEUmm | `disksys.rom` | `saves/<game>.ips`, the changes to the disk |
| PC Engine CD / TurboGrafx-CD | `turbografx-cd` (ROMarr: `turbografx-16-slash-pc-engine-cd`) | Beetle PCE | `syscard3.pce` | `saves/<game>.srm` |
| PC Engine SuperGrafx | `supergrafx` | Beetle SuperGrafx | `syscard3.pce` for CD games | Cards save nothing. CD games: `saves/<game>.srm` |
| Neo Geo CD | `neo-geo-cd` | NeoCD | A Neo Geo CD BIOS such as `neocd_f.rom`, and `000-lo.lo` or `ng-lo.rom`, in `system/neocd` | `saves/<game file>.srm`, such as `Game.chd.srm` |
| Philips CD-i | `philips-cd-i` | SAME CDi | `cdimono1.zip`, kept zipped, in `system/same_cdi/bios` | `saves/same_cdi/nvram/<game>/` |
| Amiga CD32 | `amiga-cd32` | PUAE | `kick40060.CD32` and `kick40060.CD32.ext` | `saves/<game>.nvr` |
| Odyssey 2 / Videopac | `odyssey-2` (ROMarr: `odyssey-2-slash-videopac-g7000`), `videopac-g7400` | O2EM | `o2rom.bin`. Videopac+ games need `g7400.bin`, chosen in the core's options in RetroArch | The console has no save memory |
| MS-DOS | `dos` | DOSBox Pure | none | `saves/<game>.pure.zip`, every file the game changed |
| Atari ST | `atari-st` | Hatari | `tos.img` | Inside the floppy image |
| Atari 8-bit | `atari8bit`, `atari800` | Atari800 | none; `ATARIXL.ROM` and `ATARIBAS.ROM` help a few games | Inside the disk image |
| ZX Spectrum | `zxs` | Fuse | none | Save states only |
| ZX81 | `zx81` (ROMarr: `sinclair-zx81`) | EightyOne | none | Save states only |
| Amstrad CPC | `acpc` | Caprice32 | none | `saves/<disk>.sav`, the changes to each disk |
| Commodore 128 | `c128` | VICE x128 | none | Inside the disk image |
| Commodore VIC-20 | `vic-20` | VICE xvic | none | Inside the disk image |
| Commodore PET | `cpet` | VICE xpet | none | Inside the disk image |
| Sharp X68000 | `sharp-x68000` | PX68k | `iplrom.dat` and `cgrom.dat` in `system/keropi` | Inside the disk image |
| NEC PC-88 | `pc-8800-series` | QUASI88 | `n88.rom` and `n88_0.rom`, with the optional others, in `system/quasi88` | `saves/<disk>.srm`, the changes to each disk |
| NEC PC-98 | `pc-9800-series` | Neko Project II kai | `bios.rom`, `font.bmp` and the others in `system/np2kai`. It starts without them, and most games want them | Inside the disk image |
| Sega Titan Video (ST-V) | `stv` | Kronos | `stvbios.zip`, kept zipped, in `system/kronos` | `saves/kronos/stv/<game>.ram` |
| SwanCrystal | `swancrystal` | Beetle WonderSwan | none | `saves/<game>.srm` |
| Pocket Challenge V2 | `pocket-challenge-v2` | Beetle WonderSwan | none | `saves/<game>.srm` |
| Atari XEGS | `atari-xegs` | Atari800 | none; `ATARIXL.ROM` and `ATARIBAS.ROM` help a few games | Inside the disk image |
| Amstrad GX4000 | `amstrad-gx4000` | Caprice32 | none | The console has no save memory |
| Commodore 16 and Plus/4 | `c16`, `c-plus-4` | VICE xplus4 | none | Inside the disk image |
| Commodore CDTV | `commodore-cdtv` | PUAE | `kick34005.A500` and `kick34005.CDTV` | `saves/<game>.nvr` |
| NEC PC-8001 | `pc-8000` | QUASI88 | `n88n.rom`, with the PC-88 files, in `system/quasi88` | `saves/<disk>.srm`, the changes to each disk |
| Timex Sinclair 2068 | `timex-sinclair-2068` | Fuse | none | Save states only |
| Sega CD 32X | `segacd32` | PicoDrive | `bios_CD_U.bin`, `bios_CD_E.bin` or `bios_CD_J.bin`, for the game's region | `saves/<game>.srm` |
| Sega Pico | `sega-pico` | PicoDrive | none | The console has no save memory |
| Satellaview | `satellaview` | Snes9x | `BS-X.bin`, optional | `saves/<game>.srm` |
| PC booter games | `pc-booter` | DOSBox Pure | none | Save states only |
| IBM PCjr | `pc-jr` | DOSBox Pure | none | As MS-DOS |
| Pokémon Mini | `pokemon-mini` | PokeMini | `bios.min`, optional | `saves/<game>.eep` |
| Game & Watch | `g-and-w` | GW | none | The core keeps no saves |
| Watara Supervision | `supervision` | Potator | none | The console has no save memory |
| Mega Duck / Cougar Boy | `mega-duck-slash-cougar-boy` | SameDuck | none | `saves/<game>.srm`, for a game with save memory |
| Fairchild Channel F | `fairchild-channel-f` | FreeChaF | `sl31253.bin` and `sl31254.bin`. `sl90025.bin` is used in place of `sl31253.bin` when it is there | The console has no save memory |
| Dreamcast VMU | `vmu`, `visual-memory-unit-slash-visual-memory-system` | VeMUlator | none | The core keeps no saves |
| CreatiVision | `creativision` | JollyCV | `bioscv.rom` | The console has no save memory |
| Thomson MO5 | `thomson-mo5` | Theodore | none | Save states only |
| Thomson TO7, TO8 and TO9 | `thomson-to` | Theodore | none | Save states only |
| Sharp X1 | `x1` | X Millennium | `IPLROM.X1` and `IPLROM.X1T`, optional, in `system/xmil` | Inside the disk image |
| Enterprise 64/128 | `enterprise` | ep128emu | none | Save states only |
| Videoton TVC | `tvc` | ep128emu | none | Save states only |
| Uzebox | `uzebox` | Uzem | none | `saves/<game>.srm` |
| TIC-80 | `tic-80` | TIC-80 | none | `saves/<game>.srm` |
| WASM-4 | `wasm-4` | WASM-4 | none | `saves/<game>.srm` |
| Arduboy | `arduboy` | Ardens | none | `saves/<game>.srm` and `saves/ardens_<game id>.save` |
| LowRes NX | `lowresnx` | LowRes NX | none | `saves/<game>.srm` |
| Vircon32 | `vircon32` | Vircon32 | none. `Vircon32Bios.v32` is used in place of the built-in BIOS when it is there | `saves/<game>.memc` |

`3ds` plays in Azahar exactly as `new-nintendo-3ds` does, with the same saves.

`psp-minis` plays in PPSSPP exactly as `psp` does, with the same saves. `naomi2` and `naomigd`
play in Flycast exactly as `naomi` does. NAOMI 2 games need `naomi2.zip` and GD-ROM games need
`naomi.zip` in the platform's firmware. In RetroArch both files go in `system/dc`.

RomM's slugs `tg16`, `pc-fx`, `sg1000`, `gamegear` and `virtualboy` play exactly as GillCube's older
`pce`, `pcfx`, `sg-1000`, `game-gear` and `virtual-boy` do, with the same cores and saves. The
older slugs still work for local libraries and saved settings.

**Saves inside a disk image.** Hatari, Atari800, VICE, PX68k, X Millennium and Neko Project II
kai write a game's saves into the disk image itself, in GillCube's copy of the game. Those saves stay
on this computer and do not reach RomM. Save states work as usual. The X68000's settings memory,
`system/keropi/sram.dat`, is shared by every game and stays on this computer too.

**Shared files.** Hatari keeps the ST's settings memory in `saves/hatari.nvram`, shared by every
ST game. It goes up to RomM with the saves of the ST game you played last.

**Neo Geo CD.** NeoCD keeps one save file for every game unless its Per-Game Saves option is on.
GillCube turns it on before each launch, so each game's save is its own file.

**Choosing the machine.** A few consoles share a core with a bigger one, and the core starts as the
bigger one. Open RetroArch's Quick Menu, then Core Options, and choose the machine. RetroArch keeps
the choice for every game on that core, so change it back before you play the other console.

| Console | Core option | Choose |
|---|---|---|
| Commodore CDTV | Model | `CDTV`. A game whose file name holds `CDTV` starts as a CDTV on its own; every other CD starts as a CD32 |
| NEC PC-8001 | Basic mode | `N` |
| Timex Sinclair 2068 | Model | `Timex TS2068` |
| IBM PCjr | Emulated Graphics Chip | `PCjr` |
| Amstrad GX4000 | Model | `6128+`, when a `.cpr` cartridge does not start |

**Thomson.** Theodore picks the model from the game's path. A game in a folder named `thomson-mo5`
or `mo5` starts as an MO5, and a file name holding `to7`, `to770`, `to8`, `to8d`, `to9`, `to9p`,
`mo6` or `pc128` starts as that model. Every other game starts as a TO8. The Thomson model core
option overrides this.

**CreatiVision.** JollyCV knows CreatiVision games by checksum, from `.rom` and `.bin` files.

**ST-V.** Keep each game as its MAME `.zip`. Kronos needs OpenGL 4.3 and is built for Windows and
Linux only.

**PC booter games.** DOSBox Pure opens its start menu for a disk image. Choose `[BOOT IMAGE FILE]`
there, then the graphics card the game expects.

**MS-DOS.** Keep each game as a `.zip` or `.dosz` of its folder. DOSBox Pure keeps the game's
changes beside it in `saves`. A game started from a bare `.exe` or `.bat` writes into the game's own
folder, and those changes do not reach RomM.

## PlayStation 3 (RPCS3)

**Firmware.** RPCS3 needs Sony's PS3 system software, `PS3UPDAT.PUP`. With a RomM library, add it
to the PlayStation 3 platform's firmware in RomM. With a local library, put it in `bios/ps3/`.
GillCube installs it into RPCS3 the first time you start a PS3 game or open RPCS3 from the Start
menu. This takes a minute or two and shows on the downloads page. The first start of each game is
slow too, while RPCS3 prepares the game.

**Disc keys.** An encrypted disc image needs its key, a `.dkey` or `.key` file with the same name
as the image: `Game (USA).iso` uses `Game (USA).dkey`. Keep the keys beside the firmware, in the
PlayStation 3 platform's firmware on RomM or in `bios/ps3/`. GillCube copies them into RPCS3's
`data/redump` folder before each launch. A decrypted image needs no key.

**Games.** RPCS3 plays three kinds of copy:

| Copy | Works from |
|---|---|
| Disc image, an `.iso` | RomM and a local library |
| Disc folder, holding `PS3_GAME` | A local library |
| PlayStation Store folder, holding `USRDIR` and `PARAM.SFO` | A local library |

A game folder in a local library lists as one game, named after the folder. ES-DE's `Game.ps3`
folder names work as they are. RomM downloads arrive as single files, so keep PS3 games on RomM as
`.iso` files. A `.pkg` has to be installed inside RPCS3 first (**File > Install Packages**), and
the installed game then plays from RPCS3's own list.

**Controllers.** On Windows, RPCS3 comes set up for Xbox-style controllers on players 1 to 4, in
the order Windows numbers them. With Steam Input, every controller reaches RPCS3 that way. For a
PlayStation controller used without Steam, or on Linux and Mac, open RPCS3 from **Start > Launch
Current Emulator** and set each player in **Pads**.

## PlayStation 4 (shadPS4)

shadPS4 is an early emulator. It runs a limited set of PS4 games, and many of those have glitches
or slow spots. Check a game on the
[shadPS4 compatibility list](https://github.com/shadps4-compatibility/shadps4-game-compatibility)
before you set it up. PS4 emulation needs a fast computer. GillCube installs shadPS4's latest
release for Windows and Linux.

**Games.** shadPS4 plays two kinds of copy:

| Copy | Works from |
|---|---|
| Extracted game folder, holding `eboot.bin` and `sce_sys` | RomM and a local library |
| Game archive, a `.zar` made from that folder | RomM and a local library |

A game folder lists as one game, and shadPS4 is handed the `eboot.bin` inside it. A RomM library
shows the name RomM gives the game. A local library reads the game's title from
`sce_sys/param.sfo` in the folder, so a folder named `CUSA03173` lists as "Bloodborne". A folder
named by title ID with no readable `param.sfo` takes the name of the folder it sits in, and any
other folder keeps its own name. A game's update goes in a folder beside the game with `-UPDATE` or `-patch` added to
the game folder's name, and mods go in one ending in `-mods`: `Game`, `Game-UPDATE`, `Game-mods`.
shadPS4 lays those over the game when it starts. A local library keeps them out of the game list.
It also leaves out files sitting beside an extracted game folder in a folder of their own: the
`.pkg` files the game came from, and `.zip`, `.7z` or `.rar` archives named with `-UPDATE`,
`-patch` or `-mods`. Files directly in the `ps4` folder always list.

**`.pkg` files do not play.** shadPS4 has no package installer and cannot open a `.pkg`. GillCube
still lists and downloads a `.pkg`, and starting one opens shadPS4, which closes straight away.
Extract the package to a game folder on a computer first, with a PS4 package extraction tool, or
dump the game as a folder from your own console, and add that folder to your library.

**System files.** Some games need PS4 system modules, `.sprx` files dumped from your own console.
shadPS4's README lists the ones it can load. With a RomM library, add them to the PlayStation 4
platform's firmware in RomM. With a local library, put them in `bios/ps4/`. GillCube copies them
into shadPS4's `sys_modules` folder before a PS4 game starts. A file already there is kept.
System fonts go in by hand: copy the console's `font` and `font2` folders into shadPS4's `fonts`
folder. A game missing them can show blank text.

**Where shadPS4 keeps its files.** On Windows everything is in `emulators/shadPS4/user`, which is
shadPS4's portable folder. On Linux GillCube points shadPS4's data at
`emulators/shadPS4/data/shadPS4`. Settings, system files and shader caches survive a shadPS4
update.

**Saves.** shadPS4 keeps each game's saves in a folder named after the game's title ID, such as
`CUSA00900`, in `home/1000/savedata`. `1000` is shadPS4's first user. GillCube uploads the folder
that changed while a game was running as that game's save, and puts a save from RomM back under
the same name. Most games save under their own title ID. A re-release can use the original game's
ID: Bloodborne Game of the Year Edition (`CUSA03173`) saves to `CUSA00207`. GillCube uploads
whichever save folder changed during the session, so those games sync too.

**Controllers.** Xbox and PlayStation controllers work as soon as they are connected, with buttons
in the PS4 controller's positions. The Back or Share button is the touchpad click. Bindings live
in a text file, `input_config/default.ini` in shadPS4's folder, which shadPS4 writes the first
time a game starts. **Start > Launch Current Emulator** opens shadPS4's Big Picture screen.

## Nintendo Switch (Eden)

Switch games (RomM slug `switch`) start in [Eden](https://eden-emu.dev). GillCube installs Eden's
latest release from Eden's own server, `git.eden-emu.dev`: the Windows build that runs on any
64-bit processor, and the Linux AppImage for AMD Ryzen and 4th-generation Intel processors or
newer, which a Steam Deck runs too. Switch emulation needs a fast computer.

**Games.** Eden plays `.nsp` and `.xci` files. A game can be one file, or a folder holding the
base game with its update and add-on files, side by side or in folders such as `update` and `dlc`.
The folder lists as one game and Eden is handed the base game file. GillCube finds the base game by
the title ID in the file name, where a base game's ID ends in `000` and an update's in `800`. A
name with no ID counts as an update or add-on when it says so: `[UPD]`, `(Update 1.2)`, `DLC`, or
a version tag above zero such as `[v65536]`. A cartridge image is taken before an eShop file, and
a larger file before a smaller one.

**Updates and add-on content.** Before a game starts, GillCube gives Eden the game's folder as an
external content folder, so Eden loads the update and add-on files in it with the game. Nothing is
installed and nothing is copied. A game that is a single file has no folder of its own, so its
update goes in by hand: open Eden from **Start > Launch Current Emulator** and choose **File >
Install Files to NAND**. In a local library, update and add-on files that sit loose among other
games stay out of the game list.

**Keys and firmware.** Eden needs `prod.keys` from your own console to open any game, and most
games need the console's firmware, a set of `.nca` files. With a RomM library, add them to the
Nintendo Switch platform's firmware in RomM. With a local library, put them in `bios/switch/`.
GillCube takes them in these shapes:

| File | Goes to |
|---|---|
| A zip holding `prod.keys`, with `title.keys` beside it if you have one | Eden's `keys` folder |
| `prod.keys` and `title.keys` as loose files | Eden's `keys` folder |
| A zip holding the firmware's `.nca` files, at its top or in one folder | `nand/system/Contents/registered` |

GillCube puts them in place before a Switch game starts. A file already in place is kept. To change
keys or firmware, delete Eden's `keys` folder or its `nand/system/Contents/registered` folder,
replace the zip in your library and start a game. With no keys Eden asks for them when it opens,
and with no firmware it warns before a game that needs it.

**Where Eden keeps its files.** On Windows everything is in `emulators/eden/user`, which is Eden's
portable folder. On Linux GillCube points Eden's data, settings and cache at `data`, `config` and
`cache` inside `emulators/eden`. Settings, keys, firmware and shader caches survive an Eden
update, and so do changes you make to the settings and profile GillCube ships.

**Saves.** Eden keeps each game's saves in a folder named after the game's title ID, inside a
folder named after the player profile, in `nand/user/save/0000000000000000`. Eden arrives with one
profile, `Eden`, whose folder is `6F3DF968861FC3C4497DCD7CAB3FEA07` on every computer. GillCube
uploads the title folder that changed while a game was running as that game's save, and puts a
save from RomM back under the same name. Saves made under a profile you add yourself stay on this
computer. So do the saves of the few games that keep them for the console as a whole, such as
Animal Crossing: New Horizons, which Eden puts in the folder named with 32 zeros.

**Controllers.** Eden starts with player 1 on the keyboard. Set a controller up once: open Eden
from **Start > Launch Current Emulator**, go to **Emulation > Configure > Controls**, and pick
your controller under **Input Device** for player 1. Eden fills in every button. The setting
survives Eden updates. On a Steam Deck, pick **Steam Virtual Gamepad 0**.

**Display.** On Linux GillCube starts Eden through X11, which Eden recommends over Wayland. Eden's
own update check is off, and Eden closes with no question when a game is running. Both are
settings in the `qt-config.ini` GillCube ships.

## Wii U (Cemu)

**Games.** Cemu plays four kinds of copy:

| Copy | Needs |
|---|---|
| Wii U archive, a `.wua` | Nothing more. One file holds the game with its update and add-on content |
| Disc image, a `.wud` or `.wux` | The disc's key in `keys.txt` |
| Extracted folder, holding `code`, `content` and `meta` | Nothing more |
| eShop folder, holding `title.tmd`, `title.tik` and `.app` files | Nothing more |

Keep each game as a `.wua` when you can. Cemu makes one from an installed game under **Tools >
Title Manager**. A game folder lists as one game, named after the folder, and Cemu is handed the
`.rpx` program in `code`, or `title.tmd`.

**Disc keys.** `keys.txt` holds one disc key per line, 32 hex characters each. With a RomM library,
add it to the Wii U platform's firmware in RomM. With a local library, put it in `bios/wiiu/`.
GillCube downloads the server's `keys.txt` into `bios/wiiu/` when it starts, and copies it into Cemu
before every Wii U game whenever Cemu's copy differs. Keep every disc key in that one file. A key
typed by hand into Cemu's own `keys.txt` (`emulators/cemu/portable/keys.txt`, on Linux
`emulators/cemu/data/Cemu/keys.txt`) is lost at the next launch, because the whole file is
replaced. The example `keys.txt` Cemu writes when it has none is replaced the same way.

Cemu's "Could not decrypt title" message means the game's key is missing from the `keys.txt`
GillCube holds. Add the key to the server's `keys.txt`, then choose **Start > Update BIOS Files**
on Wii U. GillCube downloads the new `keys.txt` and Cemu gets it at the next launch. See
[Updating BIOS files](#updating-bios-files).

**Where Cemu keeps its files.** On Windows everything is in `emulators/cemu/portable`, which is
Cemu's portable mode. On Linux GillCube points Cemu's settings, data and cache at `config`, `data`
and `cache` inside `emulators/cemu`. Settings, installed updates and shader caches survive a Cemu
update.

**Saves.** Cemu keeps each game's saves in a folder named after the game's title ID, in
`mlc01/usr/save/00050000`. GillCube uploads the folder that changed while a game was running as that
game's save, and puts a save from RomM back under the same name.

**Controllers.** On Windows, Cemu comes set up with the first Xbox-style controller as the Wii U
GamePad, with buttons in the same positions as on the GamePad. With Steam Input, your controller
reaches Cemu that way. For a PlayStation controller used without Steam, for more players, or on
Linux, open Cemu from **Start > Launch Current Emulator** and set each player in **Options > Input
settings**. Hold Tab on a keyboard to see the GamePad's screen.

## Xbox

Xbox games start in [xbased](https://github.com/crazyriddler/xbased) by default. xemu is the
other choice on the Xbox settings page.

### xbased

xbased needs no BIOS, boot ROM or hard disk image. It plays `.iso` and XISO images, `.chd`
images, and an extracted game folder that holds `default.xbe`. Saves and save states stay in
`emulators/xbased` and do not sync with RomM. In a game, Back + Start or the Guide button opens
xbased's own menu.

**The Xbox dashboard (optional).** xbased can open the original Xbox dashboard, version 5960, to
create or recover an Xbox Live account for Insignia. Zip the whole dashboard folder, with
`xboxdash.xbe`, `fonts`, `xodash` and `xboxdashdata.185ead00`, and put the zip in your library's
Xbox firmware folder. GillCube unpacks it into `hdd/Partition2`, the Xbox's C: drive, before the next
Xbox launch. Open it from xbased's own **Online** settings. With only `xboxdash.xbe` the dashboard
starts and closes again.

**System Link with friends.** Host a session, set **Mode** in the lobby to **LAN** and choose an Xbox
game. GillCube starts xbased for everyone with System Link on, for that game only, and connects the
players. Then choose System Link in the game's own multiplayer menu. GillCube can't tell which games
have System Link, so the lobby offers LAN for every Xbox game. All players need the same version of
GillCube or a newer one, from 1.6.40.

xbased is a new emulator with several releases a week. A game that fails in it may run in xemu.

### xemu

**Files you supply.** xemu needs two files from an Xbox: the MCPX boot ROM (`mcpx_1.0.bin`, exactly
512 bytes) and a flash BIOS such as Complex 4627 (256 KB or 1 MB). With a RomM library, add both
to the Xbox platform's firmware. With a local library, put them in `bios/xbox/`. GillCube copies
them into xemu and writes their paths into `xemu.toml` before each launch. It tells the two apart
by size, so the file names can be anything ending in `.bin`.

**Hard disk.** GillCube downloads xemu's free, empty Xbox hard disk image with the emulator and
keeps it when xemu is updated. Game saves live inside that image, so they do not sync with RomM.

**Games.** xemu plays XISO images, usually named `.iso`. A full Redump disc image has to be
converted to XISO first, with a tool such as `xdvdfs`. Game folders holding `default.xbe` do not
start.

**Controllers.** xemu gives the first controller it sees to player 1, the next to player 2, and
so on.

## Xbox 360 (Xenia Canary)

**Games.** Xenia starts disc images (`.iso`), `.zar` archives, an extracted game's `default.xex`,
and Xbox Live Arcade or Games on Demand packages. A package is a file with no extension; keep its
`.data` folder beside it.

**Profile.** Before a game starts, GillCube signs a profile in so Xenia does not ask for one. When
Xenia has no profile yet, GillCube makes one, with your RomM user name as its gamertag (or `GillCube`
when the name is not a valid gamertag). A profile you made in Xenia is used instead. Switching
profiles inside Xenia sticks: GillCube keeps whichever profile Xenia last signed in.

**Saves.** Xenia's `content` folder lives in the save store at `saves/xenia/content`. Saves sync
with RomM per game, one `<title id>.folder.zip` for each game, taken from the signed-in profile's
folder. A save downloaded from another device is given to this device's profile. Downloadable
content and title updates sit in the same `content` folder and stay on this device.

**Xbox Live Arcade games** run as full versions. Turn that off on the Xbox 360 settings page.

**Linux.** GillCube installs Xenia's own Linux build by default. Xenia's developers call it
experimental. The settings page has a second choice, **Xenia Canary (Windows Version)**, which runs
the Windows release through Proton. It appears once Proton is installed from Steam's library under
Tools, renders with Vulkan, and uses the same saves and profile as the Linux build. Its Windows
settings live in `emulators/xenia_proton/proton_prefix`.

## PC games

A PC game needs no emulator. Keep each game as one archive of its folder, a `.zip` or `.7z`, under
the Windows platform in RomM or in a `windows` or `pc` folder of a local library.

- **Install** downloads the archive and unpacks it into `roms/win/<archive name>/`. The downloaded
  archive is removed afterwards. With a local library your own archive stays where it is.
- **Play** starts a program from that folder. When one program clearly matches the game, GillCube
  uses it. Otherwise it lists the programs once and remembers your choice.
  **Start > Choose the Program That Starts This Game** changes it.
- **Delete** removes the unpacked folder. Saves a game keeps inside its own folder go with it.
  Most games keep saves in Documents or AppData, which GillCube leaves alone.
- A game that installs through a setup program needs installing on a PC first; archive the
  installed folder.
- `.rar` archives unpack on Linux only.

**Linux and Steam Deck.** PC games run through a Proton that Steam has installed: Proton
Experimental when present, otherwise the newest one found, including GE-Proton in
`compatibilitytools.d`. Install Proton from Steam's library under Tools. Each game gets its own
Windows environment in `roms/win/<archive name>.proton/`. GillCube starts Proton inside the Steam
Linux Runtime that Proton asks for when Steam has it installed.

## Recomps

A recomp is a console game rebuilt as its own PC program. GillCube finds, installs, sets up,
updates and starts them. It shows recomps only while you're signed in to a RomM server that offers
them; see [Recomps from your own server](SERVER-RECOMPS.md). GillCube keeps its own list of recomps, built from each project's own releases
and checked every hour, and its own setup recipe for each one. Both are published at
`howdodownhill.github.io/rombox/recomps/`.

- A recomp is shown on the card of the game it converts, using that game's own art. A recomp of a
  game that isn't in your library is not shown.
- A card with an installed recomp carries a **Recomp** badge. **Play** asks the first time whether
  to start the game in its emulator or in one of its installed recomps, and remembers the answer.
  **Start > Play With...** changes it.
- A game that has a recomp you have not installed carries a **Recomp Available** badge. Select it
  and choose **Start > Get a Recomp** for the list of its recomps. Picking one downloads it from
  the project's own releases and installs it into GillCube's `recomps` folder. It shows in
  Downloads while it installs. The download is checked against the checksum in GillCube's list
  first, and only releases whose files passed a VirusTotal check are offered. On Linux, a recomp with only a
  Windows version runs through Proton.
- A console GillCube has no emulator for (Switch 2, PS5, Xbox One, Xbox Series, PS Vita and any
  other console your library holds) is listed when a game on it has a recomp, and it lists those
  games only. The details say "GillCube has no emulator for <console> yet." The button says
  **Get a Recomp** until one is installed. After that **Play** starts the recomp, and asks which
  one when several are installed. **Show All Systems** in Settings lists the console's other games
  too; their button says **No Emulator For This System**. This needs a RomM library: a local
  folder library only reads the folders of consoles GillCube can play.
- Some recomps take the game as a folder (PS4 folder copies, extracted discs). GillCube downloads
  such a game from RomM with its folders kept, into `roms/<system>/<game folder>`.
- Recomps always start fullscreen. If you switch one to a window in its own menu, it goes back to
  fullscreen the next time you play.
- Once GillCube has checked how a recomp starts, **Get a Recomp** and **Play With** say either
  **Works with a controller** or **Needs a mouse and keyboard to set up** after its name. Recomps
  that work with a controller are listed first. A recomp nobody has checked yet shows no note.
- A recomp that only comes as an installer (Windows): GillCube runs the installer with GillCube's
  recomp folder filled in as the place to install, and brings its window to the front. Keep that
  folder. Inno Setup and NSIS installers take it, and so do Windows Installer packages. If the
  installed files end up somewhere else, the install fails and the log says so. These recomps
  always say **Needs a mouse and keyboard to set up**.
- When an installed recomp has a newer release, **Get a Recomp** lists **Update** for it. An update
  keeps the recomp's saves and settings.
- Some recomps need a setup step before their first start, such as checking your copy of the game
  or building the game from it. GillCube runs it the first time you press Play and shows what it's
  doing; after that, Play starts the game straight away. GillCube gives the recomp your copy of the
  game and writes its settings files, the way the recomp asks for them.
- N64 recomps such as Zelda 64: Recompiled find your ROM without their file picker. When your ROM
  is on the same drive as GillCube and already in the usual byte order, the recomp's folder gets a
  link to it, which takes no extra space; otherwise it gets a converted copy.
- A recomp whose release holds several programs, with nothing saying which one starts the game,
  asks once which one to use.
- A recomp that needs files GillCube can't give it yet, such as a console key or a second disc, says
  so when you press Play.
- Recomps are only offered for a copy of the game they can use. Demos, prototypes, kiosk copies,
  hacks and bad dumps are left out, and so is any copy whose checksum the recomp doesn't list.
- **Start > Remove a Recomp** removes an installed recomp. Its saves and settings, in the
  `recompdata` folder and any save folder the recomp names inside its own, stay, so installing it
  again carries on where you left off. **Delete** only ever deletes the game itself.
- Recomp saves stay on this computer for now.
- Recomps you installed earlier with RecompLauncher still show on their game's card and start
  from GillCube. GillCube no longer installs RecompLauncher.

Holding the close hotkey closes the recomp. Some recomps use the View button for their own menu,
such as Star Fox 64 Recompiled; quit those from their own menu if holding View doesn't close them.

## Custom themes

Add themes to `themes.json` in the app folder. Each one needs four colours: the base, two
accents, and the panel tint with its transparency:

```json
{
  "My Theme": { "bg": "#05070d", "primary": "#13215a", "secondary": "#0a4a6e", "panel": "#080c1a8c" }
}
```

A theme whose base colour is light gets dark text, as the built-in Light theme does.
