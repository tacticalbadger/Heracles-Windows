//! The GitHub board: issues as cards.
//!
//! The core holds the rules and the data. It says where an issue's card
//! sits, what to ask GitHub for when the person changes something, and how
//! GitHub's answer changes the library. It is handed GitHub's answers as
//! text. It never talks to a network and never sees the sign-in: the app
//! does the talking.
//!
//! What is here touches no database: the records that cross to the app,
//! the rules, and GitHub's answers as they are read. The library's side is
//! in `store/github.rs`.

mod rules;
pub(crate) mod when;
pub(crate) mod wire;

pub use rules::GithubColumn;
pub(crate) use rules::{Standing, agrees, ask_for_move, has_column, home, standing};

use serde::{Deserialize, Serialize};

/// One of the board's eight columns, and which of the eight it is.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubBoardColumn {
    pub column_id: String,
    pub role: GithubColumn,
}

/// A repository GitHub has listed for the sign-in.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubRepo {
    /// GitHub's own id, which survives a rename.
    pub id: i64,
    pub owner: String,
    pub name: String,
    /// In the last listing, with issues switched on, and not archived. The
    /// cards of one that is not are kept, and not shown.
    pub visible: bool,
    /// When a look at it last ran to the end. `None` until one has.
    pub looked_at: Option<String>,
}

/// What ties a card to its issue, and what GitHub last said of the issue
/// that a task has no place for. The title, the labels and whether it is
/// closed are on the task.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubCard {
    pub task_id: String,
    pub repo_id: i64,
    pub number: i64,
    pub open: bool,
    /// The issue's status as GitHub names it, if it has one.
    pub status: Option<String>,
    /// That name again, when it is a status the board has no column for
    /// and the card was placed by the status's category. For the card to
    /// say.
    pub other_status: Option<String>,
    /// The description as GitHub has it: Markdown, as text.
    pub body: String,
    /// A description being written, not sent yet.
    pub draft: Option<String>,
    /// True when the description changed on GitHub after the draft was
    /// begun.
    pub body_changed_since_draft: bool,
    pub author: String,
    pub comment_count: i64,
    /// The issue was deleted on GitHub, or moved to another repository.
    pub gone: bool,
    /// GitHub's time of closing.
    pub closed_at: Option<String>,
    /// The issue's page on github.com, built here from where it lives.
    pub url: String,
}

/// A comment on an issue, as GitHub last listed it.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubComment {
    /// GitHub's own id.
    pub id: i64,
    pub task_id: String,
    pub author: String,
    /// GitHub's id for whoever wrote it, to tell the person's own comments.
    pub author_id: Option<i64>,
    pub body: String,
    pub created_at: String,
    pub updated_at: String,
}

/// Something to ask GitHub. The app sends it as it is, to
/// `https://api.github.com` and nowhere else, and hands the answer back
/// with it.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubRequest {
    /// `GET`, `POST`, `PATCH` or `DELETE`.
    pub method: String,
    /// The path and query, from the first slash.
    pub path: String,
    /// JSON, for a request that carries any.
    pub body: Option<String>,
    /// A tag GitHub gave this question's last answer. Sent as
    /// `If-None-Match`, so that GitHub can say nothing has changed.
    pub if_none_match: Option<String>,
    /// What the answer is for. The core's own note to itself: the app
    /// passes it back untouched.
    pub purpose: String,
}

/// GitHub's answer to a request.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubAnswer {
    pub status: u16,
    /// The answer's `ETag`, if it had one.
    pub etag: Option<String>,
    pub body: String,
}

/// What an answer came to.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Record)]
pub struct GithubOutcome {
    /// Whether GitHub did what was asked.
    pub accepted: bool,
    /// What to tell the person, when GitHub refused or did otherwise.
    pub message: Option<String>,
    /// A request this answer leads to: the next page of a look, or a
    /// closer look at an issue that seems to have gone.
    pub next: Option<GithubRequest>,
    /// The card the answer was about, or the one it made.
    pub task_id: Option<String>,
}

/// What moving a card needs.
#[derive(Debug, Clone, PartialEq, Eq, uniffi::Enum)]
pub enum GithubMove {
    /// The move was Heracles' own, and is done.
    Moved,
    /// GitHub has to be asked. The card stays where it is until its
    /// answer is applied.
    Ask { request: GithubRequest },
}

/// What a request is for, carried with it so that its answer can be
/// applied with nothing else remembered.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub(crate) enum Purpose {
    /// One page of a look at a repository. `since` is the time the page
    /// was asked from, as it is in the path.
    Look { repo: i64, phase: Phase, since: Option<String>, page: u32 },
    /// A card moved to a column, in front of another card or at the end.
    Move { task: String, to: String, before: Option<String> },
    Title { task: String },
    Body { task: String },
    /// A label added or removed. The answer is the labels the issue has.
    Labels { task: String },
    /// The labels a repository has, to choose from. Its answer changes
    /// nothing in the library.
    RepoLabels { repo: i64 },
    /// A page of an issue's comments. `after` is the last comment of the
    /// page before.
    Comments { task: String, after: i64, page: u32 },
    CommentAdd { task: String },
    CommentEdit { comment: i64 },
    CommentDelete { comment: i64 },
    /// An issue filed from a column of the board.
    New { repo: i64, to: String },
    /// A closer look at an issue GitHub could not find. `quiet` when
    /// finding it there after all needs no telling.
    Check { task: String, quiet: bool },
    /// Whether the repository of an issue GitHub cannot find is still there.
    CheckRepo { task: String },
}

/// The two questions a look asks. A first look asks both.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub(crate) enum Phase {
    /// Every open issue, however old.
    Open,
    /// Whatever changed since a time, open or closed.
    Changes,
}

impl Purpose {
    pub(crate) fn written(&self) -> String {
        serde_json::to_string(self).expect("a purpose always serializes")
    }

    pub(crate) fn read(text: &str) -> Option<Purpose> {
        serde_json::from_str(text).ok()
    }
}

/// The names in a listing of a repository's labels, for choosing from.
#[uniffi::export]
pub fn github_label_names(body: String) -> Vec<String> {
    let labels: Vec<wire::Label> = serde_json::from_str(&body).unwrap_or_default();
    labels.iter().map(|label| label.name().to_string()).collect()
}
