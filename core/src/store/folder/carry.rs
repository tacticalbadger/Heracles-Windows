//! Pictures and PDFs, carried both ways between this Mac and the folder.
//!
//! A file in either place is named by the hash of its bytes, and is never
//! changed. What goes into the folder goes whole, by a rename. What comes
//! out of it is taken only if its bytes hash to its name: a service may
//! show a file before it has brought all of it.

use super::super::images::image_hash;
use super::super::{Store, new_id, query_ids};
use super::identity::meta;
use super::place::copy_into;
use crate::error::{CoreError, Result};
use crate::folder::CarryReport;
use rusqlite::OptionalExtension;
use sha2::{Digest, Sha256};
use std::io::{ErrorKind, Read, Write};
use std::path::{Path, PathBuf};

/// The two kinds of file, by the folder each is kept in.
#[derive(Clone, Copy)]
enum Kind {
    Picture,
    Pdf,
}

impl Kind {
    fn folder(self) -> &'static str {
        match self {
            Kind::Picture => "images",
            Kind::Pdf => "files",
        }
    }

    fn here(self, store: &Store, hash: &str) -> PathBuf {
        match self {
            Kind::Picture => store.image_file(hash),
            Kind::Pdf => store.file_path(hash),
        }
    }
}

fn there(folder: &Path, kind: Kind, hash: &str) -> PathBuf {
    folder.join(kind.folder()).join(&hash[..2]).join(hash)
}

/// Make `<folder>/<kind>/<two hex>` where it is not there, one level at a
/// time. The chosen folder itself is never made: if it went away during the
/// round, this fails rather than build an empty one in its place.
fn make_folders_for(folder: &Path, kind: Kind, hash: &str) -> Result<()> {
    let kind_folder = folder.join(kind.folder());
    for made in [kind_folder.clone(), kind_folder.join(&hash[..2])] {
        match std::fs::create_dir(&made) {
            Err(error) if error.kind() != ErrorKind::AlreadyExists => return Err(error.into()),
            _ => {}
        }
    }
    Ok(())
}

pub(super) fn carry(store: &Store, folder: &Path) -> Result<CarryReport> {
    // A folder that is not there is an error before anything is made in it.
    if !std::fs::metadata(folder)?.is_dir() {
        return Err(CoreError::invalid("the library folder is not a folder"));
    }
    let (copy_id, used) = store.read(|connection| {
        let copy_id = meta(connection, "copy")?;
        let pictures = query_ids(connection, "SELECT DISTINCT hash FROM document_images ORDER BY hash", [])?;
        let pdfs = query_ids(connection, "SELECT DISTINCT hash FROM note_files ORDER BY hash", [])?;
        Ok((copy_id, [(Kind::Picture, pictures), (Kind::Pdf, pdfs)]))
    })?;
    let Some(copy_id) = copy_id else {
        return Err(CoreError::invalid("the library has no folder, so it carries nothing"));
    };

    let mut report = CarryReport::default();
    for (kind, hashes) in used {
        // A hash that is not one names no file: it is never made a path.
        for hash in hashes.iter().filter_map(|hash| image_hash(hash)) {
            let here = kind.here(store, hash);
            let there = there(folder, kind, hash);
            match (here.is_file(), there.is_file()) {
                (true, false) => {
                    make_folders_for(folder, kind, hash)?;
                    copy_into(&here, folder, &copy_id, &there)?;
                    report.put_in += 1;
                }
                (false, true) => match bring(store, &there, &here, hash)? {
                    true => report.brought.push(hash.to_string()),
                    false => report.waiting += 1,
                },
                (false, false) => report.waiting += 1,
                (true, true) => {}
            }
        }
    }
    report.removed = let_go(store, folder)?;
    Ok(report)
}

/// Copy the folder's file at `there` to a private name here, hashing it on
/// the way, and give it its name only if the hash is that name. False if
/// it is not: the copy is removed, and the file waits for a later carry.
fn bring(store: &Store, there: &Path, here: &Path, hash: &str) -> Result<bool> {
    let incoming = store.incoming_dir();
    std::fs::create_dir_all(&incoming)?;
    let copy = incoming.join(new_id());
    let brought = (|| -> std::io::Result<bool> {
        let mut from = std::fs::File::open(there)?;
        let mut to = std::fs::File::create(&copy)?;
        let mut hasher = Sha256::new();
        let mut piece = vec![0; 64 * 1024];
        loop {
            let read = from.read(&mut piece)?;
            if read == 0 {
                break;
            }
            hasher.update(&piece[..read]);
            to.write_all(&piece[..read])?;
        }
        let found: String = hasher.finalize().iter().map(|byte| format!("{byte:02x}")).collect();
        if found != hash {
            return Ok(false);
        }
        to.sync_all()?;
        drop(to);
        std::fs::create_dir_all(here.parent().expect("a kept file always has a folder"))?;
        std::fs::rename(&copy, here)?;
        Ok(true)
    })();
    match brought {
        Ok(true) => Ok(true),
        Ok(false) => {
            let _ = std::fs::remove_file(&copy);
            Ok(false)
        }
        Err(error) => {
            let _ = std::fs::remove_file(&copy);
            Err(error.into())
        }
    }
}

/// Remove from the folder every PDF this Mac has let go of, unless a note
/// here shows it again, and forget each one. Returns how many were removed.
///
/// The store is not held while the folder is worked on, which can be slow
/// on a network share or a disk that has to wake: what to remove is listed
/// under the store's lock, the files are removed outside it, and each is
/// forgotten under the lock again only if no note here has come to show it
/// meanwhile. One a note has come to show stays let go of: the next carry
/// puts its file back, since this Mac has its bytes, and forgets it then.
fn let_go(store: &Store, folder: &Path) -> Result<u32> {
    let listed = listed(store)?;
    if listed.is_empty() {
        return Ok(0);
    }
    let removed = remove(folder, &listed)?;
    forget(store, &listed)?;
    Ok(removed)
}

/// Under the store's lock: forget each PDF let go of that a note here
/// shows again, or whose hash is not one, as no file is removed for it,
/// and list the rest.
fn listed(store: &Store) -> Result<Vec<String>> {
    store.write(|tx, _| {
        let mut listed = Vec::new();
        for hash in query_ids(tx, "SELECT hash FROM folder_let_go ORDER BY hash", [])? {
            if !shown(tx, &hash)? && image_hash(&hash).is_some() {
                listed.push(hash);
            } else {
                tx.execute("DELETE FROM folder_let_go WHERE hash = ?1", [&hash])?;
            }
        }
        Ok(listed)
    })
}

/// Outside the store's lock: remove each listed PDF from the folder, and
/// say how many were there. One not found was removed already, if the
/// folder is still there; if the folder itself has gone, that is the
/// error, and nothing is forgotten.
fn remove(folder: &Path, listed: &[String]) -> Result<u32> {
    let mut removed = 0;
    for hash in listed {
        match std::fs::remove_file(there(folder, Kind::Pdf, hash)) {
            Ok(()) => removed += 1,
            Err(error) if error.kind() == ErrorKind::NotFound && folder.is_dir() => {}
            Err(error) => return Err(error.into()),
        }
    }
    Ok(removed)
}

/// Under the store's lock again: forget each listed PDF that no note here
/// has come to show while it was being removed.
fn forget(store: &Store, listed: &[String]) -> Result<()> {
    store.write(|tx, _| {
        for hash in listed {
            if !shown(tx, hash)? {
                tx.execute("DELETE FROM folder_let_go WHERE hash = ?1", [hash])?;
            }
        }
        Ok(())
    })
}

/// True if a note here shows the PDF with this hash.
fn shown(tx: &rusqlite::Connection, hash: &str) -> Result<bool> {
    Ok(tx.query_row("SELECT 1 FROM note_files WHERE hash = ?1 LIMIT 1", [hash], |_| Ok(())).optional()?.is_some())
}

#[cfg(test)]
mod tests {
    use super::*;

    const HASH: &str = "5a1b2c3d4e5f60718293a4b5c6d7e8f90123456789abcdef0123456789abcdef";

    fn let_go_of(store: &Store, hash: &str) {
        store.write(|tx, _| Ok(tx.execute("INSERT INTO folder_let_go (hash) VALUES (?1)", [hash])?)).unwrap();
    }

    fn still_let_go(store: &Store) -> Vec<String> {
        store.read(|connection| query_ids(connection, "SELECT hash FROM folder_let_go ORDER BY hash", [])).unwrap()
    }

    #[test]
    fn a_file_not_found_in_a_folder_that_has_gone_is_not_taken_as_removed() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path()).unwrap();
        let_go_of(&store, HASH);
        let folder = tempfile::tempdir().unwrap();
        let gone = folder.path().join("unplugged");

        assert!(let_go(&store, &gone).is_err(), "the folder is not there");
        assert_eq!(still_let_go(&store), [HASH], "the file is still let go of, for the next carry");

        // With the folder there and the file not in it, it was removed.
        assert_eq!(let_go(&store, folder.path()).unwrap(), 0);
        assert!(still_let_go(&store).is_empty());
    }

    #[test]
    fn a_pdf_a_note_comes_to_show_while_it_is_removed_stays_let_go_of_and_is_put_back() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path()).unwrap();
        let device = crate::folder::Device { hardware: "Study MacBook".to_string(), name: "Study MacBook".to_string() };
        store.folder_begin(device.clone()).unwrap();
        store.folder_copy_id(device).unwrap();
        let folder = tempfile::tempdir().unwrap();
        let bytes = b"%PDF-1.4\nwhat stands in for the bus timetable";
        let hash: String = Sha256::digest(bytes).iter().map(|byte| format!("{byte:02x}")).collect();
        let there = there(folder.path(), Kind::Pdf, &hash);
        std::fs::create_dir_all(there.parent().unwrap()).unwrap();
        std::fs::write(&there, bytes).unwrap();
        let_go_of(&store, &hash);

        // Listed under the lock; then, before the file is removed outside
        // it, the same PDF is imported again.
        let listed = listed(&store).unwrap();
        assert_eq!(listed, [hash.as_str()]);
        let source = dir.path().join("Timetable.pdf");
        std::fs::write(&source, bytes).unwrap();
        let text = crate::PdfText { pages: vec!["Buses to town".to_string()], copyable: true };
        store.import_pdf(&source.to_string_lossy(), None, text).unwrap();
        assert_eq!(remove(folder.path(), &listed).unwrap(), 1);
        forget(&store, &listed).unwrap();
        assert_eq!(still_let_go(&store), [hash.as_str()], "a note shows it again");

        // The next carry puts it back, and forgets it then.
        let carried = carry(&store, folder.path()).unwrap();
        assert_eq!(carried, CarryReport { put_in: 1, ..CarryReport::default() });
        assert_eq!(std::fs::read(&there).unwrap(), bytes);
        assert!(still_let_go(&store).is_empty());
    }
}
