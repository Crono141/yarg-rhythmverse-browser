# Installing YARG Song Browser

The plugin runs inside YARG through **BepInEx 5** (the Mono build, not IL2CPP). YARG itself isn't changed: BepInEx sits next to it in the install folder and loads the plugin at startup.

**Nightly is the main target**: the Song Browser page needs a nightly YARG (tested on b4509). The rest of the plugin also loads on stable v0.15.0.

**Use the installers in the release zip** (README.md, "Install"): `Install YARG Song Browser.bat` on Windows, `bash install.sh` on Linux. They do everything below, keep a copy of your plugins and settings, and can put it all back after a YARG update. The steps below are the same thing by hand, for when the installers can't be used.

## 1. Find the YARG install folder

The YARC Launcher keeps each YARG version in `<download location>/YARG Installs/<id>/installation`, with the version name in `<id>/tag.txt` (nightlies look like `b4507`, stable versions like `v0.15.0`).

| OS | Default location |
|---|---|
| Linux | `~/.local/share/YARC/YARG Installs/<id>/installation` (sometimes `~/.config/YARC/...`) |
| Windows | `%LOCALAPPDATA%\YARC\YARG Installs\<id>\installation` |

If it isn't there, the launcher's install folder was changed (the launcher shows it in Settings): it's `downloadLocation` in the launcher's `settings.json`, in `~/.config/in.yarg.launcher` on Linux and `%APPDATA%\in.yarg.launcher` on Windows. The Flatpak launcher keeps everything under `~/.var/app/in.yarg.launcher` (installs in `data/YARC`, settings in `config/in.yarg.launcher`). Older launchers kept `download_location` in `YARC/Launcher/settings.json`. On Linux, list the installs and their versions with:

```bash
for d in ~/.local/share/YARC/"YARG Installs"/*/; do echo "$(cat "$d/tag.txt" 2>/dev/null)  $d"; done
```

The folder you want holds `YARG.x86_64` (Linux) or `YARG.exe` (Windows). Below it's called the YARG folder.

## 2. Install BepInEx 5 (once per YARG install)

Use BepInEx **5.4.23.6**, the version YargNetplay pins and tests on YARG. Releases: <https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6>.

### Linux (native YARG, CachyOS, Bazzite and others)

Run these from the YARG folder:

```bash
cd "$HOME/.local/share/YARC/YARG Installs/<id>/installation"
```

```bash
curl -fLO https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_linux_x64_5.4.23.6.zip
```

```bash
echo "f8ac87a97fb1ef85451c04ace1fddb7dd7eb0b079c179b989d6bc462c98bd365  BepInEx_linux_x64_5.4.23.6.zip" | sha256sum -c
```

```bash
unzip -o BepInEx_linux_x64_5.4.23.6.zip && rm BepInEx_linux_x64_5.4.23.6.zip
```

This adds `BepInEx/`, `run_bepinex.sh` and `libdoorstop.so`. Point `run_bepinex.sh` at YARG and make both executable:

```bash
sed -i 's/^executable_name=.*/executable_name="YARG.x86_64"/' run_bepinex.sh && chmod +x run_bepinex.sh YARG.x86_64
```

**On Linux, BepInEx only loads when YARG is started through `run_bepinex.sh`.** The YARC Launcher's Play button starts YARG without it. Start YARG once this way so BepInEx creates its folders, then quit:

```bash
./run_bepinex.sh
```

`BepInEx/plugins/`, `BepInEx/config/` and `BepInEx/LogOutput.log` should now exist.

Optional, a menu entry that starts YARG with BepInEx (adjust the path):

```bash
cat > ~/.local/share/applications/yarg-bepinex.desktop <<EOF
[Desktop Entry]
Type=Application
Name=YARG (BepInEx)
Exec="$PWD/run_bepinex.sh"
Path=$PWD
Icon=applications-games
Terminal=false
Categories=Game;
EOF
```

On Bazzite or SteamOS Game Mode, add `run_bepinex.sh` to Steam as a non-Steam game instead, so it starts from Game Mode.

### YARG.exe under Wine or Proton

Use the Windows steps below, then start YARG with `WINEDLLOVERRIDES="winhttp=n,b"` (Steam or Lutris launch options: `WINEDLLOVERRIDES="winhttp=n,b" %command%`), so Wine loads BepInEx's `winhttp.dll`.

### Windows

1. Download `BepInEx_win_x64_5.4.23.6.zip` from the release page above. Its SHA-256 is `6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755` (check with `Get-FileHash .\BepInEx_win_x64_5.4.23.6.zip`).
2. Extract it into the YARG folder, so `winhttp.dll` and `BepInEx\` sit next to `YARG.exe`.
3. Start YARG once (the launcher's Play button works on Windows), then quit. `BepInEx\plugins\` should now exist.

### Seeing the log

The log is `BepInEx/LogOutput.log` in the YARG folder, rewritten at each start. To also get a live console window, set this in `BepInEx/config/BepInEx.cfg`:

```ini
[Logging.Console]
Enabled = true
```

## 3. Install the plugin

Copy the four DLLs from the release zip's `plugin/` folder (or from a build, next section) to:

```
<YARG folder>/BepInEx/plugins/YargSongBrowser/
```

They are `YargSongBrowser.dll`, `SharpCompress.dll`, `Microsoft.Bcl.AsyncInterfaces.dll` and `System.Text.Encoding.CodePages.dll` (the last three unpack downloads).

**Optional:** the plugin uses an external CON converter, `RbCon2Yarg.dll`, if one is in the same folder. It isn't part of this project and isn't provided. Without it, Rock Band CONs are stored as they are, and YARG rejects some of them at scan time ("Mogg file uses unsupported encryption"). The plugin's BepInEx log says whether it found one, the first time a download folder opens.

Setting `YargInstallDir` in `local.props` makes every build copy it there.

## 4. Build from source

Needs the .NET SDK 8 or newer:

- CachyOS / Arch: `sudo pacman -S dotnet-sdk`
- Bazzite (immutable): install into your home folder with Microsoft's `dotnet-install.sh --channel 8.0`, or build inside a distrobox
- Windows: the .NET SDK installer from Microsoft

Then, in this repository:

```bash
cp local.props.example local.props
```

Edit `local.props`: set `YargManagedDir` to `<YARG folder>/YARG_Data/Managed` (a full path, no `~`), and optionally `YargInstallDir` to the YARG folder. Then:

```bash
dotnet build src -c Release
```

The DLL is `src/bin/Release/netstandard2.1/YargSongBrowser.dll`. The build downloads BepInEx's reference assemblies from `nuget.bepinex.dev`. To build without that, set `BepInExCoreDir` in `local.props` to `<YARG folder>/BepInEx/core`.

To check that a YARG version still has everything the plugin uses, without starting it:

```bash
dotnet run --project tools/HookAudit -- "<YARG folder>/YARG_Data/Managed"
```

## 5. Check that it works

Start YARG (on Linux through `run_bepinex.sh`), wait for the main menu, then look in `BepInEx/LogOutput.log`:

```bash
grep "YARG Song Browser" BepInEx/LogOutput.log
```

Expected, with your own numbers and paths:

```
[Info   :YARG Song Browser] YARG Song Browser 1.0.0 loaded.
[Info   :YARG Song Browser] YARG version: b4509
[Info   :YARG Song Browser] Hook check: all 118 YARG targets found.
[Info   :YARG Song Browser] SongContainer.Count: 1234 songs in the library.
[Info   :YARG Song Browser] YARG data folder: /home/you/.config/unity3d/YARC/YARG/release
[Info   :YARG Song Browser] Song folders (1): /home/you/Songs
```

After a rescan in YARG's music library, a `Library changed: ...` line shows the new count. If the hook check lists missing targets, send the log: those are the YARG internals that moved in this version.

## After a YARG update

The YARC Launcher replaces the whole YARG folder when it updates YARG, which **removes BepInEx, the plugin and every plugin's settings**. Repeat steps 2 and 3 for the new install (the folder `<id>` may change too), or let the installers' automatic reinstall do it (README.md, "After a YARG update").

## Uninstall

With the installers: `install.ps1 -Uninstall` (Windows) or `bash install.sh --uninstall` (Linux). By hand:

- The plugin: delete `BepInEx/plugins/YargSongBrowser/`.
- BepInEx too, on Linux: delete `BepInEx/`, `run_bepinex.sh`, `libdoorstop.so` and `changelog.txt` from the YARG folder. On Windows: `BepInEx\`, `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and `changelog.txt`. Or let the launcher reinstall YARG.
