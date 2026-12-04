using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hooks;

namespace Microsoft.UI.Reactor.Data;

/// <summary>
/// Pages an <see cref="IDataSource{T}"/> into an <see cref="InfiniteResource{T}"/> without a render
/// context: the page fetching <c>UseDataSource</c> does, driven by the same hook state, but with no
/// <see cref="QueryCache"/>. <c>DataGridState.LoadDataAsync</c> uses it for a grid state that no
/// rendered DataGrid owns.
/// </summary>
/// <remarks>
/// Pages live only in the resource. A private cache would start an eviction timer that roots the
/// cache, and the resource with it, after the owner drops this object. <see cref="InfiniteResource{T}.Refresh"/>
/// swaps in a new resource; the <c>changed</c> callback runs after every change, including that one,
/// so read <see cref="Resource"/> again there.
/// </remarks>
internal sealed class DetachedDataSourceResource<T> : IDisposable
{
    private readonly InfiniteHookState<T, string> _state;

    /// <param name="source">The source to page.</param>
    /// <param name="request">The sort, filter and search to page with.</param>
    /// <param name="pageSize">Rows per page, clamped to at least 1.</param>
    /// <param name="maxLoadedPages">Most pages kept loaded; the least recently used go first.</param>
    /// <param name="changed">Runs as pages go in flight, land or fail.</param>
    /// <param name="dispatcher">Where page completions run; inline on the completing thread when null.</param>
    public DetachedDataSourceResource(
        IDataSource<T> source, DataRequest request, int pageSize, int maxLoadedPages,
        Action changed, IHookDispatcher? dispatcher)
    {
        pageSize = Math.Max(1, pageSize);
        _state = new InfiniteHookState<T, string>(
            cache: null,
            new InfiniteResourceOptions(PageSize: pageSize, MaxLoadedPages: maxLoadedPages),
            hookId: nameof(DetachedDataSourceResource<T>),
            rerender: changed,
            dispatcher: dispatcher,
            pendingScope: null);
        _state.SetFetcher(DataSourceResourceExtensions.CreatePageFetcher(source, request, pageSize));
        _state.CursorFromPageIndex = pageIndex => DataSourceResourceExtensions.OffsetCursor(pageIndex, pageSize);
        _state.TransitionToDeps(nameof(DetachedDataSourceResource<T>), DataSourceResourceExtensions.CreateDeps(source, request));
    }

    /// <summary>The resource the pages load into. A refresh replaces it.</summary>
    public InfiniteResource<T> Resource => _state.Resource;

    /// <summary>Whether the first page has loaded or the load has failed.</summary>
    public bool IsFirstPageSettled
        => Resource.LoadState is LoadState.Error || Resource.TryGetPageCursor<string>(0, out _);

    /// <summary>Requests the first page.</summary>
    public void Start() => _state.KickOffFirstPage();

    /// <summary>Cancels in-flight pages. Later completions are dropped.</summary>
    public void Dispose() => _state.Dispose();
}
