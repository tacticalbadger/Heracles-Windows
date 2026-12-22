//! Joining: taking in what a library file holds. Here it is decided, thing
//! by thing and part by part, from what each side records of it. Deciding
//! writes nothing: `apply` stores what was decided.
//!
//! A reader takes nothing on trust. What the file does not account for is
//! decided as if the file had never heard of it, and waits for a file that
//! does.

use super::super::{Changes, Store, lock};
use super::counts::{Counts, Order};
use super::file::inspect_to_join;
use super::parts::{Kind, Times};
use super::read::{Plan, copies, insides, plan, rows, times};
use super::stamp::stamp;
use super::{apply, delete, identity, right, twice};
use crate::error::{CoreError, Result};
use crate::folder::{Device, JoinReport, LibraryFile, LibraryFileState};
use rusqlite::{Connection, ErrorCode, OpenFlags, Transaction};
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet};

/// What names a thing: its kind and its id.
pub(super) type Key = (Kind, String);

/// What one side records of one part of a thing.
#[derive(Debug, Clone)]
pub(super) struct Part {
    pub counts: Counts,
    /// The counts as the side wrote them, to be stored as they are.
    pub written: String,
    /// `None` when the thing is gone.
    pub hash: Option<String>,
    pub at: String,
}

/// A row of `folder_things`, without the three columns that are a working
/// copy's own bookkeeping.
#[derive(Debug, Clone)]
pub(super) struct Row {
    pub gone: bool,
    pub says: Part,
    pub sits: Part,
}

impl Row {
    /// True if this row records something the file's row does not: a change
    /// to either part that the file has not seen. Counts that are the same
    /// over another hash, or over a mark on one side only, should never
    /// happen, and are such a change too. A row that is merely behind the
    /// file's records nothing the file lacks.
    fn beyond(&self, file: &Row) -> bool {
        let says = self.says.counts.compare(&file.says.counts);
        let sits = self.sits.counts.compare(&file.sits.counts);
        if [says, sits].iter().any(|order| matches!(order, Order::Ahead | Order::Apart)) {
            return true;
        }
        if self.gone != file.gone {
            return says == Order::Same;
        }
        (says == Order::Same && self.says.hash != file.says.hash)
            || (sits == Order::Same && self.sits.hash != file.sits.hash)
    }
}

/// One side of a join: this Mac's library, or the file's.
pub(super) struct Side {
    /// What it records of every thing it has heard of. Of a file, these
    /// are its rows but for those the file itself contradicts.
    pub rows: BTreeMap<Key, Row>,
    /// When each thing it holds was made and last changed, as the thing's
    /// own row has it.
    pub times: HashMap<Key, Times>,
    /// What each thing it holds is inside, as it holds it.
    pub inside: HashMap<Key, Key>,
    /// The things of a file that this join leaves for the next file: what
    /// the file does not account for, and what could not be taken. Nothing
    /// is decided from them. A row among `rows` that is left still says
    /// what the file has heard of.
    pub(super) left: HashSet<Key>,
}

impl Side {
    /// This Mac's side. It is read after a stamp, so every row is of a
    /// thing this Mac holds or of a mark it keeps.
    fn ours(tx: &Connection) -> Result<Side> {
        Ok(Side { rows: rows(tx)?, times: times(tx)?, inside: insides(tx)?, left: HashSet::new() })
    }

    /// The file's side, as far as the file accounts for it.
    ///
    /// A thing with no row is left: only rows are compared. And a file may
    /// contradict itself, with a row that is not gone for a thing it does
    /// not hold, or a gone mark against a thing it still holds. It then
    /// counts as not having the thing at all. The row is dropped, so that
    /// nothing is decided from it and nothing is compared with it: a mark
    /// the file itself contradicts can never delete anything.
    fn of_file(file: &Connection) -> Result<Side> {
        let times = times(file)?;
        let mut rows = rows(file)?;
        let mut left: HashSet<Key> = HashSet::new();
        rows.retain(|key, row| {
            let contradicted = row.gone == times.contains_key(key);
            if contradicted {
                left.insert(key.clone());
            }
            !contradicted
        });
        left.extend(times.keys().filter(|key| !rows.contains_key(*key)).cloned());
        Ok(Side { rows, times, inside: insides(file)?, left })
    }

    /// Leave things of a file for the next file. False if every one of
    /// them was left already, so that nothing has changed.
    pub(super) fn leave(&mut self, keys: HashSet<Key>) -> bool {
        let known = self.left.len();
        self.left.extend(keys);
        self.left.len() > known
    }

    /// What the side records of a thing, if the join goes by it.
    pub(super) fn row(&self, key: &Key) -> Option<&Row> {
        self.rows.get(key).filter(|_| !self.left.contains(key))
    }

    /// True if the side holds the thing: it has heard of it, and it is not
    /// gone.
    pub(super) fn holds(&self, key: &Key) -> bool {
        self.row(key).is_some_and(|row| !row.gone)
    }
}

/// How the two sides stand on one part of a thing. Each is a row of the
/// table in the design, "Taking in the folder's library".
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(super) enum Standing {
    /// This Mac has it, and the file has never heard of it.
    OnlyHere,
    /// The file has it, and this Mac has never heard of it.
    OnlyThere,
    /// The file marks it gone, and this Mac has never heard of it.
    GoneOnlyThere,
    /// This Mac marks it gone, and the file has never heard of it.
    GoneOnlyHere,
    /// Both have it, or both mark it gone, and each has seen what the other
    /// has.
    Same,
    /// Both have it, and the file has seen everything this Mac has, and more.
    Behind,
    /// Both have it, and this Mac has seen everything the file has, and more.
    Ahead,
    /// Both have it, and each has seen a change the other has not. Counts
    /// that are the same over hashes that differ should never happen, and
    /// are apart too.
    Apart,
    /// Both mark it gone, and their counts differ.
    BothGone,
    /// One marks it gone, and the other has it.
    GoneAgainstThere,
}

/// What a join does about one part of a thing.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(super) enum Verdict {
    /// This Mac's part stays as it is.
    Keep,
    /// The file's part is stored here.
    Take,
    /// The two were apart, and this Mac's part is the later, or says what
    /// the file's says: it stays, and its counts become the greater of each.
    /// Also the two the same, the file's at a later time: this Mac's part
    /// stays, at the later time.
    KeepLater,
    /// The two were apart, and the file's part is the later: it is stored
    /// here, and its counts become the greater of each.
    TakeLater,
    /// The two stand in a way that has no rule here: a mark and what it
    /// marks, which `gone` settles. This Mac's part stays exactly as it is,
    /// and the file's is not taken.
    Unsettled,
}

impl Verdict {
    /// True if the file's part is stored here.
    pub(super) fn takes(self) -> bool {
        matches!(self, Verdict::Take | Verdict::TakeLater)
    }

    /// True if the later was chosen: of two apart, or of two the same at
    /// two times. What is recorded of the part is then settled.
    pub(super) fn apart(self) -> bool {
        matches!(self, Verdict::KeepLater | Verdict::TakeLater)
    }

    /// Which of two parts apart is kept: the later by its recorded time,
    /// and of two recorded at one time the greater hash. Two that say the
    /// same thing need nothing but their counts.
    fn later(here: &Part, there: &Part) -> Verdict {
        if here.hash == there.hash || (here.at.as_str(), &here.hash) > (there.at.as_str(), &there.hash) {
            Verdict::KeepLater
        } else {
            Verdict::TakeLater
        }
    }
}

impl Standing {
    /// How the two sides stand on what a thing says.
    fn of_says(here: Option<&Row>, there: Option<&Row>) -> Standing {
        match (here, there) {
            (Some(here), None) if here.gone => Standing::GoneOnlyHere,
            (Some(_), None) => Standing::OnlyHere,
            (None, Some(there)) if there.gone => Standing::GoneOnlyThere,
            (None, Some(_)) => Standing::OnlyThere,
            (Some(here), Some(there)) => match (here.gone, there.gone) {
                (false, false) => Standing::of_part(&here.says, &there.says),
                (true, true) if here.says.counts == there.says.counts => Standing::Same,
                (true, true) => Standing::BothGone,
                (true, false) | (false, true) => Standing::GoneAgainstThere,
            },
            // Neither has heard of it: there is nothing to settle.
            (None, None) => Standing::Same,
        }
    }

    /// How the two sides stand on a part of a thing both have.
    fn of_part(here: &Part, there: &Part) -> Standing {
        match here.counts.compare(&there.counts) {
            Order::Same if here.hash == there.hash => Standing::Same,
            Order::Same | Order::Apart => Standing::Apart,
            Order::Behind => Standing::Behind,
            Order::Ahead => Standing::Ahead,
        }
    }

    /// What is done about a part that stands so: `parts` are this Mac's
    /// and the file's, when both have the thing.
    fn verdict(self, parts: Option<(&Part, &Part)>) -> Verdict {
        match (self, parts) {
            // The same counts and the same hash at two times: two Macs that
            // made the same thing from files of different ages. The later
            // time is kept, so that both end with one row; it makes nobody
            // ahead.
            (Standing::Same, Some((here, there))) if there.at > here.at => Verdict::KeepLater,
            (Standing::Same | Standing::OnlyHere | Standing::GoneOnlyHere | Standing::Ahead, _) => Verdict::Keep,
            (Standing::OnlyThere | Standing::Behind, _) => Verdict::Take,
            (Standing::Apart, Some((here, there))) => Verdict::later(here, there),
            // A mark to record, two sets of marks to make one, and a mark
            // against a thing that is there: what is done about the thing
            // is settled by `gone`, which takes whole a thing brought back.
            (Standing::GoneOnlyThere | Standing::BothGone | Standing::GoneAgainstThere | Standing::Apart, _) => {
                Verdict::Unsettled
            }
        }
    }
}

/// What a join does about one thing: a verdict for each of its two parts.
#[derive(Debug, Clone, PartialEq, Eq)]
pub(super) struct Decision {
    pub kind: Kind,
    pub id: String,
    /// True if this Mac holds the thing as the join begins. What is taken
    /// of a thing it does not hold is the thing whole.
    pub here: bool,
    /// What is done about what the thing says.
    pub says: Verdict,
    /// What is done about where it sits.
    pub sits: Verdict,
    /// The time the file's row was made, when both hold the thing and the
    /// file's time is the earlier. A thing's two times are part of neither
    /// of its parts, and are settled whatever is done about those: of the
    /// times of making the earlier is kept, so that two Macs that each
    /// made the same thing end with one time and do not swap theirs.
    pub earlier: Option<String>,
    /// The time the file's row was last changed, when both hold the thing
    /// and the file's time is the later. Of the times of last change the
    /// later is kept.
    pub later: Option<String>,
    /// The id of the copy the losing version of what the thing says
    /// becomes, when it is kept twice. Set by `twice`, never by `decide`.
    pub copy: Option<String>,
}

impl Decision {
    pub(super) fn key(&self) -> Key {
        (self.kind, self.id.clone())
    }

    /// True if anything of the file's is stored.
    pub(super) fn takes(&self) -> bool {
        self.says.takes() || self.sits.takes()
    }

    /// True if either part was apart.
    pub(super) fn apart(&self) -> bool {
        self.says.apart() || self.sits.apart()
    }
}

/// Decide what is done about every thing either side has heard of. This
/// reads the two sides and nothing else, and it writes nothing.
pub(super) fn decide(mine: &Side, theirs: &Side) -> Vec<Decision> {
    let believed = theirs.rows.keys().filter(|key| !theirs.left.contains(*key));
    let keys: BTreeSet<&Key> = mine.rows.keys().chain(believed).collect();
    keys.into_iter()
        .map(|key| {
            let (here, there) = (mine.row(key), theirs.row(key));
            let says = Standing::of_says(here, there);
            // Where a thing sits is settled apart from what it says only
            // when both sides have it. Otherwise it goes with what it says:
            // a thing is taken whole, or not at all.
            let both = here.zip(there).filter(|(here, there)| !here.gone && !there.gone);
            let sits = both.map_or(says, |(here, there)| Standing::of_part(&here.sits, &there.sits));
            let times = both.and_then(|_| mine.times.get(key).zip(theirs.times.get(key)));
            let earlier = times.filter(|(ours, file)| file.made < ours.made).map(|(_, file)| file.made.clone());
            let later = times.filter(|(ours, file)| file.changed > ours.changed).map(|(_, file)| file.changed.clone());
            let says = says.verdict(both.map(|(here, there)| (&here.says, &there.says)));
            let sits = sits.verdict(both.map(|(here, there)| (&here.sits, &there.sits)));
            Decision { kind: key.0, id: key.1.clone(), here: mine.holds(key), says, sits, earlier, later, copy: None }
        })
        .collect()
}

/// Join the library file at `path`, a private copy, into the store's
/// library: stamp, decide, store, delete, and stamp what the join itself
/// changed, in one write. Either all of it is stored or none of it is.
/// Before the first join of a day that changes anything, the library is
/// copied whole for safety.
///
/// `only`, for the core's tests alone, names the things to delete in place
/// of those the join decides to delete.
pub(super) fn join(
    store: &Store,
    path: &str,
    device: &Device,
    now: &str,
    only: Option<&[String]>,
) -> Result<JoinReport> {
    let file = open(path)?;
    let work = |tx: &Transaction, changes: &mut Changes| join_in(store, tx, changes, &file, device, now, only);
    let mut connection = lock(&store.connection);
    super::library::safety_copy(store, &mut connection, now, &work)?;
    store.write_holding(connection, work).map_err(in_its_own_words)
}

/// A library file opened to be joined.
pub(super) struct File {
    /// What `inspect` found it to be.
    pub looked: LibraryFile,
    pub connection: Connection,
}

/// Open the library file at `path` to be read, if it is a library file this
/// build can take in. Anything else is refused.
pub(super) fn open(path: &str) -> Result<File> {
    let looked = inspect_to_join(path);
    if looked.state != LibraryFileState::Good {
        return Err(CoreError::invalid("the file is not a library file this version of Heracles can take in"));
    }
    let connection =
        Connection::open_with_flags(path, OpenFlags::SQLITE_OPEN_READ_ONLY | OpenFlags::SQLITE_OPEN_NO_MUTEX)?;
    Ok(File { looked, connection })
}

/// The join itself, in a write that is already open and that the caller
/// commits: everything `join` does but the write.
pub(super) fn join_in(
    store: &Store,
    tx: &Connection,
    changes: &mut Changes,
    file: &File,
    device: &Device,
    now: &str,
    only: Option<&[String]>,
) -> Result<JoinReport> {
    let (looked, file) = (&file.looked, &file.connection);
    if !super::library::is_ours(tx, looked.library_id.as_deref())? {
        return Err(CoreError::invalid("the file is another library's, and is not joined into this one"));
    }
    // A thing may be stored before what it is inside. The rules are
    // checked when the write is committed, and not before.
    tx.execute_batch("PRAGMA defer_foreign_keys = ON")?;
    let mut copy = identity::copy_id(tx, device)?;
    // A working copy that has gone back in time, put back from a backup,
    // is a new working copy from here on: what it changes is then apart
    // from what it sent before, and overrules nothing.
    if gone_back(tx, file, &copy)? {
        let lost = copy;
        copy = identity::fresh_copy_id(tx, device)?;
        set_apart(tx, file, &lost, &copy)?;
    }
    stamp(tx, &copy, now)?;

    let mine = Side::ours(tx)?;
    let mut theirs = Side::of_file(file)?;
    let Plan { decisions, held, losing, gone } = plan(tx, &mine, &mut theirs, file)?;
    // A copy's title names a working copy, which this Mac may know only
    // from the file.
    apply::names(tx, &copies(file)?)?;
    let taken = apply::store(tx, &decisions, &held, &mine, &theirs, changes)?;
    for key in &gone.kept {
        apply::stays(tx, key, &mine, &theirs, &copy)?;
    }
    let kept_twice = twice::keep(tx, &decisions, &losing, &mine, &theirs, changes)?;
    let doomed = match only {
        None => gone.deleted,
        Some(ids) => mine.times.keys().filter(|key| ids.contains(&key.1)).cloned().collect(),
    };
    // There is always a notebook the sidebar shows, neither in the trash
    // nor archived, for the GitHub board.
    let doomed = right::before_deleting(tx, &doomed, &mine, &theirs, &copy, changes)?;
    let deleted = delete::delete(store, tx, &doomed, &gone.places, &theirs, changes)?;
    for (key, mark) in &gone.marks {
        delete::record(tx, key, mark)?;
    }
    right::put_right(tx, changes, &identity::library_id(tx)?.unwrap_or_default())?;
    stamp(tx, &copy, now)?;

    // This Mac is ahead when it holds something the file lacks: a thing
    // the file has no row for, or a change the file's row has not seen.
    // A row the file contradicts is no row. A thing the join could not
    // take does not make this Mac ahead: its row is compared as it is,
    // the file is the one ahead there, and a file made here would have
    // nothing to tell it. Two Macs would write back and forth for ever.
    let ahead = rows(tx)?.iter().any(|(key, row)| theirs.rows.get(key).is_none_or(|file| row.beyond(file)));
    let left = u32::try_from(theirs.left.len()).unwrap_or(u32::MAX);
    Ok(JoinReport { taken, deleted, kept_twice, left, ahead })
}

/// True if the file has, for any part of any thing, a higher count for the
/// working copy `copy` than this library holds: it has seen changes of
/// this working copy's that this library has lost. A thing this library
/// has no row for counts as 0.
fn gone_back(tx: &Connection, file: &Connection, copy: &str) -> Result<bool> {
    let ours = rows(tx)?;
    Ok(rows(file)?.iter().any(|(key, row)| {
        let here = ours.get(key);
        row.says.counts.of(copy) > here.map_or(0, |here| here.says.counts.of(copy))
            || row.sits.counts.of(copy) > here.map_or(0, |here| here.sits.counts.of(copy))
    }))
}

/// After a working copy has gone back, and before it stamps: of every part
/// it has lost changes of its own to, under its old id `lost`, set apart
/// from the file's each that may hold something typed since it went back.
/// Such a part has the count of the new id `fresh` put up by one, its time
/// left as it is, so that it is apart from the file's and never behind it.
/// What the file holds the same, or is plainly ahead of, is left to catch up.
fn set_apart(tx: &Connection, file: &Connection, lost: &str, fresh: &str) -> Result<()> {
    let theirs = rows(file)?;
    for (key, here) in rows(tx)? {
        let Some(there) = theirs.get(&key) else { continue };
        for (part, ours, file) in [("says", &here.says, &there.says), ("sits", &here.sits, &there.sits)] {
            if !kept_apart(ours, file, lost) {
                continue;
            }
            let mut counts = ours.counts.clone();
            counts.bump(fresh);
            let sql = format!("UPDATE folder_things SET {part}_counts = ?3 WHERE kind = ?1 AND id = ?2");
            tx.execute(&sql, rusqlite::params![key.0.as_str(), key.1, counts.to_json()])?;
        }
    }
    Ok(())
}

/// True if a part of a working copy that has gone back must be set apart
/// from the file's: the file has a greater count for the old id `lost`
/// than this library, and says something else, and it cannot be shown
/// that this library's part is plainly behind. It is plainly behind only
/// when the two counts differ in `lost`'s count alone, so that the file's
/// time was set by this Mac's own clock, and this library's time is the
/// earlier. When in doubt it is set apart, which keeps both versions.
fn kept_apart(here: &Part, there: &Part, lost: &str) -> bool {
    if there.counts.of(lost) <= here.counts.of(lost) || here.hash == there.hash {
        return false;
    }
    let behind = here.counts.differ_only_in(&there.counts, lost) && here.at < there.at;
    !behind
}

/// A join's error, said in the join's own words: a rule of the database
/// that the join would have broken is `CoreError::Join`. The write is
/// undone either way.
pub(super) fn in_its_own_words(error: CoreError) -> CoreError {
    match error {
        CoreError::Database(rusqlite::Error::SqliteFailure(failure, message))
            if failure.code == ErrorCode::ConstraintViolation =>
        {
            CoreError::Join(message.unwrap_or_else(|| failure.to_string()))
        }
        other => other,
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::model::NewNote;

    fn part(counts: &str, hash: Option<&str>) -> Part {
        Part {
            counts: Counts::parse(counts).unwrap(),
            written: counts.to_string(),
            hash: hash.map(String::from),
            at: TEN.to_string(),
        }
    }

    /// A thing that is there, with the same counts and hash for each part.
    fn there(counts: &str, hash: &str) -> Row {
        Row { gone: false, says: part(counts, Some(hash)), sits: part(counts, Some(hash)) }
    }

    fn gone(counts: &str) -> Row {
        Row { gone: true, says: part(counts, None), sits: part("{}", None) }
    }

    const TEN: &str = "2026-12-21T10:00:00.000Z";
    const ELEVEN: &str = "2026-12-21T11:00:00.000Z";

    /// A side that has this row for one thing, last changed at `changed`.
    fn side(row: Option<Row>, changed: &str) -> Side {
        made(row, TEN, changed)
    }

    /// A side that has this row for one thing, made and last changed then.
    fn made(row: Option<Row>, made: &str, changed: &str) -> Side {
        let key = (Kind::Note, "garden".to_string());
        let times = Times { made: made.to_string(), changed: changed.to_string() };
        let times = row.iter().filter(|row| !row.gone).map(|_| (key.clone(), times.clone())).collect();
        Side {
            rows: row.into_iter().map(|row| (key.clone(), row)).collect(),
            times,
            inside: HashMap::new(),
            left: HashSet::new(),
        }
    }

    /// The one decision made about a thing that stands so on each side,
    /// when the file's time of last change is the later.
    fn decided(here: Option<Row>, there: Option<Row>) -> Decision {
        let mut decisions = decide(&side(here, TEN), &side(there, ELEVEN));
        assert_eq!(decisions.len(), 1);
        decisions.remove(0)
    }

    #[test]
    fn what_only_one_side_has_is_kept_or_taken_whole() {
        let kept = decided(Some(there(r#"{"a":1}"#, "h")), None);
        assert_eq!((kept.here, kept.says, kept.sits), (true, Verdict::Keep, Verdict::Keep));

        let taken = decided(None, Some(there(r#"{"a":1}"#, "h")));
        assert_eq!((taken.here, taken.says, taken.sits), (false, Verdict::Take, Verdict::Take));
    }

    #[test]
    fn each_part_of_what_both_have_is_decided_by_its_own_counts() {
        let same = decided(Some(there(r#"{"a":1}"#, "h")), Some(there(r#"{"a":1}"#, "h")));
        assert_eq!((same.says, same.sits), (Verdict::Keep, Verdict::Keep));
        assert!(!same.takes());

        let behind = decided(Some(there(r#"{"a":1}"#, "h")), Some(there(r#"{"a":2}"#, "i")));
        assert_eq!((behind.here, behind.says, behind.sits), (true, Verdict::Take, Verdict::Take));

        let ahead = decided(Some(there(r#"{"a":2,"b":1}"#, "i")), Some(there(r#"{"a":2}"#, "h")));
        assert_eq!((ahead.says, ahead.sits), (Verdict::Keep, Verdict::Keep));

        // Behind in what it says, and ahead in where it sits.
        let mut mine = there(r#"{"a":1}"#, "h");
        mine.sits = part(r#"{"a":1,"b":1}"#, Some("moved"));
        let mut file = there(r#"{"a":2}"#, "i");
        file.sits = part(r#"{"a":1}"#, Some("h"));
        let mixed = decided(Some(mine), Some(file));
        assert_eq!((mixed.says, mixed.sits), (Verdict::Take, Verdict::Keep));
    }

    #[test]
    fn what_is_apart_or_gone_is_named_and_a_mark_is_left_to_gone() {
        let a = || there(r#"{"a":2}"#, "h");
        let standing = |here: Option<Row>, there: Option<Row>| Standing::of_says(here.as_ref(), there.as_ref());

        assert_eq!(standing(Some(a()), Some(there(r#"{"b":1}"#, "i"))), Standing::Apart);
        assert_eq!(standing(Some(a()), Some(there(r#"{"a":2}"#, "i"))), Standing::Apart, "same counts, another hash");
        assert_eq!(standing(None, Some(gone(r#"{"a":2}"#))), Standing::GoneOnlyThere);
        assert_eq!(standing(Some(gone(r#"{"a":2}"#)), None), Standing::GoneOnlyHere);
        assert_eq!(standing(Some(gone(r#"{"a":2}"#)), Some(gone(r#"{"a":2}"#))), Standing::Same);
        assert_eq!(standing(Some(gone(r#"{"a":2}"#)), Some(gone(r#"{"a":3}"#))), Standing::BothGone);
        assert_eq!(standing(Some(a()), Some(gone(r#"{"a":3}"#))), Standing::GoneAgainstThere);
        assert_eq!(standing(Some(gone(r#"{"a":3}"#)), Some(a())), Standing::GoneAgainstThere);

        // A mark has no rule here: `gone` settles it. Nothing is taken,
        // whichever side has seen more.
        for (here, file) in [
            (None, Some(gone(r#"{"a":2}"#))),
            (Some(gone(r#"{"a":2}"#)), Some(gone(r#"{"a":3}"#))),
            (Some(a()), Some(gone(r#"{"a":3}"#))),
            (Some(gone(r#"{"a":1}"#)), Some(a())),
        ] {
            let decision = decided(here, file);
            assert_eq!((decision.says, decision.sits), (Verdict::Unsettled, Verdict::Unsettled), "{decision:?}");
            assert!(!decision.takes(), "{decision:?}");
        }
    }

    #[test]
    fn two_parts_apart_are_settled_by_the_later() {
        let at = |counts: &str, hash: &str, at: &str| Part { at: at.to_string(), ..part(counts, Some(hash)) };
        let row = |says: Part, sits: Part| Row { gone: false, says, sits };
        let verdicts = |here: Row, file: Row| {
            let decision = decided(Some(here), Some(file));
            (decision.says, decision.sits)
        };

        // The later time wins, whichever hash is the greater.
        let mine = row(at(r#"{"a":2}"#, "z", ELEVEN), at(r#"{"a":2}"#, "a", TEN));
        let file = row(at(r#"{"b":1}"#, "a", TEN), at(r#"{"b":1}"#, "z", ELEVEN));
        assert_eq!(verdicts(mine, file), (Verdict::KeepLater, Verdict::TakeLater));

        // At one time, the greater hash.
        let mine = row(at(r#"{"a":2}"#, "a", TEN), at(r#"{"a":2}"#, "z", TEN));
        let file = row(at(r#"{"b":1}"#, "z", TEN), at(r#"{"b":1}"#, "a", TEN));
        assert_eq!(verdicts(mine, file), (Verdict::TakeLater, Verdict::KeepLater));

        // Two that say the same thing keep this Mac's, however late the
        // file's is: only the counts are settled.
        let mine = row(at(r#"{"a":2}"#, "h", TEN), at(r#"{"a":2}"#, "h", TEN));
        let file = row(at(r#"{"b":1}"#, "h", ELEVEN), at(r#"{"b":1}"#, "h", ELEVEN));
        assert_eq!(verdicts(mine, file), (Verdict::KeepLater, Verdict::KeepLater));

        // A part apart does not hold the other part back.
        let mut moved = there(r#"{"a":2}"#, "h");
        moved.sits = part(r#"{"a":2,"b":1}"#, Some("moved"));
        let mut file = there(r#"{"a":3}"#, "i");
        file.sits = part(r#"{"a":2,"c":1}"#, Some("moved elsewhere"));
        let decision = decided(Some(moved), Some(file));
        assert_eq!((decision.says, decision.sits), (Verdict::Take, Verdict::TakeLater));
        assert!(decision.takes() && decision.apart() && decision.copy.is_none());
    }

    #[test]
    fn the_same_part_at_two_times_keeps_the_later_time() {
        let at = |at: &str| Part { at: at.to_string(), ..part(r#"{"kept":1}"#, Some("h")) };
        let row = |says: &str, sits: &str| Row { gone: false, says: at(says), sits: at(sits) };
        let verdicts = |here: Row, file: Row| {
            let decision = decided(Some(here), Some(file));
            (decision.says, decision.sits, decision.takes())
        };

        // The file's is later in where it sits: that time is kept, nothing
        // of the file's is stored.
        assert_eq!(verdicts(row(TEN, TEN), row(TEN, ELEVEN)), (Verdict::Keep, Verdict::KeepLater, false));
        // This Mac's is the later, or both are at one time: nothing to do.
        assert_eq!(verdicts(row(ELEVEN, ELEVEN), row(TEN, TEN)), (Verdict::Keep, Verdict::Keep, false));
        assert_eq!(verdicts(row(TEN, TEN), row(TEN, TEN)), (Verdict::Keep, Verdict::Keep, false));
        // It makes nobody ahead.
        assert!(!row(TEN, TEN).beyond(&row(ELEVEN, ELEVEN)));
        assert!(!row(ELEVEN, ELEVEN).beyond(&row(TEN, TEN)));
    }

    #[test]
    fn a_row_is_beyond_the_files_only_by_what_the_file_has_not_seen() {
        let row = |says: &str, sits: &str| Row { sits: part(sits, Some("h")), ..there(says, "h") };
        let mark = |says: &str| Row { gone: true, says: part(says, None), sits: part(r#"{"a":1}"#, None) };
        let file = row(r#"{"a":2}"#, r#"{"a":1}"#);

        assert!(!file.beyond(&file));
        assert!(!row(r#"{"a":1}"#, r#"{"a":1}"#).beyond(&file), "the file has seen more, and this row nothing else");
        assert!(row(r#"{"a":3}"#, r#"{"a":1}"#).beyond(&file), "ahead in what it says");
        assert!(row(r#"{"a":1}"#, r#"{"a":1,"b":1}"#).beyond(&file), "behind in one part and ahead in the other");
        assert!(row(r#"{"a":1,"b":1}"#, r#"{"a":1}"#).beyond(&file), "apart");
        assert!(mark(r#"{"a":3}"#).beyond(&file), "a delete the file has not seen");
        assert!(!file.beyond(&mark(r#"{"a":3}"#)), "a mark that has seen all of it");
        assert!(!mark(r#"{"a":3}"#).beyond(&mark(r#"{"a":4}"#)));

        // What should never happen counts as a change the file has not
        // seen: the same counts over another hash, or over one mark.
        assert!(there(r#"{"a":2}"#, "i").beyond(&there(r#"{"a":2}"#, "h")));
        assert!(mark(r#"{"a":2}"#).beyond(&file));
        assert!(file.beyond(&mark(r#"{"a":2}"#)));
    }

    #[test]
    fn the_later_time_of_last_change_is_the_one_kept() {
        let row = || Some(there(r#"{"a":1}"#, "h"));
        let later = |ours: &str, file: &str| decide(&side(row(), ours), &side(row(), file)).remove(0).later;

        assert_eq!(later(TEN, ELEVEN).as_deref(), Some(ELEVEN));
        assert_eq!(later(ELEVEN, TEN), None);
        assert_eq!(later(TEN, TEN), None);

        // It is part of neither part, so it is kept whatever is done about
        // them, when both sides hold the thing. A thing only one side holds
        // has one time and no other.
        let apart = decided(Some(there(r#"{"a":1}"#, "h")), Some(there(r#"{"b":1}"#, "i")));
        assert_eq!(apart.later.as_deref(), Some(ELEVEN));
        assert_eq!(decided(None, row()).later, None);
        assert_eq!(decided(Some(there(r#"{"a":1}"#, "h")), Some(gone(r#"{"a":2}"#))).later, None);
    }

    #[test]
    fn the_earlier_time_of_making_is_the_one_kept() {
        let row = || Some(there(r#"{"a":1}"#, "h"));
        let earlier =
            |ours: &str, file: &str| decide(&made(row(), ours, ELEVEN), &made(row(), file, ELEVEN)).remove(0).earlier;

        assert_eq!(earlier(ELEVEN, TEN).as_deref(), Some(TEN));
        assert_eq!(earlier(TEN, ELEVEN), None);
        assert_eq!(earlier(TEN, TEN), None);
        // A thing taken for the first time has the file's time and no other.
        assert_eq!(decide(&made(None, ELEVEN, ELEVEN), &made(row(), TEN, ELEVEN)).remove(0).earlier, None);
    }

    #[test]
    fn a_file_that_contradicts_itself_counts_as_not_having_the_thing() {
        let dir = tempfile::tempdir().unwrap();
        let store = Store::open(dir.path()).unwrap();
        let page = |title: &str| {
            store.create_note(NewNote { title: Some(title.to_string()), ..NewNote::default() }).unwrap().id
        };
        let (sound, marked, uncounted) = (page("Garden plan"), page("Seed list"), page("Frost dates"));
        let key = |id: &str| (Kind::Note, id.to_string());

        let side = store
            .read(|file| {
                let record = |id: &str, gone: bool| {
                    file.execute(
                        "INSERT INTO folder_things (kind, id, gone, says_counts, says_hash, says_at,
                                                    sits_counts, sits_hash, sits_at)
                         VALUES ('note', ?1, ?2, '{\"a\":1}', ?3, ?4, '{\"a\":1}', ?3, ?4)",
                        rusqlite::params![id, gone, (!gone).then_some("h"), TEN],
                    )
                };
                record(&sound, false)?; // A thing, and its row.
                record("deleted", true)?; // A mark, and no thing: as it should be.
                record("phantom", false)?; // A row that is not gone, and no thing.
                record(&marked, true)?; // A mark against a thing that is there.
                Side::of_file(file)
            })
            .unwrap();

        assert!(side.row(&key(&sound)).is_some() && side.holds(&key(&sound)));
        assert!(side.row(&key("deleted")).is_some_and(|row| row.gone) && !side.holds(&key("deleted")));
        // The file counts as not having these, for deciding and for what
        // this Mac's rows are compared with.
        for id in ["phantom", marked.as_str()] {
            assert!(side.row(&key(id)).is_none() && !side.holds(&key(id)), "{id}");
            assert!(!side.rows.contains_key(&key(id)), "{id}");
            assert!(side.left.contains(&key(id)), "{id}");
        }
        // A thing with no row is left too, and so is the notebook here.
        assert!(side.left.contains(&key(&uncounted)) && side.row(&key(&uncounted)).is_none());
        assert_eq!(side.left.len(), 4);

        // A mark the file contradicts is nothing to decide from: a Mac
        // that holds the thing keeps it, as a thing the file never heard of.
        let mine = Side {
            rows: [(key(&marked), there(r#"{"a":1}"#, "h"))].into(),
            times: HashMap::new(),
            inside: HashMap::new(),
            left: HashSet::new(),
        };
        let decisions = decide(&mine, &side);
        let kept = decisions.iter().find(|decision| decision.id == marked).expect("a decision for what is held");
        assert_eq!((kept.here, kept.says, kept.sits), (true, Verdict::Keep, Verdict::Keep));
    }

    #[test]
    fn a_part_lost_by_going_back_is_set_apart_unless_it_is_plainly_behind() {
        let at = |counts: &str, hash: Option<&str>, at: &str| Part { at: at.to_string(), ..part(counts, hash) };
        let apart = |here: Part, file: Part| kept_apart(&here, &file, "a");

        // Behind in the old id's count alone, and earlier: it catches up.
        assert!(!apart(at(r#"{"a":1}"#, Some("h"), TEN), at(r#"{"a":3}"#, Some("i"), ELEVEN)));
        assert!(!apart(at(r#"{"a":1,"b":2}"#, Some("h"), TEN), at(r#"{"a":3,"b":2}"#, Some("i"), ELEVEN)));
        // The same as the file's: nothing to keep.
        assert!(!apart(at(r#"{"a":1}"#, Some("h"), ELEVEN), at(r#"{"a":3}"#, Some("h"), TEN)));
        assert!(!apart(at(r#"{"a":1}"#, None, ELEVEN), at(r#"{"a":3}"#, None, TEN)));
        // The file has lost nothing of the old id's.
        assert!(!apart(at(r#"{"a":3}"#, Some("h"), ELEVEN), at(r#"{"a":3,"b":1}"#, Some("i"), TEN)));
        assert!(!apart(at(r#"{"a":3}"#, Some("h"), TEN), at(r#"{"a":2}"#, Some("i"), ELEVEN)));

        // Changed here later than the file's change: typed since it went back.
        assert!(apart(at(r#"{"a":2}"#, Some("h"), ELEVEN), at(r#"{"a":3}"#, Some("i"), TEN)));
        // At the same moment: it cannot be shown to be behind.
        assert!(apart(at(r#"{"a":2}"#, Some("h"), TEN), at(r#"{"a":3}"#, Some("i"), TEN)));
        // Another working copy changed it too, so the times are two clocks'.
        assert!(apart(at(r#"{"a":1}"#, Some("h"), TEN), at(r#"{"a":3,"b":1}"#, Some("i"), ELEVEN)));
        assert!(apart(at(r#"{"a":1,"c":1}"#, Some("h"), TEN), at(r#"{"a":3}"#, Some("i"), ELEVEN)));
        // A gone mark in the file, against a part typed here since.
        assert!(apart(at(r#"{"a":2}"#, Some("h"), ELEVEN), at(r#"{"a":3}"#, None, TEN)));
    }

    #[test]
    fn counts_that_differ_in_one_copy_alone() {
        let counts = |json: &str| Counts::parse(json).unwrap();
        assert!(counts(r#"{"a":1}"#).differ_only_in(&counts(r#"{"a":3}"#), "a"));
        assert!(counts("{}").differ_only_in(&counts(r#"{"a":3}"#), "a"));
        assert!(counts(r#"{"a":1,"b":2}"#).differ_only_in(&counts(r#"{"a":3,"b":2}"#), "a"));
        assert!(!counts(r#"{"a":1}"#).differ_only_in(&counts(r#"{"a":3,"b":1}"#), "a"));
        assert!(!counts(r#"{"a":1,"b":2}"#).differ_only_in(&counts(r#"{"a":3,"b":1}"#), "a"));
        assert!(!counts(r#"{"a":1}"#).differ_only_in(&counts(r#"{"a":3}"#), "b"));
    }

    #[test]
    fn leaving_out_what_is_left_already_changes_nothing() {
        let key = |id: &str| (Kind::Note, id.to_string());
        let mut side = side(None, TEN);
        assert!(side.leave([key("garden")].into()));
        assert!(side.leave([key("garden"), key("shed")].into()));
        assert!(!side.leave([key("shed")].into()));
        assert!(!side.leave(HashSet::new()));
    }
}
