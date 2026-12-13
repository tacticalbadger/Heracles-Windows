//! The database file by itself. SQLite writes each change to a log beside
//! the database, `heracles.db-wal`, and the library is only whole in
//! `heracles.db` once that log has been folded into it.

use heracles_core::{NewNote, NoteKind, Store};
use std::path::Path;

fn add_page(store: &Store, title: &str) {
    store.create_note(NewNote { title: Some(title.to_string()), ..NewNote::default() }).unwrap();
}

/// The pages someone would find who copied `heracles.db` out of `library`
/// and nothing else: not the log, not the folders beside it.
fn pages_in_the_database_file_alone(library: &Path) -> Vec<String> {
    let elsewhere = tempfile::tempdir().unwrap();
    std::fs::copy(library.join("heracles.db"), elsewhere.path().join("heracles.db")).unwrap();
    let copy = Store::open(elsewhere.path()).unwrap();
    let mut titles: Vec<String> =
        copy.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Page).map(|note| note.title).collect();
    titles.sort();
    titles
}

#[test]
fn a_checkpoint_puts_what_this_run_wrote_into_the_database_file() {
    let library = tempfile::tempdir().unwrap();
    let store = Store::open(library.path()).unwrap();
    add_page(&store, "Written this time");

    store.checkpoint().unwrap();

    assert_eq!(pages_in_the_database_file_alone(library.path()), ["Written this time"]);
}

/// Takes five seconds: that is how long the store waits for a reader.
#[test]
fn a_checkpoint_a_reader_holds_up_loses_nothing_and_the_next_one_finishes() {
    let library = tempfile::tempdir().unwrap();
    let store = Store::open(library.path()).unwrap();
    add_page(&store, "Before the reader looked");
    // Something else reading the library, which began before the next
    // write and has not finished: it still needs the log as it was.
    let reader = rusqlite::Connection::open(library.path().join("heracles.db")).unwrap();
    reader.execute_batch("BEGIN").unwrap();
    let seen: i64 = reader.query_row("SELECT count(*) FROM notes WHERE kind = 'page'", [], |row| row.get(0)).unwrap();
    assert_eq!(seen, 1);
    add_page(&store, "After the reader looked");

    store.checkpoint().expect("being held up is not an error");

    let mut titles: Vec<String> =
        store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Page).map(|note| note.title).collect();
    titles.sort();
    assert_eq!(titles, ["After the reader looked", "Before the reader looked"]);

    reader.execute_batch("COMMIT").unwrap();
    store.checkpoint().unwrap();
    assert_eq!(
        pages_in_the_database_file_alone(library.path()),
        ["After the reader looked", "Before the reader looked"]
    );
}

#[test]
fn opening_a_library_folds_in_the_log_the_last_run_left() {
    let library = tempfile::tempdir().unwrap();
    let last_run = Store::open(library.path()).unwrap();
    add_page(&last_run, "Written last time");
    // An app that exits does not close its database, and SQLite folds the
    // log in only when it is closed or has grown long. Forgetting the
    // store leaves the files as such an exit leaves them.
    std::mem::forget(last_run);

    let _this_run = Store::open(library.path()).unwrap();

    assert_eq!(pages_in_the_database_file_alone(library.path()), ["Written last time"]);
}
