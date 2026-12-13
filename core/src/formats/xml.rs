//! What the Word and Excel readers share: a part of a zip read as XML, and
//! the relationships that say where one part's other parts are.

use super::ReadError;
use super::zip::Archive;
use roxmltree::{Document, Node};
use std::collections::HashMap;

/// A part's bytes as the text of an XML document.
pub(super) fn text(bytes: &[u8]) -> String {
    let bytes = bytes.strip_prefix(&[0xEF, 0xBB, 0xBF]).unwrap_or(bytes);
    String::from_utf8_lossy(bytes).into_owned()
}

/// Read XML into a tree. A document type is refused, so nothing is
/// expanded and nothing outside the text is named.
pub(super) fn parse(text: &str) -> Result<Document<'_>, ReadError> {
    Document::parse(text).map_err(|error| ReadError::damaged(format!("its XML could not be read ({error})")))
}

/// The elements directly inside `node` that have this name, whatever
/// namespace they are in.
pub(super) fn children<'a, 'input>(node: Node<'a, 'input>, name: &'static str) -> impl Iterator<Item = Node<'a, 'input>> {
    node.children().filter(move |child| child.is_element() && child.tag_name().name() == name)
}

pub(super) fn child<'a, 'input>(node: Node<'a, 'input>, name: &'static str) -> Option<Node<'a, 'input>> {
    children(node, name).next()
}

/// An attribute by its name alone. Word and Excel write most of theirs in
/// a namespace, and there are two sets of those namespaces in use.
pub(super) fn attribute<'a>(node: Node<'a, '_>, name: &str) -> Option<&'a str> {
    node.attributes().find(|attribute| attribute.name() == name).map(|attribute| attribute.value())
}

/// The `val` of the element of this name directly inside `node`, which is
/// how Word writes most of what it says: `<w:pStyle w:val="Title"/>`.
pub(super) fn value<'a>(node: Node<'a, '_>, name: &'static str) -> Option<&'a str> {
    child(node, name).and_then(|found| attribute(found, "val"))
}

/// One relationship of a part: where it leads, and what kind of thing is
/// there.
#[derive(Debug, Clone)]
pub(super) struct Relationship {
    /// The part it names, as a path from the root of the archive, or for
    /// one that leads outside the file, the address as written.
    pub target: String,
    /// The last word of its type: `worksheet`, `hyperlink`, `image`.
    pub kind: String,
    pub external: bool,
}

/// The relationships of the part at `path`, by their ids. A part with none
/// has no file of them, and that is not an error.
pub(super) fn relationships(archive: &Archive, path: &str) -> Result<HashMap<String, Relationship>, ReadError> {
    let (folder, file) = path.rsplit_once('/').unwrap_or(("", path));
    let Some(bytes) = archive.read(&format!("{folder}/_rels/{file}.rels"))? else { return Ok(HashMap::new()) };
    let text = text(&bytes);
    let document = parse(&text)?;
    let mut found = HashMap::new();
    for relation in children(document.root_element(), "Relationship") {
        let (Some(id), Some(target)) = (relation.attribute("Id"), relation.attribute("Target")) else { continue };
        let external = relation.attribute("TargetMode").is_some_and(|mode| mode.eq_ignore_ascii_case("external"));
        let kind = relation.attribute("Type").and_then(|kind| kind.rsplit('/').next()).unwrap_or_default();
        let target = if external { target.to_string() } else { resolve(folder, target) };
        found.insert(id.to_string(), Relationship { target, kind: kind.to_string(), external });
    }
    Ok(found)
}

/// A relationship's target as a path from the root of the archive. It is
/// written from the folder of the part it belongs to, unless it starts
/// with a slash.
pub(super) fn resolve(folder: &str, target: &str) -> String {
    let mut steps: Vec<&str> = if target.starts_with('/') { Vec::new() } else { folder.split('/').collect() };
    for step in target.split('/') {
        match step {
            "" | "." => {}
            ".." => {
                steps.pop();
            }
            step => steps.push(step),
        }
    }
    steps.retain(|step| !step.is_empty());
    steps.join("/")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_target_is_read_from_its_parts_folder() {
        assert_eq!(resolve("xl", "worksheets/sheet1.xml"), "xl/worksheets/sheet1.xml");
        assert_eq!(resolve("xl", "/xl/worksheets/sheet1.xml"), "xl/worksheets/sheet1.xml");
        assert_eq!(resolve("xl/worksheets", "../media/image1.png"), "xl/media/image1.png");
        assert_eq!(resolve("", "word/document.xml"), "word/document.xml");
        assert_eq!(resolve("xl", "../../../etc/passwd"), "etc/passwd");
    }
}
