//! The library file: a whole copy of the database in one file, with no log
//! beside it, carrying the stamp of exactly what is in it. And the look at
//! such a file that says whether it may be taken in.

use super::super::{Store, lock, new_id, query_optional, schema};
use super::identity::{copy_id, library_id, meta, never_used, set_meta};
use super::stamp::stamp;
use crate::error::{CoreError, Result};
use crate::folder::{Device, LibraryFile, LibraryFileState};
use rusqlite::{Connection, OpenFlags, TransactionBehavior};
use std::cell::Cell;
use std::collections::HashMap;
use std::sync::{LazyLock, Mutex};

/// Make the library file at `path` and return its id.
///
/// The store is held from the stamp to the last byte of the copy, so a
/// change cannot slip in between and travel with no count. Nothing is
/// announced: nothing the windows show has changed.
pub(super) fn write(store: &Store, path: &str, device: &Device, now: &str) -> Result<String> {
    let id = {
        let mut connection = lock(&store.connection);
        let tx = connection.transaction_with_behavior(TransactionBehavior::Immediate)?;
        if library_id(&tx)?.is_none() {
            return Err(CoreError::invalid("the library has no folder, so it makes no library file"));
        }
        let copy = copy_id(&tx, device)?;
        stamp(&tx, &copy, now)?;
        let id = new_id();
        set_meta(&tx, "file", &id)?;
        tx.commit()?;

        // The copy is made from the database as the connection sees it, log
        // and all; the log is folded in first so that it stays short.
        connection.query_row("PRAGMA wal_checkpoint(TRUNCATE)", [], |_| Ok(()))?;
        match std::fs::remove_file(path) {
            Err(error) if error.kind() != std::io::ErrorKind::NotFound => return Err(error.into()),
            _ => {}
        }
        connection.execute("VACUUM INTO ?1", [path])?;
        id
    };

    // The copy keeps the working copy's way of logging. A file that travels
    // keeps none, so that whoever opens it makes nothing beside it.
    let made = Connection::open_with_flags(path, OpenFlags::SQLITE_OPEN_READ_WRITE | OpenFlags::SQLITE_OPEN_NO_MUTEX)?;
    made.pragma_update(None, "journal_mode", "DELETE")?;
    made.close().map_err(|(_, error)| error)?;
    Ok(id)
}

/// Look at the library file at `path`, a private copy that this may change.
/// Whatever goes wrong, the file is `Unreadable`.
///
/// A copy found good is remembered, by its path and its mark, so that a
/// join of it a moment later need not check it whole again.
pub(crate) fn inspect(path: &str) -> LibraryFile {
    forget_gone();
    let before = mark(path);
    let file = described(look(path, true));
    if file.state == LibraryFileState::Good
        && let Some(before) = before
        && mark(path) == Some(before)
    {
        // The bytes checked are the bytes still there: nothing wrote to the
        // file while it was being checked.
        lock(&CHECKED).insert(path.to_string(), before);
    }
    file
}

/// Look at the library file at `path` to join it. A copy this process
/// found good with `inspect`, and that has not changed since, is not
/// checked whole again; any other file is checked as `inspect` checks it.
/// Either way the copy is forgotten.
pub(super) fn inspect_to_join(path: &str) -> LibraryFile {
    let remembered = lock(&CHECKED).remove(path);
    let unchanged = remembered.is_some() && mark(path) == remembered;
    described(look(path, !unchanged))
}

/// What a look found, said as the app is told it.
fn described(found: Result<Option<LibraryFile>>) -> LibraryFile {
    let state = |state| LibraryFile { state, library_id: None, file_id: None, written_by: None, never_used: false };
    match found {
        Ok(Some(file)) => file,
        Ok(None) => state(LibraryFileState::Newer),
        Err(_) => state(LibraryFileState::Unreadable),
    }
}

/// The private copies this process has checked whole and found good, by
/// path, each with its mark as it was checked. A copy is remembered only in
/// this process, and is forgotten when it is joined, or once it is no
/// longer there.
static CHECKED: LazyLock<Mutex<HashMap<String, Mark>>> = LazyLock::new(Mutex::default);

/// Forget the copies that are no longer there: swept away by a look, or
/// removed by anything else. What is remembered cannot grow without end.
pub(super) fn forget_gone() {
    lock(&CHECKED).retain(|path, _| std::path::Path::new(path).exists());
}

/// True if this process remembers the copy at `path` as checked whole and
/// found good, for the core's tests.
#[doc(hidden)]
pub fn remembers(path: &str) -> bool {
    lock(&CHECKED).contains_key(path)
}

/// What tells one state of a file from another without reading it: its
/// size, when it was last written to the nanosecond, when anything about
/// it last changed to the nanosecond, and its number and its disk's. The
/// last change time is set by the system alone: a program can set a file's
/// time of writing back, and not that one.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Mark {
    size: u64,
    modified: (i64, i64),
    changed: (i64, i64),
    number: (u64, u64),
}

/// The mark of the file at `path`, or `None` if there is none to be had.
#[cfg(unix)]
fn mark(path: &str) -> Option<Mark> {
    use std::os::unix::fs::MetadataExt;
    let metadata = std::fs::metadata(path).ok()?;
    Some(Mark {
        size: metadata.size(),
        modified: (metadata.mtime(), metadata.mtime_nsec()),
        changed: (metadata.ctime(), metadata.ctime_nsec()),
        number: (metadata.dev(), metadata.ino()),
    })
}

/// On Windows the same, as the system tells it of the file while it is
/// open. Its times are whole counts of the system's own, with no part of a
/// second beside them.
#[cfg(windows)]
fn mark(path: &str) -> Option<Mark> {
    let told = super::number::told(std::path::Path::new(path))?;
    Some(Mark {
        size: told.size,
        modified: (told.written, 0),
        changed: (told.changed, 0),
        number: (told.disk, told.file),
    })
}

/// Elsewhere a file has no mark, so no copy is remembered, and a join
/// checks every file whole.
#[cfg(not(any(unix, windows)))]
fn mark(_: &str) -> Option<Mark> {
    None
}

thread_local! {
    /// How many times this thread has checked a library file whole.
    static WHOLE_CHECKS: Cell<u64> = const { Cell::new(0) };
}

/// How many times the calling thread has checked a library file whole, for
/// the core's tests.
#[doc(hidden)]
pub fn whole_checks() -> u64 {
    WHOLE_CHECKS.with(Cell::get)
}

/// The file as it was found, `None` if it is newer than this build, or an
/// error for anything that makes it unreadable. `whole` is false only for a
/// copy found good a moment ago, whose whole-file checks are not run again.
fn look(path: &str, whole: bool) -> Result<Option<LibraryFile>> {
    // Opened without being made: a file that is not there stays not there.
    let mut connection =
        Connection::open_with_flags(path, OpenFlags::SQLITE_OPEN_READ_WRITE | OpenFlags::SQLITE_OPEN_NO_MUTEX)?;

    // Read before anything that could change the file.
    let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0))?;
    let present = schema::present_version();
    if version > present {
        // Newer only if it is a Heracles library: one with a library id.
        // Another program's database with a high number of its own is
        // unreadable, as any file that is not a library is.
        if library_id(&connection)?.is_none() {
            return Err(CoreError::invalid("the file is not a library file"));
        }
        return Ok(None);
    }
    if version < present {
        // The sixth schema is the first a library file can have, so nothing
        // can be brought forward yet. This is untested until there is a
        // seventh.
        schema::prepare(&mut connection)?;
    }

    if whole {
        WHOLE_CHECKS.with(|checks| checks.set(checks.get() + 1));
        let checked: String = connection.query_row("PRAGMA quick_check", [], |row| row.get(0))?;
        if checked != "ok" {
            return Err(CoreError::invalid("the library file is damaged"));
        }
    }
    // A file with no `folder_meta` at all, another program's or an older
    // Heracles database, errors here as well, and is unreadable the same.
    let Some(library) = library_id(&connection)? else {
        return Err(CoreError::invalid("the file is not a library file"));
    };
    if whole {
        let broken = query_optional(&connection, "PRAGMA foreign_key_check", [], |_| Ok(()))?;
        if broken.is_some() {
            return Err(CoreError::invalid("the library file names what it does not hold"));
        }
    }

    let written_by = query_optional(
        &connection,
        "SELECT name FROM folder_copies WHERE id = (SELECT value FROM folder_meta WHERE key = 'copy')",
        [],
        |row| row.get(0),
    )?;
    Ok(Some(LibraryFile {
        state: LibraryFileState::Good,
        library_id: Some(library),
        file_id: meta(&connection, "file")?,
        written_by,
        never_used: never_used(&connection)?,
    }))
}
