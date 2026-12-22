//! A library kept in a folder: the store's side of it.

mod apply;
mod counts;
mod file;
mod identity;
mod join;
mod library;
mod parts;
mod read;
mod right;
pub(super) mod saves;
mod stamp;
mod twice;
mod place;
mod carry;
mod number;

/// What the core's own tests reach from outside the crate. It is not part
/// of the core's interface, and none of it crosses to Swift.
#[doc(hidden)]
pub mod internals {
    pub use super::counts::{Counts, Order};
    pub use super::file::{remembers, whole_checks};
    pub use super::number::file_number;
    pub use super::parts::{Kind, Thing, hash, things};
}

use super::{Store, now};
use crate::error::Result;
use crate::folder::{Device, JoinReport, LibraryFile};

/// Look at a library file, copied out of the folder to a private place:
/// whether it is good, newer than this build, or unreadable. The copy may
/// be changed. It never fails: whatever goes wrong makes it unreadable.
#[uniffi::export]
pub fn folder_inspect(path: String) -> LibraryFile {
    file::inspect(&path)
}

#[uniffi::export]
impl Store {
    /// The library's id, or `None` until it is given a folder.
    pub fn folder_library_id(&self) -> Result<Option<String>> {
        self.read(identity::library_id)
    }

    /// Give the library an id if it has none, and return it. This working
    /// copy is given its id in the same write, so a library with a folder
    /// always knows which working copy it is.
    pub fn folder_begin(&self, device: Device) -> Result<String> {
        self.write(|tx, _| {
            identity::copy_id(tx, &device)?;
            identity::begin(tx)
        })
    }

    /// This working copy's id, made on first asking. It is a new one when
    /// the database has been carried to another Mac, or finds itself in
    /// another file than the one it was in: put back from a backup, or
    /// copied.
    pub fn folder_copy_id(&self, device: Device) -> Result<String> {
        self.write(|tx, _| identity::copy_id(tx, &device))
    }

    /// True if the library holds nothing but the notebook it was born with.
    pub fn folder_never_used(&self) -> Result<bool> {
        self.read(identity::never_used)
    }

    /// Count what changed since the last stamp, as this working copy's
    /// changes. True if anything was counted. It announces nothing.
    pub fn folder_stamp(&self, device: Device) -> Result<bool> {
        self.folder_stamp_at(device, now())
    }

    /// Stamp, then make the library file at `path`, a whole copy of the
    /// database with an id of its own, and return that id. Whatever is at
    /// `path` is replaced. The library must have an id.
    pub fn folder_write_file(&self, path: String, device: Device) -> Result<String> {
        file::write(self, &path, &device, &now())
    }

    /// Take in the library file at `path`, a private copy of the folder's
    /// file that `folder_inspect` calls good and that is this library's.
    /// Anything else is refused, and nothing is changed. A copy that
    /// `folder_inspect` or `folder_look` found good in this process, and
    /// that has not changed since, is not checked whole a second time.
    ///
    /// What the file holds and this library lacks is stored, thing by
    /// thing, in one write: all of it or none, and the windows hear of it
    /// in one batch. A join that would break a rule of the database fails
    /// with `CoreError::Join`, and changes nothing either.
    ///
    /// Before the first join of a day that stores or deletes anything, the
    /// library is copied whole to `backups/before-folder-<date>.db` in the
    /// data directory, and only the newest five such copies are kept. If
    /// the copy cannot be made, nothing is joined.
    pub fn folder_join(&self, path: String, device: Device) -> Result<JoinReport> {
        join::join(self, &path, &device, &now(), None)
    }
}

// Deciding what is gone against there, and deleting it.
mod delete;
mod gone;

impl Store {
    /// `folder_join`, deleting exactly the things `only` names in place of
    /// those the join decided to delete. It exists for the core's tests, to
    /// show that a join refuses a delete the database would carry further.
    #[doc(hidden)]
    pub fn folder_join_deleting(&self, path: String, device: Device, only: Vec<String>) -> Result<JoinReport> {
        join::join(self, &path, &device, &now(), Some(&only))
    }
}

impl Store {
    /// `folder_stamp` at a time the caller gives, for the core's tests.
    #[doc(hidden)]
    pub fn folder_stamp_at(&self, device: Device, now: String) -> Result<bool> {
        // Nothing is recorded in the changes, so nothing is announced.
        self.write(|tx, _| {
            let copy = identity::copy_id(tx, &device)?;
            stamp::stamp(tx, &copy, &now)
        })
    }
}

// Files in the folder: the library file, and the pictures and PDFs.

use crate::folder::{CarryReport, FileMark, Look, UseReport};
use std::path::Path;

/// Look at the folder. `mark` is that of `library.heracles`, `None` if the
/// folder has none. The file is copied to `private_dir` and looked at when
/// `seen` is not its mark, or when `read_anyway`; a `library.heracles` that
/// is not a file is unreadable, and is not copied. Every other `.heracles`
/// file is a stray, always copied and looked at, but for one Heracles set
/// aside as unreadable, which is skipped. The copies of an earlier look are
/// removed first. A folder that is not there is an error.
#[uniffi::export]
pub fn folder_look(folder: String, private_dir: String, seen: Option<FileMark>, read_anyway: bool) -> Result<Look> {
    place::look(Path::new(&folder), Path::new(&private_dir), seen, read_anyway)
}

/// Put the library file at `file` into the folder as `library.heracles`,
/// if the folder's file is still the one `expect` marks (`None`: there is
/// none). Otherwise nothing is moved, and `None` is returned. The file goes
/// by a rename when it can, and else by a copy under a dotted name, synced
/// and renamed, so the folder never holds half of it under its name.
/// Returns the mark of the file now there.
#[uniffi::export]
pub fn folder_put(file: String, folder: String, copy_id: String, expect: Option<FileMark>) -> Result<Option<FileMark>> {
    place::put(Path::new(&file), Path::new(&folder), &copy_id, expect, true)
}

/// `folder_put` by the copy it falls back on across two disks, for the
/// core's tests.
#[doc(hidden)]
pub fn folder_put_copying(
    file: String,
    folder: String,
    copy_id: String,
    expect: Option<FileMark>,
) -> Result<Option<FileMark>> {
    place::put(Path::new(&file), Path::new(&folder), &copy_id, expect, false)
}

/// Remove this working copy's half-copied files from the folder, once they
/// were last written an hour or more ago. Returns how many.
#[uniffi::export]
pub fn folder_sweep(folder: String, copy_id: String) -> Result<u32> {
    place::sweep(Path::new(&folder), &copy_id)
}

/// Rename the folder's `library.heracles` to
/// `library (unreadable <date>).heracles`, with ` 2`, ` 3`… before the
/// extension if that name is taken. Returns the new name.
#[uniffi::export]
pub fn folder_set_aside(folder: String, date: String) -> Result<String> {
    place::set_aside(Path::new(&folder), &date)
}

#[uniffi::export]
impl Store {
    /// Carry pictures and PDFs both ways: what a note here uses and the
    /// folder lacks is copied in; what it uses and only the folder has is
    /// copied here, if its bytes hash to its name; and a PDF this Mac has
    /// let go of is removed from the folder, unless a note here shows it
    /// again.
    pub fn folder_carry(&self, folder: String) -> Result<CarryReport> {
        carry::carry(self, Path::new(&folder))
    }

    /// "Add This Mac's Notes to It": take the library id of the library file
    /// at `path`, a private copy of the folder's file that `folder_inspect`
    /// calls good, and join it. The id this library had, if any, is
    /// remembered among its former ids, and a file that carries it is still
    /// joined. A file that cannot be joined leaves this library as it was.
    pub fn folder_add_to(&self, path: String, device: Device) -> Result<JoinReport> {
        library::add_to(self, &path, &device, &now())
    }

    /// "Use That Library": copy this library whole to
    /// `backups/set-aside-<date and time>.db` in the data directory, then
    /// take in place of it the library of the library file at `path`, a
    /// private copy of the folder's file that `folder_inspect` calls good.
    /// This Mac's GitHub board is kept, at the end of the first notebook of
    /// the library taken. If the copy cannot be made nothing else is done,
    /// and a file that cannot be joined leaves this library as it was.
    pub fn folder_use(&self, path: String, device: Device) -> Result<UseReport> {
        library::use_library(self, &path, &device, &now())
    }

    /// The ids this library had before the one it has, oldest first.
    pub fn folder_former_ids(&self) -> Result<Vec<String>> {
        self.read(library::former_ids)
    }

    /// The private folder in the data directory where library files are
    /// copied to and from the folder. Made if it is not there.
    pub fn folder_private_dir(&self) -> Result<String> {
        let private = self.data_dir().join("folder");
        std::fs::create_dir_all(&private)?;
        Ok(private.to_string_lossy().into_owned())
    }
}

#[uniffi::export]
impl Store {
    /// What `PRAGMA integrity_check` and `PRAGMA foreign_key_check` find
    /// wrong in this library's database, a line for each; empty when both
    /// find nothing. It exists for `macos/folder-check.sh`, whose two
    /// copies of the app each check their own library at the end.
    #[doc(hidden)]
    pub fn folder_check_database(&self) -> Result<Vec<String>> {
        self.read(|connection| {
            let mut found = Vec::new();
            let mut integrity = connection.prepare("PRAGMA integrity_check")?;
            for line in integrity.query_map([], |row| row.get::<_, String>(0))? {
                let line = line?;
                if line != "ok" {
                    found.push(line);
                }
            }
            let mut keys = connection.prepare("PRAGMA foreign_key_check")?;
            let broken = keys.query_map([], |row| {
                let table: String = row.get(0)?;
                let row_id: Option<i64> = row.get(1)?;
                let parent: String = row.get(2)?;
                Ok(format!(
                    "{table} row {} names a {parent} that is not there",
                    row_id.map_or_else(|| "without a rowid".to_owned(), |id| id.to_string())
                ))
            })?;
            for line in broken {
                found.push(line?);
            }
            Ok(found)
        })
    }
}
