//! Deleting what a join decided to delete: exactly those things, lowest
//! first, and the marks a join records. Whatever the database's cascade
//! would take beside them, the join is undone instead.

use super::super::notes::next_position;
use super::super::{Changes, Store, query_ids, query_optional};
use super::apply::table;
use super::identity::board_id;
use super::join::{Key, Row, Side};
use super::parts::Kind;
use crate::error::{CoreError, Result};
use rusqlite::{Connection, params};
use std::cmp::Reverse;
use std::collections::{BTreeSet, HashMap};

/// Delete exactly the things in `doomed`, each before what it is inside,
/// and return how many went. If any other thing of the four kinds went with
/// them, the join fails, and its write is undone.
///
/// Each thing deleted is then recorded as the file's mark has it, so that
/// the next stamp counts nothing.
pub(super) fn delete(
    store: &Store,
    tx: &Connection,
    doomed: &BTreeSet<Key>,
    places: &HashMap<Key, Key>,
    theirs: &Side,
    changes: &mut Changes,
) -> Result<u32> {
    if doomed.is_empty() {
        return Ok(0);
    }
    rehouse_board(tx, doomed, changes)?;

    let mut order: Vec<&Key> = doomed.iter().collect();
    order.sort_by_key(|key| (Reverse(depth(key, places)), *key));
    let before = held(tx)?;
    let mut notes = Vec::new();
    for key in order {
        if key.0 == Kind::Note {
            notes.push(key.1.clone());
        } else if let Some(list) = list_of(tx, key)? {
            changes.board(&list);
        }
        tx.execute(&format!("DELETE FROM {} WHERE id = ?1", table(key.0).name), [&key.1])?;
    }
    let went = before - held(tx)?;
    if went != doomed.len() as i64 {
        return Err(CoreError::Join(format!(
            "{} named to be deleted, and {went} would have gone: the database would have taken what was not named",
            doomed.len()
        )));
    }

    // A PDF's file goes with the last note that showed it, as when a note
    // is deleted here.
    store.forget_unshown_files(tx, changes)?;
    changes.deleted(&notes);
    for key in doomed {
        if let Some(mark) = theirs.row(key).filter(|row| row.gone) {
            record(tx, key, mark)?;
        }
    }
    Ok(u32::try_from(doomed.len()).unwrap_or(u32::MAX))
}

/// Record a mark as it is given: the thing is gone, with these counts and
/// times, and no hashes. Whatever this Mac recorded of it before is
/// replaced, its own bookkeeping included.
pub(super) fn record(tx: &Connection, key: &Key, mark: &Row) -> Result<()> {
    tx.execute(
        "INSERT INTO folder_things (kind, id, gone, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at)
         VALUES (?1, ?2, 1, ?3, NULL, ?4, ?5, NULL, ?6)
         ON CONFLICT (kind, id) DO UPDATE
         SET gone = 1, says_counts = excluded.says_counts, says_hash = NULL, says_at = excluded.says_at,
             sits_counts = excluded.sits_counts, sits_hash = NULL, sits_at = excluded.sits_at,
             seen_revision = NULL, taken_revision = NULL, taken_from = NULL",
        params![key.0.as_str(), key.1, mark.says.written, mark.says.at, mark.sits.written, mark.sits.at],
    )?;
    Ok(())
}

/// The GitHub board is never deleted by a join, and never keeps a notebook
/// from being deleted. If it is in a notebook that is to be deleted, it is
/// moved first to the end of the first notebook that stays: by position,
/// then id, and one not in the trash before one that is, and one not
/// archived before one that is.
fn rehouse_board(tx: &Connection, doomed: &BTreeSet<Key>, changes: &mut Changes) -> Result<()> {
    let Some(board) = board_id(tx)? else { return Ok(()) };
    let parent: Option<String> =
        query_optional(tx, "SELECT parent_id FROM notes WHERE id = ?1", [&board], |row| row.get(0))?.flatten();
    if !parent.is_some_and(|parent| doomed.contains(&(Kind::Note, parent))) {
        return Ok(());
    }
    let notebooks = query_ids(tx, "SELECT id FROM notes WHERE kind = 'notebook' ORDER BY trashed, archived, position, id", [])?;
    let home = notebooks
        .into_iter()
        .find(|id| !doomed.contains(&(Kind::Note, id.clone())))
        .ok_or_else(|| CoreError::Join("no notebook stays to keep the GitHub board in".to_string()))?;
    tx.execute(
        "UPDATE notes SET parent_id = ?2, position = ?3 WHERE id = ?1",
        params![board, home, next_position(tx, Some(&home))?],
    )?;
    changes.note(&board);
    Ok(())
}

/// How many things of the four kinds the database holds, the GitHub
/// board's among them.
fn held(tx: &Connection) -> Result<i64> {
    Ok(tx.query_row(
        "SELECT (SELECT count(*) FROM notes) + (SELECT count(*) FROM task_columns)
              + (SELECT count(*) FROM tasks) + (SELECT count(*) FROM task_comments)",
        [],
        |row| row.get(0),
    )?)
}

/// How far down a thing is: how many things it will be inside, one in
/// another, after this join.
fn depth(key: &Key, places: &HashMap<Key, Key>) -> usize {
    let mut depth = 0;
    let mut above = places.get(key);
    // Two things can be inside each other until a join's putting right;
    // a chain longer than every place there is goes round, and is cut.
    while let Some(holder) = above
        && depth <= places.len()
    {
        depth += 1;
        above = places.get(holder);
    }
    depth
}

/// The list a column, task or comment belongs to.
fn list_of(tx: &Connection, key: &Key) -> Result<Option<String>> {
    let sql = match key.0 {
        Kind::Note => return Ok(None),
        Kind::Column => "SELECT todo_list_id FROM task_columns WHERE id = ?1",
        Kind::Task => "SELECT todo_list_id FROM tasks WHERE id = ?1",
        Kind::Comment => {
            "SELECT tasks.todo_list_id FROM task_comments
             JOIN tasks ON tasks.id = task_comments.task_id
             WHERE task_comments.id = ?1"
        }
    };
    query_optional(tx, sql, [&key.1], |row| row.get(0))
}
