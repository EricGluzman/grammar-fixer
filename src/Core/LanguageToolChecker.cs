using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarFixer.Core;

/// Talks to the LanguageTool engine that runs on this PC (127.0.0.1).
public sealed partial class LanguageToolChecker(Func<string?> engineUrl, Func<Language, SentenceSpeller?>? speller = null)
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
    // How believable a sentence full of unknown words must be to count as badly spelled rather than foreign.
    const double SameLanguage = -5.0;
    sealed record Found(Issue Issue, List<string> Options, bool Spelling);

    public async Task<List<Issue>> CheckAsync(string text, Language language, CancellationToken cancel) => (await TryAsync(text, language, cancel))?.Issues ?? [];

    /// <param name="Believable">How much the corrected text looks like this language; see SentenceSpeller.Fix.</param>
    public sealed record Judged(List<Issue> Issues, double Believable);

    /// Null when the text is not in this language.
    public async Task<Judged?> TryAsync(string text, Language language, CancellationToken cancel)
    {
        var found = await FindAsync(text, language, cancel);
        // When a grammar rule offers several fixes, try them and keep the one that leaves the fewest mistakes.
        int trials = 0;
        var issues = new List<Issue>();
        foreach (var (issue, options, _) in found.Where(f => !f.Spelling))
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
        return AddSpelling(text, language, issues, found.Where(f => f.Spelling).ToList());
    }

    /// The engine knows which words do not exist but guesses fixes from the letters alone.
    /// The sentence speller chooses the fixes, and also finds wrong words that do exist ("to tri").
    Judged? AddSpelling(string text, Language language, List<Issue> grammar, List<Found> unknown)
    {
        var words = AnyWord().Matches(text);
        if (speller?.Invoke(language) is not { } s) return words.Count >= 4 && unknown.Count * 2 >= words.Count ? null : new([.. grammar.Concat(unknown.Select(u => u.Issue)).OrderBy(i => i.Start)], 0);

        var issues = new List<Issue>(grammar);
        void Add(Issue i) { if (!issues.Any(o => o.Start < i.Start + i.Length && i.Start < o.Start + o.Length)) issues.Add(i); }
        var protectedParts = NotProse().Matches(text);
        var lower = new string?[words.Count];
        var rejected = new Dictionary<int, Found>();
        for (int i = 0; i < words.Count; i++)
        {
            var (start, word) = (words[i].Index, words[i].Value);
            var hit = unknown.Find(u => u.Issue.Start <= start && start < u.Issue.Start + u.Issue.Length);
            string plain = word.ToLowerInvariant();
            if (hit != null && hit.Issue.Original.Contains(' ') && s.IsWord(plain)) hit = null;   // "I tink": only one of the two is wrong
            if (hit != null && hit.Options.Find(o => o != word && !o.Contains(' ') && !o.Contains('(') && Letters(o) == Letters(hit.Issue.Original)) is { } same
                && (!same.Equals(hit.Issue.Original, StringComparison.OrdinalIgnoreCase) || (s.Frequency(plain) >= -5 && (same.Length > 2 || same != same.ToUpperInvariant()))))
                Add(hit.Issue with { Replacement = same });                   // dont -> don't, monday -> Monday
            else if (hit != null && hit.Issue.Length != word.Length && !hit.Issue.Original.Contains(' ')) Add(hit.Issue);
            else if (Joined(text, start, word.Length) || protectedParts.Any(p => p.Index <= start && start < p.Index + p.Length) || HasForeignScript(word, language)) { }
            else if (word == plain || word == "I" || (i == 0 && word[1..] == plain[1..] && word.Length > 1))
            {
                lower[i] = plain;
                if (hit != null) rejected[i] = hit;
            }
            // A capital inside a sentence: probably a name, so only an obvious slip is marked.
            else if (hit != null && word[1..] == plain[1..] && s.Candidates(plain, false).Find(c => c.Cost <= 1.7 && s.Frequency(c.Word) >= -4.6).Word is { } known)
                Add(new Issue(start, word.Length, word, LikeOriginal(known, word), hit.Issue.Message));
        }

        var (fixedWords, believable) = s.Fix(lower, rejected.ContainsKey);
        if (words.Count >= 4 && unknown.Count * 3 >= words.Count && believable < SameLanguage) return null;
        for (int i = 0; i < words.Count; i++)
        {
            if (lower[i] == null) continue;
            string word = words[i].Value;
            if (fixedWords[i] != lower[i])
                Add(new Issue(words[i].Index, word.Length, word, LikeOriginal(s.Written(fixedWords[i]!), word), "Possible spelling mistake"));
            else if (rejected.TryGetValue(i, out var hit) && s.Frequency(lower[i]!) < -6)
                Add(new Issue(words[i].Index, word.Length, word, null, hit.Issue.Message));                   // unknown, and no believable fix
        }
        return new([.. issues.OrderBy(i => i.Start)], believable);
    }

    static string LikeOriginal(string fix, string original) => char.IsUpper(original[0]) ? char.ToUpperInvariant(fix[0]) + fix[1..] : fix;
    static string Letters(string s) => string.Concat(s.Where(char.IsLetter)).ToLowerInvariant();

    /// Part of something longer, such as don't, R&D, a/b or e.g.; not a word of its own.
    static bool Joined(string text, int start, int length)
    {
        bool Glue(int at, int beyond) => at >= 0 && at < text.Length && (char.IsDigit(text[at]) ||
            ("'’&/-.+".Contains(text[at]) && beyond >= 0 && beyond < text.Length && char.IsLetterOrDigit(text[beyond]) && !(text[at] == '-' && length > 2)));
        return Glue(start - 1, start - 2) || Glue(start + length, start + length + 1);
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
            var options = m.GetProperty("replacements").EnumerateArray().Select(r => r.GetProperty("value").GetString() ?? "")
                .Where(r => r != original).Take(8).ToList();
            // The speller ranks its own guesses well; for grammar rules the smallest change is the safest.
            if (!spelling) options = options.OrderBy(o => Distance(original, o)).Take(4).ToList();
            issues.Add(new Found(new Issue(start, length, original, options.FirstOrDefault(), m.GetProperty("message").GetString() ?? ""), options, spelling));
        }
        return issues;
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
