using System.Numerics;
using System.Runtime.CompilerServices;

namespace FuzzyExplore.Fzf;

// A C# port of fzf's matching algorithms (github.com/junegunn/fzf, src/algo/algo.go, MIT license),
// configured for fzf's "path" scoring scheme, which is what fzf uses with its built-in file walker.
// That scheme's "pathname" tiebreak makes fzf match backward (forward = false): among equally
// good alignments the rightmost one wins, i.e. the one closest to the file name.

internal enum CharClass : byte { White, NonWord, Delimiter, Lower, Upper, Letter, Number }

/// <summary>Per-thread scratch buffers so matching never allocates.</summary>
internal sealed class MatchScratch
{
    public int[] H0 = new int[256], C0 = new int[256], B = new int[256];
    public int[] F = new int[64];
    public char[] T = new char[256];
    public int[] H = new int[4096], C = new int[4096];
    public char[] Text = new char[1024];

    public void EnsureN(int n)
    {
        if (H0.Length >= n) return;
        int size = (int)BitOperations.RoundUpToPowerOf2((uint)n);
        H0 = new int[size]; C0 = new int[size]; B = new int[size]; T = new char[size];
    }

    public void EnsureM(int m)
    {
        if (F.Length < m) F = new int[(int)BitOperations.RoundUpToPowerOf2((uint)m)];
    }

    public void EnsureMatrix(int cells)
    {
        if (H.Length >= cells) return;
        int size = (int)BitOperations.RoundUpToPowerOf2((uint)cells);
        H = new int[size]; C = new int[size];
    }

    public char[] EnsureText(int n)
    {
        if (Text.Length < n) Text = new char[(int)BitOperations.RoundUpToPowerOf2((uint)n)];
        return Text;
    }
}

internal static class Algo
{
    public const int ScoreMatch = 16;
    public const int ScoreGapStart = -3;
    public const int ScoreGapExtension = -1;
    public const int BonusBoundary = ScoreMatch / 2;
    public const int BonusNonWord = ScoreMatch / 2;
    public const int BonusCamel123 = BonusBoundary + ScoreGapExtension;
    public const int BonusConsecutive = -(ScoreGapStart + ScoreGapExtension);
    public const int BonusFirstCharMultiplier = 2;

    // "path" scheme
    public const int BonusBoundaryWhite = BonusBoundary;
    public const int BonusBoundaryDelimiter = BonusBoundary + 1;
    private const CharClass InitialClass = CharClass.Delimiter;

    private const long MaxMatrixCells = 1 << 20;

    private static readonly CharClass[] s_ascii = BuildAsciiClasses();
    private static readonly int[] s_bonus = BuildBonusMatrix();
    private static readonly int s_maxBonus = s_bonus.Max();

    private static CharClass[] BuildAsciiClasses()
    {
        var t = new CharClass[128];
        for (int i = 0; i < 128; i++)
        {
            char c = (char)i;
            t[i] = c switch
            {
                >= 'a' and <= 'z' => CharClass.Lower,
                >= 'A' and <= 'Z' => CharClass.Upper,
                >= '0' and <= '9' => CharClass.Number,
                ' ' or '\t' or '\n' or '\v' or '\f' or '\r' => CharClass.White,
                '\\' or '/' => CharClass.Delimiter,
                _ => CharClass.NonWord,
            };
        }
        return t;
    }

    private static int[] BuildBonusMatrix()
    {
        var m = new int[7 * 7];
        for (int p = 0; p < 7; p++)
            for (int c = 0; c < 7; c++)
                m[p * 7 + c] = BonusFor((CharClass)p, (CharClass)c);
        return m;
    }

    private static int BonusFor(CharClass prev, CharClass cls)
    {
        if (cls > CharClass.NonWord)
        {
            switch (prev)
            {
                case CharClass.White: return BonusBoundaryWhite;
                case CharClass.Delimiter: return BonusBoundaryDelimiter;
                case CharClass.NonWord: return BonusBoundary;
            }
        }
        if (prev == CharClass.Lower && cls == CharClass.Upper || prev != CharClass.Number && cls == CharClass.Number)
            return BonusCamel123;
        return cls switch
        {
            CharClass.NonWord or CharClass.Delimiter => BonusNonWord,
            CharClass.White => BonusBoundaryWhite,
            _ => 0,
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CharClass ClassOf(char c) => c < 128 ? s_ascii[c] : ClassOfNonAscii(c);

    private static CharClass ClassOfNonAscii(char c)
    {
        if (char.IsLower(c)) return CharClass.Lower;
        if (char.IsUpper(c)) return CharClass.Upper;
        if (char.IsNumber(c)) return CharClass.Number;
        if (char.IsLetter(c)) return CharClass.Letter;
        if (char.IsWhiteSpace(c)) return CharClass.White;
        return CharClass.NonWord;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Bonus(CharClass prev, CharClass cls) => s_bonus[(int)prev * 7 + (int)cls];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static char Fold(char c)
    {
        if (c < 128) return c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
        return char.ToLowerInvariant(c);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static char Unfold(char c)
    {
        if (c < 128) return c is >= 'a' and <= 'z' ? (char)(c - 32) : c;
        return char.ToUpperInvariant(c);
    }

    private static int BonusAt(ReadOnlySpan<char> text, int idx) =>
        idx == 0 ? Bonus(InitialClass, ClassOf(text[0])) : Bonus(ClassOf(text[idx - 1]), ClassOf(text[idx]));

    // ------------------------------------------------------------------------------------------
    // Dispatch
    // ------------------------------------------------------------------------------------------

    /// <summary>Runs one term against <paramref name="text"/>. Returns the score, or -1 when there is no match.</summary>
    public static int Run(Term term, ReadOnlySpan<char> text, MatchScratch s, List<int>? pos, out int begin, out int end)
    {
        int score = term.Type switch
        {
            TermType.Fuzzy => FuzzyMatchV2(term.CaseSensitive, text, term.Text, s, pos, out begin, out end),
            TermType.Exact => ExactMatch(term.CaseSensitive, false, text, term.Text, out begin, out end),
            TermType.ExactBoundary => ExactMatch(term.CaseSensitive, true, text, term.Text, out begin, out end),
            TermType.Prefix => PrefixMatch(term.CaseSensitive, text, term.Text, out begin, out end),
            TermType.Suffix => SuffixMatch(term.CaseSensitive, text, term.Text, out begin, out end),
            _ => EqualMatch(term.CaseSensitive, text, term.Text, out begin, out end),
        };
        if (score >= 0 && pos != null && term.Type != TermType.Fuzzy)
            for (int i = begin; i < end; i++) pos.Add(i);
        return score;
    }

    // ------------------------------------------------------------------------------------------
    // Fuzzy (fzf FuzzyMatchV2: modified Smith-Waterman, optimal alignment)
    // ------------------------------------------------------------------------------------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int IndexOfFolded(ReadOnlySpan<char> text, int from, char pc, bool caseSensitive)
    {
        var span = text.Slice(from);
        int i;
        if (!caseSensitive)
        {
            char up = Unfold(pc);
            i = up != pc ? span.IndexOfAny(pc, up) : span.IndexOf(pc);
        }
        else i = span.IndexOf(pc);
        return i < 0 ? -1 : i + from;
    }

    /// <summary>Quick check that all pattern chars appear in order; narrows the scan window like fzf's asciiFuzzyIndex.</summary>
    private static bool FuzzyIndex(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, bool cs, out int minIdx, out int maxIdx)
    {
        minIdx = maxIdx = -1;
        int idx = 0, firstIdx = 0, lastIdx = 0;
        for (int p = 0; p < pattern.Length; p++)
        {
            int found = IndexOfFolded(text, idx, pattern[p], cs);
            if (found < 0) return false;
            if (p == 0 && found > 0) firstIdx = found - 1; // step back for the right bonus
            lastIdx = found;
            idx = found + 1;
        }

        // last occurrence of the last pattern char bounds the window on the right
        char last = pattern[^1];
        char lastU = cs ? last : Unfold(last);
        var tail = text.Slice(lastIdx + 1);
        int k = lastU != last ? tail.LastIndexOfAny(last, lastU) : tail.LastIndexOf(last);
        minIdx = firstIdx;
        maxIdx = k >= 0 ? lastIdx + 1 + k + 1 : lastIdx + 1;
        return true;
    }

    public static unsafe int FuzzyMatchV2(bool cs, ReadOnlySpan<char> input, ReadOnlySpan<char> pattern, MatchScratch s, List<int>? pos, out int start, out int end)
    {
        start = end = -1;
        int M = pattern.Length;
        if (M == 0) { start = end = 0; return 0; }
        if (M > input.Length) return -1;

        if (!FuzzyIndex(input, pattern, cs, out int minIdx, out int maxIdx)) return -1;

        if (M == 1)
        {
            // Single character: the rightmost occurrence with the highest bonus wins. No matrix needed.
            char pc = pattern[0];
            char pu = cs ? pc : Unfold(pc);
            var span = input[..maxIdx];
            int best = -1, bestBonus = -1;
            while (true)
            {
                int k = pu != pc ? span.LastIndexOfAny(pc, pu) : span.LastIndexOf(pc);
                if (k < minIdx) break;
                int b = BonusAt(input, k);
                if (b > bestBonus)
                {
                    bestBonus = b;
                    best = k;
                    if (b >= s_maxBonus) break;
                }
                span = span[..k];
            }
            if (best < 0) return -1;
            start = best;
            end = best + 1;
            pos?.Add(best);
            return ScoreMatch + bestBonus * BonusFirstCharMultiplier;
        }

        int N = maxIdx - minIdx;

        if ((long)N * M > MaxMatrixCells)
            return FuzzyMatchV1(cs, input, pattern, pos, out start, out end);

        s.EnsureN(N);
        s.EnsureM(M);
        int[] H0 = s.H0, C0 = s.C0, B = s.B, F = s.F;
        char[] T = s.T;
        input.Slice(minIdx, N).CopyTo(T);

        // Phase 2: bonus per position, first-row scores, first occurrence of each pattern char
        int maxScore = 0, maxScorePos = 0;
        int pidx = 0, lastIdx = 0;
        char pchar0 = pattern[0], pchar = pattern[0];
        int prevH0 = 0;
        CharClass prevClass = InitialClass;
        bool inGap = false;
        fixed (char* tp = T)
        fixed (int* h0 = H0, c0 = C0, bp = B, fp = F, bonusTab = s_bonus)
        fixed (CharClass* ascii = s_ascii)
        {
            for (int off = 0; off < N; off++)
            {
                char ch = tp[off];
                CharClass cls;
                if (ch < 128)
                {
                    cls = ascii[ch];
                    if (!cs && cls == CharClass.Upper) { ch = (char)(ch + 32); tp[off] = ch; }
                }
                else
                {
                    cls = ClassOfNonAscii(ch);
                    if (!cs && cls == CharClass.Upper) { ch = char.ToLowerInvariant(ch); tp[off] = ch; }
                }

                int bonus = bonusTab[(int)prevClass * 7 + (int)cls];
                bp[off] = bonus;
                prevClass = cls;

                if (ch == pchar)
                {
                    if (pidx < M)
                    {
                        fp[pidx] = off;
                        pidx++;
                        pchar = pattern[Math.Min(pidx, M - 1)];
                    }
                    lastIdx = off;
                }

                int h;
                if (ch == pchar0)
                {
                    h = ScoreMatch + bonus * BonusFirstCharMultiplier;
                    c0[off] = 1;
                    inGap = false;
                }
                else
                {
                    h = Math.Max(prevH0 + (inGap ? ScoreGapExtension : ScoreGapStart), 0);
                    c0[off] = 0;
                    inGap = true;
                }
                h0[off] = h;
                prevH0 = h;
            }
        }

        if (pidx != M) return -1;

        // Phase 3: fill the score matrix H (no omission allowed)
        int f0 = F[0];
        int width = lastIdx - f0 + 1;
        int cells = width * M;
        s.EnsureMatrix(cells);
        int[] H = s.H, C = s.C;
        Array.Copy(H0, f0, H, 0, width);
        Array.Copy(C0, f0, C, 0, width);

        fixed (char* tp = T)
        fixed (int* hp = H, cp = C, bp = B)
        {
            for (int row = 1; row < M; row++)
            {
                int f = F[row];
                char pc = pattern[row];
                int len = lastIdx - f + 1;
                bool gap = false;
                bool lastRow = row == M - 1;
                int* hRow = hp + row * width + (f - f0);   // H[row][f - f0 ...]
                int* cRow = cp + row * width + (f - f0);
                int* hDiag = hRow - width - 1;            // H[row - 1][f - f0 - 1 ...]
                int* cDiag = cRow - width - 1;
                char* tRow = tp + f;
                int* bRow = bp + f;
                hRow[-1] = 0;

                for (int k = 0; k < len; k++)
                {
                    int s1 = 0, consecutive = 0;
                    int s2 = hRow[k - 1] + (gap ? ScoreGapExtension : ScoreGapStart);

                    if (pc == tRow[k])
                    {
                        s1 = hDiag[k] + ScoreMatch;
                        int b = bRow[k];
                        consecutive = cDiag[k] + 1;
                        if (consecutive > 1)
                        {
                            int fb = bRow[k - consecutive + 1];
                            if (b >= BonusBoundary && b > fb) consecutive = 1; // break consecutive chunk
                            else b = Math.Max(b, Math.Max(BonusConsecutive, fb));
                        }
                        if (s1 + b < s2) { s1 += bRow[k]; consecutive = 0; }
                        else s1 += b;
                    }
                    cRow[k] = consecutive;

                    gap = s1 < s2;
                    int score = Math.Max(Math.Max(s1, s2), 0);
                    if (lastRow && score >= maxScore) { maxScore = score; maxScorePos = k + f; }
                    hRow[k] = score;
                }
            }
        }

        // Phase 4: backtrace. Gives highlight positions and the exact start offset,
        // which fzf's "pathname" tiebreak depends on.
        int j = maxScorePos;
        {
            int i = M - 1;
            bool preferMatch = true;
            while (true)
            {
                int I = i * width;
                int j0 = j - f0;
                int sc = H[I + j0];
                int s1 = 0, s2 = 0;
                if (i > 0 && j >= F[i]) s1 = H[I - width + j0 - 1];
                if (j > F[i]) s2 = H[I + j0 - 1];

                if (sc > s1 && (sc > s2 || sc == s2 && preferMatch))
                {
                    pos?.Add(j + minIdx);
                    if (i == 0) break;
                    i--;
                }
                // cells left of F[i+1] in the next row were never written this call: treat them as 0
                preferMatch = C[I + j0] > 1 || i + 1 < M && j + 1 >= F[i + 1] && C[I + width + j0 + 1] > 0;
                j--;
            }
        }

        start = minIdx + j;
        end = minIdx + maxScorePos + 1;
        return maxScore;
    }

    /// <summary>Greedy fallback for very long inputs (fzf FuzzyMatchV1, backward).</summary>
    public static int FuzzyMatchV1(bool cs, ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, List<int>? pos, out int start, out int end)
    {
        start = end = -1;
        int M = pattern.Length;
        int pidx = M - 1, sidx = -1, eidx = -1;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            char ch = cs ? text[i] : Fold(text[i]);
            if (ch == pattern[pidx])
            {
                if (eidx < 0) eidx = i + 1;
                if (--pidx < 0) { sidx = i; break; }
            }
        }
        if (sidx < 0) return -1;

        pidx = 0;
        for (int i = sidx; i < eidx; i++)
        {
            char ch = cs ? text[i] : Fold(text[i]);
            if (ch == pattern[pidx] && ++pidx == M) { eidx = i + 1; break; }
        }

        start = sidx;
        end = eidx;
        return CalculateScore(cs, text, pattern, sidx, eidx, pos);
    }

    public static int CalculateScore(bool cs, ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, int sidx, int eidx, List<int>? pos)
    {
        int pidx = 0, score = 0, consecutive = 0, firstBonus = 0;
        bool inGap = false;
        CharClass prevClass = sidx > 0 ? ClassOf(text[sidx - 1]) : InitialClass;
        for (int idx = sidx; idx < eidx && pidx < pattern.Length; idx++)
        {
            char ch = text[idx];
            CharClass cls = ClassOf(ch);
            if (!cs) ch = Fold(ch);
            if (ch == pattern[pidx])
            {
                pos?.Add(idx);
                score += ScoreMatch;
                int bonus = Bonus(prevClass, cls);
                if (consecutive == 0) firstBonus = bonus;
                else
                {
                    if (bonus >= BonusBoundary && bonus > firstBonus) firstBonus = bonus;
                    bonus = Math.Max(Math.Max(bonus, firstBonus), BonusConsecutive);
                }
                score += pidx == 0 ? bonus * BonusFirstCharMultiplier : bonus;
                inGap = false;
                consecutive++;
                pidx++;
            }
            else
            {
                score += inGap ? ScoreGapExtension : ScoreGapStart;
                inGap = true;
                consecutive = 0;
                firstBonus = 0;
            }
            prevClass = cls;
        }
        return score;
    }

    // ------------------------------------------------------------------------------------------
    // Exact / prefix / suffix / equal
    // ------------------------------------------------------------------------------------------

    public static int ExactMatch(bool cs, bool boundary, ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, out int sidx, out int eidx)
    {
        sidx = eidx = -1;
        int M = pattern.Length;
        if (M == 0) { sidx = eidx = 0; return 0; }
        if (text.Length < M) return -1;

        // scan occurrences right to left; the first one with the best start bonus wins
        var cmp = cs ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int best = -1, bestBonus = -1, to = text.Length;
        while (to >= M)
        {
            int i = text.Slice(0, to).LastIndexOf(pattern, cmp);
            if (i < 0) break;
            int bonus = BonusAt(text, i);
            bool ok = true;
            if (boundary)
            {
                ok = bonus >= BonusBoundary
                     && (i == 0 || ClassOf(text[i - 1]) <= CharClass.Delimiter)
                     && (i + M == text.Length || ClassOf(text[i + M]) <= CharClass.Delimiter);
            }
            if (ok && bonus > bestBonus)
            {
                best = i;
                bestBonus = bonus;
                if (bonus >= BonusBoundary) break;
            }
            to = i + M - 1; // next candidate starts before i (overlaps allowed)
        }
        if (best < 0) return -1;

        sidx = best;
        eidx = best + M;
        if (boundary)
        {
            // Underscore boundaries rank lower than other boundary types
            int score = bestBonus;
            int deduct = bestBonus - BonusBoundary + 1;
            if (sidx > 0 && text[sidx - 1] == '_') { score -= deduct + 1; deduct = 1; }
            if (eidx < text.Length && text[eidx] == '_') score -= deduct;
            return score + ScoreMatch * M + BonusBoundaryWhite * (M + 1);
        }
        return CalculateScore(cs, text, pattern, sidx, eidx, null);
    }

    public static int PrefixMatch(bool cs, ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, out int sidx, out int eidx)
    {
        sidx = eidx = -1;
        int M = pattern.Length;
        int trim = 0;
        if (!char.IsWhiteSpace(pattern[0]))
            while (trim < text.Length && char.IsWhiteSpace(text[trim])) trim++;
        if (text.Length - trim < M) return -1;
        if (!text.Slice(trim, M).Equals(pattern, cs ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) return -1;
        sidx = trim;
        eidx = trim + M;
        return CalculateScore(cs, text, pattern, sidx, eidx, null);
    }

    public static int SuffixMatch(bool cs, ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, out int sidx, out int eidx)
    {
        sidx = eidx = -1;
        int M = pattern.Length;
        int trimmed = text.Length;
        if (!char.IsWhiteSpace(pattern[^1]))
            while (trimmed > 0 && char.IsWhiteSpace(text[trimmed - 1])) trimmed--;
        if (trimmed < M) return -1;
        int diff = trimmed - M;
        if (!text.Slice(diff, M).Equals(pattern, cs ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) return -1;
        sidx = diff;
        eidx = trimmed;
        return CalculateScore(cs, text, pattern, sidx, eidx, null);
    }

    public static int EqualMatch(bool cs, ReadOnlySpan<char> text, ReadOnlySpan<char> pattern, out int sidx, out int eidx)
    {
        sidx = eidx = -1;
        int M = pattern.Length;
        int lead = 0, trail = text.Length;
        if (!char.IsWhiteSpace(pattern[0]))
            while (lead < text.Length && char.IsWhiteSpace(text[lead])) lead++;
        if (!char.IsWhiteSpace(pattern[^1]))
            while (trail > lead && char.IsWhiteSpace(text[trail - 1])) trail--;
        if (trail - lead != M) return -1;
        if (!text.Slice(lead, M).Equals(pattern, cs ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) return -1;
        sidx = lead;
        eidx = trail;
        return (ScoreMatch + BonusBoundaryWhite) * M + (BonusFirstCharMultiplier - 1) * BonusBoundaryWhite;
    }
}
