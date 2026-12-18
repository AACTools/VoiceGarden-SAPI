namespace VoiceGarden.UI.Models;

/// <summary>
/// What loading the Voices tab found worth saying. Information goes to the
/// status line. Problems go to the status line and to the banner — which is
/// announced assertively — so only what actually went wrong may be one.
/// (This used to be read off the text: any note containing a colon counted
/// as an error, and an informational sentence with a colon in it turned into
/// a red banner on every load.)
/// </summary>
public sealed class LoadNotes
{
    private readonly List<(string Text, bool IsProblem)> _items = new();

    public int Count => _items.Count;

    /// <summary>Everything that was noted, information and problems, in order.</summary>
    public IReadOnlyList<(string Text, bool IsProblem)> Items => _items;

    /// <summary>Something worth knowing. Nothing went wrong.</summary>
    public void Info(string text) => _items.Add((text, false));

    /// <summary>Something went wrong; the user should see it even if the status line scrolls away.</summary>
    public void Problem(string text) => _items.Add((text, true));

    /// <summary>The texts for the status line: everything, in order.</summary>
    public IEnumerable<string> StatusLine() => _items.Select(item => item.Text);

    /// <summary>The texts for the banner: the problems, and only those.</summary>
    public IEnumerable<string> Banner() => _items.Where(item => item.IsProblem).Select(item => item.Text);
}
