using GrammarFixer.Core;
using Xunit;

public class HebrewOfflineTests
{
    static readonly HebrewOfflineChecker C = HebrewOfflineChecker.Load(FindData());
    public static string FindData() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (!Directory.Exists(Path.Combine(d!.FullName, "data", "hebrew"))) d = d.Parent; return Path.Combine(d.FullName, "data", "hebrew"); }

    [Theory]
    [InlineData("שלומ", "שלום")] [InlineData("אנחנוו", "אנחנו")] [InlineData("מחשהב", "מחשבה")] [InlineData("תודא", "תודה")]
    [InlineData("בבקשא", "בבקשה")] [InlineData("להיתראות", "להתראות")] [InlineData("עכשיב", "עכשיו")] [InlineData("מישפחה", "משפחה")]
    [InlineData("חבירים", "חברים")] [InlineData("לישמוע", "לשמוע")] [InlineData("אוהבב", "אוהב")] [InlineData("מכחונית", "מכונית")]
    [InlineData("הבייתה", "הביתה")] [InlineData("כשהלכטי", "כשהלכתי")] [InlineData("ליהיות", "להיות")] [InlineData("עושא", "עושה")]
    public void Misspelled_words_get_the_expected_fix(string wrong, string right)
    {
        var i = Assert.Single(C.Check($"אני כותב {wrong} כאן."));
        Assert.Equal((wrong, right, 9), (i.Original, i.Replacement, i.Start));
    }
    [Theory]
    [InlineData("היי אמא, וואלה מגניב! תודה רבה, יאללה ביי חחח")]
    [InlineData("התוכנית החדשה של הממשלה תיכנס לתוקף בתחילת השנה הבאה לפי תכנית העבודה.")]
    [InlineData("כשהלכתי ברחוב ראיתי שהילדים משחקים בכדור והכלב רץ אחריהם.")]
    [InlineData("שלחתי לו email בוואטסאפ על ה-meeting של צה\"ל וצ'יפס ב-10:30")]
    [InlineData("אני יודע שאני יכול, ואני יושב כאן לאט לאט.")]
    [InlineData("אני אעשה את זה והוא יעשה את השאר.")]
    [InlineData("דנה ויוסי נסעו לתל אביב, ואריק גלוזמן הגיע לירושלים מאוד מאוד שמח.")]
    [InlineData("אליוט והרמן דיברו עימו על זה, וזה איפשר להם לסיים.")]
    [InlineData("שָׁלוֹם לכולם")]
    public void Correct_text_gets_no_marks(string text) => Assert.Empty(C.Check(text));

    [Theory]
    [InlineData("אני יעשה את זה מחר", "אני אעשה את זה מחר")]
    [InlineData("מחר אני ילך לשם ואני יהיה שם", "מחר אני אלך לשם ואני אהיה שם")]
    [InlineData("קניתי את את הספר", "קניתי את הספר")]
    public void A_few_common_grammar_mistakes_are_fixed(string wrong, string right)
    {
        string s = wrong;
        foreach (var i in C.Check(wrong).OrderByDescending(i => i.Start)) { Assert.Equal(i.Original, wrong.Substring(i.Start, i.Length)); s = s[..i.Start] + i.Replacement + s[(i.Start + i.Length)..]; }
        Assert.Equal(right, s);
    }

    sealed class Online : IHebrewModel { public int Calls; public Task<string?> CorrectAsync(string s, CancellationToken c) { Calls++; return Task.FromResult<string?>(s); } }

    [Fact] public async Task Without_ai_nothing_is_sent_and_switching_applies_at_once()
    {
        var online = new Online(); IHebrewModel? model = null;
        var g = new GrammarService(new LanguageToolChecker(() => null), () => model, () => C);
        Assert.Equal("תודה", Assert.Single(await g.CheckAsync("תודא לך", default)).Replacement);
        Assert.Equal((0, HebrewStatus.Ok), (online.Calls, g.Hebrew));
        model = online; g.Forget();
        Assert.Empty(await g.CheckAsync("תודא לך", default));
        Assert.Equal(1, online.Calls);
    }
}
