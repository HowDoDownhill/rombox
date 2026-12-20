#!/usr/bin/env bash
# Copies the built recomp list, recipes and request page into gh-pages and pushes them when they
# changed. Run from the repository root inside GitHub Actions, after build_index.py or scan.py.
set -euo pipefail

git config --global user.name "github-actions[bot]"
git config --global user.email "41898282+github-actions[bot]@users.noreply.github.com"
git fetch origin gh-pages
pages="$(mktemp -d)"
git worktree add "$pages" origin/gh-pages
cd "$pages"
git checkout -B gh-pages
mkdir -p recomps/request
# index-full.json holds every recomp with its files and virus check results. index.json is the
# list RomBox downloads: only finished forks keep their download files there.
cp "$GITHUB_WORKSPACE/build/recomps/index.json" recomps/index-full.json
python3 "$GITHUB_WORKSPACE/tools/recomps/offer.py" \
  --full recomps/index-full.json \
  --offered "$GITHUB_WORKSPACE/web/recomps/offered.json" \
  --out recomps/index.json
if [ -f "$GITHUB_WORKSPACE/build/recomps/recipes.json" ]; then
  cp "$GITHUB_WORKSPACE/build/recomps/recipes.json" recomps/recipes.json
fi
cp "$GITHUB_WORKSPACE/web/recomps/request/index.html" recomps/request/index.html
git add recomps
if git diff --cached --quiet; then
  echo "The list hasn't changed."
else
  git commit -m "${1:-Update the recomp list}"
  git push origin gh-pages
fi
