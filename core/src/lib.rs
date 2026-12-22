//! heracles-core: the data layer of the native Heracles app.
//!
//! The Swift interface never touches SQLite or note content directly. It calls
//! this crate, which owns storage, the block document model, search, import,
//! the image store, and the change feed that keeps every window current.

uniffi::setup_scaffolding!();

pub mod changes;
pub mod doc;
pub mod emoji;
pub mod error;
mod ffi;
pub mod folder;
pub mod formats;
pub mod github;
mod legacy;
pub mod model;
pub mod store;
mod transfer;

pub use changes::{Change, ChangeObserver};
pub use doc::mindmap::MindMap;
pub use emoji::{Emoji, EmojiGroup, emoji_library, emoji_search, emoji_sequence_count, emoji_version};
pub use error::{CoreError, Result};
pub use folder::*;
pub use github::*;
pub use model::*;
pub use store::{Store, folder_inspect, folder_look, folder_put, folder_put_copying, folder_set_aside, folder_sweep};
pub use transfer::{
    document_from_mind_map, html_to_document, import_extensions, mind_map_from_document, mind_map_from_text,
};
