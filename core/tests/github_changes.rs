//! Changes that go to GitHub: what each asks for, and what GitHub's answer
//! does to the library. Nothing public is recorded before the answer.

mod support;

use heracles_core::{
    CoreError, GithubCard, GithubColumn, GithubMove, GithubRequest, NewTask, Note, Store, Task, TaskPatch,
    github_label_names,
};
use serde_json::{Value, json};
use support::*;
use tempfile::TempDir;

use GithubColumn::*;

/// A board with one repository, looked at once, holding these issues.
fn board_of(issues: &[Issue]) -> (TempDir, Store, Note) {
    let (dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    let (open, closed): (Vec<Issue>, Vec<Issue>) = issues.iter().cloned().partition(|issue| issue.state == "open");
    first_look(&store, &ALMANAC, &open, &closed);
    (dir, store, board)
}

fn task(store: &Store, number: i64) -> Task {
    card(store, &ALMANAC, number).unwrap_or_else(|| panic!("no card shown for issue {number}"))
}

fn tie(store: &Store, number: i64) -> GithubCard {
    store.github_card(&task(store, number).id).unwrap().unwrap()
}

fn where_is(store: &Store, number: i64) -> GithubColumn {
    column_of(store, &task(store, number))
}

fn ask(moved: GithubMove) -> GithubRequest {
    match moved {
        GithubMove::Ask { request } => request,
        GithubMove::Moved => panic!("expected GitHub to be asked"),
    }
}

fn sent(request: &GithubRequest) -> Value {
    serde_json::from_str(request.body.as_deref().expect("the request carries a body")).unwrap()
}

fn refused<T: std::fmt::Debug>(result: Result<T, CoreError>) -> String {
    match result {
        Err(CoreError::Invalid(message)) => message,
        other => panic!("expected to be refused, got {other:?}"),
    }
}

fn move_to(store: &Store, number: i64, to: GithubColumn) -> GithubMove {
    store.github_move(&task(store, number).id, to, None, None).unwrap()
}

/// A closed issue's time of closing, so that the board shows it.
fn just_now() -> String {
    let now = time::OffsetDateTime::now_utc();
    format!(
        "{:04}-{:02}-{:02}T{:02}:{:02}:{:02}Z",
        now.year(),
        u8::from(now.month()),
        now.day(),
        now.hour(),
        now.minute(),
        now.second()
    )
}

const LATER: &str = "2099-01-01T00:00:00Z";
const ISSUE_1: &str = "/repos/fernhill/almanac/issues/1";

// MARK: Moving a card

#[test]
fn a_move_that_asks_github_nothing_is_done_at_once() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Backlog")]);
    assert_eq!(where_is(&store, 1), New);

    // Backlog on GitHub already: which of the two columns is Heracles' own.
    assert_eq!(move_to(&store, 1, Backlog), GithubMove::Moved);
    assert_eq!(where_is(&store, 1), Backlog);
    assert_eq!(move_to(&store, 1, New), GithubMove::Moved);
    assert_eq!(where_is(&store, 1), New);
}

#[test]
fn a_move_to_a_status_asks_github_and_the_card_waits_for_the_answer() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Backlog")]);

    let request = ask(move_to(&store, 1, InProgress));

    assert_eq!(request.method, "PATCH");
    assert_eq!(request.path, ISSUE_1);
    assert_eq!(sent(&request), json!({ "status": "In progress", "state": "open" }));
    assert_eq!(request.if_none_match, None);
    // Nothing is recorded on the asking.
    assert_eq!(where_is(&store, 1), New);

    let answered = Issue::open(1).status("In progress").updated(LATER).json(&ALMANAC);
    let outcome = store.github_apply(request, answer(200, answered)).unwrap();

    assert!(outcome.accepted);
    assert_eq!(outcome.message, None);
    assert_eq!(outcome.task_id, Some(task(&store, 1).id));
    assert_eq!(where_is(&store, 1), InProgress);
    assert_eq!(tie(&store, 1).status.as_deref(), Some("In progress"));
}

#[test]
fn a_move_to_a_closed_column_closes_with_its_reason() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Todo"), Issue::open(2)]);

    let done = ask(move_to(&store, 1, Done));
    assert_eq!(sent(&done), json!({ "status": "Done", "state": "closed", "state_reason": "completed" }));
    let not_planned = ask(move_to(&store, 2, NotPlanned));
    assert_eq!(
        sent(&not_planned),
        json!({ "status": "Not planned", "state": "closed", "state_reason": "not_planned" })
    );

    let closed = Issue::open(1).updated(LATER).status("Done").closed_at(&just_now());
    store.github_apply(done, answer(200, closed.json(&ALMANAC))).unwrap();
    assert_eq!(where_is(&store, 1), Done);
    assert!(task(&store, 1).completed);
}

#[test]
fn a_closed_card_moved_to_an_open_column_is_reopened() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Done").closed_at(&just_now())]);

    let request = ask(move_to(&store, 1, Backlog));
    assert_eq!(sent(&request), json!({ "status": "Backlog", "state": "open" }));

    store.github_apply(request, answer(200, Issue::open(1).status("Backlog").updated(LATER).json(&ALMANAC))).unwrap();
    assert_eq!(where_is(&store, 1), Backlog);
    assert!(!task(&store, 1).completed);
}

#[test]
fn a_duplicate_names_the_issue_it_duplicates_by_githubs_id() {
    let (_dir, store, _) = board_of(&[Issue::open(1), Issue::open(2)]);
    let original = task(&store, 1);
    let copy = task(&store, 2);

    let request = ask(store.github_move(&copy.id, Duplicate, None, Some(original.id.clone())).unwrap());

    assert_eq!(request.path, "/repos/fernhill/almanac/issues/2");
    // The other issue's id, which is not its number.
    assert_eq!(
        sent(&request),
        json!({ "status": "Duplicate", "state": "closed", "state_reason": "duplicate", "duplicate_issue_id": 900_001 })
    );
}

#[test]
fn a_duplicate_needs_another_issue_of_the_same_repository() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC, TIDEPOOL]);
    first_look(&store, &ALMANAC, &[Issue::open(1), Issue::open(2)], &[]);
    let elsewhere = Issue { id: 950_001, ..Issue::open(1) };
    first_look(&store, &TIDEPOOL, &[elsewhere], &[]);
    let copy = card(&store, &ALMANAC, 2).unwrap();
    let other_repo = card(&store, &TIDEPOOL, 1).unwrap();

    refused(store.github_move(&copy.id, Duplicate, None, None));
    refused(store.github_move(&copy.id, Duplicate, None, Some(copy.id.clone())));
    refused(store.github_move(&copy.id, Duplicate, None, Some(other_repo.id)));
    refused(store.github_move(&copy.id, Duplicate, None, Some("no such task".to_string())));
}

#[test]
fn where_github_has_no_statuses_the_open_columns_are_the_persons_own() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);

    // Heracles asks all the same: it cannot know that GitHub will pass over it.
    let request = ask(move_to(&store, 1, Todo));
    assert_eq!(sent(&request), json!({ "status": "Todo", "state": "open" }));
    // GitHub ignores a status the repository does not have, and answers
    // with the issue as it was.
    let outcome = store.github_apply(request, answer(200, Issue::open(1).json(&ALMANAC))).unwrap();

    assert!(outcome.accepted);
    assert_eq!(where_is(&store, 1), Todo);
    // And a later look, saying the same again, leaves it there.
    look(&store, &ALMANAC, &[Issue::open(1).updated(LATER)]);
    assert_eq!(where_is(&store, 1), Todo);
}

#[test]
fn when_github_keeps_an_issue_as_it_was_the_card_goes_back_and_says_so() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Backlog")]);

    let request = ask(move_to(&store, 1, Todo));
    // The repository has statuses, and this person may not set one.
    let unchanged = Issue::open(1).status("Backlog").json(&ALMANAC);
    let outcome = store.github_apply(request, answer(200, unchanged)).unwrap();

    assert!(!outcome.accepted);
    assert!(outcome.message.as_deref().is_some_and(|message| message.contains("#1")), "{:?}", outcome.message);
    assert_eq!(where_is(&store, 1), New);
}

#[test]
fn a_card_goes_where_github_says_when_neither_its_old_column_nor_the_new_agrees() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Todo")]);

    let request = ask(move_to(&store, 1, InReview));
    // Meanwhile someone closed it on GitHub.
    let closed = Issue::open(1).updated(LATER).status("Not planned").closed_at(&just_now());
    let outcome = store.github_apply(request, answer(200, closed.json(&ALMANAC))).unwrap();

    assert!(!outcome.accepted);
    assert_eq!(where_is(&store, 1), NotPlanned);
}

#[test]
fn a_refusal_leaves_the_card_where_it_was_and_gives_githubs_words() {
    let (_dir, store, _) = board_of(&[Issue::open(1).status("Backlog")]);

    let request = ask(move_to(&store, 1, Done));
    let outcome = store.github_apply(request, answer(403, refusal("Resource not accessible by integration"))).unwrap();

    assert!(!outcome.accepted);
    assert!(outcome.message.unwrap().contains("Resource not accessible by integration"));
    assert!(outcome.next.is_none());
    assert_eq!(where_is(&store, 1), New);
    assert!(!task(&store, 1).completed);
}

#[test]
fn a_card_dropped_on_another_lands_in_front_of_it_and_otherwise_at_the_end() {
    let (_dir, store, board) = board_of(&[
        Issue::open(1).titled("A").status("Todo").created("2026-03-01T00:00:00Z"),
        Issue::open(2).titled("B").status("Todo").created("2026-02-01T00:00:00Z"),
        Issue::open(3).titled("C").status("Backlog"),
        Issue::open(4).titled("D").status("Backlog"),
    ]);
    assert_eq!(titles_in(&store, &board, Todo), ["A", "B"]);
    let b = task(&store, 2);

    let onto = ask(store.github_move(&task(&store, 3).id, Todo, Some(b.id.clone()), None).unwrap());
    store.github_apply(onto, answer(200, Issue::open(3).titled("C").status("Todo").updated(LATER).json(&ALMANAC))).unwrap();
    assert_eq!(titles_in(&store, &board, Todo), ["A", "C", "B"]);

    let into = ask(move_to(&store, 4, Todo));
    store.github_apply(into, answer(200, Issue::open(4).titled("D").status("Todo").updated(LATER).json(&ALMANAC))).unwrap();
    assert_eq!(titles_in(&store, &board, Todo), ["A", "C", "B", "D"]);
}

#[test]
fn reordering_within_a_column_asks_github_nothing() {
    let (_dir, store, board) = board_of(&[
        Issue::open(1).titled("A").status("Todo").created("2026-03-01T00:00:00Z"),
        Issue::open(2).titled("B").status("Todo").created("2026-02-01T00:00:00Z"),
    ]);
    let a = task(&store, 1);

    let moved = store.github_move(&task(&store, 2).id, Todo, Some(a.id), None).unwrap();

    assert_eq!(moved, GithubMove::Moved);
    assert_eq!(titles_in(&store, &board, Todo), ["B", "A"]);
}

#[test]
fn only_an_issues_card_is_moved_this_way() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);
    let subtask = store
        .create_task(NewTask {
            todo_list_id: card.todo_list_id.clone(),
            parent_task_id: Some(card.id.clone()),
            title: Some("Look it up".into()),
            ..NewTask::default()
        })
        .unwrap();

    refused(store.github_move(&subtask.id, Todo, None, None));
    assert!(matches!(store.github_move("no such task", Todo, None, None), Err(CoreError::NotFound { .. })));
}

// MARK: The title and the description

#[test]
fn a_new_title_is_sent_as_that_one_change_and_recorded_from_the_answer() {
    let (_dir, store, _) = board_of(&[Issue::open(1).titled("Leap yaers")]);
    let card = task(&store, 1);

    let request = store.github_edit_title(&card.id, "  Leap years  ").unwrap();

    assert_eq!((request.method.as_str(), request.path.as_str()), ("PATCH", ISSUE_1));
    // The title and nothing else: no old copy of another field goes with it.
    assert_eq!(sent(&request), json!({ "title": "Leap years" }));
    assert_eq!(task(&store, 1).title, "Leap yaers");

    let outcome =
        store.github_apply(request, answer(200, Issue::open(1).titled("Leap years").updated(LATER).json(&ALMANAC))).unwrap();
    assert!(outcome.accepted);
    assert_eq!(task(&store, 1).title, "Leap years");
}

#[test]
fn a_title_github_refuses_stays_as_github_has_it() {
    let (_dir, store, _) = board_of(&[Issue::open(1).titled("As it is")]);

    let request = store.github_edit_title(&task(&store, 1).id, "As I would like").unwrap();
    let outcome = store.github_apply(request, answer(422, refusal("Validation Failed"))).unwrap();

    assert!(!outcome.accepted);
    assert!(outcome.message.unwrap().contains("Validation Failed"));
    assert_eq!(task(&store, 1).title, "As it is");
}

#[test]
fn an_issue_has_to_have_a_title() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    refused(store.github_edit_title(&task(&store, 1).id, "   "));
}

#[test]
fn a_draft_is_kept_beside_the_description_and_is_not_the_description() {
    let (_dir, store, _) = board_of(&[Issue::open(1).body(Some("As GitHub has it."))]);
    let card = task(&store, 1);

    let drafted = store.github_set_draft(&card.id, Some("As I would".into())).unwrap();

    assert_eq!(drafted.draft.as_deref(), Some("As I would"));
    assert_eq!(drafted.body, "As GitHub has it.");
    assert!(!drafted.body_changed_since_draft);
    assert_eq!(tie(&store, 1), drafted);
    // Taken back, by discarding it or by typing the description as it is.
    assert_eq!(store.github_set_draft(&card.id, None).unwrap().draft, None);
    store.github_set_draft(&card.id, Some("Something".into())).unwrap();
    assert_eq!(store.github_set_draft(&card.id, Some("As GitHub has it.".into())).unwrap().draft, None);
}

#[test]
fn sending_the_description_sends_the_draft_and_the_answer_clears_it() {
    let (_dir, store, _) = board_of(&[Issue::open(1).body(Some("Old."))]);
    let card = task(&store, 1);
    store.github_set_draft(&card.id, Some("New.".into())).unwrap();

    let request = store.github_send_description(&card.id).unwrap();

    assert_eq!((request.method.as_str(), request.path.as_str()), ("PATCH", ISSUE_1));
    assert_eq!(sent(&request), json!({ "body": "New." }));
    assert_eq!(tie(&store, 1).body, "Old.");

    store.github_apply(request, answer(200, Issue::open(1).body(Some("New.")).updated(LATER).json(&ALMANAC))).unwrap();
    let after = tie(&store, 1);
    assert_eq!((after.body.as_str(), after.draft), ("New.", None));
}

#[test]
fn what_was_typed_while_the_description_was_on_its_way_is_kept() {
    let (_dir, store, _) = board_of(&[Issue::open(1).body(Some("Old."))]);
    let card = task(&store, 1);
    store.github_set_draft(&card.id, Some("New.".into())).unwrap();
    let request = store.github_send_description(&card.id).unwrap();

    store.github_set_draft(&card.id, Some("New. And more.".into())).unwrap();
    store.github_apply(request, answer(200, Issue::open(1).body(Some("New.")).updated(LATER).json(&ALMANAC))).unwrap();

    let after = tie(&store, 1);
    assert_eq!(after.body, "New.");
    assert_eq!(after.draft.as_deref(), Some("New. And more."));
    // The description changed because Heracles changed it, not behind the draft's back.
    assert!(!after.body_changed_since_draft);
}

#[test]
fn a_description_changed_on_github_under_a_draft_is_said_and_the_draft_is_kept() {
    let (_dir, store, _) = board_of(&[Issue::open(1).body(Some("Old."))]);
    let card = task(&store, 1);
    store.github_set_draft(&card.id, Some("Mine.".into())).unwrap();

    look(&store, &ALMANAC, &[Issue::open(1).body(Some("Theirs.")).updated(LATER)]);

    let after = tie(&store, 1);
    assert_eq!(after.body, "Theirs.");
    assert_eq!(after.draft.as_deref(), Some("Mine."));
    assert!(after.body_changed_since_draft);
}

#[test]
fn if_sending_fails_the_draft_stays() {
    let (_dir, store, _) = board_of(&[Issue::open(1).body(Some("Old."))]);
    let card = task(&store, 1);
    store.github_set_draft(&card.id, Some("New.".into())).unwrap();

    let request = store.github_send_description(&card.id).unwrap();
    let outcome = store.github_apply(request, answer(403, refusal("Forbidden"))).unwrap();

    assert!(!outcome.accepted);
    let after = tie(&store, 1);
    assert_eq!((after.body.as_str(), after.draft.as_deref()), ("Old.", Some("New.")));
}

#[test]
fn there_is_nothing_to_send_without_a_draft() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    refused(store.github_send_description(&task(&store, 1).id));
}

// MARK: Labels

#[test]
fn adding_a_label_asks_for_that_label_and_takes_the_labels_github_answers_with() {
    let (_dir, store, _) = board_of(&[Issue::open(1).labels(&["calendar"])]);

    let request = store.github_add_label(&task(&store, 1).id, "bug").unwrap();

    assert_eq!((request.method.as_str(), request.path.as_str()), ("POST", "/repos/fernhill/almanac/issues/1/labels"));
    // Not the set as Heracles last saw it: that would undo a change made on GitHub since.
    assert_eq!(sent(&request), json!({ "labels": ["bug"] }));
    assert_eq!(task(&store, 1).labels, ["calendar"]);

    // GitHub answers with every label the issue now has, one of them added there meanwhile.
    let labels = json!([label("calendar"), label("help wanted"), label("bug")]);
    let outcome = store.github_apply(request, answer(200, labels)).unwrap();
    assert!(outcome.accepted);
    assert_eq!(task(&store, 1).labels, ["calendar", "help wanted", "bug"]);
}

#[test]
fn removing_a_label_names_it_in_the_address() {
    let (_dir, store, _) = board_of(&[Issue::open(1).labels(&["calendar", "needs triage"])]);

    let request = store.github_remove_label(&task(&store, 1).id, "needs triage").unwrap();

    assert_eq!(request.method, "DELETE");
    assert_eq!(request.path, "/repos/fernhill/almanac/issues/1/labels/needs%20triage");
    assert_eq!(request.body, None);

    store.github_apply(request, answer(200, json!([label("calendar")]))).unwrap();
    assert_eq!(task(&store, 1).labels, ["calendar"]);
}

#[test]
fn a_label_github_no_longer_has_on_the_issue_is_no_failure() {
    let (_dir, store, _) = board_of(&[Issue::open(1).labels(&["calendar", "stale"])]);

    let request = store.github_remove_label(&task(&store, 1).id, "stale").unwrap();
    // Someone removed it on GitHub first.
    let outcome = store.github_apply(request, answer(404, refusal("Label does not exist"))).unwrap();
    let check = outcome.next.expect("the issue is looked at");
    assert_eq!((check.method.as_str(), check.path.as_str()), ("GET", ISSUE_1));

    let now = Issue::open(1).labels(&["calendar"]).updated(LATER).json(&ALMANAC);
    let outcome = store.github_apply(check, answer(200, now)).unwrap();
    assert!(outcome.accepted);
    assert_eq!(outcome.message, None);
    assert_eq!(task(&store, 1).labels, ["calendar"]);
    assert!(!tie(&store, 1).gone);
}

#[test]
fn a_repositorys_labels_are_asked_for_and_read_by_name() {
    let (_dir, store, _) = board_of(&[]);

    let request = store.github_repo_labels(ALMANAC.id).unwrap();
    assert_eq!((request.method.as_str(), request.path.as_str()), ("GET", "/repos/fernhill/almanac/labels?per_page=100"));

    let names = github_label_names(json!([label("bug"), label("help wanted")]).to_string());
    assert_eq!(names, ["bug", "help wanted"]);
    assert!(github_label_names("<html>".to_string()).is_empty());
}

// MARK: Comments

fn two_comments() -> Value {
    json!([
        comment(&ALMANAC, 1, 41, ("mossback", 502), "It is off in 2028 too.", "2026-10-03T08:00:00Z"),
        comment(&ALMANAC, 1, 55, ("quillfeather", 503), "Fixed in the next build.", "2026-10-04T08:00:00Z"),
    ])
}

#[test]
fn an_issues_comments_are_asked_for_and_kept_oldest_first() {
    let (_dir, store, _) = board_of(&[Issue::open(1).comments(2)]);
    let card = task(&store, 1);

    let request = store.github_load_comments(&card.id).unwrap();
    assert_eq!(request.method, "GET");
    assert_eq!(request.path, "/repos/fernhill/almanac/issues/1/comments?per_page=100");

    let outcome = store.github_apply(request, answer(200, two_comments())).unwrap();
    assert!(outcome.accepted && outcome.next.is_none());
    let kept = store.github_comments(&card.id).unwrap();
    let seen: Vec<(i64, &str, Option<i64>, &str, &str)> = kept
        .iter()
        .map(|c| (c.id, c.author.as_str(), c.author_id, c.body.as_str(), c.created_at.as_str()))
        .collect();
    assert_eq!(
        seen,
        [
            (41, "mossback", Some(502), "It is off in 2028 too.", "2026-10-03T08:00:00Z"),
            (55, "quillfeather", Some(503), "Fixed in the next build.", "2026-10-04T08:00:00Z"),
        ]
    );
    assert!(kept.iter().all(|c| c.task_id == card.id));
}

#[test]
fn a_comment_deleted_or_edited_on_github_follows_at_the_next_listing() {
    let (_dir, store, _) = board_of(&[Issue::open(1).comments(2)]);
    let card = task(&store, 1);
    store.github_apply(store.github_load_comments(&card.id).unwrap(), answer(200, two_comments())).unwrap();

    let now = json!([comment(&ALMANAC, 1, 55, ("quillfeather", 503), "Fixed in 0.6.", "2026-10-04T08:00:00Z")]);
    store.github_apply(store.github_load_comments(&card.id).unwrap(), answer(200, now)).unwrap();

    let kept = store.github_comments(&card.id).unwrap();
    assert_eq!(kept.len(), 1);
    assert_eq!((kept[0].id, kept[0].body.as_str()), (55, "Fixed in 0.6."));
    assert_eq!(tie(&store, 1).comment_count, 1);
}

#[test]
fn a_full_page_of_comments_leads_to_the_next_and_loses_nothing() {
    let (_dir, store, _) = board_of(&[Issue::open(1).comments(101)]);
    let card = task(&store, 1);
    let first: Vec<Value> =
        (1..=100).map(|id| comment(&ALMANAC, 1, id, ("mossback", 502), "More.", "2026-10-03T08:00:00Z")).collect();

    let outcome = store.github_apply(store.github_load_comments(&card.id).unwrap(), answer(200, json!(first))).unwrap();
    let second = outcome.next.expect("a full page is followed by another");
    assert_eq!(second.path, "/repos/fernhill/almanac/issues/1/comments?per_page=100&page=2");

    let last = json!([comment(&ALMANAC, 1, 150, ("mossback", 502), "Last.", "2026-10-05T08:00:00Z")]);
    let outcome = store.github_apply(second, answer(200, last)).unwrap();
    assert!(outcome.next.is_none());
    assert_eq!(store.github_comments(&card.id).unwrap().len(), 101);
}

#[test]
fn adding_a_comment_posts_it_and_keeps_githubs_copy_of_it() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);

    let request = store.github_add_comment(&card.id, "Seen here as well.").unwrap();
    assert_eq!((request.method.as_str(), request.path.as_str()), ("POST", "/repos/fernhill/almanac/issues/1/comments"));
    assert_eq!(sent(&request), json!({ "body": "Seen here as well." }));
    assert!(store.github_comments(&card.id).unwrap().is_empty());

    let made = comment(&ALMANAC, 1, 77, ("quillfeather", 503), "Seen here as well.", "2026-10-06T08:00:00Z");
    let outcome = store.github_apply(request, answer(201, made)).unwrap();
    assert!(outcome.accepted);
    let kept = store.github_comments(&card.id).unwrap();
    assert_eq!((kept[0].id, kept[0].author.as_str()), (77, "quillfeather"));
    assert_eq!(tie(&store, 1).comment_count, 1);
}

#[test]
fn a_comment_is_edited_and_deleted_by_githubs_id_for_it() {
    let (_dir, store, _) = board_of(&[Issue::open(1).comments(2)]);
    let card = task(&store, 1);
    store.github_apply(store.github_load_comments(&card.id).unwrap(), answer(200, two_comments())).unwrap();

    let edit = store.github_edit_comment(55, "Fixed in 0.6.").unwrap();
    assert_eq!((edit.method.as_str(), edit.path.as_str()), ("PATCH", "/repos/fernhill/almanac/issues/comments/55"));
    assert_eq!(sent(&edit), json!({ "body": "Fixed in 0.6." }));
    let edited = comment(&ALMANAC, 1, 55, ("quillfeather", 503), "Fixed in 0.6.", "2026-10-04T08:00:00Z");
    store.github_apply(edit, answer(200, edited)).unwrap();
    assert_eq!(store.github_comments(&card.id).unwrap()[1].body, "Fixed in 0.6.");

    let delete = store.github_delete_comment(41).unwrap();
    assert_eq!((delete.method.as_str(), delete.path.as_str()), ("DELETE", "/repos/fernhill/almanac/issues/comments/41"));
    assert_eq!(delete.body, None);
    let outcome = store.github_apply(delete, answer(204, "")).unwrap();
    assert!(outcome.accepted);
    let left: Vec<i64> = store.github_comments(&card.id).unwrap().iter().map(|c| c.id).collect();
    assert_eq!(left, [55]);
    assert_eq!(tie(&store, 1).comment_count, 1);
}

#[test]
fn a_comment_github_will_not_change_is_left_as_it_is() {
    let (_dir, store, _) = board_of(&[Issue::open(1).comments(2)]);
    let card = task(&store, 1);
    store.github_apply(store.github_load_comments(&card.id).unwrap(), answer(200, two_comments())).unwrap();

    let outcome = store.github_apply(store.github_delete_comment(41).unwrap(), answer(403, refusal("Forbidden"))).unwrap();

    assert!(!outcome.accepted);
    assert_eq!(store.github_comments(&card.id).unwrap().len(), 2);
}

#[test]
fn an_empty_comment_is_not_sent_and_an_unknown_one_is_not_changed() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    refused(store.github_add_comment(&task(&store, 1).id, " \n "));
    assert!(matches!(store.github_edit_comment(999, "Words"), Err(CoreError::NotFound { .. })));
    assert!(matches!(store.github_delete_comment(999), Err(CoreError::NotFound { .. })));
}

// MARK: Filing an issue

#[test]
fn filing_an_issue_posts_its_title_and_the_status_of_the_column_it_was_typed_in() {
    let (_dir, store, _) = board_of(&[]);

    let in_review = store.github_new_issue(ALMANAC.id, "  Tide tables for 2027 ", InReview).unwrap();
    assert_eq!((in_review.method.as_str(), in_review.path.as_str()), ("POST", "/repos/fernhill/almanac/issues"));
    assert_eq!(sent(&in_review), json!({ "title": "Tide tables for 2027", "status": "In review" }));

    // GitHub starts an issue in Backlog by itself: New and Backlog ask for nothing more.
    for column in [New, Backlog] {
        let request = store.github_new_issue(ALMANAC.id, "Tide tables", column).unwrap();
        assert_eq!(sent(&request), json!({ "title": "Tide tables" }), "{column:?}");
    }
}

#[test]
fn an_issue_is_filed_with_a_title_in_an_open_column_of_a_repository_that_shows() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC, Repo { id: 7003, name: "attic", archived: true, ..ALMANAC }]);

    refused(store.github_new_issue(ALMANAC.id, "   ", New));
    refused(store.github_new_issue(ALMANAC.id, "Closed before it began", Done));
    refused(store.github_new_issue(7003, "In the attic", New));
    assert!(matches!(store.github_new_issue(999, "Nowhere", New), Err(CoreError::NotFound { .. })));
}

#[test]
fn the_card_appears_when_github_answers_in_the_column_it_was_filed_from() {
    let (_dir, store, board) = board_of(&[Issue::open(1).titled("Already here").status("Todo")]);

    let request = store.github_new_issue(ALMANAC.id, "Tide tables", Todo).unwrap();
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 1);
    let filed = Issue::open(2).titled("Tide tables").status("Todo").updated(LATER);
    let outcome = store.github_apply(request, answer(201, filed.json(&ALMANAC))).unwrap();

    assert!(outcome.accepted);
    let made = task(&store, 2);
    assert_eq!(outcome.task_id, Some(made.id));
    // At the foot of the column, by the field it was typed in.
    assert_eq!(titles_in(&store, &board, Todo), ["Already here", "Tide tables"]);
}

#[test]
fn an_issue_filed_from_new_is_backlog_on_github_and_stays_in_new() {
    let (_dir, store, _) = board_of(&[]);

    let request = store.github_new_issue(ALMANAC.id, "Tide tables", New).unwrap();
    store.github_apply(request, answer(201, Issue::open(2).status("Backlog").json(&ALMANAC))).unwrap();

    assert_eq!(where_is(&store, 2), New);
}

#[test]
fn an_issue_github_files_without_the_status_asked_for_lands_where_github_has_it() {
    let (_dir, store, _) = board_of(&[]);

    let request = store.github_new_issue(ALMANAC.id, "Tide tables", InReview).unwrap();
    let outcome = store.github_apply(request, answer(201, Issue::open(2).status("Backlog").json(&ALMANAC))).unwrap();

    // It was filed, so it is not a failure, and the person is told.
    assert!(outcome.accepted);
    assert!(outcome.message.is_some());
    assert_eq!(where_is(&store, 2), New);
}

#[test]
fn an_issue_github_refuses_makes_no_card() {
    let (_dir, store, board) = board_of(&[]);

    let request = store.github_new_issue(ALMANAC.id, "Tide tables", New).unwrap();
    let outcome = store.github_apply(request, answer(410, refusal("Issues are disabled for this repo"))).unwrap();

    assert!(!outcome.accepted);
    assert!(outcome.message.unwrap().contains("Issues are disabled for this repo"));
    assert_eq!(outcome.task_id, None);
    assert!(store.list_tasks(&board.id).unwrap().is_empty());
}

// MARK: An issue that has gone

/// A change to an issue is answered "not found", and the two closer looks
/// that follow are answered as given.
fn after_not_found(store: &Store, issue: (u16, String), repository: (u16, String)) -> Option<String> {
    let request = store.github_edit_title(&task(store, 1).id, "Reworded").unwrap();
    let outcome = store.github_apply(request, answer(404, refusal("Not Found"))).unwrap();
    assert!(!outcome.accepted);
    let check = outcome.next.expect("the issue is looked at");
    assert_eq!((check.method.as_str(), check.path.as_str()), ("GET", ISSUE_1));

    let outcome = store.github_apply(check, answer(issue.0, issue.1)).unwrap();
    let Some(check_repository) = outcome.next else { return outcome.message };
    assert_eq!((check_repository.method.as_str(), check_repository.path.as_str()), ("GET", "/repos/fernhill/almanac"));
    let outcome = store.github_apply(check_repository, answer(repository.0, repository.1)).unwrap();
    assert!(outcome.next.is_none());
    outcome.message
}

#[test]
fn an_issue_deleted_on_github_keeps_its_card_marked_as_gone() {
    let (_dir, store, board) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);
    store.update_task(&card.id, TaskPatch { description: Some("Ask the almanac".into()), ..Default::default() }).unwrap();

    let message = after_not_found(&store, (404, refusal("Not Found")), (200, ALMANAC.json().to_string()));

    assert!(message.is_some_and(|message| message.contains("#1")));
    let after = tie(&store, 1);
    assert!(after.gone);
    // Still on the board, with what was only in Heracles.
    assert_eq!(store.github_cards().unwrap().len(), 1);
    assert_eq!(task(&store, 1).description, "Ask the almanac");
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 1);
}

#[test]
fn if_the_repository_cannot_be_seen_either_its_cards_are_hidden_and_none_is_marked() {
    let (_dir, store, board) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);

    let message = after_not_found(&store, (404, refusal("Not Found")), (404, refusal("Not Found")));

    assert!(message.is_some());
    assert!(!store.github_repos().unwrap()[0].visible);
    assert!(store.github_cards().unwrap().is_empty());
    assert!(!store.github_card(&card.id).unwrap().unwrap().gone);
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 1);
}

#[test]
fn an_issue_that_is_there_after_all_is_not_marked() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);

    let message = after_not_found(&store, (200, Issue::open(1).json(&ALMANAC).to_string()), (500, String::new()));

    assert!(message.is_some());
    assert!(!tie(&store, 1).gone);
}

#[test]
fn a_number_that_now_leads_to_another_issue_means_this_one_moved_away() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    let elsewhere = Issue { id: 123_456, ..Issue::open(1) };

    after_not_found(&store, (200, elsewhere.json(&ALMANAC).to_string()), (500, String::new()));

    assert!(tie(&store, 1).gone);
    // And the other issue did not become a card by the back door.
    assert_eq!(store.github_cards().unwrap().len(), 1);
}

fn gone_card() -> (TempDir, Store, Note, Task) {
    let (dir, store, board) = board_of(&[Issue::open(1), Issue::open(2)]);
    after_not_found(&store, (404, refusal("Not Found")), (200, ALMANAC.json().to_string()));
    let card = task(&store, 1);
    (dir, store, board, card)
}

#[test]
fn a_card_whose_issue_has_gone_takes_no_public_change() {
    let (_dir, store, _, card) = gone_card();

    refused(store.github_move(&card.id, Todo, None, None));
    refused(store.github_edit_title(&card.id, "Reworded"));
    store.github_set_draft(&card.id, Some("A draft".into())).unwrap();
    refused(store.github_send_description(&card.id));
    refused(store.github_add_label(&card.id, "bug"));
    refused(store.github_remove_label(&card.id, "bug"));
    refused(store.github_add_comment(&card.id, "Hello?"));
    refused(store.github_move(&task(&store, 2).id, Duplicate, None, Some(card.id.clone())));
    // What is only Heracles' is still the person's to change.
    store.update_task(&card.id, TaskPatch { priority: Some(1), ..Default::default() }).unwrap();
}

#[test]
fn only_a_card_whose_issue_has_gone_can_be_removed() {
    let (_dir, store, board, card) = gone_card();
    let other = task(&store, 2);
    store
        .create_task(NewTask {
            todo_list_id: board.id.clone(),
            parent_task_id: Some(card.id.clone()),
            title: Some("A subtask".into()),
            ..NewTask::default()
        })
        .unwrap();

    refused(store.github_remove_card(&other.id));
    store.github_remove_card(&card.id).unwrap();

    let left: Vec<String> = store.list_tasks(&board.id).unwrap().into_iter().map(|task| task.id).collect();
    assert_eq!(left, [other.id]);
}

#[test]
fn seen_again_an_issue_is_no_longer_gone() {
    let (_dir, store, _, _) = gone_card();

    look(&store, &ALMANAC, &[Issue::open(1).updated(LATER)]);

    assert!(!tie(&store, 1).gone);
}

// MARK: What the to-do calls will and will not do to an issue's card

#[test]
fn what_is_public_on_a_card_is_not_changed_behind_githubs_back() {
    let (_dir, store, _) = board_of(&[Issue::open(1).titled("As GitHub has it").labels(&["bug"])]);
    let card = task(&store, 1);

    refused(store.update_task(&card.id, TaskPatch { title: Some("Mine".into()), ..Default::default() }));
    refused(store.update_task(&card.id, TaskPatch { labels: Some(vec![]), ..Default::default() }));
    refused(store.update_task(&card.id, TaskPatch { completed: Some(true), ..Default::default() }));
    // Refused whole: a private field in the same change does not go through either.
    refused(store.update_task(&card.id, TaskPatch { title: Some("Mine".into()), priority: Some(1), ..Default::default() }));

    let after = task(&store, 1);
    assert_eq!((after.title.as_str(), after.labels.as_slice(), after.completed, after.priority), ("As GitHub has it", &["bug".to_string()][..], false, 4));
}

#[test]
fn what_is_only_in_heracles_is_changed_as_on_any_task() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);

    let after = store
        .update_task(
            &card.id,
            TaskPatch {
                description: Some("Ask the almanac".into()),
                priority: Some(2),
                due_date: Some(Some("2026-12-01T09:00:00.000Z".into())),
                deadline: Some(Some("2026-12-05T17:00:00.000Z".into())),
                reminders: Some(vec!["2026-11-30T08:00:00.000Z".into()]),
                location: Some(Some("Harbour".into())),
                ..Default::default()
            },
        )
        .unwrap();

    assert_eq!(after.description, "Ask the almanac");
    assert_eq!((after.priority, after.location.as_deref()), (2, Some("Harbour")));
    assert_eq!(after.reminders, ["2026-11-30T08:00:00.000Z"]);
    // The description on GitHub is another thing, and was not touched.
    assert_eq!(tie(&store, 1).body, "What issue 1 is about.");
}

#[test]
fn a_card_is_not_moved_between_columns_or_deleted_by_the_to_do_calls() {
    let (_dir, store, board) = board_of(&[
        Issue::open(1).titled("A").created("2026-03-01T00:00:00Z"),
        Issue::open(2).titled("B").created("2026-02-01T00:00:00Z"),
    ]);
    let (a, b) = (task(&store, 1), task(&store, 2));
    let todo = store.github_board_columns().unwrap().into_iter().find(|column| column.role == Todo).unwrap();

    refused(store.move_task(&a.id, Some(&todo.column_id), None, None));
    refused(store.move_task(&a.id, None, Some(&b.id), None));
    refused(store.delete_task(&a.id));
    assert_eq!(titles_in(&store, &board, New), ["A", "B"]);

    // Its place within its column is the person's own.
    store.move_task(&b.id, b.column_id.as_deref(), None, Some(&a.id)).unwrap();
    assert_eq!(titles_in(&store, &board, New), ["B", "A"]);
}

#[test]
fn a_cards_subtasks_are_heracles_own() {
    let (_dir, store, board) = board_of(&[Issue::open(1), Issue::open(2)]);
    let card = task(&store, 1);
    let new_subtask = |title: &str| {
        store
            .create_task(NewTask {
                todo_list_id: board.id.clone(),
                parent_task_id: Some(card.id.clone()),
                title: Some(title.into()),
                ..NewTask::default()
            })
            .unwrap()
    };
    let subtask = new_subtask("Look it up");
    let second = new_subtask("Write it down");

    // A subtask is not an issue: everything a task can have done to it, it can.
    let done = store
        .update_task(&subtask.id, TaskPatch { title: Some("Looked up".into()), completed: Some(true), labels: Some(vec!["mine".into()]), ..Default::default() })
        .unwrap();
    assert!(done.completed);
    store.create_comment(&subtask.id, "In the 1998 edition").unwrap();
    store.move_task(&second.id, None, Some(&card.id), Some(&subtask.id)).unwrap();
    assert_eq!(store.github_card(&subtask.id).unwrap(), None);

    // It stays a subtask: it cannot become a card, which would be an issue with no issue.
    let column = card.column_id.clone().unwrap();
    refused(store.move_task(&subtask.id, Some(&column), None, None));
    store.delete_task(&second.id).unwrap();
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 3);
}

#[test]
fn comments_on_an_issue_are_githubs() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);

    refused(store.create_comment(&card.id, "A note to self"));

    assert!(store.list_comments(&card.id).unwrap().is_empty());
}

#[test]
fn a_reminder_stops_when_its_issue_is_closed() {
    let (_dir, store, _) = board_of(&[Issue::open(1)]);
    let card = task(&store, 1);
    store.update_task(&card.id, TaskPatch { reminders: Some(vec!["2099-06-01T08:00:00.000Z".into()]), ..Default::default() }).unwrap();
    assert_eq!(store.list_reminders().unwrap().len(), 1);

    let closed = Issue::open(1).updated(LATER).closed(Some("not_planned")).closed_at(&just_now());
    look(&store, &ALMANAC, &[closed]);

    assert!(store.list_reminders().unwrap().is_empty());
}
