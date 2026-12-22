//! A library kept in a folder: what a join leaves that no one Mac would
//! have made is put right, by rules that give the same result on every Mac.
//! A note in a trashed section comes up out of the trash, a loop of notes
//! or of subtasks is broken, a library with no notebook is given one, and
//! siblings that share a position are given places of their own.

mod support;

use heracles_core::{Change, ChangeObserver, NewNote, NewTask, Note, NoteKind, Store, Task};
use serde_json::json;
use sha2::{Digest, Sha256};
use std::sync::{Arc, Mutex};
use support::folder::{KITCHEN, Mac, STUDY, adopt, give, mac, page, raw, same, settle, stamp_at, text_of};
use support::{ALMANAC, Issue, board_with, first_look};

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

/// Two Macs whose library has two notebooks and no others: `N1`, first,
/// and `N2`. The notebooks each Mac began with are deleted.
fn two_notebooks() -> (Mac, Mac, Note, Note) {
    let (study, kitchen) = two_macs();
    let first = note(&study.store, NoteKind::Notebook, "N1", None);
    let second = note(&study.store, NoteKind::Notebook, "N2", None);
    for notebook in study.store.list_notes().unwrap() {
        if notebook.kind == NoteKind::Notebook && ![&first.id, &second.id].contains(&&notebook.id) {
            study.store.delete_note(&notebook.id).unwrap();
        }
    }
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        let ids: Vec<String> = notebooks(mac).into_iter().map(|notebook| notebook.id).collect();
        assert_eq!(ids, [first.id.clone(), second.id.clone()], "{}", mac.device.name);
    }
    (study, kitchen, first, second)
}

/// A Mac's notebooks, first first.
fn notebooks(mac: &Mac) -> Vec<Note> {
    let mut notes = mac.store.list_notes().unwrap();
    notes.retain(|note| note.kind == NoteKind::Notebook);
    notes.sort_by(|a, b| (a.position, &a.id).cmp(&(b.position, &b.id)));
    notes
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

fn subtask(store: &Store, list: &Note, parent: &Task, title: &str) -> Task {
    store
        .create_task(NewTask {
            todo_list_id: list.id.clone(),
            parent_task_id: Some(parent.id.clone()),
            title: Some(title.to_string()),
            ..NewTask::default()
        })
        .unwrap()
}

fn get(mac: &Mac, id: &str) -> Note {
    mac.store.get_note(id).unwrap().expect("the note is there")
}

fn parent_of(mac: &Mac, id: &str) -> Option<String> {
    get(mac, id).parent_id
}

/// The notes inside `parent` on a Mac, in the order they are shown.
fn inside(mac: &Mac, parent: &str) -> Vec<Note> {
    let mut notes = mac.store.list_notes().unwrap();
    notes.retain(|note| note.parent_id.as_deref() == Some(parent));
    notes.sort_by(|a, b| (a.position, a.title.to_lowercase(), &a.id).cmp(&(b.position, b.title.to_lowercase(), &b.id)));
    notes
}

/// The id the notebook made when none is left is given in a library: worked
/// out here as the format prescribes.
fn notebook_id(library: &str) -> String {
    let digest = Sha256::digest(format!("heracles-notebook\x1f{library}\x1f").as_bytes());
    let hex: String = digest.iter().take(16).map(|byte| format!("{byte:02x}")).collect();
    format!("{}-{}-{}-{}-{}", &hex[0..8], &hex[8..12], &hex[12..16], &hex[16..20], &hex[20..32])
}

fn copy_id(mac: &Mac) -> String {
    mac.store.folder_copy_id(mac.device.clone()).unwrap()
}

/// Where a thing sits, as a Mac has counted it: its counts, as written.
fn sits_counts(mac: &Mac, kind: &str, id: &str) -> String {
    raw(mac)
        .query_row("SELECT sits_counts FROM folder_things WHERE kind = ?1 AND id = ?2", [kind, id], |row| row.get(0))
        .unwrap()
}

/// After `settle`, each Mac's file tells the other nothing, and a stamp
/// finds nothing the joins left uncounted.
fn quiet(a: &Mac, b: &Mac) {
    for (from, to) in [(a, b), (b, a)] {
        let report = give(from, to);
        assert_eq!(report.taken, 0, "{} from {}: {report:?}", to.device.name, from.device.name);
        assert!(!report.ahead, "{} from {}: {report:?}", to.device.name, from.device.name);
    }
    for mac in [a, b] {
        assert!(!stamp_at(mac, TEN_PAST), "nothing is left to count on {}", mac.device.name);
    }
}

/// True if every note on a Mac can be reached from a notebook by its
/// parents: no chain of parents goes round.
fn every_note_reached(mac: &Mac) -> bool {
    let notes = mac.store.list_notes().unwrap();
    notes.iter().all(|note| {
        let mut at = note.clone();
        for _ in 0..=notes.len() {
            let Some(parent) = &at.parent_id else { return at.kind == NoteKind::Notebook };
            at = notes.iter().find(|other| &other.id == parent).expect("a parent is there").clone();
        }
        false
    })
}

/// A Mac's sections and pages in `parent`, as positions and titles.
fn places(mac: &Mac, parent: &str) -> Vec<(i64, String)> {
    inside(mac, parent).into_iter().map(|note| (note.position, note.title)).collect()
}

#[test]
fn a_page_added_to_a_section_trashed_elsewhere_moves_up_out_of_the_trash() {
    // The trash emptied on the Mac that added the page, and then on the
    // Mac that trashed the section.
    for emptied_on_kitchen in [true, false] {
        let (study, kitchen) = two_macs();
        let shed = note(&study.store, NoteKind::Section, "Shed", None);
        let tools = page_in(&study.store, &shed, "Tools", "Twine and canes");
        let notebook = shed.parent_id.clone().expect("the section is in a notebook");
        settle(&[&study, &kitchen]);

        study.store.trash_note(&shed.id).unwrap();
        let seeds = page_in(&kitchen.store, &shed, "Seed list", "Runner beans");
        settle(&[&study, &kitchen]);

        for mac in [&study, &kitchen] {
            let name = &mac.device.name;
            assert!(get(mac, &shed.id).trashed, "the section stays in the trash on {name}");
            assert!(get(mac, &tools.id).trashed, "{name}");
            let moved = get(mac, &seeds.id);
            assert!(!moved.trashed, "{name}");
            assert_eq!(moved.parent_id.as_deref(), Some(notebook.as_str()), "{name}");
        }
        same(&study, &kitchen);
        quiet(&study, &kitchen);

        let emptier = if emptied_on_kitchen { &kitchen } else { &study };
        emptier.store.empty_trash().unwrap();
        settle(&[&study, &kitchen]);
        for mac in [&study, &kitchen] {
            let name = &mac.device.name;
            assert_eq!(mac.store.get_note(&shed.id).unwrap(), None, "{name}");
            assert_eq!(text_of(&mac.store, &seeds.id), "Runner beans", "the page is not emptied with the trash on {name}");
        }
        same(&study, &kitchen);
        quiet(&study, &kitchen);
    }
}

#[test]
fn the_trash_emptied_before_the_page_added_elsewhere_is_seen_leaves_the_page() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let tools = page_in(&study.store, &shed, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);

    study.store.trash_note(&shed.id).unwrap();
    let seeds = page_in(&kitchen.store, &shed, "Seed list", "Runner beans");
    // Kitchen sees the trashing and moves its page up; Study empties the
    // trash having seen nothing of the page.
    give(&study, &kitchen);
    study.store.empty_trash().unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(text_of(&mac.store, &seeds.id), "Runner beans", "{name}");
        assert!(!get(mac, &seeds.id).trashed, "{name}");
        assert!(visible(mac, &seeds.id), "{name}");
        assert_eq!(mac.store.get_note(&tools.id).unwrap(), None, "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

/// True if a note is shown in the tree: neither it nor anything above it is
/// in the trash, and the chain above it ends in a notebook.
fn visible(mac: &Mac, id: &str) -> bool {
    let notes = mac.store.list_notes().unwrap();
    let mut at = notes.iter().find(|note| note.id == id).expect("the note is listed").clone();
    for _ in 0..=notes.len() {
        if at.trashed {
            return false;
        }
        let Some(parent) = &at.parent_id else { return at.kind == NoteKind::Notebook };
        at = notes.iter().find(|other| &other.id == parent).expect("a parent is there").clone();
    }
    false
}

/// Two Macs whose library has one notebook and no others, `N1`.
fn one_notebook() -> (Mac, Mac, Note) {
    let (study, kitchen, first, second) = two_notebooks();
    study.store.delete_note(&second.id).unwrap();
    settle(&[&study, &kitchen]);
    (study, kitchen, first)
}

#[test]
fn with_every_notebook_in_the_trash_a_page_added_elsewhere_gets_a_notebook() {
    for (notebooks_at_first, emptied_on_study) in [(2, true), (2, false), (1, true), (1, false)] {
        let (study, kitchen, first) = if notebooks_at_first == 2 {
            // Each Mac trashes one of the two notebooks.
            let (study, kitchen, first, second) = two_notebooks();
            study.store.trash_note(&first.id).unwrap();
            kitchen.store.trash_note(&second.id).unwrap();
            (study, kitchen, first)
        } else {
            let (study, kitchen, first) = one_notebook();
            study.store.trash_note(&first.id).unwrap();
            (study, kitchen, first)
        };
        let library = study.store.folder_library_id().unwrap().expect("the library has an id");
        let seeds = page_in(&kitchen.store, &first, "Seed list", "Runner beans");
        settle(&[&study, &kitchen]);
        same(&study, &kitchen);
        quiet(&study, &kitchen);

        let case = format!("{notebooks_at_first} notebooks, emptied on Study: {emptied_on_study}");
        for mac in [&study, &kitchen] {
            let name = &mac.device.name;
            let listed = mac.store.list_notes().unwrap();
            assert!(listed.iter().any(|note| note.id == seeds.id), "{case}: the page is listed on {name}");
            assert!(visible(mac, &seeds.id), "{case}: the page is shown on {name}");
            assert_eq!(parent_of(mac, &seeds.id), Some(notebook_id(&library)), "{case}: {name}");
            let made = get(mac, &notebook_id(&library));
            assert_eq!((made.title.as_str(), made.trashed), ("Notebook", false), "{case}: {name}");
            let others: Vec<(String, i64, String)> =
                at_the_top(mac).into_iter().filter(|(id, ..)| id != &made.id).collect();
            assert!(others.iter().all(|(_, at, _)| *at < made.position), "{case}: it sits after the rest on {name}");
            assert!(get(mac, &first.id).trashed, "{case}: N1 stays in the trash on {name}");
        }

        let emptier = if emptied_on_study { &study } else { &kitchen };
        emptier.store.empty_trash().unwrap();
        settle(&[&study, &kitchen]);
        for mac in [&study, &kitchen] {
            let name = &mac.device.name;
            assert_eq!(text_of(&mac.store, &seeds.id), "Runner beans", "{case}: the page is left on {name}");
            assert!(visible(mac, &seeds.id), "{case}: {name}");
            assert_eq!(mac.store.get_note(&first.id).unwrap(), None, "{case}: {name}");
        }
        same(&study, &kitchen);
        quiet(&study, &kitchen);
    }
}

#[test]
fn the_notebook_that_would_be_made_comes_out_of_the_trash_when_every_notebook_is_in_it() {
    let (study, kitchen, first, second) = two_notebooks();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    study.store.delete_note(&first.id).unwrap();
    kitchen.store.delete_note(&second.id).unwrap();
    settle(&[&study, &kitchen]);
    let made = notebook_id(&library);
    let other = note(&study.store, NoteKind::Notebook, "N3", None);
    settle(&[&study, &kitchen]);

    study.store.trash_note(&made).unwrap();
    kitchen.store.trash_note(&other.id).unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(!get(mac, &made).trashed, "{name}");
        assert!(get(mac, &other.id).trashed, "{name}");
        let notebooks: Vec<String> = notebooks(mac).into_iter().map(|notebook| notebook.id).collect();
        assert_eq!(notebooks.len(), 2, "no other notebook is made on {name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn the_github_board_comes_out_of_a_notebook_trashed_elsewhere() {
    let (study, kitchen, first, second) = two_notebooks();
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    assert_eq!(parent_of(&kitchen, &board.id).as_deref(), Some(first.id.as_str()));
    page_in(&study.store, &second, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);

    study.store.trash_note(&first.id).unwrap();
    settle(&[&study, &kitchen]);

    let there = get(&kitchen, &board.id);
    assert!(!there.trashed);
    assert_eq!(there.parent_id.as_deref(), Some(second.id.as_str()), "the board is in the first notebook not trashed");
    assert!(visible(&kitchen, &board.id));
    let tools = inside(&kitchen, &second.id).into_iter().find(|note| note.title == "Tools").unwrap();
    assert!(there.position > tools.position, "the board is at the end of the notebook");
    same(&study, &kitchen);
    quiet(&study, &kitchen);

    kitchen.store.empty_trash().unwrap();
    settle(&[&study, &kitchen]);
    assert!(kitchen.store.get_note(&board.id).unwrap().is_some(), "the board is not emptied with the trash");
    assert!(support::card(&kitchen.store, &ALMANAC, 1).is_some(), "its card is still on it");
    assert_eq!(study.store.get_note(&first.id).unwrap(), None);
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn with_everything_above_it_in_the_trash_it_goes_to_the_first_notebook_that_is_not() {
    let (study, kitchen, first, second) = two_notebooks();
    let shed = note(&study.store, NoteKind::Section, "Shed", Some(&first));
    settle(&[&study, &kitchen]);

    study.store.trash_note(&first.id).unwrap();
    let seeds = page_in(&kitchen.store, &shed, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(get(mac, &first.id).trashed && get(mac, &shed.id).trashed, "{name}");
        let moved = get(mac, &seeds.id);
        assert!(!moved.trashed, "{name}");
        assert_eq!(moved.parent_id.as_deref(), Some(second.id.as_str()), "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn two_notes_each_moved_into_the_other_end_in_the_first_notebook() {
    let (study, kitchen, first, second) = two_notebooks();
    let x = note(&study.store, NoteKind::Section, "Shed", Some(&second));
    let y = note(&study.store, NoteKind::Section, "Greenhouse", Some(&second));
    let tools = page_in(&study.store, &x, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);

    study.store.move_note(&x.id, Some(&y.id), None).unwrap();
    kitchen.store.move_note(&y.id, Some(&x.id), None).unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(every_note_reached(mac), "no chain of parents goes round on {name}");
        let listed: Vec<String> = mac.store.list_notes().unwrap().into_iter().map(|note| note.id).collect();
        assert!(listed.contains(&x.id) && listed.contains(&y.id), "{name}");
        assert_eq!(parent_of(mac, &x.id).as_deref(), Some(first.id.as_str()), "{name}");
        assert_eq!(parent_of(mac, &y.id).as_deref(), Some(first.id.as_str()), "{name}");
        assert_eq!(parent_of(mac, &tools.id).as_deref(), Some(x.id.as_str()), "what is inside stays inside on {name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn two_subtasks_each_moved_under_the_other_end_as_cards_in_the_first_column() {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let columns: Vec<String> = study.store.list_columns(&trip.id).unwrap().into_iter().map(|c| c.id).collect();
    let tent = card(&study.store, &trip, &columns[0], "Air the tent");
    let ferry = card(&study.store, &trip, &columns[1], "Book the ferry");
    let tickets = subtask(&study.store, &trip, &ferry, "Print the tickets");
    let cabins = subtask(&study.store, &trip, &ferry, "Choose the cabins");
    settle(&[&study, &kitchen]);

    study.store.move_task(&tickets.id, None, Some(&cabins.id), None).unwrap();
    kitchen.store.move_task(&cabins.id, None, Some(&tickets.id), None).unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let first = mac.store.get_task(&tent.id).unwrap().unwrap();
        for moved in [&tickets, &cabins] {
            let task = mac.store.get_task(&moved.id).unwrap().expect("the subtask is there");
            assert_eq!(task.parent_task_id, None, "{name}");
            assert_eq!(task.column_id.as_deref(), Some(columns[0].as_str()), "{name}");
            assert!(task.position > first.position, "at the end of the column on {name}");
        }
        let column: Vec<i64> = mac
            .store
            .list_tasks(&trip.id)
            .unwrap()
            .into_iter()
            .filter(|task| task.column_id.as_deref() == Some(columns[0].as_str()))
            .map(|task| task.position)
            .collect();
        assert_eq!(column, [0, 1, 2], "{name}");
        assert_eq!(mac.store.get_task(&ferry.id).unwrap().unwrap().column_id.as_deref(), Some(columns[1].as_str()));
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn with_no_notebook_left_one_is_made_and_it_is_the_same_one() {
    let (study, kitchen, first, second) = two_notebooks();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");

    study.store.delete_note(&first.id).unwrap();
    kitchen.store.delete_note(&second.id).unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let made = notebooks(mac);
        assert_eq!(made.len(), 1, "{name}: {made:?}");
        assert_eq!(made[0].id, notebook_id(&library), "{name}");
        assert_eq!(made[0].title, "Notebook", "{name}");
        assert!(made[0].position > first.position, "it sits after the notebooks there when it was made on {name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn with_no_notebook_left_the_github_board_goes_to_the_one_that_is_made() {
    let (study, kitchen, first, second) = two_notebooks();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    assert_eq!(parent_of(&kitchen, &board.id).as_deref(), Some(first.id.as_str()));
    settle(&[&study, &kitchen]);

    study.store.delete_note(&first.id).unwrap();
    kitchen.store.delete_note(&second.id).unwrap();
    let report = give(&study, &kitchen);
    assert_eq!(report.deleted, 1, "{report:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let made = notebooks(mac);
        let ids: Vec<&str> = made.iter().map(|notebook| notebook.id.as_str()).collect();
        assert_eq!(ids, [notebook_id(&library).as_str()], "{}", mac.device.name);
    }
    assert_eq!(parent_of(&kitchen, &board.id), Some(notebook_id(&library)));
    assert!(support::card(&kitchen.store, &ALMANAC, 1).is_some(), "its card is still on it");
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn pages_made_at_the_same_place_on_two_macs_get_places_of_their_own() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    page_in(&study.store, &shed, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);

    let beans = page_in(&study.store, &shed, "Beans", "Runner beans");
    let apples = page_in(&kitchen.store, &shed, "apples", "Two trees");
    assert_eq!(beans.position, apples.position, "both at the next place");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let expected = [(0, "Tools"), (1, "apples"), (2, "Beans")].map(|(at, title)| (at, title.to_string()));
        assert_eq!(places(mac, &shed.id), expected, "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn the_copy_sits_just_after_the_original() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    page(&study.store, "Herb bed", "Thyme");
    settle(&[&study, &kitchen]);
    study.store.save_document(&garden.id, &paragraph("Beans"), None).unwrap();
    assert!(stamp_at(&study, TEN));
    kitchen.store.save_document(&garden.id, &paragraph("Peas"), None).unwrap();
    assert!(stamp_at(&kitchen, FIVE_PAST));

    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let original = get(mac, &garden.id);
        let parent = original.parent_id.clone().expect("the page is in a notebook");
        let titles: Vec<String> = inside(mac, &parent).into_iter().map(|note| note.title).collect();
        assert_eq!(titles, ["Garden plan", "Garden plan (from Study MacBook)", "Herb bed"], "{name}");
        let copy = inside(mac, &parent).remove(1);
        assert_eq!(copy.position, original.position + 1, "{name}");
        let positions: Vec<i64> = inside(mac, &parent).into_iter().map(|note| note.position).collect();
        assert_eq!(positions, [0, 1, 2], "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn two_tasks_added_to_one_column_get_places_of_their_own() {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0).id;
    card(&study.store, &trip, &column, "Pack the stove");
    settle(&[&study, &kitchen]);

    let ferry = card(&study.store, &trip, &column, "Book the ferry");
    let tent = card(&kitchen.store, &trip, &column, "air the tent");
    assert_eq!(ferry.position, tent.position, "both at the end of the column");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let mut tasks = mac.store.list_tasks(&trip.id).unwrap();
        tasks.sort_by_key(|task| task.position);
        let places: Vec<(i64, &str)> = tasks.iter().map(|task| (task.position, task.title.as_str())).collect();
        assert_eq!(places, [(0, "Pack the stove"), (1, "air the tent"), (2, "Book the ferry")], "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn two_macs_reordering_the_same_pages_end_with_three_places() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let pages: Vec<Note> =
        ["P0", "P1", "P2"].iter().map(|title| page_in(&study.store, &shed, title, "Seeds")).collect();
    settle(&[&study, &kitchen]);

    study.store.move_note(&pages[2].id, Some(&shed.id), Some(&pages[0].id)).unwrap();
    kitchen.store.move_note(&pages[0].id, Some(&shed.id), None).unwrap();
    stamp_at(&study, TEN);
    stamp_at(&kitchen, TEN);
    settle(&[&study, &kitchen]);

    // Three places of their own, gaps left where they fall, and one order
    // on both Macs.
    let order: Vec<String> = inside(&study, &shed.id).into_iter().map(|note| note.id).collect();
    for mac in [&study, &kitchen] {
        let positions: Vec<i64> = inside(mac, &shed.id).into_iter().map(|note| note.position).collect();
        let distinct: std::collections::BTreeSet<i64> = positions.iter().copied().collect();
        assert_eq!((positions.len(), distinct.len()), (3, 3), "{}: {positions:?}", mac.device.name);
        let ids: Vec<String> = inside(mac, &shed.id).into_iter().map(|note| note.id).collect();
        assert_eq!(ids, order, "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn what_a_join_puts_right_is_stamped_and_travels() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let notebook = shed.parent_id.clone().expect("the section is in a notebook");
    settle(&[&study, &kitchen]);

    study.store.trash_note(&shed.id).unwrap();
    let seeds = page_in(&kitchen.store, &shed, "Seed list", "Runner beans");
    let report = give(&kitchen, &study);

    assert!(report.ahead, "{report:?}");
    let moved = get(&study, &seeds.id);
    assert_eq!(moved.parent_id.as_deref(), Some(notebook.as_str()), "Study moved the page out of the trash");
    let counted = sits_counts(&study, "note", &seeds.id);
    assert!(counted.contains(&copy_id(&study)), "the move is counted as Study's own: {counted}");
    assert!(!stamp_at(&study, TEN_PAST), "what the join put right was stamped by the join");

    let back = give(&study, &kitchen);
    assert_eq!(back.taken, 2, "the section's trashing and the page's move: {back:?}");
    let there = get(&kitchen, &seeds.id);
    assert_eq!((there.parent_id, there.position), (moved.parent_id, moved.position), "the page is where Study put it");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_join_that_puts_nothing_right_changes_nothing_twice() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let greenhouse = note(&study.store, NoteKind::Section, "Greenhouse", None);
    let tools = page_in(&study.store, &shed, "Tools", "Twine and canes");
    page_in(&study.store, &shed, "Pots", "Terracotta");
    settle(&[&study, &kitchen]);

    // A gap in the positions is nothing to put right. Two pages at one
    // place elsewhere are.
    study.store.delete_note(&tools.id).unwrap();
    page_in(&study.store, &greenhouse, "Beans", "Runner beans");
    page_in(&kitchen.store, &greenhouse, "Apples", "Two trees");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(places(mac, &shed.id), [(1, "Pots".to_string())], "the gap is left as it is on {name}");
        let expected = [(0, "Apples".to_string()), (1, "Beans".to_string())];
        assert_eq!(places(mac, &greenhouse.id), expected, "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_copy_given_a_place_of_its_own_keeps_its_fixed_counts() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    page(&study.store, "Herb bed", "Thyme");
    settle(&[&study, &kitchen]);
    study.store.save_document(&garden.id, &paragraph("Beans"), None).unwrap();
    assert!(stamp_at(&study, TEN));
    kitchen.store.save_document(&garden.id, &paragraph("Peas"), None).unwrap();
    assert!(stamp_at(&kitchen, FIVE_PAST));

    let report = give(&study, &kitchen);

    let copy = report.kept_twice.first().expect("a copy is made").clone();
    let counts: (String, String) = raw(&kitchen)
        .query_row("SELECT says_counts, sits_counts FROM folder_things WHERE kind = 'note' AND id = ?1", [&copy], |row| {
            Ok((row.get(0)?, row.get(1)?))
        })
        .unwrap();
    assert_eq!(counts, (r#"{"kept":1}"#.to_string(), r#"{"kept":1}"#.to_string()));
    assert_eq!(get(&kitchen, &copy).position, get(&kitchen, &garden.id).position + 1);
    assert!(!stamp_at(&kitchen, TEN_PAST), "the join's own stamp left nothing to count");
    assert_eq!(sits_counts(&kitchen, "note", &copy), r#"{"kept":1}"#, "nothing is counted for the copy");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn two_macs_that_each_make_the_copy_end_with_one_place_for_it() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    page(&study.store, "Herb bed", "Thyme");
    settle(&[&study, &kitchen]);
    let notebook = garden.parent_id.clone().expect("the page is in a notebook");
    study.store.save_document(&garden.id, &paragraph("Beans"), None).unwrap();
    assert!(stamp_at(&study, TEN));
    kitchen.store.save_document(&garden.id, &paragraph("Peas"), None).unwrap();
    // A page at the front of the notebook that Study has not seen.
    let first = kitchen.store.list_notes().unwrap().into_iter().find(|note| note.id == garden.id).unwrap();
    let apples = page(&kitchen.store, "Apples", "Two trees");
    kitchen.store.move_note(&apples.id, Some(&notebook), Some(&first.id)).unwrap();
    assert!(stamp_at(&kitchen, FIVE_PAST));

    let from_study = support::folder::file_of(&study);
    let from_kitchen = support::folder::file_of(&kitchen);
    let to_kitchen = support::folder::join(&kitchen, &from_study).unwrap();
    let to_study = support::folder::join(&study, &from_kitchen).unwrap();
    assert_eq!(to_kitchen.kept_twice, to_study.kept_twice, "each made the same copy");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let positions: Vec<i64> = inside(mac, &notebook).into_iter().map(|note| note.position).collect();
        assert_eq!(positions, (0..positions.len() as i64).collect::<Vec<_>>(), "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_tie_at_the_end_moves_one_page_and_a_delete_elsewhere_still_holds() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let pages: Vec<Note> =
        ["A", "B", "C", "D"].iter().map(|title| page_in(&study.store, &shed, title, "Seeds")).collect();
    settle(&[&study, &kitchen]);
    // A gap at the front, as any delete leaves.
    study.store.delete_note(&pages[0].id).unwrap();
    settle(&[&study, &kitchen]);

    let ours = page_in(&study.store, &shed, "S new", "Sown on the study's side");
    let theirs = page_in(&kitchen.store, &shed, "K new", "Sown on the kitchen's side");
    assert_eq!(ours.position, theirs.position, "both at the end");
    let before: Vec<String> = pages[1..].iter().map(|page| sits_counts(&study, "note", &page.id)).collect();
    let report = give(&kitchen, &study);
    assert!(report.ahead, "{report:?}");

    let expected = [(1, "B"), (2, "C"), (3, "D"), (4, "K new"), (5, "S new")].map(|(at, title)| (at, title.to_string()));
    assert_eq!(places(&study, &shed.id), expected, "the gap stays and one page moves");
    let after: Vec<String> = pages[1..].iter().map(|page| sits_counts(&study, "note", &page.id)).collect();
    assert_eq!(after, before, "B, C and D are not moved, and nothing is counted for them");
    let study_copy = copy_id(&study);
    assert!(!sits_counts(&study, "note", &theirs.id).contains(&study_copy), "Kitchen's page stays where it is");
    assert!(sits_counts(&study, "note", &ours.id).contains(&study_copy), "Study's page is moved");

    // The person deletes C on Kitchen, which has not seen Study's file.
    kitchen.store.delete_note(&pages[2].id).unwrap();
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(mac.store.get_note(&pages[2].id).unwrap(), None, "C stays deleted on {}", mac.device.name);
        let expected = [(1, "B"), (3, "D"), (4, "K new"), (5, "S new")].map(|(at, title)| (at, title.to_string()));
        assert_eq!(places(mac, &shed.id), expected, "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn a_copy_whose_title_sorts_first_still_sits_after_its_original() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Seeds");
    page(&study.store, "Herb bed", "Thyme");
    settle(&[&study, &kitchen]);
    study.store.rename_note(&garden.id, "A plan").unwrap();
    study.store.save_document(&garden.id, &paragraph("Beans"), None).unwrap();
    assert!(stamp_at(&study, TEN));
    kitchen.store.save_document(&garden.id, &paragraph("Peas"), None).unwrap();
    assert!(stamp_at(&kitchen, FIVE_PAST));
    let before = sits_counts(&kitchen, "note", &garden.id);

    let report = give(&study, &kitchen);
    let copy = report.kept_twice.first().expect("a copy is made").clone();
    assert_eq!(get(&kitchen, &copy).title, "A plan (from Study MacBook)");
    assert_eq!(sits_counts(&kitchen, "note", &garden.id), before, "the original is not moved");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let original = get(mac, &garden.id);
        assert_eq!(get(mac, &copy).position, original.position + 1, "{name}");
        let parent = original.parent_id.clone().expect("the page is in a notebook");
        let titles: Vec<String> = inside(mac, &parent).into_iter().map(|note| note.title).collect();
        assert_eq!(titles, ["Garden plan", "A plan (from Study MacBook)", "Herb bed"], "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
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

#[test]
fn what_a_join_puts_right_is_announced() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0).id;
    card(&study.store, &trip, &column, "Pack the stove");
    settle(&[&study, &kitchen]);

    study.store.trash_note(&shed.id).unwrap();
    card(&study.store, &trip, &column, "Book the ferry");
    let seeds = page_in(&kitchen.store, &shed, "Seed list", "Runner beans");
    let tent = card(&kitchen.store, &trip, &column, "Air the tent");
    let from_study = support::folder::file_of(&study);
    let window = Arc::new(Window::default());
    kitchen.store.subscribe(window.clone());
    let report = support::folder::join(&kitchen, &from_study).unwrap();
    assert!(report.ahead, "{report:?}");

    // The page came out of the trash and the two cards were given places
    // of their own, the kitchen's moved.
    assert!(visible(&kitchen, &seeds.id));
    let mut positions: Vec<i64> = kitchen.store.list_tasks(&trip.id).unwrap().iter().map(|task| task.position).collect();
    positions.sort();
    assert_eq!(positions, [0, 1, 2]);
    assert!(sits_counts(&kitchen, "task", &tent.id).contains(&copy_id(&kitchen)), "the kitchen's card was moved");

    let batches = window.batches.lock().unwrap().clone();
    assert_eq!(batches.len(), 1, "{batches:?}");
    let mut notes: Vec<String> = Vec::new();
    let mut lists: Vec<String> = Vec::new();
    for change in &batches[0] {
        match change {
            Change::NotesChanged { ids } => notes.extend(ids.iter().cloned()),
            Change::BoardChanged { todo_list_id } => lists.push(todo_list_id.clone()),
            other => panic!("nothing else was changed: {other:?}"),
        }
    }
    notes.sort();
    let mut expected = vec![shed.id.clone(), seeds.id.clone()];
    expected.sort();
    assert_eq!(notes, expected, "the section taken and the page moved");
    assert_eq!(lists, [trip.id.clone()]);

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn the_notebook_that_would_be_made_stays_when_it_is_to_be_deleted() {
    let (study, kitchen, first, second) = two_notebooks();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    study.store.delete_note(&first.id).unwrap();
    kitchen.store.delete_note(&second.id).unwrap();
    settle(&[&study, &kitchen]);
    let made = notebook_id(&library);
    let other = note(&study.store, NoteKind::Notebook, "N3", None);
    settle(&[&study, &kitchen]);
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    assert_eq!(parent_of(&kitchen, &board.id), Some(made.clone()));
    settle(&[&study, &kitchen]);

    study.store.delete_note(&made).unwrap();
    kitchen.store.delete_note(&other.id).unwrap();
    let report = give(&study, &kitchen);
    assert_eq!(report.deleted, 0, "{report:?}");
    assert!(report.ahead, "Kitchen's notebook outranks Study's delete: {report:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let ids: Vec<String> = notebooks(mac).into_iter().map(|notebook| notebook.id).collect();
        assert_eq!(ids, [made.clone()], "{}", mac.device.name);
    }
    assert_eq!(parent_of(&kitchen, &board.id), Some(made));
    assert!(support::card(&kitchen.store, &ALMANAC, 1).is_some(), "its card is still on it");
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

const YESTERDAY: &str = "2026-12-20T10:00:00.000Z";

/// The notes at the top of the library on a Mac, first first: each as its
/// id, its position and where it sits, as counted.
fn at_the_top(mac: &Mac) -> Vec<(String, i64, String)> {
    let mut notes = mac.store.list_notes().unwrap();
    notes.retain(|note| note.parent_id.is_none());
    notes.sort_by(|a, b| (a.position, &a.id).cmp(&(b.position, &b.id)));
    notes.into_iter().map(|note| (note.id.clone(), note.position, sits_counts(mac, "note", &note.id))).collect()
}

/// Two Macs with the notebooks they began with, one at position 0 and one
/// at 1, as a real library has them.
fn as_begun() -> (Mac, Mac, Vec<Note>) {
    let (study, kitchen) = two_macs();
    let olds = notebooks(&study);
    let positions: Vec<i64> = olds.iter().map(|notebook| notebook.position).collect();
    assert_eq!(positions, [0, 1]);
    (study, kitchen, olds)
}

#[test]
fn an_empty_trash_elsewhere_is_not_undone_by_the_notebook_that_is_made() {
    let (study, kitchen, olds) = as_begun();
    for notebook in &olds {
        study.store.trash_note(&notebook.id).unwrap();
    }
    let seeds = page_in(&kitchen.store, &olds[0], "Seed list", "Runner beans");
    // Kitchen takes the trashings and has no notebook out of the trash;
    // Study empties the trash having seen nothing of Kitchen's.
    give(&study, &kitchen);
    study.store.empty_trash().unwrap();
    settle(&[&study, &kitchen]);

    same(&study, &kitchen);
    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(mac.store.get_note(&olds[1].id).unwrap(), None, "the notebook that held nothing is gone on {name}");
        assert_eq!(text_of(&mac.store, &seeds.id), "Runner beans", "{name}");
        assert!(visible(mac, &seeds.id), "the page is shown on {name}");
    }
    quiet(&study, &kitchen);
}

#[test]
fn notebooks_put_back_elsewhere_stay_put_back() {
    let (study, kitchen, olds) = as_begun();
    let tools = page_in(&study.store, &olds[1], "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);
    for notebook in &olds {
        study.store.trash_note(&notebook.id).unwrap();
    }
    assert!(stamp_at(&study, YESTERDAY));
    let trashed = support::folder::file_of(&study);
    // The person puts them back at once; Kitchen takes the file with the
    // trashings, delivered after that.
    for notebook in &olds {
        study.store.restore_note(&notebook.id).unwrap();
    }
    assert!(stamp_at(&study, TEN));
    support::folder::join(&kitchen, &trashed).unwrap();
    settle(&[&study, &kitchen]);

    same(&study, &kitchen);
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        for notebook in &olds {
            assert!(!get(mac, &notebook.id).trashed, "a notebook put back stays put back on {name}");
        }
        assert_eq!(parent_of(mac, &tools.id).as_deref(), Some(olds[1].id.as_str()), "{name}");
        assert!(visible(mac, &tools.id), "{name}");
        assert!(inside(mac, &notebook_id(&library)).is_empty(), "no made notebook holds their pages on {name}");
    }
    quiet(&study, &kitchen);
}

#[test]
fn the_made_notebook_sits_after_everything_at_the_top_and_moves_nothing() {
    let (study, kitchen, olds) = as_begun();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    for notebook in &olds {
        study.store.trash_note(&notebook.id).unwrap();
    }
    give(&study, &kitchen);
    // What Study sent, as Study holds it once the file is made.
    let sent = at_the_top(&study);

    let made = get(&kitchen, &notebook_id(&library));
    assert_eq!((made.title.as_str(), made.position, made.trashed), ("Notebook", 2, false));
    let mut left = at_the_top(&kitchen);
    left.retain(|(id, ..)| id != &made.id);
    assert_eq!(left, sent, "no other note at the top is moved, and nothing is counted for one");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    assert_eq!(get(&study, &made.id).position, 2);
    quiet(&study, &kitchen);
}

/// True if a note's notebook is shown in the sidebar: it is neither in the
/// trash nor archived.
fn in_a_shown_notebook(mac: &Mac, id: &str) -> bool {
    let mut at = get(mac, id);
    while let Some(parent) = at.parent_id.clone() {
        at = get(mac, &parent);
    }
    at.kind == NoteKind::Notebook && !at.trashed && !at.archived
}

#[test]
fn with_only_an_archived_notebook_a_hidden_page_gets_a_notebook_that_is_shown() {
    let (study, kitchen, first, second) = two_notebooks();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    let made = notebook_id(&library);
    study.store.set_note_archived(&second.id, true).unwrap();
    settle(&[&study, &kitchen]);
    let archived = sits_counts(&study, "note", &second.id);

    study.store.trash_note(&first.id).unwrap();
    let seeds = page_in(&kitchen.store, &first, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(parent_of(mac, &seeds.id), Some(made.clone()), "{name}");
        assert!(visible(mac, &seeds.id) && in_a_shown_notebook(mac, &seeds.id), "the page is shown on {name}");
        let left = get(mac, &second.id);
        assert!(left.archived && !left.trashed, "the archived notebook is left as it is on {name}");
        assert_eq!(sits_counts(mac, "note", &second.id), archived, "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);

    // The made notebook archived on one Mac, with no other shown: it comes
    // out again, and the other archived notebook stays as it is.
    study.store.set_note_archived(&made, true).unwrap();
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(!get(mac, &made).archived, "{name}");
        assert!(in_a_shown_notebook(mac, &seeds.id), "{name}");
        assert!(get(mac, &second.id).archived, "{name}");
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}

#[test]
fn the_board_is_not_left_in_an_archived_notebook_when_its_own_is_trashed_elsewhere() {
    let (study, kitchen, first, second) = two_notebooks();
    let library = study.store.folder_library_id().unwrap().expect("the library has an id");
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    assert_eq!(parent_of(&kitchen, &board.id).as_deref(), Some(first.id.as_str()));
    study.store.set_note_archived(&second.id, true).unwrap();
    settle(&[&study, &kitchen]);

    study.store.trash_note(&first.id).unwrap();
    settle(&[&study, &kitchen]);

    assert_eq!(parent_of(&kitchen, &board.id), Some(notebook_id(&library)), "not the archived notebook");
    assert!(visible(&kitchen, &board.id) && in_a_shown_notebook(&kitchen, &board.id));
    for mac in [&study, &kitchen] {
        assert!(get(mac, &second.id).archived, "{}", mac.device.name);
    }
    same(&study, &kitchen);
    quiet(&study, &kitchen);

    kitchen.store.empty_trash().unwrap();
    settle(&[&study, &kitchen]);
    assert!(support::card(&kitchen.store, &ALMANAC, 1).is_some(), "the board and its card are still there");
    same(&study, &kitchen);
    quiet(&study, &kitchen);
}
