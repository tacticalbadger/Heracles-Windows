//! OPML: outlines, read as a mind map and written from one.
//!
//! What comes in: each `outline` as a topic, its `text` (or `title`) as the
//! title, `_note` as the note, a paragraph to a line, `url` or `htmlUrl` as
//! the link when it leads to the web or to mail, and `_status` as the
//! checkbox. Which outline is the centre follows from the head's title: see
//! `opml_to_map`.
//!
//! Left out: every other attribute, the rest of the head, and links of any
//! other kind, which would open a file or run something.
//!
//! What goes out: the centre as the first top outline and each floating
//! topic as another, each topic with its title, its note as plain text and
//! its link.

use super::xml;
use super::{ReadError, paragraphs, web_link};
use crate::doc::mindmap::{MapBuilder, MindMap, Topic, topics_under};
use crate::doc::{Document, Node};
use roxmltree::Node as Xml;

const KIND: ReadError = ReadError::NotThisKind("an OPML file");

/// The map an OPML file holds. When the head's title is the first top
/// outline's, that outline is the centre and the other top outlines float;
/// else a lone top outline is the centre; else the head's title is, with
/// every top outline a main topic.
pub fn opml_to_map(bytes: &[u8]) -> Result<MindMap, ReadError> {
    let text = xml::text(bytes);
    let document = xml::parse(&text)?;
    let root = document.root_element();
    if root.tag_name().name() != "opml" {
        return Err(KIND);
    }
    let head_title = xml::child(root, "head")
        .and_then(|head| xml::child(head, "title"))
        .and_then(|title| title.text())
        .map(str::trim)
        .unwrap_or_default();
    let tops: Vec<Xml> = xml::child(root, "body").map(|body| xml::children(body, "outline").collect()).unwrap_or_default();

    let names_the_first = tops.first().is_some_and(|first| !head_title.is_empty() && title_of(*first).trim() == head_title);
    let mut builder;
    // Each outline due to be read, with the topic it goes under, the next
    // one last.
    let mut stack: Vec<(Xml, usize)> = Vec::new();
    let mut floating: Vec<Xml> = Vec::new();
    if names_the_first || tops.len() == 1 {
        builder = MapBuilder::new(topic_of(tops[0]));
        stack.extend(outlines_in(tops[0]).map(|outline| (outline, MapBuilder::CENTRE)));
        floating.extend(&tops[1..]);
    } else {
        builder = MapBuilder::new(Topic::titled(head_title));
        stack.extend(tops.iter().rev().map(|&outline| (outline, MapBuilder::CENTRE)));
    }

    'reading: for root in std::iter::once(None).chain(floating.into_iter().map(Some)) {
        if let Some(outline) = root {
            let Some(index) = builder.add_floating(topic_of(outline)) else { break };
            stack.extend(outlines_in(outline).map(|child| (child, index)));
        }
        while let Some((outline, parent)) = stack.pop() {
            let Some(index) = builder.add(parent, topic_of(outline)) else { break 'reading };
            stack.extend(outlines_in(outline).map(|child| (child, index)));
        }
    }
    Ok(builder.finish(Vec::new()))
}

/// The outlines directly inside `outline`, last first, to go on a stack.
fn outlines_in<'a, 'input>(outline: Xml<'a, 'input>) -> impl Iterator<Item = Xml<'a, 'input>> {
    xml::children(outline, "outline").collect::<Vec<_>>().into_iter().rev()
}

fn title_of<'a>(outline: Xml<'a, '_>) -> &'a str {
    outline.attribute("text").filter(|text| !text.is_empty()).or_else(|| outline.attribute("title")).unwrap_or_default()
}

/// One outline's topic, without what is under it.
fn topic_of(outline: Xml) -> Topic {
    let mut topic = Topic::titled(title_of(outline));
    if let Some(note) = outline.attribute("_note") {
        topic.note = paragraphs(note);
    }
    topic.href = outline.attribute("url").or_else(|| outline.attribute("htmlUrl")).and_then(web_link);
    topic.check = match outline.attribute("_status") {
        Some("checked") => Some(true),
        Some("unchecked") => Some(false),
        _ => None,
    };
    topic
}

/// What is written for one topic: its opening, or the closing of one that
/// held others.
enum Step<'a> {
    Open(&'a Topic, usize),
    Close(usize),
}

/// The map as an OPML 2.0 file.
pub fn map_to_opml(map: &MindMap) -> String {
    let mut out = String::from("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<opml version=\"2.0\">\n  <head>\n");
    out.push_str(&format!("    <title>{}</title>\n", escaped(&map.centre.plain_title())));
    out.push_str("  </head>\n  <body>\n");
    let mut stack: Vec<Step> = map.floating.iter().rev().map(|topic| Step::Open(topic, 2)).collect();
    stack.push(Step::Open(&map.centre, 2));
    while let Some(step) = stack.pop() {
        match step {
            Step::Close(depth) => out.push_str(&format!("{}</outline>\n", "  ".repeat(depth))),
            Step::Open(topic, depth) => {
                out.push_str(&"  ".repeat(depth));
                out.push_str(&format!("<outline text=\"{}\"", escaped(&topic.plain_title())));
                if !topic.note.is_empty() {
                    let note = Document { root: Node::new("doc").with_content(topic.note.clone()) }.plain_text();
                    out.push_str(&format!(" _note=\"{}\"", escaped(&note)));
                }
                if let Some(href) = topic.href.as_deref().filter(|href| !href.is_empty()) {
                    out.push_str(&format!(" url=\"{}\"", escaped(href)));
                }
                let under = topics_under(topic);
                if under.is_empty() {
                    out.push_str("/>\n");
                    continue;
                }
                out.push_str(">\n");
                stack.push(Step::Close(depth));
                stack.extend(under.into_iter().rev().map(|child| Step::Open(child, depth + 1)));
            }
        }
    }
    out.push_str("  </body>\n</opml>\n");
    out
}

/// Text as XML reads it back, in an attribute or between tags. A tab and a
/// line break are written as references, so that an attribute keeps them;
/// other control characters, and what XML may not hold at all, are left
/// out.
fn escaped(text: &str) -> String {
    let mut out = String::with_capacity(text.len());
    for character in text.chars() {
        match character {
            '&' => out.push_str("&amp;"),
            '<' => out.push_str("&lt;"),
            '>' => out.push_str("&gt;"),
            '"' => out.push_str("&quot;"),
            '\t' => out.push_str("&#9;"),
            '\n' => out.push_str("&#10;"),
            '\r' => out.push_str("&#13;"),
            '\u{FFFE}' | '\u{FFFF}' => {}
            character if character.is_control() => {}
            character => out.push(character),
        }
    }
    out
}
