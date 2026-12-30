# Development

## GitHub Actions

The Desktop workflow checks pull requests, main pushes, manual runs and a weekly schedule.
Use **Actions → Desktop → Run workflow** for a development build. Windows and Ubuntu
run locked restore with transitive NuGet auditing, compilation, synthetic headless and
native tests, and portable package checks. Linux uses X11 under Xvfb. Test native
Wayland separately. CodeQL scans C#, Python and Actions. Review findings under Security.
Tuesday runs also report outdated NuGet packages and action pins in the Linux summary.
Review changes to lock files, FFmpeg hashes and notices together. Dependabot alerts
are enabled separately. No unattended dependency merges or independent update runners are configured.

Each job requires the original repository ID and explicit public visibility before
runner allocation. Missing visibility skips the job. Only standard hosted runners are used.
Packages stay on the runner for ordinary builds. Summaries include SHA-256 values.
There are no Actions artifact uploads or dependency caches.

Only an explicitly requested release should push a new local publication date tag
(`YYYYMMDD`) on a reviewed main revision. Finish manual, screenshot privacy and upgrade
checks first. The workflow validates the tag, creates a draft, stages both checked
packages, verifies draft downloads and publishes the pair. It then checks public
downloads. GitHub uses dots for spaces in asset names. A failed public download
check requires immediate review because publication has already occurred.
Inspect interrupted drafts before retrying. Existing releases, moved tags and
same-day replacements require separate review. This workflow never overwrites them.
Run `python -I -B scripts/test_release.py` for offline gate tests.

## Toolchain

Use Git, an x64 .NET 10 SDK and Python 3.12 or later with the standard library. Run from a clean clone on each target operating system. Windows and Linux share the application and tests. The build uses the host SDK and keeps intermediate output separate under `build/`. NuGet restores the Avalonia dependencies. The first run also downloads a pinned FFmpeg-Builds archive and the build downloads the GPL text. The helper checks SHA-256 before using either download. Tools are cached under `build/deps/`.

Windows uses PowerShell with Python and the SDK on PATH. A typical Ubuntu setup needs the .NET and Python prerequisites plus Fontconfig, fonts, ICU, xdg-utils and the libraries for the chosen display. For native Wayland use libwayland-client, libxkbcommon, EGL and a compositor supporting wl_compositor v4 and xdg_wm_base v3 or newer. For X11 or XWayland use libX11, libXext, libXi, libXrandr, libXcursor, libXrender, libSM and libICE. For a virtual X server install Xvfb and xauth. For WSL 2, run the Linux commands inside the distribution with its own SDK.

## Test

On Windows, run these commands.

```powershell
python -I -B scripts/build.py test
python -I -B scripts/build.py test --native
```

On Linux, run the following. The desktop test shares the launcher's Wayland probe and X11 fallback. It prints the actual backend. A Wayland session alone does not prove a native connection. Some WSLg versions offer only xdg_wm_base v1, so keep XWayland available there.

```sh
python3 -I -B scripts/build.py test
python3 -I -B scripts/build.py test --native

# Require native Wayland on a compatible compositor. Expect Avalonia.Wayland.
env -u DISPLAY python3 -I -B scripts/build.py test --native

# Check X11 fallback independently. Expect Avalonia.X11.
env -u WAYLAND_SOCKET WAYLAND_DISPLAY=dub-no-such-display xvfb-run -a python3 -I -B scripts/build.py test --native
```

The default test uses Avalonia with Skia and a headless display. It exercises pointer routing for the hidden license. The native test uses the desktop backend and opens the same license dialog directly. Both run the real main window with a disposable library. The test generator creates tiny, silent videos with stream metadata, external subtitles and one damaged file. The tests compare media checksums before and after scanning. The sample must be generated only inside the temporary directory.

For manual images, add `--capture build/screens` to a test command with a fresh output folder. The test uses an isolated appearance profile, synthetic theme exports and synthetic media. Review the pixels, filenames and PNG metadata before copying start.png, results.png, header.png and themes.png to `docs/screenshots/`. Keep real library paths, settings, reports, media and unreviewed screenshots out of source control.

## Appearance

Windows and Linux share the Avalonia picker. On startup and each time the picker
opens, read two independent collections. The editable portable file
`app/assets/JAM Themes.json` supplies all defaults. Missing and empty files stay
that way. Replacing this file replaces the entire default list. The build checks
the shipped bytes against the source asset.

The first successful import creates `JAM Dub Detective/User Themes.json` under
Local Application Data on Windows or XDG_CONFIG_HOME (otherwise ~/.config) on Linux.
Personal themes take precedence by case-insensitive ID. Removing a theme edits its
own file and can reveal a previously hidden default. A damaged file stays untouched
and does not disable the other collection. Old combined collections are ignored.
The separate `palettes-v1/appearance.dat` preference stores only the mode or selected
ID. Windows protects it with current-user DPAPI. Linux creates private user files.
Never package a profile or edit an installed library in automated tests.

ThemeFile follows the Theme Builder reader and writer. Imports add validated records,
skip unchanged defaults and existing personal IDs, and preserve theme extensions. Export writes
a whole collection, a single variant, or a reciprocal light/dark pair. The manager can
also write two linked files. Keep unknown metadata and the writer attribution intact.
Tests use synthetic themes, exercise legacy profiles and replay both separate files.

## Build

On Windows, run `python -I -B scripts/build.py build`. On Linux, run `python3 -I -B scripts/build.py build` or `xvfb-run -a python3 -I -B scripts/build.py build`. The helper verifies an isolated extraction and the installed folder. Choosing a new output root such as `--out build/next` preserves a previous distribution. The helper refuses to overwrite an existing destination.

Each runnable folder contains the self-contained launcher and lowercase `app/` with FFprobe, the manual, screenshots and license notices. The ZIP and tar.gz archives live in `dist/packages/`. FFmpeg is used only to generate test fixtures. The reader is always resolved relative to the launcher. For direct SDK debugging, put a copy of the packaged `app/` beside the development executable. Running the portable launcher with `--check-install` initializes the native UI, checks the embedded license and runs the bundled reader's version command. It returns zero on success.

## How the scan works

- `Scanner.cs` discovers videos, avoids nested reparse points and matches nearby subtitles by the longest video stem. It processes at most two media files concurrently.
- `Probe.cs` runs FFprobe with a local file protocol allowlist and a restricted set of demuxers. It limits each read to 45 seconds, 4 Mi characters of JSON and 64 Ki characters of diagnostic text. File and folder errors are kept separate from language findings.
- `Analysis.cs` normalizes tags, checks titles and track dispositions, then compares distinct episode numbers within a folder, series and season. Missing languages from a majority are issues. Unclear tracks and differing flag combinations require review. Repeated episode numbers do not vote.
- `Report.cs` filters results and writes quoted UTF-8 CSV. The report is created on request and can include absolute paths. The application has no catalog database or network service.
- `MainWindow.axaml` and its partial class handle the desktop workflow. The top-left eight logical pixels of the client area accept Shift plus a left click for the license.

The project embeds the license from the repository root. Third-party notices identify the versions used, including the separate FFprobe executable. Review and update notices and dependency digests together when changing versions.
