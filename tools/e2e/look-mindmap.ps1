<#
.SYNOPSIS
    Takes pictures of a mind map, in dark and in light, to be looked at.

.DESCRIPTION
        tools\e2e\look-mindmap.ps1

    Colour is in no automation tree, and neither is where a topic is
    drawn. This starts the app on a fresh fixture in each theme and saves,
    under build\e2e\shots:

        mindmap-<theme>-1.png            the seeded map, "Harbour map", as it opens
        mindmap-<theme>-2.png            a topic selected and a new one being typed in
        mindmap-<theme>-3.png            a topic's note open under it
        mindmap-<theme>-right.png        each shape in turn, each in another look:
        mindmap-<theme>-left.png         a tree to the right in Boxes, to the left
        mindmap-<theme>-org.png          in Soft, an org chart in Bold, a list in
        mindmap-<theme>-tree.png         Ink, a timeline in Classic and a fishbone
        mindmap-<theme>-timeline.png     in Boxes
        mindmap-<theme>-fishbone.png
        mindmap-<theme>-outline.png      the same topics as an outline
        mindmap-<theme>-find.png         Find in Mind Map, with a word found
        mindmap-<theme>-branch.png       a branch shown alone
        mindmap-<theme>-sheet-1.png      the first six of those side by side, smaller
        mindmap-<theme>-sheet-2.png      and the other six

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
$Ellipsis = [string][char]0x2026
. (Join-Path $E2e 'ui-check.ps1')
Add-Type -AssemblyName System.Drawing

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

# Several pictures side by side in one, three to a row, each half its size.
function Save-Sheet {
    param([string]$Name, [string[]]$Of)
    $pictures = @($Of | ForEach-Object { Join-Path $Shots $_ } | Where-Object { Test-Path $_ } | ForEach-Object { [System.Drawing.Image]::FromFile($_) })
    if ($pictures.Count -eq 0) { return }
    try {
        $width = [int]($pictures[0].Width / 2)
        $height = [int]($pictures[0].Height / 2)
        $rows = [int][Math]::Ceiling($pictures.Count / 3.0)
        $sheet = New-Object System.Drawing.Bitmap ($width * 3), ($height * $rows)
        $drawing = [System.Drawing.Graphics]::FromImage($sheet)
        $drawing.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        for ($index = 0; $index -lt $pictures.Count; $index++) {
            $drawing.DrawImage($pictures[$index], ($index % 3) * $width, [int][Math]::Floor($index / 3) * $height, $width, $height)
        }
        $drawing.Dispose()
        $sheet.Save((Join-Path $Shots $Name), [System.Drawing.Imaging.ImageFormat]::Png)
        $sheet.Dispose()
        Write-Host "   -> $(Join-Path $Shots $Name)"
    }
    finally { $pictures | ForEach-Object { $_.Dispose() } }
}

function Get-Panes { @(Get-UiIds -Prefix 'Pane:' | ForEach-Object { $_ -replace '^Pane:', '' } | Select-Object -Unique) }

# Choose from one of the bar's menus, and wait for the menu to go.
function Select-FromBar {
    param([string]$Button, [string]$Item)
    Invoke-Ui -Id $Button
    $null = Wait-Ui { Find-Ui -Id $Item } 4000
    Invoke-Ui -Id $Item
    $null = Wait-Ui { Find-Ui -Id 'MapZoomFit' } 5000
    Start-Sleep -Milliseconds 300
}

foreach ($theme in 'dark', 'light') {
    Stop-Fixture-Processes
    & (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
    & (Join-Path $E2e 'launch.ps1') -Wait 0 '--e2e-seed' "--theme-$theme" 6>&1 | Out-Null
    if (-not (Wait-Ui { Find-Ui -Id 'Sidebar' } 15000)) { Write-Host "the window did not appear ($theme)"; continue }
    Write-Host "$theme"

    Select-Ui (Get-UiId -Name 'Harbour map' -Prefix 'note:' -Within 'Sidebar')
    Start-Sleep -Milliseconds 1200
    $pane = @(Get-Panes)[0]
    Save-Shot "mindmap-$theme-1.png"

    # A topic's note, open under it.
    Invoke-Ui -Id 'MapTopic:seed-hotel'
    Invoke-Ui -Id 'MapDo:Note'
    Start-Sleep -Milliseconds 600
    Save-Shot "mindmap-$theme-3.png"

    # A topic being typed in, with the caret in its title.
    Invoke-Ui -Id 'MapTopic:seed-there'
    $before = @(Get-UiIds -Prefix 'MapTopic:' -Within "MindMap:$pane")
    Invoke-Ui -Id 'MapDo:AddChild'
    Start-Sleep -Milliseconds 300
    $made = @(Get-UiIds -Prefix 'MapTopic:' -Within "MindMap:$pane" | Where-Object { $before -notcontains $_ })[0]
    if ($made) { Set-UiValue $made 'Tide tables for the week' }
    Start-Sleep -Milliseconds 500
    Save-Shot "mindmap-$theme-2.png"

    # Each shape, each in another look.
    $looks = @{ right = 'boxes'; left = 'soft'; org = 'bold'; tree = 'ink'; timeline = 'classic'; fishbone = 'boxes' }
    foreach ($shape in 'right', 'left', 'org', 'tree', 'timeline', 'fishbone') {
        Invoke-Ui -Id 'MapTopic:seed-centre'
        Select-FromBar 'MapShape' "MapShape:$shape"
        Select-FromBar 'MapLook' "MapLook:$($looks[$shape])"
        Invoke-Ui -Id 'MapZoomFit'
        Start-Sleep -Milliseconds 500
        Save-Shot "mindmap-$theme-$shape.png"
    }

    # A branch alone, then the outline, then Find.
    Invoke-Ui -Id 'MapTopic:seed-centre'
    Select-FromBar 'MapShape' 'MapShape:map'
    Select-FromBar 'MapLook' 'MapLook:classic'
    Invoke-Ui -Id 'MapTopic:seed-stay'
    Invoke-UiMenu 'Mind Map' 'Show Branch Only'
    Start-Sleep -Milliseconds 500
    Save-Shot "mindmap-$theme-branch.png"
    Invoke-Ui -Id 'MapWholeMap'
    Invoke-Ui -Id 'MapViewOutline'
    Start-Sleep -Milliseconds 500
    Save-Shot "mindmap-$theme-outline.png"
    Invoke-Ui -Id 'MapViewMap'
    Invoke-Ui -Id 'MapZoomFit'
    Invoke-UiMenu 'Edit' "Find in Mind Map$Ellipsis"
    Set-UiValue 'MapFind' 'ferry'
    Start-Sleep -Milliseconds 300
    Invoke-Ui -Id 'MapFindNext'
    Start-Sleep -Milliseconds 500
    Save-Shot "mindmap-$theme-find.png"

    Save-Sheet "mindmap-$theme-sheet-1.png" @(
        "mindmap-$theme-1.png", "mindmap-$theme-2.png", "mindmap-$theme-3.png",
        "mindmap-$theme-right.png", "mindmap-$theme-left.png", "mindmap-$theme-org.png")
    Save-Sheet "mindmap-$theme-sheet-2.png" @(
        "mindmap-$theme-tree.png", "mindmap-$theme-timeline.png", "mindmap-$theme-fishbone.png",
        "mindmap-$theme-branch.png", "mindmap-$theme-outline.png", "mindmap-$theme-find.png")
}
Stop-Fixture-Processes
