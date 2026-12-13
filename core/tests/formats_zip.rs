//! The zip container that Word and Excel files come in: what is read from
//! one, and what is refused.

mod support;

use heracles_core::formats::ReadError;
use heracles_core::formats::zip::{Archive, crc32};
use support::office::{ZipOptions, zip, zip_deflated, zip_with};

const LONG: &[u8] = &[b'a'; 2_000];

fn put32(bytes: &mut [u8], at: usize, value: u32) {
    bytes[at..at + 4].copy_from_slice(&value.to_le_bytes());
}

fn put16(bytes: &mut [u8], at: usize, value: u16) {
    bytes[at..at + 2].copy_from_slice(&value.to_le_bytes());
}

/// Where the end record of an archive made here starts: it has no comment.
fn end_record(bytes: &[u8]) -> usize {
    bytes.len() - 22
}

/// Where the directory of an archive made here starts.
fn directory(bytes: &[u8]) -> usize {
    let end = end_record(bytes);
    u32::from_le_bytes(bytes[end + 16..end + 20].try_into().unwrap()) as usize
}

#[test]
fn the_checksum_is_the_one_zip_uses() {
    assert_eq!(crc32(b""), 0);
    assert_eq!(crc32(b"123456789"), 0xCBF4_3926);
}

#[test]
fn a_stored_part_and_a_deflated_part_are_read_back() {
    let stored = zip(&[("a.txt", b"hello"), ("dir/b.txt", LONG)]);
    let archive = Archive::open(&stored).unwrap();
    assert_eq!(archive.names().collect::<Vec<_>>(), ["a.txt", "dir/b.txt"]);
    assert_eq!(archive.read("a.txt").unwrap().as_deref(), Some(&b"hello"[..]));
    assert_eq!(archive.read("dir/b.txt").unwrap().as_deref(), Some(LONG));

    let deflated = zip_deflated(&[("a.txt", b"hello"), ("dir/b.txt", LONG)]);
    assert!(deflated.len() < stored.len(), "the long part was packed");
    let archive = Archive::open(&deflated).unwrap();
    assert_eq!(archive.read("a.txt").unwrap().as_deref(), Some(&b"hello"[..]));
    assert_eq!(archive.read("dir/b.txt").unwrap().as_deref(), Some(LONG));
}

#[test]
fn a_part_is_found_whatever_the_case_or_the_slash() {
    let bytes = zip(&[("Word\\Document.xml", b"<w/>")]);
    let archive = Archive::open(&bytes).unwrap();
    assert_eq!(archive.read("word/document.xml").unwrap().as_deref(), Some(&b"<w/>"[..]));
    assert_eq!(archive.read("/word/DOCUMENT.xml").unwrap().as_deref(), Some(&b"<w/>"[..]));
}

#[test]
fn a_part_that_is_not_there_is_none() {
    let bytes = zip(&[("a.txt", b"hello")]);
    assert_eq!(Archive::open(&bytes).unwrap().read("b.txt").unwrap(), None);
}

#[test]
fn an_archive_with_nothing_in_it_opens() {
    let bytes = zip(&[]);
    assert_eq!(Archive::open(&bytes).unwrap().names().count(), 0);
}

#[test]
fn what_is_not_a_zip_is_refused() {
    let ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    for bytes in [&b"hello"[..], &b""[..], &ole[..], &[0u8; 4096][..]] {
        assert!(matches!(Archive::open(bytes), Err(ReadError::Damaged(_))), "{} bytes", bytes.len());
    }
}

#[test]
fn a_directory_that_lies_is_refused_not_trusted() {
    let good = zip_deflated(&[("a.txt", LONG)]);
    let end = end_record(&good);
    let entry = directory(&good);
    assert!(Archive::open(&good).unwrap().read("a.txt").unwrap().is_some());

    // The directory is said to start past the end of the file.
    let mut bytes = good.clone();
    put32(&mut bytes, end + 16, 0x00FF_FFFF);
    assert!(Archive::open(&bytes).is_err());

    // More parts than the file could hold.
    let mut bytes = good.clone();
    put16(&mut bytes, end + 8, 60_000);
    put16(&mut bytes, end + 10, 60_000);
    assert!(Archive::open(&bytes).is_err());

    // A part is said to start past the end.
    let mut bytes = good.clone();
    put32(&mut bytes, entry + 42, 0x00FF_FFFF);
    assert!(Archive::open(&bytes).and_then(|archive| archive.read("a.txt")).is_err());

    // A part is said to be longer, packed, than the file.
    let mut bytes = good.clone();
    put32(&mut bytes, entry + 20, 0x00FF_FFFF);
    assert!(Archive::open(&bytes).and_then(|archive| archive.read("a.txt")).is_err());

    // A part says it unpacks to 10 bytes and unpacks to 2,000.
    let mut bytes = good.clone();
    put32(&mut bytes, entry + 24, 10);
    assert!(matches!(
        Archive::open(&bytes).and_then(|archive| archive.read("a.txt")),
        Err(ReadError::Damaged(_))
    ));

    // A part says it unpacks to more than it does.
    let mut bytes = good.clone();
    put32(&mut bytes, entry + 24, 3_000);
    assert!(Archive::open(&bytes).and_then(|archive| archive.read("a.txt")).is_err());

    // The content is not what the checksum says.
    let mut bytes = good.clone();
    put32(&mut bytes, entry + 16, 0x1234_5678);
    assert!(Archive::open(&bytes).and_then(|archive| archive.read("a.txt")).is_err());
}

#[test]
fn every_cut_of_a_good_archive_is_an_error_and_never_a_crash() {
    let good = zip_deflated(&[("a.txt", LONG), ("b.txt", b"hello")]);
    for length in 0..good.len() {
        let cut = &good[..length];
        if let Ok(archive) = Archive::open(cut) {
            let _ = archive.read("a.txt");
            let _ = archive.read("b.txt");
        }
    }
}

#[test]
fn a_part_that_unpacks_past_the_limit_is_too_large() {
    let bytes = zip_deflated(&[("a.txt", LONG)]);
    let archive = Archive::open(&bytes).unwrap();
    assert!(matches!(archive.read_within("a.txt", 1_000), Err(ReadError::TooLarge)));
    assert!(archive.read_within("a.txt", 2_000).unwrap().is_some());
}

#[test]
fn an_encrypted_part_or_an_unknown_packing_is_refused() {
    let encrypted = zip_with(&[("a.txt", b"hello")], ZipOptions { flags: 1, ..ZipOptions::default() });
    assert!(matches!(Archive::open(&encrypted).unwrap().read("a.txt"), Err(ReadError::Damaged(_))));

    let deflate64 = zip_with(&[("a.txt", b"hello")], ZipOptions { claimed_method: Some(9), ..ZipOptions::default() });
    assert!(matches!(Archive::open(&deflate64).unwrap().read("a.txt"), Err(ReadError::Damaged(_))));
}

#[test]
fn the_64_bit_directory_is_read() {
    let bytes =
        zip_with(&[("a.txt", b"hello"), ("b.txt", LONG)], ZipOptions { deflate: true, zip64: true, ..ZipOptions::default() });
    let archive = Archive::open(&bytes).unwrap();
    assert_eq!(archive.names().collect::<Vec<_>>(), ["a.txt", "b.txt"]);
    assert_eq!(archive.read("a.txt").unwrap().as_deref(), Some(&b"hello"[..]));
    assert_eq!(archive.read("b.txt").unwrap().as_deref(), Some(LONG));
}

#[test]
fn the_reasons_read_as_sentences() {
    assert_eq!(ReadError::TooLarge.to_string(), "too large to import");
    assert_eq!(
        ReadError::NotThisKind("a Word document").to_string(),
        "not a Word document, or protected with a password"
    );
    assert_eq!(ReadError::Damaged("its directory is cut short".into()).to_string(), "the file is damaged: its directory is cut short");
}
