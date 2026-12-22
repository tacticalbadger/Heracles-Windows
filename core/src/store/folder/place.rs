//! The library file in and out of the folder: a look at what is there, a
//! whole file put in place, this working copy's leftovers swept, and a file
//! that cannot be read set aside.
//!
//! Nothing here opens a database inside the folder. A file is copied out
//! before it is looked at, and goes in only by a rename or a link of a
//! whole one.

use super::file::inspect;
use crate::error::{CoreError, Result};
use crate::folder::{FileMark, LibraryFile, LibraryFileState, Look, Stray};
use std::fs::Metadata;
use std::io::ErrorKind;
use std::path::Path;
use std::time::{Duration, UNIX_EPOCH};

/// The folder's library file.
const LIBRARY_FILE: &str = "library.heracles";

/// What every library file's name ends with.
const EXTENSION: &str = ".heracles";

/// How a private copy of a file from the folder begins its name.
const INCOMING: &str = "incoming-";

/// How long a half-copied file of this working copy's is left in the
/// folder before it is taken for what a failed round left behind.
const LEFTOVERS_KEPT: Duration = Duration::from_secs(60 * 60);

/// The mark of the file at `path`, from what the system says of it.
fn mark_of(path: &Path, metadata: &Metadata) -> FileMark {
    let modified = metadata.modified().ok().map_or(0, |written| match written.duration_since(UNIX_EPOCH) {
        Ok(since) => i64::try_from(since.as_nanos()).unwrap_or(i64::MAX),
        Err(before) => i64::try_from(before.duration().as_nanos()).map_or(i64::MIN, |nanos| -nanos),
    });
    FileMark { size: metadata.len(), modified, number: number_of(path, metadata) }
}

#[cfg(unix)]
fn number_of(_: &Path, metadata: &Metadata) -> u64 {
    use std::os::unix::fs::MetadataExt;
    metadata.ino()
}

/// Windows gives a file's number only while the file is open, so it is
/// asked for by the path. 0 if the system will not say.
#[cfg(windows)]
fn number_of(path: &Path, _: &Metadata) -> u64 {
    super::number::file_number(path).unwrap_or(0)
}

#[cfg(not(any(unix, windows)))]
fn number_of(_: &Path, _: &Metadata) -> u64 {
    0
}

/// The mark of what is at `path`, or `None` if nothing is.
fn mark_at(path: &Path) -> Result<Option<FileMark>> {
    match std::fs::metadata(path) {
        Ok(metadata) => Ok(Some(mark_of(path, &metadata))),
        Err(error) if error.kind() == ErrorKind::NotFound => Ok(None),
        Err(error) => Err(error.into()),
    }
}

fn unreadable() -> LibraryFile {
    LibraryFile {
        state: LibraryFileState::Unreadable,
        library_id: None,
        file_id: None,
        written_by: None,
        never_used: false,
    }
}

/// True for a name `set_aside` gives: `library (unreadable <date>).heracles`,
/// or that with ` 2`, ` 3`… before the extension.
fn set_aside_name(name: &str) -> bool {
    let Some(rest) = name.strip_prefix("library (unreadable ").and_then(|rest| rest.strip_suffix(EXTENSION)) else {
        return false;
    };
    let Some((_, after)) = rest.rsplit_once(')') else { return false };
    let numbered = |number: &str| !number.is_empty() && number.bytes().all(|byte| byte.is_ascii_digit());
    after.is_empty() || after.strip_prefix(' ').is_some_and(numbered)
}

/// A name as the disk reads it when it looks a file up. Windows takes
/// `Library.heracles` and `library.heracles` for one name, so there the
/// first is the library file and no stray, and the name is judged without
/// its capitals. Elsewhere a name is judged as it is written.
#[cfg(windows)]
fn as_the_disk_reads(name: &str) -> String {
    name.to_ascii_lowercase()
}

#[cfg(not(windows))]
fn as_the_disk_reads(name: &str) -> String {
    name.to_string()
}

/// True for what the system keeps out of sight in a folder for itself, as
/// a name that begins with a dot is kept on a Mac: on Windows a file marked
/// hidden, such as the `desktop.ini` a folder with its own icon holds. It
/// is nobody's file to be asked about, and does not make a folder one that
/// holds other things.
#[cfg(windows)]
fn kept_out_of_sight(path: &Path) -> bool {
    use std::os::windows::fs::MetadataExt;
    const HIDDEN: u32 = 0x2;
    std::fs::symlink_metadata(path).is_ok_and(|metadata| metadata.file_attributes() & HIDDEN != 0)
}

#[cfg(not(windows))]
fn kept_out_of_sight(_: &Path) -> bool {
    false
}

/// Copy `source` into `private_dir` under a new private name, and look at
/// the copy.
fn copy_out(source: &Path, private_dir: &Path) -> Result<(String, LibraryFile)> {
    let copy = private_dir.join(format!("{INCOMING}{}{EXTENSION}", uuid::Uuid::new_v4()));
    if let Err(error) = std::fs::copy(source, &copy) {
        let _ = std::fs::remove_file(&copy);
        return Err(error.into());
    }
    let copy = copy.to_string_lossy().into_owned();
    let file = inspect(&copy);
    Ok((copy, file))
}

pub(super) fn look(folder: &Path, private_dir: &Path, seen: Option<FileMark>, read_anyway: bool) -> Result<Look> {
    // Listed first: a folder that is not there is an error before anything
    // is done.
    let mut entries = Vec::new();
    for entry in std::fs::read_dir(folder)? {
        let entry = entry?;
        entries.push((entry.file_name().to_string_lossy().into_owned(), entry.path()));
    }
    entries.sort();

    // The copies of the last look are done with.
    std::fs::create_dir_all(private_dir)?;
    for entry in std::fs::read_dir(private_dir)?.flatten() {
        if entry.file_name().to_string_lossy().starts_with(INCOMING) {
            let _ = std::fs::remove_file(entry.path());
        }
    }
    super::file::forget_gone();

    let library = folder.join(LIBRARY_FILE);
    let mut found = Look { mark: None, copy: None, file: None, strays: Vec::new(), others: false };
    let metadata = match std::fs::metadata(&library) {
        Ok(metadata) => Some(metadata),
        Err(error) if error.kind() == ErrorKind::NotFound => None,
        Err(error) => return Err(error.into()),
    };
    if let Some(metadata) = metadata {
        let mark = mark_of(&library, &metadata);
        found.mark = Some(mark);
        if !metadata.is_file() {
            found.file = Some(unreadable());
        } else if read_anyway || seen != Some(mark) {
            let (copy, file) = copy_out(&library, private_dir)?;
            found.copy = Some(copy);
            found.file = Some(file);
        }
    }

    for (name, path) in entries {
        // Judged as the disk reads it: the stray keeps the name it has.
        let read = as_the_disk_reads(&name);
        if read.starts_with('.') || read == "images" || read == "files" || read == LIBRARY_FILE {
            continue;
        }
        if !read.ends_with(EXTENSION) {
            found.others |= !kept_out_of_sight(&path);
        } else if set_aside_name(&read) {
            // Set aside by a Mac of this library: neither a stray nor
            // another program's.
        } else if path.is_file() {
            match copy_out(&path, private_dir) {
                Ok((copy, file)) => found.strays.push(Stray { name, copy, file }),
                // Gone since the folder was listed: a service tidies its
                // conflict copies away.
                Err(CoreError::Io(error)) if error.kind() == ErrorKind::NotFound => {}
                Err(error) => return Err(error),
            }
        }
    }
    Ok(found)
}

/// Give the file at `from` the name `to`, in place of what is there.
///
/// Windows refuses while another program holds either file open without
/// agreeing to its being renamed or replaced: a scanner reading a file
/// that was just written, a service sending it. That passes in a moment,
/// so the rename is tried again for a little over half a second before
/// the refusal is believed. A Mac renames whoever has the file open.
#[cfg(windows)]
fn rename(from: &Path, to: &Path) -> std::io::Result<()> {
    // Access denied, a sharing violation, a lock violation.
    const HELD: [i32; 3] = [5, 32, 33];
    let mut wait = Duration::from_millis(10);
    loop {
        match std::fs::rename(from, to) {
            Err(error)
                if wait <= Duration::from_millis(320) && error.raw_os_error().is_some_and(|code| HELD.contains(&code)) =>
            {
                std::thread::sleep(wait);
                wait *= 2;
            }
            done => return done,
        }
    }
}

#[cfg(not(windows))]
fn rename(from: &Path, to: &Path) -> std::io::Result<()> {
    std::fs::rename(from, to)
}

/// Copy `source` into the folder whole, at `target`: under a dotted name of
/// this working copy's first, synced, then renamed. Whatever fails, nothing
/// is left under either name.
pub(super) fn copy_into(source: &Path, folder: &Path, copy_id: &str, target: &Path) -> Result<()> {
    let partial = folder.join(format!(".heracles-{copy_id}-{}.partial", uuid::Uuid::new_v4()));
    let copied = (|| -> std::io::Result<()> {
        let mut from = std::fs::File::open(source)?;
        let mut to = std::fs::File::create(&partial)?;
        std::io::copy(&mut from, &mut to)?;
        // On the disk before it is given a name that promises all of it.
        to.sync_all()?;
        drop(to);
        rename(&partial, target)
    })();
    if let Err(error) = copied {
        let _ = std::fs::remove_file(&partial);
        return Err(error.into());
    }
    Ok(())
}

pub(super) fn put(
    file: &Path,
    folder: &Path,
    copy_id: &str,
    expect: Option<FileMark>,
    try_rename: bool,
) -> Result<Option<FileMark>> {
    let target = folder.join(LIBRARY_FILE);
    if expect.is_none() {
        return put_new(file, folder, copy_id, &target, try_rename);
    }
    if mark_at(&target)? != expect {
        return Ok(None);
    }
    // On one disk the file is moved whole in one step. Across two, it is
    // copied in under a dotted name first.
    if !(try_rename && on_the_disk(file).is_ok() && rename(file, &target).is_ok()) {
        copy_into(file, folder, copy_id, &target)?;
    }
    mark_at(&target)
}

/// Put the file in place where no file is expected, in one step: a whole
/// file is linked to the library file's name, which the system refuses if
/// the name is taken, and then its own name is removed. A file another Mac
/// put there a moment ago is never replaced, however late it came: `None`.
///
/// On one disk the file itself is linked. Across two, it is copied in under
/// a dotted name first, if no file is there yet, and that is linked. Only
/// where no link can be made at all is it checked for and renamed instead.
fn put_new(file: &Path, folder: &Path, copy_id: &str, target: &Path, try_rename: bool) -> Result<Option<FileMark>> {
    if try_rename && on_the_disk(file).is_ok() {
        match std::fs::hard_link(file, target) {
            Ok(()) => {
                let _ = std::fs::remove_file(file);
                return mark_at(target);
            }
            Err(error) if error.kind() == ErrorKind::AlreadyExists => return Ok(None),
            // Another disk, or one that has no links: copied in instead.
            Err(_) => {}
        }
    }
    if mark_at(target)?.is_some() {
        return Ok(None);
    }
    let partial = folder.join(format!(".heracles-{copy_id}-{}.partial", uuid::Uuid::new_v4()));
    let linked = (|| -> std::io::Result<bool> {
        let mut from = std::fs::File::open(file)?;
        let mut to = std::fs::File::create(&partial)?;
        std::io::copy(&mut from, &mut to)?;
        // On the disk before it is given a name that promises all of it.
        to.sync_all()?;
        drop(to);
        match std::fs::hard_link(&partial, target) {
            Ok(()) => Ok(true),
            Err(error) if error.kind() == ErrorKind::AlreadyExists => Ok(false),
            Err(_) if std::fs::symlink_metadata(target).is_ok() => Ok(false),
            // A disk with no links: checked for, and renamed, as before.
            Err(_) => rename(&partial, target).map(|()| true),
        }
    })();
    let _ = std::fs::remove_file(&partial);
    match linked {
        Ok(true) => mark_at(target),
        Ok(false) => Ok(None),
        Err(error) => Err(error.into()),
    }
}

/// Sync a file of this working copy's, so that it is all on the disk
/// before a rename gives it a name that promises all of it.
fn on_the_disk(file: &Path) -> std::io::Result<()> {
    std::fs::OpenOptions::new().write(true).open(file)?.sync_all()
}

pub(super) fn sweep(folder: &Path, copy_id: &str) -> Result<u32> {
    let ours = format!(".heracles-{copy_id}-");
    let mut removed = 0;
    for entry in std::fs::read_dir(folder)? {
        let entry = entry?;
        let name = entry.file_name().to_string_lossy().into_owned();
        if !(name.starts_with(&ours) && name.ends_with(".partial")) {
            continue;
        }
        let Ok(metadata) = entry.metadata() else { continue };
        let age = metadata.modified().ok().and_then(|written| written.elapsed().ok());
        if metadata.is_file() && age.is_some_and(|age| age >= LEFTOVERS_KEPT) {
            match std::fs::remove_file(entry.path()) {
                Ok(()) => removed += 1,
                Err(error) if error.kind() == ErrorKind::NotFound => {}
                Err(error) => return Err(error.into()),
            }
        }
    }
    Ok(removed)
}

pub(super) fn set_aside(folder: &Path, date: &str) -> Result<String> {
    if date.is_empty() || date.contains(['/', '\\', ':']) {
        return Err(CoreError::invalid(format!("`{date}` is not a date")));
    }
    let library = folder.join(LIBRARY_FILE);
    // Asked first, so that a missing file is said to be missing.
    std::fs::metadata(&library)?;
    let mut name = format!("library (unreadable {date}){EXTENSION}");
    let mut number = 1;
    while std::fs::symlink_metadata(folder.join(&name)).is_ok() {
        number += 1;
        name = format!("library (unreadable {date}) {number}{EXTENSION}");
    }
    rename(&library, &folder.join(&name))?;
    Ok(name)
}
