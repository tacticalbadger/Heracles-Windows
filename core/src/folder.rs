//! A library kept in a folder: what crosses to the app.
//!
//! What is here touches no database. The work is in `store/folder`.

/// The Mac the app runs on, as it tells the core. `hardware` is what stays
/// the same for as long as it is the same Mac, and `name` is what the
/// person calls it.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Device {
    pub hardware: String,
    pub name: String,
}

/// What a library file was found to be.
#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum LibraryFileState {
    /// A whole library, of a schema this build knows.
    Good,
    /// Made by a newer version of Heracles. Nothing in it is taken.
    Newer,
    /// Not there, not a database, damaged, or not a library.
    Unreadable,
}

/// A library file, as looked at.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct LibraryFile {
    pub state: LibraryFileState,
    /// The library's id. `Some` only when the file is good, and so are the
    /// two after it.
    pub library_id: Option<String>,
    /// The file's own id, new each time a file is made.
    pub file_id: Option<String>,
    /// The name of the working copy that made it.
    pub written_by: Option<String>,
    /// True if the library holds nothing but the notebook it was born with.
    pub never_used: bool,
}

/// What joining a library file did to this library.
#[derive(Debug, Clone, Default, PartialEq, Eq, uniffi::Record)]
pub struct JoinReport {
    /// How many things were stored from the file, whole or in part.
    pub taken: u32,
    /// How many things the join deleted.
    pub deleted: u32,
    /// The ids of the copies made of versions that were kept twice.
    pub kept_twice: Vec<String>,
    /// How many things of the file's were left for the next file, because
    /// the file does not account for them or they could not be stored here.
    pub left: u32,
    /// True if this library now holds something the file lacks: a thing the
    /// file has never heard of, or a change the file has not seen. A file
    /// made from it would then tell the folder something new. A thing the
    /// file has more of, and that could not be taken, does not make it true.
    pub ahead: bool,
}

/// What "Use That Library" did: where this Mac's library was set aside, and
/// what joining the library taken in its place did.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct UseReport {
    /// The path of the copy kept of the library that was set aside.
    pub set_aside: String,
    pub join: JoinReport,
}

/// What a file in the folder looks like from outside, without opening it:
/// enough to tell that it was replaced. Two marks are the same file only
/// when all three agree.
#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Record)]
pub struct FileMark {
    pub size: u64,
    /// When it was last written, in nanoseconds since 1970.
    pub modified: i64,
    /// The file's number on its disk. 0 where the system gives none.
    pub number: u64,
}

/// A library file in the folder beside the main one, as a service leaves
/// one when two Macs wrote at once.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Stray {
    /// Its name in the folder.
    pub name: String,
    /// The private copy made of it.
    pub copy: String,
    /// What that copy was found to be.
    pub file: LibraryFile,
}

/// What a look at the folder found.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Look {
    /// The mark of `library.heracles`, or `None` if the folder has none.
    pub mark: Option<FileMark>,
    /// The private copy made of it this time, or `None` if it was not read.
    pub copy: Option<String>,
    /// What that copy was found to be. Unreadable, with no copy, when
    /// `library.heracles` is not a file.
    pub file: Option<LibraryFile>,
    /// Every other `*.heracles` file in the folder, copied and looked at,
    /// but for those Heracles set aside as unreadable, which are skipped.
    pub strays: Vec<Stray>,
    /// True if the folder holds something that is not Heracles's: anything
    /// but a `.heracles` file, `images`, `files`, or a name that begins
    /// with a dot.
    pub others: bool,
}

/// What carrying pictures and PDFs between this Mac and the folder did.
#[derive(Debug, Clone, Default, PartialEq, Eq, uniffi::Record)]
pub struct CarryReport {
    /// How many files were copied into the folder.
    pub put_in: u32,
    /// The hashes of the files copied from the folder, that this Mac has now.
    pub brought: Vec<String>,
    /// How many files a note here uses that neither this Mac nor the folder
    /// has whole.
    pub waiting: u32,
    /// How many PDFs let go of here were removed from the folder.
    pub removed: u32,
}
