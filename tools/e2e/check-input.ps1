<#
.SYNOPSIS
    Uses the built app for a minute with a REAL mouse and keyboard, and says
    what passed.

.DESCRIPTION
        tools\e2e\check-input.ps1 [-Exe <path>]

    Every other check goes through UI Automation and never touches the mouse
    or the keys, so none of them reaches the last inch between Windows' input
    and the app. This one does: it moves the pointer, clicks, drags and types
    on the desktop, in the app's own window on a throwaway library.

    What it does: clicks into a paragraph and types; Enter for a new block;
    a Markdown heading as it is typed; the slash menu; Backspace in an empty
    block; Ctrl+Z; the Up arrow; a right-click on a note's text, let go at
    once and held as a hand holds it, Insert Emoji from its menu, and an
    emoji chosen from the panel by a word and Enter, by the arrow keys and
    by a click; Quick Open by its key; a click on a sidebar row; a click on a
    card's box; a card dragged onto another and onto a column; a card
    clicked open, its title typed over, Esc to close; a divider dragged; a
    tab dragged to another pane's tabs; a tab dragged to the side of a pane,
    for a pane of its own; a pane dragged by its grip across the bottom of
    two others, onto itself, and into another pane; a click and typing in a
    pane that was moved; notes dragged in the sidebar.

    BEFORE RUNNING: leave the mouse and the keyboard alone until it has
    finished (about a minute). It brings the app to the front, and stops, with
    nothing typed or clicked, the moment another program has the keyboard.
    It never copies or pastes: the clipboard is left as it was.

    Exit code: the number of checks that failed.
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
$LogFile = Join-Path $Fixture 'heracles.log'
$Ui = Join-Path $E2e 'ui.ps1'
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

# Real input. Each of these stops the run if the app does not have the keyboard.
function Send-Click { param([string]$Id) & $Ui click -Id $Id 6>&1 | Out-Null; Start-Sleep -Milliseconds 250 }
function Send-Keys { param([string]$Keys) & $Ui keys -Keys $Keys 6>&1 | Out-Null; Start-Sleep -Milliseconds 200 }
function Send-Text { param([string]$Text) & $Ui text -Text $Text 6>&1 | Out-Null; Start-Sleep -Milliseconds 250 }
function Send-Drag { param([string]$From, [string]$To, [int]$Right = 0, [int]$Down = 0) & $Ui dragto -Id $From -ToId $To -ToX $Right -ToY $Down 6>&1 | Out-Null; Start-Sleep -Milliseconds 500 }

function Get-Blocks { param([string]$Pane) @(Get-UiIds -Prefix 'Block:' -Within "NoteText:$Pane" | Select-Object -Unique) }

# Where an element is on the screen, in pixels: left, top, width, height.
function Get-UiRect {
    param([string]$Id)
    $line = Find-Ui -Id $Id
    if ($line -and $line -match '\[(-?\d+),(-?\d+) (\d+)x(\d+)\]') { return @([int]$Matches[1], [int]$Matches[2], [int]$Matches[3], [int]$Matches[4]) }
    return $null
}

function Get-CardNames { param([string]$Column) @(Get-UiIds -Prefix 'Card:' -Within "Column:$Column" | ForEach-Object { Get-UiName $_ }) }
function Get-Column { param([string]$Pane, [string]$Name) (Get-UiId -Name $Name -Prefix 'Column:' -Within "Board:$Pane") -replace '^Column:', '' }

trap {
    Write-Host "FAIL  the check stopped: $_"
    Show-UiResults
    Stop-Fixture-Processes
    exit ($script:UiFailed.Count + 1)
}

Stop-Fixture-Processes
& (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
Start-App -AppArgs @('--e2e-seed')
if (-not (Wait-Ui { Find-Ui -Id 'Sidebar' } 15000)) { Write-Host 'FAIL  the window did not appear'; exit 1 }
& $Ui foreground 6>&1 | Out-Null

# --- 1. The sidebar under a real click ---
$trip = Get-UiId -Name 'Trip' -Prefix 'note:' -Within 'Sidebar'
Send-Click $trip
$pane = @(Get-Panes)[0]
Test-Ui 'sidebar: a click on a row opens the note' { Find-Ui -Id "Tab:${pane}:$($trip -replace '^note:', '')" }

# --- 2. Writing with real keys ---
$first = @(Get-Blocks $pane)[0]
Send-Click $first
Send-Keys '{END}'
Send-Text ' Twice over.'
Test-Ui 'typing: a click in a paragraph puts the caret there, and keys are typed into it' { (Get-UiName $first) -eq 'Pack the lantern. Twice over.' }
Send-Keys '{ENTER}'
Send-Text 'A second line.'
Test-Ui 'typing: Enter makes a new block, and typing goes on in it' {
    $blocks = @(Get-Blocks $pane)
    $blocks.Count -eq 2 -and (Get-UiName $blocks[1]) -eq 'A second line.' -and (Get-UiName $blocks[0]) -eq 'Pack the lantern. Twice over.'
}
Send-Keys '{ENTER}'
Send-Text '# '
Send-Text 'Heading'
Test-Ui 'typing: a hash and a space make a heading as they are typed' {
    $blocks = @(Get-Blocks $pane)
    $blocks.Count -eq 3 -and (Get-UiName $blocks[2]) -eq 'Heading' -and (Get-UiStatus $blocks[2]) -eq 'heading 1'
}
Send-Keys '{ENTER}'
Send-Text '/task'
Send-Keys '{ENTER}'
Send-Text 'Said and done.'
Test-Ui 'typing: the slash menu turns the block into what was chosen' {
    $blocks = @(Get-Blocks $pane)
    $blocks.Count -eq 4 -and (Get-UiStatus $blocks[3]) -eq 'todo' -and (Get-UiName $blocks[3]) -eq 'Said and done.'
}
Send-Keys '{ENTER}'
Send-Keys '{ENTER}'
Test-Ui 'typing: Enter twice at the end of a task list leaves it, into a paragraph' {
    $blocks = @(Get-Blocks $pane)
    $blocks.Count -ge 5 -and (Get-UiStatus $blocks[-1]) -eq 'paragraph'
}
$count = @(Get-Blocks $pane).Count
Send-Keys '{BACKSPACE}'
Test-Ui 'typing: Backspace in an empty block takes the block away' { @(Get-Blocks $pane).Count -eq ($count - 1) }
Send-Keys '^z'
Test-Ui 'typing: Ctrl+Z brings it back' { @(Get-Blocks $pane).Count -eq $count }
# Arrow keys walk from block to block: up from the last, and type at the end of the one above.
Send-Keys '{UP}'
Send-Keys '{END}'
Send-Text ' Indeed.'
Test-Ui 'typing: the Up arrow goes into the block above' { (Get-UiName (@(Get-Blocks $pane)[3])) -eq 'Said and done. Indeed.' }

# --- 2c. An emoji, by a real right-click ---
# By number: this script is kept in plain ASCII.
$fox = [char]::ConvertFromUtf32(0x1F98A)
$rocket = [char]::ConvertFromUtf32(0x1F680)
$grinning = [char]::ConvertFromUtf32(0x1F600)
$insertEmoji = 'Insert Emoji' + [char]0x2026
function Send-RightClick {
    param([string]$Id, [int]$Right = 0, [switch]$Slow)
    if ($Slow) { & $Ui click -Id $Id -Right -Slow -ToX $Right 6>&1 | Out-Null } else { & $Ui click -Id $Id -Right -ToX $Right 6>&1 | Out-Null }
    Start-Sleep -Milliseconds 400
}
function Send-MenuClick { param([string]$Name) & $Ui click -Name $Name 6>&1 | Out-Null; Start-Sleep -Milliseconds 400 }
function Test-PanelOpen { [bool](Find-UiShown -Id 'EmojiPanel') }
function Test-MenuOpen { try { & $Ui find -Name $insertEmoji 6>&1 | Out-Null; $true } catch { $false } }
$second = @(Get-Blocks $pane)[1]
$third = @(Get-Blocks $pane)[2]
# The caret is in the task. A right-click on the heading, which is not being
# typed in, with the button let go at once, as a script's is and a quick
# hand's can be: the block's menu comes up all the same. (It did not: the
# button coming up was told to the text that had just been replaced.)
Send-RightClick $third
Test-Ui 'emoji: a quick right-click on a block that is not being typed in brings up its menu' { Test-MenuOpen }
Send-Keys '{ESC}'
# And one held as long as a hand holds it, on the second line, well to the
# right of its words: the caret goes to their end, and the menu is that block's.
Send-RightClick $second -Slow
Send-MenuClick $insertEmoji
Test-Ui 'emoji: a right-click on text offers Insert Emoji, and it opens the panel' { Test-PanelOpen }
# The keyboard is in the panel's field: a word typed finds, and Enter takes the first.
Send-Text 'fox'
Send-Keys '{ENTER}'
Test-Ui 'emoji: a word typed and Enter put the emoji where the click was, and the panel is gone' {
    (Get-UiName $second) -eq ('A second line.' + $fox) -and -not (Test-PanelOpen)
}
# All of the block's words selected, and a right-click inside them: they
# stay selected, and the emoji takes their place, as typing would.
Send-Keys '^a'
$secondRect = Get-UiRect $second
Send-RightClick $second -Right (30 - [int]($secondRect[2] / 2))
Send-MenuClick $insertEmoji
Send-Text 'rocket'
Send-Keys '{ENTER}'
Test-Ui 'emoji: a right-click inside what was selected puts the emoji over it' { (Get-UiName $second) -eq $rocket }
# From the Format menu it goes at the caret. Down goes from the field into
# the pictures (what was chosen lately comes first: the rocket, then the
# fox), Right moves along them, and Enter chooses.
Invoke-UiMenu 'Format' ('Emoji' + [char]0x2026)
$null = Wait-Ui { Test-PanelOpen }
Send-Keys '{DOWN}'
Send-Keys '{RIGHT}'
Send-Keys '{ENTER}'
Test-Ui 'emoji: the arrow keys move among the pictures, and Enter chooses' { (Get-UiName $second) -eq ($rocket + $fox) }
# A click on a picture chooses it.
Invoke-UiMenu 'Format' ('Emoji' + [char]0x2026)
$null = Wait-Ui { Test-PanelOpen }
Send-Click ('Emoji:' + $grinning)
Test-Ui 'emoji: a click on a picture chooses it' { (Get-UiName $second) -eq ($rocket + $fox + $grinning) -and -not (Test-PanelOpen) }
# Esc takes the panel away, and the keyboard is back in the text.
Invoke-UiMenu 'Format' ('Emoji' + [char]0x2026)
$null = Wait-Ui { Test-PanelOpen }
Send-Keys '{ESC}'
Send-Text '!'
Test-Ui 'emoji: Esc takes the panel away and typing goes on in the text' { (Get-UiName $second) -eq ($rocket + $fox + $grinning + '!') -and -not (Test-PanelOpen) }
# So does a click anywhere else in the window, which does what it would have
# done. The panel hangs under the caret, in the second block: the first
# block, above it, is not covered by it.
Invoke-UiMenu 'Format' ('Emoji' + [char]0x2026)
$null = Wait-Ui { Test-PanelOpen }
Send-Click $first
Send-Keys '{END}'
Send-Text ' Still.'
Test-Ui 'emoji: a click elsewhere in the window takes the panel away, and puts the caret where it was' {
    -not (Test-PanelOpen) -and (Get-UiName $second) -eq ($rocket + $fox + $grinning + '!') -and (Get-UiName $first) -eq 'Pack the lantern. Twice over. Still.'
}

# --- 3. Quick Open by its key ---
Send-Keys '^k'
Test-Ui 'quick open: Ctrl+K shows it' { Find-UiShown -Id 'Switcher' }
Send-Text 'bud'
Send-Keys '{ENTER}'
$budget = (Get-UiId -Name 'Budget' -Prefix 'note:' -Within 'Sidebar') -replace '^note:', ''
Test-Ui 'quick open: typing a name and Enter opens the note' { (Find-Ui -Id "Tab:${pane}:$budget") -and -not (Find-UiShown -Id 'Switcher') }
Test-Ui 'saved: what was typed is the note''s, read back from the sidebar''s search' {
    # The words were saved when the pane moved on to another note.
    Set-UiValue 'SidebarSearch' 'Indeed'
    $hit = Wait-Ui { @(Get-UiIds -Prefix 'hit:' -Within 'Sidebar').Count -ge 1 }
    Set-UiValue 'SidebarSearch' ''
    $hit
}

# --- 4. A board under a real hand ---
$packing = Get-UiId -Name 'Packing' -Prefix 'note:' -Within 'Sidebar'
Send-Click $packing
$null = Wait-Ui { Find-Ui -Id "Board:$pane" }
$upNext = Get-Column $pane 'Up Next'
$active = Get-Column $pane 'Active'
$done = Get-Column $pane 'Done'
$stove = Get-UiId -Name 'Stove' -Prefix 'Card:' -Within "Board:$pane"
$map = Get-UiId -Name 'Map' -Prefix 'Card:' -Within "Board:$pane"
$tent = Get-UiId -Name 'Tent' -Prefix 'Card:' -Within "Board:$pane"
Send-Click ($stove -replace '^Card:', 'CardDone:')
Test-Ui 'board: a click on a card''s box ticks it' { (Get-UiStatus $stove) -match '^done' }
Send-Drag $stove $map
Test-Ui 'board: a card dragged onto a card lands in front of it' { ((Get-CardNames $active) -join '|') -eq 'Stove|Map' -and ((Get-CardNames $upNext) -join '|') -eq 'Tent' }
Send-Drag $stove "NewCard:$done"
Test-Ui 'board: a card dragged onto a column goes to its end' { ((Get-CardNames $done) -join '|') -eq 'Lantern|Stove' -and ((Get-CardNames $active) -join '|') -eq 'Map' }
Send-Click $tent
Test-Ui 'board: a click on a card opens its task' { Find-Ui -Id 'TaskDetail' }
Send-Click 'TaskTitle'
Send-Keys '{END}'
Send-Text ', the big one'
Send-Keys '{ENTER}'
Test-Ui 'task: a title typed over is kept on Enter, and the card shows it' { (Get-UiName $tent) -eq 'Tent, the big one' }
# The box for a new subtask is below what the window shows: scrolled to, then clicked.
& $Ui scroll -Id 'TaskFields' -Y 100 6>&1 | Out-Null
Start-Sleep -Milliseconds 300
Send-Click 'TaskNewSubtask'
Send-Text 'Groundsheet'
Send-Keys '{ENTER}'
Send-Text 'Poles'
Send-Keys '{ENTER}'
Test-Ui 'task: two subtasks typed one after the other, Enter after each' {
    (Get-UiId -Name 'Groundsheet' -Prefix 'Subtask:' -Within 'TaskDetail') -and (Get-UiId -Name 'Poles' -Prefix 'Subtask:' -Within 'TaskDetail') -and (Get-UiValue 'TaskNewSubtask') -eq ''
}
Send-Keys '{ESC}'
Test-Ui 'task: Esc closes the window' { -not (Find-Ui -Id 'TaskDetail') }

# --- 5. Panes under a real hand ---
Invoke-UiMenu 'View' 'Split Right'
$right = @(Get-Panes | Where-Object { $_ -ne $pane })[0]
$divider = @(Get-UiIds -Prefix 'Divider:')[0]
$before = Get-UiRect "Pane:$pane"
Send-Drag $divider $divider -Right 240
Test-Ui 'panes: a divider dragged to the right makes the left pane wider' {
    $after = Get-UiRect "Pane:$pane"
    $before -and $after -and ($after[2] - $before[2]) -gt 120
}
# The right pane shows the same note. Its tab is dragged across to the left pane's tabs.
$note = $packing -replace '^note:', ''
Select-Ui "note:$budget"
$null = Wait-Ui { Find-Ui -Id "Tab:${right}:$budget" }
Send-Drag "Tab:${right}:$budget" "Tab:${pane}:$note"
Test-Ui 'panes: a tab dragged onto another pane''s tabs moves there' { (Find-Ui -Id "Tab:${pane}:$budget") -and -not (Find-Ui -Id "Tab:${right}:$budget") }

# --- 5b. Panes are arranged by dragging ---
# Two panes side by side: notes on the left, the board "Packing" on the right.
function Get-PaneRects { (@(Get-Panes) | Sort-Object | ForEach-Object { "$_=" + ((Get-UiRect "Pane:$_") -join ',') }) -join ' ' }
$tripNote = $trip -replace '^note:', ''
# A tab let go near the right edge of another pane's note (a board, which
# takes drags of its own) gets a pane of its own on that side.
$rightRect = Get-UiRect "Pane:$right"
Send-Drag "Tab:${pane}:$tripNote" "Pane:$right" -Right ([int]($rightRect[2] * 0.4))
$moved = @(Get-Panes | Where-Object { $_ -ne $pane -and $_ -ne $right })[0]
Test-Ui 'panes: a tab let go at the right edge of a pane gets a pane of its own on that side' {
    $l = Get-UiRect "Pane:$pane"; $r = Get-UiRect "Pane:$right"; $m = if ($moved) { Get-UiRect "Pane:$moved" } else { $null }
    $l -and $r -and $m -and (Find-Ui -Id "Tab:${moved}:$tripNote") -and -not (Find-Ui -Id "Tab:${pane}:$tripNote") -and
        $l[0] -lt $r[0] -and $r[0] -lt $m[0] -and [Math]::Abs($m[1] - $l[1]) -lt 4
}
# Picked up by its grip and let go on the last of another pane's lower edge,
# which is the lower edge of all three, the pane goes across the bottom of
# the other two.
$leftRect = Get-UiRect "Pane:$pane"
Send-Drag "PaneGrip:$moved" "Pane:$pane" -Down ([int]($leftRect[3] / 2) - 6)
Test-Ui 'panes: a pane dragged by its grip to the lower edge of the group lies across the bottom of both the others' {
    $l = Get-UiRect "Pane:$pane"; $r = Get-UiRect "Pane:$right"; $m = Get-UiRect "Pane:$moved"
    $l -and $r -and $m -and $m[1] -gt ($l[1] + 100) -and [Math]::Abs($m[0] - $l[0]) -lt 4 -and
        [Math]::Abs($m[2] - (($r[0] + $r[2]) - $l[0])) -lt 4 -and [Math]::Abs($l[1] - $r[1]) -lt 4 -and $l[0] -lt $r[0]
}
# Let go on itself, it stays where it is, and so does everything else.
$arranged = Get-PaneRects
Send-Drag "PaneGrip:$moved" "Pane:$moved"
Test-Ui 'panes: a pane let go on itself stays where it is' { @(Get-Panes).Count -eq 3 -and (Get-PaneRects) -eq $arranged }
# Nothing is left lying over a pane once a drag is over: the pane that was
# moved takes a click and keys, and the board beside it takes a click.
$movedBlock = @(Get-Blocks $moved)[0]
Send-Click $movedBlock
Send-Keys '{END}'
Send-Text ' Moved.'
Test-Ui 'panes: the pane that was moved still takes a click and typing' { (Get-UiName $movedBlock) -match ' Moved\.$' }
# The first card of the first column: a pane this narrow shows no more of the board.
$tentWas = Get-UiStatus $tent
Send-Click ($tent -replace '^Card:', 'CardDone:')
Test-Ui 'panes: and the board in the pane beside it still takes a click' { $tentWas -ne (Get-UiStatus $tent) }
# Let go in the middle of another pane, a pane's tabs join that pane's, and
# the pane they came from closes.
Send-Drag "PaneGrip:$right" "Pane:$pane"
Test-Ui 'panes: a pane let go in the middle of another joins its tabs, and closes' {
    $panes = @(Get-Panes)
    $panes.Count -eq 2 -and $panes -notcontains $right -and (Find-Ui -Id "Tab:${pane}:$note") -and (Find-Ui -Id "Board:$pane")
}

# --- 6. The sidebar is arranged by dragging ---
# The rows of the tree, top to bottom, by the note each is for.
function Get-TreeOrder { @(Get-UiIds -Prefix 'note:' -Within 'Sidebar') }
$tripRow = Get-UiId -Name 'Trip' -Prefix 'note:' -Within 'Sidebar'
$budgetRow = Get-UiId -Name 'Budget' -Prefix 'note:' -Within 'Sidebar'
$everyRow = Get-UiId -Name 'Every kind of block' -Prefix 'note:' -Within 'Sidebar'
$plansRow = Get-UiId -Name 'Plans' -Prefix 'note:' -Within 'Sidebar'
$packingRow = Get-UiId -Name 'Packing' -Prefix 'note:' -Within 'Sidebar'
Test-Ui 'sidebar: before any drag, Budget is listed before Every kind of block, and Plans before Packing' {
    $order = Get-TreeOrder
    [array]::IndexOf($order, $budgetRow) -lt [array]::IndexOf($order, $everyRow) -and [array]::IndexOf($order, $plansRow) -lt [array]::IndexOf($order, $packingRow)
}
# Let go on the middle of a page, a note goes inside it, and the page opens to show it.
Send-Drag $everyRow $tripRow
Test-Ui 'sidebar: a note dragged onto a page goes inside it, listed right under it' {
    $order = Get-TreeOrder
    [array]::IndexOf($order, $everyRow) -eq [array]::IndexOf($order, $tripRow) + 1 -and [array]::IndexOf($order, $budgetRow) -gt [array]::IndexOf($order, $everyRow)
}
# Let go on the upper edge of a row, it goes before that row.
$plansRect = Get-UiRect $plansRow
$upperEdge = if ($plansRect) { -[int]($plansRect[3] * 0.4) } else { -12 }
Send-Drag $packingRow $plansRow -Down $upperEdge
Test-Ui 'sidebar: a to-do list dragged onto the upper edge of a section lands before it' {
    $order = Get-TreeOrder
    [array]::IndexOf($order, $packingRow) -ge 0 -and [array]::IndexOf($order, $packingRow) -lt [array]::IndexOf($order, $plansRow)
}
Test-Ui 'sidebar: and nothing else was moved by it' {
    $order = Get-TreeOrder
    [array]::IndexOf($order, $everyRow) -eq [array]::IndexOf($order, $tripRow) + 1 -and [array]::IndexOf($order, $tripRow) -gt [array]::IndexOf($order, $plansRow)
}

Test-Ui 'the log holds no unhandled exception' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'unhandled exception') }
Test-Ui 'the log shows nothing going wrong' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'error shown') }
Invoke-UiMenu 'File' 'Exit'
$null = Wait-Ui { @(Get-Fixture-Processes).Count -eq 0 } 5000

Show-UiResults
Stop-Fixture-Processes
exit $script:UiFailed.Count
