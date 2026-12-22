//! What the library-folder tests share: a Mac is a working copy in a
//! throwaway folder, with the device it says it is.
//!
//! The Macs are invented: `Study MacBook`, `Kitchen MacBook`, `Loft iMac`.

use heracles_core::doc::Document;
use heracles_core::store::DATABASE_FILE;
use heracles_core::{CoreError, Device, JoinReport, NewNote, Note, Store};
use rusqlite::types::ValueRef;
use serde_json::json;
use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};
use tempfile::TempDir;

pub const STUDY: &str = "Study MacBook";
pub const KITCHEN: &str = "Kitchen MacBook";
pub const LOFT: &str = "Loft iMac";

pub struct Mac {
    pub dir: TempDir,
    pub store: Store,
    pub device: Device,
}

/// A Mac whose hardware and name are both `name`. Its library has no id.
pub fn mac(name: &str) -> Mac {
    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path()).unwrap();
    Mac { dir, store, device: Device { hardware: name.to_string(), name: name.to_string() } }
}

/// A page whose document is one paragraph of `text`.
pub fn page(store: &Store, title: &str, text: &str) -> Note {
    let content = json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": text}]}
    ]})
    .to_string();
    store
        .create_note(NewNote { title: Some(title.to_string()), content: Some(content), ..NewNote::default() })
        .unwrap()
}

/// The document's plain text.
pub fn text_of(store: &Store, id: &str) -> String {
    let stored = store.get_document(id).unwrap().expect("the note has a document");
    Document::from_json(&stored.content).unwrap().plain_text()
}

/// A second connection to the working database, for looking.
pub fn raw(mac: &Mac) -> rusqlite::Connection {
    rusqlite::Connection::open(mac.dir.path().join(DATABASE_FILE)).unwrap()
}

/// Stamp the Mac's library at a time the test sets, so that whatever it
/// counts is recorded as changed then. True if anything was counted.
pub fn stamp_at(mac: &Mac, time: &str) -> bool {
    mac.store.folder_stamp_at(mac.device.clone(), time.to_string()).unwrap()
}

/// A library file made from the Mac's library, at a new path in its folder.
/// The library is given its id first if it has none.
pub fn file_of(mac: &Mac) -> PathBuf {
    if mac.store.folder_library_id().unwrap().is_none() {
        mac.store.folder_begin(mac.device.clone()).unwrap();
    }
    let path = mac.dir.path().join(format!("made-{}.heracles", uuid::Uuid::new_v4()));
    mac.store.folder_write_file(path.to_string_lossy().into_owned(), mac.device.clone()).unwrap();
    path
}

/// Make `to`'s library the one `from` has: "Add This Mac's Notes to It",
/// with a file made from `from`'s library. After it `to` holds what `from`
/// held as well as what it began with; `from` has not yet heard of `to`'s.
pub fn adopt(from: &Mac, to: &Mac) {
    let made = file_of(from);
    let copy = to.dir.path().join(format!("incoming-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(&made, &copy).unwrap();
    to.store.folder_add_to(copy.to_string_lossy().into_owned(), to.device.clone()).unwrap();
    std::fs::remove_file(&copy).unwrap();
    std::fs::remove_file(&made).unwrap();
}

/// A private copy of the library file at `file`, joined by `to`. The file
/// itself is left as it was.
pub fn join(to: &Mac, file: &Path) -> Result<JoinReport, CoreError> {
    let copy = to.dir.path().join(format!("incoming-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(file, &copy).unwrap();
    let report = to.store.folder_join(copy.to_string_lossy().into_owned(), to.device.clone());
    std::fs::remove_file(&copy).unwrap();
    report
}

/// `from`'s library as a file, copied, and joined by `to`.
pub fn give(from: &Mac, to: &Mac) -> JoinReport {
    let made = file_of(from);
    let report = join(to, &made)
        .unwrap_or_else(|error| panic!("{} could not take in {}'s file: {error}", to.device.name, from.device.name));
    std::fs::remove_file(&made).unwrap();
    report
}

/// Give every Mac's library to every other, round after round, until a
/// whole round passes in which no Mac held anything the file it was given
/// lacked. Twelve rounds without that is a join that never settles.
pub fn settle(macs: &[&Mac]) {
    for _ in 0..12 {
        let mut ahead = false;
        for (giver, from) in macs.iter().enumerate() {
            for (taker, to) in macs.iter().enumerate() {
                if giver != taker {
                    ahead |= give(from, to).ahead;
                }
            }
        }
        if !ahead {
            return;
        }
    }
    panic!("after twelve rounds a Mac still holds what another's file lacks");
}

/// What two Macs of one library must agree on, table by table: how many of
/// its leading columns name a row, and the columns compared. Left out are
/// the GitHub board and all that is in it, a note's key and a document's
/// revision, which are each Mac's own, and the three columns of
/// `folder_things` that are a working copy's own bookkeeping.
///
/// After what travels come what each Mac makes of it and must make the
/// same: the records of the files and pictures its notes use, the search
/// index, and the names of the working copies.
const TRAVELLING: [(&str, usize, &str); 14] = [
    (
        "notes",
        1,
        "SELECT id, kind, parent_id, title, icon, position, favorited, archived, trashed, created_at, updated_at
         FROM notes WHERE id NOT IN (SELECT note_id FROM github_board)",
    ),
    ("documents", 1, "SELECT note_id, content FROM documents WHERE note_id NOT IN (SELECT note_id FROM github_board)"),
    (
        "task_columns",
        1,
        "SELECT id, todo_list_id, name, position, created_at, updated_at
         FROM task_columns WHERE todo_list_id NOT IN (SELECT note_id FROM github_board)",
    ),
    (
        "tasks",
        1,
        "SELECT id, todo_list_id, parent_task_id, column_id, title, description, completed, position, due_date,
                deadline, priority, labels, reminders, location, created_at, updated_at
         FROM tasks WHERE todo_list_id NOT IN (SELECT note_id FROM github_board)",
    ),
    (
        "task_comments",
        1,
        "SELECT id, task_id, body, created_at, updated_at FROM task_comments
         WHERE task_id IN (SELECT id FROM tasks WHERE todo_list_id NOT IN (SELECT note_id FROM github_board))",
    ),
    ("note_files", 1, "SELECT note_id, hash, copyable FROM note_files"),
    ("whiteboards", 1, "SELECT note_id FROM whiteboards"),
    ("mind_maps", 1, "SELECT note_id FROM mind_maps"),
    ("document_images", 2, "SELECT note_id, hash FROM document_images"),
    (
        "folder_things",
        2,
        "SELECT kind, id, gone, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at FROM folder_things",
    ),
    ("files", 1, "SELECT hash, mime, byte_count FROM files WHERE hash IN (SELECT hash FROM note_files)"),
    ("images", 1, "SELECT hash, mime, byte_count FROM images WHERE hash IN (SELECT hash FROM document_images)"),
    (
        "the search index",
        1,
        "SELECT notes.id, notes_fts.title, notes_fts.body
         FROM notes JOIN notes_fts ON notes_fts.rowid = notes.key
         WHERE notes.id NOT IN (SELECT note_id FROM github_board)",
    ),
    ("folder_copies", 1, "SELECT id, name FROM folder_copies"),
];

/// The rows `sql` finds in a Mac's database, each by its key: every cell as
/// text, with its column's name. A text is quoted, so that it cannot be
/// taken for a number or for NULL.
fn rows_of(mac: &Mac, key_columns: usize, sql: &str) -> BTreeMap<String, Vec<(String, String)>> {
    let connection = raw(mac);
    let mut statement = connection.prepare(sql).unwrap();
    let names: Vec<String> = statement.column_names().map(String::from).collect();
    let mut found = BTreeMap::new();
    let mut rows = statement.query([]).unwrap();
    while let Some(row) = rows.next().unwrap() {
        let cells: Vec<String> = (0..names.len())
            .map(|index| match row.get_ref(index).unwrap() {
                ValueRef::Null => "NULL".to_string(),
                ValueRef::Integer(value) => value.to_string(),
                ValueRef::Real(value) => format!("{value:?}"),
                ValueRef::Text(value) => format!("{:?}", String::from_utf8_lossy(value)),
                ValueRef::Blob(value) => format!("blob {value:?}"),
            })
            .collect();
        found.insert(cells[..key_columns].join(" "), names.iter().cloned().zip(cells).collect());
    }
    found
}

/// Assert that two Macs hold the same things: every row that travels, in
/// every table, equal in every column that travels. If they do not, every
/// row that differs is named, with the columns it differs in.
pub fn same(a: &Mac, b: &Mac) {
    let (first, second) = (&a.device.name, &b.device.name);
    let mut differences = Vec::new();
    for (table, key_columns, sql) in TRAVELLING {
        let (ours, theirs) = (rows_of(a, key_columns, sql), rows_of(b, key_columns, sql));
        let keys: BTreeSet<&String> = ours.keys().chain(theirs.keys()).collect();
        for key in keys {
            match (ours.get(key), theirs.get(key)) {
                (Some(_), None) => differences.push(format!("{table} {key}: only {first} has it")),
                (None, Some(_)) => differences.push(format!("{table} {key}: only {second} has it")),
                (Some(one), Some(other)) => {
                    for ((column, here), (_, there)) in one.iter().zip(other) {
                        if here != there {
                            differences
                                .push(format!("{table} {key}: {column} is {here} on {first} and {there} on {second}"));
                        }
                    }
                }
                (None, None) => {}
            }
        }
    }
    assert!(differences.is_empty(), "{first} and {second} do not hold the same things:\n{}", differences.join("\n"));
}
