//! Reading files that other programs write: CSV, Excel workbooks, Word
//! documents, and the mind maps of OPML, FreeMind and XMind. A PDF is not read here: `pdf` takes the text the app read.
//!
//! Each reader is given the bytes of a file and gives back a document. None
//! opens anything outside those bytes and none reaches a network. What a
//! reader takes from its format is listed at the top of its file, and what
//! it leaves out is a kind of thing, never an odd case.

pub mod csv;
pub mod docx;
pub mod freemind;
pub mod numfmt;
pub mod opml;
pub mod pdf;
pub mod xlsx;
pub mod xmind;
mod xml;
pub mod zip;

use crate::doc::html::url_scheme;
use crate::doc::{Document, Node};
use crate::error::CoreError;

/// The largest file a reader is given.
pub const MAX_FILE_BYTES: u64 = 256 * 1024 * 1024;

/// The most one part of a zip may unpack to.
pub const MAX_PART_BYTES: usize = 64 * 1024 * 1024;

/// The most all the parts read from one zip may unpack to. A file is never
/// worth more work than this, however many small parts it claims.
pub const MAX_UNPACKED_BYTES: usize = 1024 * 1024 * 1024;

/// Why a file could not be read. The words are shown to the person who
/// tried to import it, after the file's name.
#[derive(Debug, Clone, PartialEq, Eq, thiserror::Error)]
pub enum ReadError {
    #[error("too large to import")]
    TooLarge,
    /// The file is not what its name says. A Word or Excel file with a
    /// password on it is one of these: it is not a zip at all.
    #[error("not {0}, or protected with a password")]
    NotThisKind(&'static str),
    #[error("the file is damaged: {0}")]
    Damaged(String),
}

impl ReadError {
    pub(crate) fn damaged(what: impl Into<String>) -> ReadError {
        ReadError::Damaged(what.into())
    }
}

impl From<ReadError> for CoreError {
    fn from(error: ReadError) -> CoreError {
        CoreError::Invalid(error.to_string())
    }
}

/// What one file becomes: a page, and for a workbook too big for one page,
/// a page for each sheet to go inside it.
#[derive(Debug, Clone, PartialEq)]
pub struct Pages {
    pub document: Document,
    /// Each with its title.
    pub children: Vec<(String, Document)>,
}

/// A link, when it leads to the web or to mail. A mind map's reader keeps
/// no other kind: one would open a file or run something.
pub(crate) fn web_link(href: &str) -> Option<String> {
    let href = href.trim();
    matches!(url_scheme(href).as_deref(), Some("http" | "https" | "mailto")).then(|| href.to_string())
}

/// A paragraph for each line of `text`, the blank lines at either end
/// left out, as a mind map's reader makes a note of plain text.
pub(crate) fn paragraphs(text: &str) -> Vec<Node> {
    let lines: Vec<&str> = text.lines().collect();
    let first = lines.iter().position(|line| !line.trim().is_empty());
    let last = lines.iter().rposition(|line| !line.trim().is_empty());
    let (Some(first), Some(last)) = (first, last) else { return Vec::new() };
    lines[first..=last]
        .iter()
        .map(|line| {
            let paragraph = Node::new("paragraph");
            if line.is_empty() { paragraph } else { paragraph.with_content(vec![Node::text(*line, Vec::new())]) }
        })
        .collect()
}
