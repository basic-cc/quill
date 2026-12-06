<#
.SYNOPSIS
    Installs or updates Quill to the newest successful build from GitHub Actions, then starts it.

.DESCRIPTION
    Uses the GitHub CLI (gh) because the repository is private. One-time setup:
        winget install --id GitHub.cli
        gh auth login
    The app goes to %LOCALAPPDATA%\Programs\Quill. Your notes live in %LOCALAPPDATA%\Quill and are never touched.

.PARAMETER NoLaunch
    Don't start Quill afterwards.
.PARAMETER Quiet
    Don't ask before closing a running Quill, and don't pause at the end (used by the sign-in task).
.PARAMETER Force
    Reinstall even if already up to date.
.PARAMETER RegisterAtSignIn
    Also check for updates every time you sign in to Windows (a hidden scheduled task).
.PARAMETER UnregisterAtSignIn
    Remove that scheduled task.
#>
[CmdletBinding()]
param(
    [switch]$NoLaunch,
    [switch]$Quiet,
    [switch]$Force,
    [switch]$RegisterAtSignIn,
    [switch]$UnregisterAtSignIn,
    [string]$Repo = 'basic-cc/quill',
    [string]$Branch = 'main',
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Quill')
)

$ErrorActionPreference = 'Stop'
$TaskName = 'Quill auto-update'

function Say($msg, $color = 'Gray') { Write-Host $msg -ForegroundColor $color }
function Finish($code) {
    if (-not $Quiet -and $Host.Name -eq 'ConsoleHost' -and $code -ne 0) { Read-Host 'Press Enter to close' | Out-Null }
    exit $code
}

# ---------------------------------------------------------------- sign-in task
if ($UnregisterAtSignIn) {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    Say "Removed the '$TaskName' sign-in task." Green
    Finish 0
}

# ---------------------------------------------------------------- gh CLI
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Say 'The GitHub CLI (gh) is needed to download builds from the private repo.' Yellow
    if ($Quiet) { Finish 1 }
    $answer = Read-Host 'Install it now with winget? [Y/n]'
    if ($answer -match '^(n|no)$') { Finish 1 }
    winget install --id GitHub.cli -e --accept-source-agreements --accept-package-agreements
    $env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        Say 'gh was installed but this window cannot see it yet. Close this window and run the updater again.' Yellow
        Finish 1
    }
}

gh auth status *> $null
if ($LASTEXITCODE -ne 0) {
    if ($Quiet) { Say 'gh is not signed in; run the updater once by hand.' Yellow; Finish 1 }
    Say 'Sign in to GitHub (one time only):' Cyan
    gh auth login --hostname github.com --git-protocol https --web
    if ($LASTEXITCODE -ne 0) { Finish 1 }
}

# ---------------------------------------------------------------- which build
$arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
$artifact = if ($arch -eq 'ARM64') { 'Quill-ARM64' } else { 'Quill-x64' }

Say "Checking $Repo for the newest successful build ($artifact)..."
# --event push: only builds of commits pushed to main, never a pull request from a fork whose branch is also named main.
$runsJson = gh run list --repo $Repo --workflow build.yml --branch $Branch --event push --status success --limit 1 --json databaseId,headSha,createdAt,displayTitle
if ($LASTEXITCODE -ne 0) { Say 'Could not reach GitHub.' Red; Finish 1 }
$run = ($runsJson | ConvertFrom-Json) | Select-Object -First 1
if (-not $run) { Say 'No successful builds found yet.' Yellow; Finish 1 }

$versionFile = Join-Path $InstallDir 'version.txt'
$installed = if (Test-Path $versionFile) { (Get-Content $versionFile -Raw).Trim() } else { '' }
$exe = Join-Path $InstallDir 'Quill.exe'

if (-not $Force -and $installed -eq $run.headSha -and (Test-Path $exe)) {
    Say "Quill is up to date ($($run.headSha.Substring(0,7)): $($run.displayTitle))." Green
}
else {
    Say "New build: $($run.headSha.Substring(0,7)) - $($run.displayTitle)" Cyan
    $temp = Join-Path ([IO.Path]::GetTempPath()) ("quill-update-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $temp | Out-Null
    try {
        gh run download $run.databaseId --repo $Repo --name $artifact --dir $temp
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $temp 'Quill.exe'))) { throw 'Download failed.' }

        # Close Quill politely (it saves on close), then make sure it's gone.
        $running = Get-Process -Name Quill -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase) }
        if ($running) {
            if (-not $Quiet) { Read-Host 'Quill is open. Press Enter to close it and update' | Out-Null }
            $running | ForEach-Object { $_.CloseMainWindow() | Out-Null }
            $running | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
            Get-Process -Name Quill -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force
            Start-Sleep -Milliseconds 500
        }

        # Swap the program folder (keeps the previous copy until the new one is in place).
        Set-Location ([IO.Path]::GetTempPath())   # never sit inside the folder we're replacing
        $old = "$InstallDir.old"
        if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }
        try {
            if (Test-Path $InstallDir) { Rename-Item $InstallDir $old }
            New-Item -ItemType Directory -Path (Split-Path $InstallDir) -Force | Out-Null
            Move-Item $temp $InstallDir
        }
        catch {
            # Folder in use (e.g. open in Explorer): copy the new files over the old ones instead.
            if (-not (Test-Path $InstallDir) -and (Test-Path $old)) { Rename-Item $old $InstallDir }
            New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
            Copy-Item (Join-Path $temp '*') $InstallDir -Recurse -Force
            Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
        }
        Set-Content -Path $versionFile -Value $run.headSha -NoNewline
        if (Test-Path $old) { Remove-Item $old -Recurse -Force -ErrorAction SilentlyContinue }

        # Start menu shortcut: created on first install, re-pointed every update so it always carries the Quill icon.
        $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Quill.lnk'
        $isNew = -not (Test-Path $shortcut)
        $shell = New-Object -ComObject WScript.Shell
        $lnk = $shell.CreateShortcut($shortcut)
        $lnk.TargetPath = $exe
        $lnk.WorkingDirectory = $InstallDir
        $lnk.IconLocation = "$exe,0"
        $lnk.Save()
        if ($isNew) { Say 'Added Quill to the Start menu.' }
        Say "Installed to $InstallDir" Green
    }
    catch {
        Say "Update failed: $_" Red
        if (-not (Test-Path $InstallDir) -and (Test-Path "$InstallDir.old")) { Rename-Item "$InstallDir.old" $InstallDir }
        Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue
        Finish 1
    }
}

# ---------------------------------------------------------------- sign-in task
if ($RegisterAtSignIn) {
    $script = Join-Path $InstallDir 'update-quill.ps1'
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Quiet -NoLaunch"
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 15)
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Description 'Downloads the newest Quill build at sign-in.' -Force | Out-Null
    Say "Quill will now update itself each time you sign in. (Undo: run with -UnregisterAtSignIn)" Green
}

if (-not $NoLaunch -and (Test-Path $exe)) { Start-Process $exe }
Finish 0
