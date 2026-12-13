using System.Text;

namespace Heracles.Pdf;

/// <summary>
/// What was read from a PDF that is being imported, for the core to keep
/// with the file. The core reads no PDF: this is what the app's reader
/// found.
/// </summary>
/// <param name="Pages">
/// The text of each page, in order, a line of the page to a line. A page
/// with no text is an empty string, so that the pages keep their numbers.
/// </param>
/// <param name="Copyable">Whether the PDF lets its text be copied out of it.</param>
/// <param name="Locked">
/// True when it wants a password to open. Then there is no text: what is
/// behind the lock is not written into the library.
/// </param>
internal sealed record PdfReading(IReadOnlyList<string> Pages, bool Copyable, bool Locked)
{
    public bool Equals(PdfReading? other) =>
        other is not null && Copyable == other.Copyable && Locked == other.Locked && Pages.SequenceEqual(other.Pages);

    public override int GetHashCode() => HashCode.Combine(Copyable, Locked, Pages.Count);
}

/// <summary>Reads a PDF's text. The Mac's <c>PDFReader</c>, over this app's reader of PDFs.</summary>
internal static class PdfReader
{
    /// <summary>The most text read from one PDF. The core keeps no more.</summary>
    public const int TextLimit = 16 * 1024 * 1024;

    /// <summary>
    /// The most text taken from one page. The core keeps no more, and what
    /// is past it is not carried across to be thrown away there: a PDF of a
    /// few kilobytes can claim megabytes of text for one page.
    /// </summary>
    public const int PageLimit = 256 * 1024;

    /// <summary>
    /// The start of some text, as much as fits in so many bytes of UTF-8,
    /// never cut inside a letter.
    /// </summary>
    public static string Cut(string text, int limit)
    {
        // Three bytes at the most for each unit of a string: short enough is short enough.
        if (text.Length * 3 <= limit || Encoding.UTF8.GetByteCount(text) <= limit) return text;
        var used = 0;
        var end = 0;
        var letters = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
        {
            var letter = letters.GetTextElement();
            var bytes = Encoding.UTF8.GetByteCount(letter);
            if (used + bytes > limit) break;
            used += bytes;
            end = letters.ElementIndex + letter.Length;
        }
        return text[..end];
    }

    /// <summary>
    /// The text of the PDF at a path, or null when it cannot be opened as
    /// one. Safe to call off the thread that draws, which is where a long
    /// PDF is read.
    /// </summary>
    public static PdfReading? Read(string path, int textLimit = TextLimit, int pageLimit = PageLimit)
    {
        using var file = PdfFile.Open(path, null, out var wantsPassword);
        if (file is null) return wantsPassword ? new PdfReading([], Copyable: false, Locked: true) : null;
        var pages = new List<string>();
        var read = 0;
        for (var index = 0; index < file.PageCount && read < textLimit; index++)
        {
            var text = Cut(file.PageText(index), pageLimit);
            read += Encoding.UTF8.GetByteCount(text);
            pages.Add(text);
        }
        return new PdfReading(pages, file.AllowsCopying, Locked: false);
    }
}

/// <summary>
/// Where a reader is in a PDF: the page, and how far it is zoomed.
/// <see cref="Scale"/> is null while the pages are fitted to the pane's
/// width.
/// </summary>
internal readonly record struct PdfPlace(int PageIndex, double? Scale);

/// <summary>
/// Looking for a word in a PDF: what has been found so far, which of those
/// is showing, and which to show next. The looking itself is done off to
/// the side, a page at a time, and told to this as it goes: reading a
/// thousand pages for a word takes a second or more, which the window must
/// not wait for. No view in it, and no PDF.
///
/// The first place found, from where the reader is, is shown as soon as it
/// is found, and asking again steps through what has been found, round
/// from one end of the PDF to the other.
/// </summary>
internal sealed class PdfSearch
{
    private readonly List<PdfRun> matches = [];

    /// <summary>The word being looked for, or that was last looked for.</summary>
    public string? Word { get; private set; }

    /// <summary>A word is being looked for.</summary>
    public bool IsFinding { get; private set; }

    /// <summary>The word last looked for is nowhere in the PDF.</summary>
    public bool NotFound { get; private set; }

    /// <summary>Which of the places found is showing.</summary>
    public int? Shown { get; private set; }

    public IReadOnlyList<PdfRun> Matches => matches;

    /// <summary>Where the reader was when the search began, and which way it was asked for.</summary>
    private int from;
    private bool backwards;

    /// <summary>Begin looking for a word, from a page.</summary>
    public void Begin(string word, int fromPage, bool goingBackwards)
    {
        Forget();
        Word = word;
        from = fromPage;
        backwards = goingBackwards;
        IsFinding = true;
    }

    /// <summary>
    /// More places were found, further on in the PDF than those before.
    /// Returns the one to show now, if any: going forwards, the first place
    /// at or after where the reader was.
    /// </summary>
    public PdfRun? Found(IEnumerable<PdfRun> more)
    {
        if (!IsFinding) return null;
        PdfRun? show = null;
        foreach (var match in more)
        {
            matches.Add(match);
            if (Shown is null && !backwards && match.Page >= from) show = Show(matches.Count - 1);
        }
        return show;
    }

    /// <summary>Every page has been looked through. Returns the place to show now, if none was shown yet.</summary>
    public PdfRun? Ended()
    {
        if (!IsFinding) return null;
        IsFinding = false;
        if (matches.Count == 0)
        {
            NotFound = true;
            return null;
        }
        if (Shown is not null) return null;
        if (backwards)
        {
            // The last place at or before where the reader was, or round
            // to the last of all.
            var before = matches.FindLastIndex(match => match.Page <= from);
            return Show(before >= 0 ? before : matches.Count - 1);
        }
        // Nothing from where the reader was to the end: round to the first.
        return Show(0);
    }

    /// <summary>To the next of the places already found, or the one before. Returns the one to show, if any.</summary>
    public PdfRun? Step(bool goingBackwards)
    {
        if (matches.Count == 0)
        {
            // Still looking, or looked and found nothing.
            if (!IsFinding) NotFound = true;
            return null;
        }
        // Found, and none shown yet: the search is still going, and will
        // show the right one when it ends.
        if (Shown is not { } shown) return null;
        var next = shown + (goingBackwards ? -1 : 1);
        // Past the last one found so far, while more may be coming, there
        // is nowhere to go yet.
        if (IsFinding && next >= matches.Count) return null;
        return Show((next + matches.Count) % matches.Count);
    }

    private PdfRun Show(int index)
    {
        Shown = index;
        NotFound = false;
        return matches[index];
    }

    /// <summary>Let go of what was found, and stop looking.</summary>
    public void Forget()
    {
        IsFinding = false;
        matches.Clear();
        Shown = null;
        Word = null;
        NotFound = false;
    }

    /// <summary>The word in the field was changed: what the last search said is said no longer.</summary>
    public void Typed() => NotFound = false;
}
