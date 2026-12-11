//! The emoji a person can choose: Unicode's whole list, and finding one in
//! it.
//!
//! The list is Unicode's own (`data.tsv`, written from its data files by
//! `tools/emoji/generate.py`), so it is the same on every platform the core
//! runs on, and what is chosen is a standard sequence that any of them can
//! store and read back. Whether a platform can draw a given emoji is for
//! that platform to say: each one here carries the Emoji version it came in
//! with, and an app leaves out what its system has no picture for.
//!
//! Nothing here touches the library or the network.

use std::collections::HashMap;
use std::sync::OnceLock;

/// Unicode's data, as `tools/emoji/generate.py` wrote it.
const DATA: &str = include_str!("data.tsv");

/// The selector that asks for a character to be drawn as a picture. Some
/// emoji are written with it and some keyboards leave it out, so it is set
/// aside when two emoji are compared.
const PICTURE_SELECTOR: char = '\u{FE0F}';

/// One emoji, as a person chooses it.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct Emoji {
    /// The emoji itself, in the form Unicode calls fully qualified: what
    /// to store, and what to draw.
    pub text: String,
    /// Unicode's name for it, in English: "grinning face".
    pub name: String,
    /// Other words it is found by: "happy", "smile".
    pub keywords: Vec<String>,
    /// The Emoji version it came in with: "15.1". A system older than
    /// that has no picture for it.
    pub since: String,
    /// The same emoji in each skin tone, from light to dark: five, or none
    /// for an emoji that has no skin.
    pub tones: Vec<String>,
    /// For two people, every pairing of two different skin tones: twenty,
    /// or none.
    pub mixed_tones: Vec<String>,
}

/// One of Unicode's groups of emoji, in its order: "Smileys & Emotion".
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct EmojiGroup {
    pub name: String,
    pub emoji: Vec<Emoji>,
}

/// What a search needs to know about one emoji, worked out once.
struct Entry {
    group: usize,
    at: usize,
    /// The words of its name, lowercase, and the same joined by spaces.
    name_words: Vec<String>,
    name: String,
    /// The words of its other words.
    other_words: Vec<String>,
}

struct Library {
    version: String,
    sequences: u32,
    groups: Vec<EmojiGroup>,
    entries: Vec<Entry>,
    /// Every emoji and every tone of one, without the picture selector,
    /// to the entry it belongs to.
    forms: HashMap<String, usize>,
}

fn library() -> &'static Library {
    static LIBRARY: OnceLock<Library> = OnceLock::new();
    LIBRARY.get_or_init(|| read(DATA))
}

/// Lowercase words: runs of letters and digits.
fn words(text: &str) -> Vec<String> {
    text.split(|c: char| !c.is_alphanumeric()).filter(|word| !word.is_empty()).map(str::to_lowercase).collect()
}

fn without_selector(text: &str) -> String {
    text.chars().filter(|c| *c != PICTURE_SELECTOR).collect()
}

fn list(field: &str, separator: char) -> Vec<String> {
    field.split(separator).filter(|part| !part.is_empty()).map(str::to_string).collect()
}

/// Read the data file. A line that is not in the shape expected is left
/// out, and the tests count what is there against what the file says it
/// holds.
fn read(data: &str) -> Library {
    let mut library =
        Library { version: String::new(), sequences: 0, groups: Vec::new(), entries: Vec::new(), forms: HashMap::new() };
    for line in data.lines() {
        // A comment is a hash and a space. A hash and anything else is the
        // keycap emoji that begins with one.
        if line.is_empty() || line == "#" || line.starts_with("# ") {
            continue;
        }
        let fields: Vec<&str> = line.split('\t').collect();
        match fields.as_slice() {
            ["@version", version] => library.version = version.to_string(),
            ["@sequences", count] => library.sequences = count.parse().unwrap_or(0),
            ["@group", name] => library.groups.push(EmojiGroup { name: name.to_string(), emoji: Vec::new() }),
            [text, name, since, keywords, tones, mixed] if !text.is_empty() && !library.groups.is_empty() => {
                let emoji = Emoji {
                    text: text.to_string(),
                    name: name.to_string(),
                    keywords: list(keywords, '|'),
                    since: since.to_string(),
                    tones: list(tones, ' '),
                    mixed_tones: list(mixed, ' '),
                };
                let group = library.groups.len() - 1;
                let index = library.entries.len();
                for form in std::iter::once(&emoji.text).chain(&emoji.tones).chain(&emoji.mixed_tones) {
                    library.forms.insert(without_selector(form), index);
                }
                let name_words = words(&emoji.name);
                library.entries.push(Entry {
                    group,
                    at: library.groups[group].emoji.len(),
                    name: name_words.join(" "),
                    name_words,
                    other_words: emoji.keywords.iter().flat_map(|keyword| words(keyword)).collect(),
                });
                library.groups[group].emoji.push(emoji);
            }
            _ => {}
        }
    }
    library
}

/// Every emoji a person can choose, in Unicode's groups and its order. The
/// parts emoji are built from (a skin tone or a hair colour by itself) are
/// not among them.
#[uniffi::export]
pub fn emoji_library() -> Vec<EmojiGroup> {
    library().groups.clone()
}

/// The Emoji version the list is: "18.0".
#[uniffi::export]
pub fn emoji_version() -> String {
    library().version.clone()
}

/// How many emoji Unicode's list has, counting every skin tone of each.
#[uniffi::export]
pub fn emoji_sequence_count() -> u32 {
    library().sequences
}

/// The emoji that fit what was typed, the best first.
///
/// Every word typed has to begin a word of the emoji's name or one of its
/// other words. Those whose name begins with what was typed come first,
/// then those found by their name, then those found by another word, each
/// in Unicode's order. An emoji typed finds itself, and one in a skin tone
/// finds the emoji it is a tone of.
#[uniffi::export]
pub fn emoji_search(query: String) -> Vec<Emoji> {
    let library = library();
    let emoji = |entry: &Entry| library.groups[entry.group].emoji[entry.at].clone();
    let typed = query.trim();
    if typed.is_empty() {
        return Vec::new();
    }
    if let Some(index) = library.forms.get(&without_selector(typed)) {
        return vec![emoji(&library.entries[*index])];
    }
    let terms = words(typed);
    if terms.is_empty() {
        return Vec::new();
    }
    let whole = terms.join(" ");
    let mut found: Vec<(bool, usize, usize)> = Vec::new();
    for (index, entry) in library.entries.iter().enumerate() {
        // For each word typed: 0 when the name has it, 1 when only another
        // word does.
        let mut distance = 0;
        let fits = terms.iter().all(|term| {
            if entry.name_words.iter().any(|word| word.starts_with(term.as_str())) {
                true
            } else if entry.other_words.iter().any(|word| word.starts_with(term.as_str())) {
                distance += 1;
                true
            } else {
                false
            }
        });
        if fits {
            found.push((!entry.name.starts_with(&whole), distance, index));
        }
    }
    found.sort();
    found.into_iter().map(|(_, _, index)| emoji(&library.entries[index])).collect()
}
