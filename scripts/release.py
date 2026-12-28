"""Stage an existing YYYYMMDD tag. Never create, move or delete tags or replace assets."""
from datetime import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

REPO = "JramJAM/Dub-Detective"
API = "repos/" + REPO
SUFFIXES = {"Windows": ".zip", "Linux": ".tar.gz"}


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def api(path="", *options):
    return json.loads(subprocess.check_output(["gh", "api", API + path, *options]))


def validate(tag, sha):
    require(re.fullmatch("[0-9]{8}", tag), "Expected YYYYMMDD")
    datetime.strptime(tag, "%Y%m%d")
    repo = api()
    require(repo["id"] == 1512930849 and repo["visibility"] == "public" and repo["private"] is False,
            "Unexpected repository or visibility")
    require(api("/commits/tags/" + tag)["sha"] == sha, "Tag moved")
    require(api(f"/compare/{sha}...main")["status"] in ("identical", "ahead"),
            "Release revision must be on main")


def name(platform, tag):
    return f"JAM.Dub.Detective-{platform}-{tag}{SUFFIXES[platform]}"


def checksum(file):
    with file.open("rb") as stream:
        return "sha256:" + hashlib.file_digest(stream, "sha256").hexdigest()


def check_release(release, tag, sha, draft):
    require(release["tag_name"] == release["name"] == tag and release["draft"] is draft
            and release["target_commitish"] == sha and not release["prerelease"],
            "Unexpected release identity or state")


def verify_downloads(release, tag, public=False):
    assets = release["assets"]
    require(len(assets) == 2 and {a["name"] for a in assets} == {name(p, tag) for p in SUFFIXES},
            "Expected exactly the Windows and Linux packages")
    with tempfile.TemporaryDirectory() as folder:
        for asset in assets:
            require(asset["state"] == "uploaded" and asset["size"] > 0, "Incomplete asset")
            file = Path(folder) / asset["name"]
            with file.open("xb") as out:
                if public:
                    url = f"https://github.com/{REPO}/releases/download/{tag}/{file.name}"
                    subprocess.run(["curl", "-fsSL", "--retry", "4", "--retry-all-errors", url],
                                   stdout=out, check=True)
                else:
                    subprocess.run(["gh", "api", f"{API}/releases/assets/{asset['id']}",
                                    "-H", "Accept: application/octet-stream"], stdout=out, check=True)
            require(file.stat().st_size == asset["size"] and checksum(file) == asset["digest"],
                    "Download checksum mismatch")
            print(file.name, asset["digest"])


def fingerprints(release):
    # Downloads change counters. Only compare package identity and contents.
    return sorted((a["id"], a["name"], a["size"], a["digest"], a["state"]) for a in release["assets"])


def main(action):
    tag, sha = os.environ["GITHUB_REF_NAME"], os.environ["GITHUB_SHA"]
    require(os.environ["GITHUB_EVENT_NAME"] == "push" and os.environ["GITHUB_REF_TYPE"] == "tag"
            and os.environ["GITHUB_REPOSITORY"] == REPO, "Expected a release tag push")
    validate(tag, sha)
    if action == "draft":
        releases = api("/releases?per_page=100", "--paginate", "--slurp")
        require(not any(r["tag_name"] == tag or r["name"] == tag for page in releases for r in page),
                "Existing release or draft needs review")
        release = api("/releases", "-f", "tag_name=" + tag, "-f", "name=" + tag,
                      "-f", "target_commitish=" + sha, "-F", "draft=true", "-F", "generate_release_notes=true")
        check_release(release, tag, sha, True)
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print("id=" + str(release["id"]), file=output)
        return

    path = "/releases/" + str(int(os.environ["DRAFT_ID"]))
    release = api(path)
    check_release(release, tag, sha, True)
    if action == "upload":
        platform = os.environ["RUNNER_OS"]
        source = Path("dist/packages") / ("JAM Dub Detective-" + platform + SUFFIXES[platform])
        file = source.with_name(name(platform, tag))
        source.rename(file)
        digest = checksum(file)
        subprocess.run(["gh", "release", "upload", tag, str(file), "--repo", REPO], check=True)
        require(any(a["name"] == file.name and a["digest"] == digest for a in api(path)["assets"]),
                "Uploaded package differs from the checked archive")
    elif action == "publish":
        verify_downloads(release, tag)
        validate(tag, sha)
        latest = api(path)
        check_release(latest, tag, sha, True)
        require(fingerprints(latest) == fingerprints(release), "Staged assets changed")
        published = api(path, "-X", "PATCH", "-F", "draft=false")
        check_release(published, tag, sha, False)
        require(fingerprints(published) == fingerprints(release), "Published assets changed")
        verify_downloads(published, tag, public=True)
    else:
        raise ValueError(action)


if __name__ == "__main__":
    main(sys.argv[1])
