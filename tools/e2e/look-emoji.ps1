<#
.SYNOPSIS
    Takes pictures of the panel emoji are chosen from, to be looked at: for
    a note's icon, with a word typed and a skin tone chosen, one picture's
    skin tones, and for the text of a note, in dark and in light.

.DESCRIPTION
        tools\e2e\look-emoji.ps1 [-Exe <path>]

    Resets the fixture, and for each theme starts the app on it, opens the
    seeded note "Every kind of block", and saves pictures under
    build\e2e\shots, named emoji-<theme>-<n>-<what>.png:

      1-icon     the panel as it opens for a note's icon
      2-search   a word typed, and a skin tone chosen from the menu
      3-tones    every skin tone of one picture (what a right-click shows)
      4-chosen   the note, once an icon was chosen for it
      5-text     the panel as it opens for the text (Format > Emoji...)
      6-typed    the emoji as it was typed, with the caret still beside it
      7-drawn    the same once the caret has left the block
      8-flags    the last of the pictures: the flags

    Colours cannot be asserted from the automation tree, and neither can
    whether a picture is a picture or an empty box, so this checks nothing:
    the pictures are for a person, or a session, to look at.

    Goes through UI Automation only: no mouse, no keys. The app's window
    comes to the front, and each picture is of the screen where the window
    is, since the panel is a window of its own over it.
#>
[CmdletBinding()]
param([string]$Exe)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$E2e = $PSScriptRoot
$Root = Split-Path -Parent (Split-Path -Parent $E2e)
$Shots = Join-Path $Root 'build\e2e\shots'
. (Join-Path $E2e 'ui-check.ps1')
Add-Type -AssemblyName System.Drawing

function Stop-Fixture-Processes {
    $running = @(Get-Process -Name 'Heracles' -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and $_.Path.StartsWith((Join-Path $Root 'build') + '\', [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
        })
    $running | Stop-Process -Force
    $running | ForEach-Object { try { $_.WaitForExit(5000) | Out-Null } catch { } }
}

# A picture of the screen where the app's window is. The capture script
# saves one for every window of the app, the panel among them: the largest
# is the window itself, with the panel over it.
function Save-Shot {
    param([string]$Name)
    & (Join-Path $E2e 'ui.ps1') foreground 6>&1 | Out-Null
    Start-Sleep -Milliseconds 350
    Get-ChildItem $Shots -Filter 'emoji-tmp-*.png' -ErrorAction SilentlyContinue | Remove-Item -Force
    & (Join-Path $E2e 'capture.ps1') -Screen -Prefix 'emoji-tmp' 6>&1 | Out-Null
    $largest = $null
    $most = 0
    foreach ($file in @(Get-ChildItem $Shots -Filter 'emoji-tmp-*.png')) {
        $image = [System.Drawing.Image]::FromFile($file.FullName)
        try { $area = $image.Width * $image.Height } finally { $image.Dispose() }
        if ($area -gt $most) { $most = $area; $largest = $file.FullName }
    }
    if ($largest) {
        Copy-Item $largest (Join-Path $Shots $Name) -Force
        Write-Host "   -> $(Join-Path $Shots $Name)"
    }
    Get-ChildItem $Shots -Filter 'emoji-tmp-*.png' -ErrorAction SilentlyContinue | Remove-Item -Force
}

# The first picture on show in the panel.
function Get-FirstPicture { return @(Get-UiIds -Prefix 'Emoji:' -Within 'EmojiPictures')[0] }

function Wait-Panel { return (Wait-Ui { Find-UiShown -Id 'EmojiPanel' } 5000) }

foreach ($theme in 'dark', 'light') {
    Stop-Fixture-Processes
    & (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
    if ($Exe) { & (Join-Path $E2e 'launch.ps1') -Exe $Exe -Wait 0 '--e2e-seed' "--theme-$theme" 6>&1 | Out-Null }
    else { & (Join-Path $E2e 'launch.ps1') -Wait 0 '--e2e-seed' "--theme-$theme" 6>&1 | Out-Null }
    if (-not (Wait-Ui { Find-Ui -Id 'Sidebar' } 15000)) { Write-Host "the window did not appear ($theme)"; continue }
    $note = Get-UiId -Name 'Every kind of block' -Prefix 'note:' -Within 'Sidebar'
    Select-Ui $note
    Start-Sleep -Milliseconds 700
    Write-Host "$theme"
    $icon = @(Get-UiIds -Prefix 'NoteIcon:')[0]

    # For a note's icon.
    Invoke-Ui -Id $icon
    if (-not (Wait-Panel)) { Write-Host '   the panel did not open for the icon'; continue }
    Start-Sleep -Milliseconds 600
    Save-Shot "emoji-$theme-1-icon.png"

    Set-UiValue -Id 'EmojiSearch' -Text 'hand'
    Start-Sleep -Milliseconds 300
    try {
        & (Join-Path $E2e 'ui.ps1') expand -Id 'EmojiTone' 6>&1 | Out-Null
        Start-Sleep -Milliseconds 300
        # Within the menu itself: its open list is a window of its own,
        # where the same items are found first and cannot be chosen.
        & (Join-Path $E2e 'ui.ps1') select -Id 'EmojiTone:3' -Within 'EmojiTone' 6>&1 | Out-Null
        Start-Sleep -Milliseconds 200
        & (Join-Path $E2e 'ui.ps1') collapse -Id 'EmojiTone' 6>&1 | Out-Null
    }
    catch { Write-Host "   the skin tone could not be chosen: $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 500
    Save-Shot "emoji-$theme-2-search.png"

    Set-UiValue -Id 'EmojiSearch' -Text 'waving hand'
    Start-Sleep -Milliseconds 300
    try { & (Join-Path $E2e 'ui.ps1') expand -Id (Get-FirstPicture) 6>&1 | Out-Null }
    catch { Write-Host "   the skin tones could not be shown: $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 500
    Save-Shot "emoji-$theme-3-tones.png"
    if (Find-UiShown -Id 'EmojiBack') { Invoke-Ui -Id 'EmojiBack' }

    Set-UiValue -Id 'EmojiSearch' -Text 'rocket'
    Start-Sleep -Milliseconds 300
    Invoke-Ui -Id (Get-FirstPicture)
    Start-Sleep -Milliseconds 600
    Save-Shot "emoji-$theme-4-chosen.png"

    # For the text.
    $blocks = @(Get-UiIds -Prefix 'Block:' | Select-Object -Unique)
    if ($blocks.Count -lt 2) { Write-Host '   the note has no blocks to type in'; continue }
    Set-UiFocus $blocks[1]
    Start-Sleep -Milliseconds 300
    # The item is named with an ellipsis of one character, which a script
    # kept in plain ASCII cannot hold as it is.
    Invoke-UiMenu 'Format' ('Emoji' + [char]0x2026)
    if (-not (Wait-Panel)) { Write-Host '   the panel did not open for the text'; continue }
    Start-Sleep -Milliseconds 600
    Save-Shot "emoji-$theme-5-text.png"

    Set-UiValue -Id 'EmojiSearch' -Text 'party popper'
    Start-Sleep -Milliseconds 300
    Invoke-Ui -Id (Get-FirstPicture)
    Start-Sleep -Milliseconds 600
    Save-Shot "emoji-$theme-6-typed.png"
    # The caret goes to the heading below, which is still in sight: the
    # paragraph is then drawn as it stands while nobody types in it.
    Set-UiFocus $blocks[2]
    Start-Sleep -Milliseconds 700
    Save-Shot "emoji-$theme-7-drawn.png"

    # The end of the list.
    Invoke-Ui -Id $icon
    if (Wait-Panel) {
        Invoke-Ui -Id 'EmojiJump:Flags'
        Start-Sleep -Milliseconds 700
        Save-Shot "emoji-$theme-8-flags.png"
    }
}
Stop-Fixture-Processes
