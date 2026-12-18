"""Applies RomBox's listing rules to discovery's candidates (listings with status "new").

    python tools/recomps/review.py [--dry-run]

The rules (decided with the project owner on 2026-12-13):
  - A real recomp or port with a build is listed: consoles still on sale and projects without a
    license included. RomBox still installs only files that passed the virus check or that a
    person cleared.
  - Something that isn't a recomp of a game (an app store, a launcher, a tool or toolchain, a mod
    manager, a resource pack, an original game) is rejected with the reason. So are add-ons for
    another port (mods, online play, patches) and builds that only run on a console.
  - Only games are listed (2026-12-14): a recompiled program that isn't a game is rejected.
  - A release that is only an installer is listed too. RomBox runs the installer, and Get a Recomp
    says it needs a mouse and keyboard to set up.
  - A candidate whose game or console can't be worked out stays "new" for a person, since RomBox
    matches recomps to library games by name and console.
  - Everything on RecompLauncher's published list is listed, under that list's game and console
    (2026-12-18: the project owner wants all of it, for a small group of friends). The rules below
    are for what RomBox's own search finds. Only files that pass RomBox's own virus check are
    offered, whichever list a recomp came from, and a listing RomBox rejected on purpose stays
    rejected, since only "new" listings are reviewed.
  - A port of a PC or DOS game found by the search stays "new" for a person (2026-12-18).

The game and console come from the project's own .recomp.json first (discovery reads it), then
RecompLauncher's published list (its game name and console for that repository), then the
project's description.

Writes build/recomps/review.md, a summary for the person checking the result.
"""

import argparse
import json
import re
import sys
import urllib.error
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from recomps_lib import BUILD, ORIGINS, OS_WORDS, USER_AGENT, fetch, read_sources, write_source  # noqa: E402
from discover import RECOMPLAUNCHER_LIST, guess_origin  # noqa: E402

# Words that mark a project as something other than a recomp of a game.
NOT_A_RECOMP = [
    (r"\bapp ?store\b|\bhomebrew store\b", "an app store"),
    (r"^(an? )?(\w+ ){0,3}mod (manager|loader)\b|\bmodding (tool|framework)\b", "a mod tool"),
    (r"^(an? )?(\w+ ){0,4}(resource|texture) pack\b", "a resource pack"),
    (r"\b(static )?recompiler for \d+|\brecompiler for (\w+ ){0,2}(machines|consoles|systems|platforms)\b|^(an? )?(\w+ ){0,3}toolchain\b", "a recompiler or toolchain"),
    (r"\bgame launcher\b|\blauncher for (windows|linux|pc)\b|\bin one library\b", "a launcher"),
    (r"\bsave editor\b|\btrainer\b|\bcheat (tool|menu)\b", "a save editor or trainer"),
    (r"^(an? )?(\w+ ){0,3}template\b", "a template for other projects"),
    (r"\bported to (the )?(nintendo )?switch\b|\bswitch homebrew\b", "a Switch homebrew build"),
]

# Add-ons for another port: "Mods for the BLACK PC port", "Online co-op for Dark Cloud", "Unofficial
# AppImage of Mega Man 64 Recompiled".
ADD_ON = re.compile(r"^(an? |optional |unofficial )?([\w-]+ ){0,4}(mods?|patch|online (play|co-?op|multiplayer)|co-?op|cheat[- ]menu build|randomizer|installer|appimage|flatpak) (for|of)\b", re.IGNORECASE)

# Builds that run only on a console, never on a PC: a PS5 package and its builder, or a port to a
# handheld. The release files often name it.
CONSOLE_BUILD_FILE = re.compile(r"ps5|PPSA\d{5}|recompstore|\.(pkg|vpk|cia|nro|nsp|wua|wbfs)$", re.IGNORECASE)
# "for 3DS" alone usually names the console the game came from, so a handheld counts as the target
# only after "on", "to" or "for the".
CONSOLE_TARGET = re.compile(r"sie-ps5|\b(for|on|to) (the )?(ps5|playstation 5|xbox series)\b|\b(on|to) (the )?(psp|ps ?vita|vita|3ds|ps3|wii u)\b|\bfor the (psp|ps ?vita|vita|3ds|wii u)\b|->\s*(psp|vita|ps5)\b|developer mode|aroma homebrew", re.IGNORECASE)
PC_WORDS = re.compile(r"\b(windows|linux|pc|steam ?deck|macos|desktop)\b", re.IGNORECASE)

# Game names that are really a phrase about the project: "a PS1 game", "Native PlayStation 5".
NOT_A_GAME_NAME = re.compile(r"^(an? |windows\b|linux\b|first\b|another\b|optional\b|online\b|mods?\b|installer\b|playstation( [1-5])?$|native\b|unofficial\b|experimental\b|automated\b)|\b(provides|homebrew)\b|->|\bfor the\b", re.IGNORECASE)

# Words that make a person look before listing.
LOOK_FIRST = re.compile(r"launcher", re.IGNORECASE)

# Words that show a project is a recomp, decompilation or port of an existing game.
IS_A_PORT = re.compile(r"recomp|decomp|\bport(ed)?\b|\bnative\b|recompil|reverse.?engineer|reimplementation|pc version|re-?implementation", re.IGNORECASE)

# Game names in descriptions: "recompilation of <game> (", "port of <game> for", "<game> recompiled".
GAME_IN_TEXT = [
    re.compile(r"(?:recompilation|recomp|decompilation|port|rebuild|reimplementation|version) of (?:the )?(?:[A-Za-z0-9 ]+ (?:version|release) of )?(.+?)(?: \(| (?:for|to|on) (?=(?:(?:the|a|an|modern|native|sony|nintendo|sega|microsoft|original|64-bit|x86-64|ps) ){0,2}(?:windows|linux|pcs?|desktop|steam|mac|x86|x64|android|web|browser|ps\d|psp|vita|switch|xbox|wii|n64|nintendo|playstation|sega|dreamcast|gamecube|3ds|snes|nes|gba|dos|modern|native|c\b|c\+\+)\b)| into | using | via | [-\u2013\u2014] (?=(?-i:[a-z]))|: (?=(?-i:[a-z]))|[,;]|\.\s+(?=(?-i:[A-Z][a-z]))|\.$|$)", re.IGNORECASE),
    re.compile(r"^(.+?) (?:recompiled|statically recompiled|static recompilation|pc port|native pc port|decomp)\b", re.IGNORECASE),
]


CONSOLE_WORDS = r"(?:the )?(?:original )?(?:xbox(?: 360| one)?|xbla|ps[1-5]|psp|vita|playstation(?: [1-5])?|n64|nintendo 64|gamecube|wii(?: u)?|switch(?: 2)?|snes|nes|gba|nds|3ds|saturn|dreamcast|genesis|mega drive|arcade|pc)"


def tidy_game(game):
    """A game name without notes around it: "(PS2)", "Xbox game ...", "... Recomp: experimental"."""
    game = re.sub(r"\s*[\(\[](?!\d{4}[\)\]])[^\)\]]*[\)\]]", "", game)
    game = re.sub(r"^(?:native|unofficial|the unofficial)\s+", "", game, flags=re.IGNORECASE)
    game = re.sub(r"\s+(?:for|on) (?:windows|linux|pc|steam deck)\b.*$|\s*->.*$|\s+pc$", "", game, flags=re.IGNORECASE)
    game = re.sub(rf"^{CONSOLE_WORDS}(?: version| release| game| title| port)+(?: of)?\s+", "", game, flags=re.IGNORECASE)
    game = re.sub(r"\s+(?:recomp\w*|decomp\w*|native|pc port|port)\b.*$|\s+project$", "", game, flags=re.IGNORECASE)
    game = game.strip(" -:'\"\ufffd")
    if not game or re.fullmatch(CONSOLE_WORDS, game, flags=re.IGNORECASE) or re.fullmatch(r"[\d\s]+", game) or NOT_A_GAME_NAME.search(game):
        return None
    return game


def game_from_text(text):
    for pattern in GAME_IN_TEXT:
        match = pattern.search(text or "")
        if match:
            game = match.group(1).strip(" '\"")
            words = game.split()
            if 1 <= len(words) <= 9 and not re.search(r"\b(a|an|my|this|the game|games|code|engine|binary|executable)\b$", game, re.IGNORECASE):
                return tidy_game(game)
    return None


def recomplauncher_hints():
    """Game name and console per repository, from RecompLauncher's published list."""
    try:
        listed = fetch(RECOMPLAUNCHER_LIST, {"User-Agent": USER_AGENT}) or {}
    except (urllib.error.URLError, ValueError) as error:
        print(f"RecompLauncher's list couldn't be read ({error}); no name hints", file=sys.stderr)
        return {}
    return {app["repo"].lower(): (app.get("game"), app.get("origin"))
            for app in listed.get("apps", []) if isinstance(app.get("repo"), str)}


def fill_names(source, hints):
    """Fills in the game and console when they are missing, from the hints and the description.
    Done for every candidate, so one left for a person carries the best guess."""
    found = source.get("found", {})
    hint_game, hint_origin = hints.get(source["repo"].lower(), (None, None))
    if not source.get("game"):
        source["game"] = (hint_game if hint_game and not NOT_A_GAME_NAME.search(hint_game) else None) or game_from_text(found.get("description"))
    if not source.get("origin"):
        origin = guess_origin(found.get("description", ""), source["repo"]) or hint_origin
        source["origin"] = origin if origin in ORIGINS else None


def review(source, hints):
    """The decision for one candidate: ("listed", None), ("rejected", reason) or ("new", note)."""
    hint_game, hint_origin = hints.get(source["repo"].lower(), (None, None))
    if hint_game and hint_origin in ORIGINS:
        source["game"] = hint_game
        source["origin"] = hint_origin
        return "listed", "recomplauncher"
    found = source.get("found", {})
    text = f"{source.get('name', '')} {source['repo'].split('/')[-1]} {found.get('description', '')}"
    description = found.get("description") or ""
    for pattern, what in NOT_A_RECOMP:
        if re.search(pattern, description, re.IGNORECASE):
            return "rejected", f"It's {what}, not a recomp of a game."
    if ADD_ON.search(description):
        return "rejected", "It's an add-on for another port, not a recomp of a game."
    files = " ".join((found.get("files") or {}).values())
    pc_files = any(OS_WORDS[system].search(name) for system in ("windows", "linux") for name in (found.get("files") or {}).values())
    if CONSOLE_BUILD_FILE.search(files) or (CONSOLE_TARGET.search(description) and not PC_WORDS.search(description) and not pc_files):
        return "rejected", "It's built to run on a console, not on a PC."
    if LOOK_FIRST.search(source["repo"].split("/")[-1]) or LOOK_FIRST.search(description[:60]):
        fill_names(source, hints)
        return "new", "might be a launcher"
    fill_names(source, hints)
    if not IS_A_PORT.search(text) and source["repo"].lower() not in hints:
        return "new", "not clearly a recomp or port"
    if not source.get("game"):
        return "new", "game unknown"
    if not source.get("origin"):
        return "new", "console unknown"
    if source["origin"] in ("pc", "dos"):
        return "new", "port of a PC game"
    return "listed", None


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dry-run", action="store_true", help="write the summary only")
    parser.add_argument("--recomplauncher-only", action="store_true", help="only listings on RecompLauncher's list")
    args = parser.parse_args()

    hints = recomplauncher_hints()
    outcomes = {"listed": [], "rejected": [], "new": []}
    for recomp_id, source in sorted(read_sources().items()):
        if source.get("status") != "new" or args.recomplauncher_only and source["repo"].lower() not in hints:
            continue
        status, note = review(source, hints)
        outcomes[status].append((recomp_id, source, note))
        if args.dry_run or status == "new" and not note:
            continue
        if status == "rejected":
            source["status"], source["reason"] = "rejected", note
        elif status == "listed":
            # Marked so the review page can show what the rules listed without a person.
            source["status"], source["listed_by"] = "listed", note or "rules"
            source.pop("waiting", None)
        else:
            source["waiting"] = note
        write_source(recomp_id, source)

    stars = lambda row: -(row[1].get("found", {}).get("stars") or 0)
    lines = ["# Recomp review", "",
             f"{len(outcomes['listed'])} listed, {len(outcomes['rejected'])} rejected, "
             f"{len(outcomes['new'])} left for a person.", ""]
    lines += ["## Listed", "", "| Recomp | Game | Console | Stars |", "|---|---|---|---|"]
    lines += [f"| {s['repo']} | {s.get('game')} | {s.get('origin')} | {s.get('found', {}).get('stars')} |"
              for _, s, _ in sorted(outcomes["listed"], key=stars)]
    lines += ["", "## Rejected", "", "| Recomp | Reason |", "|---|---|"]
    lines += [f"| {s['repo']} | {note} |" for _, s, note in sorted(outcomes["rejected"], key=stars)]
    lines += ["", "## Left for a person", "", "| Recomp | Why | Description |", "|---|---|---|"]
    lines += [f"| {s['repo']} | {note} | {(s.get('found', {}).get('description') or '')[:100]} |"
              for _, s, note in sorted(outcomes["new"], key=stars)]
    BUILD.mkdir(parents=True, exist_ok=True)
    (BUILD / "review.md").write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(outcomes['listed'])} listed, {len(outcomes['rejected'])} rejected, {len(outcomes['new'])} left; "
          f"summary in {BUILD / 'review.md'}")


if __name__ == "__main__":
    main()
