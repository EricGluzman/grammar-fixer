using GrammarFixer.Core;
using Xunit;

public class SentenceTests
{
    static string[] Split(string t) => Sentences.Split(t).Select(s => s.Text).ToArray();

    [Fact] public void Splits_on_punctuation_and_newlines_with_exact_offsets()
    {
        const string t = "Hello there.  How are you?\r\nשלום לך! Ça va ?";
        var s = Sentences.Split(t);
        Assert.Equal(new[] { "Hello there.", "How are you?", "שלום לך!", "Ça va ?" }, s.Select(x => x.Text));
        Assert.All(s, x => Assert.Equal(x.Text, t.Substring(x.Start, x.Text.Length)));
    }
    [Fact] public void Abbreviations_and_numbers_do_not_split() =>
        Assert.Equal(new[] { "Mr. Smith paid 3.50 to J. Doe, e.g. today." }, Split("Mr. Smith paid 3.50 to J. Doe, e.g. today."));
    [Fact] public void Text_without_letters_is_ignored() => Assert.Empty(Split("123 ... \n\n --- 😀"));

    [Theory]
    [InlineData("She do not like the apples", Language.English)]
    [InlineData("Je suis allé à la plage avec mes amis", Language.French)]
    [InlineData("je veux que tu viens avec moi", Language.French)]
    [InlineData("Я пошёл в магазин", Language.Russian)]
    [InlineData("אני הלכתי לבית", Language.Hebrew)]
    [InlineData("שלחתי לו email על ה-meeting", Language.Hebrew)]
    [InlineData("The Hebrew word שלום means peace", Language.English)]
    [InlineData("restaurant", Language.LatinUnsure)]
    [InlineData("Я живу у Києві і люблю її", Language.None)]
    [InlineData("12345", Language.None)]
    public void Detects_language(string text, Language expected) => Assert.Equal(expected, LanguageDetector.Detect(text));
}
