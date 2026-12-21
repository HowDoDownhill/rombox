"""Builds RomBox's recomp list, index.json, from the listed sources in web/recomps/sources/.

    python tools/recomps/build_index.py [--previous URL_OR_PATH] [--only ID ...] [--max-checks N]

For each recomp marked "listed" it reads, straight from GitHub or GitLab (a listing's "host", for
example "gitlab.com"; GitHub when it has none): the newest release, the Windows and Linux file and
its SHA-256, the license, the star count and the recomp's own recomplauncher.json. Files outside
GitHub carry their download address ("url"), since RomBox builds GitHub's addresses itself.

Virus checks are left to scan.py, which runs every hour. Until every file of a new release has a
clean result, the entry keeps offering the last checked release and holds the new one under
"next"; scan.py moves it in once it is ready. A recomp seen for the first time is offered straight
away with its files "pending", which RomBox won't install until they are checked.

The output keeps the field names RomBox already reads (apps, files, assets, about.igdb, launcher),
plus the recipes (families, recomps), so one download gives RomBox everything. A report of what
needs a person goes to build/recomps/build-report.md.

With --max-checks, only that many recomps are asked about on this run: new ones first, then the
ones asked about longest ago (each entry's "checked" date). The rest keep their last entry. The
nightly build uses it to stay inside the Actions token's 1,000 requests an hour; every recomp is
still asked about every few days.

Needs GITHUB_TOKEN (or a signed-in gh). GITLAB_TOKEN is optional.
"""

import argparse
import datetime
import hashlib
import json
import sys
import urllib.error
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from recomps_lib import (BUILD, ORIGINS, RELEASE_FIELDS, SYSTEMS, WEB, asset_pattern, choose_files,  # noqa: E402
                         cleared_hashes, forge, promote, read_sources, release_ready)
from build_recipes import collect_recipes  # noqa: E402
from offer import offered_ids  # noqa: E402

PUBLISHED_INDEX = "https://howdodownhill.github.io/rombox/recomps/index-full.json"


def load_previous(location):
    """The last published index, for scan results and details already worked out."""
    try:
        if location.startswith("http"):
            request = urllib.request.Request(location, headers={"User-Agent": "RomBox-recomp-list"})
            with urllib.request.urlopen(request, timeout=60) as response:
                return json.load(response)
        with open(location, encoding="utf-8") as file:
            return json.load(file)
    except (OSError, ValueError, urllib.error.URLError) as error:
        print(f"note: no previous index ({error}); starting fresh", file=sys.stderr)
        return {}


def read_manifest(client, repo, release):
    """The recomp's own recomplauncher.json: a release file of that name, or the file in the
    repository at the release's tag."""
    for asset in release.get("assets", []):
        if asset["name"].lower() == "recomplauncher.json":
            data = client.raw(asset["browser_download_url"])
            break
    else:
        data = client.file_at(repo, release["tag_name"], "recomplauncher.json")
    if not data:
        return None
    try:
        manifest = json.loads(data.decode("utf-8-sig"))
    except (ValueError, UnicodeDecodeError):
        return None
    return manifest if isinstance(manifest, dict) and "start" in manifest else None


def read_release(client, recomp_id, source, release, problems):
    """A release's own fields: tag, files with checksums, file name patterns and manifest."""
    tag = release["tag_name"]
    version = tag.lstrip("vV")
    chosen = choose_files(release.get("assets", []), source.get("files"))
    if not chosen:
        problems.append(f"{recomp_id}: no file in {tag} looks like a Windows or Linux build ({', '.join(a['name'] for a in release['assets'])})")
        return None

    files = {}
    assets = {}
    for system, asset in chosen.items():
        sha256 = (asset.get("digest") or "").removeprefix("sha256:")
        data = None
        if not sha256:
            # Files with no published checksum are downloaded once and hashed.
            data = client.raw(asset["browser_download_url"])
            sha256 = hashlib.sha256(data).hexdigest() if data else None
        if not sha256:
            problems.append(f"{recomp_id}: could not get a checksum for {asset['name']}")
            continue
        files[system] = {"name": asset["name"], "sha256": sha256, "scan": "pending", "size": asset.get("size") or (len(data) if data else None)}
        if client.host != "github.com":
            files[system]["url"] = asset["browser_download_url"]
        assets[system] = asset_pattern(asset["name"], tag, version)

    if not files:
        return None

    block = {
        "tag": tag,
        "version": version,
        "released": (release.get("published_at") or "")[:10],
        "files": files,
        "assets": assets,
        "systems": sorted(files),
    }
    manifest = read_manifest(client, source["repo"], release)
    if manifest:
        block["launcher"] = manifest
    return block


def describe(entry, recomp_id, source, repository):
    """The recomp's own fields, from its listing first and its repository second."""
    game = source.get("game")
    entry.update({
        "id": recomp_id,
        "name": source.get("name") or repository.get("name") or entry.get("name") or recomp_id,
        "game": game,
        "origin": source["origin"],
        "repo": source["repo"],
        "author": source["repo"].split("/")[0],
        "page": forge(source.get("host")).web_url(source["repo"]),
        "blurb": source.get("blurb") or repository.get("description") or entry.get("blurb") or "",
        "needs": source.get("needs") or (f"Your own copy of {game}" if game else ""),
        "license": (repository.get("license") or {}).get("spdx_id") if repository else entry.get("license"),
        "archived": bool(repository.get("archived")) if repository else entry.get("archived", False),
        "stars": repository.get("stargazers_count") if repository else entry.get("stars", 0),
    })
    # Only the systems RomBox installs on stay in the list.
    for release in (entry, entry.get("next") or {}):
        for field in ("files", "assets"):
            if field in release:
                release[field] = {system: value for system, value in release[field].items() if system in SYSTEMS}
        if "files" in release:
            release["systems"] = sorted(release["files"])
    entry.pop("host", None)
    if source.get("host"):
        entry["host"] = source["host"]
    entry.pop("about", None)
    entry.pop("games", None)
    if source.get("igdb"):
        entry["about"] = {"igdb": source["igdb"]}
    if source.get("games"):
        entry["games"] = [{"name": item["name"], **({"about": {"igdb": item["igdb"]}} if item.get("igdb") else {})} for item in source["games"]]


def build_entry(recomp_id, source, previous_app, problems):
    repo = source["repo"]
    client = forge(source.get("host"))
    release = client.latest_release(repo, allow_prerelease=source.get("prerelease", False))
    if not release:
        problems.append(f"{recomp_id}: {repo} has no release with files")
        return None

    tag = release["tag_name"]
    same_repo = previous_app is not None and previous_app.get("repo") == repo and previous_app.get("host") == source.get("host")
    entry = json.loads(json.dumps(previous_app)) if same_repo else {}
    cleared = cleared_hashes(source)

    # Nothing new: the entry stands, and only the listing's own details are refreshed. The
    # repository is asked again once a week, for its star count and license.
    if same_repo and (entry.get("tag") == tag or (entry.get("next") or {}).get("tag") == tag):
        if (entry.get("next") or {}).get("tag") != tag:
            entry.pop("next", None)
        refresh = datetime.date.today().weekday() == 0
        describe(entry, recomp_id, source, (client.repository(repo) or {}) if refresh else {})
        promote(entry, cleared)
        return entry

    block = read_release(client, recomp_id, source, release, problems)
    if block is None:
        return entry or None

    # A new release waits under "next" while the one on offer has been checked; otherwise it is
    # offered straight away.
    if same_repo and release_ready(entry.get("files", {}), cleared):
        entry["next"] = block
    else:
        for field in RELEASE_FIELDS:
            entry.pop(field, None)
        entry.pop("next", None)
        entry.update(block)

    describe(entry, recomp_id, source, client.repository(repo) or {})
    promote(entry, cleared)
    return entry


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--previous", default=PUBLISHED_INDEX, help="the last index, as a URL or a path")
    parser.add_argument("--out", default=str(BUILD / "index.json"))
    parser.add_argument("--only", nargs="*", help="build only these ids (for testing)")
    parser.add_argument("--max-checks", type=int, help="ask GitHub or GitLab about at most this many recomps")
    args = parser.parse_args()

    errors = []
    families, recipes = collect_recipes(errors)
    sources = read_sources()
    for recomp_id, source in sources.items():
        if source.get("status") == "listed":
            if not source.get("repo") or "/" not in source["repo"]:
                errors.append(f"sources/{recomp_id}.json: repo must be owner/name")
            if source.get("origin") not in ORIGINS:
                errors.append(f"sources/{recomp_id}.json: origin '{source.get('origin')}' is not one RomBox knows")
    if errors:
        for error in errors:
            print(f"error: {error}", file=sys.stderr)
        return 1

    previous = load_previous(args.previous)
    previous_apps = {app.get("id"): app for app in previous.get("apps", [])}
    problems = []
    apps = []
    listed = [(recomp_id, source) for recomp_id, source in sources.items() if source.get("status") == "listed"]
    if args.only:
        listed = [(recomp_id, source) for recomp_id, source in listed if recomp_id in args.only]

    # The recomps RomBox offers first, so a new release of one of our forks shows up on the next
    # run. Then new recomps, then the ones asked about longest ago.
    offered = offered_ids()
    def same_repo(recomp_id, source):
        app = previous_apps.get(recomp_id)
        return app is not None and app.get("repo") == source["repo"] and app.get("host") == source.get("host")
    by_age = sorted(listed, key=lambda item: (item[0] not in offered, same_repo(*item), (previous_apps.get(item[0]) or {}).get("checked", "")))
    to_check = {recomp_id for recomp_id, _ in (by_age if args.max_checks is None else by_age[:args.max_checks])}
    today = datetime.date.today().isoformat()

    for recomp_id, source in listed:
        if recomp_id not in to_check:
            # Not asked about this run: the last entry stands, with the listing's own details. A new
            # recomp past the limit waits for the next run.
            if not same_repo(recomp_id, source):
                continue
            entry = json.loads(json.dumps(previous_apps[recomp_id]))
            describe(entry, recomp_id, source, {})
            promote(entry, cleared_hashes(source))
            apps.append(entry)
            continue
        print(f"{recomp_id}: {source['repo']}")
        try:
            entry = build_entry(recomp_id, source, previous_apps.get(recomp_id), problems)
            if entry:
                entry["checked"] = today
        except Exception as error:  # one broken repo never stops the list
            problems.append(f"{recomp_id}: {error}")
            entry = None
        if entry is None:
            # A recomp that can't be read today keeps yesterday's entry.
            entry = previous_apps.get(recomp_id)
        if entry:
            apps.append(entry)

    replaced_path = WEB / "replaced.json"
    replaced = json.loads(replaced_path.read_text(encoding="utf-8")) if replaced_path.exists() else {}

    index = {
        "catalogVersion": 1,
        "source": "rombox",
        "updated": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
        "apps": apps,
        "replaced": replaced,
        "format": 1,
        "families": families,
        "recomps": recipes,
    }
    write_index(index, previous, Path(args.out))
    write_report(index, problems, Path(args.out).parent / "build-report.md")
    print(f"wrote {args.out}: {len(apps)} recomp(s), {len(problems)} problem(s)")
    return 0


def write_index(index, previous, out):
    """Writes the index. An unchanged list keeps its date, so publishing it changes nothing."""
    if previous.get("updated") and all(previous.get(key) == index[key] for key in ("apps", "replaced", "families", "recomps")):
        index["updated"] = previous["updated"]
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(index, ensure_ascii=False, separators=(",", ":")) + "\n", encoding="utf-8", newline="\n")


def write_report(index, problems, path):
    scans = {}
    waiting = 0
    for app in index["apps"]:
        for file in app.get("files", {}).values():
            scans[file["scan"]] = scans.get(file["scan"], 0) + 1
        waiting += 1 if app.get("next") else 0
    lines = [f"# Recomp list, {index['updated']}", "",
             f"{len(index['apps'])} recomp(s) listed; {waiting} with a new release waiting for its virus check. "
             f"Files on offer by result: {json.dumps(scans)}.", ""]
    lines += ["## Needs a person", ""] + [f"- {problem}" for problem in problems] if problems else ["Nothing needs a person."]
    path.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    sys.exit(main())
