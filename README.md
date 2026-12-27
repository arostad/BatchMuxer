# BatchMuxer

<img src="src/BatchMuxer.App/Assets/BatchMuxer.png" width="180" align="left" alt="BatchMuxer">

BatchMuxer is a fast Windows desktop app (WinUI 3) that inspects, prunes, renames, reorders, and remuxes MKV tracks across whole season folders. It matches tracks by their properties and by rules instead of track numbers, so a season still muxes cleanly when one episode has an extra track that shifts every later track id.

App created by [Andy Rostad](https://github.com/arostad).  Released under the [MIT License](https://github.com/arostad/BatchMuxer/blob/main/LICENSE).

<br clear="all">

## Features

- Drop a season folder. Each episode is read from its own release subfolder, and the results go to a `MUXED` subfolder. Source files are never overwritten.
- Before (yellow) and After (red) panes show every track and what the rules will do to it.
- Default track rules:
  - Drop non-English subtitles, commentary audio and commentary subtitles, and all attachments.
  - Prefer SRT over HDMV PGS when an SRT of the same kind exists. Keep PGS when no SRT exists.
  - Standard English subtitles get no track name. SDH subtitles are named `SDH` and flagged hearing impaired.
  - Set the video language to English when it is `und` or `zxx`.
- Subtitle order: forced English, then standard English, then SDH English, then custom-rule tracks. The forced and SDH name patterns are always applied.
- Custom track rules keep named tracks such as `Notes About Nothing` and keep their names.
- Original language flag: off, match the first audio track's language, or a language you choose.
- Chapters on or off. Global tags are never kept, and the container title is cleared by default.
- Output names follow `Show (Year) SxxEyy - tag.mkv`, for example `Seinfeld (1989) S03E01 - 4k.mkv`.
- Writes `Release Info.txt` in the season output folder, with one input release folder name per line in episode order.
- System, Light, and Dark theme choice.

## Requirements

- Windows 10 version 2004 (build 19041) or later, or Windows 11, x64.
- [MKVToolNix](https://mkvtoolnix.download/) (`mkvmerge.exe`). BatchMuxer looks on `PATH` and in `C:\Program Files\MKVToolNix`, or you can point it at another copy.

## Build

Requires the .NET 10 SDK.

```powershell
dotnet build BatchMuxer.sln -c Release -p:Platform=x64
dotnet test BatchMuxer.sln -c Release -p:Platform=x64
```

## Status

Early scaffold. The rule engine and its tests are in place. Running a full season mux from the UI is not wired up yet.

## Layout

- `src/BatchMuxer.Core`: probe models, rules, track planner, output naming, `Release Info.txt`, and the `mkvmerge` runner.
- `src/BatchMuxer.App`: the WinUI 3 app.
- `tests/BatchMuxer.Core.Tests`: xUnit tests built on sanitized before/after captures of four episodes.
