//! The GitHub board as a note in the library: made once, with its eight
//! columns, and what the calls a to-do board uses refuse to do to it.

mod support;

use heracles_core::{
    Change, ChangeObserver, CoreError, GithubColumn, NewNote, NewTask, NoteKind, Store, TaskPatch,
};
use std::sync::{Arc, Mutex};
use support::*;

fn refused<T: std::fmt::Debug>(result: Result<T, CoreError>) -> String {
    match result {
        Err(CoreError::Invalid(message)) => message,
        other => panic!("expected to be refused, got {other:?}"),
    }
}

#[test]
fn a_library_has_no_github_board_until_one_is_opened() {
    let (_dir, store) = open();
    assert_eq!(store.github_board().unwrap(), None);
    assert!(store.github_board_columns().unwrap().is_empty());
    assert!(store.github_cards().unwrap().is_empty());
}

#[test]
fn opening_the_board_makes_it_in_the_first_notebook() {
    let (_dir, store) = open();
    let notebook = store.list_notes().unwrap().into_iter().find(|note| note.kind == NoteKind::Notebook).unwrap();

    let board = store.open_github_board().unwrap();

    assert_eq!(board.kind, NoteKind::GithubBoard);
    assert_eq!(board.title, "GitHub Issues");
    assert_eq!(board.parent_id.as_deref(), Some(notebook.id.as_str()));
    assert_eq!(store.github_board().unwrap(), Some(board));
}

#[test]
fn the_board_is_made_once() {
    let (_dir, store) = open();
    let first = store.open_github_board().unwrap();
    let again = store.open_github_board().unwrap();
    assert_eq!(first.id, again.id);
    let boards = store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::GithubBoard).count();
    assert_eq!(boards, 1);
}

#[test]
fn the_board_has_githubs_statuses_as_columns_after_new() {
    let (_dir, store) = open();
    let board = store.open_github_board().unwrap();

    let names: Vec<String> = store.list_columns(&board.id).unwrap().into_iter().map(|column| column.name).collect();
    assert_eq!(names, ["New", "Backlog", "Todo", "In progress", "In review", "Done", "Not planned", "Duplicate"]);

    // Each column is known by which of the eight it is, not by its name.
    let columns = store.list_columns(&board.id).unwrap();
    let roles = store.github_board_columns().unwrap();
    let in_order: Vec<GithubColumn> = columns
        .iter()
        .map(|column| roles.iter().find(|role| role.column_id == column.id).expect("every column has a role").role)
        .collect();
    assert_eq!(in_order, GithubColumn::ALL);
}

#[test]
fn every_way_of_reading_a_note_says_the_board_is_the_board() {
    let (_dir, store) = open();
    let board = store.open_github_board().unwrap();

    assert_eq!(store.get_note(&board.id).unwrap().unwrap().kind, NoteKind::GithubBoard);
    let listed = store.list_notes().unwrap().into_iter().find(|note| note.id == board.id).unwrap();
    assert_eq!(listed.kind, NoteKind::GithubBoard);
    let found = store.search_notes("github", 10).unwrap();
    assert_eq!(found.len(), 1);
    assert_eq!(found[0].note.kind, NoteKind::GithubBoard);
    assert_eq!(store.rename_note(&board.id, "Work").unwrap().kind, NoteKind::GithubBoard);
    assert_eq!(store.trash_note(&board.id).unwrap().kind, NoteKind::GithubBoard);
    assert_eq!(store.restore_note(&board.id).unwrap().kind, NoteKind::GithubBoard);
}

#[test]
fn a_to_do_list_is_still_a_to_do_list() {
    let (_dir, store) = open();
    store.open_github_board().unwrap();

    let list = store
        .create_note(NewNote { kind: Some(NoteKind::TodoList), title: Some("Trip".into()), ..NewNote::default() })
        .unwrap();

    assert_eq!(list.kind, NoteKind::TodoList);
    let columns = store.list_columns(&list.id).unwrap();
    let names: Vec<&str> = columns.iter().map(|column| column.name.as_str()).collect();
    assert_eq!(names, ["Up Next", "Active", "Done"]);
    // Everything a to-do board could do, it still can.
    let column = store.create_column(&list.id, "Later").unwrap();
    store.rename_column(&column.id, "Someday").unwrap();
    let card = store
        .create_task(NewTask { todo_list_id: list.id.clone(), column_id: Some(column.id.clone()), ..NewTask::default() })
        .unwrap();
    store.update_task(&card.id, TaskPatch { title: Some("Book".into()), completed: Some(true), ..TaskPatch::default() }).unwrap();
    store.move_task(&card.id, Some(&columns[0].id), None, None).unwrap();
    store.create_comment(&card.id, "A note").unwrap();
    store.delete_task(&card.id).unwrap();
    store.delete_column(&column.id).unwrap();
    let copy = store.duplicate_note(&list.id).unwrap();
    assert_eq!(copy.kind, NoteKind::TodoList);
    // And none of it is the GitHub board's.
    assert!(store.github_board_columns().unwrap().iter().all(|role| columns.iter().all(|c| c.id != role.column_id)));
}

#[test]
fn the_board_cannot_be_made_as_a_note_of_that_kind() {
    let (_dir, store) = open();
    let message = refused(store.create_note(NewNote { kind: Some(NoteKind::GithubBoard), ..NewNote::default() }));
    assert!(message.contains("GitHub"), "{message}");
    assert_eq!(store.github_board().unwrap(), None);
}

#[test]
fn the_boards_columns_cannot_be_added_to_renamed_deleted_or_moved() {
    let (_dir, store) = open();
    let board = store.open_github_board().unwrap();
    let columns = store.list_columns(&board.id).unwrap();

    refused(store.create_column(&board.id, "No freaking clue"));
    refused(store.rename_column(&columns[1].id, "Later"));
    refused(store.delete_column(&columns[1].id));
    let reversed: Vec<String> = columns.iter().rev().map(|column| column.id.clone()).collect();
    refused(store.reorder_columns(&board.id, &reversed));

    assert_eq!(store.list_columns(&board.id).unwrap(), columns);
}

#[test]
fn a_card_cannot_be_made_on_the_board_without_an_issue() {
    let (_dir, store) = open();
    let board = store.open_github_board().unwrap();
    let column = store.list_columns(&board.id).unwrap().remove(0);

    refused(store.create_task(NewTask {
        todo_list_id: board.id.clone(),
        column_id: Some(column.id),
        title: Some("Not an issue".into()),
        ..NewTask::default()
    }));

    assert!(store.list_tasks(&board.id).unwrap().is_empty());
}

#[test]
fn the_board_cannot_be_duplicated() {
    let (_dir, store) = open();
    let board = store.open_github_board().unwrap();
    let before = store.list_notes().unwrap().len();

    refused(store.duplicate_note(&board.id));

    assert_eq!(store.list_notes().unwrap().len(), before);
}

#[test]
fn deleting_the_board_for_good_leaves_room_for_a_fresh_one() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);
    assert_eq!(store.github_cards().unwrap().len(), 1);

    store.delete_note(&board.id).unwrap();

    assert_eq!(store.github_board().unwrap(), None);
    assert!(store.github_cards().unwrap().is_empty());
    assert!(store.github_repos().unwrap().is_empty());
    let fresh = store.open_github_board().unwrap();
    assert_ne!(fresh.id, board.id);
    assert_eq!(store.list_columns(&fresh.id).unwrap().len(), 8);
    // The fresh board starts from GitHub again: its first look asks for
    // every open issue, not for what changed since the old board looked.
    store.github_apply_repositories(vec![repos_page(&[ALMANAC])]).unwrap();
    let request = store.github_look(ALMANAC.id).unwrap();
    assert!(request.path.contains("state=open"), "{}", request.path);
}

#[test]
fn a_board_in_the_trash_keeps_its_cards() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);

    store.trash_note(&board.id).unwrap();
    store.restore_note(&board.id).unwrap();

    assert_eq!(store.github_cards().unwrap().len(), 1);
}

struct Recorder(Mutex<Vec<Change>>);

impl ChangeObserver for Recorder {
    fn on_changes(&self, changes: Vec<Change>) {
        self.0.lock().unwrap().extend(changes);
    }
}

fn recording(store: &Store) -> Arc<Recorder> {
    let recorder = Arc::new(Recorder(Mutex::new(Vec::new())));
    store.subscribe(recorder.clone());
    recorder
}

#[test]
fn making_the_board_is_announced_and_opening_it_again_is_not() {
    let (_dir, store) = open();
    let recorder = recording(&store);

    let board = store.open_github_board().unwrap();
    assert_eq!(*recorder.0.lock().unwrap(), vec![Change::NotesChanged { ids: vec![board.id.clone()] }]);

    recorder.0.lock().unwrap().clear();
    store.open_github_board().unwrap();
    assert!(recorder.0.lock().unwrap().is_empty());
}
