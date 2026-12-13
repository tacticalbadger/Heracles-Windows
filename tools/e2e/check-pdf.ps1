<#
.SYNOPSIS
    Drives the built app through a PDF and says what passed.

.DESCRIPTION
        tools\e2e\check-pdf.ps1 [-Exe <path>]

    Resets the fixture, starts the app on it with a few seeded notes, and
    checks a PDF in the real window: the seeded PDF shows its pages, the
    bar goes to a page, zooms, shows the thumbnails and finds a word, the
    library is searched by a word that is only in the PDF, a page is made
    of its text, the PDF is written out again through the system's dialog,
    byte for byte the file the library keeps, and that file comes back in
    through File > Import as a second PDF.

    Everything goes through UI Automation patterns: the mouse and keyboard
    are not touched, and neither is the clipboard. Windows of the app do
    come to the front. Exit code: the number of checks that failed.

    Not covered, because they need a real mouse or keyboard: selecting text
    on a page and copying it, a link clicked, the wheel, Ctrl+F and Enter
    in the Find field, a PDF dropped on the sidebar, and a password typed
    for a locked PDF. The unit tests reach the code behind each.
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

# What a PDF's pages say of themselves: "page 2 of 3, 124%".
function Get-PdfStatus { param([string]$Pane) Get-UiStatus "PdfPages:$Pane" }

function Get-PdfZoom {
    param([string]$Pane)
    $status = Get-PdfStatus $Pane
    if ($status -and $status -match ', (\d+)%') { return [int]$Matches[1] }
    return $null
}

# Every note in the sidebar with this name.
function Get-Notes {
    param([string]$Name)
    $ids = @()
    foreach ($line in (Get-UiTree -Within 'Sidebar')) {
        if ($line -match "'$([regex]::Escape($Name))' id='note:([^']*)'") { $ids += $Matches[1] }
    }
    return @($ids | Select-Object -Unique)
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

# --- 1. The seeded PDF shows its pages ---
$pdf = @(Get-Notes 'Ferry timetable')[0]
Test-Ui 'the seeded PDF is in the sidebar' { $pdf }
Select-Ui "note:$pdf"
$pane = @(Get-Panes)[0]
Test-Ui 'a PDF shows its pages, and no page to type in' { (Find-UiShown -Id "PdfPages:$pane") -and -not (Find-Ui -Id "NoteText:$pane") }
Test-Ui 'it says how many pages it has' { (Get-UiName "PdfPages:$pane") -eq 'PDF, 3 pages' -and (Get-UiName 'PdfPageCount') -match '3' }
Test-Ui 'it opens at its first page' { (Get-PdfStatus $pane) -match '^page 1 of 3, \d+%' -and (Get-UiValue 'PdfPage') -eq '1' }
Test-Ui 'the file is kept in the library' { @(Get-ChildItem (Join-Path $Fixture 'data\files') -Recurse -File -ErrorAction SilentlyContinue).Count -eq 1 }

# --- 2. The bar ---
# A number set by automation has the keyboard in its box: it is gone to
# when the keyboard leaves, as one typed is.
Set-UiValue 'PdfPage' '3'
Set-UiFocus 'PdfFind'
Test-Ui 'a page number typed in goes to that page' { (Get-PdfStatus $pane) -match '^page 3 of 3,' }
Set-UiValue 'PdfPage' '1'
Set-UiFocus 'PdfFind'
Test-Ui 'and back to the first' { (Get-PdfStatus $pane) -match '^page 1 of 3,' -and (Get-UiValue 'PdfPage') -eq '1' }
Invoke-Ui -Id 'PdfFitWidth'
Test-Ui 'fit: the pages are as wide as the pane' { (Get-PdfStatus $pane) -match 'fitted to the width' }
$fitted = Get-PdfZoom $pane
Invoke-Ui -Id 'PdfZoomIn'
Test-Ui 'zoom in: closer, and no longer fitted' { (Get-PdfZoom $pane) -gt $fitted -and (Get-PdfStatus $pane) -notmatch 'fitted' }
$closer = Get-PdfZoom $pane
Invoke-Ui -Id 'PdfZoomOut'
Test-Ui 'zoom out: further again' { (Get-PdfZoom $pane) -lt $closer }

Test-Ui 'the thumbnails are hidden until asked for' { -not (Find-UiShown -Id 'PdfThumbnails') }
Invoke-Ui -Id 'PdfThumbnailsToggle'
Test-Ui 'the thumbnails: one for each page' { (Find-UiShown -Id 'PdfThumbnails') -and (Find-Ui -Id 'PdfThumbnail:1') -and (Find-Ui -Id 'PdfThumbnail:3') -and -not (Find-Ui -Id 'PdfThumbnail:4') }
Select-Ui 'PdfThumbnail:2'
Test-Ui 'the thumbnails: choosing one goes to its page' { (Get-PdfStatus $pane) -match '^page 2 of 3,' -and (Get-UiValue 'PdfPage') -eq '2' }
Invoke-Ui -Id 'PdfThumbnailsToggle'
Test-Ui 'the thumbnails: and hidden again' { -not (Find-UiShown -Id 'PdfThumbnails') }

# --- 3. Find ---
Set-UiValue 'PdfFind' 'ferry'
Invoke-Ui -Id 'PdfFindNext'
Test-Ui 'find: a word is found, and how many times is said' { Wait-Ui { (Get-UiStatus 'PdfFind') -match '^\d+ of 3$' } 6000 }
Test-Ui 'find: the page it is on is shown' { (Get-PdfStatus $pane) -match 'found on page \d' }
$first = Get-UiStatus 'PdfFind'
Invoke-Ui -Id 'PdfFindNext'
Test-Ui 'find: the next place it is' { ($now = Get-UiStatus 'PdfFind') -and $now -ne $first -and $now -match ' of 3$' }
Invoke-Ui -Id 'PdfFindPrevious'
Test-Ui 'find: and the one before' { (Get-UiStatus 'PdfFind') -eq $first }
Set-UiValue 'PdfFind' 'zeppelin'
Invoke-Ui -Id 'PdfFindNext'
Test-Ui 'find: a word that is nowhere is said to be' { Wait-Ui { (Get-UiStatus 'PdfFind') -eq 'not found' } 6000 }
Set-UiValue 'PdfFind' ''

# --- 4. Search, and a page of its text ---
Set-UiValue 'SidebarSearch' 'Sundays'
Test-Ui 'search finds the PDF by a word in it' { Wait-Ui { Find-Ui -Id "hit:$pdf" } 4000 }
Set-UiValue 'SidebarSearch' ''
$null = Wait-Ui { Find-Ui -Id "note:$pdf" }
Invoke-Ui -Id 'PdfMakePage'
Test-Ui 'Make a Page of Its Text: a page beside the PDF, named for it' { Wait-Ui { @(Get-Notes 'Ferry timetable (text)').Count -eq 1 } 5000 }
$page = @(Get-Notes 'Ferry timetable (text)')[0]
# A paragraph for each of the PDF's pages, a line of it to a line.
Test-Ui 'the page is shown, and holds the PDF''s words' {
    (Find-Ui -Id "Tab:${pane}:$page") -and @(Get-UiTree -Within "NoteText:$pane" | Where-Object { $_ -match "value='Sundays One ferry, at ten'" }).Count -eq 1
}
Select-Ui "note:$pdf"
$null = Wait-Ui { Find-UiShown -Id "PdfPages:$pane" }

# --- 5. Written out, and brought back in ---
$kept = @(Get-ChildItem (Join-Path $Fixture 'data\files') -Recurse -File)[0]
$written = Join-Path $Files 'Timetable again.pdf'
Invoke-UiMenu 'File' "Export PDF$Ellipsis"
Complete-FileDialog 'Export PDF' '1001' 'Save' $written
Test-Ui 'export: the PDF is written where it was asked for' { Test-Path $written }
Test-Ui 'export: byte for byte the file the library keeps' { (Get-FileHash $written -Algorithm SHA256).Hash -eq (Get-FileHash $kept.FullName -Algorithm SHA256).Hash }
Invoke-UiMenu 'File' "Import$Ellipsis"
Complete-FileDialog 'Import' '1148' 'Open' $written
Test-Ui 'import: the file comes in as a PDF, named for the file' { Wait-Ui { @(Get-Notes 'Timetable again').Count -eq 1 } 15000 }
$again = @(Get-Notes 'Timetable again')[0]
Test-Ui 'import: it is shown, with its three pages' { Wait-Ui { (Find-Ui -Id "Tab:${pane}:$again") -and (Get-UiName "PdfPages:$pane") -eq 'PDF, 3 pages' } 6000 }
Test-Ui 'import: the same file twice is kept once' { @(Get-ChildItem (Join-Path $Fixture 'data\files') -Recurse -File).Count -eq 1 }

# --- 6. What a PDF is not offered ---
Invoke-UiMenu 'File' 'Exit'
$null = Wait-Ui { @(Get-Fixture-Processes).Count -eq 0 } 5000
Start-App
$null = Wait-Ui { Find-Ui -Id "PdfPages:$pane" } 15000
Test-Ui 'kept: the PDF is there after a restart, at its first page' { (Get-UiName "PdfPages:$pane") -eq 'PDF, 3 pages' -and (Get-PdfStatus $pane) -match '^page 1 of 3,' }
Invoke-UiMenu 'Note' 'Move to Trash'
Test-Ui 'trash: a PDF in the trash still shows its pages' { (Get-UiName "PdfPages:$pane") -eq 'PDF, 3 pages' }
Test-Ui 'trash: and no page can be made of it' { (Find-Ui -Id 'PdfMakePage') -match 'DISABLED' }

Test-Ui 'the log holds no unhandled exception' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'unhandled exception') }
Test-Ui 'the log shows nothing going wrong' { -not ((Get-Content $LogFile -ErrorAction SilentlyContinue) -match 'error shown') }
Exit-App

Show-UiResults
Stop-Fixture-Processes
exit $script:UiFailed.Count
