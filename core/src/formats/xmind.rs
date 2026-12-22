//! XMind maps: `.xmind`, a zip holding `content.json` (XMind since 2019)
//! or `content.xml` (XMind 8 and before). When a file holds both, the JSON
//! is read: a current XMind writes the XML only to tell an old one to
//! update.
//!
//! What comes in, from either: each sheet as a map named for its title, its
//! centre and every topic under it in its order, with its title, its note
//! (a current file's note as HTML, else as plain text, a paragraph to a
//! line), its labels, its link when it leads to the web or to mail, its
//! picture, folding and shape; the markers that have an emoji saying the
//! same, and a task marker as the checkbox; floating topics and where they
//! float; summaries, boundaries and relationships with their words; how
//! many main topics are on the right; and callouts, as further children.
//!
//! Left out: styles and themes, links to another topic or to a file,
//! attachments, comments, equations, audio, the other markers, and any
//! picture in a note: the editor would fetch one from the web whenever the
//! note was shown, and one named from the note means nothing outside the
//! file.
//!
//! A current file is JSON, which `serde_json` reads by recursing. Its
//! nesting is measured before anything is parsed and a file nested too deep
//! is refused; one that passes is parsed, walked and let go on a thread
//! with a stack made for it. Nothing here recurses over a file's nesting:
//! each shape is walked with a stack of its own.

use super::zip::Archive;
use super::{ReadError, paragraphs, web_link, xml};
use crate::doc::Node;
use crate::doc::html::{HtmlOptions, html_to_doc};
use crate::doc::mindmap::{CUT_NOTICE, MAX_TOPICS, MapBuilder, MindMap, Relation, Room, Side, Topic};
use roxmltree::Node as Xml;
use serde::Deserialize;
use serde_json::Value;
use std::collections::{HashMap, HashSet};

const KIND: ReadError = ReadError::NotThisKind("an XMind file");

/// The deepest a current file's brackets may nest: a topic is three levels
/// of them, so this is a map of about a thousand topics deep, ten times
/// what a map holds.
const MAX_NESTING: usize = 3_000;

/// The stack of the thread a current file is read on. Parsing and letting
/// go of `MAX_NESTING` levels takes a small part of it.
const JSON_STACK_BYTES: usize = 256 << 20;

/// The largest picture read from a file.
const MAX_PICTURE_BYTES: usize = 64 * 1024 * 1024;

/// The extension that says how many main topics are on the right.
const UNBALANCED: &str = "org.xmind.ui.map.unbalanced";

/// XMind's markers that each stand for one emoji, whatever their colour.
const MARKER_FAMILIES: &[(&str, &str)] = &[("flag-", "🚩"), ("star-", "⭐"), ("people-", "👤"), ("tag-", "🏷️")];

/// XMind's other markers that have an emoji saying the same.
const MARKERS: &[(&str, &str)] = &[
    ("smiley-smile", "🙂"),
    ("smiley-laugh", "😄"),
    ("smiley-angry", "😠"),
    ("smiley-cry", "😢"),
    ("smiley-surprise", "😮"),
    ("smiley-boring", "😐"),
    ("smiley-embarrass", "😳"),
    ("arrow-up", "⬆️"),
    ("arrow-up-right", "↗️"),
    ("arrow-right", "➡️"),
    ("arrow-down-right", "↘️"),
    ("arrow-down", "⬇️"),
    ("arrow-down-left", "↙️"),
    ("arrow-left", "⬅️"),
    ("arrow-up-left", "↖️"),
    ("arrow-refresh", "🔄"),
    ("symbol-plus", "➕"),
    ("symbol-minus", "➖"),
    ("symbol-question", "❓"),
    ("symbol-exclam", "❗"),
    ("symbol-info", "ℹ️"),
    ("symbol-wrong", "❌"),
    ("symbol-right", "✅"),
    ("symbol-attention", "⚠️"),
    ("symbol-pin", "📌"),
    ("c_symbol_like", "👍"),
    ("c_symbol_dislike", "👎"),
    ("c_symbol_heart", "❤️"),
    ("c_symbol_telephone", "📞"),
    ("c_symbol_pen", "✏️"),
    ("c_symbol_music", "🎵"),
];

/// Each sheet with its title. `keep` stores a picture and gives its address.
pub fn xmind_to_maps(
    bytes: &[u8],
    keep: &mut dyn FnMut(&[u8], &str) -> Option<String>,
) -> Result<Vec<(String, MindMap)>, ReadError> {
    let archive = Archive::open(bytes).map_err(|_| KIND)?;
    let mut maps = if let Some(json) = archive.read("content.json")? {
        json_maps(&json)?
    } else if let Some(content) = archive.read("content.xml")? {
        xml_maps(&content)?
    } else {
        return Err(KIND);
    };
    keep_pictures(&mut maps, &archive, keep);
    Ok(maps)
}

// What both shapes share.

enum NoteText {
    None,
    Html(String),
    Plain(String),
}

/// A topic of either shape as the file gives it: its own fields, and the
/// nodes of the file that hold what is under it.
struct Read<N> {
    id: String,
    title: String,
    note: NoteText,
    labels: Vec<String>,
    markers: Vec<String>,
    href: Option<String>,
    /// The part of the archive its picture is in.
    picture: Option<String>,
    folded: bool,
    structure: Option<String>,
    position: Option<(f64, f64)>,
    right_number: Option<usize>,
    attached: Vec<N>,
    detached: Vec<N>,
    summary_topics: Vec<N>,
    callouts: Vec<N>,
    /// The run of each of `summary_topics`, as written, by its topic's id.
    /// Only those topics' runs are kept, so a topic is matched to its run
    /// at once, however many entries of other kinds the file holds.
    summaries: HashMap<String, String>,
    /// Each boundary's run as written, and its words: no more than an
    /// import keeps.
    boundaries: Vec<(String, String)>,
}

/// A sheet as the file gives it: its title, its centre, its relationships.
type Sheet<N> = (Option<String>, Option<N>, Vec<Relation>);

/// The map of each sheet, until the file has given all an import reads.
fn read_sheets<N: Copy>(sheets: Vec<Sheet<N>>, parts: impl Fn(N) -> Read<N>) -> Vec<(String, MindMap)> {
    let mut maps: Vec<(String, MindMap)> = Vec::new();
    let mut room = Room::IMPORT;
    for (number, (title, centre, relations)) in sheets.into_iter().enumerate() {
        if room.topics == 0 {
            // The sheets before filled what an import reads to the topic,
            // and this one is not read.
            if let Some((_, last)) = maps.last_mut() {
                last.floating.push(Topic::titled(CUT_NOTICE));
            }
            break;
        }
        let title = title.map(|title| title.trim().to_string()).filter(|title| !title.is_empty());
        let name = title.unwrap_or_else(|| format!("Sheet {}", number + 1));
        let builder = match centre {
            Some(centre) => read_map(centre, &parts, room),
            None => MapBuilder::with_room(Topic { structure: Some("map".into()), ..Topic::default() }, room),
        };
        let cut = builder.is_cut();
        let (map, left) = builder.finish_with_room(relations);
        room = left;
        maps.push((name, map));
        if cut {
            break;
        }
    }
    maps
}

/// One sheet's topics, read with a stack of its own, holding no more than
/// `room`.
fn read_map<N: Copy>(centre: N, parts: &impl Fn(N) -> Read<N>, room: Room) -> MapBuilder {
    let read = parts(centre);
    let mut builder = MapBuilder::with_room(topic_of(&read, true), room);
    // Each topic whose children are due to be added, the next one last.
    let mut stack: Vec<(Read<N>, usize)> = vec![(read, MapBuilder::CENTRE)];
    'reading: while let Some((read, index)) = stack.pop() {
        let mut next = Vec::new();
        for &node in &read.attached {
            let child = parts(node);
            let Some(at) = builder.add(index, topic_of(&child, false)) else { break 'reading };
            next.push((child, at));
        }
        if index == MapBuilder::CENTRE {
            set_sides(&mut builder, &read, &next);
        }
        // A run counts the attached children alone. They are all added by
        // now and nothing else yet, so the builder holds what the run names.
        let count = next.len();
        for (range, title) in &read.boundaries {
            if range.trim() == "master" {
                // XMind's boundary on one topic goes round it and all under
                // it. On the centre or a floating topic it is left out.
                builder.frame(index, title.clone());
            } else if let Some((first, last)) = run(range, count) {
                builder.bound(index, first, last, title.clone());
            }
        }
        for &node in &read.summary_topics {
            let child = parts(node);
            let topic = topic_of(&child, false);
            let named = read.summaries.get(&child.id).filter(|_| !child.id.is_empty());
            let added = match named.and_then(|range| run(range, count)) {
                Some((first, last)) => builder.add_summary(index, first, last, topic),
                None => builder.add(index, topic),
            };
            let Some(at) = added else { break 'reading };
            next.push((child, at));
        }
        for &node in &read.callouts {
            let child = parts(node);
            let Some(at) = builder.add(index, topic_of(&child, false)) else { break 'reading };
            next.push((child, at));
        }
        for &node in &read.detached {
            let child = parts(node);
            let Some(at) = builder.add_floating(topic_of(&child, false)) else { break 'reading };
            next.push((child, at));
        }
        stack.extend(next.into_iter().rev());
    }
    builder
}

/// The first `right-number` main topics on the right and the rest on the
/// left; with no number, on a map, the first half rounded up on the right.
fn set_sides<N>(builder: &mut MapBuilder, centre: &Read<N>, mains: &[(Read<N>, usize)]) {
    let is_map = builder.topic(MapBuilder::CENTRE).structure.as_deref() == Some("map");
    let right = match centre.right_number {
        Some(right) => right,
        None if is_map => mains.len().div_ceil(2),
        None => return,
    };
    for (place, (_, index)) in mains.iter().enumerate() {
        builder.topic(*index).side = Some(if place < right { Side::Right } else { Side::Left });
    }
}

/// A run written `(first,last)`, cut to the `count` children there are.
/// `None` for one that is not a run or starts past the last child.
fn run(range: &str, count: usize) -> Option<(usize, usize)> {
    let inner = range.trim().strip_prefix('(')?.strip_suffix(')')?;
    let (first, last) = inner.split_once(',')?;
    let first: usize = first.trim().parse().ok()?;
    let last: usize = last.trim().parse().ok()?;
    (first <= last && first < count).then(|| (first, last.min(count - 1)))
}

/// One topic, without what is under it. Its picture is the name of a part
/// of the archive until `keep_pictures` reads it.
fn topic_of<N>(read: &Read<N>, centre: bool) -> Topic {
    let mut topic = Topic::titled(&read.title);
    topic.id = read.id.clone();
    topic.note = match &read.note {
        NoteText::Html(html) => html_note(html),
        NoteText::Plain(text) => paragraphs(text),
        NoteText::None => Vec::new(),
    };
    topic.labels = read.labels.iter().filter(|label| !label.trim().is_empty()).cloned().collect();
    for id in &read.markers {
        match marker(id) {
            Some(Marker::Check(done)) => topic.check = Some(done),
            Some(Marker::Emoji(emoji)) if !topic.markers.contains(&emoji) => topic.markers.push(emoji),
            _ => {}
        }
    }
    topic.href = read.href.as_deref().and_then(web_link);
    topic.image = read.picture.as_deref().map(image_node);
    topic.folded = read.folded;
    topic.structure = match &read.structure {
        Some(class) => Some(shape(class).to_string()),
        None if centre => Some("map".to_string()),
        None => None,
    };
    topic.position = read.position;
    topic
}

/// A note's HTML as blocks. XMind ends a line of a note with a break, and
/// a blank line with two, inside the line's division: the breaks at the
/// end of a paragraph are left out, as the blank lines at the end of a
/// plain note are. A picture is left out, and a block it leaves empty.
fn html_note(html: &str) -> Vec<Node> {
    let mut blocks = without_pictures(html_to_doc(html, HtmlOptions { collapse_deep_headings: true }).root.content);
    for block in blocks.iter_mut().filter(|block| block.kind == "paragraph") {
        while block.content.last().is_some_and(|run| run.kind == "hardBreak") {
            block.content.pop();
        }
    }
    if is_blank(&blocks) { Vec::new() } else { blocks }
}

/// Whether blocks hold no words and nothing else: only empty paragraphs
/// and headings, line breaks, and what holds nothing but those.
fn is_blank(blocks: &[Node]) -> bool {
    let mut stack: Vec<&Node> = blocks.iter().collect();
    while let Some(node) = stack.pop() {
        if node.text.as_deref().is_some_and(|text| !text.trim().is_empty()) {
            return false;
        }
        let empty_leaf = matches!(node.kind.as_str(), "paragraph" | "heading" | "hardBreak" | "text");
        if node.content.is_empty() && !empty_leaf {
            return false;
        }
        stack.extend(&node.content);
    }
    true
}

/// A node whose content is being sorted: what is still to be looked at,
/// last first, what is kept, and whether a picture was taken out of it.
struct Sorting {
    node: Node,
    pending: Vec<Node>,
    kept: Vec<Node>,
    lost: bool,
}

impl Sorting {
    fn new(mut node: Node) -> Sorting {
        let mut pending = std::mem::take(&mut node.content);
        pending.reverse();
        Sorting { node, pending, kept: Vec::new(), lost: false }
    }
}

/// `blocks` with every `image` taken out at any depth, and every node
/// left empty by that taken out too, walked with a stack of its own.
fn without_pictures(blocks: Vec<Node>) -> Vec<Node> {
    let mut stack = vec![Sorting::new(Node::new("doc").with_content(blocks))];
    loop {
        let top = stack.last_mut().expect("the root is the last to be finished");
        if let Some(child) = top.pending.pop() {
            if child.kind == "image" {
                top.lost = true;
            } else {
                stack.push(Sorting::new(child));
            }
            continue;
        }
        let Sorting { mut node, kept, lost, .. } = stack.pop().expect("the stack is not empty");
        let emptied = lost && kept.is_empty();
        node.content = kept;
        match stack.last_mut() {
            Some(parent) if emptied => parent.lost = true,
            Some(parent) => parent.kept.push(node),
            None => return node.content,
        }
    }
}

fn image_node(src: &str) -> Node {
    Node::new("image").with_attr("src", src).with_attr("alt", Value::Null).with_attr("title", Value::Null)
}

/// The shape a structure class names.
fn shape(class: &str) -> &'static str {
    if class.contains("logic.left") || class.contains("brace.left") {
        "left"
    } else if class.contains("logic") || class.contains("brace") {
        "right"
    } else if class.contains("org-chart") {
        "org"
    } else if class.contains("tree") {
        "tree"
    } else if class.contains("fishbone") {
        "fishbone"
    } else if class.contains("timeline") {
        "timeline"
    } else {
        "map"
    }
}

enum Marker {
    Emoji(String),
    Check(bool),
}

fn marker(id: &str) -> Option<Marker> {
    if let Some(number) = id.strip_prefix("priority-") {
        let digit = matches!(number.as_bytes(), [b'1'..=b'9']);
        return digit.then(|| Marker::Emoji(format!("{number}\u{FE0F}\u{20E3}")));
    }
    if id == "task-done" {
        return Some(Marker::Check(true));
    }
    if id.starts_with("task-") {
        return Some(Marker::Check(false));
    }
    let family = MARKER_FAMILIES.iter().find(|(prefix, _)| id.starts_with(prefix));
    let named = family.or_else(|| MARKERS.iter().find(|(name, _)| *name == id));
    named.map(|(_, emoji)| Marker::Emoji(emoji.to_string()))
}

/// The part of the archive a picture's `xap:` address names.
fn part_of(src: &str) -> Option<String> {
    src.strip_prefix("xap:").filter(|part| !part.is_empty()).map(String::from)
}

/// Read each topic's picture from the archive and hand it to `keep`. One
/// that is not a kind of picture, is not in the archive, is too large, or
/// is not kept is left out. A part used by several topics is read once.
fn keep_pictures(
    maps: &mut [(String, MindMap)],
    archive: &Archive,
    keep: &mut dyn FnMut(&[u8], &str) -> Option<String>,
) {
    let mut kept: HashMap<String, Option<String>> = HashMap::new();
    for (_, map) in maps.iter_mut() {
        let mut stack: Vec<&mut Topic> = vec![&mut map.centre];
        stack.extend(map.floating.iter_mut());
        while let Some(topic) = stack.pop() {
            if let Some(image) = topic.image.take() {
                let part = image.attrs.get("src").and_then(Value::as_str).unwrap_or_default().to_string();
                let address = kept.entry(part).or_insert_with_key(|part| picture(archive, part, keep));
                topic.image = address.as_deref().map(image_node);
            }
            let Topic { children, summaries, .. } = topic;
            stack.extend(children.iter_mut());
            stack.extend(summaries.iter_mut().map(|summary| &mut summary.topic));
        }
    }
}

fn picture(archive: &Archive, part: &str, keep: &mut dyn FnMut(&[u8], &str) -> Option<String>) -> Option<String> {
    let mime = crate::transfer::image_mime(part.rsplit_once('.')?.1)?;
    let bytes = archive.read_within(part, MAX_PICTURE_BYTES).ok()??;
    keep(&bytes, mime)
}

// A current file: content.json.

fn json_maps(json: &[u8]) -> Result<Vec<(String, MindMap)>, ReadError> {
    let json = json.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(json);
    if nested_too_deep(json) {
        return Err(ReadError::damaged("nested too deep to read"));
    }
    // The parse, the walk and the letting go of what was parsed all recurse
    // as deep as the file nests, so all three are done on this thread.
    std::thread::scope(|scope| {
        let reader = std::thread::Builder::new()
            .stack_size(JSON_STACK_BYTES)
            .spawn_scoped(scope, || read_json(json))
            .map_err(|_| ReadError::damaged("there was no room to read it"))?;
        reader.join().unwrap_or_else(|_| Err(ReadError::damaged("its content could not be read")))
    })
}

/// Whether the brackets of `json` nest deeper than `MAX_NESTING`, those in
/// strings left out.
fn nested_too_deep(json: &[u8]) -> bool {
    let mut depth = 0usize;
    let mut in_string = false;
    let mut escaped = false;
    for &byte in json {
        if in_string {
            if escaped {
                escaped = false;
            } else if byte == b'\\' {
                escaped = true;
            } else if byte == b'"' {
                in_string = false;
            }
            continue;
        }
        match byte {
            b'"' => in_string = true,
            b'[' | b'{' => {
                depth += 1;
                if depth > MAX_NESTING {
                    return true;
                }
            }
            b']' | b'}' => depth = depth.saturating_sub(1),
            _ => {}
        }
    }
    false
}

fn read_json(json: &[u8]) -> Result<Vec<(String, MindMap)>, ReadError> {
    let unreadable = |error: serde_json::Error| ReadError::damaged(format!("its content could not be read ({error})"));
    let mut deserializer = serde_json::Deserializer::from_slice(json);
    // The nesting was measured above.
    deserializer.disable_recursion_limit();
    let value = Value::deserialize(&mut deserializer).map_err(unreadable)?;
    deserializer.end().map_err(unreadable)?;
    let Some(sheets) = value.as_array().filter(|sheets| !sheets.is_empty()) else { return Err(KIND) };
    let sheets: Vec<Sheet<&Value>> = sheets
        .iter()
        .map(|sheet| {
            let relations = json_list(sheet.get("relationships"))
                .into_iter()
                .map(|relation| Relation {
                    from: json_text(relation.get("end1Id")),
                    to: json_text(relation.get("end2Id")),
                    title: json_text(relation.get("title")),
                })
                .collect();
            let title = sheet.get("title").and_then(Value::as_str).map(String::from);
            (title, Some(sheet.get("rootTopic").unwrap_or(&Value::Null)), relations)
        })
        .collect();
    Ok(read_sheets(sheets, json_read))
}

/// A string, or empty for anything else.
fn json_text(value: Option<&Value>) -> String {
    value.and_then(Value::as_str).unwrap_or_default().to_string()
}

/// The items of an array, or none for anything else.
fn json_list(value: Option<&Value>) -> Vec<&Value> {
    value.and_then(Value::as_array).map(|items| items.iter().collect()).unwrap_or_default()
}

/// The run of each of `topics` that has one, by its id, from `entries` of
/// a topic id and a run. The first entry for a topic is its run.
fn runs_of<'a, N: Copy>(
    topics: &[N],
    id_of: impl Fn(N) -> Option<&'a str>,
    entries: impl Iterator<Item = (&'a str, &'a str)>,
) -> HashMap<String, String> {
    let ids: HashSet<&str> = topics.iter().filter_map(|&topic| id_of(topic)).filter(|id| !id.is_empty()).collect();
    let mut runs = HashMap::new();
    for (id, range) in entries {
        if ids.contains(id) {
            runs.entry(id.to_string()).or_insert_with(|| range.to_string());
        }
    }
    runs
}

fn json_read(topic: &Value) -> Read<&Value> {
    let children = topic.get("children");
    let group = |name: &str| json_list(children.and_then(|children| children.get(name)));
    let notes = topic.get("notes");
    let note_of = |pointer: &str| notes.and_then(|notes| notes.pointer(pointer)).and_then(Value::as_str).map(String::from);
    let note = match (note_of("/realHTML/content"), note_of("/plain/content")) {
        (Some(html), _) => NoteText::Html(html),
        (None, Some(text)) => NoteText::Plain(text),
        (None, None) => NoteText::None,
    };
    let number = |value: Option<&Value>| value.and_then(Value::as_f64).unwrap_or(0.0);
    let right_number = json_list(topic.get("extensions"))
        .into_iter()
        .filter(|extension| extension.get("provider").and_then(Value::as_str) == Some(UNBALANCED))
        .flat_map(|extension| json_list(extension.get("content")))
        .find(|item| item.get("name").and_then(Value::as_str) == Some("right-number"))
        .and_then(|item| item.get("content"))
        .and_then(|content| content.as_str().and_then(|text| text.trim().parse().ok()).or_else(|| content.as_u64()))
        .map(|right| usize::try_from(right).unwrap_or(usize::MAX));
    let strings = |value: Option<&Value>| json_list(value).into_iter().filter_map(Value::as_str).map(String::from).collect();
    Read {
        id: json_text(topic.get("id")),
        title: json_text(topic.get("title")),
        note,
        labels: strings(topic.get("labels")),
        markers: json_list(topic.get("markers"))
            .into_iter()
            .filter_map(|marker| marker.get("markerId").and_then(Value::as_str))
            .map(String::from)
            .collect(),
        href: topic.get("href").and_then(Value::as_str).map(String::from),
        picture: topic.pointer("/image/src").and_then(Value::as_str).and_then(part_of),
        folded: topic.get("branch").and_then(Value::as_str) == Some("folded"),
        structure: topic.get("structureClass").and_then(Value::as_str).map(String::from),
        position: topic
            .get("position")
            .filter(|position| position.is_object())
            .map(|position| (number(position.get("x")), number(position.get("y")))),
        right_number,
        attached: group("attached"),
        detached: group("detached"),
        summary_topics: group("summary"),
        callouts: group("callout"),
        summaries: runs_of(
            &group("summary"),
            |node| node.get("id").and_then(Value::as_str),
            json_list(topic.get("summaries")).into_iter().filter_map(|summary| {
                Some((summary.get("topicId")?.as_str()?, summary.get("range")?.as_str()?))
            }),
        ),
        boundaries: json_list(topic.get("boundaries"))
            .into_iter()
            .filter_map(|boundary| Some((boundary.get("range")?.as_str()?.to_string(), json_text(boundary.get("title")))))
            .take(MAX_TOPICS)
            .collect(),
    }
}

// XMind 8: content.xml.

fn xml_maps(content: &[u8]) -> Result<Vec<(String, MindMap)>, ReadError> {
    let text = xml::text(content);
    let document = xml::parse(&text)?;
    let root = document.root_element();
    if root.tag_name().name() != "xmap-content" || xml::child(root, "sheet").is_none() {
        return Err(KIND);
    }
    let sheets: Vec<Sheet<Xml>> = xml::children(root, "sheet")
        .map(|sheet| {
            let relations = xml::child(sheet, "relationships")
                .into_iter()
                .flat_map(|relationships| xml::children(relationships, "relationship"))
                .map(|relation| Relation {
                    from: relation.attribute("end1").unwrap_or_default().to_string(),
                    to: relation.attribute("end2").unwrap_or_default().to_string(),
                    title: xml::child(relation, "title").map(own_text).unwrap_or_default(),
                })
                .collect();
            (xml::child(sheet, "title").map(own_text), xml::child(sheet, "topic"), relations)
        })
        .collect();
    Ok(read_sheets(sheets, xml_read))
}

/// The text directly inside an element.
fn own_text(node: Xml) -> String {
    node.children().filter(|child| child.is_text()).filter_map(|child| child.text()).collect()
}

/// The elements `inner` inside the element `outer` inside `node`, as XMind
/// 8 writes a list: `<labels><label>…</label></labels>`.
fn listed<'a, 'input>(node: Xml<'a, 'input>, outer: &'static str, inner: &'static str) -> Vec<Xml<'a, 'input>> {
    xml::children(node, outer).flat_map(|list| xml::children(list, inner)).collect()
}

/// The topics of one `type` among a topic's children.
fn topics_of<'a, 'input>(topic: Xml<'a, 'input>, kind: &str) -> Vec<Xml<'a, 'input>> {
    listed(topic, "children", "topics")
        .into_iter()
        .filter(|topics| topics.attribute("type") == Some(kind))
        .flat_map(|topics| xml::children(topics, "topic"))
        .collect()
}

fn xml_read<'a, 'input>(topic: Xml<'a, 'input>) -> Read<Xml<'a, 'input>> {
    let number = |node: Xml, name: &str| {
        let number = xml::attribute(node, name).and_then(|value| value.trim().parse::<f64>().ok()).unwrap_or(0.0);
        if number.is_finite() { number } else { 0.0 }
    };
    let right_number = listed(topic, "extensions", "extension")
        .into_iter()
        .filter(|extension| extension.attribute("provider") == Some(UNBALANCED))
        .flat_map(|extension| listed(extension, "content", "right-number"))
        .find_map(|right| own_text(right).trim().parse().ok());
    let note = listed(topic, "notes", "plain").first().map_or(NoteText::None, |plain| NoteText::Plain(own_text(*plain)));
    let summary_topics = topics_of(topic, "summary");
    Read {
        id: topic.attribute("id").unwrap_or_default().to_string(),
        title: xml::child(topic, "title").map(own_text).unwrap_or_default(),
        note,
        labels: listed(topic, "labels", "label").into_iter().map(own_text).collect(),
        markers: listed(topic, "marker-refs", "marker-ref")
            .into_iter()
            .filter_map(|marker| xml::attribute(marker, "marker-id"))
            .map(String::from)
            .collect(),
        href: xml::attribute(topic, "href").map(String::from),
        picture: xml::child(topic, "img").and_then(|image| xml::attribute(image, "src")).and_then(part_of),
        folded: topic.attribute("branch") == Some("folded"),
        structure: topic.attribute("structure-class").map(String::from),
        position: xml::child(topic, "position").map(|position| (number(position, "x"), number(position, "y"))),
        right_number,
        attached: topics_of(topic, "attached"),
        detached: topics_of(topic, "detached"),
        summary_topics: summary_topics.clone(),
        callouts: topics_of(topic, "callout"),
        summaries: runs_of(
            &summary_topics,
            |node: Xml<'a, 'input>| node.attribute("id"),
            listed(topic, "summaries", "summary")
                .into_iter()
                .filter_map(|summary| Some((summary.attribute("topic-id")?, summary.attribute("range")?))),
        ),
        boundaries: listed(topic, "boundaries", "boundary")
            .into_iter()
            .filter_map(|boundary| {
                let range = boundary.attribute("range")?.to_string();
                Some((range, xml::child(boundary, "title").map(own_text).unwrap_or_default()))
            })
            .take(MAX_TOPICS)
            .collect(),
    }
}
