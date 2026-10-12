using System.Buffers;
using System.Diagnostics;
using FuzzyExplore.Fzf;
using FuzzyExplore.Indexing;

namespace FuzzyExplore.Search;

internal enum Filter { All, Files, Folders }

internal sealed record SearchRequest(FileIndex Index, string Query, Filter Filter, int MaxResults);

internal sealed class SearchSnapshot
{
    public required FileIndex Index { get; init; }
    public required Pattern Pattern { get; init; }
    public required string Query { get; init; }
    public required Filter Filter { get; init; }
    public required int[] Top { get; init; }        // entry ids, best first
    public required int MatchCount { get; init; }
    public required int Total { get; init; }        // entries in scope (respecting the filter)
    public required bool IndexComplete { get; init; }
    public double ElapsedMs { get; init; }
}

/// <summary>
/// Runs searches on a background thread. Only the latest request matters: older in-flight work is abandoned.
/// Keeps the previous result so that typing more characters only re-checks the previous matches,
/// and newly indexed entries are matched incrementally while the walker is still running.
/// </summary>
internal sealed class SearchEngine : IDisposable
{
    private const int ChunkSize = 4096;
    private const int ParallelThreshold = 16_384;

    private sealed class State
    {
        public required FileIndex Index;
        public required string Query;
        public required Filter Filter;
        public required Pattern Pattern;
        public required int Scanned;        // entries [0, Scanned) have been considered
        public required bool IndexComplete;
        public int[]? Matched;              // pooled; null for an empty pattern
        public int MatchedCount;
        public ulong[] TopRanks = [];
        public required SearchSnapshot Snapshot;
    }

    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private SearchRequest? _pending;
    private int _generation;
    private volatile bool _disposed;
    private State? _last;

    [ThreadStatic] private static MatchScratch? t_scratch;

    public event Action<SearchSnapshot>? Completed;

    public SearchEngine()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "FuzzyExplore search" };
        _thread.Start();
    }

    public void Submit(SearchRequest request)
    {
        lock (_gate)
        {
            _pending = request;
            _generation++;
        }
        _wake.Set();
    }

    /// <summary>Synchronous search on the calling thread (benchmarks only; don't mix with <see cref="Submit"/>).</summary>
    public SearchSnapshot? RunSync(SearchRequest request) => Run(request, Volatile.Read(ref _generation));

    public void Dispose()
    {
        _disposed = true;
        _wake.Set();
    }

    private void Loop()
    {
        while (!_disposed)
        {
            _wake.WaitOne();
            while (true)
            {
                SearchRequest? request;
                int gen;
                lock (_gate)
                {
                    request = _pending;
                    _pending = null;
                    gen = _generation;
                }
                if (request == null || _disposed) break;

                SearchSnapshot? snapshot = null;
                try { snapshot = Run(request, gen); }
                catch { /* never let the search thread die */ }

                if (snapshot != null && gen == Volatile.Read(ref _generation))
                    Completed?.Invoke(snapshot);
            }
        }
    }

    private bool Stale(int gen) => gen != Volatile.Read(ref _generation);

    private SearchSnapshot? Run(SearchRequest r, int gen)
    {
        var sw = Stopwatch.StartNew();
        var index = r.Index;
        bool complete = index.IsComplete; // read before Count: if complete, Count is final
        int count = index.Count;
        var prev = _last;

        bool sameScope = prev != null && prev.Index == index && prev.Filter == r.Filter;
        bool sameQuery = sameScope && prev!.Query == r.Query;
        if (sameQuery && prev!.Scanned == count && prev.IndexComplete == complete)
            return prev.Snapshot; // nothing new

        var pattern = sameQuery ? prev!.Pattern : Pattern.Parse(r.Query);
        int folders = Math.Min(index.FolderCount, count);
        int total = r.Filter switch
        {
            Filter.Files => count - folders,
            Filter.Folders => folders,
            _ => count,
        };

        // ---- empty query: first N entries in walk order ----------------------------------
        if (pattern.IsEmpty)
        {
            var top = new List<int>(Math.Min(r.MaxResults, count));
            for (int i = 0; i < count && top.Count < r.MaxResults; i++)
                if (PassesFilter(index[i].Flags, r.Filter)) top.Add(i);

            var snap = new SearchSnapshot
            {
                Index = index, Pattern = pattern, Query = r.Query, Filter = r.Filter,
                Top = [.. top], MatchCount = total, Total = total, IndexComplete = complete,
                ElapsedMs = sw.Elapsed.TotalMilliseconds,
            };
            Replace(new State
            {
                Index = index, Query = r.Query, Filter = r.Filter, Pattern = pattern,
                Scanned = count, IndexComplete = complete, Snapshot = snap,
            });
            return snap;
        }

        // ---- choose candidates -------------------------------------------------------------
        int[]? candidates = null;
        int candidateCount = 0;
        int tailStart = 0;
        ulong[]? carriedTop = null;
        int[]? carriedMatched = null;
        int carriedCount = 0;

        if (sameQuery)
        {
            // same query, index grew: only look at the new entries and merge
            tailStart = prev!.Scanned;
            carriedTop = prev.TopRanks;
            carriedMatched = prev.Matched;
            carriedCount = prev.MatchedCount;
        }
        else if (prev != null && prev.Index == index && prev.Matched != null && !prev.Pattern.IsEmpty
                 && (prev.Filter == r.Filter || prev.Filter == Filter.All)
                 && Pattern.IsRefinement(prev.Query, r.Query))
        {
            // typed more characters: search within the previous matches (+ anything indexed since)
            candidates = prev.Matched;
            candidateCount = prev.MatchedCount;
            tailStart = prev.Scanned;
        }

        var result = Scan(index, pattern, r.Filter, candidates, candidateCount, tailStart, count, r.MaxResults, gen);
        if (result == null) return null; // superseded

        var (newMatched, newCount, newTop) = result.Value;

        int[] matched;
        int matchedCount;
        ulong[] topRanks;
        if (carriedMatched != null)
        {
            matchedCount = carriedCount + newCount;
            matched = ArrayPool<int>.Shared.Rent(Math.Max(1, matchedCount));
            Array.Copy(carriedMatched, matched, carriedCount);
            Array.Copy(newMatched, 0, matched, carriedCount, newCount);
            ArrayPool<int>.Shared.Return(newMatched);
            topRanks = MergeTop(carriedTop!, newTop, r.MaxResults);
        }
        else
        {
            matched = newMatched;
            matchedCount = newCount;
            topRanks = newTop;
        }

        var ids = new int[topRanks.Length];
        for (int i = 0; i < ids.Length; i++) ids[i] = (int)(topRanks[i] & 0xFFFFFF);

        var snapshot = new SearchSnapshot
        {
            Index = index, Pattern = pattern, Query = r.Query, Filter = r.Filter,
            Top = ids, MatchCount = matchedCount, Total = total, IndexComplete = complete,
            ElapsedMs = sw.Elapsed.TotalMilliseconds,
        };

        Replace(new State
        {
            Index = index, Query = r.Query, Filter = r.Filter, Pattern = pattern,
            Scanned = count, IndexComplete = complete,
            Matched = matched, MatchedCount = matchedCount, TopRanks = topRanks,
            Snapshot = snapshot,
        });
        return snapshot;
    }

    private void Replace(State next)
    {
        var old = _last;
        _last = next;
        if (old?.Matched != null && old.Matched != next.Matched)
            ArrayPool<int>.Shared.Return(old.Matched);
    }

    private static bool PassesFilter(EntryFlags flags, Filter filter) => filter switch
    {
        Filter.Files => (flags & EntryFlags.Directory) == 0,
        Filter.Folders => (flags & EntryFlags.Directory) != 0,
        _ => true,
    };

    /// <summary>Lower rank = better. Score, then pathname tiebreak, then length, then walk order (fzf's path scheme).</summary>
    private static ulong MakeRank(int score, int tie, int length, int id) =>
        ((ulong)(0xFFFF - Math.Clamp(score, 0, 0xFFFF)) << 48)
        | ((ulong)Math.Min(tie, 0xFFF) << 36)
        | ((ulong)Math.Min(length, 0xFFF) << 24)
        | ((uint)id & 0xFFFFFF);

    private sealed class Local
    {
        public int[] Matched = ArrayPool<int>.Shared.Rent(1024);
        public int Count;
        public TopK Top = null!;

        public void Add(int id)
        {
            if (Count == Matched.Length)
            {
                var bigger = ArrayPool<int>.Shared.Rent(Matched.Length * 2);
                Array.Copy(Matched, bigger, Count);
                ArrayPool<int>.Shared.Return(Matched);
                Matched = bigger;
            }
            Matched[Count++] = id;
        }
    }

    private (int[] Matched, int Count, ulong[] Top)? Scan(
        FileIndex index, Pattern pattern, Filter filter,
        int[]? candidates, int candidateCount, int tailStart, int tailEnd, int k, int gen)
    {
        long totalWork = candidateCount + Math.Max(0, tailEnd - tailStart);
        int chunks = (int)((totalWork + ChunkSize - 1) / ChunkSize);
        var locals = new List<Local>();
        bool aborted = false;

        void ProcessChunk(int c, Local local)
        {
            var s = t_scratch ??= new MatchScratch();
            long from = (long)c * ChunkSize;
            long to = Math.Min(totalWork, from + ChunkSize);
            ulong required = pattern.RequiredMask;
            char[] buf = s.Text;
            int lastDir = -1, dirLen = 0;

            for (long w = from; w < to; w++)
            {
                int id = w < candidateCount ? candidates![w] : tailStart + (int)(w - candidateCount);
                ref readonly var e = ref index[id];
                if (!PassesFilter(e.Flags, filter)) continue;
                if ((e.Mask & required) != required) continue;

                if (e.Dir != lastDir)
                {
                    string dir = index.DirPath(e.Dir);
                    if (dir.Length + 512 > buf.Length) buf = s.EnsureText(dir.Length + 512);
                    dir.CopyTo(buf);
                    dirLen = dir.Length;
                    lastDir = e.Dir;
                }
                int len = dirLen + e.NameLen;
                index.Name(e).CopyTo(buf.AsSpan(dirLen));

                if (!pattern.Match(buf.AsSpan(0, len), s, out int score, out int minBegin)) continue;

                // fzf "pathname" tiebreak: prefer matches that start in the file name, close to its start
                int tie = minBegin >= dirLen ? minBegin - dirLen + 1 : 0xFFF;
                local.Add(id);
                local.Top.Offer(MakeRank(score, tie, len, id));
            }
        }

        if (totalWork < ParallelThreshold)
        {
            var local = new Local { Top = new TopK(k) };
            for (int c = 0; c < chunks; c++)
            {
                if (Stale(gen)) { aborted = true; break; }
                ProcessChunk(c, local);
            }
            locals.Add(local);
        }
        else
        {
            Parallel.For(0, chunks,
                new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
                () => new Local { Top = new TopK(k) },
                (c, loop, local) =>
                {
                    if (Stale(gen)) { aborted = true; loop.Stop(); return local; }
                    ProcessChunk(c, local);
                    return local;
                },
                local => { lock (locals) locals.Add(local); });
        }

        if (aborted)
        {
            foreach (var l in locals) ArrayPool<int>.Shared.Return(l.Matched);
            return null;
        }

        int matchCount = locals.Sum(l => l.Count);
        var matched = ArrayPool<int>.Shared.Rent(Math.Max(1, matchCount));
        int offset = 0;
        int topTotal = 0;
        foreach (var l in locals)
        {
            Array.Copy(l.Matched, 0, matched, offset, l.Count);
            offset += l.Count;
            topTotal += l.Top.Count;
            ArrayPool<int>.Shared.Return(l.Matched);
        }

        var all = new ulong[topTotal];
        int p = 0;
        foreach (var l in locals)
        {
            l.Top.Items.CopyTo(all.AsSpan(p));
            p += l.Top.Count;
        }
        Array.Sort(all);
        if (all.Length > k) Array.Resize(ref all, k);
        return (matched, matchCount, all);
    }

    private static ulong[] MergeTop(ulong[] a, ulong[] b, int k)
    {
        var merged = new ulong[Math.Min(k, a.Length + b.Length)];
        int i = 0, j = 0, n = 0;
        while (n < merged.Length)
        {
            if (j >= b.Length || i < a.Length && a[i] <= b[j]) merged[n++] = a[i++];
            else merged[n++] = b[j++];
        }
        return merged;
    }

    /// <summary>Bounded max-heap that keeps the k smallest ranks.</summary>
    private sealed class TopK(int k)
    {
        private readonly ulong[] _heap = new ulong[Math.Max(1, k)];
        public int Count { get; private set; }
        public ReadOnlySpan<ulong> Items => _heap.AsSpan(0, Count);

        public void Offer(ulong v)
        {
            if (Count < _heap.Length)
            {
                int i = Count++;
                _heap[i] = v;
                while (i > 0)
                {
                    int parent = (i - 1) >> 1;
                    if (_heap[parent] >= _heap[i]) break;
                    (_heap[parent], _heap[i]) = (_heap[i], _heap[parent]);
                    i = parent;
                }
            }
            else if (v < _heap[0])
            {
                _heap[0] = v;
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, largest = i;
                    if (l < Count && _heap[l] > _heap[largest]) largest = l;
                    if (r < Count && _heap[r] > _heap[largest]) largest = r;
                    if (largest == i) break;
                    (_heap[largest], _heap[i]) = (_heap[i], _heap[largest]);
                    i = largest;
                }
            }
        }
    }
}
