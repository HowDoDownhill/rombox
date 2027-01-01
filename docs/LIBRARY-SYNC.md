# Library check at start

GillCube keeps a copy of the RomM library on disk and shows it at once when it starts. With the
library on screen, it asks the server what is new, changed or gone, and brings the copy in line.
When nothing changed this takes two small requests.

The code is in `scripts/backends/RomMLibrarySync.cs` (the check),
`scripts/main/handlers/MainSceneLibraryHandler.cs` (running it and showing the result),
`scripts/autoloads/CacheManager.cs` (the files) and `scripts/login/LoadingScreen.cs` (what to show
at start).

## The files

All three sit in GillCube's data folder, next to `config.cfg`.

| File | Holds |
| --- | --- |
| `systems.cache` | The consoles that have games. |
| `games.cache` | Every game, by console id. |
| `library.state` | What the two files above describe: the server address and user they were read from, the cutoff time, and the number of games saved for each console. |

Each file is written to a `.tmp` copy first and swapped in once the copy is complete, so a write
that is cut short leaves the old file in place. A file that can't be read counts as missing.

The collection groupings (ids below zero) are rebuilt from the server's collections at every start
and are left out of `games.cache`. An older file that still has them is cleaned when it is read.

### The cutoff

The cutoff is a server time. Everything the server changed up to the cutoff is already in the saved
library. It comes from the `Date` header of the server's answer, so the clock of the device plays no
part. Half a minute is taken off, because the server stamps changes to the second and a change can
be saved a moment after it is stamped. Games changed inside that half minute are read twice, which
costs little.

A server that sends no `Date` header gets this device's clock with five minutes taken off.

## What happens at start

`LoadingScreen` decides what to show:

1. `library.state` names another server or another user: the saved library is left unread and this
   server's library is read in full, with the loading bar.
2. `games.cache` or `systems.cache` is missing or can't be read: the library is read in full, with
   the loading bar.
3. Otherwise the saved library is shown, and the main screen starts the check in the background.

The check never holds up the first screen. It runs on a background thread, on its own copy of the
lists, and the main thread swaps the result in when it is done.

## The check

1. **Two questions.** `GET /api/roms/identifiers` lists the id of every game the server has.
   `GET /api/roms?updated_after=<cutoff>&limit=1&with_rom_id_index=true` lists the ids of the games
   changed since the cutoff (the `rom_id_index` in the answer covers every match, whatever the page
   size). Both are sent together. With nothing changed the check ends here.
2. **Deleted games.** A saved game whose id the server no longer lists is dropped.
3. **New and changed games.** Ids the server lists that are missing from the saved library, plus
   the changed ids, are read in full with `GET /api/roms?rom_ids=…`, 250 to a request. Each game
   goes into its console's list at the place the server would list it. A game whose details came
   back the same as the saved ones keeps its saved copy and counts as unchanged.
4. **Counts.** The number of games saved for each console is compared with the server's `rom_count`
   from `GET /api/platforms`. Sign-in already fetches that list to check the API key, and the check
   uses that copy, so it costs no extra request. When a count disagrees, a new copy of the list is
   fetched before anything is read again. A console that still disagrees is read from the top. A
   console the server no longer has, or has no games for, is dropped. A console that is new on the
   server appears with its games.
5. **Save.** When games or consoles changed, the files are written again in the background. When
   nothing changed, only `library.state` is written, with the new cutoff.

The cutoff moves forward when every changed game came back. When the server still lists a saved
game and didn't send its new details, the cutoff stays where it was and the next start asks again.

### When the whole library is read again

The check reads every console from the top, still in the background, in these cases:

- There is no `library.state`. This is the first start after updating from a version that had no
  check, and it happens once.
- The game counts in `library.state` differ from the games in `games.cache`, which means the files
  come from different moments.
- More than 3,000 games, and more than half the library, are new or changed. This is not done on
  two starts in a row: the second time, new and deleted games are still handled and the changed
  ones are left for a later check.
- More than half of the consoles (and more than two) have a different number of games than the
  server says.

### Files that moved since the last check

RomM gives a file a new id when it is moved, replaced or added, and it can leave the game's own
time of change as it was. The check at start then misses it, and asking for the old id is answered
with 404. So GillCube asks for the game's current files at the start of every download
(`GET /api/roms?rom_ids=<id>`, up to 8 seconds) and saves the new list when it differs. When the
server can't be asked, the saved list is used.

### What the player sees

A note in the message box for four seconds, such as "3 new games", "2 games removed from your
library" or "3 new games, 2 removed". Changed details alone update the list with no note. Nothing
is shown when nothing changed. The list stays on the console and game that were showing.

A new console gets its BIOS files at the next start.

### Games with no file on the server

RomM marks a game `missing_from_fs` when its file is gone from the server's disk and the game is
still listed. Such a game can't be downloaded, so it is hidden. It still shows when a copy is
already on this device. A hidden game is left out of the "new games" count.

### When something fails

Offline, server down, a timeout (30 seconds a request) or an answer that isn't JSON: the check
stops, logs one line and changes nothing. The saved library stays as it was and the next start
tries again. A server error (5xx) is tried a second time first.

Games that come or go on the server while a console is being read can be missed or kept by that
read. The next check's list of the server's games catches both.

### Older servers

`/api/roms/identifiers`, `updated_after`, `rom_ids` and `with_rom_id_index` are what RomM 5.5.2
offers. A server that answers one of the two questions with 404, 405 or 422, or leaves out the
index of changed games, is checked by its console counts alone: consoles whose count differs are
read again. This path has not been run against an older server.

## Compression

`HttpHandlers.CreateForApi()` makes the handler for requests that answer with JSON. It accepts gzip
and brotli and unpacks the answer. RomM's API client uses it, so Refresh All Games and every other
API call arrive at about a sixth of the size.

`HttpHandlers.Create()` stays as it was for file transfers: ROM downloads, emulator installs, the
app update, art and saves. Those bodies arrive as stored, `Content-Length` is the size of the file,
and download progress and the "expected N bytes" check go on working from it.

The API handler also counts its requests and the bytes on the network (`RomMAPI.ApiTransfer`), which
is where the numbers in the log come from.

## Log lines

```
[Library] Check for new games: nothing changed; 4629 games on 23 consoles; 2 request(s), 11.5 KB received, 0.6 KB sent, 0.03 s
[Library] Check for new games: 39 new, 26 removed, 0 updated; 4629 games on 23 consoles; 6 request(s), 782.6 KB received, 14.2 KB sent, 0.88 s
[Library] Reading the whole library again: nothing records when the saved library was read.
[Library] The saved library is from another server or user. Reading this one in full.
[Library] Read the whole library: 4629 games on 23 consoles; 63 request(s), 3482.6 KB received, 5.02 s. Saving it.
```

## Testing

`-- --library-sync-report` starts GillCube, waits for the check, compares the library on screen and
the saved files with the server (`/api/platforms` counts and `/api/roms/identifiers`), logs
`[LibraryReport]` lines ending in `result: PASS` or `result: FAIL`, and quits with exit code 0 or 1.
On this run sign-in skips the password check, so GillCube sends the server nothing but GET requests.
`--library-sync-report=<png>` also saves a picture of the screen two seconds after the check, while
the note is up.

```
Godot_v4.7.2-stable_mono_win64_console.exe --headless --path . -- --library-sync-report
```

Cases worth running, each by arranging the three files first:

| Case | Arrange | Expect |
| --- | --- | --- |
| Nothing changed | Run twice. | Second run: 2 requests, "nothing changed". |
| Stale copy | Remove some games and a console from `games.cache`, add made-up ones, and set `Counts` in `library.state` to match. | The check adds and removes them, and the file equals a freshly read one. |
| No state | Delete `library.state`. | Whole library read in the background. |
| Missing | Delete all three files. | Whole library read with the loading bar. |
| Corrupt | Cut `games.cache` short. | "can't be read and will be rebuilt", then a whole read. |
| Another server | Change `Host` in `library.state`. | "from another server or user", then a whole read. |
