//! Counts: for one part of one thing, how many times each working copy has
//! changed it. Compared, they say which of two versions has seen what.

use crate::error::{CoreError, Result};
use serde_json::Value;
use std::collections::BTreeMap;

/// A count per working copy. A copy that is missing has a count of 0, so
/// no count stored is ever 0.
#[doc(hidden)]
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Counts(BTreeMap<String, u64>);

/// How one set of counts stands against another.
#[doc(hidden)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Order {
    /// Each has seen exactly what the other has.
    Same,
    /// This one has seen everything the other has, and more.
    Ahead,
    /// The other has seen everything this one has, and more.
    Behind,
    /// Each has seen a change the other has not.
    Apart,
}

/// The key of the counts a kept-twice copy is given. It is no working
/// copy's id.
const KEPT: &str = "kept";

impl Counts {
    /// Read counts as a library stores them: an object whose every value
    /// is a positive integer. Anything else is refused.
    pub fn parse(json: &str) -> Result<Counts> {
        let refused = || CoreError::invalid(format!("these are not counts: {json}"));
        let Ok(Value::Object(object)) = serde_json::from_str::<Value>(json) else {
            return Err(refused());
        };
        let mut counts = BTreeMap::new();
        for (copy, value) in object {
            match value.as_u64() {
                Some(count) if count > 0 => {
                    counts.insert(copy, count);
                }
                _ => return Err(refused()),
            }
        }
        Ok(Counts(counts))
    }

    /// The counts as a library stores them: keys in order, no spaces.
    pub fn to_json(&self) -> String {
        // A BTreeMap is already in key order, and serde_json writes compactly.
        serde_json::to_string(&self.0).expect("a map of strings to integers is always written")
    }

    /// How these counts stand against `other`.
    pub fn compare(&self, other: &Counts) -> Order {
        let ahead = self.0.iter().any(|(copy, count)| *count > other.of(copy));
        let behind = other.0.iter().any(|(copy, count)| *count > self.of(copy));
        match (ahead, behind) {
            (false, false) => Order::Same,
            (true, false) => Order::Ahead,
            (false, true) => Order::Behind,
            (true, true) => Order::Apart,
        }
    }

    /// The greater of each working copy's two counts.
    pub fn greater(&self, other: &Counts) -> Counts {
        let mut counts = self.0.clone();
        for (copy, count) in &other.0 {
            let mine = counts.entry(copy.clone()).or_insert(0);
            *mine = (*mine).max(*count);
        }
        Counts(counts)
    }

    /// Count one more change by the working copy `copy`.
    pub fn bump(&mut self, copy: &str) {
        *self.0.entry(copy.to_string()).or_insert(0) += 1;
    }

    /// The count of the working copy `copy`: 0 if it has none.
    pub fn of(&self, copy: &str) -> u64 {
        self.0.get(copy).copied().unwrap_or(0)
    }

    /// True if these counts and `other` differ in the count of the working
    /// copy `copy` alone: every other copy's count is the same in both.
    pub fn differ_only_in(&self, other: &Counts, copy: &str) -> bool {
        let ids = self.0.keys().chain(other.0.keys());
        ids.filter(|id| *id != copy).all(|id| self.of(id) == other.of(id))
    }

    /// The working copy whose change `other` has not seen: one whose count
    /// here is greater than its count there. The smallest id, if several.
    pub fn beyond(&self, other: &Counts) -> Option<&str> {
        // A BTreeMap gives its keys in order, so the first found is the smallest.
        self.0.iter().find(|(copy, count)| **count > other.of(copy)).map(|(copy, _)| copy.as_str())
    }

    /// The counts of a kept-twice copy: `{"kept":1}`.
    pub fn kept() -> Counts {
        Counts(BTreeMap::from([(KEPT.to_string(), 1)]))
    }
}
