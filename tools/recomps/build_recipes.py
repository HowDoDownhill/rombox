"""Builds recipes.json from the recipe sources in web/recomps/ and checks them.

    python tools/recomps/build_recipes.py [--out PATH] [--catalog pc-catalog.json]

Sources: web/recomps/families/<family>.json and web/recomps/recipes/<recomp id>.json. The output
goes to gh-pages as recomps/recipes.json, where RomBox downloads it. "notes" are for reviewers and
are left out of the output.

A recipe's "rating" says how the recomp starts with RomBox's setup applied, counting the first start:
  gold    Play goes straight into the game. Any one-time setup is RomBox's and needs no input.
  silver  It goes through the recomp's own launcher or menu, and all of it works with a controller.
  bronze  It needs a mouse or keyboard at some point.
"rating_note" says what the player meets, such as "Press Start Game once in its menu".

Every recomp starts fullscreen, every time. Each recipe not hidden says how, itself or through its
family, in "fullscreen": an object with "config" (settings files written on each start, using
"always"), "args" and "env", or a text saying why it needs nothing ("Starts fullscreen on its own.").

The checks hold recipes to what RomBox allows: files written and programs run stay inside the
recomp's own folder, and nothing names a URL.
"""

import argparse
import json
import re
import sys
from pathlib import Path

FORMAT = 1
ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "web" / "recomps"

SETUP_KEYS = {"start", "prepare", "files", "place", "config", "saves", "folders", "inputs", "exit_codes", "games", "game", "fullscreen", "windows_only"}
FULLSCREEN_KEYS = {"config", "args", "env"}
RECIPE_KEYS = SETUP_KEYS | {"family", "vars", "hide", "accepted_dumps", "notes", "rating", "rating_note"}
FAMILY_KEYS = SETUP_KEYS | {"vars", "notes"}
OWN_FOLDER = re.compile(r"^\{(install|data)\}(/|$)")


def load(path, errors):
    try:
        with open(path, encoding="utf-8") as file:
            value = json.load(file)
    except (OSError, json.JSONDecodeError) as error:
        errors.append(f"{path.relative_to(ROOT)}: {error}")
        return None
    if not isinstance(value, dict):
        errors.append(f"{path.relative_to(ROOT)}: must be a JSON object")
        return None
    return value


def strings(value):
    if isinstance(value, str):
        yield value
    elif isinstance(value, dict):
        for item in value.values():
            yield from strings(item)
    elif isinstance(value, list):
        for item in value:
            yield from strings(item)


def check_prepare_texts(name, prepare, errors):
    """The parts of a setup step the player reads, in prepare and in a game's own prepare."""
    for key in ("exit_codes", "stages", "steps"):
        table = prepare.get(key, {})
        if not isinstance(table, dict) or not all(isinstance(text, str) and text.strip() for text in table.values()):
            errors.append(f"{name}: prepare.{key} must map each code, stage or step name to a text")
    if not all(re.fullmatch(r"-?\d+", code) for code in prepare.get("exit_codes", {})):
        errors.append(f"{name}: prepare.exit_codes keys must be exit codes")
    if "confirm" in prepare and not (isinstance(prepare["confirm"], str) and prepare["confirm"].strip()):
        errors.append(f"{name}: prepare.confirm must be the text the player agrees to")
    for key in ("confirm_title", "confirm_button"):
        if key in prepare and not (isinstance(prepare[key], str) and prepare[key].strip()):
            errors.append(f"{name}: prepare.{key} must be a text")


def check_setup(name, setup, allowed, errors):
    for key in setup:
        if key not in allowed:
            errors.append(f"{name}: unknown key '{key}'")

    for text in strings({key: value for key, value in setup.items() if key != "notes"}):
        if re.search(r"https?://", text):
            errors.append(f"{name}: names a URL ({text})")

    for item in setup.get("files", []):
        if not OWN_FOLDER.match(item.get("path", "")):
            errors.append(f"{name}: files[].path must start with {{install}} or {{data}}")

    for item in setup.get("place", []):
        if not OWN_FOLDER.match(item.get("to", "")):
            errors.append(f"{name}: place[].to must start with {{install}} or {{data}}")
        if item.get("convert") not in (None, "z64"):
            errors.append(f"{name}: place[].convert must be z64")

    for block in ("start", "prepare"):
        for argument in setup.get(block, {}).get("args", []):
            if isinstance(argument, dict):
                conditions = [key for key in ("if_missing", "if_exists") if key in argument]
                if len(conditions) != 1 or set(argument) - {"args", "if_missing", "if_exists"} or not isinstance(argument.get("args"), list):
                    errors.append(f"{name}: {block}.args objects must be {{\"args\": [...], \"if_missing\" or \"if_exists\": path}}")
                elif not OWN_FOLDER.match(argument[conditions[0]]):
                    errors.append(f"{name}: {block}.args {conditions[0]} must start with {{install}} or {{data}}")
        follow = setup.get(block, {}).get("follow")
        if follow is not None and (block != "start" or not isinstance(follow, str) or re.search(r"[/\\{]", follow)):
            errors.append(f"{name}: follow belongs in start and is a program's file name, such as wwhd.exe")
        programs = setup.get(block, {}).get("program", [])
        for program in [programs] if isinstance(programs, str) else programs:
            relative = re.sub(r"^\{install\}/", "", program)
            if ".." in relative.split("/") or relative.startswith("/") or re.match(r"^[A-Za-z]:", relative) or "{" in relative:
                errors.append(f"{name}: {block}.program must be a path inside the release ({program})")
        manifest = setup.get(block, {}).get("manifest")
        if manifest is not None and (block != "start" or not isinstance(manifest, str) or not OWN_FOLDER.match(manifest)):
            errors.append(f"{name}: manifest belongs in start and must start with {{install}} or {{data}}")
        cwd = setup.get(block, {}).get("cwd")
        if cwd is not None and not OWN_FOLDER.match(cwd):
            errors.append(f"{name}: {block}.cwd must start with {{install}} or {{data}}")

    prepare = setup.get("prepare", {})
    for done in prepare.get("done", []):
        if not OWN_FOLDER.match(done):
            errors.append(f"{name}: prepare.done[] must start with {{install}} or {{data}}")
    check_prepare_texts(name, prepare, errors)
    parts = prepare.get("parts")
    if parts is not None:
        listed = parts.get("list") if isinstance(parts, dict) else None
        if not isinstance(listed, list) or len(listed) < 2 or not all(isinstance(part, dict) and part.get("id") and part.get("name") for part in listed):
            errors.append(f"{name}: prepare.parts.list must hold two or more parts, each with an id and a name")
        elif not any("{parts}" in str(argument) for argument in parts.get("args", [])):
            errors.append(f"{name}: prepare.parts.args must pass {{parts}} to the setup step")
    for game in setup.get("games", []):
        game_prepare = game.get("prepare", {})
        # A game changes the texts of the shared step. What runs stays the same for every game.
        if set(game_prepare) - {"confirm", "confirm_title", "confirm_button", "label", "exit_codes"}:
            errors.append(f"{name}: games[].prepare may hold confirm, confirm_title, confirm_button, label and exit_codes")
        check_prepare_texts(f"{name}: {game.get('name')}", game_prepare, errors)
        if "mode" in game and not (isinstance(game["mode"], str) and setup.get("start", {}).get("manifest")):
            errors.append(f"{name}: games[].mode is an entry of the result file, so it needs start.manifest")
    if not isinstance(prepare.get("start_after", True), bool):
        errors.append(f"{name}: prepare.start_after must be true or false")
    if not isinstance(prepare.get("requires", []), list) or not all(isinstance(text, str) for text in prepare.get("requires", [])):
        errors.append(f"{name}: prepare.requires must be a list of texts")
    # The tools folder is shared by every kit, so a recipe only ever passes it to its build.
    for key, value in setup.items():
        if key != "notes" and any("{tools}" in text for text in strings(value)) and not (key == "prepare" and all("{tools}" not in text for text in strings({k: v for k, v in value.items() if k != "args"}))):
            errors.append(f"{name}: {{tools}} may only be an argument of prepare")

    fullscreen = setup.get("fullscreen")
    if isinstance(fullscreen, dict):
        for key in fullscreen:
            if key not in FULLSCREEN_KEYS:
                errors.append(f"{name}: fullscreen has an unknown key '{key}'")
        for config in fullscreen.get("config", []):
            if "always" not in config:
                errors.append(f"{name}: fullscreen.config[] must set its values with always, so a change in the recomp's menu is undone at the next start")
    elif fullscreen is not None and not (isinstance(fullscreen, str) and fullscreen.strip()):
        errors.append(f"{name}: fullscreen must be an object or a text saying why it needs nothing")

    if setup.get("rating") not in (None, "gold", "silver", "bronze"):
        errors.append(f"{name}: rating must be gold, silver or bronze")

    for dump in setup.get("accepted_dumps", []):
        if not re.fullmatch(r"[0-9a-fA-F]{8}", str(dump.get("crc32", ""))):
            errors.append(f"{name}: accepted_dumps[].crc32 must be 8 hex digits")


def without_notes(value):
    return {key: item for key, item in value.items() if key != "notes"}



def collect_recipes(errors):
    """Reads and checks every family and recipe source. Returns (families, recipes)."""
    families = {}
    recipes = {}

    for path in sorted((SOURCE / "families").glob("*.json")):
        family = load(path, errors)
        if family is not None:
            check_setup(f"families/{path.name}", family, FAMILY_KEYS, errors)
            families[path.stem] = without_notes(family)

    for path in sorted((SOURCE / "recipes").glob("*.json")):
        recipe = load(path, errors)
        if recipe is None:
            continue
        check_setup(f"recipes/{path.name}", recipe, RECIPE_KEYS, errors)
        if "family" in recipe and recipe["family"] not in families:
            errors.append(f"recipes/{path.name}: family '{recipe['family']}' has no file in families/")
        # A recipe that only lists the copies of the game a recomp accepts leaves its setup alone.
        elif (not recipe.get("hide") and set(recipe) - {"accepted_dumps", "notes"}
              and "fullscreen" not in recipe and "fullscreen" not in families.get(recipe.get("family"), {})):
            errors.append(f"recipes/{path.name}: says nothing about starting fullscreen (see fullscreen above)")
        recipes[path.stem] = without_notes(recipe)

    return families, recipes


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", default=str(ROOT / "build" / "recipes.json"))
    parser.add_argument("--catalog", help="pc-catalog.json, to warn about recipes for recomps it doesn't list")
    args = parser.parse_args()

    errors = []
    families, recipes = collect_recipes(errors)

    if args.catalog:
        with open(args.catalog, encoding="utf-8") as file:
            catalog_ids = {app.get("id") for app in json.load(file).get("apps", [])}
        for recomp_id in recipes:
            if recomp_id not in catalog_ids:
                print(f"warning: recipes/{recomp_id}.json: the catalog has no recomp with this id", file=sys.stderr)

    if errors:
        for error in errors:
            print(f"error: {error}", file=sys.stderr)
        return 1

    out = Path(args.out)
    out.parent.mkdir(parents=True, exist_ok=True)
    document = {"format": FORMAT, "families": families, "recomps": recipes}
    out.write_text(json.dumps(document, indent=1, sort_keys=True, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {out} with {len(recipes)} recipe(s) in {len(families)} family file(s)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
