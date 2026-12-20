#!/usr/bin/env bash
# YARG Song Browser installer for Linux: installs BepInEx 5 (if needed) and the Song Browser plugin from this folder
# into YARG.
# Run: bash install.sh [<YARG folder>]        Run it again any time to update the plugin.
#      bash install.sh --remove-auto-reinstall
#      bash install.sh --uninstall [<YARG folder>]
#
# Native Linux YARG: the YARC Launcher's Play button starts YARG without BepInEx (only run_bepinex.sh loads it), so
# this adds a "YARG (Song Browser)" app shortcut. The shortcut also puts BepInEx and your plugins back first if a YARG
# update removed them, and saves a copy of your plugins and their settings after you quit.
# YARG.exe under Wine/Proton: installs the Windows BepInEx; Wine must load its winhttp.dll (see the message at the end).
#
# A YARC Launcher update replaces the YARG folder, which removes BepInEx and every plugin. The installer can set up an
# auto-reinstall: a copy of this installer in ~/.local/share/YargSongBrowser, run with --auto by a systemd user path
# unit when the launcher changes an install, and every 30 minutes. It restores BepInEx, the Song Browser, and the
# copy it keeps of each install's BepInEx/plugins and BepInEx/config (other plugins, such as the on-screen keyboard,
# and all their settings).
#
# Adapted from YargNetplay's installer/install.sh (https://github.com/Johnnycyan/YargNetplay, MIT, Copyright (c) 2026
# Johnnycyan): finding launcher installs, the pinned BepInEx download, the shortcut and the systemd auto-reinstall.
set -euo pipefail

BEPINEX_VERSION="5.4.23.6"
BASE_URL="https://github.com/BepInEx/BepInEx/releases/download/v$BEPINEX_VERSION"
# Pinned and checksum-verified; this is the version the plugin is tested with.
LINUX_ZIP="BepInEx_linux_x64_$BEPINEX_VERSION.zip"
LINUX_SHA256="f8ac87a97fb1ef85451c04ace1fddb7dd7eb0b079c179b989d6bc462c98bd365"
WIN_ZIP="BepInEx_win_x64_$BEPINEX_VERSION.zip"
WIN_SHA256="6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755"

PLUGIN=YargSongBrowser
NAME="YARG Song Browser"

step() { printf '\n\033[36m%s\033[0m\n' "$*"; }
fail() { printf '\n\033[31m%s\033[0m\n' "$*" >&2; exit 1; }
warn() { printf '\033[33m%s\033[0m\n' "$*"; }
# Asks on the terminal; with no terminal (run from a file manager or a script), takes the default answer.
ask() { if ( : < /dev/tty ) 2>/dev/null; then read -r -p "$1" "$2" < /dev/tty; else printf -v "$2" ''; fi; }

# The installer's own folder: its copy of this script and the plugin, the BepInEx download, the snapshots of each
# install's plugins and settings, and the auto-reinstall's list and log.
DATA_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/YargSongBrowser"
KEEP_DIR="$DATA_DIR/installer"           # install.sh + plugin/ (what a reinstall copies)
CACHE_DIR="$DATA_DIR/cache"
SNAP_DIR="$DATA_DIR/snapshots"           # one folder per install: plugins/ and config/
WATCH_LIST="$DATA_DIR/auto-reinstall.txt"
LOG_FILE="$DATA_DIR/auto-reinstall.log"
UNIT_DIR="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"
UNIT=yarg-song-browser-reinstall
APPS_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SOURCE_PLUGIN="$HERE/plugin"             # the plugin's DLLs, next to this script in the release zip

MODE=install
case "${1:-}" in
    --auto) MODE=auto; shift ;;
    --play) MODE=play; shift ;;
    --remove-auto-reinstall) MODE=remove; shift ;;
    --uninstall) MODE=uninstall; shift ;;
esac

command -v unzip >/dev/null || fail "This installer needs 'unzip'. Install it with your package manager and run it again."
command -v sha256sum >/dev/null || fail "This installer needs 'sha256sum' (coreutils)."
if command -v curl >/dev/null; then download() { curl -fsSL "$1" -o "$2"; }
elif command -v wget >/dev/null; then download() { wget -q "$1" -O "$2"; }
else fail "This installer needs curl or wget."; fi

# ------------------------------------------------------------ find YARG

# The native Linux player, or YARG.exe for the Windows build under Wine/Proton.
game_kind() {
    if [ -f "$1/YARG.x86_64" ] || [ -f "$1/YARG" ]; then echo native
    elif [ -f "$1/YARG.exe" ]; then echo windows
    else echo none; fi
}

# The YARC Launcher keeps each version in "<download location>/YARG Installs/<id>/installation", with the version
# name in "<id>/tag.txt". The download location defaults to ~/.local/share/YARC and is saved as "downloadLocation" in
# the launcher's settings.json, in ~/.config/in.yarg.launcher (the Flatpak keeps both under ~/.var/app/in.yarg.launcher).
# Older launchers kept "download_location" in YARC/Launcher/settings.json.
LAUNCHER_ID=in.yarg.launcher
launcher_roots() {
    local data="${XDG_DATA_HOME:-$HOME/.local/share}" config="${XDG_CONFIG_HOME:-$HOME/.config}"
    local flatpak="$HOME/.var/app/$LAUNCHER_ID" settings
    for settings in "$config/$LAUNCHER_ID/settings.json" "$flatpak/config/$LAUNCHER_ID/settings.json" \
                    "$data/YARC/Launcher/settings.json" "$config/YARC/Launcher/settings.json"; do
        [ -f "$settings" ] && sed -n 's/.*"download\(Location\|_location\)" *: *"\([^"]*\)".*/\2/p' "$settings"
    done
    printf '%s\n' "$data/YARC" "$flatpak/data/YARC" "$config/YARC" "$HOME/YARC"
}

# Every YARG version under a download location, a "YARG Installs" folder, an install's "<id>" folder or a YARG folder.
installs_under() {
    local path="${1%/}" dir
    if [ "$(game_kind "$path")" != none ]; then echo "$path"; return; fi
    for dir in "$path/installation" "$path"/*/installation "$path/YARG Installs"/*/installation; do
        [ -d "$dir" ] && [ "$(game_kind "$dir")" != none ] && echo "$dir"
    done
    return 0
}

find_installs() {
    local root
    launcher_roots | awk 'NF && !seen[$0]++' | while IFS= read -r root; do
        [ -n "$root" ] && installs_under "$root"
    done | awk '!seen[$0]++'
}

# When the launcher's settings point nowhere useful: any "YARG Installs" folder in the home folder or on other drives.
search_installs() {
    local where=("$HOME") root
    local user="${USER:-$(id -un)}"
    for root in /run/media/"$user" /media/"$user" /mnt; do [ -d "$root" ] && where+=("$root"); done
    find "${where[@]}" -maxdepth 6 \( -name .cache -o -path "$HOME/.local/share/Trash" \) -prune -o \
        -type d -name "YARG Installs" -print 2>/dev/null | while IFS= read -r root; do installs_under "$root"; done | awk '!seen[$0]++'
}

tag_of() { cat "$(dirname "$1")/tag.txt" 2>/dev/null | tr -d '[:space:]' || true; }

label() {
    local tag
    tag="$(tag_of "$1")"
    case "$tag" in b[0-9]*) echo "Nightly $tag" ;; v[0-9]*) echo "Stable $tag" ;; "") echo "YARG $(basename "$(dirname "$1")")" ;; *) echo "YARG $tag" ;; esac
}

is_launcher_install() { [ -n "$(tag_of "$1")" ]; }

# One snapshot folder per install, named after the launcher's install id (stable across YARG updates).
snap_of() { echo "$SNAP_DIR/$(basename "$(dirname "$1")")"; }

# ------------------------------------------------------------ BepInEx (pinned, kept in the cache)

fetch() { # zip name, sha256 -> path of the verified zip
    local zip="$CACHE_DIR/$1"
    mkdir -p "$CACHE_DIR"
    if [ -f "$zip" ] && echo "$2  $zip" | sha256sum -c - >/dev/null 2>&1; then echo "$zip"; return; fi
    step "Downloading BepInEx $BEPINEX_VERSION ($1)..." >&2
    download "$BASE_URL/$1" "$zip" || { rm -f "$zip"; fail "Couldn't download BepInEx."; }
    echo "$2  $zip" | sha256sum -c - >/dev/null 2>&1 || {
        rm -f "$zip"
        fail "The BepInEx download didn't match its published checksum, so it wasn't installed. Try again later."
    }
    echo "$zip"
}

bepinex_installed() { # folder
    [ -f "$1/BepInEx/core/BepInEx.Preloader.dll" ] || return 1
    case "$(game_kind "$1")" in
        native) [ -f "$1/run_bepinex.sh" ] ;;
        windows) [ -f "$1/winhttp.dll" ] ;;
        *) return 1 ;;
    esac
}

plugin_installed() { bepinex_installed "$1" && [ -f "$1/BepInEx/plugins/$PLUGIN/$PLUGIN.dll" ]; }

# Points run_bepinex.sh (which starts the game with BepInEx loaded) at YARG.
set_executable() { # folder
    local script="$1/run_bepinex.sh" exe=YARG.x86_64
    [ -f "$1/$exe" ] || exe=YARG
    sed "s/^executable_name=.*/executable_name=\"$exe\"/" "$script" > "$script.tmp"
    mv -f "$script.tmp" "$script"
    chmod +x "$script" "$1/$exe"
}

# ------------------------------------------------------------ install

# The plugin files to install: the release zip's plugin/ folder, or the kept copy when run from there.
plugin_source() {
    if [ -f "$SOURCE_PLUGIN/$PLUGIN.dll" ]; then echo "$SOURCE_PLUGIN"
    elif [ -f "$KEEP_DIR/plugin/$PLUGIN.dll" ]; then echo "$KEEP_DIR/plugin"
    else fail "$PLUGIN.dll isn't in a plugin folder next to this script. Unzip the whole release first."; fi
}

# Keeps this script and the plugin, for the shortcut and the auto-reinstall to use after the release zip is gone.
keep_copy() {
    local src
    src="$(plugin_source)"
    mkdir -p "$KEEP_DIR/plugin"
    [ "$HERE" = "$KEEP_DIR" ] && return 0
    cp -f "${BASH_SOURCE[0]}" "$KEEP_DIR/install.sh"
    rm -f "$KEEP_DIR/plugin/"*.dll
    cp -f "$src/"*.dll "$KEEP_DIR/plugin/"
}

# Saves the install's BepInEx/plugins and BepInEx/config, so a reinstall brings back every plugin and its settings.
snapshot() { # folder
    local t="$1" snap
    bepinex_installed "$t" || return 0
    snap="$(snap_of "$t")"
    mkdir -p "$snap.new"
    [ -d "$t/BepInEx/plugins" ] && cp -a "$t/BepInEx/plugins" "$snap.new/plugins"
    [ -d "$t/BepInEx/config" ] && cp -a "$t/BepInEx/config" "$snap.new/config"
    rm -rf "$snap"
    mv "$snap.new" "$snap"
}

shortcut() { # folder
    local t="$1" id file
    id="$(basename "$(dirname "$t")")"
    file="$APPS_DIR/yarg-song-browser-$id.desktop"
    mkdir -p "$APPS_DIR"
    cat > "$file" <<EOF
[Desktop Entry]
Type=Application
Name=YARG (Song Browser) $(label "$t")
Comment=YARG with BepInEx and the Song Browser; puts them back first if a YARG update removed them
Exec=bash "$KEEP_DIR/install.sh" --play "$t"
Path=$t
Icon=$t/YARG_Data/Resources/UnityPlayer.png
Terminal=false
Categories=Game;
EOF
    echo "  Added the app shortcut \"YARG (Song Browser) $(label "$t")\"."
}

# The plugin's files, listed in installed-files.txt in its folder: files an older version installed that this one no
# longer ships are removed; files the installer didn't put there (copied by hand) are left alone.
MANIFEST=installed-files.txt
copy_plugin() { # source folder, plugin folder
    local src="$1" dir="$2" name
    mkdir -p "$dir"
    if [ -f "$dir/$MANIFEST" ]; then
        while IFS= read -r name; do
            case "$name" in ""|*/*) continue ;; esac
            [ -f "$src/$name" ] || rm -f "$dir/$name"
        done < "$dir/$MANIFEST"
    fi
    cp -f "$src/"*.dll "$dir/"
    (cd "$src" && for name in *.dll; do echo "$name"; done) > "$dir/$MANIFEST"
}

# App shortcuts for installs the launcher has since deleted (a removed YARG version).
remove_stale_shortcuts() {
    local file path
    for file in "$APPS_DIR"/yarg-song-browser-*.desktop; do
        [ -f "$file" ] || continue
        path="$(sed -n 's/^Path=//p' "$file" | head -n 1)"
        [ -n "$path" ] && [ ! -d "$(dirname "$path")" ] && rm -f "$file"
    done
    return 0
}

wine_note=0
native_note=0
install_into() { # folder
    local t="$1" kind src snap fresh=0
    kind="$(game_kind "$t")"
    src="$(plugin_source)"
    step "Installing into $(label "$t"): $t"

    local zip
    if bepinex_installed "$t"; then
        echo "  BepInEx is already installed."
    elif [ "$kind" = native ]; then
        fresh=1
        zip="$(fetch "$LINUX_ZIP" "$LINUX_SHA256")"
        unzip -oq "$zip" -d "$t"
        echo "  Installed BepInEx $BEPINEX_VERSION."
    else
        fresh=1
        zip="$(fetch "$WIN_ZIP" "$WIN_SHA256")"
        unzip -oq "$zip" -d "$t"
        echo "  Installed BepInEx $BEPINEX_VERSION (Windows build, for Wine/Proton)."
    fi
    [ "$kind" = native ] && set_executable "$t"

    # BepInEx had to be installed: a YARG update removed it, and with it every plugin and setting. Put back the copy
    # saved from this install (the Song Browser itself is copied again below, so the newest one wins).
    snap="$(snap_of "$t")"
    if [ "$fresh" = 1 ] && [ -d "$snap" ]; then
        mkdir -p "$t/BepInEx"
        [ -d "$snap/plugins" ] && cp -a "$snap/plugins" "$t/BepInEx/"
        [ -d "$snap/config" ] && cp -a "$snap/config" "$t/BepInEx/"
        echo "  Restored your plugins and their settings from the copy saved before the update."
    fi

    copy_plugin "$src" "$t/BepInEx/plugins/$PLUGIN"
    echo "  Installed $NAME."

    if [ "$kind" = native ]; then shortcut "$t"; native_note=1; else wine_note=1; fi
}

# ------------------------------------------------------------ auto-reinstall (systemd user units)

watched_folders() { [ -f "$WATCH_LIST" ] && grep -v '^[[:space:]]*$' "$WATCH_LIST" || true; }
unit_path() { printf %s "$1" | sed 's/%/%%/g'; }  # systemd unit files take spaces as they are; % starts a specifier

add_watched() { # folders
    mkdir -p "$DATA_DIR"
    { watched_folders; printf '%s\n' "$@"; } | awk '!seen[$0]++' | while IFS= read -r dir; do
        [ -d "$(dirname "$dir")" ] && echo "$dir"
    done > "$WATCH_LIST.tmp"
    mv -f "$WATCH_LIST.tmp" "$WATCH_LIST"
}

enable_auto() {
    command -v systemctl >/dev/null && systemctl --user show-environment >/dev/null 2>&1 || return 1
    mkdir -p "$UNIT_DIR"
    cat > "$UNIT_DIR/$UNIT.service" <<EOF
[Unit]
Description=Put BepInEx and YARG plugins back after a YARG update (YARG Song Browser)

[Service]
Type=oneshot
ExecStart=/bin/bash "$(unit_path "$KEEP_DIR/install.sh")" --auto
EOF
    # Started when the launcher changes the folder holding an install ("YARG Installs/<id>", which gets a new tag.txt
    # and installation folder on every update), and every 30 minutes and at login in case a change was missed.
    {
        printf '[Unit]\nDescription=Watch YARG installs for updates (YARG Song Browser)\n\n[Path]\n'
        watched_folders | while IFS= read -r dir; do
            echo "PathModified=$(unit_path "$(dirname "$dir")")"
            echo "PathChanged=$(unit_path "$(dirname "$dir")/tag.txt")"
        done
        printf 'Unit=%s.service\n\n[Install]\nWantedBy=default.target\n' "$UNIT"
    } > "$UNIT_DIR/$UNIT.path"
    cat > "$UNIT_DIR/$UNIT.timer" <<EOF
[Unit]
Description=Check YARG installs for missing plugins (YARG Song Browser)

[Timer]
OnStartupSec=1min
OnUnitActiveSec=30min
Unit=$UNIT.service

[Install]
WantedBy=timers.target
EOF
    systemctl --user daemon-reload
    systemctl --user enable "$UNIT.path" "$UNIT.timer" >/dev/null 2>&1
    systemctl --user restart "$UNIT.path" "$UNIT.timer"
}

auto_enabled() { [ -f "$UNIT_DIR/$UNIT.path" ]; }

disable_auto() {
    if command -v systemctl >/dev/null; then
        systemctl --user disable --now "$UNIT.path" "$UNIT.timer" >/dev/null 2>&1 || true
        rm -f "$UNIT_DIR/$UNIT.service" "$UNIT_DIR/$UNIT.path" "$UNIT_DIR/$UNIT.timer"
        systemctl --user daemon-reload 2>/dev/null || true
    fi
    rm -f "$WATCH_LIST"
}

log() { echo "$(date '+%Y-%m-%d %H:%M:%S') $*" >> "$LOG_FILE"; }

# Run by systemd. Waits until the launcher has stopped writing to the watched installs (changes under BepInEx/ are the
# plugins' own and don't count), then reinstalls where YARG is back but BepInEx or the plugin is gone, and refreshes
# the saved copy where everything is in place.
run_auto() {
    local folders=() dir busy tries=0 status
    while IFS= read -r dir; do folders+=("$dir"); done < <(watched_folders)
    [ ${#folders[@]} -gt 0 ] || exit 0
    mkdir -p "$DATA_DIR"
    stamp="$(mktemp)"   # global: the EXIT trap runs after this function has returned
    trap 'rm -f "$stamp"' EXIT

    while [ $tries -lt 60 ]; do
        touch "$stamp"
        sleep 10
        busy=""
        for dir in "${folders[@]}"; do
            [ -d "$(dirname "$dir")" ] || continue
            busy="$(find "$(dirname "$dir")" -path '*/BepInEx' -prune -o -newer "$stamp" -print -quit 2>/dev/null || true)"
            [ -z "$busy" ] || break
        done
        [ -n "$busy" ] || break
        tries=$((tries + 1))
    done

    remove_stale_shortcuts
    for dir in "${folders[@]}"; do
        [ "$(game_kind "$dir")" != none ] || continue
        if plugin_installed "$dir"; then snapshot "$dir"; continue; fi
        log "Reinstalling into $dir"
        set +e
        (set -e; install_into "$dir") >> "$LOG_FILE" 2>&1
        status=$?
        set -e
        [ "$status" = 0 ] || log "  Failed to reinstall into $dir."
    done
}

# The app shortcut: reinstall if a YARG update removed things, start YARG with BepInEx, and save a copy of the
# plugins and settings when it closes.
run_play() { # folder, then YARG's own arguments
    local t="$1"
    shift
    [ "$(game_kind "$t")" = native ] || fail "$t doesn't contain YARG's Linux build."
    # In a subshell: a failed reinstall (no network for BepInEx) must not stop YARG from starting. (Not with "|| true":
    # that would switch off set -e inside it.)
    if ! plugin_installed "$t"; then
        log "Reinstalling into $t before starting YARG"
        set +e
        (set -e; install_into "$t") >> "$LOG_FILE" 2>&1
        [ $? = 0 ] || log "  Failed to reinstall into $t; starting YARG without the Song Browser."
        set -e
    fi
    cd "$t"
    local exe=./YARG.x86_64
    [ -f "$exe" ] || exe=./YARG
    if bepinex_installed "$t"; then ./run_bepinex.sh "$@"; else "$exe" "$@"; fi || true
    snapshot "$t" || true
}

# Removes the Song Browser from one install, its shortcut, its saved copy, and the install from the auto-reinstall
# (turned off when no install is left). BepInEx, other plugins and downloaded songs stay.
uninstall_from() { # folder
    local t="$1" id
    rm -rf "$t/BepInEx/plugins/$PLUGIN"
    id="$(basename "$(dirname "$t")")"
    rm -f "$APPS_DIR/yarg-song-browser-$id.desktop"
    rm -rf "${SNAP_DIR:?}/${id:?}"
    if [ -f "$WATCH_LIST" ]; then
        watched_folders | grep -vxF "$t" > "$WATCH_LIST.tmp" || true
        mv -f "$WATCH_LIST.tmp" "$WATCH_LIST"
        if [ -z "$(watched_folders)" ]; then disable_auto; echo "The auto-reinstall is off."; fi
    fi
    echo "Removed $NAME from $t (BepInEx, other plugins and your downloaded songs stay)."
}

# ------------------------------------------------------------ main

case "$MODE" in
    auto) mkdir -p "$DATA_DIR"; run_auto; exit 0 ;;
    play) mkdir -p "$DATA_DIR"; run_play "${1:?the YARG folder}" "${@:2}"; exit 0 ;;
    remove)
        disable_auto
        printf '\033[32mThe auto-reinstall is off.\033[0m %s stays installed until the next YARG update.\n' "$NAME"
        exit 0 ;;
esac

targets=()
if [ $# -ge 1 ]; then
    targets=("$(cd "$1" && pwd)")
else
    found=()
    while IFS= read -r dir; do found+=("$dir"); done < <(find_installs)
    if [ ${#found[@]} -eq 0 ]; then
        echo "The YARC Launcher's usual folders have no YARG installs. Looking for them in your home folder and drives..."
        while IFS= read -r dir; do found+=("$dir"); done < <(search_installs)
    fi
    if [ ${#found[@]} -eq 0 ]; then
        echo "No YARG installs found. In the YARC Launcher, the install folder is in Settings."
        ask "Paste or drag in the YARG folder (or the launcher's install folder) and press Enter: " picked
        picked="${picked%\'}"; picked="${picked#\'}"; picked="${picked%\"}"; picked="${picked#\"}"
        picked="${picked/#\~/$HOME}"
        [ -n "$picked" ] && while IFS= read -r dir; do found+=("$dir"); done < <(installs_under "$picked")
    fi
    if [ ${#found[@]} -eq 1 ]; then
        targets=("${found[0]}")
    elif [ ${#found[@]} -gt 1 ]; then
        echo "Found these YARG versions:"
        for i in "${!found[@]}"; do echo "  $((i + 1)). $(label "${found[$i]}")"; done
        echo "  A. All of them"
        ask "Which one? (press Enter for all) " choice
        if [ -z "$choice" ] || [[ "$choice" =~ ^[aA] ]]; then targets=("${found[@]}")
        elif [[ "$choice" =~ ^[0-9]+$ ]] && [ "$choice" -ge 1 ] && [ "$choice" -le ${#found[@]} ]; then
            targets=("${found[$((choice - 1))]}")
        else fail "\"$choice\" isn't one of the choices. Nothing was changed."; fi
    else
        fail "No YARG installs were found there. Run: bash install.sh \"/path/to/your/YARG folder\" (the folder with YARG.x86_64)"
    fi
fi

# A folder given on the command line can also be the launcher's install folder: every version in it.
if [ $# -ge 1 ] && [ "$(game_kind "${targets[0]}")" = none ]; then
    given="${targets[0]}"
    targets=()
    while IFS= read -r dir; do targets+=("$dir"); done < <(installs_under "$given")
    [ ${#targets[@]} -gt 0 ] || fail "$given doesn't contain YARG.x86_64 or YARG.exe, or YARG installs from the launcher."
fi

if [ "$MODE" = uninstall ]; then
    for t in "${targets[@]}"; do uninstall_from "$t"; done
    exit 0
fi

if pgrep -x 'YARG\.(x86_64|exe)' >/dev/null 2>&1; then
    ask "YARG is running. Close it, then press Enter to continue. " _
fi

keep_copy
remove_stale_shortcuts
for t in "${targets[@]}"; do
    install_into "$t"
    snapshot "$t"
done

# Auto-reinstall: only for launcher installs (a tag.txt next to the folder), since only the launcher replaces them.
launcher_targets=()
for t in "${targets[@]}"; do is_launcher_install "$t" && launcher_targets+=("$t"); done
auto=0; answer=""; choice=""
if [ ${#launcher_targets[@]} -gt 0 ]; then
    add_watched "${launcher_targets[@]}"
    if auto_enabled; then auto=1
    else
        echo
        echo "A YARG update from the YARC Launcher removes BepInEx and all plugins."
        ask "Put them back automatically after every YARG update? (Y/n) " answer
        case "$answer" in ""|[yY]*) auto=1 ;; esac
    fi
    if [ "$auto" = 1 ]; then
        if enable_auto; then
            echo "  The auto-reinstall is on. To turn it off: bash $(printf %q "$KEEP_DIR/install.sh") --remove-auto-reinstall"
        else
            auto=0
            warn "  Couldn't set up the auto-reinstall (it needs systemd's user session). The app shortcut still reinstalls when you start YARG with it."
        fi
    fi
fi

printf '\n\033[32mDone.\033[0m\n'
if [ "$native_note" = 1 ]; then
    echo "Start YARG from the \"YARG (Song Browser)\" app shortcut, then choose Song Browser in the main menu."
    echo "The YARC Launcher's Play button starts YARG without BepInEx, so without the Song Browser."
    echo "Bazzite or SteamOS Game Mode: add the shortcut to Steam as a non-Steam game."
fi
if [ "$wine_note" = 1 ]; then
    echo "Wine/Proton: Wine must load BepInEx's winhttp.dll. Start YARG with WINEDLLOVERRIDES=\"winhttp=n,b\""
    echo "(Steam/Lutris launch options: WINEDLLOVERRIDES=\"winhttp=n,b\" %command%)."
fi
if [ "$auto" = 0 ] && [ "$native_note" = 0 ]; then
    echo "If the YARC Launcher updates or verifies YARG, it removes BepInEx. Run this installer again if the Song Browser disappears."
fi
