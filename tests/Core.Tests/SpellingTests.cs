using GrammarFixer.Core;
using Xunit;

/// Needs the real offline engine, like CheckerTests.
public class SpellingTests
{
    static readonly string Url = Environment.GetEnvironmentVariable("ENGINE_URL") ?? "http://127.0.0.1:8099";
    static readonly WordLists Lists = new(Path.Combine(HebrewOfflineTests.FindData(), "..", "words"));
    static readonly GrammarService Service = new(new LanguageToolChecker(() => Url, Lists.For), () => null);

    static async Task<string> Fix(string s)
    {
        foreach (var i in (await Service.CheckAsync(s, default)).Where(i => i.Replacement != null).OrderByDescending(i => i.Start)) s = s[..i.Start] + i.Replacement + s[(i.Start + i.Length)..];
        return s;
    }

    [Theory]
    // The user's own sentences.
    [InlineData("So u want me to tet the ap righ now yea?", "So you want me to test the app right now yea?")]
    [InlineData("lets tri anoder example.", "try another example.")]
    [InlineData("I realy apreciate your help with tihs.", "I really appreciate your help with this.")]
    [InlineData("can you snd me teh file agian", "an you send me the file again")]
    [InlineData("plese chek the emial i sent yesterdy", "lease check the email I sent yesterday")]
    [InlineData("We shoud meet at the resturant on saterday.", "We should meet at the restaurant on Saturday.")]
    [InlineData("tomorow mornin", "tomorrow morning")]
    [InlineData("demin matin", "demain matin")]
    [InlineData("I tink it is beter to wait", "I think it is better to wait")]
    [InlineData("I will see you on monday in paris.", "I will see you on Monday in Paris.")]
    [InlineData("Je voudrai aler au cinéma avec mes amsi demain.", "aller au cinéma avec mes amis demain.")]
    [InlineData("Я хачу пойти в кино севодня вечером.", "Я хочу пойти в кино сегодня вечером.")]
    public async Task Fixes_fit_the_sentence(string text, string expected) => Assert.Contains(expected, await Fix(text));

    [Theory]
    [InlineData("My friend Kowalczyk works at Zendaro in Tel Aviv.")]
    [InlineData("We use an R&D team, e.g. for the UI and the API.")]
    [InlineData("The sloth hung from the branch and munched on a leaf.")]
    [InlineData("Ich habe gestern einen sehr guten Film gesehen.")]
    [InlineData("Mañana vamos a comer con toda la familia en casa.")]
    [InlineData("Domani andiamo tutti insieme al mare con gli amici.")]
    [InlineData("Ik heb gisteren een heel goede film gezien met mijn vrienden.")]
    public async Task Good_or_foreign_text_gets_no_marks(string text) => Assert.Empty(await Service.CheckAsync(text, default));

    [Theory]
    [InlineData("lets tri another example.", "try another example.")]
    [InlineData("sounds grate", "ounds grate")]
    [InlineData("joyeu anniversaire", "joyeux anniversaire")]
    [InlineData("magnifique", "agnifique")]
    public async Task Short_sentences_are_read_in_the_right_language(string text, string expected) => Assert.Contains(expected, await Fix(text));

    [Fact] public async Task After_a_fix_the_other_mistakes_stay_known_until_the_next_check()
    {
        const string before = "I realy tink we shoud go tomorow.", after = "I realy think we shoud go tomorow.";
        var g = new GrammarService(new LanguageToolChecker(() => Url, Lists.For), () => null);
        var issues = await g.CheckAsync(before, default);
        g.Fixing(before, issues.Single(i => i.Original == "tink"));
        Assert.True(g.TryGet(after, out var left));
        Assert.Equal(["realy", "shoud", "tomorow"], left.Select(i => i.Original));
        Assert.All(left, i => Assert.Equal(i.Original, after.Substring(i.Start, i.Length)));
        Assert.False(g.IsChecked(after));
        await g.CheckAsync(after, default);
        Assert.True(g.IsChecked(after));
    }
}
