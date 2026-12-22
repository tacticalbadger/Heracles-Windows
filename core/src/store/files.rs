//! The file store: files kept whole, named by the hash of their bytes.
//!
//! A PDF is kept as the file it was, beside the images, and a note shows
//! it. The note is a page underneath, whose document is the PDF's text, so
//! search finds it as it finds any page. What makes it a PDF is its row in
//! `note_files`.
//!
//! A file is never held in memory. It is copied a piece at a time into
//! `files/incoming`, hashed as it goes, and moved to its place when whole.

use super::notes::{NoteRow, first_notebook, insert_note, next_position, require_note};
use super::{Changes, Store, new_id, now, query_ids, query_optional};
use crate::doc::Document;
use crate::error::{CoreError, Result};
use crate::formats::{MAX_FILE_BYTES, ReadError};
use crate::model::{Note, NoteFile, NoteKind};
use rusqlite::{Connection, params};
use sha2::{Digest, Sha256};
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::time::Duration;

/// The folder inside the data directory that holds the kept files.
const FILES_DIR: &str = "files";

/// The folder inside that one where a file is copied before it has a name.
const INCOMING_DIR: &str = "incoming";

/// How long a half-copied file is left in that folder before it is taken
/// for what a crash left behind.
pub(super) const INCOMING_KEPT: Duration = Duration::from_secs(24 * 60 * 60);

pub(crate) const PDF_MIME: &str = "application/pdf";

/// What every PDF has near its start, and how near.
const PDF_MARK: &[u8] = b"%PDF-";
const PDF_MARK_WITHIN: usize = 1024;

/// A file copied into the library and not yet in its place. Let go of
/// before it is placed, the copy is removed.
pub(crate) struct Incoming {
    hash: String,
    byte_count: u64,
    copy: Option<PathBuf>,
}

impl Drop for Incoming {
    fn drop(&mut self) {
        if let Some(copy) = self.copy.take() {
            let _ = std::fs::remove_file(copy);
        }
    }
}

impl Store {
    pub(super) fn file_path(&self, hash: &str) -> PathBuf {
        // Two levels, as the images are kept.
        self.data_dir.join(FILES_DIR).join(&hash[..2]).join(hash)
    }

    pub(super) fn incoming_dir(&self) -> PathBuf {
        self.data_dir.join(FILES_DIR).join(INCOMING_DIR)
    }

    /// Copy a PDF into the library, without yet giving it its place.
    pub(crate) fn copy_in_pdf(&self, path: &Path) -> Result<Incoming> {
        self.copy_in(path, MAX_FILE_BYTES)
    }

    /// Copy a file of at most `limit` bytes into `files/incoming`, a piece
    /// at a time, working out its hash on the way. A file that is not a PDF
    /// is refused before any of it is copied.
    fn copy_in(&self, path: &Path, limit: u64) -> Result<Incoming> {
        let mut source = std::fs::File::open(path)?;
        if source.metadata()?.len() > limit {
            return Err(ReadError::TooLarge.into());
        }
        let mut head = vec![0; PDF_MARK_WITHIN];
        let mut filled = 0;
        while filled < head.len() {
            match source.read(&mut head[filled..])? {
                0 => break,
                read => filled += read,
            }
        }
        head.truncate(filled);
        if !head.windows(PDF_MARK.len()).any(|window| window == PDF_MARK) {
            return Err(CoreError::invalid("not a PDF"));
        }

        let folder = self.incoming_dir();
        std::fs::create_dir_all(&folder)?;
        let copy = folder.join(new_id());
        let mut target = std::fs::File::create(&copy)?;
        // From here on, a failure takes the copy away with it.
        let mut incoming = Incoming { hash: String::new(), byte_count: 0, copy: Some(copy) };
        let mut hasher = Sha256::new();
        let mut piece = head;
        loop {
            incoming.byte_count += piece.len() as u64;
            // The file can have grown since it was measured.
            if incoming.byte_count > limit {
                return Err(ReadError::TooLarge.into());
            }
            hasher.update(&piece);
            target.write_all(&piece)?;
            piece.resize(64 * 1024, 0);
            let read = source.read(&mut piece)?;
            if read == 0 {
                break;
            }
            piece.truncate(read);
        }
        // On the disk before it is given a name that promises all of it.
        target.sync_all()?;
        incoming.hash = hasher.finalize().iter().map(|byte| format!("{byte:02x}")).collect();
        Ok(incoming)
    }

    /// Move a copied file to its place. If the same bytes are there
    /// already, they stay and the copy goes.
    fn place(&self, incoming: &mut Incoming) -> Result<()> {
        let file = self.file_path(&incoming.hash);
        if file.exists() {
            return Ok(());
        }
        let Some(copy) = incoming.copy.take() else { return Ok(()) };
        std::fs::create_dir_all(file.parent().expect("a kept file always has a folder"))?;
        if let Err(error) = std::fs::rename(&copy, &file) {
            incoming.copy = Some(copy);
            return Err(error.into());
        }
        Ok(())
    }

    /// Make the note that shows a copied file, in one write: the note, the
    /// file's record, and the document that holds its text when it has any.
    pub(crate) fn create_file_note(
        &self,
        mut incoming: Incoming,
        mime: &str,
        parent_id: Option<&str>,
        title: &str,
        document: Option<Document>,
        copyable: bool,
    ) -> Result<Note> {
        self.write(|tx, changes| {
            let parent_id = match parent_id {
                Some(parent_id) => Some(require_note(tx, parent_id)?.id),
                None => first_notebook(tx)?,
            };
            let id = new_id();
            insert_note(
                tx,
                NoteRow {
                    id: &id,
                    kind: NoteKind::Pdf,
                    parent_id: parent_id.as_deref(),
                    title,
                    icon: None,
                    position: next_position(tx, parent_id.as_deref())?,
                    now: &now(),
                },
            )?;
            tx.execute(
                "INSERT OR IGNORE INTO files (hash, mime, byte_count, created_at) VALUES (?1, ?2, ?3, ?4)",
                params![incoming.hash, mime, incoming.byte_count as i64, now()],
            )?;
            tx.execute(
                "INSERT INTO note_files (note_id, hash, copyable) VALUES (?1, ?2, ?3)",
                params![id, incoming.hash, copyable],
            )?;
            if let Some(mut document) = document {
                document.ensure_block_ids();
                self.write_document(tx, &id, document)?;
            }
            // Last, so that nothing but the commit itself can fail after
            // the file has its name.
            self.place(&mut incoming)?;
            changes.note(&id);
            require_note(tx, &id)
        })
    }

    /// Forget every file that no note shows any longer, and have it deleted
    /// when this write is committed. For the writes that delete notes for
    /// good: nothing else lets go of a file.
    pub(super) fn forget_unshown_files(&self, connection: &Connection, changes: &mut Changes) -> Result<()> {
        let unshown = query_ids(
            connection,
            "SELECT hash FROM files WHERE hash NOT IN (SELECT hash FROM note_files) ORDER BY hash",
            [],
        )?;
        for hash in unshown {
            connection.execute("DELETE FROM files WHERE hash = ?1", [&hash])?;
            // A library kept in a folder lets go of the folder's copy too,
            // at its next carry.
            connection.execute(
                "INSERT OR IGNORE INTO folder_let_go (hash)
                 SELECT ?1 WHERE EXISTS (SELECT 1 FROM folder_meta WHERE key = 'library')",
                [&hash],
            )?;
            changes.unlink(self.file_path(&hash));
        }
        Ok(())
    }

    /// Remove what is in `files/incoming` and was last written longer ago
    /// than `kept`: a copy that a crash, or a quit, left half made. Nothing
    /// there has a name anything knows it by.
    pub(super) fn clear_incoming(&self, kept: Duration) {
        let Ok(entries) = std::fs::read_dir(self.incoming_dir()) else { return };
        for entry in entries.flatten() {
            let age = entry.metadata().and_then(|meta| meta.modified()).ok().and_then(|written| written.elapsed().ok());
            if age.is_some_and(|age| age >= kept) {
                let _ = std::fs::remove_file(entry.path());
            }
        }
    }

    fn find_note_file(&self, connection: &Connection, note_id: &str) -> Result<Option<NoteFile>> {
        let found = query_optional(
            connection,
            "SELECT note_files.hash, files.mime, files.byte_count, note_files.copyable,
                    EXISTS (SELECT 1 FROM documents WHERE documents.note_id = note_files.note_id)
             FROM note_files JOIN files ON files.hash = note_files.hash
             WHERE note_files.note_id = ?1",
            [note_id],
            |row| {
                Ok(NoteFile {
                    note_id: note_id.to_string(),
                    hash: row.get(0)?,
                    mime: row.get(1)?,
                    byte_count: row.get(2)?,
                    copyable: row.get(3)?,
                    has_text: row.get(4)?,
                    path: None,
                })
            },
        )?;
        Ok(found.map(|mut file| {
            let path = self.file_path(&file.hash);
            file.path = path.exists().then(|| path.to_string_lossy().into_owned());
            file
        }))
    }
}

#[uniffi::export]
impl Store {
    /// The file a note shows, or `nil` for a note that shows none: every
    /// note but a PDF.
    pub fn note_file(&self, note_id: &str) -> Result<Option<NoteFile>> {
        self.read(|connection| self.find_note_file(connection, note_id))
    }

    /// Copy the file a note shows to `destination`, byte for byte.
    pub fn export_note_file(&self, note_id: &str, destination: &str) -> Result<()> {
        let file = self.note_file(note_id)?.ok_or_else(|| CoreError::invalid("this note is not a PDF"))?;
        std::fs::copy(self.file_path(&file.hash), destination)?;
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_file_past_the_limit_is_refused() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path().join("library")).unwrap();
        let source = dir.path().join("big.pdf");
        std::fs::write(&source, [b"%PDF-1.4\n".to_vec(), vec![b'x'; 2_000]].concat()).unwrap();

        let refused = store.copy_in(&source, 1_000).err().map(|error| error.to_string());
        assert_eq!(refused.as_deref(), Some("too large to import"));
        let left: Vec<_> = std::fs::read_dir(store.incoming_dir()).map(|entries| entries.collect()).unwrap_or_default();
        assert!(left.is_empty(), "{left:?}");

        // At the limit it is taken, and the copy goes when it is let go of.
        let taken = store.copy_in(&source, 2_009).unwrap();
        assert_eq!(taken.byte_count, 2_009);
        let copy = taken.copy.clone().unwrap();
        assert_eq!(std::fs::read(&copy).unwrap(), std::fs::read(&source).unwrap());
        drop(taken);
        assert!(!copy.exists());
    }

    /// A file that is longer when it is read than when it was measured: a
    /// named pipe, which measures as nothing and gives whatever is written
    /// to it.
    #[cfg(unix)]
    #[test]
    fn a_file_that_grows_past_the_limit_while_it_is_copied_is_refused() {
        use std::io::Write;
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path().join("library")).unwrap();
        let pipe = dir.path().join("growing.pdf");
        let made = std::process::Command::new("mkfifo").arg(&pipe).status().unwrap();
        assert!(made.success());

        let writer = std::thread::spawn({
            let pipe = pipe.clone();
            move || {
                // Opening waits for the reader. Writing fails once the
                // reader has had enough and gone, which is the point.
                let Ok(mut out) = std::fs::OpenOptions::new().write(true).open(pipe) else { return };
                let _ = out.write_all(b"%PDF-1.4\n");
                for _ in 0..64 {
                    if out.write_all(&[b'x'; 1024]).is_err() {
                        break;
                    }
                }
            }
        });
        let refused = store.copy_in(&pipe, 4_096).err().map(|error| error.to_string());
        writer.join().unwrap();
        assert_eq!(refused.as_deref(), Some("too large to import"));
        let left: Vec<_> = std::fs::read_dir(store.incoming_dir()).map(|entries| entries.collect()).unwrap_or_default();
        assert!(left.is_empty(), "nothing of it is left: {left:?}");
    }

    #[test]
    fn what_a_crash_left_in_incoming_is_cleared_once_it_is_old() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path()).unwrap();
        let left = store.incoming_dir().join("half-a-copy");
        std::fs::create_dir_all(store.incoming_dir()).unwrap();
        std::fs::write(&left, b"%PDF-1.4 and then the power went").unwrap();

        // Fresh, it may be a copy still being made.
        store.clear_incoming(INCOMING_KEPT);
        assert!(left.exists());
        // Opening the library leaves it for the same reason.
        drop(store);
        let store = Store::open(dir.path()).unwrap();
        assert!(left.exists());

        store.clear_incoming(Duration::ZERO);
        assert!(!left.exists());
    }
}
