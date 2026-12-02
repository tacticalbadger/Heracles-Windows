//! The database schema and how a connection is set up.
//!
//! The rules the original app enforced in its own code live in the schema
//! here: foreign keys cascade deletes, and `CHECK` constraints hold the
//! invariants that a bug could otherwise break.

use crate::error::{CoreError, Result};
use rusqlite::Connection;

/// Each entry moves the schema one version forward. `PRAGMA user_version`
/// records how many have run. Never edit an entry that has shipped: add one.
const MIGRATIONS: &[&str] = &[V1, V2];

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
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use rusqlite::types::ValueRef;

    /// Everything the first schema made, as text: how each of its tables,
    /// indexes and triggers is defined, and every row in every table.
    fn everything(connection: &Connection) -> Vec<String> {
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
        // named for SQLite, not for its table.
        dump("SELECT name, sql FROM sqlite_master WHERE tbl_name NOT LIKE 'github_%' ORDER BY name");
        for table in
            ["notes", "documents", "task_columns", "tasks", "task_comments", "images", "document_images", "settings"]
        {
            dump(&format!("SELECT * FROM {table} ORDER BY 1, 2"));
        }
        dump("SELECT rowid, title, body FROM notes_fts ORDER BY rowid");
        lines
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
        let before = everything(&Connection::open(&path).unwrap());
        // The sample is really there: three notes, two tasks, and the rest.
        assert!(before.iter().any(|line| line.contains("Book the ferry") && line.contains("Harbour")));
        assert!(before.iter().any(|line| line.contains("Beans by the wall")));

        let mut connection = Connection::open(&path).unwrap();
        prepare(&mut connection).unwrap();

        assert_eq!(everything(&connection), before);
        // What the GitHub board needs is there beside it, and empty.
        for table in ["github_board", "github_columns", "github_repos", "github_issues", "github_comments"] {
            let rows: i64 =
                connection.query_row(&format!("SELECT COUNT(*) FROM {table}"), [], |row| row.get(0)).unwrap();
            assert_eq!(rows, 0, "{table}");
        }
        // Opened again, nothing is run a second time.
        drop(connection);
        let mut again = Connection::open(&path).unwrap();
        prepare(&mut again).unwrap();
        assert_eq!(everything(&again), before);
    }
}
