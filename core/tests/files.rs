//! Files kept whole: a PDF imported as a note that shows it.
//!
//! The core never reads a PDF, so the files here are a PDF's first bytes
//! and filler, and the text is what an app would have read from one.

use heracles_core::{CoreError, NewNote, Note, NoteKind, PdfText, Store};
use sha2::{Digest, Sha256};
use std::path::{Path, PathBuf};
use tempfile::TempDir;

struct Setup {
    /// Where the files to import are written. Not the library's folder.
    outside: TempDir,
    library: TempDir,
    store: Store,
}

fn setup() -> Setup {
    let library = tempfile::tempdir().unwrap();
    let store = Store::open(library.path()).unwrap();
    Setup { outside: tempfile::tempdir().unwrap(), library, store }
}

impl Setup {
    /// A file with a PDF's first bytes and `filler` after them.
    fn pdf(&self, name: &str, filler: &str) -> String {
        self.file(name, format!("%PDF-1.4\n{filler}").as_bytes())
    }

    fn file(&self, name: &str, bytes: &[u8]) -> String {
        let path = self.outside.path().join(name);
        std::fs::write(&path, bytes).unwrap();
        path.to_string_lossy().into_owned()
    }

    fn import(&self, name: &str, filler: &str, pages: &[&str]) -> Note {
        self.store.import_pdf(&self.pdf(name, filler), None, text(pages)).unwrap()
    }

    /// Every file under the library's `files` folder, by its path from
    /// there, with a `/` between its parts whatever the system writes.
    fn kept_files(&self) -> Vec<String> {
        fn walk(folder: &Path, root: &Path, found: &mut Vec<String>) {
            let Ok(entries) = std::fs::read_dir(folder) else { return };
            for entry in entries.flatten() {
                let path = entry.path();
                if path.is_dir() {
                    walk(&path, root, found);
                } else {
                    let parts: Vec<_> = path.strip_prefix(root).unwrap().iter().map(|part| part.to_string_lossy()).collect();
                    found.push(parts.join("/"));
                }
            }
        }
        let root = self.library.path().join("files");
        let mut found = Vec::new();
        walk(&root, &root, &mut found);
        found.sort();
        found
    }

    fn count(&self, table: &str) -> i64 {
        let connection = rusqlite::Connection::open(self.library.path().join("heracles.db")).unwrap();
        connection.query_row(&format!("SELECT COUNT(*) FROM {table}"), [], |row| row.get(0)).unwrap()
    }

    fn notebook(&self) -> Note {
        let mut notebooks: Vec<Note> =
            self.store.list_notes().unwrap().into_iter().filter(|note| note.kind == NoteKind::Notebook).collect();
        notebooks.sort_by_key(|note| note.position);
        notebooks.remove(0)
    }
}

fn text(pages: &[&str]) -> PdfText {
    PdfText { pages: pages.iter().map(|page| page.to_string()).collect(), copyable: true }
}

fn sha256(bytes: &[u8]) -> String {
    Sha256::digest(bytes).iter().map(|byte| format!("{byte:02x}")).collect()
}

fn refusal<T: std::fmt::Debug>(result: Result<T, CoreError>) -> String {
    match result {
        Err(CoreError::Invalid(why)) => why,
        other => panic!("expected a refusal, got {other:?}"),
    }
}

#[test]
fn a_pdf_is_kept_whole_and_named_by_its_hash() {
    let setup = setup();
    let source = setup.pdf("Ferry timetable.pdf", "the pages");
    let bytes = std::fs::read(&source).unwrap();
    let note = setup.store.import_pdf(&source, None, text(&["Ferry times"])).unwrap();

    assert_eq!(note.kind, NoteKind::Pdf);
    assert_eq!(note.title, "Ferry timetable");
    assert_eq!(note.parent_id.as_deref(), Some(setup.notebook().id.as_str()));

    let file = setup.store.note_file(&note.id).unwrap().expect("a PDF note has a file");
    let hash = sha256(&bytes);
    assert_eq!(file.note_id, note.id);
    assert_eq!(file.hash, hash);
    assert_eq!(file.mime, "application/pdf");
    assert_eq!(file.byte_count, bytes.len() as i64);
    assert!(file.copyable && file.has_text);
    let expected: PathBuf = setup.library.path().join("files").join(&hash[..2]).join(&hash);
    assert_eq!(file.path.as_deref().map(Path::new), Some(expected.as_path()));
    assert_eq!(std::fs::read(expected).unwrap(), bytes);
    assert_eq!(setup.kept_files(), [format!("{}/{hash}", &hash[..2])], "and nothing is left of the copying");
}

#[test]
fn its_text_is_what_search_finds() {
    let setup = setup();
    let note = setup.import("Ferry timetable.pdf", "x", &["Ferry times\nMorning 07:40", "Winter sailings"]);
    for word in ["morn", "winter", "timetable"] {
        let hits = setup.store.search_notes(word, 10).unwrap();
        assert_eq!(hits.len(), 1, "{word}");
        assert_eq!(hits[0].note.id, note.id);
        assert_eq!(hits[0].note.kind, NoteKind::Pdf, "a hit says it is a PDF");
    }
    assert!(setup.store.search_notes("page", 10).unwrap().is_empty(), "nothing was written in that the PDF does not say");
}

#[test]
fn the_note_is_stored_as_a_page() {
    let setup = setup();
    let note = setup.import("a.pdf", "x", &["words"]);
    let connection = rusqlite::Connection::open(setup.library.path().join("heracles.db")).unwrap();
    let stored: String = connection.query_row("SELECT kind FROM notes WHERE id = ?1", [&note.id], |row| row.get(0)).unwrap();
    assert_eq!(stored, "page");
    assert_eq!(setup.store.get_note(&note.id).unwrap().unwrap().kind, NoteKind::Pdf);
    let listed = setup.store.list_notes().unwrap().into_iter().find(|listed| listed.id == note.id).unwrap();
    assert_eq!(listed.kind, NoteKind::Pdf);
}

#[test]
fn the_same_file_twice_is_stored_once() {
    let setup = setup();
    let first = setup.import("a.pdf", "same bytes", &["one"]);
    let second = setup.import("b.pdf", "same bytes", &["one"]);
    assert_ne!(first.id, second.id);
    let hash = |note: &Note| setup.store.note_file(&note.id).unwrap().unwrap().hash;
    assert_eq!(hash(&first), hash(&second));
    assert_eq!(setup.count("files"), 1);
    assert_eq!(setup.count("note_files"), 2);
    assert_eq!(setup.kept_files().len(), 1);
}

#[test]
fn a_pdf_without_text_has_no_document_and_says_so() {
    let setup = setup();
    let note = setup.import("scan.pdf", "pictures of pages", &["", "  "]);
    assert!(!setup.store.note_file(&note.id).unwrap().unwrap().has_text);
    let document = setup.store.get_document(&note.id).unwrap().unwrap();
    assert_eq!(document.revision, 0);
    assert_eq!(setup.count("documents"), 0);
}

#[test]
fn what_the_file_says_about_copying_is_kept() {
    let setup = setup();
    let source = setup.pdf("statement.pdf", "x");
    let mut read = text(&["Account 1234"]);
    read.copyable = false;
    let note = setup.store.import_pdf(&source, None, read).unwrap();
    let file = setup.store.note_file(&note.id).unwrap().unwrap();
    assert!(!file.copyable);
    assert!(file.has_text);
}

#[test]
fn it_goes_where_it_is_told() {
    let setup = setup();
    let section = setup
        .store
        .create_note(NewNote { kind: Some(NoteKind::Section), title: Some("Papers".into()), ..NewNote::default() })
        .unwrap();
    let note = setup.store.import_pdf(&setup.pdf("a.pdf", "x"), Some(&section.id), text(&["one"])).unwrap();
    assert_eq!(note.parent_id.as_deref(), Some(section.id.as_str()));
    // A name that is all extension is no name.
    let unnamed = setup.store.import_pdf(&setup.pdf(".pdf", "y"), None, text(&[])).unwrap();
    assert_eq!(unnamed.title, "PDF");
}

#[test]
fn a_file_that_is_not_a_pdf_is_refused() {
    let setup = setup();
    assert_eq!(refusal(setup.store.import_pdf(&setup.file("x.pdf", b"hello"), None, text(&[]))), "not a PDF");
    assert_eq!(refusal(setup.store.import_pdf(&setup.file("empty.pdf", b""), None, text(&[]))), "not a PDF");
    // Some PDFs have a few bytes before their first line. Past 1,024 it is not one.
    let near = [vec![b' '; 1_019], b"%PDF-1.7\n".to_vec()].concat();
    assert!(setup.store.import_pdf(&setup.file("near.pdf", &near), None, text(&[])).is_ok());
    let far = [vec![b' '; 1_020], b"%PDF-1.7\n".to_vec()].concat();
    assert_eq!(refusal(setup.store.import_pdf(&setup.file("far.pdf", &far), None, text(&[]))), "not a PDF");
}

#[test]
fn nothing_is_left_behind_by_an_import_that_fails() {
    let setup = setup();
    let before = setup.store.list_notes().unwrap().len();
    assert!(setup.store.import_pdf(&setup.file("x.pdf", b"hello"), None, text(&["a"])).is_err());
    let no_parent = setup.store.import_pdf(&setup.pdf("a.pdf", "x"), Some("no such note"), text(&["a"]));
    assert!(matches!(no_parent, Err(CoreError::NotFound { .. })), "{no_parent:?}");
    assert!(setup.store.import_pdf(&setup.outside.path().join("missing.pdf").to_string_lossy(), None, text(&[])).is_err());

    assert_eq!(setup.kept_files(), Vec::<String>::new());
    assert_eq!(setup.count("files"), 0);
    assert_eq!(setup.count("note_files"), 0);
    assert_eq!(setup.store.list_notes().unwrap().len(), before);
}

#[test]
fn a_pdf_notes_text_cannot_be_changed() {
    let setup = setup();
    let note = setup.import("a.pdf", "x", &["what the PDF says"]);
    let before = setup.store.get_document(&note.id).unwrap().unwrap();
    let other = r#"{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"mine"}]}]}"#;
    assert_eq!(refusal(setup.store.save_document(&note.id, other, None)), "a PDF's text cannot be changed");
    assert_eq!(setup.store.get_document(&note.id).unwrap().unwrap(), before);
}

#[test]
fn import_file_sends_a_pdf_to_its_own_door() {
    let setup = setup();
    let before = setup.store.list_notes().unwrap().len();
    let refused = refusal(setup.store.import_file(&setup.pdf("a.PDF", "x"), None));
    assert_eq!(refused, "a PDF is imported with its text: use import_pdf");
    assert_eq!(setup.store.list_notes().unwrap().len(), before);
    assert!(heracles_core::import_extensions().contains(&"pdf".to_string()));
}

#[test]
fn the_file_comes_back_out_byte_for_byte() {
    let setup = setup();
    let source = setup.pdf("a.pdf", "every byte \u{0} of it");
    let note = setup.store.import_pdf(&source, None, text(&["a"])).unwrap();
    let out = setup.outside.path().join("out").join("copy.pdf");
    std::fs::create_dir_all(out.parent().unwrap()).unwrap();
    setup.store.export_note_file(&note.id, &out.to_string_lossy()).unwrap();
    assert_eq!(std::fs::read(&out).unwrap(), std::fs::read(&source).unwrap());

    let page = setup.store.create_note(NewNote::default()).unwrap();
    assert_eq!(refusal(setup.store.export_note_file(&page.id, &out.to_string_lossy())), "this note is not a PDF");
    assert_eq!(setup.store.note_file(&page.id).unwrap(), None);
    assert_eq!(setup.store.note_file("no such note").unwrap(), None);
}

#[test]
fn a_file_gone_from_the_folder_has_no_path() {
    let setup = setup();
    let note = setup.import("a.pdf", "x", &["a"]);
    let file = setup.store.note_file(&note.id).unwrap().unwrap();
    std::fs::remove_file(file.path.unwrap()).unwrap();
    let file = setup.store.note_file(&note.id).unwrap().unwrap();
    assert_eq!(file.path, None);
    let out = setup.outside.path().join("copy.pdf");
    assert!(setup.store.export_note_file(&note.id, &out.to_string_lossy()).is_err());
}

// A file goes with the last note that shows it.

impl Setup {
    fn path_of(&self, note: &Note) -> Option<String> {
        self.store.note_file(&note.id).unwrap().and_then(|file| file.path)
    }
}

#[test]
fn deleting_the_note_for_good_deletes_its_file() {
    let setup = setup();
    let note = setup.import("a.pdf", "x", &["one"]);
    let path = setup.path_of(&note).unwrap();
    setup.store.delete_note(&note.id).unwrap();
    assert!(!Path::new(&path).exists());
    assert_eq!(setup.count("files"), 0);
    assert_eq!(setup.count("note_files"), 0);
    assert_eq!(setup.kept_files(), Vec::<String>::new());
}

#[test]
fn emptying_the_trash_deletes_the_files_of_what_was_in_it() {
    let setup = setup();
    let gone = setup.import("gone.pdf", "one", &["one"]);
    let kept = setup.import("kept.pdf", "two", &["two"]);
    let gone_path = setup.path_of(&gone).unwrap();
    setup.store.trash_note(&gone.id).unwrap();
    setup.store.empty_trash().unwrap();
    assert!(!Path::new(&gone_path).exists());
    assert!(Path::new(&setup.path_of(&kept).unwrap()).exists());
    assert_eq!(setup.count("files"), 1);
}

#[test]
fn a_file_two_notes_show_stays_until_the_second_goes() {
    let setup = setup();
    let first = setup.import("a.pdf", "same bytes", &["one"]);
    let second = setup.import("b.pdf", "same bytes", &["one"]);
    let path = setup.path_of(&first).unwrap();

    setup.store.delete_note(&first.id).unwrap();
    assert!(Path::new(&path).exists(), "the other note still shows it");
    assert_eq!(setup.path_of(&second).as_deref(), Some(path.as_str()));
    assert_eq!(setup.count("files"), 1);

    setup.store.delete_note(&second.id).unwrap();
    assert!(!Path::new(&path).exists());
    assert_eq!(setup.count("files"), 0);
}

#[test]
fn a_duplicate_shows_the_same_file() {
    let setup = setup();
    let source = setup.pdf("statement.pdf", "x");
    let mut read = text(&["Winter sailings"]);
    read.copyable = false;
    let original = setup.store.import_pdf(&source, None, read).unwrap();
    let copy = setup.store.duplicate_note(&original.id).unwrap();

    assert_eq!(copy.kind, NoteKind::Pdf);
    assert_eq!(copy.title, "statement (copy)");
    let (first, second) = (
        setup.store.note_file(&original.id).unwrap().unwrap(),
        setup.store.note_file(&copy.id).unwrap().unwrap(),
    );
    assert_eq!(first.hash, second.hash);
    assert!(!second.copyable, "what the file says about copying goes with it");
    assert!(second.has_text);
    assert_eq!(setup.store.search_notes("winter", 10).unwrap().len(), 2);

    setup.store.delete_note(&original.id).unwrap();
    assert!(Path::new(&setup.path_of(&copy).unwrap()).exists());
}

#[test]
fn deleting_a_section_takes_the_files_of_the_pdfs_in_it() {
    let setup = setup();
    let section = setup
        .store
        .create_note(NewNote { kind: Some(NoteKind::Section), title: Some("Papers".into()), ..NewNote::default() })
        .unwrap();
    let inside = setup.store.import_pdf(&setup.pdf("in.pdf", "one"), Some(&section.id), text(&["one"])).unwrap();
    let outside = setup.import("out.pdf", "two", &["two"]);
    let inside_path = setup.path_of(&inside).unwrap();

    setup.store.delete_note(&section.id).unwrap();
    assert!(!Path::new(&inside_path).exists());
    assert!(Path::new(&setup.path_of(&outside).unwrap()).exists());
    assert_eq!(setup.count("files"), 1);
}

#[test]
fn trashing_a_note_keeps_its_file() {
    let setup = setup();
    let note = setup.import("a.pdf", "x", &["one"]);
    setup.store.trash_note(&note.id).unwrap();
    assert!(Path::new(&setup.path_of(&note).unwrap()).exists());
    setup.store.restore_note(&note.id).unwrap();
    assert!(Path::new(&setup.path_of(&note).unwrap()).exists());
    assert_eq!(setup.store.get_note(&note.id).unwrap().unwrap().kind, NoteKind::Pdf);
}

#[test]
fn deleting_a_page_deletes_no_file() {
    let setup = setup();
    let pdf = setup.import("a.pdf", "x", &["one"]);
    let page = setup.store.create_note(NewNote::default()).unwrap();
    setup.store.delete_note(&page.id).unwrap();
    setup.store.trash_note(&setup.store.create_note(NewNote::default()).unwrap().id).unwrap();
    setup.store.empty_trash().unwrap();
    assert!(Path::new(&setup.path_of(&pdf).unwrap()).exists());
    assert_eq!(setup.count("files"), 1);
}

#[test]
fn a_file_already_gone_does_not_stop_its_note_being_deleted() {
    let setup = setup();
    let note = setup.import("a.pdf", "x", &["one"]);
    std::fs::remove_file(setup.path_of(&note).unwrap()).unwrap();
    setup.store.delete_note(&note.id).unwrap();
    assert_eq!(setup.count("files"), 0);
    assert_eq!(setup.store.get_note(&note.id).unwrap(), None);
}

// A page of its text.

impl Setup {
    /// The titles of a note's children, in order.
    fn children(&self, parent: &str) -> Vec<String> {
        let mut notes: Vec<Note> =
            self.store.list_notes().unwrap().into_iter().filter(|note| note.parent_id.as_deref() == Some(parent)).collect();
        notes.sort_by_key(|note| note.position);
        notes.into_iter().map(|note| note.title).collect()
    }

    fn page(&self, title: &str) -> Note {
        self.store.create_note(NewNote { title: Some(title.into()), ..NewNote::default() }).unwrap()
    }
}

#[test]
fn a_page_is_made_of_a_pdfs_text() {
    let setup = setup();
    setup.page("A");
    let pdf = setup.import("Ferry timetable.pdf", "x", &["Ferry times\nMorning 07:40", "Winter sailings"]);
    setup.page("B");

    let made = setup.store.page_from_pdf(&pdf.id).unwrap();
    assert_eq!(made.kind, NoteKind::Page);
    assert_eq!(made.title, "Ferry timetable (text)");
    assert_eq!(made.parent_id, pdf.parent_id);
    assert_eq!(setup.children(&setup.notebook().id), ["A", "Ferry timetable", "Ferry timetable (text)", "B"]);

    let content = setup.store.get_document(&made.id).unwrap().unwrap().content;
    assert!(content.contains("Morning 07:40") && content.contains("Winter sailings"), "{content}");
    assert!(content.contains("horizontalRule"), "the divider between the pages comes too");
    assert!(!content.contains("pdfPage"), "the page numbers stay with the PDF: {content}");
    assert_eq!(setup.store.note_file(&made.id).unwrap(), None, "it is a page like any other");
    // And so it can be written in.
    let other = r#"{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"mine"}]}]}"#;
    setup.store.save_document(&made.id, other, None).unwrap();
}

#[test]
fn the_pdf_is_as_it_was_afterwards() {
    let setup = setup();
    let pdf = setup.import("a.pdf", "x", &["one", "two"]);
    let before = (setup.store.get_document(&pdf.id).unwrap(), setup.store.note_file(&pdf.id).unwrap());
    setup.store.page_from_pdf(&pdf.id).unwrap();
    assert_eq!((setup.store.get_document(&pdf.id).unwrap(), setup.store.note_file(&pdf.id).unwrap()), before);
    assert_eq!(setup.store.get_note(&pdf.id).unwrap().unwrap().kind, NoteKind::Pdf);
}

#[test]
fn a_pdf_with_too_much_text_for_a_page_makes_pages_inside_one() {
    let setup = setup();
    let pages: Vec<String> = (1..=450).map(|page| format!("Sheet {page}")).collect();
    let source = setup.pdf("Manual.pdf", "x");
    let pdf = setup.store.import_pdf(&source, None, PdfText { pages, copyable: true }).unwrap();

    let made = setup.store.page_from_pdf(&pdf.id).unwrap();
    assert_eq!(made.title, "Manual (text)");
    assert_eq!(setup.children(&made.id), ["Pages 1 to 200", "Pages 201 to 400", "Pages 401 to 450"]);
    let own = setup.store.get_document(&made.id).unwrap().unwrap().content;
    assert!(!own.contains("Sheet"), "the page that holds them is empty: {own}");
    assert_eq!(setup.store.search_notes("Sheet 201", 10).unwrap().iter().filter(|hit| hit.note.title == "Pages 201 to 400").count(), 1);
    assert_eq!(setup.children(&setup.notebook().id), ["Manual", "Manual (text)"]);
}

#[test]
fn a_pdf_that_forbids_copying_makes_no_page_and_no_markdown() {
    let setup = setup();
    let source = setup.pdf("statement.pdf", "x");
    let pdf = setup.store.import_pdf(&source, None, PdfText { pages: vec!["Account 1234".into()], copyable: false }).unwrap();
    let before = setup.store.list_notes().unwrap().len();

    let why = "this PDF does not allow its text to be copied";
    assert_eq!(refusal(setup.store.page_from_pdf(&pdf.id)), why);
    let out = setup.outside.path().join("statement.md");
    assert_eq!(refusal(setup.store.export_markdown(&pdf.id, &out.to_string_lossy())), why);
    assert!(!out.exists());
    assert_eq!(setup.store.list_notes().unwrap().len(), before);
    assert_eq!(setup.store.search_notes("account", 10).unwrap().len(), 1, "it is still found by its words");
}

#[test]
fn a_pdf_with_no_text_makes_no_page() {
    let setup = setup();
    let pdf = setup.import("scan.pdf", "x", &["", ""]);
    assert_eq!(refusal(setup.store.page_from_pdf(&pdf.id)), "this PDF has no text to make a page of");
}

#[test]
fn only_a_pdf_out_of_the_trash_makes_a_page() {
    let setup = setup();
    let page = setup.page("A");
    assert_eq!(refusal(setup.store.page_from_pdf(&page.id)), "this note is not a PDF");
    assert!(matches!(setup.store.page_from_pdf("no such note"), Err(CoreError::NotFound { .. })));
    let pdf = setup.import("a.pdf", "x", &["one"]);
    setup.store.trash_note(&pdf.id).unwrap();
    assert_eq!(refusal(setup.store.page_from_pdf(&pdf.id)), "this PDF is in the trash");
}

#[test]
fn a_pdf_that_allows_copying_exports_its_text_as_markdown() {
    let setup = setup();
    let pdf = setup.import("a.pdf", "x", &["Ferry times\nMorning 07:40", "Winter"]);
    let out = setup.outside.path().join("a.md");
    setup.store.export_markdown(&pdf.id, &out.to_string_lossy()).unwrap();
    let markdown = std::fs::read_to_string(out).unwrap();
    assert!(markdown.contains("Morning 07:40") && markdown.contains("Winter"), "{markdown}");
    assert!(!markdown.contains("pdfPage"));
}

#[test]
fn the_last_note_in_its_parent_gets_its_page_after_it() {
    let setup = setup();
    let pdf = setup.import("a.pdf", "x", &["one"]);
    setup.store.page_from_pdf(&pdf.id).unwrap();
    setup.store.page_from_pdf(&pdf.id).unwrap();
    assert_eq!(setup.children(&setup.notebook().id), ["a", "a (text)", "a (text)"]);
}

// A PDF made to do harm: a few kilobytes that say each page holds a
// hundred thousand paragraphs of one letter.

#[test]
fn a_pdf_whose_text_is_mostly_line_ends_is_kept_small_and_makes_pages_that_can_be_opened() {
    let setup = setup();
    let page = "a\n\n".repeat(100_000);
    let pages = vec![page; 64];
    let source = setup.pdf("hostile.pdf", "x");
    let pdf = setup.store.import_pdf(&source, None, PdfText { pages, copyable: true }).unwrap();

    let stored = setup.store.get_document(&pdf.id).unwrap().unwrap().content.len();
    assert!(stored <= 24 * 1024 * 1024, "the note's document is {stored} bytes");

    let made = setup.store.page_from_pdf(&pdf.id).unwrap();
    let inside: Vec<Note> =
        setup.store.list_notes().unwrap().into_iter().filter(|note| note.parent_id.as_deref() == Some(made.id.as_str())).collect();
    assert!(!inside.is_empty());
    for page in &inside {
        let content = setup.store.get_document(&page.id).unwrap().unwrap().content;
        assert!(content.len() <= 2 * 1024 * 1024, "{} is {} bytes", page.title, content.len());
        let blocks = serde_json::from_str::<serde_json::Value>(&content).unwrap()["content"].as_array().map_or(0, Vec::len);
        assert!(blocks <= 400, "{} has {blocks} blocks", page.title);
    }
}
