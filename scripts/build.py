"""Build and check the local x64 desktop package. No upload or Git operations."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tarfile
import tempfile
from urllib.request import urlopen
import zipfile

ROOT = Path(__file__).resolve().parents[1]
APP = "JAM Dub Detective"
WINDOWS = sys.platform == "win32"
SYSTEM = "windows" if WINDOWS else "linux"
EXT = ".exe" if WINDOWS else ""
RID = "win-x64" if WINDOWS else "linux-x64"
THEMES = "assets/JAM Themes.json"
MANUAL = ("README.md", "LICENSE", "THIRD-PARTY-NOTICES.txt",
          "docs/screenshots/start.png", "docs/screenshots/results.png", "docs/screenshots/themes.png",
          "docs/screenshots/header.png")
TAG = "autobuild-2026-11-30-12-45"
BASE = "https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/" + TAG + "/"
STEM = "ffmpeg-n8.1.3-1018-g945159fc5b-" + ("win64" if WINDOWS else "linux64") + "-lgpl-8.1"
BUNDLE = STEM + (".zip" if WINDOWS else ".tar.xz")
DIGEST = ("a38f0e8a61686838186ac51e7b81afe3e23a5950b5e9346b38114689da8e02bc" if WINDOWS else
          "254dbd9798cfd2248168239121a3385f06c6d41919051ebe11a5317c2ac2af5e")
GPL = "https://raw.githubusercontent.com/FFmpeg/FFmpeg/945159fc5ba05803b630b64bfe62ace6d50b85ad/COPYING.GPLv3"
GPL_DIGEST = "8ceb4b9ee5adedde47b31e975c1d90c73ad27b6b165a1dcd80c7c545eb65b903"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def fetch(url, expected):
    cache = ROOT / "build" / "deps" / url.rsplit("/", 1)[1]
    cache.parent.mkdir(parents=True, exist_ok=True)
    if not cache.exists():
        print("Fetching", cache.name, flush=True)
        with tempfile.TemporaryDirectory(dir=cache.parent) as work:
            download = Path(work) / "download"
            with urlopen(url, timeout=120) as response, download.open("xb") as out:
                shutil.copyfileobj(response, out)
            if digest(download) != expected:
                raise RuntimeError("Unexpected download checksum for " + cache.name)
            download.replace(cache)
    if digest(cache) != expected:
        raise RuntimeError("Unexpected cached checksum for " + cache.name)
    return cache


def extract_tools(folder, tests):
    archive = fetch(BASE + BUNDLE, DIGEST)
    names = {"LICENSE.txt": "FFprobe-LGPL.txt", "bin/ffprobe" + EXT: "ffprobe" + EXT}
    if tests:
        names["bin/ffmpeg" + EXT] = "ffmpeg" + EXT
    members = {STEM + "/" + src: folder / dest for src, dest in names.items()}
    if WINDOWS:
        with zipfile.ZipFile(archive) as z:
            for name, dest in members.items():
                with z.open(name) as stream, dest.open("xb") as out:
                    shutil.copyfileobj(stream, out)
    else:
        with tarfile.open(archive, "r|xz") as tar:
            for member in tar:
                if member.name in members and member.isfile():
                    dest = members[member.name]
                    with tar.extractfile(member) as stream, dest.open("xb") as out:
                        shutil.copyfileobj(stream, out)
                    if dest.name in ("ffmpeg", "ffprobe"):
                        dest.chmod(0o755)
    if not all(item.is_file() for item in members.values()):
        raise RuntimeError("Incomplete FFmpeg tools archive")


def run(*args, cwd=ROOT, timeout=600):
    subprocess.run(args, cwd=cwd, check=True, timeout=timeout)


def test(work, args):
    extract_tools(work, True)
    extra = ["--capture", str(args.capture.resolve())] if args.capture else []
    if args.native:
        extra.append("--native")
    run("dotnet", "restore", "tests", "--locked-mode")
    run("dotnet", "run", "--project", "tests", "--no-restore", "--",
        work / ("ffmpeg" + EXT), work / ("ffprobe" + EXT), *extra)


def build(work, destination):
    path = destination / SYSTEM / APP
    suffix = "-Windows.zip" if WINDOWS else "-Linux.tar.gz"
    package = destination / "packages" / (APP + suffix)
    if os.path.lexists(path) or os.path.lexists(package):
        raise SystemExit("Output already exists. Choose a fresh --out directory to preserve existing files.")
    stage = work / "source"
    stage.mkdir()
    for item in ["Directory.Build.props", "LICENSE", "src/packages.lock.json", "src/app.manifest",
                 "src/DubDetective.csproj", "assets/Detective.png", "assets/Detective.ico", THEMES]:
        (stage / item).parent.mkdir(exist_ok=True)
        shutil.copyfile(ROOT / item, stage / item)
    for pattern in ("*.cs", "*.axaml"):
        for item in (ROOT / "src").glob(pattern):
            shutil.copyfile(item, stage / "src" / item.name)

    publish = work / "publish"
    run("dotnet", "restore", "src", "--locked-mode", cwd=stage)
    run("dotnet", "publish", "src", "-c", "Release", "-r", RID, "--self-contained", "true",
        "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
        "-p:DebugType=None", "-p:DebugSymbols=false", "-o", publish,
        f"-p:NuGetLockFilePath={work / 'publish.lock.json'}", cwd=stage)
    app = work / APP
    support = app / "app"
    support.mkdir(parents=True)
    launcher = APP + EXT
    shutil.copyfile(publish / launcher, app / launcher)
    (app / launcher).chmod(0o755)
    (support / THEMES).parent.mkdir()
    shutil.copyfile(publish / "app" / THEMES, support / THEMES)
    extract_tools(support, False)
    shutil.copyfile(fetch(GPL, GPL_DIGEST), support / "FFprobe-GPL.txt")
    for item in MANUAL:
        (support / item).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / item, support / item)

    contents = {f.relative_to(app).as_posix(): digest(f) for f in app.rglob("*") if f.is_file()}
    if contents.get("app/" + THEMES) != digest(ROOT / THEMES):
        raise RuntimeError("Bundled JAM Themes library differs from the source asset")
    archive = work / package.name
    if WINDOWS:
        with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED, compresslevel=4) as z:
            for name in sorted(contents):
                z.write(app / name, APP + "/" + name)
    else:
        with tarfile.open(archive, "x:gz", compresslevel=4) as tar:
            for name in sorted(contents):
                info = tar.gettarinfo(str(app / name), APP + "/" + name)
                info.uid = info.gid = 0
                info.uname = info.gname = ""
                info.mode = 0o755 if name in (launcher, "app/ffprobe") else 0o644
                with (app / name).open("rb") as stream:
                    tar.addfile(info, stream)
    isolated = work / "extracted"
    if WINDOWS:
        with zipfile.ZipFile(archive) as z:
            z.extractall(isolated)
    else:
        with tarfile.open(archive) as tar:
            tar.extractall(isolated, filter="data")
    def verify(folder):
        actual = {f.relative_to(folder).as_posix(): digest(f) for f in folder.rglob("*") if f.is_file()}
        if contents != actual:
            raise RuntimeError("Portable file verification failed")
        run(folder / launcher, "--check-install", cwd=isolated, timeout=90)
    verify(isolated / APP)
    path.parent.mkdir(parents=True, exist_ok=True)
    package.parent.mkdir(parents=True, exist_ok=True)
    shutil.copytree(app, path)
    shutil.copyfile(archive, package)
    verify(path)
    if digest(archive) != digest(package):
        raise RuntimeError("Archive verification failed")
    print("Verified portable launcher, FFprobe, JAM Themes, extracted package and manual.")
    print(package.name, digest(package))


def main():
    if sys.platform not in ("win32", "linux") or platform.machine().lower() not in ("amd64", "x86_64"):
        raise SystemExit("Use an x64 Windows or Linux build environment.")
    parser = argparse.ArgumentParser()
    parser.add_argument("action", choices=["test", "build"])
    parser.add_argument("--native", action="store_true", help="use the desktop backend for UI tests")
    parser.add_argument("--capture", type=Path, help="save synthetic dark-mode UI captures in a fresh directory")
    parser.add_argument("--out", type=Path, default=ROOT / "dist", help="destination for portable builds")
    args = parser.parse_args()
    os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", AVALONIA_TELEMETRY_OPTOUT="1")
    with tempfile.TemporaryDirectory(prefix="dub-build-") as scratch:
        if args.action == "test":
            test(Path(scratch), args)
        else:
            build(Path(scratch), args.out.resolve())


if __name__ == "__main__":
    main()
