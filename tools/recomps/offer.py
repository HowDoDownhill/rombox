#!/usr/bin/env python3
"""Writes the recomp list RomBox downloads from the full list.

RomBox offers a recomp once its fork is finished: it installs and starts with a controller alone
and carries its own dependencies. web/recomps/offered.json names those recomps. Every other recomp
stays in the list without its download files, so RomBox shows no Get a Recomp entry for it, while
a copy someone already installed keeps its entry and its setup recipe.

The full list, with every file and virus check result, is published beside it as index-full.json.
The build and scan jobs read and write that one.
"""
import argparse
import json
import sys

# The keys that make a recomp installable. Without them RomBox has nothing to download.
DOWNLOAD_KEYS = ("files", "next")


def offered_view(full, offered_ids):
    view = dict(full)
    apps = []
    for app in full.get("apps", []):
        if app.get("id") in offered_ids:
            apps.append(app)
        else:
            apps.append({key: value for key, value in app.items() if key not in DOWNLOAD_KEYS})
    view["apps"] = apps
    return view


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--full", required=True, help="the full list, as build_index.py writes it")
    parser.add_argument("--offered", required=True, help="web/recomps/offered.json")
    parser.add_argument("--out", required=True, help="where to write the list RomBox downloads")
    arguments = parser.parse_args()

    with open(arguments.full, encoding="utf-8") as handle:
        full = json.load(handle)
    with open(arguments.offered, encoding="utf-8") as handle:
        offered_ids = set(json.load(handle).get("offered", []))

    known_ids = {app.get("id") for app in full.get("apps", [])}
    unknown = sorted(offered_ids - known_ids)
    if unknown:
        print(f"offered.json names recomps the list doesn't have: {', '.join(unknown)}", file=sys.stderr)

    view = offered_view(full, offered_ids)
    with open(arguments.out, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(view, handle, ensure_ascii=False, separators=(",", ":"))
        handle.write("\n")

    with_files = sum(1 for app in view["apps"] if "files" in app)
    print(f"{len(view['apps'])} recomps listed, {with_files} offered for install.")


if __name__ == "__main__":
    main()
