//! Tables.
//!
//! A table is stored in ProseMirror's shape and under its names: a `table`
//! of `tableRow`s of `tableHeader` and `tableCell` nodes. Here a cell holds
//! exactly one paragraph, every row has as many cells as every other, and no
//! cell is merged. A cell's attributes are written only when they say
//! something, because a note is saved whole and a sheet is thousands of
//! cells.
//!
//! Everything that makes a table makes it through this file: the HTML
//! converter, and the readers of CSV, Excel and Word files.

use super::{Mark, Node};
use serde_json::Value;

/// How many cells of tables one page takes. A note is saved whole a moment
/// after typing stops, and this is what keeps that save short.
pub const PAGE_CELLS: usize = 10_000;

/// How many columns one table takes.
pub const MAX_COLUMNS: usize = 50;

/// How many bytes of text the tables of one page take. Cells alone do not
/// say how big a note is: one long string, shared by every cell of a
/// sheet, is a small file and a very large page.
pub const PAGE_TABLE_TEXT: usize = 1024 * 1024;

/// Where a cell's text sits. A cell that says nothing is aligned left.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Align {
    Left,
    Center,
    Right,
}

impl Align {
    /// The name stored in the document.
    pub fn as_str(self) -> &'static str {
        match self {
            Align::Left => "left",
            Align::Center => "center",
            Align::Right => "right",
        }
    }

    /// Read a name as HTML and CSS write it. Anything else, `justify`
    /// included, is no alignment.
    pub fn from_name(name: &str) -> Option<Align> {
        match name.trim().to_ascii_lowercase().as_str() {
            "left" => Some(Align::Left),
            "center" => Some(Align::Center),
            "right" => Some(Align::Right),
            _ => None,
        }
    }
}

/// One cell of a table that is being built: a line of text.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct Cell {
    /// Inline nodes: runs of text and hard breaks.
    pub content: Vec<Node>,
    pub header: bool,
    pub align: Option<Align>,
}

impl Cell {
    /// A cell of plain text. A line break in the text is a break in the cell.
    pub fn text(text: impl Into<String>) -> Cell {
        Cell { content: inline_text(&text.into(), &[]), header: false, align: None }
    }
}

/// One cell of something that may turn out to be a table: whatever blocks
/// were found in it.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct CellBlocks {
    pub blocks: Vec<Node>,
    pub header: bool,
    pub align: Option<Align>,
}

/// How much more table the page being built may take: cells, and bytes of
/// text in them.
#[derive(Debug, Clone)]
pub struct TableBudget {
    left: usize,
    text_left: usize,
}

impl TableBudget {
    /// The allowance of a new page.
    pub fn page() -> TableBudget {
        TableBudget { left: PAGE_CELLS, text_left: PAGE_TABLE_TEXT }
    }

    /// An allowance of this many cells, and a page's whole allowance of text.
    pub fn with(cells: usize) -> TableBudget {
        TableBudget { left: cells, text_left: PAGE_TABLE_TEXT }
    }

    pub fn left(&self) -> usize {
        self.left
    }
}

/// How big a table was where it came from, for a reader that kept no more
/// of it than could ever fit and counted the rest.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Extent {
    pub rows: usize,
    pub columns: usize,
}

/// Text as inline nodes, with a hard break for each line break in it.
pub fn inline_text(text: &str, marks: &[Mark]) -> Vec<Node> {
    let mut nodes = Vec::new();
    for (index, line) in text.replace("\r\n", "\n").replace('\r', "\n").split('\n').enumerate() {
        if index > 0 {
            nodes.push(Node::new("hardBreak"));
        }
        if !line.is_empty() {
            nodes.push(Node::text(line, marks.to_vec()));
        }
    }
    nodes
}

/// The blocks for one table: the table itself, when at least one row fits
/// what the page has left, and after it a line for whatever was left out.
///
/// `total_rows` is how many rows the source had, for a reader that stopped
/// keeping them once no more could fit. It is at least `rows.len()`.
/// `source` is what the rows came from, as the line names it: `sheet`,
/// `file` or `table`.
pub fn table_blocks(rows: Vec<Vec<Cell>>, total_rows: usize, budget: &mut TableBudget, source: &str) -> Vec<Node> {
    let columns = rows.iter().map(Vec::len).max().unwrap_or(0);
    table_blocks_of(rows, Extent { rows: total_rows, columns }, budget, source)
}

/// `table_blocks`, for a reader that also kept no more columns than a
/// table takes: `extent` says how many rows and columns the source had.
pub fn table_blocks_of(rows: Vec<Vec<Cell>>, extent: Extent, budget: &mut TableBudget, source: &str) -> Vec<Node> {
    let columns = extent.columns.max(rows.iter().map(Vec::len).max().unwrap_or(0));
    if columns == 0 {
        return Vec::new();
    }
    let total_rows = extent.rows.max(rows.len());
    let kept_columns = columns.min(MAX_COLUMNS);
    // Rows are kept while there are cells left for them, and while the text
    // in them fits what the page has left of that.
    let by_cells = rows.len().min(budget.left / kept_columns);
    let mut kept_rows = 0;
    let mut text = 0usize;
    for row in rows.iter().take(by_cells) {
        let in_row: usize = row.iter().take(kept_columns).map(text_bytes).sum();
        if text.saturating_add(in_row) > budget.text_left {
            break;
        }
        text += in_row;
        kept_rows += 1;
    }
    let stopped_by_text = kept_rows < by_cells;
    budget.left -= kept_rows * kept_columns;
    budget.text_left -= text;

    let mut blocks = Vec::new();
    if kept_rows > 0 {
        let rows = rows.into_iter().take(kept_rows).map(|row| {
            let mut cells: Vec<Node> = row.into_iter().take(kept_columns).map(cell_node).collect();
            cells.resize_with(kept_columns, || cell_node(Cell::default()));
            Node::new("tableRow").with_content(cells)
        });
        blocks.push(Node::new("table").with_content(rows.collect()));
    }
    if columns > kept_columns {
        let which = left_out("Column", kept_columns + 1, columns, source);
        blocks.push(line(format!("{which} A table holds {MAX_COLUMNS} columns.")));
    }
    if total_rows > kept_rows {
        let which = left_out("Row", kept_rows + 1, total_rows, source);
        let why = if stopped_by_text {
            format!("A page's tables hold {} MB of text.", PAGE_TABLE_TEXT / (1024 * 1024))
        } else {
            format!("A page holds {} cells of tables.", grouped(PAGE_CELLS))
        };
        blocks.push(line(format!("{which} {why}")));
    }
    blocks
}

/// The bytes of text in a cell.
fn text_bytes(cell: &Cell) -> usize {
    cell.content.iter().filter_map(|node| node.text.as_ref()).map(String::len).sum()
}

/// A table when what was found is a table of text, and otherwise everything
/// that was found in it, in order.
///
/// It is a table of text when it has at least two rows and two columns and
/// no cell holds a picture or another table. A picture is therefore never
/// dropped, and a page that was laid out with tables inside tables comes in
/// whole. `for_layout` is for what the source itself says is not a table of
/// data.
pub fn table_or_contents(
    rows: Vec<Vec<CellBlocks>>,
    for_layout: bool,
    budget: &mut TableBudget,
    source: &str,
) -> Vec<Node> {
    let columns = rows.iter().map(Vec::len).max().unwrap_or(0);
    let holds_more_than_text =
        || rows.iter().flatten().any(|cell| cell.blocks.iter().any(|block| holds(block, &["image", "table"])));
    if for_layout || rows.len() < 2 || columns < 2 || holds_more_than_text() {
        return rows.into_iter().flatten().flat_map(|cell| cell.blocks).collect();
    }
    let total = rows.len();
    let rows = rows
        .into_iter()
        .map(|row| {
            row.into_iter()
                .map(|cell| Cell { content: inline_of_blocks(&cell.blocks), header: cell.header, align: cell.align })
                .collect()
        })
        .collect();
    table_blocks(rows, total, budget, source)
}

/// Blocks as one run of text, for a cell. Each block is a line, a list
/// item's with a bullet or its number before it, and what is nested in an
/// item follows it. A picture and a rule give nothing.
pub fn inline_of_blocks(blocks: &[Node]) -> Vec<Node> {
    let mut lines = Vec::new();
    collect_lines(blocks, &mut lines);
    let mut run = Vec::new();
    for line in lines {
        if !run.is_empty() {
            run.push(Node::new("hardBreak"));
        }
        run.extend(line);
    }
    run
}

fn collect_lines(blocks: &[Node], lines: &mut Vec<Vec<Node>>) {
    for block in blocks {
        match block.kind.as_str() {
            "bulletList" | "taskList" => {
                for item in &block.content {
                    item_lines(item, "• ", lines);
                }
            }
            "orderedList" => {
                let start = block.attrs.get("start").and_then(Value::as_i64).unwrap_or(1);
                for (index, item) in block.content.iter().enumerate() {
                    item_lines(item, &format!("{}. ", start + index as i64), lines);
                }
            }
            "listItem" | "taskItem" => item_lines(block, "• ", lines),
            "codeMirrorBlock" => {
                let code = block.attrs.get("code").and_then(Value::as_str).unwrap_or_default();
                for code_line in code.split('\n') {
                    push_line(vec![Node::text(code_line, Vec::new())], lines);
                }
            }
            "image" | "horizontalRule" => {}
            _ if block.content.iter().any(Node::is_inline) => push_line(block.content.clone(), lines),
            _ => collect_lines(&block.content, lines),
        }
    }
}

/// A list item: its own text after the marker, then whatever it holds.
fn item_lines(item: &Node, marker: &str, lines: &mut Vec<Vec<Node>>) {
    let (text, nested) = match item.content.split_first() {
        Some((first, rest)) if first.kind == "paragraph" => (first.content.clone(), rest),
        _ => (Vec::new(), item.content.as_slice()),
    };
    if has_text(&text) {
        let mut line = text;
        match line.first_mut() {
            Some(Node { text: Some(first), marks, .. }) if marks.is_empty() => first.insert_str(0, marker),
            _ => line.insert(0, Node::text(marker, Vec::new())),
        }
        lines.push(line);
    }
    collect_lines(nested, lines);
}

fn push_line(line: Vec<Node>, lines: &mut Vec<Vec<Node>>) {
    if has_text(&line) {
        lines.push(line);
    }
}

fn has_text(line: &[Node]) -> bool {
    line.iter().any(|node| node.text.as_deref().is_some_and(|text| !text.trim().is_empty()))
}

/// True when a node is one of these kinds, or holds one at any depth.
fn holds(node: &Node, kinds: &[&str]) -> bool {
    kinds.contains(&node.kind.as_str()) || node.content.iter().any(|child| holds(child, kinds))
}

fn cell_node(cell: Cell) -> Node {
    let mut node = Node::new(if cell.header { "tableHeader" } else { "tableCell" });
    if let Some(align) = cell.align {
        node = node.with_attr("align", align.as_str());
    }
    node.with_content(vec![Node::new("paragraph").with_content(cell.content)])
}

fn line(text: String) -> Node {
    Node::new("paragraph").with_content(vec![Node::text(text, Vec::new())])
}

/// "Rows 1,001 to 24,318 of the sheet were left out.", or the same of one.
fn left_out(what: &str, first: usize, last: usize, source: &str) -> String {
    if first == last {
        format!("{what} {} of the {source} was left out.", grouped(first))
    } else {
        format!("{what}s {} to {} of the {source} were left out.", grouped(first), grouped(last))
    }
}

/// A number with a comma between its thousands.
pub(crate) fn grouped(number: usize) -> String {
    let digits = number.to_string();
    let mut out = String::with_capacity(digits.len() + digits.len() / 3);
    for (index, digit) in digits.chars().enumerate() {
        if index > 0 && (digits.len() - index) % 3 == 0 {
            out.push(',');
        }
        out.push(digit);
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn numbers_are_grouped_in_threes() {
        assert_eq!(grouped(7), "7");
        assert_eq!(grouped(1_000), "1,000");
        assert_eq!(grouped(24_318), "24,318");
        assert_eq!(grouped(1_234_567), "1,234,567");
    }
}
