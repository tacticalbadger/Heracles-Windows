//! The GitHub board in the library: the board itself, the repositories,
//! each issue's card, and how GitHub's answers change them.
//!
//! Nothing here talks to GitHub. A request is built and handed to the app,
//! and the answer the app brings back is applied in one write. The library
//! records a public change only from GitHub's answer, never from the
//! asking, so nothing needs putting right after a crash or a lost
//! connection: the next look is the truth.

use super::notes::{NoteRow, find_note, first_notebook, insert_note, next_position, require_note};
use super::tasks::{insert_column, renumber, string_list, to_json};
use super::{Changes, Store, new_id, now, query_ids, query_optional};
use crate::error::{CoreError, Result};
use crate::github::when::{days_before, epoch};
use crate::github::{
    GithubAnswer, GithubBoardColumn, GithubCard, GithubColumn, GithubComment, GithubMove, GithubOutcome, GithubRepo,
    GithubRequest, Phase, Purpose, Standing, agrees, ask_for_move, has_column, home, standing, wire,
};
use crate::model::{Note, NoteKind};
use rusqlite::{Connection, Row, params};

/// How many issues GitHub is asked for at a time, which is as many as it
/// gives.
const PAGE: usize = 100;

/// How long a closed issue stays on the board.
const CLOSED_FOR_DAYS: i64 = 30;

const NO_BOARD: &str = "there is no GitHub board in this library yet";

// MARK: The board and its columns

/// The id of the note that is the GitHub board, if the library has one.
fn board_id(connection: &Connection) -> Result<Option<String>> {
    query_optional(connection, "SELECT note_id FROM github_board", [], |row| row.get(0))
}

fn require_board_id(connection: &Connection) -> Result<String> {
    board_id(connection)?.ok_or_else(|| CoreError::invalid(NO_BOARD))
}

/// True if this note is the GitHub board.
pub(super) fn is_board(connection: &Connection, note_id: &str) -> Result<bool> {
    Ok(board_id(connection)?.as_deref() == Some(note_id))
}

/// True if this column is one of the GitHub board's eight.
pub(super) fn is_board_column(connection: &Connection, column_id: &str) -> Result<bool> {
    Ok(column_role(connection, column_id)?.is_some())
}

/// Which of the eight a column is. `None` for a column of a to-do list.
fn column_role(connection: &Connection, column_id: &str) -> Result<Option<GithubColumn>> {
    let stored: Option<String> =
        query_optional(connection, "SELECT role FROM github_columns WHERE column_id = ?1", [column_id], |row| {
            row.get(0)
        })?;
    Ok(stored.as_deref().and_then(GithubColumn::from_stored))
}

/// The board's column for one of the eight.
fn column_for(connection: &Connection, board: &str, role: GithubColumn) -> Result<String> {
    let sql = "SELECT c.id FROM task_columns c JOIN github_columns g ON g.column_id = c.id
               WHERE c.todo_list_id = ?1 AND g.role = ?2";
    query_optional(connection, sql, params![board, role.stored()], |row| row.get(0))?
        .ok_or_else(|| CoreError::invalid(format!("the GitHub board has lost its {} column", role.name())))
}

// MARK: Repositories

/// A repository as the library keeps it.
struct RepoRow {
    id: i64,
    owner: String,
    name: String,
    visible: bool,
    cursor: Option<String>,
    etag: Option<String>,
    looked_at: Option<String>,
}

fn require_repo(connection: &Connection, id: i64) -> Result<RepoRow> {
    let sql = "SELECT id, owner, name, visible, cursor, etag, looked_at FROM github_repos WHERE id = ?1";
    query_optional(connection, sql, [id], |row| {
        Ok(RepoRow {
            id: row.get(0)?,
            owner: row.get(1)?,
            name: row.get(2)?,
            visible: row.get(3)?,
            cursor: row.get(4)?,
            etag: row.get(5)?,
            looked_at: row.get(6)?,
        })
    })?
    .ok_or_else(|| CoreError::not_found("repository", &id.to_string()))
}

fn list_repos(connection: &Connection) -> Result<Vec<GithubRepo>> {
    let mut statement = connection.prepare(
        "SELECT id, owner, name, visible, looked_at FROM github_repos
         ORDER BY owner COLLATE NOCASE, name COLLATE NOCASE, id",
    )?;
    let repos = statement
        .query_map([], |row| {
            Ok(GithubRepo {
                id: row.get(0)?,
                owner: row.get(1)?,
                name: row.get(2)?,
                visible: row.get(3)?,
                looked_at: row.get(4)?,
            })
        })?
        .collect::<rusqlite::Result<_>>()?;
    Ok(repos)
}

/// A name as one piece of a path. GitHub's own names need nothing done to
/// them. A label's can hold anything.
fn segment(name: &str) -> String {
    let mut encoded = String::with_capacity(name.len());
    for byte in name.bytes() {
        if byte.is_ascii_alphanumeric() || matches!(byte, b'-' | b'.' | b'_' | b'~') {
            encoded.push(byte as char);
        } else {
            encoded.push_str(&format!("%{byte:02X}"));
        }
    }
    encoded
}

fn repo_path(repo: &RepoRow) -> String {
    format!("/repos/{}/{}", segment(&repo.owner), segment(&repo.name))
}

// MARK: Cards

const CARD_COLUMNS: &str = "i.task_id, i.repo_id, i.number, i.state, i.status_name, i.body, i.body_draft,
     i.body_draft_base, i.author, i.comment_count, i.gone, i.closed_at, r.owner, r.name";

fn card_from_row(row: &Row<'_>) -> rusqlite::Result<GithubCard> {
    let number: i64 = row.get(2)?;
    let state: String = row.get(3)?;
    let status: Option<String> = row.get(4)?;
    let body: String = row.get(5)?;
    let draft: Option<String> = row.get(6)?;
    let base: Option<String> = row.get(7)?;
    let owner: String = row.get(12)?;
    let name: String = row.get(13)?;
    Ok(GithubCard {
        task_id: row.get(0)?,
        repo_id: row.get(1)?,
        number,
        open: state == "open",
        other_status: status.clone().filter(|name| !has_column(name)),
        status,
        body_changed_since_draft: draft.is_some() && base.as_deref() != Some(body.as_str()),
        body,
        draft,
        author: row.get(8)?,
        comment_count: row.get(9)?,
        gone: row.get(10)?,
        closed_at: row.get(11)?,
        url: format!("https://github.com/{owner}/{name}/issues/{number}"),
    })
}

fn find_card(connection: &Connection, task_id: &str) -> Result<Option<GithubCard>> {
    let sql = format!(
        "SELECT {CARD_COLUMNS} FROM github_issues i JOIN github_repos r ON r.id = i.repo_id WHERE i.task_id = ?1"
    );
    query_optional(connection, &sql, [task_id], card_from_row)
}

/// What the library has of an issue, to tell what an answer changes.
struct Tie {
    task_id: String,
    issue_id: i64,
    state: String,
    state_reason: Option<String>,
    status_name: Option<String>,
    status_category: Option<String>,
    body: String,
    author: String,
    comment_count: i64,
    gone: bool,
    issue_updated_at: String,
    closed_at: Option<String>,
    repo_id: i64,
    number: i64,
}

impl Tie {
    fn standing(&self) -> Standing {
        standing(
            &self.state,
            self.state_reason.as_deref(),
            self.status_name.as_deref(),
            self.status_category.as_deref(),
        )
    }
}

const TIE_COLUMNS: &str = "task_id, issue_id, state, state_reason, status_name, status_category, body, author,
     comment_count, gone, issue_updated_at, closed_at, repo_id, number";

fn tie_from_row(row: &Row<'_>) -> rusqlite::Result<Tie> {
    Ok(Tie {
        task_id: row.get(0)?,
        issue_id: row.get(1)?,
        state: row.get(2)?,
        state_reason: row.get(3)?,
        status_name: row.get(4)?,
        status_category: row.get(5)?,
        body: row.get(6)?,
        author: row.get(7)?,
        comment_count: row.get(8)?,
        gone: row.get(9)?,
        issue_updated_at: row.get(10)?,
        closed_at: row.get(11)?,
        repo_id: row.get(12)?,
        number: row.get(13)?,
    })
}

/// The card GitHub's issue has, if the library has seen the issue.
fn find_tie(connection: &Connection, issue_id: i64) -> Result<Option<Tie>> {
    let sql = format!("SELECT {TIE_COLUMNS} FROM github_issues WHERE issue_id = ?1");
    query_optional(connection, &sql, [issue_id], tie_from_row)
}

/// True if this task is an issue's card. A subtask of one is not.
pub(super) fn is_card(connection: &Connection, task_id: &str) -> Result<bool> {
    Ok(query_optional(connection, "SELECT 1 FROM github_issues WHERE task_id = ?1", [task_id], |_| Ok(()))?.is_some())
}

/// A card's tie and where its issue lives, for a request about it.
fn subject(connection: &Connection, task_id: &str) -> Result<(Tie, RepoRow)> {
    if query_optional(connection, "SELECT 1 FROM tasks WHERE id = ?1", [task_id], |_| Ok(()))?.is_none() {
        return Err(CoreError::not_found("task", task_id));
    }
    let sql = format!("SELECT {TIE_COLUMNS} FROM github_issues WHERE task_id = ?1");
    let tie = query_optional(connection, &sql, [task_id], tie_from_row)?
        .ok_or_else(|| CoreError::invalid("this task is not an issue's card"))?;
    let repo = require_repo(connection, tie.repo_id)?;
    Ok((tie, repo))
}

/// The same, for a change that GitHub has to make: refused once the issue
/// has gone from GitHub.
fn live_subject(connection: &Connection, task_id: &str) -> Result<(Tie, RepoRow)> {
    let (tie, repo) = subject(connection, task_id)?;
    if tie.gone {
        return Err(CoreError::invalid(format!("#{} is no longer on GitHub", tie.number)));
    }
    Ok((tie, repo))
}

fn issue_standing(issue: &wire::Issue) -> Standing {
    standing(
        &issue.state,
        issue.state_reason.as_deref(),
        issue.status.as_ref().map(|status| status.name.as_str()),
        issue.status.as_ref().map(|status| status.category.as_str()),
    )
}

/// Where in a column a card is put.
enum Spot<'a> {
    Top,
    End,
    /// In front of this card, or at the end if it is not in the column.
    Before(&'a str),
    /// By when the issue was made, the newest on top: for a first look,
    /// where the order issues arrive in means nothing.
    Made(&'a str),
}

/// Put a card in a column of the board.
fn place(connection: &Connection, task_id: &str, column_id: &str, spot: Spot<'_>) -> Result<()> {
    let edge = |sql: &str| -> Result<i64> {
        Ok(connection.query_row(sql, params![column_id, task_id], |row| row.get(0))?)
    };
    let top = "SELECT COALESCE(MIN(position) - 1, 0) FROM tasks WHERE column_id = ?1 AND id <> ?2";
    let end = "SELECT COALESCE(MAX(position) + 1, 0) FROM tasks WHERE column_id = ?1 AND id <> ?2";
    let position = match spot {
        Spot::Top => edge(top)?,
        Spot::End => edge(end)?,
        // Later is higher up. One whose time cannot be read goes on top.
        Spot::Made(when) => match epoch(when) {
            Some(seconds) => -seconds,
            None => edge(top)?,
        },
        Spot::Before(sibling) => {
            let mut order = query_ids(
                connection,
                "SELECT id FROM tasks WHERE column_id = ?1 AND id <> ?2 ORDER BY position, created_at",
                params![column_id, task_id],
            )?;
            let index = order.iter().position(|id| id == sibling).unwrap_or(order.len());
            order.insert(index, task_id.to_string());
            connection.execute(
                "UPDATE tasks SET column_id = ?2, parent_task_id = NULL, updated_at = ?3 WHERE id = ?1",
                params![task_id, column_id, now()],
            )?;
            return renumber(connection, "tasks", &order);
        }
    };
    connection.execute(
        "UPDATE tasks SET column_id = ?2, parent_task_id = NULL, position = ?3, updated_at = ?4 WHERE id = ?1",
        params![task_id, column_id, position, now()],
    )?;
    Ok(())
}

/// Who decided where a card goes.
#[derive(Clone, Copy)]
enum Placement<'a> {
    /// GitHub's word alone: the card stays if its column agrees, and moves
    /// if it does not.
    ByGithub,
    /// The person chose a column, and GitHub was asked. The card goes
    /// there if what GitHub answered agrees with it.
    Chosen { to: GithubColumn, before: Option<&'a str> },
}

/// What applying an issue did.
struct Applied {
    task_id: String,
    /// False when the person chose a column and GitHub's answer does not
    /// agree with it.
    honoured: bool,
}

/// Bring the library into line with an issue as GitHub describes it: make
/// its card on first sight, and otherwise change what differs.
///
/// An answer older than what the library already has for the issue changes
/// nothing of the issue. GitHub's own time of last change says which is
/// newer.
fn apply_issue(
    connection: &Connection,
    changes: &mut Changes,
    board: &str,
    repo: &RepoRow,
    issue: &wire::Issue,
    placement: Placement<'_>,
) -> Result<Applied> {
    let labels = to_json(&issue.label_names());
    let body = issue.body.clone().unwrap_or_default();
    let author = issue.user.as_ref().map(|user| user.login.clone()).unwrap_or_default();
    let status_name = issue.status.as_ref().map(|status| status.name.clone()).filter(|name| !name.is_empty());
    let status_category =
        issue.status.as_ref().map(|status| status.category.clone()).filter(|category| !category.is_empty());
    let state = if issue.is_closed() { "closed" } else { "open" };

    let Some(tie) = find_tie(connection, issue.id)? else {
        // First sight.
        let standing = issue_standing(issue);
        let (role, honoured, spot) = match placement {
            Placement::Chosen { to, .. } if agrees(to, standing) => (to, true, Spot::End),
            Placement::Chosen { .. } => (home(standing, true), false, Spot::Top),
            // During a repository's first look, by when each was made.
            Placement::ByGithub if repo.looked_at.is_none() => {
                (home(standing, true), true, Spot::Made(&issue.created_at))
            }
            Placement::ByGithub => (home(standing, true), true, Spot::Top),
        };
        let column = column_for(connection, board, role)?;
        let task_id = new_id();
        let now = now();
        connection.execute(
            "INSERT INTO tasks (id, todo_list_id, column_id, title, completed, labels, created_at, updated_at)
             VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?7)",
            params![task_id, board, column, issue.title, issue.is_closed(), labels, now],
        )?;
        place(connection, &task_id, &column, spot)?;
        connection.execute(
            "INSERT INTO github_issues (task_id, issue_id, repo_id, number, state, state_reason, status_name,
                                        status_category, body, author, comment_count, issue_created_at,
                                        issue_updated_at, closed_at)
             VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14)",
            params![
                task_id,
                issue.id,
                repo.id,
                issue.number,
                state,
                issue.state_reason,
                status_name,
                status_category,
                body,
                author,
                issue.comments,
                issue.created_at,
                issue.updated_at,
                issue.closed_at
            ],
        )?;
        changes.board(board);
        return Ok(Applied { task_id, honoured });
    };

    let mut changed = false;
    let mut standing = tie.standing();
    if issue.updated_at >= tie.issue_updated_at {
        standing = issue_standing(issue);
        let (title, stored_labels, completed): (String, String, bool) = connection.query_row(
            "SELECT title, labels, completed FROM tasks WHERE id = ?1",
            [&tie.task_id],
            |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
        )?;
        if title != issue.title || string_list(&stored_labels) != issue.label_names() || completed != issue.is_closed()
        {
            connection.execute(
                "UPDATE tasks SET title = ?2, labels = ?3, completed = ?4, updated_at = ?5 WHERE id = ?1",
                params![tie.task_id, issue.title, labels, issue.is_closed(), now()],
            )?;
            changed = true;
        }
        let same = tie.state == state
            && tie.state_reason == issue.state_reason
            && tie.status_name == status_name
            && tie.status_category == status_category
            && tie.body == body
            && tie.author == author
            && tie.comment_count == issue.comments
            && !tie.gone
            && tie.closed_at == issue.closed_at
            && tie.repo_id == repo.id
            && tie.number == issue.number;
        if !same {
            changed = true;
        }
        if !same || tie.issue_updated_at != issue.updated_at {
            connection.execute(
                "UPDATE github_issues SET repo_id = ?2, number = ?3, state = ?4, state_reason = ?5, status_name = ?6,
                                          status_category = ?7, body = ?8, author = ?9, comment_count = ?10,
                                          gone = 0, issue_updated_at = ?11, closed_at = ?12
                 WHERE task_id = ?1",
                params![
                    tie.task_id,
                    repo.id,
                    issue.number,
                    state,
                    issue.state_reason,
                    status_name,
                    status_category,
                    body,
                    author,
                    issue.comments,
                    issue.updated_at,
                    issue.closed_at
                ],
            )?;
        }
    }

    // Where the card sits, by the table: it stays while its column agrees
    // with GitHub, and otherwise goes where GitHub's word puts it.
    let column: Option<String> =
        connection.query_row("SELECT column_id FROM tasks WHERE id = ?1", [&tie.task_id], |row| row.get(0))?;
    let current = match &column {
        Some(column) => column_role(connection, column)?,
        None => None,
    };
    let stays = current.is_some_and(|role| agrees(role, standing));
    let mut honoured = true;
    match placement {
        Placement::Chosen { to, before } if agrees(to, standing) => {
            let target = column_for(connection, board, to)?;
            place(connection, &tie.task_id, &target, before.map_or(Spot::End, Spot::Before))?;
            changed = true;
        }
        other => {
            honoured = matches!(other, Placement::ByGithub);
            if !stays {
                let target = column_for(connection, board, home(standing, false))?;
                place(connection, &tie.task_id, &target, Spot::Top)?;
                changed = true;
            }
        }
    }
    if changed {
        changes.board(board);
    }
    Ok(Applied { task_id: tie.task_id, honoured })
}

// MARK: A look

/// The question a look asks: a repository's issues, oldest change first,
/// a hundred at a time.
fn look_request(repo: &RepoRow, phase: Phase, since: Option<String>, page: u32, etag: Option<String>) -> GithubRequest {
    let state = match phase {
        Phase::Open => "open",
        Phase::Changes => "all",
    };
    let mut path = format!("{}/issues?state={state}&sort=updated&direction=asc&per_page={PAGE}", repo_path(repo));
    if let Some(since) = &since {
        path.push_str(&format!("&since={since}"));
    }
    if page > 1 {
        path.push_str(&format!("&page={page}"));
    }
    GithubRequest {
        method: "GET".to_string(),
        path,
        body: None,
        if_none_match: etag,
        purpose: Purpose::Look { repo: repo.id, phase, since, page }.written(),
    }
}

fn done(accepted: bool) -> GithubOutcome {
    GithubOutcome { accepted, message: None, next: None, task_id: None }
}

/// Apply one page of a look, and say what to ask next.
///
/// The pages are not counted through. Each full page is followed by asking
/// again from the newest change it held, so an issue that changes while
/// the look is under way cannot slip between two pages. Only when a
/// hundred issues share one second is the next page asked for by number.
fn apply_look(
    connection: &Connection,
    changes: &mut Changes,
    (repo_id, phase, since, page): (i64, Phase, Option<String>, u32),
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let board = require_board_id(connection)?;
    let repo = require_repo(connection, repo_id)?;
    let stamp = |sql: &str, values: &[&dyn rusqlite::ToSql]| -> Result<()> {
        connection.execute(sql, values)?;
        Ok(())
    };
    match answer.status {
        200 => {}
        // Nothing has changed since the answer whose tag was sent.
        304 => {
            stamp("UPDATE github_repos SET looked_at = ?2 WHERE id = ?1", &[&repo.id, &now()])?;
            return Ok(done(true));
        }
        // GitHub no longer shows the repository to this sign-in, or its
        // issues are switched off. Its cards are kept, and not shown.
        404 | 410 => {
            stamp("UPDATE github_repos SET visible = 0, updated_at = ?2 WHERE id = ?1", &[&repo.id, &now()])?;
            changes.board(&board);
            return Ok(done(false));
        }
        _ => return Ok(GithubOutcome { message: wire::refusal(&answer.body), ..done(false) }),
    }
    let Ok(issues) = serde_json::from_str::<Vec<wire::Issue>>(&answer.body) else {
        return Ok(GithubOutcome { message: Some("GitHub's answer could not be read".to_string()), ..done(false) });
    };
    for issue in issues.iter().filter(|issue| issue.pull_request.is_none()) {
        apply_issue(connection, changes, &board, &repo, issue, Placement::ByGithub)?;
    }

    let newest = issues.iter().map(|issue| issue.updated_at.clone()).max();
    if issues.len() >= PAGE {
        let next = match newest {
            Some(newest) if since.as_ref().is_none_or(|since| newest > *since) => {
                look_request(&repo, phase, Some(newest), 1, None)
            }
            _ => look_request(&repo, phase, since, page + 1, None),
        };
        return Ok(GithubOutcome { next: Some(next), ..done(true) });
    }
    match phase {
        // Every open issue has been read. Now the closed ones worth showing,
        // and from here on a look is what changed since the last.
        Phase::Open => {
            let since = days_before(time::OffsetDateTime::now_utc(), CLOSED_FOR_DAYS);
            Ok(GithubOutcome { next: Some(look_request(&repo, Phase::Changes, Some(since), 1, None)), ..done(true) })
        }
        Phase::Changes => {
            let cursor = newest.into_iter().chain(since.clone()).max();
            // The tag is worth keeping only if the next look asks this
            // very question again.
            let etag = if page == 1 && cursor == since { answer.etag.clone() } else { None };
            stamp(
                "UPDATE github_repos SET cursor = ?2, etag = ?3, looked_at = ?4 WHERE id = ?1",
                &[&repo.id, &cursor, &etag, &now()],
            )?;
            Ok(done(true))
        }
    }
}

#[uniffi::export]
impl Store {
    /// The library's GitHub board, if it has one.
    pub fn github_board(&self) -> Result<Option<Note>> {
        self.read(|connection| match board_id(connection)? {
            Some(id) => find_note(connection, &id),
            None => Ok(None),
        })
    }

    /// The GitHub board, made on first use: at the top of the first
    /// notebook, with its eight columns. There is one to a library.
    pub fn open_github_board(&self) -> Result<Note> {
        self.write(|tx, changes| {
            if let Some(id) = board_id(tx)? {
                return require_note(tx, &id);
            }
            let notebook = first_notebook(tx)?.ok_or_else(|| CoreError::invalid("there is no notebook to keep it in"))?;
            let id = new_id();
            insert_note(
                tx,
                NoteRow {
                    id: &id,
                    kind: NoteKind::GithubBoard,
                    parent_id: Some(&notebook),
                    title: NoteKind::GithubBoard.default_title(),
                    icon: None,
                    position: next_position(tx, Some(&notebook))?,
                    now: &now(),
                },
            )?;
            tx.execute("INSERT INTO github_board (one, note_id) VALUES (1, ?1)", [&id])?;
            for role in GithubColumn::ALL {
                let column = insert_column(tx, &id, role.name())?;
                tx.execute(
                    "INSERT INTO github_columns (column_id, role) VALUES (?1, ?2)",
                    params![column, role.stored()],
                )?;
            }
            changes.note(&id);
            require_note(tx, &id)
        })
    }

    /// The board's columns, left to right, each with which of the eight it
    /// is. Empty when there is no board.
    pub fn github_board_columns(&self) -> Result<Vec<GithubBoardColumn>> {
        self.read(|connection| {
            let mut statement = connection.prepare(
                "SELECT c.id, g.role FROM task_columns c JOIN github_columns g ON g.column_id = c.id
                 ORDER BY c.position, c.created_at",
            )?;
            let rows: Vec<(String, String)> =
                statement.query_map([], |row| Ok((row.get(0)?, row.get(1)?)))?.collect::<rusqlite::Result<_>>()?;
            Ok(rows
                .into_iter()
                .filter_map(|(column_id, role)| {
                    GithubColumn::from_stored(&role).map(|role| GithubBoardColumn { column_id, role })
                })
                .collect())
        })
    }

    /// Every repository GitHub has listed, in alphabetical order, the
    /// hidden ones included.
    pub fn github_repos(&self) -> Result<Vec<GithubRepo>> {
        self.read(list_repos)
    }

    /// The cards the board shows: those of the repositories that can be
    /// seen, whose issue is open or was closed in the last 30 days. The
    /// rest are kept, and not shown.
    pub fn github_cards(&self) -> Result<Vec<GithubCard>> {
        self.read(|connection| {
            let sql = format!(
                "SELECT {CARD_COLUMNS} FROM github_issues i JOIN github_repos r ON r.id = i.repo_id
                 WHERE r.visible = 1 AND (i.state = 'open' OR i.closed_at IS NULL OR i.closed_at >= ?1)
                 ORDER BY i.repo_id, i.number"
            );
            let since = days_before(time::OffsetDateTime::now_utc(), CLOSED_FOR_DAYS);
            let mut statement = connection.prepare(&sql)?;
            let cards = statement.query_map([since], card_from_row)?.collect::<rusqlite::Result<_>>()?;
            Ok(cards)
        })
    }

    /// What ties a task to its issue, shown or not. `None` for a task that
    /// is not an issue's card: a subtask, or a task of a to-do list.
    pub fn github_card(&self, task_id: &str) -> Result<Option<GithubCard>> {
        self.read(|connection| find_card(connection, task_id))
    }

    /// An issue's comments as GitHub last listed them, oldest first.
    pub fn github_comments(&self, task_id: &str) -> Result<Vec<GithubComment>> {
        self.read(|connection| {
            let mut statement = connection.prepare(
                "SELECT comment_id, task_id, author, author_id, body, created_at, updated_at
                 FROM github_comments WHERE task_id = ?1 ORDER BY comment_id",
            )?;
            let comments = statement
                .query_map([task_id], |row| {
                    Ok(GithubComment {
                        id: row.get(0)?,
                        task_id: row.get(1)?,
                        author: row.get(2)?,
                        author_id: row.get(3)?,
                        body: row.get(4)?,
                        created_at: row.get(5)?,
                        updated_at: row.get(6)?,
                    })
                })?
                .collect::<rusqlite::Result<_>>()?;
            Ok(comments)
        })
    }

    /// Take GitHub's listing of the repositories the sign-in can reach:
    /// every page of it, for every installation. One that is not in it, has
    /// issues switched off or is archived is hidden with its cards, which
    /// are kept. A listing that cannot be read changes nothing.
    pub fn github_apply_repositories(&self, pages: Vec<String>) -> Result<Vec<GithubRepo>> {
        self.write(|tx, changes| {
            let board = require_board_id(tx)?;
            let mut listed: Vec<wire::Repository> = Vec::new();
            for page in &pages {
                let page: wire::Repositories = serde_json::from_str(page)
                    .map_err(|_| CoreError::invalid("GitHub's list of repositories could not be read"))?;
                listed.extend(page.repositories);
            }

            let now = now();
            let mut changed = false;
            for repo in &listed {
                let visible = repo.has_issues && !repo.archived && !repo.disabled;
                let known: Option<(String, String, bool)> = query_optional(
                    tx,
                    "SELECT owner, name, visible FROM github_repos WHERE id = ?1",
                    [repo.id],
                    |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?)),
                )?;
                match known {
                    Some((owner, name, was)) if owner == repo.owner.login && name == repo.name && was == visible => {}
                    Some(_) => {
                        tx.execute(
                            "UPDATE github_repos SET owner = ?2, name = ?3, visible = ?4, updated_at = ?5 WHERE id = ?1",
                            params![repo.id, repo.owner.login, repo.name, visible, now],
                        )?;
                        changed = true;
                    }
                    None => {
                        tx.execute(
                            "INSERT INTO github_repos (id, board_id, owner, name, visible, created_at, updated_at)
                             VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?6)",
                            params![repo.id, board, repo.owner.login, repo.name, visible, now],
                        )?;
                        changed = true;
                    }
                }
            }
            let mut statement = tx.prepare("SELECT id FROM github_repos WHERE visible = 1")?;
            let shown: Vec<i64> = statement.query_map([], |row| row.get(0))?.collect::<rusqlite::Result<_>>()?;
            for id in shown.into_iter().filter(|id| listed.iter().all(|repo| repo.id != *id)) {
                tx.execute("UPDATE github_repos SET visible = 0, updated_at = ?2 WHERE id = ?1", params![id, now])?;
                changed = true;
            }
            if changed {
                changes.board(&board);
            }
            list_repos(tx)
        })
    }

    /// The first question of a look at a repository. Its answer, applied,
    /// says what to ask next, until the look is done.
    ///
    /// The first look at a repository asks for every open issue, and then
    /// for what changed in the last 30 days, which brings the issues closed
    /// in that time. Every later look asks only for what changed since the
    /// newest change seen.
    pub fn github_look(&self, repo_id: i64) -> Result<GithubRequest> {
        self.read(|connection| {
            let repo = require_repo(connection, repo_id)?;
            Ok(match (&repo.looked_at, &repo.cursor) {
                (Some(_), Some(cursor)) => {
                    look_request(&repo, Phase::Changes, Some(cursor.clone()), 1, repo.etag.clone())
                }
                _ => look_request(&repo, Phase::Open, None, 1, None),
            })
        })
    }

    /// Apply GitHub's answer to a request the core built. The library
    /// changes only here, and only as the answer says.
    pub fn github_apply(&self, request: GithubRequest, answer: GithubAnswer) -> Result<GithubOutcome> {
        let purpose = Purpose::read(&request.purpose)
            .ok_or_else(|| CoreError::invalid("this is not the answer to anything Heracles asked GitHub"))?;
        self.write(|tx, changes| match purpose {
            Purpose::Look { repo, phase, since, page } => apply_look(tx, changes, (repo, phase, since, page), &answer),
            Purpose::Move { task, to, before } => {
                let to = GithubColumn::from_stored(&to).ok_or_else(|| CoreError::invalid("no such column"))?;
                Ok(apply_issue_change(tx, changes, &task, &answer, Some((to, before.as_deref())))?.0)
            }
            Purpose::Title { task } => Ok(apply_issue_change(tx, changes, &task, &answer, None)?.0),
            Purpose::Body { task } => apply_description(tx, changes, &task, &answer),
            Purpose::Labels { task } => apply_labels(tx, changes, &task, &answer),
            Purpose::RepoLabels { .. } => Ok(done(answer.status == 200)),
            Purpose::Comments { task, after, page } => apply_comments(tx, changes, &task, (after, page), &answer),
            Purpose::CommentAdd { task } => apply_comment_added(tx, changes, &task, &answer),
            Purpose::CommentEdit { comment } => apply_comment_edited(tx, changes, comment, &answer),
            Purpose::CommentDelete { comment } => apply_comment_deleted(tx, changes, comment, &answer),
            Purpose::New { repo, to } => {
                let to = GithubColumn::from_stored(&to).ok_or_else(|| CoreError::invalid("no such column"))?;
                apply_new_issue(tx, changes, repo, to, &answer)
            }
            Purpose::Check { task, quiet } => apply_check(tx, changes, &task, quiet, &answer),
            Purpose::CheckRepo { task } => apply_check_repo(tx, changes, &task, &answer),
        })
    }
}

// MARK: Changes

fn request(method: &str, path: String, body: Option<serde_json::Value>, purpose: Purpose) -> GithubRequest {
    GithubRequest {
        method: method.to_string(),
        path,
        body: body.map(|body| body.to_string()),
        if_none_match: None,
        purpose: purpose.written(),
    }
}

fn issue_path(repo: &RepoRow, number: i64) -> String {
    format!("{}/issues/{number}", repo_path(repo))
}

/// What to say when GitHub refuses: its own words, where it gave any.
fn refusal(answer: &GithubAnswer, task_id: Option<&str>) -> GithubOutcome {
    let message = match wire::refusal(&answer.body) {
        Some(words) => format!("GitHub said: {words}"),
        None => format!("GitHub did not do it. It answered {}.", answer.status),
    };
    GithubOutcome { message: Some(message), task_id: task_id.map(String::from), ..done(false) }
}

fn unreadable(task_id: Option<&str>) -> GithubOutcome {
    GithubOutcome {
        message: Some("GitHub's answer could not be read.".to_string()),
        task_id: task_id.map(String::from),
        ..done(false)
    }
}

/// GitHub could not find the issue. Before anything is concluded, the
/// issue itself is asked for.
fn look_closer(tie: &Tie, repo: &RepoRow, quiet: bool) -> GithubOutcome {
    let check = request("GET", issue_path(repo, tie.number), None, Purpose::Check { task: tie.task_id.clone(), quiet });
    GithubOutcome { next: Some(check), task_id: Some(tie.task_id.clone()), ..done(false) }
}

fn mark_gone(connection: &Connection, changes: &mut Changes, tie: &Tie) -> Result<GithubOutcome> {
    connection.execute("UPDATE github_issues SET gone = 1 WHERE task_id = ?1", [&tie.task_id])?;
    changes.board(&require_board_id(connection)?);
    Ok(GithubOutcome {
        message: Some(format!("#{} is no longer on GitHub. Its card is kept.", tie.number)),
        task_id: Some(tie.task_id.clone()),
        ..done(false)
    })
}

/// Apply the answer to a change of an issue: the issue as GitHub now has
/// it. With a column the person chose, the card goes there if the answer
/// agrees with it, and the outcome says so if it does not.
fn apply_issue_change(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    answer: &GithubAnswer,
    chosen: Option<(GithubColumn, Option<&str>)>,
) -> Result<(GithubOutcome, Option<wire::Issue>)> {
    // The card may have gone from the library while GitHub was asked.
    let Ok((tie, repo)) = subject(connection, task_id) else { return Ok((done(false), None)) };
    match answer.status {
        200 | 201 => {}
        404 | 410 => return Ok((look_closer(&tie, &repo, false), None)),
        _ => return Ok((refusal(answer, Some(task_id)), None)),
    }
    let Ok(issue) = serde_json::from_str::<wire::Issue>(&answer.body) else {
        return Ok((unreadable(Some(task_id)), None));
    };
    if issue.id != tie.issue_id {
        return Ok((unreadable(Some(task_id)), None));
    }
    let board = require_board_id(connection)?;
    let placement = match chosen {
        Some((to, before)) => Placement::Chosen { to, before },
        None => Placement::ByGithub,
    };
    let applied = apply_issue(connection, changes, &board, &repo, &issue, placement)?;
    let outcome = if applied.honoured {
        GithubOutcome { task_id: Some(applied.task_id), ..done(true) }
    } else {
        GithubOutcome {
            message: Some(format!(
                "GitHub kept #{} as it was. It may be that you cannot set a status in {}/{}.",
                issue.number, repo.owner, repo.name
            )),
            task_id: Some(applied.task_id),
            ..done(false)
        }
    };
    Ok((outcome, Some(issue)))
}

/// The answer to a description that was sent. What was sent is the
/// description now, and the draft is done with, unless more was typed
/// while it was on its way.
fn apply_description(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let (outcome, issue) = apply_issue_change(connection, changes, task_id, answer, None)?;
    let Some(issue) = issue else { return Ok(outcome) };
    let body = issue.body.unwrap_or_default();
    let draft: Option<String> =
        connection.query_row("SELECT body_draft FROM github_issues WHERE task_id = ?1", [task_id], |row| row.get(0))?;
    match draft {
        Some(draft) if draft == body => {
            connection.execute(
                "UPDATE github_issues SET body_draft = NULL, body_draft_base = NULL WHERE task_id = ?1",
                [task_id],
            )?;
        }
        // The draft goes on from what was sent: that change was Heracles' own.
        Some(_) => {
            connection
                .execute("UPDATE github_issues SET body_draft_base = ?2 WHERE task_id = ?1", params![task_id, body])?;
        }
        None => {}
    }
    changes.board(&require_board_id(connection)?);
    Ok(outcome)
}

/// The answer to a label added or removed: the labels the issue has now.
fn apply_labels(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Ok((tie, repo)) = subject(connection, task_id) else { return Ok(done(false)) };
    match answer.status {
        200 | 201 => {}
        // The label may have gone from the issue, or the issue from GitHub.
        // The issue is asked for, and says which.
        404 | 410 => return Ok(look_closer(&tie, &repo, true)),
        _ => return Ok(refusal(answer, Some(task_id))),
    }
    let Ok(labels) = serde_json::from_str::<Vec<wire::Label>>(&answer.body) else {
        return Ok(unreadable(Some(task_id)));
    };
    let names: Vec<String> = labels.iter().map(|label| label.name().to_string()).collect();
    let stored: String = connection.query_row("SELECT labels FROM tasks WHERE id = ?1", [task_id], |row| row.get(0))?;
    if string_list(&stored) != names {
        connection.execute(
            "UPDATE tasks SET labels = ?2, updated_at = ?3 WHERE id = ?1",
            params![task_id, to_json(&names), now()],
        )?;
        changes.board(&require_board_id(connection)?);
    }
    Ok(GithubOutcome { task_id: Some(task_id.to_string()), ..done(true) })
}

fn comments_request(tie: &Tie, repo: &RepoRow, after: i64, page: u32) -> GithubRequest {
    let mut path = format!("{}/comments?per_page={PAGE}", issue_path(repo, tie.number));
    if page > 1 {
        path.push_str(&format!("&page={page}"));
    }
    request("GET", path, None, Purpose::Comments { task: tie.task_id.clone(), after, page })
}

fn write_comment(connection: &Connection, task_id: &str, comment: &wire::Comment) -> Result<bool> {
    let body = comment.body.clone().unwrap_or_default();
    let author = comment.user.as_ref().map(|user| user.login.clone()).unwrap_or_default();
    let author_id = comment.user.as_ref().and_then(|user| user.id);
    let stored: Option<(String, String, Option<i64>, String)> = query_optional(
        connection,
        "SELECT body, author, author_id, updated_at FROM github_comments WHERE comment_id = ?1",
        [comment.id],
        |row| Ok((row.get(0)?, row.get(1)?, row.get(2)?, row.get(3)?)),
    )?;
    if stored.as_ref() == Some(&(body.clone(), author.clone(), author_id, comment.updated_at.clone())) {
        return Ok(false);
    }
    connection.execute(
        "INSERT INTO github_comments (comment_id, task_id, author, author_id, body, created_at, updated_at)
         VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7)
         ON CONFLICT(comment_id) DO UPDATE SET author = excluded.author, author_id = excluded.author_id,
                                               body = excluded.body, updated_at = excluded.updated_at",
        params![comment.id, task_id, author, author_id, body, comment.created_at, comment.updated_at],
    )?;
    Ok(true)
}

/// Set an issue's count of comments to the comments the library holds.
fn count_comments(connection: &Connection, task_id: &str) -> Result<()> {
    connection.execute(
        "UPDATE github_issues SET comment_count = (SELECT COUNT(*) FROM github_comments WHERE task_id = ?1)
         WHERE task_id = ?1",
        [task_id],
    )?;
    Ok(())
}

/// One page of an issue's comments, oldest first. A comment the library
/// holds that GitHub no longer lists, among those the page covers, is gone.
fn apply_comments(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    (after, page): (i64, u32),
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Ok((tie, repo)) = subject(connection, task_id) else { return Ok(done(false)) };
    match answer.status {
        200 => {}
        404 | 410 => return Ok(look_closer(&tie, &repo, false)),
        _ => return Ok(refusal(answer, Some(task_id))),
    }
    let Ok(comments) = serde_json::from_str::<Vec<wire::Comment>>(&answer.body) else {
        return Ok(unreadable(Some(task_id)));
    };
    let mut changed = false;
    for comment in &comments {
        changed |= write_comment(connection, task_id, comment)?;
    }
    let full = comments.len() >= PAGE;
    let last = comments.iter().map(|comment| comment.id).max();
    // This page covers the comments after the last page's, up to its own
    // last. The last page covers every comment from there on.
    let upto = if full { last.unwrap_or(after) } else { i64::MAX };
    let held: Vec<i64> = {
        let mut statement = connection
            .prepare("SELECT comment_id FROM github_comments WHERE task_id = ?1 AND comment_id > ?2 AND comment_id <= ?3")?;
        statement.query_map(params![task_id, after, upto], |row| row.get(0))?.collect::<rusqlite::Result<_>>()?
    };
    for id in held.into_iter().filter(|id| comments.iter().all(|comment| comment.id != *id)) {
        connection.execute("DELETE FROM github_comments WHERE comment_id = ?1", [id])?;
        changed = true;
    }
    let next = full.then(|| comments_request(&tie, &repo, upto, page + 1));
    if next.is_none() {
        let before = tie.comment_count;
        count_comments(connection, task_id)?;
        let now: i64 = connection.query_row(
            "SELECT comment_count FROM github_issues WHERE task_id = ?1",
            [task_id],
            |row| row.get(0),
        )?;
        changed |= now != before;
    }
    if changed {
        changes.board(&require_board_id(connection)?);
    }
    Ok(GithubOutcome { next, task_id: Some(task_id.to_string()), ..done(true) })
}

fn apply_comment_added(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Ok((tie, repo)) = subject(connection, task_id) else { return Ok(done(false)) };
    match answer.status {
        200 | 201 => {}
        404 | 410 => return Ok(look_closer(&tie, &repo, false)),
        _ => return Ok(refusal(answer, Some(task_id))),
    }
    let Ok(comment) = serde_json::from_str::<wire::Comment>(&answer.body) else {
        return Ok(unreadable(Some(task_id)));
    };
    write_comment(connection, task_id, &comment)?;
    count_comments(connection, task_id)?;
    changes.board(&require_board_id(connection)?);
    Ok(GithubOutcome { task_id: Some(task_id.to_string()), ..done(true) })
}

/// The task a comment is on, if the library holds the comment.
fn comment_task(connection: &Connection, comment_id: i64) -> Result<Option<String>> {
    query_optional(connection, "SELECT task_id FROM github_comments WHERE comment_id = ?1", [comment_id], |row| {
        row.get(0)
    })
}

fn forget_comment(connection: &Connection, changes: &mut Changes, comment_id: i64, task_id: &str) -> Result<()> {
    connection.execute("DELETE FROM github_comments WHERE comment_id = ?1", [comment_id])?;
    count_comments(connection, task_id)?;
    changes.board(&require_board_id(connection)?);
    Ok(())
}

fn apply_comment_edited(
    connection: &Connection,
    changes: &mut Changes,
    comment_id: i64,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Some(task_id) = comment_task(connection, comment_id)? else { return Ok(done(false)) };
    match answer.status {
        200 => {}
        404 | 410 => {
            forget_comment(connection, changes, comment_id, &task_id)?;
            return Ok(GithubOutcome {
                message: Some("That comment is no longer on GitHub.".to_string()),
                task_id: Some(task_id),
                ..done(false)
            });
        }
        _ => return Ok(refusal(answer, Some(&task_id))),
    }
    let Ok(comment) = serde_json::from_str::<wire::Comment>(&answer.body) else {
        return Ok(unreadable(Some(&task_id)));
    };
    if comment.id == comment_id && write_comment(connection, &task_id, &comment)? {
        changes.board(&require_board_id(connection)?);
    }
    Ok(GithubOutcome { task_id: Some(task_id), ..done(true) })
}

fn apply_comment_deleted(
    connection: &Connection,
    changes: &mut Changes,
    comment_id: i64,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Some(task_id) = comment_task(connection, comment_id)? else { return Ok(done(true)) };
    match answer.status {
        // Deleted now, or deleted already: either way it is gone.
        200 | 204 | 404 | 410 => {
            forget_comment(connection, changes, comment_id, &task_id)?;
            Ok(GithubOutcome { task_id: Some(task_id), ..done(true) })
        }
        _ => Ok(refusal(answer, Some(&task_id))),
    }
}

/// The answer to an issue filed from the board: the issue GitHub made.
fn apply_new_issue(
    connection: &Connection,
    changes: &mut Changes,
    repo_id: i64,
    to: GithubColumn,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    if !matches!(answer.status, 200 | 201) {
        return Ok(refusal(answer, None));
    }
    let Ok(issue) = serde_json::from_str::<wire::Issue>(&answer.body) else { return Ok(unreadable(None)) };
    let board = require_board_id(connection)?;
    let repo = require_repo(connection, repo_id)?;
    let applied = apply_issue(connection, changes, &board, &repo, &issue, Placement::Chosen { to, before: None })?;
    // It was filed either way. If GitHub did not take the status, the card
    // is where GitHub has the issue, and the person is told.
    let message = (!applied.honoured)
        .then(|| format!("GitHub filed #{} without the status {}.", issue.number, to.name()));
    Ok(GithubOutcome { message, task_id: Some(applied.task_id), ..done(true) })
}

/// The issue itself, asked for because GitHub could not find it.
fn apply_check(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    quiet: bool,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Ok((tie, repo)) = subject(connection, task_id) else { return Ok(done(false)) };
    match answer.status {
        200 => {}
        // Not there. Unless the whole repository is out of sight, which is
        // another thing: the repository is asked for next.
        404 | 410 => {
            let check = request("GET", repo_path(&repo), None, Purpose::CheckRepo { task: task_id.to_string() });
            return Ok(GithubOutcome { next: Some(check), task_id: Some(task_id.to_string()), ..done(false) });
        }
        _ => return Ok(refusal(answer, Some(task_id))),
    }
    let Ok(issue) = serde_json::from_str::<wire::Issue>(&answer.body) else {
        return Ok(unreadable(Some(task_id)));
    };
    // The number now leads to another issue: this one moved away.
    if issue.id != tie.issue_id {
        return mark_gone(connection, changes, &tie);
    }
    let board = require_board_id(connection)?;
    apply_issue(connection, changes, &board, &repo, &issue, Placement::ByGithub)?;
    let message = (!quiet).then(|| format!("GitHub could not find #{} a moment ago, and has it now. Try again.", tie.number));
    Ok(GithubOutcome { message, task_id: Some(task_id.to_string()), ..done(quiet) })
}

/// The repository of an issue GitHub cannot find. If it is there, the
/// issue has gone. If it is not, Heracles has lost sight of all of it.
fn apply_check_repo(
    connection: &Connection,
    changes: &mut Changes,
    task_id: &str,
    answer: &GithubAnswer,
) -> Result<GithubOutcome> {
    let Ok((tie, repo)) = subject(connection, task_id) else { return Ok(done(false)) };
    match answer.status {
        200 => mark_gone(connection, changes, &tie),
        403 | 404 | 410 | 451 => {
            connection
                .execute("UPDATE github_repos SET visible = 0, updated_at = ?2 WHERE id = ?1", params![repo.id, now()])?;
            changes.board(&require_board_id(connection)?);
            Ok(GithubOutcome {
                message: Some(format!(
                    "GitHub no longer shows {}/{} to Heracles. Its cards are kept.",
                    repo.owner, repo.name
                )),
                task_id: Some(task_id.to_string()),
                ..done(false)
            })
        }
        _ => Ok(refusal(answer, Some(task_id))),
    }
}

fn some_words(text: &str, otherwise: &str) -> Result<String> {
    let text = text.trim();
    if text.is_empty() { Err(CoreError::invalid(otherwise)) } else { Ok(text.to_string()) }
}

#[uniffi::export]
impl Store {
    /// Move a card to a column, in front of another card or at the end.
    ///
    /// Where the move is only Heracles' own it is done at once: within a
    /// column, or between New and Backlog for an issue GitHub has at
    /// Backlog. Otherwise GitHub has to be asked, the card stays where it
    /// is, and the answer, applied, moves it. A move to Duplicate needs the
    /// card of the issue it duplicates, from the same repository.
    pub fn github_move(
        &self,
        task_id: &str,
        to: GithubColumn,
        before_id: Option<String>,
        duplicate_of: Option<String>,
    ) -> Result<GithubMove> {
        self.write(|tx, changes| {
            let (tie, repo) = live_subject(tx, task_id)?;
            let Some(ask) = ask_for_move(to, tie.standing()) else {
                let board = require_board_id(tx)?;
                let column = column_for(tx, &board, to)?;
                place(tx, task_id, &column, before_id.as_deref().map_or(Spot::End, Spot::Before))?;
                changes.board(&board);
                return Ok(GithubMove::Moved);
            };
            let mut body = serde_json::json!({ "status": ask.status, "state": ask.state });
            if let Some(reason) = ask.state_reason {
                body["state_reason"] = reason.into();
            }
            if to == GithubColumn::Duplicate {
                let which = "a duplicate is a duplicate of another issue in the same repository: choose which";
                let other = duplicate_of.as_deref().filter(|other| *other != task_id);
                let original = other.and_then(|other| live_subject(tx, other).ok()).map(|(tie, _)| tie);
                match original {
                    Some(original) if original.repo_id == tie.repo_id => {
                        // GitHub's id for the issue, which is not its number.
                        body["duplicate_issue_id"] = original.issue_id.into();
                    }
                    _ => return Err(CoreError::invalid(which)),
                }
            }
            let purpose = Purpose::Move { task: task_id.to_string(), to: to.stored().to_string(), before: before_id };
            Ok(GithubMove::Ask { request: request("PATCH", issue_path(&repo, tie.number), Some(body), purpose) })
        })
    }

    /// Ask GitHub to change an issue's title, and nothing else of it.
    pub fn github_edit_title(&self, task_id: &str, title: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let (tie, repo) = live_subject(connection, task_id)?;
            let title = some_words(title, "an issue has to have a title")?;
            let purpose = Purpose::Title { task: task_id.to_string() };
            Ok(request("PATCH", issue_path(&repo, tie.number), Some(serde_json::json!({ "title": title })), purpose))
        })
    }

    /// Keep a description that is being written, or let go of it with
    /// `None`. It stays in the library, and goes to GitHub only when it is
    /// sent. Text equal to the description as GitHub has it is no draft.
    pub fn github_set_draft(&self, task_id: &str, text: Option<String>) -> Result<GithubCard> {
        self.write(|tx, changes| {
            let (tie, _) = subject(tx, task_id)?;
            let had: Option<String> =
                tx.query_row("SELECT body_draft FROM github_issues WHERE task_id = ?1", [task_id], |row| row.get(0))?;
            let draft = text.filter(|text| *text != tie.body);
            if draft != had {
                match &draft {
                    // The description as it was when the writing began, to
                    // tell later whether it changed on GitHub meanwhile.
                    Some(draft) => tx.execute(
                        "UPDATE github_issues SET body_draft = ?2, body_draft_base = COALESCE(body_draft_base, body)
                         WHERE task_id = ?1",
                        params![task_id, draft],
                    )?,
                    None => tx.execute(
                        "UPDATE github_issues SET body_draft = NULL, body_draft_base = NULL WHERE task_id = ?1",
                        [task_id],
                    )?,
                };
                changes.board(&require_board_id(tx)?);
            }
            find_card(tx, task_id)?.ok_or_else(|| CoreError::not_found("task", task_id))
        })
    }

    /// Ask GitHub to take the draft as the issue's description.
    pub fn github_send_description(&self, task_id: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let (tie, repo) = live_subject(connection, task_id)?;
            let draft: Option<String> = connection.query_row(
                "SELECT body_draft FROM github_issues WHERE task_id = ?1",
                [task_id],
                |row| row.get(0),
            )?;
            let draft = draft.ok_or_else(|| CoreError::invalid("there is no draft of the description to send"))?;
            let purpose = Purpose::Body { task: task_id.to_string() };
            Ok(request("PATCH", issue_path(&repo, tie.number), Some(serde_json::json!({ "body": draft })), purpose))
        })
    }

    /// Ask GitHub to add one label to an issue. Only that label is named,
    /// so a label changed on GitHub meanwhile is left alone.
    pub fn github_add_label(&self, task_id: &str, name: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let (tie, repo) = live_subject(connection, task_id)?;
            let name = some_words(name, "a label has a name")?;
            let path = format!("{}/labels", issue_path(&repo, tie.number));
            let purpose = Purpose::Labels { task: task_id.to_string() };
            Ok(request("POST", path, Some(serde_json::json!({ "labels": [name] })), purpose))
        })
    }

    /// Ask GitHub to take one label off an issue.
    pub fn github_remove_label(&self, task_id: &str, name: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let (tie, repo) = live_subject(connection, task_id)?;
            let path = format!("{}/labels/{}", issue_path(&repo, tie.number), segment(name));
            Ok(request("DELETE", path, None, Purpose::Labels { task: task_id.to_string() }))
        })
    }

    /// Ask GitHub which labels a repository has, to choose from. The names
    /// are read from the answer with `github_label_names`.
    pub fn github_repo_labels(&self, repo_id: i64) -> Result<GithubRequest> {
        self.read(|connection| {
            let repo = require_repo(connection, repo_id)?;
            let path = format!("{}/labels?per_page={PAGE}", repo_path(&repo));
            Ok(request("GET", path, None, Purpose::RepoLabels { repo: repo_id }))
        })
    }

    /// Ask GitHub for an issue's comments. A full page leads to the next.
    pub fn github_load_comments(&self, task_id: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let (tie, repo) = live_subject(connection, task_id)?;
            Ok(comments_request(&tie, &repo, 0, 1))
        })
    }

    /// Ask GitHub to post a comment on an issue.
    pub fn github_add_comment(&self, task_id: &str, body: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let (tie, repo) = live_subject(connection, task_id)?;
            let body = some_words(body, "there is nothing in the comment")?;
            let path = format!("{}/comments", issue_path(&repo, tie.number));
            let purpose = Purpose::CommentAdd { task: task_id.to_string() };
            Ok(request("POST", path, Some(serde_json::json!({ "body": body })), purpose))
        })
    }

    /// Ask GitHub to change a comment, by GitHub's id for it.
    pub fn github_edit_comment(&self, comment_id: i64, body: &str) -> Result<GithubRequest> {
        self.read(|connection| {
            let task = comment_task(connection, comment_id)?
                .ok_or_else(|| CoreError::not_found("comment", &comment_id.to_string()))?;
            let (_, repo) = live_subject(connection, &task)?;
            let body = some_words(body, "there is nothing in the comment")?;
            let path = format!("{}/issues/comments/{comment_id}", repo_path(&repo));
            Ok(request("PATCH", path, Some(serde_json::json!({ "body": body })), Purpose::CommentEdit { comment: comment_id }))
        })
    }

    /// Ask GitHub to delete a comment.
    pub fn github_delete_comment(&self, comment_id: i64) -> Result<GithubRequest> {
        self.read(|connection| {
            let task = comment_task(connection, comment_id)?
                .ok_or_else(|| CoreError::not_found("comment", &comment_id.to_string()))?;
            let (_, repo) = live_subject(connection, &task)?;
            let path = format!("{}/issues/comments/{comment_id}", repo_path(&repo));
            Ok(request("DELETE", path, None, Purpose::CommentDelete { comment: comment_id }))
        })
    }

    /// Ask GitHub to file an issue, from one of the board's open columns.
    /// GitHub starts an issue at Backlog by itself. A column further on
    /// asks for its status. The card is made from the answer.
    pub fn github_new_issue(&self, repo_id: i64, title: &str, column: GithubColumn) -> Result<GithubRequest> {
        self.read(|connection| {
            let repo = require_repo(connection, repo_id)?;
            if !repo.visible {
                return Err(CoreError::invalid(format!("Heracles cannot see {}/{} on GitHub", repo.owner, repo.name)));
            }
            if !column.is_open() {
                return Err(CoreError::invalid("an issue is filed open, in one of the open columns"));
            }
            let mut body = serde_json::json!({ "title": some_words(title, "an issue has to have a title")? });
            if !matches!(column, GithubColumn::New | GithubColumn::Backlog) {
                body["status"] = column.name().into();
            }
            let purpose = Purpose::New { repo: repo_id, to: column.stored().to_string() };
            Ok(request("POST", format!("{}/issues", repo_path(&repo)), Some(body), purpose))
        })
    }

    /// Take the card of an issue that has gone from GitHub off the board,
    /// with what was only in Heracles for it. No other card can be removed.
    pub fn github_remove_card(&self, task_id: &str) -> Result<()> {
        self.write(|tx, changes| {
            let (tie, _) = subject(tx, task_id)?;
            if !tie.gone {
                return Err(CoreError::invalid("only the card of an issue that has gone from GitHub can be removed"));
            }
            // Foreign keys remove its subtasks, its tie and its comments.
            tx.execute("DELETE FROM tasks WHERE id = ?1", [task_id])?;
            changes.board(&require_board_id(tx)?);
            Ok(())
        })
    }
}
