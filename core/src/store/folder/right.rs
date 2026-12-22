//! Putting things right after a join. Two Macs can each make a change that
//! is fine alone and wrong together: a page added to a section the other
//! Mac put in the trash, two notes each moved into the other, the last
//! notebooks deleted one on each Mac, two pages given the same place. Once
//! a join has stored and deleted what it decided, what it leaves where it
//! cannot be seen is moved to where it can.
//!
//! The rules read only what every Mac holds alike, and "first" is by
//! position and then by id, so two Macs that put the same thing right put
//! it in the same place. What is put right is this Mac's own change: the
//! join's closing stamp counts it, and it travels in this Mac's next file.
//!
//! Only what is wrong is touched, and the GitHub board is never counted
//! among its siblings here: it is not stamped, and does not travel. It is
//! moved only out of a notebook in the trash, on this Mac alone.

use super::super::notes::{NoteRow, insert_note};
use super::super::{Changes, now, query_ids, query_optional};
use super::apply;
use super::counts::Counts;
use super::identity::{board_id, derived_id, library_id};
use super::join::{Key, Side};
use super::parts::{self, Kind};
use crate::error::Result;
use crate::model::NoteKind;
use rusqlite::{Connection, params};
use std::cmp::Ordering;
use std::collections::{BTreeMap, BTreeSet, HashMap, HashSet};

/// The tag of the derived id of the notebook made when none is left.
const TAG: &str = "heracles-notebook";

/// Put right what the join left, in this order: a library with no notebook
/// the sidebar shows is given one, a note in the trash's keeping comes out,
/// a loop is broken, the GitHub board comes out of a notebook in the trash,
/// and siblings that share a position are given places of their own. Each
/// note or list touched is announced.
///
/// The notebook comes first, so that what comes out of the trash or out of
/// a loop always has a notebook to go to that is shown. The design lists it
/// later; the order here is the one settled after it.
pub(super) fn put_right(tx: &Connection, changes: &mut Changes, library: &str) -> Result<()> {
    let board = board_id(tx)?;
    let board = board.as_deref();
    if first_notebook(tx)?.is_none() {
        notebook(tx, library, changes)?;
    }
    out_of_the_trash(tx, changes, board)?;
    if notes_in_loops(tx, changes, board)? {
        // A note that hung below a loop of notes in the trash now has a
        // notebook above it, and is brought out as any other.
        out_of_the_trash(tx, changes, board)?;
    }
    tasks_in_loops(tx, changes, board)?;
    board_out_of_the_trash(tx, changes, board)?;
    places_of_their_own(tx, changes, board)
}

/// Before a join deletes, see that a notebook the sidebar shows (one
/// neither in the trash nor archived) stays: there is always one. If what
/// it deletes would leave none, the notebook made when none is left is
/// made first, or brought out of the trash or the archive, so that the
/// GitHub board has one to go to; it is the same notebook `put_right`
/// would give the library afterwards. If that notebook is
/// itself among what is to be deleted, it is taken out and stays, as a
/// thing staying against a mark does (`apply::stays`), so that its staying
/// outranks the mark on every Mac.
///
/// Returns what is to be deleted.
pub(super) fn before_deleting(
    tx: &Connection,
    doomed: &BTreeSet<Key>,
    mine: &Side,
    theirs: &Side,
    copy: &str,
    changes: &mut Changes,
) -> Result<BTreeSet<Key>> {
    let mut doomed = doomed.clone();
    let notebooks = query_ids(tx, "SELECT id FROM notes WHERE kind = 'notebook' AND trashed = 0 AND archived = 0", [])?;
    if notebooks.into_iter().any(|id| !doomed.contains(&(Kind::Note, id))) {
        return Ok(doomed);
    }
    let library = library_id(tx)?.unwrap_or_default();
    let key = (Kind::Note, notebook_id(&library));
    if doomed.remove(&key) {
        apply::stays(tx, &key, mine, theirs, copy)?;
        changes.note(&key.1);
    }
    notebook(tx, &library, changes)?;
    Ok(doomed)
}

/// The id of the notebook made when none is left, the same on every Mac of
/// the library.
fn notebook_id(library: &str) -> String {
    derived_id(TAG, library, "")
}

/// Give the library the notebook made when none is left, and return its
/// id. It is made, titled `Notebook`, at the top one place after the last
/// note there, in the trash or not, the GitHub board not counted: no note
/// at the top shares its place, so none is renumbered on its account. If
/// its id is marked gone here, the closing stamp finds it there again and
/// clears the mark. If it is there already and in the trash or archived,
/// it alone is brought out where it is: what was put in the trash with it
/// stays there, and is shown there.
fn notebook(tx: &Connection, library: &str, changes: &mut Changes) -> Result<String> {
    let id = notebook_id(library);
    let sql = "SELECT trashed OR archived FROM notes WHERE id = ?1";
    let hidden: Option<bool> = query_optional(tx, sql, [&id], |row| row.get(0))?;
    match hidden {
        Some(false) => return Ok(id),
        Some(true) => {
            tx.execute("UPDATE notes SET trashed = 0, archived = 0 WHERE id = ?1", [&id])?;
        }
        None => insert_note(
            tx,
            NoteRow {
                id: &id,
                kind: NoteKind::Notebook,
                parent_id: None,
                title: "Notebook",
                icon: None,
                position: after_the_top(tx)?,
                now: &now(),
            },
        )?,
    }
    changes.note(&id);
    Ok(id)
}

/// The first notebook the sidebar shows, neither in the trash nor
/// archived: by position, then id.
fn first_notebook(tx: &Connection) -> Result<Option<String>> {
    let sql = "SELECT id FROM notes WHERE kind = 'notebook' AND trashed = 0 AND archived = 0
               ORDER BY position, id LIMIT 1";
    query_optional(tx, sql, [], |row| row.get(0))
}

/// The position after the last note at the top, in the trash or not, the
/// GitHub board not counted (where it sits is this Mac's alone).
fn after_the_top(tx: &Connection) -> Result<i64> {
    let board = board_id(tx)?;
    let sql = "SELECT COALESCE(MAX(position) + 1, 0) FROM notes WHERE parent_id IS NULL AND id IS NOT ?1";
    Ok(tx.query_row(sql, [board], |row| row.get(0))?)
}

/// The position after the last of `parent`'s notes, the GitHub board not
/// counted.
fn end_of(tx: &Connection, parent: &str, board: Option<&str>) -> Result<i64> {
    let sql = "SELECT COALESCE(MAX(position) + 1, 0) FROM notes WHERE parent_id = ?1 AND id IS NOT ?2";
    Ok(tx.query_row(sql, params![parent, board], |row| row.get(0))?)
}

/// Put a note at the end of `home`'s notes, and announce it.
fn move_note(tx: &Connection, changes: &mut Changes, id: &str, home: &str, board: Option<&str>) -> Result<()> {
    let position = end_of(tx, home, board)?;
    tx.execute("UPDATE notes SET parent_id = ?2, position = ?3 WHERE id = ?1", params![id, home, position])?;
    changes.note(id);
    Ok(())
}

/// A note not in the trash whose parent is (a page added on one Mac to a
/// section trashed on the other) is moved up to the nearest note above it
/// that is not, or else to the first notebook the sidebar shows (neither
/// in the trash nor archived), as bringing a note back from the trash does.
/// There is always such a notebook: it is made first if there is none.
fn out_of_the_trash(tx: &Connection, changes: &mut Changes, board: Option<&str>) -> Result<()> {
    let hidden = query_ids(
        tx,
        "SELECT child.id FROM notes child JOIN notes parent ON parent.id = child.parent_id
         WHERE child.trashed = 0 AND parent.trashed = 1 AND child.id IS NOT ?1
         ORDER BY child.position, child.id",
        [board],
    )?;
    for id in hidden {
        let mut seen = HashSet::from([id.clone()]);
        let mut above = parent_of(tx, &id)?;
        let mut home = None;
        // Up through the trash; a chain that goes round ends the search.
        while let Some(at) = above.take()
            && seen.insert(at.clone())
        {
            let (parent, trashed): (Option<String>, bool) =
                tx.query_row("SELECT parent_id, trashed FROM notes WHERE id = ?1", [&at], |row| {
                    Ok((row.get(0)?, row.get(1)?))
                })?;
            if !trashed {
                home = Some(at);
                break;
            }
            above = parent;
        }
        if home.is_none() {
            home = first_notebook(tx)?;
        }
        if let Some(home) = home {
            move_note(tx, changes, &id, &home, board)?;
        }
    }
    Ok(())
}

fn parent_of(tx: &Connection, id: &str) -> Result<Option<String>> {
    Ok(tx.query_row("SELECT parent_id FROM notes WHERE id = ?1", [id], |row| row.get(0))?)
}

/// A note that cannot be reached from a notebook, because it is in a loop
/// of notes each inside the next (two Macs each moved one of a pair into
/// the other), is moved to the end of the first notebook the sidebar shows.
/// Each note in the loop is moved; what hangs below the loop stays inside
/// what it is in. True if any note was moved.
fn notes_in_loops(tx: &Connection, changes: &mut Changes, board: Option<&str>) -> Result<bool> {
    let parents = parents(tx, "SELECT id, parent_id FROM notes WHERE id IS NOT ?1", board)?;
    let looped = in_loops(&parents);
    // There is always a notebook the sidebar shows: it was made first.
    let Some(home) = first_notebook(tx)?.filter(|_| !looped.is_empty()) else { return Ok(false) };
    let order = in_order(tx, "notes", &looped)?;
    for id in order {
        move_note(tx, changes, &id, &home, board)?;
    }
    Ok(true)
}

/// A task that cannot be reached from a column, because it is in a loop of
/// subtasks each under the next, becomes a card at the end of its list's
/// first column. Each task in the loop is moved; its own subtasks stay
/// under it. A list with no column has nowhere to put it, and it is left.
fn tasks_in_loops(tx: &Connection, changes: &mut Changes, board: Option<&str>) -> Result<()> {
    // A card is reached by its column, and is where a chain ends.
    let sql = "SELECT id, iif(column_id IS NULL, parent_task_id, NULL) FROM tasks WHERE todo_list_id IS NOT ?1";
    let looped = in_loops(&parents(tx, sql, board)?);
    for id in in_order(tx, "tasks", &looped)? {
        let list: String = tx.query_row("SELECT todo_list_id FROM tasks WHERE id = ?1", [&id], |row| row.get(0))?;
        let sql = "SELECT id FROM task_columns WHERE todo_list_id = ?1 ORDER BY position, id LIMIT 1";
        let Some(column) = query_optional::<String>(tx, sql, [&list], |row| row.get(0))? else { continue };
        tx.execute(
            "UPDATE tasks SET parent_task_id = NULL, column_id = ?2,
                 position = (SELECT COALESCE(MAX(position) + 1, 0) FROM tasks WHERE column_id = ?2)
             WHERE id = ?1",
            params![id, column],
        )?;
        changes.board(&list);
    }
    Ok(())
}

/// The GitHub board, not in the trash itself, in a notebook that is (one
/// trashed on another Mac), or in none, is moved to the end of the first
/// notebook the sidebar shows, so that it is shown, and is not emptied with
/// the trash. It is not stamped and does not travel: the move is this
/// Mac's alone.
fn board_out_of_the_trash(tx: &Connection, changes: &mut Changes, board: Option<&str>) -> Result<()> {
    let Some(board) = board else { return Ok(()) };
    let sql = "SELECT board.trashed, parent.trashed FROM notes board LEFT JOIN notes parent ON parent.id = board.parent_id
               WHERE board.id = ?1";
    let found: Option<(bool, Option<bool>)> = query_optional(tx, sql, [board], |row| Ok((row.get(0)?, row.get(1)?)))?;
    let Some((false, None | Some(true))) = found else { return Ok(()) };
    if let Some(home) = first_notebook(tx)? {
        move_note(tx, changes, board, &home, Some(board))?;
    }
    Ok(())
}

/// Each thing `sql` finds, by its id, and what it is inside, if anything.
fn parents(tx: &Connection, sql: &str, board: Option<&str>) -> Result<BTreeMap<String, Option<String>>> {
    let mut statement = tx.prepare(sql)?;
    let rows = statement.query_map([board], |row| Ok((row.get(0)?, row.get(1)?)))?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}

/// The things that are in a loop: following what each is inside comes back
/// to it. What is inside a thing that is not listed is where a chain ends.
fn in_loops(parents: &BTreeMap<String, Option<String>>) -> BTreeSet<String> {
    #[derive(Clone, Copy, PartialEq)]
    enum Seen {
        OnThisChain,
        Done,
    }
    let mut seen: HashMap<&str, Seen> = HashMap::new();
    let mut looped = BTreeSet::new();
    for start in parents.keys() {
        let mut chain: Vec<&str> = Vec::new();
        let mut at = Some(start.as_str());
        while let Some(id) = at {
            match seen.get(id) {
                Some(Seen::Done) => break,
                Some(Seen::OnThisChain) => {
                    let from = chain.iter().position(|link| *link == id).unwrap_or(0);
                    looped.extend(chain[from..].iter().map(|link| link.to_string()));
                    break;
                }
                None => {}
            }
            let Some(parent) = parents.get(id) else { break };
            seen.insert(id, Seen::OnThisChain);
            chain.push(id);
            at = parent.as_deref();
        }
        for link in chain {
            seen.insert(link, Seen::Done);
        }
    }
    looped
}

/// The ids among `ids` of rows of `table`, first first: by position, then
/// id.
fn in_order(tx: &Connection, table: &str, ids: &BTreeSet<String>) -> Result<Vec<String>> {
    let mut positioned = Vec::with_capacity(ids.len());
    for id in ids {
        let sql = format!("SELECT position FROM {table} WHERE id = ?1");
        let position: i64 = tx.query_row(&sql, [id], |row| row.get(0))?;
        positioned.push((position, id.clone()));
    }
    positioned.sort();
    Ok(positioned.into_iter().map(|(_, id)| id).collect())
}

/// One of a group of siblings, as the renumbering orders it.
#[derive(Debug, Clone)]
struct Sibling {
    id: String,
    position: i64,
    /// True for a kept-twice copy nobody has moved by hand: its counts for
    /// where it sits are exactly the fixed ones.
    kept: bool,
    /// Its title, or a column's name.
    name: String,
}

/// The order siblings are given places in: by position; at one position a
/// kept-twice copy nobody has moved after everything else, so that a copy
/// never takes its original's place; then by name, ignoring the case of
/// ASCII letters as SQLite's `NOCASE` does; then by id. It reads nothing
/// but what every Mac holds alike.
fn sibling_order(a: &Sibling, b: &Sibling) -> Ordering {
    let folded = |name: &str| name.bytes().map(|byte| byte.to_ascii_lowercase()).collect::<Vec<u8>>();
    (a.position, a.kept)
        .cmp(&(b.position, b.kept))
        .then_with(|| folded(&a.name).cmp(&folded(&b.name)))
        .then_with(|| a.id.cmp(&b.id))
}

/// The new places of a group of siblings: each that must move, with the
/// position it is given. Going through the group in order, each takes the
/// greater of its own position and one more than the place just given.
/// A thing that has a place of its own keeps it unless one before it
/// pushes it, and gaps stay: nothing is moved that neither shares a place
/// nor is pushed.
fn new_places(mut group: Vec<Sibling>) -> Vec<(String, i64)> {
    group.sort_by(sibling_order);
    let mut moved = Vec::new();
    let mut given: Option<i64> = None;
    for sibling in group {
        let place = given.map_or(sibling.position, |given| sibling.position.max(given.saturating_add(1)));
        if place != sibling.position {
            moved.push((sibling.id, place));
        }
        given = Some(place);
    }
    moved
}

/// Siblings left sharing a position are given positions of their own, as
/// `new_places` gives them: notes by their parent, columns by their list,
/// tasks by their column or their parent task. The GitHub board and all
/// that is in it are left as they are.
fn places_of_their_own(tx: &Connection, changes: &mut Changes, board: Option<&str>) -> Result<()> {
    // Each query gives a thing's group, its id, its position, whether it is
    // a copy nobody has moved, its name, and what is announced when it
    // moves: a note itself, or a column's or task's list.
    let siblings = [
        (
            "SELECT thing.parent_id, thing.id, thing.position, kept.id IS NOT NULL, thing.title, thing.id
             FROM notes thing
             LEFT JOIN folder_things kept
                 ON kept.kind = 'note' AND kept.id = thing.id AND kept.gone = 0 AND kept.sits_counts = ?2
             WHERE thing.id IS NOT ?1",
            "UPDATE notes SET position = ?2 WHERE id = ?1",
            Kind::Note,
        ),
        (
            "SELECT thing.todo_list_id, thing.id, thing.position, kept.id IS NOT NULL, thing.name, thing.todo_list_id
             FROM task_columns thing
             LEFT JOIN folder_things kept
                 ON kept.kind = 'column' AND kept.id = thing.id AND kept.gone = 0 AND kept.sits_counts = ?2
             WHERE thing.todo_list_id IS NOT ?1",
            "UPDATE task_columns SET position = ?2 WHERE id = ?1",
            Kind::Column,
        ),
        (
            "SELECT coalesce('task ' || thing.parent_task_id, 'column ' || thing.column_id), thing.id, thing.position,
                    kept.id IS NOT NULL, thing.title, thing.todo_list_id
             FROM tasks thing
             LEFT JOIN folder_things kept
                 ON kept.kind = 'task' AND kept.id = thing.id AND kept.gone = 0 AND kept.sits_counts = ?2
             WHERE thing.todo_list_id IS NOT ?1",
            "UPDATE tasks SET position = ?2 WHERE id = ?1",
            Kind::Task,
        ),
    ];
    let fixed = Counts::kept().to_json();
    for (select, update, kind) in siblings {
        let mut groups: BTreeMap<Option<String>, Vec<Sibling>> = BTreeMap::new();
        let mut announced: HashMap<String, String> = HashMap::new();
        let mut statement = tx.prepare(select)?;
        let mut rows = statement.query(params![board, fixed])?;
        while let Some(row) = rows.next()? {
            let sibling = Sibling { id: row.get(1)?, position: row.get(2)?, kept: row.get(3)?, name: row.get(4)? };
            announced.insert(sibling.id.clone(), row.get(5)?);
            groups.entry(row.get(0)?).or_default().push(sibling);
        }
        for group in groups.into_values() {
            let mut positions = HashSet::new();
            if group.iter().all(|sibling| positions.insert(sibling.position)) {
                continue;
            }
            for (id, position) in new_places(group) {
                tx.execute(update, params![id, position])?;
                keep_fixed(tx, kind, &id)?;
                match kind {
                    Kind::Note => changes.note(&announced[&id]),
                    _ => changes.board(&announced[&id]),
                }
            }
        }
    }
    Ok(())
}

/// A kept-twice copy nobody has moved by hand (its counts for where it
/// sits are still exactly the fixed ones) is recorded at the place of its
/// own it was just given, with the same counts and the same time. The
/// closing stamp then counts nothing for it, so every Mac that makes the
/// copy, or takes it, holds it with the fixed counts it was made with, and
/// a mark against it from a Mac that deleted it still holds.
fn keep_fixed(tx: &Connection, kind: Kind, id: &str) -> Result<()> {
    let sql = "SELECT sits_counts FROM folder_things WHERE kind = ?1 AND id = ?2 AND gone = 0";
    let counts: Option<String> = query_optional(tx, sql, params![kind.as_str(), id], |row| row.get(0))?;
    if counts != Some(Counts::kept().to_json()) {
        return Ok(());
    }
    if let Some(thing) = parts::thing(tx, kind, id)? {
        tx.execute(
            "UPDATE folder_things SET sits_hash = ?3 WHERE kind = ?1 AND id = ?2",
            params![kind.as_str(), id, thing.sits],
        )?;
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn parents(links: &[(&str, Option<&str>)]) -> BTreeMap<String, Option<String>> {
        links.iter().map(|(id, parent)| (id.to_string(), parent.map(String::from))).collect()
    }

    fn ids(found: &BTreeSet<String>) -> Vec<&str> {
        found.iter().map(String::as_str).collect()
    }

    #[test]
    fn only_what_goes_round_is_in_a_loop() {
        let found = in_loops(&parents(&[
            ("notebook", None),
            ("shed", Some("notebook")),
            ("x", Some("y")),
            ("y", Some("x")),
            ("below", Some("x")),
            ("further", Some("below")),
            ("self", Some("self")),
            ("outside", Some("unlisted")),
        ]));
        assert_eq!(ids(&found), ["self", "x", "y"]);
    }

    fn sibling(id: &str, position: i64, name: &str) -> Sibling {
        Sibling { id: id.to_string(), position, kept: false, name: name.to_string() }
    }

    /// What moves, each as its id and its new position.
    fn moved(group: Vec<Sibling>) -> Vec<String> {
        new_places(group).into_iter().map(|(id, at)| format!("{id} {at}")).collect()
    }

    #[test]
    fn a_tie_at_the_end_moves_only_the_one_that_sorts_last() {
        let group = vec![
            sibling("b", 1, "B"),
            sibling("c", 2, "C"),
            sibling("d", 3, "D"),
            sibling("s", 4, "S new"),
            sibling("k", 4, "K new"),
        ];
        assert_eq!(moved(group), ["s 5"], "the gap at the front stays");
    }

    #[test]
    fn a_tie_pushes_only_what_it_runs_into_and_gaps_stay() {
        let group = vec![
            sibling("a", 0, "Apples"),
            sibling("b", 0, "Beans"),
            sibling("c", 1, "Canes"),
            sibling("d", 2, "Dill"),
            sibling("e", 7, "Eggs"),
        ];
        assert_eq!(moved(group), ["b 1", "c 2", "d 3"]);
        // Nothing shared: nothing moves, gaps and all.
        assert!(moved(vec![sibling("a", 2, "A"), sibling("b", 5, "B")]).is_empty());
        assert!(moved(Vec::new()).is_empty());
    }

    #[test]
    fn the_order_of_places_is_position_then_an_unmoved_copy_last_then_name_then_id() {
        let mut copy = sibling("copy", 3, "A plan (from Study MacBook)");
        copy.kept = true;
        let group = vec![copy, sibling("original", 3, "Garden plan"), sibling("herb", 4, "Herb bed")];
        assert_eq!(moved(group), ["copy 4", "herb 5"], "a copy never takes its original's place");

        // Names ignore the case of ASCII letters; the id settles a tie.
        let group = vec![sibling("z", 0, "beans"), sibling("y", 0, "Apples"), sibling("x", 0, "BEANS")];
        assert_eq!(moved(group), ["x 1", "z 2"]);
        // Read in any order, the same places are given.
        let group = vec![sibling("x", 0, "BEANS"), sibling("z", 0, "beans"), sibling("y", 0, "Apples")];
        assert_eq!(moved(group), ["x 1", "z 2"]);
    }

    #[test]
    fn a_long_loop_is_found_whichever_thing_is_read_first() {
        let found = in_loops(&parents(&[("a", Some("c")), ("b", Some("a")), ("c", Some("b")), ("d", Some("c"))]));
        assert_eq!(ids(&found), ["a", "b", "c"]);
        assert!(in_loops(&parents(&[("a", None), ("b", Some("a"))])).is_empty());
    }
}
