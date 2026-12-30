#!/usr/bin/env python3
"""The packages held at Prowlarr's major version (docs/development.md#dependency-updates), and which can move now.

.github/dependabot.yml ignores their next major version, so Dependabot stays quiet about it. This says when Prowlarr has
moved past ours: take that version, in a pull request of its own. Run it at the start of every goal, with Dependabot's
open pull requests.

  python3 .github/held_updates.py               exit 0 nothing to do, 1 some can move (they're listed)
  python3 .github/held_updates.py --self-test

Needs the GitHub CLI.
"""
import glob
import json
import os
import re
import subprocess
import sys

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROWLARR = "repos/Prowlarr/Prowlarr"
BRANCH = "develop"
HELD = re.compile(r'- dependency-name: "([^"]+)"\s+update-types: \["version-update:semver-major"\]')
NUGET = re.compile(r'PackageReference\s+(?:Include|Update)="([^"]+)"\s+Version="([^"]+)"')


def held(dependabot):
    return set(HELD.findall(dependabot))


def npm_versions(package_json):
    package = json.loads(package_json)
    return {**package.get("dependencies", {}), **package.get("devDependencies", {})}


def major(version):
    return int(re.search(r"\d+", version).group())


def can_move(names, ours, theirs):
    """(package, our version, Prowlarr's) for every held package whose major version Prowlarr has passed ours on."""
    return [(name, ours[name], theirs[name]) for name in sorted(names)
            if name in ours and name in theirs and major(theirs[name]) > major(ours[name])]


def gh(path, *args):
    return subprocess.run(["gh", "api", path, *args], capture_output=True, text=True, encoding="utf-8", check=True).stdout


def prowlarr_file(path):
    return gh("%s/contents/%s?ref=%s" % (PROWLARR, path, BRANCH), "-H", "Accept: application/vnd.github.raw")


def read(path):
    with open(path, encoding="utf-8-sig") as handle:
        return handle.read()


def our_versions():
    projects = glob.glob(os.path.join(REPO, "src", "**", "*.csproj"), recursive=True)
    projects.append(os.path.join(REPO, "src", "Directory.Build.props"))
    return {**npm_versions(read(os.path.join(REPO, "package.json"))), **dict(NUGET.findall("\n".join(map(read, projects))))}


def prowlarr_versions():
    files = json.loads(gh("%s/git/trees/%s?recursive=1" % (PROWLARR, BRANCH)))["tree"]
    projects = [f["path"] for f in files if re.fullmatch(r"src/.*(\.csproj|Directory\.Build\.props)", f["path"])]
    return {**npm_versions(prowlarr_file("package.json")), **dict(NUGET.findall("\n".join(map(prowlarr_file, projects))))}


def check():
    names = held(read(os.path.join(REPO, ".github", "dependabot.yml")))
    ready = can_move(names, our_versions(), prowlarr_versions())
    for name, ours, theirs in ready:
        print("%s: ours %s, Prowlarr's %s" % (name, ours, theirs))
    print("%d held packages, %d can move." % (len(names), len(ready)))
    return 1 if ready else 0


def self_test():
    sample = '''- dependency-name: "react"
        update-types: ["version-update:semver-major"]
      - dependency-name: "SonarAnalyzer.CSharp"
        versions: [">= 10.0"]'''
    ours = {"react": "18.3.1", "redux": "4.2.1", "loader-utils": "^3.2.1", "knip": "6.43.0"}
    theirs = {"react": "19.0.0", "redux": "4.9.0", "loader-utils": "^3.9.0"}
    checks = [
        ("only packages held at a major version", held(sample) == {"react"}),
        ("a newer major can move", can_move({"react"}, ours, theirs) == [("react", "18.3.1", "19.0.0")]),
        ("a newer minor can't", can_move({"redux", "loader-utils"}, ours, theirs) == []),
        ("one Prowlarr doesn't have can't", can_move({"knip"}, ours, theirs) == []),
        ("a project's packages", dict(NUGET.findall('<PackageReference Include="NLog" Version="5.5.1" />')) == {"NLog": "5.5.1"}),
        ("a package file's packages", npm_versions('{"dependencies": {"a": "1"}, "devDependencies": {"b": "2"}}') == {"a": "1", "b": "2"}),
    ]
    failed = [what for what, passed in checks if not passed]
    for what in failed:
        print("self-test failed: " + what)
    print("self-test: %d of %d passed" % (len(checks) - len(failed), len(checks)))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(self_test() if "--self-test" in sys.argv[1:] else check())
