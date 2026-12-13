//! Excel workbooks: what comes in from one, shown as Excel showed it.

mod support;

use heracles_core::doc::table::{Align, Cell};
use heracles_core::formats::ReadError;
use heracles_core::formats::xlsx::{read_workbook, xlsx_pages};
use serde_json::{Value, json};
use support::office::{Xlsx, zip};

/// A sheet's `<sheetData>` from its rows, each already XML.
fn data(rows: &[&str]) -> String {
    format!("<sheetData>{}</sheetData>", rows.concat())
}

/// A row of cells holding these numbers, in columns A, B, C…
fn numbers(row: usize, values: &[f64]) -> String {
    let cells: String = values
        .iter()
        .enumerate()
        .map(|(column, value)| format!(r#"<c r="{}{row}"><v>{value}</v></c>"#, char::from(b'A' + column as u8)))
        .collect();
    format!(r#"<row r="{row}">{cells}</row>"#)
}

fn said(cell: &Cell) -> String {
    cell.content.iter().map(|node| node.text.clone().unwrap_or_else(|| "⏎".to_string())).collect()
}

/// The text of every cell of the workbook's first sheet.
fn first_sheet(workbook: Vec<u8>) -> Vec<Vec<String>> {
    let sheets = read_workbook(&workbook).unwrap();
    sheets[0].rows.iter().map(|row| row.iter().map(said).collect()).collect()
}

fn stored(document: &heracles_core::doc::Document) -> Value {
    let value: Value = serde_json::from_str(&document.to_json()).unwrap();
    value["content"].clone()
}

#[test]
fn cells_come_in_by_their_references() {
    let sheet = data(&[
        r#"<row r="2"><c r="B2"><v>1</v></c><c r="D2"><v>2</v></c></row>"#,
        r#"<row r="4"><c r="C4"><v>3</v></c></row>"#,
    ]);
    // The table starts at the first used cell and ends at the last.
    assert_eq!(first_sheet(Xlsx::new().sheet("S", &sheet).build()), [["1", "", "2"], ["", "", ""], ["", "3", ""]]);
}

#[test]
fn cells_without_references_follow_one_another() {
    let sheet = data(&["<row><c><v>1</v></c><c><v>2</v></c></row>", "<row><c><v>3</v></c></row>"]);
    assert_eq!(first_sheet(Xlsx::new().sheet("S", &sheet).build()), [["1", "2"], ["3", ""]]);
}

#[test]
fn a_column_past_z_is_found() {
    let sheet = data(&[r#"<row r="1"><c r="Z1"><v>1</v></c><c r="AB1"><v>2</v></c></row>"#]);
    assert_eq!(first_sheet(Xlsx::new().sheet("S", &sheet).build()), [["1", "", "2"]]);
}

#[test]
fn shared_inline_and_formula_strings() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1" t="s"><v>1</v></c><c r="B1" t="inlineStr"><is><t>inline</t></is></c><c r="C1" t="str"><f>A1&amp;"!"</f><v>made</v></c></row>"#,
        r#"<row r="2"><c r="A2" t="s"><v>0</v></c><c r="B2" t="inlineStr"><is><r><t>two </t></r><r><t>runs</t></r></is></c></row>"#,
    ]);
    let workbook = Xlsx::new().sheet("S", &sheet).shared(&["zero & <one>", "one\ntwo"]).build();
    let rows = first_sheet(workbook);
    assert_eq!(rows[0], ["one⏎two", "inline", "made"]);
    assert_eq!(rows[1], ["zero & <one>", "two runs", ""]);
}

#[test]
fn a_shared_string_of_several_runs_is_read_whole_and_its_reading_aid_left_out() {
    let sheet = data(&[r#"<row r="1"><c r="A1" t="s"><v>0</v></c></row>"#]);
    let shared = r#"<?xml version="1.0"?><sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
        <si><r><rPr><b/></rPr><t>bold</t></r><r><t xml:space="preserve"> plain</t></r><rPh sb="0" eb="1"><t>ボールド</t></rPh></si></sst>"#;
    let workbook = Xlsx::new().sheet("S", &sheet).part("xl/sharedStrings.xml", shared.as_bytes()).build();
    assert_eq!(first_sheet(workbook), [["bold plain"]]);
}

#[test]
fn a_number_is_shown_as_its_format_says() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1" s="1"><v>0.075</v></c><c r="B1" s="2"><v>46368</v></c><c r="C1" s="3"><v>1234.5</v></c><c r="D1"><v>0.1</v></c><c r="E1" s="0"><v>2.50</v></c></row>"#,
    ]);
    let workbook = Xlsx::new().sheet("S", &sheet).formats(&[(164, "yyyy-mm-dd")], &[0, 10, 164, 4]).build();
    assert_eq!(first_sheet(workbook), [["7.50%", "2026-12-12", "1,234.50", "0.1", "2.5"]]);
}

#[test]
fn a_formula_comes_in_as_its_last_result() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1"><f>SUM(B1:C1)</f><v>3</v></c><c r="B1"><f>NOW()</f></c><c r="C1"><v>1</v></c></row>"#,
    ]);
    let rows = first_sheet(Xlsx::new().sheet("S", &sheet).build());
    assert_eq!(rows, [["3", "", "1"]]);
    assert!(!format!("{rows:?}").contains("SUM"));
}

#[test]
fn numbers_are_right_booleans_centred_text_left() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1"><v>5</v></c><c r="B1" t="b"><v>1</v></c><c r="C1" t="b"><v>0</v></c><c r="D1" t="e"><v>#DIV/0!</v></c><c r="E1" t="str"><v>text</v></c><c r="F1" t="d"><v>2026-12-12</v></c></row>"#,
    ]);
    let sheets = read_workbook(&Xlsx::new().sheet("S", &sheet).build()).unwrap();
    let row = &sheets[0].rows[0];
    assert_eq!(row.iter().map(said).collect::<Vec<_>>(), ["5", "TRUE", "FALSE", "#DIV/0!", "text", "2026-12-12"]);
    assert_eq!(
        row.iter().map(|cell| cell.align).collect::<Vec<_>>(),
        [Some(Align::Right), Some(Align::Center), Some(Align::Center), Some(Align::Center), None, Some(Align::Right)]
    );
}

#[test]
fn the_first_row_is_a_header_row() {
    let sheet = data(&[&numbers(1, &[1.0, 2.0]), &numbers(2, &[3.0, 4.0])]);
    let sheets = read_workbook(&Xlsx::new().sheet("S", &sheet).build()).unwrap();
    assert!(sheets[0].rows[0].iter().all(|cell| cell.header));
    assert!(sheets[0].rows[1].iter().all(|cell| !cell.header));
}

#[test]
fn a_merged_cell_keeps_its_value_in_the_first_cell() {
    let sheet = format!(
        "{}{}",
        data(&[r#"<row r="1"><c r="A1" t="str"><v>wide</v></c><c r="B1"/><c r="C1"><v>1</v></c></row>"#, &numbers(2, &[2.0, 3.0, 4.0])]),
        r#"<mergeCells count="1"><mergeCell ref="A1:B1"/></mergeCells>"#
    );
    assert_eq!(first_sheet(Xlsx::new().sheet("S", &sheet).build()), [["wide", "", "1"], ["2", "3", "4"]]);
}

#[test]
fn hidden_and_empty_sheets_are_left_out_and_hidden_rows_come_in() {
    let shown = data(&[&numbers(1, &[1.0]), r#"<row r="2" hidden="1"><c r="A2"><v>2</v></c></row>"#]);
    let workbook = Xlsx::new()
        .hidden_sheet("Secret", &data(&[&numbers(1, &[9.0])]))
        .sheet("Empty", "<sheetData/>")
        .sheet("Blank cells", &data(&[r#"<row r="1"><c r="A1"/><c r="B1" t="str"><v></v></c></row>"#]))
        .sheet("Shown", &shown)
        .build();
    let sheets = read_workbook(&workbook).unwrap();
    assert_eq!(sheets.iter().map(|sheet| sheet.name.as_str()).collect::<Vec<_>>(), ["Shown"]);
    assert_eq!(sheets[0].rows.len(), 2);
}

#[test]
fn a_cells_link_is_a_link_on_its_text() {
    let sheet = format!(
        "{}{}",
        data(&[r#"<row r="1"><c r="A1" t="str"><v>site</v></c><c r="B1" t="str"><v>bad</v></c><c r="C1" t="str"><v>inside</v></c></row>"#]),
        r#"<hyperlinks><hyperlink ref="A1" r:id="rId1"/><hyperlink ref="B1" r:id="rId2"/><hyperlink ref="C1" location="Sheet2!A1"/></hyperlinks>"#
    );
    let rels = r#"<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
        <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink" Target="https://example.com/a" TargetMode="External"/>
        <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink" Target="javascript:alert(1)" TargetMode="External"/>
        </Relationships>"#;
    let workbook = Xlsx::new().sheet("S", &sheet).part("xl/worksheets/_rels/sheet1.xml.rels", rels.as_bytes()).build();
    let sheets = read_workbook(&workbook).unwrap();
    let row = &sheets[0].rows[0];
    assert_eq!(row[0].content[0].marks[0].kind, "link");
    assert_eq!(row[0].content[0].marks[0].attrs["href"], json!("https://example.com/a"));
    assert!(row[1].content[0].marks.is_empty(), "only a web or a mail address is kept");
    assert!(row[2].content[0].marks.is_empty(), "a place in the workbook is no link in a page");
}

#[test]
fn a_workbook_with_one_sheet_gets_no_heading_and_one_with_two_gets_one_each() {
    let sheet = data(&[&numbers(1, &[1.0, 2.0]), &numbers(2, &[3.0, 4.0])]);
    let one = xlsx_pages(&Xlsx::new().sheet("Only", &sheet).build()).unwrap();
    assert!(one.children.is_empty());
    let blocks = stored(&one.document);
    assert_eq!(blocks.as_array().unwrap().len(), 1);
    assert_eq!(blocks[0]["type"], json!("table"));
    assert_eq!(blocks[0]["content"][0]["content"][0]["type"], json!("tableHeader"));
    assert_eq!(blocks[0]["content"][1]["content"][0]["attrs"], json!({"align": "right"}));

    let two = xlsx_pages(&Xlsx::new().sheet("First", &sheet).sheet("Second & last", &sheet).build()).unwrap();
    assert!(two.children.is_empty());
    let blocks = stored(&two.document);
    let kinds: Vec<&str> = blocks.as_array().unwrap().iter().map(|block| block["type"].as_str().unwrap()).collect();
    assert_eq!(kinds, ["heading", "table", "heading", "table"]);
    assert_eq!(blocks[0]["attrs"]["level"], json!(2));
    assert_eq!(blocks[0]["content"][0]["text"], json!("First"));
    assert_eq!(blocks[2]["content"][0]["text"], json!("Second & last"));
}

#[test]
fn sheets_past_a_pages_allowance_become_pages_of_their_own() {
    let rows: Vec<String> = (1..=3_000).map(|row| numbers(row, &[1.0, 2.0])).collect();
    let sheet = data(&rows.iter().map(String::as_str).collect::<Vec<_>>());
    let pages = xlsx_pages(&Xlsx::new().sheet("First", &sheet).sheet("Second", &sheet).build()).unwrap();

    assert_eq!(stored(&pages.document), json!([{"type": "paragraph"}]), "the page named for the file is empty");
    assert_eq!(pages.children.iter().map(|(name, _)| name.as_str()).collect::<Vec<_>>(), ["First", "Second"]);
    for (_, document) in &pages.children {
        let blocks = stored(document);
        assert_eq!(blocks.as_array().unwrap().len(), 1, "each has a page's whole allowance, so nothing is cut");
        assert_eq!(blocks[0]["content"].as_array().unwrap().len(), 3_000);
    }
}

#[test]
fn one_sheet_past_the_allowance_is_cut_and_says_so() {
    let rows: Vec<String> = (1..=5_002).map(|row| numbers(row, &[1.0, 2.0])).collect();
    let sheet = data(&rows.iter().map(String::as_str).collect::<Vec<_>>());
    let pages = xlsx_pages(&Xlsx::new().sheet("Long", &sheet).build()).unwrap();
    let blocks = stored(&pages.document);
    assert_eq!(blocks[0]["content"].as_array().unwrap().len(), 5_000);
    assert_eq!(
        blocks[1]["content"][0]["text"],
        json!("Rows 5,001 to 5,002 of the sheet were left out. A page holds 10,000 cells of tables.")
    );
}

#[test]
fn a_sheet_wider_than_a_table_says_which_columns_were_left_out() {
    let sheet = data(&[r#"<row r="1"><c r="A1"><v>1</v></c><c r="BH1"><v>2</v></c></row>"#, &numbers(2, &[3.0])]);
    let pages = xlsx_pages(&Xlsx::new().sheet("Wide", &sheet).build()).unwrap();
    let blocks = stored(&pages.document);
    assert_eq!(blocks[0]["content"][0]["content"].as_array().unwrap().len(), 50);
    assert_eq!(blocks[1]["content"][0]["text"], json!("Columns 51 to 60 of the sheet were left out. A table holds 50 columns."));
}

#[test]
fn a_cell_at_the_far_corner_of_a_sheet_does_not_fill_memory() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1"><v>1</v></c></row>"#,
        r#"<row r="1048576"><c r="XFD1048576"><v>2</v></c></row>"#,
    ]);
    let started = std::time::Instant::now();
    let sheets = read_workbook(&Xlsx::new().sheet("Far", &sheet).build()).unwrap();
    assert_eq!(sheets[0].total_rows, 1_048_576);
    assert!(sheets[0].rows.len() <= 10_000);
    assert!(started.elapsed().as_secs() < 5);
}

#[test]
fn an_index_that_points_nowhere_is_an_empty_cell() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1" t="s"><v>99</v></c><c r="B1" s="99"><v>5</v></c><c r="C1" t="s"><v>x</v></c><c r="D1"><v>six</v></c></row>"#,
    ]);
    // No shared strings and no styles at all. A1 and C1 name strings that
    // are not there, so they are empty, and the table starts at B1.
    assert_eq!(first_sheet(Xlsx::new().sheet("S", &sheet).build()), [["5", "", "six"]]);
}

#[test]
fn what_is_not_a_workbook_is_refused() {
    let not_a_workbook = ReadError::NotThisKind("an Excel workbook");
    assert_eq!(read_workbook(b"just some text").unwrap_err(), not_a_workbook);
    assert_eq!(read_workbook(&zip(&[("word/document.xml", b"<w/>")])).unwrap_err(), not_a_workbook);
    // An Excel file with a password on it is not a zip: it starts as the old binary files do.
    let protected = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    assert_eq!(read_workbook(&protected).unwrap_err(), not_a_workbook);
    assert_eq!(xlsx_pages(b"").unwrap_err(), not_a_workbook);
}

#[test]
fn a_date_in_the_1904_system() {
    let sheet = data(&[r#"<row r="1"><c r="A1" s="1"><v>44906</v></c></row>"#]);
    let workbook = Xlsx::new().sheet("S", &sheet).formats(&[(164, "yyyy-mm-dd")], &[0, 164]).date1904().build();
    assert_eq!(first_sheet(workbook), [["2026-12-12"]]);
}

#[test]
fn xml_with_a_document_type_is_refused() {
    let sheet = r#"<?xml version="1.0"?><!DOCTYPE worksheet [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;">]>
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="str"><v>&b;</v></c></row></sheetData></worksheet>"#;
    let workbook = Xlsx::new().sheet("S", "<sheetData/>").part("xl/worksheets/sheet1.xml", sheet.as_bytes()).build();
    assert!(matches!(read_workbook(&workbook), Err(ReadError::Damaged(_))));
}

#[test]
fn a_sheet_named_by_a_path_from_the_root_or_through_dots_is_found() {
    let sheet = data(&[&numbers(1, &[7.0])]);
    for target in ["/xl/worksheets/sheet1.xml", "../xl/worksheets/./sheet1.xml"] {
        let rels = format!(
            r#"<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="{target}"/></Relationships>"#
        );
        let workbook = Xlsx::new().sheet("S", &sheet).part("xl/_rels/workbook.xml.rels", rels.as_bytes()).build();
        assert_eq!(first_sheet(workbook), [["7"]], "{target}");
    }
}

// ─── What the final review found ────────────────────────────────────────────

/// The bytes of text a sheet's kept cells hold.
fn kept_text(sheet: &heracles_core::formats::xlsx::Sheet) -> usize {
    sheet.rows.iter().flatten().flat_map(|cell| &cell.content).filter_map(|node| node.text.as_ref()).map(String::len).sum()
}

#[test]
fn a_string_shared_by_many_cells_does_not_multiply() {
    // One string of 200,000 characters, named by sixty cells of one row,
    // and again by every cell of two thousand rows under it.
    let long = "x".repeat(200_000);
    let wide: String = (0..60).map(|_| r#"<c t="s"><v>0</v></c>"#).collect();
    let tall: String = (0..2_000).map(|_| r#"<row><c t="s"><v>0</v></c><c t="s"><v>0</v></c></row>"#).collect();
    let sheet = format!("<sheetData><row>{wide}</row>{tall}</sheetData>");
    let workbook = Xlsx::new().sheet("S", &sheet).shared(&[&long]).build();

    let sheets = read_workbook(&workbook).unwrap();
    assert_eq!(sheets[0].total_rows, 2_001);
    assert!(kept_text(&sheets[0]) <= 4 * 1024 * 1024, "{} bytes kept", kept_text(&sheets[0]));
    let longest = sheets[0].rows.iter().flatten().map(|cell| said(cell).chars().count()).max().unwrap_or(0);
    assert_eq!(longest, 32_767, "a cell holds no more than Excel lets one hold");

    let pages = xlsx_pages(&workbook).unwrap();
    assert_eq!(
        stored(&pages.document),
        json!([{"type": "paragraph", "content": [{"type": "text", "text":
            "Columns 51 to 60 of the sheet were left out. A table holds 50 columns."}]},
            {"type": "paragraph", "content": [{"type": "text", "text":
            "Rows 1 to 2,001 of the sheet were left out. A page's tables hold 1 MB of text."}]}])
    );
}

#[test]
fn a_format_longer_than_excel_allows_is_not_followed() {
    let code = format!("\"{}\"0.00", "a".repeat(300));
    let sheet = data(&[r#"<row r="1"><c r="A1" s="1"><v>1.5</v></c></row>"#]);
    let workbook = Xlsx::new().sheet("S", &sheet).formats(&[(164, &code)], &[0, 164]).build();
    assert_eq!(first_sheet(workbook), [["1.5"]]);
}

#[test]
fn a_character_excel_wrote_as_its_number_is_read_as_the_character() {
    // Excel writes a carriage return in a string as `_x000D_`, and an
    // underscore that would be read as the start of one as `_x005F_`.
    let sheet = data(&[
        r#"<row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="inlineStr"><is><t>x_x0041_y</t></is></c><c r="D1" t="s"><v>2</v></c></row>"#,
    ]);
    let workbook = Xlsx::new().sheet("S", &sheet).shared(&["one_x000D_\ntwo", "a_x005F_x0041_b", "not_one _x12_ _xZZZZ_"]).build();
    assert_eq!(first_sheet(workbook), [["one⏎two", "a_x0041_b", "xAy", "not_one _x12_ _xZZZZ_"]]);
}

#[test]
fn a_row_or_a_cell_numbered_past_all_reason_is_not_trusted() {
    let sheet = data(&[
        r#"<row r="1"><c r="A1"><v>1</v></c></row>"#,
        r#"<row r="18446744073709551615"><c r="A18446744073709551615"><v>2</v></c></row>"#,
        r#"<row><c><v>3</v></c></row>"#,
        r#"<row r="0"><c r="ZZZZ0"><v>4</v></c><c><v>5</v></c></row>"#,
    ]);
    // Whatever it makes of them, it does not crash, and keeps no more than a page.
    if let Ok(sheets) = read_workbook(&Xlsx::new().sheet("S", &sheet).build()) {
        assert!(sheets.iter().all(|sheet| sheet.rows.len() <= 10_000));
    }
}
