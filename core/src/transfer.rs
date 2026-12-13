//! Bringing files in as notes, and writing notes out as files.

use crate::doc::html::{HtmlOptions, html_to_doc, url_scheme};
use crate::doc::markdown::{doc_to_markdown, markdown_to_doc};
use crate::doc::{Document, Node};
use crate::error::{CoreError, Result};
use crate::formats::csv::csv_to_doc;
use crate::formats::docx::docx_to_doc;
use crate::formats::pdf::{made_pages, pdf_text_document};
use crate::formats::xlsx::xlsx_pages;
use crate::formats::{MAX_FILE_BYTES, Pages, ReadError};
use crate::model::{NewNote, Note, NoteKind, PdfText};
use crate::store::{PDF_MIME, Store, image_hash, percent_decode};
use std::path::{Path, PathBuf};

/// The largest picture an import will read in.
const MAX_IMAGE_BYTES: u64 = 64 * 1024 * 1024;

/// The picture types an import reads in, by file extension. A file of any
/// other type is never read, whatever the document says about it.
const IMAGE_TYPES: &[(&str, &str)] = &[
    ("png", "image/png"),
    ("jpg", "image/jpeg"),
    ("jpeg", "image/jpeg"),
    ("gif", "image/gif"),
    ("webp", "image/webp"),
    ("svg", "image/svg+xml"),
    ("bmp", "image/bmp"),
    ("tif", "image/tiff"),
    ("tiff", "image/tiff"),
    ("avif", "image/avif"),
    ("heic", "image/heic"),
];

/// The extensions `import_file` reads, by the kind of file each is. A file
/// with any other extension is read as Markdown, as it always was.
const MARKDOWN_EXTENSIONS: &[&str] = &["md", "markdown", "mdown", "mkd", "mkdn", "txt"];
const HTML_EXTENSIONS: &[&str] = &["html", "htm"];
const OTHER_EXTENSIONS: &[&str] = &["docx", "xlsx", "xlsm", "csv", "tsv", "tab"];
/// Read by `import_pdf`, which is given the text with the file.
const PDF_EXTENSIONS: &[&str] = &["pdf"];

/// Why a PDF's text is not made into a page or written out as Markdown,
/// when the PDF itself says it may not be copied.
const NOT_COPYABLE: &str = "this PDF does not allow its text to be copied";

/// The file extensions that can be imported, lowercase and without the
/// dot, for an open panel to offer. `import_file` reads all but `pdf`,
/// which goes to `import_pdf`.
#[uniffi::export]
pub fn import_extensions() -> Vec<String> {
    [MARKDOWN_EXTENSIONS, HTML_EXTENSIONS, OTHER_EXTENSIONS, PDF_EXTENSIONS]
        .concat()
        .into_iter()
        .map(String::from)
        .collect()
}

/// What a note made from a file is called: the file's name without its
/// extension. ".md" has no name before the dot. Rust calls the whole of it
/// the stem.
fn title_for(path: &Path) -> Option<&str> {
    path.file_stem()
        .and_then(|stem| stem.to_str())
        .map(str::trim)
        .filter(|stem| !stem.is_empty() && !stem.starts_with('.'))
}

/// A file's bytes, unless it is larger than a reader is ever given.
fn read_within_limit(path: &Path) -> Result<Vec<u8>> {
    if std::fs::metadata(path)?.len() > MAX_FILE_BYTES {
        return Err(ReadError::TooLarge.into());
    }
    Ok(std::fs::read(path)?)
}

/// Convert HTML into document JSON, by the same rules as an import. For
/// content pasted into the editor.
#[uniffi::export]
pub fn html_to_document(html: &str) -> String {
    html_to_doc(html, HtmlOptions { collapse_deep_headings: true }).to_json()
}

/// The file a document's image `src` names, if it names a local one.
fn local_image_file(src: &str, folder: &Path) -> Option<PathBuf> {
    let path = match url_scheme(src).as_deref() {
        Some("file") => file_url_path(&src[5..])?,
        Some(_) => return None,
        None => folder.join(decoded(src.split(['?', '#']).next().unwrap_or(src))),
    };
    let extension = path.extension()?.to_str()?.to_ascii_lowercase();
    IMAGE_TYPES.iter().any(|(known, _)| *known == extension).then_some(path)
}

/// The path a `file:` URL names, given what follows the scheme. `None` when
/// the URL names a file on another machine: only this one's files are read.
fn file_url_path(rest: &str) -> Option<PathBuf> {
    let path = match rest.strip_prefix("//") {
        Some(after) => {
            let (host, path) = after.split_at(after.find('/').unwrap_or(after.len()));
            if !host.is_empty() && !host.eq_ignore_ascii_case("localhost") {
                return None;
            }
            path
        }
        None => rest,
    };
    let path = decoded(path);
    // Windows writes a drive as `file:///C:/…`, with a slash before the
    // drive letter that is not part of the path.
    let bytes = path.as_bytes();
    let has_drive = bytes.len() >= 3 && bytes[0] == b'/' && bytes[1].is_ascii_alphabetic() && bytes[2] == b':';
    Some(PathBuf::from(if cfg!(windows) && has_drive { &path[1..] } else { &path[..] }))
}

fn decoded(path: &str) -> String {
    String::from_utf8_lossy(&percent_decode(path)).into_owned()
}

/// The type of a picture by its file extension, for the kinds an import
/// brings in.
pub(crate) fn image_mime(extension: &str) -> Option<&'static str> {
    let extension = extension.to_ascii_lowercase();
    IMAGE_TYPES.iter().find(|(known, _)| *known == extension).map(|(_, mime)| *mime)
}

fn mime_for(path: &Path) -> Option<&'static str> {
    let extension = path.extension()?.to_str()?.to_ascii_lowercase();
    IMAGE_TYPES.iter().find(|(known, _)| *known == extension).map(|(_, mime)| *mime)
}

fn extension_for(mime: &str) -> &'static str {
    IMAGE_TYPES.iter().find(|(_, known)| *known == mime).map_or("bin", |(extension, _)| extension)
}

impl Store {
    /// Read the local pictures a freshly converted document refers to into
    /// the image store. One that is missing, too large, or not a picture is
    /// left as the document wrote it.
    fn adopt_local_images(&self, node: &mut Node, folder: &Path) {
        if node.kind == "image" {
            let file = node.attrs.get("src").and_then(|src| src.as_str()).and_then(|src| local_image_file(src, folder));
            let stored = file.and_then(|file| {
                let small_enough = std::fs::metadata(&file).is_ok_and(|meta| meta.len() <= MAX_IMAGE_BYTES);
                let bytes = small_enough.then(|| std::fs::read(&file).ok()).flatten()?;
                self.store_image(&bytes, mime_for(&file)?).ok()
            });
            if let Some(image) = stored {
                node.attrs.insert("src".to_string(), image.url.into());
            }
        }
        for child in &mut node.content {
            self.adopt_local_images(child, folder);
        }
    }

    /// Create a page from a file. The page is named for the file.
    ///
    /// A Word document, an Excel workbook, or a CSV or TSV file is read by
    /// its own reader, which opens nothing but the file. Anything else is
    /// read as HTML or as Markdown, and the images it refers to beside it
    /// are brought into the image store.
    ///
    /// A workbook too big for one page becomes a page for each sheet, inside
    /// the page that is returned.
    pub fn import_file(&self, path: &str, parent_id: Option<&str>) -> Result<Note> {
        let path = Path::new(path);
        let extension =
            path.extension().and_then(|extension| extension.to_str()).unwrap_or_default().to_ascii_lowercase();
        if PDF_EXTENSIONS.contains(&extension.as_str()) {
            // The core cannot read a PDF's text by itself, and one imported
            // without its text would be one that search never finds.
            return Err(CoreError::invalid("a PDF is imported with its text: use import_pdf"));
        }
        let one_page = |document: Document| Pages { document, children: Vec::new() };
        let pages = match extension.as_str() {
            "docx" => {
                let mut keep = |bytes: &[u8], mime: &str| self.store_image(bytes, mime).ok().map(|image| image.url);
                one_page(docx_to_doc(&read_within_limit(path)?, &mut keep)?)
            }
            "xlsx" | "xlsm" => xlsx_pages(&read_within_limit(path)?)?,
            "csv" | "tsv" | "tab" => one_page(csv_to_doc(&read_within_limit(path)?, &extension)),
            _ => {
                let text = String::from_utf8_lossy(&std::fs::read(path)?).into_owned();
                let mut document: Document = if HTML_EXTENSIONS.contains(&extension.as_str()) {
                    html_to_doc(&text, HtmlOptions { collapse_deep_headings: true })
                } else {
                    markdown_to_doc(&text)
                };
                self.adopt_local_images(&mut document.root, path.parent().unwrap_or(Path::new(".")));
                one_page(document)
            }
        };

        let title = title_for(path);
        self.create_pages(parent_id, title, pages)
    }

    /// Make the page a file became, and the pages inside it when it became
    /// more than one. Returns the first.
    fn create_pages(&self, parent_id: Option<&str>, title: Option<&str>, pages: Pages) -> Result<Note> {
        let page = |parent_id: Option<&str>, title: Option<&str>, mut document: Document| {
            document.ensure_block_ids();
            self.create_note(NewNote {
                kind: Some(NoteKind::Page),
                parent_id: parent_id.map(String::from),
                title: title.map(String::from),
                icon: None,
                content: Some(document.to_json()),
            })
        };
        let note = page(parent_id, title, pages.document)?;
        for (name, document) in pages.children {
            page(Some(&note.id), Some(&name), document)?;
        }
        Ok(note)
    }

    /// Keep a PDF whole in the library and make the note that shows it,
    /// named for the file. `text` is what the app read from it: the note's
    /// document is that text, which is what search finds it by.
    pub fn import_pdf(&self, path: &str, parent_id: Option<&str>, text: PdfText) -> Result<Note> {
        let path = Path::new(path);
        let incoming = self.copy_in_pdf(path)?;
        let title = title_for(path).unwrap_or(NoteKind::Pdf.default_title());
        self.create_file_note(incoming, PDF_MIME, parent_id, title, pdf_text_document(&text.pages), text.copyable)
    }

    /// Write a note's content to `destination` as Markdown. Its images are
    /// copied into a folder beside the file and linked from there.
    pub fn export_markdown(&self, note_id: &str, destination: &str) -> Result<()> {
        let stored = self.get_document(note_id)?.ok_or_else(|| CoreError::not_found("note", note_id))?;
        if self.note_file(note_id)?.is_some_and(|file| !file.copyable) {
            return Err(CoreError::invalid(NOT_COPYABLE));
        }
        let mut document = Document::from_json(&stored.content)?;

        let destination = Path::new(destination);
        let folder = destination.parent().unwrap_or(Path::new("."));
        std::fs::create_dir_all(folder)?;
        let assets = destination.with_extension("assets");
        self.copy_images_out(&mut document.root, &assets)?;
        std::fs::write(destination, doc_to_markdown(&document))?;
        Ok(())
    }

    /// Copy each stored image a document shows into `assets`, and point the
    /// document at the copy by a path relative to the exported file.
    fn copy_images_out(&self, node: &mut Node, assets: &Path) -> Result<()> {
        if node.kind == "image" {
            let src = node.attrs.get("src").and_then(|src| src.as_str()).unwrap_or_default();
            let image = if image_hash(src).is_some() { self.get_image(src)? } else { None };
            let file = match &image {
                Some(image) => self.image_path(&image.hash)?,
                None => None,
            };
            if let (Some(image), Some(file)) = (image, file) {
                std::fs::create_dir_all(assets)?;
                let name = format!("{}.{}", image.hash, extension_for(&image.mime));
                std::fs::copy(file, assets.join(&name))?;
                let folder = assets.file_name().map(|folder| folder.to_string_lossy()).unwrap_or_default();
                node.attrs.insert("src".to_string(), format!("{folder}/{name}").into());
            }
        }
        for child in &mut node.content {
            self.copy_images_out(child, assets)?;
        }
        Ok(())
    }
}

#[uniffi::export]
impl Store {
    /// Make an ordinary page of a PDF's text, to edit: right after the PDF
    /// in the tree, and named for it. The PDF is left as it was.
    ///
    /// A PDF with more text than a page should hold becomes a page with
    /// pages inside it, each a run of the PDF's pages. A PDF that has no
    /// text, or that forbids its text being copied, is refused.
    pub fn page_from_pdf(&self, note_id: &str) -> Result<Note> {
        let note = self.get_note(note_id)?.ok_or_else(|| CoreError::not_found("note", note_id))?;
        let file = self.note_file(note_id)?.ok_or_else(|| CoreError::invalid("this note is not a PDF"))?;
        if note.trashed {
            return Err(CoreError::invalid("this PDF is in the trash"));
        }
        if !file.copyable {
            return Err(CoreError::invalid(NOT_COPYABLE));
        }
        if !file.has_text {
            return Err(CoreError::invalid("this PDF has no text to make a page of"));
        }
        let stored = self.get_document(note_id)?.ok_or_else(|| CoreError::not_found("note", note_id))?;
        let pages = made_pages(&Document::from_json(&stored.content)?);

        let after = self.next_sibling(&note)?;
        let title = format!("{} (text)", note.title);
        let page = self.create_pages(note.parent_id.as_deref(), Some(&title), pages)?;
        self.move_note(&page.id, note.parent_id.as_deref(), after.as_deref())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_file_url_with_another_machine_in_it_is_not_local() {
        assert_eq!(file_url_path("//fileserver/share/pic.png"), None);
    }

    #[test]
    fn percent_encoding_is_undone() {
        let path = file_url_path("///tmp/my%20pic.png").unwrap();
        assert!(path.to_string_lossy().ends_with("my pic.png"));
    }

    #[cfg(unix)]
    #[test]
    fn unix_file_urls_name_absolute_paths() {
        for url in ["///tmp/a/pic.png", "//localhost/tmp/a/pic.png", "/tmp/a/pic.png"] {
            assert_eq!(file_url_path(url), Some(PathBuf::from("/tmp/a/pic.png")), "{url}");
        }
    }

    #[cfg(windows)]
    #[test]
    fn windows_file_urls_name_a_drive() {
        for url in ["///C:/Users/a/pic.png", "//localhost/C:/Users/a/pic.png", "/C:/Users/a/pic.png"] {
            assert_eq!(file_url_path(url), Some(PathBuf::from("C:/Users/a/pic.png")), "{url}");
        }
        assert_eq!(file_url_path("///c:/a/pic.png"), Some(PathBuf::from("c:/a/pic.png")));
    }
}
