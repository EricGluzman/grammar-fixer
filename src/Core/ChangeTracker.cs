namespace GrammarFixer.Core;

/// Remembers, for one text box, which sentences the user has written or edited.
/// Everything else (an opened document, a loaded draft) is left alone and never checked.
public sealed class ChangeTracker
{
    const int LoadedNotTyped = 2000;
    string? _text;
    readonly HashSet<string> _touched = [];

    /// Accepts the text as it is now without treating the difference as typing.
    public void Rebase(string text) => _text = text;

    /// <param name="wholeDocument">false when <paramref name="text"/> is only the part around the caret.</param>
    /// <returns>The sentences in the text that the user has touched.</returns>
    public List<Sentence> Update(string text, bool wholeDocument)
    {
        var sentences = Sentences.Split(text);
        string? old = _text;
        _text = text;
        if (old != null && old != text)
        {
            int max = Math.Min(old.Length, text.Length), prefix = 0, suffix = 0;
            while (prefix < max && old[prefix] == text[prefix]) prefix++;
            while (suffix < max - prefix && old[^(suffix + 1)] == text[^(suffix + 1)]) suffix++;
            int end = text.Length - suffix;
            if (!WasReplaced(old, prefix + suffix, end - prefix, wholeDocument))
            {
                // A neighbour of the edit that reads the same as before was not touched.
                var before = Sentences.Split(old).Select(s => s.Text).ToHashSet();
                foreach (var s in sentences)
                    if (s.Start <= end && s.Start + s.Text.Length >= prefix && !before.Contains(s.Text)) _touched.Add(s.Text);
            }
        }
        if (_touched.Count > 5000) _touched.IntersectWith(sentences.Select(s => s.Text));
        return sentences.FindAll(s => _touched.Contains(s.Text));
    }

    static bool WasReplaced(string old, int kept, int inserted, bool wholeDocument)
    {
        if (inserted > LoadedNotTyped) return true;
        if (!wholeDocument) return kept < old.Length / 2;       // the caret moved elsewhere in a big document
        return old.Length > 0 && kept <= 2 && inserted > 200;   // another document in the same box
    }
}
