# Recomps without RecompLauncher

RomBox finds, installs, sets up and starts recomps itself. RecompLauncher's public catalog says
which recomps exist and where their releases are. RomBox's own recipes do the setup: they give the
recomp the player's ROM, set its defaults and controls, and tell save sync where its saves live.

Decided on 2026-12-12. RecompLauncher integration (`RecompLauncher.cs`, `RecompLauncherInstaller.cs`)
stays until step 8 imports existing installs, then goes.

## Why

RomBox currently reads and writes RecompLauncher's private `library.json`, starts games through its
`--play` wrapper, and sends players to its WebView2 window to install. Each of those broke at some
point: the file format is undocumented, the wrapper process hides the game's own lifetime from the
close hotkey, and the window loses the controller under Steam Input.

## Decisions

- **Finished forks only (2026-12-20).** RomBox offers a recomp once its fork installs and starts
  with a controller alone and carries its own dependencies. `web/recomps/offered.json` names
  those recomps. `tools/recomps/offer.py` writes the list RomBox downloads, `recomps/index.json`,
  from the full list: every other recomp stays listed without its download files, so nothing
  offers it, and a copy already installed keeps its entry and setup recipe. The full list, with
  every file and virus check result, is published as `recomps/index-full.json`; the build and
  scan jobs read that one. An entry with `needs_rombox` has its files under `newer_files`, which
  versions before 1.6.5 don't read, so a RomBox that can't set the recomp up doesn't offer it. Forks are worked in the order Xbox 360, Xbox, PS3, Wii U, Switch,
  Switch 2, and by game sales within each.
- **Catalog.** From 1.5.0 RomBox reads only its own list (see "RomBox's own list" below),
  `https://howdodownhill.github.io/rombox/recomps/index.json`, because RecompLauncher's catalog
  states no license. RomBox asks for it at most once an hour with `If-None-Match`, so an unchanged
  list costs a few bytes. The copy on disk is used when the site is down. Kept in
  `recomps/_catalog/index.json`. The RecompLauncher menu entries (install, move, open) were
  removed in 1.5.0; recomps already installed through RecompLauncher are still read from its
  `library.json` and started through it.
- **No catalog media.** A recomp shows the art of the game it converts, from the player's library.
- **Only games the player has.** A recomp is listed only against a game in the library, of the
  console the recomp came from. Matched by IGDB id (`about.igdb` in the catalog, `igdb_id` from
  RomM), or by name when either side has no id: the game's name
  first, then its file's name, with II, III and so on read as digits (from 1.6.5). A recomp whose accepted dumps include the CRC32 of
  the game's copy matches too, whatever the names say (from 2026-12-18). The 3DS matches RomM's
  `new-nintendo-3ds` as well as `3ds` and `n3ds`.
- **Only copies the recomp accepts.** When the recomp's manifest lists accepted dumps and RomM has a
  CRC32 for the copy, the checksum decides. Otherwise demos, prototypes, kiosk and LodgeNet copies,
  hacks, bad dumps and other special releases are turned down by their name tags, and a retail copy
  stays listed until a recipe says which versions the recomp takes.
- **One card per game.** The card carries a Recomp badge. Play With... lists the emulator and every
  installed recomp of that game by project name; Play uses the last one picked. Recomps not yet
  installed are offered under Get a Recomp.
- **Consoles with no emulator (2026-12-19).** `EmulatorManager.HasEmulatorFor` is the one test for
  "RomBox can play this console": PC games on Windows and Linux, and every console whose mapped
  emulator has a recipe in `install_scripts`. The library, the details panel and the Play button
  all ask it. A console that fails it is listed when one of its games has a recomp, installed or
  to install, and shows those games only. Such a game's button is Get a Recomp, then Play once a
  recomp is installed (straight into the recomp when there is one, Play With when there are
  several). The details carry one sentence: "RomBox has no emulator for <console> yet." followed
  by what the button does. The game's file is never offered for download to play; a recomp that
  needs the game as its input still fetches it during its own setup. Show All Systems keeps its
  old meaning and lists every console and every game. Game requests stay limited to consoles
  RomBox can play. Origins `xone` and `vita` map to RomM's `xboxone` and `psvita` from this date;
  `switch2`, `ps5` and `xseries` already had their slugs. `atari2600`, `jaguar` and `3do` gained
  their slugs too. `mobile` matches Android and iOS games. `other` still matches nothing, and `dos` recomps still match
  nothing because a `dos` library folder is matched to the `pc` origin.
- **Recipes are downloaded.** RomBox's own setup for each recomp comes from a file it downloads
  from gh-pages, kept up to date by the daily pass. Nothing about a recomp's setup ships with the app.
- **Installs live in `recomps/<id>/`** inside RomBox's folder, with a portable marker where the
  recomp supports one, so its data stays beside it.

## What the catalog gives us

Per entry: `repo`, `tag`, `version`, `systems`, `assets` (file name pattern per OS), `files` (exact
file name and sha256 per OS, not always every OS), `about.igdb`, `needs`, and for multi-game recomps
a `games` list with each game's own IGDB id. `soon` entries have nothing to download and are skipped.
`replaced` maps old ids to new ones.

About a quarter of entries carry a `launcher` manifest (`recomplauncher.json`, format 1):

| Field | Use in RomBox |
| --- | --- |
| `inputs` | What the player provides. `dumps` (name, size, crc32 per region, revision and byte order) feed the ROM check. `extract` names an unpacker (`xdvdfs`, `iso9660`). |
| `prepare` | A one-time run of the recomp's own program with arguments, finished when every `done` file exists. |
| `start` | Program per OS, arguments and environment, with `{install}`, `{data}`, `{input:<id>}` and a few other placeholders. |
| `saves` | Paths for save sync. |
| `config`, `settings` | Settings files, their defaults and choices. Candidates for RomBox's settings pages. |
| `exit_codes` | What a failed start means, for the message the player sees. |

The download URL is `https://github.com/{repo}/releases/download/{tag}/{file}`, so installing needs
no GitHub API call and no rate limit applies. The sha256 is checked before anything is unpacked.

## Recipes

RomBox's own setup, layered over the manifest. Where both say something, the recipe wins.

Recipes are never shipped with the app. RomBox downloads them the same way it downloads the
catalog: one file, `recomps/recipes.json` on gh-pages, asked for at most once an hour with
`If-None-Match`. The last copy downloaded is kept beside the catalog only so an installed recomp
can still start offline. A recipe fix or a recipe for a new recomp reaches players as soon as it is
merged, with no RomBox release.

```json
{
  "format": 1,
  "families": {
    "n64recomp": {
      "vars": { "game_id": "" },
      "files": [{ "path": "{install}/portable.txt", "text": "" }],
      "place": [{ "from": "{input:game}", "to": "{install}/{game_id}.z64", "convert": "z64" }],
      "start": { "cwd": "{install}" }
    }
  },
  "recomps": {
    "zelda64recomp": { "family": "n64recomp", "vars": { "game_id": "mm.n64.us.1.0" }, "accepted_dumps": [ ... ] },
    "nx2navi": { "hide": "RomBox leaves it out: ..." }
  }
}
```

A family or recipe holds any manifest field (`start`, `prepare`, `config`, `inputs`, `saves`,
`folders`, `games`, `exit_codes`, `game`) plus RomBox's own: `files` (text files to write, `when`
missing or always), `place` (link or copy an input to a path, `convert: z64`),
`start.cwd`/`prepare.cwd`, `start.follow` (the game's own program name, when `start` runs a
launcher that starts it and exits; RomBox tracks that process for up to 90 s of looking),
conditional arguments (`{"args": [...], "if_missing": path}` or `"if_exists"`, a path in the
recomp's folder, checked at each start), `launcher` (`name`, `program`, `args`, `cwd`, `env` and
`mouse`, from 1.6.36: the port's own launcher, which the Start menu opens without the
RECOMPLAUNCHER, RECOMPLAUNCHER_MODE and RECOMPLAUNCHER_PAD variables), `fullscreen` (see below), `vars` (extra placeholders) and
the build-kit fields under "Build kits" below.
A recipe adds `family`, `hide`, `accepted_dumps`, `rating`, `rating_note` and `notes` (for
reviewers, left out of the built file). A recipe holding only `accepted_dumps` and `notes` leaves
the setup alone and needs no `fullscreen`. Objects merge key by key; other values replace; a `null`
removes what a lower layer said.

`lan` (from 1.6.37) lets a lobby run the port on every player's PC, connected by `LanTunnel`:
`env` with `{lan:address}` (this player's address, 127.77.0.<number>) and `{lan:others}` (the other
players' addresses, separated by commas), `ports` (the UDP ports the game uses), `match` (a value that
is the same for every build that can play together, on all systems) and `menu` (what the game calls
its LAN mode). The variables are set for lobby games only.

Some games take their port on every address of the PC, which leaves no room for the tunnel on the same
port. Their `lan` has `port` in place of `ports`: the UDP port the other players are reached at, which
can be any free one. `{lan:peers}` lists the other players as address:port, and `{lan:port}` is the port
this player's game has to use. It is different for every player, 16 apart. `max_players` is the most
players the game takes. RomBox versions that don't know `port` offer no LAN play for the game.

Some games find other copies only at certain addresses of the PC, by a number given at the start.
`args` adds arguments for lobby games, with `{lan:number}` as the player's number (1 is the host), and
`addresses` names the first three numbers of the players' addresses, such as `127.0.0`. `guest_folders`
lists folders such a game keeps apart for players 2 and up, and the player's own folder each leads to:
`{"{install}/saves{lan:number}": "{install}/saves"}`. A block with `args` and no `env` is ignored by
RomBox 1.6.43 and older.

A game that also uses TCP writes every port with its kind: `"ports": ["5150/udp", "5151/udp", "5150/tcp"]`.
The guests' connections go to the host's game, which has to host at `{lan:address}`. RomBox 1.6.44 and
older know plain numbers only and offer no LAN play for such a block.

### Title updates and add-on content

A game the library keeps as a folder can hold its title update and add-on content beside it:

```
roms/xbox360/Call of Duty - Black Ops II (World)/
  Call of Duty - Black Ops II (World).iso
  update/tu00000002_00000000
  dlc/...
```

The whole folder downloads with its layout kept. A recipe reaches those files through `inputs`:

```json
"inputs": [
  { "id": "game", "role": "game" },
  { "id": "tu", "role": "update", "name": "tu*", "sha256": ["..."] },
  { "id": "addons", "role": "dlc" }
]
```

| Role | `{input:<id>}` stands for |
| --- | --- |
| `game` | The game itself: its file, or the file that starts it in its folder. |
| `update` | The title update in `<game folder>/update`. |
| `dlc` | The folder `<game folder>/dlc`. |
| `file` | A file of the player's own, such as keys from their console. RomBox asks for it. |

An `update` input may narrow the choice with `name`, a pattern for the file name with `*` and
`?`, and with `sha256` or `sha1`, each one checksum or a list. A file fits when its name fits the
pattern and one of the listed checksums is its own. The first fitting file by name is used. With
no `name` and no checksums, the one file under `update` is used, and when `update` holds several
files the input stands for the `update` folder itself. Folders below `update` are searched too.

An `update` input is required unless it says `"optional": true`. When the game has no title
update the start stops with "It needs the game's title update, and your library doesn't have one
beside the game." When `update` holds files and none fits, the message says the update beside
the game is a version the recomp can't use. A `dlc` input is optional unless it says `"optional": false`. An
optional input the game lacks drops its argument, as other optional inputs do.

`{game_folder}` stands for the game's own folder. A game kept as one file has none, and the start
stops with a message saying the game needs a folder of its own.

A `file` input asks the player:

```json
{ "id": "keys", "role": "file", "title": "Choose Your prod.keys", "text": "The game needs the prod.keys file from your own Switch.",
  "label": "Key File", "extensions": [".keys"], "reject_codes": [12] }
```

RomBox asks when a port that is built on this PC is installed, and at Play when it has no working
file. The folders are shown in RomBox's own list, so a controller works. Only the file's place is
kept, in `config.cfg`. RomBox takes that place out of its logs, the setup log and the build output on
screen, and never copies or uploads the file. A setup step that ends with one of `reject_codes` makes RomBox forget the file, so the
next Play asks again; `prepare.exit_codes` says what the player reads. `label` names the line in the
port's settings where the player can choose another file. `"optional": true` never asks, and drops the
argument until a file is chosen there. RomBox 1.6.45 and older don't know this role, so set `needs_rombox`.

`"bios": "switch/prod.keys"` names a place inside the player's BIOS folder. A file there is used without a
question, so one copy serves Eden and every port. A file chosen for the port comes first. Without
either, the question also says where the file can go. When a reject code refuses the file in the BIOS
folder, RomBox asks, and tries that place again only once the file has changed. RomBox 1.6.46 and older
ignore the field and always ask. The keys are the player's own to put there (decided 2026-12-31).

**Mapped controllers.** Every port starts with the player's own SDL mapping lines at the end of
`SDL_GAMECONTROLLERCONFIG`, after lines Steam or the recipe put there. A port that only reads XInput can't use
them: give its entry `"xbox_controllers_only": true` and RomBox says so when only a mapped controller is
connected. Older versions of RomBox ignore the field.

A role must be written out. An input named `update` with no role keeps its old meaning.
`--recomp-plan=<id>` prints the game's folder and what each `update` and `dlc` input stands for.
With `--recomp-rom=<path>`, the folder holding that file counts as the game's folder.

### Build kits (2026-12-20)

A build kit is a fork's release that builds the game on the player's PC from the player's own game
files, with a controller alone. `bo2-360-nx` is the first. The family `families/build-kit.json`
holds everything the kits share, so a new kit's recipe is its family, its `inputs`, and
`prepare.requires`.

**The standard, as RomBox uses it.** It is written out in the fork's `docs/unattended.md`.

- The release is one zip. Its root, or one folder below it, holds `Unattended build.cmd`.
- RomBox runs `"Unattended build.cmd" --game-files <game folder> --work <install>/work --out
  <install>/build --tools <shared tools> --accept-msvc-license --portable-only`, hidden, and reads
  what it prints. The kit reads no input and downloads the tools it lacks.
- It prints `>> stage N/M <name>: <text>` at each stage (`game-files`, `tools`, `check`,
  `disk-space`, `build`, `manifest`) and `>> progress <percent> <stage> <step>` each time the
  percentage of the whole run, the stage or the build step changes. RomBox shows them in the setup
  box as "Step 5 of 6: Building. Compiling shaders." with the percentage on the
  bar. A kit from before the progress lines prints `[n/m] <text>` parts and percent lines, which
  RomBox reads until the first progress line arrives. The kit's `--progress-file` is unused: the
  lines carry the same.
- `network` in recomp.json names what keeps the game's network on this PC: `solo_arg`, an argument
  the modes carry, `solo_env`, variables to set, or `solo_ini`, a settings key with a solo and an
  online value. RomBox shows Online Play under Options, Recomp Settings. Since 1.6.8 it is on until
  the player turns it off: the game starts without the solo argument and without the solo
  variables, also when the mode's own `env` sets them, and the settings key gets its online value.
  Windows Firewall may then ask once whether the game may use the network. Off, the game starts
  with them, and Windows Firewall asks nothing. The choice is kept in the install record as
  `online`; a record without it has online play on. Records from 1.6.6 and 1.6.7 hold `false` from
  the old default and keep it. `network.enabled` is the kit's default for other launchers, and
  RomBox ignores it. A game with no online play has none of these keys.
- Exit codes: 0 done, 1 unexpected error, 2 wrong command line, 10 game missing, 11 wrong game
  files, 12 title update missing, 20 tool missing, 21 download failed, 30 build failed, 40 too
  little disk space. The family gives each a sentence that says what happened and what to do.
- It writes `<out>/recomp.json`, schema version 1: `modes` (id, name, program, working folder and
  arguments, with paths relative to the file), `default_mode`, `saves.path`, `network`, and
  `process` (`relaunches`, `programs`). RomBox starts a mode with exactly its `args`. For Black
  Ops II they hold `--net_lan=false`, which keeps the game's sockets on this PC, so Windows
  Firewall asks nothing; network play is off until RomBox offers a start without it
  (`network.solo_arg`). `RecompBuildManifest.cs` reads it and refuses any path outside the
  recomp's own folder.

**Recipe fields added for kits.** Each works in any recipe.

| Field | Meaning |
| --- | --- |
| `start.manifest` | The result file the setup step writes. The start program, its arguments and working folder come from the mode picked there, so the recipe names no program. `start.args` and `fullscreen.args` are added after the mode's own. |
| `prepare.requires` | Texts with placeholders. The step runs only when each can be filled, so a missing game or title update gives RomBox's own message before a long build is offered. |
| `prepare.exit_codes` | What the step's own exit codes mean. `exit_codes` at the top stays for the game's. |
| `prepare.stages` | Stage name to the text shown for it. Turns on reading of the stage and progress lines. |
| `prepare.steps` | Build step name, from the progress lines, to the text shown for it. |
| `prepare.confirm` | What the player is told before the step runs. Play shows it with Build It and Not Now. The Microsoft licence line lives here, and `--accept-msvc-license` is passed because the player chose Build It. |
| `prepare.start_after` | `false`: when the step ends RomBox says "<name> is ready. Press Play to start it." A player who left during a half-hour build comes back to RomBox. |
| `prepare.version` | Now takes placeholders. The family uses `{release}`, so a new release of the kit builds again. |
| `{tools}` | `recomps/_tools`, one folder for the build tools of every kit (5.1 GB for the first). Allowed only as an argument of `prepare`. Removing a recomp deletes it when no other installed recomp's setup uses `{tools}`. |
| `{release}` | The installed release's tag. |
| `prepare.parts` | The parts of a game that can be built on their own: `list` (each `id`, `name`, `note` with the time it takes), `all_note`, and `args` with `{parts}` for the chosen ids, added when the player picks some of them. The first Play asks what to build; later the Play question offers the parts still missing. The install record keeps the built parts once a build has finished. |
| Exit code 13 with a line `>> packages NAME NAME` | The step needs system packages. RomBox sets `ROMBOX_ASKS_PACKAGES=1` for every setup run, so the step stops here and RomBox asks the player, with the names. After Install the same step runs again with `ROMBOX_INSTALL_PACKAGES=1` and may install them. |
| `prepare.confirm_title`, `prepare.confirm_button` | The question above the confirm text and the button that says yes. Without them: "Build <name> on this PC?" and Build It. |

**Modes.** When the result file lists several modes, Play asks which one (Zombies, Multiplayer,
Campaign), with the one played last on top, and remembers it in the install record (`mode`).

**One session across a relaunch.** With `process.relaunches`, the game ends its process and starts
another of `process.programs` when the player changes mode in its own menus. When the followed
process ends, RomBox looks for a running one of those programs for six seconds and carries on with
it: the overlay, the close hotkey and the session's start time stay. Closing the game from RomBox
skips the wait. Leaving the game from its own menu is noticed six seconds later.

**Saves.** `saves.path` from the result file joins the recipe's `saves` list: removing the recomp
keeps that folder. `saves.exclude` is read and waits for step 7.

**Where things live.** `recomps/<id>/` holds the kit, `work/` (13.5 GB at its peak for Black Ops
II) and `build/` (10.4 GB). Removing the recomp deletes all three and keeps the save folder. The
work folder stays after a build, so a kit update builds again from a warm folder. One catch found
on 2026-12-20: the kit's copy step keeps files that are already in the work folder, so a kit
update that changes a source file builds the old file. Until the fork copies changed files, an
update of a kit needs its `work/` folder emptied first.

**Installing a kit.** The catalog's Windows file must be the kit zip. The listing therefore points
at the fork, and the fork publishes a release with that zip.

**What the setup prints.** Every recipe with a `prepare` step gets this, kits and the older ones
alike. While the step runs, the status box ends with "Press Y to see what it prints." Y opens a
readout over the screen: the plain status line and the percentage on top, and below them the
program's output in a fixed-width font, newest line last. It follows the newest line. Up and Down
scroll, the readout stays where the player put it, and it follows again once they are back at the
bottom. B closes it and the step carries on. RomBox keeps the last 2,000 lines in memory
(`SetupOutputBuffer`) and writes all of them to `setup-output.log` in the recomp's data folder
(`recompdata/`, which is kept on removal). When the step fails, the message names that file and
the dialog offers See What It Printed, which opens the same readout.

**Empty folders in a release.** The installer makes the folders a release ships empty. A kit's
source tree marks each bundled library with an empty `.git` folder and its build stops without
them. On an update, only folders the old release's files left empty are removed.

**Limits.** A running build can't be cancelled from RomBox. Quitting RomBox stops it, and the next
Play carries on from the step it had reached.
The kit unpacks Microsoft's SDK with `msiexec`, which refuses a tools folder reached through a
junction or symbolic link (exit code 21), so `recomps/` must be a real folder.
`--recomp-install-file=<zip>` with `--recomp-install=<id>` installs from a local file in place of
the download, with the catalog's checksum still checked.
`--ui-capture-view=setup-output --ui-capture-recomp=<id>` starts the selected game's setup step,
waits `--ui-capture-wait` seconds and pictures the readout; `--ui-capture-view=setup-failed`
pictures the failure dialog.
When no Python 3.11 is installed, `Unattended build.cmd` puts its own Python in `tools/` inside
the kit, outside the shared folder (13 MB).

`format` is the recipe format version. A RomBox that does not know the format ignores the file and
falls back to the catalog's manifest, so a newer format never breaks an older app.

Most recomps share a runtime (N64Recomp/N64ModernRuntime, XenonRecomp/ReXGlue and a few others),
and the runtime decides where the ROM goes and what the config files look like. The heavy work is
in the family templates. A recomp's recipe is mostly its family and its accepted dumps.

The source is kept for review as one file per family and per recomp under `web/recomps/` on main.
Merging a change there builds `recipes.json` and publishes it to gh-pages.

A recipe only ever points at files inside the downloaded, checksum-verified release and the
recomp's own folder. It cannot name a URL to download or a program outside the install.

### Ready-made packages for several games (2026-12-20)

COGBox plays four Xbox 360 Gears of War games from one install. Its fork's package holds a setup
program, `CogBoxSetup.exe`, which downloads COGBox's own release and copies each game out of the
player's disc image. Nothing compiles. The recipe is `recipes/cogbox.json`, and it uses two fields
of a `games` entry. Both need RomBox 1.6.6.

| Field | Meaning |
| --- | --- |
| `games[].mode` | The `id` in the result file's `modes` that is this game. The game the player pressed Play on starts, with no question. The setup step runs until the result file lists that mode, so each game is set up at its own first Play and the earlier ones stay. |
| `games[].prepare` | What this game changes in `prepare`: `confirm`, `confirm_title`, `confirm_button`, `label` and `exit_codes`, merged key by key. |

- **When the step runs.** `done` and `version` count for the whole recomp, and the mode for one game.
  A new release of the package runs the step once more, at the next Play of any of its games; that
  run renews COGBox for all of them.
- **Exit code 0.** The setup ends with 0 when any game is ready. When the player's own game is
  missing from the result, RomBox shows the message for code `0` in `prepare.exit_codes`.
- **Firewall.** `--local-only-runtime` keeps the games' ports on 127.0.0.1. With upstream's own
  runtime, Gears of War 3 and Judgment open a public port at their start and Windows shows a window
  that needs a mouse.
- **Saves.** Each game's `saves` lists its `user` folder and the `user-p2` to `user-p4` folders of
  split-screen players. Removing COGBox keeps them and `settings.ini`.
- **Setup programs in a release.** RomBox runs a release whose only program is named like an
  installer. A program the recipe names in `prepare.program` is left in place for the setup step.

## Build order

1. **Catalog sync and matching.** Done: `RecompCatalog.cs`, matching in `RecompLibrary.cs`.
2. **One card per game.** Done: installed recomps attach to their game (`RecompLibrary.Merge`),
   Play asks once and remembers (`[PlayWith]` in config.cfg), Start menu has Play With..., Get a
   Recomp and Remove a Recomp. The netplay lobby ignores recomps.
3. **Installer.** Done: `RecompInstaller.cs`. Downloads the catalog's file for this computer (the
   Windows one through Proton on Linux when there is no Linux build), checks its sha256, unpacks
   zip/7z (bundled 7-Zip), tarballs and RAR (`tar`), AppImages (`--appimage-extract`, run as a
   folder) and single portable `.exe` files, unwraps one top folder, and swaps old release files
   for new ones with a rollback. `recompdata/` and anything else the game wrote stay. Only files
   whose catalog scan is green, or yellow and reviewed, are offered. Records go in
   `recomps/_installed/<id>.json`. Start: manifest `start` (program, args, env, placeholders),
   or the program picked at install; the `RECOMPLAUNCHER*` variables are set so recomps skip their
   own launcher and updater. A manifest `prepare` that hasn't run blocks the start with a message
   until step 4. `--recomp-install=<id>` / `--recomp-uninstall=<id>` run one and quit.
4. **Recipe engine.** Done: `RecompRecipes.cs` downloads `recomps/recipes.json` (hourly, ETag,
   through `CachedDownload.cs`, shared with the catalog) and layers family, manifest, recipe.
   `RecompSetup.cs` turns the result into a launch plan: `files`, `place` (with `convert: z64`)
   and `config` (ini/toml/json; `new`, `ensure`, `always`, `game_path`) are written first, then
   `prepare` runs once (default options on, `timeout`, `done` files, `version`; the finish is
   stamped in the install record), then `start`. Optional inputs RomBox lacks drop their arguments;
   required ones, and game inputs with `extract`/`into`, stop the start with a message.
   Inputs with the role `update` or `dlc` stand for the title update and the add-on folder in the
   game's own folder, and `{game_folder}` for that folder.
   Multi-game recomps pick their `games` entry by name. `exit_codes` become the message shown when
   the recomp closes with that code. Writes and programs outside `recomps/<id>/` are refused.
   Remove keeps `recompdata` and every save folder the setup lists inside the install. With no
   start program anywhere, Play asks once which program starts it (`PcGames` scoring; a clear
   winner is used without asking). Recipe `hide` removes a recomp from Get a Recomp, and
   `accepted_dumps` overrides the manifest's. `--recomp-plan=<id>` prints a plan and writes its
   files without running anything. Sources are in `web/recomps/`, built by
   `tools/recomps/build_recipes.py`; the five left-out recomps are hidden there. Not yet published
   to gh-pages.
5. **N64Recomp family.** Recipes written: `families/n64recomp.json` (portable.txt, the ROM placed
   as `{install}/<game_id>.z64`, working directory the install folder, saves/settings/mods kept on
   removal), `recipes/zelda64recomp.json` and `recipes/starfox64recomp.json`, both silver (one
   Start Game press). `place` makes a hard link when the ROM needs no byte-order change (no extra
   space; removing the link leaves the player's file; the runtime deletes a mismatching stored ROM,
   which then only removes the link) and copies only across drives or to convert. Verified on
   Star Fox 64 Recompiled 1.0.3: link made, XXH3-64 of the placed ROM matches `rom_hash`. Started
   2026-12-13 with RomBox's planned program, folder and environment (run by hand, outside Play):
   it wrote its settings beside the program (portable mode took) and kept the linked ROM (the
   runtime deletes one that fails its check). Zelda64Recomp needs a Majora's Mask ROM to test.
6. Family survey of the whole catalog, then the daily pass below.
7. Save paths into `SaveSyncManager`.
8. Import RecompLauncher installs (read its `library.json` once, adopt the folders, follow
   `replaced` ids), then remove the RecompLauncher code and Start menu entries.

## Survey of the most played recomps (2026-12-12)

The 30 most-played recomps that couldn't be started from the command line by the catalog's
manifest, read at source level. Clones and full reports were in the session scratchpad; the
conclusions are here.

**Pull requests are a weak lever.** The projects with the most players are the least open to them:

- N64Recomp (Zelda64Recomp, N64ModernRuntime, RecompFrontend): CONTRIBUTING bans AI-assisted
  contributions outright, and on 2026-12-12 the maintainer closed requests for a launcher
  handoff format as not planned ("not interested in supporting any third party launcher
  standard"). Games also update their runtime pin rarely (Zelda: 16 months).
- UnleashedRecomp bans AI-generated contributions of any kind. Dusklight won't take primarily
  AI-generated ones. HarbourMasters (Shipwright, 2Ship and the rest) take AI-assisted code with
  disclosure and a hand-written description, and on 2026-12-12 said they "do not support or
  endorse 3rd party launchers". mm3d-dekui bans substantial AI code; Luigi's Mansion's ban is the
  upstream lm-decomp's (a full ban), while the recomp itself has no rule.
- Open to AI-assisted PRs: LAS Recomp (target `develop`; "by hand, with AI assistance or anything
  in between are equally welcome", no disclosure rule found), OpenSmash-Ultimate (with
  disclosure). The 2026-12-13 survey adds CTR Nitro-Fueled, BLACK XBE, Let's Go and sms-launcher.

Any PR to these projects is the user's own call, written and sent by them.

**Most already have a way in without a PR**, so the work is recipes:

| Recomp | Way in today |
| --- | --- |
| N64Recomp games | Write the ROM, big-endian and padded to 4 bytes, as `<config>/<game_id>.z64`; XXH3-64 must match the game's `rom_hash`. Config is `%LOCALAPPDATA%\<program_id>`, `~/.config/<program_id>` or `$APP_FOLDER_PATH`, or the working directory with `portable.txt` there. Start with the exe's folder as the working directory. The player still presses Start Game once, except in DK64 (`--game dk64`), Dinosaur Planet (`--skip-launcher --game dino-planet`), Conker (`start_game_directly`), Snap 64 (no menu), Rush 2, Wave Race 64 (ROM as first argument) and n64hub's games (`--boot`). Runtime PR #153 (merged as cdf5abb) adds `--game <mod_game_id>` for the rest once each game pins it and passes argc/argv. |
| Shipwright, Ghostship, 2Ship | Working directory is the data folder on Windows (`SHIP_HOME` on Linux). Pass the ROM path as the only argument while the `.o2r` is missing, never after (it asks to re-extract). Shipwright asks "Run SoH?" once, in an in-game popup (`gSettings.ControlNav=1` should let a controller answer it; untested). 2Ship 5.0.1 no longer asks (PR #1882). SpaghettiKart takes no arguments: ROM in the working directory, two message boxes. |
| Dusklight | `Dusklight <disc image> --user-dir <data>` |
| Wind Waker HD | `"Wind Waker HD.exe" --console-setup --image <disc> --data-dir <data> --yes --no-launch`, then `--data-dir`/`--user-dir` |
| Tenkaichi 3 | `-setup --install <iso>`; `BT3_DATA`, `BT3_SAVES`, `BT3_SETTINGS`, `BT3_UPDATE_CHECK=0` |
| Nebula (Galaxy) | `nebula-import import <disc> --output <dir>`, then `--pak --data --saves --settings` |
| Luigi's Mansion | `--us-disc <iso> --setup-auto`, `LM_PORTABLE=1`, `LM_UPDATE_CHECK=0` |
| Super Mario World | `--rom <file>` skips its launcher; saves go beside the exe whenever that folder is writable |
| NSMB Wii | No arguments allowed; write `paths.dvd_root` in `Config.toml` or a `game` folder beside the exe; `portable.txt`; `NSMBW_NO_UPDATE_CHECK=1` |
| LAS / Let's Go | `--play` (a bare flag) with the game folder as a separate argument, `LARECOMP_DATA_ROOT`. LAS v0.6.3 builds once with `LARECOMP_LAUNCHER_EXTRACT=<folder>`; its next release has `--prepare`. Let's Go's headless `--prepare` is open as PR #60 |
| Unleashed | `--use-cwd` with an installed `game/` folder; the install itself is only its wizard |
| larp | `larp.exe run <exe> --execute`, `LARP_DATA_DIR` |
| Bloodborne, SotC, Uncharted, iss | Python launchers with `--play`; the game folder comes from their own settings file, so the recipe writes that file |
| CTR Nitro-Fueled | A C++ Dear ImGui launcher with `--play`; the merged 1.21 folder at `CUSA13795-1.21` beside it |
| iss-pc, AstroHybrid | Their own `recomplauncher.json` covers it |
| mm3d-dekui, OpenSmash | The catalog has no manifest for either (`launcher: null`). mm3d-dekui v1.1.0 reads `game/mm3d.cci`; v2.0.0 adds `--prepare --game=`. The catalog serves OpenSmash's bare exe on Windows and its macOS tarball for Linux; the usable file is `OpenSmash-vX-Windows-x64.zip` |

**Left out until they change:** NX2navi (moved to Triforce, off GitHub; its 0.12.0 zip is a
handover window, and the updater checks SHA-256 but no signature), inFAMOUS Reborn (prebuilt exes
committed, only a setup .exe released, no license), Symphony Recomp (its code is public, but CI
builds from a private repo holding the game disc; recheck under the 2026-12-13 recipes), BLACK XBE (SDK fetched from an unpinned
branch), sms-launcher (downloads a toolchain and builds on the player's PC). AstroHybrid's Windows
builds are made by hand with binaries committed; it stays listed, flagged for review.

## RomBox's own list (2026-12-13)

RecompLauncher's catalog states no license or terms (its launcher's code is GPL-3.0; the catalog,
site and manifest schema say nothing), and recomp.fyi's table needs written permission to copy.
So RomBox builds its own list from the original sources: GitHub, each project's own repo and
releases, and IGDB. recomp.fyi is not used.

**RecompLauncher's list in full (decided 2026-12-18).** RomBox is mostly for the project owner's
friends, and the owner wants every recomp on RecompLauncher's published list. A nightly sync job
(`discover.py --recomplauncher-only`, then `review.py --recomplauncher-only`) lists what is new on
it straight onto main, under that list's game and console, with no review. RomBox's own search
keeps looking for recomps that list doesn't have and proposes them through the pull request; it
leaves the repositories on that list to the sync. Each release, its files, checksums, virus check
and setup still come from RomBox's own tools, and only files that pass RomBox's own virus check are
offered. The listings RomBox left out on purpose stay out: an author who asked launchers not to
include their project, builds that can't be matched to their source, and projects that download
and build code on the player's computer. Before this, only the list's repository names were read
(2026-12-13).

- **Listings:** `web/recomps/sources/<id>.json`, one per recomp: `status` (`listed`, `new` or
  `rejected` with a `reason`), `repo`, `name`, `game`, `origin`, `igdb`, optional `games`,
  `files` (a glob per OS when the automatic pick is wrong), `prerelease`, `cleared` (sha256s a
  person checked after a yellow scan), and `found` (what discovery saw, for the reviewer).
- **Discovery** (`tools/recomps/discover.py`): code search for `recomplauncher.json`,
  `.recomp.json` and `.gitmodules` naming N64ModernRuntime, XenonRecomp or ReXGlue; repository
  topics; open issues labelled `recomp-request` or `recomp-listing`. A repository becomes a `new`
  listing only when its newest release has a Windows, Linux or macOS build. Game, console and IGDB
  id are guesses. Flags: no license, archived, fork, pre-release, only installers, console still on
  sale. At most 40 new a run.
- **Build** (`tools/recomps/build_index.py`, four times a day): for each `listed` recomp, the newest
  release, the Windows and Linux file with GitHub's published sha256, the license, stars, and
  `recomplauncher.json` from the release or the repo at that tag. A new release of a recomp whose
  current release was checked waits under `next`; the checked one stays on offer. A recomp seen
  for the first time is offered at once with `pending` files, which RomBox won't install. An
  unchanged release reuses yesterday's details (about one API request per recomp).
  Each run asks about at most 450 recomps (`--max-checks`): new ones first, then the ones with the
  oldest `checked` date. The rest keep their entry, with details from their listing. The Actions
  token allows 1,000 requests an hour, and the list passed 2,500 recomps on 2026-12-14, so every
  recomp is asked about every day or two.
  Output `recomps/index.json` keeps the catalog's field names and holds the recipes too, so
  switching RomBox is a change of address.
- **GitLab** (2026-12-13): a listing with `"host": "gitlab.com"` is read through GitLab's API in
  the same shapes as GitHub's. Release files there are links; their sha256 and size come from the
  project's package registry, or a sibling `.sha256` file, or a one-time download. Index files from
  outside GitHub carry `url`, which RomBox downloads from (the checksum check still applies).
  Discovery searches GitLab projects by topic and by "recomp"/"recompiled" (gitlab.com offers no
  public code search) and skips GitLab copies of GitHub repositories. Requests may link either.
- **Virus checks** (`tools/recomps/scan.py`, hourly, though GitHub starts it only a few times a
  day): each run looks up as many checksums as fit in 25 minutes, up to what VirusTotal says is
  left of the day's 500, less 10 kept for the list's rebuilds (10 a rebuild). `pending` files
  first: those RecompLauncher's list says passed its own check, then Windows files, then the rest,
  most-starred recomps first. RecompLauncher's results only set the order; every file is looked up
  (two it passed came back harmful here). A file VirusTotal hasn't seen becomes `unknown` and is
  retried every third day. The checks and the rebuild read the list from the gh-pages branch,
  since the published copy can be ten minutes old. 3+ engines red, any flag yellow, none green. Nothing is
  uploaded. A waiting release replaces the offered one once every file is green, or yellow with
  its sha256 in the listing's `cleared` (which also marks it `reviewed` for RomBox). A flagged
  file records the engines and their verdicts in `flagged_by`. From 2026-12-14 only green files
  are offered: no new yellow file is cleared (project owner's decision).
- **Review:** discovery commits to one standing branch, `recomps/found`, with one draft pull
  request. Setting a listing to `listed` and merging lists it. For the many the rules leave
  undecided, `tools/recomps/review_page.py --library <RomM export>` builds a page: each one with
  its link, description and best guess. From 2026-12-18 the page opens on the rows whose game is
  known, most stars first (320 rows on that day, down from 1,797 on the whole page before). The
  other groups are one click away: in your library, no game name, PC games, might be a launcher,
  might not be a recomp, might not be a game, might not run on a PC, those the rules listed on
  their own (`"listed_by": "rules"`) so a wrong name can be put right, and everything. Its saved
  `recomp-decisions.json` goes through `tools/recomps/apply_review.py`. The five repositories
  under "Left out until they change" are in `LEFT_OUT` in `recomps_lib.py`: `review.py` keeps
  them rejected, the page never shows them and `apply_review.py` skips them.
- **Listing rules** (`tools/recomps/review.py`, after discovery; decided 2026-12-13 and 14): a
  recomp or port of a game with a PC build is listed, including consoles still on sale, projects
  without a license, installer-only releases and accounts that publish hundreds of recomps.
  Rejected with a reason: app stores, launchers, tools and toolchains, mod managers, resource
  packs, add-ons for another port (mods, online play, patches, repackaged AppImages), builds that
  only run on a console (PS5 packages, Vita, Wii U, Xbox Developer Mode), and programs that aren't
  games. A candidate whose game or console can't be worked out stays `new` for a person, and so
  does a port of a PC or DOS game (2026-12-18: that list holds original open-source games, often
  under wrong names). The game name comes from the project's `.recomp.json`, then RecompLauncher's
  list, then the description, and is filled in even when the candidate waits. A project on
  RecompLauncher's list skips these rules and is listed under that list's game and console.
  `build/recomps/review.md` sums up each run for the person checking it.
- **Rules for candidates with no game of their own** (`no_game_of_its_own` in `review.py`,
  2026-12-18). Each reads the repository's name, description, topics and flags, and each
  rejection records its reason. Counts are from the first run, over 1,798 waiting candidates:
  - *Tools* (184): the description opens with a tool word (tool, utility, plugin, library, SDK,
    framework, decompiler, disassembler, compiler, converter, extractor, patcher, a save or level
    editor, MCP server, emulator, compatibility layer), or the name or a topic says decompiler,
    disassembler, toolkit or SDK. A recompiler, toolkit or runtime counts as a tool only when it
    is for games in general ("for PS2 games", "turns ROMs into"). One that names its game stays
    for a person ("Static recompiler that turns International Rally Championship into a native
    Windows game"), and so does one that says "bring your own ROM".
  - *Add-ons* (163): a mod, mod pack, fix, patch, translation or language pack for another port
    ("Shiny Pokemon for gen1recomp", "Fixes for the PC port of Silent Hill 3"), by description,
    name (`-mod`, `-fix`, `-patch`) or topic. A mod loader named last in a port's list of
    features is left alone, and so is a repository that says it is a native port.
  - *Launchers and library apps* (33): "launcher for ...", "one launcher for", "all in one
    place", Obtainium-style update managers, and names with "launcher" whose description talks
    of a library or hub. A launcher that comes with its maker's own port, or builds the game from
    the player's copy, stays for a person under "might be a launcher".
  - *Found by a word in the name* (77): decompress, decompose and recompress match the searches
    for "decomp" and "recomp" and have nothing to do with games.
  - *Programs that were never games* (12): a port of a compiler, a web server, a browser, a bot,
    and descriptions about PDFs, Kubernetes, UEFI and the like.
  - *Gone* (12): the repository no longer answers on GitHub (`--read-topics` flags these).
  - *Copies* (12): a GitLab listing whose project also has a GitHub listing with the same name,
    the same owner apart from punctuation, and the same release (Nostalgia_Realm on GitLab and
    NostalgiaRealm on GitHub, which gave Kao the Kangaroo two rows). Discovery skips these too.
  Every list was read in full while the rules were written, which found about twenty real ports
  and led to the exceptions above. Two random samples followed (82 and 72 rejections). The first
  found two real ports (a Tom & Jerry port described by its features, and a GTA VI launcher that
  ships its maker's own port); both rules were fixed. The second found none.
- **Doubts that keep a candidate waiting** (2026-12-18): "not clearly a game" (nothing in the
  name, description or topics says game, ROM, disc, console, play or a recomp word: found by a
  loose phrase such as "native port of TypeScript") and "might not run on a PC" (the description
  names a phone, a Mac, a handheld or another console as the target, nothing says Windows, Linux
  or PC, and no release file names Windows or Linux). Each has its own group on the review page.
- **Topics:** discovery records each repository's topics in `found.topics`.
  `review.py --read-topics` fills them in for waiting candidates found before 2026-12-18, 100
  repositories a request.
- **Consoles** (`ORIGIN_WORDS` in `discover.py`, 2026-12-18): DOS, PC and Neo Geo are looked for
  ahead of every other console. A PC game is one built on pcrecomp, or described with "(PC)",
  "the PC game", Win32, Win16, Windows 95/98/3.1, GOG or a Steam copy; it gets `pc`, or `dos`.
  "Neo Geo", MVS and neogeorecomp give `neogeo`, "Neo Geo CD" gives `neogeocd` (new), and
  "Hyper Neo Geo 64" gives `arcade`, since that board is an arcade machine and its recomps are
  built on N64Recomp. Neo Geo Pocket is left alone. Also new in the guesses: 32X, Master System,
  Game Gear, Virtual Boy, CD-i, Amiga, 3DO, Jaguar, Atari 2600, Sega Chihiro (arcade), "Super
  NES", "Wii-U". Fixed: "8 GB" was read as the Game Boy, "Operation Genesis" and "Genesis3D" as
  the Genesis, "PC engine in C++" as the PC Engine. `review.py` checks the console of a waiting
  candidate again with these words. Eleven listed recomps had their console corrected by hand:
  Metal Slug 3, 5 and X and Real Bout Fatal Fury (arcade to neogeo), Super Baseball 2020 (arcade
  to neogeocd), Samurai Shodown 64 and Fatal Fury: Wild Ambition (n64 to arcade), Rogue (3ds to
  dos), Handkerchief (vita to pc), Moto Racer (psp to pc), Donkey Kong Country 3 (nes to snes).
  RomBox's own table of consoles (`SystemSlugsByOrigin` in `scripts/backends/RecompLibrary.cs`)
  has no entry yet for `neogeo`, `neogeocd` or `dos`, so those recomps pair with no library game.
- **Game names** (`GAME_IN_TEXT` and `tidy_game` in `review.py`, 2026-12-18): a name used to stop
  at the first full stop, a capital "The" was dropped, and a clause about the port stayed on the
  end ("Plants vs", "Thing", "Sly Cooper 2 done through"). A full stop now ends a name only
  before a new sentence, "The" stays, and the name ends at "by", "made with", "built", "done
  through", "that", "with <feature>" and the like. Names are also read from "<game> (Xbox 360)
  ...", "<game> Recomp", "<game> running natively on ...", and from Spanish and Portuguese
  phrases ("Port nativo para PC de <game>"). A name read from the description earlier is read
  again on each run, so these fixes reach candidates that already waited.
- **Requests:** issue forms "Request a recomp" and "List my recomp". A labelled issue runs
  discovery for just the requests at once. `recomps/request/` on gh-pages forwards to the form
  with `?game=` filled in, for a link from inside RomBox.
- **Running:** `.github/workflows/recomp-list.yml`: the build at 00:17, 06:17, 12:17 and 18:17 UTC,
  discovery at 06:17, on every push to main
  that touches `web/recomps/` or `tools/recomps/`, and on request issues. The build publishes
  `index.json`, `recipes.json` and the request page to gh-pages when they changed.

Seeded with three recomps checked by hand: zelda64recomp, blocksphere, hangtimerecomp.

### Fullscreen

Every recomp starts fullscreen, every time (decided 2026-12-13). Each recipe that isn't hidden says
how in `fullscreen`, itself or through its family: `config` (settings written with `always`, so a
change in the recomp's own menu is undone at the next start), `args`, `env`, or a text saying why
nothing is needed. `build_recipes.py` refuses a recipe that says nothing. It is its own key because
`config` lists replace each other between layers and a recipe's own settings could drop it. The
N64Recomp family sets `graphics.json` `wm_option` to `Fullscreen`; verified on Star Fox 64
Recompiled, with its other settings kept.

### Recipes written 2026-12-13

45 recipes in `web/recomps/recipes/`, each read at the catalog's release tag with file:line in its
`notes`; none started from RomBox yet except Star Fox 64 Recompiled. 27 gold, 12 silver, 1 bronze
(Uncharted: a one-time OK box on 1.00 copies), 5 hidden. Silver N64 games (Banjo, Bomberman 64 and
Hero, Dr. Mario, Goemon, Harvest Moon, Mario Kart, Mega Man, Star Fox, Zelda) need one Start Game
press until each ships runtime `--game`. Dusklight is silver for its one-time crash-report consent
window.

Folder games (done the same day): a RomM game whose files sit in folders below its own (RomM's
`has_multiple_files`, with a file's `file_path` deeper than the game's `full_path`) is unpacked
with its folders kept into `roms/<system>/<fs_name>/`, and `{game}` is that folder (a PS3 copy
gives RPCS3 its `EBOOT.BIN`, as the local library does). Games of several files side by side
(.cue/.bin) unpack flat as before. Deleting a download now removes it from where it was unpacked;
it used RomM's server-side paths. Untested with real data: the user's RomM holds no such game.
That moved CTR, SotC, Bloodborne (`--run`, no write outside its folder), larp, LAS and NSMB Wii
from drafts to recipes.

Also done: a start program that the setup step creates is worked out after that step runs.

Four drafts remain in `web/recomps/drafts/` (not built), each waiting on a decision:

1. GoW Native and OpenSmash build the game on the player's PC, downloading build tools (40-75
   min). sms-launcher is hidden for the same reason, while Wind Waker HD's recipe (a pinned,
   SHA-256-checked compiler) is listed: one policy for all four. From 2026-12-20 a fork that
   follows the build-kit standard (see "Build kits") is the way in for these.
2. Nebula on Windows ships only a setup .exe, which RomBox refuses to install.
3. iss-pc can only be set to fullscreen in a file under `%APPDATA%`, outside its folder.
4. OpenSmash also needs key files, a Build Tools license answered in RomBox, and a different
   release file than the catalog's.

Hard links and the game's own writes: N64Recomp games write their stored ROM only after the player
picks one in their picker and it passes the checksum, so a write through the link holds the same
bytes. Games that rewrite it on every start (Wave Race 64, Castlevania: Legacy of Darkness) get
their ROM somewhere else and keep their own copy. A recipe for a game that writes to the placed
file must not place it at the game's own stored path.

A catalog manifest's `saves` list replaces the family's (lists replace), so recipes for those
games restate it.

### Ratings

Each recipe can carry a `rating` and a `rating_note`, judged with RomBox's own setup applied and
counting the first start:

- **gold:** Play goes straight into the game. Any one-time setup is RomBox's and needs no input.
- **silver:** it goes through the recomp's own launcher or menu, and all of it works with a
  controller.
- **bronze:** it needs a mouse or keyboard at some point.

RomBox shows the rating after the recomp's name in Get a Recomp and Play With, and lists gold,
silver, unrated, then bronze. Recipes are what raise a rating, such as putting the ROM in place so
the file picker never shows. The request forms ask how a recomp starts, as a first guess.

## Daily pass

Once a day, early morning. Most days nothing has changed and the pass ends after one request.

1. Ask for the catalog with the last ETag. A 304 ends the pass.
2. Compare it with the snapshot kept in the repo (`tools/recomps/catalog-snapshot.json`: id, tag,
   file names and sha256, a hash of each manifest). Sort changes into new recomps, new releases,
   changed manifests, removed recomps and renamed ids.
3. For each new recomp or new release, list the Windows and Linux release archives without
   downloading them (two HTTP range requests read a zip's directory) and match the file list against
   each family's fingerprint.
4. Check every recipe touched by a new release: its program and the files it relies on still exist.
5. Draft recipe changes:
   - new recomp in a known family: a recipe from the family template, with accepted dumps taken from
     the project's README and the No-Intro names it gives
   - recipe broken by a new release: read the release notes and fix it
   - unknown family: written up for a person to look at
6. Open one draft pull request against `web/recomps/` with the recipes and a summary, and update
   the snapshot. It never merges. Merging builds `recipes.json` and publishes it to gh-pages, and
   players have it within the hour.

Steps 1 to 4 are a script (`tools/recomps/daily_pass.py`) that runs anywhere and writes a report.
Steps 5 and 6 need judgment: reading READMEs, deciding which dumps a recomp takes, fixing a recipe.

### Running it in the cloud with Claude

A Claude Code cloud scheduled task (`/schedule`) can run the whole pass. It starts a cloud agent on
a cron schedule against this repository on GitHub. The agent runs the script, does steps 5 and 6,
pushes a branch and opens the draft pull request.

What it needs:

- the repository on GitHub with Claude's GitHub access, so the agent can clone, push and open PRs
- network access from the cloud environment to `recomplauncher.com`, `github.com`,
  `api.github.com` and `objects.githubusercontent.com`
- the script and the family fingerprints from step 6 in place first, so each run has a fixed job

On a day with no change the agent runs one script and stops. A day with new recomps costs one agent
session of reading and drafting. A GitHub Action that runs steps 1 to 4 and starts the agent only
when there is work would cost less, and needs more setup. Start with the scheduled task alone and
move to that if the daily runs cost too much.
