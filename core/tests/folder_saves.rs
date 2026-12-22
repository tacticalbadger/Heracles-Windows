//! A library kept in a folder: a save that says what it was made from. An
//! editor that loaded a page at one revision may save after a join stored
//! another Mac's version of it. The version it would write over is first
//! kept as a copy beside the page, as a join keeps one, and then the save
//! goes in.

mod support;

use heracles_core::{Change, ChangeObserver, Note, NoteKind};
use serde_json::json;
use sha2::{Digest, Sha256};
use std::sync::{Arc, Mutex};
use support::folder::{KITCHEN, Mac, STUDY, adopt, give, mac, page, raw, same, settle, stamp_at, text_of};

const TEN: &str = "2026-12-21T10:00:00.000Z";
const TEN_PAST: &str = "2026-12-21T10:10:00.000Z";

/// Study and Kitchen as two Macs of one library, settled.
fn two_macs() -> (Mac, Mac) {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    adopt(&study, &kitchen);
    settle(&[&study, &kitchen]);
    (study, kitchen)
}

/// A document of one paragraph of `text`.
fn paragraph(text: &str) -> String {
    json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": text}]}
    ]})
    .to_string()
}

/// The revision a Mac's document of a note is at.
fn revision(mac: &Mac, id: &str) -> i64 {
    mac.store.get_document(id).unwrap().expect("the note has a document").revision
}

/// The hash of what a note says, as a Mac has recorded it.
fn says_hash(mac: &Mac, id: &str) -> String {
    raw(mac)
        .query_row("SELECT says_hash FROM folder_things WHERE kind = 'note' AND id = ?1", [id], |row| row.get(0))
        .unwrap()
}

/// The id a kept-twice copy of `original` is given when the losing version
/// says what `hash` hashes: worked out here as the format prescribes.
fn kept_id(original: &str, hash: &str) -> String {
    let digest = Sha256::digest(format!("heracles-kept-twice\x1f{original}\x1f{hash}").as_bytes());
    let hex: String = digest.iter().take(16).map(|byte| format!("{byte:02x}")).collect();
    format!("{}-{}-{}-{}-{}", &hex[0..8], &hex[8..12], &hex[12..16], &hex[16..20], &hex[20..32])
}

/// The copies a Mac holds of a note.
fn copies_of(mac: &Mac, original: &Note) -> Vec<Note> {
    let prefix = format!("{} (from ", original.title);
    let mut notes = mac.store.list_notes().unwrap();
    notes.retain(|note| note.id != original.id && note.title.starts_with(&prefix));
    notes
}

/// The garden page on both Macs, with "old" on each, and then Study's
/// "from Study" taken in by Kitchen. Returns the revision Kitchen's page
/// was at before the join stored Study's version.
fn study_arrives() -> (Mac, Mac, Note, i64) {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "old");
    settle(&[&study, &kitchen]);
    let before = revision(&kitchen, &garden.id);
    study.store.save_document(&garden.id, &paragraph("from Study"), None).unwrap();
    assert!(stamp_at(&study, TEN));
    give(&study, &kitchen);
    assert_eq!(text_of(&kitchen.store, &garden.id), "from Study");
    assert_eq!(revision(&kitchen, &garden.id), before + 1);
    (study, kitchen, garden, before)
}

#[derive(Default)]
struct Recorder {
    batches: Mutex<Vec<Vec<Change>>>,
}

impl ChangeObserver for Recorder {
    fn on_changes(&self, changes: Vec<Change>) {
        self.batches.lock().unwrap().push(changes);
    }
}

#[test]
fn a_save_made_from_what_is_stored_is_an_ordinary_save() {
    let (_study, kitchen, garden, before) = study_arrives();

    let stored = kitchen
        .store
        .save_document_from(&garden.id, &paragraph("from Study, and more"), Some("editor"), before + 1)
        .unwrap();

    assert_eq!(stored.revision, before + 2, "the revision goes up by one");
    assert_eq!(text_of(&kitchen.store, &garden.id), "from Study, and more");
    assert!(copies_of(&kitchen, &garden).is_empty(), "no copy is made");
}

#[test]
fn a_save_made_from_before_a_version_arrived_keeps_that_version_first() {
    let (study, kitchen, garden, before) = study_arrives();
    let recorder = Arc::new(Recorder::default());
    kitchen.store.subscribe(recorder.clone());

    let stored = kitchen
        .store
        .save_document_from(&garden.id, &paragraph("old and one more key"), Some("editor"), before)
        .unwrap();

    assert_eq!(stored.revision, before + 2);
    assert_eq!(text_of(&kitchen.store, &garden.id), "old and one more key");
    let copies = copies_of(&kitchen, &garden);
    assert_eq!(copies.len(), 1, "{copies:?}");
    let copy = &copies[0];
    assert_eq!(copy.title, "Garden plan (from Study MacBook)");
    assert_eq!(copy.kind, NoteKind::Page);
    assert_eq!(text_of(&kitchen.store, &copy.id), "from Study");
    let original = kitchen.store.get_note(&garden.id).unwrap().unwrap();
    assert_eq!((&copy.parent_id, copy.position), (&original.parent_id, original.position), "it sits beside it");
    assert!(!copy.favorited);
    let counts: (String, String) = raw(&kitchen)
        .query_row(
            "SELECT says_counts, sits_counts FROM folder_things WHERE kind = 'note' AND id = ?1",
            [&copy.id],
            |row| Ok((row.get(0)?, row.get(1)?)),
        )
        .unwrap();
    assert_eq!(counts, (r#"{"kept":1}"#.to_string(), r#"{"kept":1}"#.to_string()));

    let batches = recorder.batches.lock().unwrap().clone();
    assert_eq!(batches.len(), 1, "one write: {batches:?}");
    assert!(
        batches[0].iter().any(|change| matches!(change, Change::NotesChanged { ids } if ids.contains(&copy.id))),
        "the copy is announced: {batches:?}"
    );
    assert!(
        batches[0].iter().any(|change| matches!(change,
            Change::DocumentChanged { note_id, origin, .. } if *note_id == garden.id && origin.as_deref() == Some("editor"))),
        "the save is announced: {batches:?}"
    );

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    assert_eq!(text_of(&study.store, &garden.id), "old and one more key");
    let theirs = copies_of(&study, &garden);
    assert_eq!(theirs.len(), 1, "{theirs:?}");
    assert_eq!(theirs[0].id, copy.id);
    assert_eq!(text_of(&study.store, &copy.id), "from Study");
}

#[test]
fn nothing_typed_and_nothing_copied() {
    let (_study, kitchen, garden, before) = study_arrives();
    let recorder = Arc::new(Recorder::default());
    kitchen.store.subscribe(recorder.clone());

    let stored = kitchen.store.save_document_from(&garden.id, &paragraph("from Study"), Some("editor"), before).unwrap();

    assert_eq!(stored.revision, before + 1, "the revision stays");
    assert_eq!(text_of(&kitchen.store, &garden.id), "from Study");
    assert!(copies_of(&kitchen, &garden).is_empty(), "no copy is made");
    assert!(recorder.batches.lock().unwrap().is_empty(), "nothing is announced");
    assert!(!stamp_at(&kitchen, TEN_PAST), "nothing changed to be counted");
}

#[test]
fn a_second_stale_save_makes_no_second_copy() {
    let (study, kitchen, garden, before) = study_arrives();
    kitchen.store.save_document_from(&garden.id, &paragraph("old and one more key"), Some("editor"), before).unwrap();
    let copy = copies_of(&kitchen, &garden).remove(0);
    settle(&[&study, &kitchen]);

    // Study's same version is written again and taken in again: the version
    // stored on Kitchen is one already kept.
    study.store.save_document(&garden.id, &paragraph("from Study"), None).unwrap();
    assert!(stamp_at(&study, TEN_PAST));
    give(&study, &kitchen);
    assert_eq!(text_of(&kitchen.store, &garden.id), "from Study");
    assert_eq!(says_hash(&kitchen, &garden.id), says_hash(&study, &garden.id));
    let taken: i64 = raw(&kitchen)
        .query_row("SELECT taken_revision FROM folder_things WHERE kind = 'note' AND id = ?1", [&garden.id], |row| {
            row.get(0)
        })
        .unwrap();
    assert_eq!(taken, revision(&kitchen, &garden.id), "what is stored was taken from the folder");

    let stored =
        kitchen.store.save_document_from(&garden.id, &paragraph("old and two more keys"), Some("editor"), before).unwrap();

    assert_eq!(text_of(&kitchen.store, &garden.id), "old and two more keys");
    assert_eq!(stored.revision, revision(&kitchen, &garden.id));
    let copies = copies_of(&kitchen, &garden);
    assert_eq!(copies.len(), 1, "{copies:?}");
    assert_eq!(copies[0].id, copy.id);
}

#[test]
fn a_stale_save_after_this_macs_own_save_copies_nothing_more() {
    let (_study, kitchen, garden, before) = study_arrives();
    kitchen.store.save_document_from(&garden.id, &paragraph("old and one more key"), Some("editor"), before).unwrap();
    assert_eq!(copies_of(&kitchen, &garden).len(), 1);

    // The same editor saves again, still saying it began from the revision
    // before the join. What is stored now is this Mac's own.
    let stored =
        kitchen.store.save_document_from(&garden.id, &paragraph("old and two more keys"), Some("editor"), before).unwrap();

    assert_eq!(stored.revision, before + 3);
    assert_eq!(text_of(&kitchen.store, &garden.id), "old and two more keys");
    let copies = copies_of(&kitchen, &garden);
    assert_eq!(copies.len(), 1, "no further copy: {copies:?}");
    assert_eq!(text_of(&kitchen.store, &copies[0].id), "from Study");
}

#[test]
fn a_save_from_another_window_of_this_mac_makes_no_copy() {
    let (_study, kitchen) = two_macs();
    let garden = page(&kitchen.store, "Garden plan", "old");
    assert!(stamp_at(&kitchen, TEN));
    let before = revision(&kitchen, &garden.id);

    kitchen.store.save_document_from(&garden.id, &paragraph("one window"), Some("one"), before).unwrap();
    let stored =
        kitchen.store.save_document_from(&garden.id, &paragraph("another window"), Some("another"), before).unwrap();

    assert_eq!(stored.revision, before + 2);
    assert_eq!(text_of(&kitchen.store, &garden.id), "another window");
    assert!(copies_of(&kitchen, &garden).is_empty(), "no copy is made");
}

#[test]
fn a_save_from_another_window_after_a_join_makes_no_copy() {
    let (_study, kitchen, garden, before) = study_arrives();

    kitchen.store.save_document_from(&garden.id, &paragraph("one window"), Some("one"), before + 1).unwrap();
    kitchen.store.save_document_from(&garden.id, &paragraph("another window"), Some("another"), before + 1).unwrap();

    assert_eq!(text_of(&kitchen.store, &garden.id), "another window");
    assert!(copies_of(&kitchen, &garden).is_empty(), "no copy is made");
}

#[test]
fn the_copy_made_this_way_is_the_one_a_join_would_have_made() {
    let (study, kitchen, garden, before) = study_arrives();
    let studys = says_hash(&study, &garden.id);

    kitchen.store.save_document_from(&garden.id, &paragraph("old and one more key"), Some("editor"), before).unwrap();

    let copy = copies_of(&kitchen, &garden).remove(0);
    assert_eq!(copy.id, kept_id(&garden.id, &studys));
    let (says, says_at): (String, String) = raw(&kitchen)
        .query_row("SELECT says_hash, says_at FROM folder_things WHERE kind = 'note' AND id = ?1", [&copy.id], |row| {
            Ok((row.get(0)?, row.get(1)?))
        })
        .unwrap();
    let study_at: String = raw(&study)
        .query_row("SELECT says_at FROM folder_things WHERE kind = 'note' AND id = ?1", [&garden.id], |row| {
            row.get(0)
        })
        .unwrap();
    assert_eq!(says_at, study_at, "its time is the stored version's");
    assert_ne!(says, studys, "its title is its own");
}

#[test]
fn with_no_folder_ever_used_it_is_an_ordinary_save() {
    let alone = mac(STUDY);
    let garden = page(&alone.store, "Garden plan", "old");
    let before = revision(&alone, &garden.id);

    let stored = alone.store.save_document_from(&garden.id, &paragraph("new"), Some("editor"), before - 1).unwrap();

    assert_eq!(stored.revision, before + 1);
    assert_eq!(text_of(&alone.store, &garden.id), "new");
    assert!(copies_of(&alone, &garden).is_empty());
    let rows: i64 = raw(&alone).query_row("SELECT COUNT(*) FROM folder_things", [], |row| row.get(0)).unwrap();
    assert_eq!(rows, 0);
}

#[test]
fn a_stale_save_over_an_empty_page_of_this_macs_own_keeps_no_copy() {
    let (study, kitchen) = two_macs();
    // A page with no document stored, on both Macs.
    let garden = study
        .store
        .create_note(heracles_core::NewNote { title: Some("Garden plan".to_string()), ..Default::default() })
        .unwrap();
    settle(&[&study, &kitchen]);
    let stored = |mac: &Mac| -> i64 {
        raw(mac).query_row("SELECT count(*) FROM documents WHERE note_id = ?1", [&garden.id], |row| row.get(0)).unwrap()
    };
    assert_eq!((stored(&study), stored(&kitchen)), (0, 0));

    // Kitchen types in it; Study, later, renames it and has no document.
    kitchen.store.save_document(&garden.id, &paragraph("Beans by the wall"), None).unwrap();
    assert!(stamp_at(&kitchen, TEN));
    study.store.rename_note(&garden.id, "Garden plan, spring").unwrap();
    assert!(stamp_at(&study, TEN_PAST));
    let opened_at = revision(&kitchen, &garden.id);

    // Study's version wins as the later, with no document: Kitchen keeps
    // an empty one of its own, and its own text as a copy.
    let report = give(&study, &kitchen);
    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "");
    let taken: Option<i64> = raw(&kitchen)
        .query_row("SELECT taken_revision FROM folder_things WHERE id = ?1", [&garden.id], |row| row.get(0))
        .unwrap();
    assert_eq!(taken, None, "the empty page was not taken from the folder");

    // An editor still open on Kitchen's text saves: it writes over an empty
    // page, and no empty page is kept "(from …)".
    kitchen.store.save_document_from(&garden.id, &paragraph("Beans and peas"), Some("editor"), opened_at).unwrap();
    let copies: Vec<Note> = kitchen
        .store
        .list_notes()
        .unwrap()
        .into_iter()
        .filter(|note| note.id != garden.id && note.kind == NoteKind::Page)
        .collect();
    assert_eq!(copies.len(), 1, "only the copy of Kitchen's own text: {copies:?}");
    assert_eq!(text_of(&kitchen.store, &copies[0].id), "Beans by the wall");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans and peas");

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}
