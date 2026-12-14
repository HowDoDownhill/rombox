"""Checks the recomp list's files on VirusTotal, a few at a time. Runs every hour.

    python tools/recomps/scan.py [--index PATH] [--from URL] [--max N]

Each run looks up at most --max checksums (default 20: about 480 a day, inside the free tier's 500)
at 4 a minute. Order:
  1. files never looked up ("pending"), most-starred recomps first
  2. files VirusTotal hadn't seen ("unknown"), each retried once a day, at the hour its checksum
     picks, so they don't use up the day's lookups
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

from recomps_lib import BUILD, FINAL_SCANS, SYSTEMS, VirusTotal, cleared_hashes, promote, read_sources  # noqa: E402
from build_index import write_index  # noqa: E402


def files_to_check(index, hour, first=()):
    """(stars, file) pairs that want a lookup this hour, in the order to look them up. Recomps named
    in first go ahead of the rest."""
    never, retry = [], []
    for app in index.get("apps", []):
        stars = (app.get("stars") or 0) + (10**9 if app.get("id") in first else 0)
        releases = [app] + ([app["next"]] if app.get("next") else [])
        for release in releases:
            for system, file in release.get("files", {}).items():
                if system not in SYSTEMS or file.get("scan") in FINAL_SCANS:
                    continue
                if file.get("scan") == "unknown":
                    if int(file["sha256"][:8], 16) % 24 == hour:
                        retry.append((stars, file))
                else:
                    never.append((stars, file))
    never.sort(key=lambda pair: -pair[0])
    retry.sort(key=lambda pair: -pair[0])
    return never + retry


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--index", default=str(BUILD / "index.json"), help="the list to update in place")
    parser.add_argument("--from", dest="source_url", help="download the list from here first (the published copy)")
    parser.add_argument("--max", type=int, default=20)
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
    hour = datetime.datetime.now(datetime.timezone.utc).hour
    checked = 0
    results = {}

    for _, file in files_to_check(index, hour, set(args.first))[:args.max]:
        result = virustotal.scan(file["sha256"])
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
