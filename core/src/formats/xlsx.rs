//! Excel workbooks: `.xlsx` and `.xlsm`.
//!
//! Each sheet that is not hidden and not empty becomes a table of its cells,
//! from the first used cell to the last, its first row a header row. A cell
//! comes in as Excel showed it: a number through its format, a formula as
//! its last result, which Excel keeps in the file.
//!
//! Left out: formulas themselves, charts, pictures, comments, colours,
//! fonts, borders, column widths, and marks on part of a cell's text.

use super::numfmt::{builtin_format, format_value};
use super::xml::{self, Relationship};
use super::zip::Archive;
use super::{Pages, ReadError};
use crate::doc::html::{link_mark, url_scheme};
use crate::doc::table::{
    Align, Cell, Extent, MAX_COLUMNS, PAGE_CELLS, PAGE_TABLE_TEXT, TableBudget, inline_text, table_blocks_of,
};
use crate::doc::{Document, Node};
use roxmltree::Node as Xml;
use std::collections::HashMap;

const KIND: ReadError = ReadError::NotThisKind("an Excel workbook");

/// The widest and the longest a sheet can be in Excel. A cell a file puts
/// past either is not where it says.
const SHEET_COLUMNS: usize = 16_384;
const SHEET_ROWS: usize = 1_048_576;

/// The most characters Excel lets a cell hold, and a format be written in.
/// A file may hold more of either. What is read of it does not: a string
/// may be shared by every cell of a sheet, and a format is worked through
/// again for every cell that has it, so either would otherwise cost its
/// own length times the number of cells.
const MAX_CELL_CHARS: usize = 32_767;
const MAX_FORMAT_CHARS: usize = 255;

/// One sheet of a workbook, as rows of cells.
#[derive(Debug, Clone, PartialEq)]
pub struct Sheet {
    pub name: String,
    /// The rows that were kept, and of each the cells that were: no more
    /// than a page could ever take.
    pub rows: Vec<Vec<Cell>>,
    /// How many rows the sheet has, from its first used cell to its last.
    pub total_rows: usize,
    /// How many columns it has, likewise.
    pub columns: usize,
}

/// What a workbook says about how its numbers are shown.
#[derive(Default)]
struct Styles {
    /// The formats the workbook writes out, by id.
    written: HashMap<u32, String>,
    /// The format id of each cell style, which a cell names by its place.
    of_cells: Vec<u32>,
}

/// What a sheet's cells are shown by, and where its links lead.
struct Reading<'a> {
    strings: &'a [String],
    styles: &'a Styles,
    links: &'a HashMap<String, Relationship>,
    date1904: bool,
}

/// The sheets of a workbook that are not hidden and not empty, in the
/// workbook's order.
pub fn read_workbook(bytes: &[u8]) -> Result<Vec<Sheet>, ReadError> {
    // A workbook with a password on it is not a zip at all.
    let archive = Archive::open(bytes).map_err(|_| KIND)?;
    let root = xml::relationships(&archive, "")?;
    let workbook_path = root
        .values()
        .find(|relation| relation.kind == "officeDocument" && !relation.external)
        .map_or("xl/workbook.xml".to_string(), |relation| relation.target.clone());
    let workbook_text = xml::text(&archive.read(&workbook_path)?.ok_or(KIND)?);
    let workbook = xml::parse(&workbook_text)?;
    if workbook.root_element().tag_name().name() != "workbook" {
        return Err(KIND);
    }
    let relations = xml::relationships(&archive, &workbook_path)?;
    let folder = workbook_path.rsplit_once('/').map_or("", |(folder, _)| folder);
    let part_of_kind = |kind: &str, usual: &str| {
        relations
            .values()
            .find(|relation| relation.kind == kind && !relation.external)
            .map_or_else(|| xml::resolve(folder, usual), |relation| relation.target.clone())
    };

    let date1904 = xml::child(workbook.root_element(), "workbookPr")
        .and_then(|settings| settings.attribute("date1904"))
        .is_some_and(|value| matches!(value, "1" | "true"));
    let strings = shared_strings(&archive, &part_of_kind("sharedStrings", "sharedStrings.xml"))?;
    let styles = styles(&archive, &part_of_kind("styles", "styles.xml"))?;

    let mut sheets = Vec::new();
    let listed = xml::child(workbook.root_element(), "sheets").into_iter().flat_map(|sheets| xml::children(sheets, "sheet"));
    for (index, listed) in listed.enumerate() {
        if listed.attribute("state").is_some_and(|state| state != "visible") {
            continue;
        }
        // A chart on a sheet of its own is listed among the sheets too.
        let Some(relation) = xml::attribute(listed, "id").and_then(|id| relations.get(id)) else { continue };
        if relation.kind != "worksheet" || relation.external {
            continue;
        }
        let Some(bytes) = archive.read(&relation.target)? else { continue };
        let links = links(&archive, &relation.target)?;
        let text = xml::text(&bytes);
        let reading = Reading { strings: &strings, styles: &styles, links: &links, date1904 };
        let name = listed.attribute("name").map(str::trim).filter(|name| !name.is_empty());
        let name = name.map_or_else(|| format!("Sheet {}", index + 1), String::from);
        sheets.extend(sheet(name, xml::parse(&text)?.root_element(), &reading));
    }
    Ok(sheets)
}

/// A workbook as pages: one page with a table for each sheet, or, when the
/// sheets together hold more cells than a page takes, an empty page with a
/// page for each sheet to go inside it.
pub fn xlsx_pages(bytes: &[u8]) -> Result<Pages, ReadError> {
    let sheets = read_workbook(bytes)?;
    let wanted: usize = sheets
        .iter()
        .map(|sheet| sheet.total_rows.saturating_mul(sheet.columns.min(MAX_COLUMNS)))
        .fold(0, usize::saturating_add);
    let blocks_of = |sheet: Sheet, budget: &mut TableBudget| {
        let extent = Extent { rows: sheet.total_rows, columns: sheet.columns };
        table_blocks_of(sheet.rows, extent, budget, "sheet")
    };
    let document = |blocks: Vec<Node>| {
        if blocks.is_empty() { Document::empty() } else { Document { root: Node::new("doc").with_content(blocks) } }
    };

    if sheets.len() > 1 && wanted > PAGE_CELLS {
        let children = sheets
            .into_iter()
            .map(|sheet| {
                let name = sheet.name.clone();
                (name, document(blocks_of(sheet, &mut TableBudget::page())))
            })
            .collect();
        return Ok(Pages { document: Document::empty(), children });
    }

    let titled = sheets.len() > 1;
    let mut budget = TableBudget::page();
    let mut blocks = Vec::new();
    for sheet in sheets {
        if titled {
            let title = Node::text(sheet.name.clone(), Vec::new());
            blocks.push(Node::new("heading").with_attr("level", 2).with_content(vec![title]));
        }
        blocks.extend(blocks_of(sheet, &mut budget));
    }
    Ok(Pages { document: document(blocks), children: Vec::new() })
}

/// The strings cells share, which a cell of type `s` names by its place.
fn shared_strings(archive: &Archive, path: &str) -> Result<Vec<String>, ReadError> {
    let Some(bytes) = archive.read(path)? else { return Ok(Vec::new()) };
    let text = xml::text(&bytes);
    let document = xml::parse(&text)?;
    Ok(xml::children(document.root_element(), "si").map(string_item).collect())
}

/// Text as Excel wrote it, with the characters it wrote as their numbers
/// put back: `_x000D_` is a carriage return, and `_x005F_` an underscore
/// that would otherwise read as the start of one of these. No more of it
/// is kept than a cell can hold.
fn unescaped(text: &str) -> String {
    let mut out = String::with_capacity(text.len().min(MAX_CELL_CHARS));
    let mut kept = 0usize;
    let mut rest = text;
    while kept < MAX_CELL_CHARS {
        let code = rest
            .strip_prefix("_x")
            .filter(|after| after.len() >= 5 && after.as_bytes()[4] == b'_' && after.is_char_boundary(4))
            .and_then(|after| u32::from_str_radix(&after[..4], 16).ok())
            .and_then(char::from_u32);
        let Some(next) = code.or_else(|| rest.chars().next()) else { break };
        out.push(next);
        kept += 1;
        rest = &rest[if code.is_some() { 7 } else { next.len_utf8() }..];
    }
    out
}

/// The text of a string: its own, or that of its runs one after another.
/// What is written beside it to say how it is read aloud is not part of it.
fn string_item(item: Xml) -> String {
    let mut text = String::new();
    for part in item.children().filter(Xml::is_element) {
        match part.tag_name().name() {
            "t" => text.push_str(part.text().unwrap_or_default()),
            "r" => text.extend(xml::children(part, "t").filter_map(|run| run.text())),
            _ => {}
        }
    }
    unescaped(&text)
}

fn styles(archive: &Archive, path: &str) -> Result<Styles, ReadError> {
    let Some(bytes) = archive.read(path)? else { return Ok(Styles::default()) };
    let text = xml::text(&bytes);
    let document = xml::parse(&text)?;
    let root = document.root_element();
    let number = |node: Xml, name: &str| node.attribute(name).and_then(|value| value.trim().parse::<u32>().ok());

    let mut styles = Styles::default();
    for format in xml::child(root, "numFmts").into_iter().flat_map(|formats| xml::children(formats, "numFmt")) {
        // A format longer than Excel lets one be is not followed: its
        // cells show the plain number.
        match (number(format, "numFmtId"), format.attribute("formatCode")) {
            (Some(id), Some(code)) if code.chars().count() <= MAX_FORMAT_CHARS => {
                styles.written.insert(id, code.to_string());
            }
            (Some(id), Some(_)) => {
                styles.written.insert(id, "General".to_string());
            }
            _ => {}
        }
    }
    let cells = xml::child(root, "cellXfs").into_iter().flat_map(|styles| xml::children(styles, "xf"));
    styles.of_cells = cells.map(|style| number(style, "numFmtId").unwrap_or(0)).collect();
    Ok(styles)
}

/// The links of a sheet's cells, by the cell they are on: only those that
/// lead to a web or a mail address.
fn links(archive: &Archive, sheet_path: &str) -> Result<HashMap<String, Relationship>, ReadError> {
    let mut links = xml::relationships(archive, sheet_path)?;
    links.retain(|_, relation| {
        relation.external
            && relation.kind == "hyperlink"
            && matches!(url_scheme(&relation.target).as_deref(), Some("http" | "https" | "mailto"))
    });
    Ok(links)
}

/// Go through a sheet's cells in the order they are written, with the row
/// and column each is in, counted from one. A row or a cell that does not
/// say where it is, or says somewhere no sheet reaches, follows the one
/// before it.
fn each_cell<'a, 'input>(worksheet: Xml<'a, 'input>, mut visit: impl FnMut(usize, usize, Xml<'a, 'input>)) {
    let mut row_number = 0usize;
    for row in xml::child(worksheet, "sheetData").into_iter().flat_map(|data| xml::children(data, "row")) {
        let said = row.attribute("r").and_then(|r| r.trim().parse::<usize>().ok()).filter(|r| (1..=SHEET_ROWS).contains(r));
        row_number = said.unwrap_or(row_number + 1);
        if row_number > SHEET_ROWS {
            return;
        }
        let mut column_number = 0usize;
        for cell in xml::children(row, "c") {
            let said = cell.attribute("r").and_then(reference).filter(|(in_row, _)| *in_row == row_number);
            column_number = said.map_or(column_number + 1, |(_, column)| column);
            if column_number > SHEET_COLUMNS {
                break;
            }
            visit(row_number, column_number, cell);
        }
    }
}

/// True for a cell that shows nothing. Found without making its text, so
/// that a sheet's shape can be learnt before any of it is kept.
fn is_empty(cell: Xml, strings: &[String]) -> bool {
    let value = xml::child(cell, "v").and_then(|value| value.text()).unwrap_or_default().trim();
    match cell.attribute("t").unwrap_or("n") {
        "s" => value.parse::<usize>().ok().and_then(|index| strings.get(index)).is_none_or(String::is_empty),
        "inlineStr" => xml::child(cell, "is").is_none_or(|item| string_item(item).is_empty()),
        _ => value.is_empty(),
    }
}

/// What a cell shows, and where its kind of content sits when nobody has
/// said otherwise: numbers and dates right, true and false and errors in
/// the middle, text left.
fn shown(cell: Xml, strings: &[String], styles: &Styles, date1904: bool) -> (String, Option<Align>) {
    let value = xml::child(cell, "v").and_then(|value| value.text()).unwrap_or_default();
    match cell.attribute("t").unwrap_or("n") {
        "s" => {
            let string = value.trim().parse::<usize>().ok().and_then(|index| strings.get(index));
            (string.cloned().unwrap_or_default(), None)
        }
        "inlineStr" => (xml::child(cell, "is").map(string_item).unwrap_or_default(), None),
        "str" => (unescaped(value), None),
        "b" if value.trim().is_empty() => (String::new(), None),
        "b" => (if value.trim() == "1" { "TRUE" } else { "FALSE" }.to_string(), Some(Align::Center)),
        "e" => (unescaped(value), Some(Align::Center)),
        "d" => (unescaped(value), Some(Align::Right)),
        _ => {
            let Ok(number) = value.trim().parse::<f64>() else { return (unescaped(value.trim()), None) };
            let format = cell
                .attribute("s")
                .and_then(|style| style.trim().parse::<usize>().ok())
                .and_then(|style| styles.of_cells.get(style));
            let code = format
                .and_then(|id| styles.written.get(id).map(String::as_str).or_else(|| builtin_format(*id)))
                .unwrap_or("General");
            (format_value(number, code, date1904), Some(Align::Right))
        }
    }
}

/// A cell's place from its name: `BC12` is row 12, column 55. Both count
/// from one. `None` for a name that is no place on a sheet.
fn reference(name: &str) -> Option<(usize, usize)> {
    let name = name.trim().replace('$', "");
    let letters = name.chars().take_while(char::is_ascii_alphabetic).count();
    if letters == 0 || letters > 3 {
        return None;
    }
    let column = name[..letters].chars().fold(0usize, |column, letter| column * 26 + (letter.to_ascii_uppercase() as usize - 'A' as usize + 1));
    let row = name[letters..].parse::<usize>().ok().filter(|row| (1..=SHEET_ROWS).contains(row))?;
    (column <= SHEET_COLUMNS).then_some((row, column))
}

/// A sheet's cells as rows, from the first used cell to the last. `None`
/// for a sheet with nothing in it.
///
/// The sheet is gone through twice. First for its shape alone: which rows
/// and columns have anything in them. Then for the cells, and only those a
/// page could take: no more columns than a table has, no more rows than
/// fill a page, and no further row once those kept hold more text than a
/// page takes. A cell in the far corner of a sheet, or one long string in
/// every cell of it, is then no more to read than a small sheet.
fn sheet(name: String, worksheet: Xml, reading: &Reading) -> Option<Sheet> {
    let mut used: Option<(usize, usize, usize, usize)> = None;
    each_cell(worksheet, |row, column, cell| {
        if !is_empty(cell, reading.strings) {
            let (top, bottom, left, right) = used.unwrap_or((row, row, column, column));
            used = Some((top.min(row), bottom.max(row), left.min(column), right.max(column)));
        }
    });
    let (first_row, last_row, first_column, last_column) = used?;
    let total_rows = last_row - first_row + 1;
    let columns = last_column - first_column + 1;
    let kept_columns = columns.min(MAX_COLUMNS);
    let kept_rows = total_rows.min(PAGE_CELLS / kept_columns);

    // Which cell each link is on. One on several cells is on the first.
    let mut linked: HashMap<(usize, usize), &str> = HashMap::new();
    for link in xml::child(worksheet, "hyperlinks").into_iter().flat_map(|links| xml::children(links, "hyperlink")) {
        let place = link.attribute("ref").and_then(|cells| cells.split(':').next()).and_then(reference);
        let target = xml::attribute(link, "id").and_then(|id| reading.links.get(id));
        if let (Some(place), Some(target)) = (place, target) {
            linked.insert(place, &target.target);
        }
    }

    let mut rows = vec![vec![Cell::default(); kept_columns]; kept_rows];
    let mut text_kept = 0usize;
    // The row at which the text kept passed what a page takes. It is the
    // last row kept.
    let mut last_kept: Option<usize> = None;
    each_cell(worksheet, |row, column, cell| {
        if row < first_row || column < first_column || last_kept.is_some_and(|last| row - first_row > last) {
            return;
        }
        let Some(place) = rows.get_mut(row - first_row).and_then(|cells| cells.get_mut(column - first_column)) else { return };
        let (text, align) = shown(cell, reading.strings, reading.styles, reading.date1904);
        if text.is_empty() {
            return;
        }
        text_kept = text_kept.saturating_add(text.len());
        if text_kept > PAGE_TABLE_TEXT && last_kept.is_none() {
            last_kept = Some(row - first_row);
        }
        let marks: Vec<_> = linked.get(&(row, column)).and_then(|href| link_mark(href)).into_iter().collect();
        *place = Cell { content: inline_text(&text, &marks), header: false, align };
    });
    if let Some(last) = last_kept {
        rows.truncate(last + 1);
    }
    if let Some(first) = rows.first_mut() {
        for cell in first.iter_mut() {
            cell.header = true;
        }
    }
    Some(Sheet { name, rows, total_rows, columns })
}
