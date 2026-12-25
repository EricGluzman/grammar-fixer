using System.Collections.Concurrent;
using Anthropic.Exceptions;

namespace GrammarFixer.Core;

public enum HebrewStatus { Ok, NoKey, KeyRejected, Unavailable }

/// Picks the checker for each sentence and remembers results in memory only.
public sealed class GrammarService(LanguageToolChecker offline, Func<IHebrewModel?> hebrewModel, Func<HebrewOfflineChecker?>? hebrewOffline = null)
{
    const int MaxSentence = 1500;
    readonly ConcurrentDictionary<string, IReadOnlyList<Issue>> _known = new();
    Language _lastLatin = Language.English;

    public HebrewStatus Hebrew { get; private set; } = HebrewStatus.Ok;
    public bool EngineOk { get; private set; } = true;

    public bool TryGet(string sentence, out IReadOnlyList<Issue> issues) => _known.TryGetValue(sentence, out issues!);

    /// Drops remembered results, after the way of checking changed.
    public void Forget() => _known.Clear();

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
        return result;
    }

    async Task<IReadOnlyList<Issue>?> CheckOffline(string sentence, Language language, CancellationToken cancel)
    {
        try
        {
            IReadOnlyList<Issue> result;
            if (language == Language.LatinUnsure)
            {
                // Could be either: the language with fewer mistakes is the right one.
                var en = await offline.TryAsync(sentence, Language.English, cancel);
                var fr = await offline.TryAsync(sentence, Language.French, cancel);
                result = en == null || fr == null ? en ?? fr ?? []
                    : en.Count < fr.Count || (en.Count == fr.Count && _lastLatin == Language.English) ? en : fr;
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
