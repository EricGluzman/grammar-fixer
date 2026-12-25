using System.Text.RegularExpressions;
using WeCantSpell.Hunspell;

namespace GrammarFixer.Core;

/// Hebrew without AI: spelling, plus a few very common grammar mistakes. Nothing leaves the PC.
public sealed partial class HebrewOfflineChecker
{
    const string Letters = "אבגדהוזחטיכלמנסעפצקרשתםןךףץ";
    const double EverydayWord = 4.0, CommonWord = 3.0, ClearlyMoreCommon = 1.3, TypicalSlip = 0.6, SeenOften = 2.5;   // logarithmic: +1 is ten times as common

    // Letters that sound alike and are often mixed up.
    static readonly string[] SoundAlike = ["אהע", "כקח", "טת", "סשצ", "בו", "םמ", "ןנ", "ךכ", "ףפ", "ץצ"];
    // Words that are never doubled on purpose. "לאט לאט" and "מאוד מאוד" are fine.
    static readonly HashSet<string> NeverDoubled = ["את", "של", "על", "עם", "אם", "כי", "אני", "הוא", "היא", "הם", "גם", "או"];
    // Correct in today's spelling rules, but newer than the dictionary.
    static readonly HashSet<string> AlsoCorrect = ["עימו", "עימה", "עימם", "עימן", "עימי", "עימך", "עימנו", "עימכם", "איפשר", "איפשרה", "איפשרו", "והיתה", "היתה", "שהיתה", "וידיאו"];
    // "אני יעשה" instead of "אני אעשה". Listed one by one, because "אני יודע" and "אני יכול" are correct.
    static readonly Dictionary<string, string> AfterI = new()
    {
        ["יעשה"] = "אעשה", ["ילך"] = "אלך", ["יהיה"] = "אהיה", ["יבוא"] = "אבוא", ["יגיד"] = "אגיד", ["ייקח"] = "אקח", ["יקח"] = "אקח",
        ["ייתן"] = "אתן", ["יתן"] = "אתן", ["ידבר"] = "אדבר", ["יכתוב"] = "אכתוב", ["יקרא"] = "אקרא", ["ישלח"] = "אשלח", ["יחזור"] = "אחזור",
        ["יתקשר"] = "אתקשר", ["ינסה"] = "אנסה", ["יבדוק"] = "אבדוק", ["ישמח"] = "אשמח", ["יראה"] = "אראה", ["יאכל"] = "אוכל", ["ישתה"] = "אשתה",
        ["יקנה"] = "אקנה", ["ימצא"] = "אמצא", ["יחכה"] = "אחכה", ["יעזור"] = "אעזור", ["יגיע"] = "אגיע", ["יביא"] = "אביא", ["יספר"] = "אספר",
    };

    readonly WordList _dictionary;
    readonly Dictionary<string, double> _frequency;

    HebrewOfflineChecker(WordList dictionary, Dictionary<string, double> frequency) => (_dictionary, _frequency) = (dictionary, frequency);

    public static HebrewOfflineChecker Load(string folder)
    {
        var frequency = new Dictionary<string, double>();
        foreach (string line in File.ReadLines(Path.Combine(folder, "common.txt")))
        {
            int space = line.IndexOf(' ');
            frequency[line[..space]] = int.Parse(line.AsSpan(space + 1)) / 100.0;
        }
        return new(WordList.CreateFromFiles(Path.Combine(folder, "he.dic"), Path.Combine(folder, "he.aff")), frequency);
    }

    public List<Issue> Check(string text)
    {
        var issues = new List<Issue>();
        Match? previous = null;
        foreach (Match m in Token().Matches(text))
        {
            bool follows = previous != null && string.IsNullOrWhiteSpace(text[(previous.Index + previous.Length)..m.Index]);
            if (follows && m.Value == previous!.Value && NeverDoubled.Contains(m.Value))
                issues.Add(Make(text, previous.Index, m.Index + m.Length, m.Value, "מילה כפולה"));
            else if (follows && previous!.Value is "אני" or "ואני" or "שאני" && AfterI.TryGetValue(m.Value, out string? future))
                issues.Add(Make(text, m.Index, m.Index + m.Length, future, "אחרי \"אני\" הפועל בעתיד מתחיל באל\"ף"));
            else if (PlainWord().IsMatch(m.Value) && Suggest(m.Value) is { } better)
                issues.Add(Make(text, m.Index, m.Index + m.Length, better, "ייתכן שיש כאן שגיאת כתיב"));
            previous = m;
        }
        return issues;
    }

    static Issue Make(string text, int from, int to, string replacement, string message) => new(from, to - from, text[from..to], replacement, message);

    double Frequency(string word) => _frequency.GetValueOrDefault(word, 1.5);

    /// The fix for a misspelled word. Null when the word is fine, or is probably just a name or a rare word.
    string? Suggest(string word)
    {
        double own = Frequency(word);
        if (own >= EverydayWord || word.All(c => c == word[0]) || AlsoCorrect.Contains(word) || _dictionary.Check(word)) return null;     // חחחח is laughter

        // A name keeps being a name with a prefix: והרמן, להרמן.
        if (word.Length >= 4 && "והבלכמש".Contains(word[0]) && !_dictionary.Check(word[1..])) own = Math.Max(own, Frequency(word[1..]));
        // Unknown but often written: mostly a foreign name, unless it differs by a typical slip only.
        bool maybeName = own >= SeenOften;
        if (maybeName && word.Length <= 3) return null;

        var candidates = new Dictionary<string, double>();
        void Add(string w, double cost) { if (w != word && w.Length > 1 && (!candidates.TryGetValue(w, out double c) || cost < c)) candidates[w] = cost; }
        foreach (var (w, cost) in Edits(word, all: true)) Add(w, cost);
        foreach (var (w, cost) in Edits(word, all: false).ToList())
            foreach (var (w2, cost2) in Edits(w, all: false)) Add(w2, cost + cost2 + 0.3);

        string? best = null;
        double bestScore = double.MaxValue;
        foreach (var (w, cost) in candidates)
        {
            double f = Frequency(w), score = cost * 1.6 - f;
            if (score >= bestScore || !_dictionary.Check(w)) continue;
            // A typical slip is believable for less common words too, such as long ones with prefixes.
            bool likely = !maybeName && f >= CommonWord && f >= own + ClearlyMoreCommon || cost <= TypicalSlip && f >= own + 1;
            if (!likely) continue;
            (best, bestScore) = (w, score);
        }
        return best;
    }

    /// Words one step away, with how unlikely that slip is. With all = false only the typical spelling slips.
    static IEnumerable<(string Word, double Cost)> Edits(string w, bool all)
    {
        for (int i = 0; i < w.Length; i++)
        {
            char c = w[i];
            string before = w[..i], after = w[(i + 1)..];
            bool doubled = i > 0 && w[i - 1] == c;
            if (doubled) yield return (before + after, 0.4);
            else if (c is 'י' or 'ו' && i > 0) yield return (before + after, 0.6);
            else if (all) yield return (before + after, 1.2);
            foreach (char r in Letters)
            {
                if (r == c) continue;
                bool alike = SoundAlike.Any(g => g.Contains(c) && g.Contains(r));
                if (alike) yield return (before + r + after, 0.6);
                else if (all) yield return (before + r + after, 1.4);
            }
            if (all && i > 0) yield return (w[..(i - 1)] + c + w[i - 1] + after, 0.7);
        }
        for (int i = 0; i <= w.Length; i++)
            foreach (char r in Letters)
                if (r is 'י' or 'ו' && i > 0) yield return (w[..i] + r + w[i..], 0.6);
                else if (all) yield return (w[..i] + r + w[i..], i == 0 ? 1.8 : 1.3);
    }

    // A word with everything attached to it, so that צה"ל, צ'יפס, vowel marks and mixed words are recognised and skipped.
    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}_'""׳״’]*[\p{L}\p{M}\p{Nd}]")] private static partial Regex Token();
    [GeneratedRegex(@"^[א-ת]{3,}$")] private static partial Regex PlainWord();
}
