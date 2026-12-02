using System.Globalization;

namespace Heracles.GitHub;

/// <summary>
/// What the GitHub board decides about what it shows, worked out apart from
/// its views so it can be tested. The Mac's <c>GitHubBoardRules</c>.
/// </summary>
internal static class GitHubBoardRules
{
    /// <summary>The board's eight columns, left to right, and what each is called. The last three are closed.</summary>
    public static IReadOnlyList<(GithubColumn Role, string Title)> Columns { get; } =
    [
        (GithubColumn.New, "New"), (GithubColumn.Backlog, "Backlog"), (GithubColumn.Todo, "Todo"),
        (GithubColumn.InProgress, "In progress"), (GithubColumn.InReview, "In review"), (GithubColumn.Done, "Done"),
        (GithubColumn.NotPlanned, "Not planned"), (GithubColumn.Duplicate, "Duplicate"),
    ];

    /// <summary>True for the three columns an issue is closed in.</summary>
    public static bool IsClosed(GithubColumn column) => column is GithubColumn.Done or GithubColumn.NotPlanned or GithubColumn.Duplicate;

    public static string Title(GithubColumn column) => Columns.First(entry => entry.Role == column).Title;

    /// <summary>The cards a column shows, top to bottom.</summary>
    /// <param name="tasks">Every task of the board, in its stored order.</param>
    /// <param name="ties">
    /// What ties a task to its issue, for the cards the board shows. A task
    /// with none here is a subtask, or a card that is kept and not shown.
    /// </param>
    /// <param name="roles">Which of the eight each column is.</param>
    /// <param name="pending">
    /// Cards waiting on GitHub, and the column each was moved to. Such a
    /// card shows there, not where the library has it.
    /// </param>
    /// <param name="repository">The one repository chosen, or null for all.</param>
    public static IReadOnlyList<TodoTask> Cards(
        GithubColumn column, IEnumerable<TodoTask> tasks, IReadOnlyDictionary<string, GithubCard> ties,
        IReadOnlyDictionary<string, GithubColumn> roles, IReadOnlyDictionary<string, GithubColumn> pending, long? repository) =>
        [
            .. tasks.Where(task =>
            {
                if (!ties.TryGetValue(task.Id, out var tie) || (repository is not null && tie.RepoId != repository)) return false;
                GithubColumn? sits = pending.TryGetValue(task.Id, out var moved)
                    ? moved
                    : task.ColumnId is { } columnId && roles.TryGetValue(columnId, out var role) ? role : null;
                return sits == column;
            }),
        ];

    /// <summary>
    /// How a card names its issue: the number alone when one repository is
    /// chosen, with the repository's name when all are showing, and with
    /// its owner too when two repositories that show share a name.
    /// </summary>
    public static string Reference(GithubCard card, IReadOnlyList<GithubRepo> repos, long? repository)
    {
        var number = "#" + card.Number.ToString(CultureInfo.InvariantCulture);
        if (repository is not null || repos.FirstOrDefault(repo => repo.Id == card.RepoId) is not { } repo) return number;
        var sameName = repos.Count(other => other.Visible && string.Equals(other.Name, repo.Name, StringComparison.OrdinalIgnoreCase));
        return sameName > 1 ? $"{repo.Owner}/{repo.Name} {number}" : $"{repo.Name} {number}";
    }

    /// <summary>
    /// The issues a card could be a duplicate of: the other cards of its
    /// repository whose issue is still on GitHub, narrowed by what is typed,
    /// which is taken as a number or as words of the title.
    /// </summary>
    public static IReadOnlyList<TodoTask> Originals(
        string taskId, IEnumerable<TodoTask> tasks, IReadOnlyDictionary<string, GithubCard> ties, string query)
    {
        if (!ties.TryGetValue(taskId, out var own)) return [];
        var typed = query.Trim();
        long? number = long.TryParse(typed.StartsWith('#') ? typed[1..] : typed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
        return
        [
            .. tasks.Where(task =>
            {
                if (task.Id == taskId || !ties.TryGetValue(task.Id, out var tie) || tie.RepoId != own.RepoId || tie.Gone) return false;
                if (typed.Length == 0) return true;
                if (number is not null) return tie.Number == number;
                return task.Title.Contains(typed, StringComparison.CurrentCultureIgnoreCase);
            }),
        ];
    }

    /// <summary>
    /// The repository an issue typed on the board is filed in: the one
    /// chosen, or with all showing the one last filed in, if it still shows.
    /// With a single repository there is nothing to choose. Null means the
    /// person has to say.
    /// </summary>
    public static long? RepositoryToFileIn(long? chosen, long? last, IReadOnlyList<GithubRepo> repos)
    {
        if (chosen is not null) return chosen;
        var showing = repos.Where(repo => repo.Visible).ToList();
        if (showing.Count == 1) return showing[0].Id;
        return showing.FirstOrDefault(repo => repo.Id == last)?.Id;
    }

    /// <summary>How long ago GitHub was last looked at, for the line above the columns.</summary>
    public static string Updated(DateTimeOffset? lastLooked, DateTimeOffset now)
    {
        if (lastLooked is not { } looked) return "Not updated yet";
        var ago = now - looked;
        if (ago < TimeSpan.FromMinutes(1)) return "Updated just now";
        if (ago < TimeSpan.FromHours(1)) return $"Updated {(int)ago.TotalMinutes} min ago";
        if (ago < TimeSpan.FromDays(1)) return $"Updated {(int)ago.TotalHours} h ago";
        return "Updated " + looked.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture);
    }
}
