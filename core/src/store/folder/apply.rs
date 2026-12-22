//! Storing what a join decided: a thing taken whole, or one part of it,
//! written here as the library file holds it, with what follows from it.
//!
//! What is taken is stored byte for byte. It is never read and written out
//! again, so two versions of the core cannot disagree about whether a thing
//! changed. And what is stored is recorded as stamped, so that taking a
//! thing in is never itself counted as a change.

use super::super::{Changes, query_optional};
use super::counts::Counts;
use super::join::{Decision, Key, Row, Side, Verdict};
use super::parts::{self, Kind};
use super::read::{Beside, Held, Written};
use crate::doc::Document;
use crate::error::{CoreError, Result};
use rusqlite::types::Value;
use rusqlite::{Connection, params, params_from_iter};
use std::collections::{HashMap, HashSet};

/// Where a kind of thing is stored: its table, and the columns of each of
/// its two parts. What a note says has more to it than its row: its
/// document, and the rows that make it a PDF, a whiteboard or a mind map.
pub(super) struct Table {
    pub(super) name: &'static str,
    pub(super) says: &'static [&'static str],
    pub(super) sits: &'static [&'static str],
}

pub(super) fn table(kind: Kind) -> Table {
    match kind {
        Kind::Note => Table {
            name: "notes",
            says: &["title", "icon", "kind"],
            sits: &["parent_id", "position", "favorited", "archived", "trashed"],
        },
        Kind::Column => Table { name: "task_columns", says: &["todo_list_id", "name"], sits: &["position"] },
        Kind::Task => Table {
            name: "tasks",
            says: &[
                "todo_list_id",
                "title",
                "description",
                "completed",
                "due_date",
                "deadline",
                "priority",
                "labels",
                "reminders",
                "location",
            ],
            sits: &["column_id", "parent_task_id", "position"],
        },
        Kind::Comment => Table { name: "task_comments", says: &["task_id", "body"], sits: &[] },
    }
}

/// Carry out the decisions: store every part that is taken, as `held` has
/// it, and record it as the file's row does. Returns how many things were
/// stored from the file.
pub(super) fn store(
    tx: &Connection,
    decisions: &[Decision],
    held: &HashMap<Key, Held>,
    mine: &Side,
    theirs: &Side,
    changes: &mut Changes,
) -> Result<u32> {
    let mut taken = 0;
    // The notes that keep an empty document of this Mac's own.
    let mut own: HashSet<Key> = HashSet::new();
    for decision in decisions {
        let key = decision.key();
        if decision.takes() {
            let kept = thing(tx, decision, &held[&key], changes)?;
            // An empty document of this Mac's own was not taken from the
            // folder: a save made from before it writes over nothing the
            // folder sent, and keeps no empty page as a copy.
            let from_folder = if kept.own { None } else { kept.revision };
            record(tx, decision, &theirs.rows[&key], mine.rows.get(&key), from_folder)?;
            taken += 1;
            if kept.own {
                own.insert(key);
            }
        } else if decision.apart() {
            // Nothing of the file's is stored: only the counts are settled.
            record(tx, decision, &theirs.rows[&key], mine.rows.get(&key), None)?;
        }
        // The two times of a thing both hold, whatever was taken of it.
        for (column, time) in [("created_at", &decision.earlier), ("updated_at", &decision.later)] {
            if let Some(time) = time {
                let sql = format!("UPDATE {} SET {column} = ?2 WHERE id = ?1", table(decision.kind).name);
                tx.execute(&sql, params![decision.id, time])?;
            }
        }
    }

    // Once everything is in its place: say what changed, and check that
    // what was stored is what the file holds.
    let changed = |decision: &&Decision| decision.takes() || decision.earlier.is_some() || decision.later.is_some();
    for decision in decisions.iter().filter(changed) {
        announce(tx, decision, changes)?;
    }
    for decision in decisions.iter().filter(|decision| decision.takes()) {
        let key = decision.key();
        faithful(tx, decision, &theirs.rows[&key], own.contains(&key))?;
    }
    Ok(taken)
}

/// Record that a thing stays against a mark, here or in the file, once it
/// is stored: what it says is counted as the greater of the two sides'
/// counts and one more change of this working copy's. Its staying then
/// outranks the mark on every Mac. The time of what it says stays its own,
/// so that a field changed later on another Mac is not beaten by what did
/// not change. Where it sits, and the hashes, are as they are recorded.
pub(super) fn stays(tx: &Connection, key: &Key, mine: &Side, theirs: &Side, copy: &str) -> Result<()> {
    let (Some(here), Some(there)) = (mine.rows.get(key), theirs.row(key)) else {
        return Err(CoreError::Join(format!("the {} {} stays, and one side has no row of it", key.0.as_str(), key.1)));
    };
    let mut counts = here.says.counts.greater(&there.says.counts);
    counts.bump(copy);
    tx.execute(
        "UPDATE folder_things SET gone = 0, says_counts = ?3 WHERE kind = ?1 AND id = ?2",
        params![key.0.as_str(), key.1, counts.to_json()],
    )?;
    Ok(())
}

/// Record the names of the working copies a file names and this library
/// has not heard of. A name is recorded once and never changed, so a copy
/// this library has a name for keeps it, whatever the file calls it.
pub(super) fn names(tx: &Connection, copies: &[(String, String)]) -> Result<()> {
    for (id, name) in copies {
        tx.execute("INSERT OR IGNORE INTO folder_copies (id, name) VALUES (?1, ?2)", params![id, name])?;
    }
    Ok(())
}

/// What storing a note's document came to.
#[derive(Default)]
pub(super) struct Kept {
    /// The revision a document was stored at, if one was.
    revision: Option<i64>,
    /// True if the file's note has no document and this Mac's keeps an
    /// empty one. That is a change of this Mac's own, for the join's
    /// closing stamp to count: the note does not say what the file's does.
    own: bool,
}

/// Store what is taken of one thing, and say what storing its document
/// came to.
fn thing(tx: &Connection, decision: &Decision, held: &Held, changes: &mut Changes) -> Result<Kept> {
    let table = table(decision.kind);
    let says = decision.says.takes();
    let sits = decision.sits.takes();
    let mut columns: Vec<&str> = vec!["id"];
    let mut values: Vec<Value> = vec![Value::Text(decision.id.clone())];
    if says {
        columns.extend(table.says);
        values.extend(held.says.iter().cloned());
    }
    if sits {
        columns.extend(table.sits);
        values.extend(held.sits.iter().cloned());
    }

    if !decision.here {
        // A thing taken for the first time comes with the file's two
        // times. A note's key is this database's own, and is given as it
        // is stored.
        columns.extend(["created_at", "updated_at"]);
        values.extend([Value::Text(held.created_at.clone()), Value::Text(held.updated_at.clone())]);
        let places: Vec<String> = (1..=values.len()).map(|place| format!("?{place}")).collect();
        let sql = format!("INSERT INTO {} ({}) VALUES ({})", table.name, columns.join(", "), places.join(", "));
        tx.execute(&sql, params_from_iter(values))?;
    } else if columns.len() > 1 {
        // The times of a thing both hold are the decision's to settle.
        let set: Vec<String> =
            columns.iter().enumerate().skip(1).map(|(index, column)| format!("{column} = ?{}", index + 1)).collect();
        let sql = format!("UPDATE {} SET {} WHERE id = ?1", table.name, set.join(", "));
        tx.execute(&sql, params_from_iter(values))?;
    }

    match &held.beside {
        Some(beside) if says => note_says(tx, &decision.id, beside, changes),
        _ => Ok(Kept::default()),
    }
}

/// Store what a note says beside its row: the rows that make it what it
/// is, and its document.
pub(super) fn note_says(tx: &Connection, id: &str, beside: &Beside, changes: &mut Changes) -> Result<Kept> {
    match &beside.shown {
        Some(shown) => {
            tx.execute(
                "INSERT OR IGNORE INTO files (hash, mime, byte_count, created_at) VALUES (?1, ?2, ?3, ?4)",
                params![shown[0], shown[2], shown[3], shown[4]],
            )?;
            tx.execute(
                "INSERT INTO note_files (note_id, hash, copyable) VALUES (?1, ?2, ?3)
                 ON CONFLICT(note_id) DO UPDATE SET hash = excluded.hash, copyable = excluded.copyable",
                params![id, shown[0], shown[1]],
            )?;
        }
        None => {
            tx.execute("DELETE FROM note_files WHERE note_id = ?1", [id])?;
        }
    }
    for (table, is) in [("whiteboards", beside.whiteboard), ("mind_maps", beside.mind_map)] {
        let sql = if is {
            format!("INSERT OR IGNORE INTO {table} (note_id) VALUES (?1)")
        } else {
            format!("DELETE FROM {table} WHERE note_id = ?1")
        };
        tx.execute(&sql, [id])?;
    }
    document(tx, id, beside.document.as_ref(), changes)
}

/// Store a note's document as the file has it, unless that is what is
/// stored already.
///
/// A join never deletes a document. Where the file's note has none stored
/// and this Mac's has one, deleting it would start the note's revisions
/// again at numbers it has used, and no editor would see a later save as
/// newer. This Mac's becomes the empty document instead, at its next
/// revision. That is no longer what the file's note says, and is this
/// Mac's own change.
fn document(tx: &Connection, id: &str, written: Option<&Written>, changes: &mut Changes) -> Result<Kept> {
    let empty = Document::empty();
    let empty_content = empty.to_json();
    let own = written.is_none();
    let content = written.map_or(empty_content.as_str(), |written| written.content.as_str());
    let stored: Option<(i64, bool)> = query_optional(
        tx,
        "SELECT revision, content IS ?2 FROM documents WHERE note_id = ?1",
        params![id, content],
        |row| Ok((row.get(0)?, row.get(1)?)),
    )?;
    // A document cleared by "Use That Library" counts as stored still: its
    // revisions go on from the one it had.
    let had = if stored.is_none() { had_revision(tx, id)? } else { None };
    // This Mac's next revision for the note, never the file's: every window
    // sees it as newer, and the next stamp reads it again.
    let revision = match (stored, had) {
        // Neither has a document stored.
        (None, None) if own => return Ok(Kept::default()),
        (Some((_, true)), _) => return Ok(Kept { revision: None, own }),
        (None, had) => had.unwrap_or(0) + 1,
        (Some((revision, false)), _) => revision + 1,
    };
    tx.execute(
        "INSERT INTO documents (note_id, content, revision) VALUES (?1, ?2, ?3)
         ON CONFLICT(note_id) DO UPDATE SET content = excluded.content, revision = excluded.revision",
        params![id, content, revision],
    )?;
    match written {
        Some(written) => follows(tx, id, &written.pictures, &written.text)?,
        None => follows(tx, id, &[], &empty.plain_text())?,
    }
    changes.document(id, revision, None);
    Ok(Kept { revision: Some(revision), own })
}

/// The revisions of the documents a library cleared to take another's in
/// their place, by note: memory of this one write, held beside the
/// database and never in it.
const HAD: &str = "CREATE TEMP TABLE IF NOT EXISTS folder_had (
    id       TEXT PRIMARY KEY,
    revision INTEGER NOT NULL
) WITHOUT ROWID";

/// Before the library's notes are cleared for another's: remember the
/// revision each note's document is at, but the GitHub board's, so that a
/// document taken for the note again is stored above it.
pub(super) fn remember_revisions(tx: &Connection, board: Option<&str>) -> Result<()> {
    tx.execute(HAD, [])?;
    tx.execute("DELETE FROM temp.folder_had", [])?;
    tx.execute(
        "INSERT INTO temp.folder_had (id, revision) SELECT note_id, revision FROM documents WHERE note_id IS NOT ?1",
        [board],
    )?;
    Ok(())
}

/// Once the other library is taken: forget the revisions remembered.
pub(super) fn forget_revisions(tx: &Connection) -> Result<()> {
    tx.execute("DROP TABLE IF EXISTS temp.folder_had", [])?;
    Ok(())
}

/// The revision the note's document had before the library was cleared, if
/// it was and the note had one.
fn had_revision(tx: &Connection, id: &str) -> Result<Option<i64>> {
    let remembering: Option<i64> = query_optional(
        tx,
        "SELECT 1 FROM sqlite_temp_master WHERE type = 'table' AND name = 'folder_had'",
        [],
        |row| row.get(0),
    )?;
    if remembering.is_none() {
        return Ok(None);
    }
    query_optional(tx, "SELECT revision FROM temp.folder_had WHERE id = ?1", [id], |row| row.get(0))
}

/// What follows from a note's document: which pictures it uses, each
/// picture's record if this library has none, and its text in the search
/// index. The index's title is kept by the triggers on `notes`.
fn follows(tx: &Connection, id: &str, pictures: &[(String, Option<Vec<Value>>)], text: &str) -> Result<()> {
    tx.execute("DELETE FROM document_images WHERE note_id = ?1", [id])?;
    for (hash, record) in pictures {
        tx.execute("INSERT INTO document_images (note_id, hash) VALUES (?1, ?2)", params![id, hash])?;
        if let Some(record) = record {
            tx.execute(
                "INSERT OR IGNORE INTO images (hash, mime, byte_count, created_at) VALUES (?1, ?2, ?3, ?4)",
                params![hash, record[0], record[1], record[2]],
            )?;
        }
    }
    tx.execute(
        "UPDATE notes_fts SET body = ?2 WHERE rowid = (SELECT key FROM notes WHERE id = ?1)",
        params![id, text],
    )?;
    Ok(())
}

/// Record what was taken as the file's row has it, so that the next stamp
/// counts nothing: the counts, the hash and the time of each part taken.
/// Of a part that was apart, the counts recorded are the greater of each,
/// and the time the later; of one kept, nothing else changes.
/// The last three columns are this working copy's own: the revision the
/// note's document is at, and, when a document was stored, the revision it
/// was stored at and the working copy it came from.
fn record(tx: &Connection, decision: &Decision, theirs: &Row, mine: Option<&Row>, stored: Option<i64>) -> Result<()> {
    let (kind, id) = (decision.kind.as_str(), &decision.id);
    if !decision.here {
        // A thing brought back against this Mac's own mark replaces the
        // mark. Where it sits keeps the greater of the two counts: a move
        // this Mac made before it deleted the thing stays counted, and a
        // later file that has seen the move is not taken for one that has
        // seen changes this Mac has lost.
        let sits = match mine {
            Some(mark) => mark.sits.counts.greater(&theirs.sits.counts).to_json(),
            None => theirs.sits.written.clone(),
        };
        tx.execute(
            "INSERT OR REPLACE INTO folder_things (kind, id, gone, says_counts, says_hash, says_at,
                                                   sits_counts, sits_hash, sits_at)
             VALUES (?1, ?2, 0, ?3, ?4, ?5, ?6, ?7, ?8)",
            params![
                kind,
                id,
                theirs.says.written,
                theirs.says.hash,
                theirs.says.at,
                sits,
                theirs.sits.hash,
                theirs.sits.at
            ],
        )?;
    } else {
        for (part, verdict) in [("says", decision.says), ("sits", decision.sits)] {
            let (theirs, mine) = match part {
                "says" => (&theirs.says, mine.map(|mine| &mine.says)),
                _ => (&theirs.sits, mine.map(|mine| &mine.sits)),
            };
            let greater = || mine.map_or_else(|| theirs.counts.clone(), |mine| mine.counts.greater(&theirs.counts));
            let (counts, hash) = match verdict {
                Verdict::Take => (theirs.written.clone(), theirs.hash.as_ref()),
                Verdict::TakeLater => (greater().to_json(), theirs.hash.as_ref()),
                Verdict::KeepLater => {
                    let at = mine.map_or(&theirs.at, |mine| &mine.at).max(&theirs.at);
                    let sql = format!(
                        "UPDATE folder_things SET {part}_counts = ?3, {part}_at = ?4 WHERE kind = ?1 AND id = ?2"
                    );
                    tx.execute(&sql, params![kind, id, greater().to_json(), at])?;
                    continue;
                }
                Verdict::Keep | Verdict::Unsettled => continue,
            };
            let sql = format!(
                "UPDATE folder_things SET {part}_counts = ?3, {part}_hash = ?4, {part}_at = ?5
                 WHERE kind = ?1 AND id = ?2"
            );
            tx.execute(&sql, params![kind, id, counts, hash, theirs.at])?;
        }
    }

    if decision.kind == Kind::Note {
        tx.execute(
            "UPDATE folder_things SET seen_revision = (SELECT revision FROM documents WHERE note_id = ?1)
             WHERE kind = 'note' AND id = ?1",
            [id],
        )?;
    }
    if let Some(revision) = stored {
        // The working copy whose change this Mac lacked: the smallest, if
        // there are several.
        let nothing = Counts::default();
        let from = theirs.says.counts.beyond(mine.map_or(&nothing, |mine| &mine.says.counts));
        tx.execute(
            "UPDATE folder_things SET taken_revision = ?2, taken_from = ?3 WHERE kind = 'note' AND id = ?1",
            params![id, revision, from],
        )?;
    }
    Ok(())
}

/// Tell the windows of a thing that was stored, or whose time moved: a
/// note by its id, anything else by the list it belongs to.
fn announce(tx: &Connection, decision: &Decision, changes: &mut Changes) -> Result<()> {
    let list = match decision.kind {
        Kind::Note => {
            changes.note(&decision.id);
            return Ok(());
        }
        Kind::Column => "SELECT todo_list_id FROM task_columns WHERE id = ?1",
        Kind::Task => "SELECT todo_list_id FROM tasks WHERE id = ?1",
        Kind::Comment => {
            "SELECT tasks.todo_list_id FROM task_comments
             JOIN tasks ON tasks.id = task_comments.task_id
             WHERE task_comments.id = ?1"
        }
    };
    if let Some(list) = query_optional(tx, list, [&decision.id], |row| row.get::<_, String>(0))? {
        changes.board(&list);
    }
    Ok(())
}

/// Check that what was stored of a thing is what the file holds: read back
/// and hashed as a stamp would, each part taken must hash to the file's
/// row. Anything else would be counted by the next stamp as a change made
/// here, and sent to every Mac as one. The join fails instead.
///
/// One thing is meant to be counted so, and what it says is not checked: a
/// note that keeps an empty document of this Mac's `own` where the file's
/// has none.
fn faithful(tx: &Connection, decision: &Decision, theirs: &Row, own: bool) -> Result<()> {
    let stored = parts::thing(tx, decision.kind, &decision.id)?;
    let says = decision.says.takes() && !own;
    let agrees = stored.is_some_and(|stored| {
        (!says || theirs.says.hash.as_deref() == Some(stored.says.as_str()))
            && (!decision.sits.takes() || theirs.sits.hash.as_deref() == Some(stored.sits.as_str()))
    });
    if agrees {
        return Ok(());
    }
    Err(CoreError::Join(format!(
        "what was stored of the {} {} is not what the file holds",
        decision.kind.as_str(),
        decision.id
    )))
}

#[cfg(test)]
mod tests {
    use super::super::join::Part;
    use super::*;
    use crate::model::NewNote;
    use crate::store::Store;

    #[test]
    fn what_was_stored_must_hash_to_the_files_row() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path()).unwrap();
        let page = store.create_note(NewNote { title: Some("Garden plan".to_string()), ..NewNote::default() }).unwrap();
        let part = |hash: &str| Part {
            counts: Counts::default(),
            written: "{}".to_string(),
            hash: Some(hash.to_string()),
            at: "2026-12-21T10:00:00.000Z".to_string(),
        };
        let row = |says: &str, sits: &str| Row { gone: false, says: part(says), sits: part(sits) };
        let whole = Decision {
            kind: Kind::Note,
            id: page.id,
            here: true,
            says: Verdict::Take,
            sits: Verdict::Take,
            earlier: None,
            later: None,
            copy: None,
        };
        let says_only = Decision { sits: Verdict::Keep, ..whole.clone() };
        let nowhere = Decision { id: "no such note".to_string(), ..whole.clone() };

        store
            .read(|connection| {
                let stored = parts::thing(connection, Kind::Note, &whole.id)?.expect("the page is there");
                assert!(faithful(connection, &whole, &row(&stored.says, &stored.sits), false).is_ok());
                // A part that was not taken is this Mac's own, and is not checked.
                assert!(faithful(connection, &says_only, &row(&stored.says, "another hash"), false).is_ok());
                // Nor is what a note says, when it keeps an empty document
                // of this Mac's own. Where it sits is checked all the same.
                assert!(faithful(connection, &whole, &row("another hash", &stored.sits), true).is_ok());
                for (decision, file, own) in [
                    (&whole, row("another hash", &stored.sits), false),
                    (&whole, row(&stored.says, "another hash"), false),
                    (&whole, row(&stored.says, "another hash"), true),
                    (&says_only, row("another hash", &stored.sits), false),
                    (&nowhere, row(&stored.says, &stored.sits), false),
                ] {
                    let refused = faithful(connection, decision, &file, own);
                    assert!(matches!(refused, Err(CoreError::Join(_))), "{decision:?}: {refused:?}");
                }
                Ok(())
            })
            .unwrap();
    }
}
