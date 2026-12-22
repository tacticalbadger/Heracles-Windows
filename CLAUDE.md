# Heracles (Windows) — working notes for Claude

Read this first on any machine. It is the handoff between sessions and
machines; memory files do not travel, this file does.
**Update the "Current state" section at the end in every commit** (write it
before committing, so the commit describes itself).

## What this is

Heracles is a local-first, hierarchical notebook: pages in notebooks, a
block editor, split panes and kanban boards, all in one SQLite database.
This repository is its native Windows app: a C# (WPF) shell over the Rust
core `heracles-core`.

It began as an Electron app. The Mac side was rebuilt as a native app
(Swift over the Rust core, repo https://github.com/tacticalbadger/Heracles,
version 0.4.0). On 2026-11-22 the owner decided the Windows side does the
same: no Electron, the same core, feature parity with the Mac app.

**The Mac app is the behavioural reference, at its commit `aa2a401`**
(2026-12-21: its 0.8.0). The app was first
built against `5dd0252`; on
2026-11-25 the sixteen commits to `91076bf` (its 0.4.0) were read and
brought across, on 2026-12-02 the thirty-two after that, to `9551e24`
(its 0.5.0 and 0.5.2: see "0.3.2" at the end of these notes), later
the same day the eleven after those, to `7ed9742` (its 0.5.3, panes
arranged by dragging: see "0.3.3"), on 2026-12-11 the eight after
those (its 0.5.4, every emoji: see "0.5.4"), on 2026-12-13 the
fifty-eight after those (its 0.6.0, tables, PDFs and whiteboards, and
three commits more: see "0.6.0"), and on 2026-12-22 the 180 after those
(its 0.7.0, mind maps, and its 0.8.0, a library folder: see "0.8.0").
**From 0.5.4 on a Windows
version carries the Mac's number** (see Decisions). When the design is
silent, do what the Mac app does. Two places to read it:

- The Mac repository itself, cloned beside this one (`..\Heracles`). Read
  it; never add it as a remote here and never push to it. **Its working
  tree may be behind**: `git fetch origin` there, then read from
  `origin/main` (`git show origin/main:macos/Sources/HeraclesApp/Updates.swift`,
  `git log --oneline aa2a401..origin/main` for what is new since). Fetching
  changes nothing of the owner's; do not pull or check out in his clone.
  Its `CHANGELOG.md` says what each of its versions gained, its
  `docs/status.md` what is built and what was never tried, and
  `docs/superpowers/specs/` has the design of each larger thing (the
  GitHub board's is the one to read before touching `app\Heracles\GitHub`,
  the table's before `Editor\*Table*`, the PDF's before `app\Heracles\Pdf`,
  the whiteboard's before `app\Heracles\Whiteboard`, the mind map's
  before `app\Heracles\MindMap`, and the library folder's before
  `app\Heracles\LibraryFolder` or `core\src\store\folder`).
  **To take its core**: `git -c core.autocrlf=false archive <commit> core |
  tar -x -C <scratch>` for the old and the new commit (without that
  setting the files come out with Windows line endings and every one of
  them "differs"), then `git merge-file` for the files this
  repository changed, and a plain copy for the rest. Those files, as of
  0.8.0: `src/ffi.rs`, `src/model.rs`, `src/store/tasks.rs`,
  `tests/files.rs`, and of the library folder `src/store/folder/file.rs`,
  `identity.rs`, `mod.rs` and `place.rs`, with `tests/folder_identity.rs`,
  `folder_library.rs` and `folder_place.rs`; `src/store/folder/number.rs`
  and `uniffi.toml` are only here. `diff -rq` of the two trees says so
  for certain. Every one of the folder's is under "For the Mac
  repository", and gone from this list once the Mac has taken it.
- The first commit of this repository is the Mac's tree at `5dd0252`,
  unchanged, for what the app was first built from:
  `git show <first commit>:macos/Sources/HeraclesApp/PaneTree.swift`. Find
  the commit with `git rev-list --max-parents=0 HEAD`. What the Mac gained
  after that is only in its own repository.

The design is `docs/superpowers/specs/2026-11-22-native-windows-app-design.md`.
The plans are in `docs/superpowers/plans/`, one per stage.

**One branch: `main`.** Commit when the owner asks. Push when the owner
says.

## Decisions

Owner, 2026-11-22:

- No Electron. A native Windows app with feature parity with the Mac app.
- The Rust core, the same crate the Mac uses.
- The decisions of the Toolbox Windows port stand (`..\Toolbox_Windows`):
  WPF on .NET 10 in C#, bindings from `uniffi-bindgen-cs` v0.12.0 (UniFFI
  0.32), PowerShell build and release scripts, unsigned self-contained zips
  for ARM64 and x64 (disc images here, from 0.2.1: see below), nothing of
  the owner's own setup in git.
- The editor is native: one rich-text box per block, the Mac editor's
  design translated. Not a web view.
- The GitHub repository is rebuilt around the new app.
- Commits are authored as `tacticalbadger`.

Owner, 2026-11-23:

- A release is handed out as a disc image (an ISO), from 0.2.1 on. 0.2.0
  was two zips.

Owner, 2026-11-25:

- The Windows app is brought to parity with the Mac app as it now stands
  (its 0.4.0), tested, and released. What the Mac had gained: an app icon,
  updating itself, "the original app" where it said "Electron", and a
  proprietary licence.
- **The licence is the Mac's**: proprietary, all rights reserved, the
  source published to be read. He was asked, and answered "Match the
  Mac". **It had already been done**: his decision of 2026-11-23 (see
  Conventions) was carried out that day by a commit made on the Mac
  (`4946a75`), which the session that asked had not fetched. The two
  answers agree, and `LICENSE` is as that commit left it. 0.2.0 and 0.2.1
  went out under MIT and stay so for whoever has them; 0.3.0 is the first
  release under the new terms.

Owner, 2026-11-25, later the same day (said in a Toolbox session, of both
apps: "both should be packaged installers as well. go ahead and build
releases for heracles and toolbox as msi or exe installers. install the
dependencies now"):

- **A release also carries an installer for each processor**, from 0.3.1
  on. This takes "an installer" off the out-of-scope list below. What
  Claude chose within that, open to change:
  - **An EXE made with Inno Setup 7, not an MSI.** The app replaces its
    own folder when it updates, and Windows Installer repairs or resents
    files it did not put there. The installer is per user
    (`PrivilegesRequired=lowest`, into `%LOCALAPPDATA%\Programs\Heracles`),
    so the app can change the place it lives in and nobody needs an
    administrator.
  - **The uninstaller is kept outside the app's folder**
    (`%LOCALAPPDATA%\Heracles\uninstall`), because an update replaces
    that folder whole and would take the uninstaller with it. For the
    same reason the installer treats the app's folder as the app's alone,
    as the updater does: it refuses a folder that holds other things,
    empties one that holds Heracles before installing, and the
    uninstaller removes the folder whole. It leaves the library
    (`%APPDATA%\Heracles`) alone.
  - **The disc image now holds the installer too**, beside the `Heracles`
    folder and `README.txt`, so a disc is enough either way.
  - **The archive (`.zip`) and the feed are as they were.** Nothing about
    updates changed, and a copy of 0.3.0 takes 0.3.1 as any other update.
  - **The app keeps the version under "Installed apps" right**
    (`Support/InstalledCopy.cs`): the installer writes the version it
    installed, and the app, which then updates with no installer
    involved, writes its own at start into the entry of the folder it
    runs from. Unlike links and reminders this is done on a test library
    too: it claims nothing, and can only touch the entry of the very
    folder the copy is in.
  - Inno Setup is free to use; its authors ask commercial users to buy a
    licence (https://jrsoftware.org/isorder.php), which is not required.
    Whether this use calls for one is the owner's to decide.

Owner, 2026-12-02 (again in a Toolbox session, and meaning this app: the
Toolbox Mac repository had gained nothing, this one's had gained 32
commits): "the macOS app has been updated with multiple features that
should be in the changelog. those features need to be added and a new
release published with version 0.3.2. there is also an issue with the
update notification where a user downloads the update and still receives
the notification. that needs to be resolved as well in this release".

- **Parity with the Mac's 0.5.0 and 0.5.2, released as 0.3.2.** What that
  came to, and Claude's calls within it, each open to change:
  - **The GitHub board is the Mac's, part for part** (`app\Heracles\GitHub`):
    the core decides everything about issues, and the app signs in, sends
    what the core builds and shows what comes back. It signs in as the
    same registered app, "Heracles Notes", with the same public Client ID,
    which is in `tools\github-config.json` as it is in the Mac's
    `github-config.sh`.
  - **The sign-in is kept in Windows' credentials** (Credential Manager,
    a generic credential, this account only) where the Mac has the
    keychain: `com.heracles.notes.native.github`, and
    `…github.trial` for a trial run.
  - **Only a packaged copy can connect.** The package step writes
    `Heracles.github.json` beside the program, as it writes the update
    settings; a build made any other way says on the board that it was
    built without them. A run on a test library connects only with
    `HERACLES_GITHUB=trial` as well, as on the Mac.
  - **The sidebar stays a list, and takes drags by where on a row the
    pointer is** (`Sidebar\SidebarDrop.cs`): the upper edge of a row is
    "before it", the lower edge "after it" (or "inside it, first" under an
    open row), and the middle of a row that holds notes "inside it, at the
    end". The Mac rebuilt its sidebar as an outline view to get dragging;
    here the list already had rows of its own, so only the dragging was
    added, and the Mac's rules for where a note lands were kept.
  - **The update fault was this**: an update that had been fetched, with
    "Later" chosen, waits to be installed when the app quits, and the
    daily look went on offering it, every day, to someone who had already
    said yes. A fetched build is now announced once
    (`UpdateAnnouncements.Decide`); asked for from the menu, it is still
    shown, ready. Nothing else about updates changed. (Found by reading
    `UpdateCenter`; this PC's own log showed no such day, so which of the
    owner's copies saw it is not known. The other way to "download the
    update and still be told": taking the installer from the release page
    while an older copy from a disc still runs from another folder. That
    copy is still an old copy, and says so.)
  - **The library changes when 0.3.2 first opens it** (tables for the
    GitHub board, as on the Mac), and an older version will then refuse
    it. The release notes say so.

Owner, 2026-12-02, later the same day (a third time in a Toolbox session,
and again meaning this app: the Toolbox Mac repository had still gained
nothing, this one's had gained eleven commits and its 0.5.3): "another
feature was added to the macOS version and a new build pushed. this will
need feature parity with a new build published".

- **Parity with the Mac's 0.5.3, released as 0.3.3**: panes arranged by
  dragging. What the Mac's owner asked of it is quoted in its design
  (`docs/superpowers/specs/2026-12-02-pane-dragging-design.md` there):
  "I want to drag and orient the note/page panes myself, so 2 panes can
  be split horizontally and stacked with a single or more vertical pane.
  There should be no limits built in the app for splitting or
  orientation, and this should be done without breaking any existing
  features." No version was named this time; 0.3.3 is the next one.
  Claude's calls within it, each open to change:
  - **The tree and the arithmetic are the Mac's, line for line**
    (`PaneTree.Dropped`, `Groups`, `PaneSplit.Resized`, `PaneDropZones`),
    with its tests carried over. The rules are in its design and under
    "Found on Windows" here.
  - **What takes a drop over a note is a view of the app's own, as on the
    Mac** (`PaneDropView`), in the pointer's way only while a pane or a
    tab of this window is being dragged. Here it is always there and lets
    the pointer through the rest of the time, which needs no layout pass
    at the moment a drag begins.
  - **Nothing watches for the end of a drag.** The Mac's SwiftUI never
    says a drag is over, so its window looks at the mouse button every
    0.15 s. Windows' own drag (`DragDrop.DoDragDrop`) returns when the
    drag is over, dropped or not, so the drag is begun before it and
    ended after it, in a `finally`. For the same reason there is no "a
    drop the window lost track of".
  - **A pane is carried under a name of its own** (`Heracles.Pane`), as a
    tab and a card already were here, and never as text. The Mac carries
    all three as text and notes what that costs.
  - **A tab or a pane of another window is refused** where it used to be
    shown as welcome and then do nothing: a row of tabs takes only what
    this window is dragging.
  - **The divider's least is the Mac's new one** (12 %, or a quarter of
    what the two panes beside it have). The fault it mends was a
    different one here: see the release notes.
  - **Split Left and Split Up are in a tab's menu only**, as on the Mac,
    not in the View menu.

Owner, 2026-12-11 (in this repository's own session, for once): "the
macOS version was updated today with full emoji support. get up to speed
on both, and update the windows version to have feature parity. then
build a new release with the same version (0.3.5) to signify it has
feature parity". The Mac's release of that day is 0.5.4, not 0.3.5, and
the Windows app was at 0.3.3, so he was asked which number was meant, and
whether the release was to be published. His answers: "the windows app
should have the same version as the macos app does right now", and to
publish it.

- **A Windows version carries the Mac's number, from 0.5.4 on.** This
  app at a version does what the Mac app does at that version. 0.5.4 is
  the release after 0.3.3, and nothing has the numbers between. This
  replaces "Windows versions are numbered on their own" (below). Which
  build is newer is still decided by the build number, the commit count,
  so the jump changes nothing about updates. **Not decided, and his to
  say when it comes up**: what a release that is Windows' alone is called
  (a fix the Mac does not need), now that the next number up is the
  Mac's to take.
- **Parity with the Mac's 0.5.4: every emoji**, for a note's icon, a
  callout's icon and in the text. The Mac's design is
  `docs/superpowers/specs/2026-12-11-emoji-library-design.md` in its
  repository: read it before touching `app\Heracles\Emoji`. Claude's
  calls within it, each open to change:
  - **The list is the core's, taken as it is** (`core/src/emoji`, the
    Mac's files byte for byte). It is made in the Mac's repository, by
    its `tools/emoji/generate.py` from Unicode's data files; that script
    is not copied here. When Unicode has a new list, it arrives with the
    Mac's core.
  - **Which emoji this PC can draw is asked of the library that draws
    them** (Emoji.Wpf, over the system's emoji font), where the Mac asks
    its font. That is not the same as what Windows can show: the library
    draws 261 flags of its own (Windows' font has none), and draws
    nothing for a few emoji the font has. What it lays out as one
    picture is offered and nothing else (`EmojiGlyphs.SystemDraws`): on
    this PC 3,747 of Unicode's 3,963, shown as 1,907 of its 1,923
    choices. "Found on Windows" has the rules and what is left out.
  - **A note draws in colour exactly what the panel offers.** The emoji
    in a line of text are found by the core's list
    (`EmojiCatalog.Runs`), no longer by the library's own, which ends at
    Emoji 15.0 and drew a newer emoji as its parts.
  - **A picture's skin tones are shown in the panel itself**, in place
    of everything else, with a button and Escape to go back. The Mac
    brings up a menu; a menu of twenty-six rows is taller than many a
    screen here. A screen reader, and a check, opens them by "expand".
  - **The panel is a popup the app closes itself** (`PanelPopup`): at a
    click anywhere else in the window, when the window is left, moved or
    resized, and at Escape. A popup left to close by itself lets go the
    moment the menu of skin tones opens its list.
  - **What was chosen lately and the skin tone are kept in
    `emoji.json`**, beside the log (`%LOCALAPPDATA%\Heracles`), where the
    Mac has its preferences. A run on a test library keeps its own in
    that library's folder, and the tests keep none.
  - **The group buttons are symbols of the system's icon font**, where
    the Mac has SF Symbols. Each was looked at before it was chosen.
  - **Unicode's licence notice is `Licenses\Unicode.txt` beside the
    program**, in every package; the package step refuses a build
    without it.
  - **A right-click on a block that is not being typed in brings up its
    menu at once.** It used to move the caret and show nothing, and that
    stood in the way of "Insert Emoji…": see "Found on Windows".
  - **Not taken on**: emoji in the block being typed in are still drawn
    in one colour (see "Known faults"). It is the first thing anyone
    will see after choosing an emoji for the text, and it is its own
    piece of work.

Owner, 2026-12-13 (in this repository's own session): "the macos version
just got a load of feature updates and a bug fix. make the windows
version have parity. build a push a new release". The Mac's release of
that day is 0.6.0, fifty-eight commits after its 0.5.4, and by the rule
above this one carries the same number.

- **Parity with the Mac's 0.6.0, released as 0.6.0**: tables in a note;
  Word, Excel and CSV files imported, and files dropped on the sidebar;
  PDFs kept whole and shown as their pages; whiteboards. Each has a
  design in the Mac's repository, under `docs/superpowers/specs/` there
  (`2026-12-12-tables-and-files-design.md`, `2026-12-12-pdfs-design.md`,
  `2026-12-12-whiteboard-design.md`): read it before touching the part. Claude's calls within it, each open to change:
  - **PDFs are read, drawn and written by PDFium, a library beside the
    program. This is the one new thing the app depends on, and the owner
    did not choose it: his to overturn.** The Mac has PDFKit, which is
    the system's. Windows has nothing of its own that will do: its
    `Windows.Data.Pdf` draws a page and that is all (no text, so no
    search, no selecting, no "page of its text"; no links; and it writes
    nothing), and a web view is ruled out by the first decision of all.
    PDFium is the library Chromium reads PDFs with. What is taken is the
    build the `bblanchon.PDFium.Win32` package carries (version
    161.0.8206, for ARM64 and x64, **built without a JavaScript engine
    and without XFA**, so a PDF runs no code here). It is its authors':
    BSD and Apache 2.0, with the components it is built from under
    their own terms, and every notice is in `Licenses\PDFium.txt` beside
    the program, which the package step refuses a build without. It adds
    some 7 MB to the app's folder.
  - **A PDF's text is read by the app and handed to the core with the
    file**, as on the Mac (`Store.ImportPdf(path, parent, PdfText)`):
    the core keeps the file and the words, and reads no PDF itself.
  - **A PDF's Find field has two buttons beside it**, for the next place
    and the one before. The Mac has the field alone, with Return and
    Shift-Return; those work here too, and the buttons are for a mouse.
  - **A page number is gone to when the keyboard leaves its box**, as a
    title is kept, as well as at Enter.
  - **A whiteboard has no scroll view.** The Mac's canvas is the
    document of a scroll view that magnifies, grown a screen at a time
    to seem endless. Here what is in view is a place on the board and a
    zoom (`WhiteboardController.Origin`, `Zoom`), and everything on it is
    drawn through that: it has no edge because nothing says where one
    is. So there are no scroll bars. **The wheel moves the canvas** (with
    Shift, across), **Ctrl with the wheel zooms** about the pointer,
    Space and a drag moves it as on the Mac, and so does a drag with the
    wheel pressed.
  - **Control stands where the Mac has Command, and Alt where it has
    Option**: Ctrl held stops things lining up while they are dragged,
    Ctrl with a double-click on a link opens its note beside, Alt with a
    drag moves a copy.
  - **While a board has the keyboard its keys are answered by the board
    itself** (`WhiteboardController.KeyDown`), before the window's own
    are asked: the letters of the tools, the brackets, Delete, the arrow
    keys, and Ctrl with Z, Y, A, C, X, V, D and G. The Mac's menus send
    those down its chain of responders; here a menu's key is the
    window's, and a key the board takes never reaches it. Ctrl+D
    duplicates what is selected on a board whenever a whiteboard is in
    the pane with the keyboard, as on the Mac, and copies the whole note
    by the menu only.
  - **The three shapes are three buttons of the bar.** The Mac has one,
    with a menu.
  - **A board is written out from a drawing of itself**
    (`WhiteboardController.Picture`): what every view on it has drawn,
    each in its place, with nothing of the screen's. A PNG is that
    drawing painted. A PDF is that drawing written piece by piece with
    PDFium (`PdfDrawing`), **its text as text, in its own font, which
    goes into the PDF whole**: a board with a few words on it is a PDF
    of a megabyte or more. A font over 4 MB (the emoji's, a collection
    of an East Asian script's) is not put in: its letters are written as
    their outlines, to be seen and not selected.
  - **A table makes views only for the cells in sight**
    (`TableGridView`), where the Mac makes one for every cell. A sheet
    at the core's limit (10,000 cells) opens in half a second so.
  - **A sidebar row is chosen when the button comes up on it**, not when
    it goes down. See "Found on Windows": a press that opened the note
    took away the board it was being dragged to.
  - **A board and each thing on it can be "invoked"** by a screen
    reader, and by a check: on the board it is a click in the middle of
    what is in view, which with a tool in hand makes its thing there,
    and on a thing a double-click on it. Nothing on the Mac has this.
  - **A card has no shadow.** The Mac's has a soft one, the view's and
    not drawn. Here an effect on each of two hundred cards is what would
    make a board drag.
  - **The Mac's fix is one this app never needed**: there, Paste was
    greyed out with only a picture on the clipboard. Here Paste was
    never greyed out for what the clipboard holds. The rule itself was
    brought over (`BlockEditorController.CanPaste`), and with it one
    thing that was wrong here: a picture pasted into a table's cell is
    no longer kept in the library, where nothing would show it.
  - **Not taken on**: the Mac's `--snapshot` pictures and its self-test
    (`look-whiteboard.ps1`, `check-pdf.ps1` and `check-whiteboard.ps1`
    here); its `tableContext`, which tells the menu bar what the table
    the caret is in has ticked (the menu here asks as it opens); and
    touch, a pen that is a pen, and pinching, none of which the Mac has
    a word about and none of which was tried.

Owner, 2026-12-22 (in a session of Utopia for Windows, of both apps):
"utopia-windows and heracles windows have both received some updates.
get the apps to parity and publish new builds". The Mac's releases since
0.6.0 are 0.7.0 (mind maps) and 0.8.0 (a library folder), 180 commits,
and by the rule above this one carries the later number: **there is no
0.7.0 for Windows**, and 0.8.0 holds both. The work was done by two
agents at once, each on a branch and a working copy of its own, and
joined (see "0.8.0" at the end of these notes).

Claude's calls about mind maps (the Mac's 0.7.0, ported 2026-12-22), each
open to change. The design is the Mac's
(`docs/superpowers/specs/2026-12-18-mind-maps-design.md` in its
repository); these are the places where Windows had to choose:

- **The map is drawn once and kept.** The Mac's canvas is the document of
  a scroll view that magnifies, and draws the part of itself that is
  dirty. Here `MapSurface` holds two pictures WPF keeps, the map and the
  marks of the selection and the pointer over it, under one transform:
  the map's is made again only when the map changes, and moving and
  zooming draw nothing. There is no scroll view, as for a whiteboard;
  the two share `Support\CanvasViewport.cs`, and the outline is the same
  viewport held to a list (`ListInset`).
- **A title is drawn with `FormattedText` and typed in a `BlockTextBox`
  moved over it** (`TopicTitle`, `MindMapController.Typing.cs`). The
  map's title is the truth: what the box holds is compared with it at
  every change (`BlockEditorController.Diff`), so the box never owns the
  text, and a title's own steps of undo are the controller's. Emoji are
  pictures over glyphs that are not drawn, as everywhere here.
- **`MindMapDocument` is a class that is copied**, where the Mac's is a
  value. `Change` works on a copy and then shows it; whoever keeps a map
  and means to change it copies first (`Copy`, `With`). A topic, a
  boundary and a relationship are records that never change.
- **Keys.** WPF tells of a key and of what it typed apart, so `KeyDown`
  has the commands and `TextTyped` the letters. The canvas answers its
  own keys before the window is asked, as a whiteboard does. Ctrl is the
  Mac's Command and Alt its Option: Ctrl+Enter edits a title (and F2, as
  Windows renames), Ctrl+/ folds, Ctrl+L draws a relationship, Ctrl+D
  duplicates, Alt+Up and Alt+Down move a topic, Ctrl+Shift+O is the
  outline, and Ctrl+F is Find in Mind Map while a map has the keyboard.
  None was taken from anything: Ctrl+L, Ctrl+/ and Ctrl+Shift+O were
  free, and the window's Ctrl+F and Ctrl+D ask what the pane with the
  keyboard shows. Ctrl+L, Ctrl+/ and Ctrl+Shift+O are bound to the
  window too, for the title being typed, a note and the bar, and do
  nothing with no map in that pane.
- **The mouse.** The menu opens on a right-click and on the menu key;
  Alt with a drag copies; Ctrl with a click on a link's sign opens it
  beside; the middle button moves the map, as Space and a drag do; the
  wheel moves it and with Ctrl zooms.
- **The bar's Map and Outline are two buttons with words**, and its
  pictures of what the icon font has no symbol of (a child, a sibling, a
  relationship, a boundary, a summary, the shape) are drawn in
  `MindMapBar.Drawn`.
- **Each topic is there for UI Automation though it is only drawn**
  (`MapTopicPeer`): found as `MapTopic:<id>`, named by its title, saying
  what it carries, to be selected as a click would, and with a value
  that sets its title. The first 400 in layout order are told of. The
  Mac's canvas says nothing of its topics.
- **A map's PDF has its titles as outlines over text that is not
  drawn** (`PdfDrawing.RunsStayWhole`, `PdfBuilder.HiddenText`). A
  whiteboard's PDF writes each glyph as a piece of text of its own. On a
  page of short titles far apart, PDFium (which is Edge's and Chrome's
  reader too) takes such pieces to run downwards and reads a title a
  letter to a line, and Find finds no word. The outlines are also the
  right weight, which the PDF's own copy of a variable font is not. It
  is drawn in the light's colours with no paper; the picture is on the
  canvas's paper in the window's colours, two pixels to a unit and at
  most 8000 on a side.
- **Note > Duplicate copies the note whatever has the keyboard**, and
  Ctrl+D is the map's or the board's while one has it. Before, the menu
  item ran the same code as the key, and with a whiteboard in the pane
  it duplicated the selection, against the comment beside it and the Mac.
- **Imports needed nothing here**: the core's own list of extensions
  already feeds the dialog's filter and what the sidebar takes.
- **Not taken on**: the Mac's `--snapshot` pictures and self-test of a
  map (`look-mindmap.ps1` and `check-mindmap.ps1` here), and its
  `MindMapState`, which tells the menu bar what can be chosen (the menus
  here ask as they open).

Claude's calls about updates, open to change, **each easy to change before
a version is out and hard after**, since every copy that is out goes on
doing what it was built to do:

- **The updater is the app's own code**, where the Mac uses Sparkle. Nothing
  like Sparkle fits an app with no installer: WinSparkle and NetSparkle run
  an installer and show notes in a web view, and Velopack wants its own
  packaging and has no signature of the developer's. What it has to do is
  small (read a feed, check a signature, fetch a zip, swap a folder), and
  the Mac's design names what must hold: an update is taken only if the
  owner signed it; a release cannot go out in a state that silently stops
  updates; a test run never finds the real release; no web view.
- **The feed is `update-feed.json` on every release**, read from
  `https://github.com/tacticalbadger/Heracles-Windows/releases/latest/download/update-feed.json`,
  which always serves the newest full release's copy. No server. Its form
  is in `Updates/UpdateFeed.cs`: an envelope holding a manifest (version,
  build number, notes, and for each processor the archive's address,
  length and SHA-256) as the exact bytes that were signed, and the
  signature. One signature therefore covers the archives too.
- **The signature is ECDSA on P-256 over SHA-256**, not Sparkle's Ed25519:
  it is what Windows itself computes, in the app (.NET) and in the release
  scripts (Windows PowerShell) alike, so neither needs a library.
- **Heracles for Windows has an update key of its own**, not the Mac's
  (which is in the Mac's keychain, and of another kind). The private half
  is in the Windows credential store of the account that makes releases,
  as `heracles-windows-update-key`; the public half is in
  `tools\update-config.json`. `tools\update-key.ps1` makes it, shows it,
  and writes it out to be kept. **Lose it and no copy can be updated
  again**: there is no provision for a lost key (Sparkle has one; nothing
  here does), so the way back is a build everyone puts in by hand.
- **The feed's address and the key are in a file beside the program**,
  `Heracles.update.json`, as they are in the Mac's Info.plist. Only the
  package step writes it, so a build made any other way never looks for
  updates.
- **The app's folder is replaced by the new version itself.** On quit the
  app starts the new version from where it was unpacked, with
  `--install-update`; that copy waits for the app to be gone, copies
  itself beside the app's folder, and swaps the two folders with two
  renames (`Updates/UpdateInstaller.cs`). No helper program, nothing
  running from a folder that is moved, and the long work done before
  anything is changed. Folders beside the app named `<name>.update-new`
  and `<name>.update-old` are the updater's while they carry its marker
  file; one without the marker is somebody's and is never touched.
- **The copy that installs does not take its command line at its word.**
  Anything that can start the app can write its arguments (Windows starts
  it with a link as its argument, and a link can be made to say
  anything), and `--install-update --target <folder>` names a folder to
  replace. So only a copy running from the updater's own unpacking folder
  (`<updates>\staged`, where nothing arrives but what was checked against
  the signed feed) installs anything, and only over a folder that holds
  `Heracles.exe`. The app as it is installed, started with those
  arguments, does nothing. Found by reading the code back for misuse
  before the release, not by a test; each guard then got a test that
  fails without it.
- The build number decides what is newer, as on the Mac, and it is the
  commit count, so it goes up by itself. It must stay below 65536: it is
  the last part of a Windows file version.
- A look sends the app's version and processor (the request's
  `User-Agent`) and nothing else.
- The menu items are in Help (the Mac has them in its app menu, which
  Windows has not). The daily look is on by default, three seconds after
  the first window and then once a day, and asks before anything is
  fetched.
- What the app remembers about updates is in
  `%LOCALAPPDATA%\Heracles\updates` (beside the log: it is about this copy,
  not about the library). A run on a test library keeps its own, inside
  that library's folder.
- Updates came in with 0.3.0. (0.3.1 is the same app with an installer.)

Claude's other calls of 2026-11-25:

- The icon is drawn from the Mac's own layers (`app\Heracles\Icon\*.svg`
  and `icon.json`, copied from `macos/Icon/Heracles.icon`) by
  `tools\make-icon.ps1`, with WPF, since Icon Composer is the Mac's. Windows
  draws an icon one way whatever the theme, so only the light style is
  used. Below 40 pixels the page is drawn larger and without its shadow.
- Reminders carry the icon: the identity's `IconUri` names `Heracles.png`
  beside the program.
- `docs/review-and-native-rewrite.md` is left as it was. The Mac has deleted
  its copy; here the owner's word of 2026-11-22 was to leave it, and the
  question put to him on 2026-11-25 was about the licence only.
- The app, its scripts and the README say "the original app" where they
  said "Electron", as the Mac's now do, and the core's copy of an imported
  library is `heracles-original-<time>.sqlite`. These notes keep the old
  word where they record what was decided or done at the time.

Claude's calls, open to change:

- What "as an ISO" means, which the owner did not say. One image for each
  processor, in place of the zip and not beside it
  (`Heracles-<version>-win-<arch>.iso`). On the disc: the app in a folder
  named `Heracles`, and a `README.txt` that says to copy the folder to the
  PC and run it from the copy (from 0.3.1 the installer is on the disc as
  well, and the README names it first). The disc is named `Heracles <version>`. The
  image is made by the part of Windows that writes discs (IMAPI2), so
  nothing is installed for it. The other reading was one image holding both
  processors: twice the download for everyone, so not taken.

- An existing Electron library is imported on first start, as the Mac does.
- The library lives in `%APPDATA%\Heracles`, the Electron app's folder.
- The core stays at `core/`, the path it has in the Mac repository, and its
  crate types are left as they are.
- The app is single-instance: a second launch hands over to the first. The
  change feed only works inside one process.
- No `--self-test` or `--snapshot` flags; the `tools\e2e` harness instead.
- A click opens a link, as on the Mac.
- Shortcuts are the Mac's with Ctrl for Command and Alt for Option.
- Windows versions are numbered on their own. The first native one is 0.2.0.
  (So it was until 0.3.3. From 0.5.4 a version is the Mac's: the owner,
  2026-12-11, above.)
- The exported `TaskPatch` is flat (a value plus a `clear_…` flag) because
  C# cannot express the nested optional the Mac's binding uses.
- Supported from Windows 10 version 2004.
- The application identity is `com.heracles.notes.native`.
- A task opens in a window of its own, not a sheet over the board: it is
  not modal, there is one per task, and it closes when its list goes to
  the trash. Its button says Close, where the Mac's says Done (a board's
  last column is called Done).
- A column is renamed where its name is, and its menu moves it left and
  right. The Mac's board can do neither; the design asks for both.
- A reminder is a scheduled toast under the identity above, and it opens
  its list by a `heracles://` link with no code of the app's running. The
  link also carries the reminder's identifier (`?reminder=…`), because the
  tag Windows knows a toast by is too short to hold one.
- **A run on a test library (`HERACLES_DATA_DIR` set) takes nothing of
  Windows for itself**: it does not register the link scheme or the
  identity, and it schedules no reminders. So no test, and no fixture,
  can put a notification on the owner's screen or take his links.
- A reminder whose task is renamed is scheduled again under the new name.
  (On the Mac the notification keeps the old one.)
- How the Mac editor's Swift value types are carried into C#
  (`app/Heracles/Editor/`): `RichText`, `TextStyle`, `TextLink`,
  `JsonValue` and `EditorSelection` are immutable with structural equality
  (a Swift `mutating func` on `RichText` returns a new one); `Block` and
  `EditorDocument` are mutable classes changed in place as on the Mac, with
  `Clone()` (deep) wherever Swift copies by assigning and `SameAs()` for
  comparison; `BlockIDs` passed `inout` is the class `BlockIds`; a Swift
  `Range<Int>` is `int start, int end`. A Swift function told apart by an
  argument label carries the label in its name (`insert(_:after:)` is
  `InsertAfter`, `stop(before:)` is `StopBefore`, `path(to:)` is `PathTo`,
  and `blocks(from:to:)` is `BlocksBetween`, since `Blocks` is taken). A
  Swift enum with a payload is a record struct with members that make it
  (`BlockTarget.Heading(2)`, `DropTarget.Before(id)`).
- What follows from blocks being classes, for anyone writing against the
  model: a block found in a document (`Block(id)`, `Stops`) **is** the
  block, not a copy, so a value needed from before a change is read before
  the change; one `Block` object must never sit in two places in a tree
  (`Fresh` and `Clone` make copies); and `Tidy` makes the lists of blocks
  anew, so no `Blocks` or `Children` list is kept across an edit.

Out of scope, because the Mac has not built them either: syntax colouring
in code blocks, find within a note, selecting text across blocks, resizing
an image, per-section sort modes, moving
a subtask under another task, HTML export. Also out: code signing, delta
updates and beta channels (the Mac rules those two out too). An installer
was on this list until the owner asked for one (2026-11-25, above), and
dragging notes in the sidebar until the Mac built it (0.3.2).

Claude's calls about the library folder (the Mac's 0.8.0, brought over
2026-12-22), each open to change:

- **The choice of a folder is a path, in a small file beside the log**
  (`%LOCALAPPDATA%\Heracles\library-folder.json`, `LibraryFolderSetting`),
  as what the app remembers about updates and about emoji is. It is this
  PC's, not the library's. The Mac keeps a bookmark as well, which
  follows a folder that is renamed or moved; Windows has nothing of the
  kind that needs no window on the screen, so here a folder that was
  moved is one that cannot be reached, and is chosen again where it now
  is (which asks nothing: it holds this same library). A run on a test
  library reads no such file.
- **Who this PC is** (`ThisPC`): for the hardware, the id Windows made
  for this installation (`MachineGuid`, which every program may read);
  for the name, the PC's name as Settings shows it under "Device name".
  Both are handed to the core and written nowhere else. The id is the
  installation's and not the hardware's, as the Mac's is: a library that
  outlives a new installation of Windows finds another, and its working
  copy takes a fresh id, which loses nothing. A copy kept of a version
  that lost is titled with the second: "Garden plan (from STUDY-PC)".
- **Library Location is a window of its own, and not modal**
  (`LibraryLocationWindow`), where the Mac has a sheet on the window it
  was asked for in. There is one for the app, brought forward if it is
  asked for again, and the app can be used behind it. Its buttons are
  the Mac's, with "Show in File Explorer" for "Show in Finder" and "PC"
  for "Mac" in every sentence.
- **A file's number is its index.** The Mac's core told one file from
  another by its number on the disk, and gave Windows none (see "For
  the Mac repository", 5). The core now asks Windows for it
  (`store/folder/number.rs`), and the app asks the same way for the two
  numbers a round compares itself (`FolderFiles.FileNumber`).
- **A service's conflict copy goes to the Recycle Bin by the shell**
  (`FolderFiles.Recycle`), with nothing asked and nothing shown. On a
  disk that has no Recycle Bin (a shared folder on another computer)
  Windows would delete it for good instead, so there the copy is left
  where it is, and joined again each round, which changes nothing.
- **The folder is watched with everything in it**, by one
  `FileSystemWatcher` (`FolderWatcher`), where the Mac watches the
  folder, `images` and `files` each by itself. Windows says when more
  happened than it kept word of, and that is taken as a change too.
  What the watcher says is still weighed against how the folder stood
  when the last round left it (`FolderStanding`), as on the Mac.
- **What starts a round by itself** besides its own timing: the app left
  for another program or brought forward (`Application.Deactivated` and
  `Activated`), and the PC going to sleep or waking
  (`SystemEvents.PowerModeChanged`). The Mac's four notifications.
- **The last round as the app quits keeps the dispatcher turning**, for
  at most ten seconds (`App.WaitForTheLibraryFolder`), as the wait for
  GitHub does: the round comes back to that thread.
- **Where a field's rule lives.** The Mac's `FieldText` is
  `Model\FieldText.cs`. A task's title and place and a column's name
  have it inside `StoredBox`, which every one of them is; a note's
  title in `NoteDetailView`; a task's notes in `TaskDetail`, which kept
  what was typed apart from what is stored already; and Rename in the
  sidebar where the dialog is asked for.
- **Two copies are driven by the app's own `--folder-check`**
  (`LibraryFolder\FolderCheck.cs`, the Mac's `FolderCheck.swift`), from
  `tools\e2e\check-folder.ps1`. A run refuses it unless it is on a
  library of its own, inside the check's own folder, with links
  followed. What a copy says goes to a file in that folder: a program
  with windows has nowhere else to say it. Its windows open behind
  whatever is in front.
- **The tests reach a database behind the app's back through Windows'
  own SQLite** (`winsqlite3.dll`, in `LibraryFolderEditorTests`), as
  the Mac's reach it through the system's. No package was added.
- **A folder that stays out of reach is said in the log once**, and
  again only when what failed changes: a round fails every minute, and
  the Mac writes each one to the system's log, which forgets; this log
  is a file that does not.
- **Not brought over**: iCloud's hidden versions of a file
  (`NSFileVersion`, and the seam for them in `FolderOutside`): Windows
  has none, and OneDrive keeps a conflict as a second file, which is a
  stray like any other. `followTheSetting`, which follows a bookmark:
  there is none. `Workspace.isLibraryLocationShown`: the window is the
  app's, not a window's. The copy of the app with an identifier of its
  own that the Mac's folder check makes: a trial run here keeps nothing
  outside its own data folder.

## Layout

```
core/                     heracles-core (Rust, edition 2024, UniFFI 0.32)
  src/doc/                block document model, HTML and Markdown conversion
                          (table.rs: a table read from and written to each)
  src/formats/            files read into pages: Word (.docx), Excel (.xlsx,
                          .xlsm), CSV and TSV, with the zip and XML they
                          are made of
  src/store/              SQLite schema, notes, boards, search, image store
                          (files.rs: a PDF kept whole beside the pictures,
                          and its words for the search)
  src/emoji/              Unicode's list of emoji (data.tsv, written in the
                          Mac's repository by its tools/emoji/generate.py,
                          with Unicode's license notice beside it), and
                          finding one in it
  src/store/folder/       the library kept in a folder (the Mac's 0.8.0):
                          counts and stamps, the library file, the join of
                          two libraries, what is kept twice and what is
                          gone, the file in and out of a folder (place.rs),
                          pictures and PDFs carried (carry.rs), and a
                          file's number on its disk (number.rs, which was
                          written here: see "For the Mac repository")
  src/folder.rs           what of that crosses to the app
  src/transfer.rs         import and export of files
  src/legacy.rs           the importer of the original (Electron) app's library
  src/changes.rs          the change feed
  src/ffi.rs              what crosses to the interface
  uniffi.toml             C# namespace Heracles.Core, class CoreApi
Cargo.toml, Cargo.lock    workspace with the one member; output in target\
app/
  Heracles/               the WPF project (net10.0-windows10.0.22621.0)
    App.xaml(.cs)         startup, single instance, the windows, errors
    ImportSummaryWindow.cs  what came across from the Electron app's library
    SingleInstance.cs     one process per library; hand-over by named pipe
    MainWindow.xaml(.cs)  one window: menus, shortcuts, saved layout
    Model/                AppModel (the change feed; .Boards.cs: board
                          actions; .Legacy.cs: the Electron app's library,
                          and the summary's words), Library, Navigation (AppLink,
                          NavigationPolicy), Transfer (which files a dialog
                          offers, what an exported note is called),
                          FieldText (what a field showed when the keyboard
                          came, so that it writes only what was typed)
    Workspaces/           PaneTree (immutable; what is dragged, PaneDrag, and
                          where it lands, PaneDropPlace, and what a drop
                          does to the tree), PaneDropZones (where a point in
                          a pane leads, and what is tinted: arithmetic),
                          Workspace (the drag in flight among the rest;
                          .Pdf.cs: PDFs brought in off the thread that
                          draws, and what is done with the open one;
                          .Whiteboard.cs: which pane shows which board,
                          and what the menus ask of the open one),
                          PaneNodeView (PaneHost, and the tint over it),
                          PaneLeafView (the row of tabs and its grip),
                          PaneDropViews (PaneDropView: what lies over a
                          note to take a drop; PaneDropTint; PaneGrip),
                          TabDrag
    Sidebar/              SidebarRows (logic), SidebarDrop (where a dragged
                          note lands: logic), SidebarView (and DropMark,
                          which draws where a drop will go), SwitcherView
                          (Quick Open), NoteIcon
    GitHub/               the GitHub board. No view in these: GitHubPolicy
                          (whether this run may connect, and GitHubApp:
                          the file beside the program), GitHubTransport
                          (the network, the faults, and the sign-in kept in
                          Windows' credentials), GitHubSignIn (a code typed
                          at github.com), GitHubClient (one request at a
                          time, renewing, waiting when told), GitHubModel
                          (connected or not, looking, what is waiting on
                          GitHub), GitHubBoardRules (what the board shows).
                          Its views: GitHubBoardView (the board, a column,
                          a card, the connecting panel, the duplicate
                          picker), GitHubCardViews (what is on GitHub about
                          a card, in the task window)
    Notes/                NoteDetailView (a note's title, its icon, and what
                          it shows: its editor, its board, its PDF or its
                          whiteboard), EditorCoordinator (the app's end of
                          an editor: loading, saving, pictures, links),
                          ReadOnlyDocument (a note's words, for tests)
    Pdf/                  a PDF. Pdfium (the calls into the library, all
                          made holding Pdfium.Gate), PdfFile (one PDF open:
                          its pages drawn, their text, where a letter is,
                          a word found, a link), PdfReading (a PDF's text
                          for the core, PdfPlace: where a reader was,
                          PdfSearch: the places a word is and which is
                          shown), PdfBuilder (a PDF made: pages, text,
                          glyphs of a font, shapes, pictures), PdfLayout
                          (where each page is: arithmetic), PdfPagesView
                          (the pages in a pane: PdfCanvas draws those in
                          sight and takes the mouse), PdfNoteView (the pane:
                          the bar, the thumbnails, the password asked for)
    Whiteboard/           a whiteboard. No view in these: BoardDocument (what
                          is on a board, read and written; .Editing.cs:
                          every change, each giving another board),
                          BoardGeometry (where things are, BoardSnap,
                          BoardHistory, BoardInk). Then
                          WhiteboardController (the board in a pane: the
                          document, the selection, the zoom and the place;
                          .Pointer.cs: the mouse; .Tools.cs: making things;
                          .Keys.cs: keys, commands, the clipboard;
                          .Cards.cs: typing in a card; .Outside.cs: drops
                          and pastes from elsewhere), BoardViews (a view
                          for each kind of thing, BoardOverlayView,
                          BoardCanvas, BoardPalette), BoardSurface (what a
                          pane shows: takes the mouse and the keys),
                          WhiteboardCardView (a card: a real editor's
                          page), WhiteboardCoordinator (the app's end:
                          loading, saving, one view handing over to
                          another), WhiteboardExport (a board as a PNG and
                          as a PDF, PdfDrawing), WhiteboardNoteView (the
                          pane, and WhiteboardBar)
    MindMap/              a mind map. No view in these: MindMapDocument (what
                          is stored, read and written back whole; .Tree,
                          .Editing, .Groups), MapLayout (.Stack, .Lines: where
                          everything is in every shape, and the outline),
                          MapGeometry (what is under a point, where a drop
                          lands, a relationship's curve), MapLook (the five
                          looks and the colours), TopicBox (a topic measured;
                          TopicTitle, which draws a title). The views:
                          MapSurface (the pane's canvas, and what UI
                          Automation is told), MapDrawing (what draws the map
                          and the marks over it), MindMapController (the map
                          in a pane; .Keys, .Typing, .Pointer, .Menu, .Panels,
                          .Note, .Views, .Outside), TopicNoteSheet (a topic's
                          note: a real editor), MindMapCoordinator (the app's
                          end), MindMapExport (a map as a PNG and as a PDF),
                          MindMapNoteView (the pane, and MindMapBar). Outside
                          the folder: MainWindow.MindMap.cs (the menus),
                          Workspaces/Workspace.MindMap.cs, and
                          Support/CanvasViewport.cs and History.cs, which a
                          whiteboard shares
    LibraryFolder/        the library kept in a folder. No view in these:
                          LibraryFolderPolicy (whether this run uses a
                          folder, and which), LibraryFolderSetting (the
                          choice, in a file beside the log), ThisPC (who
                          this PC is, as the core is told), FolderChoice
                          (the table for a folder that was chosen),
                          FolderOutside (the clock and the Recycle Bin;
                          FolderCore: the core's calls a round makes, so a
                          test can stand in for either; FolderFiles: a
                          file's number, the Recycle Bin, two spellings of
                          one folder), FolderWatcher (the folder watched,
                          and what else starts a round by itself;
                          FolderStanding: how the folder stood when a
                          round left it), LibraryFolderSync (the state and
                          the rounds, FolderQueue, FolderTurn,
                          RoundChanges; .Round.cs: look, take in, write,
                          carry; .Asking.cs: choosing, the question and
                          its answers, stopping), FolderCheck (one of two
                          copies taking turns, for check-folder.ps1). Its
                          view: LibraryLocationWindow (File > Library
                          Location)
    Licenses/             PDFium.txt: the notices of PDFium and of what it is
                          built from, copied beside the program
    Emoji/                every emoji. Its namespace is Heracles.Emojis:
                          "Emoji" alone is taken (see "Found on Windows").
                          EmojiCatalog (what this PC can offer of the
                          core's list: EmojiPurpose, EmojiTile,
                          EmojiSection, the search, the emoji in a line of
                          text; EmojiMemory: what was chosen lately and
                          the skin tone), EmojiGlyphs (whether this PC
                          draws an emoji, asked of the library that draws
                          them; the picture of one), EmojiPicker (the
                          panel; EmojiGridView: the pictures, of which only
                          those in sight are made; EmojiTileView;
                          PanelPopup: a panel beside a view, taken away at
                          a click anywhere else)
    Editor/               the editor. Its document model, no WPF in it:
                          JsonValue, RichText, EditorBlock (Block,
                          EditorDocument and its stored JSON, BlockIds),
                          EditorSelection, EditorDocument.Tree (finding
                          blocks, the order the caret meets them in),
                          EditorDocument.Editing (every edit that changes
                          a note's shape, BlockTarget, DropTarget, and
                          RichText's typing shortcuts),
                          EditorDocument.Tables (a table's rows and
                          columns: added, moved, removed, made text),
                          TableGeometry (how wide each column is:
                          arithmetic). Its views:
                          EditorTheme (fonts, sizes, a block's text
                          as inlines and read back), BlockTextBox (one
                          block's text while it is typed in), BlockViews
                          (a view for each kind of block), TableBlockView
                          (a table: TableGridView makes a view for each
                          cell in sight, TableCellView), BlockEditorView
                          (the page, for a pane or for a card on a
                          whiteboard: EditorSetting), BlockEditorController
                          (the document, the selection; .Typing.cs: editing
                          and keys; .Tables.cs: the table menu and what it
                          does; .Actions.cs: block actions, clipboard,
                          pictures;
                          BlockEditorView.Mouse.cs: the handle and drags),
                          EditorAutomation (what UI Automation sees of it)
    Boards/               a todo list. What is decided, with no view in it:
                          TaskSupport (TaskDates, ReminderPlan), Board
                          (columns, cards, what a card says, where a drop
                          lands), TaskDetail (the task window's task: the
                          way down into subtasks, every field edit, notes
                          saved once typing pauses), ReminderScheduler
                          (IReminderCenter, ReminderToast). Its views:
                          BoardView (columns and cards, kept by id from one
                          reload to the next), TaskDetailWindow (one window
                          per task), Fields (EntryBox, StoredBox),
                          ToastCenter (Windows' scheduled notifications)
    Updates/              updates over the air. What is decided, with no
                          view in it: UpdatePolicy (whether this run looks,
                          and UpdateSettings: the file beside the program),
                          UpdateFeed (the signed feed, UpdateSignature,
                          UpdateAddress), UpdatePreferences (the daily
                          look), Updater (looks and fetches: the part that
                          talks to the web), UpdateInstaller (the swap of
                          the app's folder, and the command line of the
                          copy that does it), UpdateNotes (release notes
                          read for showing). Then UpdateCenter (the app's
                          end: the timer, what the menu follows, the
                          hand-over on quit) and UpdateWindow (the offer;
                          InstallingWindow)
    Icon/                 the icon: the Mac's layers (*.svg, icon.json),
                          and Heracles.ico and Heracles.png drawn from them
    Support/              AppPaths, AppVersion (version and build number),
                          Log, WindowStates (SavedWindow), Ui (shared view
                          helpers, LandmarkPeer), Prompts, E2eSeed,
                          LinkRegistration (the link scheme, the app's
                          identity and its icon for reminders,
                          WindowsIntegration: what the app writes in the
                          registry for itself at start), InstalledCopy
                          (the version under "Installed apps", for a copy
                          the installer put there)
  Heracles.Tests/         xunit tests: the crossing into the core
                          (BindingTests) and every class with logic.
                          Fixtures/legacy.sqlite is a small library as the
                          Electron app kept it (its README says what is in
                          it and how it was made)
  Generated/, runtimes/   produced by the core build, not in git
  Directory.Build.props   version from VERSION, build number, PathMap
  nuget.config            pins nuget.org
tools/build.ps1           targets core, app, test, run, package, feed, clean
tools/disc-image.ps1      New-DiscImage, Compare-DiscImage, Remove-DiscImage:
                          the package's ISO made, and read back by mounting
                          it (dot-sourced by build.ps1)
tools/installer/Heracles.iss
                          the Inno Setup script "package" compiles into
                          Heracles-<version>-win-<arch>-setup.exe; its
                          header says what follows from the app replacing
                          its own folder
tools/update-signing.ps1  the update key and what is done with it: making
                          and checking signatures, writing and reading a
                          feed, the credential store, the update archive
                          made and read back, the published build number
                          (dot-sourced by build.ps1, publish.ps1,
                          update-key.ps1 and the rehearsal)
tools/update-key.ps1      the update key: -Create, -Export, -Import, and
                          with nothing, whether it is here and is the one
                          the packages carry. Never prints the private half
tools/update-config.json  the repository, the feed's address, the name the
                          key is kept under, and its public half
tools/github-config.json  the app Heracles is registered as on GitHub: its
                          Client ID and its name there, both public. The
                          package step writes them beside the program
tools/make-icon.ps1       draws Heracles.ico and Heracles.png from the
                          layers in app\Heracles\Icon (-Sheet: every size
                          in one picture, to look at)
tools/e2e/                make-fixture, launch, capture, ui (UI Automation
                          and synthetic input), adapted from Toolbox;
                          ui-check (helpers), check-shell, check-editor,
                          check-boards and check-transfer (the scripted
                          checks of the window, of writing in a note, of a
                          board and a task, and of files in and out),
                          check-legacy (the first start beside a library of
                          the original app), check-disc (a packaged disc
                          image opened as a drive, and the app started from
                          it), check-installer (a packaged installer run
                          for real: installed, started, its folder
                          replaced as an update replaces it, removed
                          again), check-update (a whole update rehearsed with
                          nothing real in it, and the updates that must be
                          refused; serve-folder is its web server),
                          check-published-update (after a release: an
                          old-looking copy takes the real update),
                          check-github (a packaged build's GitHub board as
                          far as it goes with nobody signing in: GitHub
                          itself is asked for a code),
                          check-input (a minute and a half of REAL mouse
                          and keyboard), look-editor and look-boards
                          (pictures, light and dark), look-panes (pictures
                          of panes being dragged, with the REAL mouse),
                          look-emoji (pictures of the panel emoji are
                          chosen from, and of an emoji typed in a note),
                          check-pdf and check-whiteboard (the scripted
                          checks of a PDF and of a whiteboard),
                          look-whiteboard (pictures of a whiteboard, a PDF
                          and a table), check-folder (two copies of the
                          app on one library folder, taking turns, and the
                          window of File > Library Location)
tools/publish.ps1         a GitHub release from the packages: checks, a
                          draft, the files and the feed, then published,
                          and the feed read back from where copies read
                          it. -DryRun sends nothing. Run when the owner
                          says
docs/                     the design, the plans, the Mac's rewrite notes,
                          release-notes/<version>.md ("In this version")
VERSION                   marketing version; build number = commit count
```

Swift tree to C# tree (`macos/Sources/HeraclesApp/` to `app/Heracles/`):

| Mac | Windows |
|---|---|
| `HeraclesApp.swift`, `main.swift` | `App.xaml(.cs)`, `SingleInstance.cs` |
| `AppModel*.swift`, `Library.swift`, `LegacyImport.swift` | `Model/` |
| `Workspace.swift`, `PaneTree.swift`, `PaneViews.swift`, `PaneDropZones.swift`, `PaneDropViews.swift` | `Workspaces/` (file for file; `PaneViews.swift` is `PaneNodeView.cs` and `PaneLeafView.cs`) |
| `RootView.swift`, `Commands.swift` | `MainWindow.xaml(.cs)` |
| `SidebarView.swift`, `SwitcherView.swift` | `Sidebar/` |
| `NoteDetailView.swift`, `EditorCoordinator.swift` | `Notes/` |
| `Editor/*` | `Editor/` (file for file) |
| `Emoji/*` | `Emoji/` (file for file; `EmojiPickerController.swift` is `EmojiPicker.cs`) |
| `Editor/*Table*`, `TableGeometry.swift` | `Editor/` (`TableBlockView.cs`, `EditorDocument.Tables.cs`, `BlockEditorController.Tables.cs`, `TableGeometry.cs`) |
| `PDF*.swift`, `Workspace+PDF.swift` | `Pdf/`, `Workspaces/Workspace.Pdf.cs` (PDFKit is PDFium here: see Decisions) |
| `Whiteboard/*`, `Workspace+Whiteboard.swift` | `Whiteboard/` (file for file, but `BoardHistory`, `BoardInk` and `BoardSnap` are in `BoardGeometry.cs`, and `WhiteboardCanvasView.swift` is `BoardViews.cs` and `BoardSurface.cs`), `Workspaces/Workspace.Whiteboard.cs` |
| `MindMap/*`, `Workspace+MindMap.swift`, `CanvasViewport.swift`, `History.swift` | `MindMap/` (file for file, but `MindMapCanvasView.swift` and its `+Drawing` are `MapSurface.cs` and `MapDrawing.cs`, `TopicTextView.swift` is the editor's `BlockTextBox`, and what `Commands.swift` has of a map is `MainWindow.MindMap.cs`), `Workspaces/Workspace.MindMap.cs`, `Support/CanvasViewport.cs`, `Support/History.cs` |
| `LibraryFolder/*`, `FieldText.swift`, `FolderCheck.swift`, `folder-check.sh` | `LibraryFolder/` (file for file, but `ThisMac.swift` is `ThisPC.cs`, `LibraryLocationView.swift` is `LibraryLocationWindow.cs`, and `FolderFiles` in `FolderOutside.cs` is only here), `Model/FieldText.cs`, `tools/e2e/check-folder.ps1` |
| `BoardView.swift`, `TaskDetailView.swift`, `TaskSupport.swift` | `Boards/` |
| `Navigation.swift` | `Model/Navigation.cs` |
| `Updates.swift` (over Sparkle) | `Updates/` (the app's own: see Decisions) |
| `macos/Icon/` | `Icon/`, drawn by `tools/make-icon.ps1` |
| `update-config.sh`, `release.sh`, `publish.sh`, `update-rehearsal.sh` | `tools/update-config.json`, `tools/build.ps1` (`package`, `feed`), `tools/publish.ps1`, `tools/e2e/check-update.ps1` |
| `SelfTest.swift`, `Snapshot.swift` | not ported; `tools/e2e` instead |

Types and methods keep the Mac's names where C# allows.

## Dev machine and toolchain

Windows 11 on **ARM64** (Rust host `aarch64-pc-windows-msvc`), 200 % display
scaling, the account is not an administrator. Installed: Git, rustup with
stable 1.100 (ARM64 and x64 targets), Visual Studio 2022 with the C++
tools, .NET SDK 10 and 11 (`dotnet` picks 11; the app targets .NET 10),
`uniffi-bindgen-cs` v0.12.0+v0.32.0, and since 2026-11-25 Inno Setup
7.1.1 for the package step (for this account only: `winget install --id
JRSoftware.InnoSetup.7 -e --custom /CURRENTUSER`, which lands in
`%LOCALAPPDATA%\Programs\Inno Setup 7`, where `build.ps1` finds
`ISCC.exe`; its help is `ISetup.chm` there, which `hh.exe -decompile
<folder> ISetup.chm` turns into pages that can be searched). Not installed
and not needed: Node, `gh`, PowerShell 7. This core needs neither clang
nor CMake (Toolbox's does).

Things that bite on this machine:

- The harness runs Windows PowerShell 5.1 (`&&` is a parse error) and Git
  Bash. Keep scripts ASCII: 5.1 reads BOM-less files as ANSI. `2>&1` on a
  native command turns stderr lines into error records.
- Git Bash here is an x64 program running under emulation, and so is a
  `powershell.exe` started from it: `$env:PROCESSOR_ARCHITECTURE` says
  AMD64 there while cargo still builds for ARM64. Start the build scripts
  from PowerShell.
- The user's NuGet config has no package sources; a `nuget.config` in the
  repository must supply nuget.org.
- **The standard library's sources are installed** (rustup's `rust-src`
  component, since 2026-12-11: an editor's Rust extension adds it by
  itself). With them there, the compiler names those files where they
  are on this machine, under the profile folder, in the panic messages of
  library code built into the DLL, and the first core build of that day
  warned that the DLL "still names this machine's profile folder".
  `Get-PathScrubEnvironment` in `tools\build.ps1` now rewrites rustup's
  folder as it does cargo's. If that warning ever comes back, find what
  is named before anything else: `tools\build.ps1 core`, then look in
  `target\release\heracles_core.dll` for `Users\`. The package step
  would have refused the build; nothing went out with a path in it.
- Python is not installed (the name opens the Store). Shell one-liners
  that want it use `sed`, or PowerShell. **`perl` is Git Bash's**: it is
  there in the Bash tool and is not on PowerShell's path.
- **Never pipe the output of something that leaves a process running**
  unless that process was started through the shell: a child started with
  inherited handles keeps the pipe open and the caller hangs until it exits.
- Bash `cd` and PowerShell `Set-Location` persist in the harness; use
  absolute paths.
- **The owner may be at this PC while a session works.** Test windows come
  to the front. Prefer UI Automation patterns to real keys and clicks, and
  do not write to the clipboard. One script uses real input,
  `tools\e2e\check-input.ps1`, for what nothing else can reach: run it when
  the handling of keys or the mouse has changed and before a release, not
  as a matter of course, and say so when it was run.
- With `core.autocrlf` on (this machine's setting), git warns that LF will
  become CRLF. `.gitattributes` decides: LF everywhere, CRLF for `.ps1`.
- **The clock steps backwards now and then** (two minutes, seen
  2026-11-22; seven, in the Toolbox notes). A file edited just after such a
  step is older than the output built just before it, so `dotnet build`
  decides nothing changed and **runs the old program** with no warning. If
  a change seems to have had no effect, compare the times of the source and
  the output, and rebuild with `--no-incremental` (or `tools\build.ps1
  clean`). Do not read much into gaps between log timestamps either.
  **And it steps forwards when it is put right** (seven minutes, seen
  2026-11-23, twice in one day counting the step back). A wait that reads
  the clock is over the instant that happens: a check said "the window did
  not appear" one second before it did. The harness's waits are timed by a
  stopwatch now (`Wait-Ui`); anything new that waits should be too.
  **What it is, measured 2026-12-02**: the clock is set forward by exactly
  438.7 s and, eight or nine minutes later, back by the same, again and
  again all afternoon: two sources of the time that disagree by 7 min
  19 s, each putting it right in turn. Windows records every step:
  `Get-WinEvent -FilterHashtable @{LogName='System';
  ProviderName='Microsoft-Windows-Kernel-General'; Id=1} -MaxEvents 12`
  (old and new time are in each event). Nothing a session can mend: it is
  the owner's, or his administrator's, to look at. Until then: time
  things with a stopwatch, never by subtracting two readings of the
  clock, and see "Found on Windows" for what it does to a test run.

## Everyday commands

```powershell
tools\build.ps1                 # core (release DLL + C# bindings), then the app
tools\build.ps1 app -Restart    # rebuild the app, close the running build, start the new one
tools\build.ps1 test            # cargo test --locked, then dotnet test on app\Heracles.Tests
tools\build.ps1 run             # starts it on the real library, not a fixture
tools\build.ps1 core package    # for this machine -> build\release: an installer (-setup.exe), a disc image (.iso) holding it and the app's folder, and the same folder as an archive (.zip) for copies that update themselves
tools\build.ps1 core package -Arch x64   # and for the other processor (then "core" again, for this one's bindings)
tools\build.ps1 feed            # update-feed.json for both packages, signed with the update key (needs both, and the key)
tools\update-key.ps1            # is the update key here, and is it the one the packages carry? (-Create, -Export <file>, -Import <file>)
tools\make-icon.ps1             # draw the icon again after a change to app\Heracles\Icon (-Sheet <png> to look at every size)
tools\publish.ps1 -DryRun       # what a release would send, and what would stop it; sends nothing
tools\build.ps1 clean
cargo test --locked             # the core alone: every test binary must say ok
```

Run `core` after ANY Rust API change (bindings and DLL are generated).

To keep a build's output in a file, start the script in a child shell and
let `cmd` redirect:
`cmd /c "powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1 test > out.log 2>&1"`.
Redirecting inside PowerShell 5.1 (`*>` or `2>&1`) turns cargo's progress
lines, which go to stderr, into errors, and the script stops on the first.

## End-to-end checks

```powershell
tools\e2e\make-fixture.ps1            # an empty library folder and no log -> build\e2e
tools\e2e\launch.ps1                  # (re)start the built app on the fixture
tools\e2e\launch.ps1 -Exe build\release\Heracles-0.2.1-win-x64\Heracles.exe   # a packaged build instead
tools\e2e\launch.ps1 -DataDir <path>  # another library folder (to see what the app does with a bad one)
tools\e2e\launch.ps1 --e2e-seed       # ...with a few notes of every kind in it
tools\e2e\launch.ps1 -Again --new-window   # a second copy while one runs: it hands over
tools\e2e\capture.ps1                 # PNG of every Heracles window -> build\e2e\shots
tools\e2e\ui.ps1 tree                 # also: find, invoke, expand, select, setvalue, focus, scroll, click, clickat, drag, keys, text
tools\e2e\check-shell.ps1             # the scripted check of the window: 35 checks, exit code = failures
tools\e2e\check-editor.ps1            # the scripted check of writing in a note, a table's cells among it: 27 checks
tools\e2e\check-boards.ps1            # the scripted check of a board and a task: 39 checks
tools\e2e\check-transfer.ps1          # the scripted check of File > Import and Export, through the system's dialogs, a CSV file and three kinds of mind map among them: 19 checks
tools\e2e\check-pdf.ps1               # the scripted check of a PDF: its pages, the bar, Find, a page of its text, written out and brought back in: 32 checks
tools\e2e\check-whiteboard.ps1        # the scripted check of a whiteboard: its things, the bar, a card made and typed in, the menus, two panes, written out, kept: 41 checks
tools\e2e\check-mindmap.ps1           # the scripted check of a mind map: its topics and what each carries, the bar, titles set, a note, the menus, the outline, Find, two panes, written out four ways, a page of it and a map of a page, kept, the trash, a new one: 63 checks
tools\e2e\look-mindmap.ps1            # pictures of a mind map as it opens, typed in, its note, every shape each in another look, a branch, the outline and Find, dark and light -> build\e2e\shots\mindmap-*.png, and two sheets of six for each
tools\e2e\check-folder.ps1            # TWO real copies of the app on one throwaway library folder, taking turns through seven steps, a third start on what one of them left, and a fourth copy whose window is driven (File > Library Location, the folder taken away and put back): 37 checks, about five minutes, in build\folder-check (-Keep keeps it, with two pictures; -Theme light)
tools\e2e\make-fixture.ps1 -Legacy    # a library folder holding only the Electron app's library, to be imported
tools\e2e\check-legacy.ps1            # the scripted check of the first start on an Electron library: 20 checks
tools\e2e\check-disc.ps1              # a packaged disc image, opened as a drive, and the app started from it, a PDF, a whiteboard and a mind map shown: 27 checks (-Arch x64 for the other one)
tools\e2e\check-installer.ps1         # a packaged installer run for real: installed, started, its folder replaced as an update does, removed again (-Arch x64; -Keep keeps its logs). REFUSES when Heracles is installed for this account
tools\e2e\check-update.ps1            # a whole update rehearsed from a package, with nothing real in it, and the two that must be refused: 31 checks, about a minute on this PC now, six when it was first written (-Arch x64; -Look for pictures; -Theme light)
tools\e2e\check-published-update.ps1  # AFTER a release: an old-looking copy with the real key takes the published update from GitHub: 11 checks (-Arch x64)
tools\e2e\check-input.ps1             # REAL mouse and keyboard, for four minutes: typing, keys, clicks, right-clicks (the menu on text, an emoji from the panel), drags (cards, tabs, panes, the sidebar's rows), a whiteboard (select, move, type in a card, draw, the wheel, a note dragged onto it), a table's cells, a mind map (a click, Tab and Enter, Delete and undo, a title typed in, the menu by a slash, a topic dragged onto another, a note dragged from the sidebar, the wheel). 79 checks. Hands off while it runs
tools\e2e\check-github.ps1            # a packaged build's GitHub board, with nobody signing in: a test run says why it does not connect, a trial run is given a code by GitHub itself. 17 checks, needs the network (-Arch x64)
tools\e2e\look-editor.ps1             # pictures of a note of every kind of block, dark and light -> build\e2e\shots\editor-*.png
tools\e2e\look-boards.ps1             # pictures of a board and of a task, dark and light -> build\e2e\shots\board-*.png, task-*.png
tools\e2e\look-panes.ps1              # pictures of panes in a row, of one HELD over where it would land (the tint), and let go, dark and light -> build\e2e\shots\panes-*.png. REAL mouse, a minute: hands off
tools\e2e\look-emoji.ps1              # pictures of the panel emoji are chosen from (for an icon, a word typed and a skin tone, one picture's tones, the flags) and of an emoji typed in a note, dark and light -> build\e2e\shots\emoji-*.png. No mouse, no keys
tools\e2e\look-whiteboard.ps1         # pictures of a whiteboard, of a PDF and of a table, dark and light -> build\e2e\shots\whiteboard-*.png, pdf-*.png, table-*.png. No mouse, no keys
tools\e2e\launch.ps1 --e2e-seed --theme-light   # the app in light (or --theme-dark) whatever Windows is set to
```

**Run `tools\e2e\check-shell.ps1` after any change to the window,
`tools\e2e\check-editor.ps1` after any change to the editor or to how a
note is shown or saved, `tools\e2e\check-boards.ps1` after any change
to a board, a task or reminders, `tools\e2e\check-pdf.ps1` after any
change to PDFs, and `tools\e2e\check-whiteboard.ps1` after any change to
whiteboards (and `check-editor.ps1` too: a card's text is the editor).** The second opens a note, writes in a
block by automation ("set value"), uses the Format and Edit menus, ticks a
task, watches a second pane follow, restarts the app to see the words kept,
and tries to change a note in the trash. The third adds, renames, moves and
deletes a column, adds and ticks cards, opens a card as a task and gives it
a title, a priority, a deadline, a label, a place, a reminder, a subtask
and a comment, goes down into the subtask and back, makes it a card,
watches a second pane follow, deletes a task from its window, restarts, and
tries to change a list in the trash.

**`tools\e2e\check-input.ps1` is the one check that uses the real mouse
and keyboard**, because nothing else reaches the last inch between Windows'
input and the app: no automation pattern presses a key or drags. It moves
the pointer, clicks, drags and types, in the app's own window on the
fixture, for about a minute and a half. Run it after any change to how
keys or the mouse are handled (the editor's typing, drags of blocks,
cards, tabs, panes and dividers, right-clicks), and before a release; not
as a matter of course, since the owner may be at the PC. (`look-panes.ps1` is the
other script that moves the real mouse: it holds a drag still so that
the tint can be photographed. The same care.) From 0.5.4 it right-clicks
too, on a note's text, and uses the panel of emoji with the keyboard and
the mouse: the first real right-click any check made found that the menu
did not come up (see "Found on Windows"). It never copies or pastes. Its guards, all in
`ui.ps1`: nothing is typed or clicked unless the app is the foreground
program; a click or a drag must begin and end over one of the app's own
windows; and an element scrolled out of view is refused (scroll to it
first: its rectangle still says where it would be, which can be past the
edge of its window).

**`tools\e2e\check-folder.ps1` is the check of the library folder, after
any change to `app\Heracles\LibraryFolder`, to `core\src\store\folder`, to
how an editor saves, or to quitting.** It is the Mac's
`macos/folder-check.sh`. Nothing real is in it: every folder it uses is
in `build\folder-check`, which it empties first. Copy A ("Study PC")
starts with `--folder-check a <that folder>` and writes its library to
`build\folder-check\library`; copy B ("Kitchen PC"), never used, starts
once the file is there and takes it. Each then works the app's own model
(`LibraryFolder\FolderCheck.cs`) and waits for what the other did to
arrive by the app's own rounds, a minute at most for each step: a page
made on one and read on the other; edited on one; edited on both at once,
which must leave two notes, one "(from …)"; a list whose two tasks are
ticked one on each; a section deleted for good on one while a page in it
is edited on the other, which must bring the section back; a picture; and
B quitting by the app's own way out with a page made in the same turn,
which A must receive. Each copy says what it does in `a.log` and `b.log`
there (a program with windows has nowhere else to say it), ends with 0 or
1, and checks its database with the core's own two checks. A third
start, on B's library with no folder, finds the page B made as it quit.
Then a fourth copy ("Loft PC"), never used, is started on the folder as
an ordinary trial run and driven by automation: it has taken the
library, File ▸ Library Location… says where it is kept and when it was
last saved, the folder renamed away is said at the foot of the sidebar
and in the window within a minute and a half, and renamed back it is
caught up with by itself. **The two copies of the folder check open
behind whatever is in front and take no keyboard; the fourth comes to
the front.** No mouse, no keys, no clipboard. It refuses to start while
any copy from `build\` is running: `ui.ps1` drives every one of them.

**`tools\e2e\check-update.ps1` rehearses an update from start to finish,
after any change to updates, to quitting, or to the package, and before a
release.** It needs the package for the processor (`tools\build.ps1 core
package`). From it the rehearsal makes copies that say they are versions
9.9.1 and 9.9.2 (the app's own assembly compiled again under those
numbers, in the packaged folder), with a key made for the run where the
real one's public half was, a feed and an archive served from this machine
by `serve-folder.ps1`, and a library in its work folder
(`build\update-rehearsal`). Nothing real is in it: no release, no GitHub,
not the update key, not the real library, not what the real app remembers
about updates. It checks that a trial copy does not look at all; that the
old copy is offered the new one, fetches and checks it, quits through its
own Exit and comes back as the new version, file for file; that the new
one is offered nothing; and that an archive and a feed altered after
signing are each refused, for that reason, with nothing installed and (for
the feed) nothing downloaded. All by automation: no mouse, no keys.

**`tools\e2e\check-published-update.ps1` is its other half, for after a
release**: everything real but the old copy's version. The package that
was just published, with the app's own assembly compiled again as 0.0.9
(build 1) and nothing else changed, so it carries the real feed address
and the real update key. Told to read the published feed (a copy on a test
library reads none unless one is named), it has to believe that feed
because the key signed it, fetch the archive from GitHub, quit, and come
back as the published version, file for file what was packaged. It talks
to GitHub and downloads some 60 MB.

**Then look.** `tools\e2e\look-editor.ps1` takes six pictures, and
`look-boards.ps1` ten (the board, a task, and the foot of the task). Twice in one
day a picture showed what 436 passing tests could not: emoji drawn as white
blobs, and the block being typed in black on a dark page. Colour is in no
automation tree.

About `check-shell.ps1`: it
resets the fixture, seeds it, and drives the sidebar, tabs and panes,
search, Quick Open, the icon picker, renaming, the trash, a second window,
the hand-over from a second copy, and the layout coming back after a
restart, all through UI Automation patterns (no mouse, no keys, no
clipboard). It found a crash on Split Right that 139 unit tests did not.
New checks use the helpers in `tools\e2e\ui-check.ps1` (`Test-Ui`,
`Find-Ui`, `Find-UiShown`, `Get-UiId`, `Invoke-UiMenu`, `Set-UiFocus`).

App arguments: a `heracles://` link, `--new-window`, `--e2e-seed` (a
testing aid that does nothing unless `HERACLES_DATA_DIR` is set and the
library is empty; among its notes are "Every kind of block", which has a
table in it, the todo list "Packing", a board with cards of every sort,
the PDF "Ferry timetable", three pages drawn for the purpose, and the
whiteboard "Harbour board", with one of each kind of thing on it, each
under an id of its own: `seed-shape`, `seed-card`, `seed-sticky`,
`seed-link`, `seed-arrow`, `seed-ink`),
`--theme-light` or `--theme-dark` (a testing aid: the theme, whatever
Windows is set to), `--folder-check a|b|check <folder>` (one of the
copies `check-folder.ps1` starts: refused, with exit code 2 and a line
in the log, unless `HERACLES_DATA_DIR` names a folder inside `<folder>`,
and for `a` and `b` `HERACLES_LIBRARY_FOLDER` does too, with every link
on the way followed), `--updater-feed <address>` (the feed to read, taken
only in a run on a test library: the everyday app takes no feed from the
command line), and `--install-update --pid <n> --target <folder> --version
<v> [--restart]` (what the app starts the new version with when it quits:
that run installs the update and does nothing else).

A build cannot replace a program that is running: `tools\build.ps1 app`
refuses while an instance started from `build\` is up. A test instance
left open after a look at the screen is the usual cause. Stop it by path
(the check scripts do, at their end).

**Two more variables, read only in a run with `HERACLES_DATA_DIR` set**
(`LibraryFolderPolicy`): `HERACLES_LIBRARY_FOLDER` names the one library
folder such a run uses (with none named it uses none, whatever the
person chose for the real app), and `HERACLES_DEVICE`, as
`hardware|name`, says which PC it is, so that two runs on one PC are two
PCs. `launch.ps1` sets neither, so no other check has a folder.

`launch.ps1` sets `HERACLES_DATA_DIR` (`build\e2e\data`) and
`HERACLES_LOG_PATH` (`build\e2e\heracles.log`) for the run; the real library
is never touched. It closes a previous instance of the same build first.
`make-fixture.ps1` refuses while a build started from `build\` is running.
Two different builds must not run on the fixture at once: stop the first by
path before launching the second.

How things are checked: assertions go through the log and the automation
tree (`ui.ps1 find -Id Sidebar`); screenshots are for looks, and are worth
looking at (one showed Quick Open white on white in dark mode).

- Log lines: `Heracles <version> (build <n>)` first; `instance: first` or
  `instance: handed over to the running app`; `seed: created <n> notes`;
  `library: opened, <n> notes` or `library: could not be opened: <reason>`;
  `window: opened (<n> open)`, `window: closed (<n> open)`;
  `instance: second launch: <args>`; `error shown: <text>`; `exit`. On the
  real library only (never on a fixture): `windows: links and reminders
  registered`, and `reminders: <n> scheduled, <m> taken back` when a sync
  changed anything. At a first start beside an Electron library: `legacy:
  imported <n> notes, <n> tasks, <n> images`, or `legacy: could not be
  imported: <reason>`.
- Log lines of the library folder, each beginning `folder: `: once at
  start `none`, `in use` or `a trial's own`; `a round failed while
  <step>: <kind>: <what the system said>` (the steps are `looking at the
  folder`, `taking in`, `writing`, `carrying pictures and PDFs`, `letting
  go of the service's copies`), which the window says as "can't be
  reached"; `a round could not take in the folder's library: <why>`; `it
  holds another library: its question waits for an answer`; `its library
  file could not be read and was set aside as <name>`; `choosing a
  folder (<its name>) came to nothing: <why>`; `an answer (<which>) came
  to nothing: <why>`; `a service's copy could not be moved to the
  Recycle Bin: <why>`; `quit before the last round was over`. A round
  that fails the same way as the one before it says nothing. A folder is
  named by its last part only, and a note's title or text never. A copy
  of the folder check adds `folder-check: <what it said>`.
- Log lines of updates, each beginning `updates: `, in the Mac's words where
  it says the same: `off: <why>` or `on, reading <feed>` once at start;
  `found <version> (<build>)`, `nothing newer in the feed` or `stopped:
  <reason>` for a look (`stopped: The update feed is improperly signed`);
  `downloaded <version>`, then `<version> is verified and will be installed
  when the app quits` or `stopped: The update is improperly signed`;
  `<version> was handed to its installer` as the app quits; and from the
  copy that installs, `installing <version>` and `installed <version>` or
  `stopped: <reason>`. **A run that only installs writes no `Heracles
  <version>` line and no `exit`.**
- Automation ids. Sidebar: `Sidebar` (the list), rows `note:<id>` (in the
  tree), `favorite:<id>`, `archived:<id>`, `trashed:<id>`, headers
  `notebook:<id>`, `section:favorites|archive|trash`, `toggle:<id>`,
  `SidebarSearch`, results `hit:<id>`, `NewMenu`. Panes: `Pane:<leafId>`,
  `Tab:<leafId>:<noteId>`, `TabClose:<leafId>:<noteId>`,
  `EmptyPane:<leafId>`, `Divider:<splitId>:<n>`, `PaneGrip:<leafId>` (what
  a pane is dragged by, named "Move Pane"; in the tree only while the
  window has more than one pane. A pane keeps its id when it is dragged
  somewhere else, so where it went is read from the rectangle of
  `Pane:<leafId>`). A note: `NoteTitle:<leafId>`,
  `NoteIcon:<leafId>`, `NoteText:<leafId>` (the editor's page, a Document
  whose name is the note's words; a todo list has a board in its place).
  In a note: `Block:<blockId>` for each block with text
  (an Edit: its name and value are its words, **its value can be set**, its
  item status is its kind: `paragraph`, `heading 2`, `bullet`, `todo`,
  `todo done`, `code rust`; `focus` puts the caret at its end),
  `Check:<blockId>` (a task's box; `invoke` ticks it), `Fold:<blockId>` (a
  toggle's arrow), `Language:<blockId>` (a code block's language),
  `HandleAdd`, `LinkAddress`, `LinkRemove`. A block's id is the same in
  every pane that shows the note, so `find -Id Block:…` gives the first.
  Quick Open: `Switcher`, `SwitcherQuery`, `SwitcherResult:<noteId>`. The
  panel of emoji (for a note's icon by `NoteIcon:<leafId>`, a callout's by
  its button "Change the icon", the text by Format ▸ Emoji… or Insert
  Emoji… on a right-click): `EmojiPanel` (look `-Within` it),
  `EmojiSearch` (a text box: set its value to look for a word),
  `EmojiTone` (the menu of skin tones: `expand` it, then `select -Id
  EmojiTone:<0 to 5> -Within EmojiTone`), `EmojiJump:<section's title>`
  (`EmojiJump:Flags`; `DISABLED` while a word is looked for),
  `EmojiPictures` (what the pictures are in), `Emoji:<the emoji itself>`
  for each picture **in sight** (a button named by the emoji's name:
  `invoke` chooses it, and `expand` shows its skin tones when it has
  any; the rest are not made, so look for a word first), `EmojiName`
  (the foot: the name of the one pointed at, or "Choose an icon"),
  `EmojiRemove` (there only for a note that has an icon), `EmojiBack`
  (there only while one picture's skin tones are shown). A script is
  ASCII: spell an emoji `[char]::ConvertFromUtf32(0x1F680)` and the menu
  items' ellipsis `[char]0x2026`. Dialogs:
  `PromptTitle`, `PromptInput`, `PromptOk`, `PromptCancel`, `ErrorText`,
  `ErrorOk`. `StartupError` shows only when the library did not open. The
  summary of an import: `ImportSummary`, `ImportSummaryCounts`,
  `ImportSummaryBackup` (a text box: its value is the path),
  `ImportSummaryRepair:<n>`, `ImportSummaryOk`. Menu
  items go by name (`ui.ps1 expand -Name View`, then `invoke -Name 'Split
  Right'`).
- Automation ids of a table, in a note: `Table:<blockId>` (what its cells
  are in), each cell a `Block:<blockId>` like any block with text (item
  status `cell` or `header cell`; **every cell is in the tree, though
  only those in sight have views**), `TableAddRow:<blockId>` and
  `TableAddColumn:<blockId>` (there only while the pointer is over the
  table or the caret is in it: `focus` a cell first). The table menu is
  three deep: `expand -Name Format`, `expand -Name Table`, then `invoke
  -Name 'Delete Row'`.
- Of a PDF: `PdfPages:<leafId>` (a Document named "PDF, 3 pages"; its
  item status is where the reader is, `page 2 of 3, 124%`, with `,
  fitted to the width` and `, found on page 2` when they hold),
  `PdfBar`, `PdfThumbnailsToggle`, `PdfPage` (a text box: set its value
  **and then focus something else**, which is when a number is gone to),
  `PdfPageCount`, `PdfZoomOut`, `PdfZoomIn`, `PdfFitWidth`, `PdfMakePage`
  (the page it makes is named for the PDF with " (text)" after: the
  core's words), `PdfFind` (a text box; its item status is `2 of 3`,
  `finding` or `not found`), `PdfFindNext`, `PdfFindPrevious`,
  `PdfThumbnails` and `PdfThumbnail:<n>` (`select` one), and for a PDF
  that cannot be shown `PdfMissing`, or `PdfLocked` with `PdfPassword`,
  `PdfUnlock` and `PdfWrongPassword`. The foot of the sidebar while PDFs
  come in: `SidebarImporting`. Menu items: `ExportPdf`, `MakePageOfPdf`,
  `FindInPdf`.
- Of the library folder: the menu item `LibraryLocationItem` (File ▸
  Library Location…); its window `LibraryLocation` (look `-Within` it),
  with `LibraryLocationPath` (a text box: its value is the folder, or "On
  this PC only"), `LibraryLocationState` (named by its line: "Up to
  date. Last saved to the folder at 3:35 PM."), `LibraryLocationTrial`,
  `LibraryLocationMadeInside`, `LibraryLocationSetAsideSays` and
  `LibraryLocationSetAside` (a text box: where this PC's notes were set
  aside), `LibraryLocationNotice` (what came of a choice or an answer
  that was not carried out), and the buttons `LibraryLocationChoose`
  (which brings up the system's folder dialog: **a check must not press
  it**, and in a trial run it is `DISABLED`), `LibraryLocationShow`
  (opens File Explorer: not for a check either), `LibraryLocationStop`
  and `LibraryLocationDone`; while it asks its question,
  `LibraryLocationQuestion`, `LibraryLocationAddMineSays`,
  `LibraryLocationUseThatSays`, and the buttons `LibraryLocationAddMine`,
  `LibraryLocationUseThat`, `LibraryLocationCancel` and
  `LibraryLocationDone`. The foot of the sidebar when something is wrong
  with the folder: `SidebarFolder` (a button named by its line; `invoke`
  opens the window; not showing when all is well: ask with
  `Find-UiShown`). A PDF whose file
  has not come from the folder yet is `PdfMissing` as before, and
  `PdfMissingText` is named by what it says.
- Of a whiteboard: `Whiteboard:<leafId>` (a Pane named "Whiteboard"; its
  item status is `6 things, 1 selected, typing in a card, select, 100%`,
  with only the parts that hold; **`invoke` is a click in the middle of
  what is in view**, which with a tool in hand makes its thing there),
  `BoardThing:<thingId>` for each thing (named `Card`, `Sticky note`,
  `Rectangle`, `Ellipse`, `Diamond`, `Arrow`, `Drawing`, or for a link
  the name of its note; item status `selected` or `typing`; **`invoke`
  is a double-click on it**: a card is typed in, a link's note opens,
  anything else is selected). A card's text is `Block:<blockId>` within
  its `BoardThing:`, as in a note. The bar: `BoardTool:<name>` (`select`,
  `card`, `sticky`, `shape.rectangle`, `shape.ellipse`, `shape.diamond`,
  `arrow`, `pen`; item status `chosen`), `BoardColour` (item status the
  colour that is made next, `yellow`; `invoke` brings up its menu, whose
  items are `BoardColour:<name>` and `BoardColour:none`), `BoardZoomOut`,
  `BoardZoom` (named "Zoom"; its item status is `100%`), `BoardZoomIn`,
  `BoardZoomFit`. Menus: `Whiteboard` (its tools are `BoardMenuTool:<name>`,
  the rest go by name), `NewWhiteboard`, `ExportWhiteboardPdf`,
  `ExportWhiteboardPng`. **Nothing here moves, sizes or draws**: those
  are the mouse's, and `check-input.ps1` does them.
- Of a mind map: `MindMap:<leafId>` (a Pane named "Mind map"; its item
  status is `10 topics, 1 boundary, 1 relationship, 0 selected, map,
  classic, 84%`, and then whatever is open on it: `typing`, `branch`,
  `note`, `menu`, `found 1 of 2`, `read only`; as an outline the shape's
  word is `outline`). Each topic is `MapTopic:<id>`, named by its title
  (one that stands for a note, by the note's icon and name), with an
  item status such as `level 2, selected, typing, folded, to do, colour
  red, markers ..., labels a|b, note, link, picture` (`centre`,
  `floating` or `summary` in place of the level). Invoke or select one
  to select it as a click would; set its value to give it a title. The
  title being typed is `MapTitle`, the menu opened with a slash
  `MapMenu`, the button over a branch shown alone `MapWholeMap`. The
  bar: `MapDo:<command>` (`AddChild`, `AddSibling`, `Relationship`,
  `Boundary`, `Summary`, `Checkbox`, `Marker`, `Note`), `MapColour` (its
  item status the colour; its menu's items are `MapColour:<name>` and
  `MapColour:none`), `MapShape` and
  `MapShape:<map|right|left|org|tree|timeline|fishbone|same>`, `MapLook`
  and `MapLook:<name>`, `MapViewMap` and `MapViewOutline` (`chosen`),
  `MapZoomOut`, `MapZoom`, `MapZoomIn`, `MapZoomFit`, and while finding
  `MapFind`, `MapFound` (`1 of 2`), `MapFindPrevious`, `MapFindNext`,
  `MapFindDone`. Menus: `MindMapMenu` (its items are
  `MapMenu:<command>`, `MapMenuColour`, `MapMenuShape`, `MapMenuLook`),
  `NewMindMap`, `ExportMindMapPdf`, `ExportMindMapPng`,
  `ExportMindMapOpml`, `FindInMindMap`, `MakeMindMapOfPage`,
  `MakePageOfMindMap`, `MindMapAsOutline`. The seed's map is "Harbour
  map": `seed-centre`, `seed-there`, `seed-ferry`, `seed-car`,
  `seed-sum`, `seed-stay`, `seed-hotel`, `seed-walk` (which stands for
  the note "Trip"), `seed-picture`, `seed-ideas`, the boundary
  `seed-frame` and the relationship `seed-line`. **A topic just made and
  given no title goes when the caret leaves it**: a check names it
  before it does anything else. Nothing here drags, types a key or
  right-clicks: `check-input.ps1` does.
- Automation ids of a board: `Board:<leafId>`, `Column:<columnId>` (named
  by the column; its item status is `2 cards`), `ColumnName:<columnId>`
  (a text box: the name is changed where it is), `ColumnMenu:<columnId>`
  and, once that is invoked, `ColumnLeft:`, `ColumnRight:` and
  `ColumnDelete:<columnId>`; `NewColumn:<leafId>`, `NewCard:<columnId>`;
  `Card:<taskId>` (a button named by the card: `invoke` opens the task; its
  item status is the card in words, `done, P1, due Nov 26, 1/2 subtasks,
  camping`), `CardDone:<taskId>`. A card's id is the same in every pane.
- Of the task window: `TaskDetail` (its content; look `-Within` it),
  `TaskFields` (the part that scrolls), `TaskTitle`, `TaskDone`,
  `TaskNotes`, `TaskPriority:<1 to 4>` (item status `chosen`),
  `TaskDueSet`, `TaskDue`, `TaskDueClear` and the same three for
  `Deadline`, `TaskLocation`, `TaskMakeCard` and then `MakeCard:<columnId>`,
  `TaskNewLabel`, `Label:<text>`, `LabelRemove:<text>`, `TaskReminderDay`,
  `TaskReminderTime`, `TaskAddReminder`, `TaskReminderProblem`,
  `Reminder:<stored>`, `ReminderRemove:<stored>`, `TaskNewSubtask`,
  `Subtask:<taskId>` (`invoke` opens it), `SubtaskDone:`, `SubtaskRemove:`,
  `TaskNewComment`, `Comment:<commentId>`, `CommentEdit:`, `CommentDelete:`,
  `TaskPath` (the tasks above this one), `TaskBack`, `TaskDelete`,
  `TaskClose`.
- Of the GitHub board (ids come from the code: `Grep` for
  `AutomationProperties.SetAutomationId` or `.Id(` under
  `app\Heracles\GitHub` before relying on one not named here). Before it
  is connected: `GitHubConnectPanel`, with `GitHubWhyNot` (why this run
  cannot connect; then there is no button) or `GitHubConnect`; while a
  code waits to be typed at github.com, `GitHubCode` (a text box: its
  value is the code), `GitHubCopyCode` (copies it and opens GitHub: a
  check must not press it) and `GitHubCancel`. The menu item is `File`,
  `GitHub Issues`; the board's row in the sidebar is a `note:<id>` named
  "GitHub Issues". Connected (**none of these has been used by a check:
  no check signs in**): `GitHubBoard:<leafId>`, `GitHubRepository` (all
  repositories or one), `GitHubLook`, `GitHubAccount` (its menu:
  `GitHubChooseRepositories`, `GitHubSignOut`), `GitHubStatus`,
  `GitHubConnectAgain`, `GitHubNotConnected`; `GitHubColumn:<role>` with
  `GitHubNewIssue:<role>` and `GitHubFileIn:<role>`; `GitHubCard:<taskId>`
  and `GitHubCardClosed:<taskId>`; the duplicate picker
  `GitHubDuplicateQuery`, `GitHubDuplicateList`, `GitHubOriginal:<taskId>`,
  `GitHubDuplicateCancel`. In the task window of a card: `GitHubPublic`
  (what is on GitHub about it), `GitHubCardReference`, `GitHubCardStatus`
  and `GitHubStatus:<role>`, `GitHubCardGone`, `GitHubDescription` with
  `GitHubSendDescription` and `GitHubDiscardDraft`, `GitHubLabel:<name>`,
  `GitHubLabelRemove:<name>`, `GitHubNewComment`, `GitHubComment:<id>`,
  and `TaskRemoveCard`. Log lines: `github: this run may connect`, or
  `github: off: <why>`.
- Of updates: in the Help menu, once it is expanded, `UpdateCheck` and
  `UpdateAutomatic` (item status `ticked`; both `DISABLED` in a run that
  does not look). The offer: `UpdateWindow` (look `-Within` it),
  `UpdateVersions` (named by its words: "Heracles 9.9.2 is available. You
  have 9.9.1."), `UpdateNotes` (named by the notes, as words),
  `UpdateStatus` (what the window now says: downloading, ready, or why
  not), `UpdateProgress`, and the buttons `UpdateInstall`, `UpdateLater`,
  `UpdateSkip`, `UpdateCancel`, `UpdateRestart`, `UpdateClose`, of which
  only those that apply are showing. `UpdateInstalling` is the window of
  the copy that installs. A plain message (`Prompts.Message`: "Heracles is
  up to date") is `MessageText` and `MessageOk`.
- **A box that takes something new** (`NewColumn:`, `NewCard:`,
  `TaskNewLabel`, `TaskNewSubtask`, `TaskNewComment`) hands it over on
  Enter, or by the button `Add:<the box's id>` that appears once the box
  holds text. A check sets the value and invokes that button
  (`Add-UiEntry` in `check-boards.ps1`). **A box that holds something
  stored** (`TaskTitle`, `TaskLocation`, `ColumnName:`, `NoteTitle:`) keeps
  it on Enter or when the keyboard leaves it: a check sets the value and
  then focuses something else (`Set-UiStored`).
- `ui.ps1 find` prints what a text box holds as `value='...'` at the end
  of its line (`Get-UiValue`), and an item status as `status='...'`
  (`Get-UiStatus`).
- A hidden element is still in the tree, marked `[offscreen]`; so is a row
  scrolled out of view. `Find-Ui` asks whether something exists,
  `Find-UiShown` whether it can be seen.
- `invoke`, `setvalue`, `select`, `expand`, `scroll` touch neither mouse nor
  keyboard. (`setvalue` does move the keyboard focus into the box.)
- **The system's file dialogs can be driven too**, without real input.
  Their controls are plain Windows controls and offer no automation
  patterns here, so `setvalue` and `invoke` fall back to window messages
  sent to the one control by its handle (`ui.ps1`, "Native"). The file-name
  box is id `1148` in an Open dialog and `1001` in a Save dialog; the
  buttons go by name (`Open`, `Save`, `Cancel`: English Windows). Several
  files are named in one box, each in double quotes. `check-transfer.ps1`
  has `Complete-FileDialog`.
  `click`, `clickat`, `drag`, `dragto`, `keys`, `text` are real input on the owner's desktop.
- `ui.ps1 find` throws when the element is not there, which ends a chain of
  commands on one line. Put a check that is expected to find nothing last,
  or in a `try`.

## Conventions

- Commit only when the owner asks. Commit messages end with the co-author
  line for the Claude model doing the work.
- Before committing: scan the diff for keys and tokens, make sure no
  temporary probe code is left, run the tests, and update **Current state**.
- Never commit `target/`, `build/`, `app/**/bin|obj`, `app/Generated/` or
  `app/runtimes/`.
- **Nothing of the owner's own setup goes in git**: no real names, account
  emails, hostnames, employer, or paths under the profile folder. Use
  `corp.example`, `jdoe`, `ACME` in docs, tests and fixtures, and write "the
  owner" in these notes. The same goes for what is handed out: builds must
  not carry the build machine's paths.
- **The license is proprietary** (the owner, 2026-11-23, for every public
  repository on the account: "the most restricting license my code can
  have"). `LICENSE` is all rights reserved, with one permission: to run
  the builds the owner hands out. Its copyright line carries the account
  name `tacticalbadger`, which the owner chose over a real name so that
  the rule above holds. Do not add an open-source license or a `license`
  field to a manifest, and keep the README's License section in step with
  `LICENSE`. Third-party components keep their own licenses.
- Scripts are PowerShell (`.ps1`, CRLF, ASCII). Everything else is LF.
- Never run the app on the owner's real library in a test. `HERACLES_DATA_DIR`
  points it at another folder.
- Never stop every `Heracles` process: filter by the build's path.
- Spike code is throwaway. It lives under `build\spikes\` and is never
  committed. What a spike found is written under "Spike findings" below.
- Core changes are written so the Mac repository can take them unchanged,
  and listed under "For the Mac repository".

## Gotchas carried from the Toolbox port

Each cost real time there. They apply here unchanged.

- **Static field order.** C# initialises static fields in file order. A
  static initialiser that needs another static field must come after it, or
  it silently sees null.
- `uniffi-bindgen-cs` must run from inside the crate folder (it calls
  `cargo metadata`). Generated enums with data are nested records
  (`Change.NotesChanged`), so those names shadow top-level records inside
  the enum type only.
- **Build paths end up in binaries.** Rust puts source paths in panic
  messages and the C# compiler records the path of its debug file. Both
  start with the profile folder, which is the account name. The build
  script must rewrite them (`--remap-path-prefix`, `PathMap`) and the
  package step must refuse a build that still names the profile folder.
- A `ComboBox` loses its selection when its `ItemsSource` is replaced and
  writes null back through a two-way binding.
- A `ListView` in `GridView` mode with an `ItemContainerStyle` based on the
  plain `ListViewItem` style loses its columns under the Fluent theme. Do
  not set one.
- Under the Fluent theme a `MenuItem` shows its check mark only when it is
  `IsCheckable`.
- A drag source must capture the mouse on button-down.
- UI Automation: a `ListBoxItem` in a `Popup` is selectable, not invokable.

Not carried, because nothing here hosts a native child window: the airspace
rules, the Mica backdrop problem, and everything about the RDP control.

## Found on Windows (each cost real time)

- **A view moved to a new parent must leave the old one first**, whatever
  kind of parent it had. `PaneHost` took panes out of grids but not out of
  its own `Child`, and the app died on the first Split Right ("already the
  logical child of another element").
- **Panels and borders do not exist for UI Automation.** A `DockPanel`,
  `Border` or `Grid` has no automation peer, so an id put on one is never
  found. A container that must be findable overrides
  `OnCreateAutomationPeer` to return a `LandmarkPeer` (`Support/Ui.cs`), or
  is a `Landmark`.
- **A hidden element keeps its last rectangle** in UI Automation. Whether
  it can be seen is its `IsOffscreen` flag, not its rectangle.
- **`SystemColors.WindowBrushKey` is white in dark mode too**, and a
  `Popup` does not inherit the window's text colour. Anything that floats
  (Quick Open, a popup) takes `Ui.AsSurface`, which uses the Fluent theme's
  own brushes (`SolidBackgroundFillColorBaseBrush`,
  `TextFillColorPrimaryBrush`). Lines between things use `Ui.Hairline`.
- **A list gives no selection change for the row already selected.** A
  click on the highlighted row therefore did nothing in Quick Open. Quick
  Open keeps its own highlight and treats any selection as a choice; the
  sidebar handles a click on the selected row by hand.
- **A value set through UI Automation puts the keyboard in the box, and
  leaves it there.** (These notes once said the opposite. Seen 2026-11-23:
  after `setvalue` the box is the focused element, and it already was when
  its text changed.) So nothing set that way is ever "committed" by the
  keyboard leaving, and a rule of the form "taken at once when changed
  without the keyboard" never fires. A box for something new has a button
  to hand it over; a box for something stored is kept when a check moves
  the focus on.
- A list row under the Fluent theme is about 44 px high by default.
  `Ui.Row` makes the rows this app uses.
- `Emoji.Wpf` clashes with anything of ours named `Emoji`: write
  `global::Emoji.Wpf.…`. WPF's `WindowState` clashes with anything of ours
  of that name: the saved one is `SavedWindow`.
- xunit's `Assert.Equal` on an `ImmutableArray<T>` compares the structs, not
  their items. Compare `.ToArray()`.
- **Backslashes and `\u` escapes in a file written through a shell
  here-document do not arrive as typed**: one level is taken off on the
  way, so a test meant to hold the six characters backslash-u-D-8-3-D held
  an emoji, and failed for a reason that was not in the code. Write such
  files with the editor tools, and build a string that must contain a
  backslash from its character code (`(char)92`).
- **What is dragged must not be carried as plain text.** A text box takes
  any text dropped on it for itself. Tabs and cards were carried as text
  ("so they can cross between panes"), and a card let go over "Add a
  card", or a tab over a note's title, typed `heracles-card:…` into the
  box. They go under names of their own now (`TabDrag.Format`,
  `CardDrag.Format`), which cross between panes and windows just as well.
  No test could have found this; the first minute of real input did.
- **A text box does not pass a drag on to what it sits in.** Over a text
  box, the box answers "not here" to anything that is not text, and what
  is underneath never hears of it. And `AllowDrop` set to false on the box
  does not help: it is inherited by everything inside the box, and a
  target that does not allow drops is no target at all, not a way through
  to its parent. A container that must take a drop anywhere within it
  listens for the drag on its way down (`PreviewDragOver`,
  `PreviewDrop`), as `BoardColumnView` does.
- **The view tests share one thread, and a test that pumped it used to let
  another test run inside itself.** Every typing test lets the thread do
  what it has put off after each key; a test of another class, asked for
  meanwhile from another of the runner's threads, was among the things put
  off, and ran whole, in the middle. Nothing noticed until a slow test (two
  seconds waiting on a web server) landed inside the test that times its
  own typing, which then failed, at random, for something it never did.
  `Sta.Run` now lets one test on that thread at a time (`StaTests`). A
  timing that fails once and passes alone is worth an hour, not a retry.
- **A Save dialog takes its file name only from characters typed in its
  box.** Text put there whole (`WM_SETTEXT`) shows in the box and is then
  ignored: Save writes the name the dialog first offered, in the folder it
  opened in. (An Open dialog reads its box either way, which is how this
  went unnoticed for an hour.) The harness sends the box one `WM_CHAR` for
  each character. And a button sent `BM_CLICK` does nothing unless its
  dialog is the active window; send the dialog `WM_COMMAND` with the
  button's id. **A check must never answer "replace it?" with Yes**: the
  name offered is the note's, and the folder may hold the file it came from.
- The same goes for a replacement made by `perl` or `sed` from the shell:
  `@"Software\Classes"` arrived as `SoftwareClasses`, in the line that
  opens the registry key the app registers itself under. It compiled. It
  was seen by reading the line back, before it ever ran. **Read back any
  line with a backslash in it that a shell command wrote**, and give such
  a string a test (`LinkRegistration.ClassesKey` has one). A `$(...)` in a
  double-quoted shell string is run by the shell, too: that emptied three
  lines of `ui.ps1` once.
- **A `\u` escape typed into a file through the session's own editing
  tools arrives as the character itself**, not as the six characters. Most
  of the time that is harmless (an em dash is an em dash). U+2028 and
  U+2029 are not: in C# source they end the line they are on, and the file
  no longer compiles. Write such characters by number: `(char)0x2028`.
- **Our `Block` and WPF's `System.Windows.Documents.Block` clash** in any
  file outside the `Heracles.Editor` namespace that uses both (every view
  test). `using Block = Heracles.Editor.Block;` settles it.
- **`RoutedCommand.Execute` does not ask `CanExecute` first**, and a
  `CommandBinding` on an element whose `CanExecute` says no is passed over
  for the class's own handler, which then runs. To stop a `RichTextBox`
  doing something of its own (bold, a bullet list, a new paragraph), handle
  the routed events on it: `PreviewCanExecute` (say no, **and set
  `ContinueRouting`**, or the key is swallowed and never reaches the
  window's shortcuts) and `PreviewExecuted` (mark it handled).
- `Key.Enter` and `Key.Return` are one value, and it prints as `Return`.
- **`UIElement.IsVisible` is false for everything that is not in a shown
  window**, so it says nothing in a test. Read `Visibility` up the tree
  (`BlockEditorView.FrameOf` does).
- **A scroll view measures what it scrolls with no limit on height**, so
  the page inside cannot learn how much of it is on show from its own
  measuring. `EditorScrollViewer` notes the height it is offered and asks
  the page to measure again when that changes.
- **An `EmojiInline` that takes the colour of the text around it is drawn
  as a flat shape of that colour**: in dark mode, a white blob. The
  library's own text block pins each one's `Foreground` to black, and so
  must anything else that makes one (`EditorTheme.ColourEmoji`). In a bare
  test program, with no theme, the same inline drew in colour unpinned, so
  only the window showed it.
- **A `RichTextBox`'s document takes its text colour from nowhere.** With
  the Fluent theme in dark mode the box's text and caret were black on the
  dark page, while static text beside it, which inherits from the window,
  was white. `BlockTextBox` points its own `Foreground`, its `CaretBrush`
  and its document's `Foreground` at `TextFillColorPrimaryBrush`.
- **Private-use characters (the icon font's glyphs) do not survive a file
  being read and written back by the session's tools**: they read as an
  empty string, and a rewrite of the whole file then stores an empty
  string. `NoteDetailView` lost its placeholder icon that way and
  `git show HEAD:<file> | cat -A` found it. Write such a character by
  number (`((char)0xE76E).ToString()`), and change files that hold them
  with targeted edits.
- `System.Text.Json` writes every character outside the basic plane (an
  emoji) as two escapes, whatever encoder it is given. `JsonValue.Text`
  puts them back, to match what the Mac and the core write.
- In PowerShell 5.1 under `Set-StrictMode`, `.Count` on a function's result
  fails when the function returned one thing. Wrap it: `@(Get-Things).Count`.
  A function named like an alias (`Diff`) never runs. `Write-Host` output is
  captured only with `6>&1`.
- **`Invoke-RestMethod` in PowerShell 5.1 hands a JSON list over as one
  object**, not item by item, and an empty list as one empty object. Piped
  straight into `Where-Object`, the filter is asked once, about the whole
  list: under `Set-StrictMode` an empty list is an error ("the property
  cannot be found"), and a list of several comes back whole or not at all.
  Take it apart first: `@(Invoke-RestMethod ... | ForEach-Object { $_ })`.
  The first real run of `tools\publish.ps1` stopped on this, at the list of
  releases, which is empty before a repository's first release. Nothing had
  been sent yet. (The Toolbox port's script has the same line.)
- **Under `$ErrorActionPreference = 'Stop'`, a program that writes to stderr
  ends the script, even with `2>$null`**, whatever its exit code. A script
  that must outlive a warning from git sets the preference to `Continue`
  inside the function that calls git and reads `$LASTEXITCODE`
  (`Invoke-Git` in `tools\publish.ps1`).
- **A disc image is made and read back with what Windows has, and no
  administrator** (2026-11-23, `tools\disc-image.ps1`). What it took to
  find: the class is `IMAPI2FS.MsftFileSystemImage` (asked for as
  `MSFileSystemImage`, it is "class not registered"); its size
  limit is a CD's until `FreeMediaBlocks` is set to 0; PowerShell cannot
  read the stream it hands back, so a few lines of C# write it to a file;
  and the files put in stay open until the COM objects are released and
  collected. File systems 7 (ISO 9660, Joliet and UDF) keeps long names:
  Windows reads the UDF. `Mount-DiskImage` takes an image only by its whole
  path, and with `-NoDriveLetter` nothing shows in File Explorer: the disc
  is then read at the volume's own path (`\\?\Volume{...}\`), which
  `Get-Volume` gives. A disc's name is kept whole up to 32 characters and
  cut without a word beyond. Everything on a mounted disc is read-only. It
  all works from an emulated x64 shell too.
- `tools\build.ps1` now compiles the C# afresh every time
  (`--no-incremental`), because of this machine's clock (see above). A bare
  `dotnet build` or `dotnet test` still trusts the clock.
- **A part of a Windows file version holds no more than 65535.** The build
  number is the last part (`0.3.0.52`), and the scripts read it back from
  `Heracles.dll` with `FileVersionInfo`. The update rehearsal first used the
  Mac's made-up numbers, 99901 and 99902: the app, which reads the number
  from its own attribute as text, said 99901, and the file said 34365. The
  rehearsal uses 9901 and 9902. The commit count is the real number, so
  this bites at commit 65536.
- **A folder with a running program in it can be renamed**, on this
  Windows 11 at least: a spike renamed the folder a copied `ping.exe` was
  running from. What stops a rename is an open *handle* to a file inside
  (a test holds one, and the rename is refused). So "the app's folder
  cannot be moved while the app runs" is not something to lean on, and the
  installer does not: it waits for the app's process to be gone.
- **A point that is not on the curve is not a `CryptographicException`.**
  `ECDsa.Create` with such a public key throws
  `PlatformNotSupportedException` ("the specified curve or its parameters
  are not valid for this platform"), with Windows' "the parameter is
  incorrect" inside it. A test with a nonsense key found it; the check
  that every update rests on would otherwise have thrown where it should
  say no.
- **The pipe a second copy hands over through was made a moment after the
  name was taken**, on a borrowed thread (`Task.Run`). One run of the whole
  suite, cold, failed `ASecondLaunchHandsItsArgumentsToTheHolder`, and the
  next three passed. Asked of Windows directly (the pipes there are, listed
  under `\\.\pipe\`), the gap was there every time: no timing in the
  question, so no luck in the answer. The pipe is now made before `Claim`
  returns. Whether that gap was the cause of the one failure is not
  proven: it has not been seen since.
- **Two backslashes in a command given to the shell tool arrive as one**,
  even inside a here-document whose end marker is quoted; a single
  backslash before an ordinary character arrives as it was. A Perl script
  written that way looked for "tools`" where the README says "tools\`",
  found nothing, and stopped (it was written to stop). Files with doubled
  backslashes are written with the editing tools.
- **A line number stops being an address the moment anything above it is
  edited.** A `sed` replacement by line number, composed before three
  edits higher in the same file, replaced a closing brace 13 lines away
  from where it was meant. Read back at once, as these notes say to. Edit
  by the text, not by the number.
- In a raw string with `$$`, two closing braces in a row end an
  interpolation, so JSON that ends `}}}` after one does not compile. Put
  spaces between them, or use `$$$`.
- **A script that cannot be run yet can still be parsed.**
  `check-published-update.ps1` is for after a release, so it was committed
  unrun, with `"...at $Package: this needs..."` in it: PowerShell reads
  `$Package:` as a variable on a drive, and the whole file is a parse
  error. It was found by its first run, after the release it was for.
  Before committing a script: `[System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$null, [ref]$errors)`
  for every `.ps1` under `tools\`, and write `${name}:` where a colon
  follows a variable in a string.
- **`ui.ps1` and `capture.ps1` used to drive, and photograph, every process
  named `Heracles`**, whatever folder it ran from: with the owner's own
  copy open, a check would have read, clicked and moved things to the
  trash in his library. It went unnoticed while nobody ran the app for
  real. Both now look only at copies started from under this checkout's
  `build\` or from a disc (`Test-OwnCopy`). A check that starts the app
  from anywhere else will find "Heracles is not running": put the copy
  under `build\`.
- **An installer for an app that replaces its own folder** (2026-11-25,
  `tools\installer\Heracles.iss`, Inno Setup 7). What must stay true:
  - The uninstaller's files are not in the app's folder
    (`UninstallFilesDir`): the first update would rename them away with
    the old folder, and "Installed apps" would point at nothing. Never
    move them back, and never change `UninstallFilesDir` in a later
    version (Setup would not find the old uninstall log).
  - `AppId` in the script and `InstalledCopy.AppId` are one value (a test
    compares them) and never change: Windows and the next installer know
    an installed copy by it.
  - The installer stays per user. Where the user cannot write, the app
    cannot update itself (`UpdateInstaller.WhyNotHere`).
  - The app's folder is the app's alone, for the installer as for the
    updater: `PrepareToInstall` refuses a folder with other things in it,
    `[InstallDelete]` empties one that holds Heracles, `[UninstallDelete]`
    removes it whole. Inno Setup's help warns against that last one, for
    the case of a wrongly chosen folder; the refusal is what makes it
    safe here.
  - The uninstaller removes the link scheme and the reminder identity
    only where they point at the copy it removes.
  - Inno Setup details that cost time (found in the Toolbox port the same
    day): `--define=Name=value` on ISCC's command line; `{{#AppId}`
    writes a brace before a GUID; `PrepareToInstall` returning text ends
    a silent install with exit code 7; `InitializeUninstall` returning
    False gives a non-zero exit; a running program is found by trying to
    open its file for writing (`TFileStream` with `fmShareExclusive`);
    `InternalCompressLevel=none` leaves Setup's tables readable, which is
    how `Find-PrivatePaths` can look through the installer (it stores no
    source paths); the Setup program is 32-bit x86 for both packages and
    installs in 64-bit mode, so the ARM64 installer also runs where there
    is no x64 emulation. The uninstaller hands its last steps to a copy
    of itself in TEMP: wait for the registry key to go, not for the
    process.
  - The folder a disc image is made from cannot always be removed the
    moment the image is written, now that a 60 MB program is in it: the
    disc writer lets go of its files only when .NET collects it, and a
    scanner reads a freshly copied program. `Remove-BusyFolder` in
    `build.ps1` collects and tries again for up to a minute.
- **The GitHub board: what has to stay true** (`app\Heracles\GitHub`,
  and the Mac's own notes on it, which say why at more length).
  - **The core decides, the app carries.** Every request to the API is
    built by the core (`GithubRequest`) and every answer is handed back
    to it (`GithubAnswer` in, `GithubOutcome` out). The app adds the
    sign-in and the headers, and sends. Nothing in C# reads an issue out
    of GitHub's JSON or decides what a card is; the only JSON the app
    reads for itself is the sign-in's and the list of installations.
  - **Two hosts, and nothing else**: `api.github.com` and `github.com`,
    over HTTPS (`HttpGitHubTransport.IsGitHubs`). No cookies, and a
    redirect is followed by hand, only for a GET, only to the same host:
    the sign-in travels in a header and must not follow a redirect
    anywhere else. The browser is opened only for an `https://github.com`
    address (`App.OpenOnGitHub`).
  - **The sign-in is never written down but in Windows' credentials**:
    not in the log, not in the library, not in an error's words. No
    client secret exists: the app is a public client, and what
    `tools\github-config.json` holds is public.
  - **A run on a test library never touches the everyday sign-in.**
    `GitHubPolicy.Decide`: no `Heracles.github.json` beside the program,
    no connecting; `HERACLES_DATA_DIR` set, no connecting unless
    `HERACLES_GITHUB=trial`, and then under the trial credential's name.
    The tests use a store in memory and a transport that answers from a
    script; none of them touches the network, and none Windows'
    credentials but one that is skipped unless asked for
    (`HERACLES_TEST_CREDENTIALS=1`: a made-up sign-in under a name that
    is new each time, removed at the end).
  - **One request at a time, a second between changes, and a wait when
    GitHub says so** (`GitHubClient`): GitHub's secondary limits punish
    bursts of writes. A token is renewed when it has under five minutes
    left, and once more on a 401 before the user is asked to connect
    again.
  - **What is public on a card is changed on GitHub first** and in the
    library only when GitHub has agreed: its title, labels, comments,
    description and whether it is closed. `TaskDetailWindow` sends those
    through `GitHubModel` for a card and never through `UpdateTask` (the
    core refuses that, see "For the Mac repository"). Notes, subtasks,
    priority, dates, location and reminders stay in the library.
  - The app quits only when what was on its way to GitHub has arrived or
    failed (`App.WaitForGitHub`, a few seconds at most), before the
    library is closed.
- **`X-RateLimit-Reset` is a time, not a number of seconds to wait**
  (seconds since 1970). `GitHubClient` first read header numbers with one
  helper that refused anything over a thousand million as nonsense, and
  so ignored the header. Found by the test that scripts a rate limit.
- **A space closes the slash menu.** A test, or a check, that wants
  "Toggle heading 2" types `/toggle` and goes down the list; it cannot
  type the whole title.
- **The glyphs in `NoteIcon.cs` are characters outside what an editor
  shows** (Segoe Fluent Icons, in the private use area). A tool that
  rewrites the file by pattern can damage one without it showing. The
  GitHub board's is written as a number (`(char)0xEBE8`) for that reason;
  write new ones that way.
- **One run of the whole test project took over seven minutes** (2026-12-02;
  it takes six seconds), with
  `EditorCoordinatorTests.APictureFromAPlaceThatDoesNotAnswerIsNoPicture`
  failing. Alone it passed in two seconds, and so did the next whole run.
  That test asks a port on this machine that nothing listens on; the
  network here stalls now and then (the same day's uploads did).
  **Explained later that day: it is the clock, and the run did not take
  seven minutes.** Windows' own log shows this PC's clock set forward by
  438.7 s (7 min 19 s) and back again, over and over, a step every eight
  or nine minutes (see "Dev machine"). A step that lands inside a test
  run adds itself to the time the runner reports (a run timed by a
  stopwatch at 9 s was reported as "7 m 25 s") and fails whichever test
  reads the clock at that moment: this one (its wait runs out at once),
  or `WorkspaceTests.TheSwitcherListsRecentNotesAndThenSearches` (two
  notes made 5 ms apart come out in the wrong order when the clock goes
  back between them). Seen three times on 2026-12-02, twice in five runs
  in one hour. **One
  failure of one of those two, in a run that claims seven minutes, is the
  clock: run it again**, and say so in the notes; anything else is real.
- **Dragging panes: what has to stay true** (0.3.3; `Workspaces/`, and the
  Mac's design, `docs/superpowers/specs/2026-12-02-pane-dragging-design.md`
  in its repository).
  - **A note is covered only while a drag of this window's is in flight.**
    `PaneDropView` lies over every pane's note all the time and lets the
    pointer through (`IsHitTestVisible` off) except while
    `Workspace.PaneDrag` is set. Whoever sets it must unset it:
    `PaneLeafView.Carry` does both around `DragDrop.DoDragDrop`, in a
    `finally`. Windows' drag returns when it is over, dropped or not, so
    nothing has to watch the mouse button (the Mac has to). **Left set,
    every note in the window is dead to clicks**: `check-input.ps1` types
    into a pane after dragging it for that reason.
  - **A drop ends the drag before it changes the tree**
    (`Workspace.DropPaneDrag`). The panes are drawn again when the tree
    changes, in the middle of the system's drag, and by then nothing may
    be covered or tinted.
  - **A pane dragged somewhere else is the pane it was**: it keeps its id
    (it goes into the tree under a stand-in's and takes its own back), so
    its view is kept, with whatever was being typed in it. A tab dragged
    to a side gets a pane with a new id.
  - **What is refused is what would change nothing**, judged by what is
    arranged (`SameArrangement`), not by ids or shares. So a pane cannot
    be put where it already is, and the tint never shows a place that
    would do nothing.
  - **The stored layout is the same form as before**, so 0.3.2 reads what
    0.3.3 writes and the other way round. A test holds the exact text.
  - **A group's band is measured in the note, under the row of tabs**:
    the last 24 units of a pane's edge that is also the edge of a group
    of panes laid out the other way lead to the side of the whole group,
    one band for each group, the outermost nearest the edge, and never
    more than half of the three tenths that lead to that side at all. A
    check that wants the pane's own side aims a fifth of the way in; one
    that wants the group's aims 6 pixels in.
  - **The row of tabs is not covered**, and takes a drop by itself: on a
    tab, at that tab's place; elsewhere in the row, the grip included, at
    the end. It asks the window whether what is dragged may land, so a
    tab of another window is refused there.
  - **The grip keeps the mouse from the press on** (`CaptureMouse`): it is
    22 wide, and a quick hand is out of it before the mouse has moved far
    enough to count as a drag. It is made once for the pane and only
    shown or hidden: the tabs beside it are made again at every change.
- **A view in no window is not "visible", so the framework's own hit test
  finds nothing in it.** `UIElement.InputHitTest` passes over whatever is
  not on a screen (`IsVisible`), which is everything in a test.
  `PaneDropViewTests.Front` asks the same question the same way
  (`VisualTreeHelper.HitTest`, passing over what is hidden or lets the
  pointer through) without that one condition. Use it for "what would a
  click or a drag here be given to".
- **What Windows tells a view about a drag can be made in a test**:
  `DragEventArgs` has no public constructor, and
  `PaneDropViewTests.Drag` calls the one it has (five arguments: the
  data, the keys, the effects allowed, the view, a point in it), sets the
  event and raises it. That is how the handlers on the row of tabs and on
  `PaneDropView` are tested as wired, not only the methods behind them.
- **`PaneLeafView.cs` had two glyphs written as the characters
  themselves**; they are numbers now (`(char)0xE8A5`, `(char)0xE711`),
  and so is the grip's (`0xE7C2`, arrows four ways), which a test looks
  up in the system's icon font.
- **"Emoji" is a name that is taken, twice** (0.5.4). The core's record
  of one emoji is `Heracles.Core.Emoji`, and the library that draws them
  has the namespace `Emoji.Wpf`, which stands at the top and wins:
  `Emoji` written anywhere in the app or its tests is that namespace
  ("is a namespace but is used like a type"). So the record goes by an
  alias, `CoreEmoji` (`GlobalUsings.cs`, and a `Using` in the tests'
  project file), and the app's own folder `Emoji\` has the namespace
  `Heracles.Emojis`: a namespace `Heracles.Emoji` would hide the record
  from every file in the app in the same way.
- **Two more names the compiler reads otherwise.** A property called
  `System` (`EmojiCatalog.System`) hides the namespace inside its class:
  `System.Buffers.X` there is "does not contain a definition for
  Buffers". Add a `using` and write the short name. And a parameter
  called `from` cannot be followed by `with`: `from with { … }` is read
  as the start of a query.
- **What the library that draws emoji can and cannot draw** (Emoji.Wpf
  0.3.4 over Segoe UI Emoji, measured on this PC, Windows 11 build 26300;
  its source was read by decompiling it, with `ilspycmd` put under
  `build\spikes\tools`).
  - **It finds emoji in text by a list of its own, Emoji 15.0** (its
    `EmojiData.MatchOne`): 428 of today's 3,963 it does not know whole,
    and drew as their parts. It draws any sequence it is handed
    (`EmojiInline.Text`, or `Emoji.Wpf.Image.SetSource` on a
    `DrawingImage`), so the app finds them itself (`EmojiCatalog.Runs`)
    and hands them over. `NoteIcon.EmojiText` no longer uses the
    library's own text block for one emoji, for the same reason.
  - **Its `CanRender` is not "is one picture".** It says yes to
    anything with no missing glyph and no joiner left standing: a letter,
    two emoji, a face with a skin tone it does not take. And yes to the
    flag of Sark, which comes out as the letters CQ.
  - **Flags are its own drawings, not the font's** (`Win11Flags`, 268 of
    them, England, Scotland and Wales included): Windows' font has no
    flags. A flag it has no drawing of is letters side by side.
  - **A kiss, and a couple with a heart, between a woman and a man, two
    women or two men, and either of them in two skin tones, are drawn as
    nothing**: 196 forms. The font lays each out as three glyphs whose
    moves of the pen add up to nothing, and the library draws in a room
    as wide as that sum. (Windows itself draws them.) They were blank in
    notes before 0.5.4 too, and nobody had noticed.
  - **A family is drawn wider than one emoji**, as its people moved
    together: up to 1.81 wide. That is how Windows draws one. The panel
    fits it into its place.
  - **Two people in two skin tones are two glyphs**, one over the other,
    in the room of one, as on the Mac. Counting glyphs would drop them.
  - So `EmojiGlyphs.SystemDraws` reads the font's layout of the text: no
    missing glyph, no joiner, and more than half and less than 1.95 of an
    emoji wide; a flag only if the library has a drawing of it.
    **The layout is read from a method of the library that is not
    public** (`EmojiTypeface.MakeGlyphPlanList`, by reflection). A test
    says whether it is still there (`TheLayoutOfTheFontIsThereToBeRead`);
    without it the catalog falls back on `CanRender`, and offers the
    blank ones. Look at that test before changing the library's version.
  - What that leaves out on this PC: the nine emoji of Emoji 18.0 (the
    font has none of them yet), the six kisses and couples named above,
    the pairings in two tones of the two that are left, and Sark. On an
    older Windows it will be more; the font is asked, not the version.
  - **The library is not safe to use from two threads**: it keeps what
    it has worked out in plain dictionaries. Everything that asks it is
    on the windows' thread, and every test that does runs in `Sta.Run`.
- **A right-click on a block that was not being typed in showed no
  menu** (found 2026-12-11 by the first real right-click any check had
  made; the notes had listed context menus as never tried). The static
  text is replaced by the text box as the button goes down, and Windows
  brings a text box's menu up only for a click that went down in it. The
  editor now brings the menu up itself when the button is let go
  (`BlockEditorView.StaticTextRightPressed`, `AnswerRightRelease`).
  **And the button being let go is told to one of two places.** Let go
  at once, as a script's click is and a quick hand's can be, the pointer
  is still held to be over the static text, which is no longer in the
  window: the event goes to that text alone, and nothing in the window
  hears of it (seen in the log: a button down, and no button up). Let go
  a tenth of a second later, it goes to the text box, by way of the
  page. Both places answer. `ui.ps1 click` lets go at once; `-Slow`
  holds the button as long as a hand does, and `check-input.ps1` makes
  one right-click of each kind.
- **A real click lands on whatever is on top.** A check that clicked
  "somewhere else" to send the panel of emoji away clicked the middle of
  a block the panel was covering, and so clicked the panel. `ui.ps1`
  refuses a place that is off the screen or over another program; it
  cannot know that one of the app's own windows is in the way. Choose
  what a check clicks with the popup in mind (`-ToX` and `-ToY` move a
  click off an element's middle).
- **A popup that closes by itself closes when something in it opens a
  list.** `StaysOpen` off, a popup goes at the first click that is not
  its own, and the open list of a combo box (the skin tones) is a window
  of its own. `PanelPopup` keeps the popup open and takes it away
  itself. Two more things from the same menu: **an item whose content is
  a view is shown, once chosen, as a copy of that view in the list, cut
  off after the list has been open** (give the items the picture itself
  and a template: `EmojiPicker.HandTemplate`); and **automation finds
  the open list's copy of an item first, which cannot be selected**
  ("Unsupported Pattern"): `ui.ps1 select -Id EmojiTone:3 -Within
  EmojiTone`.
- **The pictures in the panel are made only while in sight**
  (`EmojiGridView`): where each one is, made or not, is arithmetic, and
  the scroll view says what can be seen. An emoji scrolled away is not
  in the automation tree. `ScrollChanged` does arrive in a test with no
  window, once the views are laid out and the dispatcher has run
  (`PickerHarness.Layout`).
- **The app's folder has a folder in it for the first time** (0.5.4:
  `Licenses\`, for Unicode's notice), and everything that carries the
  app's folder had to take one. The installer takes the folder whole,
  and the disc image is compared with it file for file; both did. **The
  update archive did not**: left to zip a whole folder
  (`ZipFile.CreateFromDirectory`), Windows PowerShell names a file in a
  folder with a backslash, where the zip format has a forward slash, and
  the package step's own reading-back refused the archive ("in the
  archive and not put there: Licenses\Unicode.txt"). `New-UpdateArchive`
  now puts each file in under a name the script writes, and refuses a
  backslash. **Copies already out unpack a file in a folder either
  way**: `Updater.Unpack` and `UpdateInstaller` have not changed since
  0.3.0 (`git diff v0.3.0 HEAD -- app/Heracles/Updates/Updater.cs
  app/Heracles/Updates/UpdateInstaller.cs` names nothing), and the test
  of unpacking has had a file in a folder, spelled with a forward
  slash, from the start. What had never happened before 0.5.4 is a real
  update carrying one. A second folder in the app's folder will go the
  same way; a file whose name the installer or the updater must know
  (`Heracles.exe`, the `.json` settings) stays at the top.
- **The checks' "is it there?" said yes to a message** (found
  2026-12-11; `Find-Ui` in `tools\e2e\ui-check.ps1`). `ui.ps1` says that
  the app is not running in a line of its own, with no error, and
  `Find-Ui` handed any line back as the element. So a wait for a window,
  begun in the instant before a copy that had just been started had a
  process, was over at once, with "yes". `check-update.ps1` stopped on
  it at "altered archive: the update is found and offered", having
  waited no time at all for a look the copy makes three seconds after
  its window. **This is what happened at 0.3.1 too**, where these notes
  put it down to the network (see "0.3.1: the installer"): the copy "had
  started and said which feed it would read, and never asked the local
  server for it within the 40 seconds the check waits". It was never
  given the 40 seconds. `Find-Ui` now takes only a line that describes
  an element. (The rehearsal took about a minute for each processor that
  day, where these notes say six. Nothing in it had changed; why it was
  slower before was not looked into.)
- **The fixture's window opens partly above the top of the screen on
  this PC** (its top at -124 pixels). A picture taken of the screen
  where the window is (`capture.ps1 -Screen`, which `look-emoji.ps1`
  needs, since the panel is a window of its own) has a blank band at its
  top for that reason. Not looked into.

- **A press on a sidebar row opened its note, and so took away what the
  note was being dragged to** (found 2026-12-13 by the first real drag
  of a note onto a whiteboard, in `check-input.ps1`). A row of a list is
  chosen as the button goes down, choosing a row opens its note, and the
  note opened in the pane the board was in. The link was then made on
  nothing. Rows that can be picked up are now chosen as the button comes
  up (`SidebarView`: the press is taken on its way down and the row holds
  the mouse; `Choose` does what the list would have). The arrow that
  folds a row is a button of its own and is left alone. Dragging notes
  about the sidebar no longer opens the one dragged, which is the Mac's
  way too.
- **A check that aims at the middle of a thing aims at nothing when the
  thing is half out of its pane.** An element partly scrolled away is not
  "off screen", and its rectangle is the whole of it. The wheel turned
  "over a shape" of a whiteboard at 46 % was turned over the bar above
  the board, and "Ctrl with the wheel zooms" failed with the app in the
  right. Aim at what is always wholly there (the board itself).
- **A value set by automation in a box that goes somewhere at Enter is
  gone to when the keyboard leaves** (a PDF's page number), since setting
  it puts the keyboard in the box (see above) and nothing presses Enter.
  A check sets the value and then focuses something else.
- **PDFium: what has to stay true** (`app\Heracles\Pdf`).
  - **Every call into it is made holding `Pdfium.Gate`.** The library is
    not safe to use from two threads, and PDFs are read off the thread
    that draws (an import, a search for a word).
  - **A PDF is read through a file the app opens itself**
    (`FPDF_LoadCustomDocument`), a piece at a time as the library asks,
    not by a path handed over and not whole into memory. It is opened so
    that it can still be deleted: a note whose PDF is on show can be
    deleted for good.
  - **A project whose assembly is named `pdfium` cannot call it**: the
    name is looked for and found in the assembly, not in `pdfium.dll`
    ("entry point not found"). The spike was renamed.
  - **Each package carries the library for its own processor**: the
    NuGet package puts the right `pdfium.dll` beside the program, and
    the package step refuses a build without it. `check-disc.ps1` shows
    a PDF from the disc for that reason, for each processor: the wrong
    one, or none, and there would be no pages.
  - **It runs no code from a PDF**: this build has no JavaScript engine
    and no XFA. If the package is ever changed for one that has
    (`bblanchon.PDFium.Win32` has variants with V8), that stops being so.
  - A PDF that asks for a password to open is kept without its text (the
    core is told it has none), and one that forbids copying is searched
    but not copied from, made a page of, or written out as Markdown. The
    tests' locked PDFs are made by hand, with the old 40-bit cipher, in
    `PdfSamples.cs`: nothing here can write an encrypted PDF.
- **A table of ten thousand cells** (the core's limit for a sheet) is
  what the table's view was built round. A view for every cell took
  seconds; `TableGridView` works out where every cell is by arithmetic
  and makes views for those in sight and a little beyond, as the page is
  scrolled (`BlockEditorView.ViewportMoved`). What a cell measures is
  kept by the text it had. Writing the note out was 106 ms, nearly all of
  it making JSON for cells that had not changed: a cell's JSON is kept
  until the cell changes (`Block.Written`, and the text of it,
  `JsonObject.KeptText`). Measured built for release on this PC: 537 ms
  to open, 131 ms for the first save and 7 ms for each after, 9 ms a
  letter, 5 ms a Tab, 17 ms to add a row. In a card on a whiteboard,
  which nothing scrolls, a table has a view for every cell.
- **A whiteboard: what has to stay true** (`app\Heracles\Whiteboard`).
  - **The document is the truth, and a board never changes**: every edit
    gives another (`BoardDocument` is immutable where the Mac's is a
    value changed in place), which is what lets the steps to undo be the
    boards there were. A view is kept from one change to the next by its
    thing's id, so the editor of a card being typed in is never thrown
    away, and a card's blocks that are the same list are not looked at
    again.
  - **Nothing on a board takes the mouse but the card being typed in.**
    Every view is passed over (`IsHitTestVisible` off) and the surface
    answers for all of them, by arithmetic on the document
    (`ItemAt`). A card is switched on when its typing begins and off when
    it ends. **Left on, a card would take clicks meant for the board;
    left off, the card being typed in could not be clicked in.**
  - **A key pressed in a card's text reaches the board on its way up**
    (a letter is not "handled" by a text box: its text is). The surface
    acts on a key only when it has the keyboard itself
    (`IsKeyboardFocused`), or typing "p" in a card would pick up the pen.
  - **A card hears that its text grew from the layout itself**: its page
    is its child, and a child whose wanted size has changed says so to
    its parent (`OnChildDesiredSizeChanged`), which is when the board
    works out again where everything is. Nothing is told by the editor.
  - **What floats over a card's text is put in a panel over the board
    that is not zoomed** (`BoardSurface.Floating`): the slash menu. The
    page of a card is no bigger than its text, is zoomed with the board,
    and is under whatever is in front of the card. The menu is taken
    back into the page when it closes and when the card goes.
  - **The Edit menu's own commands reach a board by bindings on the
    surface**, which answer only while no card is being typed in. A
    binding's "do it" is only ever called when its own "can it" said
    yes, so the second of the two guards there is the framework's
    already (breaking it on purpose failed no test).
  - **The dots are one dot, laid like tiles** (a brush whose tile is
    moved and sized as the board is): thousands of dots drawn one by one
    would be drawn again at every move of the canvas.
  - **A board is exported from what its views drew**
    (`VisualTreeHelper.GetDrawing`, down the tree), not from the screen:
    so the zoom and the place do not matter, what is out of sight is in
    it, and the selection, which is another view's, is not.
- **For a moment while a menu of the app's closes, automation does not
  find things of the main window.** A check that chose a colour from
  the whiteboard's menu of colours and at once pressed a button of the
  bar stopped with "no element with id", on the x64 package only, where
  everything runs under emulation and the moment is a third of a second.
  Wait for something of the window to be found before going on
  (`check-whiteboard.ps1` does, after the colours).
- **The Mac's own test of kept files failed on Windows** as written
  (`core/tests/files.rs`): it joined the parts of a path with the
  system's separator and compared with a forward slash. See "For the Mac
  repository", 4.
- **The library folder (0.8.0), which is all about files, and so about
  what Windows does with them.** Each of these was found by a test that
  failed or by trying it, on 2026-12-22:
  - **The Mac's core gave a file no number on Windows**, and three of
    its own tests failed here for it (`folder_file`: a copy swept away is
    forgotten, a copy the look found good is not checked whole again;
    `folder_place`: a file replaced is seen as changed when its size is
    the same). The core told one file from another by its number on the
    disk (the inode), read through a call only Unix has, with "none"
    written for every other system. So on Windows a library file
    replaced by another of the same size and date was not seen as
    changed, every private copy was checked whole twice, and a working
    copy put back from a backup kept its id, which the Mac's design
    names as the one thing Windows did not do. **Rust's standard library
    will not give a file's index or its change time on Windows yet**
    (`file_index`, `change_time`: "use of unstable library feature"), so
    `number.rs` asks Windows itself, with two calls of `kernel32`
    declared by hand and no new crate. Thirteen more of the core's tests,
    which the Mac had marked as Unix's alone, run here now.
  - **A file is opened for nothing, to be asked about.** With no right
    to read or write asked for, Windows opens a file that another
    program holds for itself, and the asking stops nobody renaming or
    removing it. Asked for the right to read, it is refused. (Rust:
    `access_mode(0)`. C#: `CreateFileW` with 0, since `File.OpenHandle`
    always asks for one.)
  - **A file cannot be put in the place of one another program holds.**
    Tried, with a small program: a rename over a file that is open
    without leave to delete it is "Access is denied", whatever else the
    holder allowed; a file held with nothing shared cannot be copied
    either ("being used by another process"); a hard link from it is
    always made. A scanner reading a file just written, or a service
    sending it, holds it so for a moment. So the core tries a refused
    rename again for a little over half a second (`rename` in
    `place.rs`) before it believes it, and a round that still fails
    says the folder cannot be reached and tries again a minute later.
  - **A folder's listing gives old news of what is in it.** How the
    folder stands (`FolderStanding`) is read from each thing's date and
    size, and Windows keeps a copy of those in the listing of the folder
    above, brought up to date only now and then. Each thing is asked
    itself (`Refresh`). And **Windows dates a file by a clock that moves
    in steps of a few thousandths of a second**: a folder made and a
    file put in it within one step have one date, so a test of the
    standing that did both at once saw no change. Things a moment apart,
    as a service brings them, do differ.
  - **`desktop.ini` made an empty folder "a folder of other things".**
    Windows keeps such files out of sight by marking them hidden, where
    a Mac begins their names with a dot, which the core passes over. A
    folder that has an icon of its own, or is the top of OneDrive, holds
    one. The core passes over a hidden file on Windows now.
  - **`Library.heracles` is `library.heracles` to Windows**, and was
    both the library file and a stray of it to the core, which compared
    the names as written: joined as a stray, it would have gone to the
    Recycle Bin, the folder's own file with it. Names are judged without
    their capitals on Windows now. (A Mac's own disk reads names the
    same way: see "For the Mac repository".)
  - **A wait that sleeps "a thousandth of a second" sleeps a sixtieth.**
    The first measurement of how long a round holds the thread that
    draws said 16.5 ms, five times running: it was the test's own wait
    for the round, sleeping between looks. The thread is kept turning by
    `Dispatcher.PushFrame` while it is measured, and the number is 0.2
    ms (see "Parity").
  - **The clock stepped back seven minutes in the middle of the work**
    (15:27 became 15:21), and `dotnet build` then built nothing: a test
    file just written was "not found" by the test run. `--no-incremental`,
    as these notes already say.
  - **In C#, the three times in `BY_HANDLE_FILE_INFORMATION` are two
    halves each.** Written as one whole number apiece, each is set
    further along than Windows sets it, and the file's index is read
    from the wrong bytes. A test compares the app's number with the
    core's for one file.
  - **A check script's own first line**: under strict mode an empty
    result of a function is nothing at all, and has no `Count`. Wrap the
    call in `@( )`.
  - **`sed -i` in Git Bash takes the line endings off a `.ps1`.** Put
    them back (`sed -i 's/$/\r/'`) and ask `file` what it is.

- **A resource reference set in a view's constructor can answer at
  once.** `MapSurface` hears of the theme through a property bound to
  one of the theme's brushes. In a test there is no theme and nothing
  happens; in the app the brush is found while the constructor is still
  running, and the callback reached a controller that had no surface
  yet. The app died opening its first mind map, with every unit test
  passing. The surface says when it is made (`isMade`).
- **The window hears of a save a moment after it is made.**
  `AppModel.DocumentChangeFor` is filled from the core's feed, which the
  app posts to its dispatcher, so straight after `SaveDocument` it still
  names the save before. A coordinator that takes its new revision from
  it is one behind. A mind map looks, at every change, whether another
  view has saved: it found its own save newer and read it back in, over
  a topic just made, which a save leaves out while it is empty. A new
  topic vanished a third of a second after it was made unless something
  was typed. `MindMapCoordinator.Save` asks the library for the
  revision, and a change with its own name on it is never read back.
  The tests post at once, so one of them holds the feed back
  (`ASaveOfItsOwnHeardOfLateIsNotReadBackOverATopicJustMade`).
  `WhiteboardCoordinator` reads the same late number, and is saved by
  only ever reading after another view handed over.
- **UI Automation puts the keyboard on an element before it sets its
  value.** `MapTopicPeer.SetFocusCore` selected the topic as a click
  would, which ended the typing in it and took the empty new topic away
  before the value arrived. A topic being typed in keeps its caret when
  it is focused.
- **An exception inside a UI Automation call comes back to the script
  as "Operation is not valid due to the current state of the object" or
  "Unrecognized error"**, with no message of its own, no trace, and
  nothing in the log. What went wrong is found by logging where the
  state changes (`Environment.StackTrace`), not by reading the script.
- **A `ToggleButton` toggled through UI Automation is flipped, not
  clicked**: its `Click` does not run. What must do something when
  pressed is a `Button`. And a menu item that is greyed out cannot be
  invoked at all: a check asks whether it is, or leaves it alone.
- **PDFium decides which way a page's text runs from where its pieces
  of one glyph lie.** On a page of short titles far apart, with each
  glyph a piece of text of its own, it reads downwards, a letter to a
  line. See Decisions (a map's PDF).
- **A check that touches no mouse is still told where the mouse is**
  (0.8.0). `check-editor.ps1` failed one check, "emoji: Format > Emoji
  opens the panel, for the text", whenever it was run after
  `check-input.ps1`, on the dev build and then on a package: the line of
  words under the emoji named an emoji, where the check wanted "Choose
  an emoji". The real pointer had been
  left in the middle of the window by the last thing `check-input` does
  (from 0.8.0, the wheel over a mind map), the panel opened under it, and
  that line names the picture the pointer rests on. The app was right.
  The check now takes either, and `check-input` puts the pointer back
  where it found it. Whatever a check reads that follows the pointer (a
  line like that one, a tint, a tooltip) needs the same care.

- **Half a second is a guess** (0.8.0). On the x64 package, under
  emulation, `check-input.ps1` failed its first two steps in a table:
  the caret put in a cell far down the page scrolls it into view, the
  script waited half a second and clicked, and the click landed where
  the cell had been. Run again it passed. The click now waits until the
  cell's place is the same twice running. A real click after anything
  that scrolls wants that wait, not a count of milliseconds.

## For the Mac repository

Core changes made here that the Mac repository can take. Each is portable:
the core's own tests pass with it on Windows, and nothing is behind a
Windows-only switch except where a comment says so.

**As of 2026-12-22 the core here is the Mac's at `aa2a401` (its 0.8.0)
plus changes 2 to 8 below, which the Mac has still to take.** It was
brought over as the top of this file says: `ffi.rs` and `model.rs`
merged with `git merge-file`, with nothing to settle by hand this time;
`store/tasks.rs` and `tests/files.rs`, which the Mac had not touched,
were left as they are here; everything else was copied, the whole of
`store/folder/` and the mind map's files among it. Besides the files
named in the next paragraph, these are now not the Mac's byte for byte:
`store/folder/mod.rs`, `identity.rs`, `file.rs`, `place.rs`, the new
`number.rs`, and the tests `folder_identity.rs`, `folder_library.rs`
and `folder_place.rs` (changes 5 to 8). What follows is the record up
to 0.6.0.

As of 2026-12-13 the core here is the Mac's at `05fea4b` (three commits
past its 0.6.0) plus changes 2, 3 and 4 below, which the Mac has still
to take. Nothing else differs: `core/src/ffi.rs`, `model.rs`,
`store/tasks.rs` and `core/tests/files.rs` are the only files that are
not the Mac's byte for byte, and `core/uniffi.toml` is only here. **The
Mac's 0.6.0 touched two of the three merged files** (`ffi.rs`, for the
PDF calls, and `model.rs`): each merged with `git merge-file`, with one
line of `ffi.rs` to settle by hand (the list of what it uses from
`model`). `Cargo.lock` is this repository's own (its workspace has the
one member, the Mac's has its bindings generator too): the two new
crates, `miniz_oxide` and `roxmltree`, were merged into it, not copied
over it. (Before that the core was the Mac's at `a5fb61d`, its 0.5.4.) (How the Mac's core is brought over is at the top of this
file. Before 2026-12-02 the core was the Mac's at `91076bf`, and from
then to 2026-12-11 at `9551e24`, its 0.5.2: the Mac's 0.5.3 changed
nothing in the core.) **The Mac's 0.5.4 added the list of emoji and
touched none of the three files**: `core/src/emoji/` (three files),
`core/tests/emoji.rs` and one line of `core/src/lib.rs` were copied as
they are, with no merge. The list is made by the Mac's
`tools/emoji/generate.py`, which is not here: a new list from Unicode
arrives with the Mac's core.

1. **`file://` picture URLs** (`core/src/transfer.rs`, one line of
   `core/tests/import_export.rs`). **Taken by the Mac** (its files are now
   the same as these). `file_url_path` reads the URL properly: a
   host other than this machine is not local (it used to be read as a
   relative path), and on Windows the slash before a drive letter is
   dropped.
2. **The exported task patch is flat** (`core/src/ffi.rs`,
   `core/src/model.rs`, `core/src/store/tasks.rs`). The Rust `TaskPatch`
   and every Rust test are unchanged. What crosses the binding is now
   `TaskPatchRecord`, exported under the name `TaskPatch`: `due_date`,
   `deadline` and `location` are plain optionals, each with a
   `clear_due_date` / `clear_deadline` / `clear_location` flag that wins.
   **The Mac's Swift must change where it builds a `TaskPatch`:**
   `dueDate: .some(x)` becomes `dueDate: x`, and `dueDate: .some(nil)`
   becomes `clearDueDate: true` (the same for `deadline` and `location`).
   Why: C# has no optional of an optional string, so the generated C# for
   the old shape did not compile. **This is the one place a merge of the
   Mac's core needs a hand**: `update_task` stands in another place in
   `store/tasks.rs` here (the block marked "Exported from ffi.rs"), so a
   change the Mac makes inside it comes over as a conflict and has to be
   written into this one. On 2026-12-02 that was the rule that a card's
   title, labels and "closed" are changed on GitHub and not behind its
   back (`is_card`); the core's own test for it caught the miss.
3. `core/uniffi.toml` is new and only read by the C# generator.
4. **`core/tests/files.rs`, one helper** (2026-12-13). `kept_files` lists
   the files under the library's `files` folder by their paths from it,
   and joined a path's parts with the system's separator, which on
   Windows is a backslash where the test expects `ab/abcd…`. It joins
   them with a forward slash now. The store itself was right; only the
   test's helper was not portable.
5. **A file's number on Windows** (2026-12-22: the new
   `core/src/store/folder/number.rs`, and `identity.rs`, `file.rs`,
   `place.rs` and `mod.rs` beside it). The library folder tells one file
   from another by its number on the disk, and the Mac's core had one
   only on Unix: `number_of` gave 0 everywhere else, `mark` gave nothing,
   and `home` gave nothing, with a comment each saying so. On Windows the
   number is now the file's index, the disk's number its volume's serial
   number, and the time anything about it last changed the one Windows
   keeps, all asked of the system for a file opened with no right to
   read or write it (two calls of `kernel32`, declared in `number.rs`;
   no new crate, and the standard library's own `file_index` and
   `change_time` are not stable). **Nothing changes on a Mac**: each
   Unix function is as it was, but that `home` now reads the number
   through `number::file_number`, which makes the same call it made, and
   `mark_of` and `number_of` in `place.rs` are handed the path too,
   which Unix does not use. `folder_internals::file_number` is there for
   the tests. **The design's sentence "Windows has no such number here,
   and nothing is checked there" no longer holds**, and the Mac's
   `docs/superpowers/specs/2026-12-21-library-folder-design.md` should
   say so when it takes this.
6. **What a look passes over on Windows** (`place.rs`,
   `as_the_disk_reads` and `kept_out_of_sight`, both behind a Windows
   switch). Names are judged without their capitals, since Windows reads
   `Library.heracles` as `library.heracles`: compared as written, the
   file was the library file and a stray of it at once. And a file
   marked hidden does not make a folder "one that holds other things",
   as a name that begins with a dot does not: an empty folder with an
   icon of its own holds a hidden `desktop.ini`. **The first of these is
   true on a Mac too**: a disk formatted as a Mac formats it by default
   does not tell capitals apart, so `Library.heracles` there is found as
   the library file and is also listed, by its own name, as a stray. It
   takes a person renaming the file by hand, and the stray would be
   joined (changing nothing) and moved to the Trash, the folder's file
   with it, until the next round writes it again. Not changed for the
   Mac here, because a Mac's disk can be formatted either way and the
   name alone does not say which; the Mac's own repository is the place
   to settle it (comparing the two files' numbers would).
7. **A refused rename is tried again** (`place.rs`, `rename`, behind a
   Windows switch; elsewhere it is `std::fs::rename` as before). Windows
   refuses to put a file in the place of one another program holds, and
   such a hold passes in a moment. The three renames into the folder and
   the one that sets an unreadable file aside go through it.
8. **The tests that needed a file's number run on Windows too** (the
   thirteen marked `#[cfg(unix)]` in `folder_identity.rs` and
   `folder_library.rs` are `#[cfg(any(unix, windows))]`, and read the
   number through `file_number`, not `MetadataExt::ino`), and six are
   new, each behind a Windows switch: in `folder_place.rs` a folder that
   refuses new files (the twin of the Unix test, with `icacls` where
   that one has `chmod`), the library file with a capital, a file
   Windows keeps out of sight, a file another program holds for a
   moment and one it goes on holding; in `folder_library.rs` a day's
   safety copy another program holds (the twin of the Unix test of one
   that cannot be read). Two Unix tests stay Unix's: they use `chmod`.
   `number.rs` has three tests of its own.

9. **Mind maps changed nothing in the core** (2026-12-22). Two things of
   the Swift worth a look, neither a fault seen on the Mac: a view of a
   map tells its own save from another's by revision alone when it looks
   for one before a change (`mindMapWillBeUsed`), which is right only
   while the model records a save before `save()` returns, as it does
   there; and the test of any layout (`MapLayoutTests`) takes a line's
   head to be the first topic whose edge the line starts on, which a
   floating tree's line can share with a topic of another tree (seed 147
   of the generator as ported here). The test here asks the line for its
   head.

## Parity with the Mac app

The checklist. Ticked means built and checked through the tests or the
harness; "Not verified" below says what the checks could not reach.

- [x] Sidebar: notebooks, nested notes, favorites, archive, trash, search
- [x] Panes and tabs: splits within splits, draggable dividers, tabs that
      move between panes, Ctrl-click to open beside, layout kept per window
      (and from 0.3.3 arranged by dragging: see below)
- [x] Multiple windows on one shared model, kept in step by the change feed
- [x] The native block editor: paragraph, headings, bullet, numbered and
      task lists, quote, callout, toggle, code block, divider, image, columns
- [x] Editor behaviour: Markdown as you type, slash menu, block handle,
      drag to move and to make columns, whole-block selection, the editor's
      own undo, marks and links, paste through the core's converter
      (built, and tested with real text boxes in no window; typing, Enter,
      Backspace, undo, the arrows, Markdown and the slash menu were also
      done with real keys, in `check-input.ps1`; **the block handle, its
      drags, and selecting with the mouse have never been tried by hand**:
      see "Not verified")
- [x] Pictures in the image store; remote pictures fetched on open (pasted,
      dropped and imported pictures are stored and shown; a picture on the
      web is fetched when its block is shown, tested against a web server
      of the test's own on this machine; a stored picture and a missing one
      were looked at in the window, in the seeded note)
- [x] Kanban boards: columns added, renamed, moved and deleted, cards added,
      ticked, opened and deleted, and dragged onto a card and onto a
      column (by a real mouse, in `check-input.ps1`)
- [x] Task detail: notes, priority, dates, location, labels, reminders,
      nested subtasks, comments
- [x] Reminders delivered by Windows, whether or not the app is running
      (built and tested up to Windows' own list: a reminder handed over
      under a test identity was listed there and taken back. **The app
      itself has never registered or scheduled anything**, because it has
      only ever run on fixtures; no reminder of its own has been seen to
      arrive, and none has been clicked: see "Not verified")
- [x] Import of Markdown and HTML files; export as Markdown (File > Import
      and File > Export as Markdown, checked through the system's own
      dialogs)
- [x] The Electron library imported on first start, with a summary (checked
      in the window with a small made-up library; **no real Electron
      library has ever been imported**: see "Not verified")
- [x] Quick Open, the icon picker, the menu bar (with Edit and Format)
- [x] `heracles://note/<id>` links, with `#block=<id>` (parsed, followed and
      handed over between copies, and the editor scrolls to the block and
      marks it; the scheme is registered with Windows at start, which is
      tested against a registry key of the test's own and **has never run
      against the real one**: see "Not verified")
- [x] Nothing lost on quit: closing a tab, a pane or a window, and
      quitting, save every editor first
- [x] Packages for ARM64 and x64, and a release script (both packages
      built, started and checked, and released as 0.2.0 on 2026-11-23; a
      package is a disc image from 0.2.1)
- [x] An app icon: the Mac's, drawn for Windows from the same layers (on
      the program, its windows and the taskbar; seen in the title bars of
      the window and of the update window. **On reminders it has never
      been seen**: see "Not verified")
- [x] Updates over the air: a daily look and Help ▸ Check for Updates…,
      the release notes shown, installed when the user agrees, and only if
      the owner signed it (built with tests for every rule, and rehearsed
      whole by `check-update.ps1`: an old copy replaced itself with a new
      one and came back as it; an altered archive and an altered feed were
      each refused. Once 0.3.0 was out, a copy with the real key took the
      published update from GitHub and became it. **Never yet from one
      published version to the next**, which cannot be until a second
      release with a feed exists: see "Not verified")
- [x] "The original app" for the Electron app, in the app, the core and
      the README, and the licence, as on the Mac

From the Mac's 0.5.0 and 0.5.2 (built 2026-12-02, in 0.3.2):

- [x] Underline: Ctrl+U, Format ▸ Underline, and in the menu on selected
      text; kept through HTML and Markdown by the core (tests, and the
      key through a real text box in no window)
- [x] Toggle heading 1 to 3, in the slash menu and under Turn Into
      (tests; chosen from the slash menu with real keys in no window)
- [x] The slash menu: a block found by its other names, and every row
      reachable (it scrolls with the selection and the wheel, a thumb is
      drawn while rows are out of sight). **The wheel has not been turned
      over it by a real mouse.**
- [x] The sidebar arranged by dragging (the rules in tests; two drags by
      a real mouse in `check-input.ps1`: a page into a section, and a page
      between two rows)
- [x] The GitHub board: File ▸ GitHub Issues, connecting with a code,
      choosing repositories, issues as cards in GitHub's columns, a card's
      title, description, labels and comments changed on GitHub, a new
      issue filed, a duplicate named. **Built and tested against a
      scripted GitHub only** (the core's own tests, and the app's with a
      transport that answers from a script). The real GitHub has been
      asked for one thing, a sign-in code, by a packaged build
      (`check-github.ps1`). **Nobody has signed in from the Windows app,
      so no issue of a real repository has ever been on its board**: see
      "Not verified".

From the Mac's 0.5.3 (built 2026-12-02, in 0.3.3):

- [x] Panes arranged by dragging: a pane by the grip at the start of its
      row of tabs, a tab by itself, let go on a side of a pane, on the
      side of a group of panes, or in the middle of a pane to join its
      tabs; the half it would take tinted; what would change nothing
      refused (the Mac's tests of the tree and of the zones, carried
      over; the views laid out in no window, with what Windows says of a
      drag made by hand; and **by a real mouse in `check-input.ps1`**: a
      tab to the side of a board's pane, a pane by its grip across the
      bottom of two others, a pane onto itself, a pane into another, and
      typing in the pane that was moved. The tint was photographed while
      a drag was held, in dark and in light, by `look-panes.ps1`)
- [x] Split Left and Split Up in a tab's menu (tested by choosing them
      in the menu as built; **no real right-click has opened that menu
      in a check**)
- [x] A pane among others always has its row of tabs, for the grip
- [x] A divider's least: 12 %, or a quarter of what the two panes beside
      it have between them (tests)

Not brought over from 0.5.3, on purpose: the watch on the mouse button
and "a drop the window lost track of" (Windows says when a drag is over:
see Decisions), `--snapshot`'s two new pictures (`look-panes.ps1` here),
and the anchor view its window check finds a window's panes by.

From the Mac's 0.5.4 (built 2026-12-11, in 0.5.4, the first Windows
version to carry the Mac's number):

- [x] Every emoji can be chosen: the panel a note's icon is chosen from,
      and a callout's, holds Unicode's whole list in its nine groups,
      under headings, with a button that jumps to each; a word typed
      finds one by its name or another word for it, and Enter takes the
      first; Down goes into the pictures, the arrow keys move, Enter or
      Space chooses; what was chosen lately comes first, then what the
      old panels offered, as Suggested (the Mac's tests of the catalog,
      of the panel and of the editor, carried over, with the panel laid
      out in no window; `check-shell.ps1` and `check-editor.ps1` in the
      real window by automation; **typing in the field, Enter, the arrow
      keys and a click on a picture by a real keyboard and mouse**, in
      `check-input.ps1`; looked at in dark and in light,
      `look-emoji.ps1`)
- [x] Skin tones: a menu in the panel, remembered; every tone of one
      picture, and every pairing of two, on a right-click (here shown in
      the panel itself: see Decisions). **The menu has been opened by
      automation and never by a mouse, and no real right-click has been
      made on a picture**: "expand" stands in for it.
- [x] Insert Emoji… in the menu on text, in a code block too, and
      Emoji… in the Format menu; it goes where the click was, or over
      what was selected (tests; **a real right-click, both ways**, in
      `check-input.ps1`)
- [x] An emoji this PC has no picture for is left out (the rule in
      tests; what it comes to on this PC measured: see "Found on
      Windows". **Never run on Windows 10, or on any font but this
      PC's**)
- [x] The list is the core's, and Unicode's licence notice goes with
      the app (`check-disc.ps1` reads it on the disc)

Not brought over from 0.5.4, on purpose: `Workspace.iconPanel` and
`chooseIcon(for:in:)`, which are there for the Mac's window check, which
cannot press a button (here a check presses the note's icon by
automation, and the note's view holds its own panel); the menu of a
picture's tones (shown in the panel: see Decisions); `--snapshot`'s two
new pictures (`look-emoji.ps1` here); `tools/emoji/generate.py` (the
list is made in the Mac's repository); and warming the catalog at start
on another thread (here it takes a twentieth of a second, the library
that draws emoji is not safe on two threads, and the first note drawn
asks for it anyway).

From the Mac's 0.6.0 (built 2026-12-13, in 0.6.0):

- [x] Tables in a note: `/table` and Format ▸ Table ▸ Insert Table; a
      cell's text with every mark; Tab, Shift+Tab, Enter and the arrow
      keys; the table menu, in the menu bar and on a right-click in a
      cell; a column's edge dragged; the two buttons that add a row and
      a column; a table wider than the page scrolled sideways; a table
      copied alone as cells for a spreadsheet (the Mac's tests of the
      model, the keys, the menu and the view, carried over, with real
      views in no window; `check-editor.ps1` in the real window by
      automation; **a real click in a cell, typing, Tab, Shift+Tab, Tab
      past the last cell and Enter**, in `check-input.ps1`; looked at in
      dark and in light. **A column's edge has not been dragged by a
      mouse, the sideways scroll has not been turned, and the menu has
      not been brought up by a right-click in a cell**)
- [x] Word, Excel and CSV files imported, with Markdown and HTML, and
      tables in HTML and Markdown in and out (the core's own tests,
      which are the Mac's and pass here; a CSV file through the system's
      dialog and out again as a Markdown table, `check-transfer.ps1`.
      **No Word or Excel file but those the core's tests make has been
      read**)
- [x] Files dropped on the sidebar are imported where they are let go
      (where they land, in tests of the rule; what the sidebar does with
      a drag of files, by calling what the drop calls. **No file has
      been dragged from Explorer**: see "Not verified")
- [x] PDFs kept whole: imported off the thread that draws, with what is
      coming in named at the foot of the sidebar; shown as their own
      pages, to scroll, zoom, select and copy from; the bar (thumbnails,
      the page, the zoom, Find); Edit ▸ Find in PDF…; File ▸ Export PDF…;
      Note ▸ Make a Page of Its Text; search by the words in one; a PDF
      that wants a password, and one that forbids copying (the Mac's
      tests carried over, the PDFs made here; `check-pdf.ps1` in the real
      window by automation, where a PDF was written out byte for byte
      and brought back in; looked at in dark and in light. **Text has
      not been selected on a page by a real mouse, a link has not been
      clicked, and no PDF but those made here has been opened**)
- [x] Whiteboards: a canvas with no edge, panned and zoomed; cards
      holding the real editor, and sticky notes; links to notes; shapes
      in nine colours; arrows that stay joined; a pen; select, move,
      size, line up, group, order, copy, paste, duplicate, a hundred
      steps of undo; the bar and the Whiteboard menu; View's four zooms;
      export as a PDF, its text as text, and as a PNG; search by the
      words on one; a picture or text pasted, and a picture file dropped,
      arriving in a card (the Mac's tests carried over, 195 of them,
      with real views in no window; twelve of its rules broken on
      purpose, eleven caught and the twelfth a guard the framework makes
      for itself; `check-whiteboard.ps1` in the real window by
      automation; **and by a real mouse and keyboard in
      `check-input.ps1`**: a click that selects, a drag that moves with
      the arrow following, Ctrl+Z, a double-click into a card and typing,
      Esc, a letter for a tool, a rectangle dragged out, Delete, a stroke
      of the pen, a note dragged from the sidebar onto the board, the
      wheel, and Ctrl with the wheel. Looked at in dark and in light.
      **Never by a mouse: sizing by a handle, a box dragged round
      things, an arrow drawn from one thing to another, Alt with a drag,
      Space with a drag, the wheel pressed, lining up, a picture file
      dropped. Nobody has used one**)
- [x] The Mac's fix, which this app did not need, and the one thing
      brought over with it (see Decisions)
- [x] The library folded into its database file as the app quits and
      when it is opened: the Mac's, from after its 0.6.0 (the core's
      tests, and the Mac's test of quitting. This app closed its library
      at exit already, so the fault was not here: after File ▸ Exit no
      log file is left beside the fixture's database)

Not brought over from 0.6.0, on purpose: see the end of its Decisions
entry.

From the Mac's 0.8.0 (built 2026-12-22; its mind-map parts are with the
mind map):

- [x] The core's library folder on Windows: a file told from another by
      its number, a working copy that knows the file it lives in, a look
      that judges names as Windows reads them, a rename tried again (see
      "For the Mac repository", 5 to 8. The core's 937 tests pass here,
      1 ignored as on the Mac; 13 of them the Mac ran on Unix alone, and
      9 are new)
- [x] File ▸ Library Location…: where the library is kept, Choose
      Folder…, Show in File Explorer, Stop Using This Folder, the one
      line of state, and the same line at the foot of the sidebar when
      something is wrong, which opens the window (the window made and
      read in no window, 9 tests, its folder dialog stood in for;
      `check-folder.ps1` in the real window by automation, where the
      folder was renamed away and back; looked at, dark and light.
      **Choose Folder… has never brought up the real dialog, and no
      folder was ever chosen by a person**: a trial run can choose no
      folder, and the real app was not run)
- [x] What is in the folder is chosen with care: the table of the
      design, one test for each row and one for each way an answer can
      fail; the question (Add This PC's Notes to It, the default; Use
      That Library; Cancel); a folder of other things given a `Heracles`
      folder; a library never used giving way unasked (the Mac's tests
      of asking and of choosing carried over, 35 and 28 here, on two PCs
      that are two libraries in two throwaway folders of one PC)
- [x] The round: look, take in, write, carry; a file that cannot be
      read, is newer, is another library's, or cannot be joined; a
      service's conflict copy joined and moved to the Recycle Bin, and
      left where there is none; the write turned back three times (the
      Mac's round tests carried over, but for its five of iCloud's
      hidden versions: 23 here; a file really sent to the Recycle Bin
      and taken out again, once, by a test that runs only when asked,
      `HERACLES_TEST_RECYCLE=1`)
- [x] Rounds that start by themselves: the folder watched, a minute's
      tick, five seconds after a change, the app left or brought
      forward, the PC asleep or awake; and the last round as the app
      quits, ten seconds at most (the Mac's 14 timing tests carried
      over, with Windows' own watcher on a real folder, and two of the
      watcher by itself; **the PC was never put to sleep, and the app
      never left for another program by a hand**: what each calls is
      called by the tests)
- [x] Pages changed on both PCs kept twice, a save that names the
      revision it was made from, for a page and a whiteboard; a save
      that failed keeping that revision; a picture and a PDF that arrive
      after their note showing by themselves (the Mac's editor tests
      carried over, but for its three of a mind map, and three more
      here: 16, with real editors, boards and a PDF pane in no window)
- [x] A field writes only what was typed in it: a note's title, a
      task's title, place and notes, a column's name, Rename in the
      sidebar (the Mac's 12 tests of the rule; a test each of the stored
      box, the title in its pane and a task's notes; and `check-shell`
      and `check-boards`, which rename a note, a column and a task as
      before)
- [x] **Twelve of the app's rules were broken on purpose, one at a
      time**, after their tests had passed: a save naming the latest
      revision and not the one it was made from, the editors not handing
      over before a join, a put's mark taken as this PC's own whatever
      file is there, a library used at the last moment replaced all the
      same, the watcher's word of the round's own writing starting
      another round, a stored box handing over its text whenever the
      keyboard leaves, an unreadable file set aside at once, what a join
      stores counted as a change made here, a library never used written
      over by one never used, the file written when nothing is owed, a
      file with no id of its own not joined, and the watcher starting
      rounds while the folder cannot be reached. **Ten were caught at
      once. Two were not**: the fifth, because the test of it had been
      loosened here to allow one round more than the Mac's does, and the
      last, which no test of the Mac's reaches either (how the folder
      stands stops the same loop first). The one test was made as strict
      as the Mac's and the other given a check of its own, and both now
      fail when the rule is broken
- [x] Two real copies of the app on one folder: `check-folder.ps1`, 37
      checks, all seven steps on both copies in under a minute between
      them, both databases whole, the page made as one quit found on
      the other and in its own library afterwards
- [x] How long a round with nothing to do holds the thread that draws,
      with 2,000 pages in 20 sections and 10 lists of 20 tasks (a
      library file of 17 MB): 0.2 ms at best of five rounds and 2.1 ms
      at worst, each round 12 to 22 ms from start to end; the design's
      limit is 20 ms (`LibraryFolderLimitTests`, which runs only when
      asked: `HERACLES_MEASURE=1`. Measured on the debug build of the
      app with the release build of the core, on the ARM64 PC. The
      Mac's other two measurements, of stamping and joining and of
      making the file, are the core's own test, `folder_size.rs`, which
      is ignored unless asked for and was not run here)

Different from the Mac's 0.8.0, on purpose or by what Windows is:

- **A folder that is renamed or moved is not followed.** The Mac keeps a
  bookmark; here the choice is a path (see Decisions). The folder is
  said to be out of reach until it is chosen again.
- **iCloud's hidden versions are not looked for**: Windows has none.
- **A conflict copy on a disk with no Recycle Bin is left where it is**,
  and joined again each round. The Mac's Trash refuses there too, with
  the same result.
- **A PC is named as Windows names it**, so a copy kept is "(from
  STUDY-PC)", in the PC's own spelling.
- **The window is not a sheet**, and is one for the whole app.
- **The path in the window is shown whole**, on as many lines as it
  takes; the Mac cuts it in the middle.
- **A working copy's id belongs to the installation of Windows**, not to
  the hardware (see Decisions).
- **Changes from another PC reach a title that is being read as fast as
  the pane is drawn again**, which is at every change of the library, as
  everything in the window is.

What the Mac's 0.5.0 lists that was here already, having come from here:
columns renamed and moved, a task in a window of its own, New Window,
Format ▸ Divider, Return and Down in a title, the menu on a search
result, an import's errors by name, errors in plain words.

Not brought over, on purpose: `--snapshot` (pictures are
`tools\e2e\capture.ps1` and the `look-*.ps1` scripts here), and the
outline view (see Decisions: the list was kept).

**Mind maps (the Mac's 0.7.0)** are here whole: a map as a kind of note
(File ▸ New Mind Map, the sidebar's New menu and its right-click menus,
its icon), the pane and its bar, the Mind Map menu, the menu opened with
a slash and the right-click menu, typing and the keys, the mouse (a
drag with its landing shown, Alt to copy, a box, moving and zooming),
what a topic carries (a checkbox, markers, labels, a colour, a link, a
picture, a note typed with the page's editor), relationships,
boundaries and summaries, the seven shapes and the five looks in light
and dark, the outline, Find in Mind Map, folding, a branch shown alone,
a map made of a page and a page of a map, pasted text and blocks as
topics, a note dragged from the sidebar, XMind, FreeMind and OPML files
brought in (a file of several sheets as a section), a map written out
as a PDF, a picture, OPML and Markdown, and undo and redo of all of it.
Where it differs from the Mac is in Decisions ("Claude's calls about
mind maps"). Not brought over, on purpose: its `--snapshot` and its
self-test.

## Spike findings

Filled in by the first plan's spikes. The later plans read these.

### Many rich-text boxes

Run 2026-11-22 on the ARM64 dev machine (Release build, .NET 10, 200 %
scaling, a 1200 by 800 window). Each block was one paragraph of about 200
characters in three runs. "Open" is from the start of building the page to
the first idle moment after it was drawn. Medians of three runs.

| Page | Open | Private memory at open | Frames in a 3 s scroll |
|---|---|---|---|
| 100 rich-text boxes, spelling on | 2.2 s | 167 MB | 325 |
| 500 rich-text boxes, spelling on | 9.9 s | 480 MB | 185 |
| 500 rich-text boxes, spelling off | 1.5 s | 242 MB | 275 |
| 2000 rich-text boxes, spelling on | 43.6 s | 1680 MB | 85 |
| 500 static text blocks | 0.34 s | 86 MB | 278 |
| 2000 static text blocks | 0.99 s | 120 MB | 157 |
| 500 blocks: 40 text boxes, the rest static, spelling off | 0.46 s | 100 MB | 280 |
| 500 blocks: 40 text boxes, the rest static, spelling on | 1.3 s | 128 MB | 259 |
| 2000 blocks: 40 text boxes, the rest static, spelling off | 1.1 s | 139 MB | 159 |
| (an empty window) | 0.13 s | 52 MB | |

**Decision: windowed.** A `RichTextBox` for every block fails the target
(at 500 blocks: open within 0.5 s, 250 MB, 120 frames) by a factor of
twenty with spelling on and three with it off. The editor gives a text box
only to blocks near the viewport and draws the rest as static text.

What the editor-views plan must take from this:

- A `RichTextBox` costs about 3 ms and 0.4 MB to create and lay out. A
  `TextBlock` with the same runs costs about 0.6 ms and 0.07 MB.
- **Spell-checking is most of the cost**: about 17 ms and 0.5 MB more per
  box. Even 40 boxes with spelling on push a 500-block page to 1.3 s. Turn
  spelling on for the block being typed in, not for every box.
- With about two screens of text boxes (40) and the rest static, a
  500-block note opens in under half a second and a 2000-block one in about
  a second. Scrolling stayed smooth in every windowed case.
- **The two kinds of block must measure the same height.** In the spike
  they did not: the same paragraph was 60 px tall as a `RichTextBox` and
  43 px as a `TextBlock`. Unless that is made equal (line height, padding),
  the page jumps when a block changes from one to the other.
- Beyond a few thousand blocks even static text is slow to lay out all at
  once. That is not a problem to solve now.

Not measured: the cost of swapping blocks between the two kinds while
scrolling, and typing latency in a long note. Memory after scrolling the
whole page was two to seven times the figure at open, but that number
includes garbage not yet collected and says little.

### Offsets and marks

Run 2026-11-22: a scripted program driving a real `RichTextBox` with
`TextCompositionManager.StartComposition` and `EditingCommands`. The block
was one paragraph: plain `ab`, bold `cd`, a line break, italic `e😀f`, a
code run, a link run.

**(a) The mapping works.** A model offset counts UTF-16 units, as on the
Mac. In the paragraph:

- Each UTF-16 unit of a `Run`'s text is one. A `LineBreak` is one (the
  model's `\n`). The edges of elements (`Run`, `Span`, the paragraph) are
  none.
- `PointerAt(offset)` walks the paragraph counting those; at a boundary
  between two runs it returns the end of the earlier run. An offset between
  the two halves of a character outside the basic plane snaps to the
  character's start.
- `OffsetOf(pointer)` is the same walk the other way.
- Checked: every offset round-trips; the caret set at any offset reports
  that offset back; offsets on either side of the line break land on the
  right side of it.

**(b) Decision: diff at the caret.** Three ways of learning what was typed
were run against eleven edits and the Mac editor's rule for the style of
typed text (`RichText.style(before:)`):

| Way | Right | Wrong |
|---|---|---|
| Read the marks back from the runs (a model style carried on each `Run` in an attached property) | 6 | 5 |
| Diff the text by common prefix and suffix | 10 | 1 |
| Diff the text anchored at the caret (what follows the caret is unchanged) | 11 | 0 |

Why reading back fails, each seen in the run:

- Typing at the end of a link extends the link. The model says text typed
  after a link is not linked.
- Typing at the boundary between two runs goes into the **later** run, even
  when the caret was put at the end of the earlier one. The model says the
  earlier style.
- A style the user has just switched on, with nothing selected, exists only
  as the editor's intention. WPF has no public typing attributes to hold it.
- Typing into an empty paragraph makes a `Run` with no attached property.

The plain diff fails where the same letter stands on both sides of the
caret (`cc|cc`): it cannot tell where the new one went. The caret can.

So the editor does what the Mac does with typing attributes, but holds the
typing style itself: on each change it finds the changed range by the diff
anchored at the caret, applies it to the model with the typing style (the
pending style if there is one, else the model's rule), and then, **if the
box shows the text otherwise than the model says, redraws the paragraph's
inlines from the model and puts the caret back.** Run as a handler of
`TextChanged`, two keys at a time, in seven places (the four above, an
empty block, the middle of a run, after a line break): model, box text, box
formatting and caret were right every time, with no exception from changing
the document inside the handler. A redraw was needed for 4 of 11 single
edits; at a run boundary it is needed on every key.

Also seen: an attached property on a `Run` survives typing inside the run
and deleting across runs, so it is usable for other purposes.

Not done here, for the editor-views plan to mind: nothing may be redrawn
while an input method has text in composition (the Mac checks
`hasMarkedText()`); and the caret-anchored diff assumes the caret ends
where the edit ended, which holds for typing, deleting and pasting, and
must be checked for drag-and-drop of text inside a box.

### Colour emoji

Run 2026-11-22. The test: draw `💡 📓 ✅ 🧭` on white, save the picture,
count pixels whose red, green and blue differ by more than 40.

**WPF on .NET 10 draws emoji in one colour.** `TextBlock` and
`RichTextBox`, with Segoe UI Emoji named or found by fallback, at 14, 20
and 32 px: outline glyphs, 0 coloured pixels.

**Finding: colour with a library.** `Emoji.Wpf` 0.3.4 (Sam Hocevar,
https://github.com/samhocevar/emoji.wpf, licence WTFPL) draws the same
text with 5538 coloured pixels, on this ARM64 machine, from .NET 10.

- It restores from nuget.org and builds for `win-arm64` with no warnings.
  The package targets .NET Core 3.1 and .NET Framework 4.0, not current
  .NET; it loads and works all the same. It adds four assemblies, 1.7 MB:
  `Emoji.Wpf.dll`, `Typography.OpenFont.dll`, `Typography.GlyphLayout.dll`,
  `Stfu.dll`. The licences of the two Typography assemblies were not read.
- Drawn in colour, each seen in the saved picture: its own `TextBlock` at
  all three sizes; a standard `Image` given an emoji through the attached
  property `Emoji.Wpf.Image.Source`; a **subclass of the standard
  `RichTextBox`** with an `EmojiInline` placed among ordinary runs, and the
  same after `FlowDocumentExtensions.SubstituteGlyphs`. So the editor's own
  text box class can stay; the library's `RichTextBox` is not needed.
- Where it fits with no cost: sidebar icons, the callout's emoji, the icon
  picker, tab titles, and blocks drawn as static text. All of those are
  pictures or read-only text.
- Where it has a cost: emoji inside a text box being edited. An
  `EmojiInline` is an embedded element, not text: `TextRange.Text` gives a
  space for it, it spans 3 pointer positions, and its real text (1 or 2
  UTF-16 units, more for joined sequences) is in its `Text` property. The
  offset mapping and the text walk would have to count it by that text, and
  the caret, selection and copy around embedded elements were not tried.
  Emoji typed into a box arrive as ordinary text and stay one colour until
  the block is redrawn from the model.

**Decided: colour emoji, with the library** (owner, 2026-11-22). How it is
staged is Claude's suggestion, not contested: the library for icons,
callouts and static text from the start; emoji inside a text box being
edited stay one colour until the editor works, and the inline is tried
there then.

A caution about the spike itself: its per-row pixel counts were taken
before the library had drawn (they read 0 for rows the picture shows in
colour). The figures above are counts over the saved pictures
(`build\spikes\emoji\native.png`, `build\spikes\emoji\lib\library.png`).

### Scheduled toasts

Run 2026-11-22, with a throwaway program under its own identity
(`com.heracles.notes.spike`) so nothing of the real app's was touched.

**Reminders can be handed to Windows by an app with no installer.** A
toast scheduled for 15 s ahead was on screen at its due time with no
process of the program running (seen in a picture of the screen corner:
the banner, under the name "Heracles (spike)", with "Book ferry" and
"Reminder"). Windows then kept it in the notification centre.

What it took:

- One registry key, written by the app at start, no administrator needed:
  `HKCU\Software\Classes\AppUserModelId\<identity>` with `DisplayName`.
  That alone is enough for the banner, for the name shown on it, and for
  the notification centre to keep it. No Start Menu shortcut, no COM
  activator, no package. (An `IconUri` value would give it the app's icon
  in place of the generic one; not tried.)
- `SetCurrentProcessExplicitAppUserModelID(<identity>)` in the process.
- `ToastNotificationManager.CreateToastNotifier(<identity>)`, then
  `AddToSchedule(new ScheduledToastNotification(xml, when))`. The WinRT
  types come with the `net10.0-windows10.0.22621.0` target the app already
  has. `GetScheduledToastNotifications()` lists what is pending, which is
  what `ReminderPlan` needs to compare against; a `Tag` and `Group` on each
  identify it.
- The link scheme: `HKCU\Software\Classes\<scheme>` with `URL Protocol` and
  `shell\open\command` = `"<exe>" "%1"`. Opening a link of that scheme
  started the program with the link as its argument.
- The toast's XML: `<toast activationType="protocol" launch="<link>">`, so
  a click opens the link and needs no code of the app's running.

Things to know:

- Before the identity's first toast, `notifier.Setting` throws "Element not
  found" and the history is empty. After the first one Windows knows the
  app (`Setting` reads `Enabled`) and keeps its toasts. Do not read
  `Setting` to decide whether to schedule.
- Windows makes two keys of its own for the identity
  (`…\Notifications\Settings\<identity>` and
  `…\PushNotifications\Backup\<identity>`). The spike's were deleted
  afterwards along with its own two.
- A banner stays about six seconds, then lives in the notification centre.
  `scenario="reminder"` keeps a banner up until dismissed, but needs a
  button on it; not tried.
- Whether Do Not Disturb was on could not be read. It was evidently off.

How the check was made, since it nearly went wrong twice: a picture of the
screen corner before and during. Take it with the thread made DPI-aware
(`SetThreadDpiAwarenessContext(-4)`) and real pixel coordinates; without
that the picture is of the middle of the screen and shows nothing. UI
Automation did not find the banner at all, by window or by its text.

### Views with no window

Run 2026-11-23, before the editor's views were written: a throwaway
program with real `RichTextBox`es and `TextBlock`s (.NET 10, Segoe UI
15 px, a line height of 24).

**A window off the screen is not a window nobody notices.** Shown at
-20000 with `ShowActivated` off, it does not come forward. But the first
`Focus()` on anything in it makes it the foreground window: the owner's
keystrokes would go to a test. So no test shows a window.

**Views work with no window at all.** A tree of elements measured and
arranged by hand (`Measure`, `Arrange`, `UpdateLayout` on its root) lays
out its text boxes fully:

- `Focus()` returns false and nothing moves, so the editor keeps its own
  record of which text box has the caret (the Mac editor does the same when
  it has no window).
- Text sent with `TextCompositionManager.StartComposition` is typed into the
  box, **after the dispatcher has run its Background work**: a
  `RichTextBox` queues typing. A hundred keys, each followed by that pump,
  took 95 ms (2 s in a shown window, which renders between keys).
- `EditingCommands` (Backspace, the caret moves, select by word) work.
- `TextPointer.GetLineStartPosition(-1, out n)` gives `n == 0` on the first
  line and `GetLineStartPosition(1, out n)` gives `n == 0` on the last;
  `GetCharacterRect` and `GetPositionFromPoint` answer.

**A text box and static text measure alike when their padding matches.**

- A `RichTextBox`'s document keeps a `PagePadding` of 5 at each side.
  Setting it to nothing is undone (set on the document before or after it is
  given to the box, or in `Loaded`); only setting it in `OnApplyTemplate`
  holds. Left at 5, with a `TextBlock` given `Padding` 5 at each side, the
  same paragraph was the same height in both, in 45 of 45 cases: five
  widths from 180 to 720, text that wraps, marks, line breaks, emoji,
  Chinese and Japanese, and one long word. With the paddings unequal, 5 of
  45 differed by a line.
- What that needs: a template for the box that is only its content host
  (a `Border` named `PART_ContentHost`), no border, no padding, no minimum
  height; the paragraph's margin nothing; and the same `LineHeight` with
  `LineStackingStrategy.BlockLineHeight` on both.

**What things cost** (200 of each, made and laid out, no window): a text
box 2.5 ms; static text 0.34 ms; static text with two colour emoji 1.1 ms
(an `EmojiInline` is about 0.4 ms). **The library's own `TextBlock` is
4.5 ms each even with no emoji in it**, slower than a text box. So static
text is a plain `TextBlock` whose runs are split by `EmojiData.MatchOne`,
with an `EmojiInline` only where there is an emoji (`EmojiData.MatchStart`
says cheaply whether a string can hold one).

**Decided from this (Claude's call): one text box, where the caret is.**
The first spike's "text boxes near the viewport" is narrowed to the block
being typed in; every other block is static text. Static text costs a
seventh, shows emoji in colour, and needs no rule about spelling. The cost
is that the first click in a block lands on static text, so the editor
swaps in the text box and puts the caret where the click was.

## Not verified

- **The library folder with anything real (0.8.0).** Everything it has
  done, it has done in throwaway folders on this one PC, on one disk,
  between copies of this one app. Never tried, each for want of the
  thing itself:
  - **A real OneDrive folder**, or any service's: how late its files
    arrive, what it names a conflict copy (the round takes any
    `*.heracles` beside the library file that is this library's), a file
    taken off the disk to save room and brought back when it is read
    (the core reads it as any file: what Windows does if that takes
    long, or cannot be done, has not been seen), and whether OneDrive
    holds the library file in a way that refuses its replacement while
    it sends it (the core tries again for half a second; past that the
    round fails and the window says "can't be reached" until the next).
  - **A second PC**, and so two clocks, two names, two installations of
    Windows, and anything carried from one to the other.
  - **A Mac on the same folder.** The file is the core's on both, and
    the core's tests are the same tests; no file a Mac wrote has been
    read here, and none written here has been read by a Mac.
  - **The folder chosen by a person.** Choose Folder… has never brought
    up the system's dialog: a trial run can choose no folder but the one
    it was started with, and the real app, which can, was not run. The
    window's tests stand in for the dialog. Show in File Explorer has
    never opened anything.
  - **A folder on another disk, a memory stick, or a shared folder on
    another computer**: the file copied in under a dotted name and then
    renamed (the core's tests do this on one disk, by asking for it), a
    disk that numbers its files differently or not at all, a watcher
    that hears nothing (the minute's tick is there for it), and a disk
    with no Recycle Bin (tested with a stand-in that refuses).
  - **Sleep and waking, and the app left for another program**: what
    each calls is called by the tests, and Windows has never called it.
  - **Quitting by signing out or shutting down**, where Windows gives a
    program less than the ten seconds the last round may take.
  - **A working copy put back from a backup, or a data folder copied**,
    on a real PC: the core's tests do both in a temporary folder, which
    is on the disk Windows formats, where a file's index is what this
    relies on.
  - **A path longer than 260 characters**, which the app's own call for
    a file's number allows for and nothing has tried.
  - **The x64 build**, and Windows 10.
  - **A person**: nobody has typed on two PCs.
- **A whiteboard under a person's hand (0.6.0).** A script has used one
  with a real mouse and keyboard (`check-input.ps1`: what is listed
  under "Parity"), and it was looked at in pictures. Nobody has used
  one. Never done by any mouse: a thing sized by a handle; a box
  dragged round several things; an arrow drawn from one thing to
  another, and an arrow's end dragged onto a thing; Alt with a drag, for
  a copy; things seen to line up, and the line that shows it; Space
  with a drag, and a drag with the wheel pressed; the colours' menu; a
  double-click on a link; a picture file dropped from Explorer. Never
  done at all: Copy, Cut and Paste on a board through the real
  clipboard (the tests give each board a clipboard of their own, and no
  check touches the owner's); a screenshot pasted; the same board in
  two windows; touch, a pen, a pinch on a touchpad; any display scaling
  but this PC's; a board with hundreds of things on a screen (one of
  750 was timed with its views laid out and not drawn: "Known faults"
  has the figures).
- **A board written out as a PDF and opened by anything else.** The PDF
  is made by PDFium and has been read back by PDFium, which found its
  page the right size, its words as text and its shapes where they
  should be. **No other reader has opened one**: not Edge, not Acrobat,
  not the Mac's Preview. The picture (PNG) has been read back by
  Windows' own decoder.
- **PDFs from anywhere but here.** Every PDF the app has read was made
  by its own writer, or by hand in the tests (the locked ones). None
  came from a scanner, a browser, Word or a printer driver: odd fonts,
  pages turned on their side, text that runs right to left, forms, and
  files of hundreds of megabytes are all untried. How long a PDF of a
  thousand pages takes to read was not timed here (the Mac's notes time
  its own reader, which is another library).
- **A PDF under a real mouse**: text selected on a page and copied, a
  link clicked, the wheel turned over the pages and over the
  thumbnails, Ctrl+F and Enter in the Find field, a password typed for
  a locked PDF. The methods the mouse calls are tested; the mouse has
  not called them.
- **Word and Excel files from Word and Excel.** The core's tests make
  the files they read. No document a person wrote has been imported.
- **Files dragged from Explorer onto the sidebar.** Where they land is
  tested as a rule, and the sidebar's part by calling what a drop calls.
  No real drag of a file has been made (a check would have to start it
  in Explorer). A PDF dropped there is imported off to the side like
  any other: also only tested.
- **A table under a real mouse**: a column's edge dragged, a wide table
  scrolled sideways, the menu on a right-click in a cell, the two
  buttons clicked. And a table pasted from a real spreadsheet or a web
  page through the real clipboard.
- **PDFium on anything but this PC**: the x64 library has run under
  emulation only, like everything x64 here, and neither has run on
  Windows 10. What Defender, or a company's rules, make of an unsigned
  `pdfium.dll` beside an unsigned program has not been seen.
- **A real library taken to the new form (0.6.0).** The core adds what
  PDFs and whiteboards need the first time 0.6.0 opens a library, and a
  version before it will then refuse the library. That has run on test
  libraries only. The owner's own library takes it at the first start
  of 0.6.0. What an older copy then says was seen (2026-12-13): the
  released 0.5.4, started on a library 0.6.0 had opened, shows "this
  library was written by a newer version of Heracles (schema 4, this
  build knows 2)" and opens nothing.
- **The installers of 0.6.0 were not run**: four releases now (see
  below). What is new in the folder an installer carries is
  `pdfium.dll` and `Licenses\PDFium.txt`.
- **The panel of emoji under a person's hand (0.5.4).** A script has
  used it with a real keyboard and mouse (`check-input.ps1`: a
  right-click on text, quick and held, Insert Emoji…, a word typed in
  the field, Enter, the arrow keys, a click on a picture, Escape, a
  click elsewhere), and it was looked at in pictures. Nobody has used it.
  The wheel was turned over the pictures once, by a script's real mouse
  on the dev build: they scroll, the panel stays, and the foot names
  what has come under the pointer. **Where Windows' "Scroll inactive
  windows when hovering over them" is switched off** (it is on unless
  somebody turned it off), the wheel goes to the window behind, which
  takes the panel away: reasoned from how the panel is sent away
  (`PanelPopup`), not seen.
  Never done by any mouse: the bar that
  scrolls the pictures, the menu of skin tones opened and a tone clicked, a
  right-click on a picture, a button that jumps to a group, Remove, the
  callout's button, the panel opened near the bottom or the right edge
  of the screen (Windows moves a popup that would not fit; where it
  ends up was not looked at), and the window moved or resized while it
  is up (it should go away). Never done at all: the menu key on a
  picture; a second window of the app, each with a panel; a screen
  reader reading it; an input method typing in its field; any display
  scaling but this PC's.
- **Which emoji an older Windows is offered.** The font is asked, so a
  PC whose font has fewer pictures should be offered fewer, and Windows
  10's emoji font is of another design altogether. It has only run on
  this PC (Windows 11, build 26300). The x64 build asks the same font
  through the same code, under emulation here.
- **A real right-click at a person's pace.** The script makes one that
  lets go at once and one that holds for 130 ms, and the menu comes up
  for both, each by its own way (see "Found on Windows"). A hand is
  somewhere between, or slower.
- **A library with thousands of notes at first start.** The catalog is
  worked out once, when the first note with an emoji is drawn (some
  fifty milliseconds here, after the library that draws emoji has
  loaded, which it did at start before this version too). Not measured
  on a slow PC.
- **Panes dragged by a person (0.3.3).** A real mouse has dragged them,
  but a script's: `check-input.ps1` moves the pointer in thirty even
  steps and lets go after a third of a second. Nobody has done it by
  hand. Not done by any mouse: a pane or a tab let go on a particular
  tab of another row (a tab onto a tab was, as before); a drop on the
  upper or the left side; arrangements deeper than three panes (the
  tree's tests go to twenty, turning every way); a drag let go outside
  the window, or over another program; a tab or a pane dragged to a
  second window of the app, which should be refused (the rule is
  tested); a drag begun while a note is being typed in; the picture
  under the pointer while dragging (Windows' own, a plain "move"); a
  divider in a row of eight or more; a tab's menu opened by a right
  click for Split Left and Split Up; and any display scaling but this
  PC's 200 %.
- **The installers of 0.3.3 were not run**, like 0.3.2's and for the same
  reason (`check-installer.ps1` refuses on a PC where Heracles is
  installed). `tools\installer\Heracles.iss` is unchanged since 0.3.1.
  **Nor were those of 0.5.4**: three releases now. What is new in the
  folder an installer carries is one file in a folder of its own
  (`Licenses\Unicode.txt`), and the script takes the folder whole.
- **The GitHub board after a sign-in (0.3.2). This is the big one.**
  Signing in needs a person at github.com, with the owner's account, and
  no session has one. So from the Windows app nobody has ever: typed the
  code and seen the board connect; chosen repositories; seen a real
  issue as a card; moved a card and seen the status change on GitHub;
  changed a title, a label, a comment or a description there; filed an
  issue; named a duplicate; signed out. All of it is tested against a
  scripted GitHub, in two layers: the core's own tests (the Mac's, which
  pass here) and the app's (`GitHubTests`, `GitHubViewTests`), whose
  transport answers from a script. The Mac app, with the same core and
  the same registered app, has been connected for real; the Windows
  shell around that core has not. In particular, never run:
  - A real sign-in kept in Windows' credentials. `CredentialTokenStore`
    itself has run against the real store, once (2026-12-02, the opt-in
    test `CredentialTokenStoreTests`, `HERACLES_TEST_CREDENTIALS=1`): a
    made-up sign-in of the real one's size, under a name of the test's
    own, was kept, read back, replaced, found by a second reader and
    removed, and nothing was left behind. The app doing it with what
    GitHub issues has not happened. (A generic credential holds 2,560
    bytes; a sign-in comes to a few hundred.)
  - A token renewed after its eight hours, and a sign-in that has run
    out after its six months.
  - `HttpGitHubTransport` beyond the one request `check-github.ps1`
    makes (for a sign-in code): no request to `api.github.com` has been
    sent by it, no redirect followed, no rate limit met.
  - The repositories page opened in the browser, and the code copied to
    the clipboard ("Copy Code and Open GitHub" is never pressed by a
    check: the clipboard is the owner's).
  - A card dragged between the GitHub board's columns by a mouse, and
    the board with a few hundred issues on it.
  **The first thing for the owner to try**: File ▸ GitHub Issues,
  Connect, type the code, choose one repository of no importance, and
  move one issue to another column and back.
- **The slash menu under a real mouse**: the wheel over it, a click on a
  row after it has scrolled. Its arithmetic is tested; the keys were
  typed into a real text box in no window.
- **The sidebar's drags beyond two.** `check-input.ps1` dragged a page
  onto a section and a page between two rows, with a real mouse. A
  notebook among the notebooks, a row under Favorites, the list
  scrolling by itself under a drag, and the refusals (into itself, into
  a to-do list) are tested as rules and were not dragged.
- **A real library taken to the new form.** The step that adds the
  GitHub tables has run on test libraries only (the fixture, and the
  core's tests). The owner's own library takes it the first time 0.3.2
  starts. It adds tables and changes no row of what is there; the core
  keeps no copy of the library before it. What an older copy then says
  was seen (2026-12-02): the released 0.3.1, started on a library 0.3.2
  had opened, shows "this library was written by a newer version of
  Heracles (schema 2, this build knows 1)" and opens nothing.
- The x64 build has only run under emulation, on the ARM64 dev machine
  (where the x64 package passes all five automation checks). It has never
  run on x64 hardware.
- Windows 10. Everything so far ran on Windows 11.
- A PC with nothing installed. The packages are self-contained and have
  only been started on the machine that built them.
- **A download.** The files of a release are byte for byte the packages
  that were checked (GitHub's digests match `SHA256SUMS`), but nobody has
  downloaded one from the release page and started the app from it. What
  Windows says to this app when it comes from the web (the release notes
  say "More info", then "Run anyway") has not been seen; nor what it says
  to an `.iso` from the web when it is double-clicked (the notes say it may
  ask whether to open the file, which is from memory of other downloads,
  not from this one).
- **A hand opening the disc.** The image was mounted by a script, as a
  drive, and the app was started from it (`check-disc.ps1`). Nobody has
  double-clicked the `.iso`, dragged the `Heracles` folder out in File
  Explorer and ejected the disc. Not known: whether the copy File Explorer
  makes keeps the files read-only, as they are on a disc. The app writes
  nothing beside itself, so that would only matter to someone deleting the
  folder.
- **Clicking a reminder.** The toast spike proved the two halves apart: the
  banner appears, and opening a link of the app's scheme starts the app
  with that link. A click on the banner itself was not made: UI Automation
  could not find the banner, and a real click on the owner's desktop was
  not taken. The owner should click one by hand when reminders are built.
- **The app making itself known to Windows.** Reminders are built
  (2026-11-23), and every part is tested: the plan, the scheduler against
  a made-up list, the toast's XML, the registry keys under a key of the
  test's own, and `ToastCenter` against Windows' real list under a test
  identity (opt-in: `HERACLES_TEST_TOASTS=1`, run once, passed). What has
  never run is the app doing it for itself, since that happens only on the
  real library and the app has only ever been started on fixtures: the
  dozen lines of `App.RegisterWithWindows`, the scheme key under the real
  `HKCU\Software\Classes`, a toast under the identity
  `com.heracles.notes.native`, one arriving, and one being clicked. **The
  first start on the real library is the first time any of it runs.** A
  failure there is caught and logged (`windows: … could not be
  registered`), and the app goes on without reminders. To see it work:
  start the app, give a task a reminder two minutes ahead, close the app,
  wait, and click the banner.
- Reminders with Do Not Disturb on, and on Windows 10.
- **A person using it.** On 2026-11-23 the app was used for a minute with
  a real mouse and keyboard, by `tools\e2e\check-input.ps1` (23 checks, on
  a fixture): a click on a sidebar row; a click into a paragraph and
  typing; Enter for a new block; `# ` making a heading as it is typed; the
  slash menu, by typing `/task` and Enter; Enter on an empty task leaving
  the list; Backspace in an empty block; Ctrl+Z; the Up arrow into the
  block above; Ctrl+K, a name and Enter in Quick Open; a click on a card's
  box; a card dragged onto a card and onto a column; a click on a card to
  open its task; a title typed over and kept on Enter; two subtasks typed
  one after the other; Esc closing the task window; a divider dragged; a
  tab dragged to another pane. That run found one real fault (a dragged
  card or tab was carried as plain text, and a text box it was dropped on
  typed that text into itself), which is fixed. **It is a script, and it
  did only those things.** What follows is still untried.
- **Under a real hand, never yet tried**: the context menus (sidebar rows,
  tabs, a card, a column's header, a comment, a block, selected text;
  the menu on a note's text has since been brought up by a script's real
  right-click, in 0.5.4, which is how it was found not to come up);
  Ctrl-click to open beside; the block handle appearing under the pointer,
  its grip dragging a block, and a column's grip; a drag selecting text
  within a block; whole blocks selected by dragging; the link panel; the
  calendars in a task (a date was only ever set by "Set a date", which
  chooses today); editing a comment (its prompt); tabbing through the task
  window; the keyboard shortcuts other than Ctrl+K and Ctrl+Z; scrolling a
  long note; spell-checking.
- **The system clipboard** (Ctrl+C, Ctrl+X, Ctrl+V). No check touches it,
  on purpose: it is the owner's. Copy and paste are tested through the
  data object the clipboard would carry.
- **Files dropped from Explorer** onto a note. The method the drop calls is
  tested; the drop is not.
- Typing through a real input method (composition, candidate windows). The
  real keys sent were plain ones.
- Deleting a note for good while it is open in two windows, through the
  window. The model and workspace tests cover it; the only way to it in the
  window is a context menu.
- Light mode was looked at once (`look-editor.ps1`, 2026-11-23, with
  `--theme-light`): the window and a note of every kind of block read
  properly. Windows itself was in dark mode; the app following a change of
  Windows' own setting while it runs has not been seen.
- A window saved on a second display that is then unplugged.
- A picture from the real web. The fetching is tested against a server on
  this machine (`EditorCoordinatorTests`, over plain HTTP on the loopback
  address): a picture, a page that is not one, one that says it is too
  big, one sent with "not found", and a place that does not answer. HTTPS,
  redirects and a slow server were not tried.
- **A real Electron library.** The import has only ever been given the
  small library in `app/Heracles.Tests/Fixtures` and the ones the core's
  own tests make. The owner's own (`%APPDATA%\Heracles\heracles.sqlite`, if
  the Electron app was used on this PC) is imported the first time the
  native app starts on the real library, which has not happened yet. The
  core copies the old file to `backups\` first and only ever reads it, and
  both the core's tests and `check-legacy.ps1` check that it is byte for
  byte as it was afterwards. The design also asks that the folder be
  confirmed against a machine that has run the Electron build (Electron
  names it `heracles`; Windows file names ignore case): not done.
- **An update from one published version to the next.** It cannot be tried
  until there are two releases with a feed, and 0.3.0 is the first. Two
  things stand in for it. The rehearsal (`check-update.ps1`, 31 checks,
  passed on both packages): an old copy replaced by a new one through the
  app's own windows and its own Exit, and the two refusals, with nothing
  real in it. And, once 0.3.0 was out, `check-published-update.ps1` (11
  checks, passed on both): a copy with the real key in it read the
  published feed, took the published archive from GitHub over HTTPS and
  became 0.3.0, file for file. **In that one only the old copy's version
  was made up** (its own assembly compiled again as 0.0.9; the rest of it
  was the 0.3.0 package). So what is left unproved is narrow: a copy that
  really is an older release, with whatever else then differs between
  the two. **That has now been done, once** (2026-11-25, 0.3.1):
  `check-published-update.ps1 -From 0.3.0`, on both processors, with the
  released 0.3.0 package as the old copy, unchanged. It was offered 0.3.1
  with its notes, fetched the archive from GitHub, installed it through
  its own window and its own Exit, and came back as 0.3.1, file for file
  (11 checks each). What that still is not: a copy on somebody's PC, on
  its real library, with the daily look making the offer. The copy ran on
  a test library, on this machine, and was told which feed to read (the
  real one).
- **Updates under a hand.** Nobody has clicked Check for Updates, read the
  window, or pressed Install and Restart. The rehearsal does all three by
  automation. Skip This Version, Remind Me Later and Cancel during a
  download are covered by tests of what they decide, and were not pressed
  in a window at all.
- **Text typed in the moment before an update installs.** The install
  quits the app through its ordinary Exit, which saves every editor first,
  and the rehearsal takes that path (unlike the Mac's, which stops its
  copies with a signal). But nothing was being typed when it did.
- **A copy that cannot replace itself**: run from the disc, or from a
  folder Windows keeps it from changing. It is meant to say so in the
  update window and offer nothing to install (`UpdateInstaller.WhyNotHere`,
  tested for a folder at the top of a drive and for one that is not
  there). Not seen in a window, and not tried from a real disc.
- **What Windows says about the new version when it arrives by itself.**
  The first copy of the app comes from the web and Windows asks before
  running it. An update is fetched by the app, not by a browser, so the
  files should carry no mark of the web and nothing should be asked. On
  this machine nothing was (the rehearsal's copies came back by
  themselves), but those archives came from this machine. Defender, or a
  company's rules, may think otherwise of a program that replaces itself.
- Updates on Windows 10, on x64 hardware (the x64 rehearsal ran under
  emulation), behind a proxy, and on a slow or broken connection. A
  download that stalls is given up after a minute with nothing kept,
  which a test covers only for a download that never starts.
- **The icon on a reminder.** The identity now names the picture
  (`IconUri`), tested against a registry key of the test's own. No
  reminder of the app's has been seen, with or without it.
- **The icon as Windows shows it**: in File Explorer, on the taskbar, in
  Alt-Tab, at each of its ten sizes. It was looked at as the script draws
  it (every size, on white and on black) and in the title bars of the
  app's windows.
- **The way back from a lost update key.** There is none in the app, and
  none was tried. See "Decisions".
- **The installer under a hand** (0.3.1). Every run of it was silent, by
  `check-installer.ps1`: its pages were never looked at, the folder page
  and the desktop-shortcut box were never used, and "Launch Heracles" at
  the end was never ticked. It has run on this PC only (the x64 one under
  emulation), never on Windows 10, and never as a file from the web: what
  SmartScreen says to an unsigned installer has not been seen.
- **An installed copy taking a real update.** The check replaces the
  installed folder itself, by the two renames the updater makes, and then
  sees that Windows still knows the copy and can remove it. The updater
  doing that to an installed copy has not been watched; its swap is the
  same code whatever put the folder there.
- **An install over an older installed version.** There is no older
  installer yet. The script empties a folder that holds Heracles before
  installing; that line has only run on a folder it had just filled.
- **Uninstalling a copy that had made itself known to Windows.** A run
  on a test library registers no link scheme and no reminder identity,
  so the check plants both, pointing at the installed copy, and sees
  them removed (and does that only where the account has none of its
  own; where it has, it sees them left alone). **On this PC the account
  has both, from a real copy, so only "left alone" was ever seen: the
  script lines that remove them (`RemoveRegistrations` in
  `Heracles.iss`) have never run.** They would run on a PC whose only
  copy is an installed one, at its uninstall.

- **A mind map under a person's hand (0.7.0).** Scripts have used one:
  `check-mindmap.ps1` by automation, and `check-input.ps1` with a real
  click, Tab, Enter, Delete, Ctrl+Z, a double-click into a title, Esc,
  the slash menu, a topic dragged onto another, a note dragged from the
  sidebar, and Ctrl with the wheel. Its pictures were looked at in every
  shape and look, light and dark. Nobody, and no script, has: dragged a
  topic between two others and watched the gap marked, drawn a
  relationship with the mouse, drawn a box, dragged a picture file in
  from Explorer, pasted from another program (the tests use a clipboard
  of their own), typed with an input method, chosen a marker from the
  panel or a picture from the file dialog, right-clicked, used a touch
  screen or a pen, or opened a map of thousands of topics (the Mac's
  limit test was not ported: how a large map draws and drags here is
  not measured). A file saved by XMind itself was not tried, only one
  written by the checks in the form XMind writes. The PDF was read back
  by PDFium only. `check-disc.ps1` gained a check of the seeded map and
  was not run, and no package or x64 build was made with mind maps.
  Windows going from light to dark with a map open was not watched.
  Of the Mac's 314 tests of a map's views, 87 were written here (the
  keys, typing, the pointer, the menu, a note, the views, the clipboard
  and drops, the coordinator, the window, export); its tests of the
  model were all ported.

## Known faults

Found and not yet fixed. Each is small; none loses data.

- The sidebar has no keyboard navigation of its own beyond the list's
  (no left and right to fold and unfold).
- **A whiteboard's colours do not follow Windows going from light to
  dark while the board is open** (the paper, the cards, the shapes):
  each view draws in the colours there were when it was last drawn.
  They are right when the board is next opened, or the thing next
  changed.
- **A whiteboard written out as a PDF is large for what it holds**: each
  font its text is in goes into the file whole, a megabyte or so apiece.
  Emoji in it, and text in the big fonts of East Asian scripts, are
  outlines and cannot be selected. Nothing in a PDF is cut off where
  the board cuts it off (a table wider than its card runs on).
- A whiteboard has no scroll bars, the wheel moves it across only with
  Shift held, and a sideways swipe on a touchpad does nothing. Touch
  and a pen are taken as a mouse.
- Nothing comes up on a right-click on a whiteboard: order, grouping
  and an arrow's heads are in the Whiteboard menu.
- The pointer does not change over a selected thing's handles.
- A card on a whiteboard has no shadow, and emoji in the card being
  typed in are outlines, as in a page.
- How big a whiteboard can grow before it drags is not known for a
  screen. With its views laid out and not drawn, one of 200 cards, 50
  arrows and 500 strokes (385 KB) opened in 1.2 s, was written in 17 ms
  and kept by the core in 3, and a step of a drag and a letter typed in
  a card each took about a millisecond (built for release, this PC:
  `WhiteboardLimitTests`).
- A locked PDF's password is asked for every time the PDF is opened,
  and kept nowhere. Nothing of a PDF can be printed from the app.
- While a whiteboard is in the pane with the keyboard, Ctrl+D copies
  what is selected on it, and the note itself is duplicated from the
  Note menu only. As on the Mac.
- A page made of a PDF's text is named for the PDF with " (text)" after
  it, and has a paragraph for each of the PDF's pages: the core's
  doing, on the Mac too.
- A `file://` picture URL written with two slashes before a drive
  (`file://C:/x.png`) is read as naming another machine and the picture is
  left as written, not imported.
- `tools\e2e\capture.ps1` still looks for Windows Security dialog windows,
  which Toolbox needed and Heracles does not. Harmless.
- **Emoji in the block being typed in are drawn in one colour**, as
  outlines, and in colour again when the caret leaves. This was the plan
  (a text box counts characters, and a colour emoji is not one); the
  library's inline has still to be tried inside the text box. **From
  0.5.4 it is the first thing anyone sees after choosing an emoji for
  the text**: it lands as an outline beside the caret. The release
  notes say so. It is the next thing worth doing about emoji.
- **A few emoji are not offered though Windows has them**, because the
  library that draws emoji draws nothing for them: a kiss, and a couple
  with a heart, between a woman and a man, two women or two men, and
  the kiss and the couple that name nobody in two skin tones. One that
  is already in a note (typed with Windows' own panel, or on the Mac) is
  drawn as its parts, in one colour. Before 0.5.4 it was drawn as
  nothing at all. See "Found on Windows".
- An emoji newer than this PC's font (Emoji 18.0's nine, on this one)
  and the flag of Sark are not offered, on purpose. In a note that has
  one, from a newer system, it is a box or two letters, as any text is
  that the font does not know.
- In the panel a family is drawn smaller than the emoji around it:
  Windows draws one wider than an emoji, and it is fitted to its place.
- Nothing on a picture shows that it comes in skin tones until it is
  pointed at (the foot then says "right-click for skin tones"), and a
  screen reader is told only that it can be expanded.
- The panel finds an emoji by English words only, as on the Mac.
- A letter can no longer be made a note's icon, as on the Mac: the field
  that took one is a search now. A note that has a letter keeps it.
- The panel of emoji does not follow the window: moved or resized, the
  window takes it away.
- Text copied from an app that offers only RTF is pasted as plain text.
  The Mac converts RTF first.
- Text cannot be dragged out of or into a block's text. (Picture files can
  be dropped on the page.)
- The block handle's grip cannot be reached by the keyboard or by UI
  Automation, so the block menu is the mouse's only. Its commands are also
  in the Format menu, except Duplicate, Delete and Copy Link to Block.
- A numbered list begun by typing `+1. ` is not a list here and is on the
  Mac (see "Current state", stage 3).
- Emoji in a card's title, a label or a comment are drawn in one colour,
  as they are in the sidebar's titles and in tabs.
- What is typed in a box for something new (a card, a label, a comment)
  and not handed over is dropped when the board or the task window goes.
  The Mac does the same.
- A task window is not reopened when the app starts again.
- The summary of an import names a note that had to be adjusted by its id,
  not by its title (the core's words; the Mac shows the same).
- A reminder can be set for a time already past. It is kept on the task and
  never scheduled. (The Mac allows the same.)
- The title and icon stand over the editor's column by fixed margins, so
  they sit a few pixels off it when the scroll bar shows.
- An update is the whole app each time (61 MB for ARM64, 66 for x64), and
  while it installs there are three copies of the app on the disc: some
  550 MB, for a few seconds. (No delta updates, as on the Mac.)
- A daily look that fails says nothing in the app: the reason is in the
  log (`updates: stopped: ...`). One asked for from the menu says why.
- When an install cannot go through once the app has quit (something has
  one of its files open, the folder cannot be changed), the app as it was
  is started again and says nothing. The log has the reason, and the next
  daily look offers the update again.
- Release notes in the update window show a link as its words, and it
  cannot be followed. (On purpose: nothing in a feed is more than words.)
- The offer made by the daily look opens without taking the keyboard, so
  that typing in a note is not interrupted. It may therefore open behind
  another program's window, and wait there to be seen.
- Reminders already handed to Windows stay with Windows when the app is
  uninstalled: they still appear at their times, and clicking one then
  opens nothing. (The uninstaller cannot take them back; only the app
  can, and it is gone.)
- The installer does not offer to remove the library, and the
  uninstaller leaves it (`%APPDATA%\Heracles`) and the log
  (`%LOCALAPPDATA%\Heracles`) where they are. On purpose, and said
  nowhere in the uninstaller's own window.
- **A library folder that is renamed or moved is not followed** (0.8.0):
  the window says it cannot be reached, for good, until it is chosen
  again where it now is. The Mac follows it by a bookmark.
- **While another program holds the folder's library file for itself for
  more than half a second, a round fails**, and the foot of the sidebar
  says "The folder can't be reached" until the next round, a minute
  later at most, though the folder is there. Nothing is lost by it.
- **A PDF whose file is missing says it "hasn't arrived from the folder
  yet" whenever a folder is in use**, even one whose file was lost on
  this PC and is in no folder. As on the Mac.
- **A conflict copy in a folder on a disk with no Recycle Bin is taken in
  again at every round**, a whole check of a library file each time,
  for as long as it is there. Nothing changes by it; removing the copy
  by hand ends it.
- **The first line of the Library Location window is a text box**, so
  that the path can be selected: a screen reader reads it as one to type
  in, which it is not.

- A mind map's PDF draws its titles as outlines, so it is larger than
  one of text alone, and a reader marks a word it found where the text
  that is not drawn lies, which is the font's plain weight and a little
  off under a bold title.
- A floating topic keeps its place when the map's shape changes, and
  can then lie over another topic. A branch shown alone that takes the
  map's shape has its children on both sides. Both as on the Mac.
- Only the first 400 topics of a map, in the order they are laid out,
  are told to a screen reader one by one.

## Current state (update in every commit)

**Fetch before anything else, on every machine: `git fetch origin`, then
`git status`.** This repository is worked on from more than one machine.
On 2026-11-25 a session on the Windows PC built a whole release on a
checkout that was one commit behind GitHub, where the licence commit
below, made on the Mac two days before, was waiting. It found out when its
push was refused, rebased its two commits onto that one, and had to
package and check everything again, since the build number is the commit
count. The status a session is shown when it starts says nothing of what
is on GitHub.

**0.8.0 (2026-12-22): mind maps and a library folder: the Mac's 0.7.0
and 0.8.0.** On the owner's word (quoted under Decisions). **The latest
release is 0.8.0**:
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.8.0,
the tag `v0.8.0` at commit `5df5ac3`, build 63, with an installer, a disc
image and an update archive for each processor, `update-feed.json` and
`SHA256SUMS`. All of `main` is pushed, this commit included. How the
release went is at the very end of these notes ("0.8.0"). What changed,
all of it in that one commit:

- **The core is the Mac's at `aa2a401`**, merged as the top of this file
  says: mind maps as a kind of note (`doc/mindmap.rs`), XMind, FreeMind
  and OPML files read (`formats/`), and the library folder (`folder.rs`,
  `store/folder/`), with what Windows needed there ("For the Mac
  repository", 5 to 8: three of the Mac's own tests failed here until a
  file had a number on Windows). Two changes of form, the fifth and the
  sixth: **a library that 0.8.0 has opened is refused by any earlier
  version**, as at 0.6.0.
- **Mind maps** (`app\Heracles\MindMap`, `MainWindow.MindMap.cs`,
  `Workspaces\Workspace.MindMap.cs`), and the pan, zoom and undo that a
  whiteboard now shares with them (`Support\CanvasViewport.cs`,
  `History.cs`).
- **The library folder** (`app\Heracles\LibraryFolder`), and a field
  that writes only what was typed in it (`Model\FieldText.cs`): a note's
  title, a task's fields, a column's name, Rename in the sidebar. A
  page, a whiteboard and a mind map each save from the revision they
  were made from, and ask again for a picture when files arrive.
- The menus: File ▸ New Mind Map, Library Location…, and Export Mind Map
  as PDF…, as PNG… and as OPML…; Edit ▸ Find in Mind Map…; View ▸ as
  Outline; Note ▸ Make a Mind Map of This Page and Make a Page of This
  Mind Map; a Mind Map menu. **Note ▸ Duplicate now copies the note
  whatever has the keyboard** (see Decisions).
- Checks: `check-mindmap.ps1` (new, 63), `look-mindmap.ps1` (new),
  `check-folder.ps1` (new, 37, two real copies of the app),
  `check-transfer.ps1` (19: three kinds of mind map in, OPML out),
  `check-input.ps1` (79: a mind map under the real mouse and keyboard),
  `check-disc.ps1` (a mind map shown from the disc).
- `VERSION` is 0.8.0. The README, release notes for 0.8.0, these notes.

How it was checked before that commit, all on the ARM64 dev PC, on the
two halves joined:

- 937 Rust tests in 42 programs (1 more is ignored, as on the Mac: it
  measures a library's size) and 1,846 app tests pass, with no warnings.
  4 more of the app's are skipped unless asked for: the two from before,
  and two of the library folder's, one that times how long a round
  holds the thread that draws (0.2 to 2.1 ms against a limit of 20, with
  2,000 pages) and one that sends a file to the real Recycle Bin and
  takes it out again; each was run by hand and passed. 396 of the app's
  are new: mind maps 244, the library folder 152.
- Twelve rules of the library folder were broken on purpose, one each:
  ten were caught at once, and the tests of the other two (a round's own
  writing starts no round; the watcher starts none while the folder is
  out of reach) were made to notice.
- On the dev build, against the fixture, by automation: `check-shell`
  35, `check-editor` 27, `check-boards` 39, `check-transfer` 19,
  `check-legacy` 20, `check-pdf` 32, `check-whiteboard` 41,
  `check-mindmap` 63, `check-folder` 37.
- **`check-input` 79, with the real mouse and keyboard.**
- **Looked at**: a mind map as it opens, a title being typed, a note
  open, every shape each in another look, a branch alone, the outline
  and Find, dark and light (`look-mindmap.ps1`, twenty-four pictures and
  four sheets of them);
  and four of the Library Location window and of the line at the foot
  of the sidebar, where looking put two things right (a row of buttons
  and a path, each cut short at the window's edge).
- What the checks found that the tests had not, all mended: the app
  died opening its first map; a map read its own save back in over a
  topic just made; a title being typed lost its caret when automation
  gave it the keyboard; a held Tab or Enter made a topic at every
  repeat; a map's PDF read a letter to a line.
- Not done: see "Not verified" (nobody has made a mind map by hand; no
  file saved by XMind itself; no real OneDrive folder, no second PC, no
  Mac on the same folder; Choose Folder… has never opened the real
  dialog; the installers were not run).

**0.6.0 (2026-12-13): tables, PDFs kept whole, whiteboards, and Word,
Excel and CSV files imported: the Mac's 0.6.0.** On the owner's word
(quoted under Decisions). **The release before 0.8.0 was 0.6.0**:
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.6.0,
the tag `v0.6.0` at commit `4cd6d9a`, build 61, with an installer, a disc
image and an update archive for each processor, `update-feed.json` and
`SHA256SUMS`. All of `main` is pushed, this commit included. How the
release went is at the very end of these notes ("0.6.0"). What changed,
all of it in that one commit:

- **The core is the Mac's at `05fea4b`**, merged as the top of this file
  says: tables in HTML and Markdown, `core/src/formats` (Word, Excel,
  CSV), `store/files.rs` (a PDF kept whole, and its words), whiteboards
  as a kind of note, and two changes of form. **A library that 0.6.0
  has opened is refused by any earlier version**, as at 0.3.2. That
  commit is three past the Mac's 0.6.0: it has the Mac's fix to the
  database file, which is in no release of the Mac's yet and was taken
  because it is small and also mends a run that ended badly (see
  "Parity").
- **Tables** (`Editor\*Table*`, and through the editor's other files).
- **Imports**: the dialog offers what the core reads, files dropped on
  the sidebar land where they are let go, a PDF comes in off the thread
  that draws.
- **PDFs** (`app\Heracles\Pdf`, `Workspace.Pdf.cs`), on PDFium: **a new
  dependency, and Claude's call** (see Decisions).
- **Whiteboards** (`app\Heracles\Whiteboard`, `Workspace.Whiteboard.cs`),
  and the editor taught to live in a card (`EditorSetting.Card`).
- **The sidebar chooses a row when the button comes up** (see "Found on
  Windows").
- The menus: File ▸ New Whiteboard, Export PDF…, Export Whiteboard as
  PDF… and as PNG…; Edit ▸ Find in PDF…, and Undo and Redo for a board;
  Note ▸ Make a Page of Its Text; Format ▸ Table; a Whiteboard menu;
  View's four zooms.
- `tools\build.ps1`: a package must hold `pdfium.dll` and
  `Licenses\PDFium.txt`.
- Checks: `check-pdf.ps1` (new, 32), `check-whiteboard.ps1` (new, 41),
  `look-whiteboard.ps1` (new), `check-editor.ps1` (27, a table),
  `check-transfer.ps1` (13, a CSV file), `check-disc.ps1` (26, a PDF and
  a whiteboard from the disc), `check-input.ps1` (65: a whiteboard and
  a table under the real mouse and keyboard), and `ui.ps1` gained
  `wheel`, and `dragto` a place to begin from.
- `VERSION` is 0.6.0. The README, release notes for 0.6.0, these notes.

How it was checked before this commit, all on the ARM64 dev PC:

- 574 Rust tests and 1,450 app tests pass (2 more are skipped unless
  asked for, as before), with no warnings. 455 of the app's are new:
  tables 88, PDFs 60 or so, whiteboards 195, the rest the sidebar, the
  imports and the editor in a card. Twelve rules of the whiteboard were
  broken on purpose, one each, after its tests had passed at their
  first run: eleven were caught, and the twelfth is a guard the
  framework already makes.
- On the dev build, against the fixture, by automation: `check-shell`
  35, `check-editor` 27, `check-boards` 39, `check-transfer` 13,
  `check-legacy` 20, `check-pdf` 32, `check-whiteboard` 41.
- **`check-input` 65, with the real mouse and keyboard** (run four times
  that day, about three minutes each, on the test window). Its first run
  on a whiteboard found the sidebar's fault; two more failures were the
  check's own (see "Found on Windows").
- **Looked at** (`look-whiteboard.ps1`, dark and light, twelve pictures):
  a whiteboard, one with a thing selected, the colours' menu, a PDF, a
  PDF with its thumbnails and a word found, and a table. One thing was
  put right by looking: the bar's rectangle was drawn as an oval.
- Not done: see "Not verified" (nobody has used a whiteboard; no PDF or
  Word file from anywhere else; no other reader has opened a PDF this
  app wrote; the installers were not run).

**0.5.4 (2026-12-11): every emoji, the Mac's 0.5.4, and from now on the
Mac's version number.** On the owner's word (quoted under Decisions, with
what he answered when asked which number). **The release before 0.6.0
was 0.5.4**:
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.5.4,
the tag `v0.5.4` at commit `2492ed4`, build 59, with an installer, a disc
image and an update archive for each processor, `update-feed.json` and
`SHA256SUMS`. All of `main` is pushed, this commit included. How the
release went is at the very end of these notes ("0.5.4"). What changed:

- **The core is the Mac's at `a5fb61d`**: `core/src/emoji/` (Unicode's
  list, its licence notice, and finding an emoji in the list),
  `core/tests/emoji.rs`, one line of `lib.rs`. Copied, no merge. The
  library is not touched: no change of form, and 0.3.3 opens what 0.5.4
  wrote.
- **The panel** (`app\Heracles\Emoji`, three files): what this PC can
  offer of the list, the panel itself, and what it remembers. It takes
  the place of `Notes\IconPicker.cs`, which is gone.
- **In the editor**: Insert Emoji… in the menu on text (in code too),
  Format ▸ Emoji…, a callout's icon from the panel, and a note's text
  drawing in colour what the panel offers (`EditorTheme.Inlines` finds
  emoji by the core's list now).
- **A right-click on a block that is not being typed in brings its menu
  up** (`BlockEditorView.Mouse.cs`): it did not, before.
- `tools\build.ps1`: rustup's folder is rewritten in the DLL as cargo's
  is (see "Dev machine": the build of that morning named the profile
  folder), and the package must hold `Licenses\Unicode.txt`.
- `tools\update-signing.ps1`: the update archive's files are named by
  the script, with forward slashes. This came in a commit of its own,
  after the first try at packaging stopped on it (see "Found on
  Windows": the app's folder has a folder in it for the first time).
- Checks: `check-shell.ps1` (35, the icon by the panel), `check-editor.ps1`
  (20), `check-input.ps1` (41: eight new, with real right-clicks),
  `check-disc.ps1` (23), `look-emoji.ps1` (new), and `ui.ps1 click`
  gained `-Slow`, `-ToX` and `-ToY`.
- `VERSION` is 0.5.4. The README, release notes for 0.5.4, these notes.

How it was checked before this commit, all on the ARM64 dev PC:

- 350 Rust tests (18 of them the list's own) and 995 app tests pass, 88
  of them new; 2 are skipped unless asked for, as before. No warnings.
  Eight rules of the catalog and the panel were broken on purpose, one
  each, after their tests had passed at the first run: eight tests
  failed, one each.
- On the dev build, against the fixture: `check-shell` 35, `check-editor`
  20, `check-boards` 39, `check-transfer` 10, `check-legacy` 20, and
  **`check-input` 41, with the real mouse and keyboard** (run four
  times that day: twice it stopped at the first right-click, which is
  how the missing menu was found and then how its second cause was;
  once the check itself clicked the wrong place).
- **Looked at** (`look-emoji.ps1`, dark and light, sixteen pictures): the
  panel for an icon, a word typed with a skin tone chosen, one picture's
  tones, the flags, the panel for the text, and the emoji typed. One
  fault was found by looking: the menu of skin tones showed its chosen
  hand cut off once its list had been open.
- Not done: see "Not verified" (nobody has used the panel; no Windows
  but this one; the installers were not run).

**0.3.3 (2026-12-02, later the same day as 0.3.2): panes arranged by
dragging, the Mac's 0.5.3.** On the owner's word (quoted under
Decisions). **The latest release was then 0.3.3**:
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.3.3,
the tag `v0.3.3` at commit `4c27b8d`, build 56, with an installer, a disc
image and an update archive for each processor, `update-feed.json` and
`SHA256SUMS`. All of `main` is pushed, this commit included. How the
release went is at the very end of these notes ("0.3.3"). What changed,
all of it in the app (the core is untouched: the Mac's 0.5.3 changed
nothing in it):

- **The tree takes a drop** (`Workspaces\PaneTree.cs`): `PaneDrag` (a tab
  or a pane), `PaneDropPlace` (among a pane's tabs, or beside a pane or a
  split on a side), `Accepts`, `Dropped`, `Groups`, and
  `PaneSplit.Resized` for a divider. The Mac's, line for line.
- **Where a point in a pane leads** (`PaneDropZones.cs`), and the window's
  part: the drag in flight and the place under it (`Workspace`).
- **The views** (`PaneDropViews.cs`, `PaneLeafView.cs`, `PaneNodeView.cs`):
  what lies over a note to take a drop, the grip at the start of a row of
  tabs, the tint, the row of tabs taking a pane as well as a tab, Split
  Left and Split Up in a tab's menu, a row of tabs for an empty pane that
  has neighbours.
- **A divider's least** is 12 %, or a quarter of what the two panes
  beside it have. `PaneHost.Shares`, which spread a shortfall over the
  whole row and gave up at nine panes, is gone.
- Checks: six more in `check-input.ps1` (33 now), `look-panes.ps1` (new:
  pictures of a held drag), `ui.ps1 dragto -Hold`.
- The README, release notes for 0.3.3, and these notes.

How it was checked before this commit, all on the ARM64 dev PC:

- 332 Rust tests (the core is as it was) and 909 app tests pass, 51 more
  than before; 2 are skipped unless asked for, as before. **Five whole
  runs: three passed, and two each failed one test that reads the clock,
  a different one each time, in a run reported as seven minutes long.**
  That is this PC's clock being stepped (see "Found on Windows", where
  it is now explained), not the change: neither test touches panes, and
  both passed in the runs on either side.
- On the dev build, against the fixture: `check-shell` 32, `check-editor`
  15, `check-boards` 39, `check-transfer` 10, `check-legacy` 20, and
  **`check-input` 33, with the real mouse and keyboard**: a tab dragged
  to the right edge of a board's pane got a pane of its own there; that
  pane, picked up by its grip and let go on the last of another pane's
  lower edge, went across the bottom of both the others; let go on
  itself it stayed; it then took a click and typing, and the board
  beside it a click; and a pane let go in the middle of another joined
  its tabs and closed.
- **Looked at** (`look-panes.ps1`, dark and light, eight pictures): the
  grips, the lower half of three panes tinted while one was held there,
  the two-over-one it made, and a whole pane tinted while one was held
  over its middle.
- Not done: see "Not verified" (nobody has dragged a pane by hand; the
  installers were not run).

**0.3.2 (2026-12-02): what the Mac gained in its 0.5.0 and 0.5.2, and
the update offer that would not stop.** On the owner's word (quoted
under Decisions). **Released as 0.3.2**:
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.3.2,
the tag `v0.3.2` at commit `0a57a0b`, build 54, with an installer, a disc
image and an update archive for each processor, `update-feed.json` and
`SHA256SUMS`. All of `main` is pushed, this commit included. How the
release went is at the very end of these notes ("0.3.2"). What changed:

- **The core is the Mac's at `9551e24`**, merged as described at the top
  of this file. It brings the GitHub board (`core/src/github`,
  `store/github.rs`, three test files and their `support`), underline,
  and schema 2: **a library that 0.3.2 has opened is refused by any
  earlier version.**
- **The GitHub board**: `app\Heracles\GitHub` (eight files), File ▸
  GitHub Issues, the board in a pane, what is on GitHub about a card in
  the task window, `tools\github-config.json` and the line in `package`
  that writes `Heracles.github.json`, `publish.ps1` refusing a package
  without it.
- **The sidebar arranged by dragging**: `Sidebar\SidebarDrop.cs` and the
  dragging in `SidebarView`.
- **In the editor**: underline (Ctrl+U, Format ▸ Underline, the menu on
  selected text); Toggle heading 1 to 3; the slash menu finds a block by
  its other names and shows all sixteen of its rows.
- **The update offer** (`UpdateAnnouncements.Decide`, `UpdateCenter`): a
  build that is fetched and waiting for the app to quit is not offered
  again by the daily look.
- Checks: `tools\e2e\check-github.ps1` (new, 17), a drag section in
  `check-input.ps1` (27 now), one more check in `check-disc.ps1` (22).
- The README (a GitHub section, with what goes where), release notes for
  0.3.2, and these notes.

How it was checked before this commit, all on the ARM64 dev PC:

- 332 Rust tests and 858 app tests pass (2 more are skipped unless asked
  for: the toast one, and the new one on Windows' credentials, which was
  asked for once and passed).
- On the dev build, against the fixture: `check-shell` 32, `check-editor`
  15, `check-boards` 39, `check-transfer` 10, `check-legacy` 20, and
  **`check-input` 27, with the real mouse and keyboard**, the two sidebar
  drags among them.
- On a trial ARM64 package made from the working tree: `check-disc` 22,
  `check-shell -Exe` 32, and `check-github` 17, in which **the packaged
  app asked the real GitHub for a sign-in code with the Client ID it
  carries, through its own networking, and was given one**. Nobody
  signed in (see "Not verified": everything after that is tested against
  a scripted GitHub only).
- The released 0.3.1, started on a library 0.3.2 had opened, refuses it
  in plain words.
- **`check-installer.ps1` can no longer run on this PC**: Heracles is
  installed here for the account since 2026-11-25 (the owner's own
  copy), and the check refuses, as it is meant to, since it would
  install over that copy and then remove it. `tools\installer\Heracles.iss`
  is unchanged since 0.3.1, whose installers passed the check on both
  processors. **So the installers of 0.3.2 are compiled, scanned and put
  on the discs, and have not been run.** To get the check back: give the
  script a twin of the installer with an id, a name and folders of its
  own (the id is not enough: the Start menu shortcut and
  `%LOCALAPPDATA%\Heracles\uninstall` are shared too), or run it in
  another account.

**0.3.1 (2026-11-25, later the same day as 0.3.0): the same app, with an
installer.** On the owner's word, given in a Toolbox session for both
apps (quoted under Decisions): every release is to carry an installer
for each processor beside the disc image, and one was to be released at
once. It is a new version and not files added to 0.3.0's release: the
disc image changes, and the app gains one thing that installed copies
need. (The session believed this repository's releases to be immutable,
as Toolbox's are. GitHub says they are not: `immutable` is false on every
one. The script's care about drafts costs nothing either way.) The
release (the latest until 0.3.2):
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.3.1,
the tag `v0.3.1` at commit `26a618d`, build 52, with an installer, a disc
image and an update archive for each processor, `update-feed.json` and
`SHA256SUMS`. What changed:

- `tools\installer\Heracles.iss` and the installer step in `tools\build.ps1
  package` (Inno Setup 7.1.1, installed on the PC that day, per user).
  The package step now makes three things for a processor:
  `Heracles-<version>-win-<arch>-setup.exe`, the `.iso`, which holds that
  installer beside the `Heracles` folder and a README that names it
  first, and the `.zip` as before.
- `Support/InstalledCopy.cs`, called once at start: the one change to the
  app. Eight tests.
- `tools\publish.ps1` requires, checks and sends the installers, and its
  install text is rewritten around them.
- `tools\e2e\check-installer.ps1` (new), `check-disc.ps1` (the disc's new
  contents), and `check-published-update.ps1 -From <version>`, which
  takes an earlier release's package as it was handed out for the old
  copy, where it otherwise compiles the current one under an old number.
- The README, release notes for 0.3.1, and these notes (Decisions,
  "Found on Windows", "Not verified", "Known faults").

How it was checked, and how the release went, is at the very end of
these notes ("0.3.1: the installer"). **What is below, from "As of
2026-11-25", was written for 0.3.0 and is still true of the app**, which
0.3.1 does not change.

**License, 2026-11-23, on the owner's word and pushed** (commit `4946a75`,
made on the Mac from a fresh clone, so the tests were not run for it):
`LICENSE` is proprietary (see Conventions) and the README's License
section says so. Up to `6132977` the repository carried the MIT license.
No code changed in that commit.

As of 2026-11-25, on `main`. `main` on GitHub was replaced on 2026-11-22
(commit `9b56acf`, a force-push on the owner's word): the Electron app and
its history are no longer there. Any other clone of this repository must
`git fetch origin` and `git reset --hard origin/main` before it is used,
and must never push its old history. 0.2.0 and 0.2.1 were released on
2026-11-23. **The latest release is 0.3.0** (2026-11-25, on the owner's
word: "this version needs feature parity and testing, with a new release
pushed to git hub".
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.3.0,
the tag `v0.3.0` at commit `01edb61`, build 50, with a disc image and an
update archive for each processor, `update-feed.json` and `SHA256SUMS`).
How the release went is under "Since stage 7" at the end. **All of `main`
is pushed, this commit included.** What is committed after that stays
local until he says push: `git log origin/main..HEAD` lists it.

**What 0.3.0 is: the Mac app's last sixteen commits, brought across.** The
Mac repository was read from `5dd0252`, which this app was built against,
to `91076bf`, its 0.4.0. It had gained four things, and this app now has
them:

- **An icon.** The Mac's own, a notebook page with a heading, a checklist
  and lines of text, drawn for Windows from the same layers: on the
  program, its windows, the taskbar and its reminders.
- **Updates over the air.** The app looks for a new version once a day and
  from Help ▸ Check for Updates…, shows what changed, and installs it when
  the user agrees, after every editor has saved. It takes an update only
  if the feed that announces it was signed with the update key, and the
  archive is the one that feed describes. The Mac does this with Sparkle;
  here it is the app's own code, for the reasons under "Decisions". **From
  0.3.0 on nobody has to download a disc image again; 0.2.1 and earlier
  have no updater and cannot be told.**
- **"The original app"** where the app, the core and the README said
  "Electron", and the copy an import makes named
  `heracles-original-<time>.sqlite`.
- **The licence**: proprietary, as the Mac's. The repository has carried
  it since 2026-11-23 (above); 0.3.0 is the first release under it.

And three things found on the way, each fixed with a test that fails
without the fix: the pipe a second copy hands over through was made a
moment after the name was taken (see "Found on Windows"); the harness
would have driven the owner's own copy of the app, had one been open; and
the copy that installs an update took its command line at its word.

**Where 0.3.0 stands.** From a clean build: no warnings, 203 Rust tests,
763 .NET tests and one skipped on purpose (155 of them new: 148 of
updates, 6 of the icon on reminders, 1 of the hand-over), 116 scripted
checks of the real window by automation (`check-shell.ps1` 32,
`check-editor.ps1` 15, `check-boards.ps1` 39, `check-transfer.ps1` 10,
`check-legacy.ps1` 20), 19 of a packaged disc (`check-disc.ps1`), 31 of a
whole update (`check-update.ps1`), 23 by a real mouse and keyboard
(`check-input.ps1`), and, once it was out, 11 of the published update
taken from GitHub (`check-published-update.ps1`). The checks were run
against the packages that were released: the disc, the update and the
published update on both, the window checks and real input on the ARM64
one, and `check-shell.ps1` on the x64 one too (under emulation, as
everything of x64 is here). Every rule an update rests on was broken on
purpose
once (ten of them: the feed's signature, the archive's checksum, files
landing outside the folder, a feed from the command line, an older
build offered, somebody's folder removed, the three guards on the copy
that installs, and a look that failed counted as the day's), and each
time a test failed.

**What that does not say** is under "Not verified". The entries that
matter most are the ones 0.2 already had (nobody has used the app; it has
never run on the real library) and one that is new: **no copy has yet
updated itself from one published version to the next**, because 0.3.0 is
the first that can. The rehearsal stands in for it, and so does a copy
that took the published 0.3.0 from GitHub with only its own version made
up. The first real update is the one to whatever is released after
0.3.0.

**What is left, and it is the owner's**:

1. **Keep a copy of the update key, before anything else.** It is in this
   account's Windows credentials on this PC and nowhere else. Run
   `tools\update-key.ps1 -Export <a file outside the repository>`, put
   what the file holds into a password manager, and delete the file. If
   the key is lost (the account goes, Windows is put in again), no copy
   of 0.3.0 or later can ever be updated: everyone downloads by hand
   again, as before. Nobody but the owner can do this: a session must
   never write the private key anywhere, and has not.
2. *Use it.* Put 0.3.0 on this PC from its disc image, into
   `%LOCALAPPDATA%\Programs`, and start it on the real library. That first
   start imports a library of the original app if one is there, shows the
   summary, and registers the app's links and reminders with Windows. Ten
   minutes of typing, dragging blocks by their handles, right-clicking
   things, copying and pasting. Give a task a reminder two minutes ahead,
   close the app, and click the banner when it comes. Choose Help ▸ Check
   for Updates…: it should say that Heracles is up to date. What goes
   wrong goes in "Known faults", or gets fixed, and what is fixed is the
   next release, **which that copy should then offer by itself**.
3. *The next release*, when he says so. A version that has a release is
   taken (the script refuses it): change `VERSION`, write
   `docs\release-notes\<version>.md` (it is what the update window shows),
   commit, and push on his word. Then, from the commit that was pushed:
   `tools\build.ps1 core package -Arch x64`, then `tools\build.ps1 core
   package` (this machine's last, so the bindings match its DLL), then
   `tools\build.ps1 feed` (it needs both packages and the update key, and
   refuses a build number that is not higher than the published one).
   Check them: `tools\e2e\check-disc.ps1`, `tools\e2e\check-installer.ps1`
   and `tools\e2e\check-update.ps1`
   for each processor (`-Arch x64` for the other). Then
   `tools\publish.ps1 -DryRun`, and when that reads right,
   `tools\publish.ps1`, which ends by reading the feed back from where
   installed copies read it. Then `tools\e2e\check-published-update.ps1`,
   for each processor: a copy with the real key takes what was just
   published (and with `-From <the version before>`, while that
   version's folder is still in `build\release`, the copy is that
   release itself). The packages must be built from the very
   commit that is pushed (the build number is the commit count, and the
   script refuses any other), so a commit made after packaging means
   packaging again, and the feed again.

Nothing else is planned. The design's "out of scope" list, and "Known
faults" above, are what a next session would choose from.

What follows this paragraph, down to "What follows is the record", is the
head of these notes as it stood at 0.2.1, kept for what it says of the
disc image and of the app as a whole.

**Before 0.3.0, the latest release was 0.2.1, handed out as disc images** (2026-11-23, on
the owner's word: "the next release as an iso".
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.2.1,
the tag `v0.2.1` at commit `2444eeb`, build 46, with
`Heracles-0.2.1-win-arm64.iso`, `Heracles-0.2.1-win-x64.iso` and
`SHA256SUMS`). The app is 0.2.0's, unchanged: no file
under `app/` or `core/` differs but the version. What changed is the
package. `tools\build.ps1 package` makes
`Heracles-<version>-win-<arch>.iso` where it made a zip: the app in a
folder named `Heracles` and a `README.txt`, on a disc named
`Heracles <version>`. The step reads the image back, by mounting it, and
refuses it if any file differs from what went in (seen to say so for a
file changed, missing, added, or spelled in another case), and it now
searches the whole image, not three files of it, for this machine's
profile folder. `tools\e2e\check-disc.ps1` opens the image as a drive and
starts the app from the disc (16 checks; given the ARM64 disc under the
x64 name, three of them fail, as they should). `tools\publish.ps1` sends
the `.iso` files, and its install text is rewritten for a disc. How the
release went is under "Stage 7" at the end.

**Where things stood at 0.2.1: the app built and released, all seven
stages of the design done.** 0.2.0 came first (2026-11-23:
https://github.com/tacticalbadger/Heracles-Windows/releases/tag/v0.2.0,
the tag `v0.2.0` at commit `4fd1a3d`, build 44, with zips for ARM64 and
x64), and is still there. The app
does what the Mac app does: one process per library, any number of
windows, a sidebar, panes and tabs, Quick Open; a native block editor with
the Mac editor's behaviour (every kind of block, Markdown as it is typed,
the slash menu, marks and links, the editor's own undo, copy and paste,
pictures, and saving that loses nothing on close or quit); boards with
columns and cards, a window for each task with everything the Mac's task
has, and reminders handed to Windows; files imported and a note exported
from the File menu; and a library left by the Electron app brought across
at the first start, with a summary. Every line of the parity list is
ticked. From a clean build at the end: no warnings, 203 Rust tests, 608
.NET tests and one skipped on purpose (it talks to Windows' notification
platform: `HERACLES_TEST_TOASTS=1` runs it), 114 scripted checks of the
real window by automation (`check-shell.ps1` 30, `check-editor.ps1` 15,
`check-boards.ps1` 39, `check-transfer.ps1` 10, `check-legacy.ps1` 20), 16
of a packaged disc (`check-disc.ps1`) and 23 by a real mouse and keyboard
(`check-input.ps1`). Both packages were built, each was started and
checked, and they are the files of the release: see "Stage 7" at the end.

**What that did not say**, and still does not, is under "Not verified",
and three entries matter. The releases change none of them: each was
made, on the owner's word, before any of the three was tried. No person
has used the app yet. A script used it for a minute with
a real mouse and keyboard (`check-input.ps1`: typing, keys, clicks and
drags, and it found a fault no test could have), but it did only what it
was written to do: the block handle, the context menus, selecting with the
mouse and the clipboard are among what is still untried. The app has never
yet made itself known to Windows (its link scheme, its reminders), because
it does that only on the real library and has only ever been started on
fixtures: the first start on the real library is the first time that runs.
And that same first start is when a real Electron library, if there is
one, is imported for the first time: only made-up ones have been.

What follows is the record, stage by stage, as each was finished. Read it
for how a thing was done; some of it describes the app as it was then.

**Stage 2 (model and shell) is built: the app can be browsed.** One process
per library; any number of windows on one model; a sidebar (favorites,
notebooks with their trees, archive, trash, search); panes with tabs,
splits within splits and draggable dividers; Quick Open; the icon picker
with colour emoji; the note actions and menus; the layout of every window
remembered. A note's content is shown as plain text that cannot be changed:
the editor is stage 3 and 4. A todo list says its board is still to come.
Verified from a clean build by 139 .NET tests, 203 Rust tests, and the 30
checks of `tools\e2e\check-shell.ps1`, which were also run against both
packaged builds (`win-arm64`, and `win-x64` under emulation). What follows
below is the record of stages 0 and 1.

- The history was restarted. The first commit is the Mac repository's tree
  at `5dd0252`, unchanged; the second removes what Windows does not use and
  adds these notes, the README, the design and the first plan.
- **The core is ready for Windows.** `cargo test --locked`: 203 tests, all
  passing (the Mac's 195, with the one that failed here fixed, plus 8 new).
  Two changes, both listed under "For the Mac repository": `file://`
  picture URLs, and a task patch that C# can express.
- **There is an app, and it does one thing.** `tools\build.ps1` builds the
  core, generates the C# bindings and builds `Heracles.exe`. The window
  opens the library and says how many notes it holds (`LibraryStatus`), or
  says why it could not be opened (`StartupError`). Paths come from
  `AppPaths` (`HERACLES_DATA_DIR`, `HERACLES_LOG_PATH` override them). The
  log's first line is `Heracles <version> (build <n>)`, then
  `library: opened, <n> notes` or `library: could not be opened: <reason>`.
- Verified: 203 Rust tests and 14 .NET tests pass (`tools\build.ps1 test`).
  The .NET tests go through the bindings: records, optionals, the clear
  flags, bytes, errors by case, the change feed, the feed arriving on the
  thread that wrote, a library folder with spaces and non-ASCII letters, a
  file where the folder should be. The app was started once on a scratch
  library and its log read. A core build started from Git Bash (an emulated
  x64 shell) still put an ARM64 DLL in the ARM64 slot.
- A bundle of the old history is beside this checkout on the dev machine
  (`..\Heracles-Windows-old-history.bundle`), for the owner to keep or
  delete. The old history must never be pushed again. GitHub keeps the old
  commits reachable by hash for some time; GitHub Support removes them on
  request.
- **Nothing has been released.** There is no GitHub Release and no
  `publish.ps1`: the app only opens a library and counts its notes. The
  first release is 0.2.0, when the app is usable (stage 7 of the design).

- **The harness works** (`tools\e2e`). Checked through it: the window's
  `LibraryStatus` reads `1 note` on a new fixture; pointed at a file where
  the folder should be, the window shows `StartupError` with the reason
  ("file error: Cannot create a file when that file already exists") and
  keeps running; `make-fixture.ps1` refuses while that instance is up.

- **Packages build for both processors.** `tools\build.ps1 core package`
  and `tools\build.ps1 core package -Arch x64` give self-contained zips of
  about 60 MB each and `SHA256SUMS` under `build\release`. The x64 core
  cross-compiles from ARM64 with the installed tools (the bundled SQLite
  included) and needs nothing extra. Each packaged build was started on the
  fixture and its window read (`1 note`), the x64 one under emulation, and
  the headers of `Heracles.exe` and `heracles_core.dll` in each package name
  the right processor. Neither package names the build machine's profile
  folder (the package step checks). After packaging for x64, run
  `tools\build.ps1 core` once more so the bindings match this machine's DLL.
  There is no `publish.ps1` yet: nothing is released until the app does
  something.

- **Spike 1 of 4 is done** (see "Spike findings"): a text box for every
  block is far too slow, so the editor gives text boxes only to blocks near
  the viewport, and spell-checks only the block being typed in.

- **Spike 2 of 4 is done**: model offsets map onto a `RichTextBox` both
  ways, and the editor learns what was typed by a diff anchored at the
  caret, holding the typing style itself and redrawing a block's text where
  WPF chose another style.

- **Spike 3 of 4 is done**: WPF draws emoji in one colour; the `Emoji.Wpf`
  library draws them in colour, including inside a subclass of the standard
  `RichTextBox`. Whether to take the library is the owner's decision.

- **Spike 4 of 4 is done**: Windows delivers a scheduled reminder for an
  app with no installer, with the app closed, given one registry key the
  app writes itself. Clicking the banner is not verified.

Decided by the owner on 2026-11-22: the earlier account name stays in the
one link in `docs/review-and-native-rewrite.md`, as in the Mac repository.
Do not change it. That decision also kept the name in `LICENSE`; the
owner's decision of 2026-11-23 on the license (see Conventions) replaced
that half, in both repositories.

**Stage 3 (the editor's document model) is built and verified** (2026-11-23):
from a clean build, no warnings, 203 Rust tests and 302 .NET tests pass,
`tools\e2e\check-shell.ps1` passes its 30 checks, and nothing under
`app/Heracles/Editor/` names a `System.Windows` type. Plan:
`docs/superpowers/plans/2026-11-22-windows-stage-3-editor-model.md`.
Reviewed by the session that wrote it; no one else has read it.

- Done, each translated from the Mac with its tests: `JsonValue` and
  `RichText` (Task 1); `Block`, `EditorDocument` read from and written to
  the stored JSON, `BlockIds`, `EditorSelection` (Task 2); the tree and
  every edit that changes a note's shape (Task 3): split, the two deletes,
  indent and outdent, turning a block into another kind, remove, duplicate,
  move (with columns), the Markdown beginnings, paste, selecting whole
  blocks, blocks as plain text, and on `RichText` the inline Markdown marks
  and linking a typed web address.
- 302 .NET tests pass (203 Rust). Of the 117 for Task 3, 97 are the Mac's
  `EditorDocumentTests.swift` test for test (the plan said 98; there are
  97), and 20 are new: finding blocks, and what a C# translation can get
  wrong that Swift cannot (a stale id or offset from a view, a note
  emptied, an id given twice, a copy that shares something with its
  original).
- Where the Windows model differs from the Mac's on purpose: a numbered
  list begins from digits only (the Mac also reads a sign, so `+1. ` makes
  a list there); `Paste` brings a stale range back into the text before
  using it; `Move` takes an id given twice as one block.
- (At the end of stage 3 nothing in the app used the model. Stage 4 put
  the editor on it.)

**Stage 4 (the editor's views) is built and verified** (2026-11-23): from a
clean build, no warnings, 203 Rust tests and 437 .NET tests passed; then,
with the sidebar change below, 438, and both scripted checks of the window
(30 and 15). Reviewed by the session that wrote it, by breaking the code on
purpose where a test had passed at its first run (fourteen breaks over
the stage, thirteen caught; the one that was not is a guard kept against an
order of events WPF was seen to give both ways) and by looking at the
window in dark and in light; no one else has read it. Plan:
`docs/superpowers/plans/2026-11-23-windows-stage-4-editor-views.md`, six
tasks: the theme and the text box; block views on a page; typing, keys,
undo, marks and the slash menu; block actions, the clipboard, pictures and
the mouse; the editor in the app; verify. A fifth spike was run for it
("Views with no window", above), and what it decided is in the plan: one
text box, where the caret is; tests that never show a window, take the
keyboard or touch the clipboard.

- Done (Task 1): `EditorTheme` and `BlockTextBox`, with 37 tests on one
  STA thread and no window (`app/Heracles.Tests/Editor/ViewTestSupport.cs`:
  `Sta.Run`, `Views.Layout`, `Views.Pump`, `Views.Type`). A text box and
  static text of the same block are the same height for fifteen kinds of
  text at five widths. 339 .NET tests pass. Nothing in the app uses either
  yet.
- Done (Task 2): a note is shown on a page. `BlockViews.cs` (a view for
  each kind of block, laid out by hand as the Mac's are: `HandLaidView`
  places things in `MeasureOverride` and arranges them in
  `ArrangeOverride`), `BlockEditorView.cs` (the page: views kept by block
  id from one edit to the next, the block under a point, where a drop would
  land, the selection drawn over whole blocks), and of
  `BlockEditorController.cs` what loads a note and holds the selection.
  **Only the block with the caret has a text box, and giving a block the
  text box moves nothing on the page** (tested for twelve blocks at two
  widths). 600 blocks open in well under the test's three seconds. 354
  .NET tests pass. Tests: `EditorHarness.cs` (the Mac's harness, with no
  window) and `EditorLayoutTests.cs`.
- Done (Task 3): typing, keys, undo, marks, links and the slash menu, in
  `BlockEditorController.Typing.cs` (the Mac's one controller file is two
  here, in the same order). The Mac's `EditorTypingTests`,
  `EditorShortcutTests` and `EditorNavigationTests` pass with real text
  boxes (`EditorTypingTests.cs`, 43 tests with the Windows ones). 397
  .NET tests pass. How it works, for whoever changes it:
  - What was typed is found by `Diff(old, now, caret)` and put into the
    document with `typingStyle`, the marks the editor holds for what is
    typed next. Then, if the box shows the text otherwise than the document
    says, `Restyle` redraws it (`BlockTextBox.Show`) and puts the caret
    back. `TypeInto` types by way of the document, for a line break (which
    a text box would make a paragraph of) and for code's indent.
  - **A text box reports its caret after the text has changed, and for a
    move that moved nothing.** Marks chosen for what is typed next
    (`chosenStyle`: Ctrl+I with nothing selected, or the end of `**bold**`)
    therefore hold until the caret is somewhere else.
  - An edit changes the document where it is; `Edit` clones it first, to
    compare with and to go back to.
  - In a test a key is `harness.Press(Key, ModifierKeys)`: it goes to
    `BlockTextBox.OfferKey` as a key press does, and what the editor leaves
    alone is carried out by the `EditingCommands` command that key is bound
    to.
- Done (Task 4): block actions, the clipboard, pictures and the mouse, in
  `BlockEditorController.Actions.cs` and `BlockEditorView.Mouse.cs`. The
  Mac's `EditorBlockActionTests` and `EditorPasteboardTests` pass
  (`EditorActionTests.cs`, 28 tests with the Windows ones). 425 .NET tests
  pass. For whoever changes it:
  - **Everything the mouse can do is a method that takes a point**
    (`ActivateAt`, `ClickAt`, `ShowHandle`, `BeginGripDrag` /
    `ContinueGripDrag` / `EndGripDrag`, `BeginTextDrag` / `ContinueTextDrag`
    / `EndTextDrag`, `FilesDraggedOver` / `FilesDropped`, `Resize`). The
    tests call those. The mouse handlers only turn events into those calls,
    and **the handlers themselves have never run**: no test moves the mouse.
  - Copy and paste go through `IDataObject` (`CopySelection`,
    `AddCopiedText`, `CutSelection`, `Paste`). Only `PasteFromClipboard`
    and `CopyToClipboard` touch the system's clipboard, and no test calls
    them. Pasting is the editor's wherever the caret is (Ctrl+V, Shift+Insert,
    and the text box's own Paste command are all taken), because a text box
    would only take text. A page copied from a browser arrives wrapped;
    `HtmlFragment` takes the wrapping off before the core converts it.
  - A text copied from a block only as rich text (RTF, no HTML) is pasted as
    plain text. The Mac converts RTF to HTML first; this does not.
- Done (Task 5): **the editor is in the app, and a note can be written.**
  `Notes/EditorCoordinator.cs` (loads a note, saves 300 ms after a change
  with the editor's id as the origin so it never reloads from its own save,
  follows a save made elsewhere unless it holds unsaved typing, keeps
  pictures in the image store and reads them back, opens links by
  `NavigationPolicy`), `NoteDetailView` with the editor in place of the
  read-only text, Edit and Format menus that act on the focused pane's
  editor, and saving before a tab, a pane or a window closes and before the
  app ends (`AppModel.RegisterSaver`, `SaveEverything`). 11 tests against a
  real core (`EditorCoordinatorTests.cs`); 437 .NET tests pass.
  `tools\e2e\check-editor.ps1` passes its 15 checks in the real window and
  `check-shell.ps1` still passes its 30. Pictures in dark and in light were
  looked at, and two faults found by looking were fixed (see "Found on
  Windows": the emoji's colour, the text box's colour).
- Done (Task 6): the stage verified from a clean build, as said above.
  And one fault of stage 2 fixed, because the editor made it constant: a
  save changes a note's date, the core reports the note changed, and the
  sidebar was drawn again from the top at every pause in typing. The
  sidebar now draws its rows again only when they would come out different
  (`SidebarRows.ShowTheSame`), and stays scrolled to where it was when it
  does.

**Stage 5 (boards, task details and reminders) is built and verified**
(2026-11-23): from a clean build, no warnings, 203 Rust tests, 558 .NET
tests and one skipped on purpose, and the three scripted checks of the
window (30, 15 and 39). Reviewed by the session that wrote it, by breaking
rules on purpose where a test had passed at its first run (six, all
caught) and by a read-through that found three things, each then given a
test that failed first: a task deleted or sent to the trash under an open
task window was still written to; a program that only hosts the app would
have been given its links; and the process took an identity it did not
need. No one else has read it. Plan:
`docs/superpowers/plans/2026-11-23-windows-stage-5-boards-and-reminders.md`.

- Done (Task 1): what a board and a task window decide, in classes with no
  view in them, against a real core. `TaskDates` and `ReminderPlan` are the
  Mac's with its seven tests; `Board`, `TaskDetail`, `ReminderScheduler`
  (behind `IReminderCenter`), and the registry keys (written under a key
  that is passed in) are new here. Six rules were broken on purpose, one at
  a time, and each was caught.
- Done (Task 2): the views, and Windows. `BoardView` and `TaskDetailWindow`
  draw `Board` and `TaskDetail` and call them; views are kept by column, by
  card and by subtask from one reload to the next, so a box being typed in
  keeps the keyboard when the board changes under it. `ToastCenter` is
  Windows' own list of scheduled notifications; `App.RegisterWithWindows`
  hands the reminders over at start, on the real library only.
  `check-boards.ps1` passes its 39 checks, and the pictures were looked at
  in dark and in light.
- For whoever changes it:
  - **A board redraws only when the change feed said it changed**
    (`AppModel.BoardVersion`), and a task window the same. Each edit in
    `TaskDetail` also reads the task again itself, so the tests need no
    view.
  - Notes in a task are held by `TaskDetail` while they are typed
    (`TypeNotes`), saved 600 ms after typing pauses and before the window
    moves to another task or closes. `Notes` is what is being typed, or
    else what is stored: drawing it never replaces typing.
  - A subtask made a card becomes the task the window starts from: there is
    no way back up to a task it is no longer under. (The Mac leaves the old
    breadcrumb.)
  - A reminder's identifier is the Mac's
    (`heracles.reminder.<taskId>.<remindAt>`), which is longer than the tag
    Windows knows a toast by. It rides in the toast's own link
    (`ReminderToast`), and is read back out of the toast's content. So is
    the title, which is how a renamed task's reminder is found and made
    again.
  - The scheduler asks Windows nothing while the reminders stand as they
    did when it last handed them all over. The library changes at every
    pause in typing; a reminder almost never does.
  - Tests write their log lines to `%TEMP%\heracles-tests-log`, not into
    the log of the app the owner runs (a module initialiser in
    `TestLibrary.cs`). Before this stage they wrote into the real one.
  - **Every write `TaskDetail` makes asks first whether the task is still
    there and its list out of the trash** (`CanChange`): another window
    may have changed either since this one last looked.
  - The app does not give its process an identity
    (`SetCurrentProcessExplicitAppUserModelID`), though the toast spike
    did. Handing a reminder to Windows does not need it (the opt-in test
    does it from a process that never said who it was), and it parts a
    running app from a taskbar pin made from its program file.
  - Links are registered to the app's own program only: started by a
    host, the path would be the host's.

**Stage 6 (import, export and the Electron library) is built and verified**
(2026-11-23): from a clean build, no warnings, 203 Rust tests, 600 .NET
tests and one skipped on purpose, and the five scripted checks of the
window (114 in all). Reviewed by the session that wrote it, by breaking
rules on purpose where a test had passed at its first run (six, five
caught; the one that was not is a guard the core makes redundant, kept as
on the Mac); no one else has read it. Plan:
`docs/superpowers/plans/2026-11-23-windows-stage-6-import-export.md`.

- Done (Task 1): File > Import (Ctrl+Shift+I) and File > Export as
  Markdown (Ctrl+Shift+E). `Model/Transfer.cs` says which files the dialog
  offers and what an exported note is called; the reading and writing are
  the core's. `check-transfer.ps1` goes through the system's own dialogs.
- Done (Task 2): a library the Electron app left (`heracles.sqlite` in the
  library folder) is brought across before the first window opens, and
  `ImportSummaryWindow` says what came. `check-legacy.ps1` checks the first
  start, the second, and an old library that is not a database.
- For whoever changes it:
  - The import is asked for at every start, and is cheap when there is
    nothing to do: no old file, or a library that already holds notes.
    The core refuses a second import by a mark it keeps in the new
    library, so a library emptied by hand does not fill up again.
  - The core copies the old database through SQLite's backup interface.
    The copy is the same library, not the same bytes.
  - The system's file dialogs are driven by window messages (see "Found on
    Windows"). The Open dialog gives the files back in an order of its own.
  - A note's name in the automation tree (`NoteText:<leaf>`) holds line
    breaks when the note has several blocks, and `ui.ps1 find` then prints
    several lines, of which the helpers read the first. Ask for a block
    by its words (`Get-UiId -Name '…' -Prefix 'Block:'`).

**Since stage 6** (2026-11-23), before packaging:

- Pictures, the last feature on the parity list not ticked. Fetching one
  from the web had been "written and never run"; it is now run, against a
  web server of the test's own on this machine, and two rules broken on
  purpose (the limit on size, and "not found") were each caught once the
  test was made sharp enough to tell. The seeded note "Every kind of block"
  holds a real picture, made in code, beside one that is missing, and
  `look-editor.ps1` shows both.
- The view tests' shared thread takes one test at a time (see "Found on
  Windows"). This was a fault in the tests since stage 4, found when a new
  slow test made it show. 604 .NET tests pass, three runs in a row.
- **A minute of real input**, the first the app has had
  (`tools\e2e\check-input.ps1`, 23 checks). The design asks that each
  mouse path be driven at least once through the harness, and until now
  none had been. At its first run 20 of 23 passed: typing, Enter, Markdown,
  Backspace, undo, the arrows, Quick Open by its key, clicking and ticking
  a card, dragging a card onto a card, the task window, Esc, a divider and
  a tab dragged. Of the three that failed, one was the check asking the
  wrong thing (text inside a quote is a paragraph), one was the harness
  clicking where a box scrolled out of view would have been (it now
  refuses that, and refuses any click or drag that would not be over the
  app), and one was a real fault: what was dragged was carried as plain
  text, so a text box under the drop typed it into itself, and a card let
  go over "Add a card" never reached its column. Both are fixed, with
  tests for how a card and a tab are carried, and all 23 pass. 608 .NET
  tests pass.

**Stage 7 (package and release) is done: 0.2.0 was released on
2026-11-23, and 0.2.1 the same day.**
Plan: `docs/superpowers/plans/2026-11-23-windows-stage-7-package-and-release.md`.

- Done (Task 1): `tools\publish.ps1`, `docs\release-notes\0.2.0.md`, and
  `README.md` rewritten for the app as it is, against the Mac's README
  feature for feature.
- Done (Task 2): from a clean build, no warnings, 203 Rust tests, 608 .NET
  tests and one skipped on purpose. Both packages built
  (`Heracles-0.2.0-win-arm64.zip`, 61 MB; `Heracles-0.2.0-win-x64.zip`,
  66 MB; `SHA256SUMS`), and neither names the build machine's profile
  folder (the package step checks). **Each package was started on the
  fixture and passed all five automation checks** (114 each; the x64 one
  under emulation), and the ARM64 package passed `check-input.ps1` too (23,
  by a real mouse and keyboard).
- `tools\publish.ps1 -DryRun` was read first: it checks the checksums and
  that both packages are the build of the current commit, and shows the
  title, the files and the notes.
- **The release** (2026-11-23, on the owner's word). `main` was pushed,
  after 203 Rust and 608 .NET tests had passed once more and every commit
  going out had been searched for the owner's names, for paths under a
  profile folder and for anything shaped like a key (none). Then
  `tools\publish.ps1`. Its first real run stopped before it had sent
  anything, at the list of releases (see "Found on Windows": a JSON list
  in PowerShell 5.1). That line was put right, and `Invoke-Git` was made
  to outlive anything git writes to stderr; each fault was seen to fail
  first in a throwaway script. The second run made the tag `v0.2.0` at
  `4fd1a3d`, a draft, attached the three files and published it.
- **Read back from GitHub with no credential**, as anyone sees it: not a
  draft, not a pre-release, the latest release, three files, and the
  digests GitHub gives for both zips are the ones in `SHA256SUMS`. The
  files out there are the packages that were checked.
- The tag points at `4fd1a3d`, the commit the packages were built from.
  The script that published them is the one in the commit after it: at the
  tag, `tools\publish.ps1` still has the fault.
- Still untried in the script: `-Replace`, `-Prerelease`, and carrying on
  with a draft that a failed run left behind. GitHub says the 0.2.0
  release is not immutable, so `-Replace` is open to it.
- **0.2.1, the same app as disc images** (2026-11-23, on the owner's word).
  203 Rust and 608 .NET tests passed on what was then committed as
  `2444eeb` and pushed, and both packages were built from it (build 46:
  `Heracles-0.2.1-win-arm64.iso`, 176 MB; `Heracles-0.2.1-win-x64.iso`,
  165 MB), each read back by the package step. Against those packages:
  `check-disc.ps1` on both (16 each: the image opened as a drive, and the
  app started from the disc, the x64 one under emulation); all five
  automation checks on the ARM64 package (114) and `check-shell.ps1` on
  the x64 one (30); and `check-input.ps1` on the ARM64 package (23, by a
  real mouse and keyboard, with the owner told first). The dry run read
  right, and `tools\publish.ps1` published at its first run this time,
  with a release already in the list. Read back from GitHub with no
  credential: `v0.2.1` at `2444eeb`, not a draft, the latest release,
  and the digests GitHub gives for both images are the ones in
  `SHA256SUMS`.
- Packages are not kept: they are under `build\release`, which is not in
  git, and they are only good for the commit they were built from. Those
  of 0.2.0 and 0.2.1 went from this machine with a clean build on
  2026-11-25 (`tools\build.ps1 clean` removes all of `build\`). GitHub
  has them.

**Since stage 7: parity with the Mac's 0.4.0** (2026-11-25, on the owner's
word: "review the mac OS app for changes made since the last commit. this
version needs feature parity and testing, with a new release pushed to git
hub"). No plan document was written for it: the Mac's own design for
updates (`docs/superpowers/specs/2026-11-24-ota-updates-design.md` in its
repository) says what must hold, and "Decisions" above says how Windows
does it. Reviewed by the session that wrote it; no one else has read it.

- The review. `git fetch origin` in `..\Heracles` brought sixteen commits
  after `5dd0252`: a notarized disk image (0.3.1), the icon (0.3.2,
  0.3.3), the licence, Sparkle and everything round it (0.4.0), and the
  original app removed. Each was read as a diff. Nothing else in the
  Swift sources changed: `TaskSupport.swift` and `LegacyImport.swift`
  only in their words, `Commands.swift` and `HeraclesApp.swift` only for
  updates, `SelfTest.swift` only for the icon.
- The core: the Mac's diff of `core/` applied as a patch, clean. 203
  tests, the same number: one of them now also asks what the backup is
  called.
- The icon: `tools\make-icon.ps1`, and a look at every size on white and
  on black, and at the title bars.
- Updates, test first, the parts with no view in them before the parts
  with one: the policy (the Mac's nine tests, less its two flags that
  Windows has not, plus what Windows adds), the feed and its signature,
  what is remembered, looking and fetching against a web server of the
  test's own, the swap of the folder, the release notes read for showing.
  Then the window, the menu and the timer, which only the rehearsal
  reaches.
- For whoever changes it:
  - **A look**: `UpdateCenter.Look` asks `Updater.CheckAsync`, which
    fetches the feed, has `UpdateFeed.Read` check its signature before
    reading a word of it, and compares build numbers. Only a look asked
    for from the menu says anything when there is nothing, or when it
    could not be done.
  - **A fetch** is by `Updater.FetchAsync`: the archive into
    `<updates>\download.part` with its SHA-256 worked out as it arrives,
    refused unless length and checksum are the feed's, unpacked into
    `<updates>\staged`, nothing kept of one that was refused.
  - **The install** is the new version's own doing, on the old one's quit
    (`UpdateCenter.InstallOnExit`, then `App.InstallUpdate` in the copy
    that was started). It leaves `<name>.update-old` beside the app; the
    new app removes that, and `staged`, when it starts, before any look.
  - **The daily look is not timed across days.** A timer comes round
    every hour at most and asks whether a look is due, so a PC that slept
    or a clock that was put right does not throw it out; a last look in
    the future counts as due.
  - **An offer the daily look makes does not take the keyboard**
    (`ShowActivated` off), so that someone typing in a note does not
    press "Install Update" with the Enter key.
  - The signature made by Windows PowerShell and the one checked by .NET
    are the same thing by a test that holds one of each
    (`ASignatureMadeByTheReleaseScriptsHolds`): if the scripts' signing
    is ever changed, make a new one for that test.
  - The rehearsal starts each copy on a library that "last looked two
    days ago" (it writes that into `updates\preferences.json`), or
    nothing would be looked for after the first start.
  - `check-shell.ps1` and `check-disc.ps1` now also say that a run on a
    test library does not look for updates. If either ever fails there,
    a test is about to offer itself the published app.
- What reading the code back found, before any of it was out (each then
  given a test, or put right where no test reaches): the copy that
  installs took its command line at its word (see "Decisions"); a copy
  that could not open its library would, on "Install and Restart", have
  written an empty list over the saved windows (it quits another way
  now); the offer took the keyboard from whoever was typing; and **a look
  that could not be made counted as the day's look**, so a PC that always
  starts before its network is up would never have looked at all. Only a
  look that read the feed is remembered now, and one that failed is tried
  again in an hour (`UpdatePreferences.After`, `RetryAfter`). That last
  one was found after the first commit of 0.3.0 and before any package of
  it went anywhere: the packages are built from the commit that has it.
- The first rehearsal passed 27 of 31, and the four were the check's own
  (build numbers too big for a file version: see "Found on Windows"). The
  update itself went through at the first try: found, fetched, checked,
  handed over on quit, installed in a second, and the app back as the new
  version.
- **The push that was refused.** The work was committed as `bfc11f0` and
  `486d89d` on top of `6132977`, and both packages were built from it
  (build 49) and passed everything, real input included. Then `git push`
  was refused: GitHub had `4946a75`, the licence, made on the Mac two days
  earlier. Nothing was forced. The two commits were rebased onto it
  (`b75f31b`, `01edb61`): `LICENSE` and the README's licence line taken as
  that commit has them, the notes of both kept. No code differed from what
  had been checked, but the commit count was now 50, so the packages of
  build 49 were thrown away, never having gone anywhere, and everything
  below was done again on build 50.
- **The release** (2026-11-25, on the owner's word). From `01edb61`,
  pushed first: 203 Rust tests and 763 .NET tests, no warnings. Both
  packages (`Heracles-0.3.0-win-arm64.iso`, 176 MB, and `.zip`, 61 MB;
  `Heracles-0.3.0-win-x64.iso`, 165 MB, and `.zip`, 66 MB), each image
  and each archive read back by the package step, and the feed, signed
  with the update key ("no feed is published yet: build 50 will be the
  first with one"). Against those packages: `check-disc.ps1` on both (19
  each); all five automation checks on the ARM64 package (116) and
  `check-shell.ps1` on the x64 one (32); `check-update.ps1` on both (31
  each, the x64 one under emulation, the ARM64 one in light with
  pictures, which were looked at, as the dark ones had been); and
  `check-input.ps1` on the ARM64 package (23, by a real mouse and
  keyboard, with the owner told first, as it had been on build 49). The
  dry run read right, and `tools\publish.ps1` published at its first run:
  the tag `v0.3.0`, a draft, six files, published, and the feed read back
  from `releases/latest/download/update-feed.json`, the same bytes as the
  one that was built.
- **Read back from GitHub with no credential**: `v0.3.0` at `01edb61`, not
  a draft, not a pre-release, the latest release, and the digest GitHub
  gives for each of the six files is the local file's.
- **Then a copy took the published update** (`check-published-update.ps1`,
  11 checks, on both packages; the x64 one under emulation). The package
  with its own assembly compiled again as 0.0.9, build 1, and the real
  feed address and the real update key in it as every copy has them: it
  read the published feed, believed it, was offered 0.3.0 with the release
  notes, fetched the archive from GitHub, found it to be the one the feed
  describes, quit through its own Exit, and came back as 0.3.0, build 50,
  file for file what was packaged. Asked again, it was offered nothing.
  **Only the old copy's version was made up.** That script's own first run
  was a parse error (see "Found on Windows"): it had been committed
  unrun, since it could not run before there was a release.
- Three of the publish script's new refusals were then seen, in dry runs
  once the release was out: as things stood ("build 50 is not higher than
  the published build 50"), with the feed moved away ("there is no
  update-feed.json"), and with a feed signed by a key made for the
  purpose ("is not signed with the update key", once for each package).
  The feed was put back, the same bytes. Not seen: a package for one
  processor only, a feed describing other archives, and the wrong
  addresses.
- Still untried in `tools\publish.ps1`: `-Replace`, `-Prerelease`, and
  carrying on with a draft that a failed run left behind.
- The packages on this machine are the released ones of 0.3.0, build 50,
  under `build\release`. `tools\e2e\check-published-update.ps1` needs
  them, and they go with the next clean build.

### 0.3.1: the installer (2026-11-25)

Asked for by the owner in a Toolbox session, for both apps at once (see
Decisions). The work was done there first and brought here; the two
`build.ps1`, `publish.ps1` and `disc-image.ps1` are twins in this respect,
and a fix to one belongs in the other.

- **Why not an MSI, and why per user.** The app replaces its own folder.
  Windows Installer keeps a record of every file it installed and repairs
  what differs; and an install for all users would put the app where its
  user cannot write, so it could not update itself at all
  (`UpdateInstaller.WhyNotHere` would say so on every look).
- **What the swap of folders means for an installer.** The first plan
  kept Inno Setup's defaults, with the uninstaller in the app's folder.
  Reading `UpdateInstaller.Install` before writing a line of it showed
  that the first update would rename the uninstaller away with the old
  folder. Hence `UninstallFilesDir`, and hence the app's folder being
  removed whole at uninstall (after an update nothing in it is a file
  the installer wrote).
- **What the first run of the check found.** `check-installer.ps1`
  refused to start: a real copy of Heracles had been run on this PC that
  afternoon, and keeps what its user chose about updates
  (`preferences.json`) in `%LOCALAPPDATA%\Heracles\updates`, which the
  uninstaller, as first written, removed whole. The check was written to
  refuse in order to protect a real copy from the check; what it caught
  was the installer. The uninstaller now removes only a fetched update
  (`updates\staged`, `download.part`), and the check sees that the
  preferences are byte for byte as they were.
- **Two things the check itself needed**, both from the machine being
  busy (a release of Toolbox was uploading): the app's folder cannot
  always be renamed in the instant after the app quits (the x64 copy,
  under emulation: "access is denied"; the updater has always tried
  again, and the check now does), and File > Exit by automation is asked
  again if the app is still there.
- **Checked on trial packages before the commit** (from the working
  tree, build 51): all Rust tests and 771 .NET tests with one skipped on
  purpose (8 new, of `InstalledCopy`); `package` for both processors
  (each image read back and compared, the installer and the image
  searched for this machine's paths); `check-disc.ps1` on both (21
  checks each: the three things at the top of the disc, the README
  naming the installer, the installer on the disc being the one beside
  it, and the app started from the disc); `check-installer.ps1` on both
  (34 checks each, the x64 one under emulation). This account has a link
  scheme and a reminder identity of its own, so the check planted
  neither and saw both left alone; the removal of ones that point at the
  removed copy has therefore not run (see "Not verified").
- **Checked on the packages that were released** (build 52, from
  `26a618d`): `check-disc.ps1` 21 and `check-installer.ps1` 34 on both;
  `check-shell.ps1` 32 on each packaged build (and on the build under
  `build\app`); `check-update.ps1` 31 on both. The x64 rehearsal failed
  once first, at "altered archive: the update is found and offered": the
  copy had started and said which feed it would read, and never asked
  the local server for it within the 40 seconds the check waits. In that
  same minute a release of Toolbox lost its upload connection, for the
  third time that afternoon. Run again, alone, it passed. Not explained
  further than that: the network was coming and going, and a copy's
  first request waits on Windows working out its proxy. **Not run:
  `check-input.ps1`**, the one with a real mouse and keyboard. Nothing in
  how keys or the mouse are handled changed since it was run for 0.3.0
  the same day, and the owner was at the PC (a real copy of the app had
  been started that afternoon).
- **Published** with `tools\publish.ps1`, after a dry run that would
  refuse nothing: a draft, eight files (the two disc images are some
  230 MB each now), published under `v0.3.1`, and the feed read back from
  `releases/latest/download/update-feed.json`, the same bytes as the one
  that was built. No upload broke off. The script had been changed an
  hour before, after Toolbox's release went wrong with its twin: there, a
  first run's upload broke off, a second run carried on with the draft,
  changed its notes without naming the tag, and GitHub published it as
  `untagged-<hex>`, where no installed copy could fetch what it was
  offered. So this script now tries a broken upload again, leaves alone a
  file the draft already holds whole, names the tag in every change to a
  draft, reads the draft back before publishing (its tag, and every file
  whole), publishes with the tag and `make_latest`, and stops if GitHub
  answers with another tag. Of those, only the last reading-back ran
  here; **carrying on with a draft is still untried in this repository**,
  and was what failed in the other.
- **Read back from GitHub**: `v0.3.1` at `26a618d`, not a draft, not a
  pre-release, the latest release; the SHA-256 GitHub gives for each of
  the six packages is the one in `SHA256SUMS`; an installer, an image and
  both archives answer at their `v0.3.1` addresses.
- **Then copies took the published update** (`check-published-update.ps1`,
  11 checks each time): with `-From 0.3.0` on both processors, which is
  the first update from one release to the next with nothing made up
  (see "Not verified" for what it still is not), and once as before, on
  ARM64, with the 0.3.1 package compiled again as 0.0.9.
- The packages on this machine are the released ones of 0.3.1, build 52,
  and those of 0.3.0, under `build\release`. `check-published-update.ps1
  -From` needs the older ones; they go with the next clean build.
- **For the owner, from this release**: Inno Setup's authors ask
  commercial users to buy a licence (Decisions has the address); whether
  that is you is yours to say. To move this PC's own copy to an
  installed one: close Heracles, run the installer, delete the old
  folder; the library is not in it. After that, `check-installer.ps1`
  refuses to run in this account, since it will not install over and
  then remove a real copy. And the update key still has only the one
  copy, in this account: `tools\update-key.ps1 -Export <file>`.

### 0.3.2: the GitHub board, and the rest of the Mac's 0.5 (2026-12-02)

What the release holds, and how it was checked before the commit it was
built from, is under "Current state". This is how the release went.

- **The commit** is `0a57a0b`, the 54th, pushed to `main` before anything
  was packaged. `git fetch origin` first: nothing was waiting.
- **Packaged from that commit**: `tools\build.ps1 core package -Arch x64`,
  `core package`, `feed`. Both packages are build 54; the feed is signed
  with the key that is in the packages.
- **Checked on both packages, before anything was sent** (x64 under
  emulation): `check-disc` 22 each; `check-shell -Exe` 32 each;
  `check-github` 17 each, so each package asked the real GitHub for a
  sign-in code and was given one; `check-update`, the whole rehearsal,
  31 each. **Not run: `check-installer`** (it refuses on this PC now, see
  "Current state"), and `check-input` on the packages (it was run on the
  dev build, 27 checks, the same day).
- **Published** with `tools\publish.ps1` after a dry run that would
  refuse nothing: a draft, eight files, published under `v0.3.2`, and the
  feed read back from `releases/latest/download/update-feed.json`, the
  same bytes as the one that was built. No upload broke off.
- **Read back from GitHub with no credential**: `releases/latest` is
  `v0.3.2`, not a draft, not a pre-release; the tag is on `0a57a0b`; the
  SHA-256 GitHub gives for each of the eight files is the local file's;
  the installers, an image and an archive answer at their `v0.3.2`
  addresses with the right lengths; the notes arrived as written.
  **One thing was off, on GitHub's side** (its status page reported a
  partial outage that hour): for some minutes after
  publishing, the list of releases (`/releases`) still began with
  `v0.3.1`, while `releases/latest` and `releases/tags/v0.3.2` both gave
  the new one. Installed copies read `releases/latest`, so nothing
  depended on it. If a release ever seems missing from that list, ask for
  it by its tag before believing it.
- **Then copies took the published update**
  (`check-published-update.ps1 -From 0.3.1`, 11 checks, on both
  processors): the released 0.3.1 package, unchanged, on a test library,
  was offered 0.3.2 with its notes, fetched the archive from GitHub,
  installed it through its own window and its own Exit, came back as
  0.3.2, file for file what was published, and was offered nothing when
  it looked again. That copy's library was made by 0.3.1 (an empty one,
  as a first start makes it), so this is also
  **the first time a library of the old form was taken to the new one by
  an update**: it opened.
- The packages on this machine are the released ones of 0.3.2 (build 54),
  0.3.1 and 0.3.0, under `build\release`.
- **For the owner, from this release**:
  - **The copy installed on this PC is 0.3.1 and will be offered 0.3.2**
    by its daily look. That is the first update of a real copy on a real
    library. When it has installed, the library is in the new form, and
    0.3.1 will no longer open it.
  - **Connect the GitHub board once, by hand** ("Not verified" says what
    to try): no session can sign in.
  - The fix to the update offer is in 0.3.2, so it is the update *after*
    this one that shows it: 0.3.1 still offers a fetched update again
    each day until it is quit.
  - Still open from before: the update key has one copy, in this account
    (`tools\update-key.ps1 -Export <file>`); Inno Setup's licence
    question; and `check-installer.ps1` needs an installer twin, or
    another account, before the next release.

### 0.3.3: panes arranged by dragging (2026-12-02)

What the release holds, and how it was checked before the commit it was
built from, is under "Current state". This is how the release went.

- **The commit** is `4c27b8d`, the 56th, pushed to `main` before anything
  was packaged. `git fetch origin` first, here and in the Mac's clone:
  nothing was waiting here, and the Mac's had its eleven commits.
- **Packaged from that commit**: `tools\build.ps1 core package -Arch x64`,
  `core package`, `feed`. Both packages are build 56 (under a minute
  each: the core had not changed and was not compiled again).
- **Checked on both packages, before anything was sent** (x64 under
  emulation): `check-disc` 22 each; `check-shell -Exe` 32 each;
  `check-github` 17 each; `check-update`, the whole rehearsal, 31 each;
  and, new for this release because dragging is what it is,
  **`check-input -Exe` on both packages, 33 each, with the real mouse and
  keyboard**. Not run: `check-installer` (it still refuses on this PC;
  `Heracles.iss` is unchanged since 0.3.1).
- **Published** with `tools\publish.ps1` after a dry run that would
  refuse nothing: a draft, eight files, published under `v0.3.3`, the
  feed read back from `releases/latest/download/update-feed.json`.
  Eleven and a half minutes. **One upload broke off** (the x64 image,
  "the underlying connection was closed") **and the script sent it again
  by itself**, in the same run: the first time that has happened here.
  Carrying on with a draft in a second run is still untried in this
  repository.
- **Read back from GitHub with no credential**: `releases/latest` is
  `v0.3.3`, "Heracles 0.3.3", not a draft, not a pre-release; the tag is
  on `4c27b8d`; the SHA-256 and the length GitHub gives for each of the
  eight files are the local file's; the notes arrived as written.
- **Then copies took the published update**
  (`check-published-update.ps1`, 11 checks each time, on both
  processors): `-From 0.3.2`, and `-From 0.3.0`, since a copy of 0.3.0
  that has not updated yet now goes straight to 0.3.3, past a library
  change (0.3.2's) on the way. Each released package, unchanged, on a
  test library, was offered 0.3.3, fetched it from GitHub, installed it
  and came back as it, file for file. (Earlier the same day, before
  0.3.3 was out, `-From 0.3.0` had taken 0.3.2 the same way: one of the
  owner's users was about to.)
- The packages on this machine are the released ones of 0.3.3 (build 56),
  0.3.2, 0.3.1 and 0.3.0, under `build\release`.
- **For the owner, from this release**:
  - **The copy installed on this PC is 0.3.2** (it took that update by
    itself earlier in the day: "Installed apps" says 0.3.2, and its
    library was written that afternoon), and will be offered 0.3.3 by
    its daily look, or from Help ▸ Check for Updates.
  - **Drag a pane by hand once**: the grip is the four arrows at the
    start of a row of tabs, there when the window has two panes or more.
    A script's mouse has done it; a person's has not.
  - **This PC's clock is being set forward and back by 7 min 19 s every
    eight or nine minutes** ("Dev machine" has the figure and how to see
    it). It is what failed a test in two of five runs. Worth a look by
    whoever looks after the PC's time.
  - Still open from before: connecting the GitHub board by hand; the
    update key's one copy; Inno Setup's licence question; and
    `check-installer.ps1`, which needs an installer twin or another
    account. Two releases have now gone out with their installers
    compiled and not run.

### 0.5.4: every emoji, and the Mac's version number (2026-12-11)

What the release holds, and how it was checked before the commit it was
built from, is under "Current state". This is how the release went.

- **Asked first.** The owner's word named a version that was nobody's
  (0.3.5: the Mac's release was 0.5.4, and Windows was at 0.3.3). He was
  asked, once the work was done and before anything was numbered, which
  was meant and whether to publish: the Mac's number, and yes.
- **Two commits, and the second was not planned.** `fd1ff15`, the 58th,
  is the work. Packaged from it, the x64 package stopped at the package
  step's own reading-back of the update archive: the app's folder has a
  folder in it for the first time, and Windows PowerShell's zip names a
  file in a folder with a backslash ("Found on Windows" has it). Nothing
  had been pushed. `2492ed4`, the 59th, mends the script that makes the
  archive, and both packages are **build 59**, from it. Both commits
  were pushed together, after the packages had passed, and before
  anything was published.
- **Checked on both packages, before anything was sent** (x64 under
  emulation): `check-disc` 23 each; `check-shell -Exe` 35 each;
  `check-editor -Exe` 20 each; `check-github` 17 each, so each package
  asked the real GitHub for a sign-in code and was given one;
  `check-update`, the whole rehearsal, 31 each, which is the first time
  an update with a folder in it has been unpacked, swapped in and
  compared file for file; and **`check-input -Exe` 41 each, with the
  real mouse and keyboard**. The first run of the rehearsal stopped on
  the harness's own false "yes" (`Find-Ui`: see "Found on Windows"),
  which was mended and every check run again. **That mend is in this
  commit, the one after the tag**: at `v0.5.4`, `tools\e2e\ui-check.ps1`
  still has the fault. Not run on the packages: `check-installer` (it
  refuses on this PC, as before), `check-boards`, `check-transfer` and
  `check-legacy` (run on the dev build of the same code, 39, 10 and 20),
  and `look-emoji` (the pictures are of the dev build).
- **Published** with `tools\publish.ps1` after a dry run that would
  refuse nothing: a draft, eight files, published under `v0.5.4`, the
  feed read back from `releases/latest/download/update-feed.json`. Eight
  and a half minutes. No upload broke off.
- **Read back from GitHub with no credential**: `releases/latest` is
  `v0.5.4`, "Heracles 0.5.4", not a draft, not a pre-release; the tag is
  on `2492ed4`; the SHA-256 and the length GitHub gives for each of the
  eight files are the local file's; the notes arrived as written, their
  ellipses and the mark in "Format ▸ Emoji…" included.
- **Then copies took the published update**
  (`check-published-update.ps1`, 11 checks each time, on both
  processors): `-From 0.3.3`, `-From 0.3.2` and `-From 0.3.0`. Each
  released package, unchanged, on a test library, was offered 0.5.4,
  fetched it from GitHub, installed it and came back as it, file for
  file, `Licenses\Unicode.txt` among the files. So the oldest copy that
  can update itself goes straight to 0.5.4, and no copy that is out
  minds the version number having jumped: the build number is what they
  compare.
- The packages on this machine are the released ones of 0.5.4 (build
  59), 0.3.3, 0.3.2, 0.3.1 and 0.3.0, under `build\release`.
- **Left behind on this PC, outside git**: `build\spikes\emoji-probe`
  (the program that asked the library what it draws), and
  `build\spikes\tools` and `build\spikes\emojiwpf-src` (the decompiler,
  and the library's source as it read it). They go with the next clean
  build. The decompiler was put in that folder and not installed for the
  account (`dotnet tool install ilspycmd --tool-path …`); its package is
  in the NuGet cache.
- **For the owner, from this release**:
  - **The copy installed on this PC will be offered 0.5.4** by its daily
    look, or from Help ▸ Check for Updates. It will say "0.5.4" where it
    said "0.3.3": that is the next version, not a different app.
  - **Use the panel once by hand**: click a note's icon, type a word,
    press Enter; then right-click in a paragraph and choose Insert
    Emoji…. A script's mouse and keyboard have done both; a person's
    have not. The emoji you put in the text will be an outline until you
    click in another paragraph: that is the fault under "Known faults",
    and the next thing worth doing here.
  - **One thing is yours to decide when it comes up**: what a release
    that only Windows needs is called, now that versions are the Mac's
    (Decisions has the question).
  - The clock on this PC stepped again that day (a file was seen "saved"
    six minutes after the time it then was). Nothing failed for it.
  - Still open from before: connecting the GitHub board by hand; the
    update key's one copy; Inno Setup's licence question; and
    `check-installer.ps1`, which needs an installer twin or another
    account. Three releases have now gone out with their installers
    compiled and not run.

### 0.6.0: tables, PDFs kept whole, and whiteboards (2026-12-13)

What the release holds, and how it was checked before the commit it was
built from, is under "Current state". This is how the release went.

- **Fetched first, twice.** Here, nothing was waiting. In the Mac's
  clone, at the start of the day, its 0.6.0 (`959de4a`); and again before
  the commit, three commits more, in no release of the Mac's: a fix to
  the database file, and two of words. The fix was taken (see "Parity"),
  so the core is the Mac's at `05fea4b`.
- **One commit**, `4cd6d9a`, the 61st. It was put right three times
  before it was pushed (a bullet of the release notes that described
  nothing a user could have met, a check's wait, one more test), each
  time by amending it, which leaves the commit count, and so the build
  number, as it was. Pushed once, to `main`, before anything was
  published.
- **Packaged from it**: `tools\build.ps1 core package -Arch x64`, `core
  package`, `feed`. Both packages are build 61. The installers are 51
  and 56 MB, the disc images 236 and 231, the update archives 65 and 70:
  some 4 MB more than 0.5.4's, which is PDFium. Nothing in either names
  this machine: the package step looked through `pdfium.dll` too.
- **Checked on both packages, before anything was sent** (x64 under
  emulation): `check-disc` 26 each, with a PDF and a whiteboard shown
  from the disc; `check-shell -Exe` 35, `check-editor -Exe` 27,
  `check-boards -Exe` 39, `check-transfer -Exe` 13, `check-pdf -Exe` 32
  and `check-whiteboard -Exe` 41 each; `check-github` 17 each, so each
  package asked the real GitHub for a sign-in code and was given one;
  `check-update`, the whole rehearsal, 31 each; and **`check-input -Exe`
  65 each, with the real mouse and keyboard**. One stop on the way: the
  x64 whiteboard check, right after the menu of colours ("Found on
  Windows": the check's own haste). Not run on the packages:
  `check-installer` (it refuses on this PC, as before) and
  `check-legacy` (run on the dev build of the same code, 20).
- **Published** with `tools\publish.ps1` after a dry run that would
  refuse nothing: a draft, eight files, published under `v0.6.0`, the
  feed read back from `releases/latest/download/update-feed.json`. Nine
  minutes. No upload broke off.
- **Read back from GitHub with no credential**: `releases/latest` is
  `v0.6.0`, "Heracles 0.6.0", not a draft, not a pre-release; the tag
  is on `4cd6d9a`; the SHA-256 and the length GitHub gives for each of
  the eight files are the local file's; the notes arrived as written.
- **Then copies took the published update**
  (`check-published-update.ps1`, 11 checks each time, on both
  processors): `-From 0.5.4`, `-From 0.3.3` and `-From 0.3.0`. Each
  released package, unchanged, on a test library, was offered 0.6.0,
  fetched it from GitHub, installed it and came back as it, file for
  file, `pdfium.dll` and `Licenses\PDFium.txt` among the files. The
  library each had made was taken to the new form on the way, and
  opened.
- The packages on this machine are the released ones of 0.6.0 (build
  61), 0.5.4, 0.3.3, 0.3.2, 0.3.1 and 0.3.0, under `build\release`.
- **Left behind on this PC, outside git**: `build\spikes\pdfium` and
  `build\spikes\glyphs` (the programs that tried PDFium, and a PDF's
  text written with a font of its own). They go with the next clean
  build.
- **For the owner, from this release**:
  - **The copy installed on this PC will be offered 0.6.0** by its
    daily look, or from Help ▸ Check for Updates. **Its library changes
    form when 0.6.0 first opens it**, and 0.5.4 will not open it again.
  - **PDFium is a thing you did not choose** (Decisions): a library of
    Chromium's beside the program, some 7 MB, built with no JavaScript
    in it. If you would sooner not carry it, PDFs and a whiteboard's
    PDF are what go with it; say so.
  - **Use a whiteboard once by hand**: File ▸ New Whiteboard, press C
    and click, type, Esc; press R and drag; press A and drag from the
    one to the other; then move one of them. A script's mouse has done
    most of that; a hand has done none. And **open a PDF of your own**,
    and a Word file: every one read so far was made for the purpose.
  - **Open a PDF that a whiteboard was exported as in another program**
    (Edge will do): only the library that wrote it has read one.
  - The Mac has a fix this version carries and no release of the Mac's
    does yet. When the Mac's next version is out, read what it gained
    from `05fea4b` on, not from `959de4a`.
  - Still open from before: connecting the GitHub board by hand; the
    update key's one copy; Inno Setup's licence question; the clock on
    this PC, which stepped again that day; and `check-installer.ps1`,
    which needs an installer twin or another account. Four releases
    have now gone out with their installers compiled and not run.

### 0.8.0: mind maps and a library folder (2026-12-22)

What the release holds, and how it was checked before the commit it was
built from, is under "Current state". This is how the release went.

- **Fetched first.** Here, nothing was waiting. In the Mac's clone, 180
  commits since `05fea4b`: 87 to its 0.7.0 (`50d2734`, which records that
  release) and 93 more to its 0.8.0 (`aa2a401`).
- **The core first, then two agents at once.** The core was merged on a
  branch (`ffi.rs` and `model.rs` by `git merge-file`, the rest copied),
  and its tests run: three of the library folder's failed on Windows.
  From that branch, mind maps (the Mac's `05fea4b..50d2734`) and the
  library folder (`50d2734..aa2a401`) were each brought over by an agent
  of its own, on a branch and in a working copy of its own (`git
  worktree`, beside this folder), so that neither's build was in the
  other's way. A folder in the session's scratch space, made and
  removed, said whose turn it was to have the screen for a check that
  opens a window. Each agent was stopped once by a limit of 200 turns and
  told to go on. The two branches merged with no conflict in the code
  (these notes alone had both sides to keep). The three places where a
  mind map meets the folder (it saves from a revision, hears of files
  arriving, asks again for its pictures) were written after the merge,
  with the Mac's three tests of them, and the sixteen commits became one.
- **One commit**, `5df5ac3`, the 63rd. It was put right once before it
  was pushed, by amending it, which leaves the build number as it was:
  two checks (see "Found on Windows": where the mouse is, and half a
  second). The packages had been built from it as it stood before that,
  and hold nothing of what changed, which is two scripts under
  `tools\e2e` and these notes. Pushed once, to `main`, before anything
  was published.
- **Packaged from it**: `tools\build.ps1 core package -Arch x64`, `core
  app package`, `feed`. Both packages are build 63. The installers are
  51 and 57 MB, the disc images 238 and 233, the update archives 66 and
  71. Nothing in either names this machine.
- **Checked on both packages, before anything was sent** (x64 under
  emulation): `check-disc` 27 each, with a PDF, a whiteboard and a mind
  map shown from the disc; `check-shell -Exe` 35, `check-editor -Exe`
  27, `check-boards -Exe` 39, `check-transfer -Exe` 19, `check-pdf
  -Exe` 32, `check-whiteboard -Exe` 41, `check-mindmap -Exe` 63 and
  `check-folder -Exe` 37 each, the last with two real copies of the
  packaged app on one folder; `check-github` 17 each, so each package
  asked the real GitHub for a sign-in code and was given one;
  `check-update`, the whole rehearsal, 31 each; and **`check-input
  -Exe` 79 each, with the real mouse and keyboard**. Two stops on the
  way, both a check's own and both mended in the check: the ARM64
  package's `check-editor` said 26 the first time, and the x64 package's
  `check-input` 77. Not run on the packages: `check-installer` (it
  refuses on this PC, as before) and `check-legacy` (run on the dev
  build of the same code, 20).
- **Published** with `tools\publish.ps1` after a dry run that would
  refuse nothing: a draft, eight files, published under `v0.8.0`, the
  feed read back from `releases/latest/download/update-feed.json`. Ten
  minutes. No upload broke off.
- **Read back from GitHub with no credential**: `releases/latest` is
  `v0.8.0`, "Heracles 0.8.0", not a draft, not a pre-release; the tag
  is on `5df5ac3`; the SHA-256 and the length GitHub gives for each of
  the eight files are the local file's; the notes arrived as written.
- **Then copies took the published update**
  (`check-published-update.ps1`, 11 checks each time, on both
  processors): `-From 0.6.0`, `-From 0.5.4` and `-From 0.3.0`. Each
  released package, unchanged, on a test library, was offered 0.8.0,
  fetched it from GitHub, installed it and came back as it, file for
  file. The library each had made was taken to the new form on the way,
  two steps of it from 0.6.0 and more from the others, and opened.
- The packages on this machine are the released ones of 0.8.0 (build
  63), 0.6.0, 0.5.4, 0.3.3, 0.3.2, 0.3.1 and 0.3.0, under
  `build\release`.
- **Left behind on this PC, outside what is pushed**: the local branch
  `port-0.8.0`, which is the sixteen commits the work was made in before
  they became one (the core, the folder's four, the map's nine, the
  merge, the words). Nothing needs it: `git branch -D port-0.8.0` when
  nobody wants to read them. The two working copies and their branches
  are gone.
- **For the owner, from this release**:
  - **The copy installed on this PC will be offered 0.8.0** by its
    daily look, or from Help ▸ Check for Updates. **Its library changes
    form when 0.8.0 first opens it**, and 0.6.0 will not open it again.
    A Mac is the same: one that is to share a folder with this PC needs
    its own 0.8.0.
  - **Make a mind map once by hand**: File ▸ New Mind Map, type, Tab,
    type, Enter, type; drag a topic onto another; press `/` on one. A
    script's mouse has done that; a hand has done none of it. And **open
    an XMind file of your own**: every one read so far was written for
    the purpose.
  - **Try the library folder first with a folder that holds nothing
    else, and before trusting it look in `%APPDATA%\Heracles\backups`**:
    it has passed its tests and a check with two copies of the app on
    this PC, and it has never met a real OneDrive folder, a second PC, or
    a Mac. File ▸ Library Location… ▸ Choose Folder… has never opened
    its real dialog either: a trial run may not choose. Nothing is taken
    in from a folder before a copy of the library is kept, and Stop
    Using This Folder removes nothing from either place.
  - **A PC is told apart by the id Windows gave this installation**
    (`MachineGuid`), which is handed to the core and hashed, and written
    nowhere else. Say if you would sooner it were something else.
  - **Note ▸ Duplicate now copies the note even with a whiteboard in the
    pane**; before, it duplicated what was selected on the board, which
    Ctrl+D still does.
  - The Windows changes to the core are waiting for the Mac repository
    ("For the Mac repository", 5 to 8). Until it has them, taking the
    Mac's next core means merging seven files of the folder's and not
    three.
  - Still open from before: connecting the GitHub board by hand; the
    update key's one copy; Inno Setup's licence question; the clock on
    this PC, which stepped again that day; and `check-installer.ps1`,
    which needs an installer twin or another account. Five releases
    have now gone out with their installers compiled and not run.
