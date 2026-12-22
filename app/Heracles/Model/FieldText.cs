namespace Heracles.Model;

/// <summary>
/// What a field showed when the caret came, so that it writes only what the
/// person changed.
///
/// A field of the library's text (a note's title, a task's title, notes and
/// location, a column's name) used to write its text back when the caret
/// left it, if that differed from what was stored. With the caret resting
/// in a field nobody typed in, a change made elsewhere meanwhile, in
/// another window or on another PC, was then undone by the stale text. So
/// a field remembers what it showed when the caret arrived, follows the
/// store while it is unchanged, and writes only when its text differs from
/// what it began with.
///
/// Whenever the store did not change under the field, what is written is
/// what "write it if it differs from the store" wrote before.
/// </summary>
internal sealed class FieldText(string stored)
{
    /// <summary>What the store holds, as the field was last told.</summary>
    private string latest = stored;

    /// <summary>
    /// What the field wrote that the store has not yet been seen to hold:
    /// a write that failed or was refused, tried again when the caret
    /// leaves, as long as the store still differs.
    /// </summary>
    private string? unconfirmed;

    /// <summary>What the field shows.</summary>
    public string Shown { get; private set; } = stored;

    /// <summary>
    /// What it showed when the caret arrived, or since it last wrote. Null
    /// with no caret in it.
    /// </summary>
    public string? Began { get; private set; }

    /// <summary>The caret arrived.</summary>
    public void Focus()
    {
        Began ??= Shown;
    }

    /// <summary>The person changed the text.</summary>
    public void Type(string text)
    {
        // Typing means the caret is there, whether or not the field has
        // been told yet.
        Focus();
        Shown = text;
    }

    /// <summary>
    /// The store changed. An untouched field follows it, caret or not. A
    /// field the person changed keeps their text.
    /// </summary>
    public void Stored(string text)
    {
        latest = text;
        if (text == unconfirmed) unconfirmed = null;
        if (Began is null)
        {
            Shown = text;
            return;
        }
        if (Shown != Began) return;
        Shown = text;
        Began = text;
    }

    /// <summary>
    /// Write while the caret stays, as Enter in a field or a pause in
    /// typing does. Returns the text to write, or null when the person
    /// changed nothing; the field then begins again from what it wrote.
    /// </summary>
    public string? Write()
    {
        if (Began is null || Shown == Began) return null;
        Began = Shown;
        unconfirmed = Shown;
        return Shown;
    }

    /// <summary>
    /// The caret left. Returns the text to write, or null when the person
    /// changed nothing. With nothing to write, the field shows what the
    /// store holds from then on.
    /// </summary>
    public string? Blur()
    {
        var hadCaret = Began is not null;
        try
        {
            if (Write() is { } written) return written;
            // What was written before and never reached the store is tried again.
            if (hadCaret && unconfirmed is not null && unconfirmed == Shown && Shown != latest) return Shown;
            Shown = latest;
            return null;
        }
        finally
        {
            Began = null;
        }
    }
}
