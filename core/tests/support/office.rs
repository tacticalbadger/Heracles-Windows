//! Files for the readers' tests, made here to the formats' specifications:
//! a zip archive, and later the smallest Excel workbook and Word document
//! that are still what they say they are.
//!
//! Everything in them is invented. None is copied from a real file.

use heracles_core::formats::zip::crc32;

/// How one archive is to be written.
#[derive(Clone, Copy, Default)]
pub struct ZipOptions {
    /// Deflate every part. Otherwise parts are stored as they are.
    pub deflate: bool,
    /// Write the 64-bit form: sizes and offsets in an extra field of each
    /// directory entry, and the 64-bit end record with its locator.
    pub zip64: bool,
    /// The general purpose flags of every part. Bit 0 says "encrypted".
    pub flags: u16,
    /// Say every part is packed this way, whatever was done to it.
    pub claimed_method: Option<u16>,
}

fn put16(out: &mut Vec<u8>, value: u16) {
    out.extend_from_slice(&value.to_le_bytes());
}

fn put32(out: &mut Vec<u8>, value: u32) {
    out.extend_from_slice(&value.to_le_bytes());
}

fn put64(out: &mut Vec<u8>, value: u64) {
    out.extend_from_slice(&value.to_le_bytes());
}

pub fn zip_with(parts: &[(&str, &[u8])], options: ZipOptions) -> Vec<u8> {
    let mut out = Vec::new();
    let mut directory = Vec::new();
    for (name, content) in parts {
        let packed = if options.deflate {
            miniz_oxide::deflate::compress_to_vec(content, 6)
        } else {
            content.to_vec()
        };
        let method = options.claimed_method.unwrap_or(if options.deflate { 8 } else { 0 });
        let offset = out.len() as u64;
        let crc = crc32(content);

        put32(&mut out, 0x0403_4b50);
        put16(&mut out, 20);
        put16(&mut out, options.flags);
        put16(&mut out, method);
        put32(&mut out, 0); // time and date
        put32(&mut out, crc);
        put32(&mut out, packed.len() as u32);
        put32(&mut out, content.len() as u32);
        put16(&mut out, name.len() as u16);
        put16(&mut out, 0);
        out.extend_from_slice(name.as_bytes());
        out.extend_from_slice(&packed);

        let mut extra = Vec::new();
        if options.zip64 {
            put16(&mut extra, 0x0001);
            put16(&mut extra, 24);
            put64(&mut extra, content.len() as u64);
            put64(&mut extra, packed.len() as u64);
            put64(&mut extra, offset);
        }
        put32(&mut directory, 0x0201_4b50);
        put16(&mut directory, 45);
        put16(&mut directory, if options.zip64 { 45 } else { 20 });
        put16(&mut directory, options.flags);
        put16(&mut directory, method);
        put32(&mut directory, 0);
        put32(&mut directory, crc);
        put32(&mut directory, if options.zip64 { u32::MAX } else { packed.len() as u32 });
        put32(&mut directory, if options.zip64 { u32::MAX } else { content.len() as u32 });
        put16(&mut directory, name.len() as u16);
        put16(&mut directory, extra.len() as u16);
        put16(&mut directory, 0); // comment
        put16(&mut directory, 0); // disk
        put16(&mut directory, 0); // internal attributes
        put32(&mut directory, 0); // external attributes
        put32(&mut directory, if options.zip64 { u32::MAX } else { offset as u32 });
        directory.extend_from_slice(name.as_bytes());
        directory.extend_from_slice(&extra);
    }

    let directory_offset = out.len() as u64;
    out.extend_from_slice(&directory);
    if options.zip64 {
        let record = out.len() as u64;
        put32(&mut out, 0x0606_4b50);
        put64(&mut out, 44);
        put16(&mut out, 45);
        put16(&mut out, 45);
        put32(&mut out, 0);
        put32(&mut out, 0);
        put64(&mut out, parts.len() as u64);
        put64(&mut out, parts.len() as u64);
        put64(&mut out, directory.len() as u64);
        put64(&mut out, directory_offset);
        put32(&mut out, 0x0706_4b50);
        put32(&mut out, 0);
        put64(&mut out, record);
        put32(&mut out, 1);
    }
    put32(&mut out, 0x0605_4b50);
    put16(&mut out, 0);
    put16(&mut out, 0);
    put16(&mut out, if options.zip64 { u16::MAX } else { parts.len() as u16 });
    put16(&mut out, if options.zip64 { u16::MAX } else { parts.len() as u16 });
    put32(&mut out, if options.zip64 { u32::MAX } else { directory.len() as u32 });
    put32(&mut out, if options.zip64 { u32::MAX } else { directory_offset as u32 });
    put16(&mut out, 0);
    out
}

/// An archive whose parts are stored as they are.
pub fn zip(parts: &[(&str, &[u8])]) -> Vec<u8> {
    zip_with(parts, ZipOptions::default())
}

/// An archive whose parts are deflated, as Word and Excel write them.
pub fn zip_deflated(parts: &[(&str, &[u8])]) -> Vec<u8> {
    zip_with(parts, ZipOptions { deflate: true, ..ZipOptions::default() })
}

fn escaped(text: &str) -> String {
    text.replace('&', "&amp;").replace('<', "&lt;").replace('>', "&gt;").replace('"', "&quot;")
}

const XML: &str = r#"<?xml version="1.0" encoding="UTF-8" standalone="yes"?>"#;
const SHEET_NS: &str = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
const REL_NS: &str = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
const PACKAGE_RELS: &str = "http://schemas.openxmlformats.org/package/2006/relationships";

/// The smallest Excel workbook that is still one: the parts Excel itself
/// writes, with nothing in them but what a test puts there.
#[derive(Default)]
pub struct Xlsx {
    /// Each sheet's name, what goes inside its `<worksheet>`, and whether it is hidden.
    sheets: Vec<(String, String, bool)>,
    shared: Vec<String>,
    formats: Vec<(u32, String)>,
    cell_formats: Vec<u32>,
    date1904: bool,
    extra: Vec<(String, Vec<u8>)>,
}

impl Xlsx {
    pub fn new() -> Xlsx {
        Xlsx::default()
    }

    /// A sheet. `body` goes inside `<worksheet>`: `<sheetData>` and whatever follows it.
    pub fn sheet(mut self, name: &str, body: &str) -> Xlsx {
        self.sheets.push((name.to_string(), body.to_string(), false));
        self
    }

    pub fn hidden_sheet(mut self, name: &str, body: &str) -> Xlsx {
        self.sheets.push((name.to_string(), body.to_string(), true));
        self
    }

    /// The shared strings, which a cell of type `s` names by its place here.
    pub fn shared(mut self, strings: &[&str]) -> Xlsx {
        self.shared = strings.iter().map(|text| text.to_string()).collect();
        self
    }

    /// The formats the workbook writes out itself, by id, and the format id
    /// of each cell style, which a cell names by its place here.
    pub fn formats(mut self, written: &[(u32, &str)], cell_formats: &[u32]) -> Xlsx {
        self.formats = written.iter().map(|(id, code)| (*id, code.to_string())).collect();
        self.cell_formats = cell_formats.to_vec();
        self
    }

    pub fn date1904(mut self) -> Xlsx {
        self.date1904 = true;
        self
    }

    /// Any other part, such as a sheet's relationships.
    pub fn part(mut self, name: &str, content: &[u8]) -> Xlsx {
        self.extra.push((name.to_string(), content.to_vec()));
        self
    }

    pub fn build(self) -> Vec<u8> {
        let mut parts: Vec<(String, Vec<u8>)> = Vec::new();
        let mut listed = String::new();
        let mut related = String::new();
        for (index, (name, body, hidden)) in self.sheets.iter().enumerate() {
            let number = index + 1;
            let state = if *hidden { r#" state="hidden""# } else { "" };
            listed += &format!(r#"<sheet name="{}" sheetId="{number}"{state} r:id="rId{number}"/>"#, escaped(name));
            related += &format!(
                r#"<Relationship Id="rId{number}" Type="{REL_NS}/worksheet" Target="worksheets/sheet{number}.xml"/>"#
            );
            parts.push((
                format!("xl/worksheets/sheet{number}.xml"),
                format!(r#"{XML}<worksheet xmlns="{SHEET_NS}" xmlns:r="{REL_NS}">{body}</worksheet>"#).into_bytes(),
            ));
        }
        let dates = if self.date1904 { r#"<workbookPr date1904="1"/>"# } else { "<workbookPr/>" };
        parts.push((
            "xl/workbook.xml".to_string(),
            format!(r#"{XML}<workbook xmlns="{SHEET_NS}" xmlns:r="{REL_NS}">{dates}<sheets>{listed}</sheets></workbook>"#)
                .into_bytes(),
        ));
        parts.push((
            "xl/_rels/workbook.xml.rels".to_string(),
            format!(r#"{XML}<Relationships xmlns="{PACKAGE_RELS}">{related}</Relationships>"#).into_bytes(),
        ));
        if !self.shared.is_empty() {
            let items: String = self.shared.iter().map(|text| format!("<si><t>{}</t></si>", escaped(text))).collect();
            parts.push((
                "xl/sharedStrings.xml".to_string(),
                format!(r#"{XML}<sst xmlns="{SHEET_NS}">{items}</sst>"#).into_bytes(),
            ));
        }
        if !self.cell_formats.is_empty() {
            let written: String = self
                .formats
                .iter()
                .map(|(id, code)| format!(r#"<numFmt numFmtId="{id}" formatCode="{}"/>"#, escaped(code)))
                .collect();
            let styles: String = self.cell_formats.iter().map(|id| format!(r#"<xf numFmtId="{id}"/>"#)).collect();
            parts.push((
                "xl/styles.xml".to_string(),
                format!(
                    r#"{XML}<styleSheet xmlns="{SHEET_NS}"><numFmts>{written}</numFmts><cellStyleXfs><xf numFmtId="9"/></cellStyleXfs><cellXfs>{styles}</cellXfs></styleSheet>"#
                )
                .into_bytes(),
            ));
        }
        parts.push((
            "[Content_Types].xml".to_string(),
            format!(r#"{XML}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>"#).into_bytes(),
        ));
        finish(parts, self.extra)
    }
}

/// Zip the parts a builder made, with any a test gave in place of them.
fn finish(mut parts: Vec<(String, Vec<u8>)>, extra: Vec<(String, Vec<u8>)>) -> Vec<u8> {
    for (name, content) in extra {
        parts.retain(|(made, _)| *made != name);
        parts.push((name, content));
    }
    let borrowed: Vec<(&str, &[u8])> = parts.iter().map(|(name, content)| (name.as_str(), content.as_slice())).collect();
    zip_deflated(&borrowed)
}

const WORD_NAMESPACES: &str = r#"xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture" xmlns:v="urn:schemas-microsoft-com:vml" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" xmlns:wps="http://schemas.microsoft.com/office/word/2010/wordprocessingShape" xmlns:m="http://schemas.openxmlformats.org/officeDocument/2006/math""#;

/// The smallest Word document that is still one.
#[derive(Default)]
pub struct Docx {
    body: String,
    /// Other parts of the document, by the name of their root element:
    /// `styles`, `numbering`, `footnotes`, `endnotes`.
    others: Vec<(&'static str, String)>,
    /// Relationships of the main part: id, kind, target, and whether it
    /// leads outside the file.
    relations: Vec<(String, String, String, bool)>,
    extra: Vec<(String, Vec<u8>)>,
}

impl Docx {
    /// A document whose `<w:body>` holds this. The prefixes w, r, a, wp,
    /// pic, v, mc, wps and m are declared.
    pub fn new(body: &str) -> Docx {
        Docx { body: body.to_string(), ..Docx::default() }
    }

    /// What goes inside `<w:styles>`.
    pub fn styles(mut self, inside: &str) -> Docx {
        self.others.push(("styles", inside.to_string()));
        self
    }

    /// What goes inside `<w:numbering>`.
    pub fn numbering(mut self, inside: &str) -> Docx {
        self.others.push(("numbering", inside.to_string()));
        self
    }

    /// What goes inside `<w:footnotes>`.
    pub fn footnotes(mut self, inside: &str) -> Docx {
        self.others.push(("footnotes", inside.to_string()));
        self
    }

    /// What goes inside `<w:endnotes>`.
    pub fn endnotes(mut self, inside: &str) -> Docx {
        self.others.push(("endnotes", inside.to_string()));
        self
    }

    /// A relationship of the main part. `kind` is `hyperlink` or `image`.
    pub fn rel(mut self, id: &str, kind: &str, target: &str, external: bool) -> Docx {
        self.relations.push((id.to_string(), kind.to_string(), target.to_string(), external));
        self
    }

    /// Any other part, such as a picture under `word/media/`.
    pub fn part(mut self, name: &str, content: &[u8]) -> Docx {
        self.extra.push((name.to_string(), content.to_vec()));
        self
    }

    pub fn build(self) -> Vec<u8> {
        let mut parts: Vec<(String, Vec<u8>)> = Vec::new();
        let mut related = String::new();
        for (index, (root, inside)) in self.others.iter().enumerate() {
            related += &format!(r#"<Relationship Id="rIdPart{index}" Type="{REL_NS}/{root}" Target="{root}.xml"/>"#);
            parts.push((
                format!("word/{root}.xml"),
                format!("{XML}<w:{root} {WORD_NAMESPACES}>{inside}</w:{root}>").into_bytes(),
            ));
        }
        for (id, kind, target, external) in &self.relations {
            let mode = if *external { r#" TargetMode="External""# } else { "" };
            related +=
                &format!(r#"<Relationship Id="{id}" Type="{REL_NS}/{kind}" Target="{}"{mode}/>"#, escaped(target));
        }
        parts.push((
            "word/document.xml".to_string(),
            format!("{XML}<w:document {WORD_NAMESPACES}><w:body>{}<w:sectPr/></w:body></w:document>", self.body).into_bytes(),
        ));
        parts.push((
            "word/_rels/document.xml.rels".to_string(),
            format!(r#"{XML}<Relationships xmlns="{PACKAGE_RELS}">{related}</Relationships>"#).into_bytes(),
        ));
        parts.push((
            "_rels/.rels".to_string(),
            format!(
                r#"{XML}<Relationships xmlns="{PACKAGE_RELS}"><Relationship Id="rId1" Type="{REL_NS}/officeDocument" Target="word/document.xml"/></Relationships>"#
            )
            .into_bytes(),
        ));
        parts.push((
            "[Content_Types].xml".to_string(),
            format!(r#"{XML}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"/>"#).into_bytes(),
        ));
        finish(parts, self.extra)
    }
}
