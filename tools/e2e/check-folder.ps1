<#
.SYNOPSIS
    Two real copies of the app on one library folder, and the window of
    File > Library Location. Says what passed.

.DESCRIPTION
        tools\e2e\check-folder.ps1 [-Exe <path>] [-Keep] [-Theme light|dark]

    Nothing real is in it: not the real library, not the folder the person
    chose, not OneDrive. Everything the check uses is in build\folder-check,
    which it empties before it starts: two data folders, the throwaway
    library folder, the files the two copies take turns through, and their
    logs.

    Copy A ("Study PC") starts first and writes its library to the folder;
    copy B ("Kitchen PC"), whose library was never used, starts once the
    folder holds that file, and takes it. Each is started with
    --folder-check (app\Heracles\LibraryFolder\FolderCheck.cs) and works the
    app's own model, each step within a minute:
      1. A makes a page "Garden plan" with text; B waits until it has it, by itself.
      2. B edits it; A waits until it has B's text.
      3. Both edit it on a signal; both wait until each has two notes, one
         titled "Garden plan (from ...)", holding both texts between them.
      4. A makes a list and two tasks; B ticks one while A ticks the other,
         on a signal; both wait until both are ticked and there is one list.
      5. A deletes a section for good while B edits a page in it, on a
         signal; both wait until both have the section back holding that page.
      6. A stores a picture in a page; B waits until the picture has a file.
      7. B quits by the app's own way out with a page made in the same
         turn; A waits until it has that page.
    Then A checks its database (integrity_check and foreign_key_check), and
    a third start of the app, on B's library and with no folder, finds the
    page B made as it quit and checks B's database.

    Last, a fourth copy ("Loft PC"), never used, is started on the same
    folder as an ordinary trial run, and its window is driven: it took the
    folder's library, File > Library Location says where the library is and
    that it is up to date, the folder taken away is said at the foot of the
    sidebar and in the window, and put back it is caught up with.

    The copies' windows do show. The two of the folder check stay behind
    whatever is in front and take no keyboard; the fourth is driven through
    UI Automation patterns (no mouse, no keys, no clipboard) and comes to
    the front. Exit code: the number of checks that failed. A run that
    fails keeps build\folder-check for reading; -Keep keeps it either way,
    with two pictures of the window in build\folder-check\shots, which are
    worth looking at. -Theme shows the fourth copy in light or in dark,
    whatever Windows is set to.
#>
[CmdletBinding()]
param(
    [string]$Exe,
    [switch]$Keep,
    [ValidateSet('', 'light', 'dark')]
    [string]$Theme = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$E2e = $PSScriptRoot
$Root = Split-Path -Parent (Split-Path -Parent $E2e)
$BuildDir = Join-Path $Root 'build'
$Work = Join-Path $BuildDir 'folder-check'
$Folder = Join-Path $Work 'library'
$Ellipsis = [string][char]0x2026
. (Join-Path $E2e 'ui-check.ps1')

if ($Exe) {
    if (-not (Test-Path $Exe)) { throw "no build at $Exe" }
    $Exe = (Resolve-Path $Exe).Path
    # The copies are driven, and stopped, only when they were started from
    # under build\: a copy from anywhere else is the owner's own.
    if (-not $Exe.StartsWith($BuildDir + '\', [System.StringComparison]::OrdinalIgnoreCase)) { throw "the build to check must be under $BuildDir" }
}
else {
    # The machine's architecture, as in build.ps1 (an emulated shell reports its own).
    $machine = [Environment]::GetEnvironmentVariable('PROCESSOR_ARCHITECTURE', 'Machine')
    if (-not $machine) { $machine = $env:PROCESSOR_ARCHITECTURE }
    $arch = if ($machine -eq 'ARM64') { 'arm64' } else { 'x64' }
    $Exe = Join-Path $BuildDir "app\win-$arch\Heracles.exe"
    if (-not (Test-Path $Exe)) { throw "no build at $Exe; run tools\build.ps1 first" }
}

function Get-Build-Processes {
    @(Get-Process -Name 'Heracles' -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and $_.Path.StartsWith($BuildDir + '\', [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
        })
}

$running = @(Get-Build-Processes)
if ($running.Count -gt 0) {
    throw "Heracles is running from $BuildDir (pid $($running.Id -join ', ')). Close it first: the check drives every copy started from there."
}

if (Test-Path $Work) { Remove-Item -Recurse -Force $Work }
foreach ($name in '', 'library', 'a-data', 'b-data', 'c-data') { New-Item -ItemType Directory -Force (Join-Path $Work $name) | Out-Null }

$script:Started = @()

# Start a copy. The environment is set for the moment of the launch and put
# back afterwards: a copy started through the shell takes this script's.
function Start-Copy {
    param([string]$Role, [string]$Data, [string]$Device, [string]$LibraryFolder, [string[]]$AppArgs = @())
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.WorkingDirectory = Split-Path -Parent $Exe
    # Through the shell, so the copy does not take this script's output
    # handles: a caller reading the script's output would wait for the copy.
    $psi.UseShellExecute = $true
    $psi.Arguments = ($AppArgs | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $overrides = @{
        HERACLES_DATA_DIR       = $Data
        HERACLES_LOG_PATH       = Join-Path $Work "$Role.app.log"
        HERACLES_DEVICE         = $Device
        # With no folder named, none is used: a run on a library of its own never reads the person's choice.
        HERACLES_LIBRARY_FOLDER = $LibraryFolder
        # Left out, so a run on a library of its own does not connect to GitHub.
        HERACLES_GITHUB         = $null
    }
    $previous = @{}
    foreach ($name in $overrides.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $overrides[$name], 'Process')
    }
    try { $process = [System.Diagnostics.Process]::Start($psi) }
    finally {
        foreach ($name in $overrides.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
    }
    # Asked for now, so that the exit code can be read once it has ended.
    $null = $process.Handle
    $script:Started += $process
    return $process
}

# Wait for a copy to end. Its exit code, or 124 if it is still running then.
# Timed by a stopwatch: this machine's clock steps.
function Wait-Copy {
    param($Process, [int]$Seconds)
    $waited = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not $Process.HasExited) {
        if ($waited.Elapsed.TotalSeconds -ge $Seconds) { return 124 }
        Start-Sleep -Milliseconds 200
    }
    return $Process.ExitCode
}

function Stop-Copies {
    foreach ($process in $script:Started) {
        try {
            if (-not $process.HasExited) {
                $process.Kill()
                $process.WaitForExit(5000) | Out-Null
            }
        }
        catch { }
    }
}

function Show-Log {
    param([string]$Role)
    $log = Join-Path $Work "$Role.log"
    if (Test-Path $log) { Get-Content $log | ForEach-Object { Write-Host "    $_" } }
    else { Write-Host "    (copy $Role said nothing: see $(Join-Path $Work "$Role.app.log"))" }
}

function Test-Said {
    param([string]$Role, [string]$Words)
    $log = Join-Path $Work "$Role.log"
    return (Test-Path $log) -and [bool](Select-String -Path $log -SimpleMatch $Words -Quiet)
}

try {
    # The two copies, taking turns.

    Write-Host '==> Copy A starts, and writes its library to the folder'
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $a = Start-Copy -Role 'a' -Data (Join-Path $Work 'a-data') -Device 'check-a|Study PC' -LibraryFolder $Folder -AppArgs @('--folder-check', 'a', $Work)
    $libraryFile = Join-Path $Folder 'library.heracles'
    $written = Wait-Ui { (Test-Path $libraryFile) -or $a.HasExited } -Milliseconds 60000
    Test-Ui 'copy A writes its library to the folder' { Test-Path $libraryFile }
    Write-Host ("    the folder holds library.heracles after {0:0} s" -f $timer.Elapsed.TotalSeconds)

    Write-Host '==> Copy B starts, takes the folder''s library, and the two take turns'
    $b = Start-Copy -Role 'b' -Data (Join-Path $Work 'b-data') -Device 'check-b|Kitchen PC' -LibraryFolder $Folder -AppArgs @('--folder-check', 'b', $Work)
    # Seven steps of at most a minute each, and the turns between them.
    $statusB = Wait-Copy $b 900
    $statusA = Wait-Copy $a 120
    Show-Log 'a'
    Show-Log 'b'
    Test-Ui 'copy A ended within the steps'' time' { $statusA -ne 124 }
    Test-Ui 'copy B ended within the steps'' time' { $statusB -ne 124 }
    foreach ($step in 1..7) {
        Test-Ui "step $step passed on copy A" { Test-Said 'a' "step $step passed" }
        if ($step -lt 7) { Test-Ui "step $step passed on copy B" { Test-Said 'b' "step $step passed" } }
    }
    Test-Ui 'copy A passed, with its database whole, and ended with 0' { (Test-Said 'a' 'COPY A PASSED') -and (Test-Said 'a' 'the database is whole') -and $statusA -eq 0 }
    Test-Ui 'copy B passed, and quit cleanly by the app''s own way out' { (Test-Said 'b' 'COPY B PASSED') -and $statusB -eq 0 }
    Test-Ui 'copy B''s own log says it ended as the app ends' { [bool](Select-String -Path (Join-Path $Work 'b.app.log') -Pattern ' info exit$' -Quiet) }

    Write-Host '==> B''s library, opened again with no folder, after B quit'
    $check = Start-Copy -Role 'check' -Data (Join-Path $Work 'b-data') -Device 'check-b|Kitchen PC' -LibraryFolder $null -AppArgs @('--folder-check', 'check', $Work)
    $statusCheck = Wait-Copy $check 120
    Show-Log 'check'
    Test-Ui 'B''s library holds the page made as it quit, and its database is whole' { (Test-Said 'check' 'COPY B AFTER QUITTING PASSED') -and $statusCheck -eq 0 }

    # The window of a copy on the same folder.

    Write-Host '==> A fourth copy, never used, started on the folder as a trial run'
    Stop-Copies
    $themed = @()
    if ($Theme) { $themed = @("--theme-$Theme") }
    $c = Start-Copy -Role 'c' -Data (Join-Path $Work 'c-data') -Device 'check-c|Loft PC' -LibraryFolder $Folder -AppArgs $themed
    Test-Ui 'the fourth copy''s window is up' { Find-Ui -Id 'Sidebar' }
    Test-Ui 'it took the folder''s library without a question: the page both copies edited is in its sidebar' {
        Get-UiId -Name 'Garden plan' -Prefix 'note:'
    }
    Test-Ui 'and so is the copy kept of the version that lost' {
        @(Get-UiTree) -match "'Garden plan \(from (Study|Kitchen) PC\)' id='note:"
    }
    Test-Ui 'nothing is wrong, so the foot of the sidebar says nothing of the folder' { -not (Find-UiShown -Id 'SidebarFolder') }

    Invoke-UiMenu 'File' "Library Location$Ellipsis"
    Test-Ui 'File > Library Location opens its window' { Find-Ui -Id 'LibraryLocation' }
    Test-Ui 'the window says where the library is kept' { (Get-UiValue -Id 'LibraryLocationPath') -eq $Folder }
    Test-Ui 'and that it is up to date, with the time it was last saved' {
        (Get-UiName -Id 'LibraryLocationState') -match '^Up to date\. Last saved to the folder at .+\.$'
    }
    Test-Ui 'a trial run says it is one' { (Get-UiName -Id 'LibraryLocationTrial') -eq 'This is a trial run. It uses only the folder it was started with.' }
    Test-Ui 'and can choose no other folder, nor stop using this one' {
        ((Find-Ui -Id 'LibraryLocationChoose') -match 'DISABLED') -and ((Find-Ui -Id 'LibraryLocationStop') -match 'DISABLED')
    }
    & (Join-Path $E2e 'capture.ps1') -Out (Join-Path $Work 'shots') -Prefix 'location' 6>&1 | Out-Null
    Invoke-Ui -Id 'LibraryLocationDone'
    Test-Ui 'Done puts the window away' { -not (Find-Ui -Id 'LibraryLocation') }

    Write-Host '==> The folder taken away, and put back'
    $away = Join-Path $Work 'library taken away'
    Rename-Item $Folder $away
    # The watcher says the folder went, or the minute's tick finds it gone.
    Test-Ui 'the foot of the sidebar says the folder cannot be reached' {
        Wait-Ui { (Get-UiName -Id 'SidebarFolder') -like "The folder can't be reached.*" } -Milliseconds 90000
    }
    Test-Ui 'the notes are still there: the app works from its own copy' { Get-UiId -Name 'Garden plan' -Prefix 'note:' }
    Invoke-Ui -Id 'SidebarFolder'
    Test-Ui 'a click on the line opens Library Location, which says the same' {
        (Get-UiName -Id 'LibraryLocationState') -like "The folder can't be reached. Your notes are safe on this PC*"
    }
    & (Join-Path $E2e 'capture.ps1') -Out (Join-Path $Work 'shots') -Prefix 'unreachable' 6>&1 | Out-Null
    Rename-Item $away $Folder
    # Retried by the minute's tick: the watcher starts no round while the folder cannot be reached.
    Test-Ui 'put back, the folder is caught up with by itself' {
        Wait-Ui { (Get-UiName -Id 'LibraryLocationState') -match '^Up to date\.' } -Milliseconds 120000
    }
    Test-Ui 'and the foot of the sidebar says nothing more' { -not (Find-UiShown -Id 'SidebarFolder') }
    Invoke-Ui -Id 'LibraryLocationDone'

    Invoke-UiMenu 'File' 'Exit'
    $statusC = Wait-Copy $c 30
    Test-Ui 'the fourth copy quits by File > Exit, its last round over in time' { $statusC -eq 0 }
    Test-Ui 'and its log does not say it quit before the last round was over' {
        -not [bool](Select-String -Path (Join-Path $Work 'c.app.log') -SimpleMatch 'quit before the last round was over' -Quiet)
    }
}
finally {
    Stop-Copies
}

Show-UiResults
if ($script:UiFailed.Count -eq 0) {
    Write-Host 'FOLDER CHECK PASSED'
    if (-not $Keep) { Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue }
}
else {
    Write-Host "the work folder is kept at $Work"
}
exit $script:UiFailed.Count
