//! Reading a library file for a join: what each side records, and the
//! things that are to be taken, each checked against its row as it is
//! read. Nothing here writes.

use super::super::images::{image_hash, referenced_images};
use super::super::query_optional;
use super::apply::table;
use super::counts::Counts;
use super::gone::{self, Gone};
use super::identity::board_id;
use super::join::{Decision, Key, Part, Row, Side, decide};
use super::parts::{self, Kind, Times};
use super::twice;
use crate::doc::Document;
use crate::error::{CoreError, Result};
use rusqlite::types::Value;
use rusqlite::{Connection, OptionalExtension};
use std::collections::{BTreeMap, HashMap, HashSet};

/// What a join is to do, decided before anything is stored.
pub(super) struct Plan {
    pub(super) decisions: Vec<Decision>,
    /// What is to be taken from the file, by thing.
    pub(super) held: HashMap<Key, Held>,
    /// The losing version of each thing kept twice, this Mac's or the
    /// file's, read before anything is stored.
    pub(super) losing: HashMap<Key, Held>,
    pub(super) gone: Gone,
}

/// Decide, see what is kept twice, settle what is gone against there, and
/// read from the file whatever is to be taken, a thing brought back
/// included, checking each thing against its row as it is read. What
/// cannot be taken is left for the next file, and the deciding is done
/// again without it, until every thing to be taken can be.
///
/// Every round but the last leaves something that was not left before, so
/// there are never more rounds than the file has rows, and one. A round
/// that leaves nothing new, or one round too many, is a fault here, and
/// fails the join: it must not go round for ever while it holds the store.
pub(super) fn plan(tx: &Connection, mine: &Side, theirs: &mut Side, file: &Connection) -> Result<Plan> {
    let mut held: HashMap<Key, Held> = HashMap::new();
    for _ in 0..theirs.rows.len() + 1 {
        let mut decisions = decide(mine, theirs);
        let mut left: HashSet<Key> = HashSet::new();
        // Two versions of what a thing says, apart: both are read, to see
        // whether the one that loses is kept twice.
        let mut losing: HashMap<Key, Held> = HashMap::new();
        for decision in decisions.iter_mut().filter(|decision| twice::differs(decision, mine, theirs)) {
            let key = decision.key();
            let Some(file_version) = read(file, &key, &theirs.rows[&key]) else {
                left.insert(key);
                continue;
            };
            let own_version = self::held(tx, key.0, &key.1)?
                .ok_or_else(|| CoreError::Join(format!("this Mac's {} {} cannot be read", key.0.as_str(), key.1)))?;
            if !twice::due(key.0, &own_version, &file_version) {
                continue;
            }
            decision.copy = twice::copy_of(decision, mine, theirs);
            if decision.copy.is_some() {
                losing.insert(key, if decision.says.takes() { own_version } else { file_version });
            }
        }
        let gone = gone::settle(mine, theirs, &mut decisions);
        for decision in decisions.iter().filter(|decision| decision.takes()) {
            let key = decision.key();
            if held.contains_key(&key) {
                continue;
            }
            let Some(thing) = read(file, &key, &theirs.rows[&key]) else {
                left.insert(key);
                continue;
            };
            held.insert(key, thing);
        }
        // A thing can be stored only where everything it names is: here
        // already, or taken whole in this same join. Otherwise it waits,
        // with whatever is inside it in its turn.
        let whole: HashSet<Key> =
            decisions.iter().filter(|decision| decision.takes() && !decision.here).map(Decision::key).collect();
        for decision in decisions.iter().filter(|decision| decision.takes()) {
            let key = decision.key();
            let Some(thing) = held.get(&key) else { continue };
            let placed = |named: &Key| mine.holds(named) || (whole.contains(named) && held.contains_key(named));
            if !thing.names(decision).iter().all(placed) {
                left.insert(key);
            }
        }
        if left.is_empty() {
            return Ok(Plan { decisions, held, losing, gone });
        }
        for key in &left {
            held.remove(key);
        }
        if !theirs.leave(left) {
            break;
        }
    }
    Err(CoreError::Join("what to take from the file could not be settled".to_string()))
}

/// What the file holds of a thing, if it is what the file's row says it
/// is: both parts hash to the row's hashes, and it can be stored. `None`
/// for anything else, whatever went wrong in the reading.
fn read(file: &Connection, key: &Key, recorded: &Row) -> Option<Held> {
    let thing = parts::thing(file, key.0, &key.1).ok()??;
    if recorded.says.hash.as_deref() != Some(thing.says.as_str())
        || recorded.sits.hash.as_deref() != Some(thing.sits.as_str())
    {
        return None;
    }
    held(file, key.0, &key.1).ok()?
}

/// Every row of `folder_things` in a database, by kind and id. A row that
/// cannot be read as one is no row: counts that are not counts, a thing
/// that is there with no hash, or a mark with one.
pub(super) fn rows(connection: &Connection) -> Result<BTreeMap<Key, Row>> {
    let mut statement = connection.prepare(
        "SELECT kind, id, gone, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at
         FROM folder_things",
    )?;
    let mut found = BTreeMap::new();
    let mut rows = statement.query([])?;
    while let Some(row) = rows.next()? {
        if let Some((key, row)) = row_of(row) {
            found.insert(key, row);
        }
    }
    Ok(found)
}

fn row_of(row: &rusqlite::Row<'_>) -> Option<(Key, Row)> {
    let part = |first: usize| -> Option<Part> {
        let written: String = row.get(first).ok()?;
        Some(Part {
            counts: Counts::parse(&written).ok()?,
            written,
            hash: row.get(first + 1).ok()?,
            at: row.get(first + 2).ok()?,
        })
    };
    let kind = Kind::named(&row.get::<_, String>(0).ok()?)?;
    let id: String = row.get(1).ok()?;
    let gone = match row.get::<_, i64>(2).ok()? {
        0 => false,
        1 => true,
        _ => return None,
    };
    let (says, sits) = (part(3)?, part(6)?);
    (says.hash.is_none() == gone && sits.hash.is_none() == gone).then_some(((kind, id), Row { gone, says, sits }))
}

/// When each thing a database holds was made and last changed.
pub(super) fn times(connection: &Connection) -> Result<HashMap<Key, Times>> {
    Ok(parts::listed(connection)?.into_iter().map(|(kind, id, times)| ((kind, id), times)).collect())
}

/// What each thing a database holds is inside: a note its parent, a column
/// its list, a task its parent task or else its column, a comment its task.
/// A notebook is inside nothing. The GitHub board and all that is in it
/// are left out: the board is never something staying inside a notebook.
pub(super) fn insides(connection: &Connection) -> Result<HashMap<Key, Key>> {
    let board = board_id(connection)?;
    let tables = [
        "SELECT 'note', id, 'note', parent_id FROM notes WHERE id IS NOT ?1",
        "SELECT 'column', id, 'note', todo_list_id FROM task_columns WHERE todo_list_id IS NOT ?1",
        "SELECT 'task', id, iif(parent_task_id IS NULL, 'column', 'task'), coalesce(parent_task_id, column_id)
         FROM tasks WHERE todo_list_id IS NOT ?1",
        "SELECT 'comment', task_comments.id, 'task', task_comments.task_id
         FROM task_comments
         JOIN tasks ON tasks.id = task_comments.task_id
         WHERE tasks.todo_list_id IS NOT ?1",
    ];
    let mut insides = HashMap::new();
    for sql in tables {
        let mut statement = connection.prepare(sql)?;
        let mut rows = statement.query([&board])?;
        while let Some(row) = rows.next()? {
            let text = |column: usize| row.get::<_, Option<String>>(column).ok().flatten();
            let (Some(kind), Some(id), Some(holder), Some(holder_id)) = (text(0), text(1), text(2), text(3)) else {
                continue;
            };
            if let (Some(kind), Some(holder)) = (Kind::named(&kind), Kind::named(&holder)) {
                insides.insert((kind, id), (holder, holder_id));
            }
        }
    }
    Ok(insides)
}

/// The names a library file has for working copies, by their ids. A row
/// that is not two texts is passed over.
pub(super) fn copies(file: &Connection) -> Result<Vec<(String, String)>> {
    let mut statement = file.prepare("SELECT id, name FROM folder_copies")?;
    let mut copies = Vec::new();
    let mut rows = statement.query([])?;
    while let Some(row) = rows.next()? {
        if let (Ok(id), Ok(name)) = (row.get::<_, String>(0), row.get::<_, String>(1)) {
            copies.push((id, name));
        }
    }
    Ok(copies)
}

/// A thing as a library file holds it, read whole before anything is
/// stored: each column as the file has it, text as text and a number as a
/// number.
pub(super) struct Held {
    /// The columns of what it says, in the order `table` lists them.
    pub(super) says: Vec<Value>,
    /// The columns of where it sits, in that order.
    pub(super) sits: Vec<Value>,
    pub(super) created_at: String,
    pub(super) updated_at: String,
    /// What a note has beside its row.
    pub(super) beside: Option<Beside>,
}

/// What a note says beside its row in `notes`.
pub(super) struct Beside {
    pub(super) document: Option<Written>,
    /// The file a PDF shows: its hash and whether its text may be copied,
    /// then the file's own record, its type, size and time.
    pub(super) shown: Option<Vec<Value>>,
    pub(super) whiteboard: bool,
    pub(super) mind_map: bool,
}

/// A document as the file stores it, and what follows from it.
pub(super) struct Written {
    pub(super) content: String,
    /// The pictures it uses, each with its record in the file if the file
    /// has one: its type, size and time.
    pub(super) pictures: Vec<(String, Option<Vec<Value>>)>,
    /// Its text, for the search.
    pub(super) text: String,
}

impl Held {
    /// The things this one will name once `decision` is carried out: what
    /// it is in. Each must be here for it to be stored.
    pub(super) fn names(&self, decision: &Decision) -> Vec<Key> {
        let named = |kind: Kind, value: &Value| match value {
            Value::Text(id) => Some((kind, id.clone())),
            _ => None,
        };
        let says = decision.says.takes();
        let sits = decision.sits.takes();
        // By their places in `table`: a note's parent, the list of a column
        // or a task, a task's column and its parent task, a comment's task.
        let names = match decision.kind {
            Kind::Note => vec![sits.then(|| named(Kind::Note, &self.sits[0]))],
            Kind::Column => vec![says.then(|| named(Kind::Note, &self.says[0]))],
            Kind::Task => vec![
                says.then(|| named(Kind::Note, &self.says[0])),
                sits.then(|| named(Kind::Column, &self.sits[0])),
                sits.then(|| named(Kind::Task, &self.sits[1])),
            ],
            Kind::Comment => vec![says.then(|| named(Kind::Task, &self.says[0]))],
        };
        names.into_iter().flatten().flatten().collect()
    }
}

/// Read a thing whole from a library file, or from this Mac's own database.
/// `None` if the database does not hold it, or holds a document that cannot
/// be read as one: what follows from a document cannot be worked out, so a
/// thing of a file's is left for a file whose document can be read. A PDF
/// whose file is named by what is not a hash is left the same way.
pub(super) fn held(file: &Connection, kind: Kind, id: &str) -> Result<Option<Held>> {
    let table = table(kind);
    let parts: Vec<&str> = table.says.iter().chain(table.sits).copied().collect();
    let sql = format!("SELECT created_at, updated_at, {} FROM {} WHERE id = ?1", parts.join(", "), table.name);
    let row = file
        .query_row(&sql, [id], |row| {
            let values: Vec<Value> = (0..parts.len()).map(|part| row.get(part + 2)).collect::<rusqlite::Result<_>>()?;
            Ok((row.get::<_, String>(0)?, row.get::<_, String>(1)?, values))
        })
        .optional()?;
    let Some((created_at, updated_at, mut says)) = row else { return Ok(None) };
    let sits = says.split_off(table.says.len());
    let beside = match kind {
        Kind::Note => match beside(file, id)? {
            Some(beside) => Some(beside),
            None => return Ok(None),
        },
        _ => None,
    };
    Ok(Some(Held { says, sits, created_at, updated_at, beside }))
}

/// What a note in a library file says beside its row. `None` if its
/// document cannot be read as one, or the file it shows is named by what
/// is not a hash.
fn beside(file: &Connection, id: &str) -> Result<Option<Beside>> {
    let values = |row: &rusqlite::Row<'_>| -> rusqlite::Result<Vec<Value>> {
        (0..row.as_ref().column_count()).map(|column| row.get(column)).collect()
    };
    let content: Option<String> =
        query_optional(file, "SELECT content FROM documents WHERE note_id = ?1", [id], |row| row.get(0))?;
    let document = match content {
        None => None,
        Some(content) => {
            // Read only to work out what follows from it. What is stored is
            // the string, as the file has it.
            let Ok(document) = Document::from_json(&content) else { return Ok(None) };
            let mut used = Vec::new();
            referenced_images(&document.root, &mut used);
            let mut pictures = Vec::new();
            for hash in used {
                let record = query_optional(
                    file,
                    "SELECT mime, byte_count, created_at FROM images WHERE hash = ?1",
                    [&hash],
                    values,
                )?;
                pictures.push((hash, record));
            }
            Some(Written { text: document.plain_text(), content, pictures })
        }
    };
    let shown = query_optional(
        file,
        "SELECT note_files.hash, note_files.copyable, files.mime, files.byte_count, files.created_at
         FROM note_files JOIN files ON files.hash = note_files.hash
         WHERE note_files.note_id = ?1",
        [id],
        values,
    )?;
    // A file is named by its hash, which becomes a path here: what is not a
    // hash, as a picture's is checked, leaves the thing for another file.
    if let Some(shown) = &shown
        && !matches!(shown.first(), Some(Value::Text(hash)) if image_hash(hash) == Some(hash.as_str()))
    {
        return Ok(None);
    }
    let is = |table: &str| -> Result<bool> {
        Ok(file
            .query_row(&format!("SELECT EXISTS (SELECT 1 FROM {table} WHERE note_id = ?1)"), [id], |row| row.get(0))?)
    };
    Ok(Some(Beside { document, shown, whiteboard: is("whiteboards")?, mind_map: is("mind_maps")? }))
}
