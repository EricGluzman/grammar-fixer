using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarFixer.Core;

/// Talks to the LanguageTool engine that runs on this PC (127.0.0.1).
public sealed partial class LanguageToolChecker(Func<string?> engineUrl)
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };

    // Style and wording are the user's business. Typography here means curly quotes and special spaces.
    static readonly HashSet<string> SkipCategories =
    [
        "STYLE", "REDUNDANCY", "PLAIN_ENGLISH", "WIKIPEDIA", "CREATIVE_WRITING", "COLLOQUIALISMS", "REGIONALISMS",
        "TONE_ADJUSTMENT", "REPETITIONS", "REPETITIONS_STYLE", "ACADEMIC_WRITING", "BRE_STYLE_OXFORD_SPELLING",
        "GENDER_NEUTRALITY", "INCLUSIVE_LANGUAGE", "NONSTANDARD_PHRASES", "TYPOGRAPHY", "CAT_TYPOGRAPHIE", "CAT_REGIONALISMES",
        "CAT_ANGLICISMES", "CAT_PLEONASMES", "CAT_TOURS_CRITIQUES", "EXTEND",
    ];
    static readonly HashSet<string> KeepRules = ["COMMA_PARENTHESIS_WHITESPACE", "DOUBLE_PUNCTUATION"];
    static readonly HashSet<string> SkipRules = ["FRENCH_WHITESPACE", "WHITESPACE_RULE"];

    const int MaxTrials = 8;
    sealed record Found(Issue Issue, List<string> Options);

    public async Task<List<Issue>> CheckAsync(string text, Language language, CancellationToken cancel)
    {
        var found = await FindAsync(text, language, cancel);
        // When a grammar rule offers several fixes, try them and keep the one that leaves the fewest mistakes.
        int trials = 0;
        var issues = new List<Issue>();
        foreach (var (issue, options) in found)
        {
            string? best = issue.Replacement;
            int fewest = int.MaxValue;
            for (int i = 0; options.Count > 1 && i < options.Count && trials < MaxTrials && fewest > found.Count - 1; i++, trials++)
            {
                int left = (await FindAsync(text[..issue.Start] + options[i] + text[(issue.Start + issue.Length)..], language, cancel)).Count;
                if (left < fewest) (fewest, best) = (left, options[i]);
            }
            issues.Add(issue with { Replacement = best });
        }
        return issues;
    }

    async Task<List<Found>> FindAsync(string text, Language language, CancellationToken cancel)
    {
        string url = engineUrl() ?? throw new HttpRequestException("The offline engine is not running.");
        string code = language switch { Language.French => "fr", Language.Russian => "ru-RU", _ => "en-US" };
        using var form = new FormUrlEncodedContent([new("language", code), new("text", text)]);
        using var response = await Http.PostAsync(url + "/v2/check", form, cancel);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));

        var protectedParts = NotProse().Matches(text);
        var issues = new List<Found>();
        int misspelled = 0;
        foreach (var m in json.RootElement.GetProperty("matches").EnumerateArray())
        {
            var rule = m.GetProperty("rule");
            string id = rule.GetProperty("id").GetString() ?? "", category = rule.GetProperty("category").GetProperty("id").GetString() ?? "";
            string type = rule.GetProperty("issueType").GetString() ?? "";
            if (SkipRules.Contains(id) || (!KeepRules.Contains(id) && (SkipCategories.Contains(category) || type is "style" or "register" or "locale-violation"))) continue;

            int start = m.GetProperty("offset").GetInt32(), length = m.GetProperty("length").GetInt32();
            if (length <= 0 || start < 0 || start + length > text.Length) continue;
            string original = text.Substring(start, length);
            if (string.IsNullOrWhiteSpace(original) || protectedParts.Any(p => p.Index < start + length && start < p.Index + p.Length)) continue;
            if (HasForeignScript(original, language)) continue;
            if (issues.Any(i => i.Issue.Start < start + length && start < i.Issue.Start + i.Issue.Length)) continue;

            bool spelling = type == "misspelling" && (id.StartsWith("MORFOLOGIK") || id.StartsWith("HUNSPELL") || id.StartsWith("FR_SPELLING"));
            if (spelling) misspelled++;
            var options = m.GetProperty("replacements").EnumerateArray().Select(r => r.GetProperty("value").GetString() ?? "")
                .Where(r => r != original).Take(8).ToList();
            // The speller ranks its own guesses well; for grammar rules the smallest change is the safest.
            options = spelling ? options.Take(1).ToList() : options.OrderBy(o => Distance(original, o)).Take(4).ToList();
            issues.Add(new Found(new Issue(start, length, original, options.FirstOrDefault(), m.GetProperty("message").GetString() ?? ""), options));
        }
        // Most words unknown: this is some other language, not a badly written one.
        int words = AnyWord().Count(text);
        return words >= 4 && misspelled * 2 >= words ? [] : issues;
    }

    static bool HasForeignScript(string s, Language l) => s.Any(c =>
        LanguageDetector.IsHebrew(c) || (char.IsLetter(c) && LanguageDetector.IsCyrillic(c) != (l == Language.Russian)));

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0]; row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int up = row[j];
                row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = up;
            }
        }
        return row[b.Length];
    }

    [GeneratedRegex(@"\S*(?:://|@|www\.|\\|_)\S*|#\w+|\b[\w-]+\.(?:com|org|net|io|ru|fr|il|co)\b\S*", RegexOptions.IgnoreCase)]
    private static partial Regex NotProse();
    [GeneratedRegex(@"\p{L}+")] private static partial Regex AnyWord();
}
