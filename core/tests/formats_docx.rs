//! Word documents: what comes in from one, and what is left out.

mod support;

use heracles_core::formats::ReadError;
use heracles_core::formats::docx::docx_to_doc;
use serde_json::{Value, json};
use support::office::{Docx, zip};

const LINK_REL: &str = "noopener noreferrer nofollow";

/// The document's blocks, with every picture kept under a made-up address.
fn blocks(docx: Docx) -> Value {
    let mut kept = 0;
    let document = docx_to_doc(&docx.build(), &mut |_, _| {
        kept += 1;
        Some(format!("heracles-image://local/{kept}"))
    })
    .unwrap();
    let stored: Value = serde_json::from_str(&document.to_json()).unwrap();
    stored["content"].clone()
}

fn kinds(blocks: &Value) -> Vec<&str> {
    blocks.as_array().unwrap().iter().map(|block| block["type"].as_str().unwrap()).collect()
}

/// A run of plain text.
fn r(text: &str) -> String {
    format!(r#"<w:r><w:t xml:space="preserve">{text}</w:t></w:r>"#)
}

/// A run of text with these run properties.
fn rp(properties: &str, text: &str) -> String {
    format!(r#"<w:r><w:rPr>{properties}</w:rPr><w:t xml:space="preserve">{text}</w:t></w:r>"#)
}

fn p(runs: &str) -> String {
    format!("<w:p>{runs}</w:p>")
}

/// A paragraph in a named style.
fn styled(style: &str, runs: &str) -> String {
    format!(r#"<w:p><w:pPr><w:pStyle w:val="{style}"/></w:pPr>{runs}</w:p>"#)
}

/// A paragraph that is an item of a list.
fn item(list: u32, level: u32, text: &str) -> String {
    format!(
        r#"<w:p><w:pPr><w:numPr><w:ilvl w:val="{level}"/><w:numId w:val="{list}"/></w:numPr></w:pPr>{}</w:p>"#,
        r(text)
    )
}

fn text(text: &str) -> Value {
    json!({"type": "paragraph", "content": [{"type": "text", "text": text}]})
}

fn marked(text: &str, marks: &[&str]) -> Value {
    let marks: Vec<Value> = marks.iter().map(|mark| json!({"type": mark})).collect();
    json!({"type": "text", "text": text, "marks": marks})
}

const STYLES: &str = r#"
    <w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/></w:style>
    <w:style w:type="paragraph" w:styleId="Title"><w:name w:val="Title"/><w:basedOn w:val="Normal"/></w:style>
    <w:style w:type="paragraph" w:styleId="H1"><w:name w:val="heading 1"/><w:basedOn w:val="Normal"/><w:rPr><w:b/></w:rPr></w:style>
    <w:style w:type="paragraph" w:styleId="H2"><w:name w:val="Heading 2"/><w:basedOn w:val="H1"/></w:style>
    <w:style w:type="paragraph" w:styleId="berschrift6"><w:name w:val="heading 6"/></w:style>
    <w:style w:type="paragraph" w:styleId="Loud"><w:name w:val="Loud"/><w:basedOn w:val="Normal"/><w:rPr><w:b/><w:i/></w:rPr></w:style>
    <w:style w:type="paragraph" w:styleId="Outlined"><w:name w:val="Chapter"/><w:pPr><w:outlineLvl w:val="2"/></w:pPr></w:style>
    <w:style w:type="paragraph" w:styleId="ListBullet"><w:name w:val="List Bullet"/><w:pPr><w:numPr><w:numId w:val="1"/></w:numPr></w:pPr></w:style>
    <w:style w:type="character" w:styleId="Strong"><w:name w:val="Strong"/><w:rPr><w:b/></w:rPr></w:style>
    <w:style w:type="character" w:styleId="Stronger"><w:name w:val="Stronger"/><w:basedOn w:val="Strong"/><w:rPr><w:u w:val="single"/></w:rPr></w:style>
"#;

const NUMBERING: &str = r#"
    <w:abstractNum w:abstractNumId="0">
        <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="bullet"/></w:lvl>
        <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="bullet"/></w:lvl>
    </w:abstractNum>
    <w:abstractNum w:abstractNumId="1">
        <w:lvl w:ilvl="0"><w:start w:val="3"/><w:numFmt w:val="decimal"/></w:lvl>
        <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="lowerLetter"/></w:lvl>
    </w:abstractNum>
    <w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>
    <w:num w:numId="2"><w:abstractNumId w:val="1"/></w:num>
"#;

const PNG: &[u8] = b"\x89PNG\r\n\x1a\nnot really a picture";

/// A picture placed in the text, as Word writes one.
fn drawing(relation: &str, attribute: &str, described: &str) -> String {
    format!(
        r#"<w:r><w:drawing><wp:inline><wp:docPr id="1" name="Picture 1" descr="{described}"/><a:graphic><a:graphicData><pic:pic><pic:blipFill><a:blip r:{attribute}="{relation}"/></pic:blipFill></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>"#
    )
}

fn table(rows: &[&str]) -> String {
    format!("<w:tbl><w:tblPr/>{}</w:tbl>", rows.concat())
}

fn row(cells: &[&str]) -> String {
    format!("<w:tr>{}</w:tr>", cells.concat())
}

fn cell(content: &str) -> String {
    format!("<w:tc>{content}</w:tc>")
}

/// The text of each cell of a table, row by row.
fn cells(table: &Value) -> Vec<Vec<String>> {
    assert_eq!(table["type"], json!("table"), "{table}");
    let said = |cell: &Value| {
        let inline = cell["content"][0]["content"].as_array().cloned().unwrap_or_default();
        inline.iter().map(|node| node["text"].as_str().unwrap_or("⏎")).collect::<String>()
    };
    table["content"]
        .as_array()
        .unwrap()
        .iter()
        .map(|row| row["content"].as_array().unwrap().iter().map(said).collect())
        .collect()
}

#[test]
fn paragraphs_and_headings_by_style_name() {
    let body = [
        styled("Title", &r("The title")),
        styled("H1", &r("One")),
        styled("H2", &r("Two")),
        styled("berschrift6", &r("Six")),
        styled("Outlined", &r("By outline level")),
        styled("Normal", &r("Body")),
        p(&r("Plain")),
    ]
    .concat();
    let value = blocks(Docx::new(&body).styles(STYLES));
    let heading = |level: u32, text: &str| json!({"type": "heading", "attrs": {"level": level}, "content": [{"type": "text", "text": text}]});
    assert_eq!(
        value,
        json!([
            heading(1, "The title"),
            heading(1, "One"),
            heading(2, "Two"),
            heading(4, "Six"),
            heading(3, "By outline level"),
            text("Body"),
            text("Plain"),
        ])
    );
}

#[test]
fn marks_from_the_run_and_from_its_style() {
    let body = p(&[
        rp("<w:b/>", "bold"),
        rp(r#"<w:b w:val="0"/><w:i w:val="true"/>"#, "italic"),
        rp(r#"<w:u w:val="single"/>"#, "under"),
        rp(r#"<w:u w:val="none"/>"#, "plain"),
        rp("<w:strike/><w:dstrike/>", "struck"),
        rp(r#"<w:rStyle w:val="Stronger"/>"#, "styled"),
    ]
    .concat())
        + &styled("Loud", &[r("loud"), rp(r#"<w:b w:val="false"/>"#, "less")].concat());
    let value = blocks(Docx::new(&body).styles(STYLES));
    assert_eq!(
        value[0]["content"],
        json!([
            marked("bold", &["bold"]),
            marked("italic", &["italic"]),
            marked("under", &["underline"]),
            {"type": "text", "text": "plain"},
            marked("struck", &["strike"]),
            marked("styled", &["bold", "underline"]),
        ])
    );
    assert_eq!(value[1]["content"], json!([marked("loud", &["bold", "italic"]), marked("less", &["italic"])]));
}

#[test]
fn a_heading_takes_no_bold_from_its_style() {
    let value = blocks(Docx::new(&styled("H1", &[r("One "), rp("<w:i/>", "two")].concat())).styles(STYLES));
    assert_eq!(value[0]["content"], json!([{"type": "text", "text": "One "}, marked("two", &["italic"])]));
}

#[test]
fn a_link_to_the_web_is_a_link_and_one_into_the_document_keeps_its_text() {
    let link = |attributes: &str, text: &str| format!("<w:hyperlink {attributes}>{}</w:hyperlink>", r(text));
    let body = p(&[
        link(r#"r:id="rId5""#, "site"),
        r(" "),
        link(r#"w:anchor="Chapter2""#, "inside"),
        r(" "),
        link(r#"r:id="rId6""#, "bad"),
        r(" "),
        link(r#"r:id="rId7""#, "mail"),
    ]
    .concat());
    let docx = Docx::new(&body)
        .rel("rId5", "hyperlink", "https://example.com/a?b=1&c=2", true)
        .rel("rId6", "hyperlink", "javascript:alert(1)", true)
        .rel("rId7", "hyperlink", "mailto:a@example.com", true);
    let value = blocks(docx);
    let linked = |text: &str, href: &str| {
        json!({"type": "text", "text": text, "marks": [{"type": "link", "attrs": {
            "href": href, "target": "_blank", "rel": LINK_REL, "class": null}}]})
    };
    assert_eq!(
        value[0]["content"],
        json!([
            linked("site", "https://example.com/a?b=1&c=2"),
            {"type": "text", "text": " inside bad "},
            linked("mail", "mailto:a@example.com"),
        ])
    );
}

#[test]
fn a_field_that_is_a_link() {
    let simple = format!(r#"<w:fldSimple w:instr=' HYPERLINK "https://example.com/simple" '>{}</w:fldSimple>"#, r("simple"));
    let complex = [
        r#"<w:r><w:fldChar w:fldCharType="begin"/></w:r>"#.to_string(),
        r#"<w:r><w:instrText xml:space="preserve"> HYPERLINK "https://example.com/complex" \o "tip" </w:instrText></w:r>"#.to_string(),
        r#"<w:r><w:fldChar w:fldCharType="separate"/></w:r>"#.to_string(),
        r("complex"),
        r#"<w:r><w:fldChar w:fldCharType="end"/></w:r>"#.to_string(),
        r(" after"),
    ]
    .concat();
    let inside = format!(r#"<w:fldSimple w:instr=' HYPERLINK \l "Bookmark" '>{}</w:fldSimple>"#, r("anchor"));
    let value = blocks(Docx::new(&[p(&simple), p(&complex), p(&inside)].concat()));
    assert_eq!(value[0]["content"][0]["marks"][0]["attrs"]["href"], json!("https://example.com/simple"));
    assert_eq!(value[1]["content"][0]["text"], json!("complex"));
    assert_eq!(value[1]["content"][0]["marks"][0]["attrs"]["href"], json!("https://example.com/complex"));
    assert_eq!(value[1]["content"][1], json!({"type": "text", "text": " after"}));
    assert_eq!(value[2], text("anchor"));
}

#[test]
fn a_field_shows_what_it_last_showed() {
    let body = p(&[
        r("Page "),
        r#"<w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText> PAGE \* MERGEFORMAT </w:instrText></w:r><w:r><w:fldChar w:fldCharType="separate"/></w:r>"#.to_string(),
        r("7"),
        r#"<w:r><w:fldChar w:fldCharType="end"/></w:r>"#.to_string(),
    ]
    .concat());
    assert_eq!(blocks(Docx::new(&body)), json!([text("Page 7")]));
}

#[test]
fn lists_by_the_numbering_definitions() {
    let body = [
        item(1, 0, "bullet one"),
        item(1, 1, "nested"),
        item(1, 0, "bullet two"),
        item(2, 0, "third"),
        item(2, 1, "lettered"),
        item(2, 0, "fourth"),
        p(&r("after")),
    ]
    .concat();
    let value = blocks(Docx::new(&body).numbering(NUMBERING));
    let list_item = |text_of: &str, nested: Option<Value>| {
        let mut content = vec![text(text_of)];
        content.extend(nested);
        json!({"type": "listItem", "content": content})
    };
    assert_eq!(
        value,
        json!([
            {"type": "bulletList", "content": [
                list_item("bullet one", Some(json!({"type": "bulletList", "content": [list_item("nested", None)]}))),
                list_item("bullet two", None),
            ]},
            {"type": "orderedList", "attrs": {"start": 3}, "content": [
                list_item("third", Some(json!({"type": "orderedList", "attrs": {"start": 1}, "content": [list_item("lettered", None)]}))),
                list_item("fourth", None),
            ]},
            text("after"),
        ])
    );
}

#[test]
fn a_list_from_the_paragraphs_style() {
    let body = [styled("ListBullet", &r("one")), styled("ListBullet", &r("two"))].concat();
    let value = blocks(Docx::new(&body).styles(STYLES).numbering(NUMBERING));
    assert_eq!(kinds(&value), ["bulletList"]);
    assert_eq!(value[0]["content"].as_array().unwrap().len(), 2);
}

#[test]
fn a_list_that_names_no_definition_is_a_bullet_list_and_list_zero_is_no_list() {
    let value = blocks(Docx::new(&[item(9, 0, "orphan"), item(0, 0, "not a list")].concat()));
    assert_eq!(kinds(&value), ["bulletList", "paragraph"]);
}

#[test]
fn a_table_of_text_is_a_table() {
    let header = r#"<w:tr><w:trPr><w:tblHeader/></w:trPr><w:tc><w:p><w:r><w:t>Item</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Qty</w:t></w:r></w:p></w:tc><w:tc><w:p/></w:tc></w:tr>"#;
    let merged_across = format!(r#"<w:tc><w:tcPr><w:gridSpan w:val="2"/></w:tcPr>{}</w:tc>"#, p(&r("wide")));
    let merged_down = format!(r#"<w:tc><w:tcPr><w:vMerge w:val="restart"/></w:tcPr>{}</w:tc>"#, p(&r("tall")));
    let continued = r#"<w:tc><w:tcPr><w:vMerge/></w:tcPr><w:p/></w:tc>"#;
    let body = table(&[
        header,
        &row(&[&merged_across, &merged_down]),
        &row(&[&cell(&[p(&r("one")), p(&r("two"))].concat()), &cell(&p(&rp("<w:b/>", "b"))), continued]),
    ]);
    let value = blocks(Docx::new(&body));
    assert_eq!(kinds(&value), ["table"]);
    assert_eq!(cells(&value[0]), [["Item", "Qty", ""], ["wide", "", "tall"], ["one⏎two", "b", ""]]);
    let kind = |row: usize, column: usize| value[0]["content"][row]["content"][column]["type"].clone();
    assert_eq!(kind(0, 0), json!("tableHeader"));
    assert_eq!(kind(0, 2), json!("tableHeader"));
    assert_eq!(kind(1, 0), json!("tableCell"));
    assert_eq!(value[0]["content"][2]["content"][1]["content"][0]["content"][0], marked("b", &["bold"]));
}

#[test]
fn a_list_in_a_cell_becomes_lines_of_it() {
    let listed = cell(&[p(&r("Needs:")), item(1, 0, "tent"), item(1, 0, "lamp")].concat());
    let body = table(&[&row(&[&listed, &cell(&p(&r("b")))]), &row(&[&cell(&p(&r("c"))), &cell(&p(&r("d")))])]);
    let value = blocks(Docx::new(&body).numbering(NUMBERING));
    assert_eq!(cells(&value[0])[0][0], "Needs:⏎• tent⏎• lamp");
}

#[test]
fn a_table_holding_a_picture_or_a_table_is_read_as_its_contents() {
    let pictured = table(&[
        &row(&[&cell(&p(&r("logo"))), &cell(&p(&drawing("rId9", "embed", "Logo")))]),
        &row(&[&cell(&p(&r("name"))), &cell(&p(&r("address")))]),
    ]);
    let docx = Docx::new(&pictured).rel("rId9", "image", "media/image1.png", false).part("word/media/image1.png", PNG);
    assert_eq!(kinds(&blocks(docx)), ["paragraph", "image", "paragraph", "paragraph"]);

    let inner = table(&[&row(&[&cell(&p(&r("1"))), &cell(&p(&r("2")))]), &row(&[&cell(&p(&r("3"))), &cell(&p(&r("4")))])]);
    let outer = table(&[
        &row(&[&cell(&p(&r("menu"))), &cell(&[inner, p("")].concat())]),
        &row(&[&cell(&p(&r("foot"))), &cell(&p(&r("er")))]),
    ]);
    let value = blocks(Docx::new(&outer));
    assert_eq!(kinds(&value), ["paragraph", "table", "paragraph", "paragraph"]);
    assert_eq!(cells(&value[1]), [["1", "2"], ["3", "4"]]);
}

#[test]
fn a_picture_comes_into_the_image_store() {
    let body = p(&drawing("rId9", "embed", "A map of the bay"));
    let docx = Docx::new(&body).rel("rId9", "image", "media/image1.png", false).part("word/media/image1.png", PNG);
    let mut given: Vec<(Vec<u8>, String)> = Vec::new();
    let document = docx_to_doc(&docx.build(), &mut |bytes, mime| {
        given.push((bytes.to_vec(), mime.to_string()));
        Some("heracles-image://local/abc".to_string())
    })
    .unwrap();
    let stored: Value = serde_json::from_str(&document.to_json()).unwrap();

    assert_eq!(given, [(PNG.to_vec(), "image/png".to_string())]);
    assert_eq!(
        stored["content"],
        json!([{"type": "image", "attrs": {"src": "heracles-image://local/abc", "alt": "A map of the bay", "title": null}}])
    );
}

#[test]
fn a_picture_in_the_old_form_comes_in_too() {
    let body = p(r#"<w:r><w:pict><v:shape><v:imagedata r:id="rId9" o:title="" xmlns:o="urn:schemas-microsoft-com:office:office"/></v:shape></w:pict></w:r>"#);
    let docx = Docx::new(&body).rel("rId9", "image", "media/image1.jpeg", false).part("word/media/image1.jpeg", PNG);
    let value = blocks(docx);
    assert_eq!(kinds(&value), ["image"]);
    assert_eq!(value[0]["attrs"]["alt"], json!(null));
}

#[test]
fn a_picture_in_the_middle_of_a_paragraph_splits_it() {
    let body = p(&[r("before "), drawing("rId9", "embed", ""), r(" after")].concat());
    let docx = Docx::new(&body).rel("rId9", "image", "media/image1.png", false).part("word/media/image1.png", PNG);
    let value = blocks(docx);
    assert_eq!(kinds(&value), ["paragraph", "image", "paragraph"]);
    assert_eq!(value[0], text("before"));
    assert_eq!(value[2], text("after"));
}

#[test]
fn a_picture_the_file_only_points_to_is_left_out() {
    let body = [
        p(&[r("linked"), drawing("rId8", "link", "")].concat()),
        p(&[r("outside"), drawing("rId9", "embed", "")].concat()),
        p(&[r("missing"), drawing("rId7", "embed", "")].concat()),
        p(&[r("gone"), drawing("rId6", "embed", "")].concat()),
    ]
    .concat();
    let docx = Docx::new(&body)
        .rel("rId8", "image", "https://example.com/pixel.png", true)
        .rel("rId9", "image", "file:///etc/hosts.png", true)
        .rel("rId6", "image", "media/not-there.png", false);
    let mut asked = 0;
    let document = docx_to_doc(&docx.build(), &mut |_, _| {
        asked += 1;
        Some("x".to_string())
    })
    .unwrap();
    let stored: Value = serde_json::from_str(&document.to_json()).unwrap();

    assert_eq!(asked, 0);
    assert_eq!(stored["content"], json!([text("linked"), text("outside"), text("missing"), text("gone")]));
    assert!(!stored.to_string().contains("example.com"));
}

#[test]
fn a_picture_the_app_cannot_show_or_keep_is_left_out() {
    let body = p(&[r("a"), drawing("rId8", "embed", ""), drawing("rId9", "embed", "")].concat());
    let docx = Docx::new(&body)
        .rel("rId8", "image", "media/image1.emf", false)
        .part("word/media/image1.emf", PNG)
        .rel("rId9", "image", "media/image2.png", false)
        .part("word/media/image2.png", PNG);
    // The store refuses the one picture it is offered.
    let document = docx_to_doc(&docx.build(), &mut |_, _| None).unwrap();
    let stored: Value = serde_json::from_str(&document.to_json()).unwrap();
    assert_eq!(stored["content"], json!([text("a")]));
}

#[test]
fn line_breaks_tabs_and_page_breaks() {
    let body = p(r#"<w:r><w:t>one</w:t><w:br/><w:t>two</w:t><w:tab/><w:t>three</w:t><w:br w:type="page"/><w:t>four</w:t><w:cr/><w:t>five</w:t><w:noBreakHyphen/><w:softHyphen/><w:t>six</w:t></w:r>"#);
    assert_eq!(
        blocks(Docx::new(&body))[0]["content"],
        json!([
            {"type": "text", "text": "one"},
            {"type": "hardBreak"},
            {"type": "text", "text": "two\tthreefour"},
            {"type": "hardBreak"},
            {"type": "text", "text": "five\u{2011}six"},
        ])
    );
}

#[test]
fn a_text_box_comes_after_its_paragraph_once() {
    let boxed = |element: &str| format!("<{element}><w:txbxContent>{}</w:txbxContent></{element}>", p(&r("in the box")));
    let body = p(&[
        r("anchor"),
        format!(
            r#"<w:r><mc:AlternateContent><mc:Choice Requires="wps"><w:drawing><wp:anchor><a:graphic><a:graphicData><wps:wsp>{}</wps:wsp></a:graphicData></a:graphic></wp:anchor></w:drawing></mc:Choice><mc:Fallback><w:pict><v:shape>{}</v:shape></w:pict></mc:Fallback></mc:AlternateContent></w:r>"#,
            boxed("wps:txbx"),
            boxed("v:textbox")
        ),
        r(" goes on"),
    ]
    .concat());
    assert_eq!(blocks(Docx::new(&body)), json!([text("anchor goes on"), text("in the box")]));
}

#[test]
fn footnotes_and_endnotes_are_numbered_and_listed_at_the_end() {
    let reference = |kind: &str, id: u32| format!(r#"<w:r><w:{kind}Reference w:id="{id}"/></w:r>"#);
    let note = |kind: &str, id: u32, text: &str| {
        format!(r#"<w:{kind} w:id="{id}"><w:p><w:r><w:{kind}Ref/></w:r><w:r><w:t xml:space="preserve"> {text}</w:t></w:r></w:p></w:{kind}>"#)
    };
    let body = [
        p(&[r("First"), reference("footnote", 2), r(" and second"), reference("endnote", 1), r(".")].concat()),
        p(&[r("Again"), reference("footnote", 2), r(" and a third"), reference("footnote", 3)].concat()),
    ]
    .concat();
    let docx = Docx::new(&body)
        .footnotes(&[
            r#"<w:footnote w:type="separator" w:id="0"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>"#.to_string(),
            note("footnote", 2, "A foot."),
            note("footnote", 3, "Another."),
        ]
        .concat())
        .endnotes(&note("endnote", 1, "An end."));
    let value = blocks(docx);
    assert_eq!(value[0], text("First[1] and second[2]."));
    assert_eq!(value[1], text("Again[1] and a third[3]"));
    assert_eq!(value[2], json!({"type": "horizontalRule"}));
    let listed = |text_of: &str| json!({"type": "listItem", "content": [text(text_of)]});
    assert_eq!(
        value[3],
        json!({"type": "orderedList", "attrs": {"start": 1}, "content": [listed("A foot."), listed("An end."), listed("Another.")]})
    );
}

#[test]
fn tracked_changes_as_if_accepted() {
    let body = p(&[
        r("kept "),
        format!(r#"<w:ins w:id="1" w:author="x">{}</w:ins>"#, r("added ")),
        r#"<w:del w:id="2" w:author="x"><w:r><w:delText>removed </w:delText></w:r></w:del>"#.to_string(),
        r#"<w:moveFrom w:id="3"><w:r><w:t>moved away </w:t></w:r></w:moveFrom>"#.to_string(),
        format!(r#"<w:moveTo w:id="4">{}</w:moveTo>"#, r("moved here")),
    ]
    .concat());
    assert_eq!(blocks(Docx::new(&body)), json!([text("kept added moved here")]));
}

#[test]
fn content_controls_and_comments_marks_are_seen_through() {
    let body = [
        format!("<w:sdt><w:sdtPr/><w:sdtContent>{}</w:sdtContent></w:sdt>", p(&r("in a block control"))),
        p(&[
            r#"<w:commentRangeStart w:id="0"/>"#.to_string(),
            format!("<w:sdt><w:sdtContent>{}</w:sdtContent></w:sdt>", r("in a run control")),
            r#"<w:commentRangeEnd w:id="0"/><w:r><w:commentReference w:id="0"/></w:r>"#.to_string(),
            format!("<w:smartTag>{}</w:smartTag>", r(" tagged")),
        ]
        .concat()),
    ]
    .concat();
    assert_eq!(blocks(Docx::new(&body)), json!([text("in a block control"), text("in a run control tagged")]));
}

#[test]
fn several_empty_paragraphs_in_a_row_are_one() {
    let body = [p(&r("a")), p(""), p(""), p(&r("   ")), p(&r("b")), p(""), p("")].concat();
    assert_eq!(blocks(Docx::new(&body)), json!([text("a"), {"type": "paragraph"}, text("b")]));
}

#[test]
fn a_document_with_nothing_in_it_is_an_empty_page() {
    assert_eq!(blocks(Docx::new("")), json!([{"type": "paragraph"}]));
    assert_eq!(blocks(Docx::new(&p(""))), json!([{"type": "paragraph"}]));
}

#[test]
fn an_equation_comes_in_as_its_text() {
    let body = p(&[r("Area: "), "<m:oMath><m:r><m:t>A=πr</m:t></m:r><m:sSup><m:e/><m:sup><m:r><m:t>2</m:t></m:r></m:sup></m:sSup></m:oMath>".to_string()].concat());
    assert_eq!(blocks(Docx::new(&body)), json!([text("Area: A=πr2")]));
}

#[test]
fn what_is_not_a_word_document_is_refused() {
    let not_word = ReadError::NotThisKind("a Word document");
    let mut never = |_: &[u8], _: &str| -> Option<String> { None };
    assert_eq!(docx_to_doc(b"plain text called .docx", &mut never).unwrap_err(), not_word);
    assert_eq!(docx_to_doc(&zip(&[("xl/workbook.xml", b"<workbook/>")]), &mut never).unwrap_err(), not_word);
    let old_or_protected = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    assert_eq!(docx_to_doc(&old_or_protected, &mut never).unwrap_err(), not_word);
    // A zip whose main part is some other XML.
    let other = zip(&[("word/document.xml", b"<html/>")]);
    assert_eq!(docx_to_doc(&other, &mut never).unwrap_err(), not_word);
}

#[test]
fn a_document_nested_past_all_reason_is_read_without_a_crash() {
    let depth = 5_000;
    let body = format!(
        "{}{}{}",
        "<w:sdt><w:sdtContent>".repeat(depth),
        p(&r("at the bottom")),
        "</w:sdtContent></w:sdt>".repeat(depth)
    );
    let value = blocks(Docx::new(&body));
    assert!(value.to_string().contains("at the bottom"), "the words are kept when the structure is let go");
}

#[test]
fn a_table_nested_past_all_reason_is_read_without_a_crash() {
    let depth = 2_000;
    let body = format!("{}{}{}", "<w:tbl><w:tr><w:tc>".repeat(depth), p(&r("deep")), "</w:tc></w:tr></w:tbl>".repeat(depth));
    let value = blocks(Docx::new(&body));
    assert!(value.to_string().contains("deep"));
}

#[test]
fn the_main_part_is_found_where_the_file_says_it_is() {
    let document = r#"<?xml version="1.0"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>elsewhere</w:t></w:r></w:p></w:body></w:document>"#;
    let rels = r#"<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="/doc/main.xml"/></Relationships>"#;
    let bytes = zip(&[("_rels/.rels", rels.as_bytes()), ("doc/main.xml", document.as_bytes())]);
    let stored: Value = serde_json::from_str(&docx_to_doc(&bytes, &mut |_, _| None).unwrap().to_json()).unwrap();
    assert_eq!(stored["content"], json!([text("elsewhere")]));
}

// ─── What the final review found ────────────────────────────────────────────

/// How many lists deep a block goes.
fn list_depth(node: &Value) -> usize {
    let inner = node["content"].as_array().map_or(0, |content| content.iter().map(list_depth).max().unwrap_or(0));
    match node["type"].as_str() {
        Some("bulletList" | "orderedList") => inner + 1,
        _ => inner,
    }
}

#[test]
fn a_list_made_to_nest_without_end_is_held_to_nine_levels() {
    // Each paragraph says it is one level deeper than the last. Word has
    // nine levels. A file can say anything.
    let rising = |count: u32| (0..count).map(|level| item(1, level, "x")).collect::<String>();
    let value = blocks(Docx::new(&rising(200)).numbering(NUMBERING));
    assert!(list_depth(&value[0]) <= 9, "{} deep", list_depth(&value[0]));

    // Enough of them once ran the reader out of stack.
    let value = blocks(Docx::new(&rising(20_000)).numbering(NUMBERING));
    assert!(value.as_array().unwrap().iter().all(|block| list_depth(block) <= 9));
    assert!(value.to_string().matches("\"x\"").count() == 20_000, "and every item is still there");
}

#[test]
fn fields_and_notes_by_the_ten_thousand_are_read_in_time() {
    // Fields that begin and never end, then text: every run once looked at
    // every field that was open.
    let open = r#"<w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:fldChar w:fldCharType="separate"/></w:r>"#;
    let fields = p(&open.repeat(20_000)) + &p(&r("x").repeat(20_000));
    let started = std::time::Instant::now();
    let value = blocks(Docx::new(&fields));
    assert!(started.elapsed().as_secs_f64() < 3.0, "{:?}", started.elapsed());
    assert_eq!(value[0]["content"][0]["text"].as_str().map(str::len), Some(20_000));

    // As many notes, each referred to once.
    let references: String = (1..=10_000).map(|id| format!(r#"<w:r><w:footnoteReference w:id="{id}"/></w:r>"#)).collect();
    let notes: String =
        (1..=10_000).map(|id| format!(r#"<w:footnote w:id="{id}"><w:p><w:r><w:t>note {id}</w:t></w:r></w:p></w:footnote>"#)).collect();
    let started = std::time::Instant::now();
    let value = blocks(Docx::new(&p(&references)).footnotes(&notes));
    assert!(started.elapsed().as_secs_f64() < 3.0, "{:?}", started.elapsed());
    assert_eq!(value[2]["content"].as_array().unwrap().len(), 10_000);
    assert_eq!(value[2]["content"][9_999]["content"][0]["content"][0]["text"], json!("note 10000"));
}

#[test]
fn a_field_that_ends_after_many_that_never_did_still_ends() {
    // Deeper than fields are followed, an end still closes the right one.
    let open = r#"<w:r><w:fldChar w:fldCharType="begin"/></w:r><w:r><w:instrText>X</w:instrText></w:r>"#;
    let close = r#"<w:r><w:fldChar w:fldCharType="end"/></w:r>"#;
    let body = p(&[open.repeat(100), close.repeat(100), r("after")].concat());
    assert_eq!(blocks(Docx::new(&body)), json!([text("after")]));
}
