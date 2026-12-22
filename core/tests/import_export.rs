//! Importing files as notes and exporting notes as files.

mod support;

use heracles_core::{CoreError, NewNote, NoteKind, Store, html_to_document, import_extensions};
use support::office::{Docx, Xlsx};
use serde_json::{Value, json};
use std::path::{Path, PathBuf};
use tempfile::TempDir;

struct Setup {
    _dir: TempDir,
    store: Store,
    /// Where the files to import, and the exports, live.
    files: PathBuf,
}

fn setup() -> Setup {
    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path().join("library")).unwrap();
    let files = dir.path().join("files");
    std::fs::create_dir_all(&files).unwrap();
    Setup { _dir: dir, store, files }
}

fn write(path: &Path, content: impl AsRef<[u8]>) -> String {
    std::fs::create_dir_all(path.parent().unwrap()).unwrap();
    std::fs::write(path, content).unwrap();
    path.to_string_lossy().into_owned()
}

fn blocks(store: &Store, note_id: &str) -> Value {
    let content = store.get_document(note_id).unwrap().unwrap().content;
    let doc: Value = serde_json::from_str(&content).unwrap();
    doc["content"].clone()
}

const PNG: &[u8] = b"\x89PNG\r\n\x1a\nnot really a picture";

// ─── Import ─────────────────────────────────────────────────────────────────

#[test]
fn a_markdown_file_becomes_a_page_named_for_the_file() {
    let setup = setup();
    let section = setup
        .store
        .create_note(NewNote { kind: Some(NoteKind::Section), ..NewNote::default() })
        .unwrap();
    let path = write(&setup.files.join("Trip plan.md"), "# Packing\n\n- [x] lantern\n");

    let note = setup.store.import_file(&path, Some(&section.id)).unwrap();

    assert_eq!(note.title, "Trip plan");
    assert_eq!(note.kind, NoteKind::Page);
    assert_eq!(note.parent_id, Some(section.id));
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content[0]["type"], json!("heading"));
    assert_eq!(content[1]["type"], json!("taskList"));
    assert!(content[0]["attrs"]["blockId"].is_string(), "imported blocks get ids, so they can be linked to");
    assert_eq!(setup.store.search_notes("lantern", 5).unwrap()[0].note.id, note.id);
}

#[test]
fn an_html_file_is_read_as_html_and_filtered() {
    let setup = setup();
    let path = write(
        &setup.files.join("page.HTML"),
        "<html><body><h6>Deep</h6><p>Text</p><script>alert(1)</script></body></html>",
    );

    let note = setup.store.import_file(&path, None).unwrap();

    assert_eq!(note.title, "page");
    let notebook = setup.store.list_notes().unwrap().into_iter().find(|n| n.kind == NoteKind::Notebook).unwrap();
    assert_eq!(note.parent_id, Some(notebook.id), "with no parent given it goes in the first notebook");
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content.as_array().unwrap().len(), 2);
    assert_eq!(content[0]["attrs"]["level"], json!(4));
}

#[test]
fn images_beside_the_file_come_into_the_image_store() {
    let setup = setup();
    write(&setup.files.join("pics/map one.png"), PNG);
    write(&setup.files.join("abs.png"), b"another picture");
    let on_disk = setup.files.join("abs.png").to_string_lossy().replace('\\', "/");
    let absolute = format!("file:///{}", on_disk.trim_start_matches('/'));
    let markdown = format!(
        "![relative](pics/map%20one.png)\n\n![absolute]({absolute})\n\n![remote](https://example.com/a.png)\n\n![missing](pics/nope.png)\n"
    );
    let path = write(&setup.files.join("note.md"), markdown);

    let note = setup.store.import_file(&path, None).unwrap();

    let content = blocks(&setup.store, &note.id);
    let sources: Vec<&str> =
        content.as_array().unwrap().iter().map(|block| block["attrs"]["src"].as_str().unwrap()).collect();
    assert!(sources[0].starts_with("heracles-image://local/"), "{sources:?}");
    assert!(sources[1].starts_with("heracles-image://local/"), "{sources:?}");
    assert_eq!(sources[2], "https://example.com/a.png");
    assert_eq!(sources[3], "pics/nope.png", "a picture that is not there is left as written");

    let stored = setup.store.get_image(sources[0]).unwrap().unwrap();
    assert_eq!(stored.mime, "image/png");
    assert_eq!(std::fs::read(setup.store.image_path(sources[0]).unwrap().unwrap()).unwrap(), PNG);
    assert!(setup.store.collect_unused_images(0).unwrap().is_empty(), "imported images are in use");
}

#[test]
fn only_image_files_are_ever_read_in() {
    let setup = setup();
    write(&setup.files.join("secret.txt"), "not a picture");
    let path = write(&setup.files.join("note.md"), "![x](secret.txt)\n\n![y](../library/heracles.db)\n");

    let note = setup.store.import_file(&path, None).unwrap();

    let content = blocks(&setup.store, &note.id);
    assert_eq!(content[0]["attrs"]["src"], json!("secret.txt"));
    assert_eq!(content[1]["attrs"]["src"], json!("../library/heracles.db"));
    assert!(setup.store.collect_unused_images(0).unwrap().is_empty(), "nothing was stored");
}

#[test]
fn importing_a_file_that_is_not_there_fails_and_creates_nothing() {
    let setup = setup();
    let missing = setup.files.join("nope.md");
    assert!(matches!(setup.store.import_file(&missing.to_string_lossy(), None), Err(CoreError::Io(_))));
    assert_eq!(setup.store.list_notes().unwrap().len(), 1);
}

#[test]
fn a_file_with_no_name_to_speak_of_is_untitled() {
    let setup = setup();
    let path = write(&setup.files.join(".md"), "text\n");
    assert_eq!(setup.store.import_file(&path, None).unwrap().title, "Untitled");
}

// ─── Export ─────────────────────────────────────────────────────────────────

#[test]
fn a_note_is_written_as_markdown() {
    let setup = setup();
    let content = json!({"type": "doc", "content": [
        {"type": "heading", "attrs": {"level": 1}, "content": [{"type": "text", "text": "Packing"}]},
        {"type": "paragraph", "content": [{"type": "text", "text": "Bring the lantern."}]},
    ]});
    let note = setup
        .store
        .create_note(NewNote { title: Some("Trip".into()), content: Some(content.to_string()), ..NewNote::default() })
        .unwrap();
    let destination = setup.files.join("out/Trip.md");

    setup.store.export_markdown(&note.id, &destination.to_string_lossy()).unwrap();

    assert_eq!(std::fs::read_to_string(&destination).unwrap(), "# Packing\n\nBring the lantern.\n");
    assert!(!setup.files.join("out/Trip.assets").exists(), "no folder for pictures when there are none");
}

#[test]
fn exported_pictures_are_copied_beside_the_file() {
    let setup = setup();
    let image = setup.store.store_image(PNG, "image/png").unwrap();
    let content = json!({"type": "doc", "content": [
        {"type": "image", "attrs": {"src": image.url, "alt": "Map", "title": null}},
        {"type": "image", "attrs": {"src": "https://example.com/a.png", "alt": null, "title": null}},
    ]});
    let note = setup.store.create_note(NewNote { content: Some(content.to_string()), ..NewNote::default() }).unwrap();
    let destination = setup.files.join("My trip.md");

    setup.store.export_markdown(&note.id, &destination.to_string_lossy()).unwrap();

    let copied = setup.files.join("My trip.assets").join(format!("{}.png", image.hash));
    assert_eq!(std::fs::read(&copied).unwrap(), PNG);
    assert_eq!(
        std::fs::read_to_string(&destination).unwrap(),
        format!("![Map](<My trip.assets/{}.png>)\n\n![](https://example.com/a.png)\n", image.hash)
    );
}

#[test]
fn an_exported_note_imports_back_with_its_text_and_pictures() {
    let setup = setup();
    let image = setup.store.store_image(PNG, "image/png").unwrap();
    let content = json!({"type": "doc", "content": [
        {"type": "paragraph", "content": [{"type": "text", "text": "Before the map"}]},
        {"type": "image", "attrs": {"src": image.url, "alt": "Map", "title": null}},
        {"type": "taskList", "content": [{"type": "taskItem", "attrs": {"checked": true}, "content": [
            {"type": "paragraph", "content": [{"type": "text", "text": "done"}]}
        ]}]},
    ]});
    let note = setup.store.create_note(NewNote { content: Some(content.to_string()), ..NewNote::default() }).unwrap();
    let destination = setup.files.join("Round trip.md");
    setup.store.export_markdown(&note.id, &destination.to_string_lossy()).unwrap();

    let back = setup.store.import_file(&destination.to_string_lossy(), None).unwrap();

    assert_eq!(back.title, "Round trip");
    let imported = blocks(&setup.store, &back.id);
    assert_eq!(imported[0]["content"][0]["text"], json!("Before the map"));
    assert_eq!(imported[1]["attrs"]["src"], json!(image.url), "the same bytes are the same stored image");
    assert_eq!(imported[2]["content"][0]["attrs"]["checked"], json!(true));
}

#[test]
fn exporting_a_note_that_does_not_exist_fails_and_writes_nothing() {
    let setup = setup();
    let destination = setup.files.join("nothing.md");
    assert!(matches!(
        setup.store.export_markdown("missing", &destination.to_string_lossy()),
        Err(CoreError::NotFound { .. })
    ));
    assert!(!destination.exists());
}

// ─── Paste ──────────────────────────────────────────────────────────────────

#[test]
fn pasted_html_is_converted_by_the_import_rules() {
    let json: Value = serde_json::from_str(&html_to_document(
        r#"<h6 onclick="x()">Deep</h6><p>Hi <a href="javascript:alert(1)">there</a></p><script>alert(1)</script>"#,
    ))
    .unwrap();
    assert_eq!(
        json,
        json!({"type": "doc", "content": [
            {"type": "heading", "attrs": {"level": 4}, "content": [{"type": "text", "text": "Deep"}]},
            {"type": "paragraph", "content": [{"type": "text", "text": "Hi there"}]},
        ]})
    );
}

// ─── Word, Excel and CSV ────────────────────────────────────────────────────

/// A sheet's `<sheetData>` of `rows` rows, each holding the numbers 1 and 2.
fn sheet_of(rows: usize) -> String {
    let rows: String = (1..=rows)
        .map(|row| format!(r#"<row r="{row}"><c r="A{row}"><v>1</v></c><c r="B{row}"><v>2</v></c></row>"#))
        .collect();
    format!("<sheetData>{rows}</sheetData>")
}

#[test]
fn a_csv_file_becomes_a_page_with_a_table() {
    let setup = setup();
    let path = write(&setup.files.join("Kit list.csv"), "Item,Qty\nLantern,2\n");

    let note = setup.store.import_file(&path, None).unwrap();

    assert_eq!(note.title, "Kit list");
    assert_eq!(note.kind, NoteKind::Page);
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content[0]["type"], json!("table"));
    assert!(content[0]["attrs"]["blockId"].is_string(), "a table can be linked to");
    assert!(content[0]["content"][1]["content"][0]["content"][0]["attrs"]["blockId"].is_string(), "and so can a cell");
    assert_eq!(setup.store.search_notes("lantern", 5).unwrap()[0].note.id, note.id);
}

#[test]
fn a_tab_separated_file_is_split_at_its_tabs() {
    let setup = setup();
    let path = write(&setup.files.join("export.TSV"), "a,b\tc\n1\t2\n");
    let note = setup.store.import_file(&path, None).unwrap();
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content[0]["content"][0]["content"].as_array().unwrap().len(), 2);
}

#[test]
fn an_excel_file_becomes_a_page() {
    let setup = setup();
    let workbook = Xlsx::new().sheet("Budget", &sheet_of(2)).build();
    let path = write(&setup.files.join("Budget 2026.XLSX"), workbook);

    let note = setup.store.import_file(&path, None).unwrap();

    assert_eq!(note.title, "Budget 2026");
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content.as_array().unwrap().len(), 1);
    assert_eq!(content[0]["type"], json!("table"));
    assert_eq!(content[0]["content"].as_array().unwrap().len(), 2);
}

#[test]
fn a_workbook_too_big_for_a_page_becomes_a_page_with_a_page_for_each_sheet() {
    let setup = setup();
    let workbook = Xlsx::new().sheet("First", &sheet_of(3_000)).sheet("Second", &sheet_of(3_000)).build();
    let path = write(&setup.files.join("Big.xlsx"), workbook);

    let note = setup.store.import_file(&path, None).unwrap();

    assert_eq!(note.title, "Big");
    assert_eq!(blocks(&setup.store, &note.id).as_array().unwrap().len(), 1, "the page named for the file is empty");
    let mut sheets: Vec<_> =
        setup.store.list_notes().unwrap().into_iter().filter(|other| other.parent_id.as_deref() == Some(&note.id)).collect();
    sheets.sort_by_key(|sheet| sheet.position);
    assert_eq!(sheets.iter().map(|sheet| sheet.title.as_str()).collect::<Vec<_>>(), ["First", "Second"]);
    for sheet in &sheets {
        let content = blocks(&setup.store, &sheet.id);
        assert_eq!(content[0]["content"].as_array().unwrap().len(), 3_000);
        assert!(content[0]["attrs"]["blockId"].is_string());
    }
}

#[test]
fn a_word_file_becomes_a_page_and_its_picture_is_in_the_image_store() {
    let setup = setup();
    let body = r#"<w:p><w:r><w:t>Packing</w:t></w:r></w:p><w:p><w:r><w:drawing><wp:inline><wp:docPr id="1" name="P" descr="Map"/><a:graphic><a:graphicData><pic:pic><pic:blipFill><a:blip r:embed="rId9"/></pic:blipFill></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>"#;
    let document = Docx::new(body).rel("rId9", "image", "media/image1.png", false).part("word/media/image1.png", PNG).build();
    let path = write(&setup.files.join("Trip.docx"), document);

    let note = setup.store.import_file(&path, None).unwrap();

    assert_eq!(note.title, "Trip");
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content[0]["type"], json!("paragraph"));
    assert!(content[0]["attrs"]["blockId"].is_string());
    let src = content[1]["attrs"]["src"].as_str().unwrap();
    assert!(src.starts_with("heracles-image://"), "{src}");
    assert_eq!(setup.store.get_image(src).unwrap().unwrap().mime, "image/png");
    assert_eq!(content[1]["attrs"]["alt"], json!("Map"));
    assert_eq!(setup.store.search_notes("packing", 5).unwrap()[0].note.id, note.id);
}

#[test]
fn a_file_that_is_not_what_its_name_says_is_refused_with_a_reason() {
    let setup = setup();
    let before = setup.store.list_notes().unwrap().len();
    for (name, reason) in [
        ("notes.docx", "not a Word document, or protected with a password"),
        ("sums.xlsx", "not an Excel workbook, or protected with a password"),
        ("macros.xlsm", "not an Excel workbook, or protected with a password"),
    ] {
        let path = write(&setup.files.join(name), "just some words");
        match setup.store.import_file(&path, None) {
            Err(CoreError::Invalid(message)) => assert_eq!(message, reason, "{name}"),
            other => panic!("{name}: {other:?}"),
        }
    }
    assert_eq!(setup.store.list_notes().unwrap().len(), before, "nothing was made");
}

#[test]
fn the_extensions_the_core_reads() {
    assert_eq!(
        import_extensions(),
        ["md", "markdown", "mdown", "mkd", "mkdn", "txt", "html", "htm", "docx", "xlsx", "xlsm", "csv", "tsv", "tab", "pdf", "opml", "mm", "xmind"]
    );
}

#[test]
fn any_other_extension_is_still_read_as_markdown() {
    let setup = setup();
    let path = write(&setup.files.join("notes.text"), "# Heading\n\na,b\n");
    let note = setup.store.import_file(&path, None).unwrap();
    let content = blocks(&setup.store, &note.id);
    assert_eq!(content[0]["type"], json!("heading"));
    assert_eq!(content[1]["type"], json!("paragraph"));
}
