//! A file's number on its disk: what tells it from every other file there,
//! for as long as it is that file. Written or renamed it keeps its number,
//! and a copy of it, or a file put in its place, has another.
//!
//! A Mac gives the number with the rest of what it says of a file. Windows
//! gives it, with the disk's number and the time anything about the file
//! last changed, only for a file that is open, and the standard library
//! does not ask for them on a program's behalf yet: they are asked of the
//! system here. The file is opened for nothing but the asking: it is opened
//! even while another program holds it for itself, and it stops nobody
//! from reading, writing, renaming or removing it.
//!
//! On Windows the number is the file's index. The disks Windows itself
//! formats keep one as a Mac's do. A disk that keeps none (a memory stick,
//! some shared folders) gives a number that tells less.

use std::path::Path;

/// The number of the file at `path` on its disk, or `None` if nothing is
/// there, the system will not say, or the system has no such numbers. It is
/// what a working copy records as where it lives, and the core's tests read
/// it too.
#[cfg(unix)]
pub fn file_number(path: &Path) -> Option<u64> {
    use std::os::unix::fs::MetadataExt;
    Some(std::fs::metadata(path).ok()?.ino())
}

#[cfg(windows)]
pub fn file_number(path: &Path) -> Option<u64> {
    Some(told(path)?.file)
}

#[cfg(not(any(unix, windows)))]
pub fn file_number(_: &Path) -> Option<u64> {
    None
}

#[cfg(windows)]
pub(super) use windows::told;

#[cfg(windows)]
mod windows {
    use std::ffi::c_void;
    use std::os::windows::fs::OpenOptionsExt;
    use std::os::windows::io::AsRawHandle;
    use std::path::Path;

    /// What the system tells of an open file.
    #[derive(Debug, Clone, Copy, PartialEq, Eq)]
    pub(in super::super) struct Told {
        /// How long the file is.
        pub size: u64,
        /// When it was last written, in the system's own count (hundreds
        /// of nanoseconds since 1601).
        pub written: i64,
        /// When anything about it last changed, in the same count. The
        /// system alone sets it. 0 where the disk keeps none.
        pub changed: i64,
        /// The number of the disk it is on.
        pub disk: u64,
        /// Its number on that disk.
        pub file: u64,
    }

    /// A time as the system gives it in two halves.
    #[repr(C)]
    #[derive(Default)]
    struct Time {
        low: u32,
        high: u32,
    }

    impl Time {
        fn count(&self) -> i64 {
            (i64::from(self.high) << 32) | i64::from(self.low)
        }
    }

    /// The system's `BY_HANDLE_FILE_INFORMATION`.
    #[repr(C)]
    #[derive(Default)]
    struct ByHandle {
        attributes: u32,
        created: Time,
        read: Time,
        written: Time,
        disk: u32,
        size_high: u32,
        size_low: u32,
        links: u32,
        index_high: u32,
        index_low: u32,
    }

    /// The system's `FILE_BASIC_INFO`.
    #[repr(C)]
    #[derive(Default)]
    struct Basic {
        created: i64,
        read: i64,
        written: i64,
        changed: i64,
        attributes: u32,
    }

    /// `FileBasicInfo`, the kind of answer `Basic` is.
    const BASIC: i32 = 0;

    /// Others may read, write, rename and remove the file while it is
    /// asked about.
    const SHARED_WITH_ALL: u32 = 0x1 | 0x2 | 0x4;

    /// `FILE_FLAG_BACKUP_SEMANTICS`: a folder can be opened as a file can.
    const FOLDERS_TOO: u32 = 0x0200_0000;

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetFileInformationByHandle(file: *mut c_void, told: *mut ByHandle) -> i32;
        fn GetFileInformationByHandleEx(file: *mut c_void, kind: i32, told: *mut c_void, size: u32) -> i32;
    }

    /// What the system tells of what is at `path`, or `None` if nothing is
    /// there or the system will not say.
    pub(in super::super) fn told(path: &Path) -> Option<Told> {
        // Opened with no right to read or write it: only to be asked about.
        let file = std::fs::OpenOptions::new()
            .access_mode(0)
            .share_mode(SHARED_WITH_ALL)
            .custom_flags(FOLDERS_TOO)
            .open(path)
            .ok()?;
        let handle = file.as_raw_handle();

        let mut by_handle = ByHandle::default();
        // SAFETY: the handle is open for as long as `file` lives, and the
        // system writes no more than the structure it is given.
        if unsafe { GetFileInformationByHandle(handle, &raw mut by_handle) } == 0 {
            return None;
        }
        let mut basic = Basic::default();
        let size = u32::try_from(size_of::<Basic>()).ok()?;
        // SAFETY: as above, and the size given is the structure's own.
        let answered = unsafe { GetFileInformationByHandleEx(handle, BASIC, (&raw mut basic).cast(), size) };
        Some(Told {
            size: (u64::from(by_handle.size_high) << 32) | u64::from(by_handle.size_low),
            written: by_handle.written.count(),
            changed: if answered == 0 { 0 } else { basic.changed },
            disk: u64::from(by_handle.disk),
            file: (u64::from(by_handle.index_high) << 32) | u64::from(by_handle.index_low),
        })
    }

    #[cfg(test)]
    mod tests {
        use super::*;

        #[test]
        fn a_file_keeps_its_number_while_it_is_that_file_and_a_copy_has_another() {
            let dir = tempfile::tempdir().unwrap();
            let file = dir.path().join("library.heracles");
            std::fs::write(&file, b"the first words").unwrap();
            let first = told(&file).unwrap();
            assert_eq!(first.size, 15);
            assert_ne!(first.file, 0, "this disk numbers its files");

            // Written in place, it is the same file, and longer.
            std::fs::write(&file, b"the first words, and more").unwrap();
            let written = told(&file).unwrap();
            assert_eq!((written.disk, written.file), (first.disk, first.file));
            assert_eq!(written.size, 25);

            // A copy is another file on the same disk.
            let copy = dir.path().join("copy.heracles");
            std::fs::copy(&file, &copy).unwrap();
            let copied = told(&copy).unwrap();
            assert_eq!(copied.disk, first.disk);
            assert_ne!(copied.file, first.file);

            // Renamed, it takes its number with it: moved over another
            // file, the name has the number of the file that came.
            std::fs::rename(&copy, &file).unwrap();
            assert_eq!(told(&file).unwrap().file, copied.file);
        }

        #[test]
        fn a_file_another_program_holds_for_itself_is_still_told_of() {
            let dir = tempfile::tempdir().unwrap();
            let file = dir.path().join("library.heracles");
            std::fs::write(&file, b"held").unwrap();
            let before = told(&file).unwrap();

            // Held with nothing shared, as a service may hold what it sends.
            let held = std::fs::OpenOptions::new().read(true).share_mode(0).open(&file).unwrap();
            assert!(std::fs::read(&file).is_err(), "nobody else can read it");
            assert_eq!(told(&file), Some(before));
            drop(held);

            // And the asking stops nobody: the file can be removed after.
            assert_eq!(told(&file), Some(before));
            std::fs::remove_file(&file).unwrap();
            assert_eq!(told(&file), None, "nothing is there");
        }

        #[test]
        fn a_folder_is_told_of_as_a_file_is() {
            let dir = tempfile::tempdir().unwrap();
            let folder = dir.path().join("library.heracles");
            std::fs::create_dir(&folder).unwrap();
            assert!(told(&folder).is_some());
        }
    }
}
