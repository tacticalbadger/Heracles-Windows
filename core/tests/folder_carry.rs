//! A library kept in a folder: pictures and PDFs, carried both ways.
//!
//! The core never reads a PDF, so a PDF here is a PDF's first bytes and
//! filler, and a picture is a few bytes that stand in for one.

mod support;

use heracles_core::{CarryReport, NewNote, Note, PdfText, StoredImage};
use serde_json::json;
use sha2::{Digest, Sha256};
use std::path::{Path, PathBuf};
use support::folder::{KITCHEN, Mac, STUDY, adopt, give, mac, raw, settle};
use tempfile::TempDir;

/// Study and Kitchen sharing one library, and the folder they share.
struct Two {
    study: Mac,
    kitchen: Mac,
    folder: TempDir,
}

fn two_macs() -> Two {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    adopt(&study, &kitchen);
    settle(&[&study, &kitchen]);
    Two { study, kitchen, folder: tempfile::tempdir().unwrap() }
}

impl Two {
    fn carry(&self, mac: &Mac) -> CarryReport {
        mac.store.folder_carry(self.folder.path().to_string_lossy().into_owned()).unwrap()
    }

    fn in_folder(&self, kind: &str, hash: &str) -> PathBuf {
        self.folder.path().join(kind).join(&hash[..2]).join(hash)
    }
}

fn sha256(bytes: &[u8]) -> String {
    Sha256::digest(bytes).iter().map(|byte| format!("{byte:02x}")).collect()
}

/// A page on `mac` that shows a picture of `bytes`.
fn picture_page(mac: &Mac, bytes: &[u8]) -> (Note, StoredImage) {
    let picture = mac.store.store_image(bytes, "image/png").unwrap();
    let content = json!({"type": "doc", "content": [
        {"type": "image", "attrs": {"src": picture.url, "alt": "The bean rows"}}
    ]})
    .to_string();
    let note = mac
        .store
        .create_note(NewNote { title: Some("Garden plan".to_string()), content: Some(content), ..NewNote::default() })
        .unwrap();
    (note, picture)
}

const TIMETABLE: &[u8] = b"%PDF-1.4\nwhat stands in for the bus timetable";

/// A PDF imported on `mac`, and its hash.
fn pdf(mac: &Mac, bytes: &[u8]) -> (Note, String) {
    let source = mac.dir.path().join("Timetable.pdf");
    std::fs::write(&source, bytes).unwrap();
    let text = PdfText { pages: vec!["Buses to town".to_string()], copyable: true };
    let note = mac.store.import_pdf(&source.to_string_lossy(), None, text).unwrap();
    std::fs::remove_file(&source).unwrap();
    (note, sha256(bytes))
}

/// Where `mac` keeps the file a note shows, if it has it.
fn kept_pdf(mac: &Mac, note: &Note) -> Option<PathBuf> {
    mac.store.note_file(&note.id).unwrap().and_then(|file| file.path).map(PathBuf::from)
}

fn let_go(mac: &Mac) -> Vec<String> {
    let connection = raw(mac);
    let mut statement = connection.prepare("SELECT hash FROM folder_let_go ORDER BY hash").unwrap();
    statement.query_map([], |row| row.get(0)).unwrap().collect::<rusqlite::Result<_>>().unwrap()
}

/// Every name under `folder`, at any depth, sorted.
fn everything_in(folder: &Path) -> Vec<String> {
    fn walk(folder: &Path, root: &Path, found: &mut Vec<String>) {
        for entry in std::fs::read_dir(folder).unwrap().flatten() {
            let path = entry.path();
            found.push(path.strip_prefix(root).unwrap().to_string_lossy().into_owned());
            if path.is_dir() {
                walk(&path, root, found);
            }
        }
    }
    let mut found = Vec::new();
    walk(folder, folder, &mut found);
    found.sort();
    found
}

#[test]
fn a_picture_goes_into_the_folder_and_out_to_the_other_mac() {
    let two = two_macs();
    let bytes = b"what stands in for a picture of the bean rows";
    let (_, picture) = picture_page(&two.study, bytes);

    let put = two.carry(&two.study);

    assert_eq!(put, CarryReport { put_in: 1, ..CarryReport::default() });
    assert_eq!(std::fs::read(two.in_folder("images", &picture.hash)).unwrap(), bytes);

    give(&two.study, &two.kitchen);
    assert_eq!(two.kitchen.store.image_path(&picture.hash).unwrap(), None, "not yet carried");
    let brought = two.carry(&two.kitchen);

    assert_eq!(brought, CarryReport { brought: vec![picture.hash.clone()], ..CarryReport::default() });
    let path = two.kitchen.store.image_path(&picture.hash).unwrap().expect("Kitchen has the picture's file");
    assert_eq!(std::fs::read(path).unwrap(), bytes);
}

#[test]
fn a_pdf_travels_the_same_way() {
    let two = two_macs();
    let (timetable, hash) = pdf(&two.study, TIMETABLE);

    let put = two.carry(&two.study);

    assert_eq!(put, CarryReport { put_in: 1, ..CarryReport::default() });
    assert_eq!(std::fs::read(two.in_folder("files", &hash)).unwrap(), TIMETABLE);

    give(&two.study, &two.kitchen);
    assert_eq!(kept_pdf(&two.kitchen, &timetable), None, "not yet carried");
    let brought = two.carry(&two.kitchen);

    assert_eq!(brought, CarryReport { brought: vec![hash], ..CarryReport::default() });
    let path = kept_pdf(&two.kitchen, &timetable).expect("Kitchen has the PDF's file");
    assert_eq!(std::fs::read(path).unwrap(), TIMETABLE);
}

#[test]
fn a_file_whose_bytes_are_not_its_name_is_not_accepted() {
    let two = two_macs();
    let (timetable, hash) = pdf(&two.study, TIMETABLE);
    two.carry(&two.study);
    give(&two.study, &two.kitchen);
    // Half of it, as a service might show a file it has not finished bringing.
    let there = two.in_folder("files", &hash);
    std::fs::write(&there, &TIMETABLE[..TIMETABLE.len() / 2]).unwrap();

    let refused = two.carry(&two.kitchen);

    assert_eq!(refused, CarryReport { waiting: 1, ..CarryReport::default() });
    assert_eq!(kept_pdf(&two.kitchen, &timetable), None, "nothing is under the final name");
    let kitchens = everything_in(two.kitchen.dir.path());
    assert!(!kitchens.iter().any(|name| name.contains(&hash)), "{kitchens:?}");
    let incoming = two.kitchen.dir.path().join("files").join("incoming");
    assert!(!incoming.exists() || everything_in(&incoming).is_empty(), "the copy that was refused is gone");

    // Whole again, it is taken.
    std::fs::write(&there, TIMETABLE).unwrap();
    let taken = two.carry(&two.kitchen);
    assert_eq!(taken, CarryReport { brought: vec![hash], ..CarryReport::default() });
    assert_eq!(std::fs::read(kept_pdf(&two.kitchen, &timetable).unwrap()).unwrap(), TIMETABLE);
}

#[test]
fn a_note_whose_file_is_nowhere_is_waiting() {
    let two = two_macs();
    let (timetable, hash) = pdf(&two.study, TIMETABLE);
    two.carry(&two.study);
    give(&two.study, &two.kitchen);
    std::fs::remove_file(two.in_folder("files", &hash)).unwrap();
    std::fs::remove_file(kept_pdf(&two.study, &timetable).unwrap()).unwrap();

    assert_eq!(two.carry(&two.kitchen), CarryReport { waiting: 1, ..CarryReport::default() });
    assert_eq!(two.carry(&two.study), CarryReport { waiting: 1, ..CarryReport::default() });
}

#[test]
fn a_pdf_deleted_for_good_leaves_the_folder() {
    let two = two_macs();
    let (timetable, hash) = pdf(&two.study, TIMETABLE);
    two.carry(&two.study);

    two.study.store.delete_note(&timetable.id).unwrap();
    assert_eq!(let_go(&two.study), [hash.as_str()]);
    let removed = two.carry(&two.study);

    assert_eq!(removed, CarryReport { removed: 1, ..CarryReport::default() });
    assert!(!two.in_folder("files", &hash).exists());
    assert!(let_go(&two.study).is_empty());
}

#[test]
fn a_pdf_another_note_still_shows_is_put_back() {
    let two = two_macs();
    let (timetable, hash) = pdf(&two.study, TIMETABLE);
    two.carry(&two.study);
    give(&two.study, &two.kitchen);
    two.carry(&two.kitchen);
    let duplicate = two.kitchen.store.duplicate_note(&timetable.id).unwrap();

    two.study.store.delete_note(&timetable.id).unwrap();
    assert_eq!(two.carry(&two.study).removed, 1);
    assert!(!two.in_folder("files", &hash).exists());

    let put_back = two.carry(&two.kitchen);
    assert_eq!(put_back, CarryReport { put_in: 1, ..CarryReport::default() });
    assert_eq!(std::fs::read(two.in_folder("files", &hash)).unwrap(), TIMETABLE);

    give(&two.kitchen, &two.study);
    let brought = two.carry(&two.study);
    assert_eq!(brought.brought, [hash.as_str()]);
    assert_eq!(std::fs::read(kept_pdf(&two.study, &duplicate).expect("Study has it again")).unwrap(), TIMETABLE);
}

#[test]
fn a_pdf_imported_again_before_the_carry_is_not_removed() {
    let two = two_macs();
    let (timetable, hash) = pdf(&two.study, TIMETABLE);
    two.carry(&two.study);
    two.study.store.delete_note(&timetable.id).unwrap();
    assert_eq!(let_go(&two.study), [hash.as_str()]);

    let (again, _) = pdf(&two.study, TIMETABLE);
    let carried = two.carry(&two.study);

    assert_eq!(carried, CarryReport::default());
    assert_eq!(std::fs::read(two.in_folder("files", &hash)).unwrap(), TIMETABLE);
    assert!(let_go(&two.study).is_empty());
    assert!(kept_pdf(&two.study, &again).is_some());
}

#[test]
fn a_file_no_note_here_uses_is_left_alone() {
    let two = two_macs();
    let bytes = b"a picture of a note still on its way";
    let hash = sha256(bytes);
    let there = two.in_folder("images", &hash);
    std::fs::create_dir_all(there.parent().unwrap()).unwrap();
    std::fs::write(&there, bytes).unwrap();

    let carried = two.carry(&two.study);

    assert_eq!(carried, CarryReport::default());
    assert_eq!(std::fs::read(&there).unwrap(), bytes);
    assert_eq!(two.study.store.image_path(&hash).unwrap(), None);
}

#[test]
fn a_folder_that_has_gone_is_an_error_and_is_not_made_again() {
    let two = two_macs();
    picture_page(&two.study, b"what stands in for a picture of the bean rows");
    let gone = two.folder.path().join("unplugged");

    let carried = two.study.store.folder_carry(gone.to_string_lossy().into_owned());

    assert!(carried.is_err(), "{carried:?}");
    assert!(!gone.exists(), "the folder is not made again");
}

#[test]
fn carrying_twice_does_nothing_the_second_time() {
    let two = two_macs();
    picture_page(&two.study, b"what stands in for a picture of the bean rows");
    pdf(&two.study, TIMETABLE);
    give(&two.study, &two.kitchen);
    picture_page(&two.kitchen, b"what stands in for a picture of the herb pots");

    for mac in [&two.study, &two.kitchen, &two.study, &two.kitchen] {
        two.carry(mac);
    }
    let folder = everything_in(two.folder.path());

    assert_eq!(two.carry(&two.study), CarryReport::default());
    assert_eq!(two.carry(&two.kitchen), CarryReport::default());
    assert_eq!(everything_in(two.folder.path()), folder);
    assert!(!folder.iter().any(|name| name.ends_with(".partial")), "{folder:?}");
}
