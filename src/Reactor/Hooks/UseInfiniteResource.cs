using System.Collections.Concurrent;
using Microsoft.UI.Reactor.Core;

namespace Microsoft.UI.Reactor.Hooks;

/// <summary>
/// Extension methods providing <c>UseInfiniteResource</c> on <see cref="RenderContext"/>.
/// </summary>
/// <remarks>
/// See <c>docs/specs/020-async-resources-design.md</c> §7 for the pull-model contract and
/// §11 for DataGrid integration notes.
/// </remarks>
public static class UseInfiniteResourceExtensions
{
    /// <summary>
    /// Returns the <see cref="InfiniteResource{TItem}"/> owned by this hook slot. The
    /// resource's state is driven by <paramref name="fetchPage"/>; <paramref name="deps"/>
    /// controls cache-keying and deps-change restart.
    /// </summary>
    public static InfiniteResource<TItem> UseInfiniteResource<TItem, TCursor>(
        this RenderContext ctx,
        Func<TCursor?, CancellationToken, Task<Page<TItem, TCursor>>> fetchPage,
        QueryCache cache,
        object[] deps,
        InfiniteResourceOptions? options = null,
        IHookDispatcher? dispatcher = null,
        Func<int, TCursor?>? cursorFromPageIndex = null)
        => UseInfiniteResourceCore(ctx, fetchPage, cache, deps, options, dispatcher, cursorFromPageIndex);

    /// <summary>
    /// Overload that reads the ambient <see cref="QueryCache"/> from
    /// <see cref="AppContexts.QueryCache"/>. <see cref="Hosting.ReactorHost"/> installs a
    /// process-wide default cache at startup; tests or subtrees may override it via
    /// <c>.Provide(AppContexts.QueryCache, customCache)</c>.
    /// </summary>
    public static InfiniteResource<TItem> UseInfiniteResource<TItem, TCursor>(
        this RenderContext ctx,
        Func<TCursor?, CancellationToken, Task<Page<TItem, TCursor>>> fetchPage,
        object[] deps,
        InfiniteResourceOptions? options = null,
        IHookDispatcher? dispatcher = null,
        Func<int, TCursor?>? cursorFromPageIndex = null)
        => UseInfiniteResourceCore(ctx, fetchPage, ctx.UseContext(AppContexts.QueryCache), deps, options, dispatcher, cursorFromPageIndex);

    private static InfiniteResource<TItem> UseInfiniteResourceCore<TItem, TCursor>(
        RenderContext ctx,
        Func<TCursor?, CancellationToken, Task<Page<TItem, TCursor>>> fetchPage,
        QueryCache cache,
        object[] deps,
        InfiniteResourceOptions? options,
        IHookDispatcher? dispatcher,
        Func<int, TCursor?>? cursorFromPageIndex)
    {
        options ??= InfiniteResourceOptions.Default;

        var hookIdRef = ctx.UseRef<string?>(null);
        hookIdRef.Current ??= Guid.NewGuid().ToString("N");

        var stateRef = ctx.UseRef<InfiniteHookState<TItem, TCursor>?>(null);
        var (_, rerenderTick) = ctx.UseReducer(0, threadSafe: true);
        // Nearest Pending scope (null when the hook is outside any <c>Pending</c>).
        var pendingScope = ctx.UseContext(AppContexts.PendingScope);

        var state = stateRef.Current ??= CreateState<TItem, TCursor>(
            ctx, cache, options,
            hookId: hookIdRef.Current!,
            rerender: UseResourceExtensions.RerenderBy(rerenderTick),
            dispatcher: dispatcher,
            pendingScope: pendingScope);
        state.SetFetcher(fetchPage);
        state.CursorFromPageIndex = cursorFromPageIndex;

        ctx.UseRenderEffectWith(state, static state => state.Dispose);

        // Deps-change restart.
        string newKeyPrefix = BuildKeyPrefix(hookIdRef.Current!, deps, options);
        if (!string.Equals(state.KeyPrefix, newKeyPrefix, StringComparison.Ordinal)
            || !RenderContext.DepsEqual(state.LastDeps, deps))
        {
            state.TransitionToDeps(newKeyPrefix, deps);
            state.KickOffFirstPage();
        }

        return state.Resource;
    }

    private static InfiniteHookState<TItem, TCursor> CreateState<TItem, TCursor>(
        RenderContext _,
        QueryCache cache,
        InfiniteResourceOptions options,
        string hookId,
        Action rerender,
        IHookDispatcher? dispatcher,
        PendingScope? pendingScope)
    {
        return new InfiniteHookState<TItem, TCursor>(cache, options, hookId, rerender,
            dispatcher ?? TryCaptureCurrentDispatcher(),
            pendingScope);
    }

    private static string BuildKeyPrefix(string hookId, object[] deps, InfiniteResourceOptions opts)
    {
        unchecked
        {
            int h = 17;
            foreach (var d in deps) h = h * 31 + (d?.GetHashCode() ?? 0);
            var prefix = opts.CacheKeyPrefix is null ? hookId : opts.CacheKeyPrefix;
            return $"{prefix}/{h}";
        }
    }

    private static IHookDispatcher? TryCaptureCurrentDispatcher()
    {
        try
        {
            var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            return dq is null ? null : new WindowsDispatcherHookDispatcher();
        }
        catch (global::System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}

/// <summary>
/// Per-hook state for <c>UseInfiniteResource</c>. Coordinates in-flight page fetches,
/// cache subscriptions, deps-change restart, and unmount teardown.
/// </summary>
internal sealed class InfiniteHookState<TItem, TCursor> : IDisposable
{
    // Null when the state is driven without a render context (DataGridState.LoadDataAsync):
    // pages then live only in the resource. A private QueryCache would start an eviction
    // timer that roots the cache, and through it the resource, after its owner is dropped.
    private readonly QueryCache? _cache;
    private readonly InfiniteResourceOptions _options;
    private readonly string _hookId;
    private readonly Action _rerender;
    private readonly IHookDispatcher? _dispatcher;

    private Func<TCursor?, CancellationToken, Task<Page<TItem, TCursor>>>? _fetcher;

    // Serializes the bookkeeping below. A rendered hook runs on the UI thread, where this is
    // uncontended; DataGridState.LoadDataAsync without a SynchronizationContext completes pages
    // inline on thread-pool threads while the caller can request more. Reentrant: a fetch that
    // completes synchronously, and the rerender it triggers, run inside the same hold.
    private readonly Lock _gate = new();
    private readonly Dictionary<int, CancellationTokenSource> _pageCts = new();
    private readonly HashSet<string> _subscribedKeys = new();
    // Pages the hook wanted to fetch but couldn't yet because the cursor for that page
    // depends on a prior page that's still loading. When a prior page completes, the
    // smallest entry here is retried. See RequestPage for the rationale — cursor paging
    // is inherently serial, so deep-scroll requests must chain forward one page at a
    // time rather than all-at-once.
    private readonly SortedSet<int> _deferredRequests = new();
    // Next cursors of pages MaxLoadedPages evicted. The page's cache entry is released with it
    // and can expire, and with it the cursor the next page needs; a cursor costs next to
    // nothing to keep, while losing it means fetching the whole chain again.
    private readonly Dictionary<int, TCursor?> _evictedCursors = new();

    // Test-only (InternalsVisibleTo Reactor.Tests).
    internal int EvictedCursorCountForTests { get { lock (_gate) return _evictedCursors.Count; } }

    /// <summary>
    /// Optional: computes the cursor for an arbitrary page index directly, bypassing the
    /// "wait for page N-1" constraint. Used by <c>UseDataSource</c> to expose the offset
    /// semantics of <see cref="Data.IDataSource{T}"/>'s <c>ContinuationToken</c>, so deep
    /// scrolls fetch pages in parallel instead of walking the chain one round-trip at a time.
    /// </summary>
    public Func<int, TCursor?>? CursorFromPageIndex { get; set; }
    public string KeyPrefix = "";
    public object[]? LastDeps;
    public InfiniteResource<TItem> Resource { get; private set; } = default!;
    private bool _disposed;

    private readonly PendingScope? _pendingScope;

    public InfiniteHookState(
        QueryCache? cache, InfiniteResourceOptions options, string hookId,
        Action rerender, IHookDispatcher? dispatcher, PendingScope? pendingScope = null)
    {
        _cache = cache;
        _options = options;
        _hookId = hookId;
        _rerender = rerender;
        _dispatcher = dispatcher;
        _pendingScope = pendingScope;
        Resource = CreateResource();
        // Start as Loading from the scope's perspective — a fresh InfiniteResource
        // begins with LoadState.Loading and zero items.
        _pendingScope?.Register(this, isLoading: true);
    }

    /// <summary>Called from RequestPage / page-completion paths to keep the Pending scope in sync.</summary>
    private void NotifyPending()
    {
        if (_pendingScope is null) return;
        // Initial-load is the only state that contributes to Pending: once at least one
        // item is in the flat list the subtree can render meaningfully and <c>Reloading</c>-
        // style refetches should keep the existing UI visible (spec §10.1).
        bool loading = Resource.LoadState is LoadState.Loading && Resource.Items.Count == 0;
        _pendingScope.SetLoading(this, loading);
    }

    public void SetFetcher(Func<TCursor?, CancellationToken, Task<Page<TItem, TCursor>>> fetcher)
    {
        _fetcher = fetcher;
    }

    public void TransitionToDeps(string newPrefix, object[] newDeps)
    {
        lock (_gate) TransitionToDepsCore(newPrefix, newDeps);
    }

    private void TransitionToDepsCore(string newPrefix, object[] newDeps)
    {
        // Cancel all in-flight.
        foreach (var cts in _pageCts.Values)
        {
            try { cts.Cancel(); cts.Dispose(); } catch { /* ignore */ }
        }
        _pageCts.Clear();
        _deferredRequests.Clear();
        _evictedCursors.Clear();

        // Unsubscribe from old keys.
        UnsubscribeAll();

        KeyPrefix = newPrefix;
        LastDeps = newDeps.ToArray();
        Resource = CreateResource();
        // Deps change = new page set. Back to Loading from the scope's perspective.
        _pendingScope?.SetLoading(this, true);
    }

    public void KickOffFirstPage()
    {
        // Page 0 uses cursor=null.
        RequestPage(0);
    }

    private InfiniteResource<TItem> CreateResource()
    {
        var r = new InfiniteResource<TItem>(_options);
        r.BindCallbacks(RequestPage, Refresh, OnPageEvicted);
        return r;
    }

    // An LRU-evicted page (MaxLoadedPages) releases its cache subscription, so the cache can
    // drop it after CacheTime instead of holding every page the resource ever loaded.
    private void OnPageEvicted(int pageIndex, object? nextCursor)
    {
        lock (_gate)
        {
            // An indexed source computes any page's cursor itself, so only a chained one needs
            // the history.
            if (CursorFromPageIndex is null)
                _evictedCursors[pageIndex] = nextCursor is TCursor c ? c : default;
            if (_cache is null) return;
            var key = CacheKeyFor(pageIndex);
            if (!_subscribedKeys.Remove(key)) return;
            try { _cache.Unsubscribe(key); } catch (InvalidOperationException) { /* defensive */ }
        }
    }

    private string CacheKeyFor(int pageIndex) => $"{KeyPrefix}/size:{_options.PageSize}/page:{pageIndex}";

    private void RequestPage(int pageIndex)
    {
        lock (_gate) RequestPageCore(pageIndex);
    }

    private void RequestPageCore(int pageIndex)
    {
        if (_disposed) return;
        if (_fetcher is null) return;
        if (_pageCts.ContainsKey(pageIndex)) return; // already in-flight

        // Try cache first.
        string key = CacheKeyFor(pageIndex);
        var deps = LastDeps!;
        if (_cache is not null && _cache.TryGetResource<Page<TItem, TCursor>>(key, deps, out var entry))
        {
            Resource.ApplyPageResult(pageIndex, entry.Value);
            SubscribeKey(key);
            NotifyPending(); _rerender();
            return;
        }

        // Need the cursor for this page. Two strategies:
        //
        // 1. If CursorFromPageIndex is set (e.g. offset-based data sources via UseDataSource),
        //    compute the cursor directly and skip the serial chain. Deep scrolls then fetch
        //    pages in parallel.
        // 2. Otherwise fall back to cursor paging: page N's cursor comes from page N-1's
        //    payload, so fetches must chain. Deferred requests park here until the chain
        //    advances (see CommitSuccess).
        TCursor? cursor;
        if (pageIndex == 0)
        {
            cursor = default;
        }
        else if (CursorFromPageIndex is { } compute)
        {
            cursor = compute(pageIndex);
            if (cursor is null)
            {
                Resource.ClearInflightSlot(pageIndex);
                return;
            }
        }
        else
        {
            if (!TryGetPageCursor(pageIndex - 1, out cursor))
            {
                RequestPage(pageIndex - 1);
                // If the recursive call completed synchronously (sync-complete fetcher, cache
                // hit), the previous page is now loaded — fall through and request this one.
                if (!TryGetPageCursor(pageIndex - 1, out cursor))
                {
                    // The prior page isn't loaded yet. Remember we want this one; we'll retry
                    // from CommitSuccess when the chain advances. Also clear the claim on
                    // Resource._pages[pageIndex] so EnsureRange can re-drive us later — without
                    // this, the orphan in-flight marker persists and deep-scroll hangs because
                    // EnsureRange sees the page as "already in flight" and skips it.
                    // SECURITY (TASK-099): cap the deferred-set at 100. A
                    // slow source under EnsureRange(0, 100_000) would
                    // otherwise grow this set toward 100k entries.
                    const int MaxDeferred = 100;
                    if (_deferredRequests.Count < MaxDeferred)
                        _deferredRequests.Add(pageIndex);
                    else
                        global::System.Diagnostics.Debug.WriteLine(
                            "[Reactor.UseInfiniteResource] deferred-request set at cap; new request dropped.");
                    Resource.ClearInflightSlot(pageIndex);
                    return;
                }
            }
            if (cursor is null)
            {
                // No cursor means we're already at the end — don't fetch.
                Resource.ClearInflightSlot(pageIndex);
                return;
            }
        }
        _deferredRequests.Remove(pageIndex);

        var cts = new CancellationTokenSource();
        _pageCts[pageIndex] = cts;
        SubscribeKey(key);
        Resource.MarkPageInFlight(pageIndex);
        _rerender();

        Task<Page<TItem, TCursor>> task;
        try
        {
            task = _fetcher(cursor, cts.Token);
        }
        catch (Exception ex)
        {
            ApplyError(pageIndex, ex);
            return;
        }

        if (task.IsCompletedSuccessfully)
        {
            CommitSuccess(pageIndex, task.Result, key, deps);
            return;
        }
        if (task.IsFaulted)
        {
            ApplyError(pageIndex, task.Exception!.GetBaseException());
            return;
        }
        if (task.IsCanceled)
        {
            // Nothing has cancelled this page's token yet, so the source cancelled on its own
            // (an HTTP timeout, say). Fail the page like any other error, so it can be retried,
            // rather than leaving it in flight forever.
            ApplyError(pageIndex, new TaskCanceledException(task));
            return;
        }

        task.ContinueWith(t =>
        {
            void Apply()
            {
                lock (_gate)
                {
                    if (_disposed) return;
                    if (!_pageCts.TryGetValue(pageIndex, out var ourCts) || ourCts != cts) return;
                    // Our own cancellation (deps change, refresh, unmount): the result is stale.
                    if (cts.IsCancellationRequested) return;

                    // Any other cancellation came from the source; see the synchronous case above.
                    if (t.IsCanceled)
                    {
                        ApplyError(pageIndex, new TaskCanceledException(t));
                        return;
                    }
                    if (t.IsFaulted)
                    {
                        ApplyError(pageIndex, t.Exception!.GetBaseException());
                        return;
                    }
                    CommitSuccess(pageIndex, t.Result, key, deps);
                }
            }

            if (_dispatcher is { } d) d.Post(Apply);
            else Apply();
        }, TaskContinuationOptions.ExecuteSynchronously);
    }

    private void CommitSuccess(int pageIndex, Page<TItem, TCursor> page, string key, object[] deps)
    {
        _cache?.SetResource(key, page, _options.EffectiveStaleTime, _options.EffectiveCacheTime, deps);
        Resource.ApplyPageResult(pageIndex, page);
        _pageCts.Remove(pageIndex);
        // Advance any deferred request whose cursor chain this completion unblocks.
        // We fire only the smallest — cursor paging is serial, so requesting higher
        // pages now would just add them back to _deferredRequests. As each page in
        // the chain completes, the next one gets pulled off here and fired.
        if (_deferredRequests.Count > 0)
        {
            int next = _deferredRequests.Min;
            if (TryGetPageCursor(next - 1, out _))
            {
                _deferredRequests.Remove(next);
                RequestPage(next);
            }
        }
        NotifyPending();
        _rerender();
    }

    private void ApplyError(int pageIndex, Exception ex)
    {
        Resource.ApplyPageError(pageIndex, ex);
        _pageCts.Remove(pageIndex);
        // The page holds nothing; release its subscription so the cache doesn't keep an empty
        // slot pinned for every failed page. Retry subscribes again.
        if (_cache is not null)
        {
            var key = CacheKeyFor(pageIndex);
            if (_subscribedKeys.Remove(key))
            {
                try { _cache.Unsubscribe(key); } catch (InvalidOperationException) { /* defensive */ }
            }
        }
        // Drop any deferred requests that depend on this page — the cursor chain is
        // broken, and Retry() on the errored page is the right way to resume.
        _deferredRequests.Clear();
        NotifyPending();
        _rerender();
    }

    private bool TryGetPageCursor(int pageIndex, out TCursor? cursor)
    {
        // A colliding cache write does not unload pages retained by this resource.
        if (Resource.TryGetPageCursor(pageIndex, out cursor)) return true;
        if (_cache is not null && _cache.TryGetResource<Page<TItem, TCursor>>(CacheKeyFor(pageIndex), LastDeps, out var entry))
        {
            cursor = entry.Value.NextCursor;
            return true;
        }
        if (_evictedCursors.TryGetValue(pageIndex, out cursor)) return true;
        cursor = default;
        return false;
    }

    private void SubscribeKey(string key)
    {
        if (_cache is not null && _subscribedKeys.Add(key))
            _cache.Subscribe(key);
    }

    private void UnsubscribeAll()
    {
        if (_cache is not null)
        {
            foreach (var key in _subscribedKeys)
            {
                try { _cache.Unsubscribe(key); } catch (InvalidOperationException) { /* defensive */ }
            }
        }
        _subscribedKeys.Clear();
    }

    private void Refresh()
    {
        lock (_gate) RefreshCore();
    }

    private void RefreshCore()
    {
        if (_disposed) return;

        // Cancel in-flight, invalidate cached pages, clear the resource, restart.
        foreach (var cts in _pageCts.Values)
        {
            try { cts.Cancel(); cts.Dispose(); } catch { /* ignore */ }
        }
        _pageCts.Clear();
        _deferredRequests.Clear();
        // Every page of this query, including ones MaxLoadedPages evicted and so no longer
        // subscribed: their entries can outlive the eviction until CacheTime, and must not
        // answer the refetch.
        _cache?.InvalidatePattern($"{KeyPrefix}/size:{_options.PageSize}/page:");
        _evictedCursors.Clear();
        // Unsubscribe now; RequestPage re-subscribes each key as its page is requested again.
        UnsubscribeAll();

        // Reset the resource and kick off page 0, keeping the known total (see
        // InfiniteResource.Refresh) so the list doesn't collapse while it reloads.
        var previousTotal = Resource.TotalCount;
        Resource = CreateResource();
        if (previousTotal is { } total) Resource.SeedTotalCount(total);
        _pendingScope?.SetLoading(this, true);
        _rerender();
        RequestPageCore(0);
    }

    public void Dispose()
    {
        lock (_gate) DisposeCore();
    }

    private void DisposeCore()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var cts in _pageCts.Values)
        {
            try { cts.Cancel(); cts.Dispose(); } catch { /* ignore */ }
        }
        _pageCts.Clear();
        _deferredRequests.Clear();
        UnsubscribeAll();
        _pendingScope?.Unregister(this);
    }
}
