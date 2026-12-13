//! Word documents: `.docx`.
//!
//! What comes in: headings by the name of their style, paragraphs, bold,
//! italic, underline and strikethrough, links to the web, lists by the
//! file's numbering definitions, tables of text, pictures that are inside
//! the file, text boxes, footnotes and endnotes, and what a field last
//! showed. Tracked changes are read as if all were accepted.
//!
//! Left out: comments, headers and footers, page and section breaks, fonts,
//! sizes, colours, alignment, charts, and other embedded things. A picture
//! the file only points to, on a disk or on the web, is left out too, and
//! nothing is made that would fetch it later.

use super::ReadError;
use super::xml::{self, Relationship};
use super::zip::Archive;
use crate::doc::html::link_mark;
use crate::doc::table::{CellBlocks, MAX_COLUMNS, TableBudget, inline_of_blocks, table_or_contents};
use crate::doc::{Document, Mark, Node};
use roxmltree::Node as Xml;
use serde_json::Value;
use std::collections::HashMap;

const KIND: ReadError = ReadError::NotThisKind("a Word document");

/// How deep the document's structure is followed. Deeper than any person
/// nests anything, the words are kept and the structure is let go, so that
/// a file made to be deep cannot run the reader out of stack.
const MAX_DEPTH: usize = 200;

/// How far a style is followed through the styles it is based on.
const MAX_STYLE_STEPS: usize = 20;

/// The deepest level a list has in Word: its ninth, counted from nothing.
/// A file may say a paragraph is at any level. A list is nested as deep as
/// its level, and a page nested without end cannot be walked.
const DEEPEST_LIST_LEVEL: usize = 8;

/// How many fields inside one another are followed. Word nests a few. A
/// file may open any number and close none, and every run is asked of
/// every open field whether it is inside a link.
const MAX_OPEN_FIELDS: usize = 16;

/// Bold and its like, each on, off, or not said.
#[derive(Debug, Clone, Copy, Default)]
struct Toggles {
    bold: Option<bool>,
    italic: Option<bool>,
    underline: Option<bool>,
    strike: Option<bool>,
}

impl Toggles {
    /// These, with `under` showing through wherever these say nothing.
    fn over(self, under: Toggles) -> Toggles {
        Toggles {
            bold: self.bold.or(under.bold),
            italic: self.italic.or(under.italic),
            underline: self.underline.or(under.underline),
            strike: self.strike.or(under.strike),
        }
    }

    /// Read a run's properties, or a style's.
    fn read(properties: Xml) -> Toggles {
        // Present with no value is on. Only a value that says off is off.
        let on = |node: Xml| !matches!(xml::attribute(node, "val"), Some("0" | "false" | "off" | "none"));
        let mut toggles = Toggles::default();
        for property in properties.children().filter(Xml::is_element) {
            match property.tag_name().name() {
                "b" => toggles.bold = Some(on(property)),
                "i" => toggles.italic = Some(on(property)),
                "u" => toggles.underline = Some(on(property)),
                "strike" | "dstrike" => toggles.strike = Some(toggles.strike.unwrap_or(false) || on(property)),
                _ => {}
            }
        }
        toggles
    }

    /// The marks these are, in the order the editor keeps marks.
    fn marks(self, link: Option<&Mark>) -> Vec<Mark> {
        let mut marks: Vec<Mark> = link.cloned().into_iter().collect();
        let named = [("bold", self.bold), ("italic", self.italic), ("strike", self.strike), ("underline", self.underline)];
        marks.extend(named.iter().filter(|(_, on)| *on == Some(true)).map(|(name, _)| Mark::new(name)));
        marks
    }
}

/// A style as the file defines it.
#[derive(Debug, Default)]
struct Style {
    based_on: Option<String>,
    /// The heading level its name or its outline level gives it.
    heading: Option<usize>,
    toggles: Toggles,
    /// The list its paragraphs belong to: the list's id and the level.
    list: Option<(String, usize)>,
}

/// A style with everything it takes from the styles it is based on.
#[derive(Debug, Default)]
struct Resolved {
    heading: Option<usize>,
    toggles: Toggles,
    list: Option<(String, usize)>,
}

/// One level of a list, as the numbering definitions give it.
#[derive(Debug, Clone, Copy)]
struct Level {
    ordered: bool,
    start: i64,
}

/// Which list a paragraph is an item of.
#[derive(Debug, Clone)]
struct ListInfo {
    list: String,
    depth: usize,
    level: Level,
}

/// A block as it is found, before items are gathered into lists.
enum Flat {
    Block(Node),
    Item { info: ListInfo, content: Vec<Node> },
}

/// What is found inside a paragraph, in order.
enum Inline {
    /// Text or a hard break.
    Node(Node),
    /// A picture, which is a block of its own and splits the paragraph.
    Picture(Node),
}

/// A field in progress: a date, a page reference, a link. Its instruction
/// comes first and is never shown. What it last showed follows.
struct Field {
    instruction: String,
    showing: bool,
    link: Option<Mark>,
}

/// A part that holds notes, and its own relationships.
struct Notes<'a, 'input> {
    document: Option<&'a roxmltree::Document<'input>>,
    relations: &'a HashMap<String, Relationship>,
}

struct Reader<'a, 'input> {
    archive: &'a Archive<'a>,
    /// The relationships of the part being read.
    relations: &'a HashMap<String, Relationship>,
    styles: HashMap<String, Style>,
    levels: HashMap<(String, usize), Level>,
    footnotes: Notes<'a, 'input>,
    endnotes: Notes<'a, 'input>,
    store_image: &'a mut dyn FnMut(&[u8], &str) -> Option<String>,
    budget: TableBudget,
    depth: usize,
    /// The notes referred to so far, in order: whether each is an endnote,
    /// and its id. A note's number is its place here.
    notes: Vec<(bool, String)>,
    /// The same notes, by where each is in that order.
    note_places: HashMap<(bool, String), usize>,
    fields: Vec<Field>,
    /// How many fields are open beyond those that are followed. Each is
    /// closed by an end of its own before any that is followed is.
    fields_not_followed: usize,
}

/// A Word document as a page. `store_image` is given the bytes and the MIME
/// type of each picture in the file and answers the address to store for
/// it, or `None` to leave the picture out.
pub fn docx_to_doc(
    bytes: &[u8],
    store_image: &mut dyn FnMut(&[u8], &str) -> Option<String>,
) -> Result<Document, ReadError> {
    // The old `.doc`, and a `.docx` with a password on it, are not zips.
    let archive = Archive::open(bytes).map_err(|_| KIND)?;
    let root = xml::relationships(&archive, "")?;
    let main_path = root
        .values()
        .find(|relation| relation.kind == "officeDocument" && !relation.external)
        .map_or("word/document.xml".to_string(), |relation| relation.target.clone());
    let main_text = xml::text(&archive.read(&main_path)?.ok_or(KIND)?);
    let main = xml::parse(&main_text)?;
    if main.root_element().tag_name().name() != "document" {
        return Err(KIND);
    }

    let relations = xml::relationships(&archive, &main_path)?;
    let folder = main_path.rsplit_once('/').map_or("", |(folder, _)| folder);
    let path_of = |kind: &str| {
        relations
            .values()
            .find(|relation| relation.kind == kind && !relation.external)
            .map_or_else(|| xml::resolve(folder, &format!("{kind}.xml")), |relation| relation.target.clone())
    };
    let read = |path: &str| -> Result<Option<String>, ReadError> { Ok(archive.read(path)?.map(|bytes| xml::text(&bytes))) };
    let (footnotes_path, endnotes_path) = (path_of("footnotes"), path_of("endnotes"));
    let styles_text = read(&path_of("styles"))?;
    let numbering_text = read(&path_of("numbering"))?;
    let footnotes_text = read(&footnotes_path)?;
    let endnotes_text = read(&endnotes_path)?;
    let styles = styles_text.as_deref().map(xml::parse).transpose()?;
    let numbering = numbering_text.as_deref().map(xml::parse).transpose()?;
    let footnotes = footnotes_text.as_deref().map(xml::parse).transpose()?;
    let endnotes = endnotes_text.as_deref().map(xml::parse).transpose()?;
    let footnote_relations = xml::relationships(&archive, &footnotes_path)?;
    let endnote_relations = xml::relationships(&archive, &endnotes_path)?;

    let mut reader = Reader {
        archive: &archive,
        relations: &relations,
        styles: styles.as_ref().map(|styles| read_styles(styles.root_element())).unwrap_or_default(),
        levels: numbering.as_ref().map(|numbering| read_levels(numbering.root_element())).unwrap_or_default(),
        footnotes: Notes { document: footnotes.as_ref(), relations: &footnote_relations },
        endnotes: Notes { document: endnotes.as_ref(), relations: &endnote_relations },
        store_image,
        budget: TableBudget::page(),
        depth: 0,
        notes: Vec::new(),
        note_places: HashMap::new(),
        fields: Vec::new(),
        fields_not_followed: 0,
    };
    let mut blocks = xml::child(main.root_element(), "body").map(|body| reader.blocks(body)).unwrap_or_default();
    blocks.extend(reader.listed_notes());
    if blocks.is_empty() {
        return Ok(Document::empty());
    }
    let mut document = Document { root: Node::new("doc").with_content(blocks) };
    document.limit_depth();
    Ok(document)
}

fn read_styles(root: Xml) -> HashMap<String, Style> {
    let mut styles = HashMap::new();
    for style in xml::children(root, "style") {
        let Some(id) = xml::attribute(style, "styleId") else { continue };
        let paragraph = xml::child(style, "pPr");
        // A style is a heading by its name, which Word writes in English
        // whatever language it runs in, or by its outline level.
        let name = xml::value(style, "name").unwrap_or_default().trim().to_ascii_lowercase();
        let by_name = match name.as_str() {
            "title" => Some(1),
            _ => name.strip_prefix("heading ").and_then(|level| level.parse::<usize>().ok()).filter(|level| (1..=9).contains(level)),
        };
        let by_outline = paragraph
            .and_then(|paragraph| xml::value(paragraph, "outlineLvl"))
            .and_then(|level| level.parse::<usize>().ok())
            .filter(|level| *level < 9)
            .map(|level| level + 1);
        styles.insert(
            id.to_string(),
            Style {
                based_on: xml::value(style, "basedOn").map(String::from),
                heading: by_name.or(by_outline),
                toggles: xml::child(style, "rPr").map(Toggles::read).unwrap_or_default(),
                list: paragraph.and_then(list_of),
            },
        );
    }
    styles
}

/// The list a paragraph's properties put it in: the list's id, and the
/// level, which is the first when it is not said.
fn list_of(paragraph_properties: Xml) -> Option<(String, usize)> {
    let numbering = xml::child(paragraph_properties, "numPr")?;
    let list = xml::value(numbering, "numId")?.to_string();
    let level = xml::value(numbering, "ilvl").and_then(|level| level.parse::<usize>().ok()).unwrap_or(0);
    Some((list, level.min(DEEPEST_LIST_LEVEL)))
}

/// Every level of every list: whether it is numbered, and from what.
fn read_levels(root: Xml) -> HashMap<(String, usize), Level> {
    let level_of = |level: Xml| -> Option<(usize, Level)> {
        let depth = xml::attribute(level, "ilvl")?.parse::<usize>().ok()?;
        // Whatever is not a bullet counts: numbers, letters, Roman numerals.
        let ordered = !matches!(xml::value(level, "numFmt"), Some("bullet" | "none") | None);
        Some((depth, Level { ordered, start: xml::value(level, "start").and_then(|start| start.parse().ok()).unwrap_or(1) }))
    };

    let mut definitions: HashMap<&str, HashMap<usize, Level>> = HashMap::new();
    for definition in xml::children(root, "abstractNum") {
        let Some(id) = xml::attribute(definition, "abstractNumId") else { continue };
        definitions.insert(id, xml::children(definition, "lvl").filter_map(level_of).collect());
    }
    let mut levels = HashMap::new();
    for list in xml::children(root, "num") {
        let Some(id) = xml::attribute(list, "numId") else { continue };
        let mut own = xml::value(list, "abstractNumId").and_then(|id| definitions.get(id)).cloned().unwrap_or_default();
        // A list may change a level of its definition, or where it starts.
        for change in xml::children(list, "lvlOverride") {
            let Some(depth) = xml::attribute(change, "ilvl").and_then(|depth| depth.parse::<usize>().ok()) else { continue };
            if let Some((_, level)) = xml::child(change, "lvl").and_then(level_of) {
                own.insert(depth, level);
            }
            if let Some(start) = xml::value(change, "startOverride").and_then(|start| start.parse().ok()) {
                own.entry(depth).or_insert(Level { ordered: true, start }).start = start;
            }
        }
        levels.extend(own.into_iter().map(|(depth, level)| ((id.to_string(), depth), level)));
    }
    levels
}

/// The branch to read of two ways of saying one thing: the one for
/// programs that do not know the newer way, which is plainer, when it is
/// there. Reading both would bring a text box in twice.
fn alternate<'a, 'input>(choice: Xml<'a, 'input>) -> Option<Xml<'a, 'input>> {
    xml::child(choice, "Fallback").or_else(|| xml::child(choice, "Choice"))
}

/// The link a field's instruction makes: `HYPERLINK "https://…"`. One that
/// leads to a place in the document (`HYPERLINK \l "name"`) is no link.
fn field_link(instruction: &str) -> Option<Mark> {
    let instruction = instruction.trim_start();
    let (word, rest) = instruction.split_at(instruction.find(char::is_whitespace)?);
    if !word.eq_ignore_ascii_case("HYPERLINK") {
        return None;
    }
    let address = rest.trim_start().strip_prefix('"')?;
    link_mark(&address[..address.find('"')?])
}

/// The words under a node, a paragraph for each paragraph of the file,
/// read without following its structure.
fn words_of(node: Xml) -> Vec<Node> {
    let mut lines: Vec<String> = vec![String::new()];
    for inner in node.descendants().filter(Xml::is_element) {
        match inner.tag_name().name() {
            "p" => lines.push(String::new()),
            "t" => lines.last_mut().expect("there is always a line").push_str(inner.text().unwrap_or_default()),
            _ => {}
        }
    }
    let said = lines.into_iter().filter(|line| !line.trim().is_empty());
    said.map(|line| Node::new("paragraph").with_content(vec![Node::text(line.trim(), Vec::new())])).collect()
}

fn is_empty_paragraph(block: &Node) -> bool {
    block.kind == "paragraph" && block.content.is_empty()
}

/// Leave one empty paragraph where the file has several in a row, which is
/// how space is made in Word, and none at the start or the end.
fn without_extra_space(blocks: Vec<Node>) -> Vec<Node> {
    let mut kept: Vec<Node> = Vec::new();
    for block in blocks {
        if is_empty_paragraph(&block) && kept.last().is_none_or(is_empty_paragraph) {
            continue;
        }
        kept.push(block);
    }
    if kept.last().is_some_and(is_empty_paragraph) {
        kept.pop();
    }
    kept
}

/// What was found in a paragraph, as blocks: a paragraph (or a heading) for
/// each stretch of text, and each picture between them. Text that is only
/// space is nothing.
fn pieces(items: Vec<Inline>, template: &Node) -> Vec<Node> {
    let mut pieces = Vec::new();
    let mut run: Vec<Node> = Vec::new();
    let flush = |run: &mut Vec<Node>, pieces: &mut Vec<Node>| {
        let content = tidy_run(std::mem::take(run));
        if !content.is_empty() {
            pieces.push(template.clone().with_content(content));
        }
    };
    for item in items {
        match item {
            Inline::Node(node) => run.push(node),
            Inline::Picture(picture) => {
                flush(&mut run, &mut pieces);
                pieces.push(picture);
            }
        }
    }
    flush(&mut run, &mut pieces);
    pieces
}

/// Join runs of text that carry the same marks, and take the space and the
/// breaks off both ends.
fn tidy_run(run: Vec<Node>) -> Vec<Node> {
    let mut joined: Vec<Node> = Vec::new();
    for node in run {
        match (joined.last_mut(), &node.text) {
            (Some(Node { text: Some(before), marks, .. }), Some(text)) if *marks == node.marks => before.push_str(text),
            _ => joined.push(node),
        }
    }
    let is_space = |node: &Node| node.text.as_deref().is_none_or(|text| text.trim().is_empty());
    while joined.last().is_some_and(is_space) {
        joined.pop();
    }
    let leading = joined.iter().take_while(|node| is_space(node)).count();
    joined.drain(..leading);
    if let Some(Node { text: Some(first), .. }) = joined.first_mut() {
        *first = first.trim_start().to_string();
    }
    if let Some(Node { text: Some(last), .. }) = joined.last_mut() {
        *last = last.trim_end().to_string();
    }
    joined
}

/// Gather the items of lists into lists. Items that follow one another in
/// one list are that list. A deeper item goes inside the item before it.
fn assemble(flat: Vec<Flat>) -> Vec<Node> {
    struct Open {
        info: ListInfo,
        items: Vec<Node>,
    }
    fn list_node(open: Open) -> Node {
        let list = if open.info.level.ordered {
            Node::new("orderedList").with_attr("start", open.info.level.start)
        } else {
            Node::new("bulletList")
        };
        list.with_content(open.items)
    }
    /// End the innermost list: it goes inside the last item of the list
    /// around it, or out to the page when there is none.
    fn close(open: &mut Vec<Open>, out: &mut Vec<Node>) {
        let Some(finished) = open.pop() else { return };
        let node = list_node(finished);
        match open.last_mut().and_then(|around| around.items.last_mut()) {
            Some(item) => item.content.push(node),
            None => out.push(node),
        }
    }

    let mut out = Vec::new();
    let mut open: Vec<Open> = Vec::new();
    for found in flat {
        match found {
            Flat::Block(block) => {
                while !open.is_empty() {
                    close(&mut open, &mut out);
                }
                out.push(block);
            }
            Flat::Item { info, mut content } => {
                while open.last().is_some_and(|last| last.info.depth > info.depth) {
                    close(&mut open, &mut out);
                }
                // The same depth in another list, or of another kind, is a
                // list of its own.
                let differs = |last: &Open| {
                    last.info.depth == info.depth && (last.info.list != info.list || last.info.level.ordered != info.level.ordered)
                };
                if open.last().is_some_and(differs) {
                    close(&mut open, &mut out);
                }
                if open.last().is_none_or(|last| last.info.depth < info.depth) {
                    open.push(Open { info, items: Vec::new() });
                }
                // An item begins with a paragraph.
                if content.first().is_none_or(|first| first.kind != "paragraph") {
                    content.insert(0, Node::new("paragraph"));
                }
                open.last_mut().expect("a list was just opened").items.push(Node::new("listItem").with_content(content));
            }
        }
    }
    while !open.is_empty() {
        close(&mut open, &mut out);
    }
    out
}

impl<'a, 'input> Reader<'a, 'input> {
    /// A style with what it takes from the styles it is based on. The
    /// nearer style wins.
    fn resolved(&self, id: Option<&str>) -> Resolved {
        let mut resolved = Resolved::default();
        let mut next = id;
        for _ in 0..MAX_STYLE_STEPS {
            let Some(style) = next.and_then(|id| self.styles.get(id)) else { break };
            resolved.toggles = resolved.toggles.over(style.toggles);
            resolved.heading = resolved.heading.or(style.heading);
            resolved.list = resolved.list.or_else(|| style.list.clone());
            next = style.based_on.as_deref();
        }
        resolved
    }

    /// The blocks inside a node: the body, a table's cell, a text box, a note.
    fn blocks(&mut self, parent: Xml) -> Vec<Node> {
        let mut flat = Vec::new();
        self.blocks_within(parent, &mut flat);
        without_extra_space(assemble(flat))
    }

    /// One level further in, unless that is deeper than is followed.
    fn blocks_within(&mut self, parent: Xml, flat: &mut Vec<Flat>) {
        if self.depth >= MAX_DEPTH {
            flat.extend(words_of(parent).into_iter().map(Flat::Block));
            return;
        }
        self.depth += 1;
        for child in parent.children().filter(Xml::is_element) {
            match child.tag_name().name() {
                "p" => self.paragraph(child, flat),
                "tbl" => flat.extend(self.table(child).into_iter().map(Flat::Block)),
                // Wrappers that say something about what is inside them,
                // and nothing a page keeps. An insertion is kept: tracked
                // changes are read as if accepted. A deletion is not.
                "sdt" => {
                    if let Some(content) = xml::child(child, "sdtContent") {
                        self.blocks_within(content, flat);
                    }
                }
                "ins" | "moveTo" | "customXml" | "smartTag" => self.blocks_within(child, flat),
                "AlternateContent" => {
                    if let Some(branch) = alternate(child) {
                        self.blocks_within(branch, flat);
                    }
                }
                _ => {}
            }
        }
        self.depth -= 1;
    }

    fn paragraph(&mut self, paragraph: Xml, flat: &mut Vec<Flat>) {
        let properties = xml::child(paragraph, "pPr");
        let style = self.resolved(properties.and_then(|properties| xml::value(properties, "pStyle")));
        let outline = properties
            .and_then(|properties| xml::value(properties, "outlineLvl"))
            .and_then(|level| level.parse::<usize>().ok())
            .filter(|level| *level < 9);
        // Deeper than four is four, as for HTML.
        let heading = style.heading.or(outline.map(|level| level + 1)).map(|level| level.min(4));
        // List 0 is how a paragraph says it is in no list after all.
        let list = properties.and_then(list_of).or(style.list).filter(|(list, _)| list != "0");

        // A heading is bold because it is a heading. Only what its own
        // runs say is a mark.
        let base = if heading.is_some() { Toggles::default() } else { style.toggles };
        let mut items = Vec::new();
        let mut after = Vec::new();
        self.inline(paragraph, base, None, &mut items, &mut after);
        // An instruction never runs past its paragraph. One that seems to
        // is a broken field, and must not hide the rest of the document.
        for field in &mut self.fields {
            field.showing = true;
        }

        let template = match heading {
            Some(level) => Node::new("heading").with_attr("level", level as i64),
            None => Node::new("paragraph"),
        };
        let found = pieces(items, &template);
        match (heading, list) {
            (None, Some((list, depth))) => {
                // An item with nothing in it is a bullet beside nothing.
                if !found.is_empty() {
                    let level = self.levels.get(&(list.clone(), depth)).copied().unwrap_or(Level { ordered: false, start: 1 });
                    flat.push(Flat::Item { info: ListInfo { list, depth, level }, content: found });
                }
            }
            _ if found.is_empty() => flat.push(Flat::Block(Node::new("paragraph"))),
            _ => flat.extend(found.into_iter().map(Flat::Block)),
        }
        flat.extend(after.into_iter().map(Flat::Block));
    }

    /// What is inside a paragraph, or inside something inside one.
    fn inline(&mut self, parent: Xml, base: Toggles, link: Option<&Mark>, items: &mut Vec<Inline>, after: &mut Vec<Node>) {
        if self.depth >= MAX_DEPTH {
            let words: String = words_of(parent).iter().filter_map(|line| line.content.first()?.text.clone()).collect::<Vec<_>>().join(" ");
            if !words.is_empty() {
                items.push(Inline::Node(Node::text(words, Vec::new())));
            }
            return;
        }
        self.depth += 1;
        for child in parent.children().filter(Xml::is_element) {
            match child.tag_name().name() {
                "r" => self.run(child, base, link, items, after),
                "hyperlink" => {
                    let relations = self.relations;
                    let own = xml::attribute(child, "id")
                        .and_then(|id| relations.get(id))
                        .filter(|relation| relation.external)
                        .and_then(|relation| link_mark(&relation.target));
                    self.inline(child, base, own.as_ref().or(link), items, after);
                }
                "fldSimple" => {
                    let own = xml::attribute(child, "instr").and_then(field_link);
                    self.inline(child, base, own.as_ref().or(link), items, after);
                }
                "sdt" => {
                    if let Some(content) = xml::child(child, "sdtContent") {
                        self.inline(content, base, link, items, after);
                    }
                }
                "ins" | "moveTo" | "smartTag" | "customXml" | "bdo" | "dir" => self.inline(child, base, link, items, after),
                "AlternateContent" => {
                    if let Some(branch) = alternate(child) {
                        self.inline(branch, base, link, items, after);
                    }
                }
                // An equation: its letters and numbers, as plain text.
                "oMath" | "oMathPara" => {
                    let said: String = child.descendants().filter(|inner| inner.tag_name().name() == "t").filter_map(|inner| inner.text()).collect();
                    if !said.is_empty() {
                        items.push(Inline::Node(Node::text(said, Vec::new())));
                    }
                }
                _ => {}
            }
        }
        self.depth -= 1;
    }

    fn run(&mut self, run: Xml, base: Toggles, link: Option<&Mark>, items: &mut Vec<Inline>, after: &mut Vec<Node>) {
        let properties = xml::child(run, "rPr");
        let own = properties.map(Toggles::read).unwrap_or_default();
        let named = properties.and_then(|properties| xml::value(properties, "rStyle"));
        let toggles = own.over(self.resolved(named).toggles).over(base);

        for child in run.children().filter(Xml::is_element) {
            // Looked up for each piece: a field may begin or end in this run.
            let field_link = self.fields.iter().rev().find_map(|field| field.link.clone());
            let in_instruction = self.fields.iter().any(|field| !field.showing);
            let marks = toggles.marks(link.or(field_link.as_ref()));
            let mut text = |text: &str| {
                if !text.is_empty() && !in_instruction {
                    items.push(Inline::Node(Node::text(text, marks.clone())));
                }
            };
            match child.tag_name().name() {
                "t" => text(child.text().unwrap_or_default()),
                "tab" => text("\t"),
                "noBreakHyphen" => text("\u{2011}"),
                // A break to a new page or column is a matter of paper.
                "br" if matches!(xml::attribute(child, "type"), None | Some("textWrapping")) => {
                    items.push(Inline::Node(Node::new("hardBreak")));
                }
                "cr" => items.push(Inline::Node(Node::new("hardBreak"))),
                "drawing" | "pict" | "object" => {
                    let described = child
                        .descendants()
                        .find(|inner| inner.tag_name().name() == "docPr")
                        .and_then(|inner| inner.attribute("descr"))
                        .filter(|described| !described.trim().is_empty())
                        .map(String::from);
                    self.graphic(child, described.as_deref(), items, after);
                }
                "AlternateContent" => {
                    if let Some(branch) = alternate(child) {
                        self.graphic(branch, None, items, after);
                    }
                }
                "footnoteReference" | "endnoteReference" => {
                    if let Some(id) = xml::attribute(child, "id") {
                        let note = (child.tag_name().name() == "endnoteReference", id.to_string());
                        let next = self.notes.len();
                        let place = *self.note_places.entry(note.clone()).or_insert(next);
                        if place == next {
                            self.notes.push(note);
                        }
                        items.push(Inline::Node(Node::text(format!("[{}]", place + 1), Vec::new())));
                    }
                }
                "fldChar" => match xml::attribute(child, "fldCharType") {
                    Some("begin") if self.fields.len() >= MAX_OPEN_FIELDS => self.fields_not_followed += 1,
                    Some("begin") => self.fields.push(Field { instruction: String::new(), showing: false, link: None }),
                    // Of a field that is not followed, nothing is.
                    Some("separate") if self.fields_not_followed == 0 => {
                        if let Some(field) = self.fields.last_mut() {
                            field.showing = true;
                            field.link = field_link_of(field);
                        }
                    }
                    Some("end") if self.fields_not_followed > 0 => self.fields_not_followed -= 1,
                    Some("end") => {
                        self.fields.pop();
                    }
                    _ => {}
                },
                "instrText" if self.fields_not_followed == 0 => {
                    if let Some(field) = self.fields.last_mut().filter(|field| !field.showing) {
                        field.instruction.push_str(child.text().unwrap_or_default());
                    }
                }
                _ => {}
            }
        }
    }

    /// A drawing: the pictures in it, and the text boxes, whose blocks go
    /// after the paragraph the drawing is anchored to.
    fn graphic(&mut self, node: Xml, described: Option<&str>, items: &mut Vec<Inline>, after: &mut Vec<Node>) {
        if self.depth >= MAX_DEPTH {
            after.extend(words_of(node));
            return;
        }
        self.depth += 1;
        for child in node.children().filter(Xml::is_element) {
            match child.tag_name().name() {
                "txbxContent" => after.extend(self.blocks(child)),
                // `embed` names a picture in the file. `link` names one
                // somewhere else, which is not gone after.
                "blip" => items.extend(self.picture(xml::attribute(child, "embed"), described).map(Inline::Picture)),
                "imagedata" => items.extend(self.picture(xml::attribute(child, "id"), described).map(Inline::Picture)),
                "AlternateContent" => {
                    if let Some(branch) = alternate(child) {
                        self.graphic(branch, described, items, after);
                    }
                }
                _ => self.graphic(child, described, items, after),
            }
        }
        self.depth -= 1;
    }

    /// A picture from inside the file, kept, as an image block. `None` when
    /// it is not in the file, not of a kind that is shown, or not kept.
    fn picture(&mut self, relation: Option<&str>, described: Option<&str>) -> Option<Node> {
        let relation = self.relations.get(relation?).filter(|relation| !relation.external)?;
        let mime = crate::transfer::image_mime(relation.target.rsplit('.').next()?)?;
        let bytes = self.archive.read(&relation.target).ok()??;
        let address = (self.store_image)(&bytes, mime)?;
        let described = described.map_or(Value::Null, |described| Value::String(described.to_string()));
        Some(Node::new("image").with_attr("src", address).with_attr("alt", described).with_attr("title", Value::Null))
    }

    /// A table of text as a table, and any other as what is in it.
    fn table(&mut self, table: Xml) -> Vec<Node> {
        let is_table = |inner: &Xml| inner.is_element() && inner.tag_name().name() == "tbl";
        let holds_a_table = table.descendants().skip(1).any(|inner| is_table(&inner));
        let mut rows = Vec::new();
        // Header rows are the first rows, for as long as each says it is one.
        let mut in_header = true;
        for row in xml::children(table, "tr") {
            let says_header = xml::child(row, "trPr")
                .and_then(|properties| xml::child(properties, "tblHeader"))
                .is_some_and(|header| !matches!(xml::attribute(header, "val"), Some("0" | "false" | "off")));
            in_header = in_header && says_header;
            let mut cells = Vec::new();
            for cell in xml::children(row, "tc") {
                let properties = xml::child(cell, "tcPr");
                let across = properties
                    .and_then(|properties| xml::value(properties, "gridSpan"))
                    .and_then(|span| span.parse::<usize>().ok())
                    .unwrap_or(1)
                    .clamp(1, MAX_COLUMNS);
                // A cell merged with the one above it is there, and empty.
                let continues = properties
                    .and_then(|properties| xml::child(properties, "vMerge"))
                    .is_some_and(|merge| xml::attribute(merge, "val").is_none_or(|kind| kind == "continue"));
                let mut blocks = if continues { Vec::new() } else { self.blocks(cell) };
                blocks.retain(|block| !is_empty_paragraph(block));
                cells.push(CellBlocks { blocks, header: in_header, align: None });
                // One that spans several columns has its content in the first.
                cells.extend((1..across).map(|_| CellBlocks { header: in_header, ..CellBlocks::default() }));
            }
            rows.push(cells);
        }
        table_or_contents(rows, holds_a_table, &mut self.budget, "table")
    }

    /// The notes that were referred to, as a rule and a numbered list.
    fn listed_notes(&mut self) -> Vec<Node> {
        // Every note of each part by its id, found once.
        let by_id = |document: Option<&'a roxmltree::Document<'input>>, name: &'static str| -> HashMap<&'a str, Xml<'a, 'input>> {
            let notes = document.into_iter().flat_map(|document| xml::children(document.root_element(), name));
            let mut found = HashMap::new();
            for note in notes {
                if let Some(id) = xml::attribute(note, "id") {
                    found.entry(id).or_insert(note);
                }
            }
            found
        };
        let footnotes = by_id(self.footnotes.document, "footnote");
        let endnotes = by_id(self.endnotes.document, "endnote");

        let mut items = Vec::new();
        // By index: a note may refer to another, which then joins the list.
        let mut index = 0;
        while index < self.notes.len() {
            let (is_endnote, id) = self.notes[index].clone();
            index += 1;
            let relations = if is_endnote { self.endnotes.relations } else { self.footnotes.relations };
            let note = if is_endnote { endnotes.get(id.as_str()) } else { footnotes.get(id.as_str()) }.copied();
            // A note is read with the relationships of the part it is in.
            let outer = std::mem::replace(&mut self.relations, relations);
            let content = note.map(|note| tidy_run(inline_of_blocks(&self.blocks(note)))).unwrap_or_default();
            self.relations = outer;
            items.push(Node::new("listItem").with_content(vec![Node::new("paragraph").with_content(content)]));
        }
        if items.is_empty() {
            return Vec::new();
        }
        vec![Node::new("horizontalRule"), Node::new("orderedList").with_attr("start", 1).with_content(items)]
    }
}

fn field_link_of(field: &Field) -> Option<Mark> {
    field_link(&field.instruction)
}
