"""Record checked-out source and workflow attempt in a dependency evidence bundle."""
import argparse
import json
import os
from pathlib import Path
import subprocess

from release_audit import candidate_identity


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scope", required=True, choices=("rust", "npm", "nuget"))
    parser.add_argument("--directory", type=Path, required=True)
    args = parser.parse_args()
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
    if commit != os.environ["GITHUB_SHA"]:
        raise ValueError("Workflow did not check out the expected candidate commit")
    identity = candidate_identity(os.environ["GITHUB_REPOSITORY"], commit,
                                  os.environ["GITHUB_RUN_ID"], os.environ["GITHUB_RUN_ATTEMPT"])
    with (args.directory / "candidate.json").open("x", encoding="utf-8") as output:
        json.dump({"schemaVersion": 1, **identity, "scope": args.scope}, output)
        output.write("\n")


if __name__ == "__main__":
    main()
