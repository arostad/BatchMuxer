# BatchMuxer

<img src="src/BatchMuxer.App/Assets/BatchMuxer.png" width="180" align="left" alt="BatchMuxer">

Inspect, prune, rename, and remux MKV tracks across television season folders.

BatchMuxer drops unwanted languages, commentary, and attachments, then names and flags your subtitle tracks consistently. It reads show and episode numbers from messy release names and turns them into clean, standardized file and folder names, ready for your media server of choice, all in one pass. Every change is lossless, powered by MKVToolNix.

BatchMuxer is a Windows desktop app built with WinUI 3. It matches tracks by their properties and by rules instead of track numbers, so a season still muxes correctly when one episode has an extra track.

App created by [Andy Rostad](https://github.com/arostad).  Released under the [MIT License](https://github.com/arostad/BatchMuxer/blob/main/LICENSE).<br clear="all">

## Features

### Seasons and Output Files

- Drop or pick a season folder. BatchMuxer reads MKV files from each episode's release subfolder, or directly from the season folder if there are no such subfolders. You can select multiple episodes and include or exclude them as a group.
- By default, output goes to a `MUXED` folder next to the season folder, organized into show and season subfolders. You can choose another output folder. Source files are left unchanged.
- The show's premiere year comes from IMDb. You can pick another IMDb match or enter the year yourself.
- Files are named `Show (Year) SxxEyy - tag.mkv`, for example `Seinfeld (1989) S03E01 - 4k.mkv`. Double episodes use names such as `S03E17&E18`. The resolution tag comes from the video's actual dimensions.
- `Release Info.txt` in each output season folder lists the original release folder or file names in episode order.

### Tracks

- By default, BatchMuxer drops non-English subtitles, commentary audio and subtitles, and all attachments. You can change the subtitle languages to keep and turn these rules off.
- SRT subtitles are preferred over HDMV PGS subtitles of the same kind. PGS is kept when there is no matching SRT.
- English subtitles are ordered as Forced, standard, then SDH, followed by tracks kept by custom rules. Editable regular expressions identify Forced and SDH tracks from their names, and they always apply.
  - Forced tracks are named `Forced` and get the forced flag.
  - Standard tracks have no track name.
  - SDH tracks are named `SDH` and get the hearing-impaired flag.
  - You can change the default name for each of these three kinds in Settings.
- Custom rules keep subtitle tracks by exact name or regular expression, such as `Notes About Nothing`, and preserve their names.
- Video tracks with an undefined language (`und` or `zxx`) are set to English. You can choose a different default.
- Text subtitles tagged `und`, `zxx`, or with no language are checked from a sample of their text. If the text is English, they are treated as English and the usual subtitle rules apply. Image subtitles and audio tagged `und` are treated as English only when the track name says English. The Before pane says why, and one summary dialog lists the changes when the season loads.
- The original-language flag can follow the first kept audio track, use a language you choose, or be turned off.
- Chapters can be kept or dropped. Global and track tags are removed, and the container title is cleared, unless you turn those options off.

### Before and After

- The yellow Before pane shows the original tracks, and the red After pane shows the planned output with changes highlighted.
- Use the Before pane checkboxes to keep or drop individual tracks, and rename tracks in the After pane.

### Job Queue

- BatchMuxer runs three mux jobs at a time by default. You can set this to between one and four in **Settings → General**.
- The queue and status bar show job progress. Windows notifications report warnings and errors.
- Successful jobs clear automatically when the app closes. Warnings and errors remain across restarts until you clear them.
- Select multiple jobs to clear them together. **View Log** shows the selected job's `mkvmerge` command and output.
- An optional mux history log records finished jobs. Timestamps can use 12-hour or 24-hour time.
- Right-click a job and choose **Send back to Multiplexer** to put that episode back on the Multiplexer so you can change it and queue it again. The item is unavailable while that episode is still loaded. Queued jobs keep the settings they had when they were queued, even if you clear the inputs or load another season.

### Appearance and Updates

- Choose the System, Light, or Dark theme. Theme changes apply while the app is running.
- The in-app updater checks for new versions at launch or when you select **Check for updates** in About. It downloads the matching installer or portable update from GitHub and verifies its SHA-256 before installing.

## Download

Both downloads are digitally signed. SHA-256 checksums are included with the [latest release](https://github.com/arostad/BatchMuxer/releases/latest).

- **Installer.** Get the `BatchMuxer-Installer-v<version>.exe` file from the [latest release](https://github.com/arostad/BatchMuxer/releases/latest). It installs for the current Windows user without administrator rights.
- **Portable.** Download [BatchMuxer-Portable.exe](https://github.com/arostad/BatchMuxer/releases/download/latest/BatchMuxer-Portable.exe) to run BatchMuxer without installing it.

If you're on 1.2.1, download 1.2.2 manually once. 1.2.1 can't update itself in the app.

## Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11, x64.
- [MKVToolNix](https://mkvtoolnix.download/) (`mkvmerge.exe`), installed separately. BatchMuxer looks on `PATH` and in `C:\Program Files\MKVToolNix`, or you can point it at another copy.

## Privacy & Updates

When update checks are enabled, BatchMuxer fetches `version.txt` from `batchmuxer-update-pings.dataspike.workers.dev` (falling back to GitHub Releases if the update server is unreachable):

- Each counted update check adds to a daily count by country and region only.
- The app asks to be counted at most once per day. Its later checks that day still look for updates but are not counted.
- The IP address and User-Agent are never stored.
- To limit repeat counting, the server turns the request's IP address into a one-way scrambled code with a key that changes every day. It keeps that code for up to one day, then deletes it.
- One internet address can add at most 20 counted checks per day.
- No identifiers, cookies, or telemetry are used.
- The automatic check can be turned off in the installer and in the About window.
- If the update server can't be reached, the app asks GitHub for version.txt instead.
- Cloudflare or GitHub sees the IP address during the connection, as with any web request.
- Update files download from GitHub only after the user chooses to update.
- You can opt out in the installer, the **About** dialog, or **Settings → General** (or set `BATCHMUXER_SKIP_UPDATE_PING=1` for automated runs).

## Credits

Multiplexing by [MKVToolNix](https://mkvtoolnix.download/) by Moritz Bunkus (GPL v2), installed separately.

## Build

Requires the .NET 10 SDK.

```powershell
dotnet build BatchMuxer.sln -c Release -p:Platform=x64
dotnet test BatchMuxer.sln -c Release -p:Platform=x64
```

## Layout

- `src/BatchMuxer.Core`: probe models, rules, track planner, job queue logic, output naming, `Release Info.txt`, updater rules, and the `mkvmerge` runner.
- `src/BatchMuxer.App`: the WinUI 3 app.
- `tests/BatchMuxer.Core.Tests`: xUnit tests.
