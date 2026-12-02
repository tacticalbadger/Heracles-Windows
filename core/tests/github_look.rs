//! Looking at GitHub: which repositories there are, what a look at one
//! asks for, and where each issue's card lands and moves to.

mod support;

use heracles_core::{Change, ChangeObserver, CoreError, GithubAnswer, GithubColumn, GithubRequest, Store};
use std::sync::{Arc, Mutex};
use support::*;

const ISSUES: &str = "/repos/fernhill/almanac/issues";

struct Recorder(Mutex<Vec<Change>>);

impl ChangeObserver for Recorder {
    fn on_changes(&self, changes: Vec<Change>) {
        self.0.lock().unwrap().extend(changes);
    }
}

fn recording(store: &Store) -> Arc<Recorder> {
    let recorder = Arc::new(Recorder(Mutex::new(Vec::new())));
    store.subscribe(recorder.clone());
    recorder
}

fn where_is(store: &Store, number: i64) -> GithubColumn {
    column_of(store, &card(store, &ALMANAC, number).unwrap_or_else(|| panic!("no card shown for issue {number}")))
}

/// A time as GitHub writes it, `days` ago.
fn days_ago(days: i64) -> String {
    let then = time::OffsetDateTime::now_utc() - time::Duration::days(days);
    format!(
        "{:04}-{:02}-{:02}T{:02}:{:02}:{:02}Z",
        then.year(),
        u8::from(then.month()),
        then.day(),
        then.hour(),
        then.minute(),
        then.second()
    )
}

// MARK: Repositories

#[test]
fn the_repositories_github_lists_are_kept() {
    let (_dir, store) = open();
    store.open_github_board().unwrap();

    store.github_apply_repositories(vec![repos_page(&[ALMANAC, TIDEPOOL])]).unwrap();

    let repos = store.github_repos().unwrap();
    let seen: Vec<(i64, &str, &str, bool)> =
        repos.iter().map(|repo| (repo.id, repo.owner.as_str(), repo.name.as_str(), repo.visible)).collect();
    assert_eq!(seen, [(7001, "fernhill", "almanac", true), (7002, "fernhill", "tidepool", true)]);
    assert!(repos.iter().all(|repo| repo.looked_at.is_none()));
}

#[test]
fn a_listing_is_every_page_of_it() {
    let (_dir, store) = open();
    store.open_github_board().unwrap();

    store.github_apply_repositories(vec![repos_page(&[ALMANAC]), repos_page(&[TIDEPOOL])]).unwrap();

    assert_eq!(store.github_repos().unwrap().iter().filter(|repo| repo.visible).count(), 2);
}

#[test]
fn a_repository_with_issues_off_or_archived_is_left_out() {
    let (_dir, store) = open();
    store.open_github_board().unwrap();
    let no_issues = Repo { id: 7003, name: "ledger", has_issues: false, ..ALMANAC };
    let archived = Repo { id: 7004, name: "attic", archived: true, ..ALMANAC };

    store.github_apply_repositories(vec![repos_page(&[ALMANAC, no_issues, archived])]).unwrap();

    let visible: Vec<String> =
        store.github_repos().unwrap().into_iter().filter(|repo| repo.visible).map(|repo| repo.name).collect();
    assert_eq!(visible, ["almanac"]);
}

#[test]
fn a_repository_gone_from_the_listing_is_hidden_with_its_cards_and_they_come_back() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC, TIDEPOOL]);
    first_look(&store, &ALMANAC, &[Issue::open(1).titled("Leap years")], &[]);
    let task = card(&store, &ALMANAC, 1).unwrap();
    store.update_task(&task.id, heracles_core::TaskPatch { description: Some("Ask the almanac".into()), ..Default::default() }).unwrap();

    store.github_apply_repositories(vec![repos_page(&[TIDEPOOL])]).unwrap();

    assert!(store.github_cards().unwrap().is_empty());
    assert!(!store.github_repos().unwrap().iter().find(|repo| repo.id == ALMANAC.id).unwrap().visible);
    // Hidden, not deleted: what was only in Heracles is still there.
    let kept = store.list_tasks(&board.id).unwrap();
    assert_eq!(kept.len(), 1);
    assert_eq!(kept[0].description, "Ask the almanac");

    store.github_apply_repositories(vec![repos_page(&[ALMANAC, TIDEPOOL])]).unwrap();
    assert_eq!(card(&store, &ALMANAC, 1).unwrap().description, "Ask the almanac");
}

#[test]
fn a_renamed_repository_is_the_same_repository() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);
    let renamed = Repo { owner: "fernhill-press", name: "yearbook", ..ALMANAC };

    store.github_apply_repositories(vec![repos_page(&[renamed])]).unwrap();

    let repos = store.github_repos().unwrap();
    assert_eq!(repos.len(), 1);
    assert_eq!((repos[0].owner.as_str(), repos[0].name.as_str()), ("fernhill-press", "yearbook"));
    let tie = store.github_cards().unwrap().remove(0);
    assert_eq!(tie.url, "https://github.com/fernhill-press/yearbook/issues/1");
    // And the next look goes to where the repository is now.
    assert!(store.github_look(ALMANAC.id).unwrap().path.starts_with("/repos/fernhill-press/yearbook/issues?"));
}

#[test]
fn repositories_are_listed_for_a_board_that_exists() {
    let (_dir, store) = open();
    let result = store.github_apply_repositories(vec![repos_page(&[ALMANAC])]);
    assert!(matches!(result, Err(CoreError::Invalid(_))), "{result:?}");
}

#[test]
fn a_listing_that_cannot_be_read_changes_nothing() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);

    let result = store.github_apply_repositories(vec!["<html>Bad gateway</html>".to_string()]);

    assert!(result.is_err());
    assert!(store.github_repos().unwrap()[0].visible);
}

// MARK: The first look

#[test]
fn the_first_look_asks_for_every_open_issue_and_then_for_30_days_of_changes() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);

    let asked = first_look(&store, &ALMANAC, &[], &[]);

    assert_eq!(asked.len(), 2);
    assert_eq!(asked[0].method, "GET");
    assert_eq!(asked[0].path, format!("{ISSUES}?state=open&sort=updated&direction=asc&per_page=100"));
    assert_eq!(asked[0].body, None);
    assert_eq!(asked[0].if_none_match, None);
    let prefix = format!("{ISSUES}?state=all&sort=updated&direction=asc&per_page=100&since=");
    let since = asked[1].path.strip_prefix(&prefix).unwrap_or_else(|| panic!("{}", asked[1].path));
    // To the day: the minute could tick over between the look and here.
    assert_eq!(since[..10], days_ago(30)[..10], "{since}");
    assert!(since.ends_with('Z') && since.len() == 20, "{since}");
    assert!(store.github_repos().unwrap()[0].looked_at.is_some());
}

#[test]
fn an_issue_first_seen_lands_in_new_or_straight_in_its_status_column() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);

    first_look(
        &store,
        &ALMANAC,
        &[
            Issue::open(1),
            Issue::open(2).status("Backlog"),
            Issue::open(3).status("Todo"),
            Issue::open(4).status("In progress"),
            Issue::open(5).status("In review"),
        ],
        &[
            Issue::open(6).status("Done").closed_at(&days_ago(1)),
            Issue::open(7).status("Not planned").closed_at(&days_ago(1)),
            Issue::open(8).status("Duplicate").closed_at(&days_ago(1)),
            Issue::open(9).closed(Some("completed")).closed_at(&days_ago(1)),
            Issue::open(10).closed(Some("not_planned")).closed_at(&days_ago(1)),
            Issue::open(11).closed(None).closed_at(&days_ago(1)),
        ],
    );

    use GithubColumn::*;
    let want = [
        (1, New),
        (2, New),
        (3, Todo),
        (4, InProgress),
        (5, InReview),
        (6, Done),
        (7, NotPlanned),
        (8, Duplicate),
        (9, Done),
        (10, NotPlanned),
        (11, Done),
    ];
    for (number, column) in want {
        assert_eq!(where_is(&store, number), column, "issue {number}");
    }
}

#[test]
fn a_card_carries_what_github_says_of_its_issue() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);

    first_look(
        &store,
        &ALMANAC,
        &[Issue::open(3)
            .titled("Leap years are off by one")
            .body(Some("February has 29 days in 2028."))
            .status("Todo")
            .labels(&["bug", "calendar"])
            .comments(4)],
        &[],
    );

    let task = card(&store, &ALMANAC, 3).unwrap();
    assert_eq!(task.title, "Leap years are off by one");
    assert_eq!(task.labels, ["bug", "calendar"]);
    assert!(!task.completed);
    assert_eq!(task.todo_list_id, board.id);
    // What is only Heracles' starts empty.
    assert_eq!((task.description.as_str(), task.priority, task.due_date), ("", 4, None));

    let tie = store.github_card(&task.id).unwrap().unwrap();
    assert_eq!(tie.repo_id, 7001);
    assert_eq!(tie.number, 3);
    assert!(tie.open);
    assert_eq!(tie.status.as_deref(), Some("Todo"));
    assert_eq!(tie.other_status, None);
    assert_eq!(tie.body, "February has 29 days in 2028.");
    assert_eq!(tie.draft, None);
    assert_eq!(tie.author, "mossback");
    assert_eq!(tie.comment_count, 4);
    assert!(!tie.gone);
    assert_eq!(tie.closed_at, None);
    assert_eq!(tie.url, "https://github.com/fernhill/almanac/issues/3");
}

#[test]
fn a_closed_issue_is_a_ticked_card() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);

    first_look(&store, &ALMANAC, &[], &[Issue::open(6).status("Not planned").closed_at(&days_ago(2))]);

    assert!(card(&store, &ALMANAC, 6).unwrap().completed);
    let tie = store.github_cards().unwrap().remove(0);
    assert!(!tie.open);
    assert_eq!(tie.status.as_deref(), Some("Not planned"));
    // GitHub's own time of closing, to the day.
    assert_eq!(tie.closed_at.as_deref().map(|when| &when[..10]), Some(&days_ago(2)[..10]));
}

#[test]
fn pull_requests_are_never_cards() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);

    first_look(&store, &ALMANAC, &[Issue::open(1), Issue::open(2).pull_request()], &[]);

    let titles: Vec<String> = store.list_tasks(&board.id).unwrap().into_iter().map(|task| task.title).collect();
    assert_eq!(titles, ["Issue 1"]);
}

#[test]
fn an_issue_with_no_description_has_an_empty_one() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);

    first_look(&store, &ALMANAC, &[Issue::open(1).body(None)], &[]);

    assert_eq!(store.github_cards().unwrap()[0].body, "");
}

#[test]
fn the_issue_made_most_recently_is_on_top_after_the_first_look() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);

    // GitHub lists by when each last changed, which is another order.
    first_look(
        &store,
        &ALMANAC,
        &[
            Issue::open(2).titled("Middle").created("2026-05-01T00:00:00Z").updated("2026-05-02T00:00:00Z"),
            Issue::open(3).titled("Newest").created("2026-09-01T00:00:00Z").updated("2026-09-02T00:00:00Z"),
            Issue::open(1).titled("Oldest").created("2026-01-01T00:00:00Z").updated("2026-09-03T00:00:00Z"),
        ],
        &[],
    );

    assert_eq!(titles_in(&store, &board, GithubColumn::New), ["Newest", "Middle", "Oldest"]);
}

fn a_hundred(updated: impl Fn(i64) -> String) -> Vec<Issue> {
    (1..=100).map(|number| Issue::open(number).updated(&updated(number))).collect()
}

#[test]
fn a_full_page_is_followed_by_asking_from_the_newest_change_seen() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    let full = a_hundred(|number| format!("2026-06-01T10:{:02}:{:02}Z", number / 60, number % 60));
    let mut answers =
        vec![page(&ALMANAC, &full), page(&ALMANAC, &[Issue::open(101).updated("2026-06-02T00:00:00Z")])].into_iter();

    let asked = follow(&store, store.github_look(ALMANAC.id).unwrap(), |_| {
        answer(200, answers.next().unwrap_or("[]".to_string()))
    });

    // The hundredth changed at 10:01:40, and the question is put again from there.
    assert_eq!(
        asked[1].path,
        format!("{ISSUES}?state=open&sort=updated&direction=asc&per_page=100&since=2026-06-01T10:01:40Z")
    );
    assert!(asked[2].path.contains("state=all"), "{}", asked[2].path);
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 101);
}

#[test]
fn a_hundred_issues_changed_in_the_same_second_are_read_page_by_page() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    let same_second = a_hundred(|_| "2026-06-01T10:00:00Z".to_string());
    let full = page(&ALMANAC, &same_second);
    let mut answers = vec![full.clone(), full.clone(), full].into_iter();

    let asked = follow(&store, store.github_look(ALMANAC.id).unwrap(), |_| {
        answer(200, answers.next().unwrap_or("[]".to_string()))
    });

    let open = format!("{ISSUES}?state=open&sort=updated&direction=asc&per_page=100");
    assert_eq!(asked[1].path, format!("{open}&since=2026-06-01T10:00:00Z"));
    // Asking from that second again would return the same hundred for ever.
    assert_eq!(asked[2].path, format!("{open}&since=2026-06-01T10:00:00Z&page=2"));
    assert_eq!(asked[3].path, format!("{open}&since=2026-06-01T10:00:00Z&page=3"));
}

#[test]
fn a_look_cut_short_starts_over() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    let first = store.github_look(ALMANAC.id).unwrap();
    // The open issues are answered, and then the app quits.
    let outcome = store.github_apply(first.clone(), answer(200, page(&ALMANAC, &[Issue::open(1)]))).unwrap();
    assert!(outcome.next.is_some());

    assert_eq!(store.github_repos().unwrap()[0].looked_at, None);
    assert_eq!(store.github_look(ALMANAC.id).unwrap().path, first.path);
    // What was read is kept all the same.
    assert_eq!(store.github_cards().unwrap().len(), 1);
}

// MARK: Later looks

/// A time later than any day these tests will be run on, so that it is the
/// newest change seen whatever the date.
const FAR_OFF: &str = "2099-01-01T00:00:00Z";

#[test]
fn a_later_look_asks_only_for_what_changed_since_the_newest_seen() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[], &[Issue::open(1).updated(FAR_OFF)]);

    let request = store.github_look(ALMANAC.id).unwrap();

    assert_eq!(request.path, format!("{ISSUES}?state=all&sort=updated&direction=asc&per_page=100&since={FAR_OFF}"));
    assert_eq!(request.method, "GET");
}

#[test]
fn a_look_that_finds_nothing_new_is_remembered_by_its_tag_and_asked_with_it() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[], &[Issue::open(1).updated(FAR_OFF)]);
    let request = store.github_look(ALMANAC.id).unwrap();
    assert_eq!(request.if_none_match, None);

    let tagged = GithubAnswer { status: 200, etag: Some("W/\"moss\"".to_string()), body: "[]".to_string() };
    store.github_apply(request.clone(), tagged).unwrap();

    let again = store.github_look(ALMANAC.id).unwrap();
    assert_eq!(again.path, request.path);
    assert_eq!(again.if_none_match.as_deref(), Some("W/\"moss\""));
    // "Nothing has changed" is an answer too, and ends the look.
    let outcome = store.github_apply(again, GithubAnswer { status: 304, etag: None, body: String::new() }).unwrap();
    assert!(outcome.accepted);
    assert!(outcome.next.is_none());
    assert_eq!(store.github_look(ALMANAC.id).unwrap().if_none_match.as_deref(), Some("W/\"moss\""));
}

#[test]
fn a_tag_is_not_kept_for_a_question_that_will_not_be_asked_again() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[], &[Issue::open(1).updated(FAR_OFF)]);
    let request = store.github_look(ALMANAC.id).unwrap();

    let changed = page(&ALMANAC, &[Issue::open(1).updated("2099-01-02T00:00:00Z")]);
    store.github_apply(request, GithubAnswer { status: 200, etag: Some("W/\"moss\"".into()), body: changed }).unwrap();

    let next = store.github_look(ALMANAC.id).unwrap();
    assert!(next.path.ends_with("&since=2099-01-02T00:00:00Z"), "{}", next.path);
    assert_eq!(next.if_none_match, None);
}

#[test]
fn a_card_stays_where_it_is_while_github_agrees() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1).status("Backlog")], &[]);
    assert_eq!(where_is(&store, 1), GithubColumn::New);

    look(&store, &ALMANAC, &[Issue::open(1).status("Backlog").titled("Reworded").updated(FAR_OFF)]);

    // Backlog on GitHub is New or Backlog here, as the person has it.
    assert_eq!(where_is(&store, 1), GithubColumn::New);
    assert_eq!(card(&store, &ALMANAC, 1).unwrap().title, "Reworded");
}

#[test]
fn a_card_moves_when_github_no_longer_agrees() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1).status("Backlog")], &[]);

    look(&store, &ALMANAC, &[Issue::open(1).status("Todo").updated("2099-01-01T00:00:00Z")]);
    assert_eq!(where_is(&store, 1), GithubColumn::Todo);

    let closed = Issue::open(1).updated("2099-01-02T00:00:00Z").status("Done").closed_at(&days_ago(0));
    look(&store, &ALMANAC, &[closed]);
    assert_eq!(where_is(&store, 1), GithubColumn::Done);
    assert!(card(&store, &ALMANAC, 1).unwrap().completed);

    // Reopened on GitHub, it is Backlog there. New is only for first sight.
    look(&store, &ALMANAC, &[Issue::open(1).status("Backlog").updated("2099-01-03T00:00:00Z")]);
    assert_eq!(where_is(&store, 1), GithubColumn::Backlog);
    assert!(!card(&store, &ALMANAC, 1).unwrap().completed);
}

#[test]
fn in_a_repository_without_statuses_closing_and_reopening_move_the_card() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);

    let closed = Issue::open(1).updated("2099-01-01T00:00:00Z").closed(Some("not_planned")).closed_at(&days_ago(0));
    look(&store, &ALMANAC, &[closed]);
    assert_eq!(where_is(&store, 1), GithubColumn::NotPlanned);

    look(&store, &ALMANAC, &[Issue::open(1).updated("2099-01-02T00:00:00Z")]);
    assert_eq!(where_is(&store, 1), GithubColumn::Backlog);
}

#[test]
fn a_card_github_moves_goes_to_the_top_of_its_new_column() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    first_look(
        &store,
        &ALMANAC,
        &[
            Issue::open(1).titled("Was in new"),
            Issue::open(2).titled("Second").status("Todo").created("2026-02-01T00:00:00Z"),
            Issue::open(3).titled("First").status("Todo").created("2026-03-01T00:00:00Z"),
        ],
        &[],
    );
    assert_eq!(titles_in(&store, &board, GithubColumn::Todo), ["First", "Second"]);

    look(&store, &ALMANAC, &[Issue::open(1).titled("Was in new").status("Todo").updated(FAR_OFF)]);

    assert_eq!(titles_in(&store, &board, GithubColumn::Todo), ["Was in new", "First", "Second"]);
}

#[test]
fn the_same_answer_twice_changes_and_announces_nothing() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1).status("Todo").labels(&["bug"])], &[]);
    let before = (store.list_tasks(&board.id).unwrap(), store.github_cards().unwrap());
    let recorder = recording(&store);

    // The same issue again, in a later look and in a listing of repositories.
    look(&store, &ALMANAC, &[Issue::open(1).status("Todo").labels(&["bug"])]);
    store.github_apply_repositories(vec![repos_page(&[ALMANAC])]).unwrap();

    assert_eq!((store.list_tasks(&board.id).unwrap(), store.github_cards().unwrap()), before);
    assert!(recorder.0.lock().unwrap().is_empty(), "{:?}", recorder.0.lock().unwrap());
}

#[test]
fn a_look_that_changes_a_card_announces_the_board() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);
    let recorder = recording(&store);

    look(&store, &ALMANAC, &[Issue::open(1).titled("Reworded").updated(FAR_OFF)]);

    assert_eq!(*recorder.0.lock().unwrap(), vec![Change::BoardChanged { todo_list_id: board.id.clone() }]);
}

#[test]
fn an_answer_older_than_what_the_library_has_is_ignored() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1).titled("As it is now").status("Todo").updated(FAR_OFF)], &[]);

    // An answer that set out before a change was made, and arrived after it.
    look(&store, &ALMANAC, &[Issue::open(1).titled("As it was").updated("2026-01-01T00:00:00Z")]);

    assert_eq!(card(&store, &ALMANAC, 1).unwrap().title, "As it is now");
    assert_eq!(where_is(&store, 1), GithubColumn::Todo);
}

#[test]
fn issues_closed_more_than_30_days_ago_are_kept_and_not_shown() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);

    first_look(
        &store,
        &ALMANAC,
        &[],
        &[
            Issue::open(1).titled("Last week").status("Done").closed_at(&days_ago(7)),
            Issue::open(2).titled("Last season").status("Done").closed_at(&days_ago(31)),
            Issue::open(3).titled("Just inside").status("Done").closed_at(&days_ago(29)),
        ],
    );

    let mut shown = titles_in(&store, &board, GithubColumn::Done);
    shown.sort();
    assert_eq!(shown, ["Just inside", "Last week"]);
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 3);
}

#[test]
fn a_status_heracles_does_not_know_is_placed_by_its_category_and_named_on_the_card() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);

    first_look(&store, &ALMANAC, &[Issue::open(1).other_status("Blocked", "started")], &[]);

    assert_eq!(where_is(&store, 1), GithubColumn::InProgress);
    let tie = store.github_cards().unwrap().remove(0);
    assert_eq!(tie.status.as_deref(), Some("Blocked"));
    assert_eq!(tie.other_status.as_deref(), Some("Blocked"));
}

#[test]
fn a_look_at_a_repository_github_no_longer_shows_hides_it() {
    let (_dir, store) = open();
    let board = board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);

    let request = store.github_look(ALMANAC.id).unwrap();
    let outcome = store.github_apply(request, answer(404, refusal("Not Found"))).unwrap();

    assert!(!outcome.accepted);
    assert!(outcome.next.is_none());
    assert!(!store.github_repos().unwrap()[0].visible);
    assert!(store.github_cards().unwrap().is_empty());
    assert_eq!(store.list_tasks(&board.id).unwrap().len(), 1);
}

#[test]
fn a_look_github_fails_to_answer_changes_nothing() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    first_look(&store, &ALMANAC, &[Issue::open(1)], &[]);
    let before = store.github_repos().unwrap();

    let request = store.github_look(ALMANAC.id).unwrap();
    let outcome = store.github_apply(request.clone(), answer(502, "<html>Bad gateway</html>")).unwrap();

    assert!(!outcome.accepted);
    assert!(outcome.next.is_none());
    assert_eq!(store.github_repos().unwrap(), before);
    assert_eq!(store.github_look(ALMANAC.id).unwrap().path, request.path);
}

#[test]
fn a_look_is_at_a_repository_the_library_knows() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    assert!(matches!(store.github_look(999), Err(CoreError::NotFound { .. })));
}

#[test]
fn an_answer_to_a_question_the_core_never_asked_is_refused() {
    let (_dir, store) = open();
    board_with(&store, &[ALMANAC]);
    let request = GithubRequest {
        method: "GET".into(),
        path: "/user".into(),
        body: None,
        if_none_match: None,
        purpose: "whatever".into(),
    };
    assert!(matches!(store.github_apply(request, answer(200, "{}")), Err(CoreError::Invalid(_))));
}
