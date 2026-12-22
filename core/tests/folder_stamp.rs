//! A library kept in a folder: noticing changes.

mod support;

use heracles_core::store::folder_internals::{Counts, Kind, things};
use heracles_core::{Change, ChangeObserver, NewNote, NewTask, Note, NoteKind, Store, Task, TaskPatch};
use std::sync::{Arc, Mutex};
use support::folder::{Mac, STUDY, mac, page, raw};

/// One row of `folder_things`: gone, says counts, says hash, says time,
/// sits counts, sits hash, sits time.
type Row = (bool, String, Option<String>, String, String, Option<String>, String);

fn row(mac: &Mac, kind: Kind, id: &str) -> Row {
    raw(mac)
        .query_row(
            "SELECT gone, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at
             FROM folder_things WHERE kind = ?1 AND id = ?2",
            [kind.as_str(), id],
            |row| {
                Ok((
                    row.get::<_, i64>(0)? == 1,
                    row.get(1)?,
                    row.get(2)?,
                    row.get(3)?,
                    row.get(4)?,
                    row.get(5)?,
                    row.get(6)?,
                ))
            },
        )
        .unwrap_or_else(|error| panic!("{kind:?} {id} has a row: {error}"))
}

/// Every row of `folder_things`, in order.
fn rows(mac: &Mac) -> Vec<(String, String, Row)> {
    let connection = raw(mac);
    let mut statement = connection
        .prepare(
            "SELECT kind, id, gone, says_counts, says_hash, says_at, sits_counts, sits_hash, sits_at
             FROM folder_things ORDER BY kind, id",
        )
        .unwrap();
    statement
        .query_map([], |row| {
            Ok((
                row.get(0)?,
                row.get(1)?,
                (
                    row.get::<_, i64>(2)? == 1,
                    row.get(3)?,
                    row.get(4)?,
                    row.get(5)?,
                    row.get(6)?,
                    row.get(7)?,
                    row.get(8)?,
                ),
            ))
        })
        .unwrap()
        .collect::<rusqlite::Result<Vec<_>>>()
        .unwrap()
}

fn copy(mac: &Mac) -> String {
    mac.store.folder_copy_id(mac.device.clone()).unwrap()
}

fn stamp(mac: &Mac) -> bool {
    mac.store.folder_stamp(mac.device.clone()).unwrap()
}

/// The count of the working copy `copy` in counts as stored.
fn count(json: &str, copy: &str) -> u64 {
    Counts::parse(json).unwrap().of(copy)
}

fn counts_of_one(copy: &str, count: u64) -> String {
    format!(r#"{{"{copy}":{count}}}"#)
}

/// A time as the store writes it, for now.
fn now() -> String {
    let time = time::OffsetDateTime::now_utc();
    format!(
        "{:04}-{:02}-{:02}T{:02}:{:02}:{:02}.{:03}Z",
        time.year(),
        u8::from(time.month()),
        time.day(),
        time.hour(),
        time.minute(),
        time.second(),
        time.millisecond()
    )
}

fn notebook(store: &Store) -> Note {
    store.list_notes().unwrap().into_iter().find(|note| note.kind == NoteKind::Notebook).unwrap()
}

fn section(store: &Store, title: &str) -> Note {
    store
        .create_note(NewNote { kind: Some(NoteKind::Section), title: Some(title.to_string()), ..NewNote::default() })
        .unwrap()
}

fn page_in(store: &Store, parent: &Note, title: &str) -> Note {
    store
        .create_note(NewNote {
            parent_id: Some(parent.id.clone()),
            title: Some(title.to_string()),
            ..NewNote::default()
        })
        .unwrap()
}

fn list(store: &Store, title: &str) -> Note {
    store
        .create_note(NewNote { kind: Some(NoteKind::TodoList), title: Some(title.to_string()), ..NewNote::default() })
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

/// A document of one paragraph of `text`.
fn paragraph(text: &str) -> String {
    serde_json::json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": text}]}
    ]})
    .to_string()
}

#[test]
fn the_first_stamp_counts_everything_once() {
    let mac = mac(STUDY);
    let notebook = notebook(&mac.store);
    let page = page(&mac.store, "Packing list", "Socks");
    let list = list(&mac.store, "Garden");
    let column = mac.store.list_columns(&list.id).unwrap().remove(0);
    let task = card(&mac.store, &list, &column.id, "Plant the beans");
    let comment = mac.store.create_comment(&task.id, "The south bed gets the sun.").unwrap();

    assert!(stamp(&mac), "the first stamp counts");
    let copy = copy(&mac);
    let one = counts_of_one(&copy, 1);
    for (kind, id) in [
        (Kind::Note, &notebook.id),
        (Kind::Note, &page.id),
        (Kind::Note, &list.id),
        (Kind::Column, &column.id),
        (Kind::Task, &task.id),
    ] {
        let (gone, says_counts, says_hash, _, sits_counts, sits_hash, _) = row(&mac, kind, id);
        assert!(!gone);
        assert_eq!(says_counts, one, "{kind:?} says");
        assert_eq!(sits_counts, one, "{kind:?} sits");
        assert!(says_hash.is_some() && sits_hash.is_some());
    }
    let (_, says_counts, _, _, sits_counts, sits_hash, _) = row(&mac, Kind::Comment, &comment.id);
    assert_eq!(says_counts, one);
    assert_eq!(sits_counts, "{}");
    assert_eq!(sits_hash.as_deref(), Some(""));

    let all = things(&raw(&mac)).unwrap();
    assert_eq!(rows(&mac).len(), all.len(), "every thing has a row, and nothing else does");
    for thing in &all {
        let (_, _, says_hash, _, _, sits_hash, _) = row(&mac, thing.kind, &thing.id);
        assert_eq!(says_hash.as_deref(), Some(thing.says.as_str()));
        assert_eq!(sits_hash.as_deref(), Some(thing.sits.as_str()));
    }
}

#[test]
fn a_second_stamp_with_nothing_changed_counts_nothing() {
    let mac = mac(STUDY);
    page(&mac.store, "Packing list", "Socks");
    let list = list(&mac.store, "Garden");
    let column = mac.store.list_columns(&list.id).unwrap().remove(0);
    let task = card(&mac.store, &list, &column.id, "Plant the beans");
    mac.store.create_comment(&task.id, "The south bed gets the sun.").unwrap();

    assert!(stamp(&mac));
    let before = rows(&mac);
    assert!(!stamp(&mac), "nothing changed, so nothing is counted");
    assert_eq!(rows(&mac), before);
}

#[derive(Debug, Clone, Copy, PartialEq)]
enum Part {
    Says,
    Sits,
}

/// A way of changing the library, and the things whose `part` it should
/// count once, leaving their other part alone.
struct Case {
    what: &'static str,
    change: Box<dyn Fn(&Store)>,
    part: Part,
    counted: Vec<(Kind, String)>,
}

fn case(what: &'static str, change: impl Fn(&Store) + 'static, part: Part, counted: &[(Kind, &str)]) -> Case {
    Case {
        what,
        change: Box::new(change),
        part,
        counted: counted.iter().map(|(kind, id)| (*kind, id.to_string())).collect(),
    }
}

#[test]
fn each_way_of_changing_a_note_is_noticed_in_its_part() {
    let mac = mac(STUDY);
    let shelf = section(&mac.store, "Shelf");
    let first = page_in(&mac.store, &shelf, "First");
    let second = page_in(&mac.store, &shelf, "Second");
    let third = page_in(&mac.store, &shelf, "Third");
    let list = list(&mac.store, "Garden");
    let columns = mac.store.list_columns(&list.id).unwrap();
    let (todo, doing) = (columns[0].id.clone(), columns[1].id.clone());
    let task = card(&mac.store, &list, &todo, "Plant the beans");
    let comment = mac.store.create_comment(&task.id, "The south bed gets the sun.").unwrap();
    stamp(&mac);
    let copy = copy(&mac);

    let (first_id, second_id, third_id) = (first.id.clone(), second.id.clone(), third.id.clone());
    let (shelf_id, list_id, task_id, comment_id) =
        (shelf.id.clone(), list.id.clone(), task.id.clone(), comment.id.clone());
    let (todo_id, doing_id) = (todo.clone(), doing.clone());
    let cases = vec![
        case(
            "a rename",
            {
                let id = first_id.clone();
                move |store| {
                    store.rename_note(&id, "Packing for the coast").unwrap();
                }
            },
            Part::Says,
            &[(Kind::Note, &first_id)],
        ),
        case(
            "a new icon",
            {
                let id = first_id.clone();
                move |store| {
                    store.set_note_icon(&id, Some("🧦")).unwrap();
                }
            },
            Part::Says,
            &[(Kind::Note, &first_id)],
        ),
        case(
            "a saved document",
            {
                let id = second_id.clone();
                move |store| {
                    store.save_document(&id, &paragraph("Boots"), None).unwrap();
                }
            },
            Part::Says,
            &[(Kind::Note, &second_id)],
        ),
        // Moved to the front, the third renumbers the two before it.
        case(
            "a move",
            {
                let (id, shelf, before) = (third_id.clone(), shelf_id.clone(), first_id.clone());
                move |store| {
                    store.move_note(&id, Some(&shelf), Some(&before)).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Note, &third_id), (Kind::Note, &first_id), (Kind::Note, &second_id)],
        ),
        case(
            "a favourite",
            {
                let id = first_id.clone();
                move |store| {
                    store.set_note_favorited(&id, true).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Note, &first_id)],
        ),
        case(
            "an archive",
            {
                let id = second_id.clone();
                move |store| {
                    store.set_note_archived(&id, true).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Note, &second_id)],
        ),
        case(
            "the trash",
            {
                let id = shelf_id.clone();
                move |store| {
                    store.trash_note(&id).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Note, &shelf_id), (Kind::Note, &first_id), (Kind::Note, &second_id), (Kind::Note, &third_id)],
        ),
        case(
            "a restore",
            {
                let id = shelf_id.clone();
                move |store| {
                    store.restore_note(&id).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Note, &shelf_id), (Kind::Note, &first_id), (Kind::Note, &second_id), (Kind::Note, &third_id)],
        ),
        case(
            "a task's new title",
            {
                let id = task_id.clone();
                move |store| {
                    store
                        .update_task(
                            &id,
                            TaskPatch { title: Some("Plant the peas".to_string()), ..TaskPatch::default() },
                        )
                        .unwrap();
                }
            },
            Part::Says,
            &[(Kind::Task, &task_id)],
        ),
        case(
            "a task moved",
            {
                let (id, column) = (task_id.clone(), doing_id.clone());
                move |store| {
                    store.move_task(&id, Some(&column), None, None).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Task, &task_id)],
        ),
        case(
            "a column renamed",
            {
                let id = todo_id.clone();
                move |store| {
                    store.rename_column(&id, "Someday").unwrap();
                }
            },
            Part::Says,
            &[(Kind::Column, &todo_id)],
        ),
        case(
            "columns reordered",
            {
                let (list, first, second) = (list_id.clone(), doing_id.clone(), todo_id.clone());
                move |store| {
                    store.reorder_columns(&list, &[first.clone(), second.clone()]).unwrap();
                }
            },
            Part::Sits,
            &[(Kind::Column, &todo_id), (Kind::Column, &doing_id)],
        ),
        case(
            "a comment edited",
            {
                let id = comment_id.clone();
                move |store| {
                    store.update_comment(&id, "The north bed is shaded.").unwrap();
                }
            },
            Part::Says,
            &[(Kind::Comment, &comment_id)],
        ),
    ];

    for case in cases {
        let before: Vec<Row> = case.counted.iter().map(|(kind, id)| row(&mac, *kind, id)).collect();
        (case.change)(&mac.store);
        assert!(stamp(&mac), "{} is counted", case.what);
        for ((kind, id), before) in case.counted.iter().zip(before) {
            let after = row(&mac, *kind, id);
            let (counted_before, counted_after, kept_before, kept_after) = match case.part {
                Part::Says => (&before.1, &after.1, &before.4, &after.4),
                Part::Sits => (&before.4, &after.4, &before.1, &after.1),
            };
            assert_eq!(
                count(counted_after, &copy),
                count(counted_before, &copy) + 1,
                "{}: the {:?} of {kind:?} {id} goes up by one",
                case.what,
                case.part
            );
            assert_eq!(kept_after, kept_before, "{}: the other part of {kind:?} {id} is not counted", case.what);
        }
    }
}

#[test]
fn a_change_made_twice_between_stamps_is_counted_once() {
    let mac = mac(STUDY);
    let page = page(&mac.store, "Packing list", "Socks");
    stamp(&mac);
    mac.store.rename_note(&page.id, "Packing for the coast").unwrap();
    mac.store.rename_note(&page.id, "Packing for the hills").unwrap();
    assert!(stamp(&mac));
    assert_eq!(row(&mac, Kind::Note, &page.id).1, counts_of_one(&copy(&mac), 2));
}

#[test]
fn deleting_a_note_marks_it_and_everything_in_it_gone() {
    let mac = mac(STUDY);
    let shelf = section(&mac.store, "Shelf");
    let first = page_in(&mac.store, &shelf, "First");
    let second = page_in(&mac.store, &shelf, "Second");
    stamp(&mac);
    let copy = copy(&mac);

    mac.store.delete_note(&shelf.id).unwrap();
    assert!(stamp(&mac));
    for id in [&shelf.id, &first.id, &second.id] {
        let (gone, says_counts, says_hash, _, sits_counts, sits_hash, _) = row(&mac, Kind::Note, id);
        assert!(gone, "{id} is gone");
        assert_eq!(says_hash, None);
        assert_eq!(sits_hash, None);
        assert_eq!(says_counts, counts_of_one(&copy, 2));
        assert_eq!(sits_counts, counts_of_one(&copy, 1));
    }
    let before = rows(&mac);
    assert!(!stamp(&mac), "what is gone and stays gone is left alone");
    assert_eq!(rows(&mac), before);

    let bin = section(&mac.store, "Bin");
    let old = page_in(&mac.store, &bin, "Old");
    stamp(&mac);
    mac.store.trash_note(&bin.id).unwrap();
    stamp(&mac);
    mac.store.empty_trash().unwrap();
    assert!(stamp(&mac));
    for id in [&bin.id, &old.id] {
        let (gone, says_counts, says_hash, _, _, sits_hash, _) = row(&mac, Kind::Note, id);
        assert!(gone, "{id} is gone");
        assert_eq!((says_hash, sits_hash), (None, None));
        assert_eq!(says_counts, counts_of_one(&copy, 2));
    }
}

#[test]
fn deleting_a_list_marks_its_columns_tasks_and_comments_gone() {
    let mac = mac(STUDY);
    let list = list(&mac.store, "Garden");
    let columns = mac.store.list_columns(&list.id).unwrap();
    let task = card(&mac.store, &list, &columns[0].id, "Plant the beans");
    let step = subtask(&mac.store, &list, &task, "Buy canes");
    let comment = mac.store.create_comment(&step.id, "The tall ones.").unwrap();
    stamp(&mac);
    let copy = copy(&mac);

    mac.store.delete_note(&list.id).unwrap();
    assert!(stamp(&mac));
    let mut doomed = vec![(Kind::Note, list.id.clone()), (Kind::Task, task.id.clone()), (Kind::Task, step.id.clone())];
    doomed.push((Kind::Comment, comment.id.clone()));
    doomed.extend(columns.iter().map(|column| (Kind::Column, column.id.clone())));
    for (kind, id) in doomed {
        let (gone, says_counts, says_hash, _, _, sits_hash, _) = row(&mac, kind, &id);
        assert!(gone, "{kind:?} {id} is gone");
        assert_eq!((says_hash, sits_hash), (None, None));
        assert_eq!(says_counts, counts_of_one(&copy, 2));
    }
}

#[test]
fn a_thing_brought_back_is_counted_as_saying_something_again() {
    let mac = mac(STUDY);
    let page = page(&mac.store, "Packing list", "Socks");
    stamp(&mac);
    let copy = copy(&mac);
    // What an undo would put back, row for row.
    let connection = raw(&mac);
    let saved: (i64, String, String) = connection
        .query_row("SELECT key, created_at, updated_at FROM notes WHERE id = ?1", [&page.id], |row| {
            Ok((row.get(0)?, row.get(1)?, row.get(2)?))
        })
        .unwrap();
    let (_, _, _, _, sits_counts_before, _, sits_at_before) = row(&mac, Kind::Note, &page.id);
    mac.store.delete_note(&page.id).unwrap();
    stamp(&mac);

    connection
        .execute(
            "INSERT INTO notes (key, id, kind, parent_id, title, position, created_at, updated_at)
             VALUES (?1, ?2, 'page', ?3, 'Packing list', ?4, ?5, ?6)",
            rusqlite::params![saved.0, page.id, page.parent_id, page.position, saved.1, saved.2],
        )
        .unwrap();
    assert!(stamp(&mac));
    let (gone, says_counts, says_hash, _, sits_counts, sits_hash, sits_at) = row(&mac, Kind::Note, &page.id);
    assert!(!gone, "it is back");
    assert_eq!(says_counts, counts_of_one(&copy, 3), "its return is a change to what it says");
    assert_eq!(sits_counts, sits_counts_before, "it is back where it sat, so where it sits is not counted");
    assert_eq!(sits_at, sits_at_before);
    assert_eq!(
        sits_hash,
        things(&raw(&mac)).unwrap().into_iter().find(|thing| thing.id == page.id).map(|thing| thing.sits)
    );
    assert!(says_hash.is_some());
}

#[test]
fn the_time_is_the_time_of_the_stamp() {
    let began = now();
    let mac = mac(STUDY);
    let page = page(&mac.store, "Packing list", "Socks");
    stamp(&mac);
    let (_, _, _, first_says_at, _, _, first_sits_at) = row(&mac, Kind::Note, &page.id);
    assert!(first_says_at >= began, "{first_says_at} is not before {began}");

    std::thread::sleep(std::time::Duration::from_millis(5));
    mac.store.rename_note(&page.id, "Packing for the coast").unwrap();
    stamp(&mac);
    let (_, _, _, says_at, _, _, sits_at) = row(&mac, Kind::Note, &page.id);
    assert!(says_at >= began);
    assert!(says_at > first_says_at, "{says_at} sorts after {first_says_at}");
    assert_eq!(sits_at, first_sits_at, "the part not changed keeps its time");

    mac.store.rename_note(&page.id, "Packing for the hills").unwrap();
    mac.store.folder_stamp_at(mac.device.clone(), "2031-04-05T06:07:08.000Z".to_string()).unwrap();
    assert_eq!(row(&mac, Kind::Note, &page.id).3, "2031-04-05T06:07:08.000Z", "a time given is the time used");
}

#[test]
fn siblings_sharing_a_position_are_given_their_own_once() {
    let mac = mac(STUDY);
    let notebook = notebook(&mac.store);
    let pages: Vec<Note> = ["b", "a", "c"].iter().map(|title| page_in(&mac.store, &notebook, title)).collect();
    let connection = raw(&mac);
    let all_at_zero = || {
        for page in &pages {
            connection.execute("UPDATE notes SET position = 0 WHERE id = ?1", [&page.id]).unwrap();
        }
    };
    let positions = || -> Vec<(String, i64)> {
        let mut statement =
            connection.prepare("SELECT title, position FROM notes WHERE parent_id = ?1 ORDER BY position").unwrap();
        statement
            .query_map([&notebook.id], |row| Ok((row.get(0)?, row.get(1)?)))
            .unwrap()
            .collect::<rusqlite::Result<Vec<_>>>()
            .unwrap()
    };

    all_at_zero();
    stamp(&mac);
    assert_eq!(positions(), vec![("a".to_string(), 0), ("b".to_string(), 1), ("c".to_string(), 2)]);
    let tidied: String =
        connection.query_row("SELECT value FROM folder_meta WHERE key = 'tidied'", [], |row| row.get(0)).unwrap();
    assert_eq!(tidied, "1");

    all_at_zero();
    stamp(&mac);
    assert!(positions().iter().all(|(_, position)| *position == 0), "a library is tidied once");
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
fn a_stamp_announces_nothing() {
    let mac = mac(STUDY);
    let first = page(&mac.store, "Packing list", "Socks");
    let twin = page(&mac.store, "Packing list", "Shoes");
    // Siblings sharing a position are renumbered by the first stamp, quietly.
    raw(&mac).execute("UPDATE notes SET position = 0 WHERE id IN (?1, ?2)", [&first.id, &twin.id]).unwrap();
    let recorder = Arc::new(Recorder::default());
    mac.store.subscribe(recorder.clone());

    assert!(stamp(&mac));
    mac.store.delete_note(&twin.id).unwrap();
    recorder.batches.lock().unwrap().clear();
    assert!(stamp(&mac));
    assert!(recorder.batches.lock().unwrap().is_empty(), "a stamp is no change of the library's");
}

#[test]
fn a_document_that_did_not_change_is_not_read_again() {
    let mac = mac(STUDY);
    let page = page(&mac.store, "Packing list", "Socks");
    stamp(&mac);
    let revision = mac.store.get_document(&page.id).unwrap().unwrap().revision;
    let seen = || -> Option<i64> {
        raw(&mac)
            .query_row("SELECT seen_revision FROM folder_things WHERE kind = 'note' AND id = ?1", [&page.id], |row| {
                row.get(0)
            })
            .unwrap()
    };
    assert_eq!(seen(), Some(revision));

    let saved = mac.store.save_document(&page.id, &paragraph("Boots"), None).unwrap();
    stamp(&mac);
    assert_eq!(seen(), Some(saved.revision));
    let before = row(&mac, Kind::Note, &page.id);

    // Changed behind the store's back, at the same revision: a document is
    // read only when its revision moved, so this goes unseen.
    raw(&mac)
        .execute("UPDATE documents SET content = ?2 WHERE note_id = ?1", [&page.id, &paragraph("Sandals")])
        .unwrap();
    assert!(!stamp(&mac), "the document was not read again");
    assert_eq!(row(&mac, Kind::Note, &page.id), before);

    // A rename with the same document is still noticed, and the hash is
    // the one worked out from everything stored.
    mac.store.rename_note(&page.id, "Packing for the coast").unwrap();
    assert!(stamp(&mac));
    let (_, says_counts, says_hash, ..) = row(&mac, Kind::Note, &page.id);
    assert_eq!(says_counts, counts_of_one(&copy(&mac), 3));
    let all = things(&raw(&mac)).unwrap();
    let thing = all.iter().find(|thing| thing.id == page.id).unwrap();
    assert_eq!(says_hash.as_deref(), Some(thing.says.as_str()));
}
