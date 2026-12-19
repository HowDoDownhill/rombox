"""Writes a person's decisions from the review page into the listings.

    python tools/recomps/apply_review.py recomp-decisions.json [--dry-run]

Each decision is {"status": "listed" or "rejected", "game", "origin", "reason"}, keyed by the
listing's id. A listed one needs a game and a console. A rejected one keeps its reason, or says a
person turned it down. Decisions for listings a person already decided, or that are gone, are
reported and left alone. So are decisions for the repositories RomBox leaves out on purpose (LEFT_OUT in
recomps_lib.py).
"""

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from recomps_lib import LEFT_OUT, ORIGINS, read_sources, write_source  # noqa: E402


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("decisions")
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()

    decisions = json.loads(Path(args.decisions).read_text(encoding="utf-8"))
    sources = read_sources()
    counts = {"listed": 0, "rejected": 0, "skipped": 0}

    for recomp_id, decision in sorted(decisions.items()):
        source = sources.get(recomp_id)
        status = decision.get("status")
        undecided = source is not None and (source.get("status") == "new" or source.get("listed_by") == "rules")
        if recomp_id in LEFT_OUT:
            print(f"skipped {recomp_id}: RomBox leaves it out")
            counts["skipped"] += 1
            continue
        if not undecided or status not in ("listed", "rejected"):
            print(f"skipped {recomp_id}: {'not found' if source is None else 'already decided by a person' if not undecided else 'no decision'}")
            counts["skipped"] += 1
            continue
        game = (decision.get("game") or "").strip()
        origin = decision.get("origin") or ""
        if status == "listed" and (not game or origin not in ORIGINS):
            print(f"skipped {recomp_id}: listing it needs a game and a console")
            counts["skipped"] += 1
            continue

        if game:
            source["game"] = game
        if origin in ORIGINS:
            source["origin"] = origin
        source["status"] = status
        source.pop("waiting", None)
        source.pop("listed_by", None)
        if status == "rejected":
            source["reason"] = decision.get("reason") or "A person turned it down on review."
        else:
            source.pop("reason", None)
        counts[status] += 1
        if not args.dry_run:
            write_source(recomp_id, source)

    print(f"{counts['listed']} listed, {counts['rejected']} rejected, {counts['skipped']} skipped"
          + (" (dry run: nothing written)" if args.dry_run else ""))
    return 0


if __name__ == "__main__":
    sys.exit(main())
