//! FreeMind and Freeplane maps: `.mm`.
//!
//! What comes in: the `map`'s `node` as the centre and each `node` inside a
//! node as a topic, with its `TEXT` (or the text of its rich content) as
//! the title, its details and its note as the note, a paragraph for each
//! paragraph, item or division, `LINK` when it leads to the web or to mail,
//! `FOLDED`, which side a main topic is on, the common icons as markers,
//! arrows as relationships, and a cloud as a boundary round its node.
//!
//! Left out: fonts, colours, edges, styles, attributes, the other icons,
//! links to another node or to a file, and anything inside a node that is
//! not a node, such as Freeplane's styles, even where it holds nodes.
//!
//! FreeMind writes the names HTML has for characters, `&nbsp;` and the
//! like, which XML has not. Those are put right before the file is parsed.

use super::xml;
use super::{ReadError, web_link};
use crate::doc::Node;
use crate::doc::mindmap::{MapBuilder, MindMap, Relation, Side, Topic};
use roxmltree::Node as Xml;

const KIND: ReadError = ReadError::NotThisKind("a FreeMind map");

/// The names of characters that HTML has and XML has not, which FreeMind
/// and Freeplane write, and the characters they stand for.
const HTML_NAMES: &[(&str, char)] = &[
    ("nbsp", '\u{a0}'),
    ("copy", '©'),
    ("reg", '®'),
    ("trade", '™'),
    ("deg", '°'),
    ("middot", '·'),
    ("bull", '•'),
    ("hellip", '…'),
    ("ndash", '–'),
    ("mdash", '—'),
    ("lsquo", '‘'),
    ("rsquo", '’'),
    ("ldquo", '“'),
    ("rdquo", '”'),
    ("laquo", '«'),
    ("raquo", '»'),
    ("times", '×'),
    ("euro", '€'),
    ("pound", '£'),
    ("yen", '¥'),
    ("sect", '§'),
    ("para", '¶'),
];

/// XML's own names, which are left for the parser.
const XML_NAMES: [&str; 5] = ["amp", "lt", "gt", "quot", "apos"];

/// The longest name looked for. Every name above is shorter.
const LONGEST_NAME: usize = 32;

/// FreeMind's built-in icons that have an emoji saying the same.
const ICONS: &[(&str, &str)] = &[
    ("button_ok", "✅"),
    ("button_cancel", "❌"),
    ("full-1", "1️⃣"),
    ("full-2", "2️⃣"),
    ("full-3", "3️⃣"),
    ("full-4", "4️⃣"),
    ("full-5", "5️⃣"),
    ("full-6", "6️⃣"),
    ("full-7", "7️⃣"),
    ("full-8", "8️⃣"),
    ("full-9", "9️⃣"),
    ("idea", "💡"),
    ("help", "❓"),
    ("yes", "❗"),
    ("messagebox_warning", "⚠️"),
    ("stopsign", "🛑"),
    ("flag", "🚩"),
    ("bookmark", "⭐"),
    ("ksmiletris", "🙂"),
    ("smily_bad", "🙁"),
    ("clock", "🕒"),
    ("calendar", "📅"),
    ("pencil", "✏️"),
    ("attach", "📎"),
    ("info", "ℹ️"),
    ("gohome", "🏠"),
    ("Mail", "✉️"),
    ("up", "⬆️"),
    ("down", "⬇️"),
    ("forward", "➡️"),
    ("back", "⬅️"),
];

/// The map a FreeMind or Freeplane file holds.
pub fn freemind_to_map(bytes: &[u8]) -> Result<MindMap, ReadError> {
    let text = with_xml_names(&xml::text(bytes));
    let document = xml::parse(&text)?;
    let root = document.root_element();
    if root.tag_name().name() != "map" {
        return Err(KIND);
    }
    let Some(centre) = xml::child(root, "node") else { return Ok(MapBuilder::new(Topic::default()).finish(Vec::new())) };

    let mut relations = Vec::new();
    let mut builder = MapBuilder::new(topic_of(centre, false, &mut relations));
    // Each node due to be read, with the topic it goes under, the next one
    // last.
    let mut stack: Vec<(Xml, usize)> = nodes_in(centre).map(|node| (node, MapBuilder::CENTRE)).collect();
    while let Some((node, parent)) = stack.pop() {
        let topic = topic_of(node, parent == MapBuilder::CENTRE, &mut relations);
        let Some(index) = builder.add(parent, topic) else { break };
        if xml::child(node, "cloud").is_some() {
            builder.frame(index, String::new());
        }
        stack.extend(nodes_in(node).map(|child| (child, index)));
    }
    Ok(builder.finish(relations))
}

/// The nodes directly inside `node`, last first, to go on a stack.
fn nodes_in<'a, 'input>(node: Xml<'a, 'input>) -> impl Iterator<Item = Xml<'a, 'input>> {
    xml::children(node, "node").collect::<Vec<_>>().into_iter().rev()
}

/// One node's topic, without what is under it. Its arrows are added to
/// `relations`.
fn topic_of(node: Xml, main: bool, relations: &mut Vec<Relation>) -> Topic {
    let rich = |kind| rich_content(node, kind);
    let title = match node.attribute("TEXT") {
        Some(text) => text.to_string(),
        None => rich("NODE").flat_map(paragraphs).collect::<Vec<_>>().join("\n"),
    };
    let mut topic = Topic::titled(&title);
    topic.id = node.attribute("ID").unwrap_or_default().to_string();
    let note_lines = rich("DETAILS").chain(rich("NOTE")).flat_map(paragraphs);
    topic.note = note_lines.map(|line| Node::new("paragraph").with_content(vec![Node::text(line, Vec::new())])).collect();
    topic.href = node.attribute("LINK").and_then(web_link);
    topic.folded = node.attribute("FOLDED") == Some("true");
    if main {
        topic.side = match node.attribute("POSITION") {
            Some("left") => Some(Side::Left),
            Some("right") => Some(Side::Right),
            _ => None,
        };
    }
    for icon in xml::children(node, "icon") {
        let Some(name) = icon.attribute("BUILTIN") else { continue };
        let name = if name.starts_with("flag-") { "flag" } else { name };
        let Some(&(_, marker)) = ICONS.iter().find(|(known, _)| *known == name) else { continue };
        if !topic.markers.iter().any(|held| held == marker) {
            topic.markers.push(marker.to_string());
        }
    }

    let arrows: Vec<&str> = xml::children(node, "arrowlink").filter_map(|arrow| arrow.attribute("DESTINATION")).collect();
    if !arrows.is_empty() && topic.id.is_empty() {
        // An arrow is named by the topic it leaves, so one from a node the
        // file gave no id needs one.
        topic.id = uuid::Uuid::new_v4().to_string();
    }
    for to in arrows {
        relations.push(Relation { from: topic.id.clone(), to: to.to_string(), title: String::new() });
    }
    topic
}

/// The rich contents of this `TYPE` directly inside `node`.
fn rich_content<'a, 'input>(node: Xml<'a, 'input>, kind: &'static str) -> impl Iterator<Item = Xml<'a, 'input>> {
    xml::children(node, "richcontent").filter(move |rich| rich.attribute("TYPE") == Some(kind))
}

/// The words of a rich content, a line for each paragraph, list item or
/// division, or one for the whole when it has none. Runs of spaces and
/// line breaks are one space, as HTML shows them; a no-break space stays.
fn paragraphs(rich: Xml) -> Vec<String> {
    let mut lines = Vec::new();
    let mut line = String::new();
    let mut flush = |line: &mut String| {
        let words: Vec<&str> = line.split(|character: char| character.is_ascii_whitespace()).filter(|word| !word.is_empty()).collect();
        if !words.is_empty() {
            lines.push(words.join(" "));
        }
        line.clear();
    };
    // The blocks open at the node being read, each by where it ends in
    // the text. `descendants` walks without recursing, however deep the
    // content is.
    let mut open: Vec<usize> = Vec::new();
    for node in rich.descendants() {
        let at = node.range().start;
        while open.last().is_some_and(|&end| end <= at) {
            open.pop();
            flush(&mut line);
        }
        if is_block(node) {
            flush(&mut line);
            open.push(node.range().end);
        } else if node.is_text() {
            line.push_str(node.text().unwrap_or_default());
        }
    }
    flush(&mut line);
    lines
}

fn is_block(node: Xml) -> bool {
    node.is_element() && matches!(node.tag_name().name().to_ascii_lowercase().as_str(), "p" | "li" | "div")
}

/// The text with each `&name;` that XML has not made into what XML reads:
/// the character, for a name HTML has and FreeMind writes, or the name as
/// it was written.
fn with_xml_names(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    let mut rest = text;
    while let Some(at) = rest.find('&') {
        out.push_str(&rest[..at]);
        rest = &rest[at + 1..];
        let length = rest.bytes().take(LONGEST_NAME + 1).take_while(u8::is_ascii_alphanumeric).count();
        let name = &rest[..length];
        let named = length > 0 && length <= LONGEST_NAME && rest[length..].starts_with(';');
        if !named || XML_NAMES.contains(&name) {
            // A character's number, XML's own name, or no name at all, is
            // the parser's to read.
            out.push('&');
            continue;
        }
        match HTML_NAMES.iter().find(|(known, _)| *known == name) {
            Some(&(_, character)) => out.push(character),
            None => {
                out.push_str("&amp;");
                out.push_str(name);
                out.push(';');
            }
        }
        rest = &rest[length + 1..];
    }
    out.push_str(rest);
    out
}
