//! A PDF's text as the document the library keeps, and the pages a person
//! can ask to have made from it.

use heracles_core::doc::{Document, Node};
use heracles_core::formats::pdf::{
    LINE_COST, MADE_PAGE_BLOCKS, MADE_PAGE_TEXT, MAX_PAGE_PARAGRAPHS, MAX_PDF_PAGE_TEXT, MAX_PDF_TEXT, PARAGRAPH_COST,
    PDF_PAGE_ATTR, made_pages, made_pages_within, pdf_text_document,
};

fn pages(texts: &[&str]) -> Vec<String> {
    texts.iter().map(|text| text.to_string()).collect()
}

fn document(texts: &[&str]) -> Document {
    pdf_text_document(&pages(texts)).expect("the pages have text")
}

/// The top-level blocks, each as its kind and, for a paragraph, its lines.
fn shape(document: &Document) -> Vec<String> {
    document.root.content.iter().map(block).collect()
}

fn block(node: &Node) -> String {
    if node.kind != "paragraph" {
        return node.kind.clone();
    }
    let mut lines = vec![String::new()];
    for inline in &node.content {
        match &inline.text {
            Some(text) => lines.last_mut().unwrap().push_str(text),
            None => lines.push(String::new()),
        }
    }
    lines.join("|")
}

fn page_number(node: &Node) -> Option<u64> {
    node.attrs.get(PDF_PAGE_ATTR).and_then(|page| page.as_u64())
}

fn page_numbers(document: &Document) -> Vec<Option<u64>> {
    document.root.content.iter().map(page_number).collect()
}

fn text_bytes(document: &Document) -> usize {
    fn count(node: &Node) -> usize {
        node.text.as_ref().map_or(0, String::len) + node.content.iter().map(count).sum::<usize>()
    }
    count(&document.root)
}

#[test]
fn a_pages_lines_are_one_paragraph() {
    let document = document(&["Ferry times\nMorning 07:40\nMidday 12:15"]);
    assert_eq!(shape(&document), ["Ferry times|Morning 07:40|Midday 12:15"]);
    let kinds: Vec<&str> = document.root.content[0].content.iter().map(|node| node.kind.as_str()).collect();
    assert_eq!(kinds, ["text", "hardBreak", "text", "hardBreak", "text"]);
    assert_eq!(page_numbers(&document), [Some(1)]);
}

#[test]
fn an_empty_line_starts_a_new_paragraph() {
    let document = document(&["a\n\n\nb"]);
    assert_eq!(shape(&document), ["a", "b"]);
    assert_eq!(page_numbers(&document), [Some(1), None]);
}

#[test]
fn a_divider_comes_before_each_page_after_the_first() {
    let document = document(&["one", "", "three"]);
    assert_eq!(shape(&document), ["one", "horizontalRule", "three"]);
    // A page without text adds nothing, and the page after it keeps its number.
    assert_eq!(page_numbers(&document), [Some(1), None, Some(3)]);
}

#[test]
fn nothing_is_added_that_the_pdf_does_not_say() {
    let text = document(&["one", "two"]).plain_text();
    let words: Vec<&str> = text.split_whitespace().collect();
    assert_eq!(words, ["one", "two"]);
}

#[test]
fn a_pdf_with_no_text_has_no_document() {
    assert_eq!(pdf_text_document(&[]), None);
    assert_eq!(pdf_text_document(&pages(&["", " \n\t", "\u{c}"])), None);
}

#[test]
fn line_ends_and_control_characters_are_cleaned() {
    let document = document(&["a  \r\nb\rc\u{0}d\u{c}e\u{7f}"]);
    assert_eq!(shape(&document), ["a|b|cde"]);
}

/// What a block of the kept document costs to keep: its letters, and a
/// charge for each line and for the paragraph itself.
fn weight(block: &Node) -> usize {
    if block.kind != "paragraph" {
        return 0;
    }
    let lines = block.content.iter().filter(|node| node.text.is_some()).count();
    let letters: usize = block.content.iter().filter_map(|node| node.text.as_ref()).map(String::len).sum();
    PARAGRAPH_COST + lines * LINE_COST + letters
}

#[test]
fn one_page_keeps_no_more_than_its_allowance() {
    // Two bytes a letter, so that a cut by bytes would fall inside one.
    let line = "é".repeat(499);
    let page = vec![line.as_str(); 2_100].join("\n");
    assert!(page.len() > 2 * 1024 * 1024);
    let document = document(&[&page, "after"]);
    let kept = weight(&document.root.content[0]);
    assert!(kept <= MAX_PDF_PAGE_TEXT, "{kept}");
    assert!(kept > MAX_PDF_PAGE_TEXT - 2_200, "and it is filled: {kept}");
    // The page after it is still read.
    assert_eq!(shape(&document).last().map(String::as_str), Some("after"));
}

#[test]
fn the_whole_keeps_no_more_than_its_allowance() {
    let page = vec!["x".repeat(99); 2_000].join("\n");
    assert!(page.len() >= 200_000 - 1);
    let texts = vec![page.as_str(); 100];
    let document = document(&texts);
    let kept: usize = document.root.content.iter().map(weight).sum();
    assert!(kept <= MAX_PDF_TEXT, "{kept}");
    let last = page_numbers(&document).into_iter().flatten().max().unwrap();
    assert!(last < 100, "pages past the allowance are not there, and the last kept was {last}");
    assert!(last >= 60, "{last}");
}

// What a PDF's text costs to keep is its lines and paragraphs as well as
// its letters. A file of a few kilobytes can say that one glyph is a
// letter and two line ends, a hundred thousand times to a page.

#[test]
fn text_that_is_mostly_line_ends_is_bounded_by_what_it_costs_to_keep() {
    let page = "a\n\n".repeat(200_000);
    let one = document(&[&page]);
    let stored = one.to_json().len();
    assert!(stored <= MAX_PDF_PAGE_TEXT * 5 / 4, "one page is kept as {stored} bytes");
    let paragraphs = one.root.content.iter().filter(|block| block.kind == "paragraph").count();
    assert!(paragraphs <= MAX_PAGE_PARAGRAPHS, "{paragraphs}");
    assert!(paragraphs > 1);

    let pages = vec![page.as_str(); 100];
    let whole = document(&pages);
    let stored = whole.to_json().len();
    assert!(stored <= MAX_PDF_TEXT * 5 / 4, "the whole is kept as {stored} bytes");
}

#[test]
fn many_short_lines_cost_what_they_take_to_keep() {
    let page = "abcdef\n".repeat(100_000);
    let document = document(&[&page]);
    let stored = document.to_json().len();
    assert!(stored <= MAX_PDF_PAGE_TEXT * 5 / 4, "{stored}");
    assert!(weight(&document.root.content[0]) <= MAX_PDF_PAGE_TEXT);
    // A page of ordinary lines is kept whole.
    let ordinary = vec!["the ferry sails at nine from the harbour"; 60].join("\n");
    assert_eq!(text_bytes(&self::document(&[&ordinary])), ordinary.len() - 59);
}

#[test]
fn a_page_with_more_paragraphs_than_it_may_have_keeps_its_words() {
    // A hundred and fifty paragraphs of one word: the last fifty-one are
    // lines of the hundredth paragraph, and no word is lost.
    let page = (1..=150).map(|number| format!("word{number}")).collect::<Vec<_>>().join("\n\n");
    let document = document(&[&page]);
    assert_eq!(document.root.content.len(), MAX_PAGE_PARAGRAPHS);
    let text = document.plain_text();
    assert!(text.contains("word1") && text.contains("word100") && text.contains("word150"), "{text}");
}

#[test]
fn a_made_page_holds_no_more_blocks_than_it_may() {
    // Three paragraphs to a page of the PDF, and the divider before it.
    let texts = vec!["a\n\nb\n\nc"; 300];
    let made = made_pages(&document(&texts));
    assert!(made.children.len() > 2);
    for (name, child) in &made.children {
        assert!(child.root.content.len() <= MADE_PAGE_BLOCKS, "{name} has {} blocks", child.root.content.len());
    }
    let total: usize = made.children.iter().map(|(_, child)| child.plain_text().split_whitespace().count()).sum();
    assert_eq!(total, 900, "and every word is in one of them");
}

#[test]
fn a_made_page_is_bounded_as_stored_whatever_the_shape_of_its_lines() {
    // Short lines: an index, a listing, a table. Many of them to a megabyte.
    let page = "abcdef\n".repeat(4_000);
    let texts = vec![page.as_str(); 120];
    let made = made_pages(&document(&texts));
    assert!(made.children.len() > 2, "{}", made.children.len());
    for (name, child) in &made.children {
        let stored = child.to_json().len();
        assert!(stored <= MADE_PAGE_TEXT * 5 / 4, "{name} is kept as {stored} bytes");
    }
}

#[test]
fn a_small_pdf_makes_one_page() {
    let made = made_pages(&document(&["one\nuno", "two", "three"]));
    assert!(made.children.is_empty());
    assert_eq!(shape(&made.document), ["one|uno", "horizontalRule", "two", "horizontalRule", "three"]);
    assert!(page_numbers(&made.document).iter().all(Option::is_none), "the page numbers stay with the PDF");
}

#[test]
fn a_pdf_past_the_limit_makes_a_page_for_each_run_of_pages() {
    let made = made_pages_within(&document(&["1", "2", "", "4", "5", "6"]), usize::MAX, 2, usize::MAX);
    assert_eq!(made.document, Document::empty());
    let names: Vec<&str> = made.children.iter().map(|(name, _)| name.as_str()).collect();
    assert_eq!(names, ["Pages 1 to 2", "Pages 4 to 5", "Page 6"]);
    let shapes: Vec<Vec<String>> = made.children.iter().map(|(_, document)| shape(document)).collect();
    assert_eq!(shapes[0], ["1", "horizontalRule", "2"]);
    assert_eq!(shapes[1], ["4", "horizontalRule", "5"], "no page begins with a divider");
    assert_eq!(shapes[2], ["6"]);
    for (_, document) in &made.children {
        assert!(page_numbers(document).iter().all(Option::is_none));
    }
}

#[test]
fn a_run_is_cut_by_text_as_well_as_by_count() {
    let page = "y".repeat(400);
    // Each page costs its 400 letters, a line and a paragraph: 560.
    let made = made_pages_within(&document(&[&page, &page, &page, &page]), 1_200, 200, usize::MAX);
    let names: Vec<&str> = made.children.iter().map(|(name, _)| name.as_str()).collect();
    assert_eq!(names, ["Pages 1 to 2", "Pages 3 to 4"]);
}

#[test]
fn a_page_with_more_text_than_a_run_holds_is_a_run_by_itself() {
    let big = "z".repeat(5_000);
    let made = made_pages_within(&document(&["a", &big, "c"]), 1_000, 200, usize::MAX);
    let names: Vec<&str> = made.children.iter().map(|(name, _)| name.as_str()).collect();
    assert_eq!(names, ["Page 1", "Page 2", "Page 3"]);
}

#[test]
fn a_page_number_past_a_thousand_has_its_comma() {
    let mut texts = vec![""; 1_000];
    texts.extend(["a", "b"]);
    let made = made_pages_within(&document(&texts), usize::MAX, 1, usize::MAX);
    let names: Vec<&str> = made.children.iter().map(|(name, _)| name.as_str()).collect();
    assert_eq!(names, ["Page 1,001", "Page 1,002"]);
    let made = made_pages_within(&document(&[&texts[..], &["c"]].concat()), usize::MAX, 2, usize::MAX);
    assert_eq!(made.children[0].0, "Pages 1,001 to 1,002");
}
