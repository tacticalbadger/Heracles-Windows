//! A library kept in a folder: one Mac deleted a thing, and the other still
//! has it. The delete travels only where the Mac that made it had seen
//! everything, and never takes what is staying inside.

mod support;

use heracles_core::store::DATABASE_FILE;
use heracles_core::{CoreError, NewNote, NewTask, Note, NoteKind, PdfText, Store, Task, TaskPatch};
use rusqlite::{Connection, params};
use serde_json::json;
use std::path::{Path, PathBuf};
use support::folder::{
    KITCHEN, LOFT, Mac, STUDY, adopt, file_of, give, join, mac, page, raw, same, settle, stamp_at, text_of,
};
use support::{ALMANAC, Issue, board_with, first_look};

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
    let notebooks = |mac: &Mac| -> Vec<String> {
        let mut notes = mac.store.list_notes().unwrap();
        notes.retain(|note| note.kind == NoteKind::Notebook);
        notes.sort_by_key(|note| note.position);
        notes.into_iter().map(|note| note.id).collect()
    };
    for mac in [&study, &kitchen] {
        assert_eq!(notebooks(mac), [first.id.clone(), second.id.clone()], "{}", mac.device.name);
    }
    (study, kitchen, first, second)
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

/// A list with two columns, as Study made it and both Macs hold it.
fn list_of_two(study: &Mac, kitchen: &Mac) -> (Note, String, String) {
    let list = note(&study.store, NoteKind::TodoList, "Trip", None);
    // A new list has three columns. This one is left with two.
    let columns = study.store.list_columns(&list.id).unwrap();
    study.store.delete_column(&columns[2].id).unwrap();
    settle(&[study, kitchen]);
    (list, columns[0].id.clone(), columns[1].id.clone())
}

fn copy_id(mac: &Mac) -> String {
    mac.store.folder_copy_id(mac.device.clone()).unwrap()
}

/// The working database's file, with its log folded into it.
fn database(mac: &Mac) -> Vec<u8> {
    mac.store.checkpoint().unwrap();
    std::fs::read(mac.dir.path().join(DATABASE_FILE)).unwrap()
}

/// A copy of a library file, for a test to alter by SQL.
fn copy_of(mac: &Mac, file: &Path) -> PathBuf {
    let copy = mac.dir.path().join(format!("altered-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(file, &copy).unwrap();
    copy
}

fn parent_of(mac: &Mac, id: &str) -> Option<String> {
    mac.store.get_note(id).unwrap().expect("the note is there").parent_id
}

#[test]
fn a_delete_travels_when_the_deleter_had_seen_everything() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);

    study.store.delete_note(&garden.id).unwrap();
    let report = give(&study, &kitchen);

    assert_eq!(kitchen.store.get_note(&garden.id).unwrap(), None);
    assert_eq!(report.deleted, 1, "{report:?}");
    assert!(!kitchen.store.folder_stamp(kitchen.device.clone()).unwrap(), "the delete is not counted again");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn an_edit_the_deleter_had_not_seen_keeps_the_note() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);

    kitchen.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    study.store.delete_note(&garden.id).unwrap();
    let report = give(&study, &kitchen);
    assert_eq!(report.deleted, 0, "{report:?}");
    assert!(report.ahead, "Kitchen keeps the page against Study's delete: {report:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        assert_eq!(text_of(&mac.store, &garden.id), "Peas by the wall", "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn the_same_file_with_a_mark_that_does_not_hold_is_joined_three_times_and_counts_once() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);
    study.store.delete_note(&garden.id).unwrap();
    let with_mark = file_of(&study);
    kitchen.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    let counts = |mac: &Mac| -> String {
        raw(mac)
            .query_row("SELECT says_counts FROM folder_things WHERE id = ?1", [&garden.id], |row| row.get(0))
            .unwrap()
    };

    let first = join(&kitchen, &with_mark).unwrap();
    let once = counts(&kitchen);
    assert!(first.ahead, "{first:?}");
    // The same file again, as a round does that cannot write the folder:
    // what stays is counted once, and nothing more is changed.
    for _ in 0..2 {
        let again = join(&kitchen, &with_mark).unwrap();
        assert_eq!(counts(&kitchen), once);
        assert_eq!((again.taken, again.deleted, again.kept_twice.len()), (0, 0, 0), "{again:?}");
        // Kitchen still holds what the file lacks: the page stays.
        assert!(again.ahead, "{again:?}");
    }
    assert!(!kitchen.store.folder_stamp(kitchen.device.clone()).unwrap(), "nothing is left to count");

    // Once Study has taken Kitchen's file, neither holds anything the
    // other's file lacks.
    give(&kitchen, &study);
    assert!(!give(&study, &kitchen).ahead);
    assert_eq!(counts(&kitchen), once);
    settle(&[&study, &kitchen]);
    for mac in [&study, &kitchen] {
        assert_eq!(text_of(&mac.store, &garden.id), "Peas by the wall", "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn a_restore_the_deleter_had_not_seen_keeps_the_note() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    study.store.trash_note(&garden.id).unwrap();
    settle(&[&study, &kitchen]);
    assert!(kitchen.store.get_note(&garden.id).unwrap().unwrap().trashed);

    kitchen.store.restore_note(&garden.id).unwrap();
    let emptied = study.store.empty_trash().unwrap();
    assert_eq!(emptied, std::slice::from_ref(&garden.id));
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let kept = mac.store.get_note(&garden.id).unwrap().expect("the page is there");
        assert!(!kept.trashed, "{}", mac.device.name);
        assert_eq!(text_of(&mac.store, &garden.id), "Beans by the wall", "{}", mac.device.name);
    }
    same(&study, &kitchen);
}

#[test]
fn a_move_the_deleter_had_not_seen_keeps_the_note() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let tools = page_in(&study.store, &shed, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);
    let notebook = shed.parent_id.clone().expect("the section is in a notebook");

    kitchen.store.move_note(&tools.id, Some(&notebook), None).unwrap();
    study.store.delete_note(&shed.id).unwrap();
    assert_eq!(study.store.get_note(&tools.id).unwrap(), None, "the page went with the section on Study");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(parent_of(mac, &tools.id).as_deref(), Some(notebook.as_str()), "{name}");
        assert_eq!(text_of(&mac.store, &tools.id), "Twine and canes", "{name}");
        assert_eq!(mac.store.get_note(&shed.id).unwrap(), None, "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_section_comes_back_holding_the_page_changed_inside_it() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let pages: Vec<Note> = ["Tools", "Seeds", "Pots"]
        .into_iter()
        .map(|title| page_in(&study.store, &shed, title, &format!("{title} list")))
        .collect();
    settle(&[&study, &kitchen]);

    study.store.delete_note(&shed.id).unwrap();
    kitchen.store.save_document(&pages[1].id, &paragraph("Runner beans"), None).unwrap();
    let report = give(&study, &kitchen);
    assert_eq!(report.deleted, 2, "the two pages no one changed: {report:?}");
    assert!(!kitchen.store.folder_stamp(kitchen.device.clone()).unwrap(), "what the join did is not counted again");
    let back = give(&kitchen, &study);
    assert!(!study.store.folder_stamp(study.device.clone()).unwrap(), "what was brought back is not counted again");
    assert_eq!(back.deleted, 0, "{back:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(mac.store.get_note(&shed.id).unwrap().is_some(), "the section is back on {name}");
        let inside: Vec<String> = mac
            .store
            .list_notes()
            .unwrap()
            .into_iter()
            .filter(|note| note.parent_id.as_deref() == Some(shed.id.as_str()))
            .map(|note| note.id)
            .collect();
        assert_eq!(inside, [pages[1].id.clone()], "{name}");
        assert_eq!(text_of(&mac.store, &pages[1].id), "Runner beans", "{name}");
        for gone in [&pages[0], &pages[2]] {
            assert_eq!(mac.store.get_note(&gone.id).unwrap(), None, "{name}");
        }
    }
    same(&study, &kitchen);
}

#[test]
fn a_page_added_to_a_notebook_the_other_mac_deleted_is_not_lost() {
    let (study, kitchen, first, second) = two_notebooks();
    let compost = page_in(&study.store, &first, "Compost", "Turn it in March");
    settle(&[&study, &kitchen]);

    study.store.delete_note(&first.id).unwrap();
    assert_eq!(parent_of(&study, &compost.id).as_deref(), Some(second.id.as_str()));
    let added = page_in(&kitchen.store, &first, "Seed list", "Runner beans");
    let report = give(&study, &kitchen);
    assert_eq!(report.deleted, 0, "{report:?}");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(mac.store.get_note(&first.id).unwrap().is_some(), "N1 is back on {name}");
        assert_eq!(parent_of(mac, &added.id).as_deref(), Some(first.id.as_str()), "{name}");
        assert_eq!(text_of(&mac.store, &added.id), "Runner beans", "{name}");
        assert_eq!(parent_of(mac, &compost.id).as_deref(), Some(second.id.as_str()), "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn each_mac_deleting_the_others_notebook_loses_nothing() {
    let (study, kitchen, first, second) = two_notebooks();
    let compost = page_in(&study.store, &first, "Compost", "Turn it in March");
    let seeds = page_in(&study.store, &second, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);

    study.store.delete_note(&first.id).unwrap();
    assert_eq!(parent_of(&study, &compost.id).as_deref(), Some(second.id.as_str()));
    kitchen.store.delete_note(&second.id).unwrap();
    assert_eq!(parent_of(&kitchen, &seeds.id).as_deref(), Some(first.id.as_str()));
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(text_of(&mac.store, &compost.id), "Turn it in March", "{name}");
        assert_eq!(text_of(&mac.store, &seeds.id), "Runner beans", "{name}");
        let notes = mac.store.list_notes().unwrap();
        assert!(notes.iter().any(|note| note.kind == NoteKind::Notebook), "{name}");
        for page in [&compost, &seeds] {
            let parent = parent_of(mac, &page.id).expect("a page is in something");
            assert!(notes.iter().any(|note| note.id == parent), "{name}");
        }
    }
    same(&study, &kitchen);
}

#[test]
fn a_task_ticked_keeps_its_list_from_a_delete() {
    let (study, kitchen) = two_macs();
    let (list, first, _) = list_of_two(&study, &kitchen);
    let ferry = card(&study.store, &list, &first, "Book the ferry");
    let tent = card(&study.store, &list, &first, "Air the tent");
    settle(&[&study, &kitchen]);

    study.store.delete_note(&list.id).unwrap();
    kitchen.store.update_task(&ferry.id, TaskPatch { completed: Some(true), ..TaskPatch::default() }).unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(mac.store.get_note(&list.id).unwrap().is_some(), "the list is there on {name}");
        let columns: Vec<String> = mac.store.list_columns(&list.id).unwrap().into_iter().map(|c| c.id).collect();
        assert_eq!(columns, std::slice::from_ref(&first), "{name}: the column with the ticked task, and not the other");
        let tasks = mac.store.list_tasks(&list.id).unwrap();
        assert_eq!(tasks.iter().map(|task| task.id.as_str()).collect::<Vec<_>>(), [ferry.id.as_str()], "{name}");
        assert!(tasks[0].completed, "{name}");
        assert_eq!(mac.store.get_task(&tent.id).unwrap(), None, "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_task_added_to_a_column_the_other_mac_deleted() {
    let (study, kitchen) = two_macs();
    let (list, first, second) = list_of_two(&study, &kitchen);
    let ferry = card(&study.store, &list, &second, "Book the ferry");
    settle(&[&study, &kitchen]);

    study.store.delete_column(&second).unwrap();
    assert_eq!(study.store.get_task(&ferry.id).unwrap().unwrap().column_id.as_deref(), Some(first.as_str()));
    let tent = card(&kitchen.store, &list, &second, "Air the tent");
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let columns: Vec<String> = mac.store.list_columns(&list.id).unwrap().into_iter().map(|c| c.id).collect();
        assert!(columns.contains(&second), "the column is back on {name}");
        let kept = mac.store.get_task(&tent.id).unwrap().expect("the task is there");
        assert_eq!(kept.column_id.as_deref(), Some(second.as_str()), "{name}");
        let moved = mac.store.get_task(&ferry.id).unwrap().expect("the card Study moved is there");
        assert_eq!(moved.column_id.as_deref(), Some(first.as_str()), "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_subtask_changed_keeps_its_parent() {
    let (study, kitchen) = two_macs();
    let (list, first, _) = list_of_two(&study, &kitchen);
    let ferry = card(&study.store, &list, &first, "Book the ferry");
    let pegs = study
        .store
        .create_task(NewTask {
            todo_list_id: list.id.clone(),
            parent_task_id: Some(ferry.id.clone()),
            title: Some("Count the pegs".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    let sails = study
        .store
        .create_task(NewTask {
            todo_list_id: list.id.clone(),
            parent_task_id: Some(ferry.id.clone()),
            title: Some("Check the sailings".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    settle(&[&study, &kitchen]);

    study.store.delete_task(&ferry.id).unwrap();
    kitchen
        .store
        .update_task(&pegs.id, TaskPatch { title: Some("Count the tent pegs".to_string()), ..TaskPatch::default() })
        .unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(mac.store.get_task(&ferry.id).unwrap().is_some(), "the task is back on {name}");
        let kept = mac.store.get_task(&pegs.id).unwrap().expect("the subtask is there");
        assert_eq!(kept.title, "Count the tent pegs", "{name}");
        assert_eq!(kept.parent_task_id.as_deref(), Some(ferry.id.as_str()), "{name}");
        assert_eq!(mac.store.get_task(&sails.id).unwrap(), None, "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_comment_edited_keeps_its_task() {
    let (study, kitchen) = two_macs();
    let (list, first, _) = list_of_two(&study, &kitchen);
    let ferry = card(&study.store, &list, &first, "Book the ferry");
    let said = study.store.create_comment(&ferry.id, "Sails at nine").unwrap();
    let other = study.store.create_comment(&ferry.id, "Bring the tickets").unwrap();
    settle(&[&study, &kitchen]);

    study.store.delete_task(&ferry.id).unwrap();
    kitchen.store.update_comment(&said.id, "Sails at ten").unwrap();
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert!(mac.store.get_task(&ferry.id).unwrap().is_some(), "the task is back on {name}");
        let comments = mac.store.list_comments(&ferry.id).unwrap();
        let bodies: Vec<&str> = comments.iter().map(|comment| comment.body.as_str()).collect();
        assert_eq!(bodies, ["Sails at ten"], "{name}");
        assert!(comments.iter().all(|comment| comment.id != other.id), "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_delete_seen_by_a_third_mac_stays_a_delete() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let loft = mac(LOFT);
    adopt(&study, &kitchen);
    adopt(&study, &loft);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen, &loft]);
    let older = file_of(&kitchen);

    study.store.delete_note(&garden.id).unwrap();
    let report = give(&study, &loft);
    assert_eq!(report.deleted, 1, "{report:?}");
    let report = join(&loft, &older).unwrap();

    assert_eq!(loft.store.get_note(&garden.id).unwrap(), None, "the page stays gone on Loft");
    assert_eq!((report.taken, report.deleted), (0, 0), "{report:?}");
    assert!(report.ahead, "Loft holds the delete Kitchen's file lacks: {report:?}");
    settle(&[&study, &kitchen, &loft]);
    for mac in [&study, &kitchen, &loft] {
        assert_eq!(mac.store.get_note(&garden.id).unwrap(), None, "{}", mac.device.name);
    }
    same(&study, &kitchen);
    same(&study, &loft);
}

#[test]
fn a_thing_brought_back_does_not_make_this_mac_think_it_went_back() {
    let (study, kitchen) = two_macs();
    let loft = mac(LOFT);
    adopt(&study, &loft);
    settle(&[&study, &kitchen, &loft]);
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen, &loft]);

    // Study moves the page and Loft sees the move; then Study deletes it,
    // while Kitchen, which never saw the move, changes it.
    study.store.move_note(&garden.id, Some(&shed.id), None).unwrap();
    give(&study, &loft);
    study.store.delete_note(&garden.id).unwrap();
    kitchen.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    give(&kitchen, &study);
    assert_eq!(text_of(&study.store, &garden.id), "Peas by the wall");

    // Loft's file has Study's move: Study has not gone back for that.
    let before = copy_id(&study);
    give(&loft, &study);
    assert_eq!(copy_id(&study), before, "no new working copy");

    settle(&[&study, &kitchen, &loft]);
    for mac in [&study, &kitchen, &loft] {
        assert_eq!(text_of(&mac.store, &garden.id), "Peas by the wall", "{}", mac.device.name);
    }
    same(&study, &kitchen);
    same(&study, &loft);
    assert_eq!(copy_id(&study), before);
}

#[test]
fn a_deleted_thing_is_not_brought_back_by_an_old_file() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);
    let earlier = file_of(&study);

    study.store.delete_note(&garden.id).unwrap();
    let report = join(&study, &earlier).unwrap();

    assert_eq!(study.store.get_note(&garden.id).unwrap(), None);
    assert_eq!((report.taken, report.deleted), (0, 0), "{report:?}");
    assert!(report.ahead, "{report:?}");
    settle(&[&study, &kitchen]);
    assert_eq!(kitchen.store.get_note(&garden.id).unwrap(), None);
    same(&study, &kitchen);
}

#[test]
fn nothing_goes_by_the_cascade() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let tools = page_in(&study.store, &shed, "Tools", "Twine and canes");
    settle(&[&study, &kitchen]);

    // A file that marks the section gone, with counts ahead of Kitchen's,
    // and has never heard of the page inside it.
    let whole = file_of(&study);
    let altered = copy_of(&study, &whole);
    {
        let connection = Connection::open(&altered).unwrap();
        connection.pragma_update(None, "foreign_keys", true).unwrap();
        assert_eq!(connection.execute("DELETE FROM notes WHERE id = ?1", [&shed.id]).unwrap(), 1);
        assert_eq!(connection.execute("DELETE FROM folder_things WHERE id = ?1", [&tools.id]).unwrap(), 1);
        let ahead = format!(r#"{{"{}":9}}"#, copy_id(&study));
        let changed = connection
            .execute(
                "UPDATE folder_things SET gone = 1, says_counts = ?2, says_hash = NULL, sits_counts = ?2, sits_hash = NULL
                 WHERE id = ?1",
                params![shed.id, ahead],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }
    let report = join(&kitchen, &altered).unwrap();

    assert_eq!(report.deleted, 0, "{report:?}");
    assert!(kitchen.store.get_note(&shed.id).unwrap().is_some(), "the section stays: the page in it is staying");
    assert_eq!(parent_of(&kitchen, &tools.id).as_deref(), Some(shed.id.as_str()));
    assert_eq!(text_of(&kitchen.store, &tools.id), "Twine and canes");

    // Told to delete the section alone, while the page is still in it, the
    // join refuses, and changes nothing.
    let before = database(&kitchen);
    let copy = kitchen.dir.path().join(format!("incoming-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(&whole, &copy).unwrap();
    let refused = kitchen.store.folder_join_deleting(
        copy.to_string_lossy().into_owned(),
        kitchen.device.clone(),
        vec![shed.id.clone()],
    );
    let Err(CoreError::Join(why)) = &refused else { panic!("unexpected {refused:?}") };
    assert!(why.contains("would have taken what was not named"), "{why}");
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");
    assert_eq!(parent_of(&kitchen, &tools.id).as_deref(), Some(shed.id.as_str()));

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn the_github_board_is_moved_before_its_notebook_goes() {
    let (study, kitchen, first, second) = two_notebooks();
    let board = board_with(&kitchen.store, &[ALMANAC]);
    first_look(&kitchen.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    assert_eq!(parent_of(&kitchen, &board.id).as_deref(), Some(first.id.as_str()));
    let seeds = page_in(&kitchen.store, &second, "Seed list", "Runner beans");
    settle(&[&study, &kitchen]);

    study.store.delete_note(&first.id).unwrap();
    let report = give(&study, &kitchen);

    assert_eq!(report.deleted, 1, "{report:?}");
    assert_eq!(kitchen.store.get_note(&first.id).unwrap(), None);
    let moved = kitchen.store.get_note(&board.id).unwrap().expect("the board is there");
    assert_eq!(moved.parent_id.as_deref(), Some(second.id.as_str()));
    let last = kitchen.store.get_note(&seeds.id).unwrap().unwrap().position;
    assert!(moved.position > last, "the board goes at the end");
    assert!(support::card(&kitchen.store, &ALMANAC, 1).is_some(), "its card is still on it");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn a_gone_mark_the_file_itself_contradicts_deletes_nothing() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);
    let whole = file_of(&study);
    let altered = copy_of(&study, &whole);
    {
        let connection = Connection::open(&altered).unwrap();
        let ahead = format!(r#"{{"{}":9}}"#, copy_id(&study));
        let changed = connection
            .execute(
                "UPDATE folder_things SET gone = 1, says_counts = ?2, says_hash = NULL, sits_counts = ?2, sits_hash = NULL
                 WHERE id = ?1",
                params![garden.id, ahead],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }

    let report = join(&kitchen, &altered).unwrap();

    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
    assert_eq!(report.deleted, 0, "{report:?}");
    assert!(report.left >= 1, "{report:?}");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn a_row_with_no_thing_behind_it_is_neither_taken_nor_acted_on() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);
    let whole = file_of(&study);
    let altered = copy_of(&study, &whole);
    let phantom = "5b0c1f0e-7d1a-4c56-9b1e-3f2a6d8c9e10";
    {
        let connection = Connection::open(&altered).unwrap();
        connection.pragma_update(None, "foreign_keys", true).unwrap();
        // The page goes from the file, and its row stays, with counts ahead.
        assert_eq!(connection.execute("DELETE FROM notes WHERE id = ?1", [&garden.id]).unwrap(), 1);
        let ahead = format!(r#"{{"{}":9}}"#, copy_id(&study));
        let changed = connection
            .execute(
                "UPDATE folder_things SET says_counts = ?2, sits_counts = ?2 WHERE id = ?1",
                params![garden.id, ahead],
            )
            .unwrap();
        assert_eq!(changed, 1);
        // And a row like it for a thing Kitchen has never heard of.
        let changed = connection
            .execute(
                "INSERT INTO folder_things (kind, id, gone, says_counts, says_hash, says_at,
                                            sits_counts, sits_hash, sits_at)
                 SELECT kind, ?2, 0, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at
                 FROM folder_things WHERE id = ?1",
                params![garden.id, phantom],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }

    let report = join(&kitchen, &altered).unwrap();

    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
    assert_eq!((report.taken, report.deleted), (0, 0), "{report:?}");
    assert!(report.left >= 2, "{report:?}");
    let recorded: i64 = raw(&kitchen)
        .query_row("SELECT count(*) FROM folder_things WHERE id = ?1", [phantom], |row| row.get(0))
        .unwrap();
    assert_eq!(recorded, 0);
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn a_pdf_deleted_elsewhere_lets_go_of_its_file() {
    let (study, kitchen) = two_macs();
    let outside = tempfile::tempdir().unwrap();
    let source = outside.path().join("Ferry timetable.pdf");
    std::fs::write(&source, "%PDF-1.4\nMorning sailing 07:40").unwrap();
    let timetable = study
        .store
        .import_pdf(
            &source.to_string_lossy(),
            None,
            PdfText { pages: vec!["Morning sailing 07:40".to_string()], copyable: false },
        )
        .unwrap();
    settle(&[&study, &kitchen]);
    let hash: String = raw(&kitchen)
        .query_row("SELECT hash FROM note_files WHERE note_id = ?1", [&timetable.id], |row| row.get(0))
        .unwrap();
    let files = |mac: &Mac| -> i64 {
        raw(mac).query_row("SELECT count(*) FROM files WHERE hash = ?1", [&hash], |row| row.get(0)).unwrap()
    };
    assert_eq!(files(&kitchen), 1);

    study.store.delete_note(&timetable.id).unwrap();
    let report = give(&study, &kitchen);

    assert_eq!(report.deleted, 1, "{report:?}");
    assert_eq!(kitchen.store.get_note(&timetable.id).unwrap(), None);
    assert_eq!(files(&kitchen), 0, "the file's record goes with the last note that showed it");
    let let_go: i64 = raw(&kitchen)
        .query_row("SELECT count(*) FROM folder_let_go WHERE hash = ?1", [&hash], |row| row.get(0))
        .unwrap();
    assert_eq!(let_go, 1, "Kitchen has let go of the file, and will take it out of the folder");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

#[test]
fn the_github_board_moved_by_a_delete_never_goes_into_an_archived_notebook() {
    let (study, kitchen) = two_macs();
    let mut notebooks: Vec<Note> =
        study.store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Notebook).collect();
    notebooks.sort_by(|a, b| (a.position, &a.id).cmp(&(b.position, &b.id)));
    let first = notebooks.remove(0);
    let home = note(&study.store, NoteKind::Notebook, "Board home", None);
    note(&study.store, NoteKind::Notebook, "Allotment", None);
    settle(&[&study, &kitchen]);
    let board = board_with(&kitchen.store, &[ALMANAC]);
    kitchen.store.move_note(&board.id, Some(&home.id), None).unwrap();
    settle(&[&study, &kitchen]);

    // The first notebook by place is archived, and the board's own deleted.
    study.store.set_note_archived(&first.id, true).unwrap();
    study.store.delete_note(&home.id).unwrap();
    give(&study, &kitchen);

    let moved = kitchen.store.get_note(&board.id).unwrap().expect("the board is there");
    let parent = kitchen.store.get_note(moved.parent_id.as_deref().unwrap()).unwrap().expect("its notebook is there");
    assert!(!parent.archived && !parent.trashed, "in a notebook that is shown");
    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
}

/// A thing that stays against a mark keeps the time of what it says. A
/// later rename and tick made on a third Mac are then not beaten by the
/// title and state that did not change.
#[test]
fn a_thing_that_stays_against_a_mark_keeps_its_own_time() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let loft = mac(LOFT);
    adopt(&study, &kitchen);
    adopt(&study, &loft);
    settle(&[&study, &kitchen, &loft]);
    let garden = page(&study.store, "Old title", "Beans by the wall");
    let list = note(&study.store, NoteKind::TodoList, "Trip", None);
    let first = study.store.list_columns(&list.id).unwrap().remove(0).id;
    let tent = card(&study.store, &list, &first, "Tent");
    let later = study.store.create_column(&list.id, "Later").unwrap();
    stamp_at(&study, "2026-12-01T09:00:00.000Z");
    settle(&[&study, &kitchen, &loft]);

    // Study moves both; Loft deletes both without having seen the moves.
    study.store.set_note_favorited(&garden.id, true).unwrap();
    study.store.move_task(&tent.id, Some(&later.id), None, None).unwrap();
    stamp_at(&study, "2026-12-01T10:00:00.000Z");
    loft.store.delete_note(&garden.id).unwrap();
    loft.store.delete_task(&tent.id).unwrap();
    stamp_at(&loft, "2026-12-01T10:01:00.000Z");
    // Kitchen renames the page and ticks the card, after both.
    kitchen.store.rename_note(&garden.id, "New title").unwrap();
    let ticked = TaskPatch {
        title: None,
        description: None,
        completed: Some(true),
        due_date: None,
        deadline: None,
        priority: None,
        labels: None,
        reminders: None,
        location: None,
    };
    kitchen.store.update_task(&tent.id, ticked).unwrap();
    stamp_at(&kitchen, "2026-12-01T10:05:00.000Z");

    // Study takes Loft's file first: both stay against the marks.
    give(&loft, &study);
    settle(&[&study, &kitchen, &loft]);

    for mac in [&study, &kitchen, &loft] {
        let title = mac.store.get_note(&garden.id).unwrap().map(|note| note.title);
        assert_eq!(title.as_deref(), Some("New title"), "{}", mac.device.name);
        let done = mac.store.get_task(&tent.id).unwrap().map(|task| task.completed);
        assert_eq!(done, Some(true), "{}", mac.device.name);
    }
    same(&study, &kitchen);
    same(&study, &loft);
}
