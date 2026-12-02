//! GitHub's answers as they come over the wire. Only what Heracles reads
//! is named here. Everything else in an answer is passed over.

use serde::Deserialize;

/// An issue, from a listing or from the answer to a change.
#[derive(Debug, Deserialize)]
pub(crate) struct Issue {
    pub id: i64,
    pub number: i64,
    #[serde(default)]
    pub title: String,
    #[serde(default)]
    pub body: Option<String>,
    pub state: String,
    #[serde(default)]
    pub state_reason: Option<String>,
    #[serde(default)]
    pub status: Option<Status>,
    #[serde(default)]
    pub labels: Vec<Label>,
    #[serde(default)]
    pub user: Option<User>,
    #[serde(default)]
    pub comments: i64,
    pub created_at: String,
    pub updated_at: String,
    #[serde(default)]
    pub closed_at: Option<String>,
    /// Present on a pull request, which GitHub lists among the issues.
    #[serde(default)]
    pub pull_request: Option<serde_json::Value>,
}

impl Issue {
    pub fn is_closed(&self) -> bool {
        self.state == "closed"
    }

    pub fn label_names(&self) -> Vec<String> {
        self.labels.iter().map(|label| label.name().to_string()).collect()
    }
}

/// An issue's status: one of GitHub's seven today, by name and category.
#[derive(Debug, Deserialize)]
pub(crate) struct Status {
    #[serde(default)]
    pub name: String,
    #[serde(default)]
    pub category: String,
}

/// A label, which GitHub writes in full and has also written as a bare name.
#[derive(Debug, Deserialize)]
#[serde(untagged)]
pub(crate) enum Label {
    Name(String),
    Full { name: String },
}

impl Label {
    pub fn name(&self) -> &str {
        match self {
            Label::Name(name) | Label::Full { name } => name,
        }
    }
}

#[derive(Debug, Deserialize)]
pub(crate) struct User {
    #[serde(default)]
    pub login: String,
    #[serde(default)]
    pub id: Option<i64>,
}

/// One page of the repositories an installation lets the sign-in reach.
#[derive(Debug, Deserialize)]
pub(crate) struct Repositories {
    pub repositories: Vec<Repository>,
}

#[derive(Debug, Deserialize)]
pub(crate) struct Repository {
    pub id: i64,
    pub name: String,
    pub owner: User,
    #[serde(default = "yes")]
    pub has_issues: bool,
    #[serde(default)]
    pub archived: bool,
    #[serde(default)]
    pub disabled: bool,
}

fn yes() -> bool {
    true
}

#[derive(Debug, Deserialize)]
pub(crate) struct Comment {
    pub id: i64,
    #[serde(default)]
    pub body: Option<String>,
    #[serde(default)]
    pub user: Option<User>,
    pub created_at: String,
    pub updated_at: String,
}

/// What GitHub says when it refuses.
#[derive(Debug, Deserialize)]
struct Refusal {
    #[serde(default)]
    message: String,
}

/// GitHub's own words from an answer that refuses, if it gave any.
pub(crate) fn refusal(body: &str) -> Option<String> {
    let refusal: Refusal = serde_json::from_str(body).ok()?;
    let message = refusal.message.trim();
    (!message.is_empty()).then(|| message.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_label_is_read_whether_written_in_full_or_as_a_name() {
        let labels: Vec<Label> = serde_json::from_str(r#"[{"id": 1, "name": "bug", "color": "d73a4a"}, "ui"]"#).unwrap();
        let names: Vec<&str> = labels.iter().map(Label::name).collect();
        assert_eq!(names, ["bug", "ui"]);
    }

    #[test]
    fn githubs_words_are_taken_from_a_refusal_and_from_nothing_else() {
        assert_eq!(
            refusal(r#"{"message": "Must have admin rights to Repository.", "documentation_url": "https://docs.github.com/rest"}"#),
            Some("Must have admin rights to Repository.".to_string())
        );
        assert_eq!(refusal("<html>Bad gateway</html>"), None);
        assert_eq!(refusal(r#"{"message": "  "}"#), None);
        assert_eq!(refusal("[]"), None);
    }
}
