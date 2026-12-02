//! Where an issue's card sits, and what to ask GitHub for when a card is
//! moved. Plain functions: nothing here touches the library or a network.

/// The eight columns of the GitHub board, left to right. New is Heracles'
/// own. The other seven are GitHub's issue statuses.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, uniffi::Enum)]
pub enum GithubColumn {
    New,
    Backlog,
    Todo,
    InProgress,
    InReview,
    Done,
    NotPlanned,
    Duplicate,
}

impl GithubColumn {
    /// Left to right, as the board shows them.
    pub const ALL: [GithubColumn; 8] = [
        GithubColumn::New,
        GithubColumn::Backlog,
        GithubColumn::Todo,
        GithubColumn::InProgress,
        GithubColumn::InReview,
        GithubColumn::Done,
        GithubColumn::NotPlanned,
        GithubColumn::Duplicate,
    ];

    /// The column's heading. For the seven statuses, as GitHub writes them.
    pub fn name(self) -> &'static str {
        match self {
            GithubColumn::New => "New",
            GithubColumn::Backlog => "Backlog",
            GithubColumn::Todo => "Todo",
            GithubColumn::InProgress => "In progress",
            GithubColumn::InReview => "In review",
            GithubColumn::Done => "Done",
            GithubColumn::NotPlanned => "Not planned",
            GithubColumn::Duplicate => "Duplicate",
        }
    }

    /// The name stored in the library.
    pub(crate) fn stored(self) -> &'static str {
        match self {
            GithubColumn::New => "new",
            GithubColumn::Backlog => "backlog",
            GithubColumn::Todo => "todo",
            GithubColumn::InProgress => "in_progress",
            GithubColumn::InReview => "in_review",
            GithubColumn::Done => "done",
            GithubColumn::NotPlanned => "not_planned",
            GithubColumn::Duplicate => "duplicate",
        }
    }

    pub(crate) fn from_stored(name: &str) -> Option<GithubColumn> {
        GithubColumn::ALL.into_iter().find(|column| column.stored() == name)
    }

    /// True for the five columns whose issues are open on GitHub.
    pub fn is_open(self) -> bool {
        !matches!(self, GithubColumn::Done | GithubColumn::NotPlanned | GithubColumn::Duplicate)
    }
}

/// Where GitHub has an issue: closed, with its reason, or open, with its
/// status if it has one.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Standing {
    /// Open, with no status.
    Unset,
    Backlog,
    Todo,
    InProgress,
    InReview,
    Done,
    NotPlanned,
    Duplicate,
}

/// Read an issue's standing from what GitHub says about it.
///
/// Whether it is open or closed is decided by `state` alone. A status
/// Heracles does not know by name is placed by its category.
pub(crate) fn standing(
    state: &str,
    state_reason: Option<&str>,
    status_name: Option<&str>,
    status_category: Option<&str>,
) -> Standing {
    let by_name = status_name.and_then(named);
    let by_category = status_category.and_then(|category| match category {
        "backlog" => Some(Standing::Backlog),
        "planned" => Some(Standing::Todo),
        "started" => Some(Standing::InProgress),
        "completed" => Some(Standing::Done),
        "not_planned" => Some(Standing::NotPlanned),
        "duplicate" => Some(Standing::Duplicate),
        _ => None,
    });
    let by_status = by_name.or(by_category);

    if state == "closed" {
        // A status counts only if it is one a closed issue can have.
        by_status.filter(|standing| standing.is_closed()).unwrap_or(match state_reason {
            Some("not_planned") => Standing::NotPlanned,
            Some("duplicate") => Standing::Duplicate,
            _ => Standing::Done,
        })
    } else {
        by_status.filter(|standing| !standing.is_closed()).unwrap_or(Standing::Unset)
    }
}

/// The standing a status's name gives, for the seven GitHub has.
fn named(status_name: &str) -> Option<Standing> {
    let name = status_name.trim();
    [
        (GithubColumn::Backlog, Standing::Backlog),
        (GithubColumn::Todo, Standing::Todo),
        (GithubColumn::InProgress, Standing::InProgress),
        (GithubColumn::InReview, Standing::InReview),
        (GithubColumn::Done, Standing::Done),
        (GithubColumn::NotPlanned, Standing::NotPlanned),
        (GithubColumn::Duplicate, Standing::Duplicate),
    ]
    .into_iter()
    .find(|(column, _)| column.name().eq_ignore_ascii_case(name))
    .map(|(_, standing)| standing)
}

impl Standing {
    fn is_closed(self) -> bool {
        matches!(self, Standing::Done | Standing::NotPlanned | Standing::Duplicate)
    }
}

/// Whether a card in `column` agrees with where GitHub has its issue.
pub(crate) fn agrees(column: GithubColumn, standing: Standing) -> bool {
    match standing {
        // Without a status, which open column is the person's own choice.
        Standing::Unset => column.is_open(),
        Standing::Backlog => matches!(column, GithubColumn::New | GithubColumn::Backlog),
        Standing::Todo => column == GithubColumn::Todo,
        Standing::InProgress => column == GithubColumn::InProgress,
        Standing::InReview => column == GithubColumn::InReview,
        Standing::Done => column == GithubColumn::Done,
        Standing::NotPlanned => column == GithubColumn::NotPlanned,
        Standing::Duplicate => column == GithubColumn::Duplicate,
    }
}

/// The column a card goes to when GitHub's word leaves no choice of the
/// person's to keep: on first sight, or when its column no longer agrees.
pub(crate) fn home(standing: Standing, first_sight: bool) -> GithubColumn {
    match standing {
        // New is only where an issue is first seen.
        Standing::Unset | Standing::Backlog if first_sight => GithubColumn::New,
        Standing::Unset | Standing::Backlog => GithubColumn::Backlog,
        Standing::Todo => GithubColumn::Todo,
        Standing::InProgress => GithubColumn::InProgress,
        Standing::InReview => GithubColumn::InReview,
        Standing::Done => GithubColumn::Done,
        Standing::NotPlanned => GithubColumn::NotPlanned,
        Standing::Duplicate => GithubColumn::Duplicate,
    }
}

/// What to ask GitHub to make of an issue: a status, with the state and
/// the reason that go with it, since GitHub requires the three to agree.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) struct Ask {
    pub status: &'static str,
    pub state: &'static str,
    pub state_reason: Option<&'static str>,
}

/// What moving a card to `to` asks of GitHub, given where GitHub has the
/// issue now. `None` when the move is only Heracles' own.
pub(crate) fn ask_for_move(to: GithubColumn, standing: Standing) -> Option<Ask> {
    let open = |status| Ask { status, state: "open", state_reason: None };
    let closed = |status, reason| Ask { status, state: "closed", state_reason: Some(reason) };
    let (already, ask) = match to {
        // New is Heracles' own column: to GitHub it is Backlog, or nothing.
        GithubColumn::New => (matches!(standing, Standing::Unset | Standing::Backlog), open("Backlog")),
        GithubColumn::Backlog => (standing == Standing::Backlog, open("Backlog")),
        GithubColumn::Todo => (standing == Standing::Todo, open("Todo")),
        GithubColumn::InProgress => (standing == Standing::InProgress, open("In progress")),
        GithubColumn::InReview => (standing == Standing::InReview, open("In review")),
        GithubColumn::Done => (standing == Standing::Done, closed("Done", "completed")),
        GithubColumn::NotPlanned => (standing == Standing::NotPlanned, closed("Not planned", "not_planned")),
        GithubColumn::Duplicate => (standing == Standing::Duplicate, closed("Duplicate", "duplicate")),
    };
    (!already).then_some(ask)
}

/// True if this is one of the seven statuses the board has a column for.
pub(crate) fn has_column(status_name: &str) -> bool {
    named(status_name).is_some()
}

#[cfg(test)]
mod tests {
    use super::GithubColumn::*;
    use super::*;

    #[test]
    fn an_issue_stands_where_its_status_says() {
        let cases = [
            (("open", None, Some("Backlog"), Some("backlog")), Standing::Backlog),
            (("open", None, Some("Todo"), Some("planned")), Standing::Todo),
            (("open", None, Some("In progress"), Some("started")), Standing::InProgress),
            (("open", None, Some("In review"), Some("started")), Standing::InReview),
            (("closed", Some("completed"), Some("Done"), Some("completed")), Standing::Done),
            (("closed", Some("not_planned"), Some("Not planned"), Some("not_planned")), Standing::NotPlanned),
            (("closed", Some("duplicate"), Some("Duplicate"), Some("duplicate")), Standing::Duplicate),
        ];
        for ((state, reason, name, category), want) in cases {
            assert_eq!(standing(state, reason, name, category), want, "{state} {name:?}");
        }
    }

    #[test]
    fn without_a_status_an_issue_stands_by_its_state_and_reason() {
        assert_eq!(standing("open", None, None, None), Standing::Unset);
        // Reopened issues carry the reason "reopened" and are simply open.
        assert_eq!(standing("open", Some("reopened"), None, None), Standing::Unset);
        assert_eq!(standing("closed", Some("completed"), None, None), Standing::Done);
        assert_eq!(standing("closed", Some("not_planned"), None, None), Standing::NotPlanned);
        assert_eq!(standing("closed", Some("duplicate"), None, None), Standing::Duplicate);
    }

    #[test]
    fn an_issue_closed_with_no_reason_counts_as_completed() {
        assert_eq!(standing("closed", None, None, None), Standing::Done);
    }

    #[test]
    fn a_status_heracles_does_not_know_is_placed_by_its_category() {
        let open = [("backlog", Standing::Backlog), ("planned", Standing::Todo), ("started", Standing::InProgress)];
        for (category, want) in open {
            assert_eq!(standing("open", None, Some("Blocked"), Some(category)), want, "{category}");
        }
        let closed =
            [("completed", Standing::Done), ("not_planned", Standing::NotPlanned), ("duplicate", Standing::Duplicate)];
        for (category, want) in closed {
            assert_eq!(standing("closed", None, Some("Shelved"), Some(category)), want, "{category}");
        }
    }

    #[test]
    fn a_status_of_an_unknown_category_is_placed_by_open_and_closed() {
        assert_eq!(standing("open", None, Some("Blocked"), Some("waiting")), Standing::Unset);
        assert_eq!(standing("closed", Some("not_planned"), Some("Shelved"), Some("parked")), Standing::NotPlanned);
        assert_eq!(standing("closed", None, Some("Shelved"), Some("parked")), Standing::Done);
    }

    #[test]
    fn open_or_closed_is_the_state_whatever_the_status_says() {
        // Seen between a change of state and the status that follows it.
        assert_eq!(standing("open", None, Some("Done"), Some("completed")), Standing::Unset);
        assert_eq!(standing("closed", Some("not_planned"), Some("Todo"), Some("planned")), Standing::NotPlanned);
    }

    #[test]
    fn a_status_is_known_by_name_whatever_its_case() {
        assert_eq!(standing("open", None, Some("in PROGRESS"), Some("started")), Standing::InProgress);
        assert_eq!(standing("open", None, Some(" In review "), None), Standing::InReview);
    }

    /// The table of the design: for each standing, the columns that agree.
    #[test]
    fn a_column_agrees_with_github_exactly_as_the_table_says() {
        let table = [
            (Standing::Backlog, vec![New, Backlog]),
            (Standing::Todo, vec![Todo]),
            (Standing::InProgress, vec![InProgress]),
            (Standing::InReview, vec![InReview]),
            (Standing::Unset, vec![New, Backlog, Todo, InProgress, InReview]),
            (Standing::Done, vec![Done]),
            (Standing::NotPlanned, vec![NotPlanned]),
            (Standing::Duplicate, vec![Duplicate]),
        ];
        for (standing, agreeing) in table {
            for column in GithubColumn::ALL {
                assert_eq!(agrees(column, standing), agreeing.contains(&column), "{column:?} with {standing:?}");
            }
        }
    }

    #[test]
    fn an_issue_first_seen_lands_in_new_only_from_backlog_or_no_status() {
        let cases = [
            (Standing::Unset, New),
            (Standing::Backlog, New),
            (Standing::Todo, Todo),
            (Standing::InProgress, InProgress),
            (Standing::InReview, InReview),
            (Standing::Done, Done),
            (Standing::NotPlanned, NotPlanned),
            (Standing::Duplicate, Duplicate),
        ];
        for (standing, want) in cases {
            assert_eq!(home(standing, true), want, "{standing:?}");
        }
    }

    #[test]
    fn a_card_sent_back_goes_to_backlog_not_to_new() {
        assert_eq!(home(Standing::Unset, false), Backlog);
        assert_eq!(home(Standing::Backlog, false), Backlog);
        assert_eq!(home(Standing::InReview, false), InReview);
        assert_eq!(home(Standing::NotPlanned, false), NotPlanned);
    }

    #[test]
    fn wherever_a_card_is_sent_agrees_with_github() {
        for standing in [
            Standing::Unset,
            Standing::Backlog,
            Standing::Todo,
            Standing::InProgress,
            Standing::InReview,
            Standing::Done,
            Standing::NotPlanned,
            Standing::Duplicate,
        ] {
            for first_sight in [true, false] {
                assert!(agrees(home(standing, first_sight), standing), "{standing:?} {first_sight}");
            }
        }
    }

    const BACKLOG: Ask = Ask { status: "Backlog", state: "open", state_reason: None };

    #[test]
    fn a_move_to_new_asks_nothing_of_an_issue_that_is_new_to_github_too() {
        assert_eq!(ask_for_move(New, Standing::Unset), None);
        assert_eq!(ask_for_move(New, Standing::Backlog), None);
    }

    #[test]
    fn a_move_to_new_sets_backlog_on_an_issue_that_was_further_on_or_closed() {
        for standing in [Standing::Todo, Standing::InProgress, Standing::InReview, Standing::Done, Standing::Duplicate] {
            assert_eq!(ask_for_move(New, standing), Some(BACKLOG), "{standing:?}");
        }
    }

    #[test]
    fn a_move_to_backlog_sets_backlog_unless_it_is_backlog_already() {
        assert_eq!(ask_for_move(Backlog, Standing::Backlog), None);
        for standing in [Standing::Unset, Standing::Todo, Standing::InReview, Standing::Done, Standing::NotPlanned] {
            assert_eq!(ask_for_move(Backlog, standing), Some(BACKLOG), "{standing:?}");
        }
    }

    #[test]
    fn a_move_to_an_open_status_sets_it_and_says_open() {
        let cases = [(Todo, "Todo"), (InProgress, "In progress"), (InReview, "In review")];
        for (column, status) in cases {
            let want = Some(Ask { status, state: "open", state_reason: None });
            assert_eq!(ask_for_move(column, Standing::Unset), want);
            assert_eq!(ask_for_move(column, Standing::Backlog), want);
            // A closed issue is reopened by the same request.
            assert_eq!(ask_for_move(column, Standing::Done), want);
        }
        assert_eq!(ask_for_move(Todo, Standing::Todo), None);
        assert_eq!(ask_for_move(InReview, Standing::InReview), None);
    }

    #[test]
    fn a_move_to_a_closed_column_closes_with_that_reason() {
        let cases = [
            (Done, Ask { status: "Done", state: "closed", state_reason: Some("completed") }),
            (NotPlanned, Ask { status: "Not planned", state: "closed", state_reason: Some("not_planned") }),
            (Duplicate, Ask { status: "Duplicate", state: "closed", state_reason: Some("duplicate") }),
        ];
        for (column, want) in cases {
            assert_eq!(ask_for_move(column, Standing::InProgress), Some(want), "{column:?}");
            assert_eq!(ask_for_move(column, Standing::Unset), Some(want), "{column:?}");
        }
        // From one closed column to another: the reason changes.
        assert_eq!(
            ask_for_move(NotPlanned, Standing::Done),
            Some(Ask { status: "Not planned", state: "closed", state_reason: Some("not_planned") })
        );
        assert_eq!(ask_for_move(Done, Standing::Done), None);
    }

    #[test]
    fn the_board_has_a_column_for_githubs_seven_statuses_and_no_other() {
        for name in ["Backlog", "Todo", "In progress", "In review", "Done", "Not planned", "Duplicate", "in review"] {
            assert!(has_column(name), "{name}");
        }
        for name in ["Blocked", "New", ""] {
            assert!(!has_column(name), "{name}");
        }
    }

    #[test]
    fn a_column_is_stored_under_a_name_that_reads_back() {
        for column in GithubColumn::ALL {
            assert_eq!(GithubColumn::from_stored(column.stored()), Some(column));
        }
        assert_eq!(GithubColumn::from_stored("no freaking clue"), None);
    }
}
