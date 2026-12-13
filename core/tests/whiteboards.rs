//! A whiteboard: a note whose document holds the things on a board.
//!
//! The core knows one thing of a whiteboard: which notes are one. What is
//! on a board is nodes it keeps without knowing them, and it saves,
//! searches and copies their document as it does a page's.

use heracles_core::{NewNote, Note, NoteKind, Store};
use serde_json::{Value, json};
use tempfile::TempDir;

fn open() -> (TempDir, Store) {
    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path()).unwrap();
    (dir, store)
}

fn whiteboard(store: &Store, title: &str) -> Note {
    store
        .create_note(NewNote { kind: Some(NoteKind::Whiteboard), title: Some(title.into()), ..NewNote::default() })
        .unwrap()
}

fn count(dir: &TempDir, table: &str) -> i64 {
    let connection = rusqlite::Connection::open(dir.path().join("heracles.db")).unwrap();
    connection.query_row(&format!("SELECT COUNT(*) FROM {table}"), [], |row| row.get(0)).unwrap()
}

/// A board with a shape, a card of a heading and a checklist, an arrow and
/// a stroke: what the app writes.
fn board() -> Value {
    json!({"type": "doc", "content": [
        {"type": "boardShape", "attrs": {"id": "s1", "x": 40, "y": 40, "width": 520, "height": 300,
                                         "shape": "rectangle", "color": "blue"}},
        {"type": "boardCard", "attrs": {"id": "c1", "x": 80, "y": 90, "width": 320, "height": 0, "color": null},
         "content": [
            {"type": "heading", "attrs": {"blockId": "h1", "level": 2}, "content": [{"type": "text", "text": "Friday"}]},
            {"type": "taskList", "content": [
                {"type": "taskItem", "attrs": {"blockId": "t1", "checked": true}, "content": [
                    {"type": "paragraph", "attrs": {"blockId": "p1"}, "content": [{"type": "text", "text": "Book the ferry"}]}]}]}]},
        {"type": "boardArrow", "attrs": {"id": "a1", "from": {"item": "c1"}, "to": {"x": 700.5, "y": 300},
                                         "ends": "end", "color": "gray"}},
        {"type": "boardInk", "attrs": {"id": "i1", "points": [10, 10, 14.5, 12, 19, 16], "width": 3, "color": "red"}},
    ]})
}

#[test]
fn a_whiteboard_is_made_like_a_note_and_stored_as_a_page() {
    let (dir, store) = open();
    let note = whiteboard(&store, "Trip board");
    assert_eq!(note.kind, NoteKind::Whiteboard);
    assert_eq!(store.get_note(&note.id).unwrap().unwrap().kind, NoteKind::Whiteboard);
    let listed = store.list_notes().unwrap().into_iter().find(|listed| listed.id == note.id).unwrap();
    assert_eq!(listed.kind, NoteKind::Whiteboard);

    let connection = rusqlite::Connection::open(dir.path().join("heracles.db")).unwrap();
    let stored: String = connection.query_row("SELECT kind FROM notes WHERE id = ?1", [&note.id], |row| row.get(0)).unwrap();
    assert_eq!(stored, "page");
    assert_eq!(count(&dir, "whiteboards"), 1);

    let document = store.get_document(&note.id).unwrap().unwrap();
    assert_eq!(serde_json::from_str::<Value>(&document.content).unwrap(), json!({"type": "doc"}));
    assert_eq!(document.revision, 1);

    let unnamed = store.create_note(NewNote { kind: Some(NoteKind::Whiteboard), ..NewNote::default() }).unwrap();
    assert_eq!(unnamed.title, "New whiteboard");
}

#[test]
fn its_cards_are_found_by_search_and_the_hit_says_whiteboard() {
    let (_dir, store) = open();
    let note = whiteboard(&store, "Trip board");
    store.save_document(&note.id, &board().to_string(), None).unwrap();
    for word in ["ferry", "friday", "trip"] {
        let hits = store.search_notes(word, 10).unwrap();
        assert_eq!(hits.len(), 1, "{word}");
        assert_eq!(hits[0].note.kind, NoteKind::Whiteboard);
    }
    assert!(store.search_notes("rectangle", 10).unwrap().is_empty(), "what a thing is made of is not its text");
}

#[test]
fn what_the_core_does_not_know_is_kept_as_it_was() {
    let (_dir, store) = open();
    let note = whiteboard(&store, "Trip board");
    store.save_document(&note.id, &board().to_string(), None).unwrap();
    let kept: Value = serde_json::from_str(&store.get_document(&note.id).unwrap().unwrap().content).unwrap();
    assert_eq!(kept, board());
}

#[test]
fn a_picture_in_a_card_is_recorded_as_used() {
    let (_dir, store) = open();
    let note = whiteboard(&store, "Pictures");
    let pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    let document = json!({"type": "doc", "content": [
        {"type": "boardCard", "attrs": {"id": "c1", "x": 0, "y": 0, "width": 320, "height": 0, "color": "yellow"},
         "content": [{"type": "image", "attrs": {"blockId": "i1", "src": pixel, "alt": "A pixel", "title": null}}]}]});
    store.save_document(&note.id, &document.to_string(), None).unwrap();

    let kept: Value = serde_json::from_str(&store.get_document(&note.id).unwrap().unwrap().content).unwrap();
    let src = kept["content"][0]["content"][0]["attrs"]["src"].as_str().unwrap().to_string();
    assert!(src.starts_with("heracles-image://local/"), "{src}");
    assert!(store.get_image(&src).unwrap().is_some());
    assert!(store.collect_unused_images(0).unwrap().is_empty(), "a picture on a board is in use");
}

#[test]
fn a_duplicate_is_a_whiteboard_with_the_same_things() {
    let (dir, store) = open();
    let note = whiteboard(&store, "Trip board");
    store.save_document(&note.id, &board().to_string(), None).unwrap();
    let copy = store.duplicate_note(&note.id).unwrap();
    assert_eq!(copy.kind, NoteKind::Whiteboard);
    assert_eq!(copy.title, "Trip board (copy)");
    let copied: Value = serde_json::from_str(&store.get_document(&copy.id).unwrap().unwrap().content).unwrap();
    assert_eq!(copied, board());
    assert_eq!(count(&dir, "whiteboards"), 2);
    assert_eq!(store.search_notes("ferry", 10).unwrap().len(), 2);
}

#[test]
fn deleting_it_leaves_no_row_behind() {
    let (dir, store) = open();
    let note = whiteboard(&store, "Trip board");
    store.trash_note(&note.id).unwrap();
    assert_eq!(store.get_note(&note.id).unwrap().unwrap().kind, NoteKind::Whiteboard, "in the trash it is still one");
    store.delete_note(&note.id).unwrap();
    assert_eq!(count(&dir, "whiteboards"), 0);
}

#[test]
fn markdown_export_writes_its_cards_text() {
    let (dir, store) = open();
    let note = whiteboard(&store, "Trip board");
    store.save_document(&note.id, &board().to_string(), None).unwrap();
    let out = dir.path().join("out").join("board.md");
    store.export_markdown(&note.id, &out.to_string_lossy()).unwrap();
    let markdown = std::fs::read_to_string(out).unwrap();
    assert!(markdown.contains("## Friday"), "{markdown}");
    assert!(markdown.contains("Book the ferry"), "{markdown}");
}

#[test]
fn a_page_is_not_a_whiteboard_and_a_whiteboard_is_not_a_pdf() {
    let (_dir, store) = open();
    let page = store.create_note(NewNote::default()).unwrap();
    assert_eq!(page.kind, NoteKind::Page);
    let note = whiteboard(&store, "Trip board");
    assert_eq!(store.note_file(&note.id).unwrap(), None);
}
