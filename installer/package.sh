#!/usr/bin/env bash
# Builds dist/YargSongBrowser-<version>.zip: the Windows installer (double-click the .bat), the Linux installer
# (install.sh), the plugin in plugins/YargSongBrowser/ (its DLLs, name.txt and usage.txt, read by the installers), the
# license and notices, all in one YargSongBrowser-<version> folder. The installers are the same in the on-screen
# keyboard's repo.
# Build first: dotnet build src -c Release      (or pass the build output folder: installer/package.sh <folder>)
set -euo pipefail
cd "$(dirname "$0")/.."

build="${1:-src/bin/Release/netstandard2.1}"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/YargSongBrowser.csproj | head -n 1)"
[ -n "$version" ] || { echo "No <Version> in src/YargSongBrowser.csproj." >&2; exit 1; }
# Exactly these files: the plugin and the libraries it needs that YARG's Mono doesn't have. Nothing else from the
# build folder goes in.
dlls=(YargSongBrowser.dll SharpCompress.dll Microsoft.Bcl.AsyncInterfaces.dll System.Text.Encoding.CodePages.dll)
for dll in "${dlls[@]}"; do
    [ -f "$build/$dll" ] || { echo "No $dll in $build. Run: dotnet build src -c Release" >&2; exit 1; }
done

name="YargSongBrowser-$version"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
dir="$stage/$name"
plugin="$dir/plugins/YargSongBrowser"
mkdir -p "$plugin"
for dll in "${dlls[@]}"; do cp "$build/$dll" "$plugin/"; done
echo "YARG Song Browser" > "$plugin/name.txt"
echo "open Quickplay, then More Options → Download Songs." > "$plugin/usage.txt"
cp installer/install.sh installer/install.ps1 "installer/Install YARG Song Browser.bat" "$dir/"
cp LICENSE "$dir/LICENSE.txt"
cp THIRD_PARTY_NOTICES.md "$dir/THIRD_PARTY_NOTICES.txt"
cat > "$dir/README.txt" <<TXT
YARG Song Browser $version

Browse and download songs from Rhythmverse and Chorus Encore inside YARG: search both stores at once,
sort and filter, hear a 30-second preview, download with one button, and play the song right away
without a library rescan. Pick the store to browse under More Options (Orange).
Needs a nightly YARG from the YARC Launcher (the Song Browser page is built for nightly).

WINDOWS
  1. Close YARG.
  2. Double-click "Install YARG Song Browser.bat".
     It finds your YARG installs, asks which one if there are several, installs BepInEx 5.4.23.6
     there if it's missing, and copies the plugin. It offers an auto-reinstall (say yes, see below).
  3. Start YARG from the YARC Launcher as usual, open Quickplay, then More Options → Download Songs.

LINUX (native YARG; also YARG.exe under Wine/Proton)
  1. Close YARG.
  2. Open a terminal in this folder and run:   bash install.sh
     It needs unzip, and curl or wget.
  3. Start YARG from the new "YARG (with plugins) Nightly b####" app shortcut, not the launcher's
     Play button: on Linux BepInEx only loads when YARG starts through run_bepinex.sh, and the
     launcher doesn't do that. The shortcut also puts everything back if a YARG update removed it.
     Bazzite / SteamOS Game Mode: add that shortcut to Steam as a non-Steam game.

AFTER A YARG UPDATE
  A launcher update replaces the YARG folder, which removes BepInEx and every plugin (and their
  settings). The installer keeps a copy of each install's BepInEx\plugins and BepInEx\config.
  With the auto-reinstall on, it puts BepInEx, the Song Browser and that copy back by itself
  (Windows: a hidden watcher started at logon; Linux: a systemd user service). Otherwise, run the
  installer again. Your downloaded songs are outside the YARG folder and are never touched.
  The YARG On-Screen Keyboard comes with the same installer; installing both shares one
  auto-reinstall and one app shortcut.

REMOVE
  Windows: powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
  Linux:   bash install.sh --uninstall
  (Removes the Song Browser only: BepInEx, other plugins and your downloaded songs stay.)
  Just the auto-reinstall: -RemoveAutoReinstall (Windows) or --remove-auto-reinstall (Linux).

Log file: <YARG folder>/BepInEx/LogOutput.log
Settings: <YARG folder>/BepInEx/config/dev.yargsongbrowser.cfg (also in the page's menus)

Written with Claude (AI) for Crono141's own use; MIT licensed. See LICENSE.txt and THIRD_PARTY_NOTICES.txt.
TXT
# Windows line endings for the files people open in Notepad or that cmd.exe runs.
sed -i 's/$/\r/' "$dir/README.txt" "$dir/Install YARG Song Browser.bat"

mkdir -p dist
out="dist/$name.zip"
rm -f "$out"
python3 - "$stage" "$name" "$out" <<'PY'
import os, sys, zipfile
stage, name, out = sys.argv[1], sys.argv[2], sys.argv[3]
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for root, dirs, files in os.walk(os.path.join(stage, name)):
        dirs.sort()
        for f in sorted(files):
            path = os.path.join(root, f)
            info = zipfile.ZipInfo.from_file(path, os.path.relpath(path, stage))
            # Unix permissions, so install.sh is executable after unzip on Linux.
            info.external_attr = (0o755 if f.endswith(".sh") else 0o644) << 16
            info.compress_type = zipfile.ZIP_DEFLATED
            with open(path, "rb") as src:
                z.writestr(info, src.read())
PY
echo "Wrote $out"
