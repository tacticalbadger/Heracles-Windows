//! Deciding gone against there: one side has marked a thing gone, and the
//! other still has it. Here it is decided what stays, what is deleted and
//! what is brought back, from the two sides and where each thing will be
//! after this join. Nothing here writes: `apply` brings a thing back, and
//! `delete` deletes.
//!
//! A mark deletes a thing only if the Mac that made it had seen every
//! change to the thing, to what it says and to where it sits, and only if
//! nothing that will be inside the thing after this join is staying.

use super::counts::Order;
use super::join::{Decision, Key, Part, Row, Side, Verdict};
use super::parts::Kind;
use std::collections::{BTreeSet, HashMap, HashSet};

/// What a join decided about the things that are gone on one side or both.
#[derive(Debug, Default)]
pub(super) struct Gone {
    /// What this Mac holds and the join deletes: the file's mark against
    /// it holds, and nothing staying is inside it.
    pub deleted: BTreeSet<Key>,
    /// What stays against a mark, kept here against the file's mark or
    /// brought back from the file against this Mac's own, and does not yet
    /// outrank it. Its says counts are made the greater of the two, and
    /// this working copy's count is put up by one, so that its staying
    /// outranks the mark on every Mac. A thing whose says counts are ahead
    /// of the mark's outranks it already, and is counted no more.
    pub kept: BTreeSet<Key>,
    /// Marks this Mac records as they are here: the file's mark for a thing
    /// this Mac has never heard of, and the greater of two marks that differ.
    pub marks: Vec<(Key, Row)>,
    /// Where each thing will be inside after this join.
    pub places: HashMap<Key, Key>,
}

/// Decide what is gone and what stays, and turn the decision about each
/// thing brought back into one that takes it whole.
pub(super) fn settle(mine: &Side, theirs: &Side, decisions: &mut [Decision]) -> Gone {
    let places = places(mine, theirs, decisions);

    // What stays of itself: a thing with no mark against it, and a thing
    // whose mark does not hold against it. And then, from the lowest things
    // up, whatever each of those will be inside.
    let mut staying: HashSet<Key> = HashSet::new();
    for decision in decisions.iter() {
        let key = decision.key();
        let held = mine.holds(&key) || theirs.holds(&key);
        let stays = match against(mine.row(&key), theirs.row(&key)) {
            Some((mark, thing)) => !holds(mark, thing),
            None => held,
        };
        if stays {
            staying.insert(key);
        }
        // A copy that is to be made stays, as the thing it is made from.
        if let Some(copy) = &decision.copy {
            staying.insert((decision.kind, copy.clone()));
        }
    }
    for key in staying.clone() {
        let mut above = places.get(&key);
        while let Some(holder) = above {
            if !staying.insert(holder.clone()) {
                break;
            }
            above = places.get(holder);
        }
    }

    let mut gone = Gone::default();
    for decision in decisions.iter_mut() {
        let key = decision.key();
        let (here, there) = (mine.row(&key), theirs.row(&key));
        match (here, there) {
            (None, Some(there)) if there.gone => gone.marks.push((key, there.clone())),
            (Some(here), Some(there)) if here.gone && there.gone => {
                let greater =
                    Row { gone: true, says: greater(&here.says, &there.says), sits: greater(&here.sits, &there.sits) };
                let differs = greater.says.written != here.says.written
                    || greater.sits.written != here.sits.written
                    || greater.says.at != here.says.at
                    || greater.sits.at != here.sits.at;
                if differs {
                    gone.marks.push((key, greater));
                }
            }
            (Some(here), Some(there)) if here.gone != there.gone => {
                let stays = staying.contains(&key);
                if stays && here.gone {
                    // Brought back: taken whole, as a thing this Mac has
                    // never held is taken.
                    decision.says = Verdict::Take;
                    decision.sits = Verdict::Take;
                }
                if stays {
                    if !outranks(here, there) {
                        gone.kept.insert(key);
                    }
                } else if there.gone {
                    gone.deleted.insert(key);
                }
            }
            _ => {}
        }
    }
    gone.places = places;
    gone
}

/// The mark and the thing, when one side marks a thing gone and the other
/// has it.
fn against<'a>(here: Option<&'a Row>, there: Option<&'a Row>) -> Option<(&'a Row, &'a Row)> {
    match (here, there) {
        (Some(here), Some(there)) if here.gone && !there.gone => Some((here, there)),
        (Some(here), Some(there)) if !here.gone && there.gone => Some((there, here)),
        _ => None,
    }
}

/// True if a mark holds against a thing: its counts are ahead of the
/// thing's on what it says, and ahead or the same on where it sits. The Mac
/// that made it had seen every change to what the thing says and to where
/// it sits.
///
/// A delete is counted as a change to what a thing says, so a mark is
/// always ahead there of the thing it deleted. A mark whose says counts
/// are only the same as a thing's should never happen, and is taken as
/// apart from it, as counts that are the same over a mark on one side
/// only always are: it deletes nothing.
fn holds(mark: &Row, thing: &Row) -> bool {
    mark.says.counts.compare(&thing.says.counts) == Order::Ahead
        && matches!(mark.sits.counts.compare(&thing.sits.counts), Order::Ahead | Order::Same)
}

/// True if a thing outranks the mark against it, one on each side: what it
/// says has been counted ahead of the mark, so that the mark holds against
/// it on no Mac. A join that has counted it so once counts it no more.
fn outranks(here: &Row, there: &Row) -> bool {
    match against(Some(here), Some(there)) {
        Some((mark, thing)) => thing.says.counts.compare(&mark.says.counts) == Order::Ahead,
        None => false,
    }
}

/// The greater of each working copy's counts in two marks of one part, at
/// the later of their two times.
fn greater(here: &Part, there: &Part) -> Part {
    let counts = here.counts.greater(&there.counts);
    Part { written: counts.to_json(), counts, hash: None, at: here.at.clone().max(there.at.clone()) }
}

/// Where each thing that either side holds will be inside after this join.
/// A thing whose place is taken from the file, because the file's is ahead
/// or the later of two apart, is where the file has it; any other thing
/// this Mac holds is where this Mac has it; a thing only the file holds is
/// where the file has it. A copy that is to be made is where the thing it
/// is made from will be.
///
/// A note's and a task's place is part of where they sit; a column's list
/// and a comment's task are part of what they say.
fn places(mine: &Side, theirs: &Side, decisions: &[Decision]) -> HashMap<Key, Key> {
    let mut places = HashMap::new();
    for decision in decisions {
        let key = decision.key();
        let moved = match key.0 {
            Kind::Note | Kind::Task => decision.sits.takes(),
            Kind::Column | Kind::Comment => decision.says.takes(),
        };
        let side = if mine.holds(&key) && !moved { mine } else { theirs };
        if !side.holds(&key) {
            continue;
        }
        if let Some(holder) = side.inside.get(&key) {
            if let Some(copy) = &decision.copy {
                places.insert((key.0, copy.clone()), holder.clone());
            }
            places.insert(key, holder.clone());
        }
    }
    places
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::store::folder::counts::Counts;

    const TEN: &str = "2026-12-21T10:00:00.000Z";
    const ELEVEN: &str = "2026-12-21T11:00:00.000Z";

    fn part(counts: &str, hash: Option<&str>, at: &str) -> Part {
        Part {
            counts: Counts::parse(counts).unwrap(),
            written: counts.to_string(),
            hash: hash.map(String::from),
            at: at.to_string(),
        }
    }

    /// A thing that is there, with these counts for what it says and where
    /// it sits.
    fn there(says: &str, sits: &str) -> Row {
        Row { gone: false, says: part(says, Some("h"), TEN), sits: part(sits, Some("h"), TEN) }
    }

    fn gone(says: &str, sits: &str) -> Row {
        Row { gone: true, says: part(says, None, TEN), sits: part(sits, None, TEN) }
    }

    fn key(kind: Kind, id: &str) -> Key {
        (kind, id.to_string())
    }

    /// A side with these rows, and these things inside those.
    fn side(rows: &[(Key, Row)], inside: &[(Key, Key)]) -> Side {
        Side {
            rows: rows.iter().cloned().collect(),
            times: HashMap::new(),
            inside: inside.iter().cloned().collect(),
            left: HashSet::new(),
        }
    }

    /// A decision about each thing either side has heard of, settled.
    fn settled(mine: &Side, theirs: &Side) -> (Gone, Vec<Decision>) {
        let mut decisions = super::super::join::decide(mine, theirs);
        let gone = settle(mine, theirs, &mut decisions);
        (gone, decisions)
    }

    #[test]
    fn a_mark_deletes_only_what_its_maker_had_seen_whole() {
        let page = key(Kind::Note, "page");
        let mine = side(&[(page.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#))], &[]);

        let seen = side(&[(page.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#))], &[]);
        let (decided, _) = settled(&mine, &seen);
        assert_eq!(decided.deleted, [page.clone()].into());
        assert!(decided.kept.is_empty());

        // An edit, or a move, the maker had not seen.
        for mark in [gone(r#"{"a":2}"#, r#"{"a":1}"#), gone(r#"{"b":1}"#, r#"{"a":1}"#)] {
            let edited = side(&[(page.clone(), there(r#"{"a":1,"c":1}"#, r#"{"a":1}"#))], &[]);
            let (decided, _) = settled(&edited, &side(&[(page.clone(), mark)], &[]));
            assert!(decided.deleted.is_empty());
            assert_eq!(decided.kept, [page.clone()].into());
        }
        let moved = side(&[(page.clone(), there(r#"{"a":1}"#, r#"{"a":1,"c":1}"#))], &[]);
        let (decided, _) = settled(&moved, &seen);
        assert!(decided.deleted.is_empty());
        assert_eq!(decided.kept, [page.clone()].into());

        // A mark only the same as the thing in what it says should never
        // happen, and deletes nothing.
        let (decided, _) = settled(&mine, &side(&[(page.clone(), gone(r#"{"a":1}"#, r#"{"a":1}"#))], &[]));
        assert!(decided.deleted.is_empty());
        assert_eq!(decided.kept, [page].into());
    }

    #[test]
    fn a_thing_that_outranks_the_mark_already_is_counted_no_more() {
        let page = key(Kind::Note, "page");
        let mark = || side(&[(page.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#))], &[]);

        // Apart from the mark: it stays, and is counted to outrank it.
        let edited = side(&[(page.clone(), there(r#"{"a":1,"b":1}"#, r#"{"a":1}"#))], &[]);
        let (decided, _) = settled(&edited, &mark());
        assert_eq!(decided.kept, [page.clone()].into());

        // Counted so already, by an earlier join of the same file: it
        // stays, and nothing more is counted.
        let counted = side(&[(page.clone(), there(r#"{"a":2,"b":2}"#, r#"{"a":1}"#))], &[]);
        let (decided, _) = settled(&counted, &mark());
        assert!(decided.kept.is_empty() && decided.deleted.is_empty());

        // The same, brought back from the file against this Mac's own mark:
        // it is taken whole, and what is taken outranks the mark already.
        let (decided, decisions) = settled(&mark(), &counted);
        assert!(decided.kept.is_empty() && decided.deleted.is_empty());
        assert_eq!((decisions[0].says, decisions[0].sits), (Verdict::Take, Verdict::Take));
    }

    #[test]
    fn a_thing_staying_inside_keeps_what_holds_it() {
        let (section, kept, dropped) =
            (key(Kind::Note, "section"), key(Kind::Note, "kept"), key(Kind::Note, "dropped"));
        let inside = [(kept.clone(), section.clone()), (dropped.clone(), section.clone())];
        let mine = side(
            &[
                (section.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
                (kept.clone(), there(r#"{"a":1,"b":1}"#, r#"{"a":1}"#)),
                (dropped.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
            ],
            &inside,
        );
        let theirs = side(
            &[
                (section.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
                (kept.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
                (dropped.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
            ],
            &[],
        );
        let (decided, _) = settled(&mine, &theirs);
        assert_eq!(decided.kept, [section.clone(), kept.clone()].into());
        assert_eq!(decided.deleted, [dropped].into());

        // A thing the side with the mark has never heard of has no mark
        // against it, and stays, with what holds it.
        let added = key(Kind::Note, "added");
        let mine = side(
            &[(section.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)), (added.clone(), there(r#"{"b":1}"#, r#"{"b":1}"#))],
            &[(added.clone(), section.clone())],
        );
        let theirs = side(&[(section.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#))], &[]);
        let (decided, _) = settled(&mine, &theirs);
        assert_eq!(decided.kept, [section].into());
        assert!(decided.deleted.is_empty());
    }

    #[test]
    fn a_thing_is_inside_what_it_will_be_in_after_the_join() {
        // The file has moved the page out of the section, and this Mac has
        // not moved it: the page's place is the file's, and the section
        // holds nothing.
        let (section, notebook, page) =
            (key(Kind::Note, "section"), key(Kind::Note, "notebook"), key(Kind::Note, "page"));
        let mine = side(
            &[
                (notebook.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
                (section.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
                (page.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
            ],
            &[(page.clone(), section.clone()), (section.clone(), notebook.clone())],
        );
        let theirs = side(
            &[
                (notebook.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
                (section.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
                (page.clone(), there(r#"{"a":1}"#, r#"{"a":2}"#)),
            ],
            &[(page.clone(), notebook.clone())],
        );
        let (decided, _) = settled(&mine, &theirs);
        assert_eq!(decided.deleted, [section.clone()].into());
        assert_eq!(decided.places.get(&page), Some(&notebook));
    }

    #[test]
    fn a_place_apart_is_the_later_and_a_copy_is_where_its_original_will_be() {
        let (shed, greenhouse, page) =
            (key(Kind::Note, "shed"), key(Kind::Note, "greenhouse"), key(Kind::Note, "page"));
        let copy = key(Kind::Note, "copy");
        let placed = |here_at: &str, file_at: &str| {
            let moved = |counts: &str, hash: &str, at: &str| Row {
                gone: false,
                says: part(r#"{"a":1}"#, Some("h"), TEN),
                sits: part(counts, Some(hash), at),
            };
            let section = || there(r#"{"a":1}"#, r#"{"a":1}"#);
            let mine = side(
                &[
                    (shed.clone(), section()),
                    (greenhouse.clone(), section()),
                    (page.clone(), moved(r#"{"a":2}"#, "in the shed", here_at)),
                ],
                &[(page.clone(), shed.clone())],
            );
            let theirs = side(
                &[
                    (shed.clone(), section()),
                    (greenhouse.clone(), section()),
                    (page.clone(), moved(r#"{"a":1,"b":1}"#, "in the greenhouse", file_at)),
                ],
                &[(page.clone(), greenhouse.clone())],
            );
            let mut decisions = super::super::join::decide(&mine, &theirs);
            let original = decisions.iter_mut().find(|decision| decision.key() == page).unwrap();
            original.copy = Some(copy.1.clone());
            let places = settle(&mine, &theirs, &mut decisions).places;
            (places.get(&page).cloned(), places.get(&copy).cloned())
        };

        // Where it sits was moved on both Macs: the later move decides
        // where it, and a copy made of it, will be inside.
        assert_eq!(placed(TEN, ELEVEN), (Some(greenhouse.clone()), Some(greenhouse.clone())));
        assert_eq!(placed(ELEVEN, TEN), (Some(shed.clone()), Some(shed.clone())));
    }

    #[test]
    fn what_stays_against_this_macs_own_mark_is_brought_back_whole() {
        let (list, column) = (key(Kind::Note, "list"), key(Kind::Column, "column"));
        let task = key(Kind::Task, "task");
        let mine = side(
            &[
                (list.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
                (column.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
                (task.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#)),
            ],
            &[],
        );
        let theirs = side(
            &[
                (list.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
                (column.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#)),
                (task.clone(), there(r#"{"a":1,"b":1}"#, r#"{"a":1}"#)),
            ],
            &[(task.clone(), column.clone()), (column.clone(), list.clone())],
        );
        let (decided, decisions) = settled(&mine, &theirs);
        assert_eq!(decided.kept, [list, column, task].into());
        assert!(decided.deleted.is_empty());
        for decision in decisions {
            assert_eq!((decision.here, decision.says, decision.sits), (false, Verdict::Take, Verdict::Take));
        }

        // A mark here that holds leaves the thing gone, and takes nothing.
        let page = key(Kind::Note, "page");
        let mine = side(&[(page.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#))], &[]);
        let theirs = side(&[(page.clone(), there(r#"{"a":1}"#, r#"{"a":1}"#))], &[]);
        let (decided, decisions) = settled(&mine, &theirs);
        assert!(decided.kept.is_empty() && decided.deleted.is_empty());
        assert!(!decisions[0].takes());
    }

    #[test]
    fn marks_travel_and_two_marks_become_the_greater() {
        let page = key(Kind::Note, "page");
        let mark = gone(r#"{"a":2}"#, r#"{"a":1}"#);
        let (decided, _) = settled(&side(&[], &[]), &side(&[(page.clone(), mark)], &[]));
        assert_eq!(decided.marks.len(), 1);
        assert_eq!(decided.marks[0].1.says.written, r#"{"a":2}"#);

        // The same mark on both sides is nothing to record.
        let same = || side(&[(page.clone(), gone(r#"{"a":2}"#, r#"{"a":1}"#))], &[]);
        assert!(settled(&same(), &same()).0.marks.is_empty());

        let mut later = gone(r#"{"b":1}"#, r#"{"a":1,"b":1}"#);
        later.says.at = ELEVEN.to_string();
        let (decided, _) = settled(&same(), &side(&[(page.clone(), later)], &[]));
        let (_, greater) = &decided.marks[0];
        assert!(greater.gone);
        assert_eq!(
            (greater.says.written.as_str(), greater.sits.written.as_str()),
            (r#"{"a":2,"b":1}"#, r#"{"a":1,"b":1}"#)
        );
        assert_eq!((greater.says.at.as_str(), greater.sits.at.as_str()), (ELEVEN, TEN));
        assert!(greater.says.hash.is_none() && greater.sits.hash.is_none());
    }
}
