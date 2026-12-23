"""Allow a main version increase or an explicit, matching manual release."""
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


def release_requested():
    if os.environ["GITHUB_REF"] != "refs/heads/main":
        return False
    event = os.environ["GITHUB_EVENT_NAME"]
    if event == "push":
        return should_publish(os.environ["BEFORE"])
    requested = os.environ.get("PUBLISH_VERSION", "").strip()
    if event != "workflow_dispatch" or not requested:
        return False
    manifest = json.loads(Path("manifest.json").read_text(encoding="utf-8-sig"))
    if requested != manifest["version_number"]:
        raise ValueError("Enter the exact version from main's manifest.json to publish.")
    return True


if __name__ == "__main__":
    decision = release_requested()
    if not decision:
        print("::notice::ZIP validated. This run does not publish to Thunderstore.")
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
            print("### Validation only", file=summary)
            print("The ZIP is attached. No Thunderstore release was requested.", file=summary)
            print("To publish, increase the version on main or run this workflow "
                  "on main with the exact unpublished version.", file=summary)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"publish={str(decision).lower()}", file=output)
