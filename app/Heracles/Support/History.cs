namespace Heracles.Support;

/// <summary>
/// The steps of a document that can be undone: the document as it was
/// before each. A whiteboard and a mind map each keep theirs this way. What
/// is kept is never changed afterwards, so one kept is only a name for it.
/// </summary>
internal class History<T> where T : class
{
    public const int Limit = 100;

    private readonly List<T> past = [];
    private readonly List<T> future = [];

    public bool CanUndo => past.Count > 0;

    public bool CanRedo => future.Count > 0;

    /// <summary>
    /// Keep the document as it is, before something is done to it. What had
    /// been undone can no longer be redone.
    /// </summary>
    public void Record(T before)
    {
        past.Add(before);
        if (past.Count > Limit) past.RemoveRange(0, past.Count - Limit);
        future.Clear();
    }

    /// <summary>Throw away the last step kept: nothing came of it.</summary>
    public void ForgetLast()
    {
        if (past.Count > 0) past.RemoveAt(past.Count - 1);
    }

    /// <summary>The document as it was before the last step. Null with none to undo.</summary>
    public T? Undo(T current)
    {
        if (past.Count == 0) return null;
        var before = past[^1];
        past.RemoveAt(past.Count - 1);
        future.Add(current);
        return before;
    }

    public T? Redo(T current)
    {
        if (future.Count == 0) return null;
        var after = future[^1];
        future.RemoveAt(future.Count - 1);
        past.Add(current);
        return after;
    }

    /// <summary>
    /// Something was done that is no step of its own. What had been undone
    /// can no longer be redone.
    /// </summary>
    public void ForgetRedo() => future.Clear();

    public void Clear()
    {
        past.Clear();
        future.Clear();
    }
}
