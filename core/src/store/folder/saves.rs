//! A save that says what it was made from. An editor names the revision of
//! the document it began from; if a join has since stored a version from
//! the folder, that version is kept as a copy beside the note, exactly as
//! a join keeps one, before the save writes over it.
//!
//! Deciding is done before the save, while the version from the folder is
//! still what is stored; the copy is made once the save has gone in, and
//! only if it changed anything. Both are in the save's own write, so no
//! join comes between them.

use super::super::Changes;
use super::parts::{self, Kind};
use super::read::{self, Held};
use super::twice::{self, Loser};
use crate::error::Result;
use rusqlite::{Connection, OptionalExtension, params};

/// The version a save is about to write over, read while it is still
/// stored, when it came from the folder after the editor began.
pub(in crate::store) struct Kept {
    note: String,
    held: Held,
    /// The hash of what the note says as it is stored.
    says: String,
    says_at: String,
    sits_at: String,
    /// The name of the working copy the stored version was taken from.
    name: String,
}

/// A note's row of `folder_things` as a save reads it: the revision a
/// document from the folder was stored at and the working copy it came
/// from, the times of its two parts, and the revision stored now.
type Bookkeeping = (Option<i64>, Option<String>, String, String, i64);

/// The version of `note` to keep before a save made from `based_on`
/// overwrites it, if one is due: a join stored the note's document after
/// that revision, and what is stored is still that document and not one
/// this Mac saved since. `None` for a note this library has never counted,
/// or never took a document of from the folder.
pub(in crate::store) fn due(tx: &Connection, note: &str, based_on: i64) -> Result<Option<Kept>> {
    let row: Option<Bookkeeping> = tx
        .query_row(
            "SELECT folder_things.taken_revision, folder_things.taken_from,
                    folder_things.says_at, folder_things.sits_at, documents.revision
             FROM folder_things JOIN documents ON documents.note_id = folder_things.id
             WHERE folder_things.kind = 'note' AND folder_things.id = ?1 AND folder_things.gone = 0",
            params![note],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?, row.get(3)?, row.get(4)?)),
        )
        .optional()?;
    let Some((Some(taken), from, says_at, sits_at, stored)) = row else { return Ok(None) };
    // A save made from the version taken, or from one after it, writes over
    // nothing it has not seen. A version stored since the one taken is this
    // Mac's own, and between two windows of one Mac the later save wins.
    if taken <= based_on || stored != taken {
        return Ok(None);
    }
    let (Some(thing), Some(held)) = (parts::thing(tx, Kind::Note, note)?, read::held(tx, Kind::Note, note)?) else {
        return Ok(None);
    };
    let name = twice::name_of(tx, from.as_deref())?;
    Ok(Some(Kept { note: note.to_string(), held, says: thing.says, says_at, sits_at, name }))
}

impl Kept {
    /// Make the copy, once the save has gone in. Nothing is made if this
    /// library has heard of the copy's id already, there or marked gone.
    /// Returns the copy's id when it was made.
    pub(in crate::store) fn keep(&self, tx: &Connection, changes: &mut Changes) -> Result<Option<String>> {
        let loser = Loser { held: &self.held, says: &self.says, says_at: &self.says_at, sits_at: &self.sits_at };
        twice::make(tx, Kind::Note, &self.note, &loser, &self.name, changes)
    }
}
