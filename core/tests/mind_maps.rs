//! A mind map: a note whose document holds the topics of a map.
//!
//! The core knows one thing of a mind map here: which notes are one. What
//! is on the map is nodes it keeps without knowing them, and it saves,
//! searches and copies their document as it does a page's.

mod support;

use heracles_core::doc::Document;
use heracles_core::doc::mindmap::{MindMap, Summary, Topic, colour_main_topics};
use heracles_core::{CoreError, NewNote, Note, NoteKind, Store, import_extensions};
use serde_json::{Value, json};
use support::office::zip;
use tempfile::TempDir;

fn open() -> (TempDir, Store) {
    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path()).unwrap();
    (dir, store)
}

fn mind_map(store: &Store, title: &str) -> Note {
    store
        .create_note(NewNote { kind: Some(NoteKind::MindMap), title: Some(title.into()), ..NewNote::default() })
        .unwrap()
}

fn count(dir: &TempDir, table: &str) -> i64 {
    let connection = rusqlite::Connection::open(dir.path().join("heracles.db")).unwrap();
    connection.query_row(&format!("SELECT COUNT(*) FROM {table}"), [], |row| row.get(0)).unwrap()
}

fn title(text: &str) -> Value {
    json!({"type": "mindTitle", "content": [{"type": "text", "text": text}]})
}

/// A centre, a main topic with a label and a note, and a relationship: what
/// the app writes.
fn map() -> Value {
    json!({"type": "doc", "attrs": {"theme": "soft"}, "content": [
        {"type": "mindTopic", "attrs": {"id": "t1", "structure": "right"}, "content": [title("Trip")]},
        {"type": "mindTopic", "attrs": {"id": "t2", "parent": "t1", "side": "right", "check": "todo", "markers": ["flag"]},
         "content": [
            title("Friday"),
            {"type": "mindLabel", "content": [{"type": "text", "text": "booked"}]},
            {"type": "mindNote", "content": [
                {"type": "paragraph", "attrs": {"blockId": "p1"}, "content": [{"type": "text", "text": "Ferry at 07:40"}]}]}]},
        {"type": "mindRelation", "attrs": {"id": "r1", "from": "t2", "to": "t1"}, "content": [
            {"type": "text", "text": "depends on"}]},
    ]})
}

#[test]
fn a_mind_map_is_made_like_a_note_and_stored_as_a_page() {
    let (dir, store) = open();
    let note = mind_map(&store, "Trip map");
    assert_eq!(note.kind, NoteKind::MindMap);
    assert_eq!(store.get_note(&note.id).unwrap().unwrap().kind, NoteKind::MindMap);
    let listed = store.list_notes().unwrap().into_iter().find(|listed| listed.id == note.id).unwrap();
    assert_eq!(listed.kind, NoteKind::MindMap);

    let connection = rusqlite::Connection::open(dir.path().join("heracles.db")).unwrap();
    let stored: String = connection.query_row("SELECT kind FROM notes WHERE id = ?1", [&note.id], |row| row.get(0)).unwrap();
    assert_eq!(stored, "page");
    assert_eq!(count(&dir, "mind_maps"), 1);

    let document = store.get_document(&note.id).unwrap().unwrap();
    let document: Value = serde_json::from_str(&document.content).unwrap();
    let content = document["content"].as_array().unwrap();
    assert_eq!(content.len(), 1);
    assert_eq!(content[0]["type"], "mindTopic");
    assert!(!content[0]["attrs"]["id"].as_str().unwrap().is_empty());
    assert_eq!(store.get_document(&note.id).unwrap().unwrap().revision, 1);

    let unnamed = store.create_note(NewNote { kind: Some(NoteKind::MindMap), ..NewNote::default() }).unwrap();
    assert_eq!(unnamed.title, "New mind map");
}

#[test]
fn its_topics_labels_notes_and_relationships_are_found_by_search() {
    let (_dir, store) = open();
    let note = mind_map(&store, "Journey");
    store.save_document(&note.id, &map().to_string(), None).unwrap();
    for word in ["trip", "friday", "booked", "ferry", "depends"] {
        let hits = store.search_notes(word, 10).unwrap();
        assert_eq!(hits.len(), 1, "{word}");
        assert_eq!(hits[0].note.kind, NoteKind::MindMap);
    }
    assert!(store.search_notes("mindTopic", 10).unwrap().is_empty(), "what a thing is made of is not its text");
}

#[test]
fn a_word_only_in_a_label_a_note_a_relationship_or_a_boundary_finds_the_map() {
    let (_dir, store) = open();
    let note = mind_map(&store, "Journey");
    let map = json!({"type": "doc", "content": [
        {"type": "mindMap", "attrs": {"theme": "classic"}},
        {"type": "mindTopic", "attrs": {"id": "c"}, "content": [title("Centre")]},
        {"type": "mindTopic", "attrs": {"id": "a", "parent": "c", "side": "right"}, "content": [
            title("First"),
            {"type": "mindLabel", "content": [{"type": "text", "text": "zzlabelword"}]},
            {"type": "mindNote", "content": [
                {"type": "paragraph", "content": [{"type": "text", "text": "zznoteword"}]}]}]},
        {"type": "mindTopic", "attrs": {"id": "b", "parent": "c", "side": "right"}, "content": [title("Second")]},
        {"type": "mindBoundary", "attrs": {"id": "g", "topics": ["a", "b"]}, "content": [title("zzboundaryword")]},
        {"type": "mindRelation", "attrs": {"id": "r", "from": "a", "to": "b"}, "content": [title("zzrelationword")]},
    ]});
    store.save_document(&note.id, &map.to_string(), None).unwrap();
    for word in ["zzlabelword", "zznoteword", "zzboundaryword", "zzrelationword"] {
        let hits = store.search_notes(word, 10).unwrap();
        assert_eq!(hits.len(), 1, "{word}");
        assert_eq!(hits[0].note.id, note.id, "{word}");
    }
}

#[test]
fn what_the_core_does_not_know_is_kept_as_it_was() {
    let (_dir, store) = open();
    let note = mind_map(&store, "Journey");
    store.save_document(&note.id, &map().to_string(), None).unwrap();
    let kept: Value = serde_json::from_str(&store.get_document(&note.id).unwrap().unwrap().content).unwrap();
    assert_eq!(kept, map());
}

#[test]
fn a_picture_in_a_topic_is_recorded_as_used() {
    let (_dir, store) = open();
    let note = mind_map(&store, "Pictures");
    let pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    let document = json!({"type": "doc", "content": [
        {"type": "mindTopic", "attrs": {"id": "t1"}, "content": [
            title("Pixel"),
            {"type": "image", "attrs": {"blockId": "i1", "src": pixel, "alt": "A pixel", "title": null}}]}]});
    store.save_document(&note.id, &document.to_string(), None).unwrap();

    let kept: Value = serde_json::from_str(&store.get_document(&note.id).unwrap().unwrap().content).unwrap();
    let src = kept["content"][0]["content"][1]["attrs"]["src"].as_str().unwrap().to_string();
    assert!(src.starts_with("heracles-image://local/"), "{src}");
    assert!(store.get_image(&src).unwrap().is_some());
    assert!(store.collect_unused_images(0).unwrap().is_empty(), "a picture on a map is in use");
}

#[test]
fn a_duplicate_is_a_mind_map_with_the_same_topics() {
    let (dir, store) = open();
    let note = mind_map(&store, "Trip map");
    store.save_document(&note.id, &map().to_string(), None).unwrap();
    let copy = store.duplicate_note(&note.id).unwrap();
    assert_eq!(copy.kind, NoteKind::MindMap);
    assert_eq!(copy.title, "Trip map (copy)");
    let copied: Value = serde_json::from_str(&store.get_document(&copy.id).unwrap().unwrap().content).unwrap();
    assert_eq!(copied, map());
    assert_eq!(count(&dir, "mind_maps"), 2);
    assert_eq!(store.search_notes("ferry", 10).unwrap().len(), 2);
}

#[test]
fn deleting_it_leaves_no_row_behind() {
    let (dir, store) = open();
    let note = mind_map(&store, "Trip map");
    store.trash_note(&note.id).unwrap();
    assert_eq!(store.get_note(&note.id).unwrap().unwrap().kind, NoteKind::MindMap, "in the trash it is still one");
    store.delete_note(&note.id).unwrap();
    assert_eq!(count(&dir, "mind_maps"), 0);
}

#[test]
fn a_mind_map_is_not_a_whiteboard_and_not_a_pdf() {
    let (_dir, store) = open();
    let page = store.create_note(NewNote::default()).unwrap();
    assert_eq!(page.kind, NoteKind::Page);
    let board = store.create_note(NewNote { kind: Some(NoteKind::Whiteboard), ..NewNote::default() }).unwrap();
    let note = mind_map(&store, "Trip map");
    assert_ne!(note.kind, board.kind);
    assert_eq!(store.note_file(&note.id).unwrap(), None);
}

// A page into a map and a map into a page, beside the note they are made of.

fn page(store: &Store, title: &str, content: Option<Value>) -> Note {
    let content = content.map(|content| content.to_string());
    store.create_note(NewNote { title: Some(title.into()), content, ..NewNote::default() }).unwrap()
}

/// The titles of the notes under `parent`, in their order.
fn children(store: &Store, parent: &str) -> Vec<String> {
    let mut notes: Vec<Note> =
        store.list_notes().unwrap().into_iter().filter(|note| note.parent_id.as_deref() == Some(parent)).collect();
    notes.sort_by_key(|note| note.position);
    notes.into_iter().map(|note| note.title).collect()
}

fn refusal<T: std::fmt::Debug>(result: Result<T, CoreError>) -> String {
    match result {
        Err(CoreError::Invalid(why)) => why,
        other => panic!("expected a refusal, got {other:?}"),
    }
}

fn stored_map(store: &Store, note: &Note) -> MindMap {
    MindMap::from_document(&Document::from_json(&store.get_document(&note.id).unwrap().unwrap().content).unwrap())
}

fn stored_text(store: &Store, note: &Note) -> String {
    Document::from_json(&store.get_document(&note.id).unwrap().unwrap().content).unwrap().plain_text()
}

fn save_map(store: &Store, note: &Note, map: &MindMap) {
    store.save_document(&note.id, &map.to_document().to_json(), None).unwrap();
}

fn weekend() -> Value {
    json!({"type": "doc", "content": [
        {"type": "heading", "attrs": {"level": 1}, "content": [{"type": "text", "text": "Friday"}]},
        {"type": "bulletList", "content": [{"type": "listItem", "content": [
            {"type": "paragraph", "content": [{"type": "text", "text": "Ferry"}]}]}]}]})
}

#[test]
fn a_map_is_made_of_a_page_beside_it() {
    let (_dir, store) = open();
    let source = page(&store, "Weekend", Some(weekend()));
    page(&store, "After", None);
    let before = store.get_document(&source.id).unwrap();

    let made = store.mind_map_from_page(&source.id).unwrap();
    assert_eq!(made.kind, NoteKind::MindMap);
    assert_eq!(made.title, "Weekend");
    assert_eq!(made.parent_id, source.parent_id);
    let parent = source.parent_id.clone().unwrap();
    assert_eq!(children(&store, &parent), ["Weekend", "Weekend", "After"]);
    assert_eq!(store.get_document(&source.id).unwrap(), before, "the page is as it was");

    let map = stored_map(&store, &made);
    assert_eq!(map.centre.plain_title(), "Weekend");
    assert_eq!(map.centre.children[0].plain_title(), "Friday");
    assert_eq!(map.centre.children[0].children[0].plain_title(), "Ferry");

    let board = store.create_note(NewNote { kind: Some(NoteKind::Whiteboard), ..NewNote::default() }).unwrap();
    assert_eq!(refusal(store.mind_map_from_page(&board.id)), "this note is not a page");
    assert_eq!(refusal(store.mind_map_from_page(&made.id)), "this note is not a page");
    store.trash_note(&source.id).unwrap();
    assert_eq!(refusal(store.mind_map_from_page(&source.id)), "this page is in the trash");
}

#[test]
fn a_page_is_made_of_a_map_beside_it() {
    let (_dir, store) = open();
    let note = mind_map(&store, "Trip map");
    store.save_document(&note.id, &map().to_string(), None).unwrap();
    page(&store, "After", None);
    let before = store.get_document(&note.id).unwrap();

    let made = store.page_from_mind_map(&note.id).unwrap();
    assert_eq!(made.kind, NoteKind::Page);
    assert_eq!(made.title, "Trip", "named for the centre, as a page made a map is the map's centre");
    assert_eq!(made.parent_id, note.parent_id);
    assert_eq!(children(&store, note.parent_id.as_deref().unwrap()), ["Trip map", "Trip", "After"]);
    assert_eq!(store.get_document(&note.id).unwrap(), before, "the map is as it was");

    let content: Value = serde_json::from_str(&store.get_document(&made.id).unwrap().unwrap().content).unwrap();
    let blocks = content["content"].as_array().unwrap();
    assert_eq!(blocks[0]["type"], "heading");
    assert!(blocks[0]["attrs"]["blockId"].is_string(), "its blocks have ids: {content}");
    assert_eq!(stored_text(&store, &made), "☐ flag Friday  booked\nFerry at 07:40\nFriday → Trip");

    let other = page(&store, "Plain", None);
    assert_eq!(refusal(store.page_from_mind_map(&other.id)), "this note is not a mind map");
    store.trash_note(&note.id).unwrap();
    assert_eq!(refusal(store.page_from_mind_map(&note.id)), "this mind map is in the trash");
}

#[test]
fn markdown_export_writes_headings_and_lists() {
    let (dir, store) = open();
    let mut boat = Topic::titled("Boat");
    boat.children.push(Topic::titled("Ferry"));
    let mut morning = Topic::titled("Morning");
    morning.children.push(boat);
    let mut friday = Topic::titled("Friday");
    friday.children.push(morning);
    let mut centre = Topic::titled("Trip");
    centre.children.push(friday);
    let note = mind_map(&store, "Trip");
    save_map(&store, &note, &MindMap { centre, ..MindMap::default() });

    let out = dir.path().join("out").join("Trip.md");
    store.export_markdown(&note.id, &out.to_string_lossy()).unwrap();
    let written = std::fs::read_to_string(&out).unwrap();
    assert_eq!(written, "# Friday\n\n## Morning\n\n### Boat\n\n- Ferry\n");
}

#[test]
fn a_topic_that_stands_for_a_note_is_written_with_the_notes_name() {
    let (dir, store) = open();
    let target = page(&store, "Ferry times", None);
    let standing = |href: String| Topic { href: Some(href), ..Topic::default() };
    let mut centre = Topic::titled("Trip");
    centre.children = vec![
        standing(format!("heracles://note/{}", target.id)),
        standing(format!("heracles://note/{}#block=b1", target.id)),
        standing("heracles://note/gone".into()),
        Topic { href: Some(format!("heracles://note/{}", target.id)), ..Topic::titled("Own words") },
    ];
    let note = mind_map(&store, "Trip");
    save_map(&store, &note, &MindMap { centre, ..MindMap::default() });

    let made = store.page_from_mind_map(&note.id).unwrap();
    assert_eq!(stored_text(&store, &made), "Ferry times\nFerry times\nMissing note\nOwn words");

    let out = dir.path().join("Trip.md");
    store.export_markdown(&note.id, &out.to_string_lossy()).unwrap();
    let written = std::fs::read_to_string(&out).unwrap();
    assert!(written.starts_with(&format!("# [Ferry times](heracles://note/{})\n", target.id)), "{written}");
    assert!(written.contains("# [Missing note](heracles://note/gone)"), "{written}");
    assert!(stored_map(&store, &note).centre.children[0].title.is_empty(), "the map itself is not changed");
}

#[test]
fn a_page_made_of_a_map_with_no_centre_title_is_named_for_the_map() {
    let (_dir, store) = open();
    let note = mind_map(&store, "Untitled plan");
    let mut centre = Topic::titled("  ");
    centre.children.push(Topic::titled("Step"));
    save_map(&store, &note, &MindMap { centre, ..MindMap::default() });
    assert_eq!(store.page_from_mind_map(&note.id).unwrap().title, "Untitled plan");
}

// Files of other programs, in and out.

#[test]
fn an_opml_file_is_imported_as_a_mind_map_named_for_it() {
    let (dir, store) = open();
    let path = dir.path().join("Allotment.opml");
    let body = r#"<?xml version="1.0"?><opml version="2.0"><head/><body><outline text="Beds"/><outline text="Shed" _note="Paint it"/></body></opml>"#;
    std::fs::write(&path, body).unwrap();
    let note = store.import_file(&path.to_string_lossy(), None).unwrap();
    assert_eq!(note.kind, NoteKind::MindMap);
    assert_eq!(note.title, "Allotment");
    let map = stored_map(&store, &note);
    assert_eq!(map.centre.plain_title(), "Allotment", "the centre takes the file's name when the file gives none");
    assert_eq!(map.centre.children.iter().map(Topic::plain_title).collect::<Vec<_>>(), ["Beds", "Shed"]);
    assert!(stored_text(&store, &note).contains("Paint it"));
}

#[test]
fn a_freemind_file_is_imported_as_a_mind_map() {
    let (dir, store) = open();
    let path = dir.path().join("Holiday.mm");
    let body = r#"<map version="1.0.1"><node TEXT="Summer" ID="ID_1"><node TEXT="Ferry" ID="ID_2"><arrowlink DESTINATION="ID_3"/></node><node TEXT="Hotel" ID="ID_3"/></node></map>"#;
    std::fs::write(&path, body).unwrap();
    let note = store.import_file(&path.to_string_lossy(), None).unwrap();
    assert_eq!(note.kind, NoteKind::MindMap);
    assert_eq!(note.title, "Holiday");
    let map = stored_map(&store, &note);
    assert_eq!(map.centre.plain_title(), "Summer", "a title the file gives is kept");
    assert_eq!(map.relations.len(), 1, "the arrow is a relationship");

    let broken = dir.path().join("Broken.mm");
    std::fs::write(&broken, "not a map").unwrap();
    let before = store.list_notes().unwrap().len();
    assert!(store.import_file(&broken.to_string_lossy(), None).is_err());
    assert_eq!(store.list_notes().unwrap().len(), before, "nothing was made");
}

#[test]
fn an_xmind_file_is_imported_with_its_pictures_in_the_library() {
    let (dir, store) = open();
    let content = json!([{"title": "Sheet one", "rootTopic": {"title": "", "children": {"attached": [
        {"id": "t1", "title": "Shed", "image": {"src": "xap:resources/shed.png"}}
    ]}}}]);
    let content = content.to_string();
    let picture: &[u8] = b"\x89PNG\r\n\x1a\na shed";
    let path = dir.path().join("Garden.xmind");
    std::fs::write(&path, zip(&[("content.json", content.as_bytes()), ("resources/shed.png", picture)])).unwrap();

    let note = store.import_file(&path.to_string_lossy(), None).unwrap();
    assert_eq!((note.kind, note.title.as_str()), (NoteKind::MindMap, "Garden"), "one sheet is one map, named for the file");
    let map = stored_map(&store, &note);
    assert_eq!(map.centre.plain_title(), "Garden", "the centre takes the file's name when the file gives none");
    let image = map.centre.children[0].image.as_ref().unwrap();
    let src = image.attrs["src"].as_str().unwrap();
    assert!(src.starts_with("heracles-image://local/"), "{src}");
    let stored = store.get_image(src).unwrap().unwrap();
    assert_eq!(stored.mime, "image/png");
    assert!(store.collect_unused_images(0).unwrap().is_empty(), "the picture is in use");
}

#[test]
fn an_xmind_file_of_two_sheets_makes_a_section_holding_two_maps() {
    let (dir, store) = open();
    let content = json!([
        {"title": "Spring", "rootTopic": {"title": "Sow"}},
        {"rootTopic": {"title": "Reap"}}
    ]);
    let content = content.to_string();
    let path = dir.path().join("Year.xmind");
    std::fs::write(&path, zip(&[("content.json", content.as_bytes())])).unwrap();

    let section = store.import_file(&path.to_string_lossy(), None).unwrap();
    assert_eq!((section.kind, section.title.as_str()), (NoteKind::Section, "Year"));
    let mut inside: Vec<Note> =
        store.list_notes().unwrap().into_iter().filter(|note| note.parent_id.as_deref() == Some(section.id.as_str())).collect();
    inside.sort_by_key(|note| note.position);
    let named: Vec<(&str, NoteKind)> = inside.iter().map(|note| (note.title.as_str(), note.kind)).collect();
    assert_eq!(named, [("Spring", NoteKind::MindMap), ("Sheet 2", NoteKind::MindMap)]);
    assert_eq!(stored_map(&store, &inside[0]).centre.plain_title(), "Sow");
    assert_eq!(stored_map(&store, &inside[1]).centre.plain_title(), "Reap");
}

#[test]
fn a_map_is_exported_as_opml() {
    let (dir, store) = open();
    let note = mind_map(&store, "Trip");
    store.save_document(&note.id, &map().to_string(), None).unwrap();
    let out = dir.path().join("out").join("Trip.opml");
    store.export_opml(&note.id, &out.to_string_lossy()).unwrap();
    let written = std::fs::read_to_string(&out).unwrap();
    assert!(written.contains("<title>Trip</title>"), "{written}");
    assert!(written.contains(r#"text="Friday""#), "{written}");
    assert!(written.contains(r#"_note="Ferry at 07:40""#), "{written}");

    let other = page(&store, "Plain", None);
    assert_eq!(refusal(store.export_opml(&other.id, &out.to_string_lossy())), "this note is not a mind map");
}

#[test]
fn the_import_panel_offers_opml_freemind_and_xmind() {
    let offered = import_extensions();
    for extension in ["opml", "mm", "xmind"] {
        assert!(offered.contains(&extension.to_string()), "{extension} in {offered:?}");
    }
}

// Main topics of a map the core makes into a note are given colours, as
// the app gives one to each main topic it makes.

fn main_colours(map: &MindMap) -> Vec<Option<String>> {
    map.centre.children.iter().map(|topic| topic.color.clone()).collect()
}

#[test]
fn main_topics_of_an_imported_map_are_coloured_in_order() {
    let (dir, store) = open();
    let path = dir.path().join("Twelve.opml");
    let outlines: String = (1..=12).map(|n| format!(r#"<outline text="Topic {n}"><outline text="Under {n}"/></outline>"#)).collect();
    std::fs::write(&path, format!(r#"<?xml version="1.0"?><opml version="2.0"><head/><body>{outlines}</body></opml>"#)).unwrap();
    let note = store.import_file(&path.to_string_lossy(), None).unwrap();
    let map = stored_map(&store, &note);
    let expected =
        ["blue", "green", "orange", "purple", "red", "teal", "pink", "yellow", "gray", "blue", "green", "orange"];
    assert_eq!(main_colours(&map), expected.map(|colour| Some(colour.to_string())));
    assert!(map.centre.color.is_none(), "the centre is given none");
    assert!(map.centre.children.iter().all(|topic| topic.children[0].color.is_none()), "nor what is under a main topic");

    // Each map of an XMind file of several sheets, the same way.
    let sheet = |title: &str| json!({"title": title, "rootTopic": {"title": title, "children": {"attached": [
        {"title": "A"}, {"title": "B"}]}}});
    let content = json!([sheet("Spring"), sheet("Autumn")]).to_string();
    let xmind = dir.path().join("Year.xmind");
    std::fs::write(&xmind, zip(&[("content.json", content.as_bytes())])).unwrap();
    let section = store.import_file(&xmind.to_string_lossy(), None).unwrap();
    let inside: Vec<Note> =
        store.list_notes().unwrap().into_iter().filter(|note| note.parent_id.as_deref() == Some(section.id.as_str())).collect();
    assert_eq!(inside.len(), 2);
    for note in &inside {
        assert_eq!(main_colours(&stored_map(&store, note)), [Some("blue".to_string()), Some("green".to_string())]);
    }

    // A page made into a map, the same way.
    let source = page(&store, "Weekend", Some(weekend()));
    let made = store.mind_map_from_page(&source.id).unwrap();
    assert_eq!(main_colours(&stored_map(&store, &made)), [Some("blue".to_string())]);
}

#[test]
fn a_colour_the_file_gave_is_kept() {
    // No reader takes a colour from a file, so the map is built as one
    // would come in, and given colours as `create_mind_maps` gives them.
    let mut centre = Topic::titled("Plan");
    let mut one = Topic::titled("One");
    one.children = vec![Topic::titled("a"), Topic::titled("b")];
    one.summaries.push(Summary { first: 0, last: 1, topic: Topic::titled("Sum") });
    centre.children =
        vec![one, Topic { color: Some("green".into()), ..Topic::titled("Two") }, Topic::titled("Three"), Topic::titled("Four")];
    let map = MindMap { centre, ..MindMap::default() };

    let mut given = map.clone();
    colour_main_topics(&mut given);
    assert_eq!(main_colours(&given), ["blue", "green", "orange", "purple"].map(|colour| Some(colour.to_string())));
    assert!(given.centre.children[0].summaries[0].topic.color.is_none(), "a summary's topic is given none");

    let mut green_first = map.clone();
    green_first.centre.children.swap(0, 1);
    colour_main_topics(&mut green_first);
    assert_eq!(main_colours(&green_first), ["green", "blue", "orange", "purple"].map(|colour| Some(colour.to_string())));
}

#[test]
fn a_fragment_is_not_coloured() {
    let made = heracles_core::mind_map_from_text("One\nTwo\n  Three");
    let map = MindMap::from_document(&Document::from_json(&made).unwrap());
    assert_eq!(main_colours(&map), [None, None]);
    let page = json!({"type": "doc", "content": [
        {"type": "heading", "attrs": {"level": 1}, "content": [{"type": "text", "text": "Friday"}]}]});
    let made = heracles_core::mind_map_from_document("Weekend", &page.to_string());
    let map = MindMap::from_document(&Document::from_json(&made).unwrap());
    assert_eq!(main_colours(&map), [None]);
}
