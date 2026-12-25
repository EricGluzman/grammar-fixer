using System.Collections.Concurrent;
using Anthropic.Exceptions;

namespace GrammarFixer.Core;

public enum HebrewStatus { Ok, NoKey, KeyRejected, Unavailable }

/// Picks the checker for each sentence and remembers results in memory only.
public sealed class GrammarService(LanguageToolChecker offline, Func<IHebrewModel?> hebrewModel, Func<HebrewOfflineChecker?>? hebrewOffline = null)
{
    const int MaxSentence = 1500;
    readonly ConcurrentDictionary<string, IReadOnlyList<Issue>> _known = new();
    // After a fix, until the changed sentence has been checked: the mistakes that are still in it.
    readonly ConcurrentDictionary<string, IReadOnlyList<Issue>> _remaining = new();
    // Sentences without telling words such as "the" or "les", once it is clear which language they are.
    readonly ConcurrentDictionary<string, Language> _latin = new();
    const double ClearlyEnglish = -3.5, AboutTheSame = 0.3;
    Language _lastLatin = Language.English;

    public HebrewStatus Hebrew { get; private set; } = HebrewStatus.Ok;
    public bool EngineOk { get; private set; } = true;

    public bool TryGet(string sentence, out IReadOnlyList<Issue> issues) => _known.TryGetValue(sentence, out issues!) || _remaining.TryGetValue(sentence, out issues!);

    /// False while there is no result, or only the mistakes left over from before a fix.
    public bool IsChecked(string sentence) => _known.ContainsKey(sentence);

    /// Call when a mistake is being fixed, so that the other mistakes in the sentence stay marked meanwhile.
    public void Fixing(string sentence, Issue issue)
    {
        if (issue.Replacement is not { } fix || !TryGet(sentence, out var issues)) return;
        int end = issue.Start + issue.Length, shift = fix.Length - issue.Length;
        string text = sentence[..issue.Start] + fix + sentence[end..];
        if (_remaining.Count > 500) _remaining.Clear();
        _remaining[text] = [.. issues.Where(i => i.Start + i.Length <= issue.Start), .. issues.Where(i => i != issue && i.Start >= end).Select(i => i with { Start = i.Start + shift })];
        if (_latin.TryGetValue(sentence, out var language)) _latin[text] = language;
    }

    /// Drops remembered results, after the way of checking changed.
    public void Forget() { _known.Clear(); _remaining.Clear(); }

    /// Never throws for a checker that is down: it returns no issues and the sentence is tried again later.
    public async Task<IReadOnlyList<Issue>> CheckAsync(string sentence, CancellationToken cancel)
    {
        if (_known.TryGetValue(sentence, out var known)) return known;
        if (_known.Count > 2000) _known.Clear();
        var language = LanguageDetector.Detect(sentence);
        IReadOnlyList<Issue>? result = language == Language.None || sentence.Length > MaxSentence ? []
            : language == Language.Hebrew ? await CheckHebrew(sentence, cancel)
            : await CheckOffline(sentence, language, cancel);
        if (result == null) return [];
        _known[sentence] = result;
        _remaining.TryRemove(sentence, out _);
        return result;
    }

    async Task<IReadOnlyList<Issue>?> CheckOffline(string sentence, Language language, CancellationToken cancel)
    {
        try
        {
            IReadOnlyList<Issue> result;
            if (language == Language.LatinUnsure && !_latin.TryGetValue(sentence, out language))
            {
                (language, result) = await EnglishOrFrench(sentence, cancel);
                if (_latin.Count > 2000) _latin.Clear();
                _latin[sentence] = language;
            }
            else
            {
                if (language != Language.Russian) _lastLatin = language;
                result = await offline.CheckAsync(sentence, language, cancel);
            }
            EngineOk = true;
            return result;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested) { EngineOk = false; return null; }
    }

    async Task<(Language, IReadOnlyList<Issue>)> EnglishOrFrench(string sentence, CancellationToken cancel)
    {
        var en = await offline.TryAsync(sentence, Language.English, cancel);
        if (en?.Believable is > ClearlyEnglish and < 0 && _lastLatin == Language.English) return (Language.English, en.Issues);
        var fr = await offline.TryAsync(sentence, Language.French, cancel);
        if (en == null && fr == null) return (_lastLatin, []);
        if (en == null) return (Language.French, fr!.Issues);
        if (fr == null) return (Language.English, en.Issues);
        // The language the sentence looks more like; if that says nothing, the one with fewer mistakes, then the one used last.
        double better = en.Believable - fr.Believable;
        int fewer = fr.Issues.Count - en.Issues.Count;
        bool english = Math.Abs(better) > AboutTheSame ? better > 0 : fewer != 0 ? fewer > 0 : _lastLatin == Language.English;
        return english ? (Language.English, en.Issues) : (Language.French, fr.Issues);
    }

    async Task<IReadOnlyList<Issue>?> CheckHebrew(string sentence, CancellationToken cancel)
    {
        if (hebrewModel() is not { } model)
        {
            // Without AI: checked on this PC.
            if (hebrewOffline?.Invoke() is not { } local) { Hebrew = HebrewStatus.NoKey; return null; }
            Hebrew = HebrewStatus.Ok;
            return local.Check(sentence);
        }
        try
        {
            string? corrected = await model.CorrectAsync(sentence, cancel);
            Hebrew = HebrewStatus.Ok;
            return corrected == null ? [] : WordDiff.Issues(sentence, corrected.Trim(), "תיקון מוצע");
        }
        catch (Exception e) when (e is AnthropicUnauthorizedException or AnthropicForbiddenException) { Hebrew = HebrewStatus.KeyRejected; return null; }
        catch (Exception) when (!cancel.IsCancellationRequested) { Hebrew = HebrewStatus.Unavailable; return null; }
    }
}
