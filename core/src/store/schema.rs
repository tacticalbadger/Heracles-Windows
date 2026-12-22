//! The database schema and how a connection is set up.
//!
//! The rules the original app enforced in its own code live in the schema
//! here: foreign keys cascade deletes, and `CHECK` constraints hold the
//! invariants that a bug could otherwise break.

use crate::error::{CoreError, Result};
use rusqlite::Connection;

/// Each entry moves the schema one version forward. `PRAGMA user_version`
/// records how many have run. Never edit an entry that has shipped: add one.
const MIGRATIONS: &[&str] = &[V1, V2, V3, V4, V5, V6];

const V1: &str = r#"
CREATE TABLE notes (
    -- An integer key so the search index has a stable rowid to share.
    key        INTEGER PRIMARY KEY,
    id         TEXT NOT NULL UNIQUE,
    kind       TEXT NOT NULL CHECK (kind IN ('notebook', 'section', 'page', 'todolist')),
    parent_id  TEXT REFERENCES notes(id) ON DELETE CASCADE,
    title      TEXT NOT NULL,
    icon       TEXT,
    position   INTEGER NOT NULL DEFAULT 0,
    favorited  INTEGER NOT NULL DEFAULT 0 CHECK (favorited IN (0, 1)),
    archived   INTEGER NOT NULL DEFAULT 0 CHECK (archived IN (0, 1)),
    trashed    INTEGER NOT NULL DEFAULT 0 CHECK (trashed IN (0, 1)),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    -- Notebooks sit at the top level, and nothing else does.
    CHECK ((kind = 'notebook') = (parent_id IS NULL)),
    CHECK (parent_id IS NULL OR parent_id <> id)
);
CREATE INDEX notes_by_parent ON notes(parent_id, position);

-- Content lives apart from the note row, so listing notes never reads it.
CREATE TABLE documents (
    note_id  TEXT PRIMARY KEY REFERENCES notes(id) ON DELETE CASCADE,
    content  TEXT NOT NULL,
    revision INTEGER NOT NULL
) WITHOUT ROWID;

-- Search index. Its rowid is the note's key. Triggers keep titles in step,
-- and saving a document writes the body.
CREATE VIRTUAL TABLE notes_fts USING fts5(
    title, body,
    tokenize = 'unicode61 remove_diacritics 2',
    prefix = '2 3 4'
);
CREATE TRIGGER notes_fts_insert AFTER INSERT ON notes BEGIN
    INSERT INTO notes_fts(rowid, title, body) VALUES (new.key, new.title, '');
END;
CREATE TRIGGER notes_fts_title AFTER UPDATE OF title ON notes BEGIN
    UPDATE notes_fts SET title = new.title WHERE rowid = new.key;
END;
CREATE TRIGGER notes_fts_delete AFTER DELETE ON notes BEGIN
    DELETE FROM notes_fts WHERE rowid = old.key;
END;

CREATE TABLE task_columns (
    id           TEXT PRIMARY KEY,
    todo_list_id TEXT NOT NULL REFERENCES notes(id) ON DELETE CASCADE,
    name         TEXT NOT NULL,
    position     INTEGER NOT NULL DEFAULT 0,
    created_at   TEXT NOT NULL,
    updated_at   TEXT NOT NULL
);
CREATE INDEX task_columns_by_list ON task_columns(todo_list_id, position);

CREATE TABLE tasks (
    id             TEXT PRIMARY KEY,
    todo_list_id   TEXT NOT NULL REFERENCES notes(id) ON DELETE CASCADE,
    parent_task_id TEXT REFERENCES tasks(id) ON DELETE CASCADE,
    column_id      TEXT REFERENCES task_columns(id) ON DELETE CASCADE,
    title          TEXT NOT NULL DEFAULT '',
    description    TEXT NOT NULL DEFAULT '',
    completed      INTEGER NOT NULL DEFAULT 0 CHECK (completed IN (0, 1)),
    position       INTEGER NOT NULL DEFAULT 0,
    due_date       TEXT,
    deadline       TEXT,
    priority       INTEGER NOT NULL DEFAULT 4 CHECK (priority BETWEEN 1 AND 4),
    labels         TEXT NOT NULL DEFAULT '[]' CHECK (json_valid(labels)),
    reminders      TEXT NOT NULL DEFAULT '[]' CHECK (json_valid(reminders)),
    location       TEXT,
    created_at     TEXT NOT NULL,
    updated_at     TEXT NOT NULL,
    -- A card sits in a column. A subtask sits under its parent. Never both,
    -- never neither, so no task can be stored where the board cannot show it.
    CHECK ((parent_task_id IS NULL) <> (column_id IS NULL))
);
CREATE INDEX tasks_by_list ON tasks(todo_list_id);
CREATE INDEX tasks_by_parent ON tasks(parent_task_id, position);
CREATE INDEX tasks_by_column ON tasks(column_id, position);

CREATE TABLE task_comments (
    id         TEXT PRIMARY KEY,
    task_id    TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
    body       TEXT NOT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);
CREATE INDEX task_comments_by_task ON task_comments(task_id, created_at);

-- Images are files named by the SHA-256 of their bytes. This table records
-- what each one is, and `document_images` which notes still use it.
CREATE TABLE images (
    hash       TEXT PRIMARY KEY,
    mime       TEXT NOT NULL,
    byte_count INTEGER NOT NULL,
    created_at TEXT NOT NULL
) WITHOUT ROWID;

CREATE TABLE document_images (
    note_id TEXT NOT NULL REFERENCES notes(id) ON DELETE CASCADE,
    hash    TEXT NOT NULL,
    PRIMARY KEY (note_id, hash)
) WITHOUT ROWID;
CREATE INDEX document_images_by_hash ON document_images(hash);

CREATE TABLE settings (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
) WITHOUT ROWID;
"#;

/// The GitHub board. It adds tables and alters none: a to-do board, its
/// columns and its tasks are stored exactly as they were.
///
/// The board is a `todolist` note underneath, so its cards are ordinary
/// tasks in ordinary columns. What makes it the GitHub board is its row in
/// `github_board`, and what makes a task an issue's card is its row in
/// `github_issues`.
const V2: &str = r#"
-- The library's one GitHub board. The key can only be 1, so there is never
-- a second.
CREATE TABLE github_board (
    one     INTEGER PRIMARY KEY CHECK (one = 1),
    note_id TEXT NOT NULL UNIQUE REFERENCES notes(id) ON DELETE CASCADE
);

-- Which of the eight each of the board's columns is. A column is known by
-- this, not by its name.
CREATE TABLE github_columns (
    column_id TEXT PRIMARY KEY REFERENCES task_columns(id) ON DELETE CASCADE,
    role      TEXT NOT NULL CHECK (role IN ('new', 'backlog', 'todo', 'in_progress', 'in_review',
                                            'done', 'not_planned', 'duplicate'))
) WITHOUT ROWID;

-- The repositories GitHub has listed for the sign-in, by GitHub's own id,
-- which survives a rename. They go with the board, so a fresh board starts
-- from GitHub again.
CREATE TABLE github_repos (
    id         INTEGER PRIMARY KEY,
    board_id   TEXT NOT NULL REFERENCES notes(id) ON DELETE CASCADE,
    owner      TEXT NOT NULL,
    name       TEXT NOT NULL,
    -- In the last complete listing, with issues switched on, not archived.
    visible    INTEGER NOT NULL DEFAULT 1 CHECK (visible IN (0, 1)),
    -- GitHub's time of the newest change seen. The next look asks for what
    -- changed since.
    cursor     TEXT,
    -- The tag GitHub gave its last answer to exactly that question, to ask
    -- again for nothing when nothing has changed.
    etag       TEXT,
    -- When a look at it last ran to the end. NULL until the first has.
    looked_at  TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

-- What ties a card to its issue, and what GitHub last said of the issue
-- that a task has no place for. The title, the labels and whether it is
-- closed are on the task itself.
CREATE TABLE github_issues (
    task_id          TEXT PRIMARY KEY REFERENCES tasks(id) ON DELETE CASCADE,
    -- GitHub's id for the issue. An issue has one card.
    issue_id         INTEGER NOT NULL UNIQUE,
    repo_id          INTEGER NOT NULL REFERENCES github_repos(id) ON DELETE CASCADE,
    number           INTEGER NOT NULL,
    state            TEXT NOT NULL CHECK (state IN ('open', 'closed')),
    state_reason     TEXT,
    status_name      TEXT,
    status_category  TEXT,
    body             TEXT NOT NULL DEFAULT '',
    -- A description being written, kept here until it is sent, and the
    -- description as GitHub had it when the writing began.
    body_draft       TEXT,
    body_draft_base  TEXT,
    author           TEXT NOT NULL DEFAULT '',
    comment_count    INTEGER NOT NULL DEFAULT 0,
    -- The issue was deleted on GitHub, or moved to another repository.
    gone             INTEGER NOT NULL DEFAULT 0 CHECK (gone IN (0, 1)),
    issue_created_at TEXT NOT NULL,
    issue_updated_at TEXT NOT NULL,
    closed_at        TEXT
) WITHOUT ROWID;
CREATE INDEX github_issues_by_repo ON github_issues(repo_id, number);

-- An issue's comments as GitHub last listed them, by GitHub's own id.
CREATE TABLE github_comments (
    comment_id INTEGER PRIMARY KEY,
    task_id    TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
    author     TEXT NOT NULL,
    author_id  INTEGER,
    body       TEXT NOT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);
CREATE INDEX github_comments_by_task ON github_comments(task_id, comment_id);
"#;

/// Files kept whole. It adds tables and alters none.
///
/// A note that shows a file, a PDF, is a `page` underneath: its document is
/// the file's text, so search finds it as it finds any page. What makes it
/// a PDF is its row in `note_files`.
const V3: &str = r#"
-- Files kept whole, named by the SHA-256 of their bytes, as images are.
CREATE TABLE files (
    hash       TEXT PRIMARY KEY,
    mime       TEXT NOT NULL,
    byte_count INTEGER NOT NULL,
    created_at TEXT NOT NULL
) WITHOUT ROWID;

-- The file a note shows instead of its text. A note has at most one.
CREATE TABLE note_files (
    note_id  TEXT PRIMARY KEY REFERENCES notes(id) ON DELETE CASCADE,
    hash     TEXT NOT NULL REFERENCES files(hash),
    -- Whether the file lets its text be copied out of it.
    copyable INTEGER NOT NULL DEFAULT 1 CHECK (copyable IN (0, 1))
) WITHOUT ROWID;
CREATE INDEX note_files_by_hash ON note_files(hash);
"#;

/// Whiteboards. It adds a table and alters none.
///
/// A whiteboard is a `page` underneath. Its document holds the things on
/// the board, as nodes the core keeps without knowing them, so it is saved,
/// searched and copied as a page's is. What makes it a whiteboard is its
/// row here.
const V4: &str = r#"
CREATE TABLE whiteboards (
    note_id TEXT PRIMARY KEY REFERENCES notes(id) ON DELETE CASCADE
) WITHOUT ROWID;
"#;

/// Mind maps. It adds a table and alters none.
///
/// A mind map is a `page` underneath. Its document holds the topics side by
/// side, each naming its parent, as nodes the core keeps without knowing
/// them, so it is saved, searched and copied as a page's is. What makes it
/// a mind map is its row here.
const V5: &str = r#"
CREATE TABLE mind_maps (
    note_id TEXT PRIMARY KEY REFERENCES notes(id) ON DELETE CASCADE
) WITHOUT ROWID;
"#;

/// A library kept in a folder. It adds four tables and alters none.
///
/// `folder_things` holds, for every note, column, task and comment, what
/// each working copy has said of it (counts), a hash of each of its two
/// parts, a time and a gone mark. The last three columns are this working
/// copy's own bookkeeping, and a reader of a library file ignores them.
/// `folder_copies` names the working copies, `folder_meta` holds the
/// library's id and this working copy's, and `folder_let_go` holds the
/// hashes of files the working copy has put aside.
///
/// It also adds one index, `documents_by_revision`, so that a stamp reads
/// every document's revision from the index alone. In the table the
/// revision comes after the content, and reading it there means walking
/// each long document's overflow pages.
const V6: &str = r#"
CREATE TABLE folder_things (
    kind        TEXT NOT NULL CHECK (kind IN ('note', 'column', 'task', 'comment')),
    id          TEXT NOT NULL,
    gone        INTEGER NOT NULL DEFAULT 0 CHECK (gone IN (0, 1)),
    says_counts TEXT NOT NULL CHECK (json_valid(says_counts)),
    says_hash   TEXT,                 -- NULL when gone
    says_at     TEXT NOT NULL,
    sits_counts TEXT NOT NULL CHECK (json_valid(sits_counts)),
    sits_hash   TEXT,                 -- NULL when gone; '' for a comment
    sits_at     TEXT NOT NULL,
    -- This working copy's own bookkeeping. A reader ignores all three.
    seen_revision  INTEGER,           -- the document revision says_hash was taken at
    taken_revision INTEGER,           -- the revision a document from the folder was stored at
    taken_from     TEXT,              -- the working copy it came from
    PRIMARY KEY (kind, id)
) WITHOUT ROWID;
CREATE TABLE folder_copies (id TEXT PRIMARY KEY, name TEXT NOT NULL) WITHOUT ROWID;
CREATE TABLE folder_meta (key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
CREATE TABLE folder_let_go (hash TEXT PRIMARY KEY) WITHOUT ROWID;
CREATE INDEX documents_by_revision ON documents(note_id, revision);
"#;

/// The schema this build writes: how many migrations it knows.
pub(crate) fn present_version() -> u32 {
    MIGRATIONS.len() as u32
}

/// Configure a fresh connection and bring the schema up to date.
pub(crate) fn prepare(connection: &mut Connection) -> Result<()> {
    // WAL lets a crash lose at most the write in flight, never the file.
    connection.pragma_update(None, "journal_mode", "WAL")?;
    connection.pragma_update(None, "synchronous", "NORMAL")?;
    connection.pragma_update(None, "foreign_keys", true)?;
    connection.busy_timeout(std::time::Duration::from_secs(5))?;

    let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0))?;
    let version = version as usize;
    if version > MIGRATIONS.len() {
        return Err(CoreError::invalid(format!(
            "this library was written by a newer version of Heracles (schema {version}, this build knows {})",
            MIGRATIONS.len()
        )));
    }
    for (index, migration) in MIGRATIONS.iter().enumerate().skip(version) {
        let tx = connection.transaction()?;
        tx.execute_batch(migration)?;
        tx.pragma_update(None, "user_version", (index + 1) as u32)?;
        tx.commit()?;
    }
    // A database an earlier build of the sixth schema made may lack the
    // index that schema now adds, and a stamp reads by it.
    if version == 6 {
        connection.execute_batch("CREATE INDEX IF NOT EXISTS documents_by_revision ON documents(note_id, revision)")?;
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use rusqlite::types::ValueRef;

    /// What the first schema made.
    const FIRST: &[&str] =
        &["notes", "documents", "task_columns", "tasks", "task_comments", "images", "document_images", "settings"];
    /// What the second added to it.
    const SECOND: &[&str] = &["github_board", "github_columns", "github_repos", "github_issues", "github_comments"];
    /// What the third added.
    const THIRD: &[&str] = &["files", "note_files"];
    /// What the fourth added.
    const FOURTH: &[&str] = &["whiteboards"];
    /// What the fifth added.
    const FIFTH: &[&str] = &["mind_maps"];
    /// What the sixth added.
    const SIXTH: &[&str] = &["folder_things", "folder_copies", "folder_meta", "folder_let_go"];

    /// Everything in `tables`, as text: how each of them, and each index
    /// and trigger on them, is defined, and every row in every one.
    fn everything(connection: &Connection, tables: &[&str]) -> Vec<String> {
        let mut lines = Vec::new();
        let mut dump = |sql: &str| {
            let mut statement = connection.prepare(sql).unwrap();
            let width = statement.column_count();
            let mut rows = statement.query([]).unwrap();
            while let Some(row) = rows.next().unwrap() {
                let cells: Vec<String> = (0..width)
                    .map(|index| match row.get_ref(index).unwrap() {
                        ValueRef::Null => "NULL".to_string(),
                        ValueRef::Integer(value) => value.to_string(),
                        ValueRef::Real(value) => value.to_string(),
                        ValueRef::Text(value) => String::from_utf8_lossy(value).into_owned(),
                        ValueRef::Blob(value) => format!("{value:?}"),
                    })
                    .collect();
                lines.push(format!("{sql}: {}", cells.join(" | ")));
            }
        };
        // By the table each belongs to: an index SQLite makes by itself is
        // named for SQLite, not for its table. The search index keeps its
        // parts in tables named for it.
        let named: Vec<String> = tables.iter().map(|table| format!("'{table}'")).collect();
        dump(&format!(
            "SELECT name, sql FROM sqlite_master WHERE tbl_name IN ({}) OR tbl_name LIKE 'notes_fts%' ORDER BY name",
            named.join(", ")
        ));
        for table in tables {
            // By every column, so a table of one is ordered too.
            let columns: i64 = connection
                .query_row(&format!("SELECT COUNT(*) FROM pragma_table_info('{table}')"), [], |row| row.get(0))
                .unwrap();
            let order: Vec<String> = (1..=columns).map(|column| column.to_string()).collect();
            dump(&format!("SELECT * FROM {table} ORDER BY {}", order.join(", ")));
        }
        dump("SELECT rowid, title, body FROM notes_fts ORDER BY rowid");
        lines
    }

    /// Everything in `tables` after the sixth schema has run, but for the
    /// index it adds on `documents`, which must be there, once.
    fn come_forward(connection: &Connection, tables: &[&str]) -> Vec<String> {
        let mut lines = everything(connection, tables);
        let index = |line: &String| line.contains("documents_by_revision");
        assert_eq!(lines.iter().filter(|line| index(line)).count(), 1, "the sixth schema's index on documents");
        lines.retain(|line| !index(line));
        lines
    }

    #[test]
    fn a_database_at_the_sixth_schema_without_its_index_is_given_it() {
        let mut connection = Connection::open_in_memory().unwrap();
        prepare(&mut connection).unwrap();
        // As a database made by an earlier build of the sixth schema is.
        connection.execute_batch("DROP INDEX documents_by_revision").unwrap();

        prepare(&mut connection).unwrap();

        let indexes: i64 = connection
            .query_row(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'documents_by_revision'",
                [],
                |row| row.get(0),
            )
            .unwrap();
        assert_eq!(indexes, 1);
        let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0)).unwrap();
        assert_eq!(version, 6);
    }

    fn count(connection: &Connection, table: &str) -> i64 {
        connection.query_row(&format!("SELECT COUNT(*) FROM {table}"), [], |row| row.get(0)).unwrap()
    }

    #[test]
    fn a_library_from_the_first_schema_comes_forward_with_everything_as_it_was() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("heracles.db");
        {
            let connection = Connection::open(&path).unwrap();
            connection.pragma_update(None, "foreign_keys", true).unwrap();
            connection.execute_batch(V1).unwrap();
            connection.pragma_update(None, "user_version", 1).unwrap();
            connection
                .execute_batch(
                    "INSERT INTO notes (id, kind, parent_id, title, position, created_at, updated_at) VALUES
                         ('nb', 'notebook', NULL, 'Notebook', 0, '2026-01-01T00:00:00.000Z', '2026-01-01T00:00:00.000Z'),
                         ('pg', 'page', 'nb', 'Garden plan', 0, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z'),
                         ('td', 'todolist', 'nb', 'Trip', 1, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z');
                     INSERT INTO documents (note_id, content, revision) VALUES ('pg', '{\"type\":\"doc\",\"content\":[]}', 3);
                     UPDATE notes_fts SET body = 'Beans by the wall' WHERE rowid = (SELECT key FROM notes WHERE id = 'pg');
                     INSERT INTO task_columns (id, todo_list_id, name, position, created_at, updated_at) VALUES
                         ('c1', 'td', 'Up Next', 0, '2026-01-02T00:00:00.000Z', '2026-01-02T00:00:00.000Z'),
                         ('c2', 'td', 'Done', 1, '2026-01-02T00:00:00.000Z', '2026-01-02T00:00:00.000Z');
                     INSERT INTO tasks (id, todo_list_id, parent_task_id, column_id, title, description, completed, position,
                                        due_date, priority, labels, reminders, location, created_at, updated_at) VALUES
                         ('t1', 'td', NULL, 'c1', 'Book the ferry', 'Ask about the car', 0, 0, '2026-12-01T09:00:00.000Z', 2,
                          '[\"travel\"]', '[\"2026-11-30T08:00:00.000Z\"]', 'Harbour', '2026-01-02T00:00:00.000Z', '2026-01-04T00:00:00.000Z'),
                         ('t2', 'td', 't1', NULL, 'Count the pegs', '', 1, 0, NULL, 4, '[]', '[]', NULL,
                          '2026-01-02T00:00:00.000Z', '2026-01-02T00:00:00.000Z');
                     INSERT INTO task_comments (id, task_id, body, created_at, updated_at) VALUES
                         ('m1', 't1', 'Sails at nine', '2026-01-05T00:00:00.000Z', '2026-01-05T00:00:00.000Z');
                     INSERT INTO images (hash, mime, byte_count, created_at) VALUES ('abc123', 'image/png', 12, '2026-01-02T00:00:00.000Z');
                     INSERT INTO document_images (note_id, hash) VALUES ('pg', 'abc123');
                     INSERT INTO settings (key, value) VALUES ('theme', 'dark');",
                )
                .unwrap();
        }
        let before = everything(&Connection::open(&path).unwrap(), FIRST);
        // The sample is really there: three notes, two tasks, and the rest.
        assert!(before.iter().any(|line| line.contains("Book the ferry") && line.contains("Harbour")));
        assert!(before.iter().any(|line| line.contains("Beans by the wall")));

        let mut connection = Connection::open(&path).unwrap();
        prepare(&mut connection).unwrap();

        assert_eq!(come_forward(&connection, FIRST), before);
        // What the GitHub board needs is there beside it, and empty, and so
        // is what a kept file needs.
        for table in SECOND.iter().chain(THIRD).chain(FOURTH).chain(FIFTH).chain(SIXTH) {
            assert_eq!(count(&connection, table), 0, "{table}");
        }
        // Opened again, nothing is run a second time.
        drop(connection);
        let mut again = Connection::open(&path).unwrap();
        prepare(&mut again).unwrap();
        assert_eq!(come_forward(&again, FIRST), before);
    }

    #[test]
    fn a_library_from_the_second_schema_comes_forward_with_everything_as_it_was() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("heracles.db");
        {
            let connection = Connection::open(&path).unwrap();
            connection.pragma_update(None, "foreign_keys", true).unwrap();
            connection.execute_batch(V1).unwrap();
            connection.execute_batch(V2).unwrap();
            connection.pragma_update(None, "user_version", 2).unwrap();
            connection
                .execute_batch(
                    "INSERT INTO notes (id, kind, parent_id, title, position, created_at, updated_at) VALUES
                         ('nb', 'notebook', NULL, 'Notebook', 0, '2026-01-01T00:00:00.000Z', '2026-01-01T00:00:00.000Z'),
                         ('pg', 'page', 'nb', 'Garden plan', 0, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z'),
                         ('gh', 'todolist', 'nb', 'GitHub Issues', 1, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z');
                     INSERT INTO documents (note_id, content, revision) VALUES ('pg', '{\"type\":\"doc\",\"content\":[]}', 3);
                     UPDATE notes_fts SET body = 'Beans by the wall' WHERE rowid = (SELECT key FROM notes WHERE id = 'pg');
                     INSERT INTO github_board (one, note_id) VALUES (1, 'gh');
                     INSERT INTO task_columns (id, todo_list_id, name, position, created_at, updated_at) VALUES
                         ('c1', 'gh', 'New', 0, '2026-01-02T00:00:00.000Z', '2026-01-02T00:00:00.000Z');
                     INSERT INTO github_columns (column_id, role) VALUES ('c1', 'new');
                     INSERT INTO github_repos (id, board_id, owner, name, created_at, updated_at) VALUES
                         (7001, 'gh', 'fernhill', 'almanac', '2026-01-02T00:00:00.000Z', '2026-01-02T00:00:00.000Z');",
                )
                .unwrap();
        }
        let both: Vec<&str> = FIRST.iter().chain(SECOND).copied().collect();
        let before = everything(&Connection::open(&path).unwrap(), &both);
        assert!(before.iter().any(|line| line.contains("fernhill") && line.contains("almanac")));
        assert!(before.iter().any(|line| line.contains("Beans by the wall")));

        let mut connection = Connection::open(&path).unwrap();
        prepare(&mut connection).unwrap();

        assert_eq!(come_forward(&connection, &both), before);
        let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0)).unwrap();
        assert_eq!(version as usize, MIGRATIONS.len());
        // What a kept file, a whiteboard and a mind map need is there beside it, and empty.
        for table in THIRD.iter().chain(FOURTH).chain(FIFTH).chain(SIXTH) {
            assert_eq!(count(&connection, table), 0, "{table}");
        }
    }

    #[test]
    fn a_library_from_the_third_schema_comes_forward_with_everything_as_it_was() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("heracles.db");
        {
            let connection = Connection::open(&path).unwrap();
            connection.pragma_update(None, "foreign_keys", true).unwrap();
            for migration in [V1, V2, V3] {
                connection.execute_batch(migration).unwrap();
            }
            connection.pragma_update(None, "user_version", 3).unwrap();
            connection
                .execute_batch(
                    "INSERT INTO notes (id, kind, parent_id, title, position, created_at, updated_at) VALUES
                         ('nb', 'notebook', NULL, 'Notebook', 0, '2026-01-01T00:00:00.000Z', '2026-01-01T00:00:00.000Z'),
                         ('pg', 'page', 'nb', 'Garden plan', 0, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z'),
                         ('pdf', 'page', 'nb', 'Ferry timetable', 1, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z');
                     INSERT INTO documents (note_id, content, revision) VALUES ('pdf', '{\"type\":\"doc\",\"content\":[]}', 1);
                     UPDATE notes_fts SET body = 'Morning 07:40' WHERE rowid = (SELECT key FROM notes WHERE id = 'pdf');
                     INSERT INTO files (hash, mime, byte_count, created_at) VALUES ('abc123', 'application/pdf', 12, '2026-01-02T00:00:00.000Z');
                     INSERT INTO note_files (note_id, hash, copyable) VALUES ('pdf', 'abc123', 0);",
                )
                .unwrap();
        }
        let all: Vec<&str> = FIRST.iter().chain(SECOND).chain(THIRD).copied().collect();
        let before = everything(&Connection::open(&path).unwrap(), &all);
        assert!(before.iter().any(|line| line.contains("abc123") && line.contains("application/pdf")));

        let mut connection = Connection::open(&path).unwrap();
        prepare(&mut connection).unwrap();

        assert_eq!(come_forward(&connection, &all), before);
        let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0)).unwrap();
        assert_eq!(version as usize, MIGRATIONS.len());
        assert_eq!(count(&connection, "whiteboards"), 0);
        for table in FIFTH.iter().chain(SIXTH) {
            assert_eq!(count(&connection, table), 0, "{table}");
        }
    }

    #[test]
    fn a_library_from_the_fourth_schema_comes_forward_with_everything_as_it_was() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("heracles.db");
        {
            let connection = Connection::open(&path).unwrap();
            connection.pragma_update(None, "foreign_keys", true).unwrap();
            for migration in [V1, V2, V3, V4] {
                connection.execute_batch(migration).unwrap();
            }
            connection.pragma_update(None, "user_version", 4).unwrap();
            connection
                .execute_batch(
                    "INSERT INTO notes (id, kind, parent_id, title, position, created_at, updated_at) VALUES
                         ('nb', 'notebook', NULL, 'Notebook', 0, '2026-01-01T00:00:00.000Z', '2026-01-01T00:00:00.000Z'),
                         ('pg', 'page', 'nb', 'Garden plan', 0, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z'),
                         ('wb', 'page', 'nb', 'Trip board', 1, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z');
                     INSERT INTO documents (note_id, content, revision) VALUES ('wb', '{\"type\":\"doc\"}', 2);
                     UPDATE notes_fts SET body = 'Ferry at 07:40' WHERE rowid = (SELECT key FROM notes WHERE id = 'wb');
                     INSERT INTO whiteboards (note_id) VALUES ('wb');",
                )
                .unwrap();
        }
        let all: Vec<&str> = FIRST.iter().chain(SECOND).chain(THIRD).chain(FOURTH).copied().collect();
        let before = everything(&Connection::open(&path).unwrap(), &all);
        assert!(before.iter().any(|line| line.contains("wb") && line.contains("Trip board")));
        assert!(before.iter().any(|line| line.contains("Ferry at 07:40")));

        let mut connection = Connection::open(&path).unwrap();
        prepare(&mut connection).unwrap();

        assert_eq!(come_forward(&connection, &all), before);
        let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0)).unwrap();
        assert_eq!(version as usize, MIGRATIONS.len());
        assert_eq!(count(&connection, "whiteboards"), 1);
        for table in FIFTH.iter().chain(SIXTH) {
            assert_eq!(count(&connection, table), 0, "{table}");
        }
    }

    #[test]
    fn a_library_from_the_fifth_schema_comes_forward_with_everything_as_it_was() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("heracles.db");
        {
            let connection = Connection::open(&path).unwrap();
            connection.pragma_update(None, "foreign_keys", true).unwrap();
            for migration in [V1, V2, V3, V4, V5] {
                connection.execute_batch(migration).unwrap();
            }
            connection.pragma_update(None, "user_version", 5).unwrap();
            connection
                .execute_batch(
                    "INSERT INTO notes (id, kind, parent_id, title, position, created_at, updated_at) VALUES
                         ('nb', 'notebook', NULL, 'Notebook', 0, '2026-01-01T00:00:00.000Z', '2026-01-01T00:00:00.000Z'),
                         ('pg', 'page', 'nb', 'Garden plan', 0, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z'),
                         ('mm', 'page', 'nb', 'Trip map', 1, '2026-01-02T00:00:00.000Z', '2026-01-03T00:00:00.000Z');
                     INSERT INTO documents (note_id, content, revision) VALUES
                         ('pg', '{\"type\":\"doc\",\"content\":[{\"type\":\"paragraph\"}]}', 1),
                         ('mm', '{\"type\":\"doc\"}', 3);
                     UPDATE notes_fts SET body = 'Ferry at 07:40' WHERE rowid = (SELECT key FROM notes WHERE id = 'mm');
                     INSERT INTO mind_maps (note_id) VALUES ('mm');",
                )
                .unwrap();
        }
        let all: Vec<&str> = FIRST.iter().chain(SECOND).chain(THIRD).chain(FOURTH).chain(FIFTH).copied().collect();
        let before = everything(&Connection::open(&path).unwrap(), &all);
        assert!(before.iter().any(|line| line.contains("mm") && line.contains("Trip map")));
        assert!(before.iter().any(|line| line.contains("Ferry at 07:40")));

        let mut connection = Connection::open(&path).unwrap();
        prepare(&mut connection).unwrap();

        assert_eq!(come_forward(&connection, &all), before);
        let version: u32 = connection.pragma_query_value(None, "user_version", |row| row.get(0)).unwrap();
        assert_eq!(version, 6);
        assert_eq!(count(&connection, "mind_maps"), 1);
        for table in SIXTH {
            assert_eq!(count(&connection, table), 0, "{table}");
        }
    }

    #[test]
    fn a_library_from_a_newer_version_is_refused() {
        let dir = tempfile::tempdir().unwrap();
        let path = dir.path().join("heracles.db");
        {
            let mut connection = Connection::open(&path).unwrap();
            prepare(&mut connection).unwrap();
            connection.pragma_update(None, "user_version", (MIGRATIONS.len() + 1) as u32).unwrap();
        }
        let mut connection = Connection::open(&path).unwrap();
        let refused = prepare(&mut connection).unwrap_err();
        assert!(refused.to_string().contains("newer version of Heracles"), "{refused}");
    }
}
