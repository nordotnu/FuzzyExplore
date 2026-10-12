using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using FuzzyExplore.Fzf;

namespace FuzzyExplore.Indexing;

[Flags]
internal enum EntryFlags : byte { None = 0, Directory = 1, Hidden = 2, Link = 4 }

/// <summary>One file or folder. The relative path is <c>DirPath(Dir) + Name</c>.</summary>
internal struct Entry
{
    public ulong Mask;      // CharMask of the full relative path
    public int NameOffset;  // into the name arena
    public int Dir;         // parent directory id
    public ushort NameLen;
    public EntryFlags Flags;

    public readonly bool IsDirectory => (Flags & EntryFlags.Directory) != 0;
}

internal readonly record struct DirInfo(string Path, ulong Mask, int Hash);

/// <summary>
/// Append-only index of every file and folder under a root, filled by a parallel directory walker.
/// Readers can use any entry below <see cref="Count"/> while the walk is still running.
/// Storage is chunked and arena-based: names live in large char blocks and parent paths are shared per directory.
/// </summary>
internal sealed class FileIndex
{
    private const int EntryBits = 14, EntryChunk = 1 << EntryBits, EntryMask = EntryChunk - 1;
    private const int NameBits = 18, NameChunk = 1 << NameBits, NameMask = NameChunk - 1;
    private const int DirBits = 12, DirChunk = 1 << DirBits, DirMask = DirChunk - 1;
    public const int MaxEntries = 1 << 24; // the search engine packs entry ids into 24 bits

    private readonly Entry[]?[] _entries = new Entry[MaxEntries >> EntryBits][];
    private readonly char[]?[] _names = new char[1 << 13][];
    private readonly DirInfo[]?[] _dirs = new DirInfo[1 << 12][];

    private readonly object _writeLock = new();
    private int _count, _dirCount, _folderEntries;
    private int _nameChunk = -1, _nameUsed = NameChunk;
    private ulong _hash;

    // walker
    private readonly ConcurrentQueue<Work> _queue = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _skip;
    private readonly bool _skipHiddenSystem, _follow;
    private readonly int _threadCount;
    private int _pending, _activeThreads;
    private readonly Stopwatch _clock = new();
    private volatile bool _complete;

    public string Root { get; }          // full path with trailing separator
    public string SettingsKey { get; }
    public int Count => Volatile.Read(ref _count);
    public int FolderCount => Volatile.Read(ref _folderEntries);
    public bool IsComplete => _complete;
    public bool Truncated { get; private set; }
    public string? Error { get; private set; }
    public ulong ContentHash => _hash;
    public double ElapsedMs { get; private set; }
    public DateTime CompletedAt { get; private set; }

    private readonly record struct Work(string FullPath, int Dir);

    private FileIndex(string root, Settings settings)
    {
        Root = root;
        SettingsKey = settings.IndexKey;
        _skip = new HashSet<string>(settings.SkipDirectories, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();
        _skipHiddenSystem = settings.SkipHiddenSystem;
        _follow = settings.FollowSymlinks;
        _threadCount = settings.WalkerThreads > 0 ? settings.WalkerThreads : Math.Clamp(Environment.ProcessorCount, 2, 8);
    }

    public static string NormalizeRoot(string path)
    {
        var full = Path.GetFullPath(path);
        return full.EndsWith('\\') ? full : full + "\\";
    }

    public static FileIndex StartNew(string root, Settings settings)
    {
        var index = new FileIndex(NormalizeRoot(root), settings);
        index.Start();
        return index;
    }

    // ---- reading -------------------------------------------------------------------------------

    public ref readonly Entry this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ref _entries[i >> EntryBits]![i & EntryMask];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<char> Name(in Entry e) => _names[e.NameOffset >> NameBits].AsSpan(e.NameOffset & NameMask, e.NameLen);

    /// <summary>Parent directory path relative to the root, with a trailing separator ("" for the root).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string DirPath(int dir) => _dirs[dir >> DirBits]![dir & DirMask].Path;

    public string RelativePath(int i)
    {
        ref readonly var e = ref this[i];
        return string.Concat(DirPath(e.Dir), Name(e));
    }

    public string FullPath(int i)
    {
        ref readonly var e = ref this[i];
        return string.Concat(Root, DirPath(e.Dir), Name(e));
    }

    // ---- walking -------------------------------------------------------------------------------

    public void Cancel() => _cts.Cancel();

    private void Start()
    {
        _clock.Start();
        if (!Directory.Exists(Root))
        {
            Error = "This folder doesn't exist or can't be opened.";
            Finish();
            return;
        }

        AddDir("", 0);
        Enqueue(new Work(EnumPath(""), 0));

        _activeThreads = _threadCount;
        for (int t = 0; t < _threadCount; t++)
        {
            new Thread(WorkerLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "FuzzyExplore walker",
            }.Start();
        }
    }

    private string EnumPath(string relDir)
    {
        if (relDir.Length == 0)
            return Root.Length <= 3 ? Root : Root[..^1]; // keep "C:\" intact
        return string.Concat(Root, relDir.AsSpan(0, relDir.Length - 1));
    }

    private void Enqueue(Work w)
    {
        Interlocked.Increment(ref _pending);
        _queue.Enqueue(w);
        _signal.Release();
    }

    private void WorkerLoop()
    {
        var batch = new DirBatch();
        var subdirs = new List<Work>(64);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
            ReturnSpecialDirectories = false,
            BufferSize = 32 * 1024,
        };

        try
        {
            while (true)
            {
                _signal.Wait(_cts.Token);
                if (!_queue.TryDequeue(out var work)) break; // drained: shut down

                try { ProcessDirectory(work, batch, subdirs, options); }
                catch (OperationCanceledException) { throw; }
                catch { /* unreadable directory: skip */ }

                if (Interlocked.Decrement(ref _pending) == 0)
                    _signal.Release(_threadCount); // wake everyone to exit
            }
        }
        catch (OperationCanceledException) { }

        if (Interlocked.Decrement(ref _activeThreads) == 0) Finish();
    }

    private void ProcessDirectory(Work work, DirBatch batch, List<Work> subdirs, EnumerationOptions options)
    {
        _cts.Token.ThrowIfCancellationRequested();
        batch.Reset(work.Dir);
        using (var en = new DirEnumerator(work.FullPath, options, this, batch, subdirs))
        {
            while (en.MoveNext()) { }
        }
        Commit(batch, subdirs);
        foreach (var w in subdirs) Enqueue(w);
        subdirs.Clear();
    }

    private void Finish()
    {
        ElapsedMs = _clock.Elapsed.TotalMilliseconds;
        CompletedAt = DateTime.UtcNow;
        _complete = true;
    }

    private bool ShouldSkip(ReadOnlySpan<char> name, FileAttributes attrs, bool isDir)
    {
        if (_skipHiddenSystem && (attrs & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System))
            return true;
        return isDir && _skip.Contains(name);
    }

    private int AddDir(string relPath, ulong mask)
    {
        int d = _dirCount++;
        ref var chunk = ref _dirs[d >> DirBits];
        chunk ??= new DirInfo[DirChunk];
        chunk[d & DirMask] = new DirInfo(relPath, mask, string.GetHashCode(relPath.AsSpan()));
        return d;
    }

    private void Commit(DirBatch batch, List<Work> subdirs)
    {
        if (batch.Count == 0) return;
        lock (_writeLock)
        {
            int baseCount = _count;
            int n = batch.Count;
            if (baseCount + n > MaxEntries)
            {
                n = MaxEntries - baseCount;
                Truncated = true;
                _cts.Cancel();
            }

            var parent = _dirs[batch.Dir >> DirBits]![batch.Dir & DirMask];
            for (int k = 0; k < n; k++)
            {
                ref var item = ref batch.Items[k];
                var name = batch.Chars.AsSpan(item.Start, item.Len);

                if (_nameUsed + item.Len > NameChunk)
                {
                    _nameChunk++;
                    _names[_nameChunk] = new char[NameChunk];
                    _nameUsed = 0;
                }
                name.CopyTo(_names[_nameChunk].AsSpan(_nameUsed));
                int nameOffset = (_nameChunk << NameBits) | _nameUsed;
                _nameUsed += item.Len;

                int i = baseCount + k;
                ref var chunk = ref _entries[i >> EntryBits];
                chunk ??= new Entry[EntryChunk];
                ulong mask = item.Mask | parent.Mask;
                chunk[i & EntryMask] = new Entry
                {
                    Mask = mask,
                    NameOffset = nameOffset,
                    Dir = batch.Dir,
                    NameLen = item.Len,
                    Flags = item.Flags,
                };

                // order-independent content fingerprint, used to detect changes on refresh
                ulong h = ((ulong)(uint)parent.Hash << 32) | (uint)string.GetHashCode(name);
                _hash += Mix(h ^ (ulong)item.Flags);

                if ((item.Flags & EntryFlags.Directory) != 0)
                {
                    _folderEntries++;
                    if (item.Recurse)
                    {
                        string rel = string.Concat(parent.Path, name, "\\");
                        int d = AddDir(rel, mask | CharMask.Bit('\\'));
                        subdirs.Add(new Work(EnumPath(rel), d));
                    }
                }
            }
            Volatile.Write(ref _count, baseCount + n);
        }
        batch.Clear();
    }

    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    // ---- per-thread directory batch -------------------------------------------------------------

    private sealed class DirBatch
    {
        public struct Item
        {
            public int Start;
            public ushort Len;
            public EntryFlags Flags;
            public bool Recurse;
            public ulong Mask;
        }

        public int Dir;
        public char[] Chars = new char[16 * 1024];
        public int CharCount;
        public Item[] Items = new Item[512];
        public int Count;

        public void Reset(int dir) { Dir = dir; Clear(); }

        public void Clear() { CharCount = 0; Count = 0; }

        public void Add(ReadOnlySpan<char> name, EntryFlags flags, bool recurse)
        {
            if (CharCount + name.Length > Chars.Length) Array.Resize(ref Chars, Math.Max(Chars.Length * 2, CharCount + name.Length));
            if (Count == Items.Length) Array.Resize(ref Items, Items.Length * 2);
            name.CopyTo(Chars.AsSpan(CharCount));
            Items[Count++] = new Item
            {
                Start = CharCount,
                Len = (ushort)name.Length,
                Flags = flags,
                Recurse = recurse,
                Mask = CharMask.Of(name),
            };
            CharCount += name.Length;
        }
    }

    /// <summary>Zero-allocation enumerator: entries are captured in <see cref="ShouldIncludeEntry"/> and never yielded.</summary>
    private sealed class DirEnumerator : FileSystemEnumerator<byte>
    {
        private const int FlushThreshold = 8192;
        private readonly FileIndex _index;
        private readonly DirBatch _batch;
        private readonly List<Work> _subdirs;

        public DirEnumerator(string path, EnumerationOptions options, FileIndex index, DirBatch batch, List<Work> subdirs)
            : base(path, options)
        {
            _index = index;
            _batch = batch;
            _subdirs = subdirs;
        }

        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry)
        {
            var attrs = entry.Attributes;
            bool isDir = entry.IsDirectory;
            var name = entry.FileName;
            if (_index.ShouldSkip(name, attrs, isDir)) return false;

            var flags = EntryFlags.None;
            if (isDir) flags |= EntryFlags.Directory;
            if ((attrs & FileAttributes.Hidden) != 0) flags |= EntryFlags.Hidden;
            bool link = (attrs & FileAttributes.ReparsePoint) != 0;
            if (link) flags |= EntryFlags.Link;

            _batch.Add(name, flags, isDir && (!link || _index._follow));
            if (_batch.Count >= FlushThreshold) _index.Commit(_batch, _subdirs);
            return false;
        }

        protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry entry) => false;

        protected override byte TransformEntry(ref FileSystemEntry entry) => 0;

        protected override bool ContinueOnError(int error) => true;
    }
}
