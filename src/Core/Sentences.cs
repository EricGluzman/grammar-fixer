using System.Text.RegularExpressions;

namespace GrammarFixer.Core;

public sealed record Sentence(int Start, string Text);

public static class Sentences
{
    static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "prof", "st", "vs", "etc", "e.g", "i.e", "no", "inc", "ltd", "approx",
        "m", "mm", "mme", "mlle", "p.ex", "cf", "т.е", "т.к", "т.д", "т.п", "др", "ул", "г", "гг", "им", "стр",
    };

    /// Splits text into sentences. Offsets are exact positions in <paramref name="text"/>.
    public static List<Sentence> Split(string text)
    {
        var result = new List<Sentence>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (IsLineBreak(c)) { Add(text, start, i, result); start = i + 1; continue; }
            if (c is not ('.' or '!' or '?' or '…')) continue;
            int end = i + 1;
            while (end < text.Length && text[end] is '.' or '!' or '?' or '…' or '"' or '”' or '»' or ')' or '\'') end++;
            if (end < text.Length && !char.IsWhiteSpace(text[end])) { i = end - 1; continue; }
            if (c == '.' && end == i + 1 && EndsWithAbbreviation(text, start, i)) continue;
            Add(text, start, end, result);
            start = end;
            i = end - 1;
        }
        Add(text, start, text.Length, result);
        return result;
    }

    static bool IsLineBreak(char c) => c is '\n' or '\r' or '\v' or '\f' or '\a' or '\u2028' or '\u2029';

    static bool EndsWithAbbreviation(string text, int from, int dot)
    {
        int s = dot;
        while (s > from && (char.IsLetter(text[s - 1]) || text[s - 1] == '.')) s--;
        string word = text[s..dot];
        // A single capital is an initial ("J. Doe"), except the English word "I".
        return Abbreviations.Contains(word) || (word.Length == 1 && char.IsUpper(word[0]) && word[0] != 'I');
    }

    static void Add(string text, int start, int end, List<Sentence> result)
    {
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        for (int i = start; i < end; i++)
            if (char.IsLetter(text[i])) { result.Add(new Sentence(start, text[start..end])); return; }
    }
}

public enum Language { None, English, French, Russian, Hebrew, LatinUnsure }

public static partial class LanguageDetector
{
    static readonly HashSet<string> EnglishWords = Set("the a an i you he she it we they is are was were be been am do does did don't dont not to of in on at for with and or but this that these those my your his her its our their have has had will would can could should what when where who how why go goes going went from about if so just like there here then than as by me him them us no yes please thanks hello hi very");
    static readonly HashSet<string> FrenchWords = Set("le la les un une des du de je tu il elle nous vous ils elles on est es suis sont sommes êtes était été être ai as avons avez ont avoir ne pas que qui quoi dont où et ou mais donc car ce cet cette ces mon ma mes ton ta tes son sa ses notre votre leur leurs au aux avec pour dans sur sous par en y se me te moi toi lui bonjour salut merci oui non très plus bien fait faire vais va veux peux");

    static HashSet<string> Set(string words) => new(words.Split(' '), StringComparer.OrdinalIgnoreCase);

    public static bool IsHebrew(char c) => c is >= '\u0590' and <= '\u05FF' or >= '\uFB1D' and <= '\uFB4F';
    public static bool IsCyrillic(char c) => c is >= '\u0400' and <= '\u04FF';

    public static Language Detect(string text)
    {
        // Counted in words, not letters: Hebrew is written without vowels, so its words are shorter.
        int hebrew = 0, cyrillic = 0, latin = 0, other = 0;
        foreach (Match m in Word().Matches(text))
        {
            char c = m.Value.FirstOrDefault(char.IsLetter);
            if (c == default) continue;
            if (IsHebrew(c)) hebrew++;
            else if (IsCyrillic(c)) cyrillic++;
            else if (c < '\u0250') latin++;
            else other++;
        }
        int max = Math.Max(Math.Max(hebrew, cyrillic), Math.Max(latin, other));
        if (max == 0 || max == other) return Language.None;
        if (max == hebrew) return Language.Hebrew;
        // Letters Russian does not have: Ukrainian, Belarusian, Serbian...
        if (max == cyrillic) return NotRussian().IsMatch(text) ? Language.None : Language.Russian;

        int en = 0, fr = 0;
        foreach (Match m in Word().Matches(text))
        {
            string w = m.Value.Replace('’', '\'');
            if (EnglishWords.Contains(w)) en += 2;
            if (FrenchWords.Contains(w)) fr += 2;
            if (FrenchElision().IsMatch(w)) fr += 3;
        }
        if (FrenchLetters().IsMatch(text)) fr += 2;
        return en > fr ? Language.English : fr > en ? Language.French : Language.LatinUnsure;
    }

    [GeneratedRegex(@"[\p{L}'’]+")] private static partial Regex Word();
    [GeneratedRegex(@"^(?:[cdjlmnst]|qu|jusqu|lorsqu|puisqu)'\p{L}{2,}", RegexOptions.IgnoreCase)] private static partial Regex FrenchElision();
    [GeneratedRegex(@"[àâçéèêëîïôœùûÿ]", RegexOptions.IgnoreCase)] private static partial Regex FrenchLetters();
    [GeneratedRegex(@"[іїєґўјљњћђџ]", RegexOptions.IgnoreCase)] private static partial Regex NotRussian();
}
