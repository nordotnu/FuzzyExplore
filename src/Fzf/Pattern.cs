using System.Runtime.CompilerServices;

namespace FuzzyExplore.Fzf;

internal enum TermType : byte { Fuzzy, Exact, ExactBoundary, Prefix, Suffix, Equal }

internal sealed record Term(TermType Type, bool Inverse, string Text, bool CaseSensitive, ulong Mask);

/// <summary>
/// fzf "extended search" query: space separated terms are ANDed, <c>|</c> ORs terms,
/// <c>'exact</c>, <c>'boundary'</c>, <c>^prefix</c>, <c>suffix$</c>, <c>^equal$</c>, <c>!negate</c>. Smart case.
/// </summary>
internal sealed class Pattern
{
    public string Query { get; }
    public Term[][] Sets { get; }

    /// <summary>Characters every matching item must contain (from single, non-negated terms).</summary>
    public ulong RequiredMask { get; }

    public bool IsEmpty => Sets.Length == 0;

    private Pattern(string query, Term[][] sets)
    {
        Query = query;
        Sets = sets;
        ulong mask = 0;
        foreach (var set in sets)
            if (set.Length == 1 && !set[0].Inverse) mask |= set[0].Mask;
        RequiredMask = mask;
    }

    public static readonly Pattern Empty = new("", []);

    public static Pattern Parse(string query)
    {
        string q = query.TrimStart(' ');
        while (q.EndsWith(' ') && !q.EndsWith("\\ ", StringComparison.Ordinal)) q = q[..^1];
        if (q.Length == 0) return new Pattern(query, []);

        q = q.Replace("\\ ", "\t", StringComparison.Ordinal);
        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var sets = new List<Term[]>();
        var set = new List<Term>();
        bool switchSet = false;

        foreach (var token in tokens)
        {
            var type = TermType.Fuzzy;
            bool inv = false;
            string text = token.Replace('\t', ' ');
            string lower = text.ToLowerInvariant();
            bool caseSensitive = text != lower; // smart case
            if (!caseSensitive) text = lower;

            if (set.Count > 0 && text == "|")
            {
                switchSet = false;
                continue;
            }

            if (text.StartsWith('!'))
            {
                inv = true;
                type = TermType.Exact;
                text = text[1..];
            }

            if (text != "$" && text.EndsWith('$'))
            {
                type = TermType.Suffix;
                text = text[..^1];
            }

            if (text.Length > 2 && text.StartsWith('\'') && text.EndsWith('\''))
            {
                type = TermType.ExactBoundary;
                text = text[1..^1];
            }
            else if (text.StartsWith('\''))
            {
                type = inv ? TermType.Fuzzy : TermType.Exact; // flip exactness
                text = text[1..];
            }
            else if (text.StartsWith('^'))
            {
                type = type == TermType.Suffix ? TermType.Equal : TermType.Prefix;
                text = text[1..];
            }

            if (text.Length > 0)
            {
                if (switchSet)
                {
                    sets.Add([.. set]);
                    set.Clear();
                }
                set.Add(new Term(type, inv, text, caseSensitive, CharMask.Of(text)));
                switchSet = true;
            }
        }
        if (set.Count > 0) sets.Add([.. set]);
        return new Pattern(query, [.. sets]);
    }

    /// <summary>
    /// True when every item matching <paramref name="next"/> is guaranteed to also match <paramref name="prev"/>,
    /// so the previous result set can be searched instead of the whole index.
    /// </summary>
    public static bool IsRefinement(string prev, string next)
    {
        if (!next.StartsWith(prev, StringComparison.Ordinal)) return false;
        if (prev.AsSpan().IndexOfAny('!', '|') >= 0) return false;
        if (prev.Length > 0 && prev[^1] is '$' or '\'' or '\\') return false;
        return true;
    }

    /// <summary>Matches all term sets. Score is the sum of per-term scores (like fzf).</summary>
    public bool Match(ReadOnlySpan<char> text, MatchScratch s, out int totalScore, out int minBegin)
    {
        totalScore = 0;
        minBegin = int.MaxValue;
        foreach (var set in Sets)
        {
            bool matched = false;
            int setScore = 0, setBegin = int.MaxValue;
            foreach (var term in set)
            {
                int score = Algo.Run(term, text, s, null, out int b, out _);
                if (score >= 0)
                {
                    if (term.Inverse) continue;
                    setScore = score;
                    setBegin = b;
                    matched = true;
                    break;
                }
                if (term.Inverse)
                {
                    setScore = 0;
                    matched = true;
                }
            }
            if (!matched) return false;
            totalScore += setScore;
            if (setBegin < minBegin) minBegin = setBegin;
        }
        if (minBegin == int.MaxValue) minBegin = 0;
        return true;
    }

    /// <summary>Character positions to highlight (union over all matching, non-negated terms).</summary>
    public void Positions(ReadOnlySpan<char> text, MatchScratch s, List<int> pos)
    {
        pos.Clear();
        foreach (var set in Sets)
        {
            foreach (var term in set)
            {
                if (term.Inverse) continue;
                int before = pos.Count;
                int score = Algo.Run(term, text, s, pos, out _, out _);
                if (score >= 0) break;
                if (pos.Count > before) pos.RemoveRange(before, pos.Count - before);
            }
        }
    }
}

/// <summary>64-bit "which characters occur" signature used to reject non-matching items without running the matcher.</summary>
internal static class CharMask
{
    private static readonly ulong[] s_bits = Build();

    private static ulong[] Build()
    {
        var t = new ulong[128];
        for (int i = 0; i < 128; i++)
        {
            char c = (char)i;
            int bit = c switch
            {
                >= 'a' and <= 'z' => c - 'a',
                >= 'A' and <= 'Z' => c - 'A',
                >= '0' and <= '9' => 26 + (c - '0'),
                '.' => 36,
                '_' => 37,
                '-' => 38,
                ' ' => 39,
                '\\' => 40,
                _ => 41 + (c % 22),
            };
            t[i] = 1UL << bit;
        }
        return t;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Bit(char c) => c < 128 ? s_bits[c] : 1UL << 63;

    public static ulong Of(ReadOnlySpan<char> s)
    {
        ulong m = 0;
        foreach (char c in s) m |= Bit(c);
        return m;
    }
}
