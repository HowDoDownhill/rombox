# Design Notes

Non-obvious behavior, external-system quirks, and fixed bugs that the code cannot express through
naming alone. The codebase itself carries no comments (see `CLAUDE.md`); this file is where the
"why" lives. Add to it whenever you fix something whose cause would not be obvious from reading the
resulting code.

---

## Emulator integration

### Azahar / Citra-lineage: `<key>\default` companion booleans
Azahar stores each setting in `qt-config.ini` alongside a companion `"<key>\default"` boolean. On
read, if `"<key>\default"` is true the stored value is **ignored** in favour of the built-in default
(see `QtConfig::ReadSetting` in azahar's `config.cpp`). Writing only `"<key>"` is therefore silently
discarded whenever the companion is true. `QtConfigurationUpdater` writes the value *and* sets
`"<key>\default = false"`, which is exactly what Azahar does when a user changes a setting.

### INI updater must stay last
`IniConfigurationUpdater` is a deliberate catch-all for INI-shaped formats: `.ini` (PCSX2,
DuckStation, mGBA), `.cfg` (flycast's `emu.cfg`) and `.toml` (melonDS), which all use
`[Section]` + `key = value`. It must remain last in the updater list, or it claims formats that have
a dedicated updater — notably ares' `settings.bml`, which is indentation-based and would be
corrupted by INI-style writes. The extension exclusion list keeps this correct regardless of
ordering, but the ordering is still load-bearing and there are two lists that must agree.

### A cached firmware path must be re-validated, not just null-checked
`GameSystem.PrefferedFirmware` is an absolute path, and `GameSystem` is serialized into
`systems.cache` next to the executable. The scan that fills it in only ran when the field was
**empty**, so a stored path was kept forever even once it pointed nowhere.

That breaks in two ways. Move the app to another drive or folder and firmware silently resolves to
the old location. Worse, carry the cache to another platform: a Windows value like
`E:/Projects/romm-frontend/bios/nes/disksys.rom` is **not rooted on Linux** — `:` has no meaning
there — so `Path.GetFullPath` resolves it against the working directory and yields
`<app dir>/E:/Projects/romm-frontend/bios/nes/disksys.rom`. Measured under WSL. A literal `E:`
directory then appears beside the executable and accumulates a duplicate of the whole tree; one
release build had grown a 316 MB copy of `bios` that way.

`IsUsableFirmwarePath` requires the path to be non-empty, rooted **and** to exist, and both the
consumer (`ResolveFirmwarePath`) and the producer (the firmware scan on the loading screen) go
through it, so a stale value is re-derived instead of followed. This mirrors how
`ResolveRelocatablePath` already treats stored directory overrides: honour them only if they still
exist, otherwise fall back to the derived default.

### Executable resolution falls back to regex
Emulator executables resolve by literal `executable_name` first, then by a per-OS
`executable_regex`. The fallback exists for version-stamped release filenames (AppImages in
particular), which change name with every release, so a literal name would break on upgrade.
`UniversalInstaller` also uses the regex to remove previously installed versions, so only one
remains after a reinstall.

### Per-OS config targets
`config_file_relative_path`, and the section/key fields alongside it, are each either a plain string
(same on every OS) or an object keyed by OS name:

```json
"config_file_relative_path": { "windows": "snes9x.conf", "linux": "config/snes9x/snes9x.conf" }
```

Some emulators use different config files or key names per platform. Always resolve these through
the `Resolve*` helpers rather than reading the fields directly.

### Environment variables are sometimes the only lever
Some emulators hardcode a user config location with no portable mode and no CLI override —
`snes9x-gtk` resolves `XDG_CONFIG_HOME` or `$HOME/.config`. Per-OS `environment_variables` in the
meta are the only way to keep their config and saves inside the install directory. Values support
the `{emulator_dir}` placeholder.

### `{system}` launch fragments
One emulator can serve several platforms from a single meta (ares). Auto-detection by file extension
is ambiguous for shared formats like `.bin`/`.cue` (Genesis vs. disc systems), so `system_flags` maps
a system slug to the launch fragment substituted for `{system}` — e.g. `--system "Mega Drive"`.

### Cores ship with the install, because only the bundle is versioned
Cores are installed with RetroArch as one `RetroArch_cores.7z` from the same `{version}` the install
recipe resolved, not fetched per core at launch. This replaces an earlier on-demand scheme that pulled
each core individually from `buildbot.libretro.com/nightly/.../latest/`.

The reason is netplay parity. RetroArch refuses a netplay connection unless both peers run the same
RetroArch version *and* the same core version, and `latest/` is unpinnable — two users installing days
apart get different core builds with no way to ask for a specific one. Probed on the buildbot: there is
no per-core stable download and no dated per-core archive. `stable/<version>/<os>/x86_64/cores/`,
`.../latest/` and a bare `.../<core>_libretro.dll.zip` all 404. The only versioned artifact is the
whole-bundle `RetroArch_cores.7z`.

Extracting one core from the remote archive is not an option either: the bundle reports `Solid = +`
with `Blocks = 1`, so a single file cannot be decompressed without the entire archive. The cost is
therefore fixed at one 227 MB download per RetroArch install, against roughly 30 MB before, and
on-demand buys nothing once it has been paid. All 44 declared cores across 41 systems were verified
present in the stable bundle, so no system needs a fallback core.

`{version}` is substituted into `extra_downloads` URLs from the resolved `ReleaseOption.VersionLabel`,
which is the bare version for `web_scrape` recipes, so cores can never drift from the RetroArch build
they shipped with. `extract_folder_regex` on an extra download lifts the contents of the archive's
wrapper directory into the destination — the bundle nests everything under `RetroArch-Win64/cores/`,
so without it the cores land one level too deep.

`core_directory` plus a per-OS `core_file_name` are the single source of truth for a core's on-disk
path; `core_launch_arg` is a plain string using `{core_path}`, so the `.dll`/`.so` split lives in one
field rather than being duplicated into every system's launch fragment. `cores` is in
`preserve_on_reinstall` so an upgrade does not discard them.

`core_download_url` and the per-core path in `EnsureCoreInstalled` are deliberately left in place for
any future emulator that has a versioned per-core source. RetroArch no longer declares the field, so a
core missing from a RetroArch install is reported as needing a reinstall rather than silently pulling
an unpinned nightly.

### Installing while the emulator runs corrupts the install
`UninstallEmulator` refused to run while an emulator was open but `InstallEmulator` did not, so
reinstalling RetroArch while it was running deleted what it could and then failed on the locked DLLs
(`avcodec-58.dll` is in use), leaving the install partly cleared — in practice an empty `cores`
directory and a working executable. `InstallEmulator` now carries the same `IsEmulatorRunning` guard.

### Default emulator per system favours RetroArch for pre-gen-6 and cartridge systems
`GetMappedEmulator` returns index `[0]`, so ordering in `BuildDefaultEmulatorMap` is the default.
RetroArch is first for generations 1-5 and for most cartridge systems (`nes`, `snes`, `genesis`,
`sms`, `sega32`, `segacd`, `psx`, `gb`, `gbc`, `gba`, `nds`) because those are the systems RomM's
EmulatorJS browser player supports, so a save written by RetroArch is also playable in the web UI.
Gen-6-and-later disc systems keep their native emulator; 3DS is a cartridge system but has no usable
libretro core, so azahar stays.

`n64` is the exception to the cartridge rule and defaults to gopher64. Neither `mupen64plus_next`
nor `parallel_n64` supports RetroArch netplay (measured — see `docs/NETPLAY-DESIGN.md`), while
gopher64 has P2P netplay with TURN fallback built in. Browser-player save compatibility is not worth
giving up multiplayer on the console whose library is most worth playing together.

For the same reason `psx` keeps RetroArch but its default core is `mednafen_psx_hw`, not
`swanstation`: swanstation cannot netplay at all, and beetle is the only PS1 path that can. psx is
the one system where the netplay-capable choice and the browser-save-compatible choice coincide, so
it stays on RetroArch rather than moving to DuckStation, which has no netplay whatsoever.

`MergeMissingDefaultMappings` appends and never reorders, so this changes fresh installs only. That is
deliberate: reordering an existing user's map would switch their emulator, and since saves are not
converted their existing saves would appear to vanish.

### Core choice is per system, so it cannot be a `settings_field`
`settings_fields` are per-emulator, but RetroArch needs Mesen for NES *and* snes9x for SNES at the
same time. A single dropdown on the RetroArch entry would apply one core to every system.

`system_cores` maps a system slug to a list of core names, first entry being the default, and
`core_launch_arg` carries the per-OS template (`-L "cores/{core}_libretro.dll"` against `.so`). That
keeps the only per-OS difference — the shared-library extension — in one place instead of duplicating
a fragment per system, and it means `extra_downloads` can be generated from the union of declared
cores rather than hand-maintained alongside it.

The chosen core is stored in `[PreferredCores]` keyed by system slug alone, not by emulator. A value
left over from a different emulator simply is not in that emulator's list for the system, so
`ResolveSelectedCore` falls back to the default instead of producing a broken `-L` path. `{system}`
resolves through `system_cores` when the emulator declares them and falls back to `system_flags`
otherwise, which is what ares still uses.

### `{settings}` placeholder position matters
Settings-derived launch args are substituted at `{settings}` if the template contains it, and
appended otherwise. The placeholder exists for emulators that require the ROM path to be the **last**
argument (Azahar): those put `{settings}` before `{rom_path}` so appended settings cannot push the
ROM out of final position. When removing the placeholder, drop exactly one adjacent space — never
collapse other whitespace, since a ROM path may contain consecutive spaces.

### The device id must be persisted, or every sync registers a new device
`GetOrCreateDeviceAsync` is called by `SaveSyncManager` twice per game session — once before launch
and once after exit — and it unconditionally `POST`ed `/api/devices`, discarding the returned id.
Nothing was ever reused, so each sync created a row. Measured against a live server: **403 devices,
all named `romm-frontend`**, with `last_seen` spread across weeks.

`allow_existing` did not save it, most likely because the payload carried nothing RomM could match an
existing row on — no `hostname`, no `mac_address`. The id is now stored in `config.cfg` under
`[RomM] DeviceId` and revalidated with `GET /api/devices/{id}` before reuse, so a server-side
deletion re-registers rather than failing forever. `hostname` is also sent now, giving RomM a chance
to dedupe on its own.

This matters beyond tidiness: `device_id` is what save sync attributes uploads to, so hundreds of
one-shot devices make the server's own sync history meaningless, and any future presence built on the
device registry would be unusable.

#### The hostname has to come from the OS, because Linux had none
RomM 5.3.1's `get_device_by_fingerprint` matches on `mac_address`, then `ip_address` + `platform`,
then `hostname` + `platform`. The app sends only the hostname, so that is the only match it can get.
It was read from `COMPUTERNAME`, falling back to `HOSTNAME`. `COMPUTERNAME` exists only on Windows,
and `HOSTNAME` is a bash variable that is not exported, so a desktop-launched process on Linux sees
neither and the payload carried `hostname: null`. Every Linux run without a stored `DeviceId`
therefore registered a new device. Measured on 2026-10-06: 20 devices on the server, 11 of them Linux
rows with a null hostname created in 14 minutes on 2026-08-18, one per `tools/linux-test` deploy,
since the harness deliberately withholds `DeviceId`.

`System.Environment.MachineName` is `gethostname()` on Unix and the NetBIOS name on Windows. That is
the same value `COMPUTERNAME` held, so existing Windows devices still match.

The 422 from `CompleteSyncAsync` noted in the save-sync commit no longer reproduces. Against 5.3.1
the same payload, seven-digit fractional seconds included, passes validation, and play sessions are
being recorded with their sync session id.

### Saves sync through RomM 5.5 slots
RomM 5.5 pairs a device's saves with its own on `(rom_id, slot)`. A save uploaded without a `slot` is
archival: `/api/sync/negotiate` never pairs it, and RomM overwrites it in place with no history.
Before this change GillCube uploaded every save that way, so 52 of 53 saves on the test server had no
slot and no sync channel.

- **Slot name.** GillCube names a slot after the save as uploaded: the file name, or
  `<folder>.folder.zip`. One game can have several saves (an `.eep` and an `.mpk`), and each needs its
  own slot. When RomM already has a slot that writes the same file, under a name another app chose,
  GillCube uses that slot.
- **Version names.** Each upload to a slot is stored as `name [YYYY-MM-DD_HH-MM-SS-mmm].ext`
  (`utils/uploads.py`, `apply_datetime_tag`). GillCube strips the tag to get the local file name.
- **Content hash.** RomM's `content_hash` is the md5 of the file. For a zip it is the md5 of
  `name:md5` lines, one per file entry, sorted by name and joined by `\n`
  (`assets_handler.hash_zip_contents`). `SaveContentHash.OfFolder` computes the same value from the
  folder on disk. This was checked against all ten folder saves on the test server.
- **Before launch.** GillCube lists each save RomM knows of that this device has, with its hash, and
  sends `rom_ids`, `emulators` and `restore_unlisted: true`. GillCube never deletes saves itself, so a
  missing one was lost and comes back. It then acts on each operation: `download`, `upload`,
  `conflict` or `no_op`. Downloads pass `device_id` and `session_id` so RomM records which version
  this device holds; without that, the next upload from this device is refused as outdated.
- **Conflicts.** A save that changed on both sides keeps the newer copy. RomM keeps the other in the
  slot's history. A local copy that loses is first copied to `<saves>/backups/<RomM id>/`. When the
  reason says the client's version was kept as a branch, the server copy always wins, because RomM
  already holds this device's copy.
- **After exit.** The changed saves are negotiated, then uploaded. A `conflict`, or a 409 from the
  upload, is uploaded again with `overwrite=true`: the session that just ended is the progress to
  keep, and the other device's version stays in history.
- **Old saves.** A save with no slot is fetched directly when this device lacks it, then uploaded into
  its slot. Once the slot's hash equals the old save's hash, the old save is deleted through
  `/api/saves/delete`. Saves that differ, and saves with no emulator, are left alone.
- **Field names.** `SyncOperationSchema` read `server_save_id`, a field RomM never sends (it is
  `save_id`). Every `download` operation therefore had no id and was skipped, and a save changed on
  another device only came down when this device had no copy.

`--save-sync=<part of a name, or RomM id@system>` runs the before-launch sync headless, and
`--save-sync-after` adds the after-exit upload. Neither starts the game.

### A netplay session must not outlive the emulator
`NetplayManager` holds the session as autoload state, and `{netplay}` resolves from it on every
launch. If a session were left active after the emulator closed, the *next* ordinary launch would
silently carry `--host` or `--connect` and sit waiting for a peer that never arrives — a failure with
no visible cause.

`EndSession` is therefore called from the same `EmulatorManager._Process` branch that already detects
process exit and triggers save sync, not from the UI. Cancelling from the menu also ends it, but the
process-exit path is the one that must never be missed, because it covers the emulator being closed
by the hotkey, by its own quit, or by crashing.

### Hosting is gated on the game being launchable, not just supported
The host button asks `ResolveGameAction(game).Kind == LaunchGame` rather than testing the emulator
and download state itself. That reuses the single state machine the play button already derives from,
so the menu can never offer to host a game that the play button would refuse to start — and a game
that still needs downloading says so instead of failing at launch.

### The netplay view is a third start-menu view, and Back cancels rather than closes
`ShowNetplayView` follows `ShowBiosView`: the menu list hides and a sibling container shows. Two
things had to change beyond adding nodes. `HandleInput` picked its focus-cycling list with a boolean
`IsBiosViewOpen ? biosView : optionsList`, which would have cycled the hidden menu while the netplay
view was up; and Back closed the whole panel, which would have left a session armed with no visible
way to cancel it. Back now emits `NetplayCancelRequested`, which ends the session and returns to the
menu.

### `{netplay}` is a denylist, unlike `sync_include`
`netplay.unsupported_systems` names the systems that *cannot* netplay, so an unlisted system is
allowed to try. That is the opposite of `sync_include`, which is an allowlist, and the difference is
deliberate.

The failure modes are not symmetric. A save-sync allowlist that misses an extension silently stops a
real save from being uploaded, and nobody notices until the save is needed. A netplay denylist that
misses a bad core costs nothing: RetroArch refuses the connection outright with
`Core does not support netplay`, which is loud, immediate and harmless. Guessing wrong is safe in one
direction and destructive in the other, so the schemas point opposite ways on purpose.

Only 13 of RetroArch's 41 systems were measured. The unmeasured ones are allowed to attempt netplay
because the worst case is a clear refusal.

`{netplay}` sits before `{rom_path}` in the launch template for the same reason `{settings}` does —
some emulators require the ROM path last — and is removed with the same single-adjacent-space rule
when no session is active.

### Join codes encode an address, not a session
A join code is the host's IPv4 address and port packed into 6 bytes and rendered as 10 characters of
Crockford base32. The alphabet omits `I`, `L`, `O` and `U`, and parsing folds `I`/`L` to `1` and `O`
to `0`, because these are typed on a gamepad's on-screen keyboard where those glyphs are easy to
confuse. Hyphens and whitespace are ignored so a code can be written in groups.

The code carries no session identity, so it cannot survive the host changing address. That is
acceptable while codes are LAN-scoped; a relay-backed session id (RetroArch's `--mitm-session`) is
the eventual replacement and is deliberately a different field rather than an overload of this one.
`BuildJoinCode` returns null for anything that is not IPv4, rather than inventing an encoding that
would then need supporting.

### The host has no Ready button, so its readiness is its preparedness
`AllMembersReady` asks every member — including the host — for `IsReady`, but the host's action
button is Start, not Ready, so nothing ever set the host's `isLocallyReady`. The host therefore
reported itself unready forever, `AllMembersReady` could never be true, and Start stayed disabled
reading `Waiting For Players` no matter how many clients readied up.

Readiness is now reported as `isPrepared && (isLocallyReady || IsHosting)`. Pressing Start *is* the
host's readiness declaration, so deriving it from preparedness rather than adding a Ready toggle
keeps one button on the host and avoids a state where the host is ready but has not started.

### A rom cannot be selected until the system transition has finished
`TransitionToSystem` is `async void`: it awaits a 0.2 s fade-out *before* calling
`DoSelectSystemByIndex`, which is what actually rebuilds `currentlyShownGames`. Switching system and
then immediately calling `SelectGameById` therefore searched the **previous** system's list and
silently found nothing, while the carousel header — updated synchronously by
`SetSelectionSilently` — had already moved. A client following the host's pick showed the new
system's name above the old system's games.

`SelectGameOnceSystemSettles` records the wanted rom id instead, and `OnSystemSelected` consumes it
through `ResolveInitialGameIndex` in place of its usual `OnGameSelected(0)`. The selection happens
once, on the list that actually contains the game, rather than being retried against a list that is
not there yet.

### The host's browsing is broadcast separately from its pick, and is debounced
Clients mirror the host's carousel so everyone is looking at the same game before it is committed.
That is a different message from `ReceiveGameSelection`: browsing moves the client's carousel and
nothing else, while a committed selection also resets readiness, publishes the host's emulator and
version, and drives the download prompt.

Broadcasting on every highlight was rejected once already because it puts a network message behind
every frame of scrolling. `PushHostBrowsingGame` therefore coalesces: it records the newest rom id
and schedules one broadcast `BrowsingBroadcastSettleSeconds` later, so a scroll through fifty games
sends one packet rather than fifty. `BroadcastBrowsingGame` also returns early when the host is
alone in the lobby.

The client's handler ignores the message when it is itself hosting, which is what stops
`OnGameSelected` → broadcast → `OnGameSelected` from looping back.

### The port mapping belongs to the lobby, not to the emulator session
`EmulatorManager`'s exit branch released the UPnP mappings along with ending the netplay session. That
is right when the lobby is closing too, and wrong while the lobby is still open: the *second* game in a
lobby then had no port forwarding at all, so an internet peer could reach the lobby but not the
emulator. Measured over a phone tether — the second session connected to the right address and simply
was not forwarded, which presents as "netplay launched but the players are not connected".

`ReleasePorts` on emulator exit is now conditional on the lobby being gone. The lobby's own paths —
leaving, cancelling, tree exit — still release, which is where that responsibility belonged.

### The advertised host address must come from the routing table, not the first private address
`ResolveLocalHostAddress` walked `IP.GetLocalAddresses()` and returned the first RFC1918 address it
found. On a machine with WSL or Hyper-V installed that is a **virtual adapter**: it advertised
`172.31.16.1`, an address no peer can reach. It also poisons the LAN join code, which encodes the same
value.

It now asks the OS which local address would be used to reach the internet, by connecting a UDP socket
to a public address and reading the local endpoint back. UDP connect sends no packets — it only
resolves the route — so this costs nothing and cannot fail on a firewall. The old scan remains as a
fallback for a machine with no route out.

Clients were insulated from this by the earlier "connect to the address you reached the lobby on" rule,
which is the second time that rule has covered for a bad advertised address.

### Readiness is cleared when a session ends
Nothing reset the ready flags when an emulator exited, so a lobby returning from a game showed everyone
still Ready. The host could then start the next game before anyone had confirmed they wanted it or
finished downloading it. Ending a session now clears readiness on the host and locally on each client.

### The readiness signature suppresses the message, never the panel refresh
Reporting readiness is idempotent so that recomputing on `MembersChanged` cannot loop, and the first
version of that returned early on an unchanged signature — skipping `RefreshLobbyPanel` along with the
RPC. The guard exists to stop redundant *network messages*; a local repaint is free and there is never
a reason to skip it. The refresh now always runs and only the RPC is gated.

Preparedness transitions are logged when the signature changes, which is naturally low-volume — one
line per real state change — and is what confirms whether a stuck panel is a missed refresh or a
preparedness ladder returning the wrong answer.

This guard was initially blamed for a lobby that did not notice a *download* finishing. It was not the
cause — see below.

### A finished download is not a finished ROM; preparedness must wait for extraction
`DownloadManager.HandleDownloadFinished` invokes the completion callback, which starts extraction on a
background thread, and then emits `DownloadCompleted` synchronously — so the signal always arrives
*before* the ROM exists at `roms/<slug>/<file>`. Preparedness is derived from `CheckIfGameIsDownloaded`,
which tests exactly that path, so recomputing on `DownloadCompleted` reads the file as still missing.

The lobby therefore settled on `Needs game` the moment a download completed, and nothing recomputed
again once extraction landed. This is why the symptom survived making `RefreshLobbyPanel` unconditional:
the repaint was running, it was just painting a correct answer to a question asked too early.

The same ordering silently skipped the ROM hash check. `VerifyLocalRomAgainstHost` returns early when
the file does not exist, so a freshly downloaded ROM was never hashed against the host's and
`isLocalRomMatchingHost` kept its optimistic default — the match check failed open rather than running.

`HandleExtractionFinished` now notifies netplay via `OnLocalRomLibraryChanged`, which is the first
moment the file is real. The `DownloadCompleted` subscription is kept because a *failed* download never
reaches extraction and still has to repaint.

Emulator installs do not have this problem: `InstallEmulator` awaits the installer to completion before
emitting, so that signal already fires when the state it describes is true.

Confirmed on the two-machine rig. A client joining with `--netplay-auto-download` logs the whole ladder,
and the middle line is the bug itself:

```
[Netplay] preparedness now "Downloading..."
Download complete. Starting extraction for: ...
[Netplay] preparedness now "Needs game"
Successfully extracted ... to roms/nes
[Netplay] preparedness now "Ready"
```

`Needs game` after `Download complete` is the recompute reading a file that is not there yet. Before the
fix that was the terminal state.

**Update — the ordering that caused this no longer holds for ROMs.** A ROM download is now started with
`callerClosesEntry: true`, so `DownloadCompleted` is emitted by `HandleExtractionFinished` rather than by
`HandleDownloadFinished`: on the success path the signal now arrives *after* the file exists (see "A
download entry lives as long as the operation"). The `OnLocalRomLibraryChanged` notification stays — it
is the narrower, more honest trigger, and nothing should start depending again on `DownloadCompleted`
firing early. A failed download still emits immediately, which is exactly the case the `DownloadCompleted`
subscription was kept for.

### The published ROM hash is absent from any cache written before the hashing work
`RequiredRomHash` comes only from `game.Files[0].Md5Hash`, which is populated from the API's `md5_hash`.
That field was added to `RomFile` alongside netplay, so a `games.cache` written before then contains no
hash at all — not even a null. `VerifyLocalRomAgainstHost` returns early on an empty expected hash, so
on a stale cache the whole ROM-matching feature is inert and every client silently passes.

It fails open rather than blocking play, which is why it is easy to miss. A cache rebuild is what turns
it back on; there is no error to notice in the meantime.

### The host publishes a hash it computed, not one the server reported
Depending on the server's `md5_hash` made the check hostage to cache freshness, and it was the wrong
question anyway. Netplay needs both sides running *identical bytes*; "matches the host" is the real
requirement and "matches the server's canonical dump" only approximates it. The host therefore hashes
its own file and publishes that.

Hashing is too slow to do inline — `CommitHostGameSelection` would block on a multi-GB image — so the
selection goes out immediately and the hash follows on `ReceiveRomHash`. Clients treat an empty
`RequiredRomHash` as *not yet verified*: `OnRequiredRomHashChanged` resets verification and re-runs it,
which drops a client back out of Ready until it has actually compared. That closes the window where
everyone looks ready before anyone has checked.

While the host hashes it sets `isVerifyingLocalRom`, so it reports `Checking game file` through the
existing `LobbyMember.Status` and `LocalPlayerHasGame` returns false — a hashing host cannot press
Start. No new status field was needed; the host simply never used to participate in the one that
already existed.

`romhashes.cache` sits beside `games.cache` and is keyed by path with a size and mtime stamp. The stamp
is what makes a re-download or a swapped dump invalidate cleanly rather than trusting a stale entry.
All three callers — the download-time warm, the host publish and the client verify — funnel through
`ResolveRomHashAsync`, which collapses concurrent requests for the same path so a file is never hashed
twice at once.

Verified on the two machines: identical ROMs produce `Checking game file` then `Ready`, and a client
whose ROM has four bytes appended reports the real computed hash against the host's and settles on
`Game file does not match`, refusing to ready up.

### A client must not have its game list filtered out from under the host's choice
`showOnlyInstalledGames` hides anything not downloaded, which is right when browsing your own library
and wrong in a lobby: the host picks from *their* library, and the whole point of a client's lobby is
to see that game and download it. With the filter on, the host's pick was simply absent from
`currentlyShownGames`, so `SelectGameById` found nothing and the client's carousel sat still while the
host browsed.

The filter is therefore suppressed while following a lobby — a non-hosting member of a lobby — and left
alone for the host, who is choosing from what they have. It composes with
`FilterSystemsForNetplayHost`, which narrows *systems* for both roles.

### Closing a lobby has to restore the browse source, not just hide the panel
`LeaveLobby` re-ran `GetCache` so the carousel returned to the full system list, but `OnLobbyClosed` —
the path taken when the *host* quits or the connection drops — only hid the panel. A client left after
the host quit therefore stayed narrowed to netplay-capable systems and could not see any other
platform until something else forced a rebuild.

`OnLobbyClosed` now performs the same teardown as leaving deliberately: refresh the browse source,
return focus to the game list, release ports, and clear the cached lobby address, readiness signature
and browsing flag. The two paths differ in *why* the lobby ended, not in what has to be undone.

### Readiness never starts a session; only the host pressing Start does
Readiness says "I am able to play this", not "go". The host decides when a session begins, and nothing
else may decide for it — otherwise a player finishing a download is enough to drag everyone into a
game.

That was never true of the product, but it *was* true of the test flags: `--netplay-auto-ready`
originally readied clients **and** started the game on the host, so selecting a game appeared to launch
it instantly. The two behaviours are now separate arguments — `--netplay-auto-ready` readies up and
stops there, `--netplay-auto-start` is the host-only flag that presses Start. Only the second one can
begin a session, and neither exists unless explicitly passed.

Auto-start is also one-shot per selection, reset when the selection changes. Without that, clearing
readiness at the end of a session immediately re-readies everyone and relaunches the same game forever.

### `lobbyCopyCodeButton` was never bound, so the button did nothing at all
The node existed in `main_scene.tscn` and the `[Export]` existed in `MainScene`, but the field was
absent from `node_paths` and had no assignment line — exactly the failure mode this document and
`CLAUDE.md` warn about. The field was null, so the button was invisible to focus navigation *and* its
`Pressed` signal was never connected: it had never copied anything.

Verifying by eye is what let it through. The check that catches it is mechanical — parse the scene for
declared `node_paths`, assignment lines and real node paths, parse the C# for `[Export]` fields, and
diff all four sets. Doing that surfaced a second one immediately: `lobbySelectGameButton` has a C#
export and **no node in the scene at all**, so the Select/Change Game button has never existed and
browsing is reachable only via Back.

### A netplay client must not upload its save, because the progress is the host's
Lockstep netplay has exactly one game state and it is the host's file — RetroArch syncs it to each
client on connect. So whatever a client's emulator writes when it exits is the *host's* progress
sitting in the client's save directory under the client's name.

`SyncAfterExit` ran on every emulator exit with no netplay distinction, which meant joining a session
overwrote the joiner's own cloud save for that game with the host's progress. Silently, and for a game
they may have had their own long-running save of. The upload is now skipped when
`NetplayManager.Role` is `Join`. The role is still set at that point — `EndSession` is called further
down the same branch — which is the only reason this can be decided there at all.

Only the upload is suppressed. `SyncBeforeLaunch` still runs for a client, because it costs nothing
and keeps the pre-session state coherent.

The client's *local* file turns out to be safe without any help from us. Measured with both machines
holding the same Emerald save and the host saving in-game mid-session: the host's `.srm` changed and
uploaded, while the client's was **not written at all** — same hash, same mtime as before the session
— even though lockstep means the client's in-memory SRAM was identical to the host's at the moment of
saving. RetroArch does not persist SRAM while it is a netplay client. The `.netplay` directory it
creates under the save directory stayed empty too.

So no backup-and-restore is needed, and the upload gate is defence in depth rather than the only thing
standing between a joined session and someone's overwritten save. That distinction matters for phase
4: this is a RetroArch behaviour, not a guarantee, and Flycast, PPSSPP and gopher64 have not been
measured. The gate protects the cloud save whatever they do locally.

### Readiness depends on who else is in the lobby, so it has to be recomputed when they change
Once the version target became "the newest anyone has" rather than the host's, readiness stopped
being a purely local property: a peer joining with a newer build can invalidate everyone else's. The
first cut recomputed only on download, install and game-selection events, so a host that readied
while alone stayed ready when a newer client arrived, and started the game it was no longer eligible
for.

Recomputing on `MembersChanged` fixes that but closes a loop — reporting readiness broadcasts the
roster, which raises `MembersChanged`, which reports readiness. Reporting is therefore idempotent: the
computed values are hashed into a signature and an unchanged signature sends nothing. The loop
terminates on the first repeat.

Handler order on that signal matters too, and it is subtle. `AutoStartHostedGameIfRequested` was
subscribed before `ReportPreparednessIfInLobby`, so it saw the *stale* roster — the host still marked
ready from before the client joined — and started the game before the recompute could clear the flag.
Preparedness is now reported first. Auto-start also asks `LocalPlayerHasGame` directly rather than
trusting the roster, because a host should never start a session it is not itself eligible for,
whatever order the signals arrive in.

A peer's own installed version has to seed the target as well, not just the versions in the roster.
A client learns its own version through the roster only *after* it reports, so a client on the newest
build would compare itself against the host's older one, decide it needed to change, and never report
at all — a deadlock where nobody is ready because nobody has spoken.

### The host waits until the emulator is actually listening, rather than guessing
Clients used to sleep `HostStartupGraceSeconds` — five seconds — after the start message and then
connect blind. `--connect` against a host that is not yet listening fails outright with no retry, so
a core that took longer than the guess lost the session, and every session paid the five seconds
whether it needed them or not.

The host now polls `GetActiveTcpListeners` for its netplay port and only sends `ReleaseMembersToStart`
once something is listening; clients connect immediately on receipt. RetroArch binds that port when
netplay initialises, which is after the core and content have loaded — exactly the delay the guess
was covering.

Reading the OS listener table is deliberate over connecting to the port to test it. A probe
connection would arrive at RetroArch as a peer that immediately disappears, which is at best noise in
the very handshake this is trying to protect. Binding the port to see if it is taken is not reliable
either: address-reuse semantics differ across platforms, so a successful bind does not prove nobody
is listening. The listener table is passive and means exactly what it says.

There is still a timeout, and it releases the other players anyway when it expires — a session that
might work beats one that certainly will not.

#### The session port must be re-resolved per launch, not read from the previous session
`EndSession` sets `Port` to zero when an emulator exits, and `BeginHosting` is what applies the
fallback. `StartHostedGame` read `Port` *before* calling `BeginHosting`, so the first game in a lobby
worked — the lobby's own `BeginHosting` had already set it — and **every game after it launched with
port 0**.

The damage was almost invisible, which is why it survived: the client's `BeginJoining` applies the
same fallback independently, so it still connected to the right port. What broke was the host's
listening check, which waited for something to listen on port 0 and burned the entire 60-second
timeout before releasing the other players. Measured as `nothing started listening on 0` followed by a
client that launched a minute-plus late, into a session the host had by then finished with.

The port is now resolved through `ResolveDefaultPort` on every launch, matching how the lobby resolved
the port it asked UPnP to map, and the listening poll refuses a non-positive port outright rather than
waiting out the timeout on a value that can never match.

Worth noting how this escaped: every automated test launched exactly **one** game per lobby. The bug
only exists from the second launch onward, so a scripted run could never see it.

### ROM parity is checked against the file on disk, not against the metadata
Comparing the host's ROM metadata with the client's would prove nothing: both resolve the same
`rom_id` against the same RomM server, so the hashes are equal by construction. The failure this
guards against is a **local file** that does not match what RomM says it should be — a partial
download, a hand-replaced file, a different regional dump — which RetroArch reports as a cryptic
connection failure.

The host publishes RomM's `md5_hash` with the game selection, and each peer hashes its own file and
compares. MD5 rather than the CRC32 RetroArch itself logs, because .NET has MD5 built in and CRC32
would need a package for no benefit — the check is "is this the file RomM describes", and any hash
answers that.

Hashing runs off the main thread and is cached per file path, so it happens once per selection rather
than once per panel refresh. A mismatch blocks readiness and turns the action button into
`Redownload <game>`, so the fix is one press. A hash that cannot be computed counts as a match: the
frontend's own failure to read a file must not be what stops a session starting.

### A client connects to the address it reached the lobby on, not the one the host advertises
`StartHostedGame` publishes the host's UPnP external address when there is one, which is right for a
peer coming in over the internet and wrong for everyone else. Measured on two machines on one LAN:
the host launched `--host --port 55435` while the client launched `--connect 50.34.50.204` — its own
router's public address. That only works if the router supports NAT hairpinning, and consumer
routers commonly do not, so a purely local session would fail with a connect error that names a
public address and gives no hint that the LAN address was available.

The host cannot tell which of its addresses a given peer can reach, but the peer already knows: it
is talking to the lobby right now, over an address that demonstrably arrives. `MainSceneNetplayHandler`
remembers that address from `JoinLobby` and prefers it, falling back to the advertised one only if
it has none. This needs no subnet comparison and stays correct for internet peers, whose lobby
address *is* the external one.

### Internet play needs the lobby port forwarded too, not just the netplay port
Hosting mapped `hostPort` — the emulator's netplay port — and nothing else, so the log read
`Mapped ports 55435 via UPnP` and the join code advertised the public address as reachable. But a
joiner connects the **lobby** first, and `NetplayLobby` listens on its own ENet port (55440), which
was never forwarded. Over the internet the client's connection was dropped at the host's NAT, so the
lobby opened with an empty roster and sat there until ENet gave up — the failure looked like an
empty lobby rather than a blocked port. On a LAN nothing forwards anything, which is why this only
appeared once a code was used across the internet.

Both ports are mapped now, and *both* must succeed before the code advertises the public address:
`MapPorts` returns true if **any** port mapped, so checking its return value alone would still call
a host reachable when only the emulator's port got through. `IsPortMapped` is asked about each one.
When either fails the code carries the LAN address and the note names both ports to forward by hand.

A client cannot tell "connected, nobody here yet" from "never connected" either, since both are an
empty roster, so a non-hosting lobby with no members reports `Connecting to the host...` rather than
the waiting-for-a-game text.

### Closing the emulator is three different things on Linux
`CloseEmulator` was written for Windows and silently did nothing on Linux. Measured: the host quit,
the client logged that it had been told to close, and RetroArch stayed on screen.

Three separate faults:

- `Process.CloseMainWindow` only works on Windows. On Unix .NET has no window handle to send to, so
  it returns false and nothing happens.
- `Process.Kill()` without `entireProcessTree` kills only the tracked process. RetroArch on Linux is
  an AppImage, so the tracked pid is the AppImage runtime and the emulator is its child — killing the
  parent leaves the emulator running.
- `WaitForExit(5000)` ran on the main thread, so the whole frontend froze for five seconds while
  waiting for a process that was never asked to exit.

The request is now per-platform — `CloseMainWindow` on Windows, `SIGTERM` elsewhere — and the wait
happens off the main thread. `SIGTERM` rather than `Kill` first matters: `Process.Kill` sends
`SIGKILL` on Unix, which would stop RetroArch before it flushes SRAM, and save sync reads those files
off disk once the process exits.

#### An AppImage's launcher outlives the emulator, so exit is detected by scanning `/proc`
The same double-fork breaks *detecting* the exit, not just causing it, and that is the more damaging
half. Measured: the emulator was quit, and one minute later

```
27935      1  romm-frontend.x
28366  27935  AppRun            <- still alive, emulator long gone
```

`activeEmulatorProcess` is the launcher, so `HasExited` stayed false indefinitely. Everything hanging
off that check silently never ran: **save sync never fired on exit**, `EndSession` never cleared the
netplay role — so the next ordinary launch would have carried `--host` or `--connect` — the port
mapping was never released, and `IsEmulatorRunning` stayed true, which refuses every later launch
with "an emulator is already starting or running". None of it produced an error; the frontend simply
believed a game was still running forever.

On Windows `HasExited` is the whole answer and is still used unchanged. On Linux the emulator is
identified by scanning `/proc` for a process whose `comm` is the executable's file name — truncated
to the 15 characters the kernel keeps — *and* whose `cmdline` contains the executable path.

A process counts as the emulator when its `cmdline` contains the executable path **and** either its
`comm` is that expected name, or its `comm` is not a known launcher. Both tests are kept because
their failure modes are wildly asymmetric, and only the union is safe in both directions:

- **Name match alone** breaks badly when an AppImage's `AppRun` execs a binary under a different
  name — plausible for PCSX2 or Dolphin, whose real process may not be named after the AppImage. No
  process would match, the session would be declared over about fifteen seconds in, and save sync
  would fire *while the game was still being played*.
- **Excluding launchers alone** breaks gently: an unrecognised launcher keeps the frontend thinking a
  game is running until that launcher exits. That is the old bug's behaviour, no worse.

So a severe failure now needs both rules to be wrong at once. The launcher list has to include the
FUSE mount daemons some AppImages leave behind — `dwarfs` processes carrying the AppImage path in
their own `cmdline`, observed still running ten hours after their emulator closed — or those alone
would keep the session alive forever.

Verified against RetroArch, whose `comm` is `RetroArch-Linux`, exactly the first 15 characters of
`RetroArch-Linux-x86_64.AppImage`, with `AppRun` as its launcher. The other AppImage emulators are
covered by the launcher-exclusion half and are untested.

The scan is throttled to `EmulatorLivenessCheckSeconds` rather than run every frame, and suppressed
for `EmulatorLivenessGraceSeconds` after launch: an AppImage has to mount itself before the emulator
exists, and a check that ran in that window would see no match and declare the session over
immediately. Detecting the exit a second late costs nothing.

The lingering launcher is killed once the exit is detected, or it accumulates one orphan per game.

#### Signalling the process tree does not reach an AppImage's emulator
Killing by process handle cannot work for these emulators, and measuring the tree shows why:

```
14145  ppid=13842  AppRun                    <- what the frontend tracks
14149  ppid=1      RetroArch-Linux-x86_64    <- re-parented to init
```

`AppRun` double-forks the real emulator, so it is orphaned to init and is **not a descendant** of
anything the frontend holds. `pkill -P`, `Kill(entireProcessTree: true)` and every other tree walk
find no children to signal. Worse, `AppRun` ignores `SIGTERM` outright — sending it one changes
nothing — while the same signal to the real process shuts it down cleanly.

Shutdown is therefore addressed by **executable path** (`pkill -f` on `StartInfo.FileName`), which
matches the orphan as well as the wrapper, with the tracked pid signalled too so non-AppImage
emulators still take the ordinary path. The force stage repeats it with `-KILL` before falling back
to `Kill(true)`, because a lingering `AppRun` keeps `IsEmulatorRunning` true and would leave the
frontend believing a game is still running.

### Selecting a game by id has to scroll the carousel, not just mark the card
`OnGameSelected` sets `currentlySelectedGame`, fills the details panel and flips each card's
`Selected` flag — but the carousel's own position lives in `VerticalCarousel.SelectedIndex`, and
nothing in that path touches it. Calling `SelectGameById` therefore lit the right card up while the
list stayed exactly where it was, so a client following the host's pick highlighted a game that was
somewhere off screen.

Every other caller that moves the selection programmatically already sets `SelectedIndex` and calls
`UpdateLayout` alongside `OnGameSelected`; `SelectGameById` was the one that did not.
`ScrollGameListTo` is that pair, and `OnSystemSelected` uses it too so the first card of a new
system is actually scrolled to rather than assumed to be in view.

### The lobby panel needs explicit d-pad navigation, and must not steal focus on refresh
Two separate faults made the lobby unnavigable on a controller.

Godot drops focus from a control the moment it is disabled, and `RefreshLobbyPanel` reassigns
`Disabled` on the action and select-game buttons every time it runs. It runs on every roster
broadcast, which arrives repeatedly, so the focused button was routinely disabled out from under the
user and the panel then re-focused its *first* enabled button. Focus snapped back to the top faster
than it could be moved. The refresh now remembers what was focused and restores it when it is still
usable, falling back to the first button only when it is not.

Focus navigation between the buttons could not be left to Godot either. `MainScene` sits in front of
the GUI for directional input, so `HandleLobbyNavigation` cycles the enabled, visible lobby buttons
directly, in the same place `Select` and `Back` are already routed for the lobby. It is a wrap-around
cycle over a filtered list rather than a geometric neighbour search, which means a disabled button is
skipped instead of becoming a dead end.

The cycle order is read from the panel's own child order, not from a list in code. It was a hardcoded
array first, and it silently disagreed with the scene: the panel laid the buttons out as
Action → Leave → Copy Code while the array said Action → Copy Code → Leave, so pressing down from the
action button jumped to the bottom entry and then back up to the middle one. It reads as the d-pad
running backwards. Walking `lobbyPanel` for `Button` descendants in tree order cannot drift from the
layout, and it picks up buttons nested inside their `MarginContainer` wrappers without needing to know
they are there.

The consequence is that `LobbyPanel` is a `VBoxContainer`, so the order of the `MarginContainer` blocks
in `main_scene.tscn` is the only thing that sets *both* the visual order and the d-pad order — there is
no second place to keep them in sync, and no code change can reorder them. They now read
Action → Copy Code → Leave so that leaving the lobby is last rather than sitting between the two
buttons you actually use.

`lobbySelectGameButton` used to be a fourth entry here. It had a C# `[Export]` but no node and no
binding in the scene, so it was permanently null: invisible to this walk and its `Pressed` handler never
connected. Browsing for a game is reached from Back and from the internal call sites instead, so the
export was removed rather than given a node.

### Flycast's GGPO port is fixed at 19713; `network:LocalPort` does not move it
`network:LocalPort` looks like the GGPO port and is not — it belongs to the Naomi/BBA networking
path. Launching the host with `-config network:LocalPort=55435` produced a Flycast bound to UDP
**19713** regardless, which is GGPO's own default and the only port it listens on. There is no
`GGPOPort` key anywhere in the binary; the client side is configurable only in that
`network:server` accepts `address:port` ("Your peer IP address and optional port").

`host_args` therefore sets no port at all and `default_port` is 19713, which is the real number
rather than a wish. The client is pointed at `{peer_address}:{peer_port}`, and both resolve to
19713 through the emulator's declared port.

This is why `BuildLaunchFragment` now prefers the emulator's declared `default_port` over the
session port. The session port is chosen when the *lobby* opens, before anyone has picked a game,
so it cannot know which emulator will run — it was always the generic 55435 fallback. RetroArch
declares 55435 too, so nothing changes for it, but the field is no longer decorative.

**The frontend still forwards the session port, not the emulator's.** `TryMapPortsAsync(hostPort,
lobbyPort)` runs at lobby-open with the same pre-emulator information, so a Flycast session over
the internet would have 55435 forwarded and 19713 closed. LAN is unaffected. Fixing this means
mapping the port once the host commits a game, which is the same UPnP-lifetime area that already
caused the second-launch bugs, so it is deliberately left for its own change.

### Flycast GGPO is symmetric: both peers need the other's address
`ActAsServer` and `LocalPort` belong to the **Naomi** networking tab — their tooltips are "Create a
local server for Naomi network games" and "The local UDP port to use". The GGPO tab has no server
concept at all: it has `Play as Player 1` ("Deselect to play as player 2") and a single `Peer` field
("Your peer IP address and optional port"). The "leave blank to find a server automatically" tooltip
that suggests a listening mode belongs to Naomi's `Server`, not to GGPO's `Peer`.

So there is no host that merely listens. Both sides dial each other and the only asymmetry is who is
player 1. With only the client given an address, both peers sat at `Starting Network` forever.

The host therefore has to learn the client's address. `NetplayLobby` records each member's
`RemoteAddress` from the ENet connection when its identity arrives, and `StartHostedGame` passes the
first remote member's address into `BeginHosting`, so `{peer_address}` resolves on both sides. This is
also why the lobby is limited to two players for Flycast — `max_players` is 2 and GGPO is a pair.

Once that landed the peers genuinely connect, which is what turned an indefinite `Starting Network`
hang into a fast, explicit failure.

### `Peer verification failed` is Flycast rejecting a mismatched peer, not a network problem
After the peers connect, GGPO exchanges a verification step, and any mismatch stops both sides with
`GGPOException in ggpo_idle: Verification mismatch` on the side that detects it and
`Peer reported verification failure` on the other. It is not a connectivity failure — reaching this
error is proof the transport works.

Two causes were ruled out by measurement: BIOS (both load real BIOS under the frontend; only a
hand-rolled launch without `XDG_DATA_HOME` fell back to `reios`) and the render settings the frontend
appends per machine, which were made identical and changed nothing.

**The emulator builds are not verified to match.** `GetInstalledVersion` reads
`installed_version.txt` from the emulator directory, and neither machine has one for Flycast, so it
returns null on both. The lobby's version convergence compares null to null, reports agreement, and
lets the session start. The Windows build reports `v2.6` dated January 2026 while the Linux AppImage
was installed in July 2026 — almost certainly different releases, which is exactly what GGPO's
verification exists to reject.

A missing version file is therefore not a cosmetic gap: for any emulator installed outside the
frontend, or before version tracking existed, the convergence check silently passes and the mismatch
surfaces as an unexplained emulator-side error instead.

### A netplay session has to plug in the second controller itself
Flycast's default maple layout is `device1 = 0` (a controller in port A) and `device2 = 10`, where
10 is *None*. The emulated Dreamcast therefore has exactly one controller plugged in, so a netplay
session connects, synchronises and plays — while the second player simply does not exist as far as
the game is concerned.

`input:device2=0` puts a controller in port B for netplay launches only. It is deliberately not set
outside netplay, where a phantom second pad can change how a single-player game behaves.

The expansion slots are left alone. Port A carries VMUs (`device1.1 = 1`), port B keeps the existing
`10`. Adding a VMU to port B would change the emulated machine on one side only unless it were set on
both, and that is exactly the kind of divergence GGPO rejects.

### Digital inputs always cross GGPO; the analog stick only if you ask
`network:GGPOAnalogAxes` is a three-way enum — 0 `Disabled`, 1 `Horizontal`, 2 `Full` — and it
defaults to 0. Buttons and the d-pad travel regardless, so a session with it unset looks *almost*
right: two players, both responsive, and a completely dead thumbstick.

Netplay launches now force `2` on both sides. It has to be identical on both, because Flycast treats
a difference as a hard error rather than degrading — `GGPO analog settings are different from peer`.
Passing it from the launch arguments is what guarantees that, since each machine's own `emu.cfg` is
free to disagree.

### Netplay peers must share the emulated console's state, not just the ROM
`Peer verification failed` was traced to `dc_nvmem.bin` and the game's VMU save differing between the
two machines. `dc_boot.bin` and `dc_flash.bin` matched; the NVRAM did not, because it is per-machine
state that drifts as each install is used. Copying the host's NVRAM and VMU to the client was what
finally let a session start.

**The frontend does not enforce this yet.** It already refuses to start when the *ROM* differs, and
the same reasoning applies to everything else that makes up the emulated machine. For Flycast that is
`dc_nvmem.bin` plus the per-game VMU files — both already named in `sync_include`, which is why they
exist on both machines but with per-device contents. Until a client adopts the host's copies, Flycast
netplay works only when the two installs happen to have converged.

### `installed_version.txt` is what makes version convergence real
`GetInstalledVersion` reads that file from the emulator directory and returns null when it is absent.
Neither machine had one for Flycast, so the lobby compared null to null, reported agreement, and let
the session start. Both builds happened to be v2.6, so nothing broke — but a genuine mismatch would
have passed the same check and surfaced as an unexplained emulator-side failure.

An emulator installed outside the frontend, or before version tracking existed, has no version file.
Treat a null version as *unknown*, not as *matching*.

### The emulator's port is mapped when a game is committed, not when the lobby opens
`TryMapPortsAsync` runs at lobby-open, before anyone has picked a game, so it can only map the lobby
port and the generic session port. Flycast's GGPO uses 19713, which was therefore never forwarded and
made internet play impossible while LAN play worked.

Remapping the whole set later is the obvious fix and the wrong one: `TryMapPortsAsync` calls
`ReleasePorts` and rediscovers the gateway, so it would briefly unmap the lobby port out from under a
live lobby. `TryMapAdditionalPortAsync` instead reuses the already-discovered `Upnp` device and adds a
single mapping, and `ReleasePorts` already tears down everything in `mappedPorts` regardless of how it
got there. The host maps the emulator port once, when it commits a game and the emulator is finally
known.

### Listening detection has to look at UDP, or it always waits the full timeout
`ReleaseMembersOnceHostIsListening` holds the other players back until the host's emulator is actually
accepting connections. It checked `GetActiveTcpListeners` only. RetroArch happens to listen on TCP;
Flycast's GGPO binds **UDP** 19713 and nothing else, so the check could never succeed and every
Dreamcast session sat through the entire 60-second timeout before releasing anyone.

Checking `GetActiveUdpListeners` as well takes that from 60 seconds to `listening on 19713 after 1.0s`.
The symptom was easy to misread as netplay being slow to connect, because the session did eventually
work — the clients simply started a minute late.

### Flycast's config keys were read out of the binary, not guessed
`flycast -help` documents only `-config section:key=value`, so the key names had to come from
somewhere. They are laid out as string literals in the executable: the `network` section is
followed by `Enable`, `ActAsServer`, `DNS`, `server`, `LocalPort`, `EmulateBBA`, `EnableUPnP`,
`GGPO`, `GGPODelay`, `Stats`, `GGPOAnalogAxes`, `GGPOChat`.

A second cluster containing `NetworkEnable`, `NetworkServer` and `GGPOEnable` is a **Lua API**
binding list — it sits next to `maple`, `memory` and `input` — and those names are not config
keys. Using `network:GGPOEnable` would silently do nothing, because `-config` accepts any
section:key pair and simply stores unknown ones.

### RetroArch must not do its own NAT traversal, because the frontend already did it
`NetplayPortMapper` maps the netplay port over UPnP before launching, and RetroArch then asks the
router to map **the same port again**. The second request is refused — routers do not hand the same
external port to two mappings — and RetroArch reports `Netplay UPnP Port Mapping Failed` followed by
`Your room is not connectable from the internet`, which reads as a router problem when it is really
the frontend and the emulator competing for one mapping.

`netplay_nat_traversal = "false"` in the shipped `retroarch.cfg` stops the duplicate attempt. The
mapping still exists; the frontend owns it and releases it on cancel, on emulator exit and on tree
exit, which RetroArch cannot do for a mapping it did not make. `netplay_public_announce` is off for
a separate reason: sessions here are formed in the lobby, and there is no reason to list a private
game on RetroArch's public server.

This supersedes the earlier reading of that measurement as a plain router refusal.

### Netplay can be driven from the command line, because a lobby needs two machines
`--netplay-host` and `--netplay-join=<address>` are read by `ApplyStartupSessionArguments` at the end
of `MainScene._Ready` and call the same handlers the start-menu buttons do. They exist because a
lobby cannot be tested from one keyboard: verifying host and client behaviour means driving two
machines at once, and the Arch test box (see `LINUX-TESTING.md`) has no way to take input remotely.

They take the host address directly rather than a join code, so a test does not depend on the
clipboard. Both are read from `OS.GetCmdlineUserArgs`, which means they must follow a bare `--` on
the command line.

### Save data lives inside the install directory
Every emulator keeps its saves inside its own install directory (memory cards, save folders), so
uninstall and reinstall must know which sub-paths to leave alone. Two separate lists exist and the
distinction is important:

- `relative_save_path` — game save data. Drives both preservation *and* save sync to RomM.
- `preserve_on_reinstall` — config the user shouldn't lose but which is not save data, e.g. ares'
  `settings.bml` holding controller mappings.

Save sync uses `GetSaveRelativePaths()` specifically so preserved config is never uploaded to RomM
as a game save.

### Prerelease filtering
GitHub release recipes prefer stable releases, but some repos (PCSX2) flag every rolling release as
a prerelease. When prereleases are all that exist, they are used.

### RetroArch on Linux is an AppImage that rewrites its own HOME
The Linux `RetroArch.7z` from the libretro buildbot contains no `retroarch` binary. It ships
`RetroArch-Linux-x86_64.AppImage` alongside a `RetroArch-Linux-x86_64.AppImage.home` directory, and
the AppImage sets `$HOME` to that directory on launch. Every RetroArch-owned path — `cores`,
`system`, `assets`, `info`, `database` — therefore lives under
`RetroArch-Linux-x86_64.AppImage.home/.config/retroarch/`, not flat in the install directory the way
the Windows build lays them out.

`executable_name.linux` and `core_directory.linux` in `install_scripts/retroarch/meta.json` are
written against that layout. Declaring `executable_name.linux` as `retroarch` (the obvious guess)
makes `IsEmulatorInstalled` resolve a path that never exists, so a fully successful download and
extraction still reports as "not installed".

The Linux `default_config` deliberately does **not** override `system_directory`,
`libretro_directory`, `assets_directory` and friends. Because the AppImage already points `$HOME` at
its bundled tree, RetroArch's own defaults are already correct; overriding them just hardcodes the
versioned folder name in a second place. Only `savefile_directory` and `savestate_directory` are
redirected, so saves land in the central save store like every other emulator.

### RetroArch's menu opens with a controller combo the player picks
RetroArch toggles its menu from the pad only through the autoconfig profile's Guide button. An Xbox
Series pad over Bluetooth on Linux did not report Guide, so on the laptop the menu, and with it
RetroArch's own Quit, could not be reached from the controller at all.

The `menu_combo` setting writes `input_menu_toggle_gamepad_combo` at every launch, defaulting to
Hold Start. Values follow `enum input_combo_type` in RetroArch's `input/input_defines.h` (0 none,
2 L3+R3, 3 L1+R1+Start+Select, 4 Start+Select, 7 Hold Start, 9 Down+Select, 10 L2+R2). Hold Select
(8) is left out because Back is Select and a 2 s hold of Back is the frontend's own close hotkey.
"Guide Button Only" (0) restores RetroArch's default. Verified on the laptop: Hold Start opened the
menu, and Quit RetroArch from it ended the session with exit detection and play-session sync.

### RetroArch on Linux renders through Vulkan, because GL halves the frame rate under PRIME offload
Reported as "very low FPS" in Game Boy and GBA on the hybrid laptop (Intel Tiger Lake iGPU driving a
3840×2400 panel at 60 Hz with 150% fractional scaling, RTX 3060 Laptop, nvidia-open 615.71, GNOME
Shell 50). Measured with `--max-frames=1200` on the same ROM, startup included:

| Driver | NVIDIA (offload) | Intel |
|---|---|---|
| `gl` (RetroArch's default) | 28.9 fps | 58.6 fps |
| `gl`, vsync off | 35.5 fps | 58.5 fps |
| `gl`, XWayland/GLX instead of Wayland/EGL | 29.4 fps | – |
| `gl`, 640×576 window | 46.5 fps | – |
| `vulkan` | **56.9 fps** | 57.5 fps |

During the GL runs the NVIDIA GPU sat in P5 at 440-670 MHz and 23-52% utilisation: it was waiting,
not working. The cost is NVIDIA's GL presentation when the frame has to cross to the iGPU that owns
the display, and it scales with output size. Vulkan's WSI handles the same handoff at full speed. So
the discrete GPU stays the right choice; GL is the wrong API for it here.

The driver is a `settings_fields` dropdown (Vulkan / OpenGL, default Vulkan) limited to Linux with
`operating_systems` and written at every launch with `apply_on_launch`. A shipped-default-only change
would have reached new installs alone, because `retroarch.cfg` is in `preserve_on_reinstall`, and
forcing it with no setting would leave a machine without working Vulkan stranded. OpenGL remains one
click away. Cores that need a specific hardware context still get it through RetroArch's own
`driver_switch_enable`, which defaults to on.

Windows is unchanged: nothing was measured there, and Windows hybrid graphics presents through a
different path.

### PCSX2's Linux AppImage keeps its config in a nested `PCSX2/` directory
`-portable` on Windows makes PCSX2 read `inis/PCSX2.ini` next to the executable. The Linux AppImage
cannot do that — its "app directory" is a read-only mount — so it creates a `PCSX2/` data directory
*next to the AppImage* and uses `PCSX2/inis/PCSX2.ini` instead. Anything written to `inis/` on Linux
is inert: PCSX2 generates its own config about half a second after install and never reads ours.

This is why `install_scripts/pcsx2/default_config/linux/PCSX2/inis/PCSX2.ini` exists, and why every
`config_file_relative_path` in the PCSX2 metadata — the four `settings_fields` and
`controller_config` — is OS-scoped. Without that, the in-app graphics settings and controller
mappings silently write to a file PCSX2 ignores.

The symptom is the first-run setup wizard appearing forever: `SetupWizardIncomplete = false` is
being written to the wrong file. PCSX2 is the only emulator that does this. Dolphin (`User/`),
Azahar (`user/`), PPSSPP (`memstick/`) and Flycast (`data/`) all keep their data where the shipped
`default_config` already puts it.

`[Folders]` in the Linux config points `Bios` and `MemoryCards` at `../bios` and `../memcards` so
they resolve back out to the emulator install directory. That keeps `emulator_bios_path` and
`relative_save_path` identical across platforms — PCSX2 accepts the parent-relative paths and does
not rewrite them.

### Default configs can be scoped per OS
`install_scripts/<emulator>/default_config/` is copied wholesale on install, but a `windows/`,
`linux/` or `macos/` subdirectory inside it is treated as an overlay rather than as content: the
base directory is copied with those names excluded, then the one matching the running OS is copied
over the top. This exists because emulators that ship a different directory layout per platform
(RetroArch) need different path settings in the same config file name.

### `core_directory` is OS-scoped
`core_directory` accepts either a plain string or an object keyed by OS name, resolved through
`ResolveOsScopedValue` like `core_file_name` beside it. Existing metadata using a plain string keeps
working unchanged.

### Platform mapping merges on upgrade
The on-disk `EmulatorMap.json` is written once at first run. Platforms added to the defaults in a
later version would never reach an existing install — and because systems with no mapping are
filtered out of the game list entirely, those platforms would silently disappear from the UI rather
than failing visibly. Missing default keys are unioned in on load; existing keys are never touched,
so user edits and `PreferredEmulators` overrides both survive.

---

## Controller handling

### GillCube reaches Steam as a non-Steam shortcut it writes itself
GillCube is not sold on Steam. A store release would have to follow the rules RetroArch lives under
there: no in-app downloads of emulators, and cores only as reviewed DLC, which is why RetroArch on
Steam has no Dolphin, Citra or PCSX2 core. GillCube instead adds itself to the user's library and
restarts through it, which gives Steam Input, Game Mode, the overlay and Remote Play with one build
and the full emulator list. Store discovery, Workshop, Steam Cloud and Steam auto-update are given
up.

`MainSceneSteamHandler` makes the offer at startup when a Windows or Linux build starts outside
Steam (no `SteamGameId` or `SteamAppId`) and Steam is installed, before the Controller Setup
prompt, which waits for its answer. Accepting writes, with Steam closed:

- the entry in `shortcuts.vdf` (binary KeyValues, `BinaryVdf`);
- artwork in `config/grid/` named after the 32-bit appid: `p.png` capsule, `.png` wide capsule,
  `_hero.png`, `_logo.png`, and `_icon.png`, which the entry's `icon` field points at. The PNGs
  come from `tools/steam-art/render_steam_art.gd` and are read back from the imported textures;
- `"UseSteamControllerConfig" "2"` under `UserLocalConfigStore/apps/<appid>` in `localconfig.vdf`
  (text KeyValues, `TextVdf`). 0 is off, 1 follows Steam's global setting, 2 is on. This is the key
  Steam ROM Manager writes. It is skipped when the user chose Manual controller setup.

Then it opens `steam://rungameid/<appid << 32 | 0x02000000>` and quits. A cold Steam queues that
URL and launches the shortcut once it is signed in.

Steam reads both files when it starts and writes its in-memory copy back when it exits, so a write
while Steam runs is lost. That is why the flow closes Steam with `steam://exit` first, and why an
entry that is already current only gets artwork and Steam Input when Steam happens to be closed.
`TextVdf` keeps key order and escapes, and a parse-and-write of a real 190 KB `localconfig.vdf`
came back byte-identical; `BinaryVdf` round-trips `shortcuts.vdf` the same way.

The appid in the entry is authoritative. For entries it writes, GillCube stores
`CRC32("\"<exe>\"" + name) | 0x80000000`, as Steam ROM Manager does. Entries added by hand in a
current Windows client carry an id of Steam's own: none of three checked matched the CRC. So
artwork, `localconfig.vdf` and `rungameid` all use the id read from the entry, and repairing an
entry keeps its id, which keeps play time, collections and Steam's per-game controller settings.

An entry counts as this app's when its `Exe` is the running executable. An outdated one is either
`rombox.exe` in this folder or an entry named GillCube or RomBox whose executable no
longer exists, which covers a moved folder. A second copy of GillCube that still exists elsewhere
keeps its own entry. A repair keeps any name the user gave the entry, except the old app name.

Known gap: a user who added `rombox.exe` to Steam by hand before the rename and only ever
starts it from Steam runs through the bridge executable (see the rename note), and the offer never
shows because the app is under Steam. It keeps working; the shortcut is fixed the first time
GillCube starts outside Steam or from **Settings > Input Settings**, after which the old files go.
Repairing from inside a Steam session would need Steam closed while its child is running.

`ROMBOX_STEAM_ROOT` points every lookup at another folder holding `userdata/` and
`config/loginusers.vdf`; with it set, the editor takes part too. `gillcube -- --add-to-steam`
writes the files and exits. Together they test the write path against a copy of real Steam data.

### Controller-config macros are disabled
The macro-driven controller-binding writer ships disabled (`static readonly`, not `const` — a const
would be folded at compile time and make every guarded branch an unreachable-code warning). Two
reasons:

1. The writer stamps bindings into the exact files that need to be read back clean after a manual
   in-emulator mapping pass.
2. Its correctness is in doubt. `{controller_name}` resolves to Godot's name for the pad (`"XInput
   Controller"`), which is **not** what the emulator's SDL calls the same device (`"Xbox Series X
   Controller"`), so Dolphin's `Device = SDL/{i}/{name}` line likely never matched. gopher64's
   `assignment_template` was outright wrong and was removed. Every emulator fixed so far was fixed by
   shipping static config instead.

See `docs/controller-followups.md`. Audit these macros before re-enabling.

### Never overwrite an existing device line
Following from the name mismatch above: Dolphin requires an exact device-name match and has no
fallback (verified — deleting the `Device` line entirely kills all input). A synthesised name reads
as disconnected and silently breaks every binding in the section. Once the emulator or the user has
written a real device there it is authoritative; only fill it in when missing.

### Do not rewrite config when no controllers are detected
Several install scripts ship static player-1 bindings (PCSX2, DuckStation on SDL-0). If no
controllers are detected, the writers would stamp port 1 as "disconnected" and wipe those bindings.
Leaving the config untouched preserves whatever was shipped.

### Face buttons are positional, not Xbox-lettered
Godot names the face buttons Xbox-style, but the canonical vocabulary here — `StandardSdlInputs` and
every emulator's `sdl_string_map` — is positional. `JoyButton.A/B/X/Y` are South/East/West/North
respectively. Returning `"A".."Y"` produced values no `sdl_string_map` contains, which resolved to
empty bindings and left the face buttons dead.

A stored per-platform mapping can also name an input a given emulator's `sdl_string_map` doesn't
know (`"A"` instead of `"FaceSouth"`). Falling through with an empty string writes a blank binding
that the emulator silently discards, so fall back to the `platform_layout` default, which is always
a valid key for that emulator.

### Emulator processes are tracked even without a game
`IsEmulatorRunning` gates the frontend's input handling. Without tracking a gameless emulator launch
the UI keeps reacting to the controller behind the emulator, which makes configuring an emulator's
own controller bindings nearly impossible. `activeGame` stays null so the process cleanup runs
without triggering a save sync.

---

## Discrete GPU preference

On hybrid laptops the compositor (Linux) or the driver (Windows) hands out the integrated GPU by
default, which is wrong for both the frontend's background shader work and for every emulator.
`ConfigManager.PreferDiscreteGpu` (`[Graphics] PreferDiscreteGpu`, default true) drives
`DiscreteGpuPreference`.

The two platforms need completely different mechanisms:

- **Linux** sets PRIME offload environment variables on the child `ProcessStartInfo`. They are
  applied before `ApplyLaunchEnvironment`, so an emulator's own `launch_env` in `meta.json` can
  still override them.
- **Windows** writes `HKCU\Software\Microsoft\DirectX\UserGpuPreferences`, keyed by full executable
  path with the value `GpuPreference=2;`. This is the same key the Windows Graphics Settings UI
  writes. It is registered for each emulator as it launches, and for our own executable at startup.

Ports, PC games and RecompLauncher get the registry value too, since 2026-12-31. They also start with
`SHIM_MCCOMPAT=0x800000001`, an undocumented NVIDIA variable that child programs inherit, because the
program GillCube starts is often a launcher or script. Port kits measured it on a laptop with an RTX 3060
and an Intel card: SSX Tricky went from 11-20 to a steady 60 fps, with the variable alone and with the
registry value alone. On AMD laptops, which nobody has tried, only the registry value applies, and only to
the program GillCube starts itself.

### The registry call is isolated in its own method on purpose
`Microsoft.Win32.Registry` is Windows-only. A platform check *inside* a method does not stop the JIT
from having to resolve the type when that method is compiled, so the registry work lives in
`WriteWindowsGpuPreference`, marked `[SupportedOSPlatform("windows")]` and `NoInlining`, behind an
`OperatingSystem.IsWindows()` guard in the caller. Inlining it back would risk a type-load failure on
Linux, where the method is still reached (and returns early) on every emulator launch.

### The setting cannot move the frontend itself on Linux
PRIME offload variables must exist in the environment *before* the process starts, so the app cannot
apply them to itself once running. On Linux the setting therefore affects launched emulators only;
moving the frontend requires the variables in whatever launches it (`.desktop` entry, wrapper
script, or `tools/linux-test/deploy.ps1 -Gpu discrete` when testing). On Windows the registry key
covers the frontend too, but only from the next launch onward.

---

## Rendering and theming

### The canvas expands to the screen's shape, and the carousel sizes itself from its own rect
The window is borderless fullscreen with `canvas_items` stretch and `expand` aspect. The canvas
keeps a 1080-unit short side and grows along the long one: 2560×1080 at 21:9 (the development
monitor is 5120×2160), 1920×1200 at 16:10, 1920×1440 at 4:3. Under the default `keep` aspect every
non-16:9 screen got black bars.

The main scene is full-rect containers, so the header, footer, settings, downloads and start menu
reflowed with no changes. Two pieces did not:

- `VerticalCarousel` sized cards and spacing from the **viewport** (card width = 25% of viewport
  width). At 21:9 the cards grew about 33% while the height stayed put, overlapping each other and
  the header. It now derives an effective canvas from its own rect: the smaller of
  `Size / referenceCarouselSize` (945×873, its measured size at 1920×1080) times
  `referenceCanvasSize`. At 16:9 that is exactly the old viewport, so the layout is pixel-identical;
  elsewhere the cards keep their size and re-centre in the wider or taller rect.
- `GameMarquee` used `expand_mode = 5` (fit width proportional), so its minimum height grew with the
  panel's width and pushed the screenshots and summary out of the details panel at 21:9. It is now
  `expand_mode = 1` with keep-aspect-centred stretch, and its row takes a 1.2 stretch ratio against
  the screenshot row, which reproduces the 16:9 split (477 of 873).

Verified with `--ui-capture=<png> --ui-capture-size=WxH [--ui-capture-view=settings|downloads|start]`
after `--`, which switches to a window of that size from code (`--windowed` and `--resolution` lose to
the project's fullscreen mode, and Movie Maker records at the project size regardless), waits for the
UI to settle, saves the frame and quits. The log line reports the canvas, carousel and details sizes.

On narrow or small screens the UI scales down as a whole (0.75 at 4:3, 0.67 on a 1280×800
handheld). Interface Size, below, is the answer to that.

### Text uses four named sizes from one theme
Sizes used to be set node by node, and anything without an override fell back to Godot's 16 px:
settings labels, the settings menu, the start menu, game descriptions, download names, login. The
footer sat at 32, card titles at 24, settings values at 20, popups at 16 and 22. The text a player
reads most was the smallest.

`assets/themes/app_theme.tres` is the project theme (`gui/theme/custom`). Its `default_font_size` is
Body, so any text with no style is Body, and four sizes cover the app at the 1080-unit reference
canvas:

| Style | Size | Weight | Colour | Used by |
|---|---|---|---|---|
| Display (`DisplayLabel`, `DisplayButton`) | 48 | 600, tracking -1 | primary | header system name (when no logo) |
| Title (`TitleLabel`, `TitleButton`, `FlatButton`) | 32 | 500 | button colours | button bars, panel and popup titles, lobby code |
| Body (theme default) | 26 | 400 | primary; descriptions slightly softer | settings labels and values, descriptions, start menu, card titles, lists, login |
| Caption (`CaptionLabel`) | 20 | 500 | secondary | download status, settings group headers, system-jump names, netplay info |

Nothing in scenes or code sets a font size directly any more; use a variation. `FlatButton` was
already referenced by every footer button but defined nowhere, so it silently meant "Button"; the
theme now defines it.

Weights come from one variable font, `InterVariable.woff2` (Inter 4.1, SIL OFL,
`assets/fonts/Inter-LICENSE.txt`), through `FontVariation`s with a `wght` axis value (OpenType tag
`wght` = 2003265652 in `variation_opentype`). Size alone used to carry the hierarchy, which made
everything read as one flat voice. Captions are Medium because small text in a secondary colour
otherwise thins out on glass. The font is imported with hinting off: at 4K and under Interface Size
scaling, hinting snapped stems to pixel rows and made weights uneven.

Text colours are tokens in the theme: primary #EDEFF5 (pure white glares on the dark glass),
secondary #A2A8BB for captions and arrows, disabled at 38% of primary, and descriptions at #D9DCE5
for long-form reading. Buttons keep a slightly dimmer resting colour that brightens on focus.

The navigation arrows were the characters `<` and `>`. They are `assets/icons/chevron_left.svg` /
`chevron_right.svg`, rounded 2.25-unit strokes imported at 2x so they stay sharp at 4K, tinted with the
secondary colour. The arrow on the side being moved toward pulses (brighten and 1.2x, 0.2 s ease-out)
on each step: `SystemCarousel.PulseArrow` in the header, `CarouselButton.Step` in settings.

Settings rows and sidebar entries share `FocusHighlight`: a 12% white fill with a 16% hairline edge
and 10-unit radius, faded in 0.12 s. The previous 50% white block left white text at poor contrast.
Every other selectable list item uses the same look. Download entries use `FocusHighlight` with
16x10 padding (their text sits directly in the highlighted panel). Buttons use the `ListButton` theme
variation, the same look as static theme styleboxes: transparent at rest and on hover, 18% pressed,
the 12% fill and hairline edge on focus. That covers the start menu and BIOS list, the release picker,
the system-jump tiles, the netplay lobby buttons, the login button, and the controller-mapping and
close-hotkey value buttons; `TitleButton` (changelog and confirmation buttons) carries the same
styles. The popups used to fill the selection with the theme accent at 65%, and the rest drew Godot's
grey box with an outline.

Hover is transparent on purpose. `MainScene.UpdateMouseFocus` moves focus to whatever the pointer is
over, so a hovered button is already focused, and a hover fill only stacked on top of the focus fill
(about 18%), the washed-out look this replaced. It also no longer moves focus onto disabled buttons.

The highlight moves between items. `SelectionHighlighter` keeps one `SelectionIndicator` per list
container: a rendering-server canvas item parented to the container and drawn first among its
children (draw index -1), so it sits above any container background and under the items. Each frame
it eases its rectangle toward the selected item (exponential, rate 22, about 0.1 s to settle) and
fades in or out (rate 18) when a list gains or loses the selection. Items still call `Highlight` and
`Unhighlight`; their own panel styles are invisible, and list buttons draw an empty focus style while
the viewport's focus-changed signal moves the indicator. A rendering-server item was chosen over a
child node so the indicator never shows up as a container child: containers would lay a `Control`
out like an item, and a `Node2D` child left some popups drawing nothing. Separate lists each have
their own indicator, so moving between settings columns fades one out and the other in.

System-jump tiles are 180x200 with their logo and name inset 16 on every side, so the highlight
frames the content with room around it. Row spacing dropped from 20 to 12 to keep four rows on a
1080p screen.

Changing the base `Button` styles instead was rejected: theme lookup checks the project theme for
`Button` before Godot's default theme for `CheckButton` and `OptionButton`, so those controls would
have picked up list styling too.

Progress bars are styled once in the theme: a 12-unit rounded track at 10% white and a rounded fill
with a soft glow (`shadow_size` 6 at 35%). The percentage text Godot draws inside the bar is off on
every bar; the surrounding labels already state progress. The fill takes `Appearance.Accent`: the
hue of whichever of `primary` / `secondary` is more vivid (saturation x value), at saturation 0.5
and full value on dark palettes and 0.75 / 0.78 on light ones, or a neutral grey when the palette
has no hue. Lightening the theme colour toward white instead turned every dark theme into the same
washed-out grey-blue. The loading screen runs before
any theme is applied and shows the theme file's default fill.

Larger text needed two layout changes. The settings sidebar scrolled sideways once names outgrew it;
horizontal scrolling is off and labels end in an ellipsis. Footer buttons had a 300-unit minimum
width inside 175-unit containers, so five of them needed 1550 units whatever their text and ran off a
1477-unit canvas at 130%. They now size to their text with a 32-unit gap and a 24-unit inset; the
bars are end-aligned, so a changing action label moves only itself. The screenshot column in the
details panel is fixed at 245 units (two 115 px thumbnails) so the description gets the rest of the
row.

### Interface Size scales the whole UI
General Settings has Interface Size: Auto, 85%, 100%, 115%, 130%, 150%. It sets the root window's
`ContentScaleFactor`, which multiplies the stretch scale; with `expand` the canvas shrinks by the
same factor and the containers reflow (130% at 1280×800 gives a 1477×923 canvas). Applied in
`ConfigManager._Ready` right after the config loads, and live when changed.

Auto (`InterfaceScale.ResolveAutomatic`) is 130% when the screen's short side is 900 px or less
(Steam Deck, 768p laptops) or under 6 inches tall by a DPI of at least 150, and 100% otherwise. DPI
under 150 is ignored because desktop Linux commonly reports a placeholder 96. The decision and the
inputs are logged as `[UI] interface size ...` at startup.

### Linux prefers native Wayland, and the frontend stops drawing while an emulator runs
`display/display_server/driver.linuxbsd` is `wayland`; Godot falls back to X11 when there is no
Wayland session (Steam Deck game mode, X11 desktops). Under XWayland with GNOME's 150% fractional
scaling the window rendered at 5120x3200 and was scaled down, and frame pacing was erratic even with
the blur off (p50 2.9 ms, p95 26-46 ms). Natively it renders at the panel's 3840x2400. On the laptop,
idle frame time with both changes went from 22.6 ms to 7.3 ms.

Native Wayland does not throttle a window a fullscreen emulator covers: the close-hold log showed 291
frames in 2 s, the frontend rendering at ~145 fps behind RetroArch and competing with it for the
GPU. `EmulatorManager.SetFrontendBackgrounded` turns `RenderingServer.RenderLoopEnabled` off and caps
`Engine.MaxFps` at 30 from launch until the exit branch in `_Process`, then restores both. Input
polling, the clock-timed close hold and exit detection run at 30 Hz (verified: 61 frames per 2 s
hold, exit detected immediately). The frontend never needs to draw while covered: its input is
ignored for the whole session anyway.

Verified on GNOME 50 / Wayland: hold-Back close, return of focus and controller input, exit
detection and play-session sync. The window icon is unsupported there (no `xdg-toplevel-icon`),
which is cosmetic.

### Mica takes 8 samples, because 32 cost two-thirds of every frame for no visible difference
`mica_panel.gdshader` blurs with a rotated golden-angle spiral read from the screen texture. On the
GNOME laptop (3840x2400 native Wayland, RTX 3060 Laptop) the idle frame time by sample count was
32: 14.2 ms, 16: 9.2, 8: 7.0, 0: 4.9, so the blur was about 9 ms of a 14 ms frame. The cost is per
pixel, which is why it only showed on a high-resolution panel; the Windows idle frame went from
0.75 to 0.31 ms.

At the material's 150 px radius and 0.4 tint almost everything averages away. Compared with 32
samples, 8 changes no pixel by more than 5/255 in the header, details panel or start menu (the start
menu sits over cover art, the hardest case), at 1080p and at 4K; two captures of the same build
already differ by up to 2. `sample_count` is a uniform defaulting to 8, so a future quality setting
can raise it.

### Mica frosted glass needs the normal draw flow
Popups are deliberately **not** `TopLevel`. Staying in the normal draw flow (added last, so they
render on top) is what lets Godot auto-copy the back buffer for the mica shader. `TopLevel` plus a
manual `BackBufferCopy` did not feed the screen texture under the `gl_compatibility` renderer, so the
frost never blurred.

Where a mica material is used, the `StyleBoxFlat` only defines the rounded shape — the shader
replaces the fill with blurred screen + theme tint. Keep the stylebox opaque so the whole panel is
covered.

### Panels that lie over content need a fresh copy of the screen
Godot copies the screen for a frosted panel once a frame, at the first one it draws. Since 1.6.22 that
is the top bar, so the copy holds the moving background alone. That is right for the bars and the
page panels, which share it. A menu drawn later would blur the same copy and miss the covers beneath
it. `FreshBackdrop` (FishUI) is a `BackBufferCopy` behind the panel that copies the screen again.
`UiPanel` adds one when `UseMica` is on. The game request page turns `UseMica` off, because its copy
would show the library that the page covers.

At 1600x900 on an RTX 5080, frosting the bars and panels took an idle frame from about 1.27 to 1.70 ms.

### Panel edges are drop shadows on a `ShowBehindParent` child
Panels are separated from the background by a shadow rather than an outline. Two constraints shape
how it is drawn:

- It cannot come from the mica panel's own stylebox. The shader forces `COLOR.a = 1.0` across every
  fragment the stylebox covers, so the shadow margin would render as an opaque rectangle instead of
  a soft falloff.
- It cannot be reconstructed inside the shader either. Anything derived from UV derivatives ends up
  ~1px asymmetric (top/left vs. bottom/right) from sub-pixel rasterization.

So `MicaShadow` attaches a child `Panel` carrying a shadow-only `StyleBoxFlat`, marked
`ShowBehindParent`. That flag is what makes it robust: the shadow draws behind its parent regardless
of sibling index, so it cannot be broken by content added later. An earlier border overlay relied on
being added *last* and silently ended up underneath the content when panel construction moved into a
base class.

The shadow draws before the panel, so Godot's back-buffer copy includes it and the frost pulls some
of that darkness inward at the edges. At the shipped shadow size this is not visible; a much larger
shadow combined with the wide `blur_radius` would read as a vignette.

### Frost has a luminance floor, not a brightness knob
Both inputs to the frost are dark — the blurred backdrop and the theme tint, which is deliberately
`GetDarkestColor` at ~0.55 alpha — so over dark content a panel collapses toward black and text on it
stops reading. `luminosity_floor` lifts the finished panel up to a minimum luminance.

It is a floor rather than a flat additive brightness so panels over bright content are left alone; a
flat lift washes those out to fix a problem they do not have. It is applied *after* the tint, which
makes it a guarantee about the final pixel instead of an input the tint can undo. Because the lift is
equal across RGB it desaturates slightly as it brightens, which is the same thing Acrylic's luminosity
layer does and is what makes text sit cleanly on the result.

`MainScene.ApplyTheme` pushes the value from an export, so themed panels follow the inspector. The
login and loading screens never call `ApplyTheme`, so they use whatever is stored in
`mica_panel.tres`.

### Only the selected card is frosted
Mica samples the back buffer and carousel cards overlap by design, so frosting all of them would
have them blurring each other's output instead of the background.

### Background styles are separate shaders
Each background style is its own shader sharing the uniform names declared in `bg_common.gdshaderinc`,
so applying a theme swaps the shader on the shared material and then re-applies one set of
parameters. Swap the shader *before* setting parameters, or the values land on a shader that isn't
going to render them.

Every style ends with `finish()` from the include: a vignette (`vignette_amount`, 0.7) and an
animated triangular dither of about 1.6 8-bit steps (`grain_amount`). The dither is what removes
banding from slow dark gradients, which was the most visible cheap-looking artefact; it changes 30
times a second so it reads as film grain. The frosted panels blur it away.

Mesh, Silk and Horizon were added for a calmer, more premium look:
- Mesh: five large colour lights averaged by inverse-quartic weight over the base, so the field is
  one continuous gradient with no visible shapes. The accents are lifted 1.35-1.6x so it glows.
- Silk: one family of long folds, warped sideways, shaded from the surface normal with a specular
  sheen. An earlier version crossed two fold families and read as an egg crate; another ran at a
  quarter of the frequency and read as blur.
- Horizon: an elliptical glow under the bottom edge lighting three octaves of sideways-stretched
  fog. The fog noise is rotated about 16 degrees per octave so the value-noise grid does not show
  as horizontal blocks.
All three cost a few sines or noise lookups per pixel and no loops beyond Mesh's five lights.

The Midnight, Obsidian, Amethyst, Glacier, Bordeaux, Jade and Graphite palettes pair a near-black
tinted base with two jewel-tone accents. Their accents sit at about the same luminance as Default's,
so the older styles (Flow mixes towards Primary hard) do not turn into a flat saturated wash; the new
styles lift the accents themselves.

`--ui-capture-theme=` and `--ui-capture-background=` override the saved choices for one capture run
without writing the config.

### Simple style draws only when something changes
`Appearance` holds the two styles. Glass is the animated background plus frosted panels. Simple
swaps the shaders on the two shared materials: `bg_flat.gdshader` on `moving_background.tres` and
`flat_panel.gdshader` on `mica_panel.tres`. Each declares the uniforms of the shaders it replaces,
so the values survive a switch back. Then it turns on `OS.LowProcessorUsageMode`.

Low-processor mode only skips frames when nothing marks the canvas dirty. Three things did:

- every background calls `finish()`, whose grain reads `TIME`, and a shader reading `TIME` makes
  Godot redraw every frame. `bg_flat` reads no `TIME` and has no grain;
- the mica shader samples the screen, which costs a back-buffer copy per panel. `flat_panel` fills
  the stylebox shape with one opaque colour;
- `SelectionIndicator` cleared and redrew its canvas item every frame, settled or not. It now
  redraws only when its rect, alpha or `FocusHighlight.StyleVersion` changed.

`-- --ui-redraw-probe` waits for the UI to settle, counts `Engine.GetFramesDrawn()` over five idle
seconds and quits. Simple drew 0 frames and Glass 85 on the development PC. `--ui-capture-style=`
overrides the saved style for one run. The layout capture asks for a redraw before it waits for
`FramePostDraw`, since under Simple an idle screen never sends one.

Simple panels are the palette background lifted 8% toward white on dark palettes and 70% on light
ones, which is near white. Simple marks the selection with a 3-unit accent border on the shared
indicator. The selected game gets a 4-unit accent ring with no fill in every view. The carousel draws
it on the card itself (`GameCard`'s ring style, a duplicate of the scene's focus style), 6 units
outside the card. The grid and list views pass a `ringGrow` to `SelectionHighlighter.Set`, and their
gliding indicator then draws `FocusHighlight.RingStyle` that far outside the item: `RingGap` (6) for
grid cards, 0 for list rows, which have no visible box. The indicator picks the style and grow when it
resolves its rect, so switching style while the app runs glides the indicator to the new shape.
Switches are drawn as SVG in the accent colour, because Godot's switch is pale grey.

### Light palettes switch the text colours at runtime
A palette is light when its background's luminance is above 0.5. `Appearance` then writes dark text
colours into the project theme (`Label`, `Button`, `LineEdit`, `CaptionLabel`, `RichTextLabel` and
the `MutedLabel`, `WarningLabel`, `AccentLabel` and `WarningListButton` variations), and white
washes such as a pressed row or the progress track become black at a lower alpha. Labels that used
to set a colour override in code use those variations, so a palette change reaches forms that were
built earlier. `Theme.SetColor` always announces a change and every control then re-reads its
theme, so values are only written when they differ: under Match System a system switch would
otherwise relayout the whole UI.

Platform logos and the list rows' installed icon use `logo_adapt.tres`. Many logos are white
wordmarks, so on a light palette the shader maps grey pixels from white toward the text colour and
leaves coloured pixels alone, which keeps the Dreamcast swirl orange while its wordmark turns dark.
Controller glyphs take `Appearance.IconTint` through the buttons' icon colours. Frosted panels over
a light palette tint toward its background. The vignette drops from 0.7 to 0.2, which kept the
corners from turning grey.

### One library source at a time, behind ILibraryBackend
`ILibraryBackend` covers connecting, systems, games, collections and firmware. `AppInstance.Library`
returns the backend for the saved `Library/Source`. `LibraryFeatures` flags say what else a source
can do, and the UI hides the rest. Downloads, save sync, netplay and artwork still call `RomMAPI`
directly, because only `RomMBackend` declares those flags.

Local library notes that are easy to break:

- Game ids are an FNV-1a hash of the path relative to the library root, so they survive a rescan.
- Artwork files are named by game id, and ids only mean something within one source. A local library
  reads `assets/local`, so a RomM cover can never land on a local game with the same id.
- `Game.LocalPath` holds the real file location. Every lookup goes through `RomLocation.For`. RomM
  games leave it empty and resolve to `RomsPath/<slug>/<file>`.
- `Hide Games Without Box Art` reads RomM's art paths, so it only applies to sources with `Artwork`.
- `DeleteLocalGame` returns early without `Downloads`, on top of the hidden button. Setup tells the
  user their files stay untouched.
- `.md` is a Mega Drive ROM extension and must stay off the ignore list. A `.bin` is hidden only when
  a `.cue`, `.gdi`, `.ccd`, `.toc` or `.m3u` points at it, since Genesis and Atari ROMs use `.bin` too.
- The folder is scanned at every start, with no cache. That is cheap on a local disk and has not been
  measured on a large network share.

### Artwork for local libraries comes from libretro's thumbnail server
`LibretroThumbnails` implements `IArtworkScraper`, and `AssetManager` calls it for any source without
the `Artwork` flag. Files land in the paths RomM art uses, so the UI needed no changes. A title screen
and a snapshot are saved as `_0.jpg` and `_1.jpg` although they are PNGs, which works because
`AsyncImageLoader.Decode` reads the file's signature.

- Each system's `Named_Boxarts` directory listing is fetched once and saved to
  `assets/local/libretro/<slug>.txt` for 30 days. Matching then runs locally, so a game with no art
  makes no request. If a refresh fails, the old listing stays in use.
- The other art folders are requested by the box art's name, and a 404 is expected for some of them.
- The scraper has its own `HttpClient`. `RomMAPI`'s carries the user's RomM login, which must never
  reach another host.
- `LibretroThumbnailMatcher` tries the exact sanitised name first, then compares titles by letters
  and digits with tags removed and a trailing ", The" moved to the front. Shared tags score highest,
  then USA, World, Europe and Japan. Beta, proto and demo art only matches a ROM tagged the same way.
- Arcade romsets rarely match, since the file is a short name such as `sf2` and the thumbnails use the
  full title. That needs a romset name table.

### Local game info comes from Hasheous's open lookup
`GameInfoScraper` sends the selected game's hash to `/api/v1/Lookup/ByHash` and shows the publisher
and year. The answer also carries an `AIDescription` attribute. It is machine-written, and the user
chose to leave it out, so local games have no description until the IGDB proxy below is in use.

Hasheous's IGDB proxy would give human-written summaries, and it answers 401 without a
`X-Client-API-Key`. Using it means registering GillCube for a key of its own.

- A lookup waits 700 ms for the selection to settle, keeps only the newest request, and leaves a second
  between requests. Hasheous publishes no numeric limits. A 429 pauses lookups for its `Retry-After`,
  or five minutes.
- Answers live in `assets/local/game_info.json`, keyed by game id with the file size. A miss is
  retried after 30 days.
- A file is hashed with MD5 up to 1 GiB. A zip uses the CRC of its largest entry, read from the zip
  directory. A `.m3u`, `.cue` or `.gdi` uses its first track. `.7z`, `.chd`, `.rvz` and similar
  containers are skipped because their hash matches no known dump.
- Headered SNES and NES dumps will miss, since the signatures describe clean ROMs.

### The game details panel has two layouts
`GameDetailsLayout` builds a Large Image and a Box Art tree once, then moves the logo, title,
description and screenshot strip into whichever is showing. The scene still holds those nodes so their
export paths stay valid, and the layout pulls them out of their old containers at first use.

The large image is the selected screenshot, rotating every five seconds. The cover replaces it on
Large Image only after every screenshot path has been checked, so a cover can't flash before the first
screenshot. The fade over that image is a static gradient texture, so Simple style stays idle between
rotations. RomM's year and company come from `metadatum`, which older game caches lack until the
library is refreshed.

### The setup wizard
`LoginScreen` redirects to `SetupWizard` while `Setup/Complete` is false. Installs from before the
wizard have no such key and count as set up when they hold a RomM host or a valid login. The Steam
step decides once, in `_Ready`, whether it appears: answering it writes the settings it reads, and a
step list recalculated afterwards would lose the step and stall the wizard. `Back` and `Next` have
explicit focus neighbours because Godot's geometry sends right from Back up to the wide rows.

A controller's A button is the `Select` action, and Godot's `ui_accept` holds only keyboard keys, so
the wizard and login screen press the focused control through `ControllerPress`. `--setup-keys` sends
real joypad events for that reason: an earlier version sent `ui_accept` and passed while A did nothing.

### Interface sounds play only after a press
`UiSounds` lives under `AppInstance` and plays four synthesised sounds from `assets/sounds/`
(regenerate with `python tools/ui-sounds/make_ui_sounds.py`): a tick when the selection moves, rising
and falling notes for Select and Back, and a sweep when the system changes. It reads input from the
root window's `WindowInput` signal, which fires before any node can mark an event handled.

Focus also moves without the player: at startup, on a library reload, when a panel opens. A move
only sounds within 400 ms of a press, and not within 200 ms of a Select, Back or system change, so
opening a panel plays one sound. Moves closer than 35 ms apart play once.

### Palettes are hand-tuned, not derived
Palette entries are hand-tuned rather than produced by a blanket `.Darkened()` pass: the shader mixes
Primary and Secondary over Bg aggressively, and uniformly darkening every palette collapsed them all
into the same murky blue-purple. The stored values are the final rendered colors. Secondary doubles
as the UI accent (popup focus highlight), so it is kept the brighter and more saturated of the two
blobs while staying dark enough not to wash the flow out.

### "Match System" is a mode, not a palette
It derives colours from the selected platform's logo at runtime via `SystemPalette`, so it has no
fixed values and is deliberately absent from `Themes` and from `themes.json`. The settings list
offers it alongside the real palettes, and it must be re-applied whenever the selected platform
changes.

Only the *hue* is taken from the artwork; saturation and value are forced to the same targets the
hand-tuned palettes use, because logo colours are chosen to read on packaging at full brightness and
blow out the background if used unaltered. The plain platform mark is preferred over the "titles"
wordmark, since wordmarks are more often flat white lettering while the mark usually carries the
brand colour. Logos are downsampled before hue analysis and buckets are weighted by saturation and
value, so a small vivid mark outvotes a large washed one. When a logo yields no usable colour — a
great many are pure white or greyscale silhouettes — the caller falls back to a static palette,
because an all-grey background reads as broken rather than as a choice.

### Panels own their open/closed state
`UiPanel` is the single panel type — usable both as a node in a `.tscn` and constructed in code,
which is what collapsed the three separate construction idioms that preceded it (scene-authored,
per-popup class, and inline-in-`_Ready`).

The load-bearing part is that `PanelState { Closed, Opening, Open, Closing }` replaces `Visible` as
the source of truth. `Visible` cannot represent "on screen but closing", and everything that used to
compensate for that gap — a static side-table keyed by instance id, a parallel `hiding` set, a
per-popup `IsClosing` flag, and callers re-deriving "already open" vs "currently closing" — existed
only because the state was missing. Check `IsOpen`, never `Visible`: during a close animation
`Visible` is still true, and routing input to a panel that is fading out was a real bug.

- `Open`/`Close` are idempotent, because callers drive them from `_Process`. A non-idempotent version
  restarts its tween every frame: the animation is killed after one frame of progress and restarts
  from the current value, so it creeps and never arrives. `Open` on a closing panel correctly
  reverses it, which is what makes a panel dismissed and immediately re-triggered stay on screen.
- The scale target must **not** be the root for a panel with a dimmed backdrop — scaling the root
  scales the backdrop and pulls its edges away from the screen. `UiPanel` owns its backdrop, so it
  picks the inner panel itself rather than trusting callers to pass one.
- Content-sized panels (the fuzzy search box grows with the query) have not been laid out at their
  new size when open is called, so the scale pivot is set once from the current size and again after
  the layout pass. For the same reason, set the text *before* opening.
- A full-rect panel root would swallow every mouse event on screen, so the root and its centring
  container are `MouseFilter.Ignore`; only the backdrop, when present, deliberately blocks.

### Sections cannot crossfade while they share a container's layout
The three sections are `size_flags_vertical = 3` children of one `VBoxContainer`, so the VBox divides
its height between whichever of them are **visible**. An animated close keeps the outgoing section
visible for the duration of its fade, which means two expanding children exist at once and the VBox
gives each half the height — both squash and snap back, which reads as a hitch rather than a fade.

So the outgoing section is closed with `animate: false` and only the incoming one animates. This is
what the pre-`UiPanel` code did too, though by accident rather than intent: it hid every non-target
section up front and *then* tweened the outgoing's alpha, so that tween had nothing to render.

Footers are exempt and do crossfade, because they are anchored siblings inside a `Panel` — two
visible at once overlap instead of competing for space.

The general rule: `Close` with animation means "stays visible while fading", which is right for an
overlay and wrong for anything whose visibility feeds a parent container's layout. A real section
crossfade would require lifting the sections out of the VBox and anchoring them.

### The panel stack is pushed from `AboutToOpen`, not `Opened`
`UiPanelStack` decides which panel owns input, and `MainScene._Input` consults it in one place
instead of carrying a hardcoded branch per popup. It tracks membership from the `AboutToOpen` /
`AboutToClose` pair rather than `Opened` / `Closed`, because the latter fire at the *end* of their
animations: a panel would sit outside the stack for the whole ~0.18s open, and input meant for it
would leak through to the game list underneath. The about-to pair matches `IsOpen` exactly.

Mouse events are deliberately not routed through the stack — they must reach Godot's normal GUI pick
so buttons inside the panel stay clickable. `MainScene` returns early on them without marking them
handled, which is also why nothing further down `_Input` may act on a mouse event while a panel is
open.

Guards elsewhere in `_Input` that tested a specific popup's visibility are unreachable once the stack
returns first, so they were removed rather than left as reassuring no-ops.

### Section transitions
`CurrentSection` is the single source of truth for which top-level section is on screen. Section
state used to live implicitly in each container's `Visible` flag, with the settings toggle and the
list swap independently re-deriving which footer belonged to which section and duplicating the focus
restore.

This matters for input routing: during a crossfade the outgoing and incoming sections are *both*
visible, so `Visible` checks cannot say which one owns the input. Every input path gates on the
transition state instead. The logical state is flipped up front so anything asking "where am I?"
mid-transition — the header label especially — describes where we are going. Focus is applied only
once the incoming section has arrived, otherwise controller input lands on a list that is still
fading out. An interrupted transition must not strand a container at half alpha, so the running tween
is killed and every section snapped to a known state first.

Incoming sections start fractionally small and settle, scaled from the middle: animating position
instead would fight the layout, since containers overwrite child positions.

---

## Performance

### Asset queue is priority-ordered, not FIFO
Newly requested (on-screen) games are pushed to the **front** so the game the user is currently on is
fetched before games they merely scrolled past. A plain FIFO put the current selection behind
everything already queued — a priority inversion. Items are pushed reversed so the 3D cover ends up
frontmost.

Because only the on-screen window is ever queued (off-screen games are pruned), the queue can afford
more workers and no inter-download delay. Pruning on scroll-out means a fast scrub doesn't rack up a
backlog of art for games nobody is looking at; anything already handed to a worker finishes, and only
pending items are dropped.

A false result from an asset download is usually just a 404 (no art on the server), which is normal
and not worth logging. Genuine failures are already logged with URL/status detail inside
`DownloadAssetAsync`.

### Startup: read the `[Startup]` line before guessing
The loading screen prints one line per cached start: `StartupTimeline` marks (first autoload, login
screen, auth start/done, loading screen) as absolute and delta milliseconds, then the cache read and
what firmware and collections still cost after it. `startup_to_library_ms` in a `--ui-bench` report is
the end-to-end figure. On 2026-10-07 the two machines told different stories:

| Step | PC (Windows) | Laptop (Arch, Wi-Fi) |
|---|---|---|
| Login check | 0.1 s | **5.25 s, every launch** |
| Cache read (42 MB indented JSON) | 0.42 s | 1.2 s |
| Firmware: two `GET /api/firmware?platform_id=` per system, sequential | ~0.7 s | similar |

Four fixes, each measured:

- **Name lookup.** On the laptop `getent ahosts` for the RomM host took 5030 ms while curl took 8 ms.
  glibc sends the A and AAAA queries together; the router at 192.168.1.1 never answers the AAAA one,
  so glibc waits out its 5 s timeout before returning the A record it already has. .NET resolves
  through glibc, so every new connection paid 5 s. `HttpHandlers.Create()` gives every `HttpClient` a
  `ConnectCallback` that resolves IPv4 and IPv6 as separate lookups and connects with whichever family
  answers first with addresses. An IPv6-only network still works: its IPv4 lookup comes back empty
  quickly. Windows' resolver does not have the problem.
- **Firmware.** `GET /api/firmware` with no platform returns all 151 entries in ~31 ms, against ~25 ms
  per platform. `Firmware` now maps `platform_id`; the list is fetched once and grouped, and both the
  sync and the availability pass read the same dictionary.
- **Overlap.** The firmware and collections requests start before the cache read, which runs on a
  worker thread, so on the PC they finish while it is still parsing. The fixed 200 ms pause before the
  scene change is gone.
- **Cache format.** `CacheJsonContext` writes the cache unindented and without nulls, and
  `ReadJsonFromFile` parses the file's bytes directly where it used to decode them into a string
  first. An indented cache is rewritten compact once, during the load that finds it (42.3 MB to
  32.9 MB here; all 14232 games identical field by field). Read time on the PC fell from 420 to 173 ms.
  The shared `RommJsonContext` keeps its settings because API payloads use it too.

Result, launch to a usable library from a warm cache: PC 2.4-3.9 s to 1.47 s; laptop 9.5 s to 1.8 s
(login check 5.25 s to 0.3-0.5 s, cache read 1.2 s to 0.35 s). The first launch after updating also
compacts the old cache, 3.5 s on the laptop, once.

### Measure with `--ui-bench`, not by feel
`-- --ui-bench=<report> [--ui-capture-size=WxH]` waits for the library, then drives the real input path
(injected `ui_down`/`ui_up` and bumper press-release pairs) through idle, held scrolling, a scroll
flood and ten system switches each way, with vsync off and steps timed on the clock. It writes per-phase
frame-time percentiles plus counts over 8.3 / 16.7 / 33 ms, and each phase's end position so a run
whose input never landed is visible. The window is unfocused when started from a script, so the
benchmark sets `MainScene.IsAutomatedInputRunning` to get past the focus gate.

Measured on 2026-10-07 at 1920x1080, RTX 5080, worst frame / frames over 16.7 ms:

| Phase | Before | Virtualised carousel | + off-thread decode |
|---|---|---|---|
| Scroll onto unseen games | 26 ms / 37 | 34 ms / 40 | **6.6 ms / 0** |
| System switch | 275 ms / 26 | 27 ms / 19 | **17.5 ms / 1** |
| System switch back | 163 ms / 11 | 17.5 ms / 1 | **5.5 ms / 0** |

### Physics and navigation run on Godot's dummy servers
The app has no physics bodies or navigation. `project.godot` sets `physics/2d|3d/physics_engine`
and `navigation/2d|3d/navigation_engine` to `Dummy` (3D physics was Jolt). Together with a dummy
audio driver, idle private memory on the RTX 5080 PC went from ~785 MB to ~757 MB. Thread count
stayed at ~73 and idle CPU was too noisy to compare. Physics stays dummy unless physics nodes arrive.

The audio driver went back to the platform default with the interface sounds (see "Interface sounds
play only after a press"). Godot's mixer thread runs while the app is open, including with
Interface Sounds off: the driver is chosen at startup and cannot be swapped at runtime.

### Controller glyphs use a fixed size, not expand_icon
The bottom-bar buttons had `expand_icon` on, and their glyphs never appeared. With `expand_icon`, a
Button leaves the icon out of its minimum width and scales it into whatever width is left over;
these buttons shrink to their text, so the icon got none. The glyph texture itself was fine (it drew
in a plain `TextureRect`). `ControllerGlyph.Apply` now turns `expand_icon` off and caps the glyph
at 48 px with `icon_max_width`, which keeps it in the minimum size, and puts it left of the label.
Glyphs still show only while the last input came from a controller (`show_mode = CONTROLLER`), so
mouse and keyboard users see plain labels. The `glyphs` capture view, or `--ui-capture-controller` with any
other view, simulates a controller press so captures show them.

### The demo video is recorded, not screen-captured
`tools/demo/record-demo.ps1` runs the app with `-- --ui-demo` under `--write-movie` at a fixed
60 fps and encodes `releases/romm-frontend-demo.mp4` plus a copy under 10 MB for GitHub embeds.
`UiDemo` is a timeline of simulated presses and direct calls (view switches,
`PreviewAppearance`), measured in game time. Fixed-fps recording advances game time by exactly one
frame per frame however slow encoding is, so motion is smooth on any machine. Two things run on
the wall clock instead: the 250 ms bumper hold that opens the system picker, so the demo holds RB
until the picker is open, and network and image loads, which finish relatively sooner in the video.
`PreviewAppearance` changes the look without saving it, and the script raises MJPEG quality with a
temporary `override.cfg`, restoring any existing one. The tour needs a logged-in profile.

### The game carousel holds a window of cards, not one per game
It built one `GameCard` per game and laid all of them out on every move. Probed: creating or freeing
cards on a system switch cost up to 163 ms (one system shows 1567 games; shrinking to 24 still took 22
ms of frees), and laying out every child cost up to 44 ms.

`VerticalCarousel` now owns a pool sized to its visible-plus-preload window (13 cards with the scene's
3 + 3). `ItemCount` is the logical length, `ItemFactory` creates cards, `ItemBound(card, index)` and
`ItemReleased(card)` let the game list handler bind and unbind games. A card keeps its game for as long
as that index stays in the window, so moves still tween continuously; a newly bound card is placed at
its target directly, which is what the old hidden-then-shown card did too. `ReloadItems` is the data
changed path; `Refresh` and `UpdateLayout` keep existing bindings. Wraparound is unchanged: with fewer
items than the window, each item takes its wrapped offset as before.

### Three game views share one pool
The game list can be a carousel, an art grid or a text list (Game List Settings > Game View, stored
as `UI/GameListView`). The pool, selection, signals and default input moved from `VerticalCarousel`
into `GameListView`; each view only lays out its window. `MainScene` builds the grid and list views at
startup as hidden siblings of the scene's carousel node, and `SetGameListView` empties the old view,
shows the new one and points `gameList` at it, so the handler's existing `RefreshGameList` rebinds it
around the current game. Callers select through `SelectIndex(index, animated)`; the old string
`Set("SelectedIndex")` and `Call("UpdateLayout")` calls are gone.

The handler binds `IGameListItem`, which `GameCard` and `GameListRow` implement. A row reports
`ShowsCover = false`, so the text list never decodes covers or requests cover downloads for the rows
it shows; it still gets the installed icon.

`ScrollingGameListView` holds what the grid and list share: cards live in a content node that moves
by the scroll offset, the offset eases toward its target (rate 16), and the selection highlight is a
`SelectionIndicator` hosted in that content node. Scrolling moves highlight and cards together, and
the highlight glides only between items. A jump further than two screens (fuzzy search, random game,
wrapping) snaps the scroll.

Cards are one size per system in the carousel and the grid. `GameListView.SampleCoverAspects` takes
the median shape of the first six real covers bound after a reload (clamped to 0.5-1.6 tall per wide)
and then locks it, so cards settle once on entering a system and never resize while browsing. Each
`GameCard` sizes itself from that frame (`FrameCoverAspect`) and the cover keeps its own shape centred
inside, so a landscape box in a portrait system sits letterboxed in a card the same size as its
neighbours. The carousel caption is a single line with an ellipsis, because a wrapped title made that
card taller; the details panel shows the full name. A card's caption space is reserved whether or not
the caption shows, so a card without a cover is the same size too.

Each loaded cover asks for a card refresh (`RequestCardRefresh`), coalesced to one per frame. A
refresh used to be skipped outright while the list was animating, and a system switch always
animates: the reload is followed by a 0.25 s scroll to the starting game, which is exactly when the
cached covers arrive. Every refresh was dropped and the cards kept their placeholder size (480x521
where SNES should be 480x673) until the next move. A refresh that meets an animation now waits for
it to settle (the carousel tween's `Finished`, or the scroll reaching its target). Refreshes also no
longer emit `ItemFocused`, which had re-run the details panel update for every cover that loaded.
`--ui-capture-game-view=` with the `next-system` capture view reproduces a real switch, and the
capture log lists the distinct card sizes.

Grid: about 2.6 rows fit the view, which gives four columns at 1080p (3 to 8 allowed). Cells follow
the system's card frame, so square Dreamcast boxes and wide SNES boxes both fill their cells. Grid
cards hide the caption (the details panel shows the name); a card with no cover still shows its
title. The d-pad moves in two dimensions, so the A-Z
letter jump on left/right is only in the carousel and the list.

List: rows are sized from the theme's body font, and the selection stays three rows from either edge.

Mouse: clicking a game selects it in every view, and double-clicking the selected game runs the same
action as the play button (`ItemActivated`). Game cards pass mouse events up to the view for this.

### Image decoding runs on worker threads
Covers, the details banner and cover, and screenshot thumbnails were decoded on the main thread
(PNG/JPEG/WebP from buffer), about 5-8 ms each, and a single large cover overran the per-frame budget
on its own. `AsyncImageLoader` decodes (and downscales: covers to 1024 px wide, banners to 1920,
thumbnails to 115) on up to three pool threads; `PumpDecodedImages` creates textures on the main thread
within 4 ms per frame and runs the callbacks. Requests for the same file and width share one decode.

Every callback re-checks its target before applying: a card must still be bound to the same game, and
the details panel must still show the same `currentlySelectedGame`. Screenshot thumbnails are requested
together and appended strictly in order as each becomes ready, so their order matches the old
synchronous load. While a banner decodes, the title text shows in its place.

### Cover decodes are spread across frames
Superseded by the two notes above; the ordering rule below still holds. Cover art used to be decoded
on the main thread at roughly 5ms per entry, budgeted by time per frame.

The queue is drained highest-card-on-screen first rather than oldest-request-first, so the list fills
downward instead of outward from the selected game. That ordering has to happen at drain time, not
request time: the carousel queues entries in child-index order (unrelated to vertical position) and
assigns each child's `Position` *after* flipping `Visible`, so at request time the card has not been
placed yet.

### Cards reveal on attempt, not on success
Cards are built hidden and revealed once their cover load has been *attempted*. Plenty of games have
no art at all, and gating the reveal on success would leave those cards invisible forever.

### Fallback extensions are probed last
The fallback-extension `FileExists` probes run only after the 2d/3d covers have missed. They
previously ran for every entry, including the common case where a 2d cover exists and the result was
thrown away.

---

## Input and focus

### Settings panels are keyed by a sanitised node name
Each platform's settings panel is a child node named after the system's *display* name, and is later
found again by that same name. Godot silently strips characters it reserves in node names — `/`, `:`,
`@`, `"`, `%`, `.`, `$` — so assigning `Name = "SegaMegaDrive/Genesis"` stores
`SegaMegaDriveGenesis`, while `HasNode`/`GetNodeOrNull` given the unstripped string parse the `/` as
a **path separator** and look for a grandchild that does not exist. The panel was therefore built and
then never found: RomM reports Genesis as "Sega Mega Drive/Genesis" and Master System as "Sega Master
System/Mark III", and those two platforms had no reachable settings at all, while every slash-free
platform worked.

`BuildSectionNodeName` strips whitespace and every reserved character, and both the create and the
lookup path go through it. For names without reserved characters it returns exactly what the previous
`Replace(" ", "")` did, so existing panels are unaffected. Do not go back to trimming only spaces,
and do not key these panels on the display name without sanitising it — the system slug would be the
safer key if this ever needs revisiting.

### Footer shortcuts are controller-only
Footer-button actions are consumed only when driven by a controller. In keyboard/mouse mode the
footer buttons are clicked instead, which keeps their bound keys free for fuzzy search and normal
typing — Backspace for the downloads page, Enter for select.

### Manual `Pressed` emission bypasses the disabled gate
Emitting `Pressed` manually, and controller "Select" routing directly, both bypass Godot's
disabled-button gate. The disabled state has to be re-checked by hand at those call sites, e.g. while
an emulator install or download is running.

### A quick-switch fade with nothing to fade back in leaves the list invisible
`BeginQuickSwitchFade` drops `gameList` and `detailsPanel` to alpha 0 and relies on the
`TransitionToSystem` that follows to bring them back. Nothing did when the carousel could not
actually move: `Next`/`Previous` wrapped a single-entry list back to the same index,
`SelectSystemByIndex` hit its `index == currentGameSystemIndex` early return, and the fade was never
reversed. The page looked empty because it was invisible, and re-entering the mode fixed it only
because that path runs a full transition.

Latent for any one-entry list, and collections made it routine — most users have exactly one
Favorites collection.

Fixed at both ends. `Next`/`Previous` return false when there is nothing to move to, so the caller
never starts the fade; and every early return in `SelectSystemByIndex` calls
`CancelQuickSwitchFade`, so a fade can never outlive the transition that was supposed to end it.

### Closing a panel has to hand focus back
`gameList` keeps its own focus for controller navigation, and nothing restored it when the start menu
closed — focus stayed on a button that was no longer visible, so the list ignored input until a click
gave it back. `UpdateMouseFocus` did not rescue it either, since that only runs on mouse motion.

`MainScene` now subscribes to the panel's `Closed` signal rather than restoring focus inside
`ToggleStartMenu`, so it holds however the panel was dismissed — toggle, Back, or a menu action. It
is guarded by `IsAnyMenuOpen` so a panel closing beneath another one does not steal focus from
whatever is still open.

### Focus-follows-mouse
For keyboard/mouse users, whichever focusable widget the cursor moves over takes focus; the nearest
focusable *ancestor* is used, so hovering a settings entry's inner widget still focuses the entry.
The game carousel is handled at list level since it drives its own index-based selection rather than
per-entry focus.

While a modal popup owns the screen, only controls inside it may take mouse focus — otherwise
incidental mouse motion over the UI behind it steals focus from the popup entries and controller
input goes dead.

Disabled controls are skipped during d-pad navigation so focus never parks on something that can't be
actioned.

### Fuzzy search ignores an empty buffer
`Contains("")` matches everything, which would jump to the first game the moment the user backspaces
their query away.

---

## Configuration and paths

### The rename to GillCube moves RomBox installs through a bridge zip
The app was called RomBox up to 1.6.48. It was renamed on 2027-01-01 because other projects already
use that name. Installs move over the way they did in the rename before it (next note): each release
also carries `rombox-windows.zip` and `rombox-linux.zip`, the same build with the executable, console
wrapper and `.pck` renamed back. `LegacyNameMigration` copies them to `gillcube.*`, starts that copy
and deletes the old files, unless a Steam shortcut still starts `rombox.exe`. The migration from
`romm-frontend` is gone; those installs could no longer update themselves anyway.

Godot names the folder behind `user://` after the app, so the files in `app_userdata/RomBox` are
moved too. One of them can be the note of a session whose saves still have to be uploaded.

Steam files controller layouts under the shortcut's name, so FishUI copies them from `rombox` to
`gillcube` when it rewrites the shortcut. It only happens at that moment.

These keep the old name, because another copy, the server or a kit reads them: the friend status and
report notes on RomM, the device name RomM knows, the join key text, `/.well-known/rombox.json`,
`/rombox-recomps/`, `needs_rombox`, the `ROMBOX_*` variables, the marker and backup files in game
folders, and the text that starts a game request. The repository and its web pages also keep their
addresses: GitHub Pages doesn't forward a renamed repository's pages, and every installed copy reads
its port list from there.

### The rename to RomBox moves old installs through a bridge zip
The app shipped as RomM Frontend up to 1.2.2, with files named `romm-frontend.exe`,
`romm-frontend.pck` and `data_romm-frontend_*`. Those installs update by downloading the release
asset whose name contains `romm-frontend-<platform>.zip` (falling back to any `.zip`), extracting it
over the app folder and restarting `romm-frontend.exe` by its full path. Shipping only `rombox.*`
files would leave that restart on the old executable and old `.pck`, which would offer the same
update again forever.

Releases 1.3.0 to 1.6.16 therefore also carried `romm-frontend-windows.zip` and `romm-frontend-linux.zip`:
the same build with the executable, console wrapper and `.pck` renamed back with `7za rn`. The
.NET folder keeps its new name, because Godot finds it by the assembly name stored in the `.pck`.
On start, `LegacyNameMigration` sees the old executable name, copies the executable and `.pck` to
`rombox.*`, starts that copy with the same arguments and quits. The `rombox` copy deletes the old
files over the next few seconds, retrying while the old process exits. Desktop shortcuts to
`romm-frontend.exe` stop working at that point; the Steam shortcut is rewritten by the Steam
integration.

Releases after 1.6.16 carry only the `rombox-*` zips. An install from 1.2.2 or earlier can no longer
update itself: its fallback takes whichever zip is listed first. It has to be updated by hand, with a
fresh download. The migration code stays for anyone who goes through a release up to 1.6.16.

The updater looks for `rombox-<platform>.zip` first and the old name second, and its
restart script starts `rombox.exe` when the extracted files include it. Android keeps its package
id and `Documents/RomM` folder, since changing either orphans installed copies and downloaded games.
The macOS build was unreleased at the rename; `ConfigManager` still moves a `RomM Frontend`
data folder to `RomBox` for test machines.

### Autoload `_Ready` order: AppInstance runs before ConfigManager has loaded
Autoloads become ready in `project.godot` order, and `AppInstance` is first, so in its `_Ready`
every `ConfigManager` value is still unset: `ApplicationRootDirectory` is null and settings hold
their C# defaults. Anything in `AppInstance._Ready` that needs config must be deferred, as
`ApplyDiscreteGpuPreference` is (`CallDeferred` runs after every autoload is ready).

The 1.0.5 "Linux Permissions" startup step broke this rule: it ran `chmod -R a+rwx` on
`ApplicationRootDirectory` synchronously, while that was still null, so it never did anything.
Verified on the laptop: a file set to 600 stayed 600 across a launch. It was removed rather than
fixed, because everything that must be executable is already handled where it is created
(emulator executables after install in `UniversalInstaller`, the bundled 7-Zip before each use, the
updater's own files, extracted ROMs), and running it would have made the whole application
directory world-writable on every start.

### Two kinds of path, two resolution rules
- **App-layout dirs** (downloads, install_scripts, tools, assets) are always derived from the
  executable's own folder and deliberately never persisted, so a build stays relocatable: move it to
  another PC or OS and it recomputes its own paths. Keys baked in by older versions are scrubbed on
  load.
- **User-relocatable dirs** (a user may point these at a separate or larger drive) honour a stored
  override *only if it still exists on disk*, otherwise falling back to the derived default. This
  makes stale absolute paths from a moved folder or a different machine self-heal instead of
  breaking. They are persisted only when they actually differ from the default.

### Runtime directories get a `.gdignore` written at startup
`emulators/`, `saves/`, `downloads/`, `roms/` and `bios/` sit inside the project folder but hold
downloaded data, not Godot resources. Without a `.gdignore` the editor imports all of it — a single
RetroArch install contributed 9,362 PNGs and roughly 8,600 `.slangp`/`.slang`/`.glsl`/`.glslp` shader
files, which Godot tries to parse as its own and reports as load errors. It had generated **10,451**
`.import` files under `emulators/` and a 1.6 GB import cache.

A committed `.gdignore` does not solve this, because those directories are in `.gitignore`: a fresh
clone recreates them on first run and the problem returns. `EnsureRequiredDirectoriesExist` therefore
writes a `.gdignore` into each one at startup, which is self-healing and survives a clone.

`assets/` is deliberately **not** in that list even though its cover and screenshot caches are — the
same directory holds `assets/shaders/*.gdshader`, which the project loads through `res://`. Ignoring
it wholesale would break every background shader. Only the cache subdirectories are ignored.

### Themes merge, they don't replace
`Themes` is rebuilt from the built-ins plus `themes.json`. The built-ins are always present, so a
JSON entry reusing a built-in name retunes that theme and removing the entry reverts it — this way
palettes added in a later version still reach users who already have the file. An unrecognised style
name in `config.cfg` (a hand-edit, or a style removed in a later version) falls back to the first
style so the background still renders. `themes.json` is seeded with the built-in palettes: they are
all redundant overrides at that point, but they document the format.

Anything reading `Themes` must run after `ConfigManager._Ready`, which is what populates it.

---

## Central save store

Every emulator's save directory is replaced by a filesystem link pointing at
`SavesPath/<emulator_slug>/<relative_save_path>`. The emulator is never reconfigured — it writes to
the path it always wrote to and the bytes land in the store.

### Why links instead of emulator configuration
Of the eleven recipes, only ares can be pointed at an arbitrary save directory
(`--setting Paths/Saves=`). flycast, ppsspp and snes9x expose only XDG environment variables, which
are Linux-only — on Windows they anchor to the install directory with no lever at all. The remaining
seven have no redirect mechanism. Links sidestep the question instead of asking ten emulators to
cooperate, and they make reinstall safety structural rather than dependent on `preserve_on_reinstall`
being correct.

### Junctions on Windows, not symlinks
`Directory.CreateSymbolicLink` needs `SeCreateSymbolicLinkPrivilege` — administrator rights or
Developer Mode. The app must stay unzip-and-run, so that is unacceptable. Measured on a stock
non-elevated Windows 11 account with Developer Mode off: `Directory.CreateSymbolicLink` **fails**,
while `mklink /J` **succeeds**. .NET has no junction API, hence shelling out to `cmd /c mklink /J`.
Junctions are directory-only and local-volume-only, which is all this needs. On Linux and macOS
`Directory.CreateSymbolicLink` works unprivileged and is used directly.

Do not "simplify" this back to `CreateSymbolicLink` on Windows. It will work on the developer's
machine (Developer Mode is usually on) and fail for users.

### Saves are pooled, so link at the directory level
Several systems have no per-game save file. PCSX2 and DuckStation use shared `memcards`, Dolphin uses
`User/GC/<region>/Card A`, Azahar uses `user/sdmc` plus `user/nand` — one file or one emulated
filesystem holds many games' saves. Any design that assumes one directory per game is wrong for
exactly the systems users care most about. The save directory is treated as opaque and linked whole;
card contents are never split, merged, or converted.

### ares and Genesis Plus GX disagree about Mega Drive SRAM
Measured on Sonic 3, same ROM, same save. ares writes `<rom basename>.ram`, 512 bytes, one SRAM byte
per byte. Genesis Plus GX writes `<rom basename>.srm`, 604 bytes, each SRAM byte stored in the low
half of a big-endian 16-bit word with `0xFF` in the high half — the 8-bit-SRAM-on-a-16-bit-bus
representation. All 302 of the core's low bytes match ares' first 302 exactly; ares' remaining 210
bytes are `0xFF` erased-state padding, and the core simply stops at the last meaningful byte.

A conversion would be lossless both ways — ares to libretro is trim trailing `0xFF` then emit `FF b`
per byte; libretro to ares is take the odd-indexed bytes then pad — and NES and SMS were measured as
plain renames needing no transform at all (Zelda: both 8192 bytes, exact alignment at offset 0;
Phantasy Star: two differing bytes across the 8188-byte overlap, ares padding the tail to 32768 with
`0xFF`).

**We deliberately do not convert.** Saves stay per-emulator and are tagged with the emulator on
upload, so both versions coexist on the server without contaminating each other. A user who wants a
save that also works in RomM's browser player picks the RetroArch entry for that system, which is one
dropdown and no magic. Conversion would have bought only the rare deliberate act of switching
emulator, in exchange for a permanent lossy-transform surface, a per-system format table, and an
unverifiable guess: the padded size when writing *into* ares is not derivable, since ares wrote 512
bytes for Sonic 3, 8192 for Zelda, but 32768 for Phantasy Star where the core writes 8188.

The measurements are recorded here so this can be revisited without redoing the work. The known cost
of not converting is that switching a system's emulator makes existing saves appear to vanish; the
netplay design already flags warning on that switch as the minimum mitigation.

### RetroArch must not compress save files
`save_file_compression` makes RetroArch write SRAM as a **zip archive** still named `.srm`. Anything
reading these files — save sync, or the conversion above — would be parsing a zip header as save
data. Both compression keys are pinned off in the shipped `retroarch.cfg`. `config_save_on_exit` is
pinned off for a different reason: RetroArch rewrites relative directory paths as absolute ones on
exit, which would break the portable install the first time it closed.

### A save directory's children must each be one game's save
`SyncAfterExit` treats every top-level entry of a save directory as a single game's save unit: files
upload directly, directories are zipped as `<name>.folder.zip`. That is correct for file-shaped saves
and for PPSSPP, where one directory genuinely is one game's PSP save.

It was wrong for ares, whose `relative_save_path` was `saves` — a directory whose children are
*per-system* folders holding many games each. Playing one Mega Drive game uploaded every Mega Drive
save under that game's `rom_id`, and the download path extracts over the whole directory, so a stale
bundle could overwrite other games' saves. `relative_save_path` is now keyed per system
(`saves/Famicom`, `saves/Mega Drive`, …) so the children are individual `.ram` files. When adding a
recipe, check what the save directory's immediate children actually are.

### `sync_include` is an allowlist, and preservation is separate from syncing
Some save directories hold far more than saves. flycast's `data` holds the Dreamcast and Naomi BIOS
images, a shader cache and a boxart cache alongside the VMU files — measured at 7.1 MB per sync of
which 6.6 MB (92%) was firmware and caches being uploaded to RomM as save data. `sync_include` is a
glob **allowlist** applied to each top-level item, deliberately not a denylist: a file the recipe
does not name is never uploaded, so a new file appearing in a future emulator release cannot silently
start syncing.

Omitting `sync_include` means "sync everything" and is the default; an empty list means sync nothing.

### Dot-prefixed save items are the emulator's, never a game's
A netplay client in RetroArch does not write to the normal save path. It redirects SRAM into
`<savefile_directory>/.netplay/`, so the joining player's own save is not overwritten by the host's
state. Measured by joining a local session: the host wrote
`saves/Pokemon - Emerald Version (USA, Europe).srm`, the client wrote
`saves/.netplay/Pokemon - Emerald Version (USA, Europe).srm`.

RetroArch declares no `sync_include`, which means "sync everything", so `SyncAfterExit` would have
treated `.netplay` as one game's save unit and uploaded it to RomM as `.netplay.folder.zip` under
whatever game was being played — once per session, for every joining player.

`ShouldSyncSaveItem` now rejects any item whose name starts with `.` before the allowlist is
consulted. This is deliberately a rule in code rather than a `sync_include` entry per recipe.
`sync_include` is an allowlist, so covering RetroArch that way means enumerating every save extension
across 41 systems and 44 cores; a single omission silently stops a real save from syncing, which is a
worse failure than the one being fixed. The saves directory of this install already holds both `.srm`
and `.sav` for the same game, which is how little the extension set can be trusted. A per-recipe
allowlist for RetroArch should be built empirically, one system at a time, as each is verified.

### `sync_save_path` narrows the sync scope without narrowing the link scope
`relative_save_path` answers two questions at once: what gets linked into the store and preserved
across reinstall, and what save-sync walks. Those are not always the same directory. azahar is the
case that forces them apart — 3DS game saves live at
`sdmc/Nintendo 3DS/<id0>/<id1>/title/00040000/<title id>/`, six levels down, while the directories
above it hold the emulated NAND (tickets, system config, Mii), an applet extdata tree and a photo
cache. Syncing from the top uploaded all of it under one game's `rom_id`.

`sync_save_path` is consulted by `SaveSyncManager` only, and supports `*`/`?` segments expanded
against the filesystem, so the two 32-hex emulated-SD ids do not have to be hardcoded — they are all
zeros on a default install but not guaranteed to be. `relative_save_path` is unchanged, so `user/nand`
and `user/sdmc` are still linked into the store and still survive a reinstall; only the *sync* scope
narrows. When the field is absent, `relative_save_path` is used exactly as before.

With the scope correct, the per-game unit falls out for free: the children of `title/00040000` are
per-title directories, so the existing modified-item detection uploads only the game just played, with
no need to map a ROM to its title id.

### Re-keying a save path splits an existing link
Narrowing `relative_save_path` from a parent to its children strands the old link: the new paths sit
*inside* it, so linking them would point a directory at itself, and `ClearDirectoryPreservingPaths`
would delete the parent link on reinstall because a link is checked before the
ancestor-of-preserved-path case. `ReplaceLinkedAncestorsWithRealDirectories` runs before linking and
converts any linked ancestor back into a real directory — safe because deleting a link never touches
the contents, which already live in the store.

### The store is keyed by emulator, not by system
`saves/<emulator_slug>/…` deliberately does **not** share saves between two emulators that run the
same system, because their save formats differ. This means switching emulator still does not carry
saves across; that has to be opted into per verified-compatible pair, not enabled blindly.

### Two builds of one emulator can share a store with `shares_saves_with`
The store stays keyed by emulator. `shares_saves_with` is the opt-in for a verified-compatible
pair, and so far the only pair is two builds of the same emulator: Linux runs either Xenia's native
AppImage (`xenia`) or its Windows release through Proton (`xenia_proton`). The second names the
first. `SaveStore` links its save paths into the first's store folder, `SaveSyncManager` tags and
filters RomM saves with the first's name, and the emulator-switch warning skips the pair. Each build
keeps its own install folder and config, because the code that finds an install assumes the folder
is named after the recipe.

### Xenia's saves sync from the signed-in profile's folder
Xenia Canary keeps everything under `content/`: saves at `<XUID>/<title id>/00000001/<save>/` with a
header at `<XUID>/<title id>/Headers/00000001/<save>.header`, the profile itself at
`<XUID>/FFFE07D1/00010000/<XUID>/Account`, and DLC and title updates under `0000000000000000/`.
`sync_save_path` is `content/{xenia_profile}`, which resolves to the XUID in
`[Profiles] logged_profile_slot_0_xuid`, so each top-level item is one game's title folder (saves
and headers together). `sync_include` allows 8-character names whose first byte is an ASCII digit
or capital letter (`3???????`, `4???????`, `5???????`). Publisher codes are made of those, and that
leaves out the dashboard's `FFFE07D1`, which holds the account file and achievement GPDs.

With no profile, Xenia shows a "create a profile" dialog before anything runs, and has no cvar to
skip it. Before each launch `XeniaProfile.EnsureSignedIn` keeps a slot-0 XUID that names an existing
profile. Failing that it picks an existing profile, and failing that it writes one. The account
file is Xenia's own format: an HMAC-SHA1 (retail XeKeys key 0x19) of an 8-byte confounder plus the
0x17C-byte `X_XAMACCOUNTINFO`, then that body RC4-encrypted with a key derived from the hash. A new
Xenia profile has every field zero except the UTF-16BE gamertag. The XUID GillCube writes is fixed,
`E030000052424F58`, inside the range Xenia generates (`0xE03 << 52`, low 31 bits). Every device
running GillCube then makes the same profile. Checked on 2026-12-09 against Xenia `47c5fe5`: Xenia
logged `Loaded <gamertag> (GUID: E030000052424F58) to slot 0`.

A save header records the XUID that made it, as a big-endian u64 at offset 0x371. A save made under
another XUID still loads, but a game listing saves can carry the old XUID and resolve the old
folder. After the pre-launch download, `ClaimSaveHeaders` rewrites that field to the signed-in XUID
the way Xenia's own content install does, and restores each header's write time so the change does
not count as new progress.

### Converted saves come from RomM 5.5, only when this emulator has none there
RomM 5.5 (sigil) converts a stored save into the files one core reads:
`GET /api/saves/{id}/content?core=<layout>` returns one file named by `X-Save-Path`, or a zip of
several. `GET /api/saves/layouts?platform=<slug>` lists the layouts. Most need nothing more. The
ones with `profiles` or `needs_existing` need extra parameters, so GillCube leaves them out.
RetroArch takes its selected core's layout when RomM has one without `options`, else `libretro`.

A standalone emulator takes `<name>_standalone`, such as `mgba_standalone`. RomM uses the plain name
for `melonds`, `duckstation` and, from 5.6, `gopher64`. Where RomM lists both, such as `pcsx2` and
`pcsx2_standalone`, the plain name is the RetroArch core's, so it only counts when the other is
missing. A layout RomM doesn't list is never asked for: RomM 5.5.2 answers an unknown `core` with
the `libretro` file.

A standalone layout with `options` is used when GillCube itself fixes every option that has a default
(a `hidden` setting in the emulator's meta.json). It sends the value as `option=<key>:<value>`. That
is DuckStation's `Card1Type`. Flycast stays out. DuckStation names a card after its
own game database's title, so a converted card is only found when the ROM's file name matches it.

`X-Save-Path` and zip paths can start at a folder above the saves directory: `memcards/`, `saves/`,
`PSP/SAVEDATA/` or `sdmc/Nintendo 3DS/<zeros>/<zeros>/title/`. GillCube lines such a path up with the
saves directory's own folders and leaves out what leads elsewhere, such as 3DS extdata, which it
doesn't sync. RomM converts saves for the `3ds` platform and answers 400 for `new-nintendo-3ds`.

A folder save (PSP, 3DS) is written whole or not at all. If any of the emulator's saves folders holds
a file of it already, nothing is written, because mixed files make a broken save.

PCSX2 and Dolphin have a rule in their meta.json (`converted_saves`). RomM counts every card of
`pcsx2_standalone` as shared by all games and answers 400 `SHARED_CONTAINER`. The core's layout
`pcsx2` with `pcsx2_shared_memory_cards:disabled` gives a whole 8 MB card with this game's saves,
which PCSX2 opens as a file card under the name GillCube sets, `RomM_{game_id}.ps2`. Dolphin is asked
for GCI files (`SlotA:8`), Dolphin's default and the only GameCube saves GillCube syncs. Checked on
2026-12-31 against RomM 5.5.2: the save files in two converted PS2 cards matched the originals.

RomM can't convert the PSP saves GillCube uploads: `<name>.folder.zip` leaves out the folder it was
made from, and 5.5.2 answers `NO_TARGET`. PPSSPP and RetroArch's PPSSPP core keep the same files, so
GillCube places those itself, on any RomM version. RetroArch's upload is the whole `PSP` folder with
every game's saves. GillCube takes only the folders that start with this game's `title_id`, or all of
them when they share one id. RomM's id can belong to another release: it gives `ULJM05500` for a
Monster Hunter Freedom Unite that saves under `ULUS10391`. So when no folder has that id, GillCube
compares the title in each save's `PARAM.SFO` with the game's name. Only an exact title counts, apart
from case, punctuation and bracketed tags, because a looser match would mix up Monster Hunter Freedom
with its sequel. When no id or two ids have the title, nothing is written and the feed says so, once
per game until GillCube closes.

Azahar's two id folders are always zeros, so its `sync_save_path` names them outright. A save can
then arrive before Azahar's first start.

The conversion runs before launch only when no server save belongs to this emulator, untagged ones
included: those are pre-tagging data that downloads as it is. It takes the newest save tagged with
another emulator and never replaces a file already on the device, because the local file may be
the player's own progress. The converted file is written before the pre-launch snapshot, so it
uploads under this emulator's name only once the player saves over it. Checked on 2026-12-09 against
RomM 5.5.2: RetroArch's Pokémon Emerald `.srm` came back as a 131072-byte `.sav` named after the ROM
for `mgba_standalone`, with no hash recalculation needed.

### A recomp's Windows and Linux builds share one save on RomM
A recipe's `sync` rule turns on save sync for that recomp. The save is tagged `recomp-<id>` and sits in
the slot `<id>.folder.zip`. The Linux build is listed as `<id>-linux`, so GillCube leaves that ending off
in the tag, the slot and the zip. Both recipes need the same `include` and the same paths below their
`folder`. Checked on 2026-12-31 with reGH2 on RomM 5.5.2 and two test copies, the second one also under
the Linux id on Windows: the save arrived, changed, came back, and a change on both sides kept the newer
one with the other in RomM's history. A real Linux build hasn't synced yet.

### RomM 5.5 changes that GillCube depends on
- Uploads without a `slot` still overwrite the save with the same name. Only slotted saves were
  moved into channels by migration `0161_save_channels`, and a save a channel holds returns 409.
  GillCube never sends a slot.
- `POST /api/sync/sessions/{id}/complete` returns 403 for `play_sessions` without
  `roms.user.write`. `CompleteSyncAsync` then completes the session without them.
- Arcade folders named `mame`, `mame-advmame`, `fbneo` or `fba`, or after a board such as `naomi`
  or `atomiswave`, become platforms of those slugs. The retired `cps1`/`cps2`/`cps3`/`model1`/
  `system16`/`system32` slugs fold into `arcade`.
- `with_provider_metadata=false` drops each provider's raw metadata from `GET /api/roms`, about a
  third of a page's bytes on 2026-12-09 (1.62 MB down to 1.08 MB for 100 GBA games). Older servers
  ignore the parameter.

### Untagged server saves are skipped once the emulator has its own
Uploads carry an `emulator` tag, and downloads are filtered by it, but saves uploaded before tagging
have none and were accepted by every emulator so they would keep syncing. On the laptop that pulled
Emerald's `.sav` (save #25, 131088 bytes: mGBA's SRAM plus its 16-byte RTC footer, from July) into
RetroArch's store beside RetroArch's own tagged `.srm` (#68). RetroArch never reads it, so it sat
there as a second, stale save.

`SyncBeforeLaunch` now skips untagged saves for a game when the server already holds a save tagged
with the mapped emulator. Tagging came later than every untagged save, so a tagged one is always
the newer copy. With no tagged save, untagged ones still download: that is the pre-tagging data the
player may need, and for many emulators it is in the right format. Skipped saves never enter
`emulatorScopedServerSaveIds`, so negotiation cannot download them either. Files already downloaded
before this change are left in place.

### A save list that can't be read stops the sync

`GetSavesAsync` returns an array, which is empty when the game has no saves. Anything else means RomM
could not be asked. GillCube once took that for an empty list and told RomM's sync that the device had
no saves. RomM offered its own copy, which replaced a newer local save. Now the start leaves the
device's saves alone, the feed says so, and an upload waits for the next try.

### The pre-launch file snapshot is taken even when sync fails
`SyncAfterExit` uploads the files whose write time moved past the snapshot `SyncBeforeLaunch` takes.
The snapshot used to be the last step of `SyncBeforeLaunch`, so a failed device lookup returned
before it. On 2026-10-17 the server timed out during that lookup, and after the game closed every
file in RetroArch's shared `saves/` folder was queued as Pokémon Emerald's save, Super Mario
All-Stars' `.srm` included. The server was also refusing uploads, so nothing reached it.

The snapshot now runs in a `finally` around the negotiation. When none exists at exit (the server
was skipped at launch, for example), a file counts as changed only if its write time is after the
session started.

### Recursive delete must not be trusted around junctions
On Windows, `Directory.Delete(path, recursive: true)` on a tree containing a junction throws
`UnauthorizedAccessException` and leaves the tree in place. .NET calls `DeleteVolumeMountPoint` on
any `IO_REPARSE_TAG_MOUNT_POINT` entry; that fails for a plain directory junction and the recorded
error is thrown even though the junction itself is then removed successfully. It does not delete
through the junction, so saves are not destroyed — but the delete fails, which would have silently
broken uninstall and reinstall. `SaveStore.DeleteDirectoryTreeWithoutFollowingLinks` removes links
explicitly before recursing; `ClearDirectoryPreservingPaths` uses it and also short-circuits on any
link it meets before considering whether to recurse.

`Directory.GetDirectories(path, "*", SearchOption.AllDirectories)` *does* follow junctions —
`AttributesToSkip` only covers Hidden and System, and a junction is neither. `CopyDirectoryRecursively`
therefore walks one level at a time and skips links, otherwise a reinstall would copy the entire
store back into the emulator directory.

### Migration is refused rather than guessed
Linking a directory that already holds real saves moves it into the store first
(`Directory.Move`, falling back to copy-then-delete when the store is on another volume, which
`Directory.Move` rejects with `IOException`). If the store *already* holds data for that path and the
install directory has its own, the two are not merged — nothing is moved, the directory stays
unlinked, and the conflict is logged. Guessing which copy wins is how save data gets lost.

Failure anywhere in this path is non-fatal by design: the directory is left as it was, a line is
logged, and the emulator launches with saves in the old location.

---

## Collections

### Collections are projected into `GameSystem` with negative ids
A RomM collection becomes a `GameSystem` carrying `IsCollection = true` and a synthetic **negative**
`Id`, with its games registered in `gameCache` under that id. Real platform ids from RomM are always
positive, so the two can never collide and `systemId < 0` is a reliable test for "this is a
projection, not a platform".

Doing it this way means `SystemCarousel.Populate`, the game grid, the card pool and the art pipeline
all work on collections unchanged — the carousel takes a `List<GameSystem>` and does not care where
the entries came from.

`Project` clears existing negative-id entries before rebuilding, so it is idempotent and self-heals
if a stale projection ever reached `games.cache`.

### A collection is a view, never a re-homing
Games in a collection are the **same `Game` objects** already in `gameCache`, so each one keeps the
`System` it was given at cache build. `LaunchEmulatorWithGame` reads `game.System.Slug`, not the
carousel selection, so a game launched from a collection still resolves its real platform's emulator.

This is load-bearing and easy to break. `OnRefreshCurrentSystemGamesPressed` assigns
`game.System = currentSystem` to every game it fetches; running it while a collection is selected
would re-home the whole collection onto a synthetic system with no emulator and break launching for
those games everywhere, not just on that page. It now returns early on a collection, as does
`OnSelectBiosMenuPressed` — BIOS and preferred-emulator are per-platform concepts with no meaning
here.

### The start menu's emulator actions follow the game, not the carousel
`GetCurrentPlatformSystem` resolves the selected game's own `System` first and only falls back to the
carousel entry. Every emulator action in the start menu — launch, install, update, uninstall — goes
through it, so the buttons name the emulator that would actually run the highlighted game.

It used to read the carousel system's slug directly. That was already slightly wrong (the menu
described the system rather than the selection) and became outright broken with collections: a
collection's slug maps to no emulator, so `GetMappedEmulator` returned empty and every emulator
button went permanently dead on a collection page.

The fallback returns null rather than the carousel entry when that entry is a collection, so a
collection with no selected game disables the actions instead of resolving to nonsense.
`OnLaunchEmulatorPressed` needs the `GameSystem` itself, not just the emulator name, which is why the
helper returns the system and `GetCurrentEmulator` is layered on top rather than the other way round.

### Collections bypass the emulator filter, and are not cached
`GetCache` filters out systems with no mapped-and-installed emulator unless `ShowAllSystems` is set.
A collection has no emulator by definition, so the collections branch returns before that filter
rather than being exempted inside it.

They are also fetched fresh on every load rather than written to `systems.cache`. Smart collections
are evaluated server-side from `filter_criteria` and change without the client doing anything, so a
cached copy would go stale invisibly. The cost is one extra request per launch.

Virtual collections need their own type. `VirtualCollectionSchema.id` is a **string** where the other
two are integers, so deserialising them into `Collection` would fail on the id alone. `Project` takes
both lists and normalises them into one internal shape whose `SourceId` is a string, which is safe
because the synthetic system id is assigned by the projection and never derived from the source id —
the source id only reaches the slug.

Ordering is favourites, then real collections, then virtual ones grouped by `type`. Virtual
collections sort last deliberately: they are auto-generated per genre, franchise and publisher, so
there can be a great many of them and they would otherwise bury the collections a user actually
curated.

## Image loading

Images are loaded by sniffing magic bytes (PNG/JPEG/WebP) rather than trusting the file extension, so
a mislabeled file (a PNG saved as `.jpg`) still decodes. A missing, unreadable, or undecodable file
returns null silently — callers treat "no image" as normal, not an error worth logging.

Card height is computed manually from the aspect ratio against a fixed width so the container knows
exactly how tall each image will be. `ICarouselItem` exists so the carousel can ask an item for its
artwork aspect; it previously detected this with `child is TextureRect`, which silently stopped
working the moment entries gained a wrapper node — every item then fell back to its existing height.
The reported aspect covers the whole card, not just the cover: the carousel sets the card's width and
derives height from it, so padding and the caption strip must be included or the cover gets
letterboxed by exactly the space they occupy.

---

## Signals and scene lifetime

### An autoload signal outlives the scene, and one dead subscriber silences every later one

`DownloadManager`, `EmulatorManager`, `AssetManager`, `NetplayLobby` and `AppUpdater` are autoloads and
live for the whole process. The scene does not: `CacheManager` sends the app back through
`loading_screen.tscn` to `main_scene.tscn`, so every game-list refresh frees the main scene and builds
a new one. Each `+=` the old scene made is still in the autoload's invocation list, and the delegate
holds the freed object alive.

Godot's C# dispatch calls **one multicast delegate** — the generated
`RaiseGodotClassSignalCallbacks` does `backing_X?.Invoke(...)`. A .NET multicast invoke is not
fault-isolated: the first handler that throws unwinds the whole call and every subscriber after it in
the list never runs. The bridge catches the exception at the boundary and logs it, so the app keeps
running and nothing announces that the rest of the handlers were skipped.

That is what emptied the downloads page. A stale `DownloadProgressUI` belonging to a previous scene
threw on `downloadsVBox.AddChild`, and because it had subscribed first, the *live*
`DownloadProgressUI` was never reached:

```
ERROR: System.ObjectDisposedException: Cannot access a disposed object.
Object name: 'Godot.VBoxContainer'.
   at Godot.Node.AddChild(...)
   at DownloadProgressUI.OnDownloadProgressUpdated(...) DownloadProgressUI.cs:line 112
   at DownloadManager.RaiseGodotClassSignalCallbacks(...)
```

One session's log held 9,275 copies of it — one per emitting frame — plus the same failure in
`MainScene.OnEmulatorInstallationCompleted` and three `MainSceneGameListHandler` methods. The symptom
is deliberately misleading: the transfer itself runs to completion and logs healthy progress the whole
time, so the download looks fine while the page that should show it stays blank. Reading the source
proves nothing either, because the live object's wiring is correct — the bug is an *extra* subscriber
that no longer exists on screen. The tell is only in the log.

So every subscription a scene makes to an autoload signal is undone when the scene leaves the tree:
`DownloadProgressUI._ExitTree`, `MainScene._ExitTree`, and a `Detach()` on each handler that subscribes
in its own constructor or `Initialise()`. The handlers are plain C# objects with no tree callback of
their own, which is why `MainScene` has to call them. Subscriptions to nodes *inside* the same scene
(`lobbyActionButton.Pressed`, `cancelDownloadButton.Pressed`) need none of this — they are freed
together.

Keep the `+=` and `-=` counts equal per file; that grep is the whole invariant.

---

## Downloads

### Asset downloads land under a temporary name and are tracked while in flight
`AssetManager` decides what to fetch with `File.Exists`, and de-duplicated by game only while that
game's items were still queued. A worker dequeuing the last item dropped the game from the pending
map before its download finished, so a second `RequestGameAssets` for the same game in that window
queued the same file again. Two workers then opened one path with `FileShare.None`, and the loser
logged "The process cannot access the file ... covers_3d/493.png because it is being used by
another process" (seen on the Linux laptop). Paths are now held in `inFlightAssetPaths` from dequeue
until the download returns, and requests for them are dropped.

`DownloadAssetAsync` also wrote straight to the final name. An interrupted download left a truncated
image that `File.Exists` then accepted forever, so that cover never loaded. It now writes
`<name>.<guid>.part` and renames it over the target only when the body is complete, deleting the
partial file on any failure. Save sync downloads through the same method, so a cut-off save can no
longer be copied into the save store either.

### Downloads deliberately bypass Godot's `HttpRequest`

`HttpRequest` counts bytes in **32-bit ints** — `SafeNumeric<int> downloaded` and `int body_len` in
`scene/main/http_request.h`. The C# binding surfaces both as `long`, so the truncation is invisible
from this side and inspecting our own types proves nothing. Anything over 4 GiB is reported wrong: a
5,952,572,572-byte ROM arrived as `GetBodySize() == 1657605276`, exactly 2^32 short, and
`GetDownloadedBytes()` went negative past 2 GiB before wrapping back through zero.

The transfer itself still *completed*, because both counters wrap congruently and Godot's
`downloaded == body_len` equality holds again at the true end. Only the reported numbers lied — which
made a working three-minute download look like a bar pinned at 100% forever. Do not "simplify" this
back onto `HttpRequest`; the ceiling is in the engine and cannot be raised from C#.

`DownloadManager` therefore streams through `System.Net.Http.HttpClient`, where `Content-Length` is a
`long?` and the counters are `long`. Its `Timeout` **must** stay `InfiniteTimeSpan`: the default is
100 seconds and covers the whole response including the body, which would silently kill any download
longer than that.

### Progress crosses the thread boundary through `_Process`

The transfer runs on a task thread and publishes progress with `Interlocked.Exchange`; `_Process`
reads it back with `Interlocked.Read` and is the only place that emits `DownloadProgressUpdated` or
touches a node. Godot signals and UI must be driven from the main thread, so completion is a
`Volatile.Write` flag that `_Process` notices, never a callback invoked from the worker.

### A signal per chunk is what made the updater slow, not the network
`AppUpdater` read the release zip in 8 KB chunks and fired
`CallDeferred(EmitSignal, UpdateDownloadProgress, …)` on **every one of them**. For the 87 MB v1.0.14
release that is 11,097 marshalled main-thread calls, each one re-rendering a progress bar and
re-setting a label, queued onto the same thread that is trying to draw at 60 fps.

The network was never the constraint: the same asset pulls in **1.0 s at 89 MB/s** measured with
curl on this machine. The download was starved by its own progress reporting.

The fix is the pattern the note above already describes — the worker publishes bytes with
`Interlocked.Exchange`, `_Process` emits at most once per frame, and the buffer matches
`DownloadManager` at 1 MB. That turns ~11,000 emissions into at most one per frame, and 11,097 reads
into 87. `_Process` also skips emitting when the value has not changed, so an idle updater costs
nothing.

### Installer downloads reach the downloads page as external transfers
`UniversalInstaller` does its own HTTP (see above) and so never appeared on the downloads page —
emulator installs emitted only `EmulatorInstallationCompleted`, with no progress at all. That was
tolerable when an install was a single archive; it stopped being tolerable when RetroArch grew a
227 MB cores bundle on top of its own download.

`DownloadManager.BeginExternalTransfer` / `ReportExternalTransferProgress` / `CompleteExternalTransfer`
let a transfer the manager does not own publish through the *existing* `DownloadProgressUpdated` and
`DownloadCompleted` signals, so `DownloadProgressUI` needed no changes at the time — phase reporting was
added later, and is covered below. They are held in a
`ConcurrentDictionary` rather than the plain `List` used for game downloads, because the installer
resumes on a task thread after its awaits and would otherwise mutate that list while `_Process`
iterates it. Reads still happen only in `_Process`, so the threading rule above is unchanged.

A missing `Content-Length` reports a total of 0, which `DownloadProgressDisplay.ApplyTo` already turns
into an indeterminate bar, so no extra guard is needed at the call site.

Every transfer the user starts or waits on now reports: ROMs and firmware through `DownloadManager`
directly, the emulator archive and cores bundle through `UniversalInstaller`, save sync through
`RomMAPI`, and the app update through `AppUpdater`.

### A download entry lives as long as the operation, not as long as the transfer

`DownloadProgressUI` frees an entry when it sees `DownloadCompleted`, and `HandleDownloadFinished`
emitted that the instant the last byte landed. `MainSceneDownloadHandler` set the entry's status to
`Extracting...` one line earlier, so the label was overwritten by a `QueueFree` in the same frame. The
page never showed extraction at all — a multi-gigabyte ROM spent its longest phase with nothing on
screen, which reads as a download that finished and then did nothing.

A caller that keeps working after the bytes arrive now declares that up front —
`DownloadFile(..., callerClosesEntry: true)` — and closes the entry itself with
`CloseDeferredDownload(fileName, succeeded)` once the work is really done, publishing phase text with
`ReportDownloadStage` in between. The manager holds that file's game id in `gameIdsAwaitingCallerClose`
for the duration, so `IsDownloadingGame` keeps reporting true through extraction and the action button
stays `Downloading...` until the ROM exists, instead of flicking back to `Download` mid-extract.

A *failed* transfer never defers — there is no second phase to wait for, so it emits `DownloadCompleted`
immediately and the entry clears.

### The stage text has to outrank the byte counter, not race it

Progress and stage land on the same entry, and `_Process` re-emits progress every frame. A status label
written once by the extraction step is overwritten on the very next frame by
`Downloading... 4.1 GB / 4.1 GB`. `DownloadEntryUI` therefore holds the stage as *state*: while one is
set, `UpdateProgress` returns without touching the label and the bar stays indeterminate; clearing it
(an empty string) hands the entry back to the byte counter. That is what lets one entry alternate
download → extract → download extras → extract without the phases fighting each other.

External transfers carry the stage on the transfer object and publish it from `_Process` only when it
changes. The thread rule is unchanged: the installer runs on a task thread and only ever writes the
field.

### An install is one entry, not one entry per file it fetches

`UniversalInstaller.Install` opened a fresh external transfer per download, so installing RetroArch
produced an entry for the archive that vanished, then a separate entry for the cores bundle, with both
extractions invisible in between. It now opens **one** transfer named after the emulator for the whole
install and reports stages through it, so an install or an update is a single entry from
`Finding the latest release...` through `Extracting...` to `Finishing the install...`.
`EnsureCoreInstalled` does the same for an on-demand core. Emulator updates need no separate handling
because `OnUpdateEmulatorPressed` runs the same `InstallEmulator` path.

`DownloadFileAsync` keeps its public shape for callers that genuinely are one file
(`VirtualPadDriverInstaller`); the shared body moved to `DownloadIntoTransferAsync`, which reports into
a transfer someone else owns and zeroes its byte counts first, so a second phase does not begin pinned
at the previous phase's total.

### Entry names are only filenames some of the time

The entry label ran every name through `String.GetBaseName()`, which strips whatever follows the last
dot. That is right for the ROM temp file (`Sonic (USA).chd.zip` → `Sonic (USA).chd`) and wrong for every
display name that is not a filename — the app updater's `Update 1.0.14` rendered as `Update 1.0`.
`DownloadProgressDisplay.DescribeEntryName` strips only the suffixes the downloader itself appends,
`.zip` and `.archive`, and leaves everything else intact.

### Box art is the one download deliberately kept off the page
`RomMAPI.DownloadAssetAsync` serves both save sync and `AssetManager`'s cover art, and reports
progress **only when given a `displayName`**. Save sync passes one; `AssetManager` does not, so art
stays silent.

That asymmetry is the point. The asset queue runs two workers continuously while the user browses and
fetches a cover for nearly every game they scroll past — hundreds of small files, each finishing in
well under a second. Listing them would flood the downloads page with entries appearing and vanishing
faster than they can be read, and bury the ROM or emulator install the page exists to show. Opting in
by name means a new caller is silent until someone decides it is worth showing, rather than the
reverse.

### `HttpClient` needs an infinite timeout for large transfers
`HttpClient.Timeout` covers the whole operation, body included, even with
`HttpCompletionOption.ResponseHeadersRead`. The default 100 s therefore aborts any download slower
than roughly 2.3 MB/s once it passes ~227 MB — which the RetroArch cores bundle does exactly.
`DownloadManager` already set `Timeout.InfiniteTimeSpan`; `UniversalInstaller` and `AppUpdater` did
not, and now do. Cancellation is the `CancellationTokenSource`'s job, not the timeout's.

### Extraction runs off the main thread

7-Zip is spawned inside `Task.Run`, and the UI work that follows returns to the main thread via
`Callable.From(...).CallDeferred()`. It previously ran inline through `OS.Execute`, which is
synchronous: the whole app froze for the length of the extraction — imperceptible on a small ROM,
minutes on a multi-gigabyte one, where it looked like a download that reached the end and hung.
`System.Diagnostics.Process` is used rather than `OS.Execute` so the off-thread call is plainly safe.

### Active downloads are tracked by game id, not filename

The registry key is `destinationFilePath.GetFile()`, and the destination is
`game.Files[0].FileName + ".zip"` — so the key carries a `.zip` suffix the ROM's own filename does
not. `IsDownloading(game.Files[0].FileName)` therefore never matched, which left the details-panel
progress bar hidden and the action button never reading "Downloading...". Callers use
`IsDownloadingGame(id)`, which compares the id the download was registered under and so cannot drift
from the destination naming scheme.

### A non-positive download total must never reach a `ProgressBar`

`Content-Length` is absent on chunked responses, and `DownloadProgressDisplay` is the single place
that decides what to do about that. Feeding a non-positive total into a `ProgressBar` produces a bar
that reads **full**: `Range::set_max` clamps the new max up to the min (`MAX(p_max, min)`), so
`MaxValue = -1` silently becomes 0, and `get_as_ratio()` then hits its divide-by-zero guard and
returns `1.0`. No error, no warning, at either step. The helper switches the bar to `Indeterminate`
instead, and also treats `current > total` as unknown so that a bad total can never pin the bar.

Both progress consumers go through that helper. They used to clamp differently — the details panel
assigned `MaxValue`/`Value` raw, the downloads page used `total > 0 ? ... : 0` — and two UIs
disagreeing about a single download is far harder to diagnose than either one being wrong alone.

The preferred total is RomM's `fs_size_bytes`, passed into `DownloadFile` and trusted ahead of the
response header.

---

## Input layer

Findings from the Phase 0 spike (`scripts/autoloads/InputLayerSpike.cs`, throwaway). Measured on
Windows 11, Godot 4.6.3 mono, ViGEmBus 1.22.0, against an Xbox Series X pad
(GUID `0300fa675e040000ff02000000007801`). Anything not measured is marked as such.

### Godot keeps polling joypads while its window is unfocused

**Measured, and it contradicts the obvious prediction.** This is the finding the whole reader design
hangs on, because during an emulator session the frontend is unfocused by definition.

Godot 4.6 no longer has a Windows joypad backend of its own — `platform/windows/joypad_windows.cpp`
is gone and joypad handling lives in `drivers/sdl/joypad_sdl.cpp`. Its `initialize()` sets only
`SDL_HINT_JOYSTICK_THREAD` and `SDL_HINT_NO_SIGNAL_HANDLERS`, *not*
`SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS`, whose SDL default is off. That predicts background
input should be dead. It is not.

With the window unfocused, Godot's read tracked a direct `XInputGetState` reference channel exactly
(`godot 0x0001` against `xinput [0x0001,...]`). The likely reason is that SDL's background-event
suppression is a *window focus* rule, and Godot initializes SDL for joysticks only without an SDL
window, so the check never applies. That explanation is inferred; the behaviour is measured.

Consequence: `IPhysicalPadReader` can poll Godot `Input` on the frame loop. A bundled SDL2 on a
background thread is **not** required for correctness. Do not add one without re-measuring this.

The same finding has a second consequence that has nothing to do with virtual pads: a Godot app
keeps receiving joypad input while in the background, so the frontend will navigate its own UI from
a pad the user is holding for something else. See "UI input must be gated on session state" below.

### The virtual pad's GUID name CRC is not stable

Two ViGEm pads created by two frontend instances reported different GUIDs:

```
0300 ba66 5e04 0000 8e02 0000 1401 7801
0300 7ba6 5e04 0000 8e02 0000 1401 7801
     ^^^^ differs
```

SDL embeds a CRC-16 of the device name in bytes 2-3, and it varies between two otherwise identical
virtual pads. **Vendor `5e04`, product `8e02` and version `1401` are stable; the name CRC is not.**

The name is useless for identification too — Godot calls both the physical Series X pad and the
virtual pad `"XInput Controller"`. Any filtering that matched on name would have silently failed.

A product-ID match still cannot be authoritative on its own, because a genuine Xbox 360 pad also
presents `028E`. The reliable method is the one the spike uses: snapshot the joypad set before
creating virtual pads and treat anything new as ours. Use the GUID fields only as a cross-check.

### `IXbox360Controller.UserIndex` does not report the XInput slot

Measured wrong twice. It reported slot 0 when XInput enumeration showed the pad in slot 1, and
reported slot 1 when the pad was in slot 2. It appears to be read before ViGEmBus assigns an index
and never re-read.

Do not use it to establish player order. Verify against `XInputGetState` enumeration instead. The
`LedNumber` on the feedback callback did track the assignment (0 then 1 across two runs) and may be
the better signal, but it has not been tested to four pads.

### XInput slots are assigned in arrival order, so hiding must precede pad creation

Measured: with the physical pad already in slot 0, a new virtual pad took slot 1; with slots 0 and 1
occupied, the next took slot 2. Creating a virtual pad **adds** a device and never displaces one.

This makes hiding load-bearing rather than a refinement. An XInput-native emulator that defaults to
"player 1 = slot 0" gets the *physical* pad, and the virtual pad in slot 1 is simply unused — the
layer is bypassed silently rather than producing visible double input. Guaranteed player order
requires hiding the physical pads *before* creating virtual ones.

### ViGEm feedback registration can throw with a success code

`IXbox360Controller.FeedbackReceived += ...` intermittently throws
`Win32Exception: The operation completed successfully` (native error 0) — the signature of a wrapper
calling `Marshal.GetLastWin32Error()` where the last error was never set. Observed on one run out of
four, with the pad already successfully created and connected.

Registration must therefore be wrapped separately from creation. Lumping them into one `try` block
discards a working pad because an optional convenience failed, which is exactly what the spike did
before it was fixed. Rumble passthrough is a nice-to-have; the pad is not.

### Every frontend instance creates its own virtual pad

Three stacked Godot instances produced three occupied XInput slots. Virtual pads are per-process and
accumulate. `BeginSession`/`EndSession` must be strictly paired, and single-instance enforcement
matters more once this ships than it does today.

A clean exit does clean up: `_ExitTree` disconnected the pad and the slot was released, verified by
re-probing XInput after close. A killed process was not tested.

### The main-loop pump stalls for hundreds of milliseconds under load

Steady state is 165 pumps/s with a 6.2 ms worst gap — comfortably above emulator polling rates. But
the worst gap reached **686 ms during startup**, 378 ms during collection loading, and 231 ms during
ordinary carousel navigation. While stalled, the virtual pad's state is frozen.

This is harmless in the frontend's own UI, but it is the one real argument for eventually moving the
pump off the main thread: save sync, asset loading and the ROM hashing added in `c2fbe67` all do
main-thread work, and a stall during a session surfaces in-game as stuck or dropped input. Whether
those stalls actually occur *during* a session (as opposed to at launch and exit) has **not** been
measured, and should be before any thread is added.

### The pads cannot be renamed on Windows, but can on Linux

`ViGEmClient` exposes only `CreateXbox360Controller(vendorId, productId)` — there is no name
parameter. The name comes from Microsoft's `xusb22.sys`, which binds to VID `0x045E` / PID `0x028E`;
changing the VID/PID to something nameable stops the device being an XInput pad at all.

Linux uinput takes an arbitrary name in `UINPUT_SETUP`, so "RomM Pad 1" is available there.
**Unverified** — no Linux work has been done yet.

Any onboarding copy must therefore describe what users will actually see, which on Windows is N
identical entries named "Xbox 360 Controller". Distinguishing them relies on hiding making ours the
only pads present, not on naming.

### ViGEmBus is retired

The repository was archived on 2023-11-02 and the README states the project is retired. v1.22.0 is
the final release; binaries remain production-signed and downloadable, and the driver works.

There is no maintained Windows alternative — vJoy produces a generic HID joystick and cannot supply
XInput semantics. This is an accepted standing risk, and the reason `IVirtualPadBackend` should stay
a thin seam that could be reimplemented against a successor driver.

### HidHide needs elevation to install, but not to hide

Installation is a kernel filter driver: elevated installer, and the README warns a reboot may be
triggered. **Inferred, not yet confirmed:** runtime hiding needs no elevation and raises no UAC
prompt, because the README states the configuration utility "runs in the least privileged mode and
doesn't require elevated rights", and `HidHideCLI/` contains no `.manifest`, so the CLI builds at
the default `asInvoker` level. Confirm empirically before relying on it — a UAC prompt per launch
would make the whole approach unusable for a couch frontend.

HidHide's `Watchdog/` component is an ETW diagnostics tracer, **not** an auto-unhide safety net.
Nothing in HidHide rescues a crashed frontend, so clearing this app's hiding rules at startup is
load-bearing: hiding is system-wide and persists across process death, leaving the user's pads
invisible to every other application.

### SDL's device allowlist can hide pads without any driver

`SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT` takes a comma-separated list of hex `VID/PID` pairs.
The legacy `GAMECONTROLLER` spelling is retained in SDL3 — confirmed by extracting hint strings from
the Godot 4.6.3 binary, which links SDL3 and contains `SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT`
with no `SDL_GAMEPAD_` equivalent. One variable therefore covers both SDL generations.
Set to ViGEm's `0x045E/0x028E` through the existing `launch_env` mechanism, an SDL-based emulator
enumerates only our virtual pads — no driver, no elevation, and nothing that persists past process
exit to clean up after a crash.

Per `controller-followups.md` this covers nearly the whole shipped inventory: PCSX2, DuckStation,
Flycast, melonDS, Dolphin, ares, mGBA, Azahar, snes9x, PPSSPP and gopher64.

**RetroArch is the gap** — its shipped `retroarch.default.cfg` leaves `input_joypad_driver`
commented out, so it uses the Windows compiled-in default of `xinput` and ignores SDL hints. It can
be switched to the `sdl2` joypad driver via that same config line, which would close the gap using
config-writing machinery the project already has.

**All of this is unverified against a real emulator.** It is a strong lead, not a result.

### The SDL allowlist cannot tell our pad from a real Xbox 360 controller

The allowlist is keyed on VID/PID, and ours is `0x045E/0x028E` — which is exactly what a **genuine
Xbox 360 pad** presents. A user with a real 360 pad would have it pass the allowlist alongside our
virtual pads, and the layer would be bypassed for that device.

Measured on the dev machine, an Xbox Series X pad is *not* affected: SDL reports it with product
`0x02FF`, its generic XInput identity, so the allowlist excludes it correctly. The hole is specific
to devices that genuinely are, or exactly impersonate, a 360 pad.

HidHide filters by device *instance path* and so does not have this hole. This is the concrete
reason the SDL allowlist reduces how often HidHide is needed without replacing it.

`SDL_HIDAPI_IGNORE_DEVICES` exists as a separate denylist for SDL's HIDAPI backend and is **not**
currently set. Whether a physical pad can still reach an emulator through the HIDAPI path while the
gamepad-layer allowlist is active has not been tested.

### UI input is gated on focus as well as on an active session

`MainScene.ShouldFrontendIgnoreInput` suppresses frontend input when an emulator session is running
**or** when the window does not have focus. The session half was always there; the focus half was
not, and its absence was a live bug: because Godot delivers joypad input to an unfocused window (see
above), the frontend kept driving its own carousel while the user was holding the pad for something
else entirely.

`IsEmulatorLaunching` is deliberately **not** part of the condition. The emulator window takes focus
as it comes up, so the focus test already covers the launching window, and folding in a flag that
could stick true on a failed launch would risk locking the user out of their own UI.

### Reading input and acting on it must stay separate

The pump reads physical pads continuously — that is the entire product — while the UI acts on
nothing. These do not collide, because `SetInputAsHandled()` only stops event propagation to UI
nodes while the layer reads polled state through `Input.IsJoyButtonPressed`.

The trap is fixing background input the blunt way. Globally ignoring joypad devices, or disabling
joypad processing while unfocused, would suppress the frontend's navigation *and* silently kill the
relay to the emulator — which is the one thing that has to keep working while unfocused. Gate at the
point of acting, never at the point of reading.

### The emulator-close hotkey is a long hold, not a simultaneous chord

It was `LeftShoulder + RightShoulder + Back + Start` pressed together, detected in `_Input`. It is
now the same configurable button set held continuously for `EmulatorCloseHoldSeconds` (default 2s),
with the default set reduced to a single `Back`, detected by polling in `_Process`.

Three reasons, all of which a simultaneous chord could not fix:

1. **Emulators bind the same combos.** Once the input layer relays the chord onto the virtual pad
   the emulator sees it too, and `Back + Start` is a hotkey in several of them. A long hold has no
   emulator equivalent, so the collision stops existing rather than needing to be managed.
2. **Accidental triggers while mapping.** `controller-followups.md` notes the old default was "all
   buttons a user presses while mapping a controller". A hold cannot be hit in passing.
3. **Hold timing needs polling.** `_Input` only fires when an event arrives, so duration cannot be
   measured there. `_Process` polling is also the shape the pump will need, so the detector moves
   into `InputLayer` unchanged when it lands.

Existing installs keep whatever button set they saved; only the hold requirement is new, and it
makes an accidental close strictly harder rather than easier. `AreEmulatorCloseHotkeysHeld` reads
the `CloseKey1..N` `InputMap` actions, which are bound with no device filter — so once virtual pads
exist, **our own relayed output will satisfy the hold too**. That is harmless while the relay is a
faithful copy, but it stops being harmless the moment remapping can retarget those buttons.

#### The hold is measured on the clock, because a covered window gets about one frame a second
The hold originally summed `_Process` `delta`. On the GNOME laptop that never reached 2s: the
instrumented log read `released after 1.6s (12.1s wall, 12 frames)`. Two things combine:

- While a fullscreen emulator covers the frontend, XWayland throttles the occluded window's
  presentation to roughly 1 Hz, so `_Process` runs about once a second.
- Godot caps the per-frame `delta` at `max_physics_steps_per_frame × physics step`, 8 × 1/60 =
  0.133s. Each throttled frame therefore contributed 0.133s for a full second of real holding, and
  a 2s hold needed about 15s.

The button reads themselves were correct the whole time. The hold is now
`Time.GetTicksMsec()` since the first frame that saw the buttons down, so it fires within one
throttled frame of the configured time. The log still reports the frame count, which is the quickest
way to spot throttling.

Anything else in `_Process` that runs during an emulator session inherits the same rate on Linux.
Exit detection and save sync tolerate it. A Linux virtual-pad relay driven from `_Process` would
not: forwarding input at 1 Hz is unusable, so such a backend needs its own thread.

### Every control is a 0..1 value, including sticks

`PadState` stores one float per `PadControl`, and stick axes are split into two half-range controls
(`LeftStickLeft` / `LeftStickRight`) rather than a signed axis. Recombining them
(`ResolveAxis(negative, positive)`) is lossless, and it makes the mapping table uniform: a remap is
always control → control, so "d-pad drives the left stick" and "left stick drives the d-pad" fall
out for free instead of needing special cases. Several retro systems want exactly that.

Digital controls read back through `IsPressed`, which thresholds at 0.5 — so mapping an analog
trigger onto a face button works without the caller caring.

### The mapping direction is destination ← source, not source → destination

`controller_config.platform_layout` maps a platform button to the SDL control the **emulator**
expects, e.g. `"A": "FaceSouth"`. `ConfigManager.PlatformInputMappings` stores what the **user**
picked for that same platform button. So for each entry the virtual pad's `platform_layout` control
is the destination, and the user's choice is the source it reads from:

```
virtual[ platform_layout[button] ]  ←  physical[ PlatformInputMappings[slug][player][button] ]
```

Getting this backwards produces a mapping that looks plausible and is inverted, which is exactly the
class of silent wrongness that made the config-file writer untrustworthy. Emulators with no
`controller_config` get an identity table and pass through unchanged.

### An explicit remap must silence the source's own default output

Given identity mapping plus a user remap of platform A to `FaceEast`, the table would hold
`FaceSouth ← FaceEast` *and* the leftover identity `FaceEast ← FaceEast`. One physical press then
drives two virtual buttons, and since shipped emulator configs bind their A and B to those two
controls, pressing east would fire both A and B in-game.

`SilenceReroutedSources` therefore unmaps any control used as an explicit source unless it was also
explicitly given a source of its own. Mapping one button "moves" it rather than duplicating it, and
mapping a pair swaps them, which is what a user means by remapping.

### The UI gate includes the layer's session, not just the emulator process

`BeginSession` runs before `await SyncBeforeLaunch`, so virtual pads exist for as long as a save sync
takes while `IsEmulatorRunning` is still false. Without `IsSessionActive` in the gate, the frontend
spends that window acting on both the physical pad and its own virtual output — the same press
counted twice. The pads have to be created before the emulator starts so it enumerates them, so the
window cannot be removed, only gated.

### Virtual pads are identified by arrival, not by name or GUID

`joypadsPresentBeforeSession` is captured immediately before `TryCreatePads`, and any joypad that
connects afterwards while pads exist is recorded as ours. This is the only reliable method — see the
Phase 0 findings on the name being `"XInput Controller"` for both physical and virtual pads and the
GUID's name CRC being unstable between two virtual pads.

The known limitation: a **physical** pad hot-plugged during a session is misidentified as ours and
excluded from input. Player assignment mid-session is a Phase 4 concern and this should be revisited
with it.

### The SDL allowlist works, but it filters one backend, not one emulator

Verified against Dolphin with a layer session active. Its device list showed exactly one SDL
device — `SDL/0/Xbox 360 Controller`, our virtual pad — with the physical Xbox Series X pad absent
from the SDL enumeration entirely. `SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT` does what it claims.

But Dolphin exposes four input backends, and the same list also contained:

```
WGInput/0/Xbox 360 Controller for Windows     our virtual pad
WGInput/0/Xbox One Game Controller            the PHYSICAL pad
XInput/0/Gamepad, XInput/1/Gamepad            both pads
DInput/0/Keyboard Mouse
```

So the allowlist is **per backend**. Windows.Gaming.Input, XInput and DInput are untouched, and the
physical pad remains reachable through them. "SDL-based emulator" is the wrong unit of analysis;
what matters is which backend the emulator's binding actually names.

This does not cause double input in Dolphin, because Dolphin binds one device per pad and the
shipped config chooses it. It does mean the allowlist cannot *prevent* a user selecting the physical
pad, and it is the concrete reason HidHide — which filters at the HID layer, beneath every
backend — remains the only backend-agnostic answer.

The two `XInput/n/Gamepad` entries are also a visual confirmation of the arrival-order slot finding:
the physical pad holds slot 0 and the virtual pad slot 1.

### The layer makes Dolphin's device name predictable for the first time

`controller-followups.md` records Dolphin as the one emulator where device-agnostic bindings do not
exist: its `DeviceQualifier` compares source, index *and* name, there is no fallback, and the name
varies per controller model, so no shippable constant exists. Three separate attempts to predict a
user's device identity failed.

With the layer active that inverts. Every user presents the same virtual pad, so the identity is a
constant we control. Dolphin itself wrote the authoritative string on exit:

```
Device = SDL/0/Xbox 360 Controller
```

and left every binding byte-identical to the shipped ones (`Button S`, `Shoulder R`, `Pad N`,
`Left Y+`, …), confirming the virtual pad is indistinguishable from a real Xbox pad at the binding
level. Only the device line ever needed to change.

**The value is runtime-dependent, which is the catch.** `SDL/0/Xbox 360 Controller` is correct only
while a layer session is running; with the layer off the correct value is the user's own pad name.
A statically shipped line cannot be right in both states.

Multiplayer forces the issue: player two needs `SDL/1/Xbox 360 Controller`, and which physical pad
maps to which SDL index is decided by the layer's creation order at launch. Static config can only
ever describe player one, so guaranteed player order on Dolphin requires writing the device line at
launch — a narrow, deliberate exception to the retired config writer rather than un-suspending it.

### `WriteInputLayerDeviceBindings` is that exception, and its narrowness is the point

It is deliberately **not** part of `ApplyControllerMappings`, which stays suspended. Four conditions
bound it, and all four matter:

1. It runs only while `InputLayer.IsSessionActive` — with the layer off, nothing is written and the
   shipped config governs exactly as before.
2. It writes only `controller_section.device_key`. Every binding, calibration and static value is
   left alone, because Dolphin's rewrite proved the shipped bindings are already correct against the
   virtual pad. Only device identity was ever wrong.
3. It requires `format == "ini"` and an existing file. A config the emulator has not yet created is
   left for the emulator to create.
4. `{sdl_index}` resolves to the **player index**, which is only meaningful because the SDL allowlist
   makes our virtual pads the sole SDL devices. Without the allowlist the index is unpredictable and
   this writer would be actively harmful.

It does overwrite an existing `Device` line, which `controller-followups.md` records as deliberately
disabled after the writer stamped bad values over good ones. The distinction is that the layer
*owns* device identity for the duration of a session: it created the device, it knows the name, and
it assigned the index. That claim is false whenever the layer is off, which is condition 1.

Ports beyond the active player count are set to `device_disconnected`. A user who had deliberately
bound a spare port to a keyboard for local play would lose it, which is the known cost of the layer
asserting port ownership.

### Non-Xbox controllers normalize through the layer, which retires the biggest open item

`controller-followups.md` names non-Xbox controllers as "the single biggest open item", with **11 of
18 systems** at risk because their shipped configs hardcode raw XInput joystick indices (ares
`/0/3/0`, mGBA `keyA = 1`, melonDS `A = 1`, Azahar `button:1`, snes9x `(J1)Button 0`). Its proposed
remedy was a mapping pass per controller type per emulator, per-controller-type variants in
`default_config` as a new concept, and controller-family detection in the frontend.

**None of that is needed while the layer is on.** Verified with two non-Xbox pads:

- **Switch Pro Controller** — works. Nintendo's face buttons are physically transposed against Xbox,
  and SDL maps the bottom button to south, so the layer emits it as Xbox A. That is the positional
  convention the project already chose, now enforced in one place instead of hardcoded per config.
- **8BitDo N64 variant** — works, including the C-button cluster, which SDL exposes as right-stick
  axes and the layer passes through as a real right stick. N64 emulators already expect C on the
  right stick, so an unusual physical layout arrives correct without any per-device handling.

The mechanism is that SDL's gamepad database normalizes each pad to a canonical layout before Godot
sees it, and the layer then re-emits that as an Xbox 360 pad. The emulator's raw joystick indices
stay valid because the device it is reading genuinely *is* an Xbox pad.

Two limits on the claim:

1. **It only holds while the layer is on.** With it off, the original risk table stands unchanged,
   so the shipped static configs must not be "simplified" on the strength of this.
2. **It inherits SDL's view.** A pad SDL has no gamepad mapping for arrives as a generic joystick
   with arbitrary button ordering, and the layer cannot fix what it is handed. The fix there is an
   `SDL_GAMECONTROLLERCONFIG` entry, not layer code.

### An 8BitDo in DInput mode does not collide with the allowlist, but XInput mode is untested

Connected in DInput/HID mode the pad enumerates as `VID_2DC8&PID_3019` — its own 8BitDo identity,
nothing like `045E/028E` — so the SDL allowlist filters it correctly and no collision occurs.

The collision case could not be tested with this pad — the retro-shaped 8BitDo models offer
Switch/DInput/macOS modes with no X-input mode at all.

Measurement since then narrows the risk considerably. Windows exposes XInput-capable pads through a
**generic** `045E/02FF` interface, and that is what SDL reports for them:

| Device | SDL-visible product |
|---|---|
| Hyperkin, a licensed third-party Xbox pad running XInput | `02FF` |
| Xbox Series X pad (USB composite `0B12`) | `02FF` |
| our ViGEm virtual pad | `028E` |

The Hyperkin is precisely the feared case — a third-party pad on XInput — and its child device is
literally `USB\VID_045E&PID_02FF&IG_00`. It does not collide, and neither does the Series X pad.

`028E` is the true hardware ID of a **wired Xbox 360 controller**, so the collision applies to
devices whose real USB identity is a 360 pad: a genuine wired 360 controller, or a third-party pad
impersonating one at the USB level rather than going through the generic XInput interface. That is a
smaller population than "any pad in X-input mode", which is what this note originally claimed.

It remains a real hole with no in-band fix — the allowlist has only VID/PID to go on and cannot
distinguish two devices that report the same one. HidHide, filtering by device instance path, can.

A **wired Xbox 360 controller** was then measured and confirms the hole at the device level:

```
XnaComposite  Xbox 360 Controller for Windows   USB\VID_045E&PID_028E\08D5629
HIDClass      HID-compliant game controller     HID\VID_045E&PID_028E&IG_00
```

Both the device *and* its HID child are `045E:028E` — no generic `02FF` indirection, because
`xusb22` binds directly to a device that genuinely is a 360 pad, exactly as it does for ViGEm's
emulated one. The physical pad and our virtual pad are therefore indistinguishable to any VID/PID
filter. Confirmation at the emulator level (counting SDL entries in Dolphin's device list) was not
run, but the device identity leaves little room for doubt.

This is also why virtual-pad identification uses the arrival snapshot rather than the GUID. With a
real 360 pad connected, a GUID check is genuinely ambiguous, and the cross-check suggested elsewhere
in these notes would fail on exactly this hardware.

The same pad also exposes a **keyboard interface** (`MI_01`, `HID Keyboard Device`). A pad that emits
keystrokes reaches the frontend through a path the joypad gate does not model — `ShouldFrontendIgnoreInput`
suppresses events once they arrive, but a keyboard is a separate device the input layer neither
reads nor hides, so it cannot be relayed to the emulator either.

### PlayStation pads are the outstanding test, and for a different reason than expected

No DualShock 4 or DualSense has been tested. `controller-followups.md` predicted these would break
outright, since their raw HID order is `0=Square 1=Cross 2=Circle 3=Triangle` against Xbox's
south/east/west/north. On the evidence from the Switch Pro and 8BitDo pads, that prediction should be
moot with the layer on: SDL normalizes before Godot sees the device, so the layer emits a correct
Xbox pad regardless of the source ordering.

The real question for a PlayStation pad is a **different** one. SDL drives DS4 and DualSense through
its HIDAPI driver (`SDL_JOYSTICK_HIDAPI_PS`), which is a separate enumeration path from the one
`SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT` was observed filtering. So the plausible failure is not a
scrambled reader but a pad that reads perfectly *and still reaches the emulator*, leaking past the
allowlist and producing double input.

When one is available, the test is therefore not "do the face buttons work" but "does the emulator's
device list show one device or two". `SDL_HIDAPI_IGNORE_DEVICES` is the lever if it shows two.

### CORRECTION: the allowlist filters SDL's gamepad layer, not "SDL-based emulators"

An earlier note in this section claimed `SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT` covers "nearly the
whole shipped inventory — PCSX2, DuckStation, Flycast, melonDS, Dolphin, ares, mGBA, Azahar, snes9x,
PPSSPP and gopher64". **That claim was wrong**, because "does the emulator use SDL" is the wrong
predicate.

Measured with RetroArch, its joypad driver forced to `sdl2`, the allowlist set to `0x045E/0x028E`,
and the only attached pad being an Xbox Series X reporting `045E/02FF` — a device the allowlist
should exclude:

```
[INFO] [Input] Found joypad driver: "sdl2".
[INFO] [Autoconf] Controller (Xbox One For Windows) (3/0) not configured, using fallback.
```

The `sdl2` driver took effect, so this is not a silent fallback to dinput, and the excluded pad
enumerated anyway.

The hint gates `SDL_ShouldIgnoreGameController`, which governs the **GameController/Gamepad** layer.
A filtered device stops being a *gamepad* but remains a *joystick*, so anything enumerating through
`SDL_NumJoysticks` / `SDL_JoystickOpen` still sees it. RetroArch does exactly that. Its bundled SDL
is **2.0.14**, whose only ignore hints are `SDL_GAMECONTROLLER_IGNORE_DEVICES[_EXCEPT]` — there is no
joystick-level equivalent, so **no environment variable can hide a pad from RetroArch**.

The correct predicate is which API the emulator enumerates through:

| Emulator | Status |
|---|---|
| Dolphin | **filtered** — measured, device list showed only our virtual pad |
| RetroArch | **not filtered** — measured, as above |
| everything else | **unknown** |

Scanning binaries for `SDL_GameController*` versus `SDL_Joystick*` symbols does not settle it —
Dolphin, Flycast, PPSSPP, melonDS, Azahar, snes9x and gopher64 all link SDL statically and expose no
matching symbols, yet Dolphin is demonstrably filtered. The one useful reading was **ares**, which
imports `SDL_Joystick*` from `SDL3.dll` with no gamepad imports, suggesting it is not filtered.

Suggestively, the emulators recorded elsewhere in these notes as using **raw joystick button
indices** (ares, mGBA, melonDS, Azahar, snes9x) are precisely those most likely to enumerate at the
joystick layer — the same trait that makes their bindings index-based makes them invisible to a
gamepad-layer filter. That is an inference, not a measurement; each needs a device-list count.

**Consequence for the tiering.** Tier 1 is narrower and less predictable than assumed, so HidHide
moves from "reduces how often hiding is needed" to "the only mechanism that works everywhere",
since it filters beneath every backend and every API. Where the allowlist does not reach, the layer
still relays and normalizes correctly — the failure mode is the physical pad remaining visible
alongside the virtual one, giving double input and unreliable player order, not a broken layer.

### HidHide was integrated, then removed

`HidHideDeviceHider` existed briefly and was deleted once measurement showed hiding cannot solve the
case it was added for — see "HidHide cannot hide an Xbox controller from XInput" below. The layer now
ships no hiding on Windows, and `IDeviceHider` resolves to `NullDeviceHider`.

The seam is kept rather than deleted because Linux hiding is a different mechanism that does work:
`EVIOCGRAB` on an evdev node genuinely prevents other processes reading it, and that is the same path
Linux emulators read through. Phase 3 will implement it there.

The sections below are retained because they are the evidence for the decision, and because anyone
reconsidering HidHide will otherwise re-derive them from scratch.

### HidHide: measured facts that a naive integration gets wrong

Installed and exercised on the dev machine (v1.5.230, Advanced Installer bootstrapper around an MSI).

**The CLI needs no elevation.** Previously inferred from the absence of a build manifest; now
measured. From a confirmed non-elevated shell, `--cloak-state`, `--dev-list` and `--app-list` all
returned exit 0 with real output. The frontend can therefore hide and unhide silently per session
with no UAC prompt, which is what makes the whole approach viable for a couch frontend.

**Silent install works, but the exit code lies.** `/exenoui /qn` installed the driver, registered the
service and created the uninstall entry — and returned **exit code 1**. Success must be verified by
probing for the `HidHide` service or `HidHide.sys`, never by the process exit code. (`/exelog <path>`
as a single quoted argument was mis-parsed and produced no log; pass it separately or omit it.)

**The tools live in an `x64\` subdirectory**, not the install root:

```
%ProgramFiles%\Nefarius Software Solutions\HidHide\HidHide.man
%ProgramFiles%\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe
```

A check for `HidHideCLI.exe` directly under `InstallLocation` — which is what the uninstall registry
entry reports — finds nothing. `ResolveCommandLineToolPath` probes both.

**No reboot was required.** The installer set a `PendingFileRename` signal, but the driver was live
and the CLI talked to it immediately.

**The application allowlist is not empty by default.** A fresh install already contains:

```
--app-reg "C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe"
```

So cleanup must remove **only our own** entry with `--app-unreg`. Using `--app-clean`, or clearing
the list, would break HidHide's own tooling and any other application using it (DS4Windows and
similar share these lists).

**`--dev-gaming` reports stale devices.** The JSON is an array of containers, each with a `devices`
array, and entries persist for pads that are no longer attached:

```json
[ { "friendlyName": "Controller (Xbox One For Windows)", "devices": [
  { "present": true,  "gamingDevice": true,  "usage": "Gamepad",
    "deviceInstancePath": "HID\\VID_045E&PID_02FF&IG_00\\b&193883fd&0&0000" },
  { "present": false, "gamingDevice": false, "usage": "absent",
    "deviceInstancePath": "HID\\VID_045E&PID_02FF&IG_00\\b&32345211&0&0000" } ] } ]
```

Both entries are the *same physical pad* on different USB enumerations. Filtering on
`present && gamingDevice` is mandatory; hiding a phantom path is at best useless and at worst
hides a device the user later plugs in.

`--cloak-state` answers by echoing the command form — `--cloak-on` or `--cloak-off` — not a boolean.

### Hiding by instance path is what defeats the 360-pad collision

The SDL allowlist cannot distinguish our virtual pad from a real wired Xbox 360 controller, because
both report `045E:028E`. HidHide blocks by **device instance path**, which is unique per device, so
it has no such ambiguity.

The ordering constraint makes it simpler still. Hiding must happen *before* pads are created so the
virtual pads land in XInput slots deterministically — which means **no virtual pad exists at the
moment we enumerate**, and every gaming device present is physical by construction. The layer never
has to tell its own output apart from real hardware. The slot-ordering requirement and the
correctness argument for hiding turn out to be the same constraint.

### Crash safety records what we hid, rather than clearing the lists

Hiding is global and survives process death, so a frontend crash mid-session would leave the user's
controllers invisible system-wide. `ConfigManager.HiddenInputDevicePaths` persists exactly which
instance paths this app hid, and `HidHideCloakEnabledByFrontend` records whether *we* were the ones
who turned cloaking on. `InputLayer._Ready` calls `UnhideAll` unconditionally at startup, which
unhides precisely those paths, removes only our own allowlist entry, and restores cloaking only if
we enabled it.

Clearing the lists wholesale would have been simpler and wrong, for the reason above: they are
shared with every other application that uses HidHide.

### HidHide cannot hide an Xbox controller from XInput — so hiding is not the answer

Measured, with handle-caching eliminated by probing from a fresh, non-allowlisted process:

```
control (nothing hidden):   XInput slots: [0]
device hidden + cloak on:   XInput slots: [0]
```

`--dev-list` confirmed the device was hidden and `--cloak-state` reported `--cloak-on` throughout.
HidHide is a **HID class filter**; XInput reaches Xbox-family pads through `xusb22.sys`, which sits
outside the filtered path. The README documents no such limitation, so this is worth knowing.

This is not a tuning problem. For the most common controller family there is **no hiding mechanism
available at all**: the SDL allowlist misses XInput-native consumers, and HidHide misses XInput
devices. RetroArch reading an Xbox pad is unreachable by either.

HidHide would still hide non-XInput pads (DualShock, DualSense, generic HID), which is the use case
it is popular for — hiding a physical DS4 while a virtual X360 pad stands in. It just cannot help
where we needed it most.

### Pinning the emulator's config at our virtual pad supersedes hiding

Hiding existed to buy three things: guaranteed player order, no double input, and the emulator using
our normalized pad instead of raw hardware. Writing the emulator's device binding delivers all three
*directly* — the emulator is told which device to use, rather than being denied the alternative.

**The reason config writing failed before does not apply here.** Every earlier attempt had to predict
the user's own device identity — Azahar's GUID, ares' GUID, Dolphin's device name — which varies per
controller model and per SDL backend, and fails silently when wrong. That history is why
`ApplyControllerMappings` is suspended.

The virtual pad inverts it. We create the device, so its name is a constant we choose and its index
is one we can observe. `SDL/0/Xbox 360 Controller` is not a guess about the user's hardware; it is a
fact about hardware we manufactured. That is precisely why the Dolphin device line worked where
three previous approaches did not.

Index determinism comes from two places, and both are already established:

- **Gamepad-API emulators** — the SDL allowlist makes our pads the only SDL devices, so they occupy
  indices `0..N-1` in creation order. Verified with Dolphin.
- **XInput-native emulators** — arrival ordering puts our pads in the slots after any physical pad,
  and the slots are directly observable via `XInputGetState` after creation. So the index can be
  *measured at launch* and written, rather than assumed.

The residual gap is emulators that read every device and merge input regardless of configuration,
rather than binding a chosen device. Those would still double up. Which emulators behave that way is
**not yet established** and needs a per-emulator check.

What this costs, honestly: it reopens config-file writing, which this project retired for good
reasons, and it needs per-emulator knowledge of which key names the device index. What it avoids: a
kernel driver, an elevated install, a system-wide side effect that survives process death, and a
crash-safety net for that side effect — none of which would have fixed RetroArch anyway.

### RetroArch's joypad index is its XInput slot, and the key is not what the binary suggests

RetroArch cannot be hidden from — the SDL allowlist misses it because it enumerates joysticks, and
HidHide misses it because XInput bypasses the HID stack. It can, however, be told which pad belongs
to which player, which achieves the same three goals directly.

**The key is `input_player<N>_joypad_index`**, documented in RetroArch's own shipped
`retroarch.default.cfg`:

```
# If desired, it is possible to override which joypads are being used for user 1 through 8.
# First joypad available is 0.
# input_player1_joypad_index = 0
```

Searching the binary instead turns up `input_device_p`, `input_device_reserved_device_p` and
`input_libretro_device_p`, none of which are this setting. Guessing from those strings would have
written a key RetroArch ignores, failing silently — the same trap that made the old config writer
untrustworthy. Read the shipped default config, not the binary.

**The index is the XInput slot.** Measured with two physical pads attached: the virtual pads landed
in XInput slots 2 and 3, `input_player1_joypad_index = 2` and `input_player2_joypad_index = 3` were
written, and the controller then drove the game correctly. So under the `xinput` joypad driver
RetroArch's numbering and XInput's agree.

The slot is **measured, not assumed** — `XInputSlots.ReadConnectedSlots()` is read before and after
the virtual pads are created and the difference is ours. A hardcoded guess of `1` would have been
correct with one physical pad and wrong with two, and `IXbox360Controller.UserIndex` was already
found to report the wrong slot entirely.

### `retroarch.cfg` is flat, and the INI updater fails silently on it

It is `key = "value"` with no `[section]` headers at all. `IniConfigurationUpdater` tracks whether it
is inside a matching section and never enters one in such a file, so it writes **nothing** and
reports no error. `FlatConfigurationUpdater` handles this shape, appending the key when absent.

The device *key* is templated per port (`input_player{port}_joypad_index`) rather than the section
name, which is why `ControllerSection` now substitutes `{port}` into `device_key` as well as
`section_template`.

Ports beyond the active player count are deliberately left alone rather than cleared, so an index
from a previous two-player session can persist into a one-player one. Harmless in practice — the
index simply names a pad that is not there — but it is why player 2 may appear configured when only
one controller is attached.

### Installing ViGEmBus: one UAC prompt is the floor, and the exit code cannot be trusted

Accepting the controller offer installs ViGEmBus if it is missing, because otherwise the user agrees
to a feature and silently receives nothing but a settings status line.

**A UAC prompt is unavoidable and correct.** ViGEmBus is a kernel-mode driver, and Windows requires
consent to install one. Anything that circumvented that would be malware behaviour. What automation
removes is the file hunting and the wizard, not the consent. The installer is launched with
`Verb = "runas"`, so the elevation prompt is raised by Windows rather than by us.

**Success is verified by capability, not by exit code.** Measured with HidHide, which uses the same
Advanced Installer bootstrapper: `/exenoui /qn` installed the driver, registered the service and
created the uninstall entry, and returned **exit code 1**. So the installer polls
`ViGEmPadBackend.IsAvailable` — which attempts a real `ViGEmClient` connection — until the driver
answers or 90 seconds pass. That tests the thing we actually need rather than a proxy for it.

Both ViGEmBus (`setup/ViGEmBus.aip`) and HidHide use Advanced Installer, so `/exenoui /qn` applies to
both. Pass `/exelog` as a separate argument or not at all; quoting it as one argument silently
mis-parses and produces no log.

**The download URL is pinned rather than resolved from the releases API.** ViGEmBus is archived and
v1.22.0 is final, so there will never be a newer release to discover. Pinning also lets the expected
size be pinned, which is half the verification.

### The installer is verified by size and publisher, not by full Authenticode validation

The download is checked for an exact byte count (6278576) and for a signing certificate whose subject
contains `Nefarius Software Solutions`, read via `X509Certificate.CreateFromSignedFile`.

**That extracts the embedded certificate; it does not validate the signature.** A tampered file would
still carry the original certificate, so this combination detects a truncated or substituted download
but not a modified one. Full validation needs a `WinVerifyTrust` P/Invoke.

That was deliberately not added: a subtly wrong `WINTRUST_DATA` layout fails closed, which would
block every legitimate install, and it could not be exercised on the development machine because
ViGEmBus is already present there and the install path never runs. Untested code that gates a
required install is worse than a documented gap. It is the obvious hardening step if this is ever
exercised on a clean machine.

### The ViGEm backend must not be constructed off Windows
`ViGEmPadBackend` already answered "ViGEm is a Windows-only driver" from `DetectAvailability`, but
on Linux it never got that far. Its static `ButtonBindings` table names `Xbox360Button` values, so
constructing the backend runs the ViGEm client assembly's module initializer, and that assembly is
packed with Costura, whose initializer P/Invokes `kernel32!SetErrorMode` unconditionally. The
result was a `DllNotFoundException` for `kernel32.dll` thrown out of `InputLayer._Ready`, which
left `deviceHider` unset and `JoyConnectionChanged` unsubscribed for the rest of the run.
Observed on the GNOME test laptop on 2026-10-06; every Linux start hit it.

`InputLayer` now picks `UnsupportedPlatformPadBackend` off Windows, so no ViGEm type is touched,
and disposes through `IDisposable` for the same reason. `SdlDeviceAllowlist` reads
`ViGEmPadBackend.VirtualPadVendorId` and `VirtualPadProductId`, which is safe: they are `const`,
compiled into the caller, and never load the type. A Linux backend (uinput) would slot in at the
same selection point.

### Emulators fall into three groups by how they select a controller

Surveyed from the shipped `default_config` of every installed emulator. This determines what pinning
is even possible, and it is a smaller problem than "test every emulator".

**Group A — one key names the device.** Pinnable cheaply, and done:

| Emulator | Key | Status |
|---|---|---|
| Dolphin | `Device = SDL/{n}/{name}` | written at launch |
| RetroArch | `input_player{n}_joypad_index` | written at launch |
| melonDS | `JoystickID` under `[Instance{n}]` | pinnable, not yet written |

**Group B — the device index is embedded in every binding.** PCSX2 and DuckStation use
`SDL-0/FaceSouth`, Azahar `port:0`, ares `/0/3/0`, snes9x `(J1)`. There is no single key to write;
changing the device means rewriting every binding line, which is the suspended config writer's job
and a much larger change.

**These emulators are already correct if — and only if — our virtual pad is enumeration index 0.**
That is exactly what the SDL allowlist achieves, and only for emulators enumerating through SDL's
gamepad API. So for Group B the question is never "how do we pin it" but "is it filtered".

**Group C — no device selection at all.** mGBA binds globally under `[gba.input.SDLB]`, and Flycast,
PPSSPP and gopher64 auto-map whatever SDL hands them. Nothing to write; they take what they are
given, so with both physical and virtual pads visible the result is unpredictable.

### What that leaves to test, and the predictions

Only Dolphin (filtered) and RetroArch (not filtered) are measured. The rest are inferences, recorded
so a wrong prediction is visible as a wrong prediction:

- **DuckStation and PCSX2** — expected filtered. Their `SDL-0/FaceSouth` vocabulary is SDL's
  *gamepad*-layer naming, the same world Dolphin lives in, and Dolphin is measured filtered. If so
  they already work with no change.
- **ares** — expected **not** filtered. Its binary imports `SDL_Joystick*` from SDL3 with no gamepad
  imports, and RetroArch proved joystick-layer enumeration ignores the allowlist. Its `/0/` bindings
  would then address the physical pad. This is the highest-value test because it is the one predicted
  broken.
- **melonDS** — unknown, but cheap either way because it is Group A.
- **Azahar, snes9x, mGBA** — unknown.

A pinnable index is only useful once the enumeration is known: writing `JoystickID = 0` is right when
the emulator is filtered and wrong when it is not, because our pad then sits behind the physical
ones. So Group A pinning for melonDS is deliberately deferred until its filtering is measured, rather
than guessing an index the way earlier config writers guessed device identities.

### PCSX2's SDL index is not 0, so "filtered implies index 0" was wrong

Measured with **one** physical pad attached and the layer running. PCSX2's device list showed:

```
SDL-1: XInput Controller        <- our virtual pad, the only SDL device
XInput-0: XInput Controller 0
XInput-1: XInput Controller 1
```

The allowlist **is** working — the physical pad is absent from the SDL source. But our pad is
`SDL-1`, not `SDL-0`, so the shipped `[Pad1] Up = SDL-0/DPadUp` bindings addressed nothing and the
controls were dead.

Dolphin, under identical conditions, reported `SDL/0/Xbox 360 Controller`. So **the two emulators
number SDL devices differently**, and a single `{sdl_index}` meaning cannot serve both.

The likely cause is the same gamepad-versus-joystick split that explained RetroArch: PCSX2 filters at
the gamepad layer, so the physical pad is unusable, but numbers by joystick index, where the ignored
pad still occupies slot 0. Dolphin numbers only the devices it opened. That would make PCSX2's index
`physical pad count + player index` — **one observation, not yet a rule**, and it needs a two-pad
test before anything relies on it.

### PCSX2 ships player 2 bound to the same device, which the layer turns into double input

`controller-followups.md` records approvingly that PCSX2 "ships a working player 2 (`[Pad2]` on
`SDL-1/`, full bindings)". With the layer running and one controller, our virtual pad *is* `SDL-1`,
so `[Pad1]` and `[Pad2]` both read it. Every press reaches both PS2 ports, and anything accepting
input from either port sees it twice.

This is not config drift; the shipped default does it for every user. It is an unlucky collision
between the index PCSX2 ships for player 2 and the index our pad happens to occupy.

`WriteInputLayerDeviceBindings` therefore writes port occupancy as well as device bindings: ports up
to the active player count get `type_connected`, the rest get `type_disconnected`. PCSX2 and
DuckStation both declare `type_key`, so both are covered, and the fix does not depend on resolving
the index question above.

A side effect worth knowing: DuckStation ships `[Pad2] Type = None`, which is why a second pad works
on PS2 but not PS1 — an open item in `controller-followups.md`. The layer now sets it to
`AnalogController` when a second player is assigned. That enables the port but does **not** create
bindings for it, since DuckStation ships none, so player two there is not yet complete.

### Group B is pinned by retargeting the device in place, not by rewriting bindings

PCSX2, DuckStation, Azahar, ares and snes9x embed the device index in every binding value rather than
naming a device once. Rewriting those bindings from `controller_config.mappings` would mean
re-deriving every button through `ResolvePlatformMacros` — the suspended writer, with all of its
history.

Instead the layer retargets only the device portion, in place. `device_binding_pattern` matches the
device reference and `device_binding_template` supplies the replacement, applied within one section:

```json
"device_binding_pattern": "SDL-\\d+/",
"device_binding_template": "SDL-{sdl_index_after_hidden}/"
```

Everything else on the line is untouched, so a user's own remapping survives and only the device it
points at changes. Verified against a live `PCSX2.ini`: 27 bindings retargeted when the index
differs, **zero** when it already matches, and the 15 matches in `[Hotkeys]` left alone because the
rewrite is scoped to the player's section.

### Three index macros, because three emulators mean three different things by "index"

Measured, not assumed, and they genuinely disagree:

| Macro | Resolves to | Needed by |
|---|---|---|
| `{sdl_index}` | player index | Dolphin, which numbers only devices it opened |
| `{sdl_index_after_hidden}` | physical pad count + player index | PCSX2, which numbers by joystick index so ignored pads still consume slots |
| `{xinput_index}` | measured XInput slot | RetroArch, which reads XInput directly |

A single macro with a mode flag was rejected: the meaning is a property of how that emulator
enumerates, so naming each meaning explicitly makes a wrong choice visible in the metadata rather
than hidden behind a boolean.

`{sdl_index_after_hidden}` rests on **one** observation — PCSX2 showing `SDL-1` with one physical pad
attached. Two pads should put player one at `SDL-2`; until that is checked the macro is a hypothesis
with a name.

### Known gap: hotkey sections are not retargeted

PCSX2 ships `[Hotkeys]` entries such as `ShutdownVM = SDL-0/Back & SDL-0/Start`. That section is not
per-player, so the port loop never visits it and its device reference stays at `SDL-0` — which under
the layer may address nothing.

It cannot simply be added as another `controller_section`: the loop would visit it once per port and
the last player's index would win. Retargeting it correctly means binding it to player one
specifically, which is a separate concept from a port section and is not yet modelled.

### snes9x indexes joysticks from zero, not one

`controller-followups.md` records `(J1)` as the first joystick and calls the one-indexing "a genuine
trap, since every other emulator here indexes from 0". **That is wrong**, and it sent this work down
the wrong path once.

Measured by mapping two virtual pads by hand and reading what snes9x wrote:

```
Joypad1 = (J0)POV Up      first virtual pad
Joypad2 = (J1)POV Up      second virtual pad
```

So snes9x numbers from zero *and* counts only the devices it can see — the allowlist filters the
physical pads out of its enumeration entirely. It belongs to Dolphin's family, not PCSX2's, and
takes plain `{sdl_index}`.

Two consequences. The `{sdl_index_after_hidden_plus_one}` macro written for it was wrong twice over
and briefly wrote `(J3)`, addressing a joystick that does not exist. And **the shipped
`default_config/snes9x.conf` binds Joypad1 to `(J1)`**, which addresses the *second* joystick — so
with a single controller and the layer off it should never have worked. That is a pre-existing bug
this work uncovered rather than caused.

### One section can hold every player, so scoping by section is not always enough

snes9x keeps all players in `[Controls\Win]`, distinguished only by a `Joypad1:` / `Joypad2:` key
prefix. Retargeting scoped to a section would rewrite every player's bindings to the same device,
which is the duplicate-port bug PCSX2 already demonstrated.

`binding_key_prefix_template` scopes the rewrite to one player's keys within a shared section. Where
a section is per-player, as in PCSX2's `[Pad1]`, it is simply omitted.

snes9x's player-two mapping templates were derived from bindings snes9x itself wrote after a manual
mapping pass, rather than hand-typed, so the button vocabulary comes from the emulator rather than
from a guess about it.

### ares writes our virtual pad's GUID, which does not survive to the next run

After a manual mapping pass ares stored the device by GUID:

```
Pad.Up: 03007ba65e0400008e02000014017801/0/1/1/Lo;;
```

That is our virtual pad's GUID — and ViGEm's name CRC **changes between runs**, measured as `ba66`,
`7ba6` and `3a64` across three sessions. So a GUID ares captures today silently matches nothing
tomorrow. It also defeats retargeting, because the GUID sits between the colon and the device index
where the pattern expected the index to be.

`controller-followups.md` established that ares accepts **GUID-less** bindings, matching on the
device index. The device pattern therefore matches an optional GUID as well as the index and rewrites
both back to the index-only form, which is stable by construction:

```
Pad.Up: 03007ba6.../0/1/1/Lo;;   ->   Pad.Up: /0/1/1/Lo;;
```

This is the one place where the layer must actively *undo* what the emulator wrote, rather than
merely filling something in. Every other emulator either leaves our value alone or rewrites it to
something equivalent.

### ares ships one virtual pad, so player two had to be created

The shipped `settings.bml` seeds `VirtualPad1` only; ares creates `VirtualPad2` through `VirtualPad5`
itself with every binding empty (`Pad.Up: ;;`). Nothing to retarget, so player two never worked.

Its mapping templates were derived from the bindings ares itself wrote for player one, with the
device portion replaced by the index macro — the same approach used for snes9x. The button
vocabulary (`Pad.Up`, `A..South`, `L-Bumper`, and the `;;` slot suffix) therefore comes from ares
rather than from a reading of its format.

### ares requires the GUID, so the layer writes its own — refreshed every launch

Measured by mapping two virtual pads by hand with the layer's writer disabled, so the result survived
to be read:

```
VirtualPad1: 03007ba65e0400008e02000014017801/0/1/1/Lo;;
VirtualPad2: 03003a645e0400008e02000014017801/0/1/1/Lo;;
```

Three things follow. **The GUID is mandatory** — GUID-less bindings were written and produced no input
in game, so the `controller-followups.md` finding that ares matches on the device index alone is
stale. **The index is `/0/` for both pads**, not `/0/` and `/1/`, because the GUID already identifies
the device and the index is relative to it. **Our two virtual pads carry different GUIDs**, which is
what makes a shared index of 0 work.

`controller-followups.md` retired the `{controller_guid}` macro because it had to *predict the user's*
controller GUID, which varies by pad model and SDL backend and fails silently when wrong. That
objection does not apply here: the layer creates the device, so its GUID can simply be read from
Godot. The macro is back, meaning something different and knowable.

ViGEm's GUID is not stable — the name CRC was measured as `ba66`, `7ba6` and `3a64` across three
sessions. Writing it once would break on the next launch. Writing it **every** launch makes that
irrelevant, because the stored value is never more than one session old. ares is the only emulator so
far that needs this.

### The virtual pads enumerate asynchronously, so config writing has to wait for them

`{controller_guid}` can only be resolved once Godot has seen the pads, and the session log shows
`our virtual pad appeared as Godot device N` arriving *after* the config write would otherwise have
run. `WaitForVirtualPadsToEnumerate` polls until every pad has appeared, with a 3 second ceiling, and
the launch path awaits it before writing.

Every other macro — the index ones and the device name — is known at creation time and needed no
wait. This one is a property Godot reports about the device, not one we chose, which is why it is the
only asynchronous input to the writer.

### The two launch paths must stay in step, and a missing line in the log is the tell

`LaunchEmulatorWithGameInternal` and `LaunchEmulatorWithoutGame` both start a layer session and write
emulator config, and a hook added to one and not the other fails in a way that looks like the hook
itself is broken. The enumeration wait was added to the game path only, so opening an emulator to
inspect its controls wrote configs before Godot had seen the virtual pads and resolved
`{controller_guid}` to an empty string.

It was diagnosed by what the log did *not* contain. The configure path prints neither
`Launching <emulator> for <system>` nor `Controller mapping is suspended`, so their absence
identifies which path ran. Reading the log for missing lines was faster than three rounds of
reasoning about the wait itself, which was never at fault.

`LaunchEmulatorWithoutGame` is `async void` for this reason: it has no caller to await it, but it now
has to await enumeration before writing config.

### Which index an emulator wants, measured rather than reasoned

Every one of these was established by mapping a pad by hand and reading what the emulator wrote. Three
were guessed wrong first, so treat the reasoning as a hint and the measurement as the answer.

| Emulator | Macro | What it means |
|---|---|---|
| Dolphin | `{sdl_index}` | numbers only devices it opened, so player index |
| snes9x | `{sdl_index}` | same, and zero-based despite the note claiming otherwise |
| melonDS | `{sdl_index}` | measured `JoystickID = 0` with two physical pads attached |
| ares | `{controller_guid}` + literal `0` | identifies by GUID; the index is relative to it |
| PCSX2 | `{sdl_index_after_hidden}` | numbers by joystick index, so ignored pads still consume slots |
| DuckStation | `{sdl_index_after_hidden}` | shares PCSX2's input layer |
| Azahar | `{sdl_index_after_hidden}` | measured `port:2` with two physical pads attached |
| RetroArch | `{xinput_index}` | reads XInput directly, so the measured slot |

There is no way to derive this from whether the allowlist filters the emulator. PCSX2 **is** filtered —
its device list shows only our pads — yet still numbers as though the hidden ones were present.
Filtering governs which devices are *usable*; numbering is a separate decision each emulator makes.

The reliable procedure for a new emulator: let the layer write whatever it writes, map a pad by hand
in the emulator, then read the config back. The emulator states its own answer, and it has been
different from the predicted one often enough that predicting is not worth the round trip.

### mGBA writes per-controller profiles that shadow the shipped bindings

mGBA has no device selector — its bindings live globally in `[gba.input.SDLB]`. But once it has seen a
specific pad it writes a `[<platform>.input-profile.<name>]` or `[<platform>.input-profile.<guid>]`
section, and those **override** the global ones. With the layer running it produced two for our
virtual pad:

```
[gba.input-profile.Xbox 360 Controller]              buttons bound
[gba.input-profile.0300b9695e0400008e02000000007200] tilt and gyro only, no buttons
```

The second is our pad seen through a different backend — product `8e02` is ViGEm, but the driver byte
is `72` (`'r'`, RawInput) rather than the `78` (`'x'`, XInput) of the SDL GUIDs. mGBA treated that as a
separate device and gave it a buttonless profile, which swallowed all input.

These sections cannot be written correctly: the GUID changes every session, so writing one leaves a
stale section next launch and accumulates a new one each time. `controller-followups.md` already says
never to ship them, for the same reason.

So they are **removed** at launch instead, via `remove_section_patterns`, letting the shipped global
`SDLB` bindings govern — which is the state mGBA was verified working in. This is the first case where
the layer deletes configuration rather than writing it.

The pattern is deliberately anchored to `input-profile`, so `[gba.input.SDLB]`, `[gb.input.SDLB]` and
the keyboard section `[gba.input.QT_K]` are untouched. A user who has hand-tuned a per-controller
profile loses it, which is the accepted cost of the layer owning device identity during a session.

### Flycast is unfiltered, so its ports must be assigned for the physical pads too

Flycast's Controls screen listed **four** devices with two controllers attached — both physical pads
and both virtual ones. So it enumerates through the joystick layer and the SDL allowlist does not
reach it, the same as RetroArch. Its binary does contain
`SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT`, so the hint is compiled in; it simply is not the layer
Flycast enumerates through.

It maps SDL joystick index to maple port with the index in the **key**:

```
maple_sdl_joystick_0 = 0
```

Pointing our pads at ports A and B is not sufficient, because the shipped
`maple_sdl_joystick_0 = 0` still maps the user's physical pad to port A and player one ends up
sharing or losing the port — the symptom being a player-one pad arriving as Dreamcast port B.

Both groups are therefore assigned. Our pads take ports A and B, and the physical pads are pushed to
the remaining ports:

```
maple_sdl_joystick_2 = 0     virtual pad 1  -> port A
maple_sdl_joystick_3 = 1     virtual pad 2  -> port B
maple_sdl_joystick_0 = 2     physical pad 1 -> port C
maple_sdl_joystick_1 = 3     physical pad 2 -> port D
```

Moving the physical pads rather than disabling them is deliberate: no documented value for "no port"
was found, and guessing one risks a config Flycast rejects. The cost is that a four-player Dreamcast
game would see the physical pads on ports C and D, which is wrong but harmless next to player one
being on the wrong port.

This works because the second section's index macro counts players, and the player count never
exceeds the number of physical pads, so the two sections cannot collide on an index.

Flycast also did **not** persist a port change made in its own UI — `emu.cfg` still held only the
shipped entry afterwards. Hand-fixing the ports is therefore not a workaround available to users, and
writing them at launch is the only reliable route.

### XInput pads pass through; only non-XInput pads get a virtual pad

Windows has four XInput slots (`XUSER_MAX_COUNT`), and a virtual Xbox 360 pad from ViGEm takes one
like real hardware. The original layer gave every player a virtual pad, so each Xbox player counted
twice. Measured on 2026-10-17 with a Bluetooth Series pad, an Xbox One on the wireless adapter, a USB
Xbox One and a Bluetooth Switch Pro:

```
XInput slot(s) [0, 1, 2] in use before creating virtual pads
session started for 'ngc' with 4 virtual pad(s)
virtual pads occupy XInput slot(s) [3]
```

Three of the four virtual pads never got a slot, and a pad without a slot is invisible to Godot, SDL
and every emulator. Past four XInput devices Windows also chooses which ones keep a slot, so creating
pads could take a slot away from a physical pad.

The session now classifies each player by Godot's joypad info. SDL reports `xinput_index` for every
XInput device, which makes the test exact:

```
{ "raw_name": "Xbox Series X Controller", "vendor_id": "1118", "product_id": "2835", "xinput_index": "2" }
{ "raw_name": "Nintendo Switch Pro Controller", "vendor_id": "1406", "product_id": "8201", ... }
```

A pad with a slot is passed through and the emulator reads it directly. A pad without one gets a
virtual pad, mapped as before. Slots used then equal players, so four players always fit. ViGEm is
only needed when a non-XInput pad is a player; an all-Xbox session runs with the driver absent. The
SDL allowlist names each passed-through pad's VID/PID next to the virtual pad's.

The cost is that per-system remaps from `PlatformInputMappings` reach virtual pads only. An Xbox pad
already has the layout the emulator configs expect, so the loss is limited to custom remaps.

Steam Input falls out of the same rule. Inside a process Steam hooks, every pad is a Steam virtual
pad (`28DE/11FF`) that reports an XInput slot, so all of them pass through and no ViGEm pad is made
for Steam to wrap.

### Controller setup is a choice of three methods

The first-run prompt used to be yes or no on the virtual-pad layer. Steam Input made a third case
worth naming: inside Steam every pad is already a virtual Xbox pad, ViGEm adds nothing, and asking
a Steam user to install a kernel driver is a cost with no benefit. The prompt now offers Steam
Input, ViGEm and Manual, stored in `[Input] ControllerMappingConsent` as `steam_input`, `accepted`
and `declined`. The old values keep their meaning, so existing configs need no migration.

| Method | Players | Virtual pads | Driver install |
|---|---|---|---|
| Steam Input | every pad passes through in Steam's order; player N is slot N-1 | never | never |
| ViGEm | XInput pads pass through, others get a virtual pad | for non-XInput pads | offered on choosing it |
| Manual | no session | never | never |

Steam Input passes non-XInput pads through too. Under Steam with Steam Input on there are none, and
outside Steam the probe can still match a passed-through pad by VID/PID for emulators that number by
list position or name; slot-numbered emulators (PCSX2, DuckStation) get an empty reference for it.
The recommendation follows `SteamAppId`, which Steam sets for a non-Steam shortcut.

The prompt and the Settings row are Windows-only. On Linux no virtual-pad backend exists and the
layer never starts a session, so the question had no effect there.

The prompt is the update panel's choice mode: a focusable list of options below the text, cycled
with up and down. Back picks Manual, as "No Thanks" did.

### ViGEm was removed; Steam Input is the one automatic method

Superseded the three-method table above on 2026-11-01. Keeping ViGEm meant a kernel driver, a
second mapping path (virtual pads fed from Godot's reading of the physical pad every frame, a
per-player button table, an SDL allowlist so emulators skipped the physical pad behind each virtual
one) and a test matrix twice the size. Steam Input already gives every controller an Xbox layout,
and testing on 2026-10-17 had it driving four players in Dolphin. The owner chose to drop ViGEm and
recommend Steam.

What remains is passthrough only. A session starts on Windows when the stored method is
`steam_input` and `SteamAppId` is set, and on Linux unless the method is `declined`. Player N's
XInput slot is N-1, players follow Steam's connection order under Steam Input, and **Start >
Assign Controllers** shows only where a session can start without Steam Input (Linux outside
Steam). On Windows outside Steam the app writes nothing to emulator controller settings, whatever
the stored method.

The stored value `accepted` (ViGEm) now reads as unasked, so those users see the prompt again. The
per-system button remap screen stays: besides feeding the virtual pads, it fills Dolphin's
bindings through `platform_layout`. ViGEmBus is left installed on machines that have it; the app
never loads it.

### Adding RomM to Steam writes shortcuts.vdf

Steam Input needs the app started from Steam, so the setup prompt and **Settings > Input Settings**
can add it as a non-Steam game. Steam keeps those in
`<Steam>/userdata/<account id>/config/shortcuts.vdf`, a binary KeyValues file: each entry is a type
byte (`00` map, `01` string, `02` int32, `08` end of map), a null-terminated key, then the value.
`BinaryVdf` reads every type it meets and writes it back unchanged; the laptop's and the desktop's
files both came back byte-identical.

The account is the `MostRecent` user in `config/loginusers.vdf` (SteamID64 minus
76561197960265728), falling back to the newest numbered `userdata` folder. Steam's path comes from
`HKCU\Software\Valve\Steam\SteamPath` on Windows and from `~/.steam/steam`, `~/.local/share/Steam`
or the Flatpak home on Linux.

The new entry copies the fields Steam writes for a shortcut added through its own dialog, measured
from both machines: quoted `Exe`, unquoted `StartDir` with a trailing separator, empty `icon`, and
`appid` as the CRC32 of the quoted exe plus the name with the top bit set. An entry whose `Exe`
already names the running executable counts as present, so the button adds nothing twice.

Steam reads `shortcuts.vdf` at startup and writes it on exit, so a write while Steam runs is lost.
When Steam is running the app asks first, then opens `steam://exit`, waits up to 30 s for the
`steam` process to go, writes the file (keeping `shortcuts.vdf.romm-backup`), and opens
`steam://open/games`.

Turning Steam Input on for the new shortcut is left to the user. That setting lives in Steam's
`localconfig.vdf`, a large text file Steam rewrites while running; the outcome message gives the
steps.

### Under Steam Input, each process numbers the pads its own way

Steam's pads reach a hooked process through its XInput hook, and Steam picks which pad sits in
which XInput slot separately for each process. Measured on 2026-10-17 with four pads, after
Assign Controllers recorded the presses Series, Pro, wireless Xbox One, wired Xbox One as app
slots 2, 0, 1, 3, and Dolphin was given `XInput/2`, `XInput/0`, `XInput/1`, `XInput/3`:

| XInput slot | Pad in the app | Pad in Dolphin |
|---|---|---|
| 0 | Pro | Series |
| 1 | wireless Xbox One | wireless Xbox One |
| 2 | Series | Pro |
| 3 | wired Xbox One | wired Xbox One |

Names are worse. SDL labels each Steam pad from `Steam/config/virtualgamepadinfo.txt`, choosing
the entry by a slot field Steam returns from `XInputGetCapabilitiesEx` (offset 28). That field
always equalled the XInput slot, while the file kept its own order, so the app called the wireless
Xbox One "Xbox Series X Controller" and Dolphin's SDL, a different build, mislabelled a different
pair. Matching players by name or VID/PID therefore cannot work under Steam Input, in the app or in
an emulator, and no field exposes the physical controller behind a Steam pad.

The Steam Input method follows from that. Steam sets player order: player N is slot N-1 in the
emulator's own process (`ResolvePlayerXInputSlot` returns the player index, and probed devices are
matched by player index alone), Assign Controllers is hidden, and the SDL allowlist is skipped since
Steam already hides the physical pads. Users who want their own order turn Steam Input off for the
shortcut and use ViGEm.

### Button prompts are positional for every controller

Per-controller prompts need to know which physical pad sent the input. Under Steam Input that is
unknowable from the app: the names are mispaired as above, `ISteamInput` needs a real Steam app ID
that a non-Steam shortcut lacks, and matching against the physical pads failed because Steam hides
them. Measured on 2026-10-17, a Steam-launched app enumerated 0 HID game controllers through
SetupAPI, where an unhooked process saw and read all four.

The prompts are now the same for every controller. Face buttons use the addon's positional icons
(`positional/south` and so on, loaded as specific paths), the d-pad uses the shared d-pad icons, and
Start and Back show the Xbox, PlayStation and Nintendo symbols side by side in one image built at
runtime. `ControllerGlyph` swaps a button's icon between these and the plain action glyph as the
input type changes, so keyboard use still hides controller prompts. The user chose this over
per-pad prompts outside Steam too, for one look everywhere.

An assigned order under ViGEm now loses only the pad that disconnects; the players after it move up.
Clearing the whole order on any disconnect made a sleeping Bluetooth pad reset every player.

### Linux runs the layer as passthrough only

Linux has no virtual-pad backend, so the layer used to drop every pad and start no session, and no
emulator config was ever written there. RetroArch coped through its own autoconfig profiles.
Dolphin did not: its shipped `GCPadNew.ini` names `SDL/0/Xbox One Controller`, so any other pad,
and every port after the first, had no controller. Reported from an Omarchy user and reproduced on
the Arch laptop with a Switch Pro and a Series pad on 2026-10-17.

On Linux a session now starts unless controller setup was set to Manual, passes every pad through,
and numbers players by player index, as Steam Input does. A
controller section declares where it applies with `platforms`; a section without it applies to
Windows only, so RetroArch, PCSX2 and the rest keep their working Linux configs untouched. Dolphin's
`[Core]` section applies to both, and a Linux `GCPad{port}` section writes
`SDL/{sdl_name_index}/{controller_name}` from the pad's SDL name as Godot reports it. Both pads drove
their own ports in a GameCube game on the laptop.

### Dolphin on Linux ignored its portable User folder

The Dolphin AppImage does not honour `portable.txt`: Dolphin looks for it beside the executable,
which inside an AppImage is the read-only mount. It ran from `~/.config/dolphin-emu` with every port
on `XInput2/0/Virtual core pointer`, so our shipped config, and the save folders the app syncs, were
never used on Linux. Dolphin is now launched with `-u "{emulator_dir}/User"` on every platform,
which on Windows names the folder `portable.txt` already selected. `{emulator_dir}` is now
substituted in launch arguments as well as in `launch_env`.

### Steam on a Wayland desktop needs the app on X11

Launched from a Steam shortcut on the Arch laptop (GNOME on Wayland), the app saw the Switch Pro as a
Steam virtual pad but received no input from it. Steam feeds a virtual pad only while it believes
the game's window has focus, and it tracks focus through X11 windows, so a native Wayland window
never counts. With the app on XWayland the Pro worked.

Two things stood in the way of testing that. The Linux GPU relaunch (onto the NVIDIA card) rebuilt
its argument list from `OS.GetCmdlineArgs()`, which leaves out engine arguments such as
`--display-driver`, so the relaunched app went back to Wayland. And this Steam client expanded
`%command%` to nothing for a non-Steam shortcut, so launch options had to be plain arguments.

At startup the app now relaunches itself with `--display-driver x11` when `SteamAppId` is set, the
display server is Wayland and `DISPLAY` names an XWayland server, and every relaunch passes the
display driver on explicitly. `ROMM_DISPLAY_RELAUNCH_ATTEMPTED` stops a second relaunch. GPU and
display relaunches happen in one step when both apply. Measured on 2026-10-17: Wayland on the Intel
GPU, then one relaunch onto X11 and the RTX 3060, and the Pro drove the menus.

### Steam Input on Linux is detected from the pads

The Steam Input method's player handling (connection order, positional device matching in Dolphin
and gopher64, no Assign Controllers button) keyed off the stored Controller Setup choice. Linux has
no prompt and no setting for it, so a Steam launch on Linux kept the manual assignment order and
name matching. Steam's virtual pads can share one name, which leaves name matching free to put two
players on the same kind of pad in the wrong order.

Under Steam Input on Linux the app sees only Steam's virtual pads: Steam exports
`SDL_GAMECONTROLLER_IGNORE_DEVICES` listing the physical pads, and the laptop's log shows the Switch
Pro as GUID `030079f6de280000ff11000001000000`, vendor `28DE`, product `11FF`. Emulators started by
the app inherit that environment and see the same pads. So on Linux the app counts a launch as
Steam Input when `SteamAppId` is set and at least one connected pad is `28DE/11FF`
(`InputLayer.UsesSteamInput`). With Steam Input turned off for the shortcut the physical pads show
through, the check fails, and the normal Linux path runs. The session log ends `, Steam Input` when
it applies.

### Emulators under Steam on Wayland open on XWayland, and the virtual pad is found by its GUID

On the Arch laptop (KDE Plasma on Wayland, native Steam, Xbox Series X pad over Bluetooth), v1.6.16
started from a Steam shortcut with Steam Input on drove the app's menus but no emulator: Dolphin,
xbased and gopher64 all ignored the pad. The emulators' configs were not the cause; Dolphin's
`GCPad1/Device = SDL/0/Xbox Series X Controller` named the pad SDL showed it. Counting evdev events
on the two pads while buttons were pressed showed where input stopped (2026-12-25):

| Focused window | Window | Steam overlay in the process | Physical pad | Steam virtual pad |
|---|---|---|---|---|
| GillCube | X11 (the app's own relaunch) | yes | 22 | 16 |
| Dolphin (sharun AppImage) | X11 | no | 212 | 0 |
| xbased (SDL3) | native Wayland | yes | 6 | 0 |

Steam feeds its virtual pad only to a window it counts as the game's, and it finds that window
through X11 and its overlay (see "Steam on a Wayland desktop needs the app on X11"). The app moved
itself to XWayland but started emulators with the Wayland session untouched, so SDL3 emulators
(xbased, gopher64) opened native Wayland windows. Dolphin's AppImage runs through sharun, which
clears `LD_PRELOAD` unless `SHARUN_ALLOW_LD_PRELOAD=1`, so Steam's `gameoverlayrenderer.so` never
loaded into it even on X11.

On Linux under Steam (`SteamAppId` set), `EmulatorManager.ApplySteamWindowEnvironment` now sets
`SHARUN_ALLOW_LD_PRELOAD=1` when the overlay is in `LD_PRELOAD`, and on a Wayland session with
`DISPLAY` set it applies the same XWayland settings as a hosted stream: no `WAYLAND_DISPLAY`,
`QT_QPA_PLATFORM=xcb`, `SDL_VIDEODRIVER`/`SDL_VIDEO_DRIVER=x11`, `GDK_BACKEND=x11`. After the change
all three emulators opened X11 windows with the overlay loaded, the virtual pad sent events to
xbased (0 before, 14 after) and every game responded. With Steam Input off for the shortcut the
physical pad showed through and all three still worked.

The same run showed Steam Input was never detected: the session line had no `, Steam Input`.
SDL reads Steam's `SteamVirtualGamepadInfo` file and reports a virtual pad with the name and
vendor/product of the pad behind it, so Godot's `vendor_id`/`product_id` gave `045E/0B13` while the
GUID `030079f6de280000ff11000001000000` still carried `28DE/11FF`. (The Switch Pro in the note
above may have had no entry in that file.) `InputLayer.IsSteamVirtualPad` now reads the vendor and
product from the GUID, as the controller report already did, and falls back to the joypad info.
The session lines then ended `, Steam Input`.

Not covered: PC games and recomps start through other paths and still inherit the Wayland session;
the in-game overlay (L3 + R3) is Windows only, so it does not open on Linux either way.

### RetroArch on Linux pins XDG_CONFIG_HOME to its AppImage home

The RetroArch AppImage keeps its assets, controller profiles and cores in
`RetroArch-Linux-x86_64.AppImage.home/.config/retroarch`, and the AppImage runtime makes that
folder RetroArch's `HOME`. RetroArch reads `$XDG_CONFIG_HOME/retroarch` before `$HOME/.config`,
so on a session that exports `XDG_CONFIG_HOME` (an Omarchy user's Hyprland setup did) it used the
user's real `~/.config/retroarch`: no menu icons, and no autoconfig profiles. Reproduced on the Arch
laptop on 2026-10-17 by setting the variable: the Switch Pro went from "configured in port 1" to
"not configured", and the playlists moved to `~/.config`. `launch_env` now sets
`XDG_CONFIG_HOME` to the AppImage home's `.config` on Linux, which restored both with the session
variable still set.

### gopher64 assigns ports through its own command line

gopher64 binds a port only to a controller whose `SDL_GetJoystickPathForID` path is stored in
`input.controller_assignment`; an empty assignment means keyboard only, and the shipped config also
had `controller_enabled` false for every port. The path (`XInput#0` on Windows, a device node on
Linux) is the emulator's own SDL view and cannot be derived from Godot.

gopher64 can do it itself without opening a window: `--list-controllers` prints `Controller N:
<name>` with `None` as entry 0, and `--assign-controller N --port P` stores that controller's path.
The meta block `controller_commands` describes this. At launch the app runs the list command in the
game's environment, matches players to listed names (in XInput-slot order, so same-named pads keep
their order; by position under Steam Input), runs one assign per player, then sets
`controller_enabled` for player ports and clears the rest. Measured on 2026-10-17: Windows stored
`XInput#0` for a wired Xbox One, and the Arch laptop assigned both of its pads; each ran an N64
game.

### Dolphin addresses pads by XInput slot

`SDL/{n}/{name}` depended on Dolphin's SDL naming each pad the way the probe's borrowed `SDL3.dll`
did, which failed under Steam Input as above. Every player the layer starts is an XInput device
(passed through or a ViGEm pad), so Dolphin's own XInput backend reaches each one as
`XInput/{xinput_index}/Gamepad`. Its input names match SDL's except the face buttons, so the section
option `binding_value_replacements` renames `Button S/E/W/N` to `Button A/B/X/Y` inside each
player's port, keeping any custom remap. Dolphin no longer needs the probe, which saves about two
seconds per launch.

### Device references come from probing the emulator's own SDL view

The index macros were measured with only virtual pads visible, which made "player N is device N"
true by construction. A mix of physical and virtual pads breaks that, and the measurements also
showed the old rules were coincidences:

| Old macro | What it really was | Broke when |
|---|---|---|
| `{sdl_index_after_hidden}` (PCSX2, DuckStation) | the SDL player index, which is the XInput slot | a Switch Pro was attached: we wrote `SDL-4/`, the pad was player index 3 |
| `{sdl_index}` (Dolphin, melonDS, snes9x) | position in a list containing only our pads | any physical pad passed the filter |

At launch the layer now runs `SdlEnumerationProbe`: a child PowerShell process started with the
emulator's exact environment, loading the emulator's `SDL3.dll` or `SDL2.dll`. Being a child of the
app, it is hooked by Steam the same way the emulator is. It returns the device list twice, with the
launch filter and with the filter cleared through override-priority hints (SDL lets environment
variables beat normal-priority hints). Each player is matched to a device by VID/PID first, with
the SDL player index breaking ties between pads of the same model and standing in when no VID/PID
matches. SDL 3 sets the player index from the XInput slot; SDL 2.0.14 (RetroArch's) numbers players
in list order, so the index alone named the wrong pad there.

| Macro | Resolves to | Used by |
|---|---|---|
| `{xinput_index}`, `{sdl_player_index}` | the player's XInput slot | Dolphin (`XInput/{xinput_index}/Gamepad`); PCSX2, DuckStation |
| `{sdl_list_index}` | the player's position in the probed list | RetroArch, melonDS, snes9x, Azahar, Flycast |
| `{sdl_name_index}` + `{controller_name}` | name as the emulator's SDL reports it, and its occurrence among same-named devices | none since Dolphin moved to XInput slots |
| `{controller_guid}` | the probed GUID | ares |

`controller_config.sdl_enumeration: "all"` selects the unfiltered list for emulators that number
filtered devices too (Flycast was seen listing four devices with two attached; Azahar wrote `port:2`
with two physical pads). The old macro names remain as aliases.

Dolphin, Flycast, melonDS, Azahar and snes9x link SDL statically, so the probe borrows another
installed emulator's `SDL3.dll`. That assumes names and order match across SDL 3 releases. Dolphin
was checked on 2026-10-17: four pads (three passed through, the Switch Pro on a virtual pad) each
drove their own player in Super Smash Bros. Melee, with `SDL/0/Xbox One Controller` and
`SDL/1/Xbox One Controller` telling apart two pads of the same model. The other four are unverified.

The probe adds about two seconds to a launch and runs only when a config needs a probed macro.
PCSX2 and DuckStation need only slots and skip it.

### RetroArch reads pads through its sdl2 driver

RetroArch's `xinput` joypad driver numbers its ports in DirectInput enumeration order and folds
XInput devices into that list by its own matching. With three Xbox pads and a virtual pad,
`input_playerN_joypad_index = <XInput slot>` reached no pad at all; the Bluetooth Series pad was not
recognised as XInput by that matching. The layer now writes `input_joypad_driver = sdl2` as a static
value and `{sdl_list_index}` from a probe of RetroArch's own `SDL2.dll`.

SDL 2.0.14 applies `SDL_GAMECONTROLLER_IGNORE_DEVICES_EXCEPT` while enumerating, so RetroArch sees
the virtual pad and the passed-through pads only, and the filtered list is the one it numbers from.
The first sdl2 attempt used the unfiltered list, which still held the Switch Pro itself: every index
was one too high and nothing pointed at the Pro's virtual pad. Checked on 2026-10-17 with the Pro on
a virtual pad and two Xbox pads passed through in Pokémon Emerald.

Flycast's second section changed meaning with this. It used to push "the physical pads" to ports C
and D by assuming they sat at the first indices. `other_devices: true` now assigns every probed
device that is not a player to the next ports, and stale `maple_sdl_joystick_N` keys from earlier
sessions are cleared first, since their indices may now name a different device.

### Dolphin ports 2 to 4 had neither bindings nor a controller type

The shipped `GCPadNew.ini` binds `[GCPad1]` only, and `Dolphin.ini` does not set `SIDevice1` to
`SIDevice3`, which default to no controller. The layer wrote a `Device =` line into ports 2 to 4 and
nothing else, so a second player had never worked in Dolphin.

Two section options close it. `bindings_from_section: "GCPad1"` copies port one's bindings into a
player's port when that port lacks them; Dolphin's SDL input names are the same for every gamepad,
so they transfer unchanged, and a port with its own bindings keeps them. A section can name its own
`config_file_relative_path`, which lets a `[Core]` section in `Dolphin.ini` set `SIDevice{port}` to
6 (standard controller) for players and 0 for empty ports.

### Our virtual pads are recognised by device ID and GUID together

A Bluetooth Switch Pro sleeping mid-session freed Godot device ID 0, and the virtual pad created a
moment later received it. The layer decided "ours" by asking whether the ID existed before the
session, so it took the virtual pad for the sleeping physical one and counted it as a player in the
next session. The pre-session set now holds `id:guid` pairs. A destroyed pad also stays marked as
ours until its disconnect arrives, since two sessions in quick succession otherwise saw the old
virtual pad as a physical one.

A physical pad that sleeps and wakes mid-session also arrives under a new `id:guid`. Two Xbox pads
did this during a long RetroArch session and were marked as ours, so the menus ignored them until
they disconnected again. A newly arrived device now counts as ours only when its VID/PID is the
virtual pad's `045E/028E`.

### A new virtual pad's XInput slot can appear after the pad itself

RetroArch logged `no new XInput slots appeared` on one launch, wrote no joypad index, and fell back
to slot 0: the physical pad. Controls worked, which hid that the layer was bypassed. The slot is now
re-measured on every poll of the enumeration wait, and the wait also continues until every virtual
pad has a slot.

### The controller report

`--controller-report` on the command line (or in Steam's launch options) writes
`user://logs/controller-report-<time>.md` after startup. For every installed emulator it starts a
session, runs the probe, and checks each device reference the layer would write against the probed
view, marking it OK, MISSING or WRONG DEVICE. It records whether Steam launched the app, whether the
overlay is loaded in the app and in the probe, the pads Godot sees with bus, VID/PID, backend and
XInput slot, and the XInput slots from both sides.

Two reading notes. An Xbox pad read through XInput reports bus USB even over Bluetooth, so the bus
column means something only for HIDAPI devices. Back-to-back sessions in a report reuse the virtual
pad without a reconnect event, so the second session waits out the three-second enumeration limit;
real launches are minutes apart.

### Steam launches, measured

Launched as a non-Steam shortcut, the app inherits `SteamAppId`, `SteamGameId`,
`SDL_GAMECONTROLLER_ALLOW_STEAM_VIRTUAL_GAMEPAD=1` and an `SDL_GAMECONTROLLER_IGNORE_DEVICES` list
that includes `0x045e/0x028e`, our virtual pad's identity. Every emulator inherits them in turn.
`gameoverlayrenderer64.dll` was loaded in the app and in Dolphin, a child of the app, so Steam hooks
the whole tree.

With Steam Input off for Xbox pads the physical pad came through as itself and the layer worked.
With it on, Godot saw the physical pad and our virtual pad both as `28DE/11FF`, and Dolphin reported
no controller: we had written `SDL/0/Xbox 360 Controller`, a name that does not exist inside a hooked
process.

With passthrough and the probe, the same launch works. Steam wraps all four pads, the Switch Pro
included, so every player passes through and no ViGEm pad is created:

```
Controller connected: Xbox One controller (GUID 0300fa67de280000ff11000000007801)
Controller connected: #controller_xboxone (GUID 0300ba66de280000ff11000000007801)
session started for 'ngc' with 4 player(s): 4 passed through, 0 on virtual pads.
GCPad2/Device = SDL/0/#controller_xboxone
```

The names are Steam's, one of them an untranslated localisation token, which only a probe running
inside the hook could have predicted. Godot's joypad info keeps the original VID/PID (`045E/02EA`
for the USB Xbox One, which Steam reports under a different product ID) while the GUID carries
`28DE/11FF`, so the launch log still identifies each physical pad. Those original IDs go into the
allowlist; Steam's pads reach the emulator anyway through
`SDL_GAMECONTROLLER_ALLOW_STEAM_VIRTUAL_GAMEPAD`.

### Android
Building needs the .NET 9 SDK (the project targets net9.0 for Android) and the Android SDK with
build-tools 36.1.0 and platform 36, matching Godot 4.7's template. The preset exports arm64 only.

- The application root is `OS.GetUserDataDir()` (the app's private `files` folder), because the
  executable's folder is read-only. `CacheManager` builds its cache paths from that root too: it used
  the executable's folder, so on Android the cache write failed and every launch re-downloaded the
  whole library (93 s for 14,232 games; 2 s from the cache).
- Touch: Godot turns touches into mouse events, so `GameListView` handles a press, drag and release.
  A drag steps the selection one item (carousel, list) or one row (grid) per item or row of finger
  travel, which keeps content moving with the finger; release speed adds up to 12 more steps as a
  fling. Selection happens on release without a drag, so starting a drag on a card does not jump to
  it; a double tap on the selected game activates it.
- `quit_on_go_back` is off and `MainScene` turns the back gesture into the `Back` action, so it
  closes whatever is open and does nothing on the game list. The settings Back and Select buttons
  had no handlers on any platform; Back now closes settings and Select sends `Select`.
- Windows-only features are hidden: the controller-mapping offer and its setting, and Prefer
  Discrete GPU. The controller-icons addon asks the display server to translate physical key codes,
  which Android does not support, so on Android it uses the physical code directly.
- The cover placeholder is transparent. It was white, which hid the white title on cards with no art.
- Emulators install as APKs. `AndroidApps` uses Godot's Java bridge (`JavaClassWrapper` and the
  `AndroidRuntime` singleton), so no Java plugin or gradle build is needed. It hands a downloaded APK
  to the system installer through the template's own FileProvider
  (`<package>.fileprovider`, which already shares the app's `files` folder), checks a package with
  `getLaunchIntentForPackage`, and opens the system uninstaller. The first install shows Android's
  "install unknown apps" prompt; every install shows the system confirm screen. Verified with
  Flycast 2.7 from its GitHub release on a Galaxy S25 Ultra, Android 16.
- `REQUEST_INSTALL_PACKAGES` and `QUERY_ALL_PACKAGES` are declared through
  `permissions/custom_permissions`; Godot's named options for them did not reach the manifest.
  Without `QUERY_ALL_PACKAGES`, Android 11+ hides other apps and every emulator reads as missing.
- An emulator is Android-ready when its `meta.json` has `android_package`, an `android` entry in
  `emulator_dir_name` (which holds only `installed_version.txt`) and an `android` install recipe that
  downloads the APK. On Android `IsEmulatorInstalled` asks the package manager, cores count as
  installed (RetroArch manages its own), and `UniversalInstaller` moves the download to
  `downloads/<emulator>.apk` and opens the system installer. The play button re-checks on
  `NotificationApplicationResumed`, so it updates when the user returns from the installer.
- `install_scripts` has a `.gdignore`, so Godot cannot pack it. The `android_bundle` editor plugin
  adds its files to Android exports with `EditorExportPlugin.AddFile`, and `ConfigManager` copies
  them to the app's `install_scripts` folder on every launch, so recipe changes ship with each APK.
- Games and BIOS live in `Documents/RomM` (`roms`, `bios`). Apps may write any file type into
  `Documents` and `Download` with ordinary file IO, so no All Files Access permission is needed;
  writing to a folder at the root of storage was denied. A stored path inside private storage is
  ignored on Android so older configs move to the shared folder.
- Emulators cannot read a file the frontend owns by path (Flycast has only legacy storage
  permissions, which Android 13+ ignores for non-media files), and Flycast rejects FileProvider
  links ("Storage access failed: Invalid URI"): its storage code accepts document URIs only. So
  the frontend holds a persisted Storage Access Framework grant over `Documents/RomM`, builds a
  document URI for the game inside that tree (`DocumentsContract.buildDocumentUriUsingTree`), and
  passes it with `FLAG_GRANT_READ_URI_PERMISSION` to the emulator's activity (`android_activity`).
  The first Play explains this and opens the folder picker; Godot's picker does not persist its
  grant, so `AndroidStorage` calls `takePersistableUriPermission` in the callback. A grant on a
  parent folder also counts.
- RomM serves games as zips; the bundled 7-Zip cannot run on Android, so downloads are unzipped
  with `System.IO.Compression`, taking the files under `roms/` as 7-Zip does on desktop.
- Launching without a game opens the emulator's launcher activity.
- Verified on a Galaxy S25 Ultra (Android 17), launched from the app: 4 Wheel Thunder (571 MB CHD)
  in Flycast 2.7, 4x4 Evo 2 (RVZ) in Dolphin 2609a from Play, a GBA game in RetroArch 1.22.2 with
  mGBA, and an N64 game with Mupen64Plus-Next GLES3. Dolphin takes the document URI from the intent
  data (`StartupHandler.getGamesFromIntent` reads ClipData, then data, then `AutoStartFile`).
- Emulators install from their APK when the recipe has an `android` entry: the app downloads it and
  opens the system installer. Google Play is used for an emulator with no APK recipe (DuckStation,
  Snes9x EX+) and for updating a copy that came from Play, since a Play build and a direct APK are
  usually signed differently and one cannot update the other (`ShouldInstallFromPlayStore`). Install
  and Update then open the Play listing (`market://details?id=`), because an app cannot install from
  Play itself. This was Play-first until the owner chose APKs first; Play avoided the unknown-apps
  prompt and gave automatic updates, at the cost of a Play Store round trip for every emulator.
  RetroArch's Android recipe uses the nightly, which targets SDK 36; Play Protect blocks the stable
  APK, which targets 28.
- `android_launch` describes the intent: `activity`, optional `action`, and `game` as `document`
  (the document URI is the data, Flycast, PPSSPP, Azahar), `document_extra:<name>` (the URI is also
  a string extra, Dolphin `AutoStartFile`, melonDS `uri`, DuckStation `bootPath`; the data carries
  the read grant) or `extra:<name>` (a file path, RetroArch `ROM`). `extras` adds more, with
  `{core_file}` and `{package}`; `restart_task` clears the emulator's task first.
- `android_alternate_packages` covers emulators whose Play and direct builds differ (Azahar:
  `io.github.lime3ds.android` on Play, `org.azahar_emu.azahar` on GitHub); whichever is installed is
  used. Launch details for melonDS, PPSSPP and Azahar were checked against their APK manifests;
  DuckStation's come from ES-DE, as it is Play-only. Dolphin's fallback is the APK Dolphin
  publishes beside each release (`dl.dolphin-emu.org/releases/<version>/dolphin-<version>.apk`),
  found through the same tags as the Windows build.
- On Android a system's emulators are ranked (`OrderForAndroid`): a standalone app with an APK
  recipe first, then RetroArch when it has a core for the system, then a standalone app that is only
  on Play; ties keep the map's order. So Dreamcast, N64, DS, PSP, 3DS, GameCube, Wii and PS2 use
  Flycast, gopher64, melonDS, PPSSPP, Azahar, Dolphin and ARMSX2; PS1, SNES and the older systems
  use RetroArch, ahead of the Play-only DuckStation and Snes9x EX+. RetroArch on Android reads BIOS
  files only from its own folder, which the app cannot write to, so `android_system_cores` puts PCSX
  ReARMed first for PS1: it has a built-in BIOS replacement, where SwanStation and Beetle PSX need a
  real BIOS. The system's settings list only
  emulators with an Android build and select the one a game would launch in
  (`GetMappedEmulator`). They used to show the first in the map, so N64 displayed gopher64 and its
  desktop options while games went to RetroArch, and RetroArch's core picker never appeared.
- RetroArch cores cannot be installed for the user: RetroArch loads cores only from its private
  folder, other apps cannot write there, shared storage is mounted non-executable, and RetroArch
  has no intent for downloading a core. The first Play of each core explains which core to fetch
  in RetroArch's Online Updater (names from libretro's core info files, `core_display_names`) and
  offers Open RetroArch; choosing it records the core under `[Android] CoresSetUp`, so later
  launches go straight to the game. `LIBRETRO` is passed as the bare core file name, which both
  the buildbot and Play builds resolve.
- RetroArch is the exception to Play-first. RetroArch Plus from Play requests no storage permission
  at all (Play forbids All files access), so it cannot open a game in `Documents/RomM` and returns to
  its menu; its log shows `Storage permission resolved (granted: 0)`. The libretro build requests
  `MANAGE_EXTERNAL_STORAGE`, so the recipe sets `android_needs_direct_build`: a Play-installed copy
  (installer `com.android.vending`, from `getInstallSourceInfo`) counts as not installed, the button
  reads "Replace RetroArch", and pressing it opens the system uninstaller, since the two builds are
  signed differently. Its cores go with it, so the recorded cores are cleared.
- Asking to uninstall another app needs `REQUEST_DELETE_PACKAGES`; without it the system uninstaller
  opens and closes at once with no message.
- RetroArch started with a missing core shows a black screen and stays idle instead of reporting
  it, and other apps cannot see its cores. So the core prompt records a core only when the user
  chooses I've Installed It; Open RetroArch records nothing, and the prompt returns until confirmed.
  On the test phone `mupen64plus_next` was recorded while RetroArch had only mGBA (its Load Core
  list), so every N64 Play opened a black screen and Android reported RetroArch as not responding.
  The system's settings now show **Installed in RetroArch** under Core: it reflects the record for
  the selected core, and turning it off brings the prompt back on the next Play.
- N64, SNES and PS2 have standalone Android apps: gopher64 (`io.github.gopher64.gopher64`, on
  Play, with the GitHub APK as fallback), Snes9x EX+ (`com.explusalpha.Snes9xPlus`, Play only; its
  GitHub releases stopped in 2023) and ARMSX2 (`com.armsx2`, GitHub only). Each takes the document
  URI as the intent data: gopher64's `SlintActivity` reads it in `get_launch_rom` (`android.rs`),
  ARMSX2's `MainActivity` alias hands it to `handleExternalLaunchIntent` (which also turns a `.cue`
  into its first track), and Snes9x EX+'s `com.imagine.BaseActivity` lists `content` VIEW
  intents. ARMSX2 publishes one APK per Android level; the recipe takes the
  `a11-armv8.2-sdk30` build, which runs on Android 11 and later on any ARMv8.2 phone. ARMSX2 needs
  a PS2 BIOS chosen in its own setup. mGBA and ares have no Android apps, so GBA and the ares
  systems stay on RetroArch. These three are not yet verified on a phone.
- `android_name` replaces `name` on Android, so the buttons read Install ARMSX2 and Snes9x EX+
  where the desktop says PCSX2 and Snes9x.
- Emulator settings fields apply on Android only when `operating_systems` lists `android`. Every
  current field writes a file inside the app's own folder or adds a launch argument, and Android
  emulators read neither, so Android shows none of them. RetroArch's Start in Fullscreen and menu
  combination used to appear there.
- Not done yet: multi-file games and save sync.

### macOS
The macOS preset exports one universal app (`binary_format/architecture="universal"`): Godot runs
`dotnet publish` once per architecture and ships both runtime folders,
`Contents/Resources/data_romm-frontend_macos_arm64` and `..._x86_64`, beside a fat
(`CAFEBABE`) executable. It exports from Windows. The bundle is ad-hoc signed by Godot's built-in
codesign (`codesign/codesign=1`) with the JIT, unsigned-memory and library-validation entitlements
.NET needs; Apple Silicon refuses unsigned code, and ad-hoc is the most a build without an Apple
Developer account can carry. It is not notarized, so the first open needs **Open Anyway** in
System Settings > Privacy & Security. The minimum is macOS 12, the floor for .NET 8.

**Data folder.** Every path the app builds starts at `ApplicationRootDirectory`. On macOS that is
`~/Library/Application Support/RomM Frontend` (`OS.GetDataDir()`). The layout under it is the one
Windows and Linux have next to the executable. Writing inside the `.app` would break its code
signature and fails when the app sits in /Applications. Windows and Linux stay portable.

**Install scripts travel as one zip.** The app writes a `.gdignore` into `install_scripts/` so the
editor leaves the folder alone, and Godot's export skips any folder holding one, include filter or
not. `build.sh`/`build.bat` pack the folder into `bundled/install_scripts.zip` (git-ignored), the
macOS preset includes that one file, and `ConfigManager.CopyBundledInstallScripts` unpacks it into
the data folder on every start, the way Android copies `res://install_scripts`. Files dropped
from a later version stay behind in the data folder; nothing reads a recipe that is not mapped.

**No 7-Zip.** macOS has the tools already: `MacArchives` unpacks zips with `ditto -x -k`, disk
images with `hdiutil attach -nobrowse -readonly` and a `ditto` of each top-level item (dot files
and the `Applications` symlink are skipped), and everything else with `tar` (libarchive, which
reads `.tar.xz`). The format comes from the bytes: `PK` at the start is a zip, `koly` 512 bytes
from the end is a disk image. ROM downloads go through `ZipArchive`, as on Android. The updater
uses `ditto` too.

**Installs keep symlinks.** ares, PPSSPP and snes9x ship frameworks whose `Versions/Current` links
`CopyDirectoryRecursively` would skip, which breaks the bundle. On macOS an install unpacks into a
staging folder under `downloads/`, then `ditto` copies it into the emulator folder. Without an
`extract_folder_regex` only the old `*.app` bundles are deleted first, so settings beside them
survive; with one, the folder is cleared to `preserve_on_reinstall` as on the other platforms.
Bundles are program files, and a bundle whose name carries the version (PCSX2's
`PCSX2-v2.9.153.app`) would otherwise pile up next to the new one.

**Executables inside bundles.** `executable_name` names the binary inside the bundle
(`Dolphin.app/Contents/MacOS/Dolphin`). `executable_regex` matches paths relative to the emulator
folder, and on macOS the candidates include every `*.app/Contents/MacOS/*` file, newest bundle
first, so PCSX2 uses `^PCSX2.*\.app/Contents/MacOS/PCSX2$`. The app starts the binary directly
with the emulator folder as the working directory, the same as elsewhere.

**Keeping each emulator in its folder.** Read from each emulator's source:

| Emulator | How its data stays in `emulators/<name>/` on macOS |
|---|---|
| Dolphin | `-u "{emulator_dir}/User"` |
| RetroArch | `--config retroarch.cfg`; `default_config/macos/retroarch.cfg` sets saves, states, system, cores, screenshots and playlists. Assets, info files and databases stay at RetroArch's default, `~/Library/Application Support/RetroArch`, where it unpacks the `assets.zip` from its bundle on first start. |
| ares | `--settings-file settings.bml` |
| PCSX2 | `portable.txt` beside the bundle: on macOS its AppRoot is the folder holding the `.app` (`EmuFolders::SetAppRoot`) |
| melonDS | A `portable` folder beside the bundle (`pathInit` steps out of `.app/Contents/MacOS`) |
| mGBA | `portable.ini` in the working directory (`mCoreConfigPortableIniPath`) |
| Azahar | A `user` folder in the working directory |
| DuckStation, Flycast, PPSSPP, gopher64 | `HOME` set to `{emulator_dir}/home` |

DuckStation looks for `portable.txt` beside its executable, which is inside the bundle and gets
replaced on every update. gopher64 does the same. Flycast and PPSSPP have no portable switch on
macOS. All four build their data folder from `getenv("HOME")`, so `launch_env` points `HOME` at a
folder inside the install and their data lands at:

- DuckStation: `home/Library/Application Support/DuckStation`
- Flycast: `home/Library/Application Support/Flycast` (VMUs in `data/`)
- PPSSPP: `home/.config/ppsspp` (the memory stick)
- gopher64: `home/Library/Application Support/gopher64` (the `dirs` crate reads `HOME`)

PPSSPP 1.20.4 has no `--memstick` option; a later version adds one. The app creates
`home/Library/Application Support` before launch because Flycast makes its folder with a single
non-recursive `mkdir`. Qt and Foundation paths (`QStandardPaths`, `NSUserDefaults`) ignore `HOME`,
so preferences those emulators keep there stay in the real user folder.

A symlink from `home/Library/Application Support/<Name>` back to the emulator folder would keep the
Windows layout. It also makes a folder that contains itself, and recursive walks of the folder
loop. So the paths are spelled out in `meta.json`.

**Per-OS values.** `relative_save_path` and `sync_save_path` values, and every
`config_file_relative_path`, may be an object keyed by OS with a `default` entry
(`{"default": "settings.ini", "macos": "home/Library/Application Support/DuckStation/settings.ini"}`).
`EmulatorMeta.ScopeToCurrentOperatingSystem` and `ResolveOsScopedValue` pick the current OS, then
`default`. A comparison of every resolved value before and after the change for Windows, Linux and
Android found no differences. The save store mirrors the same relative path, so on macOS
DuckStation's cards sit at `saves/duckstation/home/Library/Application Support/DuckStation/memcards`.

**Per-architecture recipes.** `HostPlatform.ResolveInstallRecipe` tries `<os>-<arch>` (`arch` is
`arm64` or `x86_64`) before `<os>`, and `{arch}` in a recipe URL, asset regex or core URL becomes
the running architecture. Every emulator here publishes a universal Mac build except gopher64,
which has only `gopher64-macos-aarch64.zip`, so its recipe is `macos-arm64` and Intel Macs do not
offer it. RetroArch's stable Mac folder holds only `RetroArch_Metal.dmg`, no cores bundle, so
cores come one at a time at first use from `nightly/apple/osx/{arch}/latest/{core}_libretro.dylib.zip`.

**Emulators without a build are hidden.** `GetSupportedEmulators` and `GetMappedEmulator` skip an
emulator with no recipe for this OS and architecture unless it is already installed
(`HasDesktopBuild`). Windows and Linux have a recipe for every emulator, so nothing changes there.
snes9x has no macOS recipe: its Mac version is a separate Cocoa app that keeps its settings and
saves through macOS's folder APIs, and RetroArch's snes9x core covers SNES.

**Other platform switches.** Dolphin's video backend is a separate macOS field defaulting to Metal.
Controller Setup and its first-run offer stay Windows-only, so emulators keep their own controller
settings (Manual). Add to Steam, XInput slots and Prefer Discrete GPU are off;
`DiscreteGpuPreference.ApplyToProcess` sets its NVIDIA and Mesa variables on Linux only. Emulators
close through `kill` and `pkill`, which macOS has. The updater downloads `romm-frontend-macos.zip`
only, moves the running bundle to `<name>.app.previous`, copies the new one into place, and puts
the old one back if the copy fails.

**Verified so far, from Windows only:** the export (fat executable, both runtime folders, the
recipes zip inside the `.pck`), every macOS recipe resolving to a live download for both
architectures, the archive detection against each real download, and each bundle's executable path
and top-level folder read from the downloads with 7-Zip. Nothing has run on a Mac yet; section 13
of the testing checklist covers that.

### Network connections
`HttpHandlers` resolves IPv4 and IPv6 in parallel and connects with whichever family answers first,
which removed a 5 s stall on Linux (see Startup). It used to try only that family. On a network with
no IPv6 route a host with an AAAA record answered IPv6 first and every connection failed with
"Network is unreachable" (the libretro buildbot from the phone on Wi-Fi). Now, when every address in
one family fails, it tries the other family before giving up.

### Android save locations (survey for save sync)
Save files on Android follow the same Sigil layouts as desktop; what varies is whether another app
can reach the folder. Android 11+ blocks every other app from `Android/data/<package>`, including
through the folder picker. `Android/media/<package>` and ordinary shared folders are reachable with
All files access or a folder grant, and an emulator that publishes a DocumentsProvider can be granted
like any folder.

Checked on a Galaxy S25 Ultra, Android 16:

| Emulator | Saves | Reachable |
| --- | --- | --- |
| Flycast 2.7 | `Android/data/com.flycast.emulator/files/data/`: per-game `{dc_vmu_id}_vmu_save_A1.bin` (`T-9708N_vmu_save_A1.bin` for 4 Wheel Thunder), shared `vmu_save_A2.bin`, `dc_nvmem.bin` | no; no DocumentsProvider |
| Dolphin (Play) | `Android/data/org.dolphinemu.dolphinemu/files/`: `GC/<region>/Card A/`, `Wii/` | yes, through its `features.DocumentProvider` with a one-time grant |
| RetroArch (nightly) | `Android/media/com.retroarch.aarch64/RetroArch/saves` and `states` (from its log) | yes, with All files access |

Still to check: PPSSPP and Azahar (both ask for a storage folder on first run, which can be under
`Documents/RomM`), melonDS (can save next to the ROM), DuckStation.

Emulator names for save sync follow Sigil's layout ids: the libretro core name for RetroArch, and
`flycast_standalone`, `dolphin_standalone`, `duckstation`, `pcsx2_standalone` (also ARMSX2),
`ppsspp_standalone`, `azahar`, `melonds`, `mgba_standalone` for standalone emulators. snes9x, ares
and gopher64 have no row of their own, so the libretro default (`{stem}.srm`) applies.

---

## Game streaming

Prototype in `scripts/streaming/`, measured 2026-11-10 on Windows 11 with an RTX 5080, FFmpeg
9.0.2 for capture and encoding, and Blender 5.2's FFmpeg 8.1 libraries for decoding. Start it with
`-- --stream-host=title:<regex>` on one copy and `-- --stream-join=<address>` on another;
`--stream-window=x,y,w,h` places the window for tests.

### How a frame travels

The host runs `ffmpeg` with the `gfxcapture` source (Windows.Graphics.Capture), which finds a
window by handle, title or program name (`window_exe=retroarch.exe`) and captures it even when
other windows cover it. NVENC encodes with no B-frames, no look-ahead and a two-frame rate buffer,
and ffmpeg writes FLV to its output. GillCube splits each frame into 1200-byte UDP packets with a
small header (`StreamProtocol`). The guest rebuilds frames (`FrameReassembler`) and decodes them
in-process through libavcodec (`StreamDecoder`). The guest view uploads the three picture planes
as textures each frame, and a shader converts them to colour.

### Measured delay

A window drawing its frame number as 16 black and white blocks was captured, and the counters in
the source window and the guest view were read from the same screen grab, so display delay cancels
out. Host and guest ran on the same PC.

| Pipeline | Average behind the source |
|---|---|
| ffmpeg to ffmpeg over UDP, shown by `ffplay` | 2.6 frames, about 43 ms |
| GillCube host to GillCube guest, decoded in-process | 1.1 frames, about 18 ms (120 samples) |

Decoding takes about 3 ms per 1280x720 frame on one CPU thread.

### Linux, both directions, across the network

Measured 2026-11-11 between the Windows PC and the Arch laptop (KDE on Wayland, RTX 3060, system
FFmpeg 9.0.2) over the home network. The numbers are the guest's own status line, logged every
five seconds. Glass-to-glass delay across two machines has not been measured.

| Host | Guest | Frame rate | Ping | Decode to screen | Frames lost |
|---|---|---|---|---|---|
| Windows, `gfxcapture` + NVENC | Arch, system avcodec 63 | 45 to 49 fps | 2 to 3 ms | 7 to 10 ms | 0 |
| Arch, `x11grab` + NVENC | Windows, Blender's avcodec 62 | 55 to 60 fps | 1 to 3 ms | 3 to 4 ms | 0 |

The Windows host delivered under 50 fps from a 60 fps source here and in the same-PC test. The
cause was the capture's frame-rate cap; see "The capture cap must sit well above the target"
below. The Arch host captured an XWayland window by
id (`--stream-host=x11:0x2e00037`) and the guest's picture was confirmed to carry the changing
counter.

A process started over SSH has to find the session's X display. The login manager keeps its own X
server on `:0`, owned by root, and the session's XWayland was `:1`. `remote-run.sh` now picks the
socket in `/tmp/.X11-unix` that the user owns.

### The capture cap must sit well above the target

The stream targets 60 fps always. `gfxcapture=max_framerate=60` delivered 45 to 50. Windows drops
any captured frame that follows the previous one by less than the cap's interval, and a 60 fps
window shows its frames at gaps that wobble around 16.7 ms: on a 59.94 Hz monitor some gaps fall
just short, and on a 165 Hz monitor they alternate between 12 and 18 ms. Each short gap loses a
frame.

Measured 2026-11-11, frames encoded in 6 seconds from a test window on the 59.94 Hz monitor:

| Capture setting | Window drawing 60 fps | Window drawing 50 fps |
|---|---|---|
| `max_framerate=60` | 290 to 300 | 267 to 274 |
| `max_framerate=240` | 360 | 301 |
| `max_framerate=240` and the limiter | 357 | 298 |

The host now captures with the cap at four times the target and limits the rate afterwards with a
`select` filter that works as a store of passes: each second adds 62, the store holds at most two,
and a frame goes through when a pass is available. A steady 60 fps game keeps every frame at its
own timing with no added delay, and the two spare passes a second cover consoles that run slightly
above 60. ffmpeg's `fps` filter was not used because it holds each frame until the next arrives.
End to end the guest then showed 59 to 60 fps. The limiter has not been run against a window
drawing faster than 60, and the 18 ms delay figure above was measured before this change.

No part of this needed faster code: at 60 fps the C# side spends about 3 ms a frame decoding and
well under 1 ms packing and sending. If a measured stage ever misses 60 fps the plan is to move
that stage to native code (the encoder moving in-process is the likely first candidate, which
would also allow keyframes on request).

### Getting ready for the internet

Three changes on 2026-11-11, ahead of the first test across the internet:

- The picture's bitrate is `[Streaming] BitrateKbps` in `config.cfg`, 10,000 by default and held
  between 1,000 and 50,000. It was fixed at 20,000, more than many home connections can upload.
  There is no row for it in Settings yet, and nothing adapts it to the connection.
- The host logs what it sent every five seconds: frames captured, keyframes, sound frames, Mbit/s
  to each guest and guest controllers. A guest's dip in frame rate can then be set against the
  host's own rate. On the test window the host logged 60 fps and 2.7 Mbit/s.
- The guest's "ran dry" count for sound now rises only while sound packets are still arriving. A
  Windows host sends nothing while the game is silent, and the count used to treat every silence
  as a fault.

### The capture cap also divided the bitrate by four

Found 2026-11-11 from the host's log of the first run over a phone hotspot: the picture used
2.7 Mbit/s of a 10 Mbit/s setting, moving exactly in step with the frame count. An encoder shares
its bitrate out per announced frame. `gfxcapture=max_framerate=240` announces 240 fps, the game
delivers 60, so each frame got a 240th of a second's worth of data and the stream ran at a quarter
of its setting. Every stream since the 60 fps fix was affected, the lobby tests included.

Measured on a detailed 1280x720 test window with `-b:v 10000k`: 2.2 to 2.5 Mbit/s. Declaring the
real rate with `-r 60` is refused alongside `-fps_mode passthrough`, and the other frame-rate
modes bring back the dropped frames. `StreamEncoderArguments.EncoderOptions` now multiplies the
bitrate and maximum rate it gives the encoder by announced rate over real rate (40,000k for a
10,000k setting) and leaves the buffer at two real frames. The same window then encoded at 9.4 to
9.7 Mbit/s. Linux is unaffected: `x11grab` announces the rate it delivers.

### Where the picture's delay comes from

On 2026-11-11 the owner reported a clear delay on the Arch guest while the same controller's input
looked prompt on the host's own screen. So the path from guest to host was fine and the picture's
way back was slow. Measured that evening:

| Stage | Result |
|---|---|
| Host: window to encoded frame, plus decode, same PC, 800x450 window | 6 to 8 ms (270 samples) |
| The same with a 3840x2160 window scaled to 1920x1080 | 7 ms (120 samples), decode 1.3 ms |
| Network, home Wi-Fi | ping 1 to 4 ms |
| Network, laptop tethered to a phone | ping 25 to 80 ms, one-way delay 12 to 48 ms, uneven |
| Arch guest, decoded frame to upload | 4 to 15 ms |
| Arch guest, frames shown over the phone | 40 to 58 a second of 60 sent, none lost |

The host is not the problem, at any window size. Over the phone the network is the largest part,
and frames arrive in bursts, so the guest, which shows only the newest, skips about ten a second.
The guest's own display path had not been measured and had two avoidable costs, both changed:

- The library behind the stream view was still drawn every frame. The view now hides the current
  scene while open and gives the focus back when it closes.
- The view waited for the screen's refresh, which also set how often controllers were read. While
  open it now turns V-Sync off, runs the loop at 240 a second and turns low-processor mode off,
  then puts all three back.

The guest logs a line every five seconds with frames arrived, decoded and shown, the longest wait
between frames, decode time, loop rate, ping and controller states sent. On the desktop the loop
held 240 a second with a longest pass of 4 to 5 ms. The Arch guest has not been run with these
changes yet.

The measuring method changed too. The test guest writes the clock's frame counter, read from each
decoded picture, to the file named by `ROMBOX_TEST_CLOCK_FILE`, and a script compares it with the
counter read off the clock window. Reading the guest window off the screen failed that day: the
test clock was 800x100, and the new 16:9 crop cut it to its middle 178 pixels. Use a 16:9 clock.

### Frames are shown on the host's spacing, after a short adaptive wait

Over a phone's hotspot the guest lost no packets and still showed 40 to 58 frames a second of 60.
Frames arrived in clumps, and the view showed only the newest each loop, so a clump became a
pause followed by skipped frames. `StreamPlayout` now holds each decoded frame until the host's
own spacing is restored. It measures how much each frame's travel time exceeded the shortest
recent one, over about five seconds, and waits long enough to cover 95% of them, up to 80 ms. The
wait changes by at most 1 ms per quarter second so it never shows as a jump.

Measured on one PC with `ROMBOX_TEST_STALL_MS`, which stops the guest's receive thread for a random
time about five times a second:

| Arrival | Longest gap between frames | Wait chosen | Shown of 60 |
|---|---|---|---|
| Steady | 35 ms | 1 ms | all that arrived |
| Stalls of up to 40 ms | 52 to 57 ms | 17 to 21 ms | 59.4 to 59.8 |

The wait is delay added on purpose: smoothness is bought with it. On a steady connection it costs
about 1 ms. Not yet run on the Arch guest or over a real phone connection. Packet loss is a
separate problem and still unhandled; no session so far has lost a packet.

### Bitrate is the lever; preset and gradual refresh are not

Measured 2026-11-12 with the bundled FFmpeg 9.0 on an RTX 5080, encoding five seconds of a
1920x1080 60 fps Mandelbrot zoom (detailed, always moving) and comparing each result with the
source. PSNR in dB, higher is better. All runs used `-tune ull`, no B-frames and a two-frame buffer.

| Change from today's settings (H.264, `p1`, keyframe each second, 10 Mbit/s) | Average PSNR |
|---|---|
| Today | 28.19 |
| Preset `p4` | 28.23 |
| Gradual refresh every 0.5 s (`-intra-refresh 1 -g 30`), `p1` | 27.98 |
| Buffer of four or eight frames | 28.26 |
| 20 Mbit/s | 30.52 |
| 30 Mbit/s | 32.45 |
| HEVC at 10 Mbit/s (different container, compare with H.264 at 30.41 in that run) | 31.07 |
| AV1 at 10 Mbit/s (same run) | 31.58 |

At 5 Mbit/s `p4` gained 0.8 dB over `p1`; at 10 it gained nothing. Gradual refresh was expected to
remove a once-a-second dip at each keyframe. There is no such dip to remove: the two-frame buffer
already holds a keyframe to nearly the size of any other frame, and the worst frames were the same
in every run. So the encoder settings stay as they are, and the bitrate became a setting.

Gradual refresh does work with the guest's decoder: a stream cut at an arbitrary frame and given
the parameter sets produced a clean picture after 44 to 59 frames with a 0.5 s refresh (69 to 114
with 1 s), against 10 to 55 with keyframes. Its real use is healing after packet loss in half a
second with no keyframe. It needs the guest to stop waiting for a keyframe and to send parameter
sets with the first packet, which older guests do not do, so it waits until a session has
actually lost packets. Roughly doubling the bitrate is worth more than switching codec.

### Session Settings

Settings > Session Settings, added 2026-11-12. For hosts: Picture Quality (5, 10, 20, 30 or
50 Mbit/s; a value typed into `config.cfg` shows as the nearest), Picture Size (720p, 1080p,
1440p) and Games Wider Than 16:9 (send the middle, or the whole window). For guests: Smooth Out an
Uneven Connection (the playout's hold) and Show Connection Details (the line at the top of the
stream; a lost connection is shown either way). All are stored under `[Streaming]`. Host choices
are read when a game starts (`ConfigManager.BuildStreamEncoderSettings`). The page was captured
with `--ui-capture-view=settings --ui-capture-settings="Session Settings"`; it has not been used
with a controller, and 1440p has not been streamed.

From 1.5.0 GillCube is a rolling release. The updater reads only GitHub's latest full release, and
Get Test Builds Early, the go-back offer and the `[Updates]` section of `config.cfg` are gone; an
existing `[Updates]` section is erased on the next save. 1.5.0 is numbered above the last test
build (1.4.96), so every copy, test or full, is offered it.

### A window wider than 16:9 loses its sides

A console game on an ultrawide monitor sits in the middle of its window with empty space either
side. Streaming the whole 5120x2160 window sent that space too, and a guest on a 16:10 laptop saw
the game small, with bars on all four sides. The host now cuts the window to its middle 16:9
before scaling (`StreamEncoderSettings.WidestAspect`, through `gfxcapture`'s `crop_left` and
`crop_right`). A 1200x300 test window streamed as its middle 534x300 at 60 fps. A game that really
draws across an ultrawide window loses its edges; set `WidestAspect` to 0 to keep them.

### FFmpeg on Windows comes from tools/ffmpeg/windows

`build.sh` copies `tools/ffmpeg/windows` into the Windows build when the folder exists, and the
folder is ignored by git because it is about 155 MB (`avcodec-63.dll` alone is 91 MB).
`tools/ffmpeg/README.md` says which build to fetch. Bundling it roughly adds 60 MB to the Windows
zip; fetching it on first use, the way emulators are installed, is the alternative and has not
been built.

### Guest controllers

The guest reads its controllers through Godot every frame (`StreamGuestPads`) and sends each one's
whole state in a 22-byte packet: on every change, and again every 100 ms. A lost packet is
corrected by the next one, so input needs no acknowledgements. Each packet carries a sequence
number and the host drops any that arrive out of order. The host hands the state to a virtual
Xbox 360 controller on its receive thread (`StreamHostPads`), without waiting for a frame.

| Host | How the controller is made | What the player needs |
|---|---|---|
| Windows | ViGEmBus through `Nefarius.ViGEm.Client` | the ViGEmBus driver, installed once |
| Linux | `/dev/uinput`, reporting the xpad driver's name, ids, buttons and axes | write access to `/dev/uinput`, which Steam's udev rule grants |

A controller appears on the host when its first packet arrives and goes when the guest unplugs
it, leaves, or times out. At most four exist at once. A controller keeps its slot on the guest for
as long as it stays plugged in, so unplugging one never moves another player.

Measured 2026-11-11 with `--stream-test-input`, which sends a made-up controller pressing A twice a
second and swinging the left stick. Windows host, read through XInput: 13 changes of A in 6
seconds and the stick from -32764 to 32764. Arch host, read through evdev: 12 changes and -32761
to 32761, on a device reporting `045e:028e` version `0114`. Real controllers on the guest, and how
long a press takes to reach the host's game, have not been tested.

Three rules came out of testing:

- A guest that stops sending has its controller let go after 400 ms. Without this, a guest whose
  connection dropped while holding a direction kept holding it for the five seconds until the host
  timed the guest out.
- While the stream view is open the rest of GillCube ignores the controller
  (`AppInstance.IsControllerInUseElsewhere`), and only the keyboard's Escape closes the view. Every
  controller button belongs to the host's game.
- The guest sends a resting controller while its window is unfocused, because Godot keeps reading
  controllers in the background.

`ViGEmPadBackend` is created through a separate non-inlined method so the ViGEm assembly loads on
Windows only, the rule the earlier input layer learned on Linux. Host and guest on one PC is a
test-only setup: the guest would see the host's virtual controller as one of its own and send it
back, up to the four-controller limit. `--stream-test-input` avoids that by reading no real
controllers.

Host Session checks first whether this computer can plug in controllers
(`StreamVirtualPadBackends.FindMissingRequirement`). On Windows without ViGEmBus the player is told
what the driver is for and chooses between installing it, hosting without guest controllers, and
cancelling; nothing is downloaded before that choice. The install is `VirtualPadDriverInstaller`,
brought back from the input layer removed on 2026-11-01: it downloads ViGEmBus 1.22.0, checks the
file's size and publisher and runs it with one Windows permission prompt. On Linux without access
to `/dev/uinput` the notice names Steam or the steam-devices package and offers to host anyway.
Neither notice has been seen on a real machine: the test PC has the driver and the Arch laptop has
access. A `pkexec` install of the udev rule for Linux is not written.

### Sound

Sound is always 48 kHz stereo Opus in 10 ms frames at 128 kbit/s, one frame per UDP packet with a
sequence number, so it needs no format packet. Opus runs through Concentus, a C# port, on both
ends; neither side needs a native Opus library. The decoder fills gaps of up to five packets with
Opus's own concealment and drops a packet that arrives after a later one.

| Host | What is captured | How |
|---|---|---|
| Windows | the captured program and the programs it starts | WASAPI process loopback (`WindowsProcessAudioCapture`), Windows 10 version 2004 and later |
| Linux | everything the default output plays | `ffmpeg -f pulse -i @DEFAULT_MONITOR@` with 10 ms fragments (`PulseAudioCapture`) |

Process loopback keeps the host's voice chat and notifications out of the stream, which matters
because a guest in the same call would otherwise hear themselves. The Linux host does not have
that yet; per-program capture there means PipeWire directly.

The guest plays through an `AudioStreamGenerator`. Godot's output takes sound in pieces of about
20 ms and a frame lasts 16 ms, so the generator is topped up to 50 ms each frame. Sound beyond
that waits outside the generator, where it can still be skipped: more than four frames waiting
means the guest has fallen behind, and all but the newest are dropped. Pushing everything into
the generator as it arrived left 100 ms waiting with no way to take it back.

Measured 2026-11-11 with a 440 Hz tone at a peak of 0.004, all three ways (same PC, Windows to
Arch, Arch to Windows): 100 frames a second played, the tone's level arriving intact, no packets
lost, 30 to 60 ms waiting on the guest, and no skips or dry runs after startup. Nobody listened to
it, and the delay from the host's speaker to the guest's has not been measured; sound and picture
are not yet aligned with each other.

### The lobby streams; guests need only GillCube

Decided 2026-11-11 after a hand-run test where Dolphin gave the guest's controller no player: the
controller was plugged in after Dolphin had started, and nothing had told Dolphin about a second
player. The lobby (Start menu, Host Session and Join Session) now arranges the whole session, and
emulator netplay is no longer offered. The netplay code is still in the project and is due for
removal once streaming has proven itself.

What the lobby does when the host presses Start (`MainSceneNetplayHandler.StartHostedGame`):

1. Opens the stream's UDP port and reserves one virtual controller for each controller a guest
   reported (`StreamHostNode.ReservePads`). Each guest's reservation is keyed by its lobby peer id.
2. Waits up to three seconds for Godot to list the new controllers. Emulator controller settings
   are written from the controllers Godot can see.
3. Sets `InputLayer.IsStreamSessionRequested` and launches the game. The flag forces a controller
   session, so every player is written into the emulator's settings on Windows outside Steam too,
   which the 2026-11-01 decision otherwise leaves alone. The host's own controllers come first and
   the guests' follow in the order they were plugged in.
4. Waits for the emulator's window, starts capturing it and its sound, and tells the guests the
   address and port.

Each guest then opens the stream view and says hello with its lobby peer id, which is how the host
matches it to its reserved controllers. A reserved controller stays plugged in when its guest
unplugs or drops, so the other players keep their numbers. When the game closes the host stops the
stream and the guests return to the lobby.

A guest is ready as soon as the host has picked a game. The checks netplay needed (owning the
game, the emulator, its version, a matching file, the same RomM server) are skipped for guests,
and Host and Join are offered for every library source. The join code now carries the stream's
port, which UPnP maps alongside the lobby's.

Confirmed by the owner on 2026-11-11 with a Windows host and the Arch laptop as guest. Not covered:
a Linux host from the lobby (it captures the whole X display and has not been run), more than one
guest, and a guest joining after the game has started.

Open problems from that day:

- An ultrawide game was streamed in its own shape, so a guest with a 16:10 screen saw bars above
  and below. Fixed the same day; see "A window wider than 16:9 loses its sides" below.
- The Arch guest crashed with a segmentation fault when it was stopped during a stream. This is
  older than streaming: the same crash is in the laptop's log from 2026-10-06, the stack is in the
  NVIDIA driver on the main thread during shutdown, and it happens whenever `remote-run.sh stop`
  ends the app.
- Windows capture stops at 4096 pixels wide with H.264, so large windows are scaled to fit
  the host's Picture Size before encoding (`StreamEncoderSettings.MaximumWidth`). The sizes
  offered are 720p, 1080p (the default), 1440p and 2160p. See "Streaming at 4K" below.
- On Windows, a game that is not the foreground window may ignore controllers (Dolphin does unless
  Background Input is on).
- The startup offer to reopen through Steam drops command-line switches, `--netplay-host` among
  them.

### Streaming at 4K

Picture Size in Session Settings offers 2160p (3840x2160) since 2026-11-13. A host that picks
it has each frame cut into four strips (`-slices 4`), and a guest's decoder works on the strips
of one frame on four threads. Frame threading stays off because it holds frames back.

Measured with a 3840x2160 test window on the owner's PC (NVIDIA encoder) at 30 Mbit/s:

- The host captured and encoded at the same rate as at 1080p and 1440p.
- A GillCube guest on the same PC decoded a frame in 4.9 ms on one thread.
- The Arch laptop (i7-11800H) decoded a frame in 8.5 ms on one thread and 7.2 ms with strips.
  It showed about 53.5 of 56 frames a second, against 55 of 56 at 1080p.
- Edge as a browser guest showed every frame, 10 ms after the host sent it.

The test window only drew 56 frames a second, so a full 60 has not been seen at 4K. 4K at
30 Mbit/s and above has only run over the home network; whether it holds over the internet
depends on the host's upload speed.

### What the lobby no longer checks

The lobby was built for emulator netplay, where every player ran the game and so needed the
same emulator version and the same game file. A streamed session runs one copy, on the host.
`AppliesEmulatorNetplayRules` in `MainSceneNetplayHandler` is false, which turns off the
version rule that could ask a host to change their emulator before Start Game unlocked, and
the hashing and comparing of game files. The code stays until the old netplay is removed as a
whole.

### Guests in a web browser

A guest can join from a web page with nothing installed. The page is `web/join/index.html`: one
file with no dependencies, which connects straight to the host's GillCube. The host shares a link
from the lobby with "Copy Browser Link".

**How the browser reaches the host.** The connection is WebTransport, which is HTTP/3 over QUIC,
which is UDP. `WebTransportListener` opens it with .NET's `System.Net.Quic` and speaks only the
part of HTTP/3 a browser needs: the settings exchange and the CONNECT request that opens a
session. It listens on the UDP port one above the stream's (55451), which the lobby asks the
router to open along with the others.

**How the browser trusts the host.** A browser refuses a server whose certificate no authority
signed, and a home PC cannot get a signed one. WebTransport has an exception made for this case:
the page names the certificate's SHA-256 fingerprint when it connects, and the browser accepts
exactly that certificate. Browsers attach conditions, all met in `MakeCertificate`: an ECDSA P-256
key, a life of at most 14 days (GillCube makes a new certificate for every lobby and gives it 10),
and the version 3 form, which .NET only writes when the certificate has an extension. The first
attempt had no extension and Chromium answered with the TLS alert "certificate unknown".

**The link.** `https://howdodownhill.github.io/rombox/join/#<address>:<port>/<fingerprint>`.
The address is the host's internet address and its home-network address, separated by a comma,
and the page tries both at once. The user's first test opened the link on the hosting PC itself
and never connected: the link held only the internet address, and the router did not pass the
connection back inside.
Everything after `#` stays in the browser and is never sent to the server that serves the page.
The link is long because the fingerprint is 43 characters. A short code would need a service
that looks codes up, and GillCube has none.

**Why the page must be served over HTTPS.** Browsers only offer WebTransport and the decoders to
pages from a secure address. That rules out the host's own PC serving the page, for the same
certificate reason. A page on `localhost` or opened from a file also counts as secure, which is
how the tests run.

**One stream per message.** .NET's QUIC has no datagrams, so each frame, sound packet and
controller state travels on a short stream of its own. A lost packet is resent and delays only
its own message. Frames can then finish out of order, so the page decodes strictly by frame id
and waits for a missing one. When a browser's connection cannot keep up, more than six frames
are waiting to leave, and `WebTransportSession` drops frames until the next keyframe. The page
sees the gap and restarts from that keyframe.

**The messages are the UDP packets.** A browser guest sends and receives the packets in
`StreamProtocol`, unchanged, so `StreamHostSession` treats it as a guest like any other:
`AddLink` registers a way to reach it, `Receive` hands its packets to the same handler as UDP,
and controllers, reserved pads and the five-second timeout all work as they do for a GillCube
guest. The one difference is the frame, sent whole as a single chunk.

**Firefox needs one MsQuic setting.** Firefox opens a session only if the server's QUIC
handshake says it accepts datagrams (`transport_prereqs.datagrams` in neqo's
`extended_connect`). Chromium does not check. .NET has no switch for it, so
`TryAnnounceDatagrams` sets `DatagramReceiveEnabled` in MsQuic's global settings through the
library's own function table. Nothing reads the datagrams a browser might then send.

**In the lobby.** `StreamBrowserGuests` opens when hosting starts, so browsers connect while the
lobby is still choosing a game. Each appears as "Browser player N" with its controller count and
is always ready. The page counts the keyboard as the first controller, joined by the first
gamepad plugged in, so every browser guest brings at least one. At Start the lobby reserves
their controllers with the others and hands the browsers to the stream. When the game ends the
page stays connected and waits for the next.

**The page.** WebCodecs decodes the picture (`VideoDecoder`, given the avcC record as its
description) and the sound (`AudioDecoder` for Opus, played by an `AudioWorklet`). Frame timing
is `StreamPlayout`'s method, and the sound level follows `StreamGuestAudio`'s. Two things differ
from the GillCube guest:

- A browser draws once per screen refresh. On a 60 Hz screen two frames often come due in one
  refresh and none in the next. Passing over the older one lost about six frames a second in the
  test, so the second frame is kept for the next refresh, and frames are passed over only when
  three or more are due.
- The sound thread tracks the least it had in hand over each two seconds. Sound beyond the level
  in that minimum was never needed and is skipped, which stops delay building up after a stall.

**Measured (2026-11-13).** Edge on the host's own PC, 165 Hz screen: frames shown 10 ms after
the host sent them, every frame shown, sound never ran dry. Firefox 159 on the Arch box over
Wi-Fi, headless at 60 Hz with software decoding: every frame shown, about 40 ms from the host
sending to the screen, sound steady apart from one Wi-Fi stall that it recovered from. The
page's test controller reached the host as an Xbox pad in both.

**Limits.**

- Hosting for browsers needs Windows 11 or Linux. .NET's QUIC does not run on Windows 10. Such
  a host still serves GillCube guests, and the lobby hides the link button.
- The page needs WebTransport and WebCodecs: current Chrome, Edge and Firefox. Safari is untried.
- The host's router must let UDP 55451 in, as with the other ports. There is no relay.
- Phones connect but have no on-screen buttons.
- A guest on the host's own network, or on the host's own PC: browsers ask the person before a
  page from the internet may reach a local address (Chromium: `loopbackNetwork` and
  `localNetwork`; Firefox the same idea). The attempt in flight while the question is on screen
  fails with `ERR_BLOCKED_BY_LOCAL_NETWORK_ACCESS_CHECKS`, which sent the user's first try back
  to "Join again". The page now repeats the attempt every 1.5 s for 45 s when the link holds a
  local address, so the one after "Allow" connects. Headless browsers refuse without asking;
  `scratchpad/cdp` grants the permission over the debugging port for tests. A guest across the
  internet is not asked.
- Anyone who reaches the port can connect, as with the UDP stream. The host sees browser players
  in the lobby before starting.

### Hosting on Linux

A Linux host streams the game's own window and the game's own sound, as a Windows host does.
Tried on the Arch box (KDE on Wayland, RTX 3060) hosting Banjo-Tooie in gopher64 from the lobby,
with a Windows guest: 60 fps, sound, and the guest's controller plugged in before launch.

**The window.** ffmpeg's `x11grab` captures one X11 window by id. `X11Windows` finds the id: it
reads the desktop's window list (`_NET_CLIENT_LIST`) and each window's owner (`_NET_WM_PID`)
through libxcb and picks the largest window owned by the emulator or a program it started.
AppImage emulators run as a child of what GillCube launched, so the whole family is searched.
libxcb was chosen over Xlib because Xlib ends the whole program when a window vanishes mid-query
unless a process-wide error handler is installed, and Godot owns that handler.

**Wayland.** x11grab cannot see a window drawn straight to Wayland. When a game is launched for
a hosted session, `ApplyStreamHostEnvironment` takes `WAYLAND_DISPLAY` out of the emulator's
environment and names X11 for Qt, SDL and GTK, so the window opens through XWayland. A game that
still opens no X11 window within 15 seconds gets the whole display streamed.

**The sound.** `pactl` lists what each program plays and `parec --monitor-stream=N` records one
of those, leaving the host's other programs out. Finding the game's entry takes two steps on
PipeWire: a program that speaks to PipeWire directly has no process id on its sound, only a
client number, and the process id is on the client's entry. The capture looks again whenever
the game's sound goes away. Without `pactl` and `parec` the whole desktop's sound is sent.

**Two things that made the first run choppy.** The user heard stutter on the stream and on the
host's own speakers.

- Shrinking on the processor. The game filled a 3840x2400 screen and swscale shrank each frame
  to fit 1080p: 41 fps captured. With an NVIDIA encoder the frame now goes to the graphics card
  as it is (`hwupload_cuda,scale_cuda`): 60 fps. Other encoders still shrink on the processor,
  with the cheaper `fast_bilinear`.
- Asking PipeWire for 10 ms pieces. PipeWire runs every program at the pace of the most
  demanding one, so the request shrank the whole system's step and the game's own sound could
  not keep up. The recording now asks for 22 ms, just above PipeWire's usual 1024-sample step.

**Browser guests.** They need libmsquic, which Arch only has in the AUR and Microsoft's NuGet
packages only carry for Windows. The Linux build ships version 2.4.20 from Microsoft's Ubuntu
package (`tools/msquic/README.md`), placed beside `System.Net.Quic.dll`, where .NET finds it
without anything installed. It needs the system's OpenSSL 3 and libnuma. Edge on the Windows PC
joined the Arch host this way: 59 fps, sound, and its controller plugged in through uinput.

**The window is followed.** An X11 capture is fixed to the window and size it started with.
`StreamHostNode.FollowWindow` looks the game's window up again once a second, off the main
thread. When two looks in a row agree on a new window or size, the capture starts over there.
Resizing a test window from 800x450 to 1280x720 mid-stream left the guest without a picture for
0.4 seconds. A game that opens its real window after a launcher is picked up the same way.

**Other graphics cards (2026-11-13).** Hardware shrinking exists for NVIDIA only. On the Arch
box, forcing `libx264` with `--stream-encoder` on a 3840x2160 window gave 44 fps, while ffmpeg
by itself grabbed and shrank the whole 3840x2400 display at a full 60 with the same filters, so
the shortfall is the window capture and GillCube competing for the processor, and it only shows
above 1080p. VAAPI could not be tried there: the machine's two render devices are NVIDIA, which
has no VAAPI encoder, and an Intel one that refused the encoder. `DeviceOptions` names
`/dev/dri/renderD128` outright, which is wrong on a machine whose first device is another
card; the encoder probe then fails and GillCube falls back to `libx264`.

**Not done.** `--netplay-local-only` hosts without asking the
router for ports, for tests on the home network. `ROMBOX_TEST_LOCAL=1` in the environment keeps
every listening port on 127.0.0.1 (2026-12-31), so Windows Firewall doesn't ask about a new test
folder. Tests between two computers go without it.

### FLV carries frame sizes

A raw H.264 stream only shows where a frame ends when the next frame begins, which costs a frame
of delay on whichever side splits it. FLV states every tag's size before its data, so the host
sends a frame as soon as ffmpeg writes it.

### The ffmpeg program holds frames back when decoding

Fed one FLV frame at a time, `ffmpeg -f flv -i pipe:0 ... -f rawvideo pipe:1` gave each picture
back only after the next frame arrived: one frame late with software decoding and two with
`-hwaccel d3d11va` or `dxva2`. Baseline profile and a filler tag after each frame changed
nothing. libavcodec called directly returns each picture from the call that sent its frame, so the
guest decodes in-process. The host still runs the ffmpeg program; whether it adds a frame of its
own has not been measured separately.

`-fflags nobuffer` throws away the packets read while ffmpeg probes the input. With a keyframe
every second that discarded the first second of video, and the decoder then appeared to lag by
61 frames. Matching pictures to frames by order hides this, so count frames in and out.

### Libraries

The guest loads avcodec and avutil 60 to 63 (FFmpeg 6 to 9) at run time and reads only the leading
fields of `AVPacket` and `AVFrame`, which have kept their offsets across those versions. Shipping
needs an LGPL build in `tools/ffmpeg/<os>/`. PCSX2's bundled FFmpeg 9.0.1 has encoders only and no
H.264 decoder, so it cannot serve as the guest's decoder.

### Not done yet

- Keyframes on request. The ffmpeg program cannot be told to send one, so the host sends a keyframe
  every second and a guest that loses packets waits for the next one.
- Linux capture of windows drawn straight to Wayland. Arch's FFmpeg 9.0.2 has `x11grab` and
  `kmsgrab` but no PipeWire source. Hosted games are steered to XWayland instead (see Hosting on
  Linux); PipeWire through the screen-cast portal is a separate piece of work.
- The driver notice and install for hosts, which wait for the hosting screen.
- Telling emulators which controller is which player. A guest's controller takes the next free
  slot after the host's own.
- Aligning sound with picture.
- Error correction and connections across the internet.
- Publishing the join page. The lobby's browser link points at GitHub Pages, where the page has
  to be put before the link works for anyone.

## Mapping a controller (2026-12-31)

- **Two copies of SDL.** Godot 4.7 reads controllers through its own SDL and, for a controller SDL knows,
  passes on only the mapped buttons. A mapping line needs the raw ones, so `JoystickReader` loads a second
  SDL3. Raw input stays off in it, because only one reader per program can have it.
- **Two mappings per controller.** `Input.AddJoyMapping` also works on a controller that SDL already
  mapped: Godot then runs the mapped buttons through the new line. The raw line would scramble them,
  so the mapper records each press twice. The file keeps the raw line for games and a `# menus` line
  for GillCube. A controller unknown to Godot needs only the raw line.
- **GUIDs.** SDL puts a checksum of the name in characters 5 to 8. Lines are kept with zeros there, which
  every SDL accepts. Godot compares the whole GUID, so the line gets the connected controller's own.
- **Axes at rest.** Each step starts by learning where every axis is. An axis that rests at one end is
  mapped whole, any other gives the half it was pushed to, and one that never holds still is left out.
- **Tests without a controller.** `--ui-capture-view=map-controller` with `--ui-capture-map=guitar`,
  `--ui-capture-map-inputs=b0,h0.1,+a2,skip` and `--ui-capture-map-rests=` presses SDL's virtual joystick and
  prints what a game sees for each input.

## Game versions, updates and rebuilds (2027-01-01)

- **Versions of one game.** `GameVersions` groups library games of one system whose file names are the
  same once a version tag (`v1.8.0`, `Rev 1`) is taken out. Regions and discs differ in more than that and
  stay apart. Two files with the same version, or none, are copies and stay apart too.
- **One card.** The list shows the chosen version, else one that is on this device, else the one IGDB
  matched, else the newest. Name, pictures and description come from `DetailsOf`, a version with a cover.
  Downloads, saves and ports use the shown version's own entry, so server saves are per version.
- **What a port was built from.** The port's record keeps `built_from` (size and samples of the game's
  file), `built_from_name`, and `built_with` for the update and DLC inputs its `prepare` names. Another value
  asks for a new build. A file that is gone never does, so a built port still plays without the game.
  A setup that refuses a file leaves the note as it was, and the old version still plays.
- **Ports from before the note.** They are noted as built from what is there at the next start. With
  several versions in the library nothing tells which one it was, so the setup runs once more.
- **New files on the server.** `MissingFilesOf` compares a folder game with the server's file list. Files
  are looked up again once per session while a downloaded game is selected, because RomM leaves the game's
  time of change alone when a file is added. When the game itself has another name on the server, only the
  files in its subfolders are offered.
- **Asked once.** A turned-down version or set of files is kept under `[Games] SkippedUpdates` and asked
  about again when something else is new.
- **Lobbies.** The host's version travels with the game selection. A guest with another version is told,
  and gets the download when their library has the host's version.
- **Tests.** `bo2-e2e\versions`: `unit` for names and fingerprints, `run.sh <cases>` for one copy and
  `lobby.sh build|reads` for two, all against a stand-in RomM and port.
