using GrammarFixer.Core;
using Xunit;

public class DiffTests
{
    static string Apply(string s, IEnumerable<Issue> issues)
    {
        foreach (var i in issues.OrderByDescending(x => x.Start))
        {
            Assert.Equal(i.Original, s.Substring(i.Start, i.Length));
            Assert.False(string.IsNullOrWhiteSpace(i.Original));
            s = s[..i.Start] + i.Replacement + s[(i.Start + i.Length)..];
        }
        return s;
    }
    [Theory]
    [InlineData("אני הלך לבית ספר אתמול.", "אני הלכתי לבית ספר אתמול.", 1)]
    [InlineData("הוא אמר לי שהוא יבוא אבל לא בא", "הוא אמר לי שהוא יבוא, אבל לא בא", 1)]
    [InlineData("אני רוצה את את הספר הזה", "אני רוצה את הספר הזה", 1)]
    [InlineData("הילדה הלך הביתה והאמא שמח מאוד היום", "הילדה הלכה הביתה והאמא שמחה מאוד היום", 2)]
    [InlineData("שלחתי email לדנה ביום שני בבוקר", "שלחתי email לדנה ביום שני בבוקר", 0)]
    [InlineData("הלכתי בית ספר עם חבר שלי", "הלכתי לבית ספר עם חבר שלי", 1)]
    public void Edits_rebuild_the_corrected_sentence(string a, string b, int count)
    {
        var issues = WordDiff.Issues(a, b, "m");
        Assert.Equal(count, issues.Count);
        Assert.Equal(b, Apply(a, issues));
    }
    [Fact] public void A_rewrite_is_thrown_away() =>
        Assert.Empty(WordDiff.Issues("אני הלך לבית ספר אתמול", "ביום שעבר ביקרתי במוסד הלימודים", "m"));
    [Fact] public void Short_fix_is_kept() => Assert.Single(WordDiff.Issues("אני הלך", "אני הולך", "m"));
}
