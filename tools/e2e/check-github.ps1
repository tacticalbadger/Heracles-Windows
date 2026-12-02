<#
.SYNOPSIS
    The GitHub board in a packaged build, as far as it goes without anyone
    signing in: the board opens, a trial run may connect, and GitHub itself
    answers a request for a sign-in code.

.DESCRIPTION
        tools\e2e\check-github.ps1 [-Arch arm64|x64]

    Starts build\release\Heracles-<version>-win-<arch>\Heracles.exe on the
    fixture, first as any test run and then as a trial run
    (HERACLES_GITHUB=trial), and checks that

      1. a run on a test library opens the GitHub board and says why it does
         not connect, and asks GitHub nothing;
      2. a trial run may connect: Connect to GitHub asks GitHub for a code,
         and the code GitHub gives is shown. This is the real GitHub, asked
         with the Client ID the package carries, through the app's own
         networking: the one request that can be made without a person;
      3. Cancel puts things back, and nothing was kept in Windows'
         credentials, since nobody signed in.

    The code is never used: nothing is typed at github.com, the clipboard is
    not touched and no browser is opened. A code that is not used runs out
    by itself after fifteen minutes.

    What this cannot check is everything after a sign-in: that needs a
    person at github.com. The app's tests cover it against a scripted
    GitHub.

    Needs tools\build.ps1 core package for the architecture, and the
    network. Everything goes through UI Automation patterns: no mouse, no
    keyboard, no clipboard. Exit code: the number of checks that failed.
#>
[CmdletBinding()]
param(
    [ValidateSet('', 'arm64', 'x64')]
    [string]$Arch = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$E2e = $PSScriptRoot
$Root = Split-Path -Parent (Split-Path -Parent $E2e)
$Fixture = Join-Path $Root 'build\e2e'
$LogFile = Join-Path $Fixture 'heracles.log'
. (Join-Path $E2e 'ui-check.ps1')

if (-not $Arch) {
    # The machine's architecture, as in build.ps1 (an emulated shell reports its own).
    $machine = [Environment]::GetEnvironmentVariable('PROCESSOR_ARCHITECTURE', 'Machine')
    if (-not $machine) { $machine = $env:PROCESSOR_ARCHITECTURE }
    $Arch = if ($machine -eq 'ARM64') { 'arm64' } else { 'x64' }
}
$Version = (Get-Content (Join-Path $Root 'VERSION') -Raw).Trim()
$Package = Join-Path $Root "build\release\Heracles-$Version-win-$Arch"
$Exe = Join-Path $Package 'Heracles.exe'
if (-not (Test-Path $Exe)) { throw "no package at ${Package}; run: tools\build.ps1 core package -Arch $Arch" }
# The item a trial run would keep a sign-in as (GitHubPolicy.TrialCredential).
$TrialCredential = 'com.heracles.notes.native.github.trial'

function Step([string]$text) { Write-Host "==> $text" -ForegroundColor Cyan }

# Instances of the app started from under a folder.
function Get-ProcessesUnder([string]$folder) {
    @(Get-Process -Name 'Heracles' -ErrorAction SilentlyContinue | Where-Object {
            try { $_.Path -and $_.Path.StartsWith($folder.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase) } catch { $false }
        })
}

function Stop-ProcessesUnder([string]$folder) {
    $running = Get-ProcessesUnder $folder
    $running | Stop-Process -Force
    $running | ForEach-Object { try { $_.WaitForExit(5000) | Out-Null } catch { } }
}

function Get-Log { @(Get-Content $LogFile -ErrorAction SilentlyContinue) }

# Whether Windows holds a credential of this name for the account.
function Test-Credential([string]$name) {
    $listed = & cmdkey.exe "/list:$name" 2>$null
    # With none, cmdkey still prints the name it was asked for, and "NONE".
    return [bool](@($listed) -match ('Target:.*' + [regex]::Escape($name)))
}

function Start-App([string]$trial) {
    Stop-ProcessesUnder (Join-Path $Root 'build')
    & (Join-Path $E2e 'make-fixture.ps1') 6>&1 | Out-Null
    # The app is started through the shell and takes this script's
    # environment with it: set for the moment of the launch, and put back.
    $before = [Environment]::GetEnvironmentVariable('HERACLES_GITHUB', 'Process')
    [Environment]::SetEnvironmentVariable('HERACLES_GITHUB', $trial, 'Process')
    try { & (Join-Path $E2e 'launch.ps1') -Exe $Exe -Wait 0 --e2e-seed 6>&1 | Out-Null }
    finally { [Environment]::SetEnvironmentVariable('HERACLES_GITHUB', $before, 'Process') }
    return (Wait-Ui { Find-Ui -Id 'Sidebar' } 30000)
}

function Exit-App {
    for ($try = 0; $try -lt 3; $try++) {
        try { Invoke-UiMenu 'File' 'Exit' } catch { }
        if (Wait-Ui { @(Get-ProcessesUnder $Package).Count -eq 0 } 8000) { return $true }
    }
    return $false
}

if (Test-Credential $TrialCredential) { throw "Windows already holds a credential named $TrialCredential (a trial run signed in). This check expects none: remove it in Credential Manager first." }

try {
    Step '1. A run on a test library opens the board and does not connect'
    $appeared = Start-App $null
    Test-Ui 'app: it starts' { $appeared }
    Test-Ui 'log: it says GitHub is off for this run, and why' { (Get-Log) -match 'github: off: .*HERACLES_GITHUB=trial' }
    Invoke-UiMenu 'File' 'GitHub Issues'
    $opened = Wait-Ui { Find-Ui -Id 'GitHubConnectPanel' } 10000
    Test-Ui 'board: File > GitHub Issues opens it, on how to connect' { $opened }
    Test-Ui 'board: it says why this run does not connect' { "$(Get-UiName 'GitHubWhyNot')" -match 'HERACLES_GITHUB=trial' }
    Test-Ui 'board: there is nothing to press to connect' { -not (Find-Ui -Id 'GitHubConnect') }
    Test-Ui 'sidebar: the board is listed like a note' { Get-UiId -Name 'GitHub Issues' -Prefix 'note:' -Within 'Sidebar' }
    $gone = Exit-App
    Test-Ui 'app: File > Exit ends it' { $gone }

    Step '2. A trial run asks GitHub for a code'
    $appeared = Start-App 'trial'
    Test-Ui 'app: it starts as a trial run' { $appeared }
    Test-Ui 'log: this run may connect' { (Get-Log) -match 'github: this run may connect' }
    Invoke-UiMenu 'File' 'GitHub Issues'
    $offered = Wait-Ui { Find-Ui -Id 'GitHubConnect' } 10000
    Test-Ui 'board: it offers to connect' { $offered }
    if ($offered) { Invoke-Ui -Id 'GitHubConnect' }
    # GitHub itself answers this, over the network.
    $shown = Wait-Ui { Find-Ui -Id 'GitHubCode' } 45000
    Test-Ui 'github: asked with the Client ID the package carries, it gives a code, and the code is shown' { $shown }
    Test-Ui 'github: the code is of the form people type (XXXX-XXXX)' { "$(Get-UiValue 'GitHubCode')" -cmatch '^[A-Z0-9]{4}-[A-Z0-9]{4}$' }
    Test-Ui 'board: one button copies the code and opens GitHub (not pressed here)' { Find-Ui -Id 'GitHubCopyCode' }

    Step '3. Cancel puts things back, and nothing was kept'
    if (Find-Ui -Id 'GitHubCancel') { Invoke-Ui -Id 'GitHubCancel' }
    $back = Wait-Ui { Find-Ui -Id 'GitHubConnect' } 10000
    Test-Ui 'board: cancelled, it offers to connect again' { $back }
    Test-Ui 'windows: no sign-in was kept, since nobody signed in' { -not (Test-Credential $TrialCredential) }
    Test-Ui 'log: no unhandled exception on the way' { -not ((Get-Log) -match 'unhandled exception') }
    $gone = Exit-App
    Test-Ui 'app: File > Exit ends it' { $gone }
}
finally {
    Stop-ProcessesUnder $Package
}

Show-UiResults
exit $script:UiFailed.Count
