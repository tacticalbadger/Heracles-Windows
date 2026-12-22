<#
.SYNOPSIS
    Drives the built app through a mind map and says what passed.

.DESCRIPTION
        tools\e2e\check-mindmap.ps1 [-Exe <path>]

    Resets the fixture, starts the app on it with a few seeded notes, and
    checks a mind map in the real window: the seeded map shows its topics
    and says what each carries, the bar adds a child and a sibling and the
    title box takes their names, a checkbox, a colour, a shape and a look
    are chosen, a boundary and a summary are made, a note is written, the
    Mind Map, Edit and View menus act on it, the outline and Find work, a
    second pane on the same map follows, the map is written out as a PDF,
    a picture, OPML and Markdown through the system's dialog, a page is
    made of the map and a map of a page, what was made is there after a
    restart, a map in the trash cannot be changed, and File > New Mind Map
    makes one that takes its centre's first title as its name.

    Everything goes through UI Automation patterns: the mouse and keyboard
    are not touched, and neither is the clipboard. Windows of the app do
    come to the front. Exit code: the number of checks that failed.

    Not covered, because they need a real mouse or keyboard: every drag,
    the wheel, the keys (Tab, Enter, the arrows, a slash), the right-click
    menu, a note or a picture dragged in, and copy and paste. The unit
    tests make the same calls the mouse and the keys make, with real views
    in no window, and check-input.ps1 presses a few of the keys for real.
    "Invoke" on a topic stands in for a click on it.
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

# The topics a pane's map shows, by their automation ids.
function Get-Topics { param([string]$Pane) @(Get-UiIds -Prefix 'MapTopic:' -Within "MindMap:$Pane" | Select-Object -Unique) }

# What a map says of itself: "10 topics, 1 boundary, 1 relationship, 0 selected, map, classic, 100%".
function Get-MapStatus { param([string]$Pane) Get-UiStatus "MindMap:$Pane" }

# How many topics a map says it has.
function Get-TopicCount {
    param([string]$Pane)
    $said = Get-MapStatus $Pane
    if ($said -and $said -match '^(\d+) topics?') { return [int]$Matches[1] }
    return -1
}

# How far a map is zoomed, as its bar says it: 125 for "125%".
function Get-Zoom {
    $said = Get-UiStatus 'MapZoom'
    if ($said -and $said -match '^(\d+)%$') { return [int]$Matches[1] }
    return $null
}

# The topic of a pane's map with a title, as "MapTopic:<id>".
function Get-Topic { param([string]$Pane, [string]$Title) Get-UiId -Name $Title -Prefix 'MapTopic:' -Within "MindMap:$Pane" }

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

# --- 1. The seeded map shows what is on it ---
$map = (Get-UiId -Name 'Harbour map' -Prefix 'note:' -Within 'Sidebar') -replace '^note:', ''
Test-Ui 'the seeded mind map is in the sidebar' { $map }
Select-Ui "note:$map"
$pane = @(Get-Panes)[0]
Test-Ui 'a mind map shows its canvas, and no page' { (Find-UiShown -Id "MindMap:$pane") -and -not (Find-Ui -Id "NoteText:$pane") }
Test-Ui 'every topic on it is there to be found' {
    $topics = Get-Topics $pane
    @('seed-centre', 'seed-there', 'seed-ferry', 'seed-car', 'seed-sum', 'seed-stay', 'seed-hotel', 'seed-walk', 'seed-picture', 'seed-ideas' |
        Where-Object { $topics -contains "MapTopic:$_" }).Count -eq 10
}
Test-Ui 'each is named by its title' {
    (Get-UiName 'MapTopic:seed-centre') -eq 'Harbour trip' -and (Get-UiName 'MapTopic:seed-ferry') -eq 'Ferry at nine' -and
    (Get-UiName 'MapTopic:seed-sum') -eq 'Booked by May'
}
Test-Ui 'a topic that stands for a note is named for the note' { (Get-UiName 'MapTopic:seed-walk') -match 'Trip$' }
Test-Ui 'each says what it carries' {
    (Get-UiStatus 'MapTopic:seed-ferry') -match 'to do' -and (Get-UiStatus 'MapTopic:seed-car') -match 'done' -and
    (Get-UiStatus 'MapTopic:seed-car') -match 'labels booked' -and (Get-UiStatus 'MapTopic:seed-stay') -match 'colour blue' -and
    (Get-UiStatus 'MapTopic:seed-hotel') -match 'note' -and (Get-UiStatus 'MapTopic:seed-walk') -match 'link' -and
    (Get-UiStatus 'MapTopic:seed-picture') -match 'picture' -and (Get-UiStatus 'MapTopic:seed-ideas') -match 'floating' -and
    (Get-UiStatus 'MapTopic:seed-sum') -match 'summary' -and (Get-UiStatus 'MapTopic:seed-centre') -match 'centre'
}
Test-Ui 'the map says what it holds, its shape, its look and the zoom' {
    (Get-MapStatus $pane) -match '^10 topics, 1 boundary, 1 relationship, 0 selected, map, classic, \d+%$'
}
Test-Ui 'with nothing selected the bar offers nothing to add' { (Find-Ui -Id 'MapDo:AddChild') -match 'DISABLED' }

# --- 2. The bar: a child and a sibling, named in the title's box ---
Invoke-Ui -Id 'MapTopic:seed-there'
Test-Ui 'a topic that is activated is selected' { (Get-UiStatus 'MapTopic:seed-there') -match 'selected' -and (Get-MapStatus $pane) -match ', 1 selected, ' }
$before = Get-Topics $pane
Invoke-Ui -Id 'MapDo:AddChild'
Test-Ui 'the bar: Add Child makes a topic, with the caret in its title' {
    (Get-TopicCount $pane) -eq 11 -and (Get-MapStatus $pane) -match ', typing' -and (Find-UiShown -Id 'MapTitle')
}
$child = @(Get-Topics $pane | Where-Object { $before -notcontains $_ })[0]
Test-Ui 'the new topic is the one selected, and says it is being typed in' { $child -and (Get-UiStatus $child) -match 'selected, typing' }
Set-UiValue $child 'Tide tables'
Test-Ui 'what is typed in the box is the topic''s title at once' { Wait-Ui { (Get-UiName $child) -eq 'Tide tables' } 3000 }
$before = Get-Topics $pane
Invoke-Ui -Id 'MapDo:AddSibling'
$sibling = @(Get-Topics $pane | Where-Object { $before -notcontains $_ })[0]
Test-Ui 'the bar: Add Sibling ends that typing and begins another' {
    $sibling -and (Get-TopicCount $pane) -eq 12 -and (Get-UiStatus $sibling) -match 'typing' -and (Get-UiStatus $child) -notmatch 'typing'
}
Set-UiValue $sibling 'Harbour master'
Test-Ui 'and the sibling takes its name' { Wait-Ui { (Get-UiName $sibling) -eq 'Harbour master' } 3000 }

# --- 3. What a topic carries ---
Invoke-Ui -Id 'MapDo:Checkbox'
Test-Ui 'the bar: Checkbox gives the topic being typed in a box to tick' { (Get-UiStatus $sibling) -match 'to do' }
Invoke-Ui -Id 'MapColour'
Test-Ui 'the colour button brings up the colours' { Find-Ui -Id 'MapColour:red' }
Invoke-Ui -Id 'MapColour:red'
# A menu is a window of its own: for a moment while it closes some of the
# main window's own things are not found.
$null = Wait-Ui { Find-Ui -Id 'MapZoomFit' } 5000
Test-Ui 'a colour chosen is the topic''s, and the bar shows it' { (Get-UiStatus $sibling) -match 'colour red' -and (Get-UiStatus 'MapColour') -eq 'red' }
Invoke-UiMenu 'Mind Map' 'Checkbox'
Test-Ui 'Mind Map > Checkbox: and the box is taken away again' { (Get-UiStatus $sibling) -notmatch 'to do' }
Invoke-Ui -Id 'MapDo:Note'
Test-Ui 'the bar: Note opens the topic''s note' { (Get-MapStatus $pane) -match ', note' }
$line = @(Get-UiIds -Prefix 'Block:' -Within "MindMap:$pane")[0]
Test-Ui 'the note has a line to write on' { $line }
if ($line) { Set-UiValue $line 'Ask about the tide' }
Invoke-Ui -Id $child
Test-Ui 'choosing another topic closes the note, and the topic keeps it' {
    (Get-MapStatus $pane) -notmatch ', note' -and (Get-UiStatus $sibling) -match 'note'
}

# --- 4. Between topics: a boundary and a summary ---
Invoke-Ui -Id 'MapDo:Boundary'
Test-Ui 'the bar: Boundary puts one round the selected topic' { (Get-MapStatus $pane) -match ', 2 boundaries, ' }
Invoke-UiMenu 'Edit' 'Undo'
Test-Ui 'Edit > Undo: the boundary is gone' { (Get-MapStatus $pane) -match ', 1 boundary, ' }
Invoke-UiMenu 'Edit' 'Redo'
Test-Ui 'Edit > Redo: and back' { (Get-MapStatus $pane) -match ', 2 boundaries, ' }
Invoke-Ui -Id 'MapTopic:seed-hotel'
Invoke-UiMenu 'Mind Map' 'Summary'
Test-Ui 'Mind Map > Summary: a topic that sums up the one selected' {
    (Get-TopicCount $pane) -eq 13 -and @(Get-Topics $pane | Where-Object { (Get-UiStatus $_) -match '^summary' }).Count -eq 2
}
# A topic just made and given no title goes when the caret leaves it.
$summary = @(Get-Topics $pane | Where-Object { (Get-UiStatus $_) -match '^summary.*typing' })[0]
if ($summary) { Set-UiValue $summary 'Both nights' }
Test-Ui 'and the summary takes its name' { $summary -and (Wait-Ui { (Get-UiName $summary) -eq 'Both nights' } 3000) }

# --- 5. The shape and the look ---
Invoke-Ui -Id 'MapTopic:seed-centre'
Invoke-Ui -Id 'MapShape'
Test-Ui 'the shape button brings up the shapes' { Find-Ui -Id 'MapShape:org' }
Invoke-Ui -Id 'MapShape:org'
$null = Wait-Ui { Find-Ui -Id 'MapZoomFit' } 5000
Test-Ui 'a shape chosen with the centre selected is the map''s' { (Get-MapStatus $pane) -match ', org, classic, ' -and (Get-UiStatus 'MapShape') -eq 'org' }
Invoke-Ui -Id 'MapLook'
Test-Ui 'the look button brings up the looks' { Find-Ui -Id 'MapLook:ink' }
Invoke-Ui -Id 'MapLook:ink'
$null = Wait-Ui { Find-Ui -Id 'MapZoomFit' } 5000
Test-Ui 'a look chosen is the whole map''s' { (Get-MapStatus $pane) -match ', org, ink, ' -and (Get-UiStatus 'MapLook') -eq 'ink' }
Invoke-Ui -Id 'MapTopic:seed-there'
Invoke-UiMenu 'Mind Map' 'Fold'
Test-Ui 'Mind Map > Fold: a folded topic hides what is under it' {
    (Get-UiStatus 'MapTopic:seed-there') -match 'folded' -and -not (@(Get-Topics $pane) -contains 'MapTopic:seed-ferry')
}
Invoke-UiMenu 'Mind Map' 'Unfold All'
Test-Ui 'Mind Map > Unfold All: and shows it again' { @(Get-Topics $pane) -contains 'MapTopic:seed-ferry' }
Invoke-UiMenu 'Mind Map' 'Show Branch Only'
Test-Ui 'Mind Map > Show Branch Only: the branch alone' {
    (Get-MapStatus $pane) -match ', branch' -and -not (@(Get-Topics $pane) -contains 'MapTopic:seed-stay') -and (Find-UiShown -Id 'MapWholeMap')
}
Invoke-Ui -Id 'MapWholeMap'
Test-Ui 'the button over the map shows the whole map again' { (Get-MapStatus $pane) -notmatch ', branch' -and (@(Get-Topics $pane) -contains 'MapTopic:seed-stay') }

# --- 6. Zoom, and the outline ---
Invoke-Ui -Id 'MapZoomFit'
$fitted = Get-Zoom
Test-Ui 'the bar says how far the map is zoomed' { $fitted -and $fitted -le 100 }
Invoke-UiMenu 'View' 'Actual Size'
Test-Ui 'View > Actual Size: its true size' { (Get-Zoom) -eq 100 }
Invoke-Ui -Id 'MapZoomIn'
Test-Ui 'zoom in: a quarter closer' { (Get-Zoom) -eq 125 }
Invoke-UiMenu 'View' 'Zoom Out'
Invoke-UiMenu 'View' 'Zoom Out'
Test-Ui 'View > Zoom Out: a fifth further each time' { (Get-Zoom) -eq 80 }
Invoke-UiMenu 'View' 'as Outline'
Test-Ui 'View > as Outline: the same topics as a list, at its true size' {
    (Get-MapStatus $pane) -match ', outline, ink, 100%' -and (Get-TopicCount $pane) -eq 13 -and (Get-UiStatus 'MapViewOutline') -eq 'chosen'
}
Test-Ui 'the outline does not zoom' { (Find-Ui -Id 'MapZoomIn') -match 'DISABLED' }
Invoke-Ui -Id 'MapViewMap'
Test-Ui 'the bar: Map shows the map again' { (Get-MapStatus $pane) -match ', org, ink, ' -and (Get-UiStatus 'MapViewMap') -eq 'chosen' }

# --- 7. Find ---
Invoke-UiMenu 'Edit' "Find in Mind Map$Ellipsis"
Test-Ui 'Edit > Find in Mind Map: the field is in the bar' { (Find-UiShown -Id 'MapFind') -and (Get-MapStatus $pane) -match ', found' }
Set-UiValue 'MapFind' 'tide'
Test-Ui 'what is typed is found, in titles and in notes' { Wait-Ui { (Get-UiStatus 'MapFound') -match '^2 matches$' } 3000 }
Invoke-Ui -Id 'MapFindNext'
Test-Ui 'Next goes to the first, which is then the one selected' { (Get-UiStatus 'MapFound') -eq '1 of 2' -and (Get-MapStatus $pane) -match ', 1 selected, ' }
Set-UiValue 'MapFind' 'zebra'
Test-Ui 'and what is nowhere is said to be nowhere' { Wait-Ui { (Get-UiStatus 'MapFound') -eq 'No matches' } 3000 }
Invoke-Ui -Id 'MapFindDone'
Test-Ui 'Done puts the field away' { -not (Find-UiShown -Id 'MapFind') }

# --- 8. Two panes on one map keep in step ---
Invoke-UiMenu 'View' 'Split Right'
$right = @(Get-Panes | Where-Object { $_ -ne $pane })[0]
Test-Ui 'two panes: the second shows the same map' { $right -and (Get-TopicCount $right) -eq 13 }
Invoke-Ui -Id "MapTopic:seed-ideas"
# The left pane's bar is the first found.
$before = Get-Topics $pane
Invoke-Ui -Id 'MapDo:AddChild'
Set-UiValue (@(Get-Topics $pane | Where-Object { $before -notcontains $_ })[0]) 'Kayaks'
Test-Ui 'two panes: a topic made and named in one reaches the other once it is saved' {
    Wait-Ui { (Get-TopicCount $pane) -eq 14 -and (Get-TopicCount $right) -eq 14 -and (Get-Topic $right 'Kayaks') } 6000
}

# --- 9. Written out, through the system's dialog ---
$pdf = Join-Path $Files 'Harbour.pdf'
Invoke-UiMenu 'File' "Export Mind Map as PDF$Ellipsis"
Complete-FileDialog 'Export Mind Map as PDF' '1001' 'Save' $pdf
Test-Ui 'export: the map is written as a PDF where it was asked for' { Test-Bytes $pdf ([byte[]](0x25, 0x50, 0x44, 0x46)) }
$picture = Join-Path $Files 'Harbour.png'
Invoke-UiMenu 'File' "Export Mind Map as PNG$Ellipsis"
Complete-FileDialog 'Export Mind Map as PNG' '1001' 'Save' $picture
Test-Ui 'export: as a picture' { Test-Bytes $picture ([byte[]](0x89, 0x50, 0x4E, 0x47)) }
$opml = Join-Path $Files 'Harbour.opml'
Invoke-UiMenu 'File' "Export Mind Map as OPML$Ellipsis"
Complete-FileDialog 'Export Mind Map as OPML' '1001' 'Save' $opml
Test-Ui 'export: as OPML, with what was just typed' {
    (Test-Path $opml) -and ((Get-Content $opml -Raw) -match '<opml') -and ((Get-Content $opml -Raw) -match 'Kayaks') -and ((Get-Content $opml -Raw) -match 'Ferry at nine')
}
$markdown = Join-Path $Files 'Harbour.md'
Invoke-UiMenu 'File' "Export as Markdown$Ellipsis"
Complete-FileDialog 'Export as Markdown' '1001' 'Save' $markdown
Test-Ui 'export: and as Markdown, by the item a page goes out by' {
    (Test-Path $markdown) -and ((Get-Content $markdown -Raw) -match 'Getting there') -and ((Get-Content $markdown -Raw) -match 'Kayaks')
}

# --- 10. A page of the map, and a map of a page ---
Invoke-UiMenu 'Note' 'Make a Page of This Mind Map'
Test-Ui 'Note > Make a Page of This Mind Map: a page, opened, with the topics as its text' {
    Wait-Ui { (Get-UiId -Name 'Getting there' -Prefix 'Block:') -and (Get-UiId -Name 'Kayaks' -Prefix 'Block:') } 5000
}
$before = @(Get-UiIds -Prefix 'note:' -Within 'Sidebar')
Invoke-UiMenu 'Note' 'Make a Mind Map of This Page'
Test-Ui 'Note > Make a Mind Map of This Page: a map again, opened beside the page in the sidebar' {
    Wait-Ui { @(Get-UiIds -Prefix 'note:' -Within 'Sidebar').Count -eq ($before.Count + 1) -and @(Get-UiIds -Prefix 'MapTopic:' | Where-Object { (Get-UiName $_) -eq 'Kayaks' }).Count -ge 1 } 5000
}

# --- 11. What was made is kept ---
Exit-App
Start-App
$null = Wait-Ui { Find-Ui -Id "MindMap:$right" } 15000
Test-Ui 'kept: the map has its fourteen topics after a restart, its shape and its look' {
    (Get-TopicCount $right) -eq 14 -and (Get-MapStatus $right) -match ', org, ink, '
}
Test-Ui 'kept: and the topic its note and its colour' {
    ($kept = Get-Topic $right 'Harbour master') -and (Get-UiStatus $kept) -match 'colour red' -and (Get-UiStatus $kept) -match 'note'
}
Test-Ui 'search finds the map by a topic''s title' {
    Set-UiValue 'SidebarSearch' 'Harbour master'
    Wait-Ui { Find-Ui -Id "hit:$map" } 4000
}
Set-UiValue 'SidebarSearch' ''

# --- 12. A map in the trash cannot be changed ---
Select-Ui "note:$map"
$shown = @(Get-Panes | Where-Object { (Get-TopicCount $_) -eq 14 })[0]
Invoke-Ui -Id (Get-Topic $shown 'Kayaks')
Invoke-UiMenu 'Note' 'Move to Trash'
Test-Ui 'trash: the bar of a map in the trash offers nothing' {
    Wait-Ui { @(Get-Panes | Where-Object { (Get-MapStatus $_) -match 'read only' }).Count -ge 1 } 4000
}
$trashed = @(Get-Panes | Where-Object { (Get-MapStatus $_) -match 'read only' })[0]
Test-Ui 'trash: and nothing is made on it' { $trashed -and (Get-TopicCount $trashed) -eq 14 }

# --- 13. A new mind map ---
Invoke-UiMenu 'File' 'New Mind Map'
Test-Ui 'File > New Mind Map: a map of one topic, with the caret in its centre' {
    Wait-Ui { @(Get-Panes | Where-Object { (Get-MapStatus $_) -match '^1 topic, 1 selected, map, classic, 100%, typing' }).Count -eq 1 } 5000
}
$fresh = @(Get-Panes | Where-Object { (Get-MapStatus $_) -match '^1 topic, ' })[0]
Set-UiValue (@(Get-Topics $fresh)[0]) 'Voyage'
Invoke-UiMenu 'Mind Map' 'Add Child'
Test-Ui 'the centre''s first title is the new map''s name' { Wait-Ui { Get-UiId -Name 'Voyage' -Prefix 'note:' -Within 'Sidebar' } 4000 }

Test-Ui 'the log holds no unhandled exception' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'unhandled exception') }
Test-Ui 'the log shows nothing going wrong' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'error shown') }
Exit-App

Show-UiResults
Stop-Fixture-Processes
exit $script:UiFailed.Count
