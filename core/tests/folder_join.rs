//! A library kept in a folder: one library takes in what another holds.

mod support;

use heracles_core::doc::Document;
use heracles_core::store::DATABASE_FILE;
use heracles_core::store::folder_internals::things;
use heracles_core::{
    Change, ChangeObserver, CoreError, NewNote, NewTask, Note, NoteKind, PdfText, Store, Task, TaskPatch,
};
use rusqlite::{Connection, params};
use serde_json::json;
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex};
use support::folder::{KITCHEN, LOFT, Mac, STUDY, adopt, file_of, give, join, mac, page, raw, same, settle, text_of};
use support::{ALMANAC, Issue, TIDEPOOL, board_with, first_look};

/// Study and Kitchen as two Macs of one library that have each taken in
/// what the other began with: both hold both notebooks.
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

fn copy_id(mac: &Mac) -> String {
    mac.store.folder_copy_id(mac.device.clone()).unwrap()
}

fn revision(mac: &Mac, id: &str) -> i64 {
    mac.store.get_document(id).unwrap().expect("the note is there").revision
}

/// A note's document exactly as it is stored.
fn stored(mac: &Mac, id: &str) -> String {
    raw(mac).query_row("SELECT content FROM documents WHERE note_id = ?1", [id], |row| row.get(0)).unwrap()
}

/// How many rows of `folder_things` a Mac has for these ids.
fn recorded(mac: &Mac, ids: &[&str]) -> usize {
    let connection = raw(mac);
    ids.iter()
        .filter(|id| {
            connection
                .query_row("SELECT count(*) FROM folder_things WHERE id = ?1", [id], |row| row.get::<_, i64>(0))
                .unwrap()
                > 0
        })
        .count()
}

/// The working database's file, with its log folded into it.
fn database(mac: &Mac) -> Vec<u8> {
    mac.store.checkpoint().unwrap();
    std::fs::read(mac.dir.path().join(DATABASE_FILE)).unwrap()
}

/// Set one of a row's two times, by SQL.
fn set_time(mac: &Mac, table: &str, column: &str, id: &str, time: &str) {
    let changed =
        raw(mac).execute(&format!("UPDATE {table} SET {column} = ?2 WHERE id = ?1"), params![id, time]).unwrap();
    assert_eq!(changed, 1);
}

fn time_of(mac: &Mac, table: &str, column: &str, id: &str) -> String {
    raw(mac).query_row(&format!("SELECT {column} FROM {table} WHERE id = ?1"), [id], |row| row.get(0)).unwrap()
}

/// The names a Mac has for working copies, by their ids.
fn names(mac: &Mac) -> Vec<(String, String)> {
    let connection = raw(mac);
    let mut statement = connection.prepare("SELECT id, name FROM folder_copies ORDER BY id").unwrap();
    statement.query_map([], |row| Ok((row.get(0)?, row.get(1)?))).unwrap().collect::<rusqlite::Result<_>>().unwrap()
}

/// A copy of a library file, for a test to alter by SQL.
fn copy_of(mac: &Mac, file: &Path) -> PathBuf {
    let copy = mac.dir.path().join(format!("altered-{}.heracles", uuid::Uuid::new_v4()));
    std::fs::copy(file, &copy).unwrap();
    copy
}

#[derive(Default)]
struct Window {
    batches: Mutex<Vec<Vec<Change>>>,
}

impl ChangeObserver for Window {
    fn on_changes(&self, changes: Vec<Change>) {
        self.batches.lock().unwrap().push(changes);
    }
}

impl Window {
    /// Everything heard since the last call.
    fn heard(&self) -> Vec<Vec<Change>> {
        std::mem::take(&mut self.batches.lock().unwrap())
    }
}

#[test]
fn a_page_made_on_one_mac_appears_on_the_other() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");

    let report = give(&study, &kitchen);

    let arrived = kitchen.store.get_note(&garden.id).unwrap().expect("Kitchen has the page under the same id");
    assert_eq!(arrived.parent_id, garden.parent_id);
    assert_eq!(arrived, garden, "and every field of it");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
    assert_eq!(report.taken, 1, "the page and nothing else: {report:?}");
    assert_eq!((report.left, report.deleted), (0, 0), "{report:?}");
    same(&study, &kitchen);

    for words in ["beans", "garden"] {
        let found: Vec<String> =
            kitchen.store.search_notes(words, 10).unwrap().into_iter().map(|hit| hit.note.id).collect();
        assert_eq!(found, [garden.id.as_str()], "a search for {words}");
    }
}

#[test]
fn a_change_travels_and_the_older_side_gives_way() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    give(&study, &kitchen);
    let before = revision(&kitchen, &garden.id);

    study.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 1, "{report:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    let after = revision(&kitchen, &garden.id);
    assert_eq!(after, before + 1, "Kitchen's own next revision");
    // The old text is not found any longer, and the new text is.
    assert!(kitchen.store.search_notes("beans", 10).unwrap().is_empty());
    assert_eq!(kitchen.store.search_notes("peas", 10).unwrap().len(), 1);

    // Kitchen's own record of it: the revision it was hashed at, the
    // revision it was stored at, and the working copy it came from.
    let kept: (Option<i64>, Option<i64>, Option<String>) = raw(&kitchen)
        .query_row(
            "SELECT seen_revision, taken_revision, taken_from FROM folder_things WHERE kind = 'note' AND id = ?1",
            [&garden.id],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )
        .unwrap();
    assert_eq!(kept, (Some(after), Some(after), Some(copy_id(&study))));

    let again = give(&study, &kitchen);
    assert_eq!(again.taken, 0, "{again:?}");
    assert!(!again.ahead);
    assert_eq!(revision(&kitchen, &garden.id), after);
    same(&study, &kitchen);
}

#[test]
fn the_side_that_is_ahead_keeps_its_own_and_says_so() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    give(&study, &kitchen);

    kitchen.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    let kept = revision(&kitchen, &garden.id);
    let report = give(&study, &kitchen);

    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    assert_eq!(revision(&kitchen, &garden.id), kept);
    assert_eq!(report.taken, 0, "{report:?}");
    assert!(report.ahead, "Kitchen holds a change Study's file lacks");
}

#[test]
fn a_rename_and_a_move_travel_apart() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);
    let notes = kitchen.store.list_notes().unwrap().len();
    let stored_at = revision(&kitchen, &garden.id);

    study.store.rename_note(&garden.id, "Allotment plan").unwrap();
    kitchen.store.move_note(&garden.id, Some(&shed.id), None).unwrap();
    let to_kitchen = give(&study, &kitchen);
    let to_study = give(&kitchen, &study);
    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let note = mac.store.get_note(&garden.id).unwrap().unwrap();
        assert_eq!(note.title, "Allotment plan", "{name}");
        assert_eq!(note.parent_id.as_deref(), Some(shed.id.as_str()), "{name}");
        assert_eq!(text_of(&mac.store, &garden.id), "Beans by the wall", "{name}");
        assert_eq!(mac.store.list_notes().unwrap().len(), notes, "no copy was made on {name}");
    }
    assert_eq!((to_kitchen.taken, to_study.taken), (1, 1));
    assert!(to_kitchen.kept_twice.is_empty() && to_study.kept_twice.is_empty());
    // A title is not a document: the text Kitchen had was not stored again.
    assert_eq!(revision(&kitchen, &garden.id), stored_at);
    assert_eq!(kitchen.store.search_notes("allotment", 10).unwrap().len(), 1);
    same(&study, &kitchen);
}

#[test]
fn everything_a_list_holds_travels() {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    // A new list has three columns. This one is left with two.
    let columns = study.store.list_columns(&trip.id).unwrap();
    study.store.delete_column(&columns[2].id).unwrap();
    study.store.rename_column(&columns[1].id, "Booked").unwrap();
    let ferry = card(&study.store, &trip, &columns[0].id, "Book the ferry");
    study
        .store
        .update_task(
            &ferry.id,
            TaskPatch {
                description: Some("Ask about the car".to_string()),
                due_date: Some(Some("2027-03-01T09:00:00.000Z".to_string())),
                deadline: Some(Some("2027-03-05T09:00:00.000Z".to_string())),
                priority: Some(2),
                labels: Some(vec!["travel".to_string(), "spring".to_string()]),
                reminders: Some(vec!["2027-02-28T08:00:00.000Z".to_string()]),
                location: Some(Some("Harbour".to_string())),
                ..TaskPatch::default()
            },
        )
        .unwrap();
    let pegs = study
        .store
        .create_task(NewTask {
            todo_list_id: trip.id.clone(),
            parent_task_id: Some(ferry.id.clone()),
            title: Some("Count the pegs".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    study.store.update_task(&pegs.id, TaskPatch { completed: Some(true), ..TaskPatch::default() }).unwrap();
    study.store.create_comment(&ferry.id, "Sails at nine").unwrap();

    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 6, "the list, two columns, a task, its subtask and a comment: {report:?}");
    let columns = kitchen.store.list_columns(&trip.id).unwrap();
    assert_eq!(columns, study.store.list_columns(&trip.id).unwrap());
    assert_eq!(columns.iter().map(|column| column.name.as_str()).collect::<Vec<_>>(), ["Up Next", "Booked"]);
    // A card and its subtask may share a position and a time of making, so
    // the two are compared in an order that is the same on every Mac.
    let in_order = |mac: &Mac| {
        let mut tasks = mac.store.list_tasks(&trip.id).unwrap();
        tasks.sort_by(|one, other| one.id.cmp(&other.id));
        tasks
    };
    let tasks = in_order(&kitchen);
    assert_eq!(tasks, in_order(&study));
    let arrived = tasks.iter().find(|task| task.id == ferry.id).expect("Kitchen has the task");
    assert_eq!(arrived.due_date.as_deref(), Some("2027-03-01T09:00:00.000Z"));
    assert_eq!(arrived.labels, ["travel", "spring"]);
    assert_eq!(arrived.reminders, ["2027-02-28T08:00:00.000Z"]);
    let subtask = tasks.iter().find(|task| task.id == pegs.id).expect("Kitchen has the subtask");
    assert_eq!(subtask.parent_task_id.as_deref(), Some(ferry.id.as_str()));
    assert!(subtask.completed);
    let comments = kitchen.store.list_comments(&ferry.id).unwrap();
    assert_eq!(comments, study.store.list_comments(&ferry.id).unwrap());
    assert_eq!(comments.iter().map(|comment| comment.body.as_str()).collect::<Vec<_>>(), ["Sails at nine"]);
    assert_eq!(kitchen.store.list_reminders().unwrap().len(), 1);
    same(&study, &kitchen);
}

#[test]
fn changes_to_different_things_of_one_list_all_arrive() {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let columns = study.store.list_columns(&trip.id).unwrap();
    let ferry = card(&study.store, &trip, &columns[0].id, "Book the ferry");
    let tent = card(&study.store, &trip, &columns[0].id, "Air the tent");
    let comment = study.store.create_comment(&ferry.id, "Sails at nine").unwrap();
    settle(&[&study, &kitchen]);
    let done = || TaskPatch { completed: Some(true), ..TaskPatch::default() };

    // Study ticks one task, renames a column and corrects the comment.
    study.store.update_task(&ferry.id, done()).unwrap();
    study.store.rename_column(&columns[2].id, "Packed").unwrap();
    study.store.update_comment(&comment.id, "Sails at ten").unwrap();
    // Kitchen ticks the other task, and moves it to the next column.
    kitchen.store.update_task(&tent.id, done()).unwrap();
    kitchen.store.move_task(&tent.id, Some(&columns[1].id), None, None).unwrap();
    let to_kitchen = give(&study, &kitchen);
    let to_study = give(&kitchen, &study);
    settle(&[&study, &kitchen]);

    assert_eq!((to_kitchen.taken, to_study.taken), (3, 1), "{to_kitchen:?} {to_study:?}");
    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        let tasks = mac.store.list_tasks(&trip.id).unwrap();
        assert_eq!(tasks.len(), 2, "no copy was made on {name}");
        assert!(tasks.iter().all(|task| task.completed), "both are ticked on {name}");
        let moved = tasks.iter().find(|task| task.id == tent.id).unwrap();
        assert_eq!(moved.column_id.as_deref(), Some(columns[1].id.as_str()), "{name}");
        let names: Vec<String> =
            mac.store.list_columns(&trip.id).unwrap().into_iter().map(|column| column.name).collect();
        assert_eq!(names, ["Up Next", "Active", "Packed"], "{name}");
        let said: Vec<String> =
            mac.store.list_comments(&ferry.id).unwrap().into_iter().map(|comment| comment.body).collect();
        assert_eq!(said, ["Sails at ten"], "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_whiteboard_a_mind_map_and_a_pdf_arrive_as_what_they_are() {
    let (study, kitchen) = two_macs();
    let board = note(&study.store, NoteKind::Whiteboard, "Trip board", None);
    let map = note(&study.store, NoteKind::MindMap, "Trip map", None);
    let timetable = pdf(&study.store, "Ferry timetable.pdf", "Morning sailing 07:40");

    give(&study, &kitchen);

    for (note, kind) in [(&board, NoteKind::Whiteboard), (&map, NoteKind::MindMap), (&timetable, NoteKind::Pdf)] {
        let arrived = kitchen.store.get_note(&note.id).unwrap();
        assert_eq!(arrived.as_ref().map(|note| note.kind), Some(kind), "{}", note.title);
        assert_eq!(
            kitchen.store.get_document(&note.id).unwrap().map(|document| document.content),
            study.store.get_document(&note.id).unwrap().map(|document| document.content),
            "{}",
            note.title
        );
        // Underneath, each is stored as the page it is on Study.
        let underneath: String =
            raw(&kitchen).query_row("SELECT kind FROM notes WHERE id = ?1", [&note.id], |row| row.get(0)).unwrap();
        assert_eq!(underneath, "page", "{}", note.title);
    }
    let shown = kitchen.store.note_file(&timetable.id).unwrap().expect("Kitchen knows which file the PDF shows");
    let original = study.store.note_file(&timetable.id).unwrap().unwrap();
    assert_eq!(shown.hash, original.hash);
    assert_eq!(
        (shown.mime, shown.byte_count, shown.copyable, shown.has_text),
        (original.mime, original.byte_count, false, true)
    );
    assert_eq!(shown.path, None, "the file itself is carried apart from the library");
    assert_eq!(kitchen.store.search_notes("sailing", 10).unwrap().len(), 1, "a PDF is found by its text");
    same(&study, &kitchen);

    // Renamed on Study, each is still what it was on Kitchen.
    for note in [&board, &map, &timetable] {
        study.store.rename_note(&note.id, &format!("{} for June", note.title)).unwrap();
    }
    let report = give(&study, &kitchen);
    assert_eq!(report.taken, 3, "{report:?}");
    for (note, kind) in [(&board, NoteKind::Whiteboard), (&map, NoteKind::MindMap), (&timetable, NoteKind::Pdf)] {
        let arrived = kitchen.store.get_note(&note.id).unwrap().expect("Kitchen still has it");
        assert_eq!((arrived.kind, arrived.title), (kind, format!("{} for June", note.title)));
    }
    assert_eq!(kitchen.store.note_file(&timetable.id).unwrap().map(|file| file.hash), Some(original.hash));
    same(&study, &kitchen);
}

#[test]
fn a_picture_a_page_uses_is_recorded_as_used() {
    let (study, kitchen) = two_macs();
    let picture = study.store.store_image(b"what stands in for a picture of the bean rows", "image/png").unwrap();
    let content = json!({"type": "doc", "content": [
        {"type": "image", "attrs": {"src": picture.url, "alt": "The bean rows"}}
    ]})
    .to_string();
    let garden = study
        .store
        .create_note(NewNote { title: Some("Garden plan".to_string()), content: Some(content), ..NewNote::default() })
        .unwrap();
    let used = |mac: &Mac| -> Vec<String> {
        let connection = raw(mac);
        let mut statement = connection.prepare("SELECT hash FROM document_images WHERE note_id = ?1").unwrap();
        statement.query_map([&garden.id], |row| row.get(0)).unwrap().collect::<rusqlite::Result<_>>().unwrap()
    };

    give(&study, &kitchen);

    assert_eq!(used(&kitchen), [picture.hash.as_str()]);
    assert_eq!(kitchen.store.get_image(&picture.hash).unwrap(), Some(picture.clone()), "the picture's record");
    assert_eq!(kitchen.store.image_path(&picture.hash).unwrap(), None, "its file is carried apart from the library");
    same(&study, &kitchen);

    // And when the page uses it no longer, Kitchen records that too.
    study.store.save_document(&garden.id, &paragraph("Beans by the wall"), None).unwrap();
    give(&study, &kitchen);
    assert!(used(&kitchen).is_empty());
    same(&study, &kitchen);
}

#[test]
fn what_is_taken_is_stored_byte_for_byte() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    // A document as another version of the core might have written it: its
    // keys in another order, and with spaces.
    let odd = concat!(
        r#"{ "content": [{"content": [{"text": "Peas by the wall", "type": "text"}], "#,
        r#""type": "paragraph"}], "type": "doc" }"#
    );
    assert_ne!(Document::from_json(odd).unwrap().to_json(), odd, "this core would not write it so");
    let connection = raw(&study);
    connection
        .execute(
            "UPDATE documents SET content = ?2, revision = revision + 1 WHERE note_id = ?1",
            params![garden.id, odd],
        )
        .unwrap();
    // A core that stored this would have told its search index too.
    connection
        .execute(
            "UPDATE notes_fts SET body = 'Peas by the wall' WHERE rowid = (SELECT key FROM notes WHERE id = ?1)",
            [&garden.id],
        )
        .unwrap();
    drop(connection);
    assert!(study.store.folder_stamp(study.device.clone()).unwrap());

    let first = give(&study, &kitchen);

    assert_eq!(first.taken, 1);
    assert_eq!(stored(&kitchen, &garden.id), odd);
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    for (from, to) in [(&study, &kitchen), (&kitchen, &study)] {
        let report = give(from, to);
        assert_eq!((report.taken, report.ahead), (0, false), "{} to {}", from.device.name, to.device.name);
    }
    assert_eq!(stored(&study, &garden.id), odd);
    assert_eq!(stored(&kitchen, &garden.id), odd);
    same(&study, &kitchen);
}

#[test]
fn a_page_with_no_document_in_the_file_keeps_an_empty_one_here() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    give(&study, &kitchen);
    let before = revision(&kitchen, &garden.id);
    // A file in which the page has no document stored at all, and has seen
    // more than Kitchen has. No way of using the app makes one.
    let file = file_of(&study);
    {
        let connection = Connection::open(&file).unwrap();
        let changed = connection.execute("DELETE FROM documents WHERE note_id = ?1", [&garden.id]).unwrap();
        assert_eq!(changed, 1);
        let held = things(&connection).unwrap();
        let thing = held.iter().find(|thing| thing.id == garden.id).unwrap();
        let counts = format!(r#"{{"{}":2}}"#, copy_id(&study));
        let changed = connection
            .execute(
                "UPDATE folder_things SET says_counts = ?2, says_hash = ?3 WHERE id = ?1",
                params![garden.id, counts, thing.says],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }
    let window = Arc::new(Window::default());
    kitchen.store.subscribe(window.clone());

    let report = join(&kitchen, &file).unwrap();

    // Kitchen's document is not deleted: its revisions would begin again.
    // It becomes the empty document, at Kitchen's next revision.
    assert_eq!(report.taken, 1, "{report:?}");
    assert_eq!(stored(&kitchen, &garden.id), Document::empty().to_json());
    assert_eq!(revision(&kitchen, &garden.id), before + 1);
    assert!(window.heard().concat().contains(&Change::DocumentChanged {
        note_id: garden.id.clone(),
        revision: before + 1,
        origin: None
    }));
    assert!(kitchen.store.search_notes("beans", 10).unwrap().is_empty());
    assert_eq!(kitchen.store.search_notes("garden", 10).unwrap().len(), 1, "it is still found by its title");
    let kept: (Option<i64>, Option<i64>, Option<String>) = raw(&kitchen)
        .query_row(
            "SELECT seen_revision, taken_revision, taken_from FROM folder_things WHERE kind = 'note' AND id = ?1",
            [&garden.id],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )
        .unwrap();
    // The empty document is not one taken from the folder: what is recorded
    // of the document last taken, Study's first, is left as it was.
    assert_eq!(kept, (Some(before + 1), Some(before), Some(copy_id(&study))));
    // The empty document is a change of Kitchen's own, which the file lacks.
    assert!(report.ahead, "{report:?}");

    settle(&[&study, &kitchen]);
    same(&study, &kitchen);
    for mac in [&study, &kitchen] {
        assert_eq!(stored(mac, &garden.id), Document::empty().to_json(), "{} has the row", mac.device.name);
    }
}

#[test]
fn a_join_takes_the_names_of_working_copies() {
    let study = mac(STUDY);
    let kitchen = mac(KITCHEN);
    let (of_study, of_kitchen) = (copy_id(&study), copy_id(&kitchen));
    assert_eq!(names(&kitchen), [(of_kitchen.clone(), KITCHEN.to_string())]);

    adopt(&study, &kitchen);
    give(&study, &kitchen);

    let mut both = vec![(of_study.clone(), STUDY.to_string()), (of_kitchen.clone(), KITCHEN.to_string())];
    both.sort();
    assert_eq!(names(&kitchen), both);

    // A name is recorded once and never changed. A file that names Study
    // otherwise changes neither Study's name for itself nor Kitchen's for it.
    let naming_study_otherwise = |from: &Mac| {
        let file = file_of(from);
        let changed = Connection::open(&file)
            .unwrap()
            .execute("UPDATE folder_copies SET name = 'Loft iMac' WHERE id = ?1", [&of_study])
            .unwrap();
        assert_eq!(changed, 1);
        file
    };
    join(&study, &naming_study_otherwise(&kitchen)).unwrap();
    join(&kitchen, &naming_study_otherwise(&study)).unwrap();
    assert_eq!(names(&study), both, "Study has Kitchen's name now, and its own as it was");
    assert_eq!(names(&kitchen), both);
}

#[test]
fn a_thing_may_be_stored_before_what_it_is_inside() {
    let (study, kitchen) = two_macs();
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0);
    // Things are stored in the order of their ids. Here the page's id comes
    // before its section's, and the subtask's before its task's.
    let (section, tools) = ("ffffffff-0000-4000-8000-000000000001", "00000000-0000-4000-8000-000000000001");
    let (ferry, pegs) = ("ffffffff-0000-4000-8000-000000000002", "00000000-0000-4000-8000-000000000002");
    let made = "2026-12-21T09:00:00.000Z";
    let connection = raw(&study);
    connection
        .execute(
            "INSERT INTO notes (id, kind, parent_id, title, position, created_at, updated_at)
             VALUES (?1, 'section', ?3, 'Shed', 7, ?4, ?4), (?2, 'page', ?1, 'Tools', 0, ?4, ?4)",
            params![section, tools, trip.parent_id, made],
        )
        .unwrap();
    connection
        .execute(
            "INSERT INTO tasks (id, todo_list_id, parent_task_id, column_id, title, position, created_at, updated_at)
             VALUES (?1, ?3, NULL, ?4, 'Book the ferry', 0, ?5, ?5), (?2, ?3, ?1, NULL, 'Count the pegs', 0, ?5, ?5)",
            params![ferry, pegs, trip.id, column.id, made],
        )
        .unwrap();
    drop(connection);

    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 8, "the list, three columns, and the four made here: {report:?}");
    let page = kitchen.store.get_note(tools).unwrap().expect("Kitchen has the page");
    assert_eq!(page.parent_id.as_deref(), Some(section));
    let subtask = kitchen.store.get_task(pegs).unwrap().expect("Kitchen has the subtask");
    assert_eq!(subtask.parent_task_id.as_deref(), Some(ferry));
    same(&study, &kitchen);
}

#[test]
fn taking_something_in_is_not_itself_a_change() {
    let (study, kitchen) = two_macs();
    // One of every kind of thing, and of every kind of note.
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    note(&study.store, NoteKind::Page, "Tools", Some(&shed));
    page(&study.store, "Garden plan", "Beans by the wall");
    note(&study.store, NoteKind::Notebook, "Allotment", None);
    note(&study.store, NoteKind::Whiteboard, "Trip board", None);
    note(&study.store, NoteKind::MindMap, "Trip map", None);
    pdf(&study.store, "Ferry timetable.pdf", "Morning sailing 07:40");
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0);
    let ferry = card(&study.store, &trip, &column.id, "Book the ferry");
    study.store.create_comment(&ferry.id, "Sails at nine").unwrap();

    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 13, "eight notes, three columns, a task and a comment: {report:?}");
    assert!(!report.ahead);
    assert!(!kitchen.store.folder_stamp(kitchen.device.clone()).unwrap(), "what was taken is counted by no stamp");
    let back = give(&kitchen, &study);
    assert_eq!((back.taken, back.ahead), (0, false), "{back:?}");
    same(&study, &kitchen);
}

#[test]
fn the_same_file_twice_and_an_older_file_after_a_newer_change_nothing() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    let older = file_of(&study);
    study.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    let newer = file_of(&study);

    let first = join(&kitchen, &newer).unwrap();
    assert_eq!(first.taken, 1);
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    let stored_at = revision(&kitchen, &garden.id);

    // The older file, arriving late: Kitchen has seen newer, and says so.
    let late = join(&kitchen, &older).unwrap();
    assert_eq!((late.taken, late.ahead), (0, true), "{late:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");

    // The newer one again.
    let again = join(&kitchen, &newer).unwrap();
    assert_eq!((again.taken, again.ahead), (0, false), "{again:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    assert_eq!(revision(&kitchen, &garden.id), stored_at, "nothing was stored a second time");
    same(&study, &kitchen);
}

#[test]
fn an_open_window_hears_of_it() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0);
    card(&study.store, &trip, &column.id, "Book the ferry");
    let window = Arc::new(Window::default());
    kitchen.store.subscribe(window.clone());

    give(&study, &kitchen);

    let batches = window.heard();
    assert_eq!(batches.len(), 1, "one join is one batch: {batches:?}");
    let [Change::NotesChanged { ids }, document, board] = batches[0].as_slice() else {
        panic!("unexpected {batches:?}")
    };
    let mut expected = vec![garden.id.clone(), trip.id.clone()];
    expected.sort();
    let mut ids = ids.clone();
    ids.sort();
    assert_eq!(ids, expected);
    assert_eq!(*document, Change::DocumentChanged { note_id: garden.id.clone(), revision: 1, origin: None });
    assert_eq!(*board, Change::BoardChanged { todo_list_id: trip.id.clone() });

    // A join that takes nothing in says nothing.
    give(&study, &kitchen);
    assert!(window.heard().is_empty());
}

#[test]
fn a_file_of_another_library_is_refused() {
    let (study, kitchen) = two_macs();
    page(&study.store, "Garden plan", "Beans by the wall");
    let loft = mac(LOFT);
    page(&loft.store, "Loft plan", "Boxes under the eaves");

    // A library that has no id yet is no library a file can belong to.
    let unbegun = database(&loft);
    let refused = join(&loft, &file_of(&study));
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(database(&loft), unbegun);

    // And a file with another library's id is not this library's.
    let other = file_of(&loft);
    let before = database(&kitchen);
    let refused = join(&kitchen, &other);
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");
}

#[test]
fn a_file_that_is_not_good_is_refused() {
    let (study, kitchen) = two_macs();
    page(&study.store, "Garden plan", "Beans by the wall");
    let good = file_of(&study);
    let bytes = std::fs::read(&good).unwrap();
    let place = tempfile::tempdir().unwrap();
    let at = |name: &str| place.path().join(name);

    let empty = at("empty.heracles");
    std::fs::write(&empty, b"").unwrap();
    let half = at("half.heracles");
    std::fs::write(&half, &bytes[..bytes.len() / 2]).unwrap();
    let text = at("text.heracles");
    std::fs::write(&text, "A shopping list: eggs, flour, apples.\n".repeat(200)).unwrap();
    let other = at("other.heracles");
    {
        let connection = Connection::open(&other).unwrap();
        connection.execute_batch("CREATE TABLE birds (name TEXT); INSERT INTO birds VALUES ('wren');").unwrap();
    }
    let newer = at("newer.heracles");
    std::fs::copy(&good, &newer).unwrap();
    Connection::open(&newer).unwrap().pragma_update(None, "user_version", 7).unwrap();

    let before = database(&kitchen);
    for file in [&empty, &half, &text, &other, &newer] {
        let refused = join(&kitchen, file);
        assert!(matches!(refused, Err(CoreError::Invalid(_))), "{}: {refused:?}", file.display());
        assert_eq!(database(&kitchen), before, "{}", file.display());
    }
    // And a file that is not there at all.
    let nothing = at("nothing.heracles");
    let refused = kitchen.store.folder_join(nothing.to_string_lossy().into_owned(), kitchen.device.clone());
    assert!(matches!(refused, Err(CoreError::Invalid(_))), "{refused:?}");
    assert!(!nothing.exists(), "a join made nothing");
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");
}

#[test]
fn a_thing_the_file_does_not_account_for_is_left_for_the_next_file() {
    let (study, kitchen) = two_macs();
    let compost = page(&study.store, "Compost", "Turn it in March");
    give(&study, &kitchen);
    let uncounted = page(&study.store, "Seed list", "Runner beans");
    let miscounted = note(&study.store, NoteKind::Section, "Shed", None);
    let inside = note(&study.store, NoteKind::Page, "Tools", Some(&miscounted));
    let garbled = page(&study.store, "Frost dates", "The last frost is in May");
    let sound = page(&study.store, "Garden plan", "Beans by the wall");
    let whole = file_of(&study);
    let altered = copy_of(&study, &whole);
    let phantom = "5b0c1f0e-7d1a-4c56-9b1e-3f2a6d8c9e10";
    {
        let connection = Connection::open(&altered).unwrap();
        // A thing with no row.
        let changed = connection.execute("DELETE FROM folder_things WHERE id = ?1", [&uncounted.id]).unwrap();
        assert_eq!(changed, 1);
        // A thing that does not hash to its row, with a page inside it.
        let changed = connection
            .execute("UPDATE folder_things SET says_hash = ?2 WHERE id = ?1", params![miscounted.id, "0".repeat(64)])
            .unwrap();
        assert_eq!(changed, 1);
        // A row whose counts are not counts.
        let changed =
            connection.execute("UPDATE folder_things SET says_counts = '[1]' WHERE id = ?1", [&garbled.id]).unwrap();
        assert_eq!(changed, 1);
        // A row with neither a thing nor a gone mark.
        let changed = connection
            .execute(
                "INSERT INTO folder_things (kind, id, gone, says_counts, says_hash, says_at,
                                            sits_counts, sits_hash, sits_at)
                 SELECT kind, ?2, 0, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at
                 FROM folder_things WHERE id = ?1",
                params![sound.id, phantom],
            )
            .unwrap();
        assert_eq!(changed, 1);
        // And a row like it for a page Kitchen has: the row stays, and the
        // page goes with all that is its own.
        connection.pragma_update(None, "foreign_keys", true).unwrap();
        let changed = connection.execute("DELETE FROM notes WHERE id = ?1", [&compost.id]).unwrap();
        assert_eq!(changed, 1);
    }

    let report = join(&kitchen, &altered).unwrap();

    assert_eq!(report.taken, 1, "only what the file accounts for: {report:?}");
    assert_eq!(text_of(&kitchen.store, &sound.id), "Beans by the wall");
    let left = [&uncounted.id, &miscounted.id, &inside.id, &garbled.id];
    for id in left {
        assert_eq!(kitchen.store.get_note(id).unwrap(), None, "{id} is not taken");
    }
    assert_eq!(recorded(&kitchen, &[&uncounted.id, &miscounted.id, &inside.id, &garbled.id, phantom]), 0);
    assert_eq!(report.left, 6, "those four, the row with nothing behind it, and the page with only a row: {report:?}");
    // A row with no page behind it is the file contradicting itself, and
    // the file counts as not having the page. Kitchen keeps its own, and
    // holds what the file does not.
    assert_eq!(text_of(&kitchen.store, &compost.id), "Turn it in March");
    assert!(report.ahead, "{report:?}");

    // The next file accounts for them all, and they are taken from it.
    let next = join(&kitchen, &whole).unwrap();
    assert_eq!((next.taken, next.left, next.ahead), (4, 0, false), "{next:?}");
    assert_eq!(recorded(&kitchen, &[phantom]), 0);
    same(&study, &kitchen);
}

#[test]
fn a_thing_that_cannot_be_taken_does_not_make_the_mac_that_left_it_ahead() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    give(&study, &kitchen);
    study.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    let whole = file_of(&study);
    let altered = copy_of(&study, &whole);
    {
        let connection = Connection::open(&altered).unwrap();
        let changed = connection
            .execute("UPDATE folder_things SET says_hash = ?2 WHERE id = ?1", params![garden.id, "0".repeat(64)])
            .unwrap();
        assert_eq!(changed, 1);
    }

    // The file has seen more of the page than Kitchen has, and Kitchen
    // cannot take it. Kitchen has nothing of its own to give in its place,
    // so it is not ahead, however often the file comes.
    for _ in 0..2 {
        let report = join(&kitchen, &altered).unwrap();
        assert_eq!((report.taken, report.left, report.ahead), (0, 1, false), "{report:?}");
        assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall");
    }

    // A file Kitchen made now would give Study nothing. Study is ahead of
    // it by its own edit, as it was before, and by nothing else.
    let back = give(&kitchen, &study);
    assert_eq!(back.taken, 0, "{back:?}");
    assert!(back.ahead, "Study holds the edit, which Kitchen's file lacks: {back:?}");
    assert_eq!(text_of(&study.store, &garden.id), "Peas by the wall");

    // Study's true file accounts for the page, and Kitchen takes it.
    let next = join(&kitchen, &whole).unwrap();
    assert_eq!((next.taken, next.left, next.ahead), (1, 0, false), "{next:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    same(&study, &kitchen);
}

#[test]
fn a_document_that_cannot_be_read_is_left_for_the_next_file() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    give(&study, &kitchen);
    let seeds = page(&study.store, "Seed list", "Runner beans");
    let shed = page(&study.store, "Shed", "Twine and canes");
    // What no version of the app stores: half a document, put there by SQL,
    // in a page Kitchen has and in one it has never heard of.
    for id in [&garden.id, &seeds.id] {
        raw(&study)
            .execute(
                "UPDATE documents SET content = '{\"type\":\"doc\",\"content\":[', revision = revision + 1
                 WHERE note_id = ?1",
                [id],
            )
            .unwrap();
    }

    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 1, "the page that can be read, and it alone: {report:?}");
    assert_eq!(report.left, 2, "the two whose documents cannot be read: {report:?}");
    assert_eq!(text_of(&kitchen.store, &shed.id), "Twine and canes");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Beans by the wall", "Kitchen keeps what it had");
    assert!(!report.ahead, "what Kitchen could not take is the file's to give again, not Kitchen's: {report:?}");
    assert_eq!(kitchen.store.get_note(&seeds.id).unwrap(), None);
    assert_eq!(recorded(&kitchen, &[&seeds.id]), 0);

    // Put right on Study, both are taken from its next file.
    study.store.save_document(&garden.id, &paragraph("Peas by the wall"), None).unwrap();
    study.store.save_document(&seeds.id, &paragraph("Runner beans"), None).unwrap();
    let next = give(&study, &kitchen);
    assert_eq!((next.taken, next.left), (2, 0), "{next:?}");
    assert_eq!(text_of(&kitchen.store, &garden.id), "Peas by the wall");
    assert_eq!(text_of(&kitchen.store, &seeds.id), "Runner beans");
    same(&study, &kitchen);
}

#[test]
fn a_join_that_would_break_a_rule_of_the_database_fails_and_changes_nothing() {
    let (study, kitchen) = two_macs();
    let shed = note(&study.store, NoteKind::Section, "Shed", None);
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    settle(&[&study, &kitchen]);
    // Kitchen puts the page in the section. A file that says the page has
    // become a notebook, which sits in nothing, cannot be stored beside
    // that: the page would be a notebook inside a section.
    kitchen.store.move_note(&garden.id, Some(&shed.id), None).unwrap();
    let file = file_of(&study);
    {
        let connection = Connection::open(&file).unwrap();
        connection.execute("UPDATE notes SET kind = 'notebook', parent_id = NULL WHERE id = ?1", [&garden.id]).unwrap();
        let held = things(&connection).unwrap();
        let thing = held.iter().find(|thing| thing.id == garden.id).unwrap();
        let counts = format!(r#"{{"{}":2}}"#, copy_id(&study));
        let changed = connection
            .execute(
                "UPDATE folder_things SET says_counts = ?2, says_hash = ?3, sits_hash = ?4 WHERE id = ?1",
                params![garden.id, counts, thing.says, thing.sits],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }
    let window = Arc::new(Window::default());
    kitchen.store.subscribe(window.clone());
    let before = database(&kitchen);

    let refused = join(&kitchen, &file);

    let Err(CoreError::Join(why)) = &refused else { panic!("unexpected {refused:?}") };
    assert!(!why.is_empty());
    assert!(refused.unwrap_err().to_string().starts_with("the folder's library could not be joined: "));
    assert_eq!(database(&kitchen), before, "Kitchen's database is byte for byte what it was");
    assert!(window.heard().is_empty());
    let kept = kitchen.store.get_note(&garden.id).unwrap().unwrap();
    assert_eq!((kept.kind, kept.parent_id.as_deref()), (NoteKind::Page, Some(shed.id.as_str())));
}

#[test]
fn the_github_board_does_not_travel() {
    let (study, kitchen) = two_macs();
    let board = board_with(&study.store, &[ALMANAC]);
    first_look(&study.store, &ALMANAC, &[Issue::open(1).titled("Beans need staking")], &[]);
    let issue = support::card(&study.store, &ALMANAC, 1).expect("Study's board has the card");
    let garden = page(&study.store, "Garden plan", "Beans by the wall");

    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 1, "the page, and nothing of the board: {report:?}");
    assert_eq!(kitchen.store.github_board().unwrap(), None);
    assert_eq!(kitchen.store.get_note(&board.id).unwrap(), None);
    assert_eq!(kitchen.store.get_task(&issue.id).unwrap(), None);
    assert!(kitchen.store.list_columns(&board.id).unwrap().is_empty());
    assert!(kitchen.store.github_cards().unwrap().is_empty());
    same(&study, &kitchen);

    // Kitchen's own board, made after, is its own.
    let own = board_with(&kitchen.store, &[TIDEPOOL]);
    first_look(&kitchen.store, &TIDEPOOL, &[Issue::open(2).titled("Tide tables are a day out")], &[]);
    let whole_board = |mac: &Mac, id: &str| {
        (
            mac.store.github_board().unwrap(),
            mac.store.list_columns(id).unwrap(),
            mac.store.list_tasks(id).unwrap(),
            mac.store.github_cards().unwrap(),
            mac.store.github_repos().unwrap(),
        )
    };
    let before = whole_board(&kitchen, &own.id);
    assert_eq!(before.3.len(), 1, "Kitchen's board has its card");
    study.store.rename_note(&garden.id, "Allotment plan").unwrap();

    let report = give(&study, &kitchen);

    assert_eq!(report.taken, 1, "{report:?}");
    assert!(!report.ahead, "a board is not something a file lacks");
    assert_eq!(whole_board(&kitchen, &own.id), before);

    // And it does not travel the other way.
    let theirs = whole_board(&study, &board.id);
    let back = give(&kitchen, &study);
    assert_eq!(back.taken, 0, "{back:?}");
    assert_eq!(study.store.get_note(&own.id).unwrap(), None);
    assert_eq!(whole_board(&study, &board.id), theirs);
    same(&study, &kitchen);
}

#[test]
fn times_of_last_change_end_the_same() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    let shed = page(&study.store, "Shed", "Twine and canes");
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0);
    let ferry = card(&study.store, &trip, &column.id, "Book the ferry");
    settle(&[&study, &kitchen]);
    let set = |mac: &Mac, table: &str, id: &str, time: &str| set_time(mac, table, "updated_at", id, time);
    let time = |mac: &Mac, table: &str, id: &str| time_of(mac, table, "updated_at", id);

    // The page is changed on both Macs, in different parts, Kitchen last.
    study.store.rename_note(&garden.id, "Allotment plan").unwrap();
    set(&study, "notes", &garden.id, "2026-12-22T09:00:00.000Z");
    kitchen.store.set_note_favorited(&garden.id, true).unwrap();
    set(&kitchen, "notes", &garden.id, "2026-12-22T10:00:00.000Z");
    // Two things whose times moved with nothing else: one later on Kitchen,
    // one later on Study.
    set(&study, "notes", &shed.id, "2026-12-22T08:00:00.000Z");
    set(&kitchen, "notes", &shed.id, "2026-12-22T11:00:00.000Z");
    set(&study, "tasks", &ferry.id, "2026-12-22T12:00:00.000Z");
    set(&kitchen, "tasks", &ferry.id, "2026-12-22T07:00:00.000Z");

    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(time(mac, "notes", &garden.id), "2026-12-22T10:00:00.000Z", "{name}");
        assert_eq!(time(mac, "notes", &shed.id), "2026-12-22T11:00:00.000Z", "{name}");
        assert_eq!(time(mac, "tasks", &ferry.id), "2026-12-22T12:00:00.000Z", "{name}");
        let note = mac.store.get_note(&garden.id).unwrap().unwrap();
        assert_eq!((note.title.as_str(), note.favorited), ("Allotment plan", true), "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn times_of_creation_end_the_same() {
    let (study, kitchen) = two_macs();
    let garden = page(&study.store, "Garden plan", "Beans by the wall");
    let shed = page(&study.store, "Shed", "Twine and canes");
    let trip = note(&study.store, NoteKind::TodoList, "Trip", None);
    let column = study.store.list_columns(&trip.id).unwrap().remove(0);
    let ferry = card(&study.store, &trip, &column.id, "Book the ferry");
    settle(&[&study, &kitchen]);
    let set = |mac: &Mac, table: &str, id: &str, time: &str| set_time(mac, table, "created_at", id, time);
    let time = |mac: &Mac, table: &str, id: &str| time_of(mac, table, "created_at", id);

    // Each Mac has its own time for when a thing was made, as two Macs
    // have that each made the same thing. The earlier is Study's for the
    // page and the task, and Kitchen's for the other page.
    set(&study, "notes", &garden.id, "2026-12-01T09:00:00.000Z");
    set(&kitchen, "notes", &garden.id, "2026-12-02T09:00:00.000Z");
    set(&study, "notes", &shed.id, "2026-12-04T09:00:00.000Z");
    set(&kitchen, "notes", &shed.id, "2026-12-03T09:00:00.000Z");
    set(&study, "tasks", &ferry.id, "2026-12-05T09:00:00.000Z");
    set(&kitchen, "tasks", &ferry.id, "2026-12-06T09:00:00.000Z");
    // A thing taken for the first time comes with the file's time.
    let seeds = page(&study.store, "Seed list", "Runner beans");
    set(&study, "notes", &seeds.id, "2026-12-07T09:00:00.000Z");

    settle(&[&study, &kitchen]);

    for mac in [&study, &kitchen] {
        let name = &mac.device.name;
        assert_eq!(time(mac, "notes", &garden.id), "2026-12-01T09:00:00.000Z", "{name}");
        assert_eq!(time(mac, "notes", &shed.id), "2026-12-03T09:00:00.000Z", "{name}");
        assert_eq!(time(mac, "tasks", &ferry.id), "2026-12-05T09:00:00.000Z", "{name}");
        assert_eq!(time(mac, "notes", &seeds.id), "2026-12-07T09:00:00.000Z", "{name}");
    }
    same(&study, &kitchen);
}

#[test]
fn a_pdf_whose_file_is_named_by_what_is_not_a_hash_is_left() {
    let (study, kitchen) = two_macs();
    let timetable = pdf(&study.store, "Ferry timetable.pdf", "Morning sailing 07:40");
    // A file in which the PDF names its file by what is not a hash, and
    // whose record agrees with it. No way of using the app makes one.
    let file = file_of(&study);
    {
        let connection = Connection::open(&file).unwrap();
        let hash = study.store.note_file(&timetable.id).unwrap().unwrap().hash;
        let odd = "ab/../../timetable";
        connection.execute_batch("PRAGMA foreign_keys = OFF").unwrap();
        connection.execute("UPDATE files SET hash = ?2 WHERE hash = ?1", params![hash, odd]).unwrap();
        connection.execute("UPDATE note_files SET hash = ?2 WHERE hash = ?1", params![hash, odd]).unwrap();
        let held = things(&connection).unwrap();
        let thing = held.iter().find(|thing| thing.id == timetable.id).unwrap();
        let changed = connection
            .execute(
                "UPDATE folder_things SET says_hash = ?2, sits_hash = ?3 WHERE id = ?1",
                params![timetable.id, thing.says, thing.sits],
            )
            .unwrap();
        assert_eq!(changed, 1);
    }

    join(&kitchen, &file).unwrap();

    assert_eq!(kitchen.store.get_note(&timetable.id).unwrap(), None, "it is left for another file");
    let named: i64 = raw(&kitchen).query_row("SELECT count(*) FROM note_files", [], |row| row.get(0)).unwrap();
    assert_eq!(named, 0);
}
