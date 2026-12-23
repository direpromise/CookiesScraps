"""Decide whether an already validated main push is a new Thunderstore release."""
import json
import os
import re
import subprocess
from pathlib import Path


def git(*args):
    return subprocess.check_output(["git", *args], text=True, encoding="utf-8").strip()


def version(manifest):
    value = json.loads(manifest)["version_number"]
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", value):
        raise ValueError(f"Invalid version number {value!r}")
    return tuple(map(int, value.split(".")))


def should_publish(before):
    if not before or before == "0" * 40:
        print("New branch. Establishing the version baseline.")
        return False
    if not re.fullmatch("[a-f0-9]{40}", before):
        raise ValueError("Invalid base commit")
    # The first push that installs this workflow is also a baseline.
    if not git("ls-tree", "--name-only", before, "--", ".github/workflows/thunderstore.yml"):
        print("New workflow. Establishing the version baseline.")
        return False
    previous = version(git("show", f"{before}:manifest.json"))
    current = version(Path("manifest.json").read_text(encoding="utf-8-sig"))
    if current < previous:
        raise ValueError(f"Refusing a version decrease from {previous} to {current}")
    print(f"Thunderstore version {previous} -> {current}")
    return current > previous


if __name__ == "__main__":
    decision = should_publish(os.environ["BEFORE"])
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"publish={str(decision).lower()}", file=output)
