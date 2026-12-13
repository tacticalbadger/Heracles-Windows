<#
.SYNOPSIS
    Drives the built app through a whiteboard and says what passed.

.DESCRIPTION
        tools\e2e\check-whiteboard.ps1 [-Exe <path>]

    Resets the fixture, starts the app on it with a few seeded notes, and
    checks a whiteboard in the real window: the seeded board shows its
    things, the bar chooses a tool, a card and a shape are made in the
    middle of what is in view, the card is typed in, a colour is chosen,
    the board is zoomed, the Whiteboard and Edit menus act on it, a second
    pane on the same board follows, the board is written out as a picture
    and as a PDF through the system's dialog, what was made is there after
    a restart, a board in the trash cannot be changed, and File > New
    Whiteboard makes an empty one.

    Everything goes through UI Automation patterns: the mouse and keyboard
    are not touched, and neither is the clipboard. Windows of the app do
    come to the front. Exit code: the number of checks that failed.

    Not covered, because they need a real mouse or keyboard: every drag
    (moving, sizing, a box, an arrow, the pen, panning), the wheel, the
    keys, a note dragged from the sidebar, and copy and paste. The unit
    tests make the same calls the mouse makes, with real views in no
    window. "Invoke" on the board stands in for a click in its middle, and
    on a thing for a double-click on it.
#>
[CmdletBinding()]
param(
    [string]$Exe
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$E2e = $PSScriptRoot
$Root = Split-Path -Parent (Split-Path -Parent $E2e)
$Fixture = Join-Path $Root 'build\e2e'
$Files = Join-Path $Fixture 'files'
$LogFile = Join-Path $Fixture 'heracles.log'
$Ellipsis = [string][char]0x2026
. (Join-Path $E2e 'ui-check.ps1')

function Get-Fixture-Processes {
    @(Get-Process -Name 'Heracles' -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and $_.Path.StartsWith((Join-Path $Root 'build') + '\', [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
        })
}

function Stop-Fixture-Processes {
    $running = Get-Fixture-Processes
    $running | Stop-Process -Force
    $running | ForEach-Object { try { $_.WaitForExit(5000) | Out-Null } catch { } }
}

function Start-App {
    param([string[]]$AppArgs = @())
    $launch = @{ Wait = 0 }
    if ($Exe) { $launch.Exe = $Exe }
    & (Join-Path $E2e 'launch.ps1') @launch @AppArgs 6>&1 | Out-Null
}

function Get-Panes { @(Get-UiIds -Prefix 'Pane:' | ForEach-Object { $_ -replace '^Pane:', '' } | Select-Object -Unique) }

function Exit-App {
    Invoke-UiMenu 'File' 'Exit'
    $null = Wait-Ui { @(Get-Fixture-Processes).Count -eq 0 } 5000
}

# Answer one of the system's file dialogs: put a name in its box and press its button.
function Complete-FileDialog {
    param([string]$Title, [string]$NameBox, [string]$Button, [string]$Answer)
    if (-not (Wait-Ui { Find-Ui -Name $Title } 8000)) { throw "the dialog '$Title' did not open" }
    Start-Sleep -Milliseconds 400
    Set-UiValue $NameBox $Answer
    Start-Sleep -Milliseconds 200
    Invoke-Ui -Name $Button
    $null = Wait-Ui { -not (Find-Ui -Name $Title) } 8000
}

# The things on the board a pane shows, by their automation ids.
function Get-Things { param([string]$Pane) @(Get-UiIds -Prefix 'BoardThing:' -Within "Whiteboard:$Pane" | Select-Object -Unique) }

# What a board says of itself: "6 things, 1 selected, select, 100%".
function Get-BoardStatus { param([string]$Pane) Get-UiStatus "Whiteboard:$Pane" }

# How far a board is zoomed, as its bar says it: 125 for "125%".
function Get-Zoom {
    $said = Get-UiStatus 'BoardZoom'
    if ($said -and $said -match '^(\d+)%$') { return [int]$Matches[1] }
    return $null
}

function Test-Bytes {
    param([string]$Path, [byte[]]$Start)
    if (-not (Test-Path $Path)) { return $false }
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt $Start.Length) { return $false }
    for ($index = 0; $index -lt $Start.Length; $index++) { if ($bytes[$index] -ne $Start[$index]) { return $false } }
    return $true
}

# Something that should be there and is not ends the run. The app is not
# left running for that: the next build could not replace it.
trap {
    Write-Host "FAIL  the check stopped: $_"
    Show-UiResults
    Stop-Fixture-Processes
    exit ($script:UiFailed.Count + 1)
}

Stop-Fixture-Processes
& (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
if (Test-Path $Files) { Remove-Item $Files -Recurse -Force }
New-Item -ItemType Directory -Force $Files | Out-Null

Start-App -AppArgs @('--e2e-seed')
if (-not (Wait-Ui { Find-Ui -Id 'Sidebar' } 15000)) { Write-Host 'FAIL  the window did not appear'; exit 1 }

# --- 1. The seeded board shows what is on it ---
$board = (Get-UiId -Name 'Harbour board' -Prefix 'note:' -Within 'Sidebar') -replace '^note:', ''
Test-Ui 'the seeded whiteboard is in the sidebar' { $board }
Select-Ui "note:$board"
$pane = @(Get-Panes)[0]
Test-Ui 'a whiteboard shows its canvas, and no page' { (Find-UiShown -Id "Whiteboard:$pane") -and -not (Find-Ui -Id "NoteText:$pane") }
Test-Ui 'every thing on it is there to be found' {
    $things = Get-Things $pane
    @('seed-shape', 'seed-card', 'seed-sticky', 'seed-link', 'seed-arrow', 'seed-ink' | Where-Object { $things -contains "BoardThing:$_" }).Count -eq 6
}
Test-Ui 'each says what it is' {
    (Get-UiName 'BoardThing:seed-shape') -eq 'Rectangle' -and (Get-UiName 'BoardThing:seed-card') -eq 'Card' -and
    (Get-UiName 'BoardThing:seed-sticky') -eq 'Sticky note' -and (Get-UiName 'BoardThing:seed-arrow') -eq 'Arrow' -and
    (Get-UiName 'BoardThing:seed-ink') -eq 'Drawing'
}
Test-Ui 'a link is named for its note' { (Get-UiName 'BoardThing:seed-link') -eq 'Trip' }
Test-Ui 'a card holds a real note''s blocks' {
    (Get-UiId -Name 'Friday' -Prefix 'Block:' -Within 'BoardThing:seed-card') -and (Get-UiId -Name 'Book the ferry' -Prefix 'Block:' -Within 'BoardThing:seed-card')
}
Test-Ui 'the board says how many things it has, the tool in hand and the zoom' { (Get-BoardStatus $pane) -match '^6 things, select, \d+%$' }

# --- 2. The bar: tools, and making things ---
Test-Ui 'the bar: Select is the tool in hand' { (Get-UiStatus 'BoardTool:select') -eq 'chosen' }
Invoke-Ui -Id 'BoardTool:card'
Test-Ui 'the bar: choosing Card puts it in hand' { (Get-UiStatus 'BoardTool:card') -eq 'chosen' -and (Get-UiStatus 'BoardTool:select') -ne 'chosen' -and (Get-BoardStatus $pane) -match ', card, ' }
$before = Get-Things $pane
Invoke-Ui -Id "Whiteboard:$pane"
Test-Ui 'a card is made in the middle of what is in view, and typed in at once' {
    @(Get-Things $pane).Count -eq 7 -and (Get-BoardStatus $pane) -match '^7 things, 1 selected, typing in a card, select, '
}
$card = @(Get-Things $pane | Where-Object { $before -notcontains $_ })[0]
Test-Ui 'the tool is put down once the card is made' { (Get-UiStatus 'BoardTool:select') -eq 'chosen' }
Test-Ui 'the new card says it is being typed in' { $card -and (Get-UiStatus $card) -eq 'typing' }
$line = @(Get-UiIds -Prefix 'Block:' -Within $card)[0]
Test-Ui 'the new card has a line to write on' { $line }
Set-UiValue $line 'Tide tables for the week'
Test-Ui 'words set in the card are the card''s' { Get-UiId -Name 'Tide tables for the week' -Prefix 'Block:' -Within $card }

Invoke-Ui -Id 'BoardTool:shape.ellipse'
$before = Get-Things $pane
Invoke-Ui -Id "Whiteboard:$pane"
$shape = @(Get-Things $pane | Where-Object { $before -notcontains $_ })[0]
Test-Ui 'an ellipse is made, and choosing a tool ended the typing' {
    $shape -and (Get-UiName $shape) -eq 'Ellipse' -and (Get-BoardStatus $pane) -match '^8 things, 1 selected, select, '
}
Test-Ui 'the shape that was made is the one selected' { (Get-UiStatus $shape) -eq 'selected' -and (Get-UiStatus $card) -ne 'typing' }

# --- 3. Colour ---
Invoke-Ui -Id 'BoardColour'
Test-Ui 'the colour button brings up the colours' { Find-Ui -Id 'BoardColour:pink' }
Invoke-Ui -Id 'BoardColour:pink'
Test-Ui 'a colour chosen is the colour of what is made next' { (Get-UiStatus 'BoardColour') -eq 'pink' }
# The colours' menu is a window of its own. For a moment while it closes
# (a third of a second on the x64 build, which runs under emulation here)
# some of the main window's own things are not found.
$null = Wait-Ui { Find-Ui -Id 'BoardZoomFit' } 5000

# --- 4. Zoom ---
Invoke-Ui -Id 'BoardZoomFit'
$fitted = Get-Zoom
Test-Ui 'the bar says how far the board is zoomed' { $fitted -and $fitted -le 100 }
Invoke-Ui -Id 'BoardZoomIn'
Test-Ui 'zoom in: a quarter closer' { ($zoomed = Get-Zoom) -and [Math]::Abs($zoomed - $fitted * 1.25) -le 1 }
Invoke-UiMenu 'View' 'Actual Size'
Test-Ui 'View > Actual Size: its true size' { (Get-Zoom) -eq 100 }
Invoke-UiMenu 'View' 'Zoom Out'
Test-Ui 'View > Zoom Out: a fifth further' { (Get-Zoom) -eq 80 }
Invoke-UiMenu 'View' 'Zoom to Fit'
Test-Ui 'View > Zoom to Fit: everything in view again' { (Get-Zoom) -le 100 -and (Get-BoardStatus $pane) -match ", $(Get-Zoom)%$" }

# --- 5. The Whiteboard and Edit menus ---
Invoke-Ui -Id 'BoardThing:seed-shape'
Test-Ui 'a thing that is activated is selected' { (Get-UiStatus 'BoardThing:seed-shape') -eq 'selected' -and (Get-BoardStatus $pane) -match ', 1 selected, ' }
Invoke-UiMenu 'Whiteboard' 'Duplicate'
Test-Ui 'Whiteboard > Duplicate: a copy, which is then the one selected' {
    @(Get-Things $pane).Count -eq 9 -and (Get-UiStatus 'BoardThing:seed-shape') -ne 'selected' -and (Get-BoardStatus $pane) -match '^9 things, 1 selected, '
}
Invoke-UiMenu 'Edit' 'Undo'
Test-Ui 'Edit > Undo: the copy is gone' { @(Get-Things $pane).Count -eq 8 }
Invoke-UiMenu 'Edit' 'Redo'
Test-Ui 'Edit > Redo: and back' { @(Get-Things $pane).Count -eq 9 }
Invoke-UiMenu 'Edit' 'Undo'
Invoke-UiMenu 'Whiteboard' 'Pen'
Test-Ui 'Whiteboard > Pen: the pen is in hand, on the bar too' { (Get-UiStatus 'BoardTool:pen') -eq 'chosen' }
Invoke-UiMenu 'Whiteboard' 'Select'
Test-Ui 'Whiteboard > Select: and put down again' { (Get-UiStatus 'BoardTool:select') -eq 'chosen' }

# --- 6. Two panes on one board keep in step ---
Invoke-UiMenu 'View' 'Split Right'
$right = @(Get-Panes | Where-Object { $_ -ne $pane })[0]
Test-Ui 'two panes: the second shows the same board' { $right -and (Get-BoardStatus $right) -match '^8 things, ' }
# The left pane's tool: its bar is the first found.
Invoke-Ui -Id 'BoardTool:sticky'
Invoke-Ui -Id "Whiteboard:$pane"
Test-Ui 'two panes: a sticky note made in one reaches the other once it is saved' {
    Wait-Ui { (Get-BoardStatus $pane) -match '^9 things, ' -and (Get-BoardStatus $right) -match '^9 things, ' } 6000
}

# --- 7. Written out, through the system's dialog ---
$picture = Join-Path $Files 'Harbour.png'
Invoke-UiMenu 'File' "Export Whiteboard as PNG$Ellipsis"
Complete-FileDialog 'Export Whiteboard as PNG' '1001' 'Save' $picture
Test-Ui 'export: the board is written as a picture where it was asked for' { Test-Bytes $picture ([byte[]](0x89, 0x50, 0x4E, 0x47)) }
$pdf = Join-Path $Files 'Harbour.pdf'
Invoke-UiMenu 'File' "Export Whiteboard as PDF$Ellipsis"
Complete-FileDialog 'Export Whiteboard as PDF' '1001' 'Save' $pdf
Test-Ui 'export: and as a PDF' { Test-Bytes $pdf ([byte[]](0x25, 0x50, 0x44, 0x46)) }

# --- 8. What was made is kept ---
Exit-App
Start-App
$null = Wait-Ui { Find-Ui -Id "Whiteboard:$pane" } 15000
Test-Ui 'kept: the board has its nine things after a restart' { (Get-BoardStatus $pane) -match '^9 things, ' }
Test-Ui 'kept: and the card has its words' { Get-UiId -Name 'Tide tables for the week' -Prefix 'Block:' -Within "Whiteboard:$pane" }
Test-Ui 'search finds the board by the words on a card' {
    Set-UiValue 'SidebarSearch' 'Tide tables'
    Wait-Ui { Find-Ui -Id "hit:$board" } 4000
}
Set-UiValue 'SidebarSearch' ''

# --- 9. A board in the trash cannot be changed ---
Invoke-UiMenu 'Note' 'Move to Trash'
Test-Ui 'trash: the tools of a board in the trash are off' { (Find-Ui -Id 'BoardTool:card') -match 'DISABLED' }
try { Invoke-Ui -Id 'BoardTool:card' } catch { }
try { Invoke-Ui -Id "Whiteboard:$pane" } catch { }
Test-Ui 'trash: and nothing is made on it' { (Get-BoardStatus $pane) -match '^9 things, ' }

# --- 10. A new whiteboard ---
Invoke-UiMenu 'File' 'New Whiteboard'
$focused = @(Get-Panes | Where-Object { (Get-BoardStatus $_) -match '^0 things, ' })[0]
Test-Ui 'File > New Whiteboard: an empty board, at its true size' { $focused -and (Get-BoardStatus $focused) -eq '0 things, select, 100%' }

Test-Ui 'the log holds no unhandled exception' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'unhandled exception') }
Test-Ui 'the log shows nothing going wrong' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'error shown') }
Exit-App

Show-UiResults
Stop-Fixture-Processes
exit $script:UiFailed.Count
