//! The four kinds of thing a library holds, and their two parts: what a
//! thing says and where it sits, each as a hash, and what it is inside.
//!
//! The hash is part of the library file's format. Two Macs must work out
//! the same hash from the same rows, so the fields and their order here
//! are never changed.

use super::super::notes::NOTE_KIND;
use super::identity::board_id;
use crate::error::Result;
use rusqlite::types::ValueRef;
use rusqlite::{Connection, Row};
use sha2::{Digest, Sha256};

/// A kind of thing. A library stores it as `note`, `column`, `task` or
/// `comment`.
#[doc(hidden)]
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub enum Kind {
    Note,
    Column,
    Task,
    Comment,
}

impl Kind {
    /// The kind as a library stores it.
    pub fn as_str(self) -> &'static str {
        match self {
            Kind::Note => "note",
            Kind::Column => "column",
            Kind::Task => "task",
            Kind::Comment => "comment",
        }
    }

    /// The kind a library stores as `name`, if it is one of the four.
    pub(super) fn named(name: &str) -> Option<Kind> {
        [Kind::Note, Kind::Column, Kind::Task, Kind::Comment].into_iter().find(|kind| kind.as_str() == name)
    }
}

/// A thing as a database holds it, read from the working database or from
/// a copy of a library file.
#[doc(hidden)]
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Thing {
    pub kind: Kind,
    pub id: String,
    /// The hash of what it says.
    pub says: String,
    /// The hash of where it sits. Empty for a comment, which sits nowhere
    /// of its own.
    pub sits: String,
    /// What it is inside: what, deleted, would take it too. `None` for a
    /// notebook.
    pub inside: Option<(Kind, String)>,
}

/// Every thing that travels in the database `connection` holds. The GitHub
/// board, its columns, their tasks and those tasks' comments are left out.
///
/// It uses the connection alone, so it reads a copy of another Mac's
/// library file as it reads the working database.
#[doc(hidden)]
pub fn things(connection: &Connection) -> Result<Vec<Thing>> {
    let board = board_id(connection)?;
    let mut things = notes(connection, board.as_deref(), None)?;
    things.extend(columns(connection, board.as_deref(), None)?);
    things.extend(tasks(connection, board.as_deref(), None)?);
    things.extend(comments(connection, board.as_deref(), None)?);
    Ok(things)
}

/// One thing of the database `connection` holds, read and hashed as
/// `things` reads it. `None` if the database does not hold it, or holds it
/// only as part of its GitHub board.
///
/// A join reads this way what it is about to take from a library file, and
/// nothing else: the whole of a file is never hashed to take a part of it.
pub(super) fn thing(connection: &Connection, kind: Kind, id: &str) -> Result<Option<Thing>> {
    let board = board_id(connection)?;
    let found = match kind {
        Kind::Note => notes(connection, board.as_deref(), Some(id))?,
        Kind::Column => columns(connection, board.as_deref(), Some(id))?,
        Kind::Task => tasks(connection, board.as_deref(), Some(id))?,
        Kind::Comment => comments(connection, board.as_deref(), Some(id))?,
    };
    Ok(found.into_iter().next())
}

/// When a thing's row was made, and when it was last changed. They travel
/// with the thing, and are part of neither of its parts.
#[derive(Debug, Clone, PartialEq, Eq)]
pub(super) struct Times {
    pub made: String,
    pub changed: String,
}

/// Every thing that travels in the database `connection` holds, by kind
/// and id, with the times of its row. Nothing is hashed and no document is
/// read, so this is cheap where `things` is not. A row whose times are not
/// text is left out: it is not a row a library writes.
pub(super) fn listed(connection: &Connection) -> Result<Vec<(Kind, String, Times)>> {
    let board = board_id(connection)?;
    let tables = [
        (Kind::Note, "SELECT id, created_at, updated_at FROM notes WHERE id IS NOT ?1"),
        (Kind::Column, "SELECT id, created_at, updated_at FROM task_columns WHERE todo_list_id IS NOT ?1"),
        (Kind::Task, "SELECT id, created_at, updated_at FROM tasks WHERE todo_list_id IS NOT ?1"),
        (
            Kind::Comment,
            "SELECT task_comments.id, task_comments.created_at, task_comments.updated_at
             FROM task_comments
             JOIN tasks ON tasks.id = task_comments.task_id
             WHERE tasks.todo_list_id IS NOT ?1",
        ),
    ];
    let mut listed = Vec::new();
    for (kind, sql) in tables {
        let mut statement = connection.prepare(sql)?;
        let mut rows = statement.query([&board])?;
        while let Some(row) = rows.next()? {
            let text = |column: usize| row.get::<_, String>(column).ok();
            if let (Some(id), Some(made), Some(changed)) = (text(0), text(1), text(2)) {
                listed.push((kind, id, Times { made, changed }));
            }
        }
    }
    Ok(listed)
}

/// The hash of a part: SHA-256, in lowercase hex, over each field in turn.
/// A field is its name, 0x1F, then `N` for NULL or `V`, the value's length
/// in bytes in decimal, 0x1F and the value; then 0x1E.
#[doc(hidden)]
pub fn hash(fields: &[(&str, Option<&str>)]) -> String {
    let mut hasher = Sha256::new();
    for (name, value) in fields {
        hasher.update(name.as_bytes());
        hasher.update([0x1F]);
        match value {
            None => hasher.update(b"N"),
            Some(value) => {
                hasher.update(format!("V{}", value.len()).as_bytes());
                hasher.update([0x1F]);
                hasher.update(value.as_bytes());
            }
        }
        hasher.update([0x1E]);
    }
    hasher.finalize().iter().map(|byte| format!("{byte:02x}")).collect()
}

fn notes(connection: &Connection, board: Option<&str>, only: Option<&str>) -> Result<Vec<Thing>> {
    // A note with no stored document hashes its document as NULL.
    let sql = format!(
        "SELECT notes.id, notes.title, notes.icon, {NOTE_KIND}, note_files.hash, note_files.copyable,
                notes.parent_id, notes.position, notes.favorited, notes.archived, notes.trashed,
                documents.content
         FROM notes
         LEFT JOIN note_files ON note_files.note_id = notes.id
         LEFT JOIN documents ON documents.note_id = notes.id
         WHERE notes.id IS NOT ?1 {}
         ORDER BY notes.id",
        narrowed(only, "notes.id")
    );
    read(connection, &sql, board, only, |row| {
        let says = values(row, 1..6)?;
        let sits = values(row, 6..11)?;
        Ok(note(row.get(0)?, note_says(&says, field(row, 11)?.as_deref()), &sits))
    })
}

/// Every thing that travels in this working copy's own database, as
/// `things` reads it, and each note's document revision.
///
/// It trusts one piece of this database's own bookkeeping: a document's
/// revision moves whenever its content does. A note whose document is at
/// the revision its recorded says hash was taken at, and whose other fields
/// are those this connection last hashed with that document, says what its
/// row records, and the document is not read again. A copy of another
/// Mac's file is never read this way, as its revisions are that Mac's.
pub(super) fn own_things(tx: &Connection) -> Result<Vec<(Thing, Option<i64>)>> {
    let board = board_id(tx)?;
    let board = board.as_deref();
    let mut things = own_notes(tx, board)?;
    let others = [columns(tx, board, None)?, tasks(tx, board, None)?, comments(tx, board, None)?];
    things.extend(others.into_iter().flatten().map(|thing| (thing, None)));
    Ok(things)
}

/// What this connection last worked out for each note with a document: the
/// revision, a hash of the note's other says fields, and what it said. It
/// is memory, held beside the database and never in it: a connection opened
/// again starts without it, and reads each document once.
const REMEMBERED: &str = "CREATE TEMP TABLE IF NOT EXISTS folder_said (
    id       TEXT PRIMARY KEY,
    revision INTEGER NOT NULL,
    rest     TEXT NOT NULL,
    says     TEXT NOT NULL
) WITHOUT ROWID";

/// What `own_notes` reads: each note, and the revision, memory and recorded
/// hash it is checked by. The revision is read from the sixth schema's index
/// on `documents` alone: in the table it comes after the content, and
/// reaching it there means walking each long document's overflow pages.
fn own_notes_sql() -> String {
    // What was remembered counts only while the row still records the hash
    // it was remembered with, taken at the revision the document is at now.
    format!(
        "SELECT notes.id, notes.title, notes.icon, {NOTE_KIND}, note_files.hash, note_files.copyable,
                notes.parent_id, notes.position, notes.favorited, notes.archived, notes.trashed,
                documents.revision,
                CASE WHEN documents.revision = folder_things.seen_revision
                      AND documents.revision = folder_said.revision
                      AND folder_things.says_hash = folder_said.says
                     THEN folder_said.rest END,
                folder_said.says
         FROM notes
         LEFT JOIN note_files ON note_files.note_id = notes.id
         LEFT JOIN documents INDEXED BY documents_by_revision ON documents.note_id = notes.id
         LEFT JOIN folder_things ON folder_things.kind = 'note' AND folder_things.id = notes.id
         LEFT JOIN temp.folder_said ON folder_said.id = notes.id
         WHERE notes.id IS NOT ?1
         ORDER BY notes.id"
    )
}

fn own_notes(tx: &Connection, board: Option<&str>) -> Result<Vec<(Thing, Option<i64>)>> {
    tx.execute(REMEMBERED, [])?;
    let sql = own_notes_sql();
    let mut statement = tx.prepare(&sql)?;
    let rows = statement
        .query_map([board], |row| {
            let remembered = match (row.get::<_, Option<String>>(12)?, row.get::<_, Option<String>>(13)?) {
                (Some(rest), Some(says)) => Some((rest, says)),
                _ => None,
            };
            Ok((row.get::<_, String>(0)?, values(row, 1..6)?, values(row, 6..11)?, row.get(11)?, remembered))
        })?
        .collect::<rusqlite::Result<Vec<(String, Vec<Option<String>>, Vec<Option<String>>, Option<i64>, _)>>>()?;

    let mut things = Vec::with_capacity(rows.len());
    for (id, says, sits, revision, remembered) in rows {
        let rest = hash(&named(&SAYS, &says));
        let said = match (revision, remembered) {
            (None, _) => note_says(&says, None),
            (Some(_), Some((remembered_rest, said))) if remembered_rest == rest => said,
            (Some(revision), _) => {
                let document =
                    tx.query_row("SELECT content FROM documents WHERE note_id = ?1", [&id], |row| field(row, 0))?;
                let said = note_says(&says, document.as_deref());
                tx.execute(
                    "INSERT OR REPLACE INTO temp.folder_said (id, revision, rest, says) VALUES (?1, ?2, ?3, ?4)",
                    rusqlite::params![id, revision, rest, said],
                )?;
                said
            }
        };
        things.push((note(id, said, &sits), revision));
    }
    Ok(things)
}

/// A note's fields of what it says, before its document, in their order.
const SAYS: [&str; 5] = ["title", "icon", "kind", "file", "copyable"];
/// A note's fields of where it sits, in their order.
const SITS: [&str; 5] = ["parent", "position", "favorited", "archived", "trashed"];

/// What a note says: its `SAYS` fields, then its document.
fn note_says(says: &[Option<String>], document: Option<&str>) -> String {
    let mut fields = named(&SAYS, says);
    fields.push(("document", document));
    hash(&fields)
}

/// A note, from its id, the hash of what it says and its `SITS` fields.
fn note(id: String, says: String, sits: &[Option<String>]) -> Thing {
    Thing {
        kind: Kind::Note,
        id,
        says,
        sits: hash(&named(&SITS, sits)),
        inside: sits[0].clone().map(|parent| (Kind::Note, parent)),
    }
}

/// Each value with its field's name.
fn named<'a>(names: &[&'a str], values: &'a [Option<String>]) -> Vec<(&'a str, Option<&'a str>)> {
    names.iter().zip(values).map(|(name, value)| (*name, value.as_deref())).collect()
}

/// The columns `indices` of a row as fields.
fn values(row: &Row<'_>, indices: std::ops::Range<usize>) -> rusqlite::Result<Vec<Option<String>>> {
    indices.map(|index| field(row, index)).collect()
}

fn columns(connection: &Connection, board: Option<&str>, only: Option<&str>) -> Result<Vec<Thing>> {
    let sql = format!(
        "SELECT id, todo_list_id, name, position FROM task_columns
         WHERE todo_list_id IS NOT ?1 {}
         ORDER BY id",
        narrowed(only, "id")
    );
    read(connection, &sql, board, only, |row| {
        let list: String = row.get(1)?;
        Ok(Thing {
            kind: Kind::Column,
            id: row.get(0)?,
            says: hash(&[("list", Some(&list)), ("name", field(row, 2)?.as_deref())]),
            sits: hash(&[("position", field(row, 3)?.as_deref())]),
            inside: Some((Kind::Note, list)),
        })
    })
}

fn tasks(connection: &Connection, board: Option<&str>, only: Option<&str>) -> Result<Vec<Thing>> {
    let sql = format!(
        "SELECT id, todo_list_id, title, description, completed, due_date, deadline, priority,
                labels, reminders, location,
                column_id, parent_task_id, position
         FROM tasks
         WHERE todo_list_id IS NOT ?1 {}
         ORDER BY id",
        narrowed(only, "id")
    );
    read(connection, &sql, board, only, |row| {
        let column = field(row, 11)?;
        let parent = field(row, 12)?;
        let inside = match (&parent, &column) {
            (Some(parent), _) => Some((Kind::Task, parent.clone())),
            (None, Some(column)) => Some((Kind::Column, column.clone())),
            (None, None) => None,
        };
        Ok(Thing {
            kind: Kind::Task,
            id: row.get(0)?,
            says: hash(&[
                ("list", field(row, 1)?.as_deref()),
                ("title", field(row, 2)?.as_deref()),
                ("description", field(row, 3)?.as_deref()),
                ("completed", field(row, 4)?.as_deref()),
                ("due_date", field(row, 5)?.as_deref()),
                ("deadline", field(row, 6)?.as_deref()),
                ("priority", field(row, 7)?.as_deref()),
                ("labels", field(row, 8)?.as_deref()),
                ("reminders", field(row, 9)?.as_deref()),
                ("location", field(row, 10)?.as_deref()),
            ]),
            sits: hash(&[
                ("column", column.as_deref()),
                ("parent", parent.as_deref()),
                ("position", field(row, 13)?.as_deref()),
            ]),
            inside,
        })
    })
}

fn comments(connection: &Connection, board: Option<&str>, only: Option<&str>) -> Result<Vec<Thing>> {
    let sql = format!(
        "SELECT task_comments.id, task_comments.task_id, task_comments.body
         FROM task_comments
         JOIN tasks ON tasks.id = task_comments.task_id
         WHERE tasks.todo_list_id IS NOT ?1 {}
         ORDER BY task_comments.id",
        narrowed(only, "task_comments.id")
    );
    read(connection, &sql, board, only, |row| {
        let task: String = row.get(1)?;
        Ok(Thing {
            kind: Kind::Comment,
            id: row.get(0)?,
            says: hash(&[("task", Some(&task)), ("body", field(row, 2)?.as_deref())]),
            sits: String::new(),
            inside: Some((Kind::Task, task)),
        })
    })
}

/// Run `sql`, whose first parameter is the GitHub board's id, and make a
/// thing of each row. When `only` names one thing, it is the second
/// parameter, and `sql` has been `narrowed` to it.
fn read(
    connection: &Connection,
    sql: &str,
    board: Option<&str>,
    only: Option<&str>,
    thing: impl FnMut(&Row<'_>) -> rusqlite::Result<Thing>,
) -> Result<Vec<Thing>> {
    let mut statement = connection.prepare(sql)?;
    let things = match only {
        None => statement.query_map([board], thing)?.collect::<rusqlite::Result<Vec<_>>>()?,
        Some(id) => statement.query_map([board, Some(id)], thing)?.collect::<rusqlite::Result<Vec<_>>>()?,
    };
    Ok(things)
}

/// What a reading's condition gains when only one thing is asked for: that
/// the column `id` is the second parameter. Nothing when all are read.
fn narrowed(only: Option<&str>, id: &str) -> String {
    only.map_or(String::new(), |_| format!("AND {id} = ?2"))
}

/// A column's value as a field of a hash: NULL as `None`, an integer as its
/// decimal text, text as it is. A real number or a blob is no value a
/// thing holds, and is refused rather than hashed one way on one Mac and
/// another way on the next.
fn field(row: &Row<'_>, index: usize) -> rusqlite::Result<Option<String>> {
    match row.get_ref(index)? {
        ValueRef::Null => Ok(None),
        ValueRef::Integer(number) => Ok(Some(number.to_string())),
        ValueRef::Text(_) => row.get(index).map(Some),
        other => Err(rusqlite::Error::InvalidColumnType(
            index,
            row.as_ref().column_name(index)?.to_string(),
            other.data_type(),
        )),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use super::super::super::schema;

    #[test]
    fn a_stamp_reads_the_revisions_from_the_index_alone() {
        let mut connection = Connection::open_in_memory().unwrap();
        schema::prepare(&mut connection).unwrap();
        connection.execute(REMEMBERED, []).unwrap();
        let mut statement = connection.prepare(&format!("EXPLAIN QUERY PLAN {}", own_notes_sql())).unwrap();
        let plan: Vec<String> = statement
            .query_map([None::<String>], |row| row.get(3))
            .unwrap()
            .collect::<rusqlite::Result<_>>()
            .unwrap();
        let documents: Vec<&String> = plan.iter().filter(|step| step.contains("documents")).collect();
        assert_eq!(
            documents,
            [&"SEARCH documents USING COVERING INDEX documents_by_revision (note_id=?) LEFT-JOIN".to_string()],
            "{plan:#?}"
        );
    }
}
