namespace FuzzyExplore.Indexing;

/// <summary>The live index for one root, plus an optional background refresh that replaces it when done.</summary>
internal sealed class IndexSlot(FileIndex current)
{
    public FileIndex Current { get; private set; } = current;
    public FileIndex? Next { get; set; }
    public DateTime LastUsed { get; set; } = DateTime.UtcNow;

    public bool IsBusy => !Current.IsComplete || Next != null;

    /// <summary>Promotes a finished refresh. Returns true when the visible index changed.</summary>
    public bool TryPromote()
    {
        if (Next is not { IsComplete: true } next) return false;
        Next = null;
        if (next.Error != null) return false;
        if (next.Count == Current.Count && next.ContentHash == Current.ContentHash) return false;
        Current = next;
        return true;
    }

    public void Cancel()
    {
        Current.Cancel();
        Next?.Cancel();
    }
}

/// <summary>
/// Keeps recently searched roots in memory so reopening the finder is instant.
/// A cached root is shown immediately and re-walked in the background (stale-while-revalidate).
/// </summary>
internal static class IndexCache
{
    private const int MaxRoots = 6;
    private const long MaxTotalEntries = 6_000_000;
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(2);
    private static readonly Dictionary<string, IndexSlot> s_slots = new(StringComparer.OrdinalIgnoreCase);

    public static IndexSlot Acquire(string root, Settings settings)
    {
        string key = FileIndex.NormalizeRoot(root);
        var now = DateTime.UtcNow;

        if (s_slots.TryGetValue(key, out var slot) && slot.Current.SettingsKey == settings.IndexKey)
        {
            slot.LastUsed = now;
            var cur = slot.Current;
            if (cur.IsComplete && slot.Next == null && now - cur.CompletedAt > RefreshAfter)
                slot.Next = FileIndex.StartNew(key, settings);
            return slot;
        }

        slot?.Cancel();
        slot = new IndexSlot(FileIndex.StartNew(key, settings));
        s_slots[key] = slot;
        Evict(keep: slot);
        return slot;
    }

    /// <summary>Drops roots not used for <paramref name="maxIdle"/>. Returns true if anything was released.</summary>
    public static bool Trim(TimeSpan maxIdle, IndexSlot? keep)
    {
        var now = DateTime.UtcNow;
        bool removed = false;
        foreach (var (key, slot) in s_slots.ToArray())
        {
            if (slot == keep || now - slot.LastUsed < maxIdle) continue;
            slot.Cancel();
            s_slots.Remove(key);
            removed = true;
        }
        return removed;
    }

    public static void Clear()
    {
        foreach (var slot in s_slots.Values) slot.Cancel();
        s_slots.Clear();
    }

    private static void Evict(IndexSlot keep)
    {
        while (s_slots.Count > 1 &&
               (s_slots.Count > MaxRoots || s_slots.Values.Sum(s => (long)s.Current.Count) > MaxTotalEntries))
        {
            var oldest = s_slots.Where(kv => kv.Value != keep).MinBy(kv => kv.Value.LastUsed);
            if (oldest.Value == null) break;
            oldest.Value.Cancel();
            s_slots.Remove(oldest.Key);
        }
    }
}
