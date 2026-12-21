"""Checks the recomp list's files on VirusTotal. Runs every hour, when GitHub starts it.

    python tools/recomps/scan.py [--index PATH] [--from URL] [--minutes N] [--max N] [--keep N]

The free tier allows 500 lookups a day at 4 a minute. GitHub starts the hourly run only a few
times a day, so each run looks up as many checksums as fit in --minutes (default 25), up to what
VirusTotal says is left of the day, less --keep (default 10) for the list's rebuilds. --max sets a
fixed number instead. The recomps RomBox offers (offered.json) go ahead of everything. Order:
  1. files never looked up ("pending"): first those RecompLauncher's list says passed its own
     check, as they are the likeliest to become playable; Windows files ahead of the rest; most-
     starred recomps first. RecompLauncher's results only set the order: every file is looked up.
  2. files VirusTotal hadn't seen ("unknown"), each retried every third day, on the day its
     checksum picks, so they don't use up the day's lookups
Nothing is uploaded to VirusTotal.

After the lookups, a new release whose files are all clean (or flagged and cleared by a person in
its listing) replaces the one on offer. The list is rewritten only when something changed.

Needs VT_API_KEY.
"""

import argparse
import datetime
import json
import os
import sys
import urllib.error
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from recomps_lib import (BUILD, FINAL_SCANS, RECOMPLAUNCHER_LIST, SYSTEMS, USER_AGENT, VirusTotal,  # noqa: E402
                         cleared_hashes, fetch, promote, read_sources)
from build_index import write_index  # noqa: E402
from offer import offered_ids  # noqa: E402


def passed_elsewhere():
    """Checksums of files RecompLauncher's list says passed its virus check. Empty when the list
    can't be read."""
    try:
        listed = fetch(RECOMPLAUNCHER_LIST, {"User-Agent": USER_AGENT}) or {}
    except (OSError, ValueError) as error:
        print(f"  RecompLauncher's list couldn't be read ({error}); files go in the usual order", file=sys.stderr)
        return set()
    return {file["sha256"].lower() for app in listed.get("apps", []) if isinstance(app, dict)
            for file in (app.get("files") or {}).values()
            if isinstance(file, dict) and file.get("scan") == "green" and isinstance(file.get("sha256"), str)}


def files_to_check(index, day, first=(), likely_clean=frozenset()):
    """(stars, file) pairs that want a lookup today, in the order to look them up. Recomps named in
    first go ahead of the rest, then files whose checksum is in likely_clean. day is a day number
    (date.toordinal())."""
    never, retry = [], []
    for app in index.get("apps", []):
        stars = (app.get("stars") or 0) + (10**9 if app.get("id") in first else 0)
        releases = [app] + ([app["next"]] if app.get("next") else [])
        for release in releases:
            for system, file in release.get("files", {}).items():
                if system not in SYSTEMS or file.get("scan") in FINAL_SCANS:
                    continue
                if file.get("scan") == "unknown":
                    if int(file["sha256"][:8], 16) % 3 == day % 3:
                        retry.append((stars, file))
                else:
                    likely = 2 * 10**8 if file["sha256"].lower() in likely_clean else 0
                    never.append((stars + likely + (10**8 if system == "windows" else 0), file))
    never.sort(key=lambda pair: -pair[0])
    retry.sort(key=lambda pair: -pair[0])
    return never + retry


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--index", default=str(BUILD / "index.json"), help="the list to update in place")
    parser.add_argument("--from", dest="source_url", help="download the list from here first (the published copy)")
    parser.add_argument("--minutes", type=float, default=25, help="how long the lookups may take")
    parser.add_argument("--max", type=int, help="look up this many at most, whatever is left of the day")
    parser.add_argument("--keep", type=int, default=10, help="lookups left for the day's other runs")
    parser.add_argument("--first", nargs="*", default=[], help="recomp ids whose files are looked up first")
    args = parser.parse_args()

    key = os.environ.get("VT_API_KEY")
    if not key:
        print("VT_API_KEY isn't set; nothing was checked.")
        return 0

    index_path = Path(args.index)
    if args.source_url:
        try:
            request = urllib.request.Request(args.source_url, headers={"User-Agent": "RomBox-recomp-list"})
            with urllib.request.urlopen(request, timeout=60) as response:
                index_path.parent.mkdir(parents=True, exist_ok=True)
                index_path.write_bytes(response.read())
        except urllib.error.URLError as error:
            print(f"The list couldn't be downloaded ({error}); nothing was checked.")
            return 0
    if not index_path.exists():
        print("There's no list yet; nothing was checked.")
        return 0

    index = json.loads(index_path.read_text(encoding="utf-8"))
    before = json.loads(json.dumps(index))
    virustotal = VirusTotal(key)
    today = datetime.datetime.now(datetime.timezone.utc).date()
    checked = 0
    results = {}

    if args.max is not None:
        budget = args.max
    else:
        left = virustotal.lookups_left_today()
        # 15.5 seconds a lookup; without an answer from VirusTotal, a small run that can't overrun.
        budget = min(int(args.minutes * 60 / 15.5) + 1, 20 if left is None else max(0, left - args.keep))
        print(f"VirusTotal has {'an unknown number of' if left is None else left} lookup(s) left today; this run uses up to {budget}.")

    likely_clean = passed_elsewhere() if budget else set()
    for _, file in files_to_check(index, today.toordinal(), set(args.first) | offered_ids(), likely_clean)[:budget]:
        result = virustotal.scan(file["sha256"])
        if virustotal.out_of_lookups:
            print("VirusTotal refused more lookups; the rest wait for the next run.")
            break
        if result is None:
            continue
        checked += 1
        file["scan"] = "unknown" if result == "pending" else result
        results[file["scan"]] = results.get(file["scan"], 0) + 1
        if result in ("yellow", "red"):
            file["flagged_by"] = virustotal.flagged_by
            print(f"needs a person: {file['name']} is {result} on VirusTotal ({', '.join(virustotal.flagged_by)})")
        else:
            file.pop("flagged_by", None)

    sources = read_sources()
    promoted = [app["id"] for app in index.get("apps", []) if promote(app, cleared_hashes(sources.get(app["id"])))]

    if index == before:
        print(f"Checked {checked} file(s); nothing changed.")
        return 0

    index["updated"] = datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds")
    write_index(index, before, index_path)
    print(f"Checked {checked} file(s): {json.dumps(results)}. New releases offered: {', '.join(promoted) or 'none'}.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
