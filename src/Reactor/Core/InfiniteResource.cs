using System.Diagnostics;

namespace Microsoft.UI.Reactor.Core;

/// <summary>
/// One page of paginated results, as returned by a <c>UseInfiniteResource</c> fetcher.
/// </summary>
/// <param name="Items">The page payload.</param>
/// <param name="NextCursor">Cursor for the next page; null signals the end of the list.</param>
/// <param name="TotalCount">Server-reported total (when known); enables stable virtualization.</param>
public sealed record Page<TItem, TCursor>(
    IReadOnlyList<TItem> Items,
    TCursor? NextCursor,
    int? TotalCount = null);

/// <summary>
/// The four discrete load states of an <see cref="InfiniteResource{TItem}"/>.
/// Mirrors Android Paging 3's <c>LoadState</c>. The hierarchy is <c>closed</c>, so a C# 15+
/// <c>switch</c> over all four cases is exhaustive without a discard arm.
/// </summary>
public closed record LoadState
{
    /// <summary>A page fetch is in flight.</summary>
    public sealed record Loading : LoadState { public static readonly Loading Instance = new(); }

    /// <summary>No fetch pending; <c>HasMore</c> determines whether more pages are available.</summary>
    public sealed record Idle : LoadState { public static readonly Idle Instance = new(); }

    /// <summary>Server reported <c>NextCursor == null</c> — no further pages.</summary>
    public sealed record EndOfList : LoadState { public static readonly EndOfList Instance = new(); }

    /// <summary>Most recent fetch failed; call <c>Retry()</c> to retry the failed page.</summary>
    public sealed record Error(Exception Exception) : LoadState;
}

/// <summary>
/// Tuning for <c>UseInfiniteResource</c>. Defaults: 50 items per page, no LRU cap
/// (keeps every loaded page), 5-minute <c>CacheTime</c>, 0 <c>StaleTime</c>.
/// </summary>
/// <param name="PageSize">Number of items per page.</param>
/// <param name="MaxLoadedPages">Maximum retained pages; null keeps all loaded pages.</param>
/// <param name="StaleTime">Stale-time setting; null uses zero.</param>
/// <param name="CacheTime">Retention after the last subscriber leaves; null uses five minutes.</param>
/// <param name="CacheKeyPrefix">
/// Overrides the prefix for page cache keys; null uses a prefix unique to this hook.
/// Page keys still include the dependency hash, initial page size, and page index. Changing deps
/// cancels in-flight page requests, resets the page set, and loads the first page
/// for the new deps, even if the prefix is unchanged.
/// </param>
public sealed record InfiniteResourceOptions(
    int PageSize = 50,
    int? MaxLoadedPages = null,
    TimeSpan? StaleTime = null,
    TimeSpan? CacheTime = null,
    string? CacheKeyPrefix = null)
{
    public static readonly InfiniteResourceOptions Default = new();
    internal TimeSpan EffectiveStaleTime => StaleTime ?? TimeSpan.Zero;
    internal TimeSpan EffectiveCacheTime => CacheTime ?? TimeSpan.FromMinutes(5);
}

/// <summary>
/// Pull-model paginated result view. Each call-site of <c>UseInfiniteResource</c> owns a
/// single <see cref="InfiniteResource{TItem}"/>; virtualized controls call
/// <see cref="ItemAt"/> / <see cref="EnsureRange"/> per row to drive fetches, and render
/// <c>null</c> slots as placeholders.
/// </summary>
/// <remarks>
/// All mutating methods are UI-thread-affined. Internally the implementation shares a
/// lock for structural mutations (page table, cursor, load state). Callers should not
/// enumerate <see cref="Items"/> from a background thread.
/// </remarks>
public sealed class InfiniteResource<TItem>
{
    private readonly Lock _lock = new();

    // Page index → page payload or "in flight" marker.
    private readonly Dictionary<int, PageSlot> _pages = new();

    // LRU eviction: least-recently-touched at the head.
    private readonly LinkedList<int> _lruOrder = new();
    private readonly Dictionary<int, LinkedListNode<int>> _lruNodes = new();

    private object? _nextCursor;                    // TCursor? (boxed to avoid generic on the resource class)
    private bool _hasFetchedFirst;
    private int _loadedItemCount;
    private LoadState _loadState = LoadState.Loading.Instance;
    private int? _totalCount;
    // The total came from SeedTotalCount, not a page: the first page replaces it outright,
    // even with no total of its own.
    private bool _totalSeeded;
    private int _highestInflightEnd; // max end-index (exclusive) across in-flight pages
    private int _highestLoadedEnd;   // same for completed pages

    private readonly InfiniteResourceOptions _options;
    private int _erroredPage = -1;

    internal InfiniteResource(InfiniteResourceOptions options)
    {
        _options = options;
    }

    // ────────── Observable state ──────────

    /// <summary>Total items as reported by the server, or null when unknown.</summary>
    public int? TotalCount { get { lock (_lock) return _totalCount; } }

    /// <summary>Current load state — updated on every fetch lifecycle event.</summary>
    public LoadState LoadState { get { lock (_lock) return _loadState; } }

    /// <summary>True iff the server has not yet reported <c>NextCursor == null</c>.</summary>
    public bool HasMore
    {
        get { lock (_lock) return _loadState is not LoadState.EndOfList; }
    }

    /// <summary>Approximate number of items not yet loaded. 0 once <see cref="HasMore"/> is false.</summary>
    public int EstimatedRemaining
    {
        get
        {
            lock (_lock)
            {
                if (_totalCount is { } total) return Math.Max(0, total - _loadedItemCount);
                return HasMore ? _options.PageSize : 0;
            }
        }
    }

    /// <summary>
    /// Flat, virtualized view. Indices beyond loaded content are either null-placeholders
    /// (in-flight or about-to-fetch) or, past the known end, not returned.
    /// </summary>
    public IReadOnlyList<TItem?> Items { get; private set; } = ItemsView<TItem>.Empty;

    /// <summary>
    /// Returns the item at <paramref name="index"/> or null when the slot is in-flight /
    /// unloaded. Triggers a coalesced fetch when the slot's page is not yet requested,
    /// unless the index is past the known end.
    /// </summary>
    public TItem? ItemAt(int index)
    {
        TItem? result = default;
        bool scheduleFetch = false;
        int pageToFetch = -1;

        lock (_lock)
        {
            if (index < 0) return default;

            int pageIndex = index / _options.PageSize;
            if (_pages.TryGetValue(pageIndex, out var slot))
            {
                TouchLru(pageIndex);
                if (slot.Items is { } loaded)
                {
                    int offset = index - pageIndex * _options.PageSize;
                    if (offset >= 0 && offset < loaded.Count) return loaded[offset];
                }
                // In flight or short: a page larger than the page size may still hold the row,
                // as the Items view would show it; otherwise it's a placeholder.
                if (TryFindCoveringPageLocked(index, index, out var holder))
                {
                    TouchLru(holder);
                    return _pages[holder].Items![index - holder * _options.PageSize];
                }
                return result;
            }

            // Unknown page — schedule fetch unless past known end.
            if (_totalCount is { } total && index >= total) return default;

            // A page larger than the page size already holds this row.
            if (TryFindCoveringPageLocked(index, index, out var covering))
            {
                TouchLru(covering);
                var rows = _pages[covering].Items!;
                return rows[index - covering * _options.PageSize];
            }

            // Claim the slot before releasing the lock so concurrent ItemAt callers dedup —
            // they'll observe the in-flight placeholder on their next TryGetValue. The hook's
            // MarkPageInFlight is still correct: it's idempotent against an existing in-flight
            // slot and remains the entry point for FetchNext / Retry.
            MarkPageInFlightLocked(pageIndex);
            scheduleFetch = true;
            pageToFetch = pageIndex;
        }

        if (scheduleFetch) _pageRequestedCallback?.Invoke(pageToFetch);
        return default;
    }

    /// <summary>
    /// Eagerly ensures every page covering <c>[firstIndex, lastIndex]</c> is loaded
    /// (or in-flight). Dedups against existing in-flight fetches.
    /// </summary>
    public void EnsureRange(int firstIndex, int lastIndex)
    {
        if (firstIndex < 0) firstIndex = 0;
        if (lastIndex < firstIndex) return;

        List<int>? toFetch = null;
        lock (_lock)
        {
            if (_totalCount is { } total) lastIndex = Math.Min(lastIndex, total - 1);
            int firstPage = firstIndex / _options.PageSize;
            int lastPage = lastIndex / _options.PageSize;
            for (int p = firstPage; p <= lastPage; p++)
            {
                if (_pages.ContainsKey(p))
                {
                    TouchLru(p);
                }
                else if (TryFindCoveringPageLocked(
                    Math.Max(p * _options.PageSize, firstIndex),
                    Math.Min((p + 1) * _options.PageSize - 1, lastIndex),
                    out var covering))
                {
                    // A page larger than the page size already holds these rows; asking the
                    // source for them again would only fetch a slice of what is loaded.
                    TouchLru(covering);
                }
                else
                {
                    // Claim the slot inside the lock so concurrent callers dedup.
                    MarkPageInFlightLocked(p);
                    (toFetch ??= new List<int>()).Add(p);
                }
            }
        }

        if (toFetch is null) return;
        foreach (var p in toFetch) _pageRequestedCallback?.Invoke(p);
    }

    /// <summary>
    /// Fetches the next page using the last-known cursor. No-op if load-state is not
    /// <see cref="LoadState.Idle"/> or if <see cref="HasMore"/> is false.
    /// </summary>
    public void FetchNext()
    {
        bool shouldFetch;
        int pageIndex;
        lock (_lock)
        {
            shouldFetch = _loadState is LoadState.Idle && HasMore;
            pageIndex = NextPageIndexLocked();
        }
        if (shouldFetch) _pageRequestedCallback?.Invoke(pageIndex);
    }

    /// <summary>
    /// Retry the most recent failed page fetch. No-op if the current load-state is not
    /// <see cref="LoadState.Error"/>.
    /// </summary>
    public void Retry()
    {
        int page;
        lock (_lock)
        {
            if (_loadState is not LoadState.Error) return;
            page = _erroredPage;
        }
        if (page >= 0) _pageRequestedCallback?.Invoke(page);
    }

    /// <summary>
    /// Invalidate all cached pages and refetch from page 1. Preserves the current
    /// <see cref="TotalCount"/> — consumers that want to snapshot scroll state should do
    /// so inside their <see cref="LoadState.Loading"/> render.
    /// </summary>
    public void Refresh() => _refreshCallback?.Invoke();

    // ────────── Internal plumbing (driven by the hook) ──────────

    private Action<int>? _pageRequestedCallback;
    private Action? _refreshCallback;

    // Called with each page MaxLoadedPages evicts and that page's next cursor.
    private Action<int, object?>? _pageEvictedCallback;

    internal void BindCallbacks(Action<int> pageRequested, Action refresh, Action<int, object?>? pageEvicted = null)
    {
        _pageRequestedCallback = pageRequested;
        _refreshCallback = refresh;
        _pageEvictedCallback = pageEvicted;
    }

    /// <summary>
    /// Whether the row at <paramref name="index"/> is loaded. Unlike a null check on
    /// <see cref="Items"/>, this also works when <typeparamref name="TItem"/> is a value type,
    /// whose placeholders read as <c>default</c>.
    /// </summary>
    internal bool IsRowLoaded(int index) => ((ItemsView<TItem>)Items).IsLoaded(index);

    /// <summary>The loaded rows of <see cref="Items"/> with their indices, in index order.</summary>
    internal IEnumerable<KeyValuePair<int, TItem>> LoadedRows() => ((ItemsView<TItem>)Items).LoadedRows();

    /// <summary>
    /// Starts a refreshed resource with the total its predecessor knew, so a list over it keeps
    /// its extent (and scroll position) while the first page reloads, as <see cref="Refresh"/>
    /// promises. The first page's own total replaces it.
    /// </summary>
    internal void SeedTotalCount(int totalCount)
    {
        lock (_lock)
        {
            _totalCount = totalCount;
            _totalSeeded = true;
            RebuildItemsLocked(loadedPagesChanged: false);
        }
    }

    internal void MarkPageInFlight(int pageIndex)
    {
        lock (_lock) MarkPageInFlightLocked(pageIndex);
    }

    /// <summary>Gets a retained page's next cursor, including null at the end of the list.</summary>
    internal bool TryGetPageCursor<TCursor>(int pageIndex, out TCursor? cursor)
    {
        lock (_lock)
        {
            if (_pages.TryGetValue(pageIndex, out var slot) && slot.Items is not null)
            {
                cursor = slot.NextCursor is TCursor c ? c : default;
                return true;
            }
            cursor = default;
            return false;
        }
    }

    private void MarkPageInFlightLocked(int pageIndex)
    {
        if (_pages.TryGetValue(pageIndex, out var slot) && slot.Items is not null)
        {
            // Already loaded — ignore (shouldn't happen unless deps changed).
            return;
        }
        _pages[pageIndex] = new PageSlot(null);
        TouchLru(pageIndex);
        int endExclusive = (pageIndex + 1) * _options.PageSize;
        if (endExclusive > _highestInflightEnd) _highestInflightEnd = endExclusive;
        _loadState = LoadState.Loading.Instance;
        RebuildItemsLocked(loadedPagesChanged: false);
    }

    internal bool ApplyPageResult<TCursor>(int pageIndex, Page<TItem, TCursor> page)
    {
        List<(int Page, object? NextCursor)>? evicted;
        lock (_lock)
        {
            object? nextCursor = page.NextCursor;
            _pages[pageIndex] = new PageSlot(page.Items, nextCursor);
            TouchLru(pageIndex);
            _loadedItemCount += page.Items.Count;
            int endExclusive = pageIndex * _options.PageSize + page.Items.Count;
            if (endExclusive > _highestLoadedEnd) _highestLoadedEnd = endExclusive;

            // A reported total always wins. A seeded one (see SeedTotalCount) gives way to the
            // first page even when it reports none, unless another page already replaced it.
            if (page.TotalCount is { } tc)
            {
                _totalCount = tc;
                _totalSeeded = false;
            }
            else if (_totalSeeded && pageIndex == 0)
            {
                _totalCount = null;
            }
            if (pageIndex == 0) _totalSeeded = false;

            // Preserve the last-applied cursor for the resource's overall end-of-list state.
            _nextCursor = nextCursor;
            bool atEnd = page.NextCursor is null;

            _loadState = atEnd ? LoadState.EndOfList.Instance : LoadState.Idle.Instance;
            if (!_hasFetchedFirst && pageIndex == 0) _hasFetchedFirst = true;
            _erroredPage = -1;

            evicted = EvictIfOverCapLocked();
            RebuildItemsLocked();
        }
        if (evicted is not null && _pageEvictedCallback is { } onEvicted)
        {
            foreach (var (p, cursor) in evicted) onEvicted(p, cursor);
        }
        return true;
    }

    internal void ApplyPageError(int pageIndex, Exception ex)
    {
        lock (_lock)
        {
            _pages.Remove(pageIndex);
            RemoveLruLocked(pageIndex);
            _loadState = new LoadState.Error(ex);
            _erroredPage = pageIndex;
            // The failed page no longer extends the view, or a failed first page would leave a
            // page of placeholder rows behind.
            RecomputeHighestInflightEndLocked();
            RebuildItemsLocked();
        }
    }

    internal int NextPageIndex()
    {
        lock (_lock) return NextPageIndexLocked();
    }

    internal TCursor? GetCursor<TCursor>()
    {
        lock (_lock) return _nextCursor is TCursor c ? c : default;
    }

    internal void ClearAllPages()
    {
        lock (_lock)
        {
            _pages.Clear();
            _lruOrder.Clear();
            _lruNodes.Clear();
            _loadedItemCount = 0;
            _highestInflightEnd = 0;
            _highestLoadedEnd = 0;
            _hasFetchedFirst = false;
            _loadState = LoadState.Loading.Instance;
            _nextCursor = null;
            _erroredPage = -1;
            RebuildItemsLocked();
        }
    }

    /// <summary>
    /// Remove an in-flight slot that was claimed by <see cref="MarkPageInFlight"/> but
    /// whose fetch never actually started (e.g. because the hook could not resolve the
    /// cursor for a cursor-paginated source yet). Without this, the claim persists and
    /// <see cref="EnsureRange"/> skips the page forever, producing a hang on deep scroll.
    /// Loaded pages are left alone.
    /// </summary>
    internal void ClearInflightSlot(int pageIndex)
    {
        lock (_lock)
        {
            if (!_pages.TryGetValue(pageIndex, out var slot)) return;
            if (slot.Items is not null) return;
            _pages.Remove(pageIndex);
            RemoveLruLocked(pageIndex);
            RecomputeHighestInflightEndLocked();
            RebuildItemsLocked(loadedPagesChanged: false);
        }
    }

    internal bool HasInFlightFetch
    {
        get
        {
            lock (_lock)
            {
                foreach (var slot in _pages.Values)
                    if (slot.Items is null) return true;
                return false;
            }
        }
    }

    // ────────── Private helpers ──────────

    // Test-only (InternalsVisibleTo Reactor.Tests).
    internal int LruEntryCountForTests { get { lock (_lock) return _lruOrder.Count; } }

    private void RemoveLruLocked(int pageIndex)
    {
        if (_lruNodes.Remove(pageIndex, out var node))
            _lruOrder.Remove(node);
    }

    // Finds a loaded page larger than the page size whose rows span [firstRow, lastRow].
    private bool TryFindCoveringPageLocked(int firstRow, int lastRow, out int pageIndex)
    {
        foreach (var (idx, slot) in _pages)
        {
            if (slot.Items is not { } rows || rows.Count <= _options.PageSize) continue;
            int start = idx * _options.PageSize;
            if (firstRow >= start && lastRow < start + rows.Count && lastRow >= firstRow)
            {
                pageIndex = idx;
                return true;
            }
        }
        pageIndex = -1;
        return false;
    }

    // Recompute _highestInflightEnd conservatively from the pages still in flight.
    private void RecomputeHighestInflightEndLocked()
    {
        int maxEnd = _highestLoadedEnd;
        foreach (var (idx, s) in _pages)
        {
            if (s.Items is null)
            {
                int end = (idx + 1) * _options.PageSize;
                if (end > maxEnd) maxEnd = end;
            }
        }
        _highestInflightEnd = maxEnd;
    }

    private int NextPageIndexLocked()
    {
        int maxLoaded = -1;
        foreach (var idx in _pages.Keys) if (idx > maxLoaded) maxLoaded = idx;
        return maxLoaded + 1;
    }

    private void TouchLru(int pageIndex)
    {
        if (_lruNodes.TryGetValue(pageIndex, out var node))
        {
            _lruOrder.Remove(node);
            _lruOrder.AddLast(node);
        }
        else
        {
            var newNode = _lruOrder.AddLast(pageIndex);
            _lruNodes[pageIndex] = newNode;
        }
    }

    // Returns the evicted pages with their next cursors, or null when none were evicted.
    private List<(int Page, object? NextCursor)>? EvictIfOverCapLocked()
    {
        if (_options.MaxLoadedPages is not { } cap) return null;

        // Only loaded pages count toward the cap; a page still in flight holds no rows, and
        // evicting a loaded page to make room for it would drop rows that just arrived.
        int loaded = 0;
        foreach (var slot in _pages.Values)
        {
            if (slot.Items is not null) loaded++;
        }

        List<(int Page, object? NextCursor)>? evicted = null;
        var node = _lruOrder.First;
        while (loaded > cap && node is not null)
        {
            var next = node.Next;
            int pageIdx = node.Value;
            if (_pages.TryGetValue(pageIdx, out var slot) && slot.Items is { } items)
            {
                _lruOrder.Remove(node);
                _lruNodes.Remove(pageIdx);
                _loadedItemCount -= items.Count;
                _pages.Remove(pageIdx);
                loaded--;
                (evicted ??= new()).Add((pageIdx, slot.NextCursor));
            }
            node = next;
        }
        return evicted;
    }

    // The loaded-page snapshot the current Items view reads. Never mutated once built, so views
    // can share it; rebuilt only when the set of loaded pages changes.
    private Dictionary<int, IReadOnlyList<TItem>>? _loadedSnapshot;
    private List<(int Start, IReadOnlyList<TItem> Items)>? _oversizedSnapshot;

    // Swaps in a new Items view. A page going in flight (or a claim being dropped) changes at
    // most the row count, not which pages are loaded, so it reuses the snapshot; when the count
    // is unchanged too, the current view stays.
    private void RebuildItemsLocked(bool loadedPagesChanged = true)
    {
        int desiredLength;
        if (_totalCount is { } total) desiredLength = total;
        else if (_loadState is LoadState.EndOfList) desiredLength = _highestLoadedEnd;
        else desiredLength = Math.Max(_highestLoadedEnd, _highestInflightEnd);

        if (!loadedPagesChanged && _loadedSnapshot is not null)
        {
            if (Items.Count != desiredLength)
                Items = new ItemsView<TItem>(desiredLength, _options.PageSize, _loadedSnapshot, _oversizedSnapshot);
            return;
        }

        // A snapshot of the loaded pages, not a row array: a source can report millions of rows
        // while only a few pages are loaded.
        var loaded = new Dictionary<int, IReadOnlyList<TItem>>(_pages.Count);
        List<(int Start, IReadOnlyList<TItem> Items)>? oversized = null;
        foreach (var (pageIdx, slot) in _pages)
        {
            if (slot.Items is not { } items) continue;
            loaded[pageIdx] = items;
            // A page may carry more rows than the page size (DataGrid's client sort/filter
            // fallback returns the whole result as page 0); its rows past the page size are
            // looked up by position.
            if (items.Count > _options.PageSize)
                (oversized ??= new()).Add((pageIdx * _options.PageSize, items));
        }
        _loadedSnapshot = loaded;
        _oversizedSnapshot = oversized;
        Items = new ItemsView<TItem>(desiredLength, _options.PageSize, loaded, oversized);
    }

    private readonly record struct PageSlot(IReadOnlyList<TItem>? Items, object? NextCursor = null);
}

/// <summary>
/// Immutable <see cref="IReadOnlyList{T}"/> view over a snapshot of the loaded pages, so
/// <c>Items</c> swaps atomically. Rows of unloaded pages read as <c>default</c>.
/// </summary>
internal sealed class ItemsView<T> : IReadOnlyList<T?>
{
    private readonly int _count;
    private readonly int _pageSize;
    private readonly Dictionary<int, IReadOnlyList<T>> _pages;
    private readonly List<(int Start, IReadOnlyList<T> Items)>? _oversized;

    public static readonly ItemsView<T> Empty = new(0, 1, new Dictionary<int, IReadOnlyList<T>>(), null);

    public ItemsView(
        int count, int pageSize, Dictionary<int, IReadOnlyList<T>> pages,
        List<(int Start, IReadOnlyList<T> Items)>? oversized)
    {
        _count = count;
        _pageSize = pageSize;
        _pages = pages;
        _oversized = oversized;
    }

    public T? this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index));
            return TryGet(index, out var item) ? item : default;
        }
    }

    public int Count => _count;

    /// <summary>Whether the row at <paramref name="index"/> comes from a loaded page.</summary>
    public bool IsLoaded(int index) => (uint)index < (uint)_count && TryGet(index, out _);

    private bool TryGet(int index, out T? item)
    {
        var pageIndex = index / _pageSize;
        if (_pages.TryGetValue(pageIndex, out var page))
        {
            var offset = index - pageIndex * _pageSize;
            if (offset < page.Count)
            {
                item = page[offset];
                return true;
            }
        }
        if (_oversized is { } oversized)
        {
            foreach (var (start, rows) in oversized)
            {
                var offset = index - start;
                if (offset >= 0 && offset < rows.Count)
                {
                    item = rows[offset];
                    return true;
                }
            }
        }
        item = default;
        return false;
    }

    /// <summary>The loaded rows with their indices, in index order, each index once.</summary>
    public IEnumerable<KeyValuePair<int, T>> LoadedRows()
    {
        var starts = new List<(int Start, IReadOnlyList<T> Items)>(_pages.Count);
        foreach (var (pageIndex, rows) in _pages)
            starts.Add((pageIndex * _pageSize, rows));
        starts.Sort(static (a, b) => a.Start.CompareTo(b.Start));

        // Where pages overlap, the value is the indexer's, so both agree.
        var next = 0;
        foreach (var (start, rows) in starts)
        {
            var end = Math.Min(start + rows.Count, _count);
            for (int index = Math.Max(next, start); index < end; index++)
            {
                if (TryGet(index, out var item))
                    yield return new KeyValuePair<int, T>(index, item!);
            }
            next = Math.Max(next, end);
        }
    }

    public IEnumerator<T?> GetEnumerator()
    {
        for (int i = 0; i < _count; i++)
            yield return TryGet(i, out var item) ? item : default;
    }

    global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
