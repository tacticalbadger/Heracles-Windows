# Heracles for Windows

<img src="app/Heracles/Icon/Heracles.png" width="128" alt="The Heracles app icon: a notebook page with a heading, a checklist and lines of text">

A local-first, hierarchical notebook: pages in notebooks, a block editor with tables, whiteboards, mind maps, PDFs kept whole, split panes and kanban boards. Everything is stored on your PC, in one SQLite database and two folders of files beside it, and from 0.8.0 it can also be kept in a folder that other computers share.

This repository is the Windows app. It is a native app, written in C# (WPF) over the same Rust core as the [Mac app](https://github.com/tacticalbadger/Heracles), and it does what the Mac app does.

## Status and download

The native app is a preview. Builds are published on the [releases page](https://github.com/tacticalbadger/Heracles-Windows/releases): an installer and a disc image (an `.iso` file) for Windows on x64, and the same two for Windows on ARM. The app can also be [built from source](#building).

- **The installer** (`Heracles-<version>-win-<arch>-setup.exe`) installs Heracles for your Windows account, asks for no administrator, adds it to the Start menu, and is removed again under Settings ▸ Apps ▸ Installed apps. Removing it leaves your library where it is.
- **Or nothing to install.** Double-click the `.iso` and Windows opens it as a disc, with the same installer on it and a `Heracles` folder. Copy the folder to a place of your own on your PC (`%LOCALAPPDATA%\Programs`, say), run `Heracles.exe` from the copy, and eject the disc. The .NET runtime is inside the folder. It needs Windows 10 version 2004 or later, or Windows 11.
- **The build is not code-signed.** Windows will say it does not recognise the app. Choose **More info**, then **Run anyway**.
- **From 0.3.0 on it updates itself.** It looks for a new version once a day and from **Help ▸ Check for Updates…**, shows what changed, and installs it when you agree. Installing restarts the app, after your notes are saved. **Check for Updates Automatically** turns the daily look off. An update is installed only if it carries the developer's signature. The app replaces its own folder, so the folder has to be somewhere it can change: run from the disc, it says that it cannot.
- Version 0.2.1 and earlier cannot update themselves. Put a current version in by hand once, and later ones arrive in the app.
- **A version number is the Mac app's**, from 0.5.4 on: this app at 0.5.4 does what the Mac app does at 0.5.4. Before that the Windows app had numbers of its own, 0.2.0 to 0.3.3, and 0.5.4 is the version after 0.3.3.
- **Nobody has used it day to day yet.** It passes its automated tests and its scripted checks of the real window, one of which uses a real mouse and keyboard for some minutes. That is not a person using it. What has been checked and what has not is written down, plainly, in [`CLAUDE.md`](./CLAUDE.md#not-verified).
- If the original Heracles app (version 0.1) left a library on your PC, it is copied into the new database the first time the app starts. See [Data storage](#data-storage).

## Features

- **Notebooks, sections and pages** in a sidebar, nested as deep as you like, with favorites, archive and trash. Trashing, restoring and deleting apply to a page and everything under it. The sidebar is arranged by dragging: a note between two rows or onto the row it should go inside, a notebook by its heading among the notebooks.
- **Panes and tabs.** Split a window on any side, drag the dividers, and arrange the panes by dragging: a pane by the grip at the start of its row of tabs, or a tab by itself, onto any side of any pane, onto the side of a whole group of panes, or into another pane's tabs. Nothing limits how many panes there are, how deep they are split, or which way. Each window remembers its layout, and any number of windows can be open on the same library.
- **Block editor.** Headings, lists, task lists, quotes, callouts, toggles, headings that fold what is under them, code blocks, images and column layouts, with the editor's own undo.
- **Markdown as you type**, a slash menu of blocks that finds a block by the other words for it as well ("fold", "line", "checkbox"), and a Format menu with the usual shortcuts, underline among them.
- **Every emoji.** A note's icon, a callout's icon and the text itself take any emoji in Unicode's list, from one panel: find one by a word, choose a skin tone, and see what you chose lately first. In the text it is **Insert Emoji…** on a right-click, or **Format ▸ Emoji…**. Emoji your PC has no picture for are left out. New in 0.5.4.
- **Tables.** A note can hold a table: type `/table`, or choose **Format ▸ Table ▸ Insert Table**. A cell holds text with every mark, links and line breaks. Tab and Shift+Tab go from cell to cell, a column's edge is dragged to size it, and **Format ▸ Table** (or a right-click in a cell) inserts, moves and deletes rows and columns, sets a header row or column, aligns a column and turns the table back into text. A table wider than the page scrolls sideways. New in 0.6.0.
- **Whiteboards.** A whiteboard is a note that is a canvas with no edge, to pan and zoom. On it go cards, which hold real note content typed with the same editor (a sticky note is a card with a colour), links to notes dragged from the sidebar, rectangles, ellipses and diamonds, arrows that stay joined to what they are drawn between, and strokes of a pen. Things are selected, moved, sized, lined up, grouped, ordered, copied and pasted, with a hundred steps of undo, and a board is exported as a PDF, whose text is text, or as a PNG. New in 0.6.0.
- **PDFs, kept whole.** An imported PDF is a note that shows the PDF's own pages, to scroll, zoom, select and copy from, with thumbnails, a page number to type in and a field that finds a word. The file is kept in the library as it came in and **File ▸ Export PDF…** gives it back, byte for byte. **Note ▸ Make a Page of Its Text** makes an ordinary page of its words. New in 0.6.0.
- **Mind maps.** A mind map is a note that arranges itself: type a topic, press Tab for a child and Enter for the next one. A topic carries a checkbox, emoji markers, labels, one of nine colours, a link, a picture and a note typed with the same editor, all from one menu opened with `/`. Relationships are arrows with words on them, a boundary is a frame round siblings, and a summary a bracket over several. There are seven shapes (Mind Map, Tree to the Right and to the Left, Org Chart, List, Timeline, Fishbone) for the whole map or one branch, and five looks. The same map is shown as an outline, folded, searched (**Find in Mind Map…**) or narrowed to one branch, made into a page and made of one, and exported as a PDF, a picture, OPML or Markdown. New in 0.8.0.
- **A library folder.** **File ▸ Library Location…** keeps the library in a folder you choose, in OneDrive or anywhere on the PC: one file, `library.heracles`, only ever replaced whole, and a file for each picture and PDF. Another computer with Heracles pointed at the same folder shows the same notes, with no sign-in: the service's own app carries the folder. Each PC keeps its working copy, so the app never waits on the folder. A page changed on two computers is kept twice, and a copy of the library is kept each day before anything is taken in. See [Data storage](#data-storage). New in 0.8.0.
- **Blocks you can pick up.** Each block has a handle to drag it, make columns with it, duplicate it, turn it into another kind of block, or copy a link to it. Whole blocks can be selected, copied and moved together.
- **Kanban boards.** A todo list is a board with your own columns, which you can rename and reorder. Cards carry notes, priority, a due date, a deadline, labels, a location, reminders, comments and subtasks nested to any depth.
- **GitHub issues as a board.** Connect a GitHub account and the issues of the repositories you choose become cards on one board, in GitHub's own statuses. Moving a card sets the status on GitHub, and what a card has besides stays on your PC. See [GitHub](#github).
- **Reminders** arrive as Windows notifications, whether or not the app is open. Clicking one opens its list.
- **Search** across every note's title and text, the words in a PDF, on a whiteboard and on a mind map among them.
- **Quick Open** (Ctrl+K) to jump to a note by name.
- **Import and export.** Import Markdown and HTML files, Word documents (`.docx`), Excel workbooks (`.xlsx`, `.xlsm`) and CSV and TSV files as pages, with their pictures and their tables, PDFs as themselves, and XMind, FreeMind and OPML files as mind maps (an XMind file of several sheets as a section holding a map for each), from **File ▸ Import…** or by dropping files on the sidebar where they should go. Export a note as Markdown with its pictures beside it.
- **Links between notes.** `heracles://` links open a note, or scroll to one block of it.

Not there yet, here or on the Mac: syntax colouring in code blocks, find within a note, selecting text across blocks, resizing an image, and export to HTML.

## GitHub

**File ▸ GitHub Issues** opens the board. There is one to a library.

Connecting takes two steps, both on GitHub's own pages in your browser:

1. **Sign in.** Heracles shows a code, and you type it at github.com. Type a code only if you asked for it in Heracles.
2. **Choose repositories.** You install the app Heracles is registered as, [Heracles Notes](https://github.com/apps/heracles-notes), on your account or an organization, and pick which repositories it may see. It is the same registered app the Mac's Heracles uses.

Then:

- Every issue is a card. An issue first seen lands in **New**, unless GitHub already has it at Todo or further, in which case it goes straight there. The other columns are GitHub's statuses.
- Moving a card sets the issue's status. **Done**, **Not planned** and **Duplicate** close it with that reason, and moving it back reopens it. A status changed on GitHub moves the card the next time Heracles looks: when the board opens, every five minutes while it shows, and from its button.
- Issue statuses are a preview on GitHub's side. In a repository without them the three closed columns work the same, and the open ones are kept in Heracles only.
- Title, description, labels and comments are the issue's. A description is typed as a draft and goes to GitHub when you press **Send to GitHub**. Notes, subtasks, priority, dates, a location and reminders are yours, and stay on your PC.
- What Heracles does on GitHub shows there as you, with the app's badge beside your picture.
- Nothing that happens on GitHub deletes a card. If an issue is deleted there, its card stays, marked, until you remove it.

What goes where:

| | |
|---|---|
| The sign-in | Windows' own store of credentials for your account (Credential Manager shows it), and nowhere else |
| Issues as last seen, private repositories included | Your library, as plain text like your notes |
| What is only yours on a card, and description drafts | Your library. It is sent nowhere |
| Requests | To `api.github.com` and `github.com`, and only while the board or one of its cards is on screen |
| Anything at all | Not on any server of Heracles's. There is none |

Heracles asks GitHub for issues and nothing else: the registered app has no access to code. To sign out, use the menu under your name on the board. To withdraw Heracles' access altogether, revoke it in your GitHub settings, under Applications.

A build made from source has no settings for connecting and says so on the board; the package step writes them (`tools\github-config.json`, both values public). A run on a test library (`HERACLES_DATA_DIR`) connects only when `HERACLES_GITHUB=trial` is set as well, and then keeps its sign-in apart from the everyday app's.

## Keyboard

| Keys | Does |
|---|---|
| Ctrl+N, Ctrl+Shift+N, Ctrl+Shift+T | New page, new section, new to-do list |
| Ctrl+K | Quick Open (with text selected: make a link) |
| Ctrl+W | Close the tab |
| Ctrl+\\, Ctrl+Shift+\\ | Split right, split down |
| Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+Shift+X, Ctrl+E | Bold, italic, underline, strikethrough, code |
| Ctrl+Alt+0 to 3 | Text, heading 1 to 3 |
| Ctrl+Shift+8, 7, 9 | Bullet list, numbered list, task list |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+D, Ctrl+Shift+F, Ctrl+Shift+C | Duplicate the note, favorite it, copy a link to it |
| Ctrl+Shift+I, Ctrl+Shift+E | Import files, export the note as Markdown |
| Tab, Shift+Tab, in a table | The next cell and the one before. Tab in the last cell adds a row |
| Ctrl+F, in a PDF | Find a word. Enter goes to the next, Shift+Enter to the one before |
| V, C, S, R, O, D, A, P, on a whiteboard | Select, card, sticky note, rectangle, ellipse, diamond, arrow, pen |
| Ctrl+D, Ctrl+G, Ctrl+Shift+G, ], [, on a whiteboard | Duplicate what is selected, group, ungroup, bring to front, send to back |
| Ctrl+=, Ctrl+-, Ctrl+0, Ctrl+9, on a whiteboard | Zoom in, zoom out, actual size, zoom to fit |
| Space and a drag, the wheel, Ctrl and the wheel, on a whiteboard | Move the canvas, move it, zoom |
| Tab, Enter, on a mind map | A child of the topic, and the next topic after it |
| Ctrl+Enter or F2, /, Ctrl+/, on a mind map | Edit the title, the topic's menu, fold |
| Ctrl+L, Ctrl+D, Alt+Up, Alt+Down, on a mind map | A relationship, duplicate, move the topic up or down |
| Ctrl+Shift+O, Ctrl+F, on a mind map | The map as an outline, find a word in it |

## How it is built

| Layer | Choice |
|---|---|
| Interface | C#, WPF on .NET 10 |
| Core | Rust (`heracles-core`): storage, documents, search, import and export |
| Bridge | UniFFI, with C# bindings generated by `uniffi-bindgen-cs` |
| Storage | SQLite with full-text search, bundled into the core |
| Editor | Native: a document model in C#, shown as text blocks with one rich-text box where the caret is |
| PDFs | [PDFium](https://pdfium.googlesource.com/pdfium/), the library Chromium reads PDFs with, beside the program as `pdfium.dll`: it draws a PDF's pages, reads their text, and writes a whiteboard out as a PDF |
| Updates | The app's own: a feed on each GitHub release, signed with a key of Heracles' own (ECDSA P-256) and checked with what Windows provides |
| Build | Cargo and the .NET SDK, run by the scripts in `tools\` |

The core owns the data. Every window reads from it and subscribes to its change feed, which is what keeps two windows showing the same note in step. Documents are stored as blocks in JSON, and pictures are stored once each, outside the notes that use them.

## Building

You need, on Windows 10 or 11 (x64 or ARM64):

- Rust, through [rustup](https://rustup.rs)
- Visual Studio 2022 Build Tools with the C++ workload
- The .NET 10 SDK
- `uniffi-bindgen-cs`: `cargo install uniffi-bindgen-cs --git https://github.com/NordSecurity/uniffi-bindgen-cs --tag v0.12.0+v0.32.0`
- Inno Setup 7, for the package step only (it makes the installer): `winget install --id JRSoftware.InnoSetup.7 -e --custom /CURRENTUSER`, which needs no administrator

From PowerShell, in the repository's folder:

```powershell
tools\build.ps1            # the core and its C# bindings, then the app -> build\app\win-<arch>\Heracles.exe
tools\build.ps1 test       # the core's tests (Rust), then the app's (.NET)
tools\build.ps1 run        # start the built app
tools\build.ps1 core package            # an installer (-setup.exe), a disc image (.iso) and an update archive (.zip) for this PC's processor -> build\release
tools\build.ps1 core package -Arch x64  # and for the other one
tools\build.ps1 feed                    # the signed feed that tells installed copies of them (needs the update key)
```

Run `tools\build.ps1 core` again after any change to the Rust interface: the bindings and the DLL are generated, not kept in git.

The scripts under `tools\e2e` start the built app on a throwaway library and drive its real window. All but the last go through UI Automation, with no mouse and no keyboard:

```powershell
tools\e2e\check-shell.ps1      # the window: sidebar, tabs, panes, search, Quick Open, several windows
tools\e2e\check-editor.ps1     # writing in a note
tools\e2e\check-boards.ps1     # a board and a task
tools\e2e\check-transfer.ps1   # importing files and exporting a note
tools\e2e\check-pdf.ps1        # a PDF: its pages, Find, a page of its text
tools\e2e\check-whiteboard.ps1 # a whiteboard: its things, a card typed in, written out
tools\e2e\check-mindmap.ps1    # a mind map: its topics, the bar, the menus, the outline, Find, written out four ways
tools\e2e\check-folder.ps1     # two real copies of the app taking turns on one throwaway library folder
tools\e2e\check-legacy.ps1     # the first start beside a library of the original app
tools\e2e\check-disc.ps1       # a packaged disc image: opened as a drive, and the app started from it
tools\e2e\check-installer.ps1  # a packaged installer run for real: installed, started, its folder replaced as an update does, removed again
tools\e2e\check-update.ps1     # a whole update rehearsed on this PC with nothing real in it, and the updates that must be refused
tools\e2e\check-input.ps1      # some minutes of real typing, clicking and dragging: leave the mouse and keys alone while it runs
```

`tools\publish.ps1` publishes the packages as a GitHub release, with the feed that installed copies read. Its header says what it checks first.

A release can only be made by whoever holds the update key: every copy takes an update only if the feed was signed with it. `tools\update-key.ps1` says where the key is kept and how to keep a copy of it. A build made without the package step carries no key and never looks for updates.

## Project structure

```
core/                heracles-core: the app's data layer (Rust), shared with the Mac app
app/Heracles/        the Windows app (C#, WPF)
  Model/             the app's view of the library, kept current by the core's change feed
  Workspaces/        panes and tabs
  Sidebar/           the sidebar and Quick Open
  Notes/             a note in a pane
  Editor/            the block editor: its document model, and its views
  Emoji/             the panel emoji are chosen from, and which of them this PC can draw
  Pdf/               a PDF in a pane: reading one, drawing its pages, finding words, and writing one
  Whiteboard/        a whiteboard: what is on it, the canvas, the tools, and writing it out
  MindMap/           a mind map: what is on it, where everything goes in each shape, the canvas, and writing it out
  LibraryFolder/     the library kept in a folder: which folder, the rounds that keep it in step, and its window
  Boards/            boards, tasks and reminders
  Updates/           updates over the air: the feed, its signature, fetching and installing
  Icon/              the app icon: its layers, shared with the Mac app, and its compiled forms
app/Heracles.Tests/  its tests
tools/build.ps1      builds, tests and packages
tools/disc-image.ps1 makes the package's disc image, and reads it back
tools/installer/     the Inno Setup script the package's installer is made from
tools/update-*.ps1   the update key, and signing the feed with it
tools/make-icon.ps1  draws the icon again after a change to its layers
tools/e2e/           the scripted checks of the real window
tools/publish.ps1    publishes a release
docs/                the design, the implementation plans, release notes
CLAUDE.md            working notes: decisions, conventions, what is and is not verified
VERSION              the app's version
```

## Data storage

The app keeps everything in `%APPDATA%\Heracles\`:

| Path | Holds |
|---|---|
| `heracles.db` | Notes, documents, boards and the search index, in SQLite |
| `images\` | Pictures, one file each, named by their content |
| `files\` | Imported PDFs, one file each, named by their content |
| `backups\` | The copy made of an earlier library before it was imported, and with a library folder the copy kept each day before anything is taken in from it (the newest five) |
| `windows.json` | The windows that were open, and their panes |

Its log is `%LOCALAPPDATA%\Heracles\heracles.log`. Beside it, in `updates\`, is what the app remembers about updates and what it has downloaded of one, and in `emoji.json` the emoji you chose lately and your skin tone: they are yours on this PC, not part of your notes.

With a library folder chosen (**File ▸ Library Location…**), that folder holds `library.heracles`, the whole library in one file that is only ever replaced whole, and `images\` and `files\` beside it. `%APPDATA%\Heracles\` stays as it is: it is this PC's working copy, which every window reads and writes, and a round every so often takes in what the folder has that this PC lacks and writes out what this PC has that the folder lacks. Which folder was chosen is kept in `library-folder.json` beside the log: it is this PC's choice, not part of the library. Stop using the folder and nothing is removed from either place.

The original Heracles app (version 0.1) kept its library in the same folder, in `heracles.sqlite`. The first time the app starts and finds that file, it copies it into `backups\`, reads the copy, and brings the library into `heracles.db`. The old file is never changed.

At its first start the app also tells Windows, for your account only, that `heracles://` links are its to open and that it has notifications to deliver (two keys under `HKEY_CURRENT_USER\Software\Classes`). Nothing needs an administrator.

To try the app on a different folder, start it with `HERACLES_DATA_DIR` set. Started that way it leaves your links and notifications alone:

```powershell
$env:HERACLES_DATA_DIR = "$env:TEMP\heracles-trial"; build\app\win-arm64\Heracles.exe
```

## Related repository

[Heracles](https://github.com/tacticalbadger/Heracles) is the Mac app: Swift over the same Rust core. It is the reference for how this app behaves.

## License

Heracles is proprietary software, not open source. Copyright (c) 2026 tacticalbadger. All rights reserved.

The source is public so that it can be read. You may download and run the released app. Copying, changing or redistributing the code or the app needs written permission. The terms are in [`LICENSE`](./LICENSE).

The list of emoji in `core/src/emoji/data.tsv` is made from Unicode's data files. Those are Unicode's, used under the Unicode License v3, whose notice is in [`core/src/emoji/UNICODE-LICENSE.txt`](./core/src/emoji/UNICODE-LICENSE.txt) and in the app (`Licenses\Unicode.txt` beside the program). That license covers Unicode's data and nothing else here.

PDFs are read, drawn and written by PDFium, which is its authors' (BSD 3-Clause and Apache 2.0, with the components it is built from under their own terms). The app carries a build of it, `pdfium.dll`, from the [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) project, and the notices of all of them are in the app, in `Licenses\PDFium.txt` beside the program.
