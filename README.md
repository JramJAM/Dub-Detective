# JAM Dub Detective

## Overview

JAM Dub Detective checks movies and TV episodes for missing English audio, inconsistent subtitles and questionable track labels. It scans folders on your computer, including their subfolders. After a scan, you can inspect individual files or export a list of findings.

**Scanning is read-only.** The app reads track information and nearby subtitle filenames. It does not listen to dialogue, read subtitle text, change your videos or upload a library list. A track labeled English could still contain another language. Play the track to confirm it.

## Getting Started

1. Open **JAM Dub Detective**.
2. Choose **Add folders** and pick one or more library folders. You can also drag folders onto the window. Add a whole season together so the app can compare episodes.
3. Choose **Scan library**. The app counts videos first, then shows how many it has checked.
4. Select a result to see why it was flagged. If nothing was flagged, the app shows all files.

![The compact toolbar and the three checks on the start screen](docs/screenshots/start.png)

## How to Use

### Change the appearance

![The toolbar with the folder menu, Add folders, Export CSV, Scan library and the appearance controls](docs/screenshots/header.png)

**System Default** follows your desktop appearance and accent color. High contrast takes priority. Click the toolbar sun or moon to switch between light and dark. If your theme has a linked partner, this switches to that partner. Otherwise it switches to standard light or dark mode. Right-click or Shift-click the same icon to restore **System Default**.

Select the **palette** icon to open **Color themes**. Each card shows the audio icon, a miniature **Scan library** button and five color samples.

1. Click the sun or moon **inside a card** to preview its other version. The rest of the app stays the same. A fixed Light or Dark label means that version has no linked partner.
2. Select the card to apply the displayed version immediately, even during a scan. The footer shows your saved choice. The check mark appears when the card shows that version.
3. Select **Done** or press **Escape** to close the picker. You can also choose **System Default** at the top to follow your desktop again.

![Color themes showing Apple Dark selected, with separate preview switches on the Scan library cards](docs/screenshots/themes.png)

With the keyboard, use **Tab** to reach a preview switch and **Space** to change its preview. With a card focused, the arrow keys, **Home** and **End** select and apply cards. **Enter** or **Space** applies the displayed version.

### Manage your themes

Choose **Add/remove themes** and then **Add themes…** to import a JSON theme or collection from JAM Theme Builder. Select **Close** to return to the picker. The alphabetical list combines two files, which the app reads at startup and each time you open the picker.

- **Installed themes** live in `app/assets/JAM Themes.json` inside the portable folder. This download includes 13 light and dark pairs. Replacing this file replaces the defaults, including names and colors. It can bring back defaults you removed.
- **Personal themes** go into `User Themes.json` on your first successful import. On Windows, open `%LOCALAPPDATA%\JAM Dub Detective` in File Explorer. On Linux, look in `~/.config/JAM Dub Detective` or the same app folder under `XDG_CONFIG_HOME` if configured. Personal themes remain available if the installed file is missing, empty or damaged.

Themes can share a name. If two themes share an ID, the personal version takes priority, regardless of capitalization. The app skips existing personal IDs and unchanged defaults. You can import a modified default as a personal version.

**Removing a theme edits the file named in the confirmation.** Choose **Remove…**, check the filename, then select **Remove** or **Cancel**. Each light or dark version has its own entry. Removing a personal version can reveal the installed version. Removing the active theme restores System Default.

Use **Export collection…** to save the visible collection. The export icon beside a theme lets you save one version or export both linked versions together or separately. Choose new filenames or an empty folder. Importing both separate files restores the link.

### Review your results

The filters above the table show how many files match each category. Choose **Flagged** to see the files that need attention. Use **English audio**, **Subtitles**, **Track labels** or **Read errors** to narrow the list. A file with several problems can appear in several categories. Choose **Clear** to see only files that passed the checks or **All files** to see the whole list.

In the example below, the selected episode has Japanese main audio and English director commentary. It also lacks subtitles that appear on four other episodes.

![A selected episode with Japanese audio, English commentary and no subtitles alongside the other scan results](docs/screenshots/results.png)

| Status | What it means |
| --- | --- |
| **Issue** | The metadata shows a gap, such as no main track labeled English. |
| **Review** | A label is missing or contradictory, or a track differs from its peers. Check in a player before making changes. |
| **Error** | The app could not inspect a file or folder. It may be unavailable, damaged or unsupported. |
| **Clear** | The checks found no problems in the available metadata. |

The table shows each file’s most serious status and its first finding. Select **File name** or **Status** to sort the table. Select the same heading again to reverse the order. The selected file stays selected.

- **Main audio** shows the first regular audio track. Commentary and audio description do not count as main audio. **Subtitles** shows the first subtitle language. A **+1** beside a language means there is one more track of that type, which may be commentary. A **+1** beside a finding means there is one more finding.
- **Unknown** means a track is present but its language is unclear. A question mark after a language means the title and language tag disagree. **None** means no corresponding track was found. A dash on a read error means the information is unavailable.
- **Sub flags** combines the labels from all subtitle tracks. Hover over a shortened value to see the full text.

Select a row to see every finding on the lower left and the available tracks on the lower right. Use the arrows beside the filename to move between results. Drag the horizontal divider to resize the details pane, or press **D** to hide or restore it. The pane button beside the status menu does the same thing.

A number such as **#2** is the stream number reported by the file reader. **External** marks a separate subtitle file.

- Search by filename, folder, finding, language, track title, codec or flag. The status menu filters the current list by the file’s overall status.
- **Show in folder** opens the containing folder. Windows also selects the file when available. The adjacent copy button puts its full path on the clipboard.
- **Export CSV** saves the visible files for a spreadsheet. Each finding gets a row, including the full path, evidence and track details. A clear file gets one row. Check the report for private filenames before sharing it.
- **Cancel scan** during reading keeps completed results. A partial scan can miss differences between episodes. Scan again for a full comparison.
- Open the folder menu beside **Add folders** and choose **×** next to a folder to remove it from the next scan. After changing the folder list, choose **Scan library** again to update the results. Closing the app clears the folder list and results. Export first if you want to keep a report.

### Understand the checks

**English audio** looks for a regular track labeled English. English commentary or audio description alone does not count. If the main language is unclear, the app asks you to review it. It also flags multiple default audio tracks and commentary or audio description set as the default.

**Subtitles** compares episodes with the same series name, season and folder. Use names such as `Glass Harbor S01E03 - Lantern Bay.mkv` or `Glass Harbor 1x03.mkv`. Failed reads and duplicate episode numbers do not set the pattern. The app looks for gaps in subtitle availability or language and differences in default, forced and hearing-impaired flags. A forced track usually covers selected lines or signs. A default track is one a player may select automatically.

Even for a single movie, the app flags multiple default subtitle tracks and embedded tracks whose titles say “forced” when the forced flag is off.

Keep separate subtitles beside the video and use its base filename. For `Harbor.mkv`, examples include `Harbor.en.srt`, `Harbor.en-US.forced.ass` and `Harbor.fr.sdh.vtt`. A matching `.idx` and `.sub` pair counts once. The app infers these labels from filenames. It cannot check timing, translation quality or subtitles burned into the picture.

**Track labels** flags missing or unclear languages and disagreements such as a Spanish tag with an English title.

| Shortcut | Action |
| --- | --- |
| Ctrl+O | Add folders |
| Ctrl+Enter | Start or cancel a scan |
| Ctrl+F | Search results |
| Ctrl+E | Export visible results |
| Up / Down in the table | Select the previous or next result |
| D | Hide or show file details |
| Up / Down on the divider | Resize the details pane |

## System Requirements

- 64-bit Windows 10 or 11, or a 64-bit x86 Linux desktop with Wayland or X11. On Linux the app tries Wayland first. If the desktop lacks the required Wayland features, the app uses XWayland or X11 when available.
- Linux needs system fonts, Fontconfig, ICU and standard desktop libraries. It uses `xdg-open` to open a folder.
- Read access to your chosen folders. A large library takes more time and memory, especially on a mounted drive.
- The portable folder includes the .NET runtime and FFprobe. Scanning works offline.

Common video formats include MKV, MP4, M4V, AVI, MOV, WebM, WMV, MPEG, TS, M2TS and VOB. External subtitle formats include SRT, VTT, ASS, SSA, IDX, SUB, SUP, SMI, TTML and DFXP.

## Installation

Open the [latest JAM Dub Detective release](https://github.com/JramJAM/Dub-Detective/releases/latest). Under **Assets**, download the **JAM Dub Detective** archive for your operating system. Skip the source code archives.

- **Windows** — Choose the **Windows** `.zip` file. Right-click it, choose **Extract All**, open the **JAM Dub Detective** folder and double-click **JAM Dub Detective.exe**.
- **Linux** — Choose the **Linux** `.tar.gz` file. Extract it with permissions preserved. Open the extracted folder and run **JAM Dub Detective**. From a terminal in that folder, run `./"JAM Dub Detective"`.

Keep the launcher and the lowercase `app` folder together. To update, export any results you want to keep, close the app and extract the new download into a fresh folder. The new folder supplies its own defaults. Back up any edits to the old `app/assets/JAM Themes.json` before switching. Personal themes in `User Themes.json` carry over on the same account. Older combined theme libraries are left untouched and ignored. Import your original theme exports again if needed. Keep the old folder until you have checked that the new copy opens.

The manual is also available in `app/README.md`. The app uses the [MIT License with Commons Clause v1.0](LICENSE). Third-party components retain [their own licenses](THIRD-PARTY-NOTICES.txt).

## Troubleshooting

| Problem | What to try |
| --- | --- |
| No videos appear | Check the selected folder and file extensions. Nested links and junctions are skipped. Choose the real folder directly. |
| A language is unknown | Check the stream in your player. A missing language tag may appear as `und`. A separate subtitle needs a language in its filename. |
| Episodes are not compared | Put related episodes in the same folder with matching series names and distinct episode numbers. Check that the season and episode are in the filename. |
| A scan seems slow | Check that the drive is available. A single metadata read can take up to 45 seconds. A stalled folder or network drive can delay cancellation. |
| FFprobe is missing | Extract the complete package again, keeping `app` beside the launcher. On Linux, check that the launcher and `app/ffprobe` are executable. |
| A file could not be read | Select the error for details. Check permissions and try playing the file. Playlists and online streams are unsupported. |
| Export fails | Choose a writable folder and a filename ending in `.csv`. Close the report in your spreadsheet before replacing it. |
| A theme will not import | Choose a valid JAM Theme Builder JSON file. Each file, including the resulting personal collection, must fit within 16 MiB. Back up a damaged file before repairing it. |
| Themes are missing | Reopen **Color themes** after changing a file. To restore the shipped defaults, copy `app/assets/JAM Themes.json` from a fresh extraction after backing up any edits. The app does not recreate missing files automatically. If both files are missing, System Default and the toolbar light and dark modes still work. |
| A removal fails | Check that you can write to the named file and its folder. If another window changed the file, close and reopen **Color themes** before trying again. |
