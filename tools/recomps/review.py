"""Applies RomBox's listing rules to discovery's candidates (listings with status "new").

    python tools/recomps/review.py [--dry-run] [--read-topics]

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
  - Things with no game of their own are rejected with the reason (2026-12-18): tools for
    programmers and modders (decompilers, recompilers, toolkits, SDKs, libraries, editors,
    emulators and runtimes for many games), launchers and library apps, mods, fixes, patches and
    translations for another port, programs that were never games, repositories that are gone, and
    a GitLab copy of a GitHub repository that has its own listing. Each rule reads the repository's
    name, description, topics and flags, and leaves a candidate alone when the description says
    it is itself a port or recompilation.
  - A candidate that nothing marks as a game waits under "not clearly a game". One whose
    description names a phone, a Mac, a handheld or another console as the target, with no word
    of Windows, Linux or PC and no release file named for them, waits under "might not run on a
    PC".
  - The listings in LEFT_OUT stay rejected whatever the rules or RecompLauncher's list say.

The game and console come from the project's own .recomp.json first (discovery reads it), then
RecompLauncher's published list (its game name and console for that repository), then the
project's description. A name that was read from the description is read again on every run, so a
fix to the reading reaches the candidates still waiting.

--read-topics asks GitHub for the topics of waiting candidates that have none on record (100
repositories a request) and flags the repositories that are gone.

Writes build/recomps/review.md, a summary for the person checking the result.
"""

import argparse
import json
import re
import sys
import urllib.error
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from recomps_lib import (BUILD, LEFT_OUT, ORIGINS, OS_WORDS, USER_AGENT, GitHub, fetch, loose_key, read_sources,  # noqa: E402
                         write_source)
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

# ---- Things with no game of their own (2026-12-18) ----
#
# Each rule below needs clear wording in the repository's name, description or topics, and steps
# aside when the description says the project is itself a port or recompilation. A candidate no
# rule is sure about stays for a person.

ADD_ON_REASON = "It's an add-on for another port (a mod, fix, patch, translation or installer). It has no game build of its own."
TOOL_REASON = ("It's a tool for programmers or modders (a decompiler, recompiler, toolkit, SDK, library, editor, "
               "emulator or runtime). It has no game to play.")
LAUNCHER_REASON = "It's a launcher or library app for other ports. It has no game of its own."
OTHER_WORD_REASON = ("The search found it by a word in its name (decompress, decompose, recompress). "
                     "It has nothing to do with game recomps.")
SOFTWARE_REASON = "It's a program that was never a game. Only recomps of games are listed."
GONE_REASON = "Its repository is no longer on GitHub."
COPY_REASON = "It's a copy of github.com/{repo}, which has its own listing."

# The flag --read-topics puts on a candidate whose repository GitHub no longer has.
GONE_FLAG = "repository gone"

# "Static recompilation of ...", "Native PC port of ...", "... statically recompiled to C": the
# project says it is a port itself. Text before a tool, launcher or mod word that says so means the
# word describes an extra ("a port of X with a launcher").
CLAIM = re.compile(
    r"\b(?:recompilation|recomp|decompilation|decomp|port|rebuild|remake|remaster|reimplementation|reconstruction|version) of\b"
    r"|\bstatic(?:ally)? recomp|\b(?:recompiled|ported|rebuilt) (?:to|into|for|from|as)\b", re.IGNORECASE)
# The narrow form, for text that may rightly say "static recompilation tool".
CLAIM_OF = re.compile(
    r"\b(?:recompilation|recomp|decompilation|decomp|port|rebuild|remake|remaster|reimplementation|reconstruction|version) of\b",
    re.IGNORECASE)
# Looser, for launchers: any talk of a port before the word "launcher" ("Native PC port & launcher").
PORT_TALK = re.compile(r"recomp|decomp|\bports?\b|\bremake\b|\bremaster", re.IGNORECASE)
# A port named right after the word: "launcher and native PC port of ...", "launcher, tools and runtime".
JOINED_PORT = re.compile(r"^\s*(?:,|and|&|\+|/)\s*(?:[\w-]+,? ){0,4}?(?:and )?(?:ports?|recomp\w*|decomp\w*|runtime)\b", re.IGNORECASE)

# "Bring your own ROM", "from your own disc": the project turns the player's copy into a game.
OWN_COPY = re.compile(r"\bbring your own\b|\byour own (?:[\w-]+ )?(?:copy|dump|rom|disc|iso|cd|game)\b|\bimport your own\b", re.IGNORECASE)
# A tool named as the means ("a fan port using mstan's psxrecomp tool", "via ReXGlue SDK").
MEANS = re.compile(r"\b(?:via|using|with|on|by|through|from)\b", re.IGNORECASE)

# One word of a description's opening phrase, so a phrase ends at a colon, a dash or a full stop.
_WORD = r"[\w.&'+/()|\[\]#-]+,?"
_NOT_NEGATED = r"(?<!\bno )(?<!\bnot a )(?<!\bnot an )(?<!\bwithout )(?<!\bwithout an )"


def _opening(nouns, words):
    """Matches when one of the nouns is in the description's opening phrase."""
    return re.compile(rf"^(?:{_WORD} ){{0,{words}}}?{_NOT_NEGATED}(?P<noun>{nouns})(?![-\w])", re.IGNORECASE)


# Always a tool, whatever it is for.
TOOL_OPENING = _opening(
    r"tools?|utilit(?:y|ies)|plug-?ins?|librar(?:y|ies)|sdk|framework|decompilers?|disassemblers?|deobfuscators?|compilers?"
    r"|converter|extractor|unpacker|patcher|injector|analy[sz]er|autosplitters?"
    r"|(?:save|savegame|map|level|field|sprite|texture|model|settings|script|content) editor|mcp|coding agent|emulator"
    r"|compatibility layer|translation layer", 7)
# A recompiler or toolkit may be the whole recomp of one game ("Static recompiler that turns
# International Rally Championship (1997) into a native Windows game"), and so may "recompilation
# tools for <game>". These count as tools only when they are for games in general.
RECOMP_TOOL_OPENING = _opening(r"recompilers?|tool(?:kit|chain|set|box)s?|tools?|runtime(?: librar(?:y|ies))?", 7)
FOR_GAMES_IN_GENERAL = re.compile(
    r"\b(?:for|of|turns?|recompiles?|recompile|run|translating|decompiling) (?:[\w/&+(),.-]+ ){0,9}?"
    r"(?:games|titles|roms|binaries|executables|projects|programs|ports|recompilations|decompilations)\b(?! \((?-i:[A-Z])[^)]*,)"
    rf"|\bfor (?:the )?(?:xbox(?: 360| one)?|ps[1-5]|psp|vita|n64|gamecube|wii(?: u)?|switch|snes|nes|gba|nds|3ds|saturn"
    r"|dreamcast|genesis)\.?$", re.IGNORECASE)
TOOL_NAME = re.compile(r"(?i:decompiler|disassembler|deobfuscat|recompiler)|[a-z0-9]Tools?$|(?:^|[-_. ])[Tt]ools?$"
                       r"|(?:^|[-_. ])(?i:toolkit|sdk)(?:$|[-_. ])")
TOOL_TOPICS = {"decompiler", "java-decompiler", "lua-decompiler", "ghidra-extension", "ghidra-plugin", "ida-plugin",
               "mcp", "mcp-server", "developer-tools", "disassembler", "modding-tools", "mod-manager"}
OTHER_WORD_NAME = re.compile(r"decompress|decompos|recompress", re.IGNORECASE)

LAUNCHER_OPENING = _opening(r"launcher", 6)
LAUNCHER_FOR = re.compile(r"\b(?P<noun>launcher) (?:for|of|para|pour)\b", re.IGNORECASE)
LAUNCHER_PHRASE = re.compile(
    r"\b(?:in|from) (?:one|a single) (?:\w+ )?(?:launcher|window|place|library)\b|\bone (?:launcher|window) (?:for|to)\b"
    r"|\ball in one place\b|\bobtainium\b|\b(?:app|release|download|update) (?:manager|tracker)\b"
    r"|^(?:[\w-]+ ){0,3}manager for\b", re.IGNORECASE)
LAUNCHER_NAME = re.compile(r"launcher", re.IGNORECASE)
# A launcher that makes the game from the player's copy may be the only way to get the port, and a
# repository named as a port may ship one with its launcher. Both stay for a person.
BUILDS_THE_GAME = re.compile(r"\bbuil(?:ds?|t) (?:it |them |the game |the port )?from your\b", re.IGNORECASE)
# "... including my own optimized port": the launcher comes with a port of its maker's.
OWN_PORT = re.compile(r"\b(?:my|our|its) own (?:[\w-]+ ){0,2}(?:port|recomp|recompilation)\b", re.IGNORECASE)
PORT_NAME = re.compile(r"(?i:recomp|decomp)|(?<![A-Za-z])(?i:port)(?![a-z])|[a-z]Port(?![a-z])")
LAUNCHER_HINT = re.compile(r"\bhub\b|\blaunch(?:es|ing)\b|\blibrary\b|\bcatalog", re.IGNORECASE)

# "mod" as the thing itself: "... mod for Savage Wind", "(Majora's Mask) mod: roll", "PC Port mod".
MOD_WORD = re.compile(r"\b(?:mod|mod ?pack|mod ?kit|add-?on)\b(?=\s+(?:for|to|that|which|menu|loader|de)\b|\s*[:.]|\s*$)", re.IGNORECASE)
MODS_OPENING = re.compile(r"^(?:[\w'-]+ ){0,3}mods (?:for|of|pour)\b|^(?:[\w'-]+ ){0,4}mods\.?$", re.IGNORECASE)
FIX_OPENING = re.compile(
    r"^(?P<what>(?:an? |the |community |unofficial )?(?:[\w'-]+ ){0,3})(?:hack ?fix|fix(?:es)?|tweaks?) (?:for|to|and)\b"
    r"|^(?P<what2>)fix(?:es)? (?!for\b)\w", re.IGNORECASE)
PATCH_WORD = re.compile(
    r"\b(?:enhancement|translation|fan|language|binary|localization) patch(?:es)?\b|\bpatch:|\blanguage pack\b"
    r"|\b(?:translation|localization|dub) (?:mod|pack|for|of)\b|\btradu[cç][aã]o\b|\btraducci[oó]n\b|việt hoá|تعريب",
    re.IGNORECASE)
LAST_OF_A_LIST = re.compile(r",\s*(?:and\s+|&\s+)?$")
# "Shiny Pokemon for gen1recomp", "Model fixes for Shadow Recompiled", "Damage numbers for Ratchet &
# Clank on OpenRAC's PC port": something made for another project's port.
FOR_A_PORT = re.compile(
    r"^(?P<what>[^.:;]{3,70}?) for (?:the )?(?:[\w'&/-]+ ){0,5}?[\w'&/-]*?(?:recomp|recompiled)\b(?! (?:to|into|for|from|with|on|as|by|using)\b)"
    r"|^(?P<what2>[^.:;]{3,70}?) for [^.:;]{2,40}? on (?:the )?[\w' ]{2,30} pc port\b", re.IGNORECASE)
# What a project's own home might say: "Source code for X Recompiled", "Linux builds for X Recomp".
ITS_OWN = re.compile(r"\b(?:source|code|releases?|builds?|downloads?|binaries|repo(?:sitory)?|ports?|recomp\w*|decomp\w*|native"
                     r"|version|launcher|installer|setup|wizard|kit|home|page|site)\b", re.IGNORECASE)
ADD_ON_NAME = re.compile(
    r"(?i:(?:^|[-_. ])(?:mods?|mod-?kit|mod-?pack|add-?ons?|hackfix|fix(?:es|er)?|patch|traducao|translation)(?:$|[-_. ]))"
    r"|[a-z0-9](?:Mods?|ModKit|ModPack|AddOns?|HackFix|Fix(?:es|er)?|Patch)$|(?:[-_. \d])(?:hack)?fix$"
    r"|(?i:[-_]for[-_][\w.-]*recomp)")
ADD_ON_TOPICS = {"gen1recomp-mod"}
# A name alone doesn't make an add-on of a project that says it is a port ("Wind Waker HD native
# port with extra mods").
NAMED_A_PORT = re.compile(r"\b(?:native|pc|windows|linux) port\b", re.IGNORECASE)

# A port or recompilation of software that was never a game: "native port of Dave Winer's Markdown
# browser", "Static recompilation of the Borland C++ 5.5 command-line compiler and linker".
SOFTWARE_PORT = re.compile(
    r"\b(?:port|recompilation|recompile|recomp|version) of (?:the |an? )?(?:(?!(?:with|and|plus|for|to|on|by)\b)[\w.+#'/-]+ ){0,4}?"
    r"(?:compilers?|linker|assembler|interpreter|(?:web )?server|librar(?:y|ies)|plug-?in|ai agent|bot|browser|media player"
    r"|timer|utilit(?:y|ies)|tools?|toolkit|kernel|userland|sdk|script|extractor|driver|daemon|text editor|framework"
    r"|package manager)\b"
    r"|\b(?:port|rewrite) of (?:typescript|python|lua|ruby|php|node(?:\.js)?|git|vim|gnu \w+)\b", re.IGNORECASE)
SOFTWARE_WORDS = re.compile(
    r"\btelegram bot\b|\bkubernetes\b|\bcloudflare\b|\bpdf\b|\bmarkdown\b|\btranscription\b|\bworkout\b|\buefi\b|\bjpegs?\b"
    r"|\bflac\b|\bmbox\b|\bauth0\b|\bboinc\b|\bmikrotik\b|\bcoreml\b|\bpage files?\b|\bsmartphone\b|\bexcel\b"
    r"|\buserland\b|\bintellij\b|\beclipse\b|\bjava developers\b|\b(?:ghidra|ida(?: pro)?) (?:plug-?in|extension)\b", re.IGNORECASE)


def _before(match, text, group="noun"):
    return text[:match.start(group)]


def no_game_of_its_own(source):
    """The reason a candidate has no game build of its own, or None. Reads the repository's name,
    description, topics and flags."""
    found = source.get("found", {})
    name = source["repo"].split("/")[-1]
    description = (found.get("description") or "").strip()
    topics = set(found.get("topics") or [])
    claims = bool(CLAIM.search(description))
    own_copy = bool(OWN_COPY.search(description))

    if GONE_FLAG in (found.get("flags") or []):
        return GONE_REASON
    if OTHER_WORD_NAME.search(name) and not claims:
        return OTHER_WORD_REASON

    # Tools.
    match = TOOL_OPENING.search(description)
    if match:
        before = _before(match, description)
        about_a_port = PORT_TALK.search(before) and match.group("noun").lower().startswith("tool")
        if not CLAIM_OF.search(before) and not MEANS.search(before) and not about_a_port:
            return TOOL_REASON
    match = RECOMP_TOOL_OPENING.search(description)
    if match and not own_copy and not CLAIM_OF.search(_before(match, description)) and not MEANS.search(_before(match, description)):
        if FOR_GAMES_IN_GENERAL.search(description) or TOOL_NAME.search(name) or "recompiler" in topics:
            return TOOL_REASON
    if not claims and not own_copy and (TOOL_NAME.search(name) or topics & TOOL_TOPICS):
        return TOOL_REASON

    # Launchers and library apps.
    its_own_port = (BUILDS_THE_GAME.search(description) or OWN_PORT.search(description)
                    or PORT_NAME.search(name) and not LAUNCHER_NAME.search(name))
    match = LAUNCHER_OPENING.search(description)
    if (match and not its_own_port and not PORT_TALK.search(_before(match, description))
            and not JOINED_PORT.search(description[match.end():])):
        return LAUNCHER_REASON
    match = LAUNCHER_FOR.search(description)
    if match and not its_own_port and not PORT_TALK.search(_before(match, description)):
        return LAUNCHER_REASON
    match = LAUNCHER_PHRASE.search(description)
    if match and not CLAIM.search(description[:match.start()]):
        return LAUNCHER_REASON
    if LAUNCHER_NAME.search(name) and (not description or LAUNCHER_HINT.search(description)) and not claims:
        return LAUNCHER_REASON

    # Mods, fixes, patches and translations for another port.
    for pattern in (MOD_WORD, PATCH_WORD):
        match = pattern.search(description)
        # The last item of a list is a feature of the port ("..., widescreen patch, and mod loader").
        if match and not CLAIM.search(description[:match.start()]) and not LAST_OF_A_LIST.search(description[:match.start()]):
            return ADD_ON_REASON
    if MODS_OPENING.search(description):
        return ADD_ON_REASON
    for pattern in (FIX_OPENING, FOR_A_PORT):
        match = pattern.search(description)
        if match and not ITS_OWN.search(match.group("what") or match.group("what2") or ""):
            return ADD_ON_REASON
    match = NAMED_A_PORT.search(description)
    says_port = match and not re.search(r"\b(?:for|on|of|to|in)\b", description[:match.start()], re.IGNORECASE)
    if not claims and not says_port and (ADD_ON_NAME.search(name) or topics & ADD_ON_TOPICS):
        return ADD_ON_REASON

    # Software that was never a game.
    if SOFTWARE_PORT.search(description) or (SOFTWARE_WORDS.search(description) and not claims):
        return SOFTWARE_REASON
    return None


# Anything that marks a candidate as a game: a word in its name the searches look for, a console,
# or game talk in its description or topics. A candidate with none of these was found by a loose
# phrase ("native port of TypeScript") and waits under "not clearly a game".
GAME_SIGN = re.compile(
    r"\bgames?\b|\broms?\b|\bdis[ck]s?\b|\biso\b|\bconsoles?\b|\barcade\b|\bplay(?:s|ed|able|ing|ers?)?\b|gameplay|multiplayer"
    r"|\bco-?op\b|\bcontrollers?\b|gamepad|\bfps\b|widescreen|remaster|\brpg\b|platformer|shooter|\bracing\b|bring your own"
    r"|your own (?:copy|dump|files|cd|cds)|\bpc port\b|\b(?:19[7-9]\d|20[0-2]\d)\)|\bemulat|\bstatic(?:ally)? recomp|decompilation",
    re.IGNORECASE)


def looks_like_a_game(source):
    found = source.get("found", {})
    name = source["repo"].split("/")[-1]
    description = found.get("description") or ""
    topics = " ".join(found.get("topics") or [])
    return bool(re.search(r"recomp|decomp", name, re.IGNORECASE) or re.search(r"(?<![a-z])port(?![a-z])", name, re.IGNORECASE)
                or re.search(r"[a-z]Port(?![a-z])", name)
                or GAME_SIGN.search(f"{description} {topics}") or guess_origin(description, name, topics))


# Builds that run only on a console, never on a PC: a PS5 package and its builder, or a port to a
# handheld. The release files often name it.
CONSOLE_BUILD_FILE = re.compile(r"ps5|PPSA\d{5}|recompstore|\.(pkg|vpk|cia|nro|nsp|wua|wbfs)$", re.IGNORECASE)
# "for 3DS" alone usually names the console the game came from, so a handheld counts as the target
# only after "on", "to" or "for the".
CONSOLE_TARGET = re.compile(r"sie-ps5|\b(for|on|to) (the )?(ps5|playstation 5|xbox series)\b|\b(on|to) (the )?(psp|ps ?vita|vita|3ds|ps3|wii u)\b|\bfor the (psp|ps ?vita|vita|3ds|wii u)\b|->\s*(psp|vita|ps5)\b|developer mode|aroma homebrew", re.IGNORECASE)
PC_WORDS = re.compile(r"\b(windows|linux|pc|steam ?deck|macos|desktop)\b", re.IGNORECASE)
# A build for a phone, a Mac, a handheld or another console. When nothing says Windows, Linux or PC
# as well, a person checks that it runs on a PC before it is listed.
ELSEWHERE = re.compile(
    r"\b(?:on|for|to|no|para) (?:the |a |an )?(?:nintendo switch|switch|android|ios|iphone|ipad|mac|macos|apple silicon(?: macs)?"
    r"|ps ?vita|meta quest|quest|apple vision pro|anbernic|miyoo|retroid|(?:arm64 |retro )?handhelds|browser)\b"
    r"|\bportmaster\b|\bnatively on (?:apple|mac)", re.IGNORECASE)
RUNS_ON_A_PC = re.compile(r"\b(windows|linux|pcs?|steam ?deck|desktop|win64|win32)\b", re.IGNORECASE)

# Game names that are really a phrase about the project: "a PS1 game", "Native PlayStation 5".
NOT_A_GAME_NAME = re.compile(
    r"^(an? |an?$|windows\b|linux\b|first\b|another\b|optional\b|online\b|mods?\b|installer\b|playstation( [1-5])?$|native\b"
    r"|unofficial\b|experimental\b|automated\b|your own\b|in-game$|(?:[\w/-]+ )?games?$|closed\b|private\b|mirror\b|launcher\b"
    r"|every\b|play\b|turns?\b|convert\b|fix(?:es)?\b|modern$|combined$|community\b|original$|research\b|repo\b|cleaned|early\b|static\b|full\b"
    r"|source\b|this\b|my\b|simple\b|complete\b|wip\b|work in progress\b|the$|port$|made$|boy$|the greatest\b|best\b"
    r"|introducing\b|barebones\b|semi\b|matching\b|bytecode\b|moved to\b|bundling\b|precompiled\b|backup\b|program that\b"
    r"|modifying\b|i'm\b|reverse engineering\b|cancelled\b|ai ass?i\w+\b|experimento\b|hd-2d|multi-console\b|noncommercial\b"
    r"|watch\b|decomp\b|recomp\b"
    r"|(?:[\w/'-]+ ){0,4}(?-i:games?|platformer|shooter|title|adventure|rpg)$)"
    r"|\b(provides|homebrew)\b|->|\bfor the\b|\bfork of\b|\balternative for\b|\bresearch\b|\bcontrols\b|\baot\b", re.IGNORECASE)

# Words that make a person look before listing.
LOOK_FIRST = re.compile(r"launcher", re.IGNORECASE)

# Words that show a project is a recomp, decompilation or port of an existing game.
IS_A_PORT = re.compile(r"recomp|decomp|\bport(ed)?\b|\bnative\b|recompil|reverse.?engineer|reimplementation|pc version|re-?implementation", re.IGNORECASE)

# Where a game's name stops in a description. A full stop ends it only before a new sentence, and
# never after a short form that is part of a name ("Plants vs. Zombies", "Dr. Mario"). Words that
# start a clause about how the port was made end it too ("... by static recompilation", "... made
# with PSXrecomp", "... built through", "... that runs on"). "from" and "in" are left alone: they
# are in too many names ("Zombie Dinos from Planet Zeltoid", "Alice in Wonderland").
_NAME_END = (
    r"(?: \(| (?:for|to|on) (?=(?:(?:the|a|an|modern|native|sony|nintendo|sega|microsoft|original|64-bit|x86-64|ps|arm64|apple) ){0,2}"
    r"(?:windows|linux|pcs?|desktop|steam|mac|macos|x86|x64|android|ios|web|browser|ps\d|psp|vita|switch|xbox|wii|n64|nintendo"
    r"|playstation|psx|sega|dreamcast|gamecube|3ds|snes|nes|gba|dos|virtual ?boy|game ?boy|modern|native|portmaster|retro|handhelds?|silicon|c\b|c\+\+)\b)"
    r"| into | using | via | by | made | built | done | based on | powered by | rebuilt | that | which | through | as an? | para | pour | mediante "
    r"| in (?=(?:rust|c|c\+\+|c#|unity|monogame|godot|pure|webgl|java|python|go)\b)"
    r"| with (?=(?:new|enhanced|quality|modern|many|optional|full|support|widescreen|improvements?|fix(?:es)?|added|additional"
    r"|some|various|online|native|high|hd|mods?|nvidia|dlss|sdl\d?|vulkan|opengl|extra|per-\w+|its|lots|tons|enhancements"
    r"|features|stereo|vr)\b)"
    r"| [-\u2013\u2014] (?=(?-i:[a-z]))|: (?=(?-i:[a-z]))|[,;]"
    r"|(?<!\bvs)(?<!\bdr)(?<!\bmr)(?<!\bmrs)(?<!\bst)(?<!\bjr)(?<!\bno)\.\s+(?=(?-i:[A-Z][a-z]))|\.$|$)")

_CONSOLES_IN_BRACKETS = (r"xbox(?: 360| one)?|xbla|ps[1-5]|psx|psp|ps ?vita|playstation(?: [1-5])?|n64|nintendo 64|gamecube|wii(?: u)?"
                         r"|switch|snes|nes|gba|gbc|nds|3ds|saturn|dreamcast|genesis|mega drive|arcade|pc|cd-?i|amiga|neo ?geo(?: mvs)?"
                         r"|naomi(?: 2)?|chihiro|3do|dos|virtual boy|game gear|master system")

# Game names in descriptions: "recompilation of <game> (", "port of <game> for", "<game> recompiled".
# A lower-case "the" before the name is dropped; "The" with a capital is part of it ("The Last Blade").
GAME_IN_TEXT = [
    re.compile(r"(?:(?:recompilation|recomp|decompilation|port|rebuild|reimplementation|version|remaster|remake) of"
               r"|(?:recompilation|recomp|decompilation) project (?:for|of)"
               r"|(?:recompilaci[o\u00f3]n est[a\u00e1]tica|recompila[c\u00e7][a\u00e3]o est[a\u00e1]tica|recompila[c\u00e7][a\u00e3]o em c"
               r"|decompila[c\u00e7][a\u00e3]o(?: nao-matching)?|port nativo para (?:pc|windows)) d[eo]) (?-i:the )?"
               r"(?:[A-Za-z0-9 ]+ (?:version|release) of )?(.+?)" + _NAME_END, re.IGNORECASE),
    re.compile(r"^(.+?) (?:recompiled|statically recompiled|static recompilation|pc port|native pc port|decomp)\b", re.IGNORECASE),
    # "Asura's Wrath (Xbox 360) - port nativo para PC": the name, then its console or year in brackets.
    re.compile(rf"^((?-i:[A-Z0-9])[^()\[\]|]{{1,60}}?) \((?:[^()]*[ ,/])?(?:{_CONSOLES_IN_BRACKETS}|(?:19[7-9]|20[0-2])\d)(?:[ ,/][^()]*)?(?<!port)(?<!recomp)\)",
               re.IGNORECASE),
    # "Halo 3 recomp and native port", "Harvest Moon 64 Decompilation".
    re.compile(r"^([^,.;!?\u2013\u2014]{2,60}?)(?: [-\u2013\u2014:])? (?:(?:pc|xbox|native|static) )?"
               r"(?:recomp|recompilation|decompilation|native port)\b", re.IGNORECASE),
    # "Dark Souls: Prepare to Die Edition running natively on Apple silicon Macs".
    re.compile(r"^(?:play )?(.+?),? (?:rebuilt to run |running |runs |now runs )?natively (?:on|for)\b", re.IGNORECASE),
]


CONSOLE_WORDS = (r"(?:the )?(?:original )?(?:xbox(?: 360| one)?|xbla|ps[1-5]|psp|vita|playstation(?: [1-5])?|n64|nintendo 64|gamecube"
                 r"|wii(?: u)?|switch(?: 2)?|snes|nes|gba|nds|3ds|saturn|dreamcast|genesis|mega drive|arcade|pc|philips cd-?i|cd-?i"
                 r"|c64|amiga|atari st|neo ?geo|android|ios|android/ios|windows|macintosh|j2me|dos)")

# A describing phrase in front of the name: "Philips CD-i game Alien Gate", "2005 street-racing game
# Juiced", "Czech game Kdo chce bit milionare". The phrase has a console, a year or a lower-case word
# in it, so a name like "Squid Game Unleashed" is left whole.
_GAME_PHRASE = re.compile(
    rf"^(?:the |an? )?(?:(?:\d{{4}}|{CONSOLE_WORDS}|czech|dutch|polish|german|french|japanese|italian|spanish|classic|original"
    rf"|(?-i:[a-z][\w/-]*)) )*games? (?=[\"\u201c']?(?-i:[A-Z0-9]))", re.IGNORECASE)
_GAME_AFTER = re.compile(r",? the (?:\d{4} )?(?:[\w-]+ ){0,2}game$", re.IGNORECASE)
_MAKERS = r"(?:SNK|SEGA|Sega|Midway|Gameloft|CAVE|Cave|MicroProse|Capcom|Konami|Namco|Taito|Glu Mobile|Glu|Bullfrog|Sierra|Psygnosis|SNK/Evoga)"


def tidy_game(game):
    """A game name without notes around it: "(PS2)", "Xbox game ...", "... Recomp: experimental"."""
    game = re.sub(r"\s*[\(\[](?!\d{4}[\)\]])[^\)\]]*[\)\]]", "", game)
    # A bracket that never closes: "Starship (Star Fox 64" is the project's name and then the
    # game's; after a longer name the bracket starts a note.
    if "(" in game and ")" not in game:
        before, _, after = game.partition("(")
        game = after if len(before.split()) <= 1 and after.strip() else before
    game = re.sub(r"^[^\w\"'(]+", "", game.replace(")", "") if "(" not in game else game)
    game = re.sub(r"^(?:an? |the )?(?:(?:native|unofficial|fan-made|fan|open[- ]source|standalone|experimental|independent"
                  r"|playable|complete|full|faithful|free|official|discontinued) )+", "", game, flags=re.IGNORECASE)
    game = re.sub(r"\s+(?:for|on) (?:windows|linux|pc|steam deck)\b.*$|\s*->.*$|\s+pc$", "", game, flags=re.IGNORECASE)
    game = re.sub(rf"^{CONSOLE_WORDS}(?: version| release| game| title| port)+(?: of)?\s+", "", game, flags=re.IGNORECASE)
    game = re.sub(rf"^{_MAKERS}'s ", "", game)
    game = re.sub(rf"^(?:the )?(?:classic|original) {CONSOLE_WORDS} (?=(?-i:[A-Z]))", "", game, flags=re.IGNORECASE)
    game = _GAME_PHRASE.sub("", game)
    game = _GAME_AFTER.sub("", game)
    game = re.sub(r"^(?:[A-Za-z]?[a-z/-]+ ){0,3}(?:builds?|demo|edition) of (?:the )?", "", game)
    game = re.sub(r"\s+and its sequels?$", "", game)
    game = re.sub(r"\s+(?:recomp\w*|decomp\w*|native|natively|pc port|port)\b.*$|\s+project$", "", game, flags=re.IGNORECASE)
    game = re.sub(r":? an?$", "", game)
    # The console after the name: "Ace Combat 2 PlayStation", "Sunset Riders SNES".
    game = re.sub(r"(?:\s+-)?\s+(?:playstation(?: [1-5])?|ps[1-5]|psx|psp|nintendo 64|n64|snes|nes|gba|xbox(?: 360)?|dreamcast|gamecube|android)$",
                  "", game, flags=re.IGNORECASE)
    game = game.strip(" -:'\"\ufffd,;\u2013\u2014\u00b7|")
    if not game or re.fullmatch(CONSOLE_WORDS, game, flags=re.IGNORECASE) or re.fullmatch(r"[\d\s]+", game) or NOT_A_GAME_NAME.search(game):
        return None
    return game


def game_from_text(text):
    for pattern in GAME_IN_TEXT:
        match = pattern.search(text or "")
        if match:
            game = match.group(1).strip(" '\"")
            words = game.split()
            if (1 <= len(words) <= 9 and not re.search(r"\b(a|an|my|this|the game|games|code|engine|binary|executable)\b$", game, re.IGNORECASE)
                    and not re.search(r"\b(?:recompiles?|installs?|builds?|turns?|converts?) ", game)):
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


# The consoles guess_origin looks for ahead of all others.
ORIGINS_CHECKED_FIRST = {"dos", "pc", "neogeo", "neogeocd"}
# Consoles whose words matched too much before 2026-12-18: "8 GB" read as the Game Boy, "Super NES"
# as the NES, "Operation Genesis" and "Genesis3D" as the Genesis, "Wii U" with a hyphen as the Wii,
# "PC engine" as the PC Engine, "SMS" (Super Mario Sunshine) as the Master System.
ORIGINS_GUESSED_TOO_EASILY = {"gb", "nes", "genesis", "wii", "pce", "sms"}


# Words that say the game itself came out on a PC or on DOS. "(PC)" alone and "Dos" alone are in too
# many other places ("on a big screen (PC)", "Monster Hunter 2 (Dos)") to overrule a console on record.
CAME_OUT_ON = {
    "pc": re.compile(r"(?<![a-z])pcrecomp|\bgog\b|\bsteam (?:copy|version|release)\b|\bwin(?:32|16)\b|\bwindows (?:95|98|9x|3\.1)"
                     r"|\b(?:the|original|classic|\d{4}) pc game\b|\((?:gog |steam |\d{4},? )?pc\)\s*(?:for|to|on|static|recomp|-|\u2014)",
                     re.IGNORECASE),
    "dos": re.compile(r"ms-dos|\bdos (?:game|version|original|release)\b|\bdos,? (?:19|20)\d\d\b|\b(?:19|20)\d\d,? dos\b", re.IGNORECASE),
}


def checked_origin(origin, guessed, description):
    """The console to keep for a candidate that has one on record: the new guess where the recorded
    one may be wrong (a DOS game landed on the handheld its port also runs on, a Hyper Neo Geo 64
    game on the Nintendo 64), and the recorded one everywhere else."""
    if origin in ORIGINS_GUESSED_TOO_EASILY:
        return guessed
    if guessed in CAME_OUT_ON:
        return guessed if CAME_OUT_ON[guessed].search(description) else origin
    if guessed in ORIGINS_CHECKED_FIRST:
        return guessed
    if origin == "n64" and guessed == "arcade" and re.search(r"neo ?-?geo", description, re.IGNORECASE):
        return guessed
    return origin


def fill_names(source, hints):
    """Fills in the game and console when they are missing, from the hints and the description.
    Done for every candidate, so one left for a person carries the best guess. A name that was read
    from the description before is read again, so it follows fixes to the reading."""
    found = source.get("found", {})
    description = found.get("description") or ""
    hint_game, hint_origin = hints.get(source["repo"].lower(), (None, None))
    game = source.get("game")
    if game and game in description and tidy_game(game) != game:
        game = None
    if not game or game in description:
        described = game_from_text(description)
        source["game"] = (hint_game if hint_game and not NOT_A_GAME_NAME.search(hint_game) else None) or described or game
    guessed = guess_origin(description, source["repo"], " ".join(found.get("topics") or []))
    if source.get("origin"):
        source["origin"] = checked_origin(source["origin"], guessed, description)
    else:
        origin = guessed or hint_origin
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
            return "rejected", f"It's {what}. Only recomps of games are listed."
    if ADD_ON.search(description):
        return "rejected", ADD_ON_REASON
    reason = no_game_of_its_own(source)
    if reason:
        return "rejected", reason
    files = " ".join((found.get("files") or {}).values())
    pc_files = any(OS_WORDS[system].search(name) for system in ("windows", "linux") for name in (found.get("files") or {}).values())
    if CONSOLE_BUILD_FILE.search(files) or (CONSOLE_TARGET.search(description) and not PC_WORDS.search(description) and not pc_files):
        return "rejected", "It's built to run on a console. It has no PC build."
    if LOOK_FIRST.search(source["repo"].split("/")[-1]) or LOOK_FIRST.search(description[:60]):
        fill_names(source, hints)
        return "new", "might be a launcher"
    fill_names(source, hints)
    if not IS_A_PORT.search(text) and source["repo"].lower() not in hints:
        return "new", "not clearly a recomp or port"
    if not looks_like_a_game(source) and source["repo"].lower() not in hints:
        return "new", "not clearly a game"
    if ELSEWHERE.search(description) and not RUNS_ON_A_PC.search(description) and not pc_files:
        return "new", "might not run on a PC"
    if not source.get("game"):
        return "new", "game unknown"
    if not source.get("origin"):
        return "new", "console unknown"
    if source["origin"] in ("pc", "dos"):
        return "new", "port of a PC game"
    return "listed", None


def read_topics(sources):
    """Asks GitHub for the topics of waiting candidates that have none on record, and flags the
    candidates whose repository is gone. Returns how many listings it changed."""
    waiting = {recomp_id: source for recomp_id, source in sources.items()
               if source.get("status") == "new" and not source.get("host") and "topics" not in source.get("found", {})
               and GONE_FLAG not in source.get("found", {}).get("flags", [])}
    answers = GitHub().topics(sorted({source["repo"] for source in waiting.values()}))
    changed = 0
    for recomp_id, source in waiting.items():
        if source["repo"] not in answers:
            continue
        found = source.setdefault("found", {})
        topics = answers[source["repo"]]
        if topics is None:
            found.setdefault("flags", []).append(GONE_FLAG)
        else:
            found["topics"] = topics
        write_source(recomp_id, source)
        changed += 1
    return changed


def github_copies(sources):
    """{listing id: the GitHub repository it copies} for waiting candidates on another host whose
    project also has a GitHub listing: the same name, the same owner apart from punctuation, and
    the same release."""
    on_github = {}
    for source in sources.values():
        if not source.get("host"):
            on_github.setdefault(loose_key(source["repo"]), source)
    copies = {}
    for recomp_id, source in sources.items():
        twin = on_github.get(loose_key(source["repo"])) if source.get("host") and source.get("status") == "new" else None
        if twin and twin.get("found", {}).get("release") == source.get("found", {}).get("release"):
            copies[recomp_id] = twin["repo"]
    return copies


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dry-run", action="store_true", help="write the summary only")
    parser.add_argument("--recomplauncher-only", action="store_true", help="only listings on RecompLauncher's list")
    parser.add_argument("--read-topics", action="store_true",
                        help="first ask GitHub for the topics of waiting candidates that have none on record")
    args = parser.parse_args()

    hints = recomplauncher_hints()
    if args.read_topics and not args.dry_run:
        print(f"topics read for {read_topics(read_sources())} candidate(s)")
    sources = read_sources()
    copies = github_copies(sources)
    outcomes = {"listed": [], "rejected": [], "new": []}
    for recomp_id, source in sorted(sources.items()):
        if recomp_id in LEFT_OUT:
            # Left out on purpose: put back to rejected if anything listed it or set it waiting.
            if source.get("status") != "rejected":
                source["status"] = "rejected"
                source.setdefault("reason", "RomBox leaves it out.")
                source.pop("waiting", None)
                source.pop("listed_by", None)
                outcomes["rejected"].append((recomp_id, source, source["reason"]))
                if not args.dry_run:
                    write_source(recomp_id, source)
            continue
        if source.get("status") != "new" or args.recomplauncher_only and source["repo"].lower() not in hints:
            continue
        before = json.dumps(source, sort_keys=True)
        if recomp_id in copies and source["repo"].lower() not in hints:
            status, note = "rejected", COPY_REASON.format(repo=copies[recomp_id])
        else:
            status, note = review(source, hints)
        outcomes[status].append((recomp_id, source, note))
        if args.dry_run:
            continue
        if status == "rejected":
            source["status"], source["reason"] = "rejected", note
            source.pop("waiting", None)
        elif status == "listed":
            # Marked so the review page can show what the rules listed without a person.
            source["status"], source["listed_by"] = "listed", note or "rules"
            source.pop("waiting", None)
        elif note:
            source["waiting"] = note
        if json.dumps(source, sort_keys=True) != before:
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
