# Third-party notices

Code in this repository that started from another project's code is listed here, with that project's license. Each such file also names its source in a header comment. Update this file in the same commit that adds such code.

## YARG-Setlist-Bridge

<https://github.com/d4g/YARG-Setlist-Bridge>, released into the public domain under the Unlicense. No notice is required; credited anyway.

Used in:

- `src/YargSongBrowser.csproj`, `Directory.Build.props`, `local.props.example`: building against an installed YARG's assemblies through a git-ignored `local.props`, and the deploy step.
- `src/Game/YargProbe.cs`: keeping YARG-facing calls in `NoInlining` methods so a renamed YARG member fails at a catchable call site.

## YargNetplay

<https://github.com/Johnnycyan/YargNetplay>, MIT license.

Used in:

- `src/UI/Library/SongBrowserMenu.cs` (idea from `src/UI/OnlinePage.cs`): registering a cloned YARG page with `MenuManager` under its own menu id.
- `src/UI/ProfilesTemplate.cs`: finding the Profiles page's parts over both of its layouts (now used by the menu dump only).
- `src/UI/MenuEntry.cs` (from `src/UI/MainMenuButton.cs`): the main-menu entry cloned from Quickplay.
- `src/UI/HierarchyDump.cs`, `src/UI/Notify.cs`: the menu dump and safe toasts.
- `src/Game/DownloadLibrary.cs` (from `src/Game/ReceivedLibrary.cs`): adding songs to YARG's library without a rescan, with a prefix on `SongSorting.SortEntries` and a re-sort deferred to `MusicLibraryMenu.OnEnable`.
- `installer/install.ps1` (from `installer/install.ps1`) and `installer/install.sh` (from `installer/install.sh`): finding the YARC Launcher's installs, the pinned and checksum-verified BepInEx download, the Linux app shortcut, and the auto-reinstall (a scheduled task running a `FileSystemWatcher` on Windows, systemd user units on Linux). `installer/Install YARG Song Browser.bat` follows its `.bat`.

```
MIT License

Copyright (c) 2026 Johnnycyan

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## YARGLE

<https://github.com/djrobson5/YARGLE>, MIT license.

Used in `src/Sources/Rhythmverse/RhythmverseParser.cs` (and the client's request headers and list-vs-search rule in `RhythmverseClient.cs`, and the download-page fallback in `RhythmverseDownloader.cs`): the lenient response envelope, per-field coercion, and which fields to read from the song versus the file, adapted from YARGLE's `src-tauri/src/rhythmverse.rs`.

```
MIT License

Copyright (c) 2026 djrobson5

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Store icons

`src/Resources/StoreIcons/rhythmverse.png` is the infinity mark cut from Rhythmverse's logo (rhythmverse.co, `assets/media/logos/rhythmverse_logo_white_h.png`), and `encore.png` is Chorus Encore's site icon (enchor.us, `favicon.webp`), both scaled to 64x64. They belong to their sites and are used only to show which site a song comes from. This plugin isn't affiliated with or endorsed by either site.

## Shipped with the plugin

These libraries' DLLs are distributed next to `YargSongBrowser.dll` (Phase 2: unpacking downloads).

### SharpCompress 0.50.12

<https://github.com/adamhathcock/sharpcompress>, MIT license. Unpacks zip, 7z and rar downloads (`src/Downloads/Installer.cs`).

```
The MIT License (MIT)

Copyright (c) 2014  Adam Hathcock

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

### Microsoft.Bcl.AsyncInterfaces 8.0.0 and System.Text.Encoding.CodePages 8.0.0

<https://github.com/dotnet/runtime>, MIT license. Dependencies of SharpCompress. Their packages also carry the .NET runtime's `THIRD-PARTY-NOTICES.TXT`.

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Downloaded at the player's request (not in the zip)

When the player chooses **Set Up Music Videos**, the plugin downloads these into `YargPlugins/tools/video` (src/Downloads/VideoTools.cs). None of their code is in the plugin or its zip; each keeps its own license:

- uv (https://github.com/astral-sh/uv): MIT or Apache-2.0. Python from uv's builds of python-build-standalone: Python Software Foundation License.
- chvideo (https://github.com/shrunbr/chvideo, installed from Crono141's fork): MIT. Its dependencies from PyPI, including numpy and scipy (BSD-3-Clause), yt-dlp (Unlicense), deno (MIT), psutil (BSD-3-Clause) and rapidfuzz (MIT).
- FFmpeg (https://ffmpeg.org), only when the system has no FFmpeg that encodes VP8: BtbN's LGPL builds (https://github.com/BtbN/FFmpeg-Builds), LGPL-2.1-or-later, with libvpx (BSD-3-Clause).

