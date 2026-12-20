# YARG plugin manager (planned project)

Crono141's idea (2026-12-19), not started. It gets its own repo when work begins, probably after the browser's Phase 5 (which planned installer scripts; this tool would replace them).

## The problem

The YARC Launcher replaces the whole YARG folder on every update, which removes BepInEx and every plugin. Nightly updates come often, so after each one Crono141 has to reinstall BepInEx, the Song Browser, the on-screen keyboard, and any other plugins (YargNetplay, Setlist-Bridge) by hand.

## What it would do

- **See what's installed:** list the YARG installs the launcher manages (`<download location>/YARG Installs/<id>/installation`, version in `<id>/tag.txt`), and for each one whether BepInEx is there and which plugins are, with versions.
- **Install, update and remove** BepInEx (pinned 5.4.23.6, checksum-verified) and plugins, per install.
- **Keep them installed:** after the launcher updates YARG, put BepInEx and the same plugins (and their config files) back by themselves.
- A small GUI for all of that, on Linux first, then Windows.

## Prior art to build on

YargNetplay's installers (MIT, `installer/install.sh` and `install.ps1`) already do the hard parts for one plugin:

- find launcher installs and their versions, including a moved download location (`downloadLocation` in the launcher's `settings.json` in `~/.config/in.yarg.launcher` or `%APPDATA%\in.yarg.launcher`; the Flatpak's under `~/.var/app/in.yarg.launcher`);
- install BepInEx per platform: Linux `run_bepinex.sh` plus a menu shortcut, Windows `winhttp.dll`, Wine/Proton `WINEDLLOVERRIDES`;
- **auto-reinstall:** a systemd user path unit watching each install's folder and `tag.txt` (Linux), a per-user scheduled task with a file watcher (Windows), or a launchd agent (macOS). A timer catches missed changes, and it waits until the launcher has stopped writing for 10 seconds before reinstalling.

## Design notes

- **Snapshot and restore rather than download.** Keep a copy of each install's `BepInEx/plugins` and `BepInEx/config` in the manager's data folder, and copy them back after an update. That works for local builds and private repos too, which download-from-GitHub can't do without a token.
- Optionally also offer "update from GitHub releases" for plugins that publish them (YargNetplay does; ours would once public).
- Coexist with YargNetplay's own auto-reinstall: both only fill in what's missing, so running both is harmless.
- Open choices: language and GUI toolkit (e.g. .NET 8 with Avalonia, the same language as the plugins and cross-platform), and whether it also starts YARG with BepInEx, replacing the Linux shortcut.
