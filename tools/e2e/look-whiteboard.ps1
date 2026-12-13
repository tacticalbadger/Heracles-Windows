<#
.SYNOPSIS
    Takes pictures of a whiteboard, of a PDF and of a table, in dark and in
    light, to be looked at.

.DESCRIPTION
        tools\e2e\look-whiteboard.ps1

    Colour is in no automation tree, and neither is where a thing is drawn.
    This starts the app on a fresh fixture in each theme and saves, under
    build\e2e\shots:

        whiteboard-<theme>-1.png   the seeded board, "Harbour board"
        whiteboard-<theme>-2.png   the same with a thing selected, and
                                   another typed in
        whiteboard-<theme>-3.png   zoomed in, with the colours' menu up
        pdf-<theme>-1.png          the seeded PDF, "Ferry timetable"
        pdf-<theme>-2.png          with its thumbnails, and a word found
        table-<theme>.png          the table in "Every kind of block",
                                   with the caret in a cell

    Goes through UI Automation only: no mouse, no keys. The app's window
    comes to the front.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$E2e = $PSScriptRoot
$Root = Split-Path -Parent (Split-Path -Parent $E2e)
$Shots = Join-Path $Root 'build\e2e\shots'
. (Join-Path $E2e 'ui-check.ps1')

function Stop-Fixture-Processes {
    $running = @(Get-Process -Name 'Heracles' -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and $_.Path.StartsWith((Join-Path $Root 'build') + '\', [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
        })
    $running | Stop-Process -Force
    $running | ForEach-Object { try { $_.WaitForExit(5000) | Out-Null } catch { } }
}

function Save-Shot {
    param([string]$Name)
    & (Join-Path $E2e 'capture.ps1') 6>&1 | Out-Null
    $taken = Join-Path $Shots 'shot-1.png'
    if (Test-Path $taken) {
        Copy-Item $taken (Join-Path $Shots $Name) -Force
        Write-Host "   -> $(Join-Path $Shots $Name)"
    }
}

function Get-Panes { @(Get-UiIds -Prefix 'Pane:' | ForEach-Object { $_ -replace '^Pane:', '' } | Select-Object -Unique) }

foreach ($theme in 'dark', 'light') {
    Stop-Fixture-Processes
    & (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
    & (Join-Path $E2e 'launch.ps1') -Wait 0 '--e2e-seed' "--theme-$theme" 6>&1 | Out-Null
    if (-not (Wait-Ui { Find-Ui -Id 'Sidebar' } 15000)) { Write-Host "the window did not appear ($theme)"; continue }
    Write-Host "$theme"

    # A whiteboard
    Select-Ui (Get-UiId -Name 'Harbour board' -Prefix 'note:' -Within 'Sidebar')
    Start-Sleep -Milliseconds 900
    $pane = @(Get-Panes)[0]
    Save-Shot "whiteboard-$theme-1.png"
    Invoke-Ui -Id 'BoardThing:seed-shape'
    Start-Sleep -Milliseconds 300
    Save-Shot "whiteboard-$theme-2.png"
    Invoke-Ui -Id 'BoardThing:seed-sticky'
    Start-Sleep -Milliseconds 300
    Invoke-Ui -Id 'BoardZoomIn'
    Invoke-Ui -Id 'BoardZoomIn'
    Start-Sleep -Milliseconds 300
    Invoke-Ui -Id 'BoardColour'
    Start-Sleep -Milliseconds 500
    Save-Shot "whiteboard-$theme-3.png"
    # Choosing a colour takes the menu away again.
    try { Invoke-Ui -Id 'BoardColour:yellow' } catch { }
    Start-Sleep -Milliseconds 300

    # A PDF
    Select-Ui (Get-UiId -Name 'Ferry timetable' -Prefix 'note:' -Within 'Sidebar')
    Start-Sleep -Milliseconds 900
    Save-Shot "pdf-$theme-1.png"
    Invoke-Ui -Id 'PdfThumbnailsToggle'
    Set-UiValue 'PdfFind' 'ferry'
    Invoke-Ui -Id 'PdfFindNext'
    Start-Sleep -Milliseconds 900
    Save-Shot "pdf-$theme-2.png"

    # A table
    Select-Ui (Get-UiId -Name 'Every kind of block' -Prefix 'note:' -Within 'Sidebar')
    Start-Sleep -Milliseconds 700
    $cell = Get-UiId -Name '2.4 kg' -Prefix 'Block:'
    if ($cell) {
        Set-UiFocus $cell
        Start-Sleep -Milliseconds 600
        Save-Shot "table-$theme.png"
    }
}
Stop-Fixture-Processes
