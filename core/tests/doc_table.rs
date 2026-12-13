//! The table node: how one is built, how much of one a page takes, and
//! what is said about the part that is left out.

use heracles_core::doc::table::{
    Align, Cell, CellBlocks, MAX_COLUMNS, PAGE_CELLS, TableBudget, inline_of_blocks, table_blocks, table_or_contents,
};
use heracles_core::doc::{Document, Mark, Node};
use serde_json::{Value, json};

fn as_json(nodes: Vec<Node>) -> Value {
    serde_json::to_value(nodes).unwrap()
}

fn row(texts: &[&str]) -> Vec<Cell> {
    texts.iter().map(|text| Cell::text(*text)).collect()
}

fn grid(rows: usize, columns: usize) -> Vec<Vec<Cell>> {
    (0..rows).map(|r| (0..columns).map(|c| Cell::text(format!("r{r}c{c}"))).collect()).collect()
}

fn paragraph(text: &str) -> Node {
    Node::new("paragraph").with_content(vec![Node::text(text, Vec::new())])
}

/// The text of a paragraph that holds one run.
fn said(node: &Value) -> &str {
    assert_eq!(node["type"], json!("paragraph"), "{node}");
    node["content"][0]["text"].as_str().unwrap()
}

#[test]
fn a_table_is_rows_of_cells_each_holding_one_paragraph() {
    let mut rows = vec![row(&["Item", "Qty"]), row(&["Tent", ""])];
    rows[0][0].header = true;
    rows[0][1].header = true;
    rows[0][1].align = Some(Align::Right);

    assert_eq!(
        as_json(table_blocks(rows, 2, &mut TableBudget::page(), "file")),
        json!([{"type": "table", "content": [
            {"type": "tableRow", "content": [
                {"type": "tableHeader", "content": [{"type": "paragraph", "content": [{"type": "text", "text": "Item"}]}]},
                {"type": "tableHeader", "attrs": {"align": "right"},
                 "content": [{"type": "paragraph", "content": [{"type": "text", "text": "Qty"}]}]}]},
            {"type": "tableRow", "content": [
                {"type": "tableCell", "content": [{"type": "paragraph", "content": [{"type": "text", "text": "Tent"}]}]},
                {"type": "tableCell", "content": [{"type": "paragraph"}]}]}]}])
    );
}

#[test]
fn short_rows_are_padded_to_the_longest() {
    let blocks = as_json(table_blocks(vec![row(&["a"]), row(&["b", "c"])], 2, &mut TableBudget::page(), "file"));
    let rows = blocks[0]["content"].as_array().unwrap();
    assert_eq!(rows[0]["content"].as_array().unwrap().len(), 2);
    assert_eq!(rows[1]["content"].as_array().unwrap().len(), 2);
    assert_eq!(rows[0]["content"][1], json!({"type": "tableCell", "content": [{"type": "paragraph"}]}));
}

#[test]
fn a_table_is_cut_at_the_last_row_that_fits_and_says_so() {
    let mut budget = TableBudget::with(6);
    let blocks = as_json(table_blocks(grid(4, 2), 4, &mut budget, "file"));

    assert_eq!(blocks.as_array().unwrap().len(), 2);
    assert_eq!(blocks[0]["content"].as_array().unwrap().len(), 3);
    assert_eq!(said(&blocks[1]), "Row 4 of the file was left out. A page holds 10,000 cells of tables.");
    assert_eq!(budget.left(), 0);
}

#[test]
fn the_line_counts_rows_the_reader_never_kept() {
    let mut budget = TableBudget::with(4);
    let blocks = as_json(table_blocks(grid(2, 2), 24_318, &mut budget, "sheet"));

    assert_eq!(blocks[0]["content"].as_array().unwrap().len(), 2);
    assert_eq!(said(&blocks[1]), "Rows 3 to 24,318 of the sheet were left out. A page holds 10,000 cells of tables.");
}

#[test]
fn a_table_that_comes_when_nothing_is_left_is_the_line_alone() {
    let mut budget = TableBudget::with(0);
    let blocks = as_json(table_blocks(grid(2, 2), 2, &mut budget, "table"));

    assert_eq!(blocks.as_array().unwrap().len(), 1);
    assert_eq!(said(&blocks[0]), "Rows 1 to 2 of the table were left out. A page holds 10,000 cells of tables.");
}

#[test]
fn a_table_that_fits_takes_its_cells_from_the_allowance_and_says_nothing() {
    let mut budget = TableBudget::page();
    let blocks = table_blocks(grid(3, 4), 3, &mut budget, "file");

    assert_eq!(blocks.len(), 1);
    assert_eq!(budget.left(), PAGE_CELLS - 12);
}

#[test]
fn columns_past_the_fiftieth_are_left_out_and_named() {
    let blocks = as_json(table_blocks(grid(1, 60), 1, &mut TableBudget::page(), "sheet"));

    assert_eq!(blocks[0]["content"][0]["content"].as_array().unwrap().len(), MAX_COLUMNS);
    assert_eq!(said(&blocks[1]), "Columns 51 to 60 of the sheet were left out. A table holds 50 columns.");
    assert_eq!(blocks.as_array().unwrap().len(), 2);
}

#[test]
fn one_column_too_many_is_named_alone() {
    let blocks = as_json(table_blocks(grid(1, 51), 1, &mut TableBudget::page(), "file"));
    assert_eq!(said(&blocks[1]), "Column 51 of the file was left out. A table holds 50 columns.");
}

#[test]
fn no_rows_is_no_table_and_no_line() {
    assert!(table_blocks(Vec::new(), 0, &mut TableBudget::page(), "file").is_empty());
    assert!(table_blocks(vec![Vec::new()], 1, &mut TableBudget::page(), "file").is_empty());
}

#[test]
fn a_table_carries_a_block_id_and_so_does_each_cells_paragraph() {
    let blocks = table_blocks(grid(2, 2), 2, &mut TableBudget::page(), "file");
    let mut document = Document { root: Node::new("doc").with_content(blocks) };
    document.ensure_block_ids();

    let stored: Value = serde_json::from_str(&document.to_json()).unwrap();
    let table = &stored["content"][0];
    assert!(table["attrs"]["blockId"].is_string(), "a link can point at a table");
    let paragraph = &table["content"][1]["content"][1]["content"][0];
    assert!(paragraph["attrs"]["blockId"].is_string(), "and at a cell");
    assert_ne!(table["attrs"]["blockId"], paragraph["attrs"]["blockId"]);
    assert!(table["content"][0].get("attrs").is_none(), "a row has no id");
    assert!(table["content"][0]["content"][0].get("attrs").is_none(), "nor has a cell itself");
}

#[test]
fn plain_text_has_one_line_for_each_row() {
    let mut rows = vec![row(&["Item", "Qty"]), row(&["Tent", ""]), row(&["", ""])];
    rows[1][0].content.push(Node::new("hardBreak"));
    rows[1][0].content.push(Node::text("two-man", Vec::new()));
    let blocks = table_blocks(rows, 3, &mut TableBudget::page(), "file");
    let document = Document { root: Node::new("doc").with_content(blocks) };

    assert_eq!(document.plain_text(), "Item\tQty\nTent two-man");
}

#[test]
fn a_table_of_text_is_a_table_and_any_other_is_its_contents() {
    let cell = |blocks: Vec<Node>| CellBlocks { blocks, header: false, align: None };
    let text_rows = || vec![vec![cell(vec![paragraph("a")]), cell(vec![paragraph("b")])], vec![
        cell(vec![paragraph("c")]),
        cell(vec![paragraph("d")]),
    ]];
    let kinds = |blocks: Vec<Node>| blocks.iter().map(|block| block.kind.clone()).collect::<Vec<_>>();

    assert_eq!(kinds(table_or_contents(text_rows(), false, &mut TableBudget::page(), "table")), ["table"]);

    // A picture is never dropped: the table is read as what is in it.
    let mut with_picture = text_rows();
    with_picture[0][1].blocks.push(Node::new("image").with_attr("src", "a.png"));
    assert_eq!(
        kinds(table_or_contents(with_picture, false, &mut TableBudget::page(), "table")),
        ["paragraph", "paragraph", "image", "paragraph", "paragraph"]
    );

    // Nor is a table in a cell, however deep.
    let mut with_table = text_rows();
    let inner = Node::new("blockquote").with_content(vec![Node::new("table")]);
    with_table[1][0].blocks.push(inner);
    assert_eq!(
        kinds(table_or_contents(with_table, false, &mut TableBudget::page(), "table")),
        ["paragraph", "paragraph", "paragraph", "blockquote", "paragraph"]
    );

    let one_row = vec![vec![cell(vec![paragraph("a")]), cell(vec![paragraph("b")]), cell(vec![paragraph("c")])]];
    assert_eq!(kinds(table_or_contents(one_row, false, &mut TableBudget::page(), "table")), ["paragraph"; 3]);

    let one_column = vec![vec![cell(vec![paragraph("a")])], vec![cell(vec![paragraph("b")])], vec![cell(vec![
        paragraph("c"),
    ])]];
    assert_eq!(kinds(table_or_contents(one_column, false, &mut TableBudget::page(), "table")), ["paragraph"; 3]);

    assert_eq!(kinds(table_or_contents(text_rows(), true, &mut TableBudget::page(), "table")), ["paragraph"; 4]);
}

#[test]
fn a_table_read_as_its_contents_takes_nothing_from_the_allowance() {
    let cell = |text: &str| CellBlocks { blocks: vec![paragraph(text)], header: false, align: None };
    let mut budget = TableBudget::page();
    table_or_contents(vec![vec![cell("a"), cell("b")]], false, &mut budget, "table");
    assert_eq!(budget.left(), PAGE_CELLS);
}

#[test]
fn blocks_in_a_cell_become_lines() {
    let bold = vec![Mark::new("bold")];
    let item = |text: &str| Node::new("listItem").with_content(vec![paragraph(text)]);
    let blocks = vec![
        Node::new("paragraph").with_content(vec![Node::text("a", bold.clone())]),
        Node::new("bulletList").with_content(vec![item("b"), item("c")]),
        Node::new("orderedList").with_attr("start", 3).with_content(vec![item("d"), item("e")]),
        Node::new("horizontalRule"),
        Node::new("codeMirrorBlock").with_attr("code", "x = 1"),
    ];

    assert_eq!(
        serde_json::to_value(inline_of_blocks(&blocks)).unwrap(),
        json!([
            {"type": "text", "text": "a", "marks": [{"type": "bold"}]},
            {"type": "hardBreak"},
            {"type": "text", "text": "• b"},
            {"type": "hardBreak"},
            {"type": "text", "text": "• c"},
            {"type": "hardBreak"},
            {"type": "text", "text": "3. d"},
            {"type": "hardBreak"},
            {"type": "text", "text": "4. e"},
            {"type": "hardBreak"},
            {"type": "text", "text": "x = 1"},
        ])
    );
}

#[test]
fn a_list_nested_in_an_item_follows_it_and_empty_blocks_leave_no_blank_line() {
    let item = |content: Vec<Node>| Node::new("listItem").with_content(content);
    let nested = Node::new("bulletList").with_content(vec![item(vec![paragraph("inner")])]);
    let blocks = vec![
        Node::new("paragraph"),
        Node::new("bulletList").with_content(vec![item(vec![paragraph("outer"), nested])]),
        Node::new("paragraph"),
    ];

    assert_eq!(
        serde_json::to_value(inline_of_blocks(&blocks)).unwrap(),
        json!([{"type": "text", "text": "• outer"}, {"type": "hardBreak"}, {"type": "text", "text": "• inner"}])
    );
}

#[test]
fn an_alignment_is_read_from_its_name() {
    assert_eq!(Align::from_name(" RIGHT "), Some(Align::Right));
    assert_eq!(Align::from_name("center"), Some(Align::Center));
    assert_eq!(Align::from_name("left"), Some(Align::Left));
    assert_eq!(Align::from_name("justify"), None);
    assert_eq!(Align::Center.as_str(), "center");
}

// ─── What the final review found ────────────────────────────────────────────

#[test]
fn a_table_is_cut_where_its_text_passes_a_pages_allowance() {
    use heracles_core::doc::table::PAGE_TABLE_TEXT;
    assert_eq!(PAGE_TABLE_TEXT, 1024 * 1024);
    // Four rows of two cells, 600,000 bytes of text to a row: one fits.
    let long = "x".repeat(300_000);
    let rows: Vec<Vec<Cell>> = (0..4).map(|_| vec![Cell::text(long.clone()), Cell::text(long.clone())]).collect();
    let mut budget = TableBudget::page();
    let blocks = as_json(table_blocks(rows, 4, &mut budget, "file"));

    assert_eq!(blocks[0]["content"].as_array().unwrap().len(), 1);
    assert_eq!(said(&blocks[1]), "Rows 2 to 4 of the file were left out. A page's tables hold 1 MB of text.");
    assert_eq!(budget.left(), PAGE_CELLS - 2, "the cells that were kept are counted, and no others");
}

#[test]
fn a_row_that_is_more_text_than_a_page_takes_is_left_out_and_said_so() {
    let long = "x".repeat(700_000);
    let rows = vec![vec![Cell::text(long.clone()), Cell::text(long)], row(&["a", "b"])];
    let blocks = as_json(table_blocks(rows, 2, &mut TableBudget::page(), "sheet"));
    assert_eq!(blocks.as_array().unwrap().len(), 1);
    assert_eq!(said(&blocks[0]), "Rows 1 to 2 of the sheet were left out. A page's tables hold 1 MB of text.");
}

#[test]
fn a_tables_true_size_can_be_given_as_numbers() {
    use heracles_core::doc::table::{Extent, table_blocks_of};
    // The reader kept two rows of fifty and counted the rest.
    let blocks = as_json(table_blocks_of(grid(2, 50), Extent { rows: 3, columns: 200_001 }, &mut TableBudget::page(), "file"));
    assert_eq!(blocks[0]["content"][0]["content"].as_array().unwrap().len(), 50);
    assert_eq!(said(&blocks[1]), "Columns 51 to 200,001 of the file were left out. A table holds 50 columns.");
    assert_eq!(said(&blocks[2]), "Row 3 of the file was left out. A page holds 10,000 cells of tables.");
}
