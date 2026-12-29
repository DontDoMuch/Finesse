"""Check tracked files or public GitHub pages for unofficial Discord invites."""

import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys

INVITE = "https://discord.com/invite/PVsckVtQRu"
# Match the entire URL so a different suffix, case, or tracking query fails.
LINK = re.compile(
    r"(?<![a-z0-9.-])(?:https?://|//)?(?:[a-z0-9-]+\.)*"
    r"(?:discord\.gg/|discord(?:app)?\.com/invite/)"
    r"""[^\s<>"'(){}\[\]\x60|]*""",
    re.IGNORECASE,
)


def check_text(label, text, required=False):
    found = False
    valid = True
    for match in LINK.finditer(text):
        found = True
        if match.group().rstrip(".,!;:") != INVITE:
            line = text.count("\n", 0, match.start()) + 1
            print(f"{label} (line {line}) must use {INVITE}")
            valid = False
    if required and not found:
        print(f"{label} is missing the permanent Discord invite.")
        valid = False
    return valid


def check_files():
    paths = subprocess.check_output(["git", "ls-files", "-z"]).split(b"\0")
    required = {"README.md", "Universal/Program.cs"}
    if Path("docs/Recovery.md").is_file():
        required.add("docs/Recovery.md")
    valid = True
    for raw in filter(None, paths):
        name = os.fsdecode(raw)
        path = Path(name)
        if path.is_symlink() or path.is_dir():
            continue
        data = path.read_bytes()
        if data.startswith((b"\xff\xfe", b"\xfe\xff")):
            text = data.decode("utf-16")
        elif b"\0" in data:
            continue
        else:
            text = data.decode("utf-8", errors="replace")
        valid &= check_text(name, text, required=name in required)
        required.discard(name)
    for name in sorted(required):
        print(f"Could not check {name}.")
    return valid and not required


def check_pages():
    repo = "repos/" + os.environ["GITHUB_REPOSITORY"]
    about = json.loads(subprocess.check_output(["gh", "api", repo]))
    valid = about.get("homepage") == INVITE
    if not valid:
        print(f"Repository website must be {INVITE}")
    valid &= check_text("Repository description", about.get("description") or "")
    pages = json.loads(subprocess.check_output(
        ["gh", "api", "--paginate", "--slurp", repo + "/releases?per_page=100"]
    ))
    for page in pages:
        for release in page:
            label = "Release " + release["tag_name"]
            valid &= check_text(label, release.get("name") or "")
            valid &= check_text(label, release.get("body") or "")
    return valid


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pages", action="store_true", help="Check GitHub using the gh CLI")
    args = parser.parse_args()
    if not (check_pages() if args.pages else check_files()):
        sys.exit(1)
    print("Finesse Discord links passed.")
