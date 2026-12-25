using Interop.UIAutomationClient;

namespace GrammarFixer;

static class RangeFinder
{
    const TextPatternRangeEndpoint StartPoint = TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, EndPoint = TextPatternRangeEndpoint.TextPatternRangeEndpoint_End;

    /// Finds the exact place of a piece of text. Returns null unless both it and everything before it match.
    public static IUIAutomationTextRange? Find(IUIAutomationTextRange region, string text, int start, string original)
    {
        var range = region.Clone();
        range.MoveEndpointByRange(EndPoint, region, StartPoint);
        range.MoveEndpointByUnit(EndPoint, TextUnit.TextUnit_Character, start + original.Length);
        range.MoveEndpointByUnit(StartPoint, TextUnit.TextUnit_Character, start);
        if (IsAt(region, range, text, start, original)) return range;

        // Some programs count characters differently (emoji, line ends). Search for the right occurrence instead.
        int skip = 0;
        for (int i = text.IndexOf(original, StringComparison.Ordinal); i >= 0 && i < start; i = text.IndexOf(original, i + original.Length, StringComparison.Ordinal)) skip++;
        var rest = region.Clone();
        for (int n = 0; n <= skip; n++)
        {
            var found = rest.FindText(original, 0, 0);
            if (found == null) return null;
            if (n == skip) return IsAt(region, found, text, start, original) ? found : null;
            rest.MoveEndpointByRange(StartPoint, found, EndPoint);
        }
        return null;
    }

    static bool IsAt(IUIAutomationTextRange region, IUIAutomationTextRange range, string text, int start, string original)
    {
        if (range.GetText(original.Length + 4) != original) return false;
        var before = region.Clone();
        before.MoveEndpointByRange(EndPoint, range, StartPoint);
        return LineEnds(before.GetText(-1) ?? "") == LineEnds(text[..start]);
    }

    public static string LineEnds(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');
}
