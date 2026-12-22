//! Mind maps from other programs' files: OPML, FreeMind and XMind read,
//! and OPML written.

mod support;

use heracles_core::doc::mindmap::{CUT_NOTICE, MAX_TOPICS, MindMap, Relation, Side, Topic};
use heracles_core::doc::{Document, Node};
use heracles_core::formats::ReadError;
use heracles_core::formats::freemind::freemind_to_map;
use heracles_core::formats::opml::{map_to_opml, opml_to_map};
use heracles_core::formats::xmind::xmind_to_maps;
use serde_json::{Value, json};
use support::office::zip;

fn opml(head_title: &str, body: &str) -> Vec<u8> {
    format!(r#"<?xml version="1.0" encoding="UTF-8"?><opml version="2.0"><head><title>{head_title}</title></head><body>{body}</body></opml>"#)
        .into_bytes()
}

fn freemind(nodes: &str) -> Vec<u8> {
    format!(r#"<map version="1.0.1">{nodes}</map>"#).into_bytes()
}

fn titles(topics: &[Topic]) -> Vec<String> {
    topics.iter().map(Topic::plain_title).collect()
}

fn note_text(topic: &Topic) -> String {
    Document { root: Node::new("doc").with_content(topic.note.clone()) }.plain_text()
}

/// How many topics deep the deepest lies, the centre being 0.
fn depth(map: &MindMap) -> usize {
    let mut deepest = 0;
    let mut stack = vec![(&map.centre, 0)];
    while let Some((topic, at)) = stack.pop() {
        deepest = deepest.max(at);
        stack.extend(topic.children.iter().map(|child| (child, at + 1)));
    }
    deepest
}

fn is_damaged<T: std::fmt::Debug>(result: Result<T, ReadError>) -> bool {
    matches!(result, Err(ReadError::Damaged(_)))
}

// OPML read.

#[test]
fn opml_comes_in_with_its_topics_notes_links_and_ticks() {
    let body = r#"<outline text="Garden">
        <outline text="Beds" _note="Dig in March&#10;Add compost" url="https://example.com/beds" _status="checked">
            <outline title="Leeks" htmlUrl="mailto:plot@example.com" _status="unchecked"/>
        </outline>
        <outline text="Shed" url="javascript:alert(1)"/>
        <outline text="Pond" url="file:///etc/hosts"/>
    </outline>"#;
    let map = opml_to_map(&opml("", body)).unwrap();
    assert_eq!(map.centre.plain_title(), "Garden");
    assert_eq!(titles(&map.centre.children), ["Beds", "Shed", "Pond"]);
    let beds = &map.centre.children[0];
    assert_eq!(beds.note.len(), 2, "a paragraph to a line");
    assert_eq!(note_text(beds), "Dig in March\nAdd compost");
    assert_eq!(beds.href.as_deref(), Some("https://example.com/beds"));
    assert_eq!(beds.check, Some(true));
    let leeks = &beds.children[0];
    assert_eq!(leeks.plain_title(), "Leeks");
    assert_eq!(leeks.href.as_deref(), Some("mailto:plot@example.com"));
    assert_eq!(leeks.check, Some(false));
    assert_eq!(map.centre.children[1].href, None, "only the web and mail are links");
    assert_eq!(map.centre.children[2].href, None);
    assert!(map.floating.is_empty());
}

#[test]
fn an_opml_top_outline_named_as_the_file_is_the_centre_and_the_others_float() {
    let body = r#"<outline text="Plans"><outline text="Spring"/></outline><outline text="Loose"/><outline text="Ends"/>"#;
    let map = opml_to_map(&opml("Plans", body)).unwrap();
    assert_eq!(map.centre.plain_title(), "Plans");
    assert_eq!(titles(&map.centre.children), ["Spring"]);
    assert_eq!(titles(&map.floating), ["Loose", "Ends"]);
}

#[test]
fn a_lone_opml_top_outline_is_the_centre() {
    let map = opml_to_map(&opml("Something else", r#"<outline text="Only"><outline text="Child"/></outline>"#)).unwrap();
    assert_eq!(map.centre.plain_title(), "Only");
    assert_eq!(titles(&map.centre.children), ["Child"]);
}

#[test]
fn opml_with_several_top_outlines_is_centred_on_its_title() {
    let map = opml_to_map(&opml("Week", r#"<outline text="Monday"/><outline text="Tuesday"/>"#)).unwrap();
    assert_eq!(map.centre.plain_title(), "Week");
    assert_eq!(titles(&map.centre.children), ["Monday", "Tuesday"]);
    assert!(map.floating.is_empty());
}

// OPML written.

#[test]
fn opml_goes_out_and_comes_back() {
    let mut beds = Topic::titled("Beds");
    beds.note = vec![
        Node::new("paragraph").with_content(vec![Node::text("Dig in March", Vec::new())]),
        Node::new("paragraph").with_content(vec![Node::text("Add compost", Vec::new())]),
    ];
    beds.href = Some("https://example.com/beds".into());
    beds.children.push(Topic::titled("Leeks"));
    let mut centre = Topic::titled("Garden");
    centre.children = vec![beds, Topic::titled("Shed")];
    let map = MindMap { centre, floating: vec![Topic::titled("Loose"), Topic::titled("Ends")], ..MindMap::default() };

    let written = map_to_opml(&map);
    assert!(written.contains(r#"<opml version="2.0">"#), "{written}");
    assert!(written.contains("<title>Garden</title>"), "{written}");
    let back = opml_to_map(written.as_bytes()).unwrap();
    assert_eq!(back.centre.plain_title(), "Garden");
    assert_eq!(titles(&back.centre.children), ["Beds", "Shed"]);
    let beds = &back.centre.children[0];
    assert_eq!(note_text(beds), "Dig in March\nAdd compost");
    assert_eq!(beds.href.as_deref(), Some("https://example.com/beds"));
    assert_eq!(titles(&beds.children), ["Leeks"]);
    assert_eq!(titles(&back.floating), ["Loose", "Ends"]);
}

#[test]
fn opml_escapes_what_xml_would_read() {
    let title = "<a & \"b\">";
    let mut centre = Topic::titled(title);
    centre.children.push(Topic::titled("bell\u{7}tab\tend"));
    let written = map_to_opml(&MindMap { centre, ..MindMap::default() });
    assert!(!written.contains('\u{7}'), "control characters are left out");
    let back = opml_to_map(written.as_bytes()).unwrap();
    assert_eq!(back.centre.plain_title(), title);
    assert_eq!(back.centre.children[0].plain_title(), "belltab\tend");
}

// FreeMind read.

#[test]
fn freemind_comes_in() {
    let nodes = r##"<node TEXT="Holiday" ID="ID_1" FOLDED="true">
        <cloud COLOR="#f0f0f0"/>
        <hook NAME="MapStyle"><map_styles><stylenode TEXT="Default"><node TEXT="not a topic"/></stylenode></map_styles></hook>
        <node TEXT="Packing" ID="ID_2" POSITION="left" LINK="https://example.com/list" FOLDED="true">
            <icon BUILTIN="button_ok"/><icon BUILTIN="full-3"/><icon BUILTIN="flag-blue"/><icon BUILTIN="no-such-icon"/>
            <richcontent TYPE="NOTE"><html><body><p>Socks</p><ul><li>Hat</li></ul></body></html></richcontent>
            <node TEXT="Boots" ID="ID_3"><cloud/><arrowlink DESTINATION="ID_4"/></node>
            <node TEXT="Map" ID="ID_5" LINK="#ID_3"/>
            <hook NAME="FirstGroupNode"><node TEXT="not a topic"/></hook>
            <edge COLOR="#000000"/><font SIZE="12"/><attribute NAME="a" VALUE="b"/>
        </node>
        <node ID="ID_4" POSITION="right">
            <richcontent TYPE="NODE"><html><body><p>Train <b>times</b></p></body></html></richcontent>
            <richcontent TYPE="NOTE"><html><body>Just words</body></html></richcontent>
        </node>
    </node>"##;
    let map = freemind_to_map(&freemind(nodes)).unwrap();
    let centre = &map.centre;
    assert_eq!(centre.plain_title(), "Holiday");
    assert_eq!(centre.id, "ID_1");
    assert!(centre.folded);
    assert!(centre.boundaries.is_empty(), "a cloud on the centre is left out");
    assert_eq!(titles(&centre.children), ["Packing", "Train times"], "only a node's own nodes are topics");

    let packing = &centre.children[0];
    assert_eq!(packing.id, "ID_2");
    assert_eq!(packing.side, Some(Side::Left));
    assert_eq!(packing.href.as_deref(), Some("https://example.com/list"));
    assert!(packing.folded);
    assert_eq!(packing.markers, ["✅", "3️⃣", "🚩"]);
    assert_eq!(note_text(packing), "Socks\nHat");
    assert_eq!(titles(&packing.children), ["Boots", "Map"]);
    assert_eq!(packing.boundaries.len(), 1);
    assert_eq!((packing.boundaries[0].first, packing.boundaries[0].last), (0, 0), "a cloud is round its node");
    assert_eq!(packing.children[1].href, None, "a link to another node is left out");
    assert_eq!(packing.children[0].side, None, "a side is read on a main topic alone");

    let train = &centre.children[1];
    assert_eq!(train.side, Some(Side::Right));
    assert_eq!(note_text(train), "Just words");
    assert_eq!(map.relations, [Relation { from: "ID_3".into(), to: "ID_4".into(), title: String::new() }]);
    assert!(map.floating.is_empty());
}

#[test]
fn a_freeplane_nodes_details_are_its_note_before_its_note() {
    let nodes = r#"<node TEXT="Root"><node TEXT="Ferry">
        <richcontent TYPE="NOTE"><html><body><p>Book ahead</p></body></html></richcontent>
        <richcontent TYPE="DETAILS"><html><body><p>Leaves at nine</p></body></html></richcontent>
        <richcontent TYPE="DETAILS" CONTENT-TYPE="plain/auto"/>
    </node></node>"#;
    let map = freemind_to_map(&freemind(nodes)).unwrap();
    assert_eq!(note_text(&map.centre.children[0]), "Leaves at nine\nBook ahead");
}

#[test]
fn a_freemind_arrow_to_a_node_that_is_not_there_is_left_out() {
    let nodes = r#"<node TEXT="Root" ID="ID_1"><node TEXT="A" ID="ID_2"><arrowlink DESTINATION="ID_404"/><arrowlink DESTINATION="ID_2"/><arrowlink DESTINATION="ID_1"/></node></node>"#;
    let map = freemind_to_map(&freemind(nodes)).unwrap();
    assert_eq!(map.relations, [Relation { from: "ID_2".into(), to: "ID_1".into(), title: String::new() }]);
}

#[test]
fn a_freeplane_note_with_nbsp_is_read() {
    let nodes = r#"<node TEXT="Root&nbsp;one &copy; &mdash; &amp; &#233;"><richcontent TYPE="NOTE"><html><body><p>a&nbsp;b &hellip;</p></body></html></richcontent></node>"#;
    let map = freemind_to_map(&freemind(nodes)).unwrap();
    assert_eq!(map.centre.plain_title(), "Root\u{a0}one © — & é");
    assert_eq!(note_text(&map.centre), "a\u{a0}b …");
}

#[test]
fn a_name_xml_has_not_and_html_has_not_is_read_as_it_was_written() {
    let map = freemind_to_map(&freemind(r#"<node TEXT="Fish &chips; &lt;3"/>"#)).unwrap();
    assert_eq!(map.centre.plain_title(), "Fish &chips; <3");
}

// Files that are not what they say, and files made to hurt.

#[test]
fn a_file_that_is_not_xml_is_refused() {
    assert!(is_damaged(opml_to_map(b"just some words")));
    assert!(is_damaged(freemind_to_map(b"just some words")));
    assert_eq!(opml_to_map(b"<html/>").unwrap_err(), ReadError::NotThisKind("an OPML file"));
    assert_eq!(freemind_to_map(b"<html/>").unwrap_err(), ReadError::NotThisKind("a FreeMind map"));
}

#[test]
fn a_document_type_is_refused() {
    let doctype = r#"<?xml version="1.0"?><!DOCTYPE x [<!ENTITY big "boom">]>"#;
    assert!(is_damaged(opml_to_map(format!(r#"{doctype}<opml version="2.0"><body><outline text="&big;"/></body></opml>"#).as_bytes())));
    assert!(is_damaged(freemind_to_map(format!(r#"{doctype}<map><node TEXT="&big;"/></map>"#).as_bytes())));
}

#[test]
fn an_opml_file_nested_five_thousand_deep_is_read() {
    let depth_of_file = 5_000;
    let body = format!("{}{}", r#"<outline text="deep">"#.repeat(depth_of_file), "</outline>".repeat(depth_of_file));
    let map = opml_to_map(&opml("", &body)).unwrap();
    assert_eq!(map.topic_count(), depth_of_file, "every topic is kept");
    assert_eq!(depth(&map), 100, "what is deeper hangs from the limit");
}

#[test]
fn a_freemind_file_nested_five_thousand_deep_is_read() {
    let depth_of_file = 5_000;
    let nodes = format!("{}{}", r#"<node TEXT="deep">"#.repeat(depth_of_file), "</node>".repeat(depth_of_file));
    let map = freemind_to_map(&freemind(&nodes)).unwrap();
    assert_eq!(map.topic_count(), depth_of_file, "every topic is kept");
    assert_eq!(depth(&map), 100, "what is deeper hangs from the limit");
}

#[test]
fn a_file_of_twenty_five_thousand_topics_is_cut_and_says_so() {
    let children = r#"<outline text="leaf"/>"#.repeat(25_000);
    let map = opml_to_map(&opml("", &format!(r#"<outline text="Root">{children}</outline>"#))).unwrap();
    assert_eq!(map.topic_count(), MAX_TOPICS + 1);
    assert_eq!(map.floating.last().unwrap().plain_title(), CUT_NOTICE);

    let children = r#"<node TEXT="leaf"/>"#.repeat(25_000);
    let map = freemind_to_map(&freemind(&format!(r#"<node TEXT="Root">{children}</node>"#))).unwrap();
    assert_eq!(map.topic_count(), MAX_TOPICS + 1);
    assert_eq!(titles(&map.floating), [CUT_NOTICE]);
}

#[test]
fn a_file_of_exactly_twenty_thousand_topics_is_not_cut() {
    let children = r#"<outline text="leaf"/>"#.repeat(MAX_TOPICS - 1);
    let map = opml_to_map(&opml("", &format!(r#"<outline text="Root">{children}</outline>"#))).unwrap();
    assert_eq!(map.topic_count(), MAX_TOPICS);
    assert!(map.floating.is_empty());
}

// XMind read.

/// What a test's `keep` was handed: each picture's bytes and type.
type Kept = Vec<(Vec<u8>, String)>;

const KEPT_ADDRESS: &str = "heracles-image://local/kept";

/// The maps of an XMind file whose pictures are kept, and what was kept.
fn read_xmind(bytes: &[u8]) -> (Result<Vec<(String, MindMap)>, ReadError>, Kept) {
    let mut kept = Vec::new();
    let mut keep = |bytes: &[u8], mime: &str| {
        kept.push((bytes.to_vec(), mime.to_string()));
        Some(KEPT_ADDRESS.to_string())
    };
    let maps = xmind_to_maps(bytes, &mut keep);
    (maps, kept)
}

fn xmind_maps(bytes: &[u8]) -> Vec<(String, MindMap)> {
    read_xmind(bytes).0.unwrap()
}

/// An XMind file of today: `content.json` holding `sheets`, with `parts`
/// beside it.
fn xmind_json(sheets: &Value, parts: &[(&str, &[u8])]) -> Vec<u8> {
    let content = sheets.to_string();
    let mut all: Vec<(&str, &[u8])> = vec![("content.json", content.as_bytes())];
    all.extend_from_slice(parts);
    zip(&all)
}

/// An XMind 8 file: `content.xml` holding `sheets`, with `parts` beside it.
fn xmind_xml(sheets: &str, parts: &[(&str, &[u8])]) -> Vec<u8> {
    let content = format!(
        r#"<?xml version="1.0" encoding="UTF-8" standalone="no"?><xmap-content xmlns="urn:xmind:xmap:xmlns:content:2.0" xmlns:fo="http://www.w3.org/1999/XSL/Format" xmlns:svg="http://www.w3.org/2000/svg" xmlns:xhtml="http://www.w3.org/1999/xhtml" xmlns:xlink="http://www.w3.org/1999/xlink" version="2.0">{sheets}</xmap-content>"#
    );
    let mut all: Vec<(&str, &[u8])> = vec![("content.xml", content.as_bytes())];
    all.extend_from_slice(parts);
    zip(&all)
}

/// One JSON sheet whose centre holds `attached`.
fn json_sheet(title: &str, attached: Value) -> Value {
    json!([{"title": title, "rootTopic": {"id": "root", "title": "Centre", "children": {"attached": attached}}}])
}

const PICTURE: &[u8] = b"\x89PNG\r\n\x1a\nnot really a picture";

fn picture_src(topic: &Topic) -> Option<&str> {
    topic.image.as_ref().and_then(|image| image.attrs.get("src")).and_then(Value::as_str)
}

/// What both shapes of the same file hold, the notes aside.
fn assert_the_garden(maps: &[(String, MindMap)], kept: &Kept) {
    assert_eq!(maps.len(), 1);
    let (name, map) = &maps[0];
    assert_eq!(name, "Plans");
    let centre = &map.centre;
    assert_eq!(centre.plain_title(), "Garden");
    assert_eq!(centre.structure.as_deref(), Some("map"));
    assert_eq!(titles(&centre.children), ["Beds", "Shed", "Pond"]);
    let sides: Vec<Option<Side>> = centre.children.iter().map(|topic| topic.side).collect();
    assert_eq!(sides, [Some(Side::Right), Some(Side::Left), Some(Side::Left)], "the right-number says one on the right");

    let beds = &centre.children[0];
    assert_eq!(beds.id, "t1");
    assert_eq!(beds.labels, ["spring", "soil"]);
    assert_eq!(beds.href.as_deref(), Some("https://example.com/beds"));
    assert!(beds.folded);
    assert_eq!(beds.structure.as_deref(), Some("right"));
    assert_eq!(beds.markers, ["2️⃣", "🚩"], "a marker with no likeness is left out");
    assert_eq!(beds.check, Some(true));
    assert_eq!(titles(&beds.children), ["Leeks", "Kale", "Beans"]);
    assert_eq!(beds.summaries.len(), 1);
    let summary = &beds.summaries[0];
    assert_eq!((summary.first, summary.last, summary.topic.plain_title()), (0, 1, "Greens".to_string()));
    assert_eq!(beds.boundaries.len(), 1);
    let boundary = &beds.boundaries[0];
    assert_eq!((boundary.first, boundary.last, boundary.title.as_str()), (1, 2, "North bed"));

    let shed = &centre.children[1];
    assert_eq!(shed.check, Some(false), "a task under way is an empty checkbox");
    assert_eq!(shed.markers, ["😄", "↗️"]);
    assert_eq!(shed.structure, None, "a topic with no shape of its own has none");
    assert_eq!(picture_src(shed), Some(KEPT_ADDRESS));
    assert_eq!(kept, &[(PICTURE.to_vec(), "image/png".to_string())]);

    assert_eq!(titles(&map.floating), ["Loose ends"]);
    assert_eq!(map.floating[0].position, Some((120.5, -40.0)));
    assert_eq!(map.relations, [Relation { from: "t1a".into(), to: "t2".into(), title: "feeds".into() }]);
}

#[test]
fn a_current_xmind_file_comes_in() {
    let sheets = json!([{
        "id": "sheet1", "class": "sheet", "title": "Plans",
        "rootTopic": {
            "id": "c", "class": "topic", "title": "Garden", "structureClass": "org.xmind.ui.map.unbalanced",
            "children": {
                "attached": [
                    {
                        "id": "t1", "title": "Beds", "branch": "folded", "structureClass": "org.xmind.ui.logic.right",
                        "href": "https://example.com/beds", "labels": ["spring", "soil"],
                        "notes": {"plain": {"content": "Dig deep\n"}, "realHTML": {"content": "<div>Dig <b>deep</b></div>"}},
                        "markers": [{"markerId": "priority-2"}, {"markerId": "task-done"}, {"markerId": "flag-red"}, {"markerId": "no-such-marker"}],
                        "children": {
                            "attached": [{"id": "t1a", "title": "Leeks"}, {"id": "t1b", "title": "Kale"}, {"id": "t1c", "title": "Beans"}],
                            "summary": [{"id": "s1", "title": "Greens"}]
                        },
                        "summaries": [{"id": "sm1", "range": "(0,1)", "topicId": "s1"}],
                        "boundaries": [{"id": "b1", "range": "(1,2)", "title": "North bed"}]
                    },
                    {
                        "id": "t2", "title": "Shed",
                        "notes": {"plain": {"content": "Paint it\nFix the door\n\n"}},
                        "markers": [{"markerId": "task-half"}, {"markerId": "smiley-laugh"}, {"markerId": "arrow-up-right"}],
                        "image": {"src": "xap:resources/shed.png", "type": "image"}
                    },
                    {"id": "t3", "title": "Pond"}
                ],
                "detached": [{"id": "f1", "title": "Loose ends", "position": {"x": 120.5, "y": -40}}]
            },
            "extensions": [{"provider": "org.xmind.ui.map.unbalanced", "content": [{"name": "right-number", "content": "1"}]}]
        },
        "relationships": [{"id": "r1", "end1Id": "t1a", "end2Id": "t2", "title": "feeds"}]
    }]);
    let (maps, kept) = read_xmind(&xmind_json(&sheets, &[("resources/shed.png", PICTURE)]));
    let maps = maps.unwrap();
    assert_the_garden(&maps, &kept);

    let beds = &maps[0].1.centre.children[0];
    assert_eq!(note_text(beds), "Dig deep", "a note's HTML is read");
    let bold = beds.note[0].content.iter().find(|run| run.text.as_deref() == Some("deep")).unwrap();
    assert!(bold.marks.iter().any(|mark| mark.kind == "bold"), "{bold:?}");
    let shed = &maps[0].1.centre.children[1];
    assert_eq!(shed.note.len(), 2, "plain text is a paragraph to a line");
    assert_eq!(note_text(shed), "Paint it\nFix the door");
}

#[test]
fn an_xmind_8_file_comes_in() {
    let sheets = r#"<sheet id="sheet1">
        <topic id="c" structure-class="org.xmind.ui.map.unbalanced"><title>Garden</title>
            <children>
                <topics type="attached">
                    <topic id="t1" branch="folded" structure-class="org.xmind.ui.logic.right" xlink:href="https://example.com/beds">
                        <title>Beds</title>
                        <notes><plain>Dig deep&#10;Water well</plain><html><xhtml:p>Dig deep</xhtml:p></html></notes>
                        <labels><label>spring</label><label>soil</label></labels>
                        <marker-refs><marker-ref marker-id="priority-2"/><marker-ref marker-id="task-done"/><marker-ref marker-id="flag-red"/><marker-ref marker-id="no-such-marker"/></marker-refs>
                        <children>
                            <topics type="attached">
                                <topic id="t1a"><title>Leeks</title></topic>
                                <topic id="t1b"><title>Kale</title></topic>
                                <topic id="t1c"><title>Beans</title></topic>
                            </topics>
                            <topics type="summary"><topic id="s1"><title>Greens</title></topic></topics>
                        </children>
                        <summaries><summary id="sm1" range="(0,1)" topic-id="s1"/></summaries>
                        <boundaries><boundary id="b1" range="(1,2)"><title>North bed</title></boundary></boundaries>
                    </topic>
                    <topic id="t2">
                        <title>Shed</title>
                        <marker-refs><marker-ref marker-id="task-half"/><marker-ref marker-id="smiley-laugh"/><marker-ref marker-id="arrow-up-right"/></marker-refs>
                        <xhtml:img svg:width="40" svg:height="30" xhtml:src="xap:attachments/shed.png"/>
                    </topic>
                    <topic id="t3"><title>Pond</title></topic>
                </topics>
                <topics type="detached">
                    <topic id="f1"><title>Loose ends</title><position svg:x="120.5" svg:y="-40"/></topic>
                </topics>
            </children>
            <extensions><extension provider="org.xmind.ui.map.unbalanced"><content><right-number>1</right-number></content></extension></extensions>
        </topic>
        <title>Plans</title>
        <relationships><relationship id="r1" end1="t1a" end2="t2"><title>feeds</title></relationship></relationships>
    </sheet>"#;
    let (maps, kept) = read_xmind(&xmind_xml(sheets, &[("attachments/shed.png", PICTURE)]));
    let maps = maps.unwrap();
    assert_the_garden(&maps, &kept);
    let beds = &maps[0].1.centre.children[0];
    assert_eq!(beds.note.len(), 2, "plain text is a paragraph to a line");
    assert_eq!(note_text(beds), "Dig deep\nWater well");
}

#[test]
fn json_is_read_when_both_are_there() {
    let content = json_sheet("Today", json!([])).to_string();
    let old = r#"<?xml version="1.0"?><xmap-content xmlns="urn:xmind:xmap:xmlns:content:2.0"><sheet><topic><title>Old</title></topic></sheet></xmap-content>"#;
    let maps = xmind_maps(&zip(&[("content.xml", old.as_bytes()), ("content.json", content.as_bytes())]));
    assert_eq!(maps[0].1.centre.plain_title(), "Centre");
}

#[test]
fn a_zip_with_neither_is_refused() {
    let (maps, _) = read_xmind(&zip(&[("metadata.json", b"{}")]));
    assert_eq!(maps.unwrap_err(), ReadError::NotThisKind("an XMind file"));
}

#[test]
fn what_is_not_a_zip_is_refused() {
    let (maps, _) = read_xmind(b"just some words");
    assert_eq!(maps.unwrap_err(), ReadError::NotThisKind("an XMind file"));
}

#[test]
fn several_sheets_are_several_maps() {
    let sheets = json!([
        {"title": "Week", "rootTopic": {"title": "Monday"}},
        {"rootTopic": {"title": "Tuesday"}},
        {"title": "   ", "rootTopic": {"title": "Wednesday"}}
    ]);
    let maps = xmind_maps(&xmind_json(&sheets, &[]));
    let named: Vec<(&str, String)> = maps.iter().map(|(name, map)| (name.as_str(), map.centre.plain_title())).collect();
    assert_eq!(named, [("Week", "Monday".to_string()), ("Sheet 2", "Tuesday".to_string()), ("Sheet 3", "Wednesday".to_string())]);

    let sheets = r#"<sheet><topic><title>Monday</title></topic><title>Week</title></sheet><sheet><topic><title>Tuesday</title></topic></sheet>"#;
    let maps = xmind_maps(&xmind_xml(sheets, &[]));
    let named: Vec<(&str, String)> = maps.iter().map(|(name, map)| (name.as_str(), map.centre.plain_title())).collect();
    assert_eq!(named, [("Week", "Monday".to_string()), ("Sheet 2", "Tuesday".to_string())]);
}

#[test]
fn links_to_a_topic_or_a_file_are_left_out() {
    let attached = json!([
        {"title": "web", "href": "https://example.com"},
        {"title": "mail", "href": "mailto:shed@example.com"},
        {"title": "topic", "href": "xmind:#abc123"},
        {"title": "file", "href": "file:///etc/hosts"},
        {"title": "attachment", "href": "xap:resources/notes.txt"},
        {"title": "script", "href": "javascript:alert(1)"}
    ]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Links", attached), &[]));
    let links: Vec<Option<&str>> = maps[0].1.centre.children.iter().map(|topic| topic.href.as_deref()).collect();
    assert_eq!(links, [Some("https://example.com"), Some("mailto:shed@example.com"), None, None, None, None]);
}

#[test]
fn a_picture_that_is_not_in_the_file_is_left_out() {
    let attached = json!([{"title": "gone", "image": {"src": "xap:resources/gone.png"}}]);
    let (maps, kept) = read_xmind(&xmind_json(&json_sheet("Pictures", attached), &[]));
    assert_eq!(maps.unwrap()[0].1.centre.children[0].image, None);
    assert!(kept.is_empty());
}

#[test]
fn a_picture_that_is_no_picture_is_left_out() {
    let attached = json!([{"title": "words", "image": {"src": "xap:resources/notes.txt"}}]);
    let (maps, kept) = read_xmind(&xmind_json(&json_sheet("Pictures", attached), &[("resources/notes.txt", b"words")]));
    assert_eq!(maps.unwrap()[0].1.centre.children[0].image, None);
    assert!(kept.is_empty(), "a part of another kind is never read");
}

#[test]
fn a_picture_the_library_does_not_keep_is_left_out() {
    let attached = json!([{"title": "refused", "image": {"src": "xap:resources/shed.png"}}]);
    let bytes = xmind_json(&json_sheet("Pictures", attached), &[("resources/shed.png", PICTURE)]);
    let maps = xmind_to_maps(&bytes, &mut |_: &[u8], _: &str| None).unwrap();
    assert_eq!(maps[0].1.centre.children[0].image, None);
}

#[test]
fn a_range_that_is_no_range_is_left_out() {
    let three = json!({"attached": [{"title": "a"}, {"title": "b"}, {"title": "c"}],
        "summary": [{"id": "bad", "title": "Backwards"}, {"id": "wide", "title": "All of them"}]});
    let attached = json!([{
        "title": "Runs", "children": three,
        "summaries": [{"range": "(2,0)", "topicId": "bad"}, {"range": "(0,99)", "topicId": "wide"}],
        "boundaries": [{"range": "(2,0)"}, {"range": "x"}, {"range": "(0,99)", "title": "Wide"}, {"range": 7}, {"range": "(5,6)"}]
    }]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Runs", attached), &[]));
    let runs = &maps[0].1.centre.children[0];
    let boundaries: Vec<(usize, usize, &str)> = runs.boundaries.iter().map(|b| (b.first, b.last, b.title.as_str())).collect();
    assert_eq!(boundaries, [(0, 2, "Wide")], "a run past the last child is cut to it");
    assert_eq!(runs.summaries.len(), 1);
    assert_eq!((runs.summaries[0].first, runs.summaries[0].last), (0, 2));
    assert_eq!(runs.summaries[0].topic.plain_title(), "All of them");
    assert_eq!(titles(&runs.children), ["a", "b", "c", "Backwards"], "the words of a summary with no run are kept");
}

#[test]
fn a_relationship_to_a_topic_that_is_not_there_is_left_out() {
    let mut sheets = json_sheet("Arrows", json!([{"id": "a", "title": "A"}, {"id": "b", "title": "B"}]));
    sheets[0]["relationships"] = json!([
        {"end1Id": "a", "end2Id": "nowhere"},
        {"end1Id": "a", "end2Id": "a"},
        {"end1Id": "b", "end2Id": "root"},
        {"end1Id": 5, "end2Id": "a"}
    ]);
    let maps = xmind_maps(&xmind_json(&sheets, &[]));
    assert_eq!(maps[0].1.relations, [Relation { from: "b".into(), to: "root".into(), title: String::new() }]);
}

#[test]
fn a_title_that_is_no_text_is_empty() {
    let mut sheets = json_sheet("Titles", json!([{"id": "a", "title": 42}, {"id": "b", "title": {"text": "hidden"}}]));
    sheets[0]["title"] = json!(7);
    sheets[0]["relationships"] = json!([{"end1Id": "a", "end2Id": "b", "title": ["x"]}]);
    let maps = xmind_maps(&xmind_json(&sheets, &[]));
    let (name, map) = &maps[0];
    assert_eq!(name, "Sheet 1");
    assert_eq!(titles(&map.centre.children), ["", ""]);
    assert_eq!(map.relations[0].title, "");
}

#[test]
fn fields_of_another_kind_are_left_out() {
    let attached = json!([
        {"title": "markers", "markers": "flag-red", "labels": {"a": 1}, "href": 9, "notes": 3},
        {"title": "children", "children": [{"title": "not read"}], "summaries": "x", "boundaries": {}},
        {"title": "image", "image": "xap:resources/shed.png", "branch": true, "structureClass": 1}
    ]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Kinds", attached), &[("resources/shed.png", PICTURE)]));
    let children = &maps[0].1.centre.children;
    assert_eq!(titles(children), ["markers", "children", "image"]);
    for topic in children {
        assert!(topic.markers.is_empty() && topic.labels.is_empty() && topic.note.is_empty());
        assert!(topic.children.is_empty() && topic.summaries.is_empty() && topic.boundaries.is_empty());
        assert_eq!((topic.href.as_ref(), topic.image.as_ref(), topic.folded, topic.structure.as_ref()), (None, None, false, None));
    }
}

#[test]
fn a_floating_topic_far_away_is_brought_within_reach() {
    let sheets = json!([{"rootTopic": {"title": "Centre", "children": {"detached": [
        {"id": "far", "title": "Far", "position": {"x": 1e300, "y": -1e300}},
        {"id": "odd", "title": "Odd", "position": {"x": "left", "y": null}}
    ]}}}]);
    let maps = xmind_maps(&xmind_json(&sheets, &[]));
    let back = MindMap::from_document(&maps[0].1.to_document());
    let places: Vec<Option<(f64, f64)>> = back.floating.iter().map(|topic| topic.position).collect();
    assert_eq!(places, [Some((10_000_000.0, -10_000_000.0)), Some((0.0, 0.0))]);
}

/// A JSON topic with `depth` topics nested under it, written as text, since
/// `serde_json` would not write anything so deep.
fn nested_json_topics(depth: usize) -> String {
    let mut text = String::new();
    for _ in 0..depth {
        text.push_str(r#"{"title":"deep","children":{"attached":["#);
    }
    text.push_str(r#"{"title":"last"}"#);
    for _ in 0..depth {
        text.push_str("]}}");
    }
    format!(r#"[{{"title":"Deep","rootTopic":{text}}}]"#)
}

#[test]
fn json_topics_five_thousand_deep_are_refused_as_nested_too_deep() {
    let content = nested_json_topics(5_000);
    let (maps, _) = read_xmind(&zip(&[("content.json", content.as_bytes())]));
    assert_eq!(maps.unwrap_err(), ReadError::Damaged("nested too deep to read".into()));
}

#[test]
fn json_topics_nine_hundred_deep_are_read() {
    let content = nested_json_topics(899);
    let maps = xmind_maps(&zip(&[("content.json", content.as_bytes())]));
    let map = &maps[0].1;
    assert_eq!(map.topic_count(), 900, "every topic is kept");
    assert_eq!(depth(map), 100, "what is deeper hangs from the limit");
}

#[test]
fn xml_topics_five_thousand_deep_are_read_and_hang_from_the_limit() {
    let depth_of_file = 5_000;
    let open = r#"<topic><title>deep</title><children><topics type="attached">"#.repeat(depth_of_file - 1);
    let close = "</topics></children></topic>".repeat(depth_of_file - 1);
    let sheets = format!("<sheet>{open}<topic><title>last</title></topic>{close}</sheet>");
    let maps = xmind_maps(&xmind_xml(&sheets, &[]));
    let map = &maps[0].1;
    assert_eq!(map.topic_count(), depth_of_file, "every topic is kept");
    assert_eq!(depth(map), 100, "what is deeper hangs from the limit");
}

#[test]
fn a_million_open_brackets_are_refused_without_a_crash() {
    let content = "[".repeat(1_000_000);
    let (maps, _) = read_xmind(&zip(&[("content.json", content.as_bytes())]));
    assert_eq!(maps.unwrap_err(), ReadError::Damaged("nested too deep to read".into()));

    let in_a_string = format!(r#"[{{"title":"{}","rootTopic":{{"title":"Words"}}}}]"#, "[".repeat(10_000));
    let maps = xmind_maps(&zip(&[("content.json", in_a_string.as_bytes())]));
    assert_eq!(maps[0].1.centre.plain_title(), "Words", "brackets in a string are words");
}

#[test]
fn thirty_thousand_topics_are_cut_at_twenty_thousand() {
    let sheet = |title: &str, count: usize| {
        let attached: Vec<Value> = (0..count).map(|_| json!({"title": "leaf"})).collect();
        json!({"title": title, "rootTopic": {"title": title, "children": {"attached": attached}}})
    };
    let sheets = json!([sheet("One", 14_999), sheet("Two", 14_999), sheet("Three", 10)]);
    let maps = xmind_maps(&xmind_json(&sheets, &[]));
    assert_eq!(maps.len(), 2, "no sheet is read after the cut");
    assert_eq!(maps[0].1.topic_count(), 15_000);
    assert!(maps[0].1.floating.is_empty());
    assert_eq!(maps[1].1.topic_count(), MAX_TOPICS - 15_000 + 1, "the count runs across sheets");
    assert_eq!(titles(&maps[1].1.floating), [CUT_NOTICE]);
}

#[test]
fn line_breaks_at_the_end_of_a_notes_paragraph_are_left_out() {
    let attached = json!([{"title": "Note", "notes": {"realHTML": {"content": "<div>hello<br><br></div><div>a<br>b<br></div>"}}}]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Notes", attached), &[]));
    let note = &maps[0].1.centre.children[0].note;
    let kinds: Vec<Vec<&str>> = note.iter().map(|block| block.content.iter().map(|run| run.kind.as_str()).collect()).collect();
    assert_eq!(kinds, [vec!["text"], vec!["text", "hardBreak", "text"]]);
}

#[test]
fn a_picture_in_a_notes_html_is_left_out() {
    let html = r#"<div>See <img src="https://example.invalid/pixel.png"> this</div><img src="x.png">"#;
    let attached = json!([
        {"title": "Words", "notes": {"realHTML": {"content": html}}},
        {"title": "Only a picture", "notes": {"realHTML": {"content": r#"<div><img src="x.png"></div>"#}}}
    ]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Notes", attached), &[]));
    let map = &maps[0].1;
    assert_eq!(note_text(&map.centre.children[0]).split_whitespace().collect::<Vec<_>>(), ["See", "this"]);
    assert!(map.centre.children[1].note.is_empty(), "a note of nothing but a picture is no note");
    let mut stack = vec![map.to_document().root];
    while let Some(node) = stack.pop() {
        assert_ne!(node.kind, "image", "{node:?}");
        stack.extend(node.content);
    }
}

#[test]
fn many_summaries_and_entries_of_another_kind_are_read_without_a_search_for_each() {
    let count = 20_000;
    // The wrong entries come first, where a search for each topic's run
    // would go through all of them.
    let mut entries: Vec<Value> = (0..200_000).map(|_| json!(0)).collect();
    entries.extend((0..count).map(|at| json!({"range": "(0,1)", "topicId": format!("s{at}")})));
    let summary_topics: Vec<Value> = (0..count).map(|at| json!({"id": format!("s{at}"), "title": "sum"})).collect();
    let attached = json!([{"id": "t", "title": "Sums",
        "children": {"attached": [{"title": "a"}, {"title": "b"}], "summary": summary_topics}, "summaries": entries}]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Sums", attached), &[]));
    let sums = &maps[0].1.centre.children[0];
    assert_eq!(sums.summaries.len(), MAX_TOPICS - 4, "the centre, the topic and its two children took four");
    assert!(sums.summaries.iter().all(|summary| (summary.first, summary.last) == (0, 1)));

    let mut summaries = "<summary/>".repeat(200_000);
    let mut topics = String::new();
    for at in 0..count {
        summaries.push_str(&format!(r#"<summary range="(0,1)" topic-id="s{at}"/>"#));
        topics.push_str(&format!(r#"<topic id="s{at}"><title>sum</title></topic>"#));
    }
    let sheets = format!(
        r#"<sheet><topic><title>Centre</title><children><topics type="attached"><topic id="t"><title>Sums</title>
        <children><topics type="attached"><topic><title>a</title></topic><topic><title>b</title></topic></topics>
        <topics type="summary">{topics}</topics></children><summaries>{summaries}</summaries></topic></topics></children></topic></sheet>"#
    );
    let maps = xmind_maps(&xmind_xml(&sheets, &[]));
    assert_eq!(maps[0].1.centre.children[0].summaries.len(), MAX_TOPICS - 4);
}

#[test]
fn a_master_boundary_goes_round_its_topic() {
    let attached = json!([
        {"title": "First"},
        {"title": "Framed", "boundaries": [{"range": "master", "title": "All of it"}],
         "children": {"attached": [{"title": "a"}], "summary": [{"id": "s", "title": "Not a summary"}]},
         "summaries": [{"range": "master", "topicId": "s"}]}
    ]);
    let mut sheets = json_sheet("Frames", attached);
    sheets[0]["rootTopic"]["boundaries"] = json!([{"range": "master"}]);
    let maps = xmind_maps(&xmind_json(&sheets, &[]));
    let centre = &maps[0].1.centre;
    let boundaries: Vec<(usize, usize, &str)> = centre.boundaries.iter().map(|b| (b.first, b.last, b.title.as_str())).collect();
    assert_eq!(boundaries, [(1, 1, "All of it")], "a master boundary on the centre is left out");
    assert_eq!(titles(&centre.children[1].children), ["a", "Not a summary"], "a master summary is no summary");
    assert!(centre.children[1].summaries.is_empty());

    let sheets = r#"<sheet><topic><title>Centre</title><boundaries><boundary range="master"/></boundaries>
        <children><topics type="attached"><topic><title>First</title></topic><topic><title>Framed</title>
        <boundaries><boundary range="master"><title>All of it</title></boundary></boundaries></topic></topics></children></topic></sheet>"#;
    let maps = xmind_maps(&xmind_xml(sheets, &[]));
    let centre = &maps[0].1.centre;
    let boundaries: Vec<(usize, usize, &str)> = centre.boundaries.iter().map(|b| (b.first, b.last, b.title.as_str())).collect();
    assert_eq!(boundaries, [(1, 1, "All of it")]);
}

#[test]
fn relationships_across_a_file_stop_at_twenty_thousand() {
    let sheet = |title: &str, pairs: std::ops::Range<usize>| {
        let attached: Vec<Value> = (0..200).map(|at| json!({"id": format!("{title}{at}"), "title": "t"})).collect();
        let relationships: Vec<Value> = pairs
            .map(|pair| json!({"end1Id": format!("{title}{}", pair / 199), "end2Id": format!("{title}{}", (pair / 199 + 1 + pair % 199) % 200)}))
            .collect();
        json!({"title": title, "rootTopic": {"title": title, "children": {"attached": attached}}, "relationships": relationships})
    };
    let maps = xmind_maps(&xmind_json(&json!([sheet("a", 0..12_500), sheet("b", 0..12_500)]), &[]));
    assert_eq!(maps[0].1.relations.len(), 12_500);
    assert_eq!(maps[1].1.relations.len(), MAX_TOPICS - 12_500, "the first ones met are kept");
}

#[test]
fn boundaries_across_a_file_stop_at_twenty_thousand() {
    let boundaries: Vec<Value> = (0..25_000).map(|_| json!({"range": "(0,0)"})).collect();
    let attached = json!([{"title": "Framed", "children": {"attached": [{"title": "a"}]}, "boundaries": boundaries}]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Frames", attached), &[]));
    assert_eq!(maps[0].1.centre.children[0].boundaries.len(), MAX_TOPICS);
}

#[test]
fn a_note_of_nothing_but_breaks_and_a_picture_is_no_note() {
    let attached = json!([{"title": "Blank", "notes": {"realHTML": {"content": r#"<div><img src="x.png"><br></div><p> </p>"#}}}]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Notes", attached), &[]));
    assert_eq!(maps[0].1.centre.children[0].note, Vec::<Node>::new());
}

#[test]
fn a_file_of_no_sheets_is_refused() {
    let (maps, _) = read_xmind(&xmind_json(&json!([]), &[]));
    assert_eq!(maps.unwrap_err(), ReadError::NotThisKind("an XMind file"));
    let (maps, _) = read_xmind(&xmind_xml("", &[]));
    assert_eq!(maps.unwrap_err(), ReadError::NotThisKind("an XMind file"));
}

/// Every boundary anywhere in a map, summaries' topics and floating topics
/// included.
fn boundary_count(map: &MindMap) -> usize {
    let mut count = 0;
    let mut stack: Vec<&Topic> = vec![&map.centre];
    stack.extend(&map.floating);
    while let Some(topic) = stack.pop() {
        count += topic.boundaries.len();
        stack.extend(&topic.children);
        stack.extend(topic.summaries.iter().map(|summary| &summary.topic));
    }
    count
}

#[test]
fn a_master_boundary_on_a_summarys_topic_is_left_out() {
    let framed_summary = json!({"id": "s", "title": "Sum", "boundaries": [{"range": "master"}]});
    let attached = json!([
        {"title": "Only summarised", "children": {"attached": [{"title": "a"}, {"title": "b"}], "summary": [framed_summary]},
         "summaries": [{"range": "(0,1)", "topicId": "s"}]},
        {"title": "Partly summarised", "children": {"attached": [{"title": "c"}, {"title": "d"}, {"title": "e"}],
         "summary": [{"id": "s2", "title": "Sum", "boundaries": [{"range": "master"}]}]},
         "summaries": [{"range": "(1,2)", "topicId": "s2"}]}
    ]);
    let maps = xmind_maps(&xmind_json(&json_sheet("Sums", attached), &[]));
    let map = &maps[0].1;
    assert_eq!(map.centre.children[0].summaries.len(), 1);
    assert_eq!(map.centre.children[1].summaries.len(), 1);
    assert_eq!(boundary_count(map), 0, "the first child is not framed");

    let summary = |id: &str| format!(r#"<topics type="summary"><topic id="{id}"><title>Sum</title><boundaries><boundary range="master"/></boundaries></topic></topics>"#);
    let sheets = format!(
        r#"<sheet><topic><title>Centre</title><children><topics type="attached">
        <topic><title>Only summarised</title><children><topics type="attached"><topic><title>a</title></topic><topic><title>b</title></topic></topics>{}</children>
        <summaries><summary range="(0,1)" topic-id="s"/></summaries></topic>
        <topic><title>Partly summarised</title><children><topics type="attached"><topic><title>c</title></topic><topic><title>d</title></topic><topic><title>e</title></topic></topics>{}</children>
        <summaries><summary range="(1,2)" topic-id="s2"/></summaries></topic>
        </topics></children></topic></sheet>"#,
        summary("s"),
        summary("s2")
    );
    let maps = xmind_maps(&xmind_xml(&sheets, &[]));
    let map = &maps[0].1;
    assert_eq!(map.centre.children[1].summaries.len(), 1);
    assert_eq!(boundary_count(map), 0);
}
