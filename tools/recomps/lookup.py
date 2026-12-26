"""Prints VirusTotal's result for each SHA-256 checksum in CHECKSUMS (separated by spaces, 10 at most).

    CHECKSUMS="..." VT_API_KEY=... python tools/recomps/lookup.py

Nothing is uploaded. "pending" means that VirusTotal has never seen the file.
"""

import os
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from recomps_lib import VirusTotal  # noqa: E402


def main():
    checksums = os.environ.get("CHECKSUMS", "").lower().split()
    if not checksums or len(checksums) > 10 or not all(re.fullmatch(r"[0-9a-f]{64}", one) for one in checksums):
        print("CHECKSUMS needs 1 to 10 SHA-256 checksums.")
        return 2
    key = os.environ.get("VT_API_KEY")
    if not key:
        print("VT_API_KEY isn't set.")
        return 2
    virustotal, failed = VirusTotal(key), False
    for one in checksums:
        result = virustotal.scan(one)
        failed = failed or result is None
        flagged = ", ".join(virustotal.flagged_by) if result in ("yellow", "red") else ""
        print(f"RESULT {one} {result or 'no answer'} {flagged}".rstrip(), flush=True)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
