#!/usr/bin/env python3
"""Writes the recomps a RomM server offers its own users, for the folder RomBox reads as /rombox-recomps/.

    python -I tools/recomps/server_list.py --source DIR --out DIR

--source holds one folder per recomp, named by its id:
    entry.json    the list entry: name, game, origin, repo, tag, needs, blurb, systems, needs_rombox,
                  and "scan": {"sha256": ..., "result": "green"} from the virus check of that file
                  "experimental": "known problems, in a sentence" marks one that didn't pass the tests;
                  RomBox shows it only with Show Experimental Recomps on (needs_rombox 1.6.18)
                  "untested": true marks one nobody has played on its system yet (shown from RomBox 1.6.26)
    recipe.json   its setup, as in web/recomps/recipes
    one .zip      the file RomBox installs, on Windows or on Linux as "systems" in entry.json says

--out gets recomps.json and files/<id>/<zip>. Copy it to the server. Only signed-in users may read
it there; docs/SERVER-RECOMPS.md has the web server's part.
"""
import argparse
import hashlib
import json
import shutil
import sys
from pathlib import Path

NEEDED = ("name", "game", "origin", "repo", "tag", "systems", "scan")


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def read_recomp(folder, out):
    entry = json.loads((folder / "entry.json").read_text(encoding="utf-8"))
    recipe = json.loads((folder / "recipe.json").read_text(encoding="utf-8"))
    missing = [key for key in NEEDED if not entry.get(key)]
    if missing:
        raise SystemExit("{}: entry.json lacks {}".format(folder.name, ", ".join(missing)))
    zips = sorted(folder.glob("*.zip"))
    if len(zips) != 1:
        raise SystemExit("{}: expected one zip, found {}".format(folder.name, len(zips)))
    checksum = sha256_of(zips[0])
    scan = entry.pop("scan")
    if scan.get("sha256") != checksum or scan.get("result") != "green":
        raise SystemExit("{}: {} has no clean virus check for {}".format(folder.name, zips[0].name, checksum))
    target = out / "files" / folder.name / zips[0].name
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(zips[0], target)
    files_key = "newer_files" if entry.get("needs_rombox") else "files"
    if entry["systems"] not in (["windows"], ["linux"]):
        raise SystemExit("{}: systems has to be windows or linux, whichever its zip is for".format(folder.name))
    entry.update({"id": folder.name, "version": entry.get("version", entry["tag"].lstrip("v")), files_key: {entry["systems"][0]: {
        "name": zips[0].name, "sha256": checksum, "scan": "green", "size": target.stat().st_size,
        "url": "files/{}/{}".format(folder.name, zips[0].name)}}})
    recipe.pop("notes", None)
    return entry, recipe


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--source", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path, help="a new or empty folder")
    args = parser.parse_args()
    if args.out.exists() and any(args.out.iterdir()):
        raise SystemExit("{} isn't empty".format(args.out))
    args.out.mkdir(parents=True, exist_ok=True)
    apps, recipes = [], {}
    for folder in sorted(path for path in args.source.iterdir() if (path / "entry.json").is_file()):
        entry, recipe = read_recomp(folder, args.out)
        apps.append(entry)
        recipes[folder.name] = recipe
    text = json.dumps({"format": 1, "apps": apps, "recomps": recipes}, indent=1, ensure_ascii=False)
    (args.out / "recomps.json").write_text(text + "\n", encoding="utf-8", newline="\n")
    print("{} recomps: {}".format(len(apps), ", ".join(app["id"] for app in apps)))


if __name__ == "__main__":
    sys.exit(main())
