"""Shared helpers for RomBox's recomp list tools: GitHub and GitLab access, source files, asset choice."""

import datetime
import fnmatch
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WEB = ROOT / "web" / "recomps"
SOURCES = WEB / "sources"
BUILD = ROOT / "build" / "recomps"

USER_AGENT = "RomBox-recomp-list"

# RecompLauncher's published list. Discovery reads its repository names, and the virus check reads
# its results to decide which files to check first. RomBox never offers a file on its say-so:
# whatever RomBox offers is fetched, checked and set up by RomBox's own tools from each project's
# releases.
RECOMPLAUNCHER_LIST = "https://recomplauncher.com/pc-catalog.json"

# The consoles RomBox matches recomps against, by the ids its library code uses.
ORIGINS = {
    "n64", "x360", "xbox", "xone", "ps1", "ps2", "ps3", "ps4", "psp", "vita", "gc", "wii", "wiiu",
    "snes", "nes", "gb", "gbc", "gba", "ds", "3ds", "genesis", "segacd", "saturn", "dc", "arcade",
    "pc", "dos", "sms", "gg", "pce", "neogeo", "neogeocd", "atari2600", "jaguar", "3do", "switch", "switch2", "ps5", "xseries",
    # RecompLauncher's list uses these too; mobile matches Android and iOS games; other matches no console in a library.
    "s32x", "vb", "cdi", "amiga", "mobile", "other",
}

# Listings RomBox leaves out on purpose (see "Left out until they change" in docs/RECOMPS-DESIGN.md).
# They stay rejected whatever the rules or RecompLauncher's list say, and the review page never
# shows them.
LEFT_OUT = {"black-xberecomp", "sms-launcher", "infamousreborn", "super-mario-bros-remastered-public", "nx2navi"}


def token():
    value = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if value:
        return value
    try:
        return subprocess.run(["gh", "auth", "token"], capture_output=True, text=True, check=True).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return None


def fetch(url, headers, raw=False, max_wait=900):
    """One GET with retries: None for 404, waits out rate limits and brief outages.
    A rate limit that asks for a longer wait than max_wait is raised straight away."""
    for attempt in range(5):
        request = urllib.request.Request(url, headers=headers)
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                body = response.read()
                return body if raw else json.loads(body)
        except urllib.error.HTTPError as error:
            if error.code == 404:
                return None
            reset = error.headers.get("x-ratelimit-reset")
            retry_after = error.headers.get("retry-after")
            # A 403 that names no limit is a refusal (a project with its releases switched off,
            # for example), and waiting won't change it.
            rate_limited = error.code == 429 or retry_after or error.headers.get("x-ratelimit-remaining") == "0"
            if error.code in (403, 429) and rate_limited and attempt < 4:
                wait = int(retry_after) if retry_after else max(5, int(reset) - int(time.time()) + 2) if reset else 30
                host = urllib.parse.urlsplit(url).netloc
                if wait > max_wait:
                    print(f"  rate limited by {host} for {wait}s; giving up on this request", file=sys.stderr)
                    raise
                print(f"  rate limited by {host} ({error.code}), waiting {min(wait, 900)}s", file=sys.stderr)
                time.sleep(min(wait, 900))
                continue
            if error.code >= 500 and attempt < 4:
                time.sleep(5 * (attempt + 1))
                continue
            raise
        except urllib.error.URLError:
            if attempt < 4:
                time.sleep(5 * (attempt + 1))
                continue
            raise
    return None


def rate_limited(error):
    """True when an error fetch() raised is a rate limit, which a later run gets past."""
    return isinstance(error, urllib.error.HTTPError) and (
        error.code == 429 or (error.code == 403 and (error.headers.get("retry-after") or error.headers.get("x-ratelimit-remaining") == "0")))


class GitHub:
    """A small GitHub REST client that keeps within the rate limits.

    Code search allows 10 requests a minute and other searches 30; everything else 5,000 an hour
    with a token. Requests wait their turn instead of failing."""

    host = "github.com"

    def __init__(self):
        self.token = token()
        self.last_search = {"code": 0.0, "other": 0.0}

    def _request(self, url, accept="application/vnd.github+json", raw=False):
        headers = {"User-Agent": USER_AGENT, "Accept": accept, "X-GitHub-Api-Version": "2022-11-28"}
        if self.token and url.startswith("https://api.github.com/"):
            headers["Authorization"] = f"Bearer {self.token}"
        return fetch(url, headers, raw)

    def web_url(self, repo):
        return f"https://github.com/{repo}"

    def repository(self, repo):
        return self.get(f"repos/{repo}")

    def file_at(self, repo, ref, path):
        """A file's bytes from the repository at a tag or branch, or None."""
        return self.raw(f"https://raw.githubusercontent.com/{repo}/{urllib.parse.quote(ref, safe='/')}/{urllib.parse.quote(path, safe='/')}")

    def get(self, path, **params):
        query = ("?" + urllib.parse.urlencode(params)) if params else ""
        return self._request(f"https://api.github.com/{path.lstrip('/')}{query}")

    def raw(self, url):
        return self._request(url, accept="application/octet-stream", raw=True)

    def topics(self, repos):
        """{repository: its topics, or None when it is gone} for many repositories, 100 a request
        (GraphQL). A repository whose answer couldn't be read is left out."""
        result = {}
        repos = [repo for repo in repos if re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repo)]
        for start in range(0, len(repos), 100):
            chunk = repos[start:start + 100]
            fields = "\n".join(
                f'r{index}: repository(owner: {json.dumps(repo.split("/")[0])}, name: {json.dumps(repo.split("/")[1])}) '
                "{ repositoryTopics(first: 20) { nodes { topic { name } } } }"
                for index, repo in enumerate(chunk))
            request = urllib.request.Request(
                "https://api.github.com/graphql", data=json.dumps({"query": "query {" + fields + "}"}).encode(),
                headers={"User-Agent": USER_AGENT, "Authorization": f"Bearer {self.token}"})
            with urllib.request.urlopen(request, timeout=60) as response:
                answer = json.load(response)
            data = answer.get("data") or {}
            gone = {error["path"][0] for error in answer.get("errors") or []
                    if error.get("type") == "NOT_FOUND" and error.get("path")}
            for index, repo in enumerate(chunk):
                found = data.get(f"r{index}")
                if found:
                    result[repo] = [node["topic"]["name"] for node in found["repositoryTopics"]["nodes"]]
                elif f"r{index}" in gone:
                    result[repo] = None
        return result

    def search(self, kind, query, limit=1000):
        """Yields search results. kind is code, repositories or issues."""
        gap = 6.5 if kind == "code" else 2.2
        bucket = "code" if kind == "code" else "other"
        page = 1
        seen = 0
        while seen < limit:
            wait = self.last_search[bucket] + gap - time.time()
            if wait > 0:
                time.sleep(wait)
            self.last_search[bucket] = time.time()
            result = self.get(f"search/{kind}", q=query, per_page=100, page=page)
            items = (result or {}).get("items", [])
            for item in items:
                yield item
                seen += 1
                if seen >= limit:
                    return
            if len(items) < 100 or page >= 10:
                return
            page += 1

    def search_by_date(self, query, start="2015-01-01", end=None):
        """Yields every repository a search finds, past the 1,000 results GitHub returns for one
        search: a date range with more than 1,000 results is split in two until each half fits."""
        end = end or datetime.date.today().isoformat()
        wait = self.last_search["other"] + 2.2 - time.time()
        if wait > 0:
            time.sleep(wait)
        self.last_search["other"] = time.time()
        ranged = f"{query} created:{start}..{end}"
        total = (self.get("search/repositories", q=ranged, per_page=1) or {}).get("total_count", 0)
        if total == 0:
            return
        first, last = datetime.date.fromisoformat(start), datetime.date.fromisoformat(end)
        if total > 1000 and last > first:
            middle = first + (last - first) // 2
            yield from self.search_by_date(query, first.isoformat(), middle.isoformat())
            yield from self.search_by_date(query, (middle + datetime.timedelta(days=1)).isoformat(), last.isoformat())
            return
        yield from self.search("repositories", ranged, 1000)

    def latest_release(self, repo, allow_prerelease=False):
        """The newest release with files: the one GitHub marks latest, or with prereleases allowed,
        the newest published one."""
        if not allow_prerelease:
            release = self.get(f"repos/{repo}/releases/latest")
            if release and release.get("assets"):
                return release
        releases = self.get(f"repos/{repo}/releases", per_page=10) or []
        for release in releases:
            if release.get("draft") or not release.get("assets"):
                continue
            if release.get("prerelease") and not allow_prerelease:
                continue
            return release
        return None


class GitLab:
    """GitLab's REST API (v4), answering in the shapes GitHub's client gives for repositories and
    releases, so the tools treat both alike. Public projects need no token; GITLAB_TOKEN raises
    the rate limit.

    GitLab release files are links. Files in the project's package registry come with a sha256
    there; for others a sibling <name>.sha256 link is read, and failing that the build downloads
    and hashes the file as it does for old GitHub uploads."""

    def __init__(self, host="gitlab.com"):
        self.host = host
        self.api = f"https://{host}/api/v4/"
        self.token = os.environ.get("GITLAB_TOKEN") if host == "gitlab.com" else None
        # The longest rate-limit wait to sit through; discovery lowers it.
        self.max_wait = 900

    def _request(self, url, raw=False):
        headers = {"User-Agent": USER_AGENT}
        if self.token and url.startswith(self.api):
            headers["PRIVATE-TOKEN"] = self.token
        return fetch(url, headers, raw, max_wait=self.max_wait)

    def get(self, path, **params):
        query = ("?" + urllib.parse.urlencode(params)) if params else ""
        return self._request(f"{self.api}{path.lstrip('/')}{query}")

    def raw(self, url):
        return self._request(url, raw=True)

    def web_url(self, repo):
        return f"https://{self.host}/{repo}"

    @staticmethod
    def _project(repo):
        return "projects/" + urllib.parse.quote(repo, safe="")

    def repository(self, repo):
        project = self.get(self._project(repo), license="true")
        if not project:
            return None
        license_key = ((project.get("license") or {}).get("key") or "").upper()
        parent = project.get("forked_from_project")
        return {
            "full_name": project["path_with_namespace"],
            "name": project.get("name"),
            "description": project.get("description") or "",
            "license": {"spdx_id": license_key or None},
            "archived": bool(project.get("archived")),
            "stargazers_count": project.get("star_count", 0),
            "topics": project.get("topics") or [],
            "default_branch": project.get("default_branch") or "main",
            "fork": parent is not None,
            "parent": {"full_name": parent["path_with_namespace"]} if parent else {},
        }

    def file_at(self, repo, ref, path):
        return self.raw(f"{self.api}{self._project(repo)}/repository/files/{urllib.parse.quote(path, safe='')}/raw?ref={urllib.parse.quote(ref, safe='')}")

    def search_projects(self, limit=200, **params):
        """Yields public projects, as GitLab's own project records."""
        page = 1
        seen = 0
        while seen < limit:
            projects = self.get("projects", visibility="public", per_page=100, page=page, **params) or []
            for project in projects:
                yield project
                seen += 1
                if seen >= limit:
                    return
            if len(projects) < 100:
                return
            page += 1

    def latest_release(self, repo, allow_prerelease=False):
        """The newest release with files. GitLab has no pre-release flag; releases with a date
        still to come are passed over."""
        releases = self.get(f"{self._project(repo)}/releases", per_page=10, order_by="released_at", sort="desc") or []
        for release in releases:
            links = (release.get("assets") or {}).get("links") or []
            if release.get("upcoming_release") or not links:
                continue
            return {
                "tag_name": release["tag_name"],
                "published_at": release.get("released_at"),
                "prerelease": False,
                "draft": False,
                "assets": self._assets(repo, release["tag_name"], links),
            }
        return None

    PACKAGE_FILE_URL = re.compile(r"/-/package_files/(\d+)/download")
    GENERIC_PACKAGE_URL = re.compile(r"/packages/generic/[^/]+/([^/]+)/([^/?#]+)")

    def _assets(self, repo, tag, links):
        """The release's links as GitHub-style assets, with sha256 and size where GitLab has them."""
        by_id, by_version_and_name = {}, {}
        if any(self.PACKAGE_FILE_URL.search(link["url"]) or self.GENERIC_PACKAGE_URL.search(link["url"]) for link in links):
            versions = {tag, tag.lstrip("vV")}
            for package in self.get(f"{self._project(repo)}/packages", per_page=50, order_by="created_at", sort="desc") or []:
                if package.get("version") not in versions:
                    continue
                for package_file in self.get(f"{self._project(repo)}/packages/{package['id']}/package_files", per_page=100) or []:
                    by_id[str(package_file["id"])] = package_file
                    by_version_and_name[(package["version"], package_file["file_name"])] = package_file

        urls = {link["name"]: link.get("direct_asset_url") or link["url"] for link in links}
        assets = []
        for link in links:
            url = urls[link["name"]]
            package_file = None
            match = self.PACKAGE_FILE_URL.search(link["url"])
            if match:
                package_file = by_id.get(match.group(1))
            match = self.GENERIC_PACKAGE_URL.search(link["url"])
            if match and not package_file:
                package_file = by_version_and_name.get((urllib.parse.unquote(match.group(1)), urllib.parse.unquote(match.group(2))))
            sha256 = (package_file or {}).get("file_sha256") or ""
            if not sha256 and link["name"] + ".sha256" in urls:
                text = (self.raw(urls[link["name"] + ".sha256"]) or b"").decode("utf-8", "replace")
                found = re.search(r"\b[0-9a-fA-F]{64}\b", text)
                sha256 = found.group(0).lower() if found else ""
            assets.append({
                "name": link["name"],
                "browser_download_url": url,
                "size": (package_file or {}).get("size"),
                "digest": f"sha256:{sha256}" if sha256 else "",
            })
        return assets


_forges = {}


def forge(host=None):
    """The client for a listing's host: GitHub unless the listing names another."""
    host = (host or "github.com").lower()
    if host not in _forges:
        _forges[host] = GitHub() if host == "github.com" else GitLab(host)
    return _forges[host]


def repo_key(repo, host=None):
    """How a repository is told apart from others: its path, with the host unless it is GitHub."""
    host = (host or "github.com").lower()
    return repo.lower() if host == "github.com" else f"{host}/{repo.lower()}"


def loose_key(repo):
    """A repository's path with the punctuation taken out of its owner's name, to spot the same
    project published on two hosts: "Nostalgia_Realm/KAO" and "NostalgiaRealm/KAO" give one key."""
    owner, _, name = repo.lower().rpartition("/")
    return f"{re.sub(r'[^a-z0-9]', '', owner)}/{name}"


# ---- Source files ----

def read_sources():
    sources = {}
    for path in sorted(SOURCES.glob("*.json")):
        with open(path, encoding="utf-8") as file:
            sources[path.stem] = json.load(file)
    return sources


def write_source(recomp_id, source):
    SOURCES.mkdir(parents=True, exist_ok=True)
    path = SOURCES / f"{recomp_id}.json"
    path.write_text(json.dumps(source, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return path


def id_for(repo, taken):
    """A recomp id from its repository's name: lower case, letters, digits and dashes."""
    owner, name = repo.rsplit("/", 1)
    base = re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-") or "recomp"
    if base not in taken:
        return base
    with_owner = re.sub(r"[^a-z0-9]+", "-", f"{owner}-{name}".lower()).strip("-")
    return with_owner if with_owner not in taken else f"{with_owner}-{len(taken)}"


# ---- Release files ----

SKIP_FILE = re.compile(
    r"(source|src|debug|symbols|\.pdb|\.sha256|sha256sums|checksums|\.sig$|\.asc$|\.txt$|\.json$|\.md$|\.apk$|\.ipa$|"
    r"\.deb$|\.rpm$|flatpak|\.msi$|android|ios)",
    re.IGNORECASE)

OS_WORDS = {
    "windows": re.compile(r"(?<![a-z])(win(dows)?(32|64)?|msvc|mingw)(?![a-z])|\.exe$", re.IGNORECASE),
    "linux": re.compile(r"(linux|appimage|ubuntu|steamdeck|steam-deck)", re.IGNORECASE),
    "macos": re.compile(r"(?<![a-z])(mac(os)?|osx|darwin|apple)(?![a-z])", re.IGNORECASE),
}

ARCHIVE = {
    "windows": re.compile(r"\.(zip|7z|rar|exe)$", re.IGNORECASE),
    "linux": re.compile(r"\.(zip|7z|tar\.gz|tgz|tar\.xz|tar\.zst|tar\.bz2|appimage)$", re.IGNORECASE),
    "macos": re.compile(r"\.(zip|dmg|tar\.gz)$", re.IGNORECASE),
}


SYSTEMS_CHOSEN = ("windows", "linux")


def choose_files(assets, overrides=None):
    """Picks the release file for each OS: the source's own pattern when it gives one, otherwise the
    best-named archive. Returns {os: asset}."""
    chosen = {}
    overrides = overrides or {}
    for system in SYSTEMS_CHOSEN:
        if system in overrides:
            pattern = overrides[system]
            match = next((asset for asset in assets if fnmatch.fnmatch(asset["name"], pattern)), None)
            if match:
                chosen[system] = match
            continue
        best, best_score = None, None
        for asset in assets:
            name = asset["name"]
            if SKIP_FILE.search(name) or not ARCHIVE[system].search(name):
                continue
            others = [other for other in OS_WORDS if other != system and OS_WORDS[other].search(name)]
            named_here = bool(OS_WORDS[system].search(name))
            if others and not named_here:
                continue
            if not named_here and not (system == "windows" and name.lower().endswith(".exe")):
                # An archive that names no OS is taken as the Windows build when no file names Windows.
                if system != "windows" or any(OS_WORDS["windows"].search(a["name"]) and not SKIP_FILE.search(a["name"]) for a in assets):
                    continue
            score = 0
            lower = name.lower()
            score += 10 if named_here else 0
            score -= 20 if re.search(r"arm64|aarch64|arm\b", lower) else 0
            score += 3 if re.search(r"x64|x86_64|amd64|64", lower) else 0
            score -= 15 if re.search(r"setup|installer", lower) else 0
            score -= 2 if lower.endswith(".appimage") else 0
            score -= 4 if re.search(r"portable", lower) is None and lower.endswith(".exe") else 0
            if best_score is None or score > best_score:
                best, best_score = asset, score
        if best:
            chosen[system] = best
    return chosen


def asset_pattern(name, tag, version):
    """The file's name with its version replaced by *, as the catalog's assets field gives it."""
    pattern = name
    for value in sorted({tag, version, (tag or "").lstrip("vV")} - {None, ""}, key=len, reverse=True):
        pattern = pattern.replace(value, "*")
    return pattern


# ---- Virus checks and releases waiting for them ----

# The OSes RomBox installs on. macOS builds are left out of the list.
SYSTEMS = ("windows", "linux")

FINAL_SCANS = {"green", "yellow", "red"}

# A release's own fields in an index entry. The rest of the entry describes the recomp.
RELEASE_FIELDS = ("tag", "version", "released", "files", "assets", "launcher", "systems")


class VirusTotal:
    """Checksum lookups on VirusTotal's free API: 4 a minute, 500 a day. Nothing is uploaded."""

    def __init__(self, key):
        self.key = key
        self.last = 0.0
        self.flagged_by = []  # the engines that flagged the last file looked up
        self.out_of_lookups = False  # VirusTotal refused a lookup: the day's or the hour's are used up

    def lookups_left_today(self):
        """How many of the day's 500 lookups are left, as VirusTotal counts them, or None when it
        doesn't say. Asking doesn't use one up."""
        request = urllib.request.Request(f"https://www.virustotal.com/api/v3/users/{self.key}/overall_quotas",
                                         headers={"x-apikey": self.key, "User-Agent": USER_AGENT})
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                daily = json.load(response)["data"]["api_requests_daily"]["user"]
                return max(0, int(daily["allowed"]) - int(daily["used"]))
        except (urllib.error.URLError, ValueError, KeyError, TypeError) as error:
            print(f"  VirusTotal didn't say how many lookups are left ({error})", file=sys.stderr)
            return None

    def scan(self, sha256):
        """green, yellow, red, pending (VirusTotal hasn't seen the file) or None (no answer)."""
        if not self.key:
            return None
        wait = self.last + 15.5 - time.time()
        if wait > 0:
            time.sleep(wait)
        self.last = time.time()
        self.flagged_by = []
        request = urllib.request.Request(f"https://www.virustotal.com/api/v3/files/{sha256}", headers={"x-apikey": self.key, "User-Agent": USER_AGENT})
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                attributes = json.load(response)["data"]["attributes"]
                stats = attributes["last_analysis_stats"]
        except urllib.error.HTTPError as error:
            if error.code == 404:
                return "pending"
            if error.code == 429:
                self.out_of_lookups = True
            print(f"  VirusTotal: {error.code} for {sha256}", file=sys.stderr)
            return None
        except (urllib.error.URLError, ValueError, KeyError) as error:
            print(f"  VirusTotal: {error} for {sha256}", file=sys.stderr)
            return None
        self.flagged_by = sorted(
            f"{engine} ({result.get('result') or result.get('category')})"
            for engine, result in attributes.get("last_analysis_results", {}).items()
            if result.get("category") in ("malicious", "suspicious"))
        malicious = stats.get("malicious", 0)
        if malicious >= 3:
            return "red"
        if malicious or stats.get("suspicious", 0):
            return "yellow"
        return "green"


def release_ready(files, cleared):
    """True when every file has a virus check result and none of them is harmful or an uncleared
    flag: the release can be offered."""
    files = {system: file for system, file in files.items() if system in SYSTEMS}
    for file in files.values():
        scan = file.get("scan")
        if scan == "green":
            continue
        if scan == "yellow" and file.get("sha256", "").lower() in cleared:
            continue
        return False
    return bool(files)


def promote(entry, cleared):
    """Moves a waiting release (entry["next"]) into the entry once it is ready. Returns True when
    it did."""
    mark_cleared(entry, cleared)
    waiting = entry.get("next")
    if not waiting or not release_ready(waiting.get("files", {}), cleared):
        return False
    for field in RELEASE_FIELDS:
        entry.pop(field, None)
        if field in waiting:
            entry[field] = waiting[field]
    del entry["next"]
    return True


def mark_cleared(entry, cleared):
    """Marks each flagged file a person cleared as reviewed, which RomBox requires to install it."""
    for release in (entry, entry.get("next") or {}):
        for file in release.get("files", {}).values():
            if file.get("sha256", "").lower() in cleared:
                file["reviewed"] = True
            else:
                file.pop("reviewed", None)


def cleared_hashes(source):
    return {value.lower() for value in (source or {}).get("cleared", [])}
