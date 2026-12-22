//! A library kept in a folder: the folder holds another library, and this
//! Mac's notes are added to it or set aside for it; a working copy that
//! went back in time; and the copies kept for safety.

mod support;

use heracles_core::store::DATABASE_FILE;
use heracles_core::store::folder_internals::{file_number, things};
use heracles_core::{
    Change, ChangeObserver, CoreError, JoinReport, NoteKind, NewNote, Note, PdfText, Store, UseReport,
};
use rusqlite::{Connection, params};
use serde_json::json;
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex};
use support::folder::{
    KITCHEN, LOFT, Mac, STUDY, adopt, file_of, give, join, mac, page, raw, same, settle, stamp_at, text_of,
};
use support::{ALMANAC, Issue, board_with, first_look};

/// A private copy of the library file at `file`, added to by `to`: "Add
/// This Mac's Notes to It". The file itself is left as it was.
fn add_to(to: &Mac, file: &Path) -> Result<JoinReport, CoreError> {
    let copy = to.dir.path().join(format!("incoming-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(file, &copy).unwrap();
    let report = to.store.folder_add_to(copy.to_string_lossy().into_owned(), to.device.clone());
    std::fs::remove_file(&copy).unwrap();
    report
}

/// The library's id, which it must have.
fn library_id(mac: &Mac) -> String {
    mac.store.folder_library_id().unwrap().expect("the library has an id")
}

fn former(mac: &Mac) -> Vec<String> {
    mac.store.folder_former_ids().unwrap()
}

/// The working database's file, with its log folded into it.
fn database(mac: &Mac) -> Vec<u8> {
    mac.store.checkpoint().unwrap();
    std::fs::read(mac.dir.path().join(DATABASE_FILE)).unwrap()
}

fn copy_id(mac: &Mac) -> String {
    mac.store.folder_copy_id(mac.device.clone()).unwrap()
}

fn note(store: &Store, kind: NoteKind, title: &str) -> Note {
    store.create_note(NewNote { kind: Some(kind), title: Some(title.to_string()), ..NewNote::default() }).unwrap()
}

/// A private copy of the library file at `file`, taken by `to` in place of
/// its own: "Use That Library". The file itself is left as it was.
fn use_that(to: &Mac, file: &Path) -> Result<UseReport, CoreError> {
    let copy = to.dir.path().join(format!("incoming-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(file, &copy).unwrap();
    let report = to.store.folder_use(copy.to_string_lossy().into_owned(), to.device.clone());
    std::fs::remove_file(&copy).unwrap();
    report
}

/// Study and Kitchen as two Macs of one library that have each taken in
/// what the other began with.
fn two_macs() -> (Mac, Mac) {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    adopt(&study, &kitchen);
    settle(&[&study, &kitchen]);
    (study, kitchen)
}

/// Study, Kitchen and Loft as three Macs of one library.
fn three_macs() -> (Mac, Mac, Mac) {
    let (study, kitchen) = two_macs();
    let loft = mac(LOFT);
    adopt(&study, &loft);
    settle(&[&study, &kitchen, &loft]);
    (study, kitchen, loft)
}

/// The text of every page the Mac holds, in order.
fn texts(mac: &Mac) -> Vec<String> {
    let mut texts: Vec<String> = mac
        .store
        .list_notes()
        .unwrap()
        .into_iter()
        .filter(|note| note.kind == NoteKind::Page && mac.store.get_document(&note.id).unwrap().is_some())
        .map(|note| text_of(&mac.store, &note.id))
        .collect();
    texts.sort();
    texts
}

/// Keep a copy of the Mac's data folder as it is now: its backup.
fn back_up(mac: &Mac) -> tempfile::TempDir {
    mac.store.checkpoint().unwrap();
    let saved = tempfile::tempdir().unwrap();
    copy_folder(mac.dir.path(), saved.path());
    saved
}

/// A page on `mac` that shows a picture of `bytes`, and the picture's hash.
fn picture_page(mac: &Mac, title: &str, bytes: &[u8]) -> (Note, String) {
    let picture = mac.store.store_image(bytes, "image/png").unwrap();
    let content = json!({"type": "doc", "content": [
        {"type": "image", "attrs": {"src": picture.url, "alt": "The bean rows"}}
    ]})
    .to_string();
    let note = mac
        .store
        .create_note(NewNote { title: Some(title.to_string()), content: Some(content), ..NewNote::default() })
        .unwrap();
    (note, picture.hash)
}

/// A PDF of `bytes` imported on `mac`, and its hash.
fn pdf(mac: &Mac, bytes: &[u8]) -> (Note, String) {
    let source = mac.dir.path().join("Timetable.pdf");
    std::fs::write(&source, bytes).unwrap();
    let text = PdfText { pages: vec!["Buses to town".to_string()], copyable: true };
    let note = mac.store.import_pdf(&source.to_string_lossy(), None, text).unwrap();
    std::fs::remove_file(&source).unwrap();
    let hash = mac.store.note_file(&note.id).unwrap().expect("the PDF's file").hash;
    (note, hash)
}

/// Where the folder kept beside a copy of the database keeps a file.
fn kept_beside(copy: &Path, kind: &str, hash: &str) -> PathBuf {
    copy.with_extension("").join(kind).join(&hash[..2]).join(hash)
}

/// A document of one paragraph of `text`.
fn paragraph(text: &str) -> String {
    json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": text}]}
    ]})
    .to_string()
}

/// A database copied out of a working copy, opened as a library of its own
/// in a throwaway folder.
fn opened(database: &Path) -> (tempfile::TempDir, Store) {
    let dir = tempfile::tempdir().unwrap();
    std::fs::copy(database, dir.path().join(DATABASE_FILE)).unwrap();
    let store = Store::open(dir.path()).unwrap();
    (dir, store)
}

fn titles(store: &Store) -> Vec<String> {
    store.list_notes().unwrap().into_iter().map(|note| note.title).collect()
}

/// The day `days` before today, in UTC, as `YYYY-MM-DD`.
fn day(days: i64) -> String {
    (time::OffsetDateTime::now_utc().date() - time::Duration::days(days)).to_string()
}

fn backups(mac: &Mac) -> PathBuf {
    mac.dir.path().join("backups")
}

/// The names of the safety copies in a Mac's `backups/`, in order.
fn safety_copies(mac: &Mac) -> Vec<String> {
    let mut names: Vec<String> = std::fs::read_dir(backups(mac))
        .map(|entries| entries.map(|entry| entry.unwrap().file_name().to_string_lossy().into_owned()).collect())
        .unwrap_or_default();
    names.retain(|name| name.starts_with("before-folder-") && name.ends_with(".db"));
    names.sort();
    names
}

fn safety(mac: &Mac) -> Option<String> {
    raw(mac).query_row("SELECT value FROM folder_meta WHERE key = 'safety'", [], |row| row.get(0)).ok()
}

/// Make it as if the Mac's last safety copy was made yesterday, and none
/// is left: the joins that made two Macs one made one today.
fn a_new_day(mac: &Mac) {
    for name in safety_copies(mac) {
        std::fs::remove_file(backups(mac).join(name)).unwrap();
    }
    raw(mac).execute("INSERT OR REPLACE INTO folder_meta (key, value) VALUES ('safety', ?1)", [day(1)]).unwrap();
}

/// A window that listens to the change feed.
#[derive(Default)]
struct Window {
    batches: Mutex<Vec<Vec<Change>>>,
}

impl ChangeObserver for Window {
    fn on_changes(&self, changes: Vec<Change>) {
        self.batches.lock().unwrap().push(changes);
    }
}

/// The ids of the working copies a Mac knows by `name`.
fn copies_named(mac: &Mac, name: &str) -> i64 {
    raw(mac).query_row("SELECT count(*) FROM folder_copies WHERE name = ?1", [name], |row| row.get(0)).unwrap()
}

/// Copy a folder and all it holds.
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

/// Close the Mac's library, put its data folder back as `saved` holds it,
/// and open it again: a working copy restored from a backup.
fn restore(mac: Mac, saved: &Path) -> Mac {
    let Mac { dir, store, device } = mac;
    drop(store);
    for entry in std::fs::read_dir(dir.path()).unwrap() {
        let path = entry.unwrap().path();
        if path.is_dir() {
            std::fs::remove_dir_all(path).unwrap();
        } else {
            std::fs::remove_file(path).unwrap();
        }
    }
    copy_folder(saved, dir.path());
    let store = Store::open(dir.path()).unwrap();
    Mac { dir, store, device }
}

/// As `restore`, but the backup's bytes are written into the files that are
/// there, so that the database is still the same file: a volume rolled back
/// whole, or a copy made over the file in place.
#[cfg(any(unix, windows))]
fn restore_in_place(mac: Mac, saved: &Path) -> Mac {
    let Mac { dir, store, device } = mac;
    drop(store);
    let database = dir.path().join(DATABASE_FILE);
    let before = file_number(&database).unwrap();
    for entry in std::fs::read_dir(dir.path()).unwrap() {
        let path = entry.unwrap().path();
        let name = path.file_name().unwrap().to_string_lossy().into_owned();
        if name.starts_with(&format!("{DATABASE_FILE}-")) && !saved.join(&name).exists() {
            std::fs::remove_file(path).unwrap();
        }
    }
    for entry in std::fs::read_dir(saved).unwrap() {
        let entry = entry.unwrap();
        if entry.file_type().unwrap().is_file() {
            std::fs::write(dir.path().join(entry.file_name()), std::fs::read(entry.path()).unwrap()).unwrap();
        }
    }
    assert_eq!(file_number(&database), Some(before), "the database is still the same file");
    let store = Store::open(dir.path()).unwrap();
    Mac { dir, store, device }
}

#[test]
fn adding_this_macs_notes_gives_one_library_with_both() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    let ferry = page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    let studys = study.store.folder_begin(study.device.clone()).unwrap();
    let kitchens = kitchen.store.folder_begin(kitchen.device.clone()).unwrap();
    assert_ne!(studys, kitchens, "the two libraries were made apart");
    assert_eq!(former(&kitchen), Vec::<String>::new());

    let report = add_to(&kitchen, &file_of(&study)).unwrap();

    assert!(report.taken >= 1, "{report:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
    assert_eq!(text_of(&kitchen.store, &ferry.id), "Morning sailing 07:40");
    assert_eq!(library_id(&kitchen), studys, "Kitchen's library is now Study's");
    assert_eq!(former(&kitchen), vec![kitchens.clone()], "Kitchen remembers the id it had");

    // Adding again to the library it already is, is only a join: nothing
    // is remembered twice.
    add_to(&kitchen, &file_of(&study)).unwrap();
    assert_eq!(library_id(&kitchen), studys);
    assert_eq!(former(&kitchen), vec![kitchens]);

    settle(&[&study, &kitchen]);
    assert_eq!(text_of(&study.store, &ferry.id), "Morning sailing 07:40");
    assert_eq!(text_of(&study.store, &garden.id), "Beans by the wall");
    same(&study, &kitchen);
    assert_eq!(former(&study), Vec::<String>::new(), "Study's library has only ever been one");
}

#[test]
fn a_library_with_no_id_yet_takes_the_files_and_remembers_nothing() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    assert_eq!(kitchen.store.folder_library_id().unwrap(), None);

    add_to(&kitchen, &file_of(&study)).unwrap();

    assert_eq!(library_id(&kitchen), library_id(&study));
    assert_eq!(former(&kitchen), Vec::<String>::new());
    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
}

#[test]
fn a_stray_file_with_the_id_this_mac_had_before_can_be_joined() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    let ferry = page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    // A file Kitchen made before it was added, left in the folder.
    let stray = file_of(&kitchen);
    let kitchens = library_id(&kitchen);
    // A change made since, which the stray file has not seen.
    kitchen.store.rename_note(&ferry.id, "Ferry times, summer").unwrap();

    add_to(&kitchen, &file_of(&study)).unwrap();
    let studys = library_id(&study);
    assert_eq!(library_id(&kitchen), studys);

    let joined = join(&kitchen, &stray);

    assert!(joined.is_ok(), "{joined:?}");
    assert_eq!(kitchen.store.get_note(&ferry.id).unwrap().unwrap().title, "Ferry times, summer");
    assert_eq!(library_id(&kitchen), studys, "joining the stray file changes no id");
    assert_eq!(former(&kitchen), vec![kitchens]);

    // Study never had Kitchen's old id, and refuses the stray file.
    let refused = join(&study, &stray);
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
}

#[test]
fn a_file_of_a_library_this_mac_never_had_is_still_refused() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let loft = mac(LOFT);
    page(&study.store, "Garden plan", "Beans by the wall");
    page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    page(&loft.store, "Loft plan", "Boxes under the eaves");
    file_of(&kitchen);
    add_to(&kitchen, &file_of(&study)).unwrap();
    let lofts = file_of(&loft);

    let before = database(&kitchen);
    let refused = join(&kitchen, &lofts);

    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");
}

#[test]
fn a_file_that_cannot_be_added_leaves_this_library_as_it_was() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    let shed = note(&kitchen.store, NoteKind::Section, "Shed");
    let ferry = page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    let kitchens = kitchen.store.folder_begin(kitchen.device.clone()).unwrap();

    // A file that is not a library file is refused before anything changes.
    let broken = kitchen.dir.path().join("broken.heracles");
    std::fs::write(&broken, b"not a library").unwrap();
    let before = database(&kitchen);
    let refused = add_to(&kitchen, &broken);
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");

    // A file of another library whose join would break a rule of the
    // database: it says Kitchen's page has become a notebook, which sits in
    // nothing, while Kitchen has since put the page in the section.
    let file = file_of(&kitchen);
    kitchen.store.move_note(&ferry.id, Some(&shed.id), None).unwrap();
    {
        let connection = Connection::open(&file).unwrap();
        let other = study.store.folder_begin(study.device.clone()).unwrap();
        connection.execute("UPDATE folder_meta SET value = ?1 WHERE key = 'library'", [&other]).unwrap();
        connection.execute("UPDATE notes SET kind = 'notebook', parent_id = NULL WHERE id = ?1", [&ferry.id]).unwrap();
        let held = things(&connection).unwrap();
        let thing = held.iter().find(|thing| thing.id == ferry.id).unwrap();
        // Ahead of Kitchen's by a change of Study's. A greater count for
        // Kitchen's own id would say that Kitchen had gone back, and what it
        // holds would be kept apart from the file's.
        let counts = format!(r#"{{"{}":1,"{}":1}}"#, copy_id(&study), copy_id(&kitchen));
        let changed = connection
            .execute(
                "UPDATE folder_things SET says_counts = ?2, says_hash = ?3, sits_hash = ?4 WHERE id = ?1",
                params![ferry.id, counts, thing.says, thing.sits],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }

    let refused = add_to(&kitchen, &file);

    assert!(matches!(refused, Err(CoreError::Join(_))), "{refused:?}");
    assert_eq!(library_id(&kitchen), kitchens, "Kitchen keeps the id it had");
    assert_eq!(former(&kitchen), Vec::<String>::new(), "and remembers no other");
    let in_meta: i64 =
        raw(&kitchen).query_row("SELECT count(*) FROM folder_meta WHERE key = 'former'", [], |row| row.get(0)).unwrap();
    assert_eq!(in_meta, 0, "no record of former ids is left behind");
    assert_eq!(kitchen.store.get_note(&ferry.id).unwrap().unwrap().parent_id.as_deref(), Some(shed.id.as_str()));
}

#[test]
fn a_library_that_takes_back_an_id_it_had_holds_it_once() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    // A file of Kitchen's own library, made before it was added to Study's.
    let own = file_of(&kitchen);
    let kitchens = library_id(&kitchen);
    let studys = file_of(&study);
    add_to(&kitchen, &studys).unwrap();
    assert_eq!(former(&kitchen), vec![kitchens.clone()]);

    // Kitchen's own id becomes its id again: it is no longer a former one,
    // and the id it replaces is.
    add_to(&kitchen, &own).unwrap();
    assert_eq!(library_id(&kitchen), kitchens);
    assert_eq!(former(&kitchen), vec![library_id(&study)]);

    add_to(&kitchen, &studys).unwrap();
    assert_eq!(library_id(&kitchen), library_id(&study));
    assert_eq!(former(&kitchen), vec![kitchens], "each id once");
}

#[test]
fn using_that_library_sets_this_one_aside_and_takes_the_other() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    let ferry = page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    let studys = study.store.folder_begin(study.device.clone()).unwrap();
    let kitchens = kitchen.store.folder_begin(kitchen.device.clone()).unwrap();

    let report = use_that(&kitchen, &file_of(&study)).unwrap();

    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
    assert_eq!(kitchen.store.get_note(&ferry.id).unwrap(), None);
    assert_eq!(library_id(&kitchen), studys);
    assert_ne!(library_id(&kitchen), kitchens);
    assert_eq!(former(&kitchen), Vec::<String>::new(), "the library set aside is no former one");
    assert!(report.join.taken >= 1, "{report:?}");

    let set_aside = Path::new(&report.set_aside);
    assert_eq!(set_aside.parent(), Some(backups(&kitchen).as_path()), "{report:?}");
    let name = set_aside.file_name().unwrap().to_string_lossy().into_owned();
    assert!(name.starts_with("set-aside-") && name.ends_with(".db"), "{name}");
    let (_dir, aside) = opened(set_aside);
    assert!(titles(&aside).contains(&"Ferry times".to_string()));
    assert!(!titles(&aside).contains(&"Garden plan".to_string()));
    assert_eq!(text_of(&aside, &ferry.id), "Morning sailing 07:40");
    assert_eq!(safety_copies(&kitchen), Vec::<String>::new(), "the set-aside copy is the whole library");

    settle(&[&study, &kitchen]);
    assert_eq!(study.store.get_note(&ferry.id).unwrap(), None);
    let marked: i64 =
        raw(&study).query_row("SELECT count(*) FROM folder_things WHERE gone = 1", [], |row| row.get(0)).unwrap();
    assert_eq!(marked, 0, "nothing of Kitchen's is marked gone on Study");
    same(&study, &kitchen);
}

#[test]
fn a_late_file_of_the_library_set_aside_is_refused() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    let ferry = page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    study.store.folder_begin(study.device.clone()).unwrap();
    // A file of Kitchen's own library, made before the answer and carried
    // by the service after it.
    let late = file_of(&kitchen);
    // Loft was added to Kitchen's library, and has files of that and of
    // the library it had before.
    let loft = mac(LOFT);
    page(&loft.store, "Loft plan", "Boxes under the eaves");
    let lofts = file_of(&loft);
    let lofts_id = library_id(&loft);
    add_to(&loft, &late).unwrap();
    let older = file_of(&loft);
    assert_eq!(former(&loft), vec![lofts_id]);

    use_that(&kitchen, &file_of(&study)).unwrap();
    use_that(&loft, &file_of(&study)).unwrap();

    let before = database(&kitchen);
    let refused = join(&kitchen, &late);
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");
    assert_eq!(kitchen.store.get_note(&ferry.id).unwrap(), None);
    for file in [&older, &lofts] {
        let refused = join(&loft, file);
        assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    }
    assert_eq!(former(&loft), Vec::<String>::new());
    assert!(!titles(&loft.store).contains(&"Loft plan".to_string()));

    settle(&[&study, &kitchen, &loft]);
    same(&study, &kitchen);
    same(&study, &loft);
}

#[test]
fn using_that_library_moves_a_shared_notes_revision_forward() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    for text in ["two", "three", "four"] {
        kitchen.store.save_document(&p.id, &paragraph(text), None).unwrap();
    }
    let ferry = page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    let revision = |mac: &Mac| -> i64 {
        raw(mac).query_row("SELECT revision FROM documents WHERE note_id = ?1", [&p.id], |row| row.get(0)).unwrap()
    };
    let before = revision(&kitchen);
    assert_eq!(before, 4);
    // Study's library put back from a backup, under an id of its own: the
    // way back from a mistake in the joining.
    raw(&study)
        .execute("UPDATE folder_meta SET value = ?1 WHERE key = 'library'", [uuid::Uuid::new_v4().to_string()])
        .unwrap();
    let window = Arc::new(Window::default());
    kitchen.store.subscribe(window.clone());

    use_that(&kitchen, &file_of(&study)).unwrap();

    let after = revision(&kitchen);
    assert!(after > before, "the document's revision went from {before} to {after}");
    assert_eq!(text_of(&kitchen.store, &p.id), "first");
    let (seen, taken): (Option<i64>, Option<i64>) = raw(&kitchen)
        .query_row("SELECT seen_revision, taken_revision FROM folder_things WHERE id = ?1", [&p.id], |row| {
            Ok((row.get(0)?, row.get(1)?))
        })
        .unwrap();
    assert_eq!((seen, taken), (Some(after), Some(after)));

    let batches = window.batches.lock().unwrap().clone();
    assert_eq!(batches.len(), 1, "{batches:?}");
    let batch = &batches[0];
    assert!(batch.iter().any(|change| matches!(change, Change::NotesChanged { ids } if ids.contains(&p.id))));
    assert!(batch.contains(&Change::DocumentChanged { note_id: p.id.clone(), revision: after, origin: None }));
    assert!(batch.iter().any(|change| matches!(change, Change::NotesDeleted { ids } if ids.contains(&ferry.id))));
    assert!(!batch.iter().any(|change| matches!(change, Change::NotesDeleted { ids } if ids.contains(&p.id))));

    // Typed on Kitchen after, the page is saved above it, and goes to Study.
    kitchen.store.save_document(&p.id, &paragraph("five"), None).unwrap();
    assert_eq!(revision(&kitchen), after + 1);
    settle(&[&study, &kitchen]);
    assert_eq!(text_of(&study.store, &p.id), "five");
    same(&study, &kitchen);
}

#[test]
fn the_library_set_aside_keeps_its_pictures_and_pdfs() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    const TIMETABLE: &[u8] = b"%PDF-1.4\nwhat stands in for the bus timetable";
    const ROWS: &[u8] = b"what stands in for a picture of the bean rows";
    let (_, timetable) = pdf(&kitchen, TIMETABLE);
    let (_, rows) = picture_page(&kitchen, "Bean rows", ROWS);
    study.store.folder_begin(study.device.clone()).unwrap();
    kitchen.store.folder_begin(kitchen.device.clone()).unwrap();

    let report = use_that(&kitchen, &file_of(&study)).unwrap();
    let set_aside = Path::new(&report.set_aside);

    // A note of the library taken, deleted for good, lets go of every file
    // no note shows; and pictures no page uses are cleared away.
    let seeds = page(&kitchen.store, "Seed list", "Runner beans");
    kitchen.store.delete_note(&seeds.id).unwrap();
    kitchen.store.collect_unused_images(0).unwrap();
    assert_eq!(kitchen.store.image_path(&rows).unwrap(), None, "the working copy has let the picture go");

    assert_eq!(std::fs::read(kept_beside(set_aside, "files", &timetable)).unwrap(), TIMETABLE);
    assert_eq!(std::fs::read(kept_beside(set_aside, "images", &rows)).unwrap(), ROWS);
    // And the library set aside, opened with its folder as a data folder,
    // shows them.
    let (dir, aside) = opened(set_aside);
    drop(aside);
    copy_folder(&set_aside.with_extension(""), dir.path());
    let aside = Store::open(dir.path()).unwrap();
    let shown = aside.list_notes().unwrap().into_iter().find(|note| note.kind == NoteKind::Pdf).expect("the PDF");
    let path = aside.note_file(&shown.id).unwrap().and_then(|file| file.path).expect("its file is there");
    assert_eq!(std::fs::read(path).unwrap(), TIMETABLE);
    assert_eq!(std::fs::read(aside.image_path(&rows).unwrap().expect("the picture is there")).unwrap(), ROWS);
}

#[test]
fn using_that_library_keeps_this_macs_github_board() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    note(&study.store, NoteKind::Notebook, "Allotment");
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    let card = support::card(&kitchen.store, &ALMANAC, 1).expect("the card");
    kitchen.store.github_set_draft(&card.id, Some("Stake them in pairs".to_string())).unwrap();
    page(&kitchen.store, "Ferry times", "Morning sailing 07:40");
    kitchen.store.folder_begin(kitchen.device.clone()).unwrap();

    use_that(&kitchen, &file_of(&study)).unwrap();

    let mut notebooks: Vec<Note> =
        study.store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Notebook).collect();
    notebooks.sort_by(|a, b| (a.position, &a.id).cmp(&(b.position, &b.id)));
    let first = &notebooks[0];
    let kept = kitchen.store.get_note(&board.id).unwrap().expect("the board is there");
    assert_eq!(kitchen.store.github_board().unwrap().map(|note| note.id), Some(board.id.clone()));
    assert_eq!(kept.parent_id.as_deref(), Some(first.id.as_str()), "in the first notebook of the library taken");
    for sibling in kitchen.store.list_notes().unwrap() {
        if sibling.parent_id.as_deref() == Some(first.id.as_str()) && sibling.id != board.id {
            assert!(kept.position > sibling.position, "the board goes at the end");
        }
    }
    assert!(support::card(&kitchen.store, &ALMANAC, 1).is_some(), "its card is still on it");
    let drafted = kitchen.store.github_card(&card.id).unwrap().expect("the card's issue");
    assert_eq!(drafted.draft.as_deref(), Some("Stake them in pairs"));
    assert!(!titles(&kitchen.store).contains(&"Ferry times".to_string()));
}

#[test]
fn using_that_library_never_puts_the_github_board_in_a_notebook_in_the_trash() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    page(&study.store, "Garden plan", "Beans by the wall");
    let allotment = note(&study.store, NoteKind::Notebook, "Allotment");
    // The first notebook by position is in the Trash.
    let mut notebooks: Vec<Note> =
        study.store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Notebook).collect();
    notebooks.sort_by(|a, b| (a.position, &a.id).cmp(&(b.position, &b.id)));
    assert_ne!(notebooks[0].id, allotment.id);
    study.store.trash_note(&notebooks[0].id).unwrap();
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    kitchen.store.folder_begin(kitchen.device.clone()).unwrap();

    use_that(&kitchen, &file_of(&study)).unwrap();

    let kept = kitchen.store.get_note(&board.id).unwrap().expect("the board is there");
    assert_eq!(kept.parent_id.as_deref(), Some(allotment.id.as_str()), "in the first notebook not in the Trash");
    assert!(!kept.trashed);
}

#[test]
fn a_working_copy_put_back_from_a_backup_overrules_nothing() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    study.store.checkpoint().unwrap();
    let saved = tempfile::tempdir().unwrap();
    copy_folder(study.dir.path(), saved.path());
    let before = copy_id(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    assert_eq!(text_of(&kitchen.store, &p.id), "newer");

    let study = restore(study, saved.path());
    assert_eq!(text_of(&study.store, &p.id), "first");
    // The join is the day's first, so it is tried before it is run.
    a_new_day(&study);
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    let report = give(&kitchen, &study);

    let after = copy_id(&study);
    assert_eq!(after.split_once('-').unwrap().0, before.split_once('-').unwrap().0, "the same Mac");
    assert_ne!(after.split_once('-').unwrap().1, before.split_once('-').unwrap().1, "a new working copy");
    assert_eq!(copies_named(&study, STUDY), 2, "one new working copy, and none left by the trial");
    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    let copy = &report.kept_twice[0];
    let both = |mac: &Mac| {
        let mut texts = vec![text_of(&mac.store, &p.id), text_of(&mac.store, copy)];
        texts.sort();
        texts
    };
    assert_eq!(both(&study), ["after the restore", "newer"]);

    settle(&[&study, &kitchen]);
    assert_eq!(both(&kitchen), ["after the restore", "newer"]);
    same(&study, &kitchen);
}

#[test]
fn a_page_untouched_since_the_backup_simply_catches_up() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    study.store.checkpoint().unwrap();
    let saved = tempfile::tempdir().unwrap();
    copy_folder(study.dir.path(), saved.path());
    let before = copy_id(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);

    let study = restore(study, saved.path());
    let report = give(&kitchen, &study);

    assert_ne!(copy_id(&study), before, "a new working copy");
    assert_eq!(text_of(&study.store, &p.id), "newer");
    assert!(report.kept_twice.is_empty(), "{report:?}");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn what_was_typed_after_a_restore_and_already_stamped_is_kept() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    study.store.save_document(&p.id, &paragraph("newest"), None).unwrap();
    give(&study, &kitchen);
    assert_eq!(text_of(&kitchen.store, &p.id), "newest");

    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    // The write step of a round whose take-in had nothing to take: the
    // folder's file looked unchanged, or the folder was out of reach. It
    // stamps what was typed under the id the backup had.
    file_of(&study);
    let report = give(&kitchen, &study);

    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    assert_eq!(texts(&study), ["after the restore", "newest"]);
    settle(&[&study, &kitchen]);
    assert_eq!(texts(&kitchen), ["after the restore", "newest"]);
    same(&study, &kitchen);
}

#[test]
fn it_is_kept_even_when_a_third_mac_took_the_restored_copys_file_first() {
    let (study, kitchen, loft) = three_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen, &loft]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    study.store.save_document(&p.id, &paragraph("newest"), None).unwrap();
    give(&study, &kitchen);

    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    // Loft, which was behind, takes the restored copy's file before Study
    // has seen Kitchen's.
    give(&study, &loft);
    assert_eq!(text_of(&loft.store, &p.id), "after the restore");
    give(&kitchen, &study);

    settle(&[&study, &kitchen, &loft]);
    for mac in [&study, &kitchen, &loft] {
        assert_eq!(texts(mac), ["after the restore", "newest"], "{}", mac.device.name);
    }
    same(&study, &kitchen);
    same(&study, &loft);
}

#[test]
fn it_is_kept_when_the_other_mac_changed_the_page_too() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    study.store.save_document(&p.id, &paragraph("newest"), None).unwrap();
    give(&study, &kitchen);
    kitchen.store.save_document(&p.id, &paragraph("newest, and the kitchen's"), None).unwrap();
    file_of(&kitchen);

    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    file_of(&study);
    give(&kitchen, &study);

    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(texts(mac), ["after the restore", "newest, and the kitchen's"], "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn a_title_changed_after_a_restore_and_stamped_wins_as_the_later() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.rename_note(&p.id, "Plan").unwrap();
    stamp_at(&study, "2026-12-21T10:00:00.000Z");
    give(&study, &kitchen);
    study.store.rename_note(&p.id, "Plan, revised").unwrap();
    stamp_at(&study, "2026-12-21T10:05:00.000Z");
    give(&study, &kitchen);

    let study = restore(study, saved.path());
    study.store.rename_note(&p.id, "Plan after the restore").unwrap();
    stamp_at(&study, "2026-12-21T11:00:00.000Z");
    let report = give(&kitchen, &study);

    assert!(report.kept_twice.is_empty(), "a title is not kept twice: {report:?}");
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&p.id).unwrap().unwrap().title, "Plan after the restore", "{}", mac.device.name);
        assert_eq!(texts(mac), ["first"], "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn a_page_deleted_before_a_restore_and_edited_after_it_stays() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    // Changed, then deleted, and both seen by Kitchen.
    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    study.store.delete_note(&p.id).unwrap();
    give(&study, &kitchen);
    assert_eq!(kitchen.store.get_note(&p.id).unwrap(), None);

    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    file_of(&study);
    give(&kitchen, &study);

    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(text_of(&mac.store, &p.id), "after the restore", "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn a_page_deleted_and_never_changed_before_a_restore_and_edited_after_it_stays() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    // Only deleted: the mark's counts and those of the page typed in after
    // the restore are then the same, and the mark holds against nothing.
    study.store.delete_note(&p.id).unwrap();
    give(&study, &kitchen);

    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    file_of(&study);
    give(&kitchen, &study);

    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(text_of(&mac.store, &p.id), "after the restore", "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn a_page_deleted_before_a_restore_and_untouched_after_it_goes_again() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    study.store.delete_note(&p.id).unwrap();
    give(&study, &kitchen);

    let study = restore(study, saved.path());
    file_of(&study);
    give(&kitchen, &study);

    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&p.id).unwrap(), None, "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

/// After a settle: no Mac has anything left to count, and one more file
/// given each way takes, deletes and copies nothing.
#[cfg(any(unix, windows))]
fn nothing_left(macs: &[&Mac]) {
    for mac in macs {
        assert!(!mac.store.folder_stamp(mac.device.clone()).unwrap(), "{} still had something to count", mac.device.name);
    }
    for from in macs {
        for to in macs {
            if from.device.name != to.device.name {
                let report = give(from, to);
                assert!(
                    !report.ahead && report.taken == 0 && report.deleted == 0 && report.kept_twice.is_empty(),
                    "{} from {}: {report:?}",
                    to.device.name,
                    from.device.name
                );
            }
        }
    }
}

/// The titles of the notes a Mac holds that are copies kept twice.
#[cfg(any(unix, windows))]
fn copies_kept(mac: &Mac) -> Vec<String> {
    titles(&mac.store).into_iter().filter(|title| title.contains(" (from ")).collect()
}

#[test]
#[cfg(any(unix, windows))]
fn a_restored_copy_that_stamps_more_often_than_it_lost_replaces_nothing() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer, typed before the restore"), None).unwrap();
    give(&study, &kitchen);

    // Once lost, and counted twice after the restore: two pauses in the
    // typing, each stamped by a round that could not read the folder.
    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    study.store.save_document(&p.id, &paragraph("after the restore, and more"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    let report = give(&kitchen, &study);

    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(texts(mac), ["after the restore, and more", "newer, typed before the restore"], "{}", mac.device.name);
    }
    same(&study, &kitchen);
    nothing_left(&[&study, &kitchen]);
}

#[test]
#[cfg(any(unix, windows))]
fn it_replaces_nothing_when_another_page_shows_in_the_same_join_that_it_went_back() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    let q = page(&study.store, "Q", "q first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer, typed before the restore"), None).unwrap();
    study.store.save_document(&q.id, &paragraph("q newer"), None).unwrap();
    give(&study, &kitchen);

    let study = restore(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    study.store.save_document(&p.id, &paragraph("after the restore, and more"), None).unwrap();
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());
    let report = give(&kitchen, &study);

    assert_eq!(report.kept_twice.len(), 1, "only P is kept twice: {report:?}");
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(
            texts(mac),
            ["after the restore, and more", "newer, typed before the restore", "q newer"],
            "{}",
            mac.device.name
        );
        assert_eq!(text_of(&mac.store, &q.id), "q newer", "Q, untouched since the restore, caught up");
    }
    same(&study, &kitchen);
    nothing_left(&[&study, &kitchen]);
}

#[test]
#[cfg(any(unix, windows))]
fn another_macs_fast_clock_loses_nothing_after_a_restore() {
    let (study, kitchen, loft) = three_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen, &loft]);
    let saved = back_up(&study);

    // Lost to the restore, and seen by Loft alone.
    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &loft);
    study.store.save_document(&p.id, &paragraph("newest"), None).unwrap();
    give(&study, &loft);
    // Kitchen, whose clock is years fast, changes the page from "first",
    // and Loft joins the two: Kitchen's is the later, by its clock.
    kitchen.store.save_document(&p.id, &paragraph("the kitchen's"), None).unwrap();
    assert!(kitchen.store.folder_stamp_at(kitchen.device.clone(), "2031-01-01T10:00:00.000Z".to_string()).unwrap());
    let old = file_of(&kitchen);
    join(&loft, &old).unwrap();

    // Restored, Study takes Kitchen's file, which shows nothing lost, then
    // types, and stamps, before it takes Loft's.
    let study = restore(study, saved.path());
    join(&study, &old).unwrap();
    assert_eq!(text_of(&study.store, &p.id), "the kitchen's");
    study.store.save_document(&p.id, &paragraph("the kitchen's, and typed after the restore"), None).unwrap();
    file_of(&study);
    give(&loft, &study);

    settle(&[&study, &kitchen, &loft]);
    for mac in [&study, &kitchen, &loft] {
        assert_eq!(
            texts(mac),
            ["newest", "the kitchen's", "the kitchen's, and typed after the restore"],
            "{}",
            mac.device.name
        );
    }
    same(&study, &kitchen);
    same(&study, &loft);
    nothing_left(&[&study, &kitchen, &loft]);
}

#[test]
#[cfg(any(unix, windows))]
fn a_page_moved_after_a_restore_is_not_deleted_by_an_older_delete() {
    let (study, kitchen) = two_macs();
    let a = note(&study.store, NoteKind::Section, "A");
    let c = note(&study.store, NoteKind::Section, "C");
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    // Moved and then deleted, both seen by Kitchen.
    study.store.move_note(&p.id, Some(&a.id), None).unwrap();
    give(&study, &kitchen);
    study.store.delete_note(&p.id).unwrap();
    give(&study, &kitchen);
    assert_eq!(kitchen.store.get_note(&p.id).unwrap(), None);

    // Restored, and moved elsewhere: a change the delete had not seen.
    let study = restore(study, saved.path());
    study.store.move_note(&p.id, Some(&c.id), None).unwrap();
    file_of(&study);
    give(&kitchen, &study);

    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        let held = mac.store.get_note(&p.id).unwrap().unwrap_or_else(|| panic!("{} deleted P", mac.device.name));
        assert_eq!(held.parent_id.as_deref(), Some(c.id.as_str()), "{}", mac.device.name);
        assert_eq!(text_of(&mac.store, &p.id), "first", "{}", mac.device.name);
    }
    same(&study, &kitchen);
    nothing_left(&[&study, &kitchen]);
}

#[test]
#[cfg(any(unix, windows))]
fn a_second_data_folder_made_by_copying_the_first_loses_nothing_typed_in_either() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);

    // The data folder copied, as a trial on one machine might, and opened
    // as another working copy on the same hardware.
    let saved = back_up(&study);
    let twin_dir = tempfile::tempdir().unwrap();
    copy_folder(saved.path(), twin_dir.path());
    let twin = Mac { store: Store::open(twin_dir.path()).unwrap(), dir: twin_dir, device: study.device.clone() };
    let studys = copy_id(&study);
    let twins = copy_id(&twin);
    assert_ne!(twins, studys, "the copy is a new working copy");
    assert_eq!(twins.split_once('-').unwrap().0, studys.split_once('-').unwrap().0, "on the same Mac");

    // The twin types first and stamps; then Study types twice.
    twin.store.save_document(&p.id, &paragraph("the twin's"), None).unwrap();
    file_of(&twin);
    study.store.save_document(&p.id, &paragraph("study's"), None).unwrap();
    file_of(&study);
    study.store.save_document(&p.id, &paragraph("study's, and more"), None).unwrap();
    let report = give(&study, &twin);

    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    assert_eq!(texts(&twin), ["study's, and more", "the twin's"]);
    settle(&[&study, &twin, &kitchen]);
    for mac in [&study, &twin, &kitchen] {
        assert_eq!(texts(mac), ["study's, and more", "the twin's"], "{}", mac.device.name);
    }
    same(&study, &twin);
    same(&study, &kitchen);
}

#[test]
#[cfg(any(unix, windows))]
fn a_page_untouched_after_a_restore_that_the_other_mac_also_changed_catches_up_with_no_copy() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    kitchen.store.save_document(&p.id, &paragraph("newer, and the kitchen's"), None).unwrap();

    let study = restore(study, saved.path());
    let report = give(&kitchen, &study);

    assert!(report.kept_twice.is_empty(), "{report:?}");
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(texts(mac), ["newer, and the kitchen's"], "{}", mac.device.name);
        assert_eq!(copies_kept(mac), Vec::<String>::new(), "{}", mac.device.name);
    }
    same(&study, &kitchen);
    nothing_left(&[&study, &kitchen]);
}

#[test]
#[cfg(any(unix, windows))]
fn a_page_deleted_before_a_restore_after_the_other_mac_changed_it_goes_again() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);

    // Kitchen changes the page, Study sees it, and deletes the page.
    kitchen.store.save_document(&p.id, &paragraph("the kitchen's"), None).unwrap();
    give(&kitchen, &study);
    study.store.delete_note(&p.id).unwrap();
    give(&study, &kitchen);
    assert_eq!(kitchen.store.get_note(&p.id).unwrap(), None);

    let study = restore(study, saved.path());
    give(&kitchen, &study);

    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&p.id).unwrap(), None, "{}", mac.device.name);
        assert_eq!(copies_kept(mac), Vec::<String>::new(), "{}", mac.device.name);
    }
    same(&study, &kitchen);
    nothing_left(&[&study, &kitchen]);
}

#[test]
#[cfg(any(unix, windows))]
fn a_restore_that_keeps_the_same_file_is_still_caught_by_the_join() {
    let (study, kitchen) = two_macs();
    let p = page(&study.store, "P", "first");
    settle(&[&study, &kitchen]);
    let saved = back_up(&study);
    let before = copy_id(&study);

    study.store.save_document(&p.id, &paragraph("newer"), None).unwrap();
    give(&study, &kitchen);
    study.store.save_document(&p.id, &paragraph("newest"), None).unwrap();
    give(&study, &kitchen);

    let study = restore_in_place(study, saved.path());
    study.store.save_document(&p.id, &paragraph("after the restore"), None).unwrap();
    file_of(&study);
    assert_eq!(copy_id(&study), before, "the same file: nothing to see before the join");
    let report = give(&kitchen, &study);

    assert_ne!(copy_id(&study), before, "the join sees it went back");
    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(texts(mac), ["after the restore", "newest"], "{}", mac.device.name);
    }
    same(&study, &kitchen);
    nothing_left(&[&study, &kitchen]);
}

#[test]
fn the_first_join_of_a_day_that_changes_anything_keeps_a_safety_copy() {
    let (study, kitchen) = two_macs();
    a_new_day(&kitchen);

    // A join that takes nothing makes no copy.
    let nothing = give(&study, &kitchen);
    assert_eq!(nothing.taken, 0, "{nothing:?}");
    assert_eq!(safety_copies(&kitchen), Vec::<String>::new());
    assert_eq!(safety(&kitchen), Some(day(1)));

    let seeds = page(&study.store, "Seed list", "Runner beans");
    let window = Arc::new(Window::default());
    kitchen.store.subscribe(window.clone());
    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 1, "{report:?}");
    assert_eq!(window.batches.lock().unwrap().len(), 1, "the trial announced nothing");
    let today = format!("before-folder-{}.db", day(0));
    assert_eq!(safety_copies(&kitchen), vec![today.clone()]);
    assert_eq!(safety(&kitchen), Some(day(0)));
    let (_dir, copy) = opened(&backups(&kitchen).join(&today));
    assert_eq!(copy.get_note(&seeds.id).unwrap(), None, "the copy is the library before the join");
    assert!(!titles(&copy).is_empty());
    assert_eq!(text_of(&kitchen.store, &seeds.id), "Runner beans");

    // A second join that day makes no second copy, and leaves the first.
    page(&study.store, "Frost dates", "Mid May");
    assert_eq!(give(&study, &kitchen).taken, 1);
    assert_eq!(safety_copies(&kitchen), vec![today.clone()]);
    let (_dir, copy) = opened(&backups(&kitchen).join(&today));
    assert_eq!(copy.get_note(&seeds.id).unwrap(), None);
}

#[test]
fn the_days_safety_copy_keeps_a_pdf_the_join_then_deletes() {
    let (study, kitchen) = two_macs();
    const TIMETABLE: &[u8] = b"%PDF-1.4\nwhat stands in for the bus timetable";
    let (timetable, hash) = pdf(&study, TIMETABLE);
    settle(&[&study, &kitchen]);
    a_new_day(&study);

    kitchen.store.delete_note(&timetable.id).unwrap();
    let report = give(&kitchen, &study);

    assert_eq!(report.deleted, 1, "{report:?}");
    assert_eq!(study.store.note_file(&timetable.id).unwrap(), None);
    assert!(!study.dir.path().join("files").join(&hash[..2]).join(&hash).exists(), "Study has let the file go");
    let copy = backups(&study).join(format!("before-folder-{}.db", day(0)));
    assert_eq!(std::fs::read(kept_beside(&copy, "files", &hash)).unwrap(), TIMETABLE);
}

#[test]
fn a_days_safety_copy_cut_short_is_made_whole_before_the_join() {
    let (study, kitchen) = two_macs();
    const TIMETABLE: &[u8] = b"%PDF-1.4\nwhat stands in for the bus timetable";
    let (timetable, hash) = pdf(&study, TIMETABLE);
    settle(&[&study, &kitchen]);
    a_new_day(&study);
    page(&kitchen.store, "Seed list", "Runner beans");
    give(&kitchen, &study);
    let copy = backups(&study).join(format!("before-folder-{}.db", day(0)));
    assert!(kept_beside(&copy, "files", &hash).is_file());

    // The copy's folder was cut short, and the day not recorded.
    std::fs::remove_dir_all(copy.with_extension("")).unwrap();
    raw(&study).execute("UPDATE folder_meta SET value = ?1 WHERE key = 'safety'", [day(1)]).unwrap();
    kitchen.store.delete_note(&timetable.id).unwrap();
    let report = give(&kitchen, &study);

    assert_eq!(report.deleted, 1, "{report:?}");
    assert!(!study.dir.path().join("files").join(&hash[..2]).join(&hash).exists(), "Study has let the file go");
    assert_eq!(std::fs::read(kept_beside(&copy, "files", &hash)).unwrap(), TIMETABLE);
    assert_eq!(safety_copies(&study), vec![format!("before-folder-{}.db", day(0))]);
    // Checking the copy left nothing beside it.
    assert_eq!(backup_names(&study), [format!("before-folder-{}", day(0)), format!("before-folder-{}.db", day(0))]);
}

/// Every name in a Mac's `backups/`, in order.
fn backup_names(mac: &Mac) -> Vec<String> {
    let mut names: Vec<String> = std::fs::read_dir(backups(mac))
        .unwrap()
        .map(|entry| entry.unwrap().file_name().to_string_lossy().into_owned())
        .collect();
    names.sort();
    names
}

#[test]
fn a_days_safety_copy_cut_short_in_its_database_is_set_aside_and_made_again() {
    let (study, kitchen) = two_macs();
    let seeds = page(&study.store, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);
    a_new_day(&kitchen);
    page(&study.store, "Frost dates", "Mid May");
    give(&study, &kitchen);
    let copy = backups(&kitchen).join(format!("before-folder-{}.db", day(0)));
    // Its database cut short, and the day not recorded.
    let whole = std::fs::read(&copy).unwrap();
    let cut = &whole[..whole.len() / 2];
    std::fs::write(&copy, cut).unwrap();
    raw(&kitchen).execute("UPDATE folder_meta SET value = ?1 WHERE key = 'safety'", [day(1)]).unwrap();

    page(&study.store, "Seed potatoes", "Earlies in March");
    assert_eq!(give(&study, &kitchen).taken, 1);

    let aside = backups(&kitchen).join(format!("before-folder-{}.db.incomplete", day(0)));
    assert_eq!(std::fs::read(&aside).unwrap(), cut, "the copy cut short is set aside, not deleted");
    let (_dir, kept) = opened(&copy);
    assert_eq!(text_of(&kept, &seeds.id), "Runner beans", "a whole copy is made again");
    assert!(copy.with_extension("").join("files").is_dir());
    assert_eq!(safety_copies(&kitchen), vec![format!("before-folder-{}.db", day(0))]);
}

#[test]
fn a_days_safety_copy_that_is_not_a_database_at_all_is_set_aside_and_made_again() {
    let (study, kitchen) = two_macs();
    let seeds = page(&study.store, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);
    a_new_day(&kitchen);
    std::fs::create_dir_all(backups(&kitchen)).unwrap();
    let copy = backups(&kitchen).join(format!("before-folder-{}.db", day(0)));
    std::fs::write(&copy, b"the first bytes of a copy cut short").unwrap();

    page(&study.store, "Frost dates", "Mid May");
    assert_eq!(give(&study, &kitchen).taken, 1);

    let (_dir, kept) = opened(&copy);
    assert_eq!(text_of(&kept, &seeds.id), "Runner beans", "the copy is the library before the join");
    assert!(copy.with_extension("").join("files").is_dir());
    let aside = backups(&kitchen).join(format!("before-folder-{}.db.incomplete", day(0)));
    assert_eq!(std::fs::read(aside).unwrap(), b"the first bytes of a copy cut short");
}

#[test]
fn a_days_safety_copy_that_is_an_empty_file_is_set_aside_and_made_again() {
    let (study, kitchen) = two_macs();
    let seeds = page(&study.store, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);
    a_new_day(&kitchen);
    std::fs::create_dir_all(backups(&kitchen)).unwrap();
    // A copy cut off before its first page reached the disk.
    let copy = backups(&kitchen).join(format!("before-folder-{}.db", day(0)));
    std::fs::write(&copy, b"").unwrap();

    page(&study.store, "Frost dates", "Mid May");
    assert_eq!(give(&study, &kitchen).taken, 1);

    let (_dir, kept) = opened(&copy);
    assert_eq!(text_of(&kept, &seeds.id), "Runner beans", "the copy is the library before the join");
    assert!(copy.with_extension("").join("files").is_dir());
    let aside = backups(&kitchen).join(format!("before-folder-{}.db.incomplete", day(0)));
    assert_eq!(std::fs::read(aside).unwrap(), b"");
}

#[test]
#[cfg(unix)]
fn a_days_safety_copy_that_cannot_be_read_stops_the_join_and_stays() {
    use std::os::unix::fs::PermissionsExt;
    let (study, kitchen) = two_macs();
    a_new_day(&kitchen);
    page(&study.store, "Frost dates", "Mid May");
    give(&study, &kitchen);
    let copy = backups(&kitchen).join(format!("before-folder-{}.db", day(0)));
    let bytes = std::fs::read(&copy).unwrap();
    raw(&kitchen).execute("UPDATE folder_meta SET value = ?1 WHERE key = 'safety'", [day(1)]).unwrap();
    std::fs::set_permissions(&copy, std::fs::Permissions::from_mode(0o000)).unwrap();

    let seeds = page(&study.store, "Seed potatoes", "Earlies in March");
    let made = file_of(&study);
    let refused = join(&kitchen, &made);

    std::fs::set_permissions(&copy, std::fs::Permissions::from_mode(0o644)).unwrap();
    assert!(refused.is_err(), "{refused:?}");
    assert_eq!(kitchen.store.get_note(&seeds.id).unwrap(), None, "nothing is joined");
    assert_eq!(std::fs::read(&copy).unwrap(), bytes, "the copy is byte for byte what it was");
    assert_eq!(backup_names(&kitchen), [format!("before-folder-{}", day(0)), format!("before-folder-{}.db", day(0))]);
}

/// On Windows a file cannot be read for a while when another program holds
/// it for itself, as a scanner or a backup may.
#[test]
#[cfg(windows)]
fn a_days_safety_copy_another_program_holds_stops_the_join_and_stays() {
    use std::os::windows::fs::OpenOptionsExt;
    let (study, kitchen) = two_macs();
    a_new_day(&kitchen);
    page(&study.store, "Frost dates", "Mid May");
    give(&study, &kitchen);
    let copy = backups(&kitchen).join(format!("before-folder-{}.db", day(0)));
    let bytes = std::fs::read(&copy).unwrap();
    raw(&kitchen).execute("UPDATE folder_meta SET value = ?1 WHERE key = 'safety'", [day(1)]).unwrap();
    let held = std::fs::OpenOptions::new().read(true).share_mode(0).open(&copy).unwrap();

    let seeds = page(&study.store, "Seed potatoes", "Earlies in March");
    let made = file_of(&study);
    let refused = join(&kitchen, &made);

    drop(held);
    assert!(refused.is_err(), "{refused:?}");
    assert_eq!(kitchen.store.get_note(&seeds.id).unwrap(), None, "nothing is joined");
    assert_eq!(std::fs::read(&copy).unwrap(), bytes, "the copy is byte for byte what it was");
    assert_eq!(backup_names(&kitchen), [format!("before-folder-{}", day(0)), format!("before-folder-{}.db", day(0))]);
}

#[test]
fn pruning_removes_a_safety_copys_folder_left_behind_without_it() {
    let (study, kitchen) = two_macs();
    a_new_day(&kitchen);
    let kept_file = |name: &str| backups(&kitchen).join(name).join("files").join("ab").join("abcdef");
    let left = format!("before-folder-{}", day(9));
    std::fs::create_dir_all(kept_file(&left).parent().unwrap()).unwrap();
    std::fs::write(kept_file(&left), b"a PDF it kept").unwrap();
    let set_aside = format!("set-aside-{}-120000", day(30));
    std::fs::create_dir_all(kept_file(&set_aside).parent().unwrap()).unwrap();
    std::fs::write(kept_file(&set_aside), b"a PDF it kept").unwrap();

    page(&study.store, "Seed list", "Runner beans");
    give(&study, &kitchen);

    assert!(!backups(&kitchen).join(&left).exists(), "the folder of a copy that is gone is removed");
    assert!(backups(&kitchen).join(format!("before-folder-{}", day(0))).is_dir(), "today's is kept");
    assert_eq!(std::fs::read(kept_file(&set_aside)).unwrap(), b"a PDF it kept", "a set-aside folder is never removed");
}

#[test]
fn pruning_the_safety_copies_removes_their_folders_and_leaves_a_set_aside_one() {
    let (study, kitchen) = two_macs();
    a_new_day(&kitchen);
    std::fs::create_dir_all(backups(&kitchen)).unwrap();
    let kept_file = |name: &str| backups(&kitchen).join(name).join("files").join("ab").join("abcdef");
    for days in 1..=7 {
        let name = format!("before-folder-{}", day(days));
        std::fs::write(backups(&kitchen).join(format!("{name}.db")), b"an older copy").unwrap();
        std::fs::create_dir_all(kept_file(&name).parent().unwrap()).unwrap();
        std::fs::write(kept_file(&name), b"a PDF it kept").unwrap();
    }
    let set_aside = format!("set-aside-{}-120000", day(30));
    std::fs::write(backups(&kitchen).join(format!("{set_aside}.db")), b"a library set aside").unwrap();
    std::fs::create_dir_all(kept_file(&set_aside).parent().unwrap()).unwrap();
    std::fs::write(kept_file(&set_aside), b"a PDF it kept").unwrap();

    page(&study.store, "Seed list", "Runner beans");
    give(&study, &kitchen);

    for days in 0..=4 {
        assert!(backups(&kitchen).join(format!("before-folder-{}", day(days))).is_dir(), "{days} days ago");
    }
    for days in 5..=7 {
        assert!(!backups(&kitchen).join(format!("before-folder-{}", day(days))).exists(), "{days} days ago");
    }
    assert_eq!(std::fs::read(kept_file(&set_aside)).unwrap(), b"a PDF it kept");
}

#[test]
fn only_the_newest_five_safety_copies_are_kept() {
    let (study, kitchen) = two_macs();
    a_new_day(&kitchen);
    std::fs::create_dir_all(backups(&kitchen)).unwrap();
    for days in 1..=7 {
        std::fs::write(backups(&kitchen).join(format!("before-folder-{}.db", day(days))), b"an older copy").unwrap();
    }
    let set_aside = backups(&kitchen).join(format!("set-aside-{}-120000.db", day(30)));
    std::fs::write(&set_aside, b"a library set aside").unwrap();

    page(&study.store, "Seed list", "Runner beans");
    give(&study, &kitchen);

    let mut kept: Vec<String> = (0..=4).map(|days| format!("before-folder-{}.db", day(days))).collect();
    kept.sort();
    assert_eq!(safety_copies(&kitchen), kept);
    assert_eq!(std::fs::read(&set_aside).unwrap(), b"a library set aside");
}

#[test]
fn using_that_library_never_puts_the_github_board_in_an_archived_notebook() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let mut notebooks: Vec<Note> =
        study.store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Notebook).collect();
    notebooks.sort_by(|a, b| (a.position, &a.id).cmp(&(b.position, &b.id)));
    let allotment = note(&study.store, NoteKind::Notebook, "Allotment");
    // The first notebook by position is archived.
    assert_ne!(notebooks[0].id, allotment.id);
    study.store.set_note_archived(&notebooks[0].id, true).unwrap();
    page(&study.store, "Garden plan", "Beans by the wall");
    let board = board_with(&kitchen.store, &[ALMANAC]);
    kitchen.store.folder_begin(kitchen.device.clone()).unwrap();

    use_that(&kitchen, &file_of(&study)).unwrap();

    let kept = kitchen.store.get_note(&board.id).unwrap().expect("the board is there");
    assert_eq!(kept.parent_id.as_deref(), Some(allotment.id.as_str()), "in the first notebook that is shown");
}
