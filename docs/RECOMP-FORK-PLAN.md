# Recomp fork plan: automating the rest of the list

Written 2026-12-20. Approved by the user the same day; the decisions are in section 9.

## 1. Goal

Every recomp RomBox offers is a fork that installs and starts with a controller alone, follows one
launcher-agnostic standard, and carries its own dependencies. Black Ops 2 proved the standard on
one game. This plan turns that into a production line: the main chat runs the line, Opus agents do
the work on each game.

Order of work:

1. Recomps for games already on the server (936 games matched).
   1. Xbox 360, Xbox, PS3, Wii U, Switch, Switch 2 first (97 games), by sales within each console.
   2. Older consoles after that (839 games), by console size then stars.
2. Recomps for games the server lacks, in the sales order already built (784 games on the six
   priority consoles, then the rest).

## 2. What we start with

| Item | State |
| --- | --- |
| Standard (one headless command, flags, stage and progress lines, exit codes, `recomp.json`) | Written in the Black Ops 2 fork, `docs/unattended.md` |
| Tool fetcher (Git, CMake, Ninja, LLVM, Python, Microsoft's compiler libraries and SDK, no admin rights) | Working in the Black Ops 2 fork |
| Firewall fix (bind on the PC itself unless network play is turned on) | Working for the ReXGlue runtime |
| Release workflow (kit zip on a version tag) | Ran once, clean |
| RomBox side (build with progress, readout panel, start from the manifest, mode picker) | Built and tested on the `xbox360-game-folders` branch; controller test and merge to come |
| Second pilot, COGBox (ready-made package kind) | In progress |
| Linux route | Native build recommended; it compiles, and has never been run |

The next game starts after both pilots and the shared kit are done, so every later game copies a finished example of its kind.

## 3. The queue

Source files (scratch folder today; they move into the repo when the plan is approved):

- `have-rom-order.csv`: 936 games on the server that have a recomp, with the chosen recomp, licence,
  stars and sales figure. Matching is by title, so about 5 % of games are likely missed (Black Ops II
  and Gears of War 1 did not match by name). The triage stage corrects this.
- `fork-order-by-platform.csv`: the sales-ordered list for the six priority consoles.

Games on the server per console:

| Console | Games with a recomp |
| --- | --- |
| Xbox 360 | 25 |
| Xbox | 54 |
| PS3 | 6 |
| Wii U | 7 |
| Switch | 3 |
| Switch 2 | 2 |
| Older consoles (PS1 204, N64 100, PS2 93, SNES 70, GameCube 57, Wii 50, GBA 47, others 218) | 839 |

The queue lives in one file, `web/recomps/forks/queue.json`, one record per game:

```json
{
  "id": "mw3-nx",
  "game": "Call of Duty: Modern Warfare 3",
  "console": "xbox360",
  "state": "queued",
  "family": "",
  "kind": "",
  "fork": "",
  "release": "",
  "parked": "",
  "needs_user": [],
  "history": []
}
```

States: `queued`, `triaged`, `in_work`, `built`, `verified`, `published`, `offered`, `parked`.
The file is the single source of truth, so a new chat, a context reset or a crashed agent picks up
where the line stopped. The orchestrator is the only writer.

## 4. Roles

**Orchestrator (the main chat, on Opus since 2026-12-20)**

- Owns the queue, picks the next games, writes each agent's brief.
- Reads every report, decides pass, redo or park.
- Does everything outward-facing: creates forks, pushes, tags releases, opens pull requests,
  edits the offered list, changes the server. Agents never do these.
- Keeps the shared kit and the standard consistent across forks.
- Brings decisions to the user.

**Opus agents (one job each, fresh context, full brief)**

- Triage agent: reads a recomp and writes a triage card. Read-only.
- Fork agent: makes the fork meet the standard, builds it, tests it.
- Verify agent: starts from the published-shape kit and empty folders, knowing nothing of the fork
  agent's work, and tries to break it.
- Recipe agent: writes and tests the RomBox recipe.

Each brief carries the standard, the rules (no personal details, no pushes, plain-English text,
stop only your own processes) and the finished pilot of the same kind as the example.

## 5. Stages for one game

### Stage 1: triage (Opus, read-only, about 15 minutes)

Writes a card with:

- **Kind**: build kit (compiles from the player's files), ready-made package (reads the game at
  start), or source port that needs extracted assets.
- **Family**: the runtime it is built on (ReXGlue, XenonRecomp, the original Xbox recompilers,
  N64Recomp, Ship of Harkinian style ports, others). Work on the first game of a family is reused
  by the rest.
- **Inputs**: exact game dump (region, revision, hash where the project names one), title update,
  DLC, firmware or keys. Checked against what the server holds.
- **Health**: last release, open breakage reports, does it reach gameplay according to its own page.
- **Rules**: licence, any statement from the author that forbids forks or redistribution, any ban
  on AI-assisted contributions.
- **What stands between it and controller-only**: installer screens, first-run prompts, file
  pickers, missing runtime files, firewall, admin rights.
- **Estimate**: small (config and packaging), medium (new headless path), large (launcher rebuild).

Outcomes: go, go after the family's first game, or parked with a reason.

### Stage 2: fork work (Opus, one game at a time)

- Clone, branch `unattended-windows`, author `RomBox Forks`.
- Add the shared kit (section 6) and the game-specific glue.
- Build from the server's copy of the game (read-only pull), run the start tests, check the
  firewall log, scan for personal details and game data.
- Report with measured times, sizes and the untested list.

### Stage 3: independent verification (Opus, fresh)

- Gets the kit zip and the documentation only.
- Runs from empty folders, with the PC's installed compilers hidden.
- Checks every documented exit code with wrong inputs.
- Validates `recomp.json` against the schema, starts each mode from it, watches for firewall and
  security windows, confirms the program exits cleanly.
- A failure goes back to stage 2 once. A second failure parks the game for the orchestrator to look at.

### Stage 4: publish (the orchestrator)

- Create the fork, push, tag, let the workflow build the release, compare the published zip with
  the tested one file for file.
- Open the upstream pull request where the project allows it.

### Stage 5: RomBox (Opus recipe agent, then the orchestrator)

- Recipe written and tested through RomBox's own install and start path.
- Title updates and DLC placed beside the game on the server in the folder layout.
- Game added to `web/recomps/offered.json`; the recomp list republishes itself.

### Stage 6: hands-on pass (the user, in batches)

Agents cannot hold a controller. Each batch of finished games gets a short checklist: install from
RomBox, start, play two minutes, quit with the controller, start again and confirm the save.
A game that fails goes back to stage 2 with the user's note.

## 6. The shared kit

Copying 1,100 lines of tool fetcher into every fork would make every later fix a hundred edits.
Before the line starts, the common parts move into one repository, `HowDoDownhill/recomp-kit`:

- The tool fetcher and its pinned versions.
- The unattended runner: flags, stage and progress lines, exit codes, result file.
- The `recomp.json` schema and a validator.
- The release workflow.
- The checks used by the verify stage (exit codes, firewall log, personal-details scan).
- The standard itself, as the document other launchers read.

Each fork pins a version of the kit and adds only its own glue. One tools folder on the player's
PC serves every fork, so the 5 GB of compilers downloads once.

## 7. How it runs

One game at a time, from triage to the RomBox recipe, before the next one starts (user, 2026-12-20).

1. The orchestrator takes the next game from the queue and has one agent triage it.
2. If it is a go, one agent does the fork work, then a fresh agent runs the independent check.
3. The orchestrator publishes it within the standing approvals of section 9, has the recipe written
   and tested, and updates the queue.
4. A short report goes to the user: published, or parked and why, and what needs the user.
5. Scratch folders for that game are deleted, and the next game starts.

**Family first**

The first game of each family is the slow one. Its fork becomes the example in the briefs for the
rest of that family. Expected early families: ReXGlue
(Black Ops 2 done), the COGBox style ready-made package, XenonRecomp, the original Xbox
recompilers, Wii U and Switch ports.

## 8. Rough size of the job

These are estimates from one pilot and will be corrected after the first batch.

| Item | Estimate |
| --- | --- |
| First game of a family | Half a day to a day |
| Later game in a known family | 1 to 3 hours of agent time, mostly building |
| Share of games likely parked at triage (dead project, does not reach gameplay, forbidden) | A third or more |
| Priority consoles on the server (97 games) | Two to four weeks with one build lane |
| Older consoles on the server (839 games) | Many are N64Recomp style ready-made packages that need a recipe and a small fork; months at one lane |

A second build PC or cloud Windows runners would add build lanes. Cloud runners cannot hold the
game files, so they suit kits that build without them.

## 9. Decisions (user, 2026-12-20)

1. **Standing approval: yes.** For games that passed independent verification, the orchestrator may
   create the fork under HowDoDownhill, push the `unattended-windows` branch, tag a release, add the
   game to the offered list, and place title updates and DLC beside their game on the server.

   Still asked every time: upstream pull requests, RomBox releases, anything that deletes or moves
   existing server files, anything where an author forbids forks.
2. **Ready-made packages: link.** Recompiled game programs stay hosted by upstream. Our release holds
   only our own layer, and the unattended command downloads upstream's archive pinned to a version
   and SHA-256.
3. **The shared kit repository: yes.** `HowDoDownhill/recomp-kit`.
4. **Pace:** one game at a time, with single agents.
5. **Hands-on pass:** about weekly.

## 10. What parks a game

- The project is abandoned and does not reach gameplay.
- The author says forks or redistribution are forbidden.
- It needs a game version, keys or assets that the server lacks and the user cannot supply.
- It needs administrator rights or a driver.
- Verification failed twice.
- It only builds on Linux and the Linux route is not ready.

Parked games keep their triage card and reason, and are looked at again when the reason changes.

## 11. Upkeep

- A nightly job compares each fork with its upstream. A new upstream release opens a queue record
  in state `rebase`; an Opus agent rebases, rebuilds and reruns verification.
- A kit version bump triggers the same rebuild for the forks that use it.
- An accepted upstream pull request retires the fork: the recomp list points back at upstream.

## 12. Known risks

- **Smart App Control** on some fresh Windows 11 installs blocks unsigned programs with no override.
  Locally built recomps cannot run there.
- **Antivirus false alarms** can quarantine a freshly built program silently. RomBox should detect
  the missing file and say so.
- **One test PC.** Everything so far ran on a fast desktop with Visual Studio installed. A clean,
  slower PC is untested.
- **Title matching** in the queue is approximate until triage confirms each game.
- **Linux** depends on a first run of the native build on a Linux PC or a Deck.
- **Linked packages** break when upstream deletes or replaces a release. The nightly upkeep job checks
  that each linked archive is still there with the same checksum.
