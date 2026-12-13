//! CSV and TSV files.
//!
//! A file becomes one table, its first row a header row. That is a guess:
//! most such files begin with the names of their columns.
//!
//! Fields are split as RFC 4180 has it: one in double quotes may hold the
//! separator, line breaks, and a quote written twice. Reading is forgiving
//! beyond that. A quote that never closes reads to the end of the file, and
//! a row may be any length.

use crate::doc::table::{Cell, Extent, MAX_COLUMNS, PAGE_CELLS, PAGE_TABLE_TEXT, TableBudget, table_blocks_of};
use crate::doc::{Document, Node};

/// The separators a `.csv` file may use, in the order ties go. A tab or a
/// semicolon that splits every row alike is the separator even when a comma
/// does too: numbers written `1,5`, as in much of Europe, make a comma
/// split every row alike in a file that has no header to say otherwise.
const SEPARATORS: [char; 4] = ['\t', ';', ',', '|'];

/// How many rows are looked at to find the separator.
const SNIFFED_ROWS: usize = 10;

/// The characters Windows-1252 has where Latin-1 has control codes, from
/// 0x80 to 0x9F. Excel on Windows writes this encoding.
const WINDOWS_1252: [char; 32] = [
    '€', '\u{81}', '‚', 'ƒ', '„', '…', '†', '‡', 'ˆ', '‰', 'Š', '‹', 'Œ', '\u{8d}', 'Ž', '\u{8f}', '\u{90}', '‘', '’', '“',
    '”', '•', '–', '—', '˜', '™', 'š', '›', 'œ', '\u{9d}', 'ž', 'Ÿ',
];

/// A file's bytes as text: UTF-8, with or without a mark at its start, or
/// UTF-16 when it starts with that mark. Bytes that are not UTF-8 are read
/// as Windows-1252.
pub fn decode_text(bytes: &[u8]) -> String {
    let utf16 = |rest: &[u8], read: fn([u8; 2]) -> u16| {
        let units: Vec<u16> = rest.chunks_exact(2).map(|pair| read([pair[0], pair[1]])).collect();
        String::from_utf16_lossy(&units)
    };
    match bytes {
        [0xEF, 0xBB, 0xBF, rest @ ..] => String::from_utf8_lossy(rest).into_owned(),
        [0xFF, 0xFE, rest @ ..] => utf16(rest, u16::from_le_bytes),
        [0xFE, 0xFF, rest @ ..] => utf16(rest, u16::from_be_bytes),
        _ => match std::str::from_utf8(bytes) {
            Ok(text) => text.to_string(),
            Err(_) => bytes
                .iter()
                .map(|&byte| match byte {
                    0x80..=0x9F => WINDOWS_1252[usize::from(byte - 0x80)],
                    _ => char::from(byte),
                })
                .collect(),
        },
    }
}

/// What `parse_within` found.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Parsed {
    /// The rows that were kept, each with the fields that were kept.
    pub rows: Vec<Vec<String>>,
    /// How many rows there are, kept or not, without the empty lines at
    /// the end.
    pub total: usize,
    /// How many fields the longest row has, kept or not.
    pub widest: usize,
}

/// Split text into rows of fields. At most `keep` rows are kept. The
/// second answer is how many rows there are, kept or not, without the
/// empty lines at the end.
pub fn parse(text: &str, separator: char, keep: usize) -> (Vec<Vec<String>>, usize) {
    let parsed = parse_within(text, separator, keep, usize::MAX, usize::MAX);
    (parsed.rows, parsed.total)
}

/// Split text into rows of fields, keeping no more than is asked for: at
/// most `keep_rows` rows, at most `keep_columns` fields of each, and no
/// further row once those kept hold more than `keep_text` bytes. The rest
/// is counted and let go, so that a file of nothing but separators, or of
/// one endless row, is not held in memory field by field.
pub fn parse_within(text: &str, separator: char, keep_rows: usize, keep_columns: usize, keep_text: usize) -> Parsed {
    let mut rows: Vec<Vec<String>> = Vec::new();
    // Rows seen so far, and how many of them up to the last with anything in it.
    let mut seen = 0usize;
    let mut total = 0usize;
    let mut widest = 0usize;
    let mut kept_text = 0usize;
    let mut row: Vec<String> = Vec::new();
    // How many fields the row being read has, and whether any has text:
    // the row itself holds only the first of them.
    let mut fields = 0usize;
    let mut has_text = false;
    let mut field = String::new();
    let end_field = |row: &mut Vec<String>, field: &mut String, fields: &mut usize, has_text: &mut bool| {
        *fields += 1;
        *has_text = *has_text || !field.is_empty();
        if row.len() < keep_columns {
            row.push(std::mem::take(field));
        } else {
            field.clear();
        }
    };
    let mut end_row = |row: &mut Vec<String>, fields: &mut usize, has_text: &mut bool| {
        let finished = std::mem::take(row);
        seen += 1;
        if *has_text {
            total = seen;
            widest = widest.max(*fields);
        }
        if rows.len() < keep_rows && kept_text <= keep_text {
            kept_text = kept_text.saturating_add(finished.iter().map(String::len).sum());
            rows.push(finished);
        }
        *fields = 0;
        *has_text = false;
    };

    let mut chars = text.chars().peekable();
    // True from a field's opening quote to its closing one.
    let mut quoted = false;
    // True until a field has anything in it: only there does a quote open one.
    let mut at_start = true;
    while let Some(ch) = chars.next() {
        if quoted {
            match ch {
                '"' if chars.peek() == Some(&'"') => {
                    chars.next();
                    field.push('"');
                }
                '"' => quoted = false,
                '\r' => {
                    if chars.peek() == Some(&'\n') {
                        chars.next();
                    }
                    field.push('\n');
                }
                _ => field.push(ch),
            }
            continue;
        }
        match ch {
            '"' if at_start => {
                quoted = true;
                at_start = false;
            }
            _ if ch == separator => {
                end_field(&mut row, &mut field, &mut fields, &mut has_text);
                at_start = true;
            }
            '\n' | '\r' => {
                if ch == '\r' && chars.peek() == Some(&'\n') {
                    chars.next();
                }
                end_field(&mut row, &mut field, &mut fields, &mut has_text);
                end_row(&mut row, &mut fields, &mut has_text);
                at_start = true;
            }
            _ => {
                field.push(ch);
                at_start = false;
            }
        }
    }
    // A file that does not end in a line end still ends its last row.
    if !at_start || fields > 0 || !field.is_empty() {
        end_field(&mut row, &mut field, &mut fields, &mut has_text);
        end_row(&mut row, &mut fields, &mut has_text);
    }
    rows.truncate(total);
    Parsed { rows, total, widest }
}

/// Which separator a file uses: whichever splits its first rows into the
/// same number of fields, more than one, most often. A comma when none
/// does. What is inside quotes does not count, whichever separator the
/// quotes were written for.
pub fn sniff_separator(text: &str) -> char {
    // How many of each separator every row has, outside quotes.
    let mut rows: Vec<[usize; SEPARATORS.len()]> = Vec::new();
    let mut counts = [0usize; SEPARATORS.len()];
    let mut quoted = false;
    let mut has_any = false;
    let mut chars = text.chars().peekable();
    while let Some(ch) = chars.next() {
        match ch {
            '"' => quoted = !quoted,
            '\n' | '\r' if !quoted => {
                if ch == '\r' && chars.peek() == Some(&'\n') {
                    chars.next();
                }
                if has_any {
                    rows.push(std::mem::take(&mut counts));
                }
                has_any = false;
                if rows.len() == SNIFFED_ROWS {
                    break;
                }
                continue;
            }
            _ => {
                if let Some(index) = SEPARATORS.iter().position(|separator| *separator == ch).filter(|_| !quoted) {
                    counts[index] += 1;
                }
            }
        }
        has_any = true;
    }
    if has_any && rows.len() < SNIFFED_ROWS {
        rows.push(counts);
    }

    let mut best = (',', 0usize);
    for (index, separator) in SEPARATORS.iter().enumerate() {
        let found: Vec<usize> = rows.iter().map(|row| row[index]).filter(|count| *count > 0).collect();
        let agreeing =
            found.iter().map(|count| found.iter().filter(|other| *other == count).count()).max().unwrap_or(0);
        if agreeing > best.1 {
            best = (*separator, agreeing);
        }
    }
    best.0
}

/// A CSV or TSV file as a page holding one table. `extension` is the
/// file's, without the dot: `tsv` and `tab` are split at tabs whatever
/// they hold. Never fails: a file with nothing in it is an empty page.
pub fn csv_to_doc(bytes: &[u8], extension: &str) -> Document {
    let text = decode_text(bytes);
    let separator = match extension.to_ascii_lowercase().as_str() {
        "tsv" | "tab" => '\t',
        _ => sniff_separator(&text),
    };
    // No more is kept than a page could take: a table of one column takes
    // the most rows, and no table takes more than its columns or more text
    // than a page's.
    let parsed = parse_within(&text, separator, PAGE_CELLS, MAX_COLUMNS, PAGE_TABLE_TEXT);
    let rows = parsed
        .rows
        .into_iter()
        .enumerate()
        .map(|(index, row)| row.into_iter().map(|field| Cell { header: index == 0, ..Cell::text(field) }).collect())
        .collect();
    let extent = Extent { rows: parsed.total, columns: parsed.widest };
    let blocks = table_blocks_of(rows, extent, &mut TableBudget::page(), "file");
    if blocks.is_empty() {
        return Document::empty();
    }
    Document { root: Node::new("doc").with_content(blocks) }
}
