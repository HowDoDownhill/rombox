#!/usr/bin/env python3
"""Writes the recomp list RomBox downloads from the full list.

RomBox offers a recomp once its fork is finished: it installs and starts with a controller alone
and carries its own dependencies. web/recomps/offered.json names those recomps. Every other recomp
stays in the list without its download files, so RomBox shows no Get a Recomp entry for it, while
a copy someone already installed keeps its entry and its setup recipe.

An entry in offered.json is a recomp's id, or {"id": ..., "needs_rombox": "1.6.5"} for one an older
RomBox can't set up. That one's files are written as "newer_files" beside "needs_rombox". Versions
before 1.6.5 read only "files", so they go on listing the recomp without offering it.

The full list, with every file and virus check result, is published beside it as index-full.json.
The build and scan jobs read and write that one.
"""
import argparse
import json
import sys
from pathlib import Path

# The keys that make a recomp installable. Without them RomBox has nothing to download.
DOWNLOAD_KEYS = ("files", "next")


def read_offered(entries):
    """The offered recomps' ids, each with the RomBox version it needs, or None."""
    offered = {}
    for entry in entries:
        if isinstance(entry, dict):
            offered[entry["id"]] = entry.get("needs_rombox")
        else:
            offered[entry] = None
    return offered


def offered_ids(path=Path(__file__).resolve().parents[2] / "web" / "recomps" / "offered.json"):
    """The ids of the recomps RomBox offers. The list asks about these first."""
    with open(path, encoding="utf-8") as handle:
        return set(read_offered(json.load(handle).get("offered", [])))


def offered_view(full, offered):
    view = dict(full)
    apps = []
    for app in full.get("apps", []):
        needed = offered.get(app.get("id"))
        if app.get("id") in offered and needed is None:
            apps.append(app)
        elif app.get("id") in offered:
            held = {key: value for key, value in app.items() if key not in DOWNLOAD_KEYS}
            held["needs_rombox"] = needed
            held["newer_files"] = app.get("files", {})
            apps.append(held)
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
        offered = read_offered(json.load(handle).get("offered", []))

    known_ids = {app.get("id") for app in full.get("apps", [])}
    unknown = sorted(set(offered) - known_ids)
    if unknown:
        print(f"offered.json names recomps the list doesn't have: {', '.join(unknown)}", file=sys.stderr)

    view = offered_view(full, offered)
    with open(arguments.out, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(view, handle, ensure_ascii=False, separators=(",", ":"))
        handle.write("\n")

    with_files = sum(1 for app in view["apps"] if app.get("files") or app.get("newer_files"))
    print(f"{len(view['apps'])} recomps listed, {with_files} offered for install.")


if __name__ == "__main__":
    main()
