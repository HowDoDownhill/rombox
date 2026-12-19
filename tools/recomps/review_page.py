"""Builds a page for a person to go through the recomps RomBox's own search found.

    python tools/recomps/review_page.py [--library romm.tsv] [--out PATH]

Everything on RecompLauncher's published list is listed by the nightly sync and needs no person, so
the page leaves out every repository on that list and every listing the sync made (listed_by
"recomplauncher"). What remains is RomBox's own finds: listings whose status is "new", plus the
ones review.py listed on its own, so a wrong name or console can be put right. When RecompLauncher's
list can't be read, the page leaves out only the listings the sync made and the output says so.

Each row has the project's link, its description, the best guess at its game and console, and
buttons to list or reject it. The page opens on the rows whose game is known, most stars first.
The other groups are one click away: rows with no game name, PC games, the ones review.py has a
doubt about, and the ones it listed on its own. With --library (a tab-separated export of a RomM
library: platform slug in column 2, game name in column 3), the games in that library get a group
too. Decisions stay in the browser, keyed by listing id, until "Save decisions" downloads them as
recomp-decisions.json, which apply_review.py writes into the listings.

The repositories RomBox leaves out on purpose (LEFT_OUT in recomps_lib.py) never show up.
"""

import argparse
import csv
import json
import re
import sys
import unicodedata
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from recomps_lib import BUILD, LEFT_OUT, ORIGINS, RECOMPLAUNCHER_LIST, USER_AGENT, fetch, read_sources, repo_key  # noqa: E402

# RomM platform slugs for each console id the listings use, as in scripts/backends/RecompLibrary.cs.
SLUGS_BY_ORIGIN = {
    "n64": {"n64"}, "x360": {"xbox360", "x360"}, "xbox": {"xbox"}, "xseries": {"series-x-s", "xboxseries"},
    "ps1": {"psx", "ps", "ps1"}, "ps2": {"ps2"}, "ps3": {"ps3"}, "ps4": {"ps4", "ps4--1"}, "ps5": {"ps5"}, "psp": {"psp"},
    "gc": {"ngc", "gc", "gamecube"}, "wii": {"wii"}, "wiiu": {"wiiu"}, "switch": {"switch"}, "switch2": {"switch-2", "switch2"},
    "nes": {"nes", "famicom"}, "snes": {"snes", "sfam"}, "gb": {"gb"}, "gbc": {"gbc"}, "gba": {"gba"}, "ds": {"nds", "ds"},
    "3ds": {"3ds", "n3ds", "new-nintendo-3ds"}, "vb": {"virtualboy", "vb"}, "dc": {"dc", "dreamcast"}, "saturn": {"saturn"},
    "genesis": {"genesis", "genesis-slash-megadrive", "megadrive"}, "segacd": {"segacd", "sega-cd"},
    "sms": {"sms", "mastersystem"}, "s32x": {"sega32", "sega32x"}, "gg": {"gamegear", "gg"}, "arcade": {"arcade"},
    "cdi": {"philips-cd-i", "cdi"}, "amiga": {"amiga"}, "pc": {"win", "pc"}, "dos": {"dos"},
    "neogeo": {"neogeomvs", "neogeoaes"}, "neogeocd": {"neo-geo-cd"},
}
ORIGIN_BY_SLUG = {slug: origin for origin, slugs in SLUGS_BY_ORIGIN.items() for slug in slugs}


def match_name(name):
    """Lower case, no accents, tags or punctuation, roman numerals as digits, no articles."""
    name = unicodedata.normalize("NFKD", name or "").encode("ascii", "ignore").decode().lower()
    name = re.sub(r"\([^)]*\)|\[[^]]*\]", "", name).replace("&", " and ")
    name = re.sub(r"\biv\b", "4", re.sub(r"\biii\b", "3", re.sub(r"\bii\b", "2", name)))
    name = re.sub(r"[^a-z0-9]+", " ", name)
    return " ".join(word for word in name.split() if word not in ("the", "a", "an"))


def read_library(path):
    """{match name: {console id, ...}} from a RomM export."""
    library = {}
    with open(path, encoding="utf-8") as file:
        for row in csv.reader(file, delimiter="\t"):
            if len(row) < 3 or row[0] == "id":
                continue
            origin = ORIGIN_BY_SLUG.get(row[1])
            name = match_name(row[2])
            if origin and name:
                library.setdefault(name, set()).add(origin)
    return library


def in_library(game, origin, library):
    """The console(s) of a library game with this name: the listing's console when it has one."""
    if not game or not library:
        return []
    consoles = library.get(match_name(game), set())
    if not consoles and ":" in game and len(match_name(game.split(":")[0]).split()) >= 2:
        consoles = library.get(match_name(game.split(":")[0]), set())
    if origin:
        return [origin] if origin in consoles else []
    return sorted(consoles)


def recomplauncher_repositories():
    """The repo_key of every repository on RecompLauncher's published list, or None when the list
    can't be read."""
    try:
        listed = fetch(RECOMPLAUNCHER_LIST, {"User-Agent": USER_AGENT})
    except (OSError, ValueError) as error:
        print(f"RecompLauncher's list couldn't be read ({error})", file=sys.stderr)
        return None
    if not isinstance(listed, dict) or not isinstance(listed.get("apps"), list):
        print("RecompLauncher's list couldn't be read (no apps in it)", file=sys.stderr)
        return None
    return {repo_key(app["repo"], "gitlab.com" if "gitlab" in str(app.get("host", "")) else None)
            for app in listed["apps"] if isinstance(app, dict) and isinstance(app.get("repo"), str)}


def rows(library, theirs):
    """One row per listing a person should look at. theirs holds the repositories on
    RecompLauncher's list, which the sync lists, so they are left out."""
    result = []
    for recomp_id, source in read_sources().items():
        if recomp_id in LEFT_OUT or source.get("listed_by") == "recomplauncher":
            continue
        if repo_key(source["repo"], source.get("host")) in theirs:
            continue
        listed_by_rules = source.get("status") == "listed" and source.get("listed_by") == "rules"
        if source.get("status") != "new" and not listed_by_rules:
            continue
        found = source.get("found", {})
        game, origin = source.get("game"), source.get("origin")
        result.append({
            "id": recomp_id,
            "repo": source["repo"],
            "url": f"https://{source.get('host', 'github.com')}/{source['repo']}",
            "stars": found.get("stars") or 0,
            "description": found.get("description") or "",
            "files": ", ".join((found.get("files") or {}).values()),
            "flags": ", ".join(found.get("flags") or []),
            "game": game or "",
            "origin": origin or "",
            "why": "listed by the rules" if listed_by_rules else source.get("waiting") or "",
            "library": in_library(game, origin, library),
        })
    result.sort(key=lambda row: (-row["stars"], row["repo"].lower()))
    return result


PAGE = """<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><title>Recomp review</title>
<style>
body{font:14px system-ui,sans-serif;margin:0;background:#16181d;color:#e6e6e6}
header{position:sticky;top:0;background:#1f2229;padding:10px 16px;border-bottom:1px solid #333;z-index:1}
h1{font-size:18px;margin:0 0 8px}
.bar{display:flex;flex-wrap:wrap;gap:6px;align-items:center}
button,select,input{font:inherit;background:#2a2e37;color:#e6e6e6;border:1px solid #444;border-radius:4px;padding:4px 8px}
button.on{background:#3b6fd4;border-color:#3b6fd4}
button.list.on{background:#2f8a4a;border-color:#2f8a4a}button.reject.on{background:#a83a3a;border-color:#a83a3a}
main{padding:8px 16px}
.row{border:1px solid #2e323b;border-radius:6px;padding:8px 10px;margin:6px 0;display:grid;grid-template-columns:1fr 360px;gap:10px}
.row.done{opacity:.55}
.repo a{color:#8ab4ff;font-weight:600}.meta{color:#999;font-size:12px}.desc{margin:4px 0}
.lib{color:#7ddc8f;font-size:12px}.why{color:#e0b860;font-size:12px}
.ctl{display:flex;flex-direction:column;gap:4px}.ctl .bar input{flex:1}
#count{color:#999}
</style></head><body>
<header><h1>Recomp review</h1>
<div class="bar" id="tabs"></div>
<div class="bar" style="margin-top:6px">
<input id="q" placeholder="Search" size="30"><span id="count"></span>
<button id="save">Save decisions</button><span class="meta">Most stars first. Saved in this browser as you go. Save decisions downloads them for apply_review.py.</span>
</div></header>
<main id="list"></main>
<script>
const ROWS = __ROWS__;
const ORIGINS = __ORIGINS__;
const KEY = "recomp-review-decisions";
const dec = JSON.parse(localStorage.getItem(KEY) || "{}");
const DOUBTS = {
  "game unknown": "No game name found",
  "console unknown": "Console not known yet",
  "port of a PC game": "Started as a PC game",
  "might be a launcher": "Might be a launcher",
  "not clearly a recomp or port": "Might not be a recomp",
  "not clearly a game": "Might not be a game",
  "might not run on a PC": "Might not run on a PC",
  "listed by the rules": "Listed by the rules",
};
const known = r => r.game && (r.why === "console unknown" || r.why === "port of a PC game");
const TABS = [
  ["known", "Game known", known],
  ["library", "In your library", r => r.library.length > 0],
  ["game", "No game name", r => r.why === "game unknown"],
  ["pc", "PC games", r => r.why === "port of a PC game"],
  ["launcher", "Might be a launcher", r => r.why === "might be a launcher"],
  ["unclear", "Might not be a recomp", r => r.why === "not clearly a recomp or port"],
  ["notgame", "Might not be a game", r => r.why === "not clearly a game"],
  ["elsewhere", "Might not run on a PC", r => r.why === "might not run on a PC"],
  ["auto", "Listed by the rules", r => r.why === "listed by the rules"],
  ["all", "Everything", r => true],
];
let tab = "known", query = "";
const keep = () => localStorage.setItem(KEY, JSON.stringify(dec));
function el(tag, props, ...kids) { const e = Object.assign(document.createElement(tag), props); kids.forEach(k => e.append(k)); return e; }
function drawTabs() {
  const bar = document.getElementById("tabs"); bar.textContent = "";
  for (const [id, label, test] of TABS) {
    const n = ROWS.filter(test).length, left = ROWS.filter(r => test(r) && !dec[r.id]).length;
    bar.append(el("button", {className: tab === id ? "on" : "", textContent: `${label} (${left} of ${n} left)`, onclick: () => { tab = id; draw(); }}));
  }
}
function draw() {
  drawTabs();
  const test = TABS.find(t => t[0] === tab)[2], q = query.toLowerCase();
  const shown = ROWS.filter(r => test(r) && (!q || (r.repo + " " + r.game + " " + r.description).toLowerCase().includes(q)));
  document.getElementById("count").textContent = `${shown.length} shown, ${Object.keys(dec).length} decided`;
  const list = document.getElementById("list"); list.textContent = "";
  for (const r of shown.slice(0, 300)) list.append(row(r));
  if (shown.length > 300) list.append(el("p", {className: "meta", textContent: "Showing the first 300. Decide some or search to see the rest."}));
}
function row(r) {
  const d = dec[r.id] || {};
  const game = el("input", {value: d.game ?? r.game, placeholder: "Game"});
  const origin = el("select", {}, el("option", {value: "", textContent: "Console?"}));
  for (const o of ORIGINS) origin.append(el("option", {value: o, textContent: o, selected: (d.origin ?? r.origin) === o}));
  const reason = el("input", {value: d.reason || "", placeholder: "Reason to reject (optional)"});
  const box = el("div", {className: "row" + (d.status ? " done" : "")});
  const set = status => {
    if (status && dec[r.id]?.status === status) { delete dec[r.id]; }
    else if (status) {
      if (status === "listed" && (!game.value.trim() || !origin.value)) { alert("Fill in the game and console to list it."); return; }
      dec[r.id] = {status, game: game.value.trim(), origin: origin.value, reason: reason.value.trim()};
    }
    keep(); draw();
  };
  const left = el("div", {},
    el("div", {className: "repo"}, el("a", {href: r.url, target: "_blank", textContent: r.repo}), el("span", {className: "meta", textContent: `  ★${r.stars}  ${r.id}`})),
    el("div", {className: "desc", textContent: r.description || "(no description)"}),
    el("div", {className: "meta", textContent: (r.files ? "Files: " + r.files : "") + (r.flags ? "   Flags: " + r.flags : "")}),
    el("div", {className: "why", textContent: DOUBTS[r.why] || r.why}),
    r.library.length ? el("div", {className: "lib", textContent: "In your library: " + r.library.join(", ")}) : "");
  const listBtn = el("button", {className: "list" + (d.status === "listed" ? " on" : ""), textContent: r.why === "listed by the rules" ? "Keep listed" : "List", onclick: () => set("listed")});
  const rejectBtn = el("button", {className: "reject" + (d.status === "rejected" ? " on" : ""), textContent: "Reject", onclick: () => set("rejected")});
  const ctl = el("div", {className: "ctl"}, el("div", {className: "bar"}, game, origin), reason, el("div", {className: "bar"}, listBtn, rejectBtn));
  box.append(left, ctl);
  return box;
}
document.getElementById("q").oninput = e => { query = e.target.value; draw(); };
document.getElementById("save").onclick = () => {
  const blob = new Blob([JSON.stringify(dec, null, 1)], {type: "application/json"});
  el("a", {href: URL.createObjectURL(blob), download: "recomp-decisions.json"}).click();
};
draw();
</script></body></html>
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--library", help="a RomM export, tab-separated: id, platform slug, game name, ...")
    parser.add_argument("--out", default=str(BUILD / "review.html"))
    args = parser.parse_args()
    library = read_library(args.library) if args.library else {}
    theirs = recomplauncher_repositories()
    if theirs is None:
        print("Leaving out only the listings the sync made. Repositories on RecompLauncher's list that "
              "RomBox's own search found first may still show up.")
    data = rows(library, theirs or set())
    page = PAGE.replace("__ROWS__", json.dumps(data, ensure_ascii=False).replace("</", "<\\/"))
    page = page.replace("__ORIGINS__", json.dumps(sorted(ORIGINS)))
    out = Path(args.out)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(page, encoding="utf-8", newline="\n")
    print(f"wrote {out}: {len(data)} recomp(s), {sum(1 for row in data if row['library'])} in the library")
    return 0


if __name__ == "__main__":
    sys.exit(main())
