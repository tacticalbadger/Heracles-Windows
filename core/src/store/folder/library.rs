//! A different library: the folder holds another library than this one,
//! and this Mac's notes are added to it, or set aside for it. And the
//! copies of the whole library kept for safety: one before the first join
//! of a day that changes anything, and one of a library set aside.

use super::super::notes::next_position;
use super::super::{Changes, Store, lock, new_id, query_ids, query_optional};
use super::identity::{board_id, library_id, meta, set_meta};
use super::apply;
use super::join::{self, File};
use crate::error::{CoreError, Result};
use crate::folder::{Device, JoinReport, UseReport};
use rusqlite::{Connection, ErrorCode, OpenFlags, Transaction, TransactionBehavior, params};
use std::io::ErrorKind;
use std::path::{Path, PathBuf};

/// The folder in the data directory where whole copies of the library are
/// kept.
const BACKUPS: &str = "backups";

/// How many safety copies are kept.
const SAFETY_COPIES: usize = 5;

/// The ids this library had before the one it has, in the order it had
/// them, each once.
pub(super) fn former_ids(connection: &Connection) -> Result<Vec<String>> {
    match meta(connection, "former")? {
        None => Ok(Vec::new()),
        Some(text) => serde_json::from_str(&text)
            .map_err(|error| CoreError::invalid(format!("the library's former ids are not a list: {error}"))),
    }
}

/// True if a file with the library id `id` belongs to this library: it is
/// the id this library has, or one it had before.
pub(super) fn is_ours(connection: &Connection, id: Option<&str>) -> Result<bool> {
    if library_id(connection)?.as_deref() == id {
        return Ok(true);
    }
    let Some(id) = id else { return Ok(false) };
    Ok(former_ids(connection)?.iter().any(|had| had == id))
}

/// "Add This Mac's Notes to It": the file's library id becomes this
/// library's, the one it had is remembered, and the file is joined, all in
/// one write. If the join fails, none of it is stored.
pub(super) fn add_to(store: &Store, path: &str, device: &Device, now: &str) -> Result<JoinReport> {
    let file = join::open(path)?;
    let work = |tx: &Transaction, changes: &mut Changes| {
        take_id(tx, &file)?;
        join::join_in(store, tx, changes, &file, device, now, None)
    };
    let mut connection = lock(&store.connection);
    safety_copy(store, &mut connection, now, &work)?;
    store.write_holding(connection, work).map_err(join::in_its_own_words)
}

/// "Use That Library": this Mac's library is copied whole to
/// `backups/set-aside-<date and time>.db`, its pictures and PDFs beside it,
/// and then, in one write, every note but the GitHub board is deleted with
/// no mark made, what this library recorded for the folder is forgotten,
/// the file's library id is taken and no former one is kept, the file is
/// joined, and the board is put at the end of the first notebook the
/// library now has. If the copy cannot be made, nothing else is done; if
/// the join fails, none of it is stored.
pub(super) fn use_library(store: &Store, path: &str, device: &Device, now: &str) -> Result<UseReport> {
    let file = join::open(path)?;
    // The store is held from the copy to the end of the write, so that
    // nothing is deleted that the copy lacks.
    let connection = lock(&store.connection);
    let set_aside = copy_whole(&connection, store.data_dir(), &format!("set-aside-{}.db", moment(now)))?;
    let join = store
        .write_holding(connection, |tx, changes| {
            // What is deleted here may be taken again from the file under
            // the same id. The rules are checked when the write is
            // committed, and not before.
            tx.execute_batch("PRAGMA defer_foreign_keys = ON")?;
            let board = board_id(tx)?;
            if let Some(board) = &board {
                // The board is let go of its notebook, so that the notebook
                // does not take it when it goes. It is given one below.
                tx.execute("UPDATE notes SET parent_id = ?2 WHERE id = ?1", params![board, new_id()])?;
            }
            let notes = query_ids(tx, "SELECT id FROM notes WHERE id IS NOT ?1", [&board])?;
            // A note taken again keeps the revisions of its document going
            // on from where they were here, so that no window or editor is
            // ever told of a revision it has had.
            apply::remember_revisions(tx, board.as_deref())?;
            tx.execute("DELETE FROM notes WHERE id IS NOT ?1", [&board])?;
            tx.execute_batch("DELETE FROM folder_things; DELETE FROM folder_let_go;")?;
            take_id(tx, &file)?;
            // The library set aside is answered for good: no file of it, nor
            // of any library it had been, is joined into this one again.
            tx.execute("DELETE FROM folder_meta WHERE key = 'former'", [])?;
            let report = join::join_in(store, tx, changes, &file, device, now, None)?;
            apply::forget_revisions(tx)?;
            if let Some(board) = &board {
                rehouse_board(tx, board)?;
                changes.note(board);
            }
            // A note the library taken holds too is changed, not deleted.
            let held = query_ids(tx, "SELECT id FROM notes", [])?;
            changes.deleted(notes.iter().filter(|id| !held.contains(id)));
            Ok(report)
        })
        .map_err(join::in_its_own_words)?;
    Ok(UseReport { set_aside: set_aside.to_string_lossy().into_owned(), join })
}

/// Make the file's library id this library's. The id it replaces, if any,
/// is remembered among the former ids; an id that becomes this library's
/// again is no longer among them. Each is remembered once, in the order
/// they were had.
fn take_id(tx: &Connection, file: &File) -> Result<()> {
    let Some(theirs) = file.looked.library_id.as_deref() else {
        return Err(CoreError::invalid("the file is not a library file this version of Heracles can take in"));
    };
    let ours = library_id(tx)?;
    if ours.as_deref() == Some(theirs) {
        return Ok(());
    }
    let had = former_ids(tx)?;
    let mut former: Vec<String> = had.iter().filter(|id| *id != theirs).cloned().collect();
    if let Some(ours) = ours {
        former.retain(|id| *id != ours);
        former.push(ours);
    }
    if former != had {
        let former = serde_json::to_string(&former).map_err(|error| CoreError::invalid(error.to_string()))?;
        set_meta(tx, "former", &former)?;
    }
    set_meta(tx, "library", theirs)
}

/// Put the GitHub board at the end of the first notebook the library has:
/// one not in the Trash before one that is, one not archived before one
/// that is, then by position, then id.
fn rehouse_board(tx: &Connection, board: &str) -> Result<()> {
    let home: Option<String> = query_optional(
        tx,
        "SELECT id FROM notes WHERE kind = 'notebook' AND id IS NOT ?1 ORDER BY trashed, archived, position, id LIMIT 1",
        [board],
        |row| row.get(0),
    )?;
    let home = home.ok_or_else(|| CoreError::Join("no notebook to keep the GitHub board in".to_string()))?;
    tx.execute(
        "UPDATE notes SET parent_id = ?2, position = ?3 WHERE id = ?1",
        params![board, home, next_position(tx, Some(&home))?],
    )?;
    Ok(())
}

/// Before the first join of a day that changes anything, copy the library
/// whole to `backups/before-folder-<date>.db`, record the day, and keep
/// only the newest five such copies. `work` is the join, as it will be run.
///
/// On a day that has its copy, this does nothing more. Otherwise `work` is
/// run first as a trial, in a write that is undone, and whatever it would
/// have stored or deleted, the copy is made of the library as it is before
/// it. If the copy cannot be made, the join must not run, and the error is
/// returned. A trial that fails fails as the join would.
pub(super) fn safety_copy(
    store: &Store,
    connection: &mut Connection,
    now: &str,
    work: &impl Fn(&Transaction, &mut Changes) -> Result<JoinReport>,
) -> Result<()> {
    let today = &now[..10];
    if meta(connection, "safety")?.as_deref() == Some(today) {
        return Ok(());
    }
    let changes_anything = {
        // Dropped without a commit: the trial is undone, and what it would
        // have announced is never announced.
        let tx = connection.transaction_with_behavior(TransactionBehavior::Immediate)?;
        let mut changes = Changes::default();
        let report = work(&tx, &mut changes).map_err(join::in_its_own_words)?;
        report.taken > 0 || report.deleted > 0 || !report.kept_twice.is_empty() || !changes.is_empty()
    };
    if !changes_anything {
        return Ok(());
    }
    let name = format!("before-folder-{today}.db");
    let path = store.data_dir().join(BACKUPS).join(&name);
    // A copy made earlier today, by a library since put back, is the
    // library before the first join of the day, and stays. It may have
    // been cut short before its folder was whole, so what it names is kept
    // beside it again: a file kept already is left as it is. A copy found
    // for certain not to be a whole database is no copy: it is set aside,
    // never deleted, and made again. Any other doubt stops the join.
    if path.exists() {
        match whole_database(&path)? {
            Some(copy) => keep_files(&copy, store.data_dir(), &beside(&path))?,
            None => {
                std::fs::rename(&path, incomplete(&path))?;
                copy_whole(connection, store.data_dir(), &name)?;
            }
        }
    } else {
        copy_whole(connection, store.data_dir(), &name)?;
    }
    set_meta(connection, "safety", today)?;
    prune(&store.data_dir().join(BACKUPS));
    Ok(())
}

/// Copy the database whole, as the connection sees it, to `backups/<name>`
/// in the data directory, and return the copy's path. It is made outside
/// any write. Beside it a folder of the same name without `.db` keeps every
/// picture and PDF the copy's records name, so that the copy is whole by
/// itself. If that folder cannot be made whole, the copy has failed: what
/// was made of it is removed, and the error is returned.
fn copy_whole(connection: &Connection, data_dir: &Path, name: &str) -> Result<PathBuf> {
    let folder = data_dir.join(BACKUPS);
    std::fs::create_dir_all(&folder)?;
    let path = folder.join(name);
    // A copy that fails part way, as on a full disk, leaves nothing of
    // itself; a file that was there before is not its to remove.
    let there_before = path.symlink_metadata().is_ok();
    if let Err(error) = connection.execute("VACUUM INTO ?1", [path.to_string_lossy().into_owned()]) {
        if !there_before {
            let _ = std::fs::remove_file(&path);
        }
        return Err(error.into());
    }
    let beside = beside(&path);
    if let Err(error) = keep_files(connection, data_dir, &beside) {
        let _ = std::fs::remove_file(&path);
        let _ = std::fs::remove_dir_all(&beside);
        return Err(error);
    }
    Ok(path)
}

/// The copy of the database at `path`, opened to be read, if it is whole;
/// `None` if it is found for certain not to be: not a database, damaged,
/// failing its quick check, or without the tables a library has (an empty
/// file passes the check, and holds none). Any other failure is returned.
/// It is opened as a file that cannot change, so that nothing is made
/// beside it.
fn whole_database(path: &Path) -> Result<Option<Connection>> {
    let checked = Connection::open_with_flags(
        unchanging(path),
        OpenFlags::SQLITE_OPEN_READ_ONLY | OpenFlags::SQLITE_OPEN_URI | OpenFlags::SQLITE_OPEN_NO_MUTEX,
    )
    .and_then(|copy| {
        let answer = copy.query_row("PRAGMA quick_check", [], |row| row.get::<_, String>(0))?;
        let tables: i64 = copy.query_row(
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name IN ('notes', 'folder_meta')",
            [],
            |row| row.get(0),
        )?;
        Ok((copy, answer == "ok" && tables == 2))
    });
    match checked {
        Ok((copy, whole)) => Ok(whole.then_some(copy)),
        Err(rusqlite::Error::SqliteFailure(failure, _))
            if matches!(failure.code, ErrorCode::NotADatabase | ErrorCode::DatabaseCorrupt) =>
        {
            Ok(None)
        }
        Err(error) => Err(error.into()),
    }
}

/// A `file:` name for the database at `path`, read only and taken as a
/// file nothing changes, so that SQLite keeps no log or index beside it.
fn unchanging(path: &Path) -> String {
    let path = path.to_string_lossy().replace('\\', "/");
    let mut name = String::from("file:");
    if !path.starts_with('/') {
        name.push('/');
    }
    for byte in path.bytes() {
        if byte.is_ascii_alphanumeric() || b"/-._~:".contains(&byte) {
            name.push(byte as char);
        } else {
            name.push_str(&format!("%{byte:02X}"));
        }
    }
    name.push_str("?mode=ro&immutable=1");
    name
}

/// The name a copy found not whole is set aside under, in its folder:
/// `.incomplete` added to its name, and a number before that if taken.
fn incomplete(path: &Path) -> PathBuf {
    let name = path.file_name().map(|name| name.to_string_lossy().into_owned()).unwrap_or_default();
    let mut aside = path.with_file_name(format!("{name}.incomplete"));
    let mut number = 2;
    while aside.exists() {
        aside = path.with_file_name(format!("{name}.{number}.incomplete"));
        number += 1;
    }
    aside
}

/// The folder kept beside a copy of the database: its name without `.db`.
fn beside(copy: &Path) -> PathBuf {
    copy.with_extension("")
}

/// Keep in `beside`, laid out as in the data directory, every picture and
/// PDF the library's `images` and `files` tables name: a link to the same
/// bytes where one can be made, a copy where it cannot. A data directory
/// never changes a stored file, it only removes it, so what is kept is
/// never changed either. One whose file has not arrived yet is not stored,
/// and there is nothing to keep of it.
fn keep_files(connection: &Connection, data_dir: &Path, beside: &Path) -> Result<()> {
    for (table, kind) in [("files", "files"), ("images", "images")] {
        std::fs::create_dir_all(beside.join(kind))?;
        for hash in query_ids(connection, &format!("SELECT hash FROM {table} ORDER BY hash"), [])? {
            // Only a name the data directory could have stored it under.
            if hash.len() < 2 || !hash.bytes().all(|byte| byte.is_ascii_alphanumeric()) {
                continue;
            }
            let stored = data_dir.join(kind).join(&hash[..2]).join(&hash);
            if !stored.is_file() {
                continue;
            }
            let shelf = beside.join(kind).join(&hash[..2]);
            std::fs::create_dir_all(&shelf)?;
            let kept = shelf.join(&hash);
            let made = std::fs::hard_link(&stored, &kept).or_else(|error| match error.kind() {
                ErrorKind::AlreadyExists | ErrorKind::NotFound => Err(error),
                _ => std::fs::copy(&stored, &kept).map(|_| ()),
            });
            match made {
                // Kept already, or let go of since it was listed.
                Err(error) if matches!(error.kind(), ErrorKind::AlreadyExists | ErrorKind::NotFound) => {}
                made => made?,
            }
        }
    }
    Ok(())
}

/// Remove all but the newest five safety copies, by name, each with the
/// folder kept beside it, and every such folder whose copy is gone. Nothing
/// else in the folder is touched, a copy set aside as `.incomplete`
/// included. A copy or folder that cannot be removed now is removed
/// another day.
fn prune(folder: &Path) {
    let Ok(entries) = std::fs::read_dir(folder) else { return };
    let named: Vec<PathBuf> = entries
        .flatten()
        .map(|entry| entry.path())
        .filter(|path| path.file_name().and_then(|name| name.to_str()).is_some_and(|name| name.starts_with("before-folder-")))
        .collect();
    let mut copies: Vec<&PathBuf> =
        named.iter().filter(|path| path.extension().is_some_and(|extension| extension == "db")).collect();
    copies.sort();
    let surplus = copies.len().saturating_sub(SAFETY_COPIES);
    for old in &copies[..surplus] {
        let _ = std::fs::remove_file(old);
    }
    for kept in named.iter().filter(|path| path.is_dir()) {
        if !kept.with_extension("db").exists() {
            let _ = std::fs::remove_dir_all(kept);
        }
    }
}

/// A time in the stored format, `2026-12-21T10:04:05.000Z`, as
/// `2026-12-21-100405`.
fn moment(now: &str) -> String {
    let time: String = now[11..19].chars().filter(char::is_ascii_digit).collect();
    format!("{}-{time}", &now[..10])
}
