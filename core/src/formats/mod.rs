//! Reading files that other programs write: CSV, Excel workbooks and Word
//! documents. A PDF is not read here: `pdf` takes the text the app read.
//!
//! Each reader is given the bytes of a file and gives back a document. None
//! opens anything outside those bytes and none reaches a network. What a
//! reader takes from its format is listed at the top of its file, and what
//! it leaves out is a kind of thing, never an odd case.

pub mod csv;
pub mod docx;
pub mod numfmt;
pub mod pdf;
pub mod xlsx;
mod xml;
pub mod zip;

use crate::doc::Document;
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
