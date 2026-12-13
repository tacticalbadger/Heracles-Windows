//! The zip container that Word and Excel files come in.
//!
//! Only what those programs write is read: parts that are stored or
//! deflated, found from the directory at the end of the file, with the
//! 64-bit form of that directory read too. An encrypted part, or one packed
//! any other way, is refused.
//!
//! Nothing a file says about itself is trusted. Every offset and length is
//! checked against the bytes there are, a part is unpacked against a limit
//! and not against the size it states, and what comes out must be the size
//! and have the checksum the directory gives.

use super::{MAX_PART_BYTES, MAX_UNPACKED_BYTES, ReadError};
use std::cell::Cell;

const END_RECORD: u32 = 0x0605_4b50;
const END_RECORD_64: u32 = 0x0606_4b50;
const END_LOCATOR_64: u32 = 0x0706_4b50;
const DIRECTORY_ENTRY: u32 = 0x0201_4b50;
const LOCAL_HEADER: u32 = 0x0403_4b50;

/// The most parts an archive may list. A document has a few dozen.
const MAX_ENTRIES: u64 = 100_000;

struct Entry {
    /// The name as the archive has it.
    name: String,
    /// The name as parts are looked up by.
    key: String,
    flags: u16,
    method: u16,
    crc: u32,
    packed: u64,
    size: u64,
    offset: u64,
}

/// A zip archive held in memory.
pub struct Archive<'a> {
    bytes: &'a [u8],
    entries: Vec<Entry>,
    /// How much has been unpacked from this archive so far.
    unpacked: Cell<usize>,
}

fn cut_short() -> ReadError {
    ReadError::damaged("its directory is cut short")
}

fn u16_at(bytes: &[u8], at: usize) -> Result<u16, ReadError> {
    let field = bytes.get(at..at.checked_add(2).ok_or_else(cut_short)?).ok_or_else(cut_short)?;
    Ok(u16::from_le_bytes([field[0], field[1]]))
}

fn u32_at(bytes: &[u8], at: usize) -> Result<u32, ReadError> {
    let field = bytes.get(at..at.checked_add(4).ok_or_else(cut_short)?).ok_or_else(cut_short)?;
    Ok(u32::from_le_bytes([field[0], field[1], field[2], field[3]]))
}

fn u64_at(bytes: &[u8], at: usize) -> Result<u64, ReadError> {
    let field = bytes.get(at..at.checked_add(8).ok_or_else(cut_short)?).ok_or_else(cut_short)?;
    let mut value = [0u8; 8];
    value.copy_from_slice(field);
    Ok(u64::from_le_bytes(value))
}

/// A number from the file as a place in memory. One that does not fit is
/// past the end of any file there could be.
fn place(value: u64) -> Result<usize, ReadError> {
    usize::try_from(value).map_err(|_| cut_short())
}

/// How parts are looked up: without regard to case, with either slash, and
/// with or without a slash in front.
fn key_for(name: &str) -> String {
    name.replace('\\', "/").trim_start_matches('/').to_ascii_lowercase()
}

impl<'a> Archive<'a> {
    /// Read an archive's directory. Nothing is unpacked yet.
    pub fn open(bytes: &'a [u8]) -> Result<Archive<'a>, ReadError> {
        let end = Self::find_end_record(bytes).ok_or_else(|| ReadError::damaged("it is not a zip archive"))?;
        let mut count = u64::from(u16_at(bytes, end + 10)?);
        let mut directory_size = u64::from(u32_at(bytes, end + 12)?);
        let mut directory_offset = u64::from(u32_at(bytes, end + 16)?);

        // Any field that is all ones says the real numbers are in the
        // 64-bit record, which a locator just before this one points to.
        if count == u64::from(u16::MAX) || directory_size == u64::from(u32::MAX) || directory_offset == u64::from(u32::MAX)
        {
            let locator = end.checked_sub(20).ok_or_else(cut_short)?;
            if u32_at(bytes, locator)? != END_LOCATOR_64 {
                return Err(cut_short());
            }
            let record = place(u64_at(bytes, locator + 8)?)?;
            if u32_at(bytes, record)? != END_RECORD_64 {
                return Err(cut_short());
            }
            count = u64_at(bytes, record + 32)?;
            directory_size = u64_at(bytes, record + 40)?;
            directory_offset = u64_at(bytes, record + 48)?;
        }

        // Each entry is at least 46 bytes, so a count the directory could
        // not hold is a lie, and is not allowed to size anything.
        if count > MAX_ENTRIES || count.saturating_mul(46) > directory_size {
            return Err(ReadError::damaged("its directory lists more parts than it holds"));
        }
        let start = place(directory_offset)?;
        let directory = start
            .checked_add(place(directory_size)?)
            .and_then(|stop| bytes.get(start..stop))
            .ok_or_else(cut_short)?;

        let mut entries = Vec::with_capacity(count as usize);
        let mut at = 0usize;
        for _ in 0..count {
            if u32_at(directory, at)? != DIRECTORY_ENTRY {
                return Err(cut_short());
            }
            let name_length = usize::from(u16_at(directory, at + 28)?);
            let extra_length = usize::from(u16_at(directory, at + 30)?);
            let comment_length = usize::from(u16_at(directory, at + 32)?);
            let name_bytes = directory.get(at + 46..at + 46 + name_length).ok_or_else(cut_short)?;
            let extra =
                directory.get(at + 46 + name_length..at + 46 + name_length + extra_length).ok_or_else(cut_short)?;
            let name = String::from_utf8_lossy(name_bytes).into_owned();

            let mut entry = Entry {
                key: key_for(&name),
                name,
                flags: u16_at(directory, at + 8)?,
                method: u16_at(directory, at + 10)?,
                crc: u32_at(directory, at + 16)?,
                packed: u64::from(u32_at(directory, at + 20)?),
                size: u64::from(u32_at(directory, at + 24)?),
                offset: u64::from(u32_at(directory, at + 42)?),
            };
            Self::read_64_bit_sizes(&mut entry, extra)?;
            entries.push(entry);
            at += 46 + name_length + extra_length + comment_length;
        }
        Ok(Archive { bytes, entries, unpacked: Cell::new(0) })
    }

    /// Where the end record starts. It is the last thing in the file but
    /// for a comment of at most 65,535 bytes, so it is looked for from the
    /// end, and the one whose comment runs exactly to the end is it.
    fn find_end_record(bytes: &[u8]) -> Option<usize> {
        let last = bytes.len().checked_sub(22)?;
        let first = last.saturating_sub(usize::from(u16::MAX));
        (first..=last).rev().find(|&at| {
            u32_at(bytes, at) == Ok(END_RECORD)
                && u16_at(bytes, at + 20).is_ok_and(|comment| at + 22 + usize::from(comment) == bytes.len())
        })
    }

    /// The sizes and the offset of an entry whose own fields are all ones.
    /// They follow one another in an extra field, each only if its own
    /// field said to look there.
    fn read_64_bit_sizes(entry: &mut Entry, extra: &[u8]) -> Result<(), ReadError> {
        let all_ones = u64::from(u32::MAX);
        if entry.size != all_ones && entry.packed != all_ones && entry.offset != all_ones {
            return Ok(());
        }
        let mut at = 0usize;
        while at + 4 <= extra.len() {
            let id = u16_at(extra, at)?;
            let length = usize::from(u16_at(extra, at + 2)?);
            let field = extra.get(at + 4..at + 4 + length).ok_or_else(cut_short)?;
            if id == 0x0001 {
                let mut next = 0usize;
                for value in [&mut entry.size, &mut entry.packed, &mut entry.offset] {
                    if *value == all_ones {
                        *value = u64_at(field, next)?;
                        next += 8;
                    }
                }
                return Ok(());
            }
            at += 4 + length;
        }
        Err(cut_short())
    }

    /// The names of the parts, as the archive has them, in its order.
    pub fn names(&self) -> impl Iterator<Item = &str> {
        self.entries.iter().map(|entry| entry.name.as_str())
    }

    /// Unpack one part. `None` when the archive has no part of that name.
    pub fn read(&self, name: &str) -> Result<Option<Vec<u8>>, ReadError> {
        self.read_within(name, MAX_PART_BYTES)
    }

    /// Unpack one part that may be no larger than `limit`.
    pub fn read_within(&self, name: &str, limit: usize) -> Result<Option<Vec<u8>>, ReadError> {
        let key = key_for(name);
        let Some(entry) = self.entries.iter().find(|entry| entry.key == key) else { return Ok(None) };
        if entry.flags & 1 != 0 {
            return Err(ReadError::damaged("a part of it is encrypted"));
        }
        let size = usize::try_from(entry.size).map_err(|_| ReadError::TooLarge)?;
        if size > limit || self.unpacked.get().saturating_add(size) > MAX_UNPACKED_BYTES {
            return Err(ReadError::TooLarge);
        }

        // The part's own header says how far its content is from it. The
        // directory's sizes are the ones used: a writer that did not know
        // them in time left zeros here.
        let header = place(entry.offset)?;
        if u32_at(self.bytes, header)? != LOCAL_HEADER {
            return Err(ReadError::damaged("a part is not where the directory says"));
        }
        let name_length = usize::from(u16_at(self.bytes, header + 26)?);
        let extra_length = usize::from(u16_at(self.bytes, header + 28)?);
        let start = header + 30 + name_length + extra_length;
        let packed = start
            .checked_add(place(entry.packed)?)
            .and_then(|stop| self.bytes.get(start..stop))
            .ok_or_else(|| ReadError::damaged("a part runs past the end of the file"))?;

        let content = match entry.method {
            0 => packed.to_vec(),
            // Unpacked against the size the part states and no further:
            // one that would come out larger has lied about itself.
            8 => miniz_oxide::inflate::decompress_to_vec_with_limit(packed, size)
                .map_err(|_| ReadError::damaged("a part does not unpack to what it says"))?,
            _ => return Err(ReadError::damaged("a part of it is packed in a way that is not read")),
        };
        if content.len() != size || crc32(&content) != entry.crc {
            return Err(ReadError::damaged("a part is not what the directory says"));
        }
        self.unpacked.set(self.unpacked.get() + content.len());
        Ok(Some(content))
    }
}

/// The checksum zip keeps of each part: CRC-32, as in IEEE 802.3.
pub fn crc32(bytes: &[u8]) -> u32 {
    const TABLE: [u32; 256] = {
        let mut table = [0u32; 256];
        let mut index = 0;
        while index < 256 {
            let mut value = index as u32;
            let mut bit = 0;
            while bit < 8 {
                value = if value & 1 == 1 { (value >> 1) ^ 0xEDB8_8320 } else { value >> 1 };
                bit += 1;
            }
            table[index] = value;
            index += 1;
        }
        table
    };
    let mut crc = u32::MAX;
    for byte in bytes {
        crc = TABLE[((crc ^ u32::from(*byte)) & 0xFF) as usize] ^ (crc >> 8);
    }
    !crc
}
