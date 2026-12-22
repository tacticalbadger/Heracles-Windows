//! A library kept in a folder: counts, and the parts of a thing.

mod support;

use heracles_core::store::folder_internals::{Counts, Kind, Order, Thing, hash, things};
use heracles_core::{NewNote, NewTask, NoteKind, PdfText, TaskPatch};
use sha2::{Digest, Sha256};
use support::folder::{STUDY, mac, page, raw};
use support::{ALMANAC, Issue, board_with, card, first_look};

fn counts(json: &str) -> Counts {
    Counts::parse(json).unwrap()
}

fn find<'a>(things: &'a [Thing], kind: Kind, id: &str) -> &'a Thing {
    things
        .iter()
        .find(|thing| thing.kind == kind && thing.id == id)
        .unwrap_or_else(|| panic!("{kind:?} {id} is a thing"))
}

/// The thing as `things` reads it from the working database now.
fn thing(mac: &support::folder::Mac, kind: Kind, id: &str) -> (String, String) {
    let all = things(&raw(mac)).unwrap();
    let thing = find(&all, kind, id);
    (thing.says.clone(), thing.sits.clone())
}

#[test]
fn counts_compare_four_ways() {
    assert_eq!(counts("{}").compare(&counts("{}")), Order::Same);
    assert_eq!(counts(r#"{"a":1}"#).compare(&counts("{}")), Order::Ahead);
    assert_eq!(counts("{}").compare(&counts(r#"{"a":1}"#)), Order::Behind);
    assert_eq!(counts(r#"{"a":2,"b":1}"#).compare(&counts(r#"{"a":1,"b":1}"#)), Order::Ahead);
    assert_eq!(counts(r#"{"a":1}"#).compare(&counts(r#"{"b":1}"#)), Order::Apart);
    assert_eq!(counts(r#"{"a":2,"b":1}"#).compare(&counts(r#"{"a":1,"b":2}"#)), Order::Apart);
}

#[test]
fn counts_are_written_sorted_and_read_strictly() {
    assert_eq!(counts(r#"{"b":1,"a":2}"#).to_json(), r#"{"a":2,"b":1}"#);
    assert_eq!(counts("{}").to_json(), "{}");
    for bad in ["[]", r#"{"a":0}"#, r#"{"a":-1}"#, r#"{"a":"1"}"#, r#"{"a":1.5}"#, "not json"] {
        assert!(Counts::parse(bad).is_err(), "{bad} is refused");
    }
}

#[test]
fn counts_are_bumped_and_read_by_working_copy() {
    let mut counts = Counts::default();
    assert_eq!(counts.of("a"), 0);
    counts.bump("a");
    counts.bump("a");
    assert_eq!(counts.of("a"), 2);
    assert_eq!(counts.to_json(), r#"{"a":2}"#);
    assert_eq!(Counts::kept().to_json(), r#"{"kept":1}"#);
}

#[test]
fn the_greater_of_each() {
    let greater = counts(r#"{"a":2,"b":1}"#).greater(&counts(r#"{"a":1,"c":4}"#));
    assert_eq!(greater.to_json(), r#"{"a":2,"b":1,"c":4}"#);
}

#[test]
fn counts_name_the_working_copy_whose_change_another_has_not_seen() {
    let seen = counts(r#"{"a":2,"b":1}"#);
    assert_eq!(counts(r#"{"a":2,"b":2}"#).beyond(&seen), Some("b"));
    assert_eq!(counts(r#"{"a":2,"b":1,"c":1}"#).beyond(&seen), Some("c"));
    // The smallest id, if there are several.
    assert_eq!(counts(r#"{"c":1,"b":3,"a":2}"#).beyond(&seen), Some("b"));
    assert_eq!(counts(r#"{"b":1}"#).beyond(&counts("{}")), Some("b"));
    assert_eq!(seen.beyond(&seen), None);
    assert_eq!(counts(r#"{"a":1}"#).beyond(&seen), None);
}

#[test]
fn a_hash_is_worked_out_as_the_format_says() {
    let expected: String =
        Sha256::digest(b"title\x1FV4\x1FTrip\x1Eicon\x1FN\x1E").iter().map(|byte| format!("{byte:02x}")).collect();
    assert_eq!(hash(&[("title", Some("Trip")), ("icon", None)]), expected);
}

#[test]
fn what_a_note_says_and_where_it_sits_are_hashed_apart() {
    let mac = mac(STUDY);
    let note = page(&mac.store, "Packing list", "Socks");
    let section = mac.store.create_note(NewNote { kind: Some(NoteKind::Section), ..NewNote::default() }).unwrap();
    let (says, sits) = thing(&mac, Kind::Note, &note.id);

    mac.store.rename_note(&note.id, "Packing for the coast").unwrap();
    let (renamed_says, renamed_sits) = thing(&mac, Kind::Note, &note.id);
    assert_ne!(renamed_says, says, "a new title is a change to what it says");
    assert_eq!(renamed_sits, sits);

    mac.store.move_note(&note.id, Some(&section.id), None).unwrap();
    let (moved_says, moved_sits) = thing(&mac, Kind::Note, &note.id);
    assert_eq!(moved_says, renamed_says);
    assert_ne!(moved_sits, renamed_sits, "a new parent is a change to where it sits");

    let content = r#"{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Boots"}]}]}"#;
    mac.store.save_document(&note.id, content, None).unwrap();
    let (saved_says, saved_sits) = thing(&mac, Kind::Note, &note.id);
    assert_ne!(saved_says, moved_says, "a saved document is a change to what it says");
    assert_eq!(saved_sits, moved_sits);

    mac.store.set_note_favorited(&note.id, true).unwrap();
    let (favourite_says, favourite_sits) = thing(&mac, Kind::Note, &note.id);
    assert_eq!(favourite_says, saved_says);
    assert_ne!(favourite_sits, saved_sits, "a favourite sits elsewhere");

    mac.store.set_note_archived(&note.id, true).unwrap();
    let (archived_says, archived_sits) = thing(&mac, Kind::Note, &note.id);
    assert_eq!(archived_says, favourite_says);
    assert_ne!(archived_sits, favourite_sits, "an archived note sits elsewhere");

    mac.store.trash_note(&note.id).unwrap();
    let (trashed_says, trashed_sits) = thing(&mac, Kind::Note, &note.id);
    assert_eq!(trashed_says, archived_says);
    assert_ne!(trashed_sits, archived_sits, "a note in the trash sits elsewhere");

    raw(&mac).execute("UPDATE notes SET updated_at = '2031-04-05T06:07:08Z' WHERE id = ?1", [&note.id]).unwrap();
    assert_eq!(thing(&mac, Kind::Note, &note.id), (trashed_says, trashed_sits), "a time alone is no change");
}

#[test]
fn a_task_a_column_and_a_comment_are_things() {
    let mac = mac(STUDY);
    let list = mac
        .store
        .create_note(NewNote {
            kind: Some(NoteKind::TodoList),
            title: Some("Garden".to_string()),
            ..NewNote::default()
        })
        .unwrap();
    let columns = mac.store.list_columns(&list.id).unwrap();
    let (first, second) = (&columns[0], &columns[1]);
    let task = mac
        .store
        .create_task(NewTask {
            todo_list_id: list.id.clone(),
            column_id: Some(first.id.clone()),
            title: Some("Plant the beans".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    let subtask = mac
        .store
        .create_task(NewTask {
            todo_list_id: list.id.clone(),
            parent_task_id: Some(task.id.clone()),
            title: Some("Buy canes".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    let comment = mac.store.create_comment(&task.id, "The south bed gets the sun.").unwrap();

    let all = things(&raw(&mac)).unwrap();
    assert_eq!(find(&all, Kind::Note, &list.id).inside, Some((Kind::Note, list.parent_id.clone().unwrap())));
    assert_eq!(find(&all, Kind::Column, &first.id).inside, Some((Kind::Note, list.id.clone())));
    assert_eq!(find(&all, Kind::Column, &second.id).inside, Some((Kind::Note, list.id.clone())));
    assert_eq!(find(&all, Kind::Task, &task.id).inside, Some((Kind::Column, first.id.clone())));
    assert_eq!(find(&all, Kind::Task, &subtask.id).inside, Some((Kind::Task, task.id.clone())));
    let said = find(&all, Kind::Comment, &comment.id);
    assert_eq!(said.inside, Some((Kind::Task, task.id.clone())));
    assert_eq!(said.sits, "");
    assert_eq!(all.iter().filter(|thing| thing.kind == Kind::Column).count(), columns.len());

    let (says, sits) = thing(&mac, Kind::Task, &task.id);
    mac.store.update_task(&task.id, TaskPatch { completed: Some(true), ..TaskPatch::default() }).unwrap();
    let (ticked_says, ticked_sits) = thing(&mac, Kind::Task, &task.id);
    assert_ne!(ticked_says, says, "ticking a task is a change to what it says");
    assert_eq!(ticked_sits, sits);

    mac.store.move_task(&task.id, Some(&second.id), None, None).unwrap();
    let (moved_says, moved_sits) = thing(&mac, Kind::Task, &task.id);
    assert_eq!(moved_says, ticked_says);
    assert_ne!(moved_sits, ticked_sits, "another column is a change to where it sits");
    assert_eq!(
        things(&raw(&mac)).unwrap().iter().find(|thing| thing.id == task.id).unwrap().inside,
        Some((Kind::Column, second.id.clone()))
    );
}

#[test]
fn a_pdf_says_which_file() {
    let mac = mac(STUDY);
    let source = mac.dir.path().join("Ferry timetable.pdf");
    std::fs::write(&source, b"%PDF-1.4\nthe pages").unwrap();
    let text = PdfText { pages: vec!["Ferry times".to_string()], copyable: true };
    let pdf = mac.store.import_pdf(source.to_str().unwrap(), None, text).unwrap();
    let twin = page(&mac.store, "Ferry timetable", "Ferry times");
    assert_eq!(pdf.title, twin.title);

    let all = things(&raw(&mac)).unwrap();
    assert_ne!(find(&all, Kind::Note, &pdf.id).says, find(&all, Kind::Note, &twin.id).says);
}

#[test]
fn the_github_board_and_what_is_in_it_are_left_out() {
    let mac = mac(STUDY);
    let board = board_with(&mac.store, &[ALMANAC]);
    first_look(&mac.store, &ALMANAC, &[Issue::open(1)], &[]);
    let card = card(&mac.store, &ALMANAC, 1).expect("the issue has a card");
    let columns = mac.store.list_columns(&board.id).unwrap();
    assert_eq!(columns.len(), 8);
    // A card's comments are GitHub's. A subtask on it is the person's own,
    // and can have comments of its own.
    let step = mac
        .store
        .create_task(NewTask {
            todo_list_id: board.id.clone(),
            parent_task_id: Some(card.id.clone()),
            title: Some("Try it on the spring release".to_string()),
            ..NewTask::default()
        })
        .unwrap();
    let remark = mac.store.create_comment(&step.id, "Seen there too.").unwrap();

    let all = things(&raw(&mac)).unwrap();
    assert!(all.iter().all(|thing| thing.id != board.id), "the board is left out");
    assert!(all.iter().all(|thing| columns.iter().all(|column| column.id != thing.id)), "its columns are left out");
    assert!(all.iter().all(|thing| thing.id != card.id), "its card is left out");
    assert!(all.iter().all(|thing| thing.id != step.id), "a subtask on its card is left out");
    assert!(all.iter().all(|thing| thing.id != remark.id), "a comment on that subtask is left out");
    assert!(all.iter().all(|thing| thing.inside.as_ref().is_none_or(|(_, id)| *id != board.id)));
    assert!(all.iter().any(|thing| thing.kind == Kind::Note), "the notebook is still there");
}

/// The hash of a part is a file format, and two Macs, or two versions of
/// the app, must reach the same one. Each literal below was worked out
/// apart from this crate, by hashing the bytes the format prescribes with
/// a separate SHA-256. The bytes are written out above each, with `␟` for
/// 0x1F and `␞` for 0x1E.
#[test]
fn the_hash_of_each_kind_is_pinned() {
    let mac = mac(STUDY);
    raw(&mac)
        .execute_batch(
            r#"
            INSERT INTO notes (id, kind, parent_id, title, icon, position, favorited, archived, trashed,
                               created_at, updated_at)
            VALUES ('pin-notebook', 'notebook', NULL, 'Travel', NULL, 5, 0, 0, 0,
                    '2026-12-21T10:00:00.000Z', '2026-12-21T10:00:00.000Z'),
                   ('pin-page', 'page', 'pin-notebook', 'Ferry times', NULL, 2, 1, 0, 0,
                    '2026-12-21T10:00:00.000Z', '2026-12-21T10:00:00.000Z'),
                   ('pin-list', 'todolist', 'pin-notebook', 'Trip', NULL, 3, 0, 0, 0,
                    '2026-12-21T10:00:00.000Z', '2026-12-21T10:00:00.000Z');
            INSERT INTO documents (note_id, content, revision) VALUES ('pin-page', '{"type":"doc","content":[]}', 4);
            INSERT INTO task_columns (id, todo_list_id, name, position, created_at, updated_at)
            VALUES ('pin-column', 'pin-list', 'Doing', 1, '2026-12-21T10:00:00.000Z', '2026-12-21T10:00:00.000Z');
            INSERT INTO tasks (id, todo_list_id, parent_task_id, column_id, title, description, completed, position,
                               due_date, deadline, priority, labels, reminders, location, created_at, updated_at)
            VALUES ('pin-task', 'pin-list', NULL, 'pin-column', 'Book the ferry', 'Two cabins', 0, 0,
                    '2027-03-01', NULL, 2, '["travel"]', '[]', NULL,
                    '2026-12-21T10:00:00.000Z', '2026-12-21T10:00:00.000Z');
            INSERT INTO task_comments (id, task_id, body, created_at, updated_at)
            VALUES ('pin-comment', 'pin-task', 'Paid in full.', '2026-12-21T10:00:00.000Z', '2026-12-21T10:00:00.000Z');
            "#,
        )
        .unwrap();
    let all = things(&raw(&mac)).unwrap();

    let page = find(&all, Kind::Note, "pin-page");
    // title␟V11␟Ferry times␞icon␟N␞kind␟V4␟page␞file␟N␞copyable␟N␞document␟V27␟{"type":"doc","content":[]}␞
    assert_eq!(page.says, "8c8e671513cd67ef5546bd38f136d62dc5a093784f18516082926068a1768832");
    // parent␟V12␟pin-notebook␞position␟V1␟2␞favorited␟V1␟1␞archived␟V1␟0␞trashed␟V1␟0␞
    assert_eq!(page.sits, "d53cbbf31f96ef146e51ca5ad4c29acb13931756c72a6edee4614e9276f533a8");

    let column = find(&all, Kind::Column, "pin-column");
    // list␟V8␟pin-list␞name␟V5␟Doing␞
    assert_eq!(column.says, "e8a28f2f8d177445b610093fe91bd5d336c95a3a490fce6deb800d4a1a48f558");
    // position␟V1␟1␞
    assert_eq!(column.sits, "2cded4cb811d89d8805213c2910f644cd109cc8a04732fc6aec25cb5fe3ab02d");

    let task = find(&all, Kind::Task, "pin-task");
    // list␟V8␟pin-list␞title␟V14␟Book the ferry␞description␟V10␟Two cabins␞completed␟V1␟0␞
    // due_date␟V10␟2027-03-01␞deadline␟N␞priority␟V1␟2␞labels␟V10␟["travel"]␞reminders␟V2␟[]␞
    // location␟N␞
    assert_eq!(task.says, "1e2d6f6d352c7e8cd9b2505de669e768b8765b018d93f9a51eac31aeddb264f3");
    // column␟V10␟pin-column␞parent␟N␞position␟V1␟0␞
    assert_eq!(task.sits, "b02e3a30c4e2667e300a777d00de46c9669818a29f54cb79fcd30f6f01a439e6");

    let comment = find(&all, Kind::Comment, "pin-comment");
    // task␟V8␟pin-task␞body␟V13␟Paid in full.␞
    assert_eq!(comment.says, "9e066304bfb56a9421104f618cef9edae2b7650cd28c3567c77482d859c3be3f");
    assert_eq!(comment.sits, "");
}
