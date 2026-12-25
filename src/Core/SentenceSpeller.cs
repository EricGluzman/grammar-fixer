namespace GrammarFixer.Core;

/// Picks spelling fixes by looking at the whole sentence: how common a word is, how likely the slip is,
/// and (in English) which words usually stand next to each other. "righ now" becomes "right now", not "high now".
/// All scores are base-10 logarithms: 1 means ten times as likely.
public sealed class SentenceSpeller
{
    const double Unknown = -7.5, PairCorpusSize = 12.0107, UnseenPair = 6.1;
    const double RejectedStays = 3.0, AcceptedChanges = 2.7, AcceptedIsSafe = -4.4, CandidateMinimum = -6.6;
    const int MaxCandidates = 12;

    sealed record Alphabet(string Letters, string[] Keyboard, string[] Alike, (string, string)[] Sounds);

    static readonly Dictionary<Language, (string File, Alphabet Alphabet)> Languages = new()
    {
        [Language.English] = ("en", new("abcdefghijklmnopqrstuvwxyz", ["qwertyuiop", "asdfghjkl", "zxcvbnm"],
            ["aeiouy", "ckq", "sz", "sc", "td", "bp", "fv", "gj", "mn"],
            [("d", "th"), ("t", "th"), ("z", "th"), ("f", "ph"), ("f", "gh"), ("k", "ck"), ("c", "ck"), ("er", "or"), ("ie", "ei")])),
        [Language.French] = ("fr", new("abcdefghijklmnopqrstuvwxyzàâçéèêëîïôùûœ", ["azertyuiop", "qsdfghjklm", "wxcvbn"],
            ["aàâ", "eéèêë", "iîïy", "oô", "uùû", "cçs", "ckq", "sz", "td", "bp", "fv", "gj", "mn", "ae"],
            [("f", "ph"), ("o", "au"), ("o", "eau"), ("é", "er"), ("k", "qu"), ("s", "ss"), ("an", "en")])),
        [Language.Russian] = ("ru", new("абвгдежзийклмнопрстуфхцчшщъыьэюяё", ["йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю"],
            ["ао", "еиэёя", "ыи", "оё", "дт", "бп", "вф", "гк", "зс", "жш", "шщ", "цс", "ьъ"],
            [("тся", "ться"), ("во", "го"), ("цца", "ться"), ("ш", "ч")])),
    };

    // English words of two letters. Anything else, such as "ap", is a slip: word counts mix it up with abbreviations.
    static readonly HashSet<string> ShortEnglish = [.. "ad ah ai al am an as at aw ax bc be by ca cd cm cv db de dj do dr ed eg eh el er et eu ex ft gb go ha he hi hm hq hr id ie if in ip is it kb kg km la lb le ma mb me mm mr ms my no nu of oh ok on op or os ow ox oz pa pc pi pm pr ps qa re so st tb to tv uh ui uk um un up us ux vs we xp ya ye yo yr".Split(' ')];
    static readonly Dictionary<string, string> ChatEnglish = new() { ["u"] = "you", ["r"] = "are", ["pls"] = "please", ["plz"] = "please", ["thx"] = "thanks" };

    // Written with a capital in English. March, May and August are left out: they are also ordinary words.
    static readonly HashSet<string> DaysAndMonths = [.. "monday tuesday wednesday thursday friday saturday sunday january february april june july september october november december".Split(' ')];

    readonly Dictionary<string, double> _words = [];
    readonly HashSet<string> _notWords = [];     // written often, but not in the dictionary: names, foreign words, typos
    readonly Dictionary<(string, string), double> _pairs = [];
    readonly Alphabet _alphabet;
    readonly bool _english;
    readonly Dictionary<(char, char), double> _swap = [];

    SentenceSpeller(string folder, Language language)
    {
        (string file, _alphabet) = Languages[language];
        _english = language == Language.English;
        foreach (string line in File.ReadLines(Path.Combine(folder, file + ".txt")))
        {
            string[] p = line.Split(' ');
            _words[p[0]] = int.Parse(p[1]) / 100.0 - 9;
            if (p.Length > 2 && !(_english && DaysAndMonths.Contains(p[0]))) _notWords.Add(p[0]);
        }
        if (_english)
            foreach (string line in File.ReadLines(Path.Combine(folder, "en-pairs.txt")))
            {
                string[] p = line.Split(' ');
                _pairs[(string.Intern(p[0]), string.Intern(p[1]))] = int.Parse(p[2]) / 100.0;
            }
        foreach (char a in _alphabet.Letters)
            foreach (char b in _alphabet.Letters)
                _swap[(a, b)] = _alphabet.Alike.Any(g => g.Contains(a) && g.Contains(b)) ? 1.7 : AreNeighbours(a, b) ? 2.0 : 3.0;
    }

    public static SentenceSpeller Load(string folder, Language language) => new(folder, language);

    bool AreNeighbours(char a, char b)
    {
        (int, int) Find(char c) { for (int r = 0; r < 3; r++) if (_alphabet.Keyboard[r].IndexOf(c) is >= 0 and var i) return (r, i); return (-9, -9); }
        var ((r1, c1), (r2, c2)) = (Find(a), Find(b));
        return r1 >= 0 && r2 >= 0 && Math.Abs(r1 - r2) <= 1 && Math.Abs(c1 - c2) <= 1;
    }

    public double Frequency(string word) => _words.GetValueOrDefault(word, Unknown);

    /// The way a corrected word is written: saturday -> Saturday.
    public string Written(string word) => _english && DaysAndMonths.Contains(word) ? char.ToUpperInvariant(word[0]) + word[1..] : word;

    public bool IsWord(string word) => _words.ContainsKey(word) && !_notWords.Contains(word);

    public bool IsShortSlip(string word) => _english && word.Length == 2 && !ShortEnglish.Contains(word);

    double Next(string? before, string word)
    {
        double alone = Frequency(word);
        if (before == null || _pairs.Count == 0) return alone;
        double first = Frequency(before);
        if (_pairs.TryGetValue((before, word), out double count))
            return Math.Log10(0.7 * Math.Min(1, Math.Pow(10, count - first - PairCorpusSize)) + 0.3 * Math.Pow(10, alone));
        // Two common words that are never seen together do not belong together.
        return Math.Min(alone - 0.25, Math.Max(alone - 2.5, UnseenPair - first - PairCorpusSize));
    }

    /// <param name="words">Lower-case words in order; null for anything that must be left alone.</param>
    /// <param name="rejected">Whether the dictionary does not know the word at this position.</param>
    /// <returns>The words after correction, in the same positions (a fix may contain a space, "alot"),
    /// and how believable the sentence is per word: near -4 for ordinary text, far lower for another language.</returns>
    public (string?[] Words, double Believable) Fix(IReadOnlyList<string?> words, Func<int, bool> rejected)
    {
        var states = new Dictionary<string, (double Score, Step? Path)> { [""] = (0, null) };
        for (int i = 0; i < words.Count; i++)
        {
            string? word = words[i];
            var next = new Dictionary<string, (double, Step?)>();
            foreach (var (option, cost) in Options(word, word != null && (rejected(i) || IsShortSlip(word))))
            {
                double best = double.MinValue; Step? path = null;
                foreach (var (before, (score, step)) in states)
                {
                    double s = score - cost;
                    string? previous = before.Length == 0 ? null : before;
                    foreach (string part in option.Split(' ')) if (part.Length > 0) { s += Next(previous, part); previous = part; }
                    if (s > best) (best, path) = (s, step);
                }
                string last = option[(option.LastIndexOf(' ') + 1)..];
                if (!next.TryGetValue(last, out var old) || best > old.Item1) next[last] = (best, new Step(word == null ? null : option, path));
            }
            states = next;
        }
        var result = new string?[words.Count];
        var (total, end) = states.Values.MaxBy(s => s.Score);
        for (int i = words.Count - 1; i >= 0; i--, end = end!.Before) result[i] = end!.Word;
        return (result, total / Math.Max(1, words.Count(w => w != null)));
    }

    sealed record Step(string? Word, Step? Before);

    IEnumerable<(string, double)> Options(string? word, bool rejected)
    {
        if (word == null) return [("", 0)];
        if (_english && ChatEnglish.TryGetValue(word, out string? full)) return [(full, 0)];
        if (!rejected && (!_english || word.Length < 2 || Frequency(word) >= AcceptedIsSafe)) return [(word, 0)];
        return Candidates(word, rejected).Select(c => (c.Word, c.Cost + (rejected ? 0 : AcceptedChanges))).Prepend((word, rejected ? RejectedStays : 0));
    }

    /// The most believable intended words, best first.
    public List<(string Word, double Cost)> Candidates(string word, bool withSplits)
    {
        var found = new Dictionary<string, double>();
        void Add(string w, double cost) { if (w.Length == 1) cost += 2; if (w != word && Frequency(w) > CandidateMinimum && !_notWords.Contains(w) && (!found.TryGetValue(w, out double c) || cost < c)) found[w] = cost; }
        var near = Edits(word).ToList();
        foreach (var (w, cost) in near) Add(w, cost);
        if (word.Length >= 4 && Frequency(word) < -5.8)
            foreach (var w in near.Where(n => n.Cost <= 2).GroupBy(n => n.Word))
            {
                double first = w.Min(n => n.Cost) + 0.3;
                foreach (var (w2, cost) in Edits(w.Key)) Add(w2, cost + first);
            }
        var best = found.Select(f => (Word: f.Key, Cost: f.Value)).OrderBy(c => c.Cost - Frequency(c.Word)).Take(MaxCandidates).ToList();
        if (withSplits)
            for (int i = 1; i < word.Length; i++)
                if (Frequency(word[..i]) > -4.5 && Frequency(word[i..]) > -4.5 && (i > 1 || word[0] is 'a' or 'i' or 'à' or 'y' or 'в' or 'с' or 'к' or 'и' or 'я' or 'у' or 'о') && i < word.Length - 1)
                    best.Add((word[..i] + " " + word[i..], _english ? 1.8 : 2.4));
        return best;
    }

    /// Words one slip away, with how unlikely the slip is. The first letter is rarely wrong.
    IEnumerable<(string Word, double Cost)> Edits(string w)
    {
        for (int i = 0; i <= w.Length; i++)
        {
            string a = w[..i], b = w[i..];
            if (b.Length > 0)
            {
                yield return (a + b[1..], i > 0 && b[0] == w[i - 1] ? 1.2 : i > 0 ? 2.4 : 3.0);
                if (b.Length > 1 && b[0] != b[1]) yield return (a + b[1] + b[0] + b[2..], 1.6);
                foreach (char c in _alphabet.Letters)
                    if (c != b[0]) yield return (a + c + b[1..], _swap.GetValueOrDefault((b[0], c), 3.0) + (i == 0 ? 1.2 : 0) + (w.Length <= 2 ? 1 : 0));
            }
            foreach (char c in _alphabet.Letters)
                yield return (a + c + b, (i > 0 && w[i - 1] == c) || (b.Length > 0 && b[0] == c) ? 1.3 : i > 0 ? 1.7 : 3.0);
        }
        foreach (var (x, y) in _alphabet.Sounds)
            foreach (var (from, to) in new[] { (x, y), (y, x) })
                for (int k = w.IndexOf(from, StringComparison.Ordinal); k >= 0; k = w.IndexOf(from, k + 1, StringComparison.Ordinal))
                    yield return (w[..k] + to + w[(k + from.Length)..], 1.7);
    }
}

/// Loads each language's word list the first time it is needed.
public sealed class WordLists(string folder)
{
    readonly Dictionary<Language, SentenceSpeller?> _loaded = [];
    public SentenceSpeller? For(Language language)
    {
        lock (_loaded)
        {
            if (_loaded.TryGetValue(language, out var s)) return s;
            try { s = SentenceSpeller.Load(folder, language); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { s = null; }
            return _loaded[language] = s;
        }
    }
}
