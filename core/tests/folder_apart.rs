//! A library kept in a folder: a part of a thing both Macs have was changed
//! on each before either saw the other's change. A document, or a task's
//! title or notes, is kept twice: the later version keeps the place, and
//! the other becomes a copy beside it. Anything else is settled by the
//! later change, whole, and no copy is made.

mod support;

use heracles_core::store::folder_internals::{Kind, things};
use heracles_core::{JoinReport, NewNote, NewTask, Note, NoteKind, PdfText, Store, Task, TaskPatch};
use rusqlite::params;
use serde_json::json;
use sha2::{Digest, Sha256};
use std::collections::BTreeSet;
use support::folder::{
    KITCHEN, LOFT, Mac, STUDY, adopt, file_of, give, join, mac, page, raw, same, settle, stamp_at, text_of,
};

const TEN: &str = "2026-12-21T10:00:00.000Z";
const FIVE_PAST: &str = "2026-12-21T10:05:00.000Z";
const TEN_PAST: &str = "2026-12-21T10:10:00.000Z";

/// Study and Kitchen as two Macs of one library that have each taken in
/// what the other began with.
fn two_macs() -> (Mac, Mac) {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    adopt(&study, &kitchen);
    settle(&[&study, &kitchen]);
    (study, kitchen)
}

/// Study, Kitchen and Loft as three Macs of one library, settled.
fn three_macs() -> (Mac, Mac, Mac) {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let loft = mac(LOFT);
    adopt(&study, &kitchen);
    adopt(&study, &loft);
    settle(&[&study, &kitchen, &loft]);
    (study, kitchen, loft)
}

/// A document of one paragraph of `text`.
fn paragraph(text: &str) -> String {
    json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": text}]}
    ]})
    .to_string()
}

fn note(store: &Store, kind: NoteKind, title: &str, parent: Option<&Note>) -> Note {
    store
        .create_note(NewNote {
            kind: Some(kind),
            title: Some(title.to_string()),
            parent_id: parent.map(|parent| parent.id.clone()),
            ..NewNote::default()
        })
        .unwrap()
}

/// A page of one paragraph of `text`, inside `parent`.
fn page_in(store: &Store, parent: &Note, title: &str, text: &str) -> Note {
    store
        .create_note(NewNote {
            title: Some(title.to_string()),
            parent_id: Some(parent.id.clone()),
            content: Some(paragraph(text)),
            ..NewNote::default()
        })
        .unwrap()
}

fn card(store: &Store, list: &Note, column: &str, title: &str) -> Task {
    store
        .create_task(NewTask {
            todo_list_id: list.id.clone(),
            column_id: Some(column.to_string()),
            title: Some(title.to_string()),
            ..NewTask::default()
        })
        .unwrap()
}

/// A PDF kept by the store: a PDF's first bytes and filler, with the text
/// an app would have read from it.
fn pdf(store: &Store, name: &str, text: &str) -> Note {
    let outside = tempfile::tempdir().unwrap();
    let source = outside.path().join(name);
    std::fs::write(&source, format!("%PDF-1.4\n{text}")).unwrap();
    store
        .import_pdf(&source.to_string_lossy(), None, PdfText { pages: vec![text.to_string()], copyable: false })
        .unwrap()
}

/// Write `text` as a note's document on a Mac, and stamp it as changed at
/// `at`.
fn write(mac: &Mac, id: &str, text: &str, at: &str) {
    mac.store.save_document(id, &paragraph(text), None).unwrap();
    assert!(stamp_at(mac, at), "the change is counted on {}", mac.device.name);
}

/// The hash of what a thing says, as a Mac has recorded it.
fn says_hash(mac: &Mac, kind: &str, id: &str) -> String {
    raw(mac)
        .query_row("SELECT says_hash FROM folder_things WHERE kind = ?1 AND id = ?2", [kind, id], |row| row.get(0))
        .unwrap()
}

/// The id a kept-twice copy of `original` is given when the losing version
/// says what `hash` hashes: worked out here as the format prescribes.
fn kept_id(original: &str, hash: &str) -> String {
    let digest = Sha256::digest(format!("heracles-kept-twice\x1f{original}\x1f{hash}").as_bytes());
    let hex: String = digest.iter().take(16).map(|byte| format!("{byte:02x}")).collect();
    format!("{}-{}-{}-{}-{}", &hex[0..8], &hex[8..12], &hex[12..16], &hex[16..20], &hex[20..32])
}

/// The notes of a Mac whose title begins with `title`, the original and
/// any copies of it, by title.
fn titled(mac: &Mac, title: &str) -> Vec<Note> {
    let mut notes = mac.store.list_notes().unwrap();
    notes.retain(|note| note.title.starts_with(title));
    notes.sort_by(|a, b| a.title.cmp(&b.title));
    notes
}

/// The copies a Mac holds of a note: the notes titled as it is, and more.
fn copies_of(mac: &Mac, original: &Note) -> Vec<Note> {
    let mut notes = titled(mac, &format!("{} (from ", original.title));
    notes.retain(|note| note.id != original.id);
    notes
}

/// What each note says, as plain text, for a Mac's notes `notes`.
fn texts(mac: &Mac, notes: &[Note]) -> BTreeSet<String> {
    notes.iter().map(|note| text_of(&mac.store, &note.id)).collect()
}

/// Give each Mac's library to every other, as `settle` does, and return
/// every report. Stops once a whole round finds no Mac ahead.
fn rounds(macs: &[&Mac]) -> Vec<JoinReport> {
    let mut reports = Vec::new();
    for _ in 0..12 {
        let mut ahead = false;
        for (giver, from) in macs.iter().enumerate() {
            for (taker, to) in macs.iter().enumerate() {
                if giver != taker {
                    let report = give(from, to);
                    ahead |= report.ahead;
                    reports.push(report);
                }
            }
        }
        if !ahead {
            return reports;
        }
    }
    panic!("after twelve rounds a Mac still holds what another's file lacks");
}

/// After `settle`, a Mac's file tells the other nothing, and a stamp finds
/// nothing the joins left uncounted.
fn quiet(a: &Mac, b: &Mac) {
    let report = give(a, b);
    assert_eq!(report.taken, 0, "{report:?}");
    assert!(!report.ahead, "{report:?}");
    for mac in [a, b] {
        assert!(!stamp_at(mac, TEN_PAST), "nothing is left to count on {}", mac.device.name);
    }
}

/// The garden page on two Macs, a favourite, with Study's text written at
/// `study_at` and Kitchen's at `kitchen_at`.
fn garden_apart(study_at: &str, kitchen_at: &str) -> (Mac, Mac, Note) {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    let garden = study.store.set_note_favorited(&garden.id, true).unwrap();
    settle(&[&study, &kitchen]);
    write(&study, &garden.id, "Beans", study_at);
    write(&kitchen, &garden.id, "Peas", kitchen_at);
    (study, kitchen, garden)
}

#[test]
fn a_page_changed_on_both_is_kept_twice() {
    let (study, kitchen, garden) = garden_apart(TEN, FIVE_PAST);

    let report = give(&study, &kitchen);

    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas", "the later version keeps the place");
    let copies = copies_of(&kitchen, &garden);
    assert_eq!(copies.len(), 1, "{copies:?}");
    let copy = &copies[0];
    assert_eq!(copy.title, "Garden plan (from Study MacBook)");
    assert_eq!(copy.kind, NoteKind::Page);
    assert_eq!(text_of(&kitchen.store, &copy.id), "Beans");
    let original = kitchen.store.get_note(&garden.id).unwrap().unwrap();
    assert!(original.favorited);
    // Made at the original's place, it shares its position until the join
    // puts that right: it then sits just after it.
    assert_eq!((&copy.parent_id, copy.position), (&original.parent_id, original.position + 1), "it sits beside it");
    assert!(!copy.favorited, "a copy is not a favourite");
    assert_eq!(report.kept_twice, std::slice::from_ref(&copy.id));
    assert!(report.ahead, "Kitchen holds a copy Study's file lacks: {report:?}");
    assert!(!stamp_at(&kitchen, TEN_PAST), "what the join settled is not counted again");
    assert_eq!(kitchen.store.search_notes("beans", 10).unwrap().len(), 1, "the copy is found by its text");

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    quiet(&study, &kitchen);
    for mac in [&study, &kitchen] {
        let notes = titled(mac, "Garden plan");
        assert_eq!(notes.len(), 2, "the page and its copy on {}", mac.device.name);
        assert_eq!(text_of(&mac.store, &garden.id), "Peas", "{}", mac.device.name);
        assert_eq!(text_of(&mac.store, &copy.id), "Beans", "{}", mac.device.name);
    }
}

#[test]
fn both_macs_settling_it_at_once_make_one_copy() {
    let (study, kitchen, garden) = garden_apart(TEN, FIVE_PAST);
    let expected = kept_id(&garden.id, &says_hash(&study, "note", &garden.id));

    let from_study = file_of(&study);
    let from_kitchen = file_of(&kitchen);
    let to_kitchen = join(&kitchen, &from_study).unwrap();
    let to_study = join(&study, &from_kitchen).unwrap();

    assert_eq!(to_kitchen.kept_twice, std::slice::from_ref(&expected));
    assert_eq!(to_study.kept_twice, std::slice::from_ref(&expected));
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        let copies = copies_of(mac, &garden);
        let ids: Vec<&str> = copies.iter().map(|copy| copy.id.as_str()).collect();
        assert_eq!(ids, [expected.as_str()], "one copy on {}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_copy_made_on_two_macs_from_files_of_different_ages_ends_the_same() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    page(&study.store, "Herb bed", "Thyme");
    settle(&[&study, &kitchen]);
    write(&study, &garden.id, "Beans", TEN);
    write(&kitchen, &garden.id, "Peas", FIVE_PAST);
    // Kitchen takes a file of Study's made before Study made the page a
    // favourite, so the losing version's time of where it sits differs.
    let older = file_of(&study);
    let from_kitchen = file_of(&kitchen);
    study.store.set_note_favorited(&garden.id, true).unwrap();
    assert!(stamp_at(&study, TEN_PAST));

    let to_study = join(&study, &from_kitchen).unwrap();
    let to_kitchen = join(&kitchen, &older).unwrap();
    assert_eq!(to_study.kept_twice, to_kitchen.kept_twice, "each made the same copy");
    let copy = to_study.kept_twice[0].clone();
    let sits_at = |mac: &Mac| -> String {
        raw(mac)
            .query_row("SELECT sits_at FROM folder_things WHERE kind = 'note' AND id = ?1", [&copy], |row| row.get(0))
            .unwrap()
    };
    assert_ne!(sits_at(&study), sits_at(&kitchen), "the two copies were made with two times");

    settle(&[&study, &kitchen]);
    assert_eq!(sits_at(&study), sits_at(&kitchen), "the later time is kept on both");
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_copy_the_person_deleted_is_not_made_again() {
    let (study, kitchen, loft) = three_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    settle(&[&study, &kitchen, &loft]);
    write(&study, &garden.id, "Beans", TEN);
    write(&kitchen, &garden.id, "Peas", FIVE_PAST);
    // Files kept from before either Mac had seen the other's change.
    let old_study = file_of(&study);
    let old_kitchen = file_of(&kitchen);

    give(&study, &kitchen);
    settle(&[&study, &kitchen]);
    let copy = copies_of(&study, &garden).remove(0);
    study.store.delete_note(&copy.id).unwrap();

    // Loft settles it itself from the two old files, and makes the copy.
    join(&loft, &old_study).unwrap();
    let made = join(&loft, &old_kitchen).unwrap();
    assert_eq!(made.kept_twice, std::slice::from_ref(&copy.id), "the same copy, by its id");
    // Study's file then carries the delete to it.
    let deleted = give(&study, &loft);
    assert_eq!(deleted.deleted, 1, "{deleted:?}");

    settle(&[&study, &kitchen, &loft]);
    for mac in [&study, &kitchen, &loft] {
        assert_eq!(mac.store.get_note(&copy.id).unwrap(), None, "{}", mac.device.name);
        assert_eq!(titled(mac, "Garden plan").len(), 1, "{}", mac.device.name);
        assert_eq!(text_of(&mac.store, &garden.id), "Peas", "{}", mac.device.name);
    }
    same(&study, &kitchen);
    same(&study, &loft);
}

#[test]
fn a_copy_that_was_edited_is_not_copied_again() {
    let (study, kitchen, garden) = garden_apart(TEN, FIVE_PAST);
    give(&study, &kitchen);
    settle(&[&study, &kitchen]);
    let copy = copies_of(&study, &garden).remove(0);

    study.store.save_document(&copy.id, &paragraph("Broad beans"), None).unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let copies = copies_of(mac, &garden);
        assert_eq!(copies.len(), 1, "{}: {copies:?}", mac.device.name);
        assert_eq!(copies[0].id, copy.id);
        assert_eq!(text_of(&mac.store, &copy.id), "Broad beans", "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn the_clock_chooses_which_keeps_the_place_and_nothing_else() {
    let (study, kitchen, garden) = garden_apart(FIVE_PAST, TEN);

    let report = give(&study, &kitchen);

    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans");
    let copies = copies_of(&kitchen, &garden);
    assert_eq!(copies.len(), 1, "{copies:?}");
    assert_eq!(copies[0].title, "Garden plan (from Kitchen MacBook)");
    assert_eq!(text_of(&kitchen.store, &copies[0].id), "Peas");
    assert_eq!(report.kept_twice, [copies[0].id.clone()]);

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    quiet(&study, &kitchen);
    assert_eq!(text_of(&study.store, &garden.id), "Beans");
    assert_eq!(text_of(&study.store, &copies[0].id), "Peas");
}

#[test]
fn equal_times_are_settled_by_the_hash() {
    let (study, kitchen, garden) = garden_apart(TEN, TEN);

    settle(&[&study, &kitchen]);

    same(&study, &kitchen);
    quiet(&study, &kitchen);
    for mac in [&study, &kitchen] {
        let notes = titled(mac, "Garden plan");
        assert_eq!(notes.len(), 2, "{}: {notes:?}", mac.device.name);
        assert_eq!(copies_of(mac, &garden).len(), 1, "{}", mac.device.name);
        assert_eq!(texts(mac, &notes), ["Beans".to_string(), "Peas".to_string()].into());
    }
}

#[test]
fn three_versions_give_two_copies_in_every_order() {
    let orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
    for order in orders {
        let (study, kitchen, loft) = three_macs();
        let garden = page(&study.store, "Garden plan", "Seeds");
        settle(&[&study, &kitchen, &loft]);
        write(&study, &garden.id, "Beans", TEN);
        write(&kitchen, &garden.id, "Peas", FIVE_PAST);
        write(&loft, &garden.id, "Leeks", TEN_PAST);
        let expected: BTreeSet<String> = [&study, &kitchen]
            .iter()
            .map(|mac| kept_id(&garden.id, &says_hash(mac, "note", &garden.id)))
            .collect();

        // Each Mac in turn gives its file to the other two.
        let macs = [&study, &kitchen, &loft];
        for giver in order {
            for taker in 0..3 {
                if taker != giver {
                    give(macs[giver], macs[taker]);
                }
            }
        }
        settle(&macs);

        for mac in macs {
            let name = &mac.device.name;
            assert_eq!(text_of(&mac.store, &garden.id), "Leeks", "{order:?} on {name}");
            let copies: BTreeSet<String> = copies_of(mac, &garden).into_iter().map(|copy| copy.id).collect();
            assert_eq!(copies, expected, "{order:?} on {name}");
            let notes = titled(mac, "Garden plan");
            assert_eq!(texts(mac, &notes), ["Beans", "Leeks", "Peas"].map(String::from).into(), "{order:?}");
        }
        same(&study, &kitchen);
        same(&study, &loft);
    }
}

#[test]
fn a_whiteboard_and_a_mind_map_are_kept_twice_as_what_they_are() {
    let (study, kitchen) = two_macs();
    let board = note(&study.store, NoteKind::Whiteboard, "Trip board", None);
    let map = note(&study.store, NoteKind::MindMap, "Trip map", None);
    settle(&[&study, &kitchen]);
    for thing in [&board, &map] {
        write(&study, &thing.id, "Beans", TEN);
        write(&kitchen, &thing.id, "Peas", FIVE_PAST);
    }

    let report = give(&study, &kitchen);
    assert_eq!(report.kept_twice.len(), 2, "{report:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        for (thing, kind) in [(&board, NoteKind::Whiteboard), (&map, NoteKind::MindMap)] {
            let copies = copies_of(mac, thing);
            assert_eq!(copies.len(), 1, "{}: {copies:?}", mac.device.name);
            assert_eq!(copies[0].kind, kind, "{}", mac.device.name);
            assert_eq!(text_of(&mac.store, &copies[0].id), "Beans");
            assert_eq!(text_of(&mac.store, &thing.id), "Peas");
        }
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

/// A note changed on both Macs in a way that is not its document: Study's
/// change at ten, Kitchen's at five past. After `settle` both have
/// Kitchen's, no copy was made, and the library holds as many notes.
fn later_title_wins(study: &Mac, kitchen: &Mac, change: impl Fn(&Mac, &str)) {
    let before = study.store.list_notes().unwrap().len();
    change(study, "Study");
    assert!(stamp_at(study, TEN));
    change(kitchen, "Kitchen");
    assert!(stamp_at(kitchen, FIVE_PAST));

    let reports = rounds(&[study, kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    for mac in [study, kitchen] {
        assert_eq!(mac.store.list_notes().unwrap().len(), before, "no copy on {}", mac.device.name);
    }
    same(study, kitchen);
    quiet(study, kitchen);
}

#[test]
fn a_title_changed_on_both_is_settled_by_the_later_and_no_copy_is_made() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    settle(&[&study, &kitchen]);
    later_title_wins(&study, &kitchen, |mac, who| {
        mac.store.rename_note(&garden.id, &format!("{who} plan")).unwrap();
    });
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&garden.id).unwrap().unwrap().title, "Kitchen plan");
        assert_eq!(text_of(&mac.store, &garden.id), "Seeds");
    }
}

#[test]
fn an_icon_changed_on_both_is_settled_by_the_later_and_no_copy_is_made() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    settle(&[&study, &kitchen]);
    later_title_wins(&study, &kitchen, |mac, who| {
        let icon = if who == "Study" { "🌱" } else { "🥕" };
        mac.store.set_note_icon(&garden.id, Some(icon)).unwrap();
    });
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&garden.id).unwrap().unwrap().icon.as_deref(), Some("🥕"));
    }
}

#[test]
fn a_sections_title_changed_on_both_is_settled_by_the_later_and_no_copy_is_made() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    page_in(&study.store, &shed, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);
    later_title_wins(&study, &kitchen, |mac, who| {
        mac.store.rename_note(&shed.id, &format!("{who} shed")).unwrap();
    });
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&shed.id).unwrap().unwrap().title, "Kitchen shed");
    }
}

#[test]
fn a_pdfs_title_changed_on_both_is_settled_by_the_later_and_no_copy_is_made() {
    let (study, kitchen) = two_macs();
    let timetable = pdf(&study.store, "Ferry timetable.pdf", "Morning sailing 07:40");
    settle(&[&study, &kitchen]);
    later_title_wins(&study, &kitchen, |mac, who| {
        mac.store.rename_note(&timetable.id, &format!("{who} timetable")).unwrap();
    });
    for mac in [&study, &kitchen] {
        let kept = mac.store.get_note(&timetable.id).unwrap().unwrap();
        assert_eq!((kept.kind, kept.title.as_str()), (NoteKind::Pdf, "Kitchen timetable"));
    }
}

#[test]
fn a_note_moved_to_two_places_ends_in_the_later_one() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let greenhouse = note(&study.store, NoteKind::Section, "Greenhouse", None);
    let garden = page(&study.store, "Garden plan", "Seeds");
    settle(&[&study, &kitchen]);
    let before = study.store.list_notes().unwrap().len();

    study.store.move_note(&garden.id, Some(&shed.id), None).unwrap();
    stamp_at(&study, TEN);
    kitchen.store.move_note(&garden.id, Some(&greenhouse.id), None).unwrap();
    stamp_at(&kitchen, FIVE_PAST);
    let reports = rounds(&[&study, &kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let moved = mac.store.get_note(&garden.id).unwrap().unwrap();
        assert_eq!(moved.parent_id.as_deref(), Some(greenhouse.id.as_str()), "{name}");
        assert_eq!(mac.store.list_notes().unwrap().len(), before, "{name}");
        assert_eq!(text_of(&mac.store, &garden.id), "Seeds", "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn two_macs_reordering_the_same_pages_end_the_same() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let pages: Vec<Note> =
        ["P0", "P1", "P2"].iter().map(|title| page_in(&study.store, &shed, title, "Seeds")).collect();
    settle(&[&study, &kitchen]);

    study.store.move_note(&pages[2].id, Some(&shed.id), Some(&pages[0].id)).unwrap();
    kitchen.store.move_note(&pages[0].id, Some(&shed.id), None).unwrap();
    stamp_at(&study, TEN);
    stamp_at(&kitchen, TEN);
    let reports = rounds(&[&study, &kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

/// The trip list on two Macs: a card with notes, a subtask and a comment.
fn ferry_on_two() -> (Mac, Mac, Note, String, Task, Task) {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0).id;
    let ferry = card(&study.store, &trip, &column, "Book the ferry");
    let patch = TaskPatch { description: Some("Two cabins".to_string()), ..TaskPatch::default() };
    let ferry = study.store.update_task(&ferry.id, patch).unwrap();
    let passports = study
        .store
        .create_task(NewTask {
            todo_list_id: trip.id.clone(),
            parent_task_id: Some(ferry.id.clone()),
            title: Some("Find the passports".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    study.store.create_comment(&ferry.id, "Sails at nine").unwrap();
    settle(&[&study, &kitchen]);
    (study, kitchen, trip, column, ferry, passports)
}

fn describe(mac: &Mac, task: &Task, description: &str, at: &str) {
    let patch = TaskPatch { description: Some(description.to_string()), ..TaskPatch::default() };
    mac.store.update_task(&task.id, patch).unwrap();
    assert!(stamp_at(mac, at));
}

#[test]
fn a_task_whose_notes_changed_on_both_is_kept_twice() {
    let (study, kitchen, trip, column, ferry, passports) = ferry_on_two();
    describe(&study, &ferry, "Two cabins and a car", TEN);
    describe(&kitchen, &ferry, "Foot passengers only", FIVE_PAST);

    let report = give(&study, &kitchen);
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let tasks = mac.store.list_tasks(&trip.id).unwrap();
        let copies: Vec<&Task> = tasks.iter().filter(|task| task.title.contains("(from ")).collect();
        assert_eq!(copies.len(), 1, "{name}: {tasks:?}");
        let copy = copies[0];
        assert_eq!(report.kept_twice, std::slice::from_ref(&copy.id));
        assert_eq!(copy.title, "Book the ferry (from Study MacBook)", "{name}");
        assert_eq!(copy.description, "Two cabins and a car", "{name}");
        assert_eq!((copy.column_id.as_deref(), copy.parent_task_id.as_deref()), (Some(column.as_str()), None));
        assert!(tasks.iter().all(|task| task.parent_task_id.as_deref() != Some(copy.id.as_str())), "{name}");
        assert!(mac.store.list_comments(&copy.id).unwrap().is_empty(), "{name}");

        let original = mac.store.get_task(&ferry.id).unwrap().unwrap();
        assert_eq!(original.description, "Foot passengers only", "{name}");
        let kept = mac.store.get_task(&passports.id).unwrap().unwrap();
        assert_eq!(kept.parent_task_id.as_deref(), Some(ferry.id.as_str()), "{name}");
        let said: Vec<String> = mac.store.list_comments(&ferry.id).unwrap().into_iter().map(|c| c.body).collect();
        assert_eq!(said, ["Sails at nine"], "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn tasks_ticked_on_two_macs_are_not_a_clash() {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0).id;
    let ferry = card(&study.store, &trip, &column, "Book the ferry");
    let tent = card(&study.store, &trip, &column, "Air the tent");
    settle(&[&study, &kitchen]);
    let done = || TaskPatch { completed: Some(true), ..TaskPatch::default() };

    study.store.update_task(&ferry.id, done()).unwrap();
    kitchen.store.update_task(&tent.id, done()).unwrap();
    let reports = rounds(&[&study, &kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    for mac in [&study, &kitchen] {
        let tasks = mac.store.list_tasks(&trip.id).unwrap();
        assert_eq!(tasks.len(), 2, "{}", mac.device.name);
        assert!(tasks.iter().all(|task| task.completed), "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_task_ticked_on_one_and_dated_on_the_other_takes_the_later_whole() {
    let (study, kitchen, trip, _, ferry, _) = ferry_on_two();
    let count = study.store.list_tasks(&trip.id).unwrap().len();

    study.store.update_task(&ferry.id, TaskPatch { completed: Some(true), ..TaskPatch::default() }).unwrap();
    assert!(stamp_at(&study, TEN));
    let dated = TaskPatch { due_date: Some(Some("2027-03-01".to_string())), ..TaskPatch::default() };
    kitchen.store.update_task(&ferry.id, dated).unwrap();
    assert!(stamp_at(&kitchen, FIVE_PAST));
    let reports = rounds(&[&study, &kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    for mac in [&study, &kitchen] {
        let task = mac.store.get_task(&ferry.id).unwrap().unwrap();
        assert_eq!((task.completed, task.due_date.as_deref()), (false, Some("2027-03-01")), "{}", mac.device.name);
        assert_eq!(mac.store.list_tasks(&trip.id).unwrap().len(), count, "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_column_renamed_on_both_takes_the_later() {
    let (study, kitchen, trip, column, _, _) = ferry_on_two();

    study.store.rename_column(&column, "Packed").unwrap();
    assert!(stamp_at(&study, FIVE_PAST));
    kitchen.store.rename_column(&column, "Booked").unwrap();
    assert!(stamp_at(&kitchen, TEN));
    let reports = rounds(&[&study, &kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    for mac in [&study, &kitchen] {
        let columns = mac.store.list_columns(&trip.id).unwrap();
        assert_eq!(columns.len(), 3, "{}", mac.device.name);
        assert_eq!(columns.iter().find(|found| found.id == column).unwrap().name, "Packed");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_comment_edited_on_both_takes_the_later() {
    let (study, kitchen, _, _, ferry, _) = ferry_on_two();
    let comment = study.store.list_comments(&ferry.id).unwrap().remove(0);

    study.store.update_comment(&comment.id, "Sails at ten").unwrap();
    assert!(stamp_at(&study, TEN));
    kitchen.store.update_comment(&comment.id, "Sails at noon").unwrap();
    assert!(stamp_at(&kitchen, FIVE_PAST));
    let reports = rounds(&[&study, &kitchen]);

    assert!(reports.iter().all(|report| report.kept_twice.is_empty()), "{reports:?}");
    for mac in [&study, &kitchen] {
        let said: Vec<String> = mac.store.list_comments(&ferry.id).unwrap().into_iter().map(|c| c.body).collect();
        assert_eq!(said, ["Sails at noon"], "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn the_name_is_the_mac_whose_change_the_winner_lacked() {
    let (study, kitchen, loft) = three_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    settle(&[&study, &kitchen, &loft]);

    // Loft's change reaches Kitchen, which has none of its own. Study's
    // later change then meets it in Kitchen's file.
    write(&loft, &garden.id, "Beans", TEN);
    give(&loft, &kitchen);
    write(&study, &garden.id, "Peas", FIVE_PAST);
    let report = give(&kitchen, &study);

    let copies = copies_of(&study, &garden);
    assert_eq!(copies.len(), 1, "{copies:?}");
    assert_eq!(copies[0].title, "Garden plan (from Loft iMac)", "not the Mac whose file brought it");
    assert_eq!(text_of(&study.store, &copies[0].id), "Beans");
    assert_eq!(report.kept_twice, [copies[0].id.clone()]);

    settle(&[&study, &kitchen, &loft]);
    same(&study, &kitchen);
    same(&study, &loft);
}

#[test]
fn with_no_name_recorded_it_says_another_mac() {
    let (study, kitchen, garden) = garden_apart(FIVE_PAST, TEN);
    let kitchens = kitchen.store.folder_copy_id(kitchen.device.clone()).unwrap();
    let forget = "DELETE FROM folder_copies WHERE id = ?1";

    // Study has no name for Kitchen's working copy, and Kitchen's file
    // names none.
    raw(&study).execute(forget, [&kitchens]).unwrap();
    let made = file_of(&kitchen);
    let altered = kitchen.dir.path().join("altered.heracles");
    std::fs::copy(&made, &altered).unwrap();
    rusqlite::Connection::open(&altered).unwrap().execute(forget, [&kitchens]).unwrap();
    let report = join(&study, &altered).unwrap();

    let copies = copies_of(&study, &garden);
    assert_eq!(copies.len(), 1, "{copies:?}");
    assert_eq!(copies[0].title, "Garden plan (from another Mac)");
    assert_eq!(text_of(&study.store, &copies[0].id), "Peas");
    assert_eq!(report.kept_twice, [copies[0].id.clone()]);

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn same_counts_with_different_content_are_treated_as_apart() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans");
    settle(&[&study, &kitchen]);

    // Kitchen's document changes with no stamp of its own, and its record
    // is made to say so: the counts are Study's, and the hash is not.
    let connection = raw(&kitchen);
    connection
        .execute(
            "UPDATE documents SET content = ?2, revision = revision + 1 WHERE note_id = ?1",
            params![garden.id, paragraph("Peas")],
        )
        .unwrap();
    let hash = things(&connection)
        .unwrap()
        .into_iter()
        .find(|thing| thing.kind == Kind::Note && thing.id == garden.id)
        .unwrap()
        .says;
    connection
        .execute(
            "UPDATE folder_things
             SET says_hash = ?2, seen_revision = (SELECT revision FROM documents WHERE note_id = ?1)
             WHERE kind = 'note' AND id = ?1",
            params![garden.id, hash],
        )
        .unwrap();
    assert!(!kitchen.store.folder_stamp(kitchen.device.clone()).unwrap(), "Kitchen counts nothing");

    let report = give(&kitchen, &study);
    assert_eq!(report.kept_twice.len(), 1, "{report:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let notes = titled(mac, "Garden plan");
        assert_eq!(notes.len(), 2, "{}: {notes:?}", mac.device.name);
        assert_eq!(texts(mac, &notes), ["Beans".to_string(), "Peas".to_string()].into());
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}
