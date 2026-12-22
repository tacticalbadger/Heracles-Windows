//! Kept twice: two versions of what a thing says, each changed without the
//! other's change being seen, where the one that loses is too much to let
//! go. That is a note whose stored documents differ, or a task whose title
//! or notes differ. The later version stays the thing; the other becomes a
//! copy beside it, titled with the Mac whose change the winner lacked.
//!
//! A copy's id is worked out from the original's id and the losing hash,
//! and its counts are fixed ones that belong to no working copy. Two Macs
//! that settle the same case therefore make the same thing, and a copy the
//! person has deleted is joined against its own mark, not made again.
//!
//! Deciding is apart from making: `differs`, `due` and `copy_of` read only
//! what they are given; `make` writes one copy, and `keep` makes the copies
//! a join decided on.

use super::super::{Changes, query_optional};
use super::apply::{self, table};
use super::counts::Counts;
use super::identity::derived_id;
use super::join::{Decision, Key, Side};
use super::parts::{self, Kind};
use super::read::Held;
use crate::error::{CoreError, Result};
use rusqlite::types::Value;
use rusqlite::{Connection, params, params_from_iter};
use std::collections::HashMap;

/// The tag of a kept-twice copy's derived id.
const TAG: &str = "heracles-kept-twice";

/// What a copy's title says when no name is recorded for the working copy
/// whose change the winner lacked.
const ANOTHER_MAC: &str = "another Mac";

/// True if a decision settles two versions of what a note or a task says
/// that are apart and say different things: the two that might be kept
/// twice, once both have been read.
pub(super) fn differs(decision: &Decision, mine: &Side, theirs: &Side) -> bool {
    let key = decision.key();
    let (Some(here), Some(there)) = (mine.row(&key), theirs.row(&key)) else { return false };
    matches!(key.0, Kind::Note | Kind::Task) && decision.says.apart() && here.says.hash != there.says.hash
}

/// True if the losing one of two versions apart is kept twice: a note's
/// stored documents differ (one with none differs from one with one), or a
/// task's title or notes differ. Anything else is settled by the later.
pub(super) fn due(kind: Kind, mine: &Held, theirs: &Held) -> bool {
    match kind {
        Kind::Note => document(mine) != document(theirs),
        Kind::Task => ["title", "description"].iter().any(|name| field(mine, name) != field(theirs, name)),
        Kind::Column | Kind::Comment => false,
    }
}

/// A note's stored document, if it has one.
fn document(held: &Held) -> Option<&str> {
    held.beside.as_ref()?.document.as_ref().map(|written| written.content.as_str())
}

/// A task's field of what it says, by its column's name.
fn field<'a>(held: &'a Held, name: &str) -> Option<&'a Value> {
    table(Kind::Task).says.iter().position(|column| *column == name).map(|at| &held.says[at])
}

/// The id of the copy of `original` that the version saying what
/// `losing_hash` hashes becomes.
pub(super) fn copy_id(original: &str, losing_hash: &str) -> String {
    derived_id(TAG, original, losing_hash)
}

/// The copy a decision's losing version becomes, when it is to be written:
/// neither side has heard of its id. A copy that either has heard of, there
/// or marked gone, is a thing of its own, and is decided against its row as
/// anything else is.
pub(super) fn copy_of(decision: &Decision, mine: &Side, theirs: &Side) -> Option<String> {
    let key = decision.key();
    let lost = if decision.says.takes() { mine.row(&key)? } else { theirs.row(&key)? };
    let id = copy_id(&decision.id, lost.says.hash.as_deref()?);
    let copy: Key = (decision.kind, id.clone());
    (!mine.rows.contains_key(&copy) && theirs.row(&copy).is_none()).then_some(id)
}

/// The name a copy's title gives: that of the working copy whose change the
/// winner lacked, the smallest id if several, as this library records it.
pub(super) fn name(tx: &Connection, losing: &Counts, winning: &Counts) -> Result<String> {
    name_of(tx, losing.beyond(winning))
}

/// The name this library records for the working copy `copy`, or what a
/// title says when there is no working copy or it has no name.
pub(super) fn name_of(tx: &Connection, copy: Option<&str>) -> Result<String> {
    let Some(copy) = copy else { return Ok(ANOTHER_MAC.to_string()) };
    let sql = "SELECT name FROM folder_copies WHERE id = ?1";
    let named: Option<String> = query_optional(tx, sql, [copy], |row| row.get(0))?;
    Ok(named.unwrap_or_else(|| ANOTHER_MAC.to_string()))
}

/// The version that loses, as it is to be kept.
pub(super) struct Loser<'a> {
    /// What it is made of: its row, and for a note its document, pictures,
    /// PDF and kind.
    pub(super) held: &'a Held,
    /// The hash of what it says.
    pub(super) says: &'a str,
    /// The times its two parts were last counted as changed.
    pub(super) says_at: &'a str,
    pub(super) sits_at: &'a str,
}

/// Make the copy of the thing `original` that `loser` becomes, its title
/// followed by ` (from <name>)`, in the caller's write. It sits where the
/// original sits now, at the same position, and is not a favourite; its
/// times are the loser's. A copy of a note has the loser's document, at
/// revision 1, and no notes inside it; a copy of a task has no subtasks
/// and no comments.
///
/// Nothing is written if this library has heard of the copy's id already,
/// there or marked gone. Returns the copy's id when it was written.
pub(super) fn make(
    tx: &Connection,
    kind: Kind,
    original: &str,
    loser: &Loser<'_>,
    name: &str,
    changes: &mut Changes,
) -> Result<Option<String>> {
    let id = copy_id(original, loser.says);
    let table = table(kind);
    let heard: bool = tx.query_row(
        &format!(
            "SELECT EXISTS (SELECT 1 FROM folder_things WHERE kind = ?1 AND id = ?2)
                 OR EXISTS (SELECT 1 FROM {} WHERE id = ?2)",
            table.name
        ),
        params![kind.as_str(), id],
        |row| row.get(0),
    )?;
    if heard {
        return Ok(None);
    }
    let Some(titled) = table.says.iter().position(|column| *column == "title") else {
        return Err(CoreError::Join(format!("a {} is never kept twice", kind.as_str())));
    };

    let mut says = loser.held.says.clone();
    let Value::Text(title) = &says[titled] else {
        return Err(CoreError::Join(format!("the {} {original} has no title to keep twice", kind.as_str())));
    };
    says[titled] = Value::Text(format!("{title} (from {name})"));
    let sql = format!("SELECT {} FROM {} WHERE id = ?1", table.sits.join(", "), table.name);
    let mut sits: Vec<Value> = tx.query_row(&sql, [original], |row| {
        (0..table.sits.len()).map(|column| row.get(column)).collect::<rusqlite::Result<_>>()
    })?;
    if let Some(favorited) = table.sits.iter().position(|column| *column == "favorited") {
        sits[favorited] = Value::Integer(0);
    }

    let columns: Vec<&str> =
        ["id"].into_iter().chain(table.says.iter().copied()).chain(table.sits.iter().copied()).collect();
    let mut values = vec![Value::Text(id.clone())];
    values.extend(says);
    values.extend(sits);
    values.extend([Value::Text(loser.held.created_at.clone()), Value::Text(loser.held.updated_at.clone())]);
    let places: Vec<String> = (1..=values.len()).map(|place| format!("?{place}")).collect();
    tx.execute(
        &format!(
            "INSERT INTO {} ({}, created_at, updated_at) VALUES ({})",
            table.name,
            columns.join(", "),
            places.join(", ")
        ),
        params_from_iter(values),
    )?;
    match &loser.held.beside {
        Some(beside) => {
            apply::note_says(tx, &id, beside, changes)?;
            changes.note(&id);
        }
        None => {
            if let Some(Value::Text(list)) = loser.held.says.first() {
                changes.board(list);
            }
        }
    }

    // Recorded as what it now is, with counts that are no working copy's,
    // so that the next stamp counts nothing.
    let made = parts::thing(tx, kind, &id)?
        .ok_or_else(|| CoreError::Join(format!("the copy {id} of the {} {original} is not there", kind.as_str())))?;
    let kept = Counts::kept().to_json();
    tx.execute(
        "INSERT INTO folder_things (kind, id, gone, says_counts, says_hash, says_at,
                                    sits_counts, sits_hash, sits_at, seen_revision)
         VALUES (?1, ?2, 0, ?3, ?4, ?5, ?3, ?6, ?7, (SELECT revision FROM documents WHERE note_id = ?2))",
        params![kind.as_str(), id, kept, made.says, loser.says_at, made.sits, loser.sits_at],
    )?;
    Ok(Some(id))
}

/// Make each copy a join decided on, from the losing versions read before
/// anything was stored, once the original is where it will be. Returns the
/// ids of the copies made.
pub(super) fn keep(
    tx: &Connection,
    decisions: &[Decision],
    losing: &HashMap<Key, Held>,
    mine: &Side,
    theirs: &Side,
    changes: &mut Changes,
) -> Result<Vec<String>> {
    let mut made = Vec::new();
    for decision in decisions.iter().filter(|decision| decision.copy.is_some()) {
        let key = decision.key();
        let (Some(here), Some(there), Some(held)) = (mine.row(&key), theirs.row(&key), losing.get(&key)) else {
            return Err(CoreError::Join(format!("the {} {} has no losing version", key.0.as_str(), key.1)));
        };
        let (lost, won) = if decision.says.takes() { (here, there) } else { (there, here) };
        let name = name(tx, &lost.says.counts, &won.says.counts)?;
        let says = lost.says.hash.as_deref().unwrap_or_default();
        let loser = Loser { held, says, says_at: &lost.says.at, sits_at: &lost.sits.at };
        if let Some(id) = make(tx, decision.kind, &decision.id, &loser, &name, changes)? {
            made.push(id);
        }
    }
    Ok(made)
}
