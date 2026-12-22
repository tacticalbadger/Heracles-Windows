//! A library kept in a folder: who is who.
// Where a database file lives is known on Unix alone, and the tests of it
// are Unix's alone too.
#![cfg_attr(not(unix), allow(dead_code, unused_imports))]

mod support;

use heracles_core::store::DATABASE_FILE;
use heracles_core::store::folder_internals::file_number;
use heracles_core::{CoreError, Device, NewNote, NoteKind, Store};
use sha2::{Digest, Sha256};
use std::path::Path;
use support::folder::{KITCHEN, Mac, STUDY, file_of, mac, page, raw};

fn first_eight_hex(text: &str) -> String {
    Sha256::digest(text.as_bytes()).iter().take(4).map(|byte| format!("{byte:02x}")).collect()
}

fn looks_like_a_copy_id(id: &str) -> bool {
    let bytes = id.as_bytes();
    bytes.len() == 17
        && bytes[8] == b'-'
        && id.chars().filter(|c| *c != '-').all(|c| matches!(c, '0'..='9' | 'a'..='f'))
}

#[test]
fn a_library_has_no_id_until_it_is_given_a_folder() {
    let mac = mac(STUDY);
    assert_eq!(mac.store.folder_library_id().unwrap(), None);
    let id = mac.store.folder_begin(mac.device.clone()).unwrap();
    assert!(uuid::Uuid::parse_str(&id).is_ok(), "{id}");
    assert_eq!(uuid::Uuid::parse_str(&id).unwrap().get_version_num(), 4);
    assert_eq!(mac.store.folder_begin(mac.device.clone()).unwrap(), id);
    assert_eq!(mac.store.folder_library_id().unwrap(), Some(id));

    let copy: String =
        raw(&mac).query_row("SELECT value FROM folder_meta WHERE key = 'copy'", [], |row| row.get(0)).unwrap();
    assert_eq!(copy, mac.store.folder_copy_id(mac.device.clone()).unwrap(), "the working copy has its id too");
}

#[test]
fn a_working_copy_id_is_the_hardware_and_a_random_part() {
    let mac = mac(STUDY);
    let id = mac.store.folder_copy_id(mac.device.clone()).unwrap();
    assert!(looks_like_a_copy_id(&id), "{id}");
    assert_eq!(&id[..8], first_eight_hex(STUDY));
    assert_eq!(mac.store.folder_copy_id(mac.device.clone()).unwrap(), id);

    let name: String =
        raw(&mac).query_row("SELECT name FROM folder_copies WHERE id = ?1", [&id], |row| row.get(0)).unwrap();
    assert_eq!(name, STUDY);
}

#[test]
fn a_working_copy_carried_to_another_mac_takes_a_fresh_id() {
    let mac = mac(STUDY);
    let first = mac.store.folder_copy_id(mac.device.clone()).unwrap();
    let kitchen = Device { hardware: KITCHEN.to_string(), name: KITCHEN.to_string() };
    let second = mac.store.folder_copy_id(kitchen).unwrap();

    assert_ne!(first[..8], second[..8]);
    assert_ne!(first[9..], second[9..]);
    assert_eq!(&second[..8], first_eight_hex(KITCHEN));
    let held: i64 = raw(&mac)
        .query_row("SELECT COUNT(*) FROM folder_copies WHERE id IN (?1, ?2)", [&first, &second], |row| row.get(0))
        .unwrap();
    assert_eq!(held, 2);
}

#[test]
fn a_name_is_recorded_once() {
    let mac = mac(STUDY);
    let id = mac.store.folder_copy_id(mac.device.clone()).unwrap();
    let renamed = Device { hardware: STUDY.to_string(), name: "Attic MacBook".to_string() };
    assert_eq!(mac.store.folder_copy_id(renamed).unwrap(), id);

    let connection = raw(&mac);
    let name: String =
        connection.query_row("SELECT name FROM folder_copies WHERE id = ?1", [&id], |row| row.get(0)).unwrap();
    assert_eq!(name, STUDY);
    let rows: i64 = connection.query_row("SELECT COUNT(*) FROM folder_copies", [], |row| row.get(0)).unwrap();
    assert_eq!(rows, 1);
}

/// A value of `folder_meta` in the Mac's database, if it is there.
fn meta(mac: &Mac, key: &str) -> Option<String> {
    raw(mac).query_row("SELECT value FROM folder_meta WHERE key = ?1", [key], |row| row.get(0)).ok()
}

/// The ids of the working copies the Mac knows, in order.
fn copies(mac: &Mac) -> Vec<String> {
    let connection = raw(mac);
    let mut statement = connection.prepare("SELECT id FROM folder_copies ORDER BY id").unwrap();
    statement.query_map([], |row| row.get(0)).unwrap().collect::<rusqlite::Result<_>>().unwrap()
}

/// The working copy ids counted for what the note says.
fn counted_for(mac: &Mac, id: &str) -> Vec<String> {
    let says: String = raw(mac)
        .query_row("SELECT says_counts FROM folder_things WHERE id = ?1", [id], |row| row.get(0))
        .unwrap();
    let says: serde_json::Map<String, serde_json::Value> = serde_json::from_str(&says).unwrap();
    says.keys().cloned().collect()
}

/// Copy a folder and all it holds, as new files.
fn copy_folder(from: &Path, to: &Path) {
    std::fs::create_dir_all(to).unwrap();
    for entry in std::fs::read_dir(from).unwrap() {
        let entry = entry.unwrap();
        let target = to.join(entry.file_name());
        if entry.file_type().unwrap().is_dir() {
            copy_folder(&entry.path(), &target);
        } else {
            std::fs::copy(entry.path(), target).unwrap();
        }
    }
}

/// The Mac's data folder, copied whole to a new place and opened there as
/// a library of its own, by the same Mac.
fn copied_elsewhere(mac: &Mac) -> Mac {
    mac.store.checkpoint().unwrap();
    let dir = tempfile::tempdir().unwrap();
    copy_folder(mac.dir.path(), dir.path());
    let store = Store::open(dir.path()).unwrap();
    Mac { dir, store, device: mac.device.clone() }
}

#[test]
#[cfg(any(unix, windows))]
fn a_data_folder_copied_elsewhere_takes_a_fresh_id_before_it_stamps() {
    let study = mac(STUDY);
    let p = page(&study.store, "Garden plan", "Beans by the wall");
    study.store.folder_begin(study.device.clone()).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    let original = meta(&study, "copy").unwrap();
    assert!(meta(&study, "home").is_some(), "the working copy knows which file it lives in");

    let twin = copied_elsewhere(&study);
    assert_eq!(meta(&twin, "copy").unwrap(), original, "the copy starts with the id it was copied with");
    twin.store.save_document(&p.id, &paragraph("Beans by the wall, and peas"), None).unwrap();
    assert!(twin.store.folder_stamp(twin.device.clone()).unwrap());

    let fresh = meta(&twin, "copy").unwrap();
    assert_ne!(fresh, original, "the copy is a new working copy");
    assert_eq!(&fresh[..8], &original[..8], "on the same Mac");
    assert_ne!(meta(&twin, "home"), meta(&study, "home"), "and knows the file it lives in now");
    let mut counted = counted_for(&twin, &p.id);
    counted.sort();
    let mut both = vec![original.clone(), fresh.clone()];
    both.sort();
    assert_eq!(counted, both, "the page holds the count it was copied with and one under the fresh id");
    assert_eq!(copies(&twin), both, "the copy knows both working copies");
    let name: String =
        raw(&twin).query_row("SELECT name FROM folder_copies WHERE id = ?1", [&fresh], |row| row.get(0)).unwrap();
    assert_eq!(name, STUDY);

    // The original is where it was, and keeps its id.
    study.store.save_document(&p.id, &paragraph("Beans by the wall, and onions"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    assert_eq!(meta(&study, "copy").unwrap(), original);
    assert_eq!(copies(&study), vec![original.clone()]);
    assert_eq!(counted_for(&study, &p.id), vec![original]);
}

#[test]
#[cfg(any(unix, windows))]
fn a_database_that_stays_where_it_is_keeps_its_id() {
    let study = mac(STUDY);
    let p = page(&study.store, "Garden plan", "Beans by the wall");
    study.store.folder_begin(study.device.clone()).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    let id = meta(&study, "copy").unwrap();
    let home = meta(&study, "home");
    assert!(home.is_some(), "the working copy knows which file it lives in");

    let Mac { dir, store, device } = study;
    drop(store);
    let store = Store::open(dir.path()).unwrap();
    let study = Mac { dir, store, device };
    study.store.save_document(&p.id, &paragraph("Beans by the wall, and peas"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());

    assert_eq!(meta(&study, "copy").unwrap(), id);
    assert_eq!(meta(&study, "home"), home);
    assert_eq!(copies(&study), vec![id.clone()]);
    assert_eq!(counted_for(&study, &p.id), vec![id]);
}

#[test]
#[cfg(any(unix, windows))]
fn the_disks_number_is_not_part_of_where_a_working_copy_lives() {
    let study = mac(STUDY);
    study.store.folder_begin(study.device.clone()).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());

    // A test cannot give the disk another number, so the form of what is
    // recorded is what shows it: the file's number, and nothing more.
    let file = file_number(&study.dir.path().join(DATABASE_FILE)).unwrap();
    assert_eq!(meta(&study, "home"), Some(file.to_string()));
}

#[test]
#[cfg(any(unix, windows))]
fn a_library_from_before_this_change_records_its_home_and_keeps_its_id() {
    let study = mac(STUDY);
    let p = page(&study.store, "Garden plan", "Beans by the wall");
    study.store.folder_begin(study.device.clone()).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    let id = meta(&study, "copy").unwrap();
    raw(&study).execute("DELETE FROM folder_meta WHERE key = 'home'", []).unwrap();
    assert_eq!(meta(&study, "home"), None);

    study.store.save_document(&p.id, &paragraph("Beans by the wall, and peas"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());

    assert_eq!(meta(&study, "copy").unwrap(), id, "the same working copy");
    assert!(meta(&study, "home").is_some(), "which now knows which file it lives in");
    assert_eq!(copies(&study), vec![id.clone()]);
    assert_eq!(counted_for(&study, &p.id), vec![id]);
}

#[test]
#[cfg(any(unix, windows))]
fn taking_the_fresh_id_is_undone_with_the_write_it_was_in() {
    let study = mac(STUDY);
    let shed = study
        .store
        .create_note(NewNote { kind: Some(NoteKind::Section), title: Some("Shed".into()), ..NewNote::default() })
        .unwrap();
    let tools = study
        .store
        .create_note(NewNote {
            title: Some("Tools".into()),
            parent_id: Some(shed.id.clone()),
            content: Some(paragraph("Twine and canes")),
            ..NewNote::default()
        })
        .unwrap();
    let made = file_of(&study);
    let original = meta(&study, "copy").unwrap();
    let home = meta(&study, "home");

    let twin = copied_elsewhere(&study);
    twin.store.checkpoint().unwrap();
    let before = std::fs::read(twin.dir.path().join(DATABASE_FILE)).unwrap();
    // Told to delete the section alone while a page is in it, the join is
    // refused, and its write is undone: the fresh id it took first with it.
    let copy = twin.dir.path().join("incoming.heracles");
    std::fs::copy(&made, &copy).unwrap();
    let refused =
        twin.store.folder_join_deleting(copy.to_string_lossy().into_owned(), twin.device.clone(), vec![shed.id.clone()]);
    assert!(matches!(refused, Err(CoreError::Join(_))), "{refused:?}");
    assert_eq!(meta(&twin, "copy").unwrap(), original);
    assert_eq!(meta(&twin, "home"), home);
    assert_eq!(copies(&twin), vec![original.clone()]);
    twin.store.checkpoint().unwrap();
    assert_eq!(std::fs::read(twin.dir.path().join(DATABASE_FILE)).unwrap(), before, "byte for byte");
    assert!(twin.store.get_note(&tools.id).unwrap().is_some());

    // The next write that stamps takes it, and keeps it.
    twin.store.folder_stamp(twin.device.clone()).unwrap();
    let fresh = meta(&twin, "copy").unwrap();
    assert_ne!(fresh, original);
    assert_ne!(meta(&twin, "home"), home);
    assert_eq!(twin.store.folder_copy_id(twin.device.clone()).unwrap(), fresh);
}

fn paragraph(text: &str) -> String {
    serde_json::json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": text}]}
    ]})
    .to_string()
}

#[test]
fn a_library_never_used_is_one_empty_notebook_named_notebook() {
    let fresh = mac(STUDY);
    assert!(fresh.store.folder_never_used().unwrap());

    let with_a_page = mac(STUDY);
    page(&with_a_page.store, "Garden plan", "Tomatoes");
    assert!(!with_a_page.store.folder_never_used().unwrap());

    let renamed = mac(STUDY);
    let notebook = renamed.store.list_notes().unwrap().into_iter().next().unwrap();
    renamed.store.rename_note(&notebook.id, "Home").unwrap();
    assert!(!renamed.store.folder_never_used().unwrap());

    let with_board = mac(STUDY);
    with_board.store.open_github_board().unwrap();
    assert!(with_board.store.folder_never_used().unwrap());

    let second_notebook = mac(STUDY);
    second_notebook
        .store
        .create_note(NewNote { kind: Some(NoteKind::Notebook), title: Some("Work".into()), ..NewNote::default() })
        .unwrap();
    assert!(!second_notebook.store.folder_never_used().unwrap());
}

#[test]
fn a_notebook_with_text_typed_into_it_is_a_library_in_use() {
    let study = mac(STUDY);
    let notebook = study.store.list_notes().unwrap().into_iter().next().unwrap();
    assert_eq!(notebook.kind, NoteKind::Notebook);
    study.store.save_document(&notebook.id, &paragraph("Call the plumber on Monday"), None).unwrap();
    assert!(!study.store.folder_never_used().unwrap());
}

#[test]
fn a_library_file_whose_one_notebook_has_text_is_not_never_used() {
    let study = mac(STUDY);
    let notebook = study.store.list_notes().unwrap().into_iter().next().unwrap();
    study.store.save_document(&notebook.id, &paragraph("Call the plumber on Monday"), None).unwrap();
    let file = file_of(&study);
    let inspected = heracles_core::folder_inspect(file.to_string_lossy().into_owned());
    assert_eq!(inspected.state, heracles_core::LibraryFileState::Good);
    assert!(!inspected.never_used);
}
