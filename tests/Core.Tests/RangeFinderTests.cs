using System.Globalization;
using GrammarFixer;
using Interop.UIAutomationClient;
using Xunit;

/// A pretend text box. With graphemes = true one "character" can be several code units, as in Chrome.
sealed class FakeRange(string text, int[] stops, int start, int end, bool canSearch = true) : IUIAutomationTextRange
{
    public int Start = start, End = end;
    public static FakeRange All(string t, bool graphemes, bool canSearch = true) =>
        new(t, graphemes ? [.. StringInfo.ParseCombiningCharacters(t), t.Length] : Enumerable.Range(0, t.Length + 1).ToArray(), 0, t.Length, canSearch);
    public IUIAutomationTextRange Clone() => new FakeRange(text, stops, Start, End, canSearch);
    public string GetText(int max) { string s = text[Start..End]; return max >= 0 && s.Length > max ? s[..max] : s; }
    public void MoveEndpointByRange(TextPatternRangeEndpoint e, IUIAutomationTextRange r, TextPatternRangeEndpoint t)
    {
        var o = (FakeRange)r; int v = t == TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start ? o.Start : o.End;
        if (e == TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start) { Start = v; End = Math.Max(End, v); } else { End = v; Start = Math.Min(Start, v); }
    }
    public int MoveEndpointByUnit(TextPatternRangeEndpoint e, TextUnit u, int n)
    {
        bool s = e == TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start;
        int i = Array.IndexOf(stops, s ? Start : End), j = Math.Clamp(i + n, 0, stops.Length - 1);
        if (s) { Start = stops[j]; End = Math.Max(End, Start); } else { End = stops[j]; Start = Math.Min(Start, End); }
        return j - i;
    }
    public IUIAutomationTextRange FindText(string t, int backward, int ignoreCase)
    {
        int i = canSearch ? text.IndexOf(t, Start, End - Start, StringComparison.Ordinal) : -1;
        return i < 0 ? null! : new FakeRange(text, stops, i, i + t.Length, canSearch);
    }
    public int Compare(IUIAutomationTextRange r) => throw new NotSupportedException();
    public int CompareEndpoints(TextPatternRangeEndpoint a, IUIAutomationTextRange r, TextPatternRangeEndpoint b) => throw new NotSupportedException();
    public void ExpandToEnclosingUnit(TextUnit u) => throw new NotSupportedException();
    public IUIAutomationTextRange FindAttribute(int a, object v, int b) => throw new NotSupportedException();
    public object GetAttributeValue(int a) => throw new NotSupportedException();
    public double[] GetBoundingRectangles() => throw new NotSupportedException();
    public IUIAutomationElement GetEnclosingElement() => throw new NotSupportedException();
    public int Move(TextUnit u, int n) => throw new NotSupportedException();
    public void Select() => throw new NotSupportedException();
    public void AddToSelection() => throw new NotSupportedException();
    public void RemoveFromSelection() => throw new NotSupportedException();
    public void ScrollIntoView(int a) => throw new NotSupportedException();
    public IUIAutomationElementArray GetChildren() => throw new NotSupportedException();
}

public class RangeFinderTests
{
    [Theory]
    [InlineData("go home and go away", "go", 12, false)]
    [InlineData("😀 go 👨‍👩‍👧 home, he go away", "go", 24, true)]     // emoji counted as one character
    [InlineData("שלום 😀 אני הלך לבית", "הלך", 12, true)]
    [InlineData("line\r\nI has it", "has", 8, true)]                 // line end counted as one character
    public void Finds_the_right_occurrence(string text, string word, int at, bool graphemes)
    {
        Assert.Equal(word, text.Substring(at, word.Length));
        var r = (FakeRange?)RangeFinder.Find(FakeRange.All(text, graphemes), text, at, word);
        Assert.NotNull(r); Assert.Equal(at, r.Start); Assert.Equal(at + word.Length, r.End);
    }
    [Fact] public void Gives_up_rather_than_pick_a_wrong_place()
    {
        const string text = "😀😀 go go go";
        Assert.Null(RangeFinder.Find(FakeRange.All(text, true, canSearch: false), text, text.LastIndexOf("go"), "go"));
        Assert.Null(RangeFinder.Find(FakeRange.All("he went home", false), "he go home", 3, "go"));     // text changed meanwhile
    }
}
