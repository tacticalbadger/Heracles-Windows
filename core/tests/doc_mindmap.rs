//! A mind map's document: the topics side by side, each naming its parent,
//! and the map read back from it, made whole whoever wrote it.

use heracles_core::doc::mindmap::{
    Boundary, MAX_TOPIC_DEPTH, MindMap, Relation, Side, Summary, Topic, map_from_page, page_from_map, topics_from_text,
};
use heracles_core::doc::{Document, Mark, Node};
use heracles_core::{NewNote, NoteKind, Store};
use serde_json::{Value, json};

fn topic(id: &str, title: &str) -> Topic {
    Topic { id: id.into(), ..Topic::titled(title) }
}

fn content(document: &Document) -> Vec<Value> {
    let root: Value = serde_json::from_str(&document.to_json()).unwrap();
    root["content"].as_array().unwrap().clone()
}

fn read(document: Value) -> MindMap {
    MindMap::from_document(&Document::from_json(&document.to_string()).unwrap())
}

/// A topic node as another program might write it.
fn node(id: &str, parent: Option<&str>, title: &str) -> Value {
    let mut attrs = json!({"id": id});
    if let Some(parent) = parent {
        attrs["parent"] = json!(parent);
    }
    json!({"type": "mindTopic", "attrs": attrs,
           "content": [{"type": "mindTitle", "content": [{"type": "text", "text": title}]}]})
}

fn doc(nodes: Vec<Value>) -> Value {
    json!({"type": "doc", "content": nodes})
}

fn titles(topics: &[Topic]) -> Vec<String> {
    topics.iter().map(Topic::plain_title).collect()
}

/// A chain of topics `t0` to `t{length}`, each the only child of the one
/// before, built from the bottom so that nothing recurses.
fn chain(length: usize) -> Topic {
    let mut below = topic(&format!("t{length}"), &format!("t{length}"));
    for depth in (0..length).rev() {
        let mut above = topic(&format!("t{depth}"), &format!("t{depth}"));
        above.children.push(below);
        below = above;
    }
    below
}

/// How deep the deepest topic under `top` lies, `top` being depth 0.
fn deepest(top: &Topic) -> usize {
    let mut most = 0;
    let mut stack = vec![(top, 0)];
    while let Some((topic, depth)) = stack.pop() {
        most = most.max(depth);
        stack.extend(topic.children.iter().map(|child| (child, depth + 1)));
        stack.extend(topic.summaries.iter().map(|summary| (&summary.topic, depth + 1)));
    }
    most
}

#[test]
fn a_map_is_written_flat_however_deep_it_is() {
    let map = MindMap { centre: chain(100), ..MindMap::default() };
    let document = map.to_document();
    let json = document.to_json();

    let back = Document::from_json(&json).expect("a deep map is read back");
    let nodes = content(&back);
    assert_eq!(nodes.len(), 101);
    for node in &nodes {
        assert_eq!(node["type"], "mindTopic");
        let inside = node["content"].as_array().unwrap();
        assert!(inside.iter().all(|child| child["type"] != "mindTopic"), "{node}");
    }
    assert_eq!(MindMap::from_document(&back), map);

    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path()).unwrap();
    let note = store.create_note(NewNote { kind: Some(NoteKind::MindMap), ..NewNote::default() }).unwrap();
    store.save_document(&note.id, &json, None).unwrap();
}

#[test]
fn children_keep_their_order_and_name_their_parent() {
    let mut centre = topic("a", "Trip");
    let mut friday = topic("b", "Friday");
    friday.children.push(topic("e", "Ferry"));
    centre.children = vec![friday, topic("c", "Saturday"), topic("d", "Sunday")];
    let nodes = content(&MindMap { centre, ..MindMap::default() }.to_document());

    let ids: Vec<&str> = nodes.iter().map(|node| node["attrs"]["id"].as_str().unwrap()).collect();
    assert_eq!(ids, ["a", "b", "e", "c", "d"]);
    let parents: Vec<Option<&str>> = nodes.iter().map(|node| node["attrs"]["parent"].as_str()).collect();
    assert_eq!(parents, [None, Some("a"), Some("b"), Some("a"), Some("a")]);
}

#[test]
fn children_are_read_in_document_order_whatever_order_their_parents_come() {
    let map = read(doc(vec![
        node("a", None, "Trip"),
        node("e", Some("b"), "Ferry"),
        node("b", Some("a"), "Friday"),
        node("c", Some("a"), "Saturday"),
    ]));
    assert_eq!(titles(&map.centre.children), ["Friday", "Saturday"]);
    assert_eq!(titles(&map.centre.children[0].children), ["Ferry"]);
}

#[test]
fn a_new_topic_is_given_an_id_and_a_new_map_is_its_centre_alone() {
    let nodes = content(&MindMap::default().to_document());
    assert_eq!(nodes.len(), 1);
    assert_eq!(nodes[0]["type"], "mindTopic");
    assert_eq!(nodes[0]["attrs"].as_object().unwrap().len(), 1, "only the id: {}", nodes[0]);
    assert!(!nodes[0]["attrs"]["id"].as_str().unwrap().is_empty());
    assert!(nodes[0].get("content").is_none(), "no title and no note: {}", nodes[0]);
}

#[test]
fn everything_a_topic_carries_goes_out_and_comes_back() {
    let bold = Mark::new("bold");
    let mut friday = topic("b", "");
    friday.title = vec![
        Node::text("Fri", vec![bold.clone()]),
        Node::new("hardBreak"),
        Node::text("day", vec![Mark::new("link").with_attr("href", "https://example.com")]),
    ];
    friday.note = vec![
        Node::new("paragraph").with_content(vec![Node::text("Ferry at 07:40", Vec::new())]),
        Node::new("bulletList").with_content(vec![Node::new("listItem").with_content(vec![
            Node::new("paragraph").with_content(vec![Node::text("Tickets", vec![bold])]),
        ])]),
    ];
    friday.labels = vec!["booked".into(), "paid".into()];
    friday.markers = vec!["⭐".into(), "🚩".into()];
    friday.check = Some(true);
    friday.href = Some("heracles://note/1".into());
    friday.image = Some(Node::new("image").with_attr("src", "heracles-image://local/abc").with_attr("alt", "Ferry"));
    friday.folded = true;
    friday.side = Some(Side::Right);
    friday.structure = Some("org".into());
    friday.color = Some("blue".into());
    friday.children = vec![topic("c", "Car"), topic("d", "Cabin"), topic("e", "Bikes")];
    friday.summaries = vec![Summary { first: 0, last: 1, topic: topic("s", "Booked") }];
    friday.boundaries = vec![Boundary { first: 1, last: 2, title: "Aboard".into() }];

    let mut saturday = topic("g", "Saturday");
    saturday.side = Some(Side::Left);
    saturday.check = Some(false);

    let mut centre = topic("a", "Trip");
    centre.structure = Some("map".into());
    centre.children = vec![friday, saturday];

    let mut ideas = topic("f", "Ideas");
    ideas.position = Some((320.0, -140.5));
    ideas.children = vec![topic("h", "Kayak")];

    let map = MindMap {
        theme: Some("soft".into()),
        centre,
        floating: vec![ideas, topic("i", "Later")],
        relations: vec![Relation { from: "c".into(), to: "f".into(), title: "depends on".into() }],
    };
    let document = map.to_document();
    assert_eq!(MindMap::from_document(&document), map);
    assert_eq!(map.topic_count(), 10);
}

#[test]
fn a_title_is_typed_text_with_its_line_breaks() {
    let titled = Topic::titled("Book\nthe car");
    assert_eq!(
        serde_json::to_value(&titled.title).unwrap(),
        json!([{"type": "text", "text": "Book"}, {"type": "hardBreak"}, {"type": "text", "text": "the car"}])
    );
    assert_eq!(titled.plain_title(), "Book the car");
    assert!(Topic::titled("").title.is_empty());
}

#[test]
fn a_label_and_a_title_are_children_and_not_attributes() {
    let mut friday = topic("b", "Friday");
    friday.labels = vec!["booked".into()];
    friday.note = vec![Node::new("paragraph").with_content(vec![Node::text("Ferry at 07:40", Vec::new())])];
    let mut centre = topic("a", "Trip");
    centre.children = vec![friday];
    centre.boundaries = vec![Boundary { first: 0, last: 0, title: "Weekend".into() }];
    let map = MindMap {
        centre,
        relations: vec![Relation { from: "b".into(), to: "a".into(), title: "depends on".into() }],
        ..MindMap::default()
    };
    let document = map.to_document();
    let nodes = content(&document);

    assert_eq!(
        nodes[1],
        json!({"type": "mindTopic", "attrs": {"id": "b", "parent": "a"}, "content": [
            {"type": "mindTitle", "content": [{"type": "text", "text": "Friday"}]},
            {"type": "mindLabel", "content": [{"type": "text", "text": "booked"}]},
            {"type": "mindNote", "content": [
                {"type": "paragraph", "content": [{"type": "text", "text": "Ferry at 07:40"}]}]}]})
    );
    let text = document.plain_text();
    for words in ["Trip", "Friday", "booked", "Ferry at 07:40", "Weekend", "depends on"] {
        assert!(text.contains(words), "{words} in {text}");
    }
}

#[test]
fn a_summary_is_a_topic_naming_its_siblings_and_a_boundary_names_its_topics() {
    let mut saturday = topic("c", "Saturday");
    saturday.children = vec![topic("c1", "Market")];
    let mut centre = topic("a", "Trip");
    centre.children = vec![topic("b", "Friday"), saturday, topic("d", "Sunday")];
    centre.summaries = vec![Summary { first: 0, last: 1, topic: topic("s", "Away") }];
    centre.boundaries = vec![Boundary { first: 1, last: 2, title: "Booked".into() }];
    let nodes = content(&MindMap { centre, ..MindMap::default() }.to_document());

    let order: Vec<&str> = nodes.iter().map(|node| node["attrs"]["id"].as_str().unwrap()).collect();
    assert_eq!(&order[..5], ["a", "b", "c", "c1", "s"], "the summary's topic follows its run");
    assert_eq!(order[5], "d");
    assert_eq!(nodes[4]["attrs"], json!({"id": "s", "parent": "a", "summary": ["b", "c"]}));

    assert_eq!(nodes.len(), 7);
    let boundary = &nodes[6];
    assert_eq!(boundary["type"], "mindBoundary");
    assert_eq!(boundary["attrs"]["topics"], json!(["c", "d"]));
    assert!(!boundary["attrs"]["id"].as_str().unwrap().is_empty());
    assert_eq!(boundary["content"], json!([{"type": "mindTitle", "content": [{"type": "text", "text": "Booked"}]}]));
}

#[test]
fn a_value_deeper_than_the_limit_is_written_hanging_from_the_limit() {
    let mut centre = chain(103);
    let mut at = &mut centre;
    for _ in 0..99 {
        at = &mut at.children[0];
    }
    assert_eq!(at.id, "t99");
    at.children.push(topic("late", "Late"));

    let map = MindMap::from_document(&MindMap { centre, ..MindMap::default() }.to_document());
    assert_eq!(deepest(&map.centre), MAX_TOPIC_DEPTH);
    assert_eq!(map.topic_count(), 105);
    let mut at = &map.centre;
    for _ in 0..99 {
        at = &at.children[0];
    }
    let ids: Vec<&str> = at.children.iter().map(|child| child.id.as_str()).collect();
    assert_eq!(ids, ["t100", "late", "t101", "t102", "t103"]);
}

#[test]
fn a_map_written_by_something_else_is_made_whole() {
    // No topic without a parent: a centre is made for the lost ones.
    let map = read(doc(vec![node("b", Some("gone"), "Friday"), node("c", Some("b"), "Ferry")]));
    assert!(map.centre.title.is_empty());
    assert!(!map.centre.id.is_empty());
    assert_eq!(titles(&map.centre.children), ["Friday"]);
    assert_eq!(titles(&map.centre.children[0].children), ["Ferry"]);
    assert!(map.floating.is_empty());

    // A parent that is not there.
    let map = read(doc(vec![node("a", None, "Trip"), node("b", Some("gone"), "Friday"), node("f", None, "Ideas")]));
    assert_eq!(map.centre.id, "a");
    assert_eq!(titles(&map.centre.children), ["Friday"]);
    assert_eq!(titles(&map.floating), ["Ideas"]);

    // Two topics with one id, and one with none: the later one gets a new id.
    let mut unnamed = node("x", Some("a"), "Unnamed");
    unnamed["attrs"].as_object_mut().unwrap().remove("id");
    let map = read(doc(vec![
        node("a", None, "Trip"),
        node("b", Some("a"), "Friday"),
        node("b", Some("a"), "Saturday"),
        node("c", Some("b"), "Ferry"),
        unnamed,
    ]));
    let children = &map.centre.children;
    assert_eq!(titles(children), ["Friday", "Saturday", "Unnamed"]);
    assert_eq!(children[0].id, "b");
    assert_ne!(children[1].id, "b");
    assert!(!children[1].id.is_empty() && !children[2].id.is_empty());
    assert_ne!(children[1].id, children[2].id);
    assert_eq!(titles(&children[0].children), ["Ferry"], "the first keeps the id and its children");

    // A topic more than 100 deep hangs from its ancestor at the limit.
    let mut nodes = vec![node("t0", None, "t0")];
    nodes.extend((1..=102).map(|depth| node(&format!("t{depth}"), Some(&format!("t{}", depth - 1)), "deep")));
    let map = read(doc(nodes));
    assert_eq!(deepest(&map.centre), MAX_TOPIC_DEPTH);
    assert_eq!(map.topic_count(), 103);

    // A summary and a boundary keep the siblings that share the parent and
    // the side of the first they name, and take in those between.
    let mut b = node("b", Some("a"), "Friday");
    b["attrs"]["side"] = json!("right");
    let mut d = node("d", Some("a"), "Sunday");
    d["attrs"]["side"] = json!("left");
    let mut e = node("e", Some("a"), "Monday");
    e["attrs"]["side"] = json!("right");
    let mut summary = node("s", Some("a"), "Away");
    summary["attrs"]["summary"] = json!(["gone", "b", "x", "d", "e"]);
    let mut lost = node("t", Some("a"), "Lost");
    lost["attrs"]["summary"] = json!(["gone", "x"]);
    let map = read(doc(vec![
        node("a", None, "Trip"),
        b,
        node("c", Some("a"), "Saturday"),
        d,
        e,
        node("x", Some("b"), "Ferry"),
        summary,
        lost,
        json!({"type": "mindBoundary", "attrs": {"id": "g", "topics": ["zz", "x", "c"]},
               "content": [{"type": "mindTitle", "content": [{"type": "text", "text": "Booked"}]}]}),
        json!({"type": "mindBoundary", "attrs": {"id": "h", "topics": ["gone"]}}),
    ]));
    assert_eq!(titles(&map.centre.children), ["Friday", "Saturday", "Sunday", "Monday", "Lost"]);
    assert_eq!(map.centre.summaries.len(), 1);
    let away = &map.centre.summaries[0];
    assert_eq!((away.first, away.last, away.topic.plain_title().as_str()), (0, 3, "Away"));
    assert!(map.centre.summaries.iter().all(|summary| summary.topic.id != "t"), "with none left it is a topic");
    assert_eq!(map.centre.children[0].children[0].id, "x");
    assert_eq!(map.centre.children[0].boundaries, [Boundary { first: 0, last: 0, title: "Booked".into() }]);
    assert!(map.centre.boundaries.is_empty(), "the one naming no topic that is there is gone");

    // A relationship with an end that is not there, or both ends one topic.
    let map = read(doc(vec![
        node("a", None, "Trip"),
        node("b", Some("a"), "Friday"),
        json!({"type": "mindRelation", "attrs": {"id": "r1", "from": "b", "to": "gone"}}),
        json!({"type": "mindRelation", "attrs": {"id": "r2", "from": "b", "to": "b"}}),
        json!({"type": "mindRelation", "attrs": {"id": "r3", "to": "a"}}),
        json!({"type": "mindRelation", "attrs": {"id": "r4", "from": "b", "to": "a"}}),
    ]));
    assert_eq!(map.relations, [Relation { from: "b".into(), to: "a".into(), title: String::new() }]);

    // A number that is no number, or past ten million.
    let mut far = node("f", None, "Far");
    far["attrs"]["x"] = json!("left");
    far["attrs"]["y"] = json!(1e300);
    let mut near = node("g", None, "Near");
    near["attrs"]["x"] = json!(-1e300);
    let map = read(doc(vec![node("a", None, "Trip"), far, near]));
    assert_eq!(map.floating[0].position, Some((0.0, 10_000_000.0)));
    assert_eq!(map.floating[1].position, Some((-10_000_000.0, 0.0)));
}

#[test]
fn numbers_written_are_within_reach_and_rounded_to_halves() {
    let mut ideas = topic("f", "Ideas");
    ideas.position = Some((f64::NAN, 1e300));
    let mut later = topic("g", "Later");
    later.position = Some((12.3, -7.74));
    let map = MindMap { floating: vec![ideas, later], ..MindMap::default() };
    let nodes = content(&map.to_document());
    assert_eq!((&nodes[1]["attrs"]["x"], &nodes[1]["attrs"]["y"]), (&json!(0), &json!(10_000_000)));
    assert_eq!((&nodes[2]["attrs"]["x"], &nodes[2]["attrs"]["y"]), (&json!(12.5), &json!(-7.5)));
}

#[test]
fn a_chain_five_thousand_deep_is_read_and_hangs_from_the_limit() {
    let mut nodes = vec![node("t0", None, "t0")];
    nodes.extend((1..5_000).map(|depth| node(&format!("t{depth}"), Some(&format!("t{}", depth - 1)), "deep")));
    let map = read(doc(nodes));
    assert_eq!(deepest(&map.centre), MAX_TOPIC_DEPTH);
    assert_eq!(map.topic_count(), 5_000);

    let mut at = &map.centre;
    for _ in 0..99 {
        at = &at.children[0];
    }
    assert_eq!(at.id, "t99");
    assert_eq!(at.children.len(), 5_000 - 100);
    assert_eq!(at.children[1].id, "t101", "in the order met");
}

#[test]
fn a_topic_that_is_its_own_ancestor_hangs_from_the_centre() {
    let map = read(doc(vec![node("c", None, "Trip"), node("a", Some("b"), "A"), node("b", Some("a"), "B")]));
    assert_eq!(titles(&map.centre.children), ["A"]);
    assert_eq!(titles(&map.centre.children[0].children), ["B"]);
    assert_eq!(map.topic_count(), 3);

    let map = read(doc(vec![node("c", None, "Trip"), node("a", Some("a"), "A")]));
    assert_eq!(titles(&map.centre.children), ["A"]);
    assert!(map.centre.children[0].children.is_empty());
}

// A page into a map, a map into a page, and text into topics.

fn text_node(text: &str) -> Value {
    json!({"type": "text", "text": text})
}

fn para(text: &str) -> Value {
    json!({"type": "paragraph", "content": [text_node(text)]})
}

fn heading(level: u64, text: &str) -> Value {
    json!({"type": "heading", "attrs": {"level": level}, "content": [text_node(text)]})
}

fn item(text: &str, inside: Vec<Value>) -> Value {
    let mut content = vec![para(text)];
    content.extend(inside);
    json!({"type": "listItem", "content": content})
}

fn task(text: &str, checked: bool) -> Value {
    json!({"type": "taskItem", "attrs": {"checked": checked}, "content": [para(text)]})
}

fn list(kind: &str, items: Vec<Value>) -> Value {
    json!({"type": kind, "content": items})
}

fn page(blocks: Vec<Value>) -> Document {
    Document::from_json(&doc(blocks).to_string()).unwrap()
}

fn json_of(document: &Document) -> Value {
    serde_json::from_str(&document.to_json()).unwrap()
}

fn kinds(nodes: &[Node]) -> Vec<&str> {
    nodes.iter().map(|node| node.kind.as_str()).collect()
}

#[test]
fn headings_nest_by_level() {
    let document = page(vec![heading(1, "A"), heading(2, "B"), heading(3, "C"), heading(2, "D"), heading(1, "E")]);
    let map = map_from_page("Plan", &document);
    assert_eq!(map.centre.plain_title(), "Plan");
    assert_eq!(titles(&map.centre.children), ["A", "E"]);
    assert_eq!(titles(&map.centre.children[0].children), ["B", "D"]);
    assert_eq!(titles(&map.centre.children[0].children[0].children), ["C"]);
    assert!(map.centre.children[1].children.is_empty());
}

#[test]
fn a_heading_that_skips_a_level_goes_under_the_nearest_above() {
    let document = page(vec![heading(3, "Early"), heading(1, "A"), heading(3, "B"), heading(2, "C")]);
    let map = map_from_page("Plan", &document);
    assert_eq!(titles(&map.centre.children), ["Early", "A"]);
    assert_eq!(titles(&map.centre.children[1].children), ["B", "C"]);
}

#[test]
fn list_items_are_topics_under_what_they_follow() {
    let tent = item("Tent", vec![list("bulletList", vec![item("Poles", vec![]), item("Pegs", vec![])])]);
    let stove = json!({"type": "listItem", "content": [para("Stove"), para("Gas")]});
    let document = page(vec![
        list("bulletList", vec![item("Map", vec![])]),
        heading(1, "Packing"),
        list("bulletList", vec![tent, stove]),
        list("taskList", vec![task("Passport", true), task("Tickets", false)]),
        list("orderedList", vec![item("First", vec![]), item("Second", vec![])]),
    ]);
    let map = map_from_page("Trip", &document);
    assert_eq!(titles(&map.centre.children), ["Map", "Packing"]);
    let packing = &map.centre.children[1];
    assert_eq!(titles(&packing.children), ["Tent", "Stove", "Passport", "Tickets", "First", "Second"]);
    assert_eq!(titles(&packing.children[0].children), ["Poles", "Pegs"]);
    assert_eq!(packing.children[2].check, Some(true));
    assert_eq!(packing.children[3].check, Some(false));
    assert_eq!(packing.children[0].check, None);
    let note = &packing.children[1].note;
    assert_eq!(kinds(note), ["paragraph"]);
    assert_eq!(Topic { title: note[0].content.clone(), ..Topic::default() }.plain_title(), "Gas");
}

#[test]
fn everything_else_is_the_note_of_the_topic_above_it() {
    let table = json!({"type": "table", "content": [{"type": "tableRow", "content": [
        {"type": "tableCell", "content": [para("Ferry")]}]}]});
    let image = json!({"type": "image", "attrs": {"src": "heracles-image://local/abc"}});
    let document =
        page(vec![para("Intro"), heading(1, "A"), para("Words"), table.clone(), image.clone(), heading(1, "B")]);
    let map = map_from_page("Trip", &document);
    assert_eq!(kinds(&map.centre.note), ["paragraph"]);
    let a = &map.centre.children[0];
    assert_eq!(kinds(&a.note), ["paragraph", "table", "image"]);
    let read_back = page(vec![para("Words"), table, image]);
    assert_eq!(a.note, read_back.root.content);
    assert!(map.centre.children[1].note.is_empty());
}

#[test]
fn a_map_becomes_headings_then_lists() {
    let mut deep = topic("d", "D");
    deep.children.push(topic("g", "G"));
    let mut boxed = topic("e", "E");
    boxed.check = Some(false);
    let mut c = topic("c", "C");
    c.children = vec![deep, boxed, topic("f", "F")];
    let mut b = topic("b", "B");
    b.check = Some(true);
    b.children.push(c);
    let mut a = topic("a", "A");
    a.children.push(b);
    let mut centre = topic("t", "Trip");
    centre.note = vec![Node::new("paragraph").with_content(vec![Node::text("Overview", Vec::new())])];
    centre.children.push(a);

    let document = page_from_map(&MindMap { centre, ..MindMap::default() }, 3);
    let expected = doc(vec![
        para("Overview"),
        heading(1, "A"),
        heading(2, "☑ B"),
        heading(3, "C"),
        list("bulletList", vec![item("D", vec![list("bulletList", vec![item("G", vec![])])])]),
        list("taskList", vec![task("E", false)]),
        list("bulletList", vec![item("F", vec![])]),
    ]);
    assert_eq!(normalized(json_of(&document)), normalized(expected));
}

/// A document with each run of plain text joined, so that a heading's
/// checkbox and its words compare as one run.
fn normalized(mut value: Value) -> Value {
    let mut stack = vec![&mut value];
    while let Some(node) = stack.pop() {
        if let Some(content) = node.get_mut("content").and_then(Value::as_array_mut) {
            let mut joined: Vec<Value> = Vec::new();
            for child in content.drain(..) {
                let plain = |node: &Value| node["type"] == "text" && node.get("marks").is_none();
                match joined.last_mut() {
                    Some(last) if plain(last) && plain(&child) => {
                        let text = format!("{}{}", last["text"].as_str().unwrap(), child["text"].as_str().unwrap());
                        last["text"] = json!(text);
                    }
                    _ => joined.push(child),
                }
            }
            *content = joined;
            stack.extend(content.iter_mut());
        }
    }
    value
}

#[test]
fn markers_labels_links_pictures_summaries_floating_topics_and_relationships_are_written() {
    let picture = Node::new("image").with_attr("src", "heracles-image://local/abc");
    let mut a = topic("a", "A");
    a.markers = vec!["⭐".into(), "🚩".into()];
    a.labels = vec!["booked".into(), "paid".into()];
    a.href = Some("https://example.com".into());
    a.image = Some(picture);
    a.note = vec![Node::new("paragraph").with_content(vec![Node::text("Words", Vec::new())])];
    a.children = vec![topic("x", "X"), topic("y", "Y")];
    a.summaries = vec![Summary { first: 0, last: 1, topic: topic("s", "Both") }];
    let mut centre = topic("t", "Trip");
    centre.children.push(a);
    let mut ideas = topic("i", "Ideas");
    ideas.children.push(topic("k", "Kayak"));
    let map = MindMap {
        centre,
        floating: vec![ideas],
        relations: vec![
            Relation { from: "x".into(), to: "i".into(), title: "depends on".into() },
            Relation { from: "y".into(), to: "a".into(), title: String::new() },
        ],
        ..MindMap::default()
    };

    let document = page_from_map(&map, 1);
    let link = json!([{"type": "link", "attrs": {"href": "https://example.com"}}]);
    let expected = doc(vec![
        json!({"type": "heading", "attrs": {"level": 1}, "content": [
            text_node("⭐ 🚩 "),
            {"type": "text", "text": "A", "marks": link},
            text_node("  "),
            {"type": "text", "text": "booked, paid", "marks": [{"type": "italic"}]}]}),
        json!({"type": "image", "attrs": {"src": "heracles-image://local/abc"}}),
        para("Words"),
        list("bulletList", vec![item("X", vec![]), item("Y", vec![]), item("Summary: Both", vec![])]),
        json!({"type": "horizontalRule"}),
        heading(1, "Ideas"),
        list("bulletList", vec![item("Kayak", vec![])]),
        list("bulletList", vec![item("X → Ideas: depends on", vec![]), item("Y → A", vec![])]),
    ]);
    assert_eq!(normalized(json_of(&document)), normalized(expected));
}

#[test]
fn a_page_made_a_map_and_back_keeps_its_headings_and_lists() {
    let blocks = vec![
        heading(1, "Packing"),
        list(
            "bulletList",
            vec![item("Tent", vec![list("bulletList", vec![item("Poles", vec![])])]), item("Stove", vec![])],
        ),
        list("taskList", vec![task("Passport", true)]),
        heading(1, "Food"),
        para("Bread"),
        list("bulletList", vec![item("Eggs", vec![])]),
    ];
    let map = map_from_page("Trip", &page(blocks.clone()));
    let back = page_from_map(&map, 1);
    assert_eq!(json_of(&back), doc(blocks));
}

#[test]
fn with_no_heading_levels_the_top_is_a_list() {
    let mut a = topic("a", "A");
    a.children.push(topic("b", "B"));
    let mut centre = topic("t", "Trip");
    centre.children = vec![a, topic("c", "C")];
    let document = page_from_map(&MindMap { centre, ..MindMap::default() }, 0);
    let expected = doc(vec![list(
        "bulletList",
        vec![item("A", vec![list("bulletList", vec![item("B", vec![])])]), item("C", vec![])],
    )]);
    assert_eq!(json_of(&document), expected);
}

#[test]
fn a_map_sixty_deep_becomes_a_page_that_is_saved_and_holds_every_title() {
    let map = MindMap { centre: chain(60), ..MindMap::default() };
    let document = page_from_map(&map, 3);

    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path()).unwrap();
    let note = store.create_note(NewNote::default()).unwrap();
    store.save_document(&note.id, &document.to_json(), None).unwrap();
    let stored = store.get_document(&note.id).unwrap().unwrap().content;
    let text = Document::from_json(&stored).unwrap().plain_text();
    let lines: Vec<&str> = text.lines().collect();
    for depth in 1..=60 {
        assert!(lines.contains(&format!("t{depth}").as_str()), "t{depth} in {text}");
    }
}

/// The titles of topics and of everything under them, each indented by its
/// depth, so that a test can say the whole tree in one string.
fn outline(topics: &[Topic]) -> String {
    let mut lines = Vec::new();
    let mut stack: Vec<(&Topic, usize)> = topics.iter().rev().map(|topic| (topic, 0)).collect();
    while let Some((topic, depth)) = stack.pop() {
        let check = match topic.check {
            Some(true) => "[x] ",
            Some(false) => "[ ] ",
            None => "",
        };
        lines.push(format!("{}{check}{}", "  ".repeat(depth), topic.plain_title()));
        stack.extend(topic.children.iter().rev().map(|child| (child, depth + 1)));
    }
    lines.join("\n")
}

#[test]
fn text_indented_with_tabs_becomes_topics_by_its_indent() {
    let topics = topics_from_text("A\n\tB\n\t\tC\n    D\nE");
    assert_eq!(outline(&topics), "A\n  B\n    C\n  D\nE");
}

#[test]
fn text_indented_with_spaces_becomes_topics_by_its_indent() {
    let topics = topics_from_text("A\n  B\n\n    C\n  D\n   \nE\n");
    assert_eq!(outline(&topics), "A\n  B\n    C\n  D\nE");
}

#[test]
fn list_marks_are_stripped_from_text() {
    let topics = topics_from_text("- A\n  * B\n  + C\n1. D\n2) E\n-F");
    assert_eq!(outline(&topics), "A\n  B\n  C\nD\nE\n-F");
}

#[test]
fn a_ticked_box_in_text_is_a_checkbox() {
    let topics = topics_from_text("- [x] Done\n- [ ] Not yet\n- [X] Also done\n- Plain");
    assert_eq!(outline(&topics), "[x] Done\n[ ] Not yet\n[x] Also done\nPlain");
}

#[test]
fn headings_in_text_hold_the_lines_under_them() {
    let topics = topics_from_text("## Trip\n- Friday\n  - Ferry\n### Saturday\nWalk\n## Home");
    assert_eq!(outline(&topics), "Trip\n  Friday\n    Ferry\n  Saturday\n    Walk\nHome");
}

#[test]
fn a_line_indented_less_than_any_before_it_is_at_the_top() {
    let topics = topics_from_text("    A\n        B\n  C\n      D");
    assert_eq!(outline(&topics), "A\n  B\nC\n  D");
}

#[test]
fn a_single_line_is_a_single_topic() {
    assert_eq!(outline(&topics_from_text("Hello")), "Hello");
    assert!(topics_from_text("").is_empty());
    assert!(topics_from_text("\n  \n").is_empty());
}

#[test]
fn text_indented_further_on_every_line_hangs_from_the_limit() {
    // Each line indented one more than the last, as deep as a test can write
    // it quickly: the walk is the same at any depth.
    let text: String = (0..5_000).map(|depth| format!("{}line {depth}\n", " ".repeat(depth))).collect();
    let topics = topics_from_text(&text);
    let centre = Topic { children: topics, ..Topic::default() };
    assert_eq!(deepest(&centre), MAX_TOPIC_DEPTH);
    let mut at = &centre;
    for _ in 0..99 {
        at = &at.children[0];
    }
    assert_eq!(at.plain_title(), "line 98");
    assert_eq!(titles(&at.children[..2]), ["line 99", "line 100"], "in the order written");
    let map = MindMap { centre, ..MindMap::default() };
    assert_eq!(map.topic_count(), 5_001);
    let back = MindMap::from_document(&Document::from_json(&map.to_document().to_json()).unwrap());
    assert_eq!(back.topic_count(), 5_001);
    assert_eq!(deepest(&back.centre), MAX_TOPIC_DEPTH);
}
