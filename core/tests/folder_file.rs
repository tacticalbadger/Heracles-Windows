//! A library kept in a folder: the one file that travels.

mod support;

use heracles_core::store::folder_internals::{remembers, things, whole_checks};
use heracles_core::{CoreError, LibraryFileState, NewNote, NewTask, NoteKind, Store, folder_inspect, folder_look};
use rusqlite::{Connection, OpenFlags};
use serde_json::json;
use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use support::folder::{KITCHEN, Mac, STUDY, adopt, file_of, mac, page, text_of};

fn inspect(path: &Path) -> heracles_core::LibraryFile {
    folder_inspect(path.to_string_lossy().into_owned())
}

fn state(path: &Path) -> LibraryFileState {
    inspect(path).state
}

/// A file beside `path` with `suffix` added to its name.
fn beside(path: &Path, suffix: &str) -> PathBuf {
    let mut name = path.as_os_str().to_owned();
    name.push(suffix);
    PathBuf::from(name)
}

fn no_log_beside(path: &Path) {
    for suffix in ["-wal", "-shm", "-journal"] {
        assert!(!beside(path, suffix).exists(), "nothing named {suffix} is beside {}", path.display());
    }
}

/// Every thing the file at `path` holds has a row of its own in
/// `folder_things`, and its recorded says hash is the hash of what the
/// file holds.
fn the_stamp_matches_what_is_held(path: &Path) {
    let connection = Connection::open_with_flags(path, OpenFlags::SQLITE_OPEN_READ_ONLY).unwrap();
    let recorded: HashMap<(String, String), Option<String>> = connection
        .prepare("SELECT kind, id, says_hash FROM folder_things")
        .unwrap()
        .query_map([], |row| Ok(((row.get(0)?, row.get(1)?), row.get(2)?)))
        .unwrap()
        .collect::<rusqlite::Result<_>>()
        .unwrap();
    let held = things(&connection).unwrap();
    assert!(!held.is_empty());
    for thing in held {
        let says = recorded.get(&(thing.kind.as_str().to_string(), thing.id.clone()));
        assert_eq!(says, Some(&Some(thing.says.clone())), "{:?} {} is recorded as it is held", thing.kind, thing.id);
    }
}

#[test]
fn the_file_is_a_whole_library_by_itself() {
    let study = mac(STUDY);
    page(&study.store, "Garden plan", "Beans by the fence");

    let file = file_of(&study);
    no_log_beside(&file);

    let elsewhere = tempfile::tempdir().unwrap();
    std::fs::copy(&file, elsewhere.path().join("heracles.db")).unwrap();
    let copy = Store::open(elsewhere.path()).unwrap();
    let pages: Vec<String> = copy
        .list_notes()
        .unwrap()
        .into_iter()
        .filter(|note| note.kind == NoteKind::Page)
        .map(|note| note.title)
        .collect();
    assert_eq!(pages, ["Garden plan"]);

    let read_only = elsewhere.path().join("read-only.heracles");
    std::fs::copy(&file, &read_only).unwrap();
    let connection = Connection::open_with_flags(&read_only, OpenFlags::SQLITE_OPEN_READ_ONLY).unwrap();
    let titles: i64 =
        connection.query_row("SELECT count(*) FROM notes WHERE title = 'Garden plan'", [], |row| row.get(0)).unwrap();
    assert_eq!(titles, 1);
    no_log_beside(&read_only);
    drop(connection);
    no_log_beside(&read_only);
}

#[test]
fn the_file_carries_the_stamp_of_what_is_in_it() {
    let study = mac(STUDY);
    let garden = page(&study.store, "Garden plan", "Beans by the fence");

    let file = file_of(&study);

    let connection = Connection::open_with_flags(&file, OpenFlags::SQLITE_OPEN_READ_ONLY).unwrap();
    let recorded: Option<String> = connection
        .query_row("SELECT says_hash FROM folder_things WHERE kind = 'note' AND id = ?1", [&garden.id], |row| {
            row.get(0)
        })
        .expect("the page has a row in the file");
    let held = things(&connection).unwrap();
    let thing = held.iter().find(|thing| thing.id == garden.id).expect("the file holds the page");
    assert_eq!(recorded.as_deref(), Some(thing.says.as_str()));
    drop(connection);
    the_stamp_matches_what_is_held(&file);
}

#[test]
fn each_file_has_an_id_of_its_own() {
    let study = mac(STUDY);
    page(&study.store, "Garden plan", "Beans by the fence");

    let first = inspect(&file_of(&study));
    let second = inspect(&file_of(&study));

    let library = study.store.folder_library_id().unwrap();
    assert!(library.is_some());
    for file in [&first, &second] {
        assert_eq!(file.state, LibraryFileState::Good);
        assert_eq!(file.library_id, library);
        assert_eq!(file.written_by.as_deref(), Some(STUDY));
        assert!(file.file_id.is_some());
    }
    assert_ne!(first.file_id, second.file_id);
}

#[test]
fn a_library_with_no_id_makes_no_file() {
    let study = mac(STUDY);
    let path = study.dir.path().join("library.heracles");

    let refused = study.store.folder_write_file(path.to_string_lossy().into_owned(), study.device.clone());

    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert!(!path.exists());
}

#[test]
fn what_is_not_a_library_is_unreadable() {
    let study = mac(STUDY);
    let todo = study
        .store
        .create_note(NewNote { kind: Some(NoteKind::TodoList), title: Some("Chores".to_string()), ..NewNote::default() })
        .unwrap();
    let column = study.store.create_column(&todo.id, "To do").unwrap();
    let task = study
        .store
        .create_task(NewTask {
            todo_list_id: todo.id.clone(),
            column_id: Some(column.id.clone()),
            title: Some("Sweep the porch".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    let good = file_of(&study);
    assert_eq!(state(&good), LibraryFileState::Good);
    let bytes = std::fs::read(&good).unwrap();
    let place = tempfile::tempdir().unwrap();
    let at = |name: &str| place.path().join(name);

    let nothing = at("nothing.heracles");

    let empty = at("empty.heracles");
    std::fs::write(&empty, b"").unwrap();

    let half = at("half.heracles");
    std::fs::write(&half, &bytes[..2000]).unwrap();

    let text = at("text.heracles");
    std::fs::write(&text, "A shopping list: eggs, flour, apples.\n".repeat(200)).unwrap();

    let other = at("other.heracles");
    {
        let connection = Connection::open(&other).unwrap();
        connection.execute_batch("CREATE TABLE birds (name TEXT); INSERT INTO birds VALUES ('wren');").unwrap();
    }

    let no_id = at("no-id.heracles");
    std::fs::copy(&good, &no_id).unwrap();
    {
        let connection = Connection::open(&no_id).unwrap();
        connection.execute("DELETE FROM folder_meta WHERE key = 'library'", []).unwrap();
    }

    let broken = at("broken.heracles");
    std::fs::copy(&good, &broken).unwrap();
    {
        let connection = Connection::open(&broken).unwrap();
        connection.pragma_update(None, "foreign_keys", false).unwrap();
        let changed = connection
            .execute(
                "UPDATE tasks SET column_id = '00000000-0000-4000-8000-000000000000' WHERE id = ?1",
                [&task.id],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }

    for path in [&nothing, &empty, &half, &text, &other, &no_id, &broken] {
        let file = inspect(path);
        assert_eq!(file.state, LibraryFileState::Unreadable, "{}", path.display());
        assert_eq!(file.library_id, None, "{}", path.display());
    }
    assert!(!nothing.exists(), "looking made nothing");
}

#[test]
fn a_file_from_a_newer_version_is_told_apart() {
    let study = mac(STUDY);
    let file = file_of(&study);
    {
        let connection = Connection::open(&file).unwrap();
        connection.pragma_update(None, "user_version", 7).unwrap();
    }
    let before = std::fs::read(&file).unwrap();

    let inspected = inspect(&file);

    assert_eq!(inspected.state, LibraryFileState::Newer);
    assert_eq!(inspected.library_id, None);
    assert_eq!(std::fs::read(&file).unwrap(), before, "the file is not touched");
    no_log_beside(&file);
}

#[test]
fn another_programs_database_with_a_high_version_number_is_not_newer() {
    let dir = tempfile::tempdir().unwrap();
    let file = dir.path().join("library.heracles");
    {
        let connection = Connection::open(&file).unwrap();
        connection.execute_batch("CREATE TABLE recipes (id INTEGER PRIMARY KEY, name TEXT); PRAGMA user_version = 42;").unwrap();
    }
    let before = std::fs::read(&file).unwrap();

    let inspected = inspect(&file);

    assert_eq!(inspected.state, LibraryFileState::Unreadable, "it is not a library of a newer Heracles");
    assert_eq!(std::fs::read(&file).unwrap(), before, "the file is left as it was");
}

#[test]
fn a_file_of_this_schema_is_good() {
    let study = mac(STUDY);
    page(&study.store, "Garden plan", "Beans by the fence");
    let file = file_of(&study);

    let inspected = inspect(&file);

    assert_eq!(inspected.state, LibraryFileState::Good);
    assert_eq!(inspected.library_id, study.store.folder_library_id().unwrap());
    no_log_beside(&file);
}

#[test]
fn a_file_says_whether_its_library_was_never_used() {
    let study = mac(STUDY);
    assert!(inspect(&file_of(&study)).never_used);

    page(&study.store, "Garden plan", "Beans by the fence");
    let used = inspect(&file_of(&study));
    assert_eq!(used.state, LibraryFileState::Good);
    assert!(!used.never_used);
}

#[test]
fn making_the_file_holds_the_store() {
    let study = mac(STUDY);
    let garden = page(&study.store, "Garden plan", "Beans by the fence");
    let store = Arc::new(study.store);
    let device = study.device.clone();
    store.folder_begin(device.clone()).unwrap();
    let done = Arc::new(AtomicBool::new(false));

    let saver = {
        let store = Arc::clone(&store);
        let done = Arc::clone(&done);
        let id = garden.id.clone();
        std::thread::spawn(move || {
            let mut saves = 0;
            while !done.load(Ordering::Relaxed) {
                saves += 1;
                let content = json!({"type": "doc", "content": [
                    {"type": "paragraph", "content": [{"type": "text", "text": format!("Row {saves} of beans")}]}
                ]})
                .to_string();
                store.save_document(&id, &content, None).unwrap();
            }
            saves
        })
    };

    let mut files = Vec::new();
    for _ in 0..20 {
        let path = study.dir.path().join(format!("made-{}.heracles", uuid::Uuid::new_v4()));
        store.folder_write_file(path.to_string_lossy().into_owned(), device.clone()).unwrap();
        files.push(path);
    }
    done.store(true, Ordering::Relaxed);
    let saves = saver.join().unwrap();
    assert!(saves > 0);

    for file in &files {
        the_stamp_matches_what_is_held(file);
        assert_eq!(state(file), LibraryFileState::Good, "{}", file.display());
    }
}

// A join does not check whole a copy this process has just checked.

fn text(path: &Path) -> String {
    path.to_string_lossy().into_owned()
}

/// Study and Kitchen of one library, and a library file of Study's in which
/// a page Kitchen has never seen says `words`. Returns the page's id.
fn a_file_with_news(words: &str) -> (Mac, Mac, PathBuf, String) {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    adopt(&study, &kitchen);
    let news = page(&study.store, "Seed order", words);
    let made = file_of(&study);
    (study, kitchen, made, news.id)
}

/// A private copy of `file` in `to`'s folder, not yet looked at.
fn private_copy(to: &Mac, file: &Path) -> PathBuf {
    let copy = to.dir.path().join(format!("incoming-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(file, &copy).unwrap();
    copy
}

#[test]
fn a_copy_the_look_found_good_is_joined_without_being_checked_whole_again() {
    let (_study, kitchen, made, news) = a_file_with_news("Beans, peas and chard");
    let folder = tempfile::tempdir().unwrap();
    std::fs::copy(&made, folder.path().join("library.heracles")).unwrap();
    let private = kitchen.dir.path().join("folder");

    let checks = whole_checks();
    let looked = folder_look(text(folder.path()), text(&private), None, true).unwrap();
    assert_eq!(looked.file.unwrap().state, LibraryFileState::Good);
    assert_eq!(whole_checks(), checks + 1, "the look checks the copy whole");

    let copy = looked.copy.unwrap();
    kitchen.store.folder_join(copy.clone(), kitchen.device.clone()).unwrap();
    assert_eq!(whole_checks(), checks + 1, "the join checked whole a copy the look had just checked");
    assert_eq!(text_of(&kitchen.store, &news), "Beans, peas and chard");

    // Joined, the copy is forgotten: joined again, it is checked whole.
    kitchen.store.folder_join(copy, kitchen.device.clone()).unwrap();
    assert_eq!(whole_checks(), checks + 2);
}

#[test]
fn a_copy_changed_after_it_was_looked_at_is_checked_whole_again() {
    let (_study, kitchen, made, news) = a_file_with_news("Beans, peas and chard");

    // Another file put in its place, one in which a page sits in a note it
    // does not hold: only a whole check finds that.
    let copy = private_copy(&kitchen, &made);
    assert_eq!(state(&copy), LibraryFileState::Good);
    let broken = private_copy(&kitchen, &made);
    {
        let connection = Connection::open(&broken).unwrap();
        connection.pragma_update(None, "foreign_keys", false).unwrap();
        let changed = connection
            .execute(
                "UPDATE notes SET parent_id = '00000000-0000-4000-8000-000000000000' WHERE id = ?1",
                [&news],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }
    std::fs::rename(&broken, &copy).unwrap();
    let checks = whole_checks();
    let refused = kitchen.store.folder_join(text(&copy), kitchen.device.clone());
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(whole_checks(), checks + 1);
    assert!(kitchen.store.get_note(&news).unwrap().is_none(), "a file that is not what it says was joined");

    // Bytes added at the end of a good copy.
    let copy = private_copy(&kitchen, &made);
    assert_eq!(state(&copy), LibraryFileState::Good);
    let checks = whole_checks();
    {
        use std::io::Write;
        let mut file = std::fs::OpenOptions::new().append(true).open(&copy).unwrap();
        file.write_all(&[0; 4096]).unwrap();
    }
    let _ = kitchen.store.folder_join(text(&copy), kitchen.device.clone());
    assert_eq!(whole_checks(), checks + 1, "a copy grown since its look was not checked whole");
}

#[test]
fn a_file_never_looked_at_is_checked_whole_by_the_join() {
    let (_study, kitchen, made, news) = a_file_with_news("Beans, peas and chard");
    let copy = private_copy(&kitchen, &made);
    let checks = whole_checks();
    kitchen.store.folder_join(text(&copy), kitchen.device.clone()).unwrap();
    assert_eq!(whole_checks(), checks + 1);
    assert_eq!(text_of(&kitchen.store, &news), "Beans, peas and chard");
}

#[test]
fn a_copy_swept_away_by_the_next_look_is_forgotten() {
    let (_study, kitchen, made, _news) = a_file_with_news("Beans, peas and chard");
    let folder = tempfile::tempdir().unwrap();
    std::fs::copy(&made, folder.path().join("library.heracles")).unwrap();
    let private = kitchen.dir.path().join("folder");

    let first = folder_look(text(folder.path()), text(&private), None, true).unwrap().copy.unwrap();
    assert!(remembers(&first), "a copy found good is remembered");
    let looked = folder_look(text(folder.path()), text(&private), None, true).unwrap();
    let second = looked.copy.unwrap();
    assert!(!Path::new(&first).exists(), "the look swept the first copy away");
    assert!(!remembers(&first), "a copy swept away is forgotten");
    assert!(remembers(&second));

    // Removed by anything else, it is forgotten at the next look all the
    // same, even one that copies nothing.
    std::fs::remove_file(&second).unwrap();
    let again = folder_look(text(folder.path()), text(&private), looked.mark, false).unwrap();
    assert!(again.copy.is_none(), "the file had not changed, and was not copied");
    assert!(!remembers(&second));
}

#[test]
fn a_copy_rewritten_with_its_time_of_writing_set_back_is_checked_whole() {
    let (_study, kitchen, made, news) = a_file_with_news("Beans, peas and chard");
    let copy = private_copy(&kitchen, &made);
    assert_eq!(state(&copy), LibraryFileState::Good);
    let written = std::fs::metadata(&copy).unwrap().modified().unwrap();

    // Bytes of the same length in which a page sits in a note the file
    // does not hold, written over the copy in place, and its time of
    // writing set back to what it was: size, time and number all agree.
    let broken = private_copy(&kitchen, &made);
    {
        let connection = Connection::open(&broken).unwrap();
        connection.pragma_update(None, "foreign_keys", false).unwrap();
        connection
            .execute("UPDATE notes SET parent_id = '00000000-0000-4000-8000-000000000000' WHERE id = ?1", [&news])
            .unwrap();
    }
    let bytes = std::fs::read(&broken).unwrap();
    assert_eq!(bytes.len() as u64, std::fs::metadata(&copy).unwrap().len(), "the same length");
    std::fs::write(&copy, &bytes).unwrap();
    std::fs::File::options().write(true).open(&copy).unwrap().set_modified(written).unwrap();
    assert_eq!(std::fs::metadata(&copy).unwrap().modified().unwrap(), written);

    let checks = whole_checks();
    let refused = kitchen.store.folder_join(text(&copy), kitchen.device.clone());
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(whole_checks(), checks + 1, "the copy was checked whole");
    assert!(kitchen.store.get_note(&news).unwrap().is_none(), "a file that is not what it says was joined");
}
