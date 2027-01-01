# Controller setup

GillCube sets up controllers through Steam Input. Start the app from Steam with Steam Input on, and
GillCube points each emulator at the right controller for every player, so Player 1 stays Player 1.

On Windows the app asks once, at first startup, how to set up controllers. Change the answer at
any time in **Settings > Input Settings > Controller Setup**.

| Method | Pick it when | What GillCube does |
|---|---|---|
| **Steam Input** (recommended) | You start the app from Steam (a non-Steam shortcut, Big Picture, or Steam Deck desktop) with Steam Input turned on | Points each emulator at Steam's controller for every player. |
| **Manual** | You want to set up each emulator yourself, or you don't use Steam | Leaves every emulator's controller bindings and device settings alone. |

When the app is running outside Steam, choosing Steam Input also adds GillCube to your Steam library
(see [Adding GillCube to Steam](#adding-gillcube-to-steam)). With Steam Input chosen and the app started
outside Steam, GillCube leaves emulator controller settings alone, as it does for Manual.

On Linux there is no prompt. Emulators read your controllers directly, and for emulators that
need to be told which pad to use (Dolphin and gopher64), the app points each player at their
controller on every launch, in connection order or the order set with **Start > Assign
Controllers**. When you start the app from Steam with Steam Input on, the app notices Steam's
controllers and follows the Steam Input rules below: Steam's connection order sets players, and
**Start > Assign Controllers** is hidden.

On a Mac there is no prompt either, and emulators keep their own controller settings, as with
Manual.

The app's own menus work with any controller under both methods. Button prompts are the same for
every controller: face buttons show their position (top, right, bottom, left), and Start shows
the Xbox, PlayStation and Nintendo symbols side by side.

## Mapping a controller

**Settings > Input Settings > Map a Controller** is for a controller whose buttons come out wrong, such
as an old gamepad or a guitar on an adapter. Choose **Controller** or **Guitar** and press each button
as it is shown. Hold any button to skip one your controller doesn't have. GillCube offers this by itself the
first time a controller it doesn't know is plugged in.

GillCube keeps one mapping per controller model, in `controller_mappings.txt` in the app folder, and uses
it in two places:

- GillCube's own menus.
- Ports and PC games that read controllers through SDL. They get it when they start.

Emulators keep their own controller settings. Ports that only read Xbox controllers don't see the
mapping; use Steam Input for those. While Steam Input handles a controller, games see Steam's
virtual pad and the mapping does nothing, so turn Steam Input off for a controller you map here.

## Adding GillCube to Steam

On Windows and Linux, GillCube offers at startup to add itself to your Steam library and restart
from Steam, whenever it starts outside Steam and finds Steam installed. **Settings > Input
Settings > Steam Library** has the same button, and its status says whether GillCube is there.

Steam only reads new library entries when it starts, so if Steam is running GillCube asks to restart
it. It then closes Steam and writes:

- the shortcut, in `userdata/<account>/config/shortcuts.vdf`;
- library artwork and an icon, in `config/grid/`;
- Steam Input turned on for the shortcut, in `config/localconfig.vdf` (skipped when you chose
  Manual controller setup).

Last, it starts GillCube through Steam and closes the copy that was running. Each file it changes
keeps its previous version beside it with a `.rombox-backup` suffix. When GillCube is already in the
library, the button restarts it through Steam without touching Steam's files.

If you move the GillCube folder, the shortcut is repaired in place, keeping your play time and
Steam's per-game settings. A name you gave the shortcut in Steam is kept.

`gillcube -- --add-to-steam` writes the same files from a terminal and exits. Close Steam first.

To add it by hand instead: in Steam, choose **Games > Add a Non-Steam Game to My Library**, browse
to the app folder, and add `gillcube.exe` (Linux: `gillcube.x86_64`). Then open its **Properties >
Controller** and choose **Enable Steam Input**.

## Steam Input

Steam translates every controller you hold into a Steam virtual Xbox pad before an emulator sees
it. GillCube passes those pads through and writes each emulator's device setting so player 1 is
Steam's first pad, player 2 its second, and so on.

1. Add GillCube to Steam (above). This turns on Steam Input for its shortcut. If you added it by
   hand, open **GillCube > Properties > Controller** in Steam and choose **Enable Steam Input**.
2. Start GillCube from your Steam library. On Windows, choose **Steam Input** at the first-startup
   prompt.

Steam decides player order. It numbers its pads separately for each program it starts, so the app
cannot set the order for a game, and **Start > Assign Controllers** is hidden with this method.
Players follow Steam's connection order inside each game; when a pad drops off, the players after
it move up.

Steam keeps the controllers' layout and any per-game remapping you set in Steam. Emulators started
by the app inherit Steam's hooks, so the Steam overlay works in-game.

### Changing buttons

With Steam Input chosen, the settings page for GameCube, Wii, PlayStation and PlayStation 2 has a
**Show Controller Mappings** button. Open it, pick a console button for a player, and press the
button on your controller that should do that job. GillCube writes the buttons you changed into the
emulator before each game started from Steam. Buttons you leave alone keep the emulator's own
setting.

## Manual

GillCube writes nothing to emulator controller bindings or device settings. Configure each emulator once from its own
menu (**Start > Launch Current Emulator** opens it without a game); settings live in
`emulators/<name>/` and survive updates.

| Emulator | Where to set controllers |
|---|---|
| RetroArch | **Settings > Input > Port 1 Controls** (and Port 2 to 4), then **Main Menu > Configuration File > Save Current Configuration** |
| Dolphin | **Controllers**: set each port to Standard Controller, then **Configure** and pick the Device |
| PCSX2 | **Settings > Controllers**: pick a controller per port and use **Automatic Mapping** |
| DuckStation | **Settings > Controllers**: pick a controller per port and use **Automatic Mapping** |
| Flycast | **Settings > Controls**: assign each physical device to a port |
| melonDS | **Config > Input and hotkeys**: pick the joystick and bind buttons |
| PPSSPP | **Settings > Controls > Control mapping** |
| RPCS3 | **Pads**: pick a handler and a device for each player. On Windows it starts out on Xbox-style controllers for players 1 to 4 |
| shadPS4 | `input_config/default.ini` in shadPS4's folder, a text file of bindings. Xbox and PlayStation controllers work with no setup |
| Eden | **Emulation > Configure > Controls**: pick your controller under **Input Device** for each player and Eden fills in every button. It starts out with player 1 on the keyboard |
| Cemu | **Options > Input settings**: pick the emulated controller, the controller API and a device for each player. On Windows it starts out with the first Xbox-style controller as the Wii U GamePad |
| Azahar | **Emulation > Configure > Controls** |
| ares | **Settings > Input** |
| snes9x | **Input > Input Configuration** |
| mGBA | **Tools > Settings > Controllers** |
| gopher64 | The controller settings in gopher64's own window |

Switching from Manual to Steam Input later rewrites the device setting for each player on every
launch from Steam. Button bindings you set stay, with two exceptions: RetroArch is switched to its
`sdl2` controller driver, and Dolphin copies port 1's bindings into ports 2 to 4 when those are
empty.

## Upgrading from ViGEm

Earlier versions offered a third method, ViGEm, which gave non-Xbox controllers a virtual Xbox 360
pad through the ViGEmBus driver. It has been removed, and Steam Input now covers those controllers. If you chose it, the
app asks again at the next startup. The ViGEmBus driver stays installed; GillCube no longer uses it,
and you can uninstall it from **Settings > Apps** like any other program.

## When a controller does not work

- Check **Settings > Input Settings**: the status next to Controller Setup says whether the method
  can work right now (for example "Start the App From Steam to Use It").
- Start the app with `--controller-report` (on the command line, or in the Steam shortcut's Launch
  Options). About a minute later it writes `controller-report-<time>.md` under
  `%APPDATA%\Godot\app_userdata\GillCube\logs\`, showing which device each emulator will get
  for every player. Attach it to an [issue](https://github.com/HowDoDownhill/rombox/issues).
