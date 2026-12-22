//! A mind map: its topics as values, and the document a map is stored as.
//!
//! In the document the topics lie side by side at the top level, each naming
//! its parent, so that the stored JSON is three levels deep however deep the
//! map is: stored JSON is read back with a nesting limit of 128. The core
//! reads and writes a map here for its own conversions and imports; the app
//! keeps its own model of the same document, and the two agree through the
//! stored JSON alone.
//!
//! A page is made into a map, a map into a page, and lines of text into
//! topics here too.
//!
//! Nothing here recurses over a map's own nesting. Both directions walk with
//! a stack of their own, and a map is at most `MAX_TOPIC_DEPTH` deep, so that
//! a map written by something else cannot run the stack out. The same holds
//! for a page's lists and a text's indents when they are made into topics.

use super::{Document, Mark, Node};
use serde_json::Value;
use std::collections::{HashMap, HashSet};

/// How deep a topic may lie, the centre and a floating topic being depth 0.
pub const MAX_TOPIC_DEPTH: usize = 100;

/// How many topics an import reads.
pub const MAX_TOPICS: usize = 20_000;

/// The furthest a number reaches either way. Nothing a person draws comes
/// near it, and it keeps a hostile number from breaking a layout.
const NUMBER_LIMIT: f64 = 10_000_000.0;

const STRUCTURES: [&str; 7] = ["map", "right", "left", "org", "tree", "timeline", "fishbone"];

/// The whiteboard's colours, which a map shares.
const COLORS: [&str; 9] = ["gray", "red", "orange", "yellow", "green", "teal", "blue", "purple", "pink"];

/// The colours main topics are given, in the order the app gives them.
const BRANCH_COLORS: [&str; 9] = ["blue", "green", "orange", "purple", "red", "teal", "pink", "yellow", "gray"];

const THEMES: [&str; 5] = ["classic", "boxes", "soft", "bold", "ink"];

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Side {
    Left,
    Right,
}

/// One topic and everything under it.
#[derive(Debug, Clone, PartialEq, Default)]
pub struct Topic {
    /// Empty when the topic has none yet: it is given one when written.
    pub id: String,
    /// Inline nodes, as a paragraph holds.
    pub title: Vec<Node>,
    /// Blocks, as a page holds.
    pub note: Vec<Node>,
    pub labels: Vec<String>,
    pub markers: Vec<String>,
    /// `Some(true)` is ticked, `Some(false)` a box not yet ticked.
    pub check: Option<bool>,
    pub href: Option<String>,
    /// An `image` node.
    pub image: Option<Node>,
    pub folded: bool,
    pub side: Option<Side>,
    pub structure: Option<String>,
    pub color: Option<String>,
    /// Where a floating topic lies, from the middle of the centre.
    pub position: Option<(f64, f64)>,
    pub children: Vec<Topic>,
    /// Each over a run of `children`.
    pub summaries: Vec<Summary>,
    /// Each round a run of `children`.
    pub boundaries: Vec<Boundary>,
}

/// A summary of the children `first..=last`, with a topic of its own.
#[derive(Debug, Clone, PartialEq)]
pub struct Summary {
    pub first: usize,
    pub last: usize,
    pub topic: Topic,
}

/// A frame round the children `first..=last`.
#[derive(Debug, Clone, PartialEq)]
pub struct Boundary {
    pub first: usize,
    pub last: usize,
    pub title: String,
}

/// A relationship from one topic to another, by their ids.
#[derive(Debug, Clone, PartialEq)]
pub struct Relation {
    pub from: String,
    pub to: String,
    pub title: String,
}

#[derive(Debug, Clone, PartialEq, Default)]
pub struct MindMap {
    pub theme: Option<String>,
    pub centre: Topic,
    pub floating: Vec<Topic>,
    pub relations: Vec<Relation>,
}

/// Give each main topic that has no colour one, as the app gives one to a
/// main topic it makes: the first of the branch colours that the fewest
/// main topics already have, taking them in the map's order and counting
/// each one given before the next is chosen. A summary's topic is not a
/// main topic, and gets none. For a map made into a note, a file imported
/// or a page converted; a fragment for a paste is coloured by the app as
/// it lands.
pub fn colour_main_topics(map: &mut MindMap) {
    let mut count = [0usize; BRANCH_COLORS.len()];
    let index = |colour: &str| BRANCH_COLORS.iter().position(|known| *known == colour);
    for colour in map.centre.children.iter().filter_map(|topic| topic.color.as_deref()) {
        if let Some(at) = index(colour) {
            count[at] += 1;
        }
    }
    for topic in map.centre.children.iter_mut().filter(|topic| topic.color.is_none()) {
        // The first of the fewest, as the app's `min` keeps the first of equals.
        let mut fewest = 0;
        for at in 1..BRANCH_COLORS.len() {
            if count[at] < count[fewest] {
                fewest = at;
            }
        }
        count[fewest] += 1;
        topic.color = Some(BRANCH_COLORS[fewest].to_string());
    }
}

impl Topic {
    /// A topic titled with plain text. Line breaks become `hardBreak`s.
    pub fn titled(text: &str) -> Topic {
        Topic { title: inline_of_text(text), ..Topic::default() }
    }

    /// The title's text, with a line break read as a space.
    pub fn plain_title(&self) -> String {
        plain_of_inline(&self.title)
    }
}

impl MindMap {
    /// The document a map is stored as.
    pub fn to_document(&self) -> Document {
        Writer::new(self).document()
    }

    /// The map a document holds, made whole by the design's rules for a map
    /// written by something else. Nodes and attributes the core does not use
    /// are not carried into the value.
    pub fn from_document(document: &Document) -> MindMap {
        read_map(document)
    }

    /// Every topic, summaries' topics and floating topics included.
    pub fn topic_count(&self) -> usize {
        let mut count = 0;
        let mut stack: Vec<&Topic> = vec![&self.centre];
        stack.extend(&self.floating);
        while let Some(topic) = stack.pop() {
            count += 1;
            stack.extend(&topic.children);
            stack.extend(topic.summaries.iter().map(|summary| &summary.topic));
        }
        count
    }
}

fn new_id() -> String {
    uuid::Uuid::new_v4().to_string()
}

fn inline_of_text(text: &str) -> Vec<Node> {
    let mut inline = Vec::new();
    for (index, line) in text.split('\n').enumerate() {
        if index > 0 {
            inline.push(Node::new("hardBreak"));
        }
        let line = line.trim_end_matches('\r');
        // A text node may not be empty.
        if !line.is_empty() {
            inline.push(Node::text(line, Vec::new()));
        }
    }
    inline
}

fn plain_of_inline(inline: &[Node]) -> String {
    let mut text = String::new();
    for node in inline {
        match &node.text {
            Some(run) => text.push_str(run),
            None if node.kind == "hardBreak" => text.push(' '),
            None => {}
        }
    }
    text
}

/// A child holding a line of text, or none for no text.
fn titled_node(kind: &str, inline: Vec<Node>) -> Option<Node> {
    (!inline.is_empty()).then(|| Node::new(kind).with_content(inline))
}

/// A number as it is written: within reach, and rounded to halves.
fn number_value(number: f64) -> Value {
    let number = if number.is_finite() { number.clamp(-NUMBER_LIMIT, NUMBER_LIMIT) } else { 0.0 };
    let halves = (number * 2.0).round() / 2.0;
    if halves.fract() == 0.0 { Value::from(halves as i64) } else { Value::from(halves) }
}

/// A number as it is read: missing or no number is 0.
fn read_number(value: Option<&Value>) -> f64 {
    let number = value.and_then(Value::as_f64).unwrap_or(0.0);
    if number.is_finite() { number.clamp(-NUMBER_LIMIT, NUMBER_LIMIT) } else { 0.0 }
}

fn attr_str<'a>(node: &'a Node, name: &str) -> Option<&'a str> {
    node.attrs.get(name).and_then(Value::as_str).filter(|value| !value.is_empty())
}

fn attr_names<'a>(node: &'a Node, name: &str) -> Vec<&'a str> {
    let names = node.attrs.get(name).and_then(Value::as_array);
    names.into_iter().flatten().filter_map(Value::as_str).collect()
}

/// One of `known`, or nothing.
fn attr_known(node: &Node, name: &str, known: &[&str]) -> Option<String> {
    attr_str(node, name).filter(|value| known.contains(value)).map(String::from)
}

/// The text of a child `mindTitle`, as the core keeps a boundary's or a
/// relationship's words.
fn plain_title_of(node: &Node) -> String {
    let title = node.content.iter().find(|child| child.kind == "mindTitle");
    title.map(|title| plain_of_inline(&title.content)).unwrap_or_default()
}

// Writing.

/// Where a topic is written among what its parent holds.
#[derive(Clone, Copy)]
enum Place {
    /// The child at this index.
    Child(usize),
    /// The topic of a summary of the children `first..=last`.
    Summary(usize, usize),
    /// A summary's topic whose run is not there, kept as an ordinary child
    /// so that nothing typed is lost.
    Loose,
}

/// What a topic holds, in the order it is written: each child, and each
/// summary's topic after the last child of its run.
fn written_order(topic: &Topic) -> Vec<(&Topic, Place)> {
    let count = topic.children.len();
    let fits = |summary: &Summary| summary.first <= summary.last && summary.last < count;
    let mut order = Vec::new();
    for (index, child) in topic.children.iter().enumerate() {
        order.push((child, Place::Child(index)));
        for summary in topic.summaries.iter().filter(|summary| fits(summary) && summary.last == index) {
            order.push((&summary.topic, Place::Summary(summary.first, summary.last)));
        }
    }
    for summary in topic.summaries.iter().filter(|summary| !fits(summary)) {
        order.push((&summary.topic, Place::Loose));
    }
    order
}

/// A topic due to be written.
struct Visit<'a> {
    topic: &'a Topic,
    parent: Option<usize>,
    place: Place,
    depth: usize,
    /// Written without what is under it, which its parent took over.
    alone: bool,
    floating: bool,
}

/// A topic in the order written.
struct Entry<'a> {
    topic: &'a Topic,
    parent: Option<usize>,
    floating: bool,
    summary: Option<(usize, usize)>,
    /// The entry of each of `topic.children`, when this entry is their parent.
    children: Vec<usize>,
}

struct Writer<'a> {
    map: &'a MindMap,
    entries: Vec<Entry<'a>>,
    /// The entry of the parent, the run and the title of each boundary.
    boundaries: Vec<(usize, usize, usize, &'a str)>,
}

impl<'a> Writer<'a> {
    fn new(map: &'a MindMap) -> Writer<'a> {
        let mut writer = Writer { map, entries: Vec::new(), boundaries: Vec::new() };
        writer.walk();
        writer
    }

    /// Put every topic in the order it is written: the centre and what is
    /// under it, depth first, then each floating topic and what is under it.
    fn walk(&mut self) {
        let root = |topic, floating| Visit { topic, parent: None, place: Place::Loose, depth: 0, alone: false, floating };
        let mut stack: Vec<Visit<'a>> = self.map.floating.iter().rev().map(|topic| root(topic, true)).collect();
        stack.push(root(&self.map.centre, false));

        while let Some(visit) = stack.pop() {
            let index = self.entries.len();
            let topic = visit.topic;
            let summary = match visit.place {
                Place::Summary(first, last) => Some((first, last)),
                _ => None,
            };
            let children = if visit.alone { Vec::new() } else { vec![usize::MAX; topic.children.len()] };
            self.entries.push(Entry { topic, parent: visit.parent, floating: visit.floating, summary, children });
            if let (Some(parent), Place::Child(slot)) = (visit.parent, visit.place) {
                self.entries[parent].children[slot] = index;
            }
            if visit.alone {
                continue;
            }

            let count = topic.children.len();
            for boundary in &topic.boundaries {
                if boundary.first <= boundary.last && boundary.last < count {
                    self.boundaries.push((index, boundary.first, boundary.last, &boundary.title));
                }
            }

            // Children at the limit are written alone, and everything under
            // them hangs from this topic, after its own children.
            let depth = visit.depth + 1;
            let at_limit = depth >= MAX_TOPIC_DEPTH;
            let order = written_order(topic);
            let mut next: Vec<Visit<'a>> = order
                .iter()
                .map(|&(topic, place)| Visit { topic, parent: Some(index), place, depth, alone: at_limit, floating: false })
                .collect();
            if at_limit {
                let mut below: Vec<&'a Topic> = Vec::new();
                for &(topic, _) in &order {
                    let mut walk: Vec<&'a Topic> = written_order(topic).iter().rev().map(|&(topic, _)| topic).collect();
                    while let Some(topic) = walk.pop() {
                        below.push(topic);
                        walk.extend(written_order(topic).iter().rev().map(|&(topic, _)| topic));
                    }
                }
                next.extend(below.into_iter().map(|topic| Visit {
                    topic,
                    parent: Some(index),
                    place: Place::Loose,
                    depth,
                    alone: true,
                    floating: false,
                }));
            }
            stack.extend(next.into_iter().rev());
        }
    }

    fn document(&self) -> Document {
        // Each topic keeps its id unless it has none or one already written.
        let mut used = HashSet::new();
        let ids: Vec<String> = self
            .entries
            .iter()
            .map(|entry| {
                let id = &entry.topic.id;
                if !id.is_empty() && used.insert(id.clone()) { id.clone() } else { fresh_id(&mut used) }
            })
            .collect();

        let mut content = Vec::new();
        if let Some(theme) = &self.map.theme {
            content.push(Node::new("mindMap").with_attr("theme", theme.as_str()));
        }
        for (index, entry) in self.entries.iter().enumerate() {
            let parent = entry.parent.map(|parent| ids[parent].as_str());
            let summary = entry.summary.map(|(first, last)| {
                let parent = entry.parent.expect("a summary's topic has a parent");
                self.entries[parent].children[first..=last].iter().map(|&child| ids[child].clone()).collect()
            });
            content.push(topic_node(entry.topic, &ids[index], parent, entry.floating, summary));
        }
        for &(parent, first, last, title) in &self.boundaries {
            let topics: Vec<String> =
                self.entries[parent].children[first..=last].iter().map(|&child| ids[child].clone()).collect();
            let mut boundary = Node::new("mindBoundary").with_attr("id", fresh_id(&mut used)).with_attr("topics", topics);
            boundary.content.extend(titled_node("mindTitle", inline_of_text(title)));
            content.push(boundary);
        }
        // A relationship is written only between two topics that are there.
        let topics: HashSet<&str> = ids.iter().map(String::as_str).collect();
        for relation in &self.map.relations {
            let there = |id: &str| topics.contains(id);
            if relation.from == relation.to || !there(&relation.from) || !there(&relation.to) {
                continue;
            }
            let mut node = Node::new("mindRelation")
                .with_attr("id", fresh_id(&mut used))
                .with_attr("from", relation.from.as_str())
                .with_attr("to", relation.to.as_str());
            node.content.extend(titled_node("mindTitle", inline_of_text(&relation.title)));
            content.push(node);
        }
        Document { root: Node::new("doc").with_content(content) }
    }
}

fn fresh_id(used: &mut HashSet<String>) -> String {
    loop {
        let id = new_id();
        if used.insert(id.clone()) {
            return id;
        }
    }
}

/// A topic's node. An attribute at its default is left out.
fn topic_node(topic: &Topic, id: &str, parent: Option<&str>, floating: bool, summary: Option<Vec<String>>) -> Node {
    let mut node = Node::new("mindTopic").with_attr("id", id);
    if let Some(parent) = parent {
        node = node.with_attr("parent", parent);
    }
    if let Some(side) = topic.side {
        node = node.with_attr("side", if side == Side::Left { "left" } else { "right" });
    }
    if let Some(structure) = &topic.structure {
        node = node.with_attr("structure", structure.as_str());
    }
    if let Some(color) = &topic.color {
        node = node.with_attr("color", color.as_str());
    }
    if let Some(check) = topic.check {
        node = node.with_attr("check", if check { "done" } else { "todo" });
    }
    if !topic.markers.is_empty() {
        node = node.with_attr("markers", topic.markers.clone());
    }
    if let Some(href) = topic.href.as_deref().filter(|href| !href.is_empty()) {
        node = node.with_attr("href", href);
    }
    if topic.folded {
        node = node.with_attr("folded", true);
    }
    if let (true, Some((x, y))) = (floating, topic.position) {
        node = node.with_attr("x", number_value(x)).with_attr("y", number_value(y));
    }
    if let Some(summary) = summary {
        node = node.with_attr("summary", summary);
    }

    node.content.extend(titled_node("mindTitle", topic.title.clone()));
    for label in &topic.labels {
        node.content.push(Node::new("mindLabel").with_content(inline_of_text(label)));
    }
    node.content.extend(topic.image.clone());
    if !topic.note.is_empty() {
        node.content.push(Node::new("mindNote").with_content(topic.note.clone()));
    }
    node
}

// Reading.

/// A topic's own fields, read from its node, with nothing under it yet.
fn read_topic(node: &Node, id: String) -> Topic {
    let mut topic = Topic {
        id,
        side: match attr_str(node, "side") {
            Some("left") => Some(Side::Left),
            Some("right") => Some(Side::Right),
            _ => None,
        },
        structure: attr_known(node, "structure", &STRUCTURES),
        color: attr_known(node, "color", &COLORS),
        check: match attr_str(node, "check") {
            Some("done") => Some(true),
            Some("todo") => Some(false),
            _ => None,
        },
        markers: attr_names(node, "markers").into_iter().map(String::from).collect(),
        href: attr_str(node, "href").map(String::from),
        folded: node.attrs.get("folded").and_then(Value::as_bool).unwrap_or(false),
        ..Topic::default()
    };
    for child in &node.content {
        match child.kind.as_str() {
            "mindTitle" if topic.title.is_empty() => topic.title = child.content.clone(),
            "mindLabel" => topic.labels.push(plain_of_inline(&child.content)),
            "mindNote" if topic.note.is_empty() => topic.note = child.content.clone(),
            "image" if topic.image.is_none() => topic.image = Some(child.clone()),
            _ => {}
        }
    }
    topic
}

fn read_map(document: &Document) -> MindMap {
    let mut theme = None;
    let mut nodes: Vec<&Node> = Vec::new();
    let mut boundary_nodes: Vec<&Node> = Vec::new();
    let mut relation_nodes: Vec<&Node> = Vec::new();
    for node in &document.root.content {
        match node.kind.as_str() {
            "mindMap" if theme.is_none() => theme = Some(attr_known(node, "theme", &THEMES)),
            "mindTopic" => nodes.push(node),
            "mindBoundary" => boundary_nodes.push(node),
            "mindRelation" => relation_nodes.push(node),
            _ => {}
        }
    }

    // Ids: the later of two topics with one id, and one with none, is
    // given a new one, so a name always means the first topic to hold it.
    let mut used = HashSet::new();
    let mut ids: Vec<String> = nodes
        .iter()
        .map(|node| match attr_str(node, "id") {
            Some(id) if used.insert(id.to_string()) => id.to_string(),
            _ => fresh_id(&mut used),
        })
        .collect();
    let by_id: HashMap<String, usize> = ids.iter().enumerate().map(|(index, id)| (id.clone(), index)).collect();
    let has_parent = |node: &Node| attr_str(node, "parent").is_some();
    let names_siblings = |node: &Node| !attr_names(node, "summary").is_empty();

    // The centre is the first topic with no parent that is no summary. With
    // none, one is made, after every topic that is there.
    let mut topics: Vec<Topic> = nodes.iter().zip(&ids).map(|(node, id)| read_topic(node, id.clone())).collect();
    let centre = match nodes.iter().position(|node| !has_parent(node) && !names_siblings(node)) {
        Some(centre) => centre,
        None => {
            let id = fresh_id(&mut used);
            ids.push(id.clone());
            topics.push(Topic { id, ..Topic::default() });
            topics.len() - 1
        }
    };
    let count = topics.len();

    // A topic whose parent is not there, or is itself, hangs from the centre.
    let mut parent: Vec<Option<usize>> = (0..count)
        .map(|index| {
            let node = nodes.get(index).filter(|_| index != centre)?;
            let name = attr_str(node, "parent")?;
            Some(by_id.get(name).copied().filter(|&found| found != index).unwrap_or(centre))
        })
        .collect();
    let floating: Vec<usize> = (0..count).filter(|&index| index != centre && parent[index].is_none()).collect();
    break_cycles(&mut parent, centre);

    let mut children: Vec<Vec<usize>> = vec![Vec::new(); count];
    for (index, above) in parent.iter().enumerate() {
        if let Some(above) = *above {
            children[above].push(index);
        }
    }
    let moved = limit_depth(&mut parent, &mut children, centre, &floating);

    // Summaries. One names siblings under its own parent; those not there,
    // or under another parent, or on the other side of a map with two, are
    // let go. A summary left with none is an ordinary topic.
    let two_sided = topics[centre].structure.as_deref().is_none_or(|structure| structure == "map");
    let candidate: Vec<bool> = (0..count)
        .map(|index| !moved[index] && parent[index].is_some() && nodes.get(index).is_some_and(|node| names_siblings(node)))
        .collect();
    let ordinary_child = |index: usize, above: usize| !candidate[index] && parent[index] == Some(above);
    let keep_run = |names: Vec<&str>, above: Option<usize>, topics: &[Topic]| -> Option<(usize, Vec<usize>)> {
        let found: Vec<usize> = names.into_iter().filter_map(|name| by_id.get(name).copied()).collect();
        let first = *found.iter().find(|&&index| match above {
            Some(above) => ordinary_child(index, above),
            None => !candidate[index] && parent[index].is_some(),
        })?;
        let above = parent[first]?;
        let side = topics[first].side;
        let same_side = |index: usize| !(above == centre && two_sided) || topics[index].side == side;
        let kept: Vec<usize> =
            found.into_iter().filter(|&index| ordinary_child(index, above) && same_side(index)).collect();
        Some((above, kept))
    };

    let mut summary_names: Vec<Option<Vec<usize>>> = vec![None; count];
    for index in (0..count).filter(|&index| candidate[index]) {
        let names = attr_names(nodes[index], "summary");
        if let Some((_, kept)) = keep_run(names, parent[index], &topics) {
            summary_names[index] = Some(kept);
        }
    }
    let is_summary = |index: usize| summary_names[index].is_some();

    // Where each ordinary child lies among its parent's children.
    let mut position = vec![0; count];
    for list in &children {
        for (at, &index) in list.iter().filter(|&&index| !is_summary(index)).enumerate() {
            position[index] = at;
        }
    }
    let run = |kept: &[usize]| -> (usize, usize) {
        let positions = kept.iter().map(|&index| position[index]);
        (positions.clone().min().unwrap_or(0), positions.max().unwrap_or(0))
    };
    let runs: Vec<Option<(usize, usize)>> = summary_names.iter().map(|kept| kept.as_deref().map(run)).collect();

    // Boundaries, by the same rule, with the parent of the first topic named
    // that is there. A boundary left with none is gone.
    for node in boundary_nodes {
        let names = attr_names(node, "topics");
        if let Some((above, kept)) = keep_run(names, None, &topics) {
            let (first, last) = run(&kept);
            topics[above].boundaries.push(Boundary { first, last, title: plain_title_of(node) });
        }
    }

    // Put each topic into its parent, those deepest in the walk first.
    let mut walked = Vec::with_capacity(count);
    let mut stack: Vec<usize> = floating.iter().rev().copied().collect();
    stack.push(centre);
    while let Some(index) = stack.pop() {
        walked.push(index);
        stack.extend(children[index].iter().rev());
    }
    for &index in walked.iter().rev() {
        for &child in &children[index] {
            let topic = std::mem::take(&mut topics[child]);
            match runs[child] {
                Some((first, last)) => topics[index].summaries.push(Summary { first, last, topic }),
                None => topics[index].children.push(topic),
            }
        }
    }

    for &index in &floating {
        let node = nodes[index];
        if node.attrs.contains_key("x") || node.attrs.contains_key("y") {
            topics[index].position = Some((read_number(node.attrs.get("x")), read_number(node.attrs.get("y"))));
        }
    }

    // A relationship needs two different topics that are there.
    let relations = relation_nodes
        .into_iter()
        .filter_map(|node| {
            let from = by_id.get(attr_str(node, "from")?).copied()?;
            let to = by_id.get(attr_str(node, "to")?).copied()?;
            (from != to).then(|| Relation { from: ids[from].clone(), to: ids[to].clone(), title: plain_title_of(node) })
        })
        .collect();

    MindMap {
        theme: theme.flatten(),
        centre: std::mem::take(&mut topics[centre]),
        floating: floating.iter().map(|&index| std::mem::take(&mut topics[index])).collect(),
        relations,
    }
}

/// A topic that is its own ancestor hangs from the centre. Of each ring of
/// topics that name one another, the first in the document is let go, so
/// the others keep the parents they name.
fn break_cycles(parent: &mut [Option<usize>], centre: usize) {
    const NEW: u8 = 0;
    const ON_PATH: u8 = 1;
    const DONE: u8 = 2;
    let mut state = vec![NEW; parent.len()];
    for start in 0..parent.len() {
        let mut path = Vec::new();
        let mut at = start;
        loop {
            if state[at] == DONE {
                break;
            }
            if state[at] == ON_PATH {
                let from = path.iter().position(|&index| index == at).unwrap_or(0);
                let first = path[from..].iter().copied().min().unwrap_or(at);
                parent[first] = Some(centre);
                break;
            }
            state[at] = ON_PATH;
            path.push(at);
            match parent[at] {
                Some(above) => at = above,
                None => break,
            }
        }
        for index in path {
            state[index] = DONE;
        }
    }
}

/// Hang everything deeper than the limit from its ancestor at depth 99, after
/// that ancestor's own children, in the order the document gives. Returns
/// which topics were moved.
fn limit_depth(
    parent: &mut [Option<usize>],
    children: &mut [Vec<usize>],
    centre: usize,
    floating: &[usize],
) -> Vec<bool> {
    let mut moved = vec![false; parent.len()];
    let mut stack: Vec<(usize, usize)> = floating.iter().map(|&index| (index, 0)).collect();
    stack.push((centre, 0));
    while let Some((index, depth)) = stack.pop() {
        if depth + 1 < MAX_TOPIC_DEPTH {
            stack.extend(children[index].iter().map(|&child| (child, depth + 1)));
            continue;
        }
        let mut below = Vec::new();
        let mut walk = children[index].clone();
        while let Some(at) = walk.pop() {
            let under = std::mem::take(&mut children[at]);
            walk.extend(&under);
            below.extend(under);
        }
        below.sort_unstable();
        for &at in &below {
            parent[at] = Some(index);
            moved[at] = true;
        }
        children[index].extend(below);
    }
    moved
}

// A page into a map, a map into a page, and text into topics.

/// Topics as they are made, side by side, each naming its parent, and put
/// into one another only at the end, so that nothing recurses over the
/// nesting of what they were made from.
struct Grower {
    topics: Vec<Topic>,
    /// A root names itself.
    parent: Vec<usize>,
    depth: Vec<usize>,
    /// Where each topic lies among its parent's children.
    position: Vec<usize>,
    /// How many children each topic has been given so far.
    child_count: Vec<usize>,
    /// The run of its parent's children that a summary's topic sums up.
    summary: Vec<Option<(usize, usize)>>,
}

impl Grower {
    /// A tree of `root` alone, which is index 0.
    fn new(root: Topic) -> Grower {
        Grower {
            topics: vec![root],
            parent: vec![0],
            depth: vec![0],
            position: vec![0],
            child_count: vec![0],
            summary: vec![None],
        }
    }

    /// Add another root, as a floating topic is.
    fn add_root(&mut self, topic: Topic) -> usize {
        let index = self.topics.len();
        self.topics.push(topic);
        self.parent.push(index);
        self.depth.push(0);
        self.position.push(0);
        self.child_count.push(0);
        self.summary.push(None);
        index
    }

    /// The topic a child of `parent` hangs from: `parent`, or for one that
    /// would lie deeper than a map may, its ancestor at the limit's edge.
    fn holder(&self, parent: usize) -> usize {
        let mut parent = parent;
        while self.depth[parent] >= MAX_TOPIC_DEPTH {
            parent = self.parent[parent];
        }
        parent
    }

    /// Add a topic under `parent`. One that would lie deeper than a map may
    /// is hung from its ancestor at the limit's edge instead, after what is
    /// there, as a document deeper than the limit is read.
    fn add(&mut self, parent: usize, topic: Topic) -> usize {
        let parent = self.holder(parent);
        self.push_under(parent, topic, None);
        self.position.push(self.child_count[parent]);
        self.child_count[parent] += 1;
        self.topics.len() - 1
    }

    /// Add the topic of a summary of `parent`'s children `first..=last`.
    /// It is not one of those children, so takes no place among them.
    fn add_summary(&mut self, parent: usize, first: usize, last: usize, topic: Topic) -> usize {
        self.push_under(parent, topic, Some((first, last)));
        self.position.push(0);
        self.topics.len() - 1
    }

    fn push_under(&mut self, parent: usize, topic: Topic, summary: Option<(usize, usize)>) {
        self.topics.push(topic);
        self.parent.push(parent);
        self.depth.push(self.depth[parent] + 1);
        self.child_count.push(0);
        self.summary.push(summary);
    }

    fn is_root(&self, index: usize) -> bool {
        self.parent[index] == index
    }

    /// The first root, with every topic in its parent in the order it was
    /// added.
    fn finish(self) -> Topic {
        self.finish_roots().swap_remove(0)
    }

    /// Every root in the order it was added, each with every topic in its
    /// parent in the order it was added, and each summary's topic in its
    /// parent's summaries.
    fn finish_roots(mut self) -> Vec<Topic> {
        let mut children: Vec<Vec<usize>> = vec![Vec::new(); self.topics.len()];
        for index in 0..self.topics.len() {
            if !self.is_root(index) {
                children[self.parent[index]].push(index);
            }
        }
        // A child is always added after its parent, so going from the last
        // topic to the first puts each into its parent once it is whole.
        for index in (0..self.topics.len()).rev() {
            for &child in &children[index] {
                let topic = std::mem::take(&mut self.topics[child]);
                match self.summary[child] {
                    Some((first, last)) => self.topics[index].summaries.push(Summary { first, last, topic }),
                    None => self.topics[index].children.push(topic),
                }
            }
        }
        let roots: Vec<usize> = (0..self.topics.len()).filter(|&index| self.is_root(index)).collect();
        roots.into_iter().map(|index| std::mem::take(&mut self.topics[index])).collect()
    }
}

/// What a floating topic says when an import was cut at `MAX_TOPICS`.
pub const CUT_NOTICE: &str = "This file had more topics than Heracles reads: the first 20,000 are here.";

/// What one import may still read: topics, boundaries and relationships.
/// Only topics are cut with a notice. Of boundaries and relationships, the
/// first ones met are kept, so that a file cannot make the map's document
/// as large as it likes with them.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Room {
    pub topics: usize,
    pub boundaries: usize,
    pub relations: usize,
}

impl Room {
    /// What a whole import reads.
    pub const IMPORT: Room = Room { topics: MAX_TOPICS, boundaries: MAX_TOPICS, relations: MAX_TOPICS };
}

/// A map read from another program's file, a topic at a time, as the reader
/// walks the file with a stack of its own. What the readers share is here:
/// a topic that would lie deeper than `MAX_TOPIC_DEPTH` hangs from its
/// ancestor at the limit, once `MAX_TOPICS` are read no more are taken and
/// the map ends with a floating topic that says so, and no more than
/// `MAX_TOPICS` boundaries and relationships are kept.
pub struct MapBuilder {
    grower: Grower,
    /// What this map may hold, its centre among the topics.
    room: Room,
    boundaries: usize,
    cut: bool,
}

impl MapBuilder {
    /// The index of the centre.
    pub const CENTRE: usize = 0;

    pub fn new(centre: Topic) -> MapBuilder {
        MapBuilder::with_room(centre, Room::IMPORT)
    }

    /// A map that may hold what `room` says, for a file of several maps
    /// whose earlier maps took the rest of what an import reads.
    pub fn with_room(centre: Topic, room: Room) -> MapBuilder {
        MapBuilder { grower: Grower::new(centre), room, boundaries: 0, cut: false }
    }

    /// Whether a topic was refused for want of room.
    pub fn is_cut(&self) -> bool {
        self.cut
    }

    /// Add a topic under the one at `parent`, and give its index. `None`
    /// when the map holds all an import reads: the reader stops there.
    pub fn add(&mut self, parent: usize, topic: Topic) -> Option<usize> {
        self.has_room().then(|| self.grower.add(parent, topic))
    }

    /// Add the topic of a summary of the children `first..=last` of the one
    /// at `parent`, and give its index, or `None` as `add` does. When that
    /// run is not among the children `parent` holds, or `parent` lies at the
    /// limit and holds none, the topic is added as an ordinary child, so
    /// that its words are kept.
    pub fn add_summary(&mut self, parent: usize, first: usize, last: usize, topic: Topic) -> Option<usize> {
        if !self.has_room() {
            return None;
        }
        let holds_run = self.grower.holder(parent) == parent && self.is_run(parent, first, last);
        Some(if holds_run { self.grower.add_summary(parent, first, last, topic) } else { self.grower.add(parent, topic) })
    }

    /// Add a floating topic, and give its index, or `None` as `add` does.
    pub fn add_floating(&mut self, topic: Topic) -> Option<usize> {
        self.has_room().then(|| self.grower.add_root(topic))
    }

    fn has_room(&mut self) -> bool {
        if self.grower.topics.len() >= self.room.topics {
            self.cut = true;
        }
        !self.cut
    }

    fn is_run(&self, parent: usize, first: usize, last: usize) -> bool {
        first <= last && last < self.grower.child_count[parent]
    }

    /// The topic at `index`, to fill in what it holds besides children.
    pub fn topic(&mut self, index: usize) -> &mut Topic {
        &mut self.grower.topics[index]
    }

    /// A boundary round the topic at `index` alone, on the topic it hangs
    /// from. The centre and a floating topic hang from nothing, and a
    /// summary's topic is in no run of children, so none of them has one.
    pub fn frame(&mut self, index: usize, title: String) {
        if self.grower.is_root(index) || self.grower.summary[index].is_some() {
            return;
        }
        let at = self.grower.position[index];
        let parent = self.grower.parent[index];
        self.bound(parent, at, at, title);
    }

    /// A boundary round the children `first..=last` of the topic at
    /// `parent`, left out when that run is not among the children it holds.
    pub fn bound(&mut self, parent: usize, first: usize, last: usize, title: String) {
        if self.is_run(parent, first, last) {
            self.push_boundary(parent, Boundary { first, last, title });
        }
    }

    fn push_boundary(&mut self, parent: usize, boundary: Boundary) {
        if self.boundaries < self.room.boundaries {
            self.boundaries += 1;
            self.grower.topics[parent].boundaries.push(boundary);
        }
    }

    /// The map, with `relations` kept where both ends were read and differ.
    pub fn finish(self, relations: Vec<Relation>) -> MindMap {
        self.finish_with_room(relations).0
    }

    /// The map, as `finish` makes it, and what is left of the room it was
    /// given, for the next map of the same file.
    pub fn finish_with_room(self, relations: Vec<Relation>) -> (MindMap, Room) {
        let cut = self.cut;
        let topics = self.room.topics.saturating_sub(self.grower.topics.len());
        let boundaries = self.room.boundaries - self.boundaries;
        let mut roots = self.grower.finish_roots().into_iter();
        let centre = roots.next().unwrap_or_default();
        let mut floating: Vec<Topic> = roots.collect();
        let mut map = MindMap { centre, ..MindMap::default() };
        let mut ids = HashSet::new();
        let mut stack: Vec<&Topic> = vec![&map.centre];
        stack.extend(&floating);
        while let Some(topic) = stack.pop() {
            if !topic.id.is_empty() {
                ids.insert(topic.id.clone());
            }
            stack.extend(&topic.children);
            stack.extend(topic.summaries.iter().map(|summary| &summary.topic));
        }
        map.relations = relations
            .into_iter()
            .filter(|relation| relation.from != relation.to && ids.contains(&relation.from) && ids.contains(&relation.to))
            .take(self.room.relations)
            .collect();
        if cut {
            floating.push(Topic::titled(CUT_NOTICE));
        }
        map.floating = floating;
        let relations = self.room.relations - map.relations.len();
        (map, Room { topics, boundaries, relations })
    }
}

/// What a topic holds, in the order it is written: its children, and each
/// summary's topic after the last child of its run.
pub(crate) fn topics_under(topic: &Topic) -> Vec<&Topic> {
    written_order(topic).into_iter().map(|(topic, _)| topic).collect()
}

fn is_list(kind: &str) -> bool {
    matches!(kind, "bulletList" | "orderedList" | "taskList")
}

/// The map of a page, named `title`. Headings are topics under the nearest
/// heading above of a lower level, the items of lists are topics under what
/// they follow, and every other block is the note of the topic made last.
pub fn map_from_page(title: &str, document: &Document) -> MindMap {
    let mut grower = Grower::new(Topic::titled(title));
    let mut headings: Vec<(u64, usize)> = Vec::new();
    let mut last = 0;
    let under_heading = |headings: &[(u64, usize)]| headings.last().map_or(0, |&(_, index)| index);
    for block in &document.root.content {
        match block.kind.as_str() {
            "heading" => {
                let level = block.attrs.get("level").and_then(Value::as_u64).unwrap_or(1).clamp(1, 6);
                while headings.last().is_some_and(|&(above, _)| above >= level) {
                    headings.pop();
                }
                let topic = Topic { title: block.content.clone(), ..Topic::default() };
                last = grower.add(under_heading(&headings), topic);
                headings.push((level, last));
            }
            kind if is_list(kind) => {
                last = add_list_items(&mut grower, block, under_heading(&headings)).unwrap_or(last);
            }
            _ => grower.topics[last].note.push(block.clone()),
        }
    }
    MindMap { centre: grower.finish(), ..MindMap::default() }
}

/// Each item of `list`, and of the lists inside its items, as a topic under
/// the one whose list it is. Returns the last topic made.
fn add_list_items(grower: &mut Grower, list: &Node, parent: usize) -> Option<usize> {
    let mut last = None;
    // The lists being read, innermost last, each with the topic it is under.
    let mut open: Vec<(std::slice::Iter<'_, Node>, usize)> = vec![(list.content.iter(), parent)];
    while let Some((items, parent)) = open.last_mut() {
        let parent = *parent;
        let Some(item) = items.next() else {
            open.pop();
            continue;
        };
        let checked = item.attrs.get("checked").and_then(Value::as_bool).unwrap_or(false);
        let mut topic = Topic { check: (item.kind == "taskItem").then_some(checked), ..Topic::default() };
        let mut titled = false;
        let mut lists = Vec::new();
        for block in &item.content {
            if !titled && block.kind == "paragraph" {
                topic.title = block.content.clone();
                titled = true;
            } else if is_list(&block.kind) {
                lists.push(block);
            } else {
                topic.note.push(block.clone());
            }
        }
        let index = grower.add(parent, topic);
        last = Some(index);
        open.extend(lists.into_iter().rev().map(|list| (list.content.iter(), index)));
    }
    last
}

/// The page a map makes. Topics down to `heading_levels` deep (at most six)
/// are headings of their depth, followed by their picture and note; deeper
/// ones are lists inside lists. Floating topics follow a rule, and the
/// relationships are a last list.
pub fn page_from_map(map: &MindMap, heading_levels: usize) -> Document {
    let mut page = PageWriter { levels: heading_levels.min(6), content: Vec::new(), lists: Vec::new() };
    page.content.extend(map.centre.image.clone());
    page.content.extend(map.centre.note.iter().cloned());
    page.topics(written_order(&map.centre));
    if !map.floating.is_empty() {
        page.close_lists();
        page.content.push(Node::new("horizontalRule"));
        page.topics(map.floating.iter().map(|topic| (topic, Place::Loose)).collect());
    }
    page.close_lists();
    page.relations(map);

    let mut document = Document { root: Node::new("doc").with_content(page.content) };
    // A map holds topics deeper than a page holds lists: those keep their
    // words as paragraphs, as they do in a page converted from a file.
    document.limit_depth();
    document
}

struct PageWriter {
    levels: usize,
    content: Vec<Node>,
    /// The lists open, outermost first. The last item of each holds the
    /// list after it once that is closed.
    lists: Vec<Node>,
}

impl PageWriter {
    /// Write each topic and everything under it, one deep each, in order.
    fn topics(&mut self, roots: Vec<(&Topic, Place)>) {
        let mut stack: Vec<(&Topic, usize, Place)> =
            roots.into_iter().rev().map(|(topic, place)| (topic, 1, place)).collect();
        while let Some((topic, depth, place)) = stack.pop() {
            self.topic(topic, depth, matches!(place, Place::Summary(..)));
            let order = written_order(topic);
            stack.extend(order.into_iter().rev().map(|(child, place)| (child, depth + 1, place)));
        }
    }

    fn topic(&mut self, topic: &Topic, depth: usize, summary: bool) {
        let heading = depth <= self.levels;
        let line = title_line(topic, heading, summary);
        if heading {
            self.close_lists();
            self.content.push(Node::new("heading").with_attr("level", depth as u64).with_content(line));
            self.content.extend(topic.image.clone());
            self.content.extend(topic.note.iter().cloned());
            return;
        }
        let mut item = match topic.check {
            Some(checked) => Node::new("taskItem").with_attr("checked", checked),
            None => Node::new("listItem"),
        };
        item.content.push(Node::new("paragraph").with_content(line));
        item.content.extend(topic.image.clone());
        item.content.extend(topic.note.iter().cloned());
        self.item(depth - self.levels, item);
    }

    /// Put an item in the list `level` deep, opening one, or another kind
    /// of list where the kind changes.
    fn item(&mut self, level: usize, item: Node) {
        let kind = if item.kind == "taskItem" { "taskList" } else { "bulletList" };
        while self.lists.len() > level {
            self.close_list();
        }
        if self.lists.len() == level && self.lists.last().is_some_and(|list| list.kind != kind) {
            self.close_list();
        }
        // A topic is written right after its parent, so one list opens at most.
        if self.lists.len() < level {
            self.lists.push(Node::new(kind));
        }
        if let Some(list) = self.lists.last_mut() {
            list.content.push(item);
        }
    }

    fn close_list(&mut self) {
        let Some(list) = self.lists.pop() else { return };
        match self.lists.last_mut().and_then(|outer| outer.content.last_mut()) {
            Some(item) => item.content.push(list),
            None => self.content.push(list),
        }
    }

    fn close_lists(&mut self) {
        while !self.lists.is_empty() {
            self.close_list();
        }
    }

    /// Each relationship between two topics that are there, as an item of a
    /// last list: `From → To`, and its words after a colon.
    fn relations(&mut self, map: &MindMap) {
        let mut titles: HashMap<&str, String> = HashMap::new();
        let mut stack: Vec<&Topic> = vec![&map.centre];
        stack.extend(&map.floating);
        while let Some(topic) = stack.pop() {
            titles.entry(topic.id.as_str()).or_insert_with(|| topic.plain_title());
            stack.extend(&topic.children);
            stack.extend(topic.summaries.iter().map(|summary| &summary.topic));
        }
        let items: Vec<Node> = map
            .relations
            .iter()
            .filter_map(|relation| {
                let (from, to) = (titles.get(relation.from.as_str())?, titles.get(relation.to.as_str())?);
                let mut line = format!("{from} → {to}");
                if !relation.title.is_empty() {
                    line.push_str(": ");
                    line.push_str(&relation.title);
                }
                let paragraph = Node::new("paragraph").with_content(vec![Node::text(line, Vec::new())]);
                Some(Node::new("listItem").with_content(vec![paragraph]))
            })
            .collect();
        if !items.is_empty() {
            self.content.push(Node::new("bulletList").with_content(items));
        }
    }
}

/// A topic's line on a page: a summary's word, a heading's checkbox and the
/// markers before the title, the labels in italics after it, and the link
/// over the title where it has none of its own.
fn title_line(topic: &Topic, heading: bool, summary: bool) -> Vec<Node> {
    let mut before = String::new();
    if summary {
        before.push_str("Summary: ");
    }
    match topic.check {
        Some(true) if heading => before.push_str("☑ "),
        Some(false) if heading => before.push_str("☐ "),
        _ => {}
    }
    for marker in &topic.markers {
        before.push_str(marker);
        before.push(' ');
    }
    let mut line = Vec::new();
    if !before.is_empty() {
        line.push(Node::text(before, Vec::new()));
    }
    let href = topic.href.as_deref().filter(|href| !href.is_empty());
    for node in &topic.title {
        let mut node = node.clone();
        if let Some(href) = href
            && node.is_text()
            && !node.marks.iter().any(|mark| mark.kind == "link")
        {
            node.marks.push(Mark::new("link").with_attr("href", href));
        }
        line.push(node);
    }
    let labels: Vec<&str> = topic.labels.iter().map(String::as_str).filter(|label| !label.is_empty()).collect();
    if !labels.is_empty() {
        line.push(Node::text("  ", Vec::new()));
        line.push(Node::text(labels.join(", "), vec![Mark::new("italic")]));
    }
    line
}

/// Topics from lines of text, each nested under the line it is indented
/// under. A line of `#`s is a heading, holding the lines after it; list
/// marks and checkboxes are taken off, a checkbox giving the topic one.
pub fn topics_from_text(text: &str) -> Vec<Topic> {
    let mut grower = Grower::new(Topic::default());
    let mut headings: Vec<(usize, usize)> = Vec::new();
    // What the lines since the last heading hang from.
    let mut base = 0;
    // The indent and topic of each line that a later one may be a sibling
    // or a child of, since the last heading, outermost first.
    let mut lines: Vec<(usize, usize)> = Vec::new();
    for line in text.lines() {
        if line.trim().is_empty() {
            continue;
        }
        let (indent, rest) = indent_of(line);
        if let Some((level, words)) = heading_of(rest) {
            while headings.last().is_some_and(|&(above, _)| above >= level) {
                headings.pop();
            }
            let parent = headings.last().map_or(0, |&(_, index)| index);
            base = grower.add(parent, Topic::titled(words));
            headings.push((level, base));
            lines.clear();
            continue;
        }

        let (check, words) = without_marks(rest);
        let parent = match lines.last() {
            Some(&(above, index)) if above < indent => index,
            _ => {
                while lines.last().is_some_and(|&(above, _)| above > indent) {
                    lines.pop();
                }
                match lines.pop() {
                    Some((_, sibling)) => grower.parent[sibling],
                    None => base,
                }
            }
        };
        let index = grower.add(parent, Topic { check, ..Topic::titled(words) });
        lines.push((indent, index));
    }
    grower.finish().children
}

/// How far a line is indented, a tab counting four, and the rest of it.
fn indent_of(line: &str) -> (usize, &str) {
    let mut width = 0;
    for (at, character) in line.char_indices() {
        match character {
            ' ' => width += 1,
            '\t' => width += 4,
            _ => return (width, &line[at..]),
        }
    }
    (width, "")
}

/// The level and words of a Markdown heading.
fn heading_of(line: &str) -> Option<(usize, &str)> {
    let level = line.bytes().take_while(|&byte| byte == b'#').count();
    let words = after_gap(&line[level..])?;
    (level > 0).then(|| (level, words.trim()))
}

/// What follows a mark: a space, or the end of the line.
fn after_gap(rest: &str) -> Option<&str> {
    if rest.is_empty() { Some(rest) } else { rest.strip_prefix([' ', '\t']) }
}

/// A line without its list mark and checkbox, and the checkbox.
fn without_marks(line: &str) -> (Option<bool>, &str) {
    let mut rest = line;
    let digits = rest.bytes().take_while(u8::is_ascii_digit).count();
    let mark = if digits > 0 { rest[digits..].strip_prefix(['.', ')']) } else { rest.strip_prefix(['-', '*', '+']) };
    if let Some(words) = mark.and_then(after_gap) {
        rest = words;
    }
    let mut check = None;
    for (mark, ticked) in [("[ ]", false), ("[x]", true), ("[X]", true)] {
        if let Some(words) = rest.strip_prefix(mark).and_then(after_gap) {
            check = Some(ticked);
            rest = words;
            break;
        }
    }
    (check, rest.trim())
}
