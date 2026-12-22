//! What the GitHub tests share: a library in a throwaway folder, and
//! GitHub's answers, written out the way GitHub writes them.
//!
//! Everything here is invented: the owners, the repositories, the people
//! and the text. None of it is copied from an answer GitHub gave.
#![allow(dead_code)]

pub mod folder;
pub mod office;

use heracles_core::{GithubAnswer, GithubColumn, GithubOutcome, GithubRequest, Note, Store, Task};
use serde_json::{Value, json};
use tempfile::TempDir;

pub fn open() -> (TempDir, Store) {
    let dir = tempfile::tempdir().unwrap();
    let store = Store::open(dir.path()).unwrap();
    (dir, store)
}

/// A repository as GitHub lists it for an installation.
#[derive(Clone)]
pub struct Repo {
    pub id: i64,
    pub owner: &'static str,
    pub name: &'static str,
    pub has_issues: bool,
    pub archived: bool,
}

pub const ALMANAC: Repo = Repo { id: 7001, owner: "fernhill", name: "almanac", has_issues: true, archived: false };
pub const TIDEPOOL: Repo = Repo { id: 7002, owner: "fernhill", name: "tidepool", has_issues: true, archived: false };

impl Repo {
    pub fn json(&self) -> Value {
        let full = format!("{}/{}", self.owner, self.name);
        json!({
            "id": self.id,
            "node_id": format!("R_{}", self.id),
            "name": self.name,
            "full_name": full,
            "private": true,
            "owner": person(self.owner, 501),
            "html_url": format!("https://github.com/{full}"),
            "description": "An invented repository",
            "fork": false,
            "url": format!("https://api.github.com/repos/{full}"),
            "created_at": "2025-01-05T10:00:00Z",
            "updated_at": "2026-10-01T10:00:00Z",
            "pushed_at": "2026-10-01T10:00:00Z",
            "homepage": null,
            "language": "Rust",
            "has_issues": self.has_issues,
            "has_projects": true,
            "has_wiki": false,
            "has_discussions": false,
            "archived": self.archived,
            "disabled": false,
            "open_issues_count": 3,
            "visibility": "private",
            "default_branch": "main",
            "permissions": { "admin": true, "maintain": true, "push": true, "triage": true, "pull": true }
        })
    }
}

/// One page of `GET /user/installations/{id}/repositories`.
pub fn repos_page(repos: &[Repo]) -> String {
    json!({
        "total_count": repos.len(),
        "repository_selection": "selected",
        "repositories": repos.iter().map(Repo::json).collect::<Vec<_>>()
    })
    .to_string()
}

pub fn person(login: &str, id: i64) -> Value {
    json!({
        "login": login,
        "id": id,
        "node_id": format!("U_{id}"),
        "avatar_url": format!("https://avatars.githubusercontent.com/u/{id}?v=4"),
        "gravatar_id": "",
        "url": format!("https://api.github.com/users/{login}"),
        "html_url": format!("https://github.com/{login}"),
        "type": "User",
        "user_view_type": "public",
        "site_admin": false
    })
}

pub fn label(name: &str) -> Value {
    json!({
        "id": 880_000 + name.len() as i64,
        "node_id": format!("LA_{name}"),
        "url": format!("https://api.github.com/repos/fernhill/almanac/labels/{name}"),
        "name": name,
        "color": "d73a4a",
        "default": false,
        "description": null
    })
}

/// An issue as GitHub's REST API returns it.
#[derive(Clone)]
pub struct Issue {
    pub id: i64,
    pub number: i64,
    pub title: String,
    pub body: Option<String>,
    pub state: &'static str,
    pub state_reason: Option<&'static str>,
    /// GitHub's `status`: id, name, category.
    pub status: Option<(i64, &'static str, &'static str)>,
    pub labels: Vec<&'static str>,
    pub author: &'static str,
    pub comments: i64,
    pub created_at: String,
    pub updated_at: String,
    pub closed_at: Option<String>,
    pub pull_request: bool,
}

impl Issue {
    /// An open issue with no status, as one made before its repository
    /// had statuses.
    pub fn open(number: i64) -> Issue {
        Issue {
            id: 900_000 + number,
            number,
            title: format!("Issue {number}"),
            body: Some(format!("What issue {number} is about.")),
            state: "open",
            state_reason: None,
            status: None,
            labels: vec![],
            author: "mossback",
            comments: 0,
            created_at: "2026-10-01T09:00:00Z".to_string(),
            updated_at: "2026-10-02T09:00:00Z".to_string(),
            closed_at: None,
            pull_request: false,
        }
    }

    pub fn titled(mut self, title: &str) -> Issue {
        self.title = title.to_string();
        self
    }

    pub fn body(mut self, body: Option<&str>) -> Issue {
        self.body = body.map(String::from);
        self
    }

    /// One of GitHub's seven statuses, by its name, with the state and the
    /// reason GitHub gives an issue that has it.
    pub fn status(mut self, name: &'static str) -> Issue {
        let (id, category, state, reason) = match name {
            "Backlog" => (2, "backlog", "open", None),
            "Todo" => (3, "planned", "open", None),
            "In progress" => (4, "started", "open", None),
            "In review" => (5, "started", "open", None),
            "Done" => (6, "completed", "closed", Some("completed")),
            "Not planned" => (7, "not_planned", "closed", Some("not_planned")),
            "Duplicate" => (8, "duplicate", "closed", Some("duplicate")),
            other => panic!("not one of GitHub's statuses: {other}"),
        };
        self.status = Some((id, name, category));
        self.state = state;
        self.state_reason = reason;
        if state == "closed" && self.closed_at.is_none() {
            self.closed_at = Some(self.updated_at.clone());
        }
        if state == "open" {
            self.closed_at = None;
        }
        self
    }

    /// A status GitHub might add one day.
    pub fn other_status(mut self, name: &'static str, category: &'static str) -> Issue {
        self.status = Some((40, name, category));
        self
    }

    /// Closed, in a repository without statuses.
    pub fn closed(mut self, reason: Option<&'static str>) -> Issue {
        self.state = "closed";
        self.state_reason = reason;
        self.status = None;
        self.closed_at = Some(self.updated_at.clone());
        self
    }

    pub fn closed_at(mut self, when: &str) -> Issue {
        self.closed_at = Some(when.to_string());
        self
    }

    pub fn labels(mut self, labels: &[&'static str]) -> Issue {
        self.labels = labels.to_vec();
        self
    }

    pub fn created(mut self, when: &str) -> Issue {
        self.created_at = when.to_string();
        self
    }

    pub fn updated(mut self, when: &str) -> Issue {
        self.updated_at = when.to_string();
        self
    }

    pub fn comments(mut self, count: i64) -> Issue {
        self.comments = count;
        self
    }

    pub fn pull_request(mut self) -> Issue {
        self.pull_request = true;
        self
    }

    pub fn json(&self, repo: &Repo) -> Value {
        let full = format!("{}/{}", repo.owner, repo.name);
        let api = format!("https://api.github.com/repos/{full}/issues/{}", self.number);
        let mut issue = json!({
            "id": self.id,
            "node_id": format!("I_{}", self.id),
            "url": api,
            "repository_url": format!("https://api.github.com/repos/{full}"),
            "labels_url": format!("{api}/labels{{/name}}"),
            "comments_url": format!("{api}/comments"),
            "events_url": format!("{api}/events"),
            "html_url": format!("https://github.com/{full}/issues/{}", self.number),
            "number": self.number,
            "state": self.state,
            "state_reason": self.state_reason,
            "status": self.status.map(|(id, name, category)| json!({ "id": id, "name": name, "category": category })),
            "title": self.title,
            "body": self.body,
            "user": person(self.author, 502),
            "labels": self.labels.iter().map(|name| label(name)).collect::<Vec<_>>(),
            "assignee": null,
            "assignees": [],
            "milestone": null,
            "locked": false,
            "active_lock_reason": null,
            "comments": self.comments,
            "closed_at": self.closed_at,
            "created_at": self.created_at,
            "updated_at": self.updated_at,
            "closed_by": null,
            "author_association": "OWNER",
            "type": null,
            "sub_issues_summary": { "total": 0, "completed": 0, "percent_completed": 0 },
            "reactions": { "url": format!("{api}/reactions"), "total_count": 0 },
            "timeline_url": format!("{api}/timeline"),
            "performed_via_github_app": null
        });
        if self.pull_request {
            let pull = format!("https://api.github.com/repos/{full}/pulls/{}", self.number);
            issue["pull_request"] = json!({
                "url": pull,
                "html_url": format!("https://github.com/{full}/pull/{}", self.number),
                "diff_url": format!("https://github.com/{full}/pull/{}.diff", self.number),
                "patch_url": format!("https://github.com/{full}/pull/{}.patch", self.number),
                "merged_at": null
            });
        }
        issue
    }
}

/// A comment as GitHub's REST API returns it.
pub fn comment(repo: &Repo, issue: i64, id: i64, author: (&str, i64), body: &str, when: &str) -> Value {
    let full = format!("{}/{}", repo.owner, repo.name);
    json!({
        "id": id,
        "node_id": format!("IC_{id}"),
        "url": format!("https://api.github.com/repos/{full}/issues/comments/{id}"),
        "html_url": format!("https://github.com/{full}/issues/{issue}#issuecomment-{id}"),
        "body": body,
        "user": person(author.0, author.1),
        "created_at": when,
        "updated_at": when,
        "issue_url": format!("https://api.github.com/repos/{full}/issues/{issue}"),
        "author_association": "OWNER",
        "reactions": { "url": format!("https://api.github.com/repos/{full}/issues/comments/{id}/reactions"), "total_count": 0 },
        "performed_via_github_app": null
    })
}

/// GitHub's answer when it refuses: a message, and where to read more.
pub fn refusal(message: &str) -> String {
    json!({ "message": message, "documentation_url": "https://docs.github.com/rest", "status": "403" }).to_string()
}

pub fn answer(status: u16, body: impl ToString) -> GithubAnswer {
    GithubAnswer { status, etag: None, body: body.to_string() }
}

pub fn page(repo: &Repo, issues: &[Issue]) -> String {
    Value::Array(issues.iter().map(|issue| issue.json(repo)).collect()).to_string()
}

/// The board, made, with the given repositories listed as GitHub would.
pub fn board_with(store: &Store, repos: &[Repo]) -> Note {
    let board = store.open_github_board().unwrap();
    store.github_apply_repositories(vec![repos_page(repos)]).unwrap();
    board
}

/// A first look at a repository: every request it makes is answered, the
/// first with `open`, the second with `recent`, and any further one with an
/// empty page. Returns the requests that were made.
pub fn first_look(store: &Store, repo: &Repo, open: &[Issue], recent: &[Issue]) -> Vec<GithubRequest> {
    let mut answers = vec![page(repo, open), page(repo, recent)].into_iter();
    follow(store, store.github_look(repo.id).unwrap(), |_| answer(200, answers.next().unwrap_or("[]".to_string())))
}

/// A later look: one page of what changed.
pub fn look(store: &Store, repo: &Repo, changed: &[Issue]) -> Vec<GithubRequest> {
    let mut answers = vec![page(repo, changed)].into_iter();
    follow(store, store.github_look(repo.id).unwrap(), |_| answer(200, answers.next().unwrap_or("[]".to_string())))
}

/// Answer a request and every request its answers lead to.
pub fn follow(
    store: &Store,
    first: GithubRequest,
    mut reply: impl FnMut(&GithubRequest) -> GithubAnswer,
) -> Vec<GithubRequest> {
    let mut asked = Vec::new();
    let mut next = Some(first);
    while let Some(request) = next {
        assert!(asked.len() < 50, "a look that never ends: {}", request.path);
        let outcome: GithubOutcome = store.github_apply(request.clone(), reply(&request)).unwrap();
        asked.push(request);
        next = outcome.next;
    }
    asked
}

/// The card of an issue, by the issue's number, in a repository.
pub fn card(store: &Store, repo: &Repo, number: i64) -> Option<Task> {
    let tie = store.github_cards().unwrap().into_iter().find(|card| card.repo_id == repo.id && card.number == number)?;
    store.get_task(&tie.task_id).unwrap()
}

/// Which column a card is in.
pub fn column_of(store: &Store, task: &Task) -> GithubColumn {
    let column = task.column_id.as_deref().expect("a card has a column");
    store
        .github_board_columns()
        .unwrap()
        .into_iter()
        .find(|known| known.column_id == column)
        .expect("the card is on the GitHub board")
        .role
}

/// The titles of the cards in a column, top to bottom.
pub fn titles_in(store: &Store, board: &Note, column: GithubColumn) -> Vec<String> {
    let id = store
        .github_board_columns()
        .unwrap()
        .into_iter()
        .find(|known| known.role == column)
        .expect("the board has that column")
        .column_id;
    let shown: Vec<String> = store.github_cards().unwrap().into_iter().map(|card| card.task_id).collect();
    store
        .list_tasks(&board.id)
        .unwrap()
        .into_iter()
        .filter(|task| task.column_id.as_deref() == Some(id.as_str()) && shown.contains(&task.id))
        .map(|task| task.title)
        .collect()
}
