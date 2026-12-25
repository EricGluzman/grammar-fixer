using System.Text.RegularExpressions;

namespace GrammarFixer.Core;

/// Turns "original -> corrected sentence" into separate small fixes.
public static partial class WordDiff
{
    public static List<Issue> Issues(string original, string corrected, string message)
    {
        if (original == corrected) return [];
        var a = Tokens(original);
        var b = Tokens(corrected);
        var hunks = Hunks(a, b);

        // Changes separated only by a space are one fix.
        for (int i = hunks.Count - 1; i > 0; i--)
        {
            var (p, n) = (hunks[i - 1], hunks[i]);
            if (string.Concat(a[p.A1..n.A0]).Trim().Length == 0) { hunks[i - 1] = (p.A0, n.A1, p.B0, n.B1); hunks.RemoveAt(i); }
        }

        // Too much changed: that is a rewrite, not a correction.
        int words = a.Count(IsWord), changed = hunks.Sum(h => a[h.A0..h.A1].Count(IsWord));
        if (words >= 4 && changed * 2 > words) return [];

        var issues = new List<Issue>();
        foreach (var h in hunks)
        {
            var (a0, a1, b0, b1) = h;
            // A pure insertion or removal has nothing of its own to underline: take in the word next to it.
            if (string.Concat(a[a0..a1]).Trim().Length == 0 || string.Concat(b[b0..b1]).Trim().Length == 0)
            {
                if (a0 > 0) do { a0--; b0--; } while (a0 > 0 && string.IsNullOrWhiteSpace(a[a0]));
                else while (a1 < a.Length) { a1++; b1++; if (!string.IsNullOrWhiteSpace(a[a1 - 1])) break; }
            }
            string from = string.Concat(a[a0..a1]), to = string.Concat(b[b0..b1]);
            int start = a[..a0].Sum(t => t.Length);
            // Leave shared outer spaces out of the mark.
            while (from.Length > 0 && to.Length > 0 && char.IsWhiteSpace(from[0]) && from[0] == to[0]) { from = from[1..]; to = to[1..]; start++; }
            while (from.Length > 0 && to.Length > 0 && char.IsWhiteSpace(from[^1]) && from[^1] == to[^1]) { from = from[..^1]; to = to[..^1]; }
            if (from.Trim().Length == 0) return [];
            issues.Add(new Issue(start, from.Length, from, to, message));
        }
        // Two fixes that ended up sharing a word cannot be applied one by one.
        for (int i = 1; i < issues.Count; i++)
            if (issues[i].Start < issues[i - 1].Start + issues[i - 1].Length) return [];
        return issues;
    }

    static bool IsWord(string t) => char.IsLetterOrDigit(t[0]);
    static string[] Tokens(string s) => Token().Matches(s).Select(m => m.Value).ToArray();

    // Hebrew words may contain geresh, gershayim or straight quotes: צה"ל
    [GeneratedRegex(@"[\p{L}\p{M}\p{Nd}]+(?:['""’׳״\-־][\p{L}\p{M}\p{Nd}]+)*|\s|.", RegexOptions.Singleline)]
    private static partial Regex Token();

    static List<(int A0, int A1, int B0, int B1)> Hunks(string[] a, string[] b)
    {
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
            for (int j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var hunks = new List<(int, int, int, int)>();
        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y]) { x++; y++; continue; }
            int x0 = x, y0 = y;
            while ((x < a.Length || y < b.Length) && !(x < a.Length && y < b.Length && a[x] == b[y]))
            {
                if (y >= b.Length || (x < a.Length && lcs[x + 1, y] >= lcs[x, y + 1])) x++; else y++;
            }
            hunks.Add((x0, x, y0, y));
        }
        return hunks;
    }
}
