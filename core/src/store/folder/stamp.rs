//! Noticing changes. Before anything is shared, every thing that travels is
//! looked at, and where a part's hash is not the one recorded, that part's
//! count for this working copy goes up by one. Changes are found by
//! comparing what is stored, never by trusting the code that wrote them, so
//! a way of changing a note added later cannot be forgotten.

use super::super::notes::SIBLING_ORDER;
use super::counts::Counts;
use super::identity::{board_id, meta, set_meta};
use super::parts::{Kind, own_things};
use crate::error::Result;
use rusqlite::{Connection, params};
use std::collections::{BTreeMap, HashMap, HashSet};

/// Stamp every thing for the working copy `copy` at the time `now`, in the
/// caller's transaction. True if anything was counted.
pub(super) fn stamp(tx: &Connection, copy: &str, now: &str) -> Result<bool> {
    tidy(tx)?;
    let mut recorded = recorded(tx)?;
    let mut counted = false;

    for (thing, revision) in own_things(tx)? {
        let comment = thing.kind == Kind::Comment;
        let Some(mut row) = recorded.remove(&(thing.kind.as_str().to_string(), thing.id.clone())) else {
            // Never seen before: counted once, in each part it has.
            let mut says_counts = Counts::default();
            says_counts.bump(copy);
            let sits_counts = if comment { Counts::default() } else { says_counts.clone() };
            tx.execute(
                "INSERT INTO folder_things (kind, id, gone, says_counts, says_hash, says_at,
                                            sits_counts, sits_hash, sits_at, seen_revision)
                 VALUES (?1, ?2, 0, ?3, ?4, ?5, ?6, ?7, ?5, ?8)",
                params![
                    thing.kind.as_str(),
                    thing.id,
                    says_counts.to_json(),
                    thing.says,
                    now,
                    sits_counts.to_json(),
                    thing.sits,
                    revision
                ],
            )?;
            counted = true;
            continue;
        };

        // A thing marked gone that is here again (an undo of this Mac's
        // own) says something again. It is back where it sat, so where it
        // sits is not counted: its hash is recorded again, and nothing more.
        let says_changed = row.gone || row.says_hash.as_deref() != Some(thing.says.as_str());
        let sits_changed = !comment && !row.gone && row.sits_hash.as_deref() != Some(thing.sits.as_str());
        if says_changed {
            row.says_counts.bump(copy);
            row.says_at = now.to_string();
        }
        if sits_changed {
            row.sits_counts.bump(copy);
            row.sits_at = now.to_string();
        }
        if !(says_changed || sits_changed || row.gone || row.seen_revision != revision) {
            continue;
        }
        tx.execute(
            "UPDATE folder_things
             SET gone = 0, says_counts = ?3, says_hash = ?4, says_at = ?5,
                 sits_counts = ?6, sits_hash = ?7, sits_at = ?8, seen_revision = ?9
             WHERE kind = ?1 AND id = ?2",
            params![
                thing.kind.as_str(),
                thing.id,
                row.says_counts.to_json(),
                thing.says,
                row.says_at,
                row.sits_counts.to_json(),
                thing.sits,
                row.sits_at,
                revision
            ],
        )?;
        counted |= says_changed || sits_changed;
    }

    // What is left was here at the last stamp and is not now. A row already
    // gone stays as it is, for good.
    for ((kind, id), mut row) in recorded {
        if row.gone {
            continue;
        }
        row.says_counts.bump(copy);
        tx.execute(
            "UPDATE folder_things
             SET gone = 1, says_counts = ?3, says_hash = NULL, says_at = ?4, sits_hash = NULL, seen_revision = NULL
             WHERE kind = ?1 AND id = ?2",
            params![kind, id, row.says_counts.to_json(), now],
        )?;
        counted = true;
    }
    Ok(counted)
}

/// A row of `folder_things` as this working copy recorded it.
struct Recorded {
    gone: bool,
    says_counts: Counts,
    says_hash: Option<String>,
    says_at: String,
    sits_counts: Counts,
    sits_hash: Option<String>,
    sits_at: String,
    seen_revision: Option<i64>,
}

/// Every row recorded, by kind and id.
fn recorded(tx: &Connection) -> Result<HashMap<(String, String), Recorded>> {
    let mut statement = tx.prepare(
        "SELECT kind, id, gone, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at, seen_revision
         FROM folder_things",
    )?;
    let rows = statement
        .query_map([], |row| {
            Ok((
                (row.get(0)?, row.get(1)?),
                Recorded {
                    gone: row.get::<_, i64>(2)? == 1,
                    says_counts: Counts::parse(&row.get::<_, String>(3)?)?,
                    says_hash: row.get(4)?,
                    says_at: row.get(5)?,
                    sits_counts: Counts::parse(&row.get::<_, String>(6)?)?,
                    sits_hash: row.get(7)?,
                    sits_at: row.get(8)?,
                    seen_revision: row.get(9)?,
                },
            ))
        })?
        .collect::<rusqlite::Result<HashMap<_, _>>>()?;
    Ok(rows)
}

/// The first time a library is stamped, siblings that share a position are
/// given positions of their own, `0…n-1` in the order they are shown, so
/// that two Macs never have to settle a tie. Only groups with a tie are
/// touched, and the GitHub board is left as it is.
fn tidy(tx: &Connection) -> Result<()> {
    if meta(tx, "tidied")?.is_some() {
        return Ok(());
    }
    let board = board_id(tx)?;
    let siblings = [
        (
            format!("SELECT parent_id, id, position FROM notes WHERE id IS NOT ?1 {SIBLING_ORDER}"),
            "UPDATE notes SET position = ?2 WHERE id = ?1",
        ),
        (
            "SELECT todo_list_id, id, position FROM task_columns WHERE todo_list_id IS NOT ?1
             ORDER BY position, created_at, rowid"
                .to_string(),
            "UPDATE task_columns SET position = ?2 WHERE id = ?1",
        ),
        // A card's siblings share its column, a subtask's its parent task.
        (
            "SELECT coalesce('task ' || parent_task_id, 'column ' || column_id), id, position
             FROM tasks WHERE todo_list_id IS NOT ?1
             ORDER BY position, created_at, rowid"
                .to_string(),
            "UPDATE tasks SET position = ?2 WHERE id = ?1",
        ),
    ];
    for (select, update) in siblings {
        // Rows come in the order shown, so each group keeps it.
        let mut groups: BTreeMap<Option<String>, Vec<(String, i64)>> = BTreeMap::new();
        let mut statement = tx.prepare(&select)?;
        let mut rows = statement.query([&board])?;
        while let Some(row) = rows.next()? {
            groups.entry(row.get(0)?).or_default().push((row.get(1)?, row.get(2)?));
        }
        for siblings in groups.values() {
            let mut positions = HashSet::new();
            if siblings.iter().all(|(_, position)| positions.insert(*position)) {
                continue;
            }
            for (position, (id, old)) in siblings.iter().enumerate() {
                if *old != position as i64 {
                    tx.execute(update, params![id, position as i64])?;
                }
            }
        }
    }
    set_meta(tx, "tidied", "1")
}
