# YARG Song Browser installer for Windows: installs BepInEx 5 (if needed) and the Song Browser plugin from this folder
# into YARG.
# Run it through "Install YARG Song Browser.bat", or: powershell -ExecutionPolicy Bypass -File install.ps1 [-YargPath <folder>]
# Run it again any time to update the plugin.
#
# A YARC Launcher update replaces the YARG folder, which removes BepInEx and every plugin. The installer can set up an
# auto-reinstall: a copy of this script and the plugin in %LOCALAPPDATA%\YargSongBrowser runs hidden from a per-user
# scheduled task at logon (-Watch), watches the launcher's install folders and, as soon as an update has finished,
# puts back BepInEx, the Song Browser and the copy it keeps of each install's BepInEx\plugins and BepInEx\config
# (other plugins, such as the on-screen keyboard, and all their settings). -RemoveAutoReinstall turns it off again.
#
# Adapted from YargNetplay's installer/install.ps1 (https://github.com/Johnnycyan/YargNetplay, MIT, Copyright (c) 2026
# Johnnycyan): finding launcher installs, the pinned BepInEx download, and the scheduled-task watcher.
param(
    # A YARG folder (the one with YARG.exe). Skips the search and the menu.
    [string]$YargPath,
    # Remove the Song Browser (BepInEx, other plugins and downloaded songs stay).
    [switch]$Uninstall,
    # Run as the auto-reinstall watcher (started by the scheduled task, not meant to be run by hand).
    [switch]$Watch,
    # Turn the auto-reinstall off: stop the watcher and remove its scheduled task.
    [switch]$RemoveAutoReinstall
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue' # the progress bar makes Invoke-WebRequest very slow

# BepInEx 5 for 64-bit Windows Mono games. Pinned and checksum-verified; this is the version the plugin is tested with.
$BepInExVersion = '5.4.23.6'
$BepInExUrl = "https://github.com/BepInEx/BepInEx/releases/download/v$BepInExVersion/BepInEx_win_x64_$BepInExVersion.zip"
$BepInExSha256 = '6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755'

$Plugin = 'YargSongBrowser'
$Name = 'YARG Song Browser'

# The installer's own folder: its copy of this script and the plugin, the BepInEx download, the snapshots of each
# install's plugins and settings, and the auto-reinstall's list and log.
$DataDir = Join-Path $env:LOCALAPPDATA 'YargSongBrowser'
$KeepDir = Join-Path $DataDir 'installer'
$ScriptCopy = Join-Path $KeepDir 'install.ps1'
$CacheDir = Join-Path $DataDir 'cache'
$SnapDir = Join-Path $DataDir 'snapshots'                # one folder per install: plugins\ and config\
$WatchList = Join-Path $DataDir 'auto-reinstall.txt'     # one YARG folder per line
$LogFile = Join-Path $DataDir 'auto-reinstall.log'
$TaskName = 'YARG Song Browser auto-reinstall'

function Write-Step($text) { Write-Host "`n$text" -ForegroundColor Cyan }
# The watcher catches the error and keeps running; run by hand, the script stops with the message.
function Fail($text) {
    if (-not $Watch) { Write-Host "`n$text" -ForegroundColor Red; exit 1 }
    throw $text
}

# ------------------------------------------------------------ find YARG

# Stable releases are tagged v1.2.3 and nightlies b1234 (in the launcher's tag.txt next to the install folder).
function Get-Tag($folder) {
    $tagFile = Join-Path (Split-Path $folder -Parent) 'tag.txt'
    # Get-Content returns $null for an empty file (the launcher creates tag.txt before writing it), hence the "$()".
    if (Test-Path $tagFile) { "$(Get-Content $tagFile -Raw)".Trim() } else { '' }
}

function Get-Label($folder) {
    $tag = Get-Tag $folder
    if ($tag -match '^b\d') { "Nightly $tag" } elseif ($tag -match '^v\d') { "Stable $tag" }
    elseif ($tag) { "YARG $tag" } else { "YARG $(Split-Path (Split-Path $folder -Parent) -Leaf)" }
}

# Every YARG version under a download location, a "YARG Installs" folder, an install's "<id>" folder or a YARG folder.
function Get-InstallsUnder($path) {
    if (-not $path -or -not (Test-Path $path)) { return }
    if (Test-Path (Join-Path $path 'YARG.exe')) { return $path }
    $candidates = @(Join-Path $path 'installation')
    foreach ($parent in @($path, (Join-Path $path 'YARG Installs'))) {
        if (Test-Path $parent) {
            $candidates += @(Get-ChildItem $parent -Directory -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName 'installation' })
        }
    }
    $candidates | Where-Object { Test-Path (Join-Path $_ 'YARG.exe') }
}

function Get-YargInstalls {
    # The YARC Launcher keeps each version in "<download location>\YARG Installs\<id>\installation", with the
    # version name in "<id>\tag.txt". The download location defaults to %LOCALAPPDATA%\YARC and is saved as
    # "downloadLocation" in the launcher's settings.json in %APPDATA%\in.yarg.launcher (older launchers kept
    # "download_location" in YARC\Launcher\settings.json).
    $roots = @()
    foreach ($settings in @((Join-Path $env:APPDATA 'in.yarg.launcher\settings.json'),
                            (Join-Path $env:LOCALAPPDATA 'in.yarg.launcher\settings.json'),
                            (Join-Path $env:LOCALAPPDATA 'YARC\Launcher\settings.json'))) {
        if (-not (Test-Path $settings)) { continue }
        try {
            $json = Get-Content $settings -Raw | ConvertFrom-Json
            foreach ($location in @($json.downloadLocation, $json.download_location)) { if ($location) { $roots += $location } }
        } catch { }
    }
    $roots += Join-Path $env:LOCALAPPDATA 'YARC'
    $roots | Select-Object -Unique | ForEach-Object { Get-InstallsUnder $_ } | Select-Object -Unique
}

function Select-YargFolder {
    Add-Type -AssemblyName System.Windows.Forms
    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    $dialog.Description = 'Select your YARG folder (the one that contains YARG.exe), or the YARC Launcher''s install folder'
    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) { return $null }
    return $dialog.SelectedPath
}

# One snapshot folder per install, named after the launcher's install id (stable across YARG updates).
function Get-SnapshotDir($folder) { Join-Path $SnapDir (Split-Path (Split-Path $folder -Parent) -Leaf) }

# ------------------------------------------------------------ BepInEx (pinned, kept in the cache)

function Get-BepInExZip {
    New-Item -ItemType Directory -Force -Path $CacheDir | Out-Null
    $zip = Join-Path $CacheDir "BepInEx_win_x64_$BepInExVersion.zip"
    if ((Test-Path $zip) -and (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant() -eq $BepInExSha256) { return $zip }

    Write-Step "Downloading BepInEx $BepInExVersion..."
    try { Invoke-WebRequest -Uri $BepInExUrl -OutFile $zip -UseBasicParsing }
    catch { Remove-Item $zip -Force -ErrorAction SilentlyContinue; Fail "Couldn't download BepInEx: $($_.Exception.Message)" }

    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $BepInExSha256) {
        Remove-Item $zip -Force
        Fail "The BepInEx download didn't match its published checksum, so it wasn't installed. Try again later."
    }
    return $zip
}

function Test-BepInEx($folder) {
    (Test-Path (Join-Path $folder 'winhttp.dll')) -and (Test-Path (Join-Path $folder 'BepInEx\core\BepInEx.Preloader.dll'))
}

function Test-PluginInstalled($folder) {
    (Test-BepInEx $folder) -and (Test-Path (Join-Path $folder "BepInEx\plugins\$Plugin\$Plugin.dll"))
}

# ------------------------------------------------------------ install

# The plugin files to install: the release zip's plugin folder, or the kept copy when run from there.
function Get-PluginSource {
    foreach ($dir in @((Join-Path $PSScriptRoot 'plugin'), (Join-Path $KeepDir 'plugin'))) {
        if (Test-Path (Join-Path $dir "$Plugin.dll")) { return $dir }
    }
    Fail "$Plugin.dll isn't in a plugin folder next to this script. Unzip the whole release first."
}

# Keeps this script and the plugin, for the auto-reinstall to use after the release zip is gone.
function Save-InstallerCopy {
    $src = Get-PluginSource
    $keepPlugin = Join-Path $KeepDir 'plugin'
    New-Item -ItemType Directory -Force -Path $keepPlugin | Out-Null
    if ([IO.Path]::GetFullPath($PSScriptRoot) -eq [IO.Path]::GetFullPath($KeepDir)) { return }
    Copy-Item $PSCommandPath $ScriptCopy -Force
    Remove-Item (Join-Path $keepPlugin '*.dll') -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $src '*.dll') $keepPlugin -Force
}

# Saves the install's BepInEx\plugins and BepInEx\config, so a reinstall brings back every plugin and its settings.
function Save-Snapshot($folder) {
    if (-not (Test-BepInEx $folder)) { return }
    $snap = Get-SnapshotDir $folder
    $new = "$snap.new"
    Remove-Item $new -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $new | Out-Null
    foreach ($part in 'plugins', 'config') {
        $from = Join-Path $folder "BepInEx\$part"
        if (Test-Path $from) { Copy-Item $from (Join-Path $new $part) -Recurse -Force }
    }
    Remove-Item $snap -Recurse -Force -ErrorAction SilentlyContinue
    Move-Item $new $snap
}

# The plugin's files, listed in installed-files.txt in its folder: files an older version installed that this one no
# longer ships are removed; files the installer didn't put there (copied by hand) are left alone.
function Copy-Plugin($src, $dir) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $manifest = Join-Path $dir 'installed-files.txt'
    if (Test-Path $manifest) {
        foreach ($name in @(Get-Content $manifest | Where-Object { $_ -and $_ -notmatch '[\\/]' })) {
            if (-not (Test-Path (Join-Path $src $name))) { Remove-Item (Join-Path $dir $name) -Force -ErrorAction SilentlyContinue }
        }
    }
    $files = @(Get-ChildItem (Join-Path $src '*.dll'))
    foreach ($file in $files) { Copy-Item $file.FullName $dir -Force }
    Set-Content -Path $manifest -Value @($files | ForEach-Object { $_.Name })
}

function Install-Into($folder) {
    $src = Get-PluginSource
    Write-Step "Installing into $(Get-Label $folder): $folder"

    $fresh = $false
    if (Test-BepInEx $folder) {
        Write-Host '  BepInEx is already installed.'
    } else {
        $fresh = $true
        Expand-Archive -Path (Get-BepInExZip) -DestinationPath $folder -Force
        Write-Host "  Installed BepInEx $BepInExVersion."
    }

    # BepInEx had to be installed: a YARG update removed it, and with it every plugin and setting. Put back the copy
    # saved from this install (the Song Browser itself is copied again below, so the newest one wins).
    $snap = Get-SnapshotDir $folder
    if ($fresh -and (Test-Path $snap)) {
        $bepinex = Join-Path $folder 'BepInEx'
        foreach ($part in 'plugins', 'config') {
            $from = Join-Path $snap $part
            if (Test-Path $from) { Copy-Item $from $bepinex -Recurse -Force }
        }
        Write-Host '  Restored your plugins and their settings from the copy saved before the update.'
    }

    Copy-Plugin $src (Join-Path $folder "BepInEx\plugins\$Plugin")
    $version = (Get-Item (Join-Path $src "$Plugin.dll")).VersionInfo.ProductVersion -replace '\+.*'
    Write-Host "  Installed $Name $version."
}

# ------------------------------------------------------------ auto-reinstall

function Get-WatchedFolders {
    if (Test-Path $WatchList) { @(Get-Content $WatchList | Where-Object { $_.Trim() }) } else { @() }
}

function Set-WatchedFolders($folders) {
    New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
    Set-Content -Path $WatchList -Value @($folders | Where-Object { Test-Path (Split-Path $_ -Parent) } | Select-Object -Unique)
}

# The watcher processes running the kept copy of this script. Stopping the scheduled task doesn't end them (the task's
# process is conhost, which only starts PowerShell), so they're found by command line.
function Stop-Watcher {
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $TaskName }
    $ids = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
        Where-Object { $_.CommandLine -like "*$ScriptCopy*-Watch*" } | ForEach-Object { $_.ProcessId })
    foreach ($id in $ids) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
    # Stop-Process doesn't wait. A watcher started while the old one still holds the mutex would see it taken and quit.
    if ($ids) { Wait-Process -Id $ids -Timeout 10 -ErrorAction SilentlyContinue }
}

function Enable-AutoReinstall {
    # A per-user logon task needs no admin rights. conhost --headless runs PowerShell without a console window
    # (-WindowStyle Hidden would still flash one at every logon).
    Stop-Watcher
    $user = "$env:USERDOMAIN\$env:USERNAME"
    $action = New-ScheduledTaskAction -Execute 'conhost.exe' `
        -Argument "--headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$ScriptCopy`" -Watch"
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings `
        -Principal $principal -Description 'Puts BepInEx, YARG Song Browser and your other YARG plugins back when the YARC Launcher updates YARG.' `
        -Force | Out-Null
    Start-ScheduledTask -TaskName $TaskName
}

function Disable-AutoReinstall {
    Stop-Watcher
    if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
    }
    Remove-Item $WatchList -Force -ErrorAction SilentlyContinue
}

function Write-Log($text) {
    Add-Content -Path $LogFile -Value "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $text"
}

# Reinstalls into every watched folder that has YARG but lost BepInEx or the plugin, and refreshes the saved copy of
# the ones where everything is in place. Folders mid-update (no YARG.exe yet) are left for the next check.
function Invoke-Check {
    foreach ($folder in Get-WatchedFolders) {
        if (-not (Test-Path (Join-Path $folder 'YARG.exe'))) { continue }
        if (Test-PluginInstalled $folder) { Save-Snapshot $folder; continue }
        Write-Log "Reinstalling into $folder"
        try {
            Install-Into $folder *>&1 | ForEach-Object { if ("$_".Trim()) { Write-Log "  $("$_".Trim())" } }
        } catch {
            Write-Log "  Failed: $($_.Exception.Message)"
        }
    }
}

function Start-Watching {
    New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
    # Only one watcher at a time, however it was started.
    $mutex = New-Object Threading.Mutex($false, 'Local\YargSongBrowserAutoReinstall')
    # A watcher killed while another process had the mutex open leaves it abandoned: WaitOne then throws, but the
    # mutex is ours.
    try { if (-not $mutex.WaitOne(0)) { return } } catch [Threading.AbandonedMutexException] { }

    # Keep the log short.
    if ((Test-Path $LogFile) -and (Get-Item $LogFile).Length -gt 256KB) {
        Get-Content $LogFile -Tail 500 | Set-Content "$LogFile.tmp"; Move-Item "$LogFile.tmp" $LogFile -Force
    }
    Write-Log 'Watcher started.'

    # Watch the folder holding each install's "<id>" folder (the launcher's "YARG Installs"), so the watch survives the
    # launcher deleting and recreating the install. Changes under BepInEx\ are the plugins' own (logs, config) and
    # ignored.
    $roots = @(Get-WatchedFolders | ForEach-Object { Split-Path (Split-Path $_ -Parent) -Parent } |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique)
    $i = 0
    foreach ($root in $roots) {
        $watcher = New-Object IO.FileSystemWatcher $root
        $watcher.IncludeSubdirectories = $true
        $watcher.NotifyFilter = [IO.NotifyFilters]'FileName, DirectoryName, LastWrite'
        $watcher.InternalBufferSize = 64KB
        foreach ($kind in 'Created', 'Changed', 'Deleted', 'Renamed', 'Error') {
            Register-ObjectEvent $watcher $kind -SourceIdentifier "YargSongBrowser$i$kind" | Out-Null
        }
        $watcher.EnableRaisingEvents = $true
        $i++
    }

    # Reinstall once the folder has been quiet for a while, so the launcher has finished extracting. The periodic
    # check catches anything the watcher missed and keeps the saved copy of plugins and settings fresh.
    $quiet = [TimeSpan]::FromSeconds(10)
    $fallback = [TimeSpan]::FromMinutes(30)
    try { Invoke-Check } catch { try { Write-Log "  Check failed: $($_.Exception.Message)" } catch { } }
    $lastCheck = Get-Date
    $pendingSince = $null
    while ($true) {
        $timeout = if ($pendingSince) { 2 } else { 60 }
        if (Wait-Event -Timeout $timeout) {
            foreach ($e in @(Get-Event)) {
                $path = $e.SourceEventArgs.FullPath
                if ($e.SourceEventArgs -is [IO.ErrorEventArgs] -or ($path -and $path -notmatch '\\BepInEx(\\|$)')) {
                    $pendingSince = Get-Date
                }
                Remove-Event -EventIdentifier $e.EventIdentifier
            }
        }
        $now = Get-Date
        # The periodic check waits too while changes are pending, so it never installs into a half-extracted folder
        # or saves a half-deleted one.
        if ($pendingSince) { $due = $now - $pendingSince -ge $quiet } else { $due = $now - $lastCheck -ge $fallback }
        if ($due) {
            $pendingSince = $null
            # An error here (a file the launcher is still writing, a locked log) must not end the watcher.
            try { Invoke-Check } catch { try { Write-Log "  Check failed: $($_.Exception.Message)" } catch { } }
            $lastCheck = Get-Date
        }
    }
}

if ($Watch) { Start-Watching; return }

if ($RemoveAutoReinstall) {
    Disable-AutoReinstall
    Write-Host "The auto-reinstall is off. $Name stays installed until the next YARG update." -ForegroundColor Green
    return
}

# ------------------------------------------------------------ interactive install

$targets = @()
if ($YargPath) {
    # Resolved against PowerShell's current folder ($PWD), which .NET's GetFullPath doesn't know about. The launcher's
    # install folder works too: every version in it.
    $targets = @(Get-InstallsUnder $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($YargPath))
    if (-not $targets) { Fail "$YargPath doesn't contain YARG.exe, or YARG installs from the launcher." }
} else {
    $found = @(Get-YargInstalls)
    if ($found.Count -eq 1) {
        $targets = $found
    } elseif ($found.Count -gt 1) {
        Write-Host 'Found these YARG versions:'
        for ($i = 0; $i -lt $found.Count; $i++) { Write-Host "  $($i + 1). $(Get-Label $found[$i])" }
        Write-Host '  A. All of them'
        $choice = Read-Host 'Which one? (press Enter for all)'
        if ([string]::IsNullOrWhiteSpace($choice) -or $choice -match '^[aA]') { $targets = $found }
        elseif ($choice -match '^\d+$' -and [int]$choice -ge 1 -and [int]$choice -le $found.Count) { $targets = @($found[[int]$choice - 1]) }
        else { Fail "`"$choice`" isn't one of the choices. Nothing was changed." }
    } else {
        Write-Host 'No YARC Launcher installs of YARG were found. Pick your YARG folder (the launcher shows its install folder in Settings).'
        $picked = Select-YargFolder
        if (-not $picked) { Fail 'No folder picked. Nothing was changed.' }
        $targets = @(Get-InstallsUnder $picked)
        if (-not $targets) { Fail "$picked doesn't contain YARG.exe, or YARG installs from the launcher." }
    }
}

foreach ($t in $targets) {
    if (-not (Test-Path (Join-Path $t 'YARG.exe'))) { Fail "$t doesn't contain YARG.exe." }
}

if ($Uninstall) {
    foreach ($t in $targets) {
        Remove-Item (Join-Path $t "BepInEx\plugins\$Plugin") -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item (Get-SnapshotDir $t) -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "Removed $Name from $t (BepInEx, other plugins and your downloaded songs stay)."
    }
    if (Test-Path $WatchList) {
        $left = @(Get-WatchedFolders | Where-Object { $targets -notcontains $_ })
        if ($left) { Set-WatchedFolders $left }
        else { Disable-AutoReinstall; Write-Host 'The auto-reinstall is off.' }
    }
    return
}

# YARG keeps its files open while running, and BepInEx only loads at startup.
$running = Get-Process YARG -ErrorAction SilentlyContinue | Where-Object {
    $exe = $_.Path
    $exe -and ($targets | Where-Object { [IO.Path]::GetFullPath((Join-Path $_ 'YARG.exe')) -eq [IO.Path]::GetFullPath($exe) })
}
if ($running) {
    Write-Host 'YARG is running. Close it, then press Enter to continue.' -ForegroundColor Yellow
    [void](Read-Host)
}

Save-InstallerCopy
foreach ($t in $targets) {
    Install-Into $t
    Save-Snapshot $t
}

# Auto-reinstall: only for launcher installs (a tag.txt next to the folder), since only the launcher replaces them.
# Asked once; later runs add their installs to it and refresh the kept copy.
$launcherTargets = @($targets | Where-Object { Get-Tag $_ })
$auto = $false
if ($launcherTargets) {
    Set-WatchedFolders (@(Get-WatchedFolders) + @($launcherTargets | ForEach-Object { [IO.Path]::GetFullPath($_) }))
    $auto = [bool](Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue)
    if (-not $auto) {
        Write-Host "`nA YARG update from the YARC Launcher removes BepInEx and all plugins."
        $answer = Read-Host 'Put them back automatically after every YARG update? (Y/n)'
        $auto = [string]::IsNullOrWhiteSpace($answer) -or $answer -match '^[yY]'
    }
    if ($auto) {
        try {
            Enable-AutoReinstall
            Write-Host '  The auto-reinstall is on. To turn it off, run:'
            Write-Host "  powershell -ExecutionPolicy Bypass -File `"$ScriptCopy`" -RemoveAutoReinstall"
        } catch {
            $auto = $false
            Write-Host "  Couldn't set up the auto-reinstall: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
}

Write-Host "`nDone. Start YARG (the YARC Launcher's Play button works), then choose Song Browser in the main menu." -ForegroundColor Green
if (-not $auto) {
    Write-Host 'If the YARC Launcher updates or verifies YARG, it removes BepInEx. Run this installer again if the Song Browser disappears.'
}
