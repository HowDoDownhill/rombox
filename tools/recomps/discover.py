"""Finds recomps RomBox doesn't list yet and writes a source file for each, marked "new".

    python tools/recomps/discover.py [--limit N] [--max-new N] [--skip-searches]
    python tools/recomps/discover.py --recomplauncher-only [--max-new N]

RomBox lists everything on RecompLauncher's published list (decided 2026-12-18). The nightly sync
runs with --recomplauncher-only on main, and review.py lists what it writes without a person. The
search below runs on the pull request branch and leaves RecompLauncher's repositories to the sync.

Where it looks:
  - GitHub repositories with a recomplauncher.json or .recomp.json (each project's own description)
  - GitHub repositories built on the known recomp toolchains (N64ModernRuntime, XenonRecomp, ReXGlue)
  - GitHub repositories tagged recomp, n64recomp, static-recompilation, recompilation or pc-port
  - GitHub repositories with recomp, recompiled, decomp, pc port and similar words in their name or
    description (NAME_SEARCHES), each search split by creation date past GitHub's 1,000 results
  - GitLab projects with those topics, or "recomp" or "recompiled" in their name or description
    (GitLab.com has no code search open to everyone, so files can't be searched for there)
  - open issues on RomBox's repository labelled recomp-request or recomp-listing, with a GitHub or
    GitLab link

A repository becomes a candidate only when its newest release has a build for Windows, Linux or
macOS. Everything else about it (game, console, IGDB id) is a guess for a person to check. Merging
the pull request that adds a "new" file, with its status changed to "listed", is what lists it.
Repositories already in web/recomps/sources/ under any status are never proposed again.

Writes build/recomps/discovery.md, the pull request's description.
"""

import argparse
import datetime
import json
import os
import re
import sys
import urllib.error
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from recomps_lib import (BUILD, RECOMPLAUNCHER_LIST, USER_AGENT, WEB, GitHub, choose_files, fetch, forge, id_for,  # noqa: E402
                         loose_key, rate_limited, read_sources, repo_key, write_source)
from build_index import read_manifest  # noqa: E402

ROMBOX_REPO = "HowDoDownhill/rombox"

CODE_SEARCHES = [
    "filename:recomplauncher.json",
    "filename:.recomp.json",
    "N64ModernRuntime filename:.gitmodules",
    "XenonRecomp filename:.gitmodules",
    "rexglue filename:.gitmodules",
]

REPOSITORY_SEARCHES = [
    "topic:recomp",
    "topic:n64recomp",
    "topic:static-recompilation",
    "topic:recompilation",
    "topic:pc-port",
]

# Words recomps and ports use in their names and descriptions, taken from the projects RecompLauncher
# lists. Each search is split by creation date, so none stops at GitHub's 1,000 results.
NAME_SEARCHES = [
    "recomp in:name",
    "recompiled in:name",
    "recompilation in:name",
    "xberecomp in:name",
    "decomp in:name",
    "decompilation in:name",
    "pc-port in:name",
    '"pc port" in:name,description',
    '"native port" in:description',
    '"static recompilation" in:description',
    '"recompiled" in:description',
]


# Repositories looked at and passed over (no build yet, gone, refused) are looked at again after
# this many days, so wide searches don't spend each night on the same ones.
CHECKED_FILE = WEB / "checked.json"
# The sync's own record, so it and the search, on different branches, never change the same file.
CHECKED_RECOMPLAUNCHER_FILE = WEB / "checked-recomplauncher.json"
RECHECK_DAYS = 14

GITLAB_TOPICS = ["recomp", "n64recomp", "static-recompilation", "recompilation", "pc-port"]

GITLAB_SEARCHES = ["recomp", "recompiled"]

REQUEST_LABELS = ["recomp-request", "recomp-listing"]

# Words that name a console, in .recomp.json's system field, topics or names, to RomBox's origin ids.
# The first match wins. A game that says it came from DOS or a PC is checked first, since those
# descriptions go on to name the consoles and handhelds the port runs on ("Rogue (DOS, 1985) ...
# Windows, Linux, Nintendo 3DS"). "PC" on its own usually names where a port runs ("PC port",
# "native PC game"), so only wording about the original counts: "(PC)", "the PC game", "Win32
# binary", "Windows 95", "your own GOG copy", and the pcrecomp toolkit, which only takes PC games.
# Neo Geo comes before the Nintendo 64, because the Hyper Neo Geo 64 is an arcade board whose
# recomps build on N64Recomp.
ORIGIN_WORDS = [
    (r"\bdos\b|ms-dos", "dos"),
    (r"(?<![a-z])pcrecomp|\((?:(?:gog|steam|windows|win32|win9x|\d{4}),? )?pc(?:,[^)]*)?\)|\(pc \d{4}\)|\b(?:the|original|classic|\d{4}) pc game\b"
     r"|\bwin(?:32|16)\b(?=,|\)| (?:binary|game|games|exe|executable|client|build|edition|version))"
     r"|\bwindows (?:95|98|9x|3\.1x?)\b|\bwin9x\b|\bgog\b|\bsteam (?:copy|version|release)\b|\(steam\b|\bx86 exe\b", "pc"),
    (r"hyper neo ?-?geo(?: 64)?|\bhng64\b", "arcade"),
    (r"neo ?-?geo ?cd", "neogeocd"),
    (r"neo ?-?geo(?! ?pocket)|neogeorecomp|\bmvs\b", "neogeo"),
    (r"\bn64\b|nintendo ?64|n64recomp|n64modernruntime", "n64"),
    (r"xbox ?360|\bx360\b|xenon|rexglue", "x360"),
    (r"xbox ?series|\bxsx\b", "xseries"),
    (r"xbox ?one", "xone"),
    (r"\boriginal xbox\b|\bxbox\b|\bxbe\b", "xbox"),
    (r"\bps5\b|playstation ?5", "ps5"),
    (r"\bps4\b|playstation ?4", "ps4"),
    (r"\bps3\b|playstation ?3", "ps3"),
    (r"\bps2\b|playstation ?2", "ps2"),
    (r"\bps1\b|\bpsx\b|playstation ?(1|one)\b", "ps1"),
    (r"\bpsp\b", "psp"),
    (r"\bvita\b", "vita"),
    (r"gamecube|\bgcn?\b|dolphin", "gc"),
    (r"\bwii[ -]?u\b", "wiiu"),
    (r"\bwii\b", "wii"),
    (r"\bsnes\b|super nintendo|super famicom|super nes\b", "snes"),
    (r"\bnes\b|famicom", "nes"),
    (r"\bgba\b|game ?boy advance", "gba"),
    (r"\bgbc\b|game ?boy colou?r", "gbc"),
    (r"(?<!\d )(?<!\d)\bgb\b|game ?boy", "gb"),
    (r"\b3ds\b", "3ds"),
    (r"\bnds\b|nintendo ds|\bds\b", "ds"),
    (r"(?<!operation )\bgenesis\b|mega ?drive|genesisrecomp", "genesis"),
    (r"sega ?cd|mega ?cd", "segacd"),
    (r"\b32x\b", "s32x"),
    (r"master system", "sms"),
    (r"game ?gear", "gg"),
    (r"saturn", "saturn"),
    (r"dreamcast|\bdc\b", "dc"),
    (r"arcade|\bmame\b|\bcps[123]\b|naomi|\bchihiro\b", "arcade"),
    (r"(?<!\d )\bpc[ -]?engine\b(?! (?:in|written|for)\b)|turbografx", "pce"),
    (r"virtual ?boy", "vb"),
    (r"\bcd-?i\b", "cdi"),
    (r"\bamiga\b", "amiga"),
    (r"\b3do\b", "3do"),
    (r"atari jaguar|\bjaguar\b(?= (?:game|version|rom))", "jaguar"),
    (r"atari ?2600|\batari vcs\b", "atari2600"),
    (r"switch ?2", "switch2"),
    (r"\bswitch\b", "switch"),
    (r"\bdos\b", "dos"),
]

# Consoles their makers still sell. Recomps of their games carry a flag for the reviewer.
STILL_ON_SALE = {"switch", "switch2", "ps5", "xseries"}

IGDB_PLATFORMS = {
    "n64": 4, "x360": 12, "xbox": 11, "xone": 49, "ps1": 7, "ps2": 8, "ps3": 9, "ps4": 48, "psp": 38,
    "vita": 46, "gc": 21, "wii": 5, "wiiu": 41, "snes": 19, "nes": 18, "gb": 33, "gbc": 22, "gba": 24,
    "ds": 20, "3ds": 37, "genesis": 29, "segacd": 78, "saturn": 32, "dc": 23, "arcade": 52, "switch": 130,
    "dos": 13, "pc": 6,
}


def guess_origin(*texts):
    joined = " ".join(text for text in texts if text).lower()
    for pattern, origin in ORIGIN_WORDS:
        if re.search(pattern, joined):
            return origin
    return None


class Igdb:
    """IGDB game lookups, when TWITCH_CLIENT_ID and TWITCH_CLIENT_SECRET are set."""

    def __init__(self):
        self.client_id = os.environ.get("TWITCH_CLIENT_ID")
        secret = os.environ.get("TWITCH_CLIENT_SECRET")
        self.token = None
        if self.client_id and secret:
            request = urllib.request.Request(
                f"https://id.twitch.tv/oauth2/token?client_id={self.client_id}&client_secret={secret}&grant_type=client_credentials",
                method="POST")
            with urllib.request.urlopen(request, timeout=30) as response:
                self.token = json.load(response)["access_token"]

    def find(self, game, origin):
        if not self.token or not game:
            return None
        platform = IGDB_PLATFORMS.get(origin)
        where = f" where platforms = ({platform});" if platform else ""
        body = f'search "{game.replace(chr(34), "")}"; fields id,name; limit 1;{where}'.encode()
        request = urllib.request.Request("https://api.igdb.com/v4/games", data=body, method="POST", headers={
            "Client-ID": self.client_id, "Authorization": f"Bearer {self.token}", "Accept": "application/json"})
        with urllib.request.urlopen(request, timeout=30) as response:
            results = json.load(response)
        return {"id": results[0]["id"], "name": results[0]["name"]} if results else None


def gather_repositories(github, args, report):
    """Every repository worth a look, with its host and where it was found."""
    found = {}

    def add(repo, why, host="github.com"):
        if repo and "/" in repo:
            found.setdefault(repo_key(repo, host), {"repo": repo, "host": host, "why": []})["why"].append(why)

    def run_searches(queries, results, repo_of, unit):
        """Runs one kind of GitHub search. When GitHub's rate limit stops one, what it found so far
        is kept and the rest of that kind wait for the next run."""
        for position, query in enumerate(queries):
            count = 0
            try:
                for item in results(query):
                    add(repo_of(item), query)
                    count += 1
            except urllib.error.HTTPError as error:
                if not rate_limited(error):
                    raise
                print(f"  GitHub's rate limit stopped `{query}` ({error.code}); it and the rest of its kind wait for the next run", file=sys.stderr)
                report.append(f"- `{query}`: stopped by GitHub's rate limit after {count} {unit}")
                report.extend(f"- `{later}`: skipped, GitHub's rate limit" for later in queries[position + 1:])
                return
            report.append(f"- `{query}`: {count} {unit}")

    if not args.skip_searches:
        run_searches(CODE_SEARCHES, lambda query: github.search("code", query, args.limit),
                     lambda item: item["repository"]["full_name"], "file(s)")
        run_searches(REPOSITORY_SEARCHES, lambda query: github.search("repositories", query, args.limit),
                     lambda item: item["full_name"], "repositories")
        run_searches(NAME_SEARCHES, github.search_by_date, lambda item: item["full_name"], "repositories")
        gitlab = forge("gitlab.com")
        # GitLab rate-limits anonymous searches for minutes at a time. When it does, its
        # searches wait for the next run and GitHub's go ahead.
        gitlab.max_wait = 60
        gitlab_searches = [(f"topic:{topic}", f"gitlab topic:{topic}", {"topic": topic}) for topic in GITLAB_TOPICS]
        gitlab_searches += [(words, f"gitlab search:{words}", {"search": words, "order_by": "star_count", "sort": "desc"})
                            for words in GITLAB_SEARCHES]
        for name, why, params in gitlab_searches:
            count = 0
            try:
                for project in gitlab.search_projects(args.limit, **params):
                    add(project["path_with_namespace"], why, "gitlab.com")
                    count += 1
            except urllib.error.HTTPError as error:
                print(f"  GitLab refused more searches ({error.code}); the rest wait for the next run", file=sys.stderr)
                report.append(f"- GitLab `{name}` and later GitLab searches: skipped, GitLab's rate limit")
                break
            report.append(f"- GitLab `{name}`: {count} projects")

    def open_requests(label):
        try:
            return list(github.search("issues", f"repo:{ROMBOX_REPO} is:issue is:open label:{label}", 200))
        except urllib.error.HTTPError as error:
            if not rate_limited(error):
                raise
            report.append(f"- requests labelled `{label}`: skipped, GitHub's rate limit")
            return []

    for label in REQUEST_LABELS:
        for issue in open_requests(label):
            body = issue.get("body") or ""
            for repo in re.findall(r"github\.com/([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)", body):
                add(repo.removesuffix(".git"), f"request #{issue['number']}")
            # GitLab paths can hold subgroups; "/-/" starts a page inside the project.
            for path in re.findall(r"gitlab\.com/([A-Za-z0-9_.\-/]+)", body):
                path = path.split("/-/")[0].strip("/").removesuffix(".git")
                if path.count("/") >= 1:
                    add(path, f"request #{issue['number']}", "gitlab.com")
    return found


def recomplauncher_repositories():
    """{repo_key: {"repo", "host", "why"}} for every repository on RecompLauncher's published list.
    Empty when the list can't be read."""
    try:
        listed = fetch(RECOMPLAUNCHER_LIST, {"User-Agent": USER_AGENT}) or {}
    except (urllib.error.URLError, ValueError) as error:
        print(f"  RecompLauncher's list couldn't be read ({error})", file=sys.stderr)
        return {}
    found = {}
    for app in listed.get("apps", []):
        repo = app.get("repo")
        if isinstance(repo, str) and re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repo):
            host = "gitlab.com" if "gitlab" in str(app.get("host", "")) else "github.com"
            found[repo_key(repo, host)] = {"repo": repo, "host": host, "why": ["recomplauncher list"]}
    return found


def read_recomp_json(client, repo, branch):
    data = client.file_at(repo, branch, ".recomp.json")
    try:
        value = json.loads(data.decode("utf-8-sig")) if data else None
    except (ValueError, UnicodeDecodeError):
        return None
    return value if isinstance(value, dict) else None


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--limit", type=int, default=1000, help="results read per search")
    parser.add_argument("--max-new", type=int, default=40, help="new candidates written per run, to keep each review short")
    parser.add_argument("--skip-searches", action="store_true", help="only read requests")
    parser.add_argument("--recomplauncher-only", action="store_true", help="only RecompLauncher's list (the nightly sync)")
    args = parser.parse_args()

    github = GitHub()
    igdb = Igdb()
    sources = read_sources()
    known = {repo_key(source.get("repo", ""), source.get("host")) for source in sources.values()}
    # A listing that points at a fork names the project it came from as "upstream", so the
    # searches pass that project over as known.
    known |= {repo_key(source["upstream"]) for source in sources.values() if source.get("upstream")}
    known_loosely = {loose_key(source.get("repo", "")) for source in sources.values() if not source.get("host")}
    checked_file = CHECKED_RECOMPLAUNCHER_FILE if args.recomplauncher_only else CHECKED_FILE
    checked = json.loads(checked_file.read_text(encoding="utf-8")) if checked_file.exists() else {}
    today = datetime.date.today()
    recent = {key for key, value in checked.items()
              if (today - datetime.date.fromisoformat(value["checked"])).days < RECHECK_DAYS}

    def passed_over(key, why):
        checked[key] = {"checked": today.isoformat(), "why": why}
    taken = set(sources)
    searches = []
    on_their_list = recomplauncher_repositories()
    if args.recomplauncher_only:
        found = on_their_list
        searches.append(f"- RecompLauncher's list: {len(found)} repositories")
    else:
        found = {key: item for key, item in gather_repositories(github, args, searches).items() if key not in on_their_list}

    # Requests first, then the repositories found by the most searches. A search counts once per
    # repository: a code search returns a file per fork and per copy, which would push repositories
    # full of copied manifests ahead of the recomps people use.
    order = sorted(found.values(), key=lambda item: (not any(why.startswith("request") for why in item["why"]), -len(set(item["why"])), item["repo"].lower()))
    written = []
    skipped = {"already known": 0, "no build in its newest release": 0, "gone": 0, "copies of a GitHub repository": 0, "refused": 0, "passed over lately": 0}

    stopped_by_limit = False
    for item in order:
        if len(written) >= args.max_new:
            break
        repo, host = item["repo"], item["host"]
        client = forge(host)
        if repo_key(repo, host) in known:
            skipped["already known"] += 1
            continue
        if repo_key(repo, host) in recent:
            skipped["passed over lately"] += 1
            continue
        try:
            repository = client.repository(repo)
        except urllib.error.HTTPError as error:
            if rate_limited(error):
                stopped_by_limit = True
                break
            print(f"  {repo}: refused ({error.code}); skipped", file=sys.stderr)
            skipped["refused"] += 1
            passed_over(repo_key(repo, host), "refused")
            continue
        if not repository:
            skipped["gone"] += 1
            passed_over(repo_key(repo, host), "gone")
            continue
        repo = repository["full_name"]
        if repo_key(repo, host) in known:
            skipped["already known"] += 1
            continue
        # Many GitLab projects copy a GitHub repository of the same path; the GitHub one is listed.
        # The owner's name may differ in its punctuation ("Nostalgia_Realm" for "NostalgiaRealm").
        try:
            copies_github = host != "github.com" and (repo_key(repo) in known or loose_key(repo) in known_loosely
                                                      or github.repository(repo))
            release = None if copies_github else client.latest_release(repo, allow_prerelease=True)
        except urllib.error.HTTPError as error:
            if rate_limited(error):
                stopped_by_limit = True
                break
            known.add(repo_key(repo, host))
            print(f"  {repo}: its releases were refused ({error.code}); skipped", file=sys.stderr)
            skipped["refused"] += 1
            continue
        known.add(repo_key(repo, host))
        if host == "github.com":
            known_loosely.add(loose_key(repo))
        if copies_github:
            skipped["copies of a GitHub repository"] += 1
            continue
        chosen = choose_files(release.get("assets", [])) if release else {}
        if not chosen:
            skipped["no build in its newest release"] += 1
            passed_over(repo_key(repo, host), "no build")
            continue

        description = repository.get("description") or ""
        try:
            recomp_json = read_recomp_json(client, repo, repository.get("default_branch", "main")) or {}
            manifest = read_manifest(client, repo, release)
        except (OSError, UnicodeError, ValueError) as error:
            if rate_limited(error):
                stopped_by_limit = True
                break
            print(f"  {repo}: its files couldn't be read ({getattr(error, 'code', error)}); skipped", file=sys.stderr)
            skipped["refused"] += 1
            continue
        origin = guess_origin(str(recomp_json.get("system", "")), " ".join(repository.get("topics", [])), repo, description)
        game = recomp_json.get("game")
        igdb_match = igdb.find(game, origin) if game else None

        flags = []
        if not (repository.get("license") or {}).get("spdx_id") or repository["license"]["spdx_id"] == "NOASSERTION":
            flags.append("no license")
        if repository.get("archived"):
            flags.append("archived")
        if repository.get("fork"):
            flags.append(f"fork of {repository.get('parent', {}).get('full_name', 'another repository')}")
        if release.get("prerelease"):
            flags.append("newest release is a pre-release")
        if origin in STILL_ON_SALE:
            flags.append("console still on sale")
        if all(re.search(r"setup|installer", asset["name"], re.IGNORECASE) for asset in chosen.values()):
            flags.append("only installers")

        recomp_id = id_for(repo, taken)
        taken.add(recomp_id)
        source = {
            "status": "new",
            "repo": repo,
            **({"host": host} if host != "github.com" else {}),
            "name": recomp_json.get("project") or repository.get("name"),
            "game": game,
            "origin": origin,
            "igdb": igdb_match["id"] if igdb_match else None,
            "found": {
                "where": item["why"],
                "description": description,
                "license": (repository.get("license") or {}).get("spdx_id"),
                "stars": repository.get("stargazers_count"),
                "topics": repository.get("topics") or [],
                "release": release["tag_name"],
                "released": (release.get("published_at") or "")[:10],
                "files": {system: asset["name"] for system, asset in chosen.items()},
                "has_recomplauncher_json": manifest is not None,
                "igdb_name": igdb_match["name"] if igdb_match else None,
                "flags": flags,
            },
        }
        if release.get("prerelease"):
            source["prerelease"] = True
        write_source(recomp_id, source)
        written.append((recomp_id, source))
        print(f"new: {recomp_id} ({repo}) {', '.join(flags)}")

    report = ["# New recomps found", "",
              "Each file below is a guess. For each one, check the game, console and IGDB id, then set "
              "`status` to `listed`, or to `rejected` with a `reason`. Merging lists the `listed` ones.", ""]
    if written:
        report += ["| Id | Repository | Game | Console | Builds | Stars | Flags |", "| --- | --- | --- | --- | --- | --- | --- |"]
        for recomp_id, source in written:
            found_facts = source["found"]
            report.append(f"| `{recomp_id}` | [{source['repo']}]({forge(source.get('host')).web_url(source['repo'])}) | {source['game'] or '?'} | "
                          f"{source['origin'] or '?'} | {', '.join(found_facts['files'])} | {found_facts['stars']} | {', '.join(found_facts['flags'])} |")
    else:
        report.append("Nothing new today.")
    requests = sorted({why for _, source in written for why in source["found"]["where"] if why.startswith("request")})
    if requests:
        report += ["", "Requests answered: " + ", ".join(requests)]
    if stopped_by_limit:
        report += ["", "GitHub's rate limit stopped this run early. The repositories it didn't get to wait for the next run."]
    report += ["", "## Searches", ""] + searches + ["", "Skipped: " + ", ".join(f"{count} {why}" for why, count in skipped.items())]
    BUILD.mkdir(parents=True, exist_ok=True)
    checked_file.write_text(json.dumps(dict(sorted(checked.items())), indent=1) + "\n", encoding="utf-8", newline="\n")
    (BUILD / "discovery.md").write_text("\n".join(report) + "\n", encoding="utf-8", newline="\n")
    print(f"{len(written)} new candidate(s); report in {BUILD / 'discovery.md'}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
