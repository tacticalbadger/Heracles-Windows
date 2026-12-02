<#
.SYNOPSIS
    Takes pictures of panes being arranged by dragging, to be looked at, in
    dark and in light. Uses the REAL mouse.

.DESCRIPTION
        tools\e2e\look-panes.ps1

    Resets the fixture, and for each theme starts the app on it, puts three
    notes side by side, and saves pictures under build\e2e\shots:

      panes-row-<theme>-1.png       three panes, each with its grip
      panes-held-<theme>-1.png      the third held over the last of the
                                    first one's lower edge: the lower half of
                                    all three is tinted
      panes-arranged-<theme>-1.png  let go there: two side by side over one
      panes-into-<theme>-1.png      the lower pane held over the middle of
                                    another: all of that pane is tinted

    The tint exists only while something is being dragged, and nothing but a
    mouse drags: a second copy of the harness holds the drag (ui.ps1 dragto
    -Hold) while this one takes the picture. So, like check-input.ps1, this
    moves the pointer on the desktop: leave the mouse and the keyboard alone
    for the minute it runs. Nothing is clicked when another program has the
    keyboard.

    Colours cannot be asserted from the automation tree, so this checks
    nothing: the pictures are for a person, or a session, to look at.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$E2e = $PSScriptRoot
$Root = Split-Path -Parent (Split-Path -Parent $E2e)
$Shots = Join-Path $Root 'build\e2e\shots'
$Ui = Join-Path $E2e 'ui.ps1'
. (Join-Path $E2e 'ui-check.ps1')
Add-Type -AssemblyName System.Windows.Forms

function Stop-Fixture-Processes {
    $running = @(Get-Process -Name 'Heracles' -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and $_.Path.StartsWith((Join-Path $Root 'build') + '\', [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
        })
    $running | Stop-Process -Force
    $running | ForEach-Object { try { $_.WaitForExit(5000) | Out-Null } catch { } }
}

# capture.ps1 saves one picture for each window of the app, newest first.
function Save-Shots {
    param([string]$Name)
    Get-ChildItem $Shots -Filter 'shot-*.png' -ErrorAction SilentlyContinue | Remove-Item -Force
    & (Join-Path $E2e 'capture.ps1') 6>&1 | Out-Null
    $number = 0
    foreach ($taken in @(Get-ChildItem $Shots -Filter 'shot-*.png' | Sort-Object Name)) {
        $number++
        $to = Join-Path $Shots ("{0}-{1}.png" -f $Name, $number)
        Copy-Item $taken.FullName $to -Force
        Write-Host "   -> $to"
    }
}

function Get-Panes { @(Get-UiIds -Prefix 'Pane:' | ForEach-Object { $_ -replace '^Pane:', '' } | Select-Object -Unique) }

# Where an element is on the screen, in pixels: left, top, width, height.
function Get-UiRect {
    param([string]$Id)
    $line = Find-Ui -Id $Id
    if ($line -and $line -match '\[(-?\d+),(-?\d+) (\d+)x(\d+)\]') { return @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], [int]$Matches[4]) }
    return $null
}

# A drag that is held where it would be let go, long enough for a picture
# of it, and then let go. The drag is another process's: this one is free
# to look meanwhile. The picture is taken once the pointer has got there.
function Save-Held {
    param([string]$From, [string]$To, [int]$Down = 0, [string]$Name)
    $rect = Get-UiRect $To
    if (-not $rect) { Write-Host "   (nowhere to hold it: $To)"; return }
    $x = [int]($rect[0] + $rect[2] / 2); $y = [int]($rect[1] + $rect[3] / 2) + $Down
    $drag = Start-Process -FilePath 'powershell.exe' -PassThru -WindowStyle Hidden -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$Ui`"", 'dragto', '-Id', $From, '-ToId', $To, '-ToY', "$Down", '-Hold', '5000')
    $waited = [System.Diagnostics.Stopwatch]::StartNew()
    $there = $false
    while (-not $there -and $waited.ElapsedMilliseconds -lt 20000 -and -not $drag.HasExited) {
        $at = [System.Windows.Forms.Cursor]::Position
        $there = [Math]::Abs($at.X - $x) -le 6 -and [Math]::Abs($at.Y - $y) -le 6
        if (-not $there) { Start-Sleep -Milliseconds 50 }
    }
    if ($there) {
        Start-Sleep -Milliseconds 500
        Save-Shots $Name
    }
    else { Write-Host "   (the drag did not get to $To; no picture of it)" }
    $drag.WaitForExit(20000) | Out-Null
    Start-Sleep -Milliseconds 600
}

foreach ($theme in 'dark', 'light') {
    Stop-Fixture-Processes
    & (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
    & (Join-Path $E2e 'launch.ps1') -Wait 0 '--e2e-seed' "--theme-$theme" 6>&1 | Out-Null
    if (-not (Wait-Ui { Find-Ui -Id 'Sidebar' } 15000)) { Write-Host "the window did not appear ($theme)"; continue }
    Write-Host "$theme"

    # Three notes side by side: a page, a board, a page.
    Select-Ui (Get-UiId -Name 'Trip' -Prefix 'note:' -Within 'Sidebar')
    $first = @(Get-Panes)[0]
    Invoke-UiMenu 'View' 'Split Right'
    Select-Ui (Get-UiId -Name 'Packing' -Prefix 'note:' -Within 'Sidebar')
    $second = @(Get-Panes | Where-Object { $_ -ne $first })[0]
    Invoke-UiMenu 'View' 'Split Right'
    Select-Ui (Get-UiId -Name 'Budget' -Prefix 'note:' -Within 'Sidebar')
    $third = @(Get-Panes | Where-Object { $_ -ne $first -and $_ -ne $second })[0]
    Start-Sleep -Milliseconds 700
    Save-Shots "panes-row-$theme"

    # Held on the last of the first pane's lower edge, which is the lower
    # edge of all three, and let go there.
    & $Ui foreground 6>&1 | Out-Null
    $rect = Get-UiRect "Pane:$first"
    Save-Held -From "PaneGrip:$third" -To "Pane:$first" -Down ([int]($rect[3] / 2) - 6) -Name "panes-held-$theme"
    Save-Shots "panes-arranged-$theme"

    # Then held over the middle of the board: it would join that pane's tabs.
    Save-Held -From "PaneGrip:$third" -To "Pane:$second" -Name "panes-into-$theme"
}
Stop-Fixture-Processes
