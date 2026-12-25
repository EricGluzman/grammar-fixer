namespace GrammarFixer.Core;

/// One mistake inside a sentence. Replacement is null when there is no automatic fix.
public sealed record Issue(int Start, int Length, string Original, string? Replacement, string Message);
