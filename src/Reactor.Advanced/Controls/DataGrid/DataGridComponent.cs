using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Reactor.Localization;
using Microsoft.UI.Reactor.Controls;
using Advanced = global::Microsoft.UI.Reactor.Advanced;
using Microsoft.UI.Xaml;
using Windows.System;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Core.Theme;

namespace Microsoft.UI.Reactor.Controls;

/// <summary>
/// The core DataGrid component. Composes VirtualList for the row area,
/// renders a fixed header row with sort indicators, and resolves cell
/// renderers from TypeRegistry. Supports keyboard navigation and inline editing.
///
/// Architecture: the VirtualList's renderItem callback is stored in a ref so it's
/// stable across re-renders. This prevents the LazyVStack from replacing its
/// ElementFactory, which would cause ItemsRepeater to re-realize items and
/// crash with "Cannot run layout in the middle of a collection change." Instead,
/// cells read current state from the DataGridState ref at render time. When state
/// changes, the DataGrid forceRenders, the VirtualList sees the same props (stable
/// callback, same item count), and the Reactor reconciler only updates the cells whose
/// output changed — as property updates on existing controls, not collection changes.
/// </summary>
public class DataGridComponent<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicConstructors)] T> : Component<DataGridElement<T>>
{
    /// <summary>
    /// Input to the row-commit mutation. Bundles the row key, the post-edit item
    /// (already applied in the state's mutation overlay), and the pre-edit snapshot
    /// for revert on failure.
    /// </summary>
    private readonly record struct CommitMutationInput(RowKey Key, T NewItem, T? OriginalItem);

    // Reference-stable no-op handlers for PLACEHOLDER rows (#671). A loading placeholder has no
    // row key, so it gets these shared stable delegates instead of a per-row cached handler — the
    // original inline closures early-returned for placeholders anyway. Sharing one ref keeps
    // placeholder cells/rows on the reconciler skip path too (and avoids a per-placeholder closure).
    private static readonly Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs> StableNoopTap = (_, _) => { };
    private static readonly Action<object, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs> StableNoopPointer = (_, _) => { };

    /// <summary>
    /// The grid root's <c>PointerReleased</c> handler: while keyboard focus is on the root itself,
    /// claim an unhandled release that can complete a primary-action press, so no ancestor
    /// ScrollViewer takes focus out of the grid (#1288). Static, so the root's modifier stays
    /// reference-stable across renders.
    /// </summary>
    /// <remarks>
    /// <para>WinUI's <c>ScrollViewer</c> takes focus on an unhandled release of a press whose
    /// <c>IsLeftButtonPressed</c> was true, unless it is not a tab stop AND focus is already inside
    /// it (<c>ScrollViewer::OnPointerReleased</c> in microsoft-ui-xaml). The grid's own data-area
    /// scroller therefore keeps focus that sits in an editor, but not focus on the root, which is
    /// its ancestor. The release then bubbles to an ancestor scroller — at the very least the
    /// window's root ScrollViewer, which is a tab stop — and that takes keyboard focus out of the
    /// grid.</para>
    ///
    /// <para>Focus is on the root when the user tabbed onto the grid, or when
    /// <see cref="DataGridState{T}.BeforeEditTransition"/> parked it there. The second is why this
    /// is part of #1288: a cross-row press parks focus from a deferred callback, and when the
    /// button comes up after that callback has run, the steal happened while the tap's new editor
    /// was opening, so the blur-commit net committed it. Measured on CI before this handler: 1 of
    /// 120 cross-row taps.</para>
    ///
    /// <para>Claiming the release is exactly what the data-area scroller already does for focus
    /// inside it, and it does not stop the tap the release completes: a cell's <c>Tapped</c> still
    /// fires, which <c>Interactive_DataGrid_TapWhileGridRootHasFocus_OpensTheTappedEditor</c>
    /// checks. One consequence app code can see: a <c>PointerReleased</c> handler on an ancestor of
    /// the grid receives such a release as handled, just as it already does while an editor has
    /// focus. Which releases count is <see cref="IsPrimaryActionRelease"/>'s call.</para>
    /// </remarks>
    private static readonly Action<object, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs> HoldRootFocusThroughRelease =
        (sender, e) =>
        {
            if (!e.Handled
                && sender is FrameworkElement root
                && IsPrimaryActionRelease(e.GetCurrentPoint(root).Properties.PointerUpdateKind)
                && IsFocusOnRoot(root))
            {
                e.Handled = true;
            }
        };

    /// <summary>
    /// Whether a release can complete a primary-action press: a left mouse button, a touch contact,
    /// or a pen tip. The ScrollViewer takes focus after no other kind of press. Only an explicit
    /// release of another button returns false.
    /// </summary>
    /// <remarks>
    /// <para>A touch contact and a pen tip are the pointer's first button. Win32 sets
    /// <c>POINTER_FLAG_FIRSTBUTTON</c> while a touch pointer is in contact, and a touch pointer
    /// uses no other button; WinRT's <c>IsLeftButtonPressed</c> documents both as the primary
    /// action mode. Which <c>PointerUpdateKind</c> their release reports is not documented, though,
    /// so this does not rely on a mapping: anything that is not an explicit right, middle, or
    /// X-button release counts, including <c>Other</c>, a release that names no button.</para>
    ///
    /// <para>Erring that way is cheap. Claiming a release that did not complete a primary press
    /// changes nothing for the ScrollViewer, which would not have taken focus for it; the only
    /// effect is that ancestors see that release as handled. Explicit right, middle, and X-button
    /// releases are never claimed, so ancestors still receive those unhandled.</para>
    /// </remarks>
    internal static bool IsPrimaryActionRelease(Microsoft.UI.Input.PointerUpdateKind kind)
        => kind is not (Microsoft.UI.Input.PointerUpdateKind.RightButtonReleased
            or Microsoft.UI.Input.PointerUpdateKind.MiddleButtonReleased
            or Microsoft.UI.Input.PointerUpdateKind.XButton1Released
            or Microsoft.UI.Input.PointerUpdateKind.XButton2Released);

    public override Element Render()
    {
        // Subscribes to the LocaleProvider so the grid's built-in strings follow a locale switch.
        UseIntl();
        var el = Props;
        var source = el.Source;
        var registry = el.Registry ?? UseMemo(() => new TypeRegistry());

        // Resolve columns: use explicit columns from props, or auto-generate from
        // reflection. Re-resolve when explicit columns change (e.g., external state
        // affecting CellRenderers). Auto-columns are cached by UseMemo.
        var columns = el.Columns is not null
            ? el.Columns
            : Context.UseMemoWithDeps((registry, el), static s => Advanced.Factories.AutoColumns<T>(s.registry, s.el.ColumnOverrides), []);

        // Create the headless state machine once and hold it in a ref.
        var stateRef = UseRef<DataGridState<T>>(null!);
        var onRowsArrivedRef = UseRef<Action?>(null);
        var (renderCount, forceRender) = UseReducer(0);

        if (stateRef.Current is null)
        {
            // Size blocks to comfortably fill any viewport. Use 2160px (4K height)
            // as the upper bound so block 0 covers the full screen even on large
            // displays, avoiding placeholder flicker on initial load.
            var rowH = el.RowHeight ?? el.EstimatedRowHeight;
            var blockSize = Math.Max(50, (int)Math.Ceiling(2160.0 / rowH));
            var s = new DataGridState<T>(source, columns, el.SelectionMode, blockSize);

            var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

            // Settle timer: fires once after scrolling pauses for 2 frames (~32ms).
            // When it fires, check if scrolling truly stopped before rendering.
            Microsoft.UI.Dispatching.DispatcherQueueTimer? settleTimer = null;
            var hasDeferredRender = false;
            if (dq is not null)
            {
                settleTimer = dq.CreateTimer();
                settleTimer.Interval = TimeSpan.FromMilliseconds(32);
                settleTimer.IsRepeating = false;
                settleTimer.Tick += (_, _) =>
                {
                    // Re-check: is scrolling still active?
                    var scrollTick = s.LastScrollTick;
                    var elapsed = scrollTick > 0
                        ? (global::System.Diagnostics.Stopwatch.GetTimestamp() - scrollTick) * 1000.0 / global::System.Diagnostics.Stopwatch.Frequency
                        : double.MaxValue;

                    if (elapsed < 48)
                    {
                        // Still scrolling — reschedule, don't render yet.
                        settleTimer.Stop();
                        settleTimer.Start();
                    }
                    else
                    {
                        hasDeferredRender = false;
                        s.RenderDispatchTick = global::System.Diagnostics.Stopwatch.GetTimestamp();
                        forceRender(n => n + 1);

                        // Re-request blocks for the final visible range. During rapid
                        // scrolling, EnsureRangeLoaded may have been called for an
                        // intermediate position, not where the user actually stopped.
                        s.EnsureRangeLoaded(s.LastVisibleFirst, s.LastVisibleLast);
                    }
                };
            }

            // Whether the grid scrolled within the last 100ms.
            bool IsScrollActive()
            {
                var scrollTick = s.LastScrollTick;
                var elapsed = scrollTick > 0
                    ? (global::System.Diagnostics.Stopwatch.GetTimestamp() - scrollTick) * 1000.0 / global::System.Diagnostics.Stopwatch.Frequency
                    : double.MaxValue;
                return elapsed < 100;
            }

            // Scrolling is active — leave the render to the settle timer.
            void DeferRenderToSettle()
            {
                if (!hasDeferredRender)
                {
                    hasDeferredRender = true;
                    settleTimer!.Stop();
                    settleTimer.Start();
                }
                // If timer already running, let it handle it — don't restart
                // on every StateChanged to avoid pushing the deadline out forever.
            }

            s.StateChanged += () =>
            {
                if (dq is not null)
                {
                    if (IsScrollActive())
                    {
                        DeferRenderToSettle();
                    }
                    else
                    {
                        // Not scrolling — render on next dispatcher tick.
                        hasDeferredRender = false;
                        dq.TryEnqueue(() =>
                        {
                            s.RenderDispatchTick = global::System.Diagnostics.Stopwatch.GetTimestamp();
                            forceRender(n => n + 1);
                        });
                    }
                }
                else
                {
                    forceRender(n => n + 1);
                }
            };

            // Rows from the UseDataSource hook arrive through a render the hook triggers itself,
            // not through StateChanged. That render is already under way, so outside a scroll it
            // only has to be stamped, or the realized-row refresh skips it as a render from before
            // the last scroll (ShouldSkipRefresh). During a scroll the settle timer renders once
            // scrolling stops, exactly as for a StateChanged.
            onRowsArrivedRef.Current = () =>
            {
                if (dq is not null && IsScrollActive())
                {
                    DeferRenderToSettle();
                    return;
                }
                s.RenderDispatchTick = global::System.Diagnostics.Stopwatch.GetTimestamp();

                // Pages requested during a fast scroll can land after it stopped, and each one
                // that lands can evict the least recently used page past MaxLoadedPages, which
                // may be one in view. Mark the rows in view as recently used again, which also
                // reloads any that were evicted; outside the render, since it can fetch.
                // A failed page also lands here (its slot is gone), so leave failures alone: asking
                // again would fail again, in a loop. Scrolling or Retry() asks for them again.
                if (dq is not null && s.LastVisibleLast > 0)
                {
                    dq.TryEnqueue(() =>
                    {
                        if (s.RowsResource?.LoadState is LoadState.Error) return;
                        s.EnsureRangeLoaded(s.LastVisibleFirst, s.LastVisibleLast);
                    });
                }
            };

            stateRef.Current = s;

            // Test-only seam (InternalsVisibleTo Reactor.AppTests.Host): hands the freshly built
            // headless state to selftests, which have no public imperative handle for driving
            // selection. Never set by product code.
            el.OnStateReadyInternal?.Invoke(s);
        }
        var state = stateRef.Current!;
        state.PagingSource.SetColumns(columns, state.Sorts, state.Filters);

        // Reconcile the SelectionMode prop onto the live state each render (issue #872). The state
        // is created once (above), capturing the initial mode; without this a later selectionMode:
        // prop change on the same grid instance was silently ignored. The inequality guard makes
        // the StateChanged->forceRender that SetSelectionMode raises idempotent (the next render
        // finds the modes equal and skips), so this cannot loop.
        if (state.SelectionMode != el.SelectionMode)
            state.SetSelectionMode(el.SelectionMode);

        // ── Row-commit mutation (Phase 3) ────────────────────────
        // UseMutation drives the async commit lifecycle: OnOptimistic snapshots the
        // pre-edit item (so FailAsyncCommit can revert the overlay), OnSuccess clears
        // the committing flag, OnError records the error message for the row banner.
        // This replaces the ad-hoc Task.Run + TryEnqueue path previously in HandleAsyncCommit.
        var rowChanged = el.OnRowChanged;
        var commitMutation = Context.UseMutation<CommitMutationInput, bool>(
            mutator: async (input, ct) =>
            {
                if (rowChanged is null) return true;
                await rowChanged(input.Key, input.NewItem).ConfigureAwait(false);
                return true;
            },
            options: new MutationOptions<CommitMutationInput, bool>(
                OnOptimistic: input => state.BeginAsyncCommit(input.Key, input.OriginalItem!),
                OnSuccess: (_, input) => state.CompleteAsyncCommit(input.Key),
                OnError: (ex, input) => state.FailAsyncCommit(input.Key, ex.Message)));

        // Route HandleAsyncCommit through the UseMutation handle. The mutation state
        // persists across renders so overlapping RunAsync calls from rapid commits
        // all land on the same pending-count / LastResult machinery.
        state.CommitDispatcher = rowChanged is null
            ? null
            : (key, newItem, origItem) => _ = commitMutation.RunAsync(new CommitMutationInput(key, newItem, origItem));

        // ── Paging ───────────────────────────────────────────────
        // Rows load through UseDataSource / UseInfiniteResource (spec 020 §11). The hook owns
        // fetch lifecycle, cache subscriptions, and deps-change restart; the state's paging
        // source adds the client-side sort/filter fallback for sources that can't do them.

        // Page size is the mount-time value derived from RowHeight when the state was created.
        // UseDataSource latches its first page size for the hook's lifetime anyway, so
        // re-deriving it from a runtime RowHeight change could never take effect — it would only
        // trip the UseDataSource.PageSize warning and, via the memo below, restart pagination.
        var pageSize = state.BlockSize;

        // Memoize the DataRequest on the sort/filter/search identity. Rebuilding it every
        // render allocated two fresh List copies (Sort/Filters) whose references then
        // changed UseDataSource's deps every render, restarting pagination. Keyed on the
        // version counters, the request and its list references stay stable until the
        // sort/filter/search changes or an active field's column is removed or re-added.
        var request = Context.UseMemoWithDeps((state, pageSize), static s => new DataRequest
        {
            PageSize = s.pageSize,
            Sort = s.state.Sorts.Count > 0 ? s.state.Sorts.ToList() : null,
            Filters = s.state.Filters.Count > 0 ? s.state.Filters.ToList() : null,
            SearchQuery = s.state.SearchQuery,
            // One culture for the whole query, so every page shares one order. Keyed on the
            // source and the culture too, so swapping either re-captures it.
            Culture = global::System.Globalization.CultureInfo.CurrentCulture,
        }, [state.SortVersion, state.FilterVersion, state.SearchQuery ?? string.Empty, source,
            global::System.Globalization.CultureInfo.CurrentCulture, state.PagingSource.QueryVersion]);

        // Every sort, filter or search change fetches its rows again, so returning to an earlier
        // query never shows that query's pages from before a data change. The grid's pages share
        // one cache-key prefix, and a new request drops all of them before UseDataSource looks
        // its first page up. Pages of the current query stay cached until it changes; a data
        // change drops those through InfiniteResource.Refresh.
        var queryCache = UseContext(AppContexts.QueryCache);
        var cacheKeyPrefixRef = UseRef<string?>(null);
        var cacheKeyPrefix = cacheKeyPrefixRef.Current ??= $"Microsoft.UI.Reactor.DataGrid/{Guid.NewGuid():N}";
        var lastRequestRef = UseRef<DataRequest?>(null);
        if (lastRequestRef.Current is not null && !ReferenceEquals(lastRequestRef.Current, request))
            queryCache.InvalidatePattern(cacheKeyPrefix + "/");
        lastRequestRef.Current = request;

        // Keep at most MaxLoadedPages pages, dropping the least recently used, and let the
        // shared cache drop a page as soon as nothing holds it (CacheTime zero): the prefix is
        // unique to this mount, so no other hook can reuse the grid's pages after it unmounts.
        var resource = UseDataSource(
            state.PagingSource,
            request,
            options: new InfiniteResourceOptions(
                PageSize: pageSize,
                MaxLoadedPages: DataGridState<T>.MaxLoadedPages,
                CacheTime: TimeSpan.Zero,
                CacheKeyPrefix: cacheKeyPrefix));

        // Drop the grid's cached pages on unmount right away rather than at the next eviction
        // sweep; a client-side sorted or filtered page can hold MaxClientFallbackPageSize rows.
        Context.UseRenderEffectWith((queryCache, cacheKeyPrefix), static s =>
            () => s.queryCache.InvalidatePattern(s.cacheKeyPrefix + "/"));

        // Attach (or re-attach on deps-change) the latest resource reference. The
        // state reads data from this resource in its accessors.
        state.SetHookResource(resource);

        // A new resource starts with only its first page requested. After a refresh it keeps the
        // old extent, so the list stays where the user scrolled; ask for the rows in view again,
        // since no scroll event will. For a new query the list starts over at the top and this
        // is clamped to the first page.
        Context.UseEffectWith(state, static state =>
        {
            if (state.LastVisibleLast > 0)
                state.EnsureRangeLoaded(state.LastVisibleFirst, state.LastVisibleLast);
        }, resource);

        // The resource swaps its Items view whenever a page lands, so a new view means the hook
        // re-rendered with new rows.
        var lastItemsRef = UseRef<object?>(null);
        if (!ReferenceEquals(lastItemsRef.Current, resource.Items))
        {
            lastItemsRef.Current = resource.Items;
            onRowsArrivedRef.Current?.Invoke();
        }

        // Subscribe to observable data sources (e.g. ObservableListDataSource)
        // so the grid refreshes when items are added, removed, or modified via INPC.
        // Cancel any active edit first — the underlying data changed externally.
        Context.UseRenderEffectWith((source, state), static s =>
        {
            var (source, state) = s;
            if (source is IObservableDataSource<T> observable)
            {
                // A source can raise DataChanged on any thread (ObservableListDataSource forwards
                // item property changes from the thread that made them); the edit state and the
                // paging hook belong to the UI thread.
                var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                void Reload()
                {
                    if (state.IsEditing || state.IsRowEditing)
                        state.CancelEdit();
                    state.RowsResource?.Refresh();
                }
                void OnDataChanged(object? sender, EventArgs e)
                {
                    if (dispatcher is null || dispatcher.HasThreadAccess)
                        Reload();
                    else
                        dispatcher.TryEnqueue(Reload);
                }
                observable.DataChanged += OnDataChanged;
                return () => observable.DataChanged -= OnDataChanged;
            }
            return static () => { };
        }, source);

        // Notify selection changes via effect (not during render)
        var selVersion = UseRef(0);
        var currentSelVersion = state.SelectionVersion;
        Context.UseEffectWith((el, state, selVersion, currentSelVersion), static s =>
        {
            var (el, state, selVersion, currentSelVersion) = s;
            if (el.OnSelectionChanged is not null && selVersion.Current != currentSelVersion)
            {
                selVersion.Current = currentSelVersion;
                el.OnSelectionChanged(new HashSet<RowKey>(state.SelectedKeys));
            }
        }, currentSelVersion);

        var itemCount = state.ItemCount;

        // Stable identity for the search box's onChanged delegate. Declared unconditionally here so
        // the hook order is fixed even though the search box is conditional (ShowSearch can toggle);
        // built lazily where the search box is rendered below.
        var onSearchRef = UseRef<Action<string>?>(null);

        // ── Build the UI ────────────────────────────────────────────
        // Use a WinUI Grid instead of FlexColumn for the DataGrid root container.
        // This breaks the FlexPanel ancestor chain so header column width changes
        // don't cascade Yoga re-layout up through every parent FlexPanel.
        var gridChildren = new List<Element?>();
        int gridRow = 0;

        // Search bar
        if (el.ShowSearch)
        {
            var searchQuery = state.SearchQuery ?? "";
            // Cache the onChanged delegate so it keeps a stable identity across renders. It only
            // captures the stable `state`, so a once-built handler is equivalent to rebuilding it
            // every render — this drops a per-render closure allocation and lets the search box reuse
            // its control on the reconciler's skip path instead of re-running Update.
            onSearchRef.Current ??= q =>
            {
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                {
                    // The re-render rebuilds the request, which restarts the hook's paging.
                    state.SetSearchQuery(q);
                });
            };
            gridChildren.Add(
                TextBox(searchQuery, onSearchRef.Current)
                    .Padding(horizontal: 8, vertical: 4).Grid(row: gridRow, column: 0)
            );
            gridRow++;
        }

        if (el.ShowHeaders)
        {
            gridChildren.Add(RenderHeaderRow(state, columns, el).Grid(row: gridRow, column: 0));
            gridRow++;
        }

        if (state.TotalCount is not null)
        {
            gridChildren.Add(
                TextBlock(ReactorStrings.Format(ReactorStringKeys.DataGridItemCount, ("count", state.TotalCount.Value.ToString("N0")))).Opacity(0.5).FontSize(12)
                    .Padding(8, 2, 8, 2).Grid(row: gridRow, column: 0)
            );
            gridRow++;
        }

        // Surface fetch errors directly — otherwise a failed page 0 just collapses into
        // the empty template and users have no idea why their grid is blank.
        Exception? loadError = null;
        if (state.RowsResource?.LoadState is LoadState.Error err)
            loadError = err.Exception;

        // One-shot "this grid is owed focus" debt for the real-XAML-focus seam (#976).
        //
        // Non-null means: a blur-commit was suppressed on this grid because an editing Tab
        // promised to reclaim focus, and that promise has not been settled yet. The LostFocus
        // handler below opens the debt at the moment it consumes SuppressNextLostFocusCommit;
        // ScheduleFocus.Apply settles it on the next focus attempt, and pulls focus back to the
        // grid only if XAML refused the editor.
        //
        // It is deliberately NOT "the grid root, always". A plain pointer would make the fallback
        // fire on any failed editor focus — including a programmatic BeginEdit() from a toolbar
        // while focus sits outside the grid, where yanking focus to the grid root is an unrequested
        // focus steal (see CustomEditorFocus_NonFocusableEditorLeavesFocusPut in the selftests,
        // which asserts that case stays a quiet no-op). Gating on the debt keeps the repair to
        // exactly the interaction that disarmed the blur-commit net.
        //
        // Declared here rather than beside the LostFocus refs below because RenderDataRows (end of
        // the if/else chain) already needs it; it is unconditional, so hook order is unchanged
        // every render.
        var focusDebtRef = UseRef<FrameworkElement?>(null);

        Element dataContent;
        // A failed refresh keeps the previous extent but has no rows to show, so check for rows,
        // not the count.
        if (loadError is not null && !state.HasLoadedRows)
        {
            dataContent = RenderDefaultError(loadError);
        }
        else if (state.IsLoading && itemCount == 0)
        {
            dataContent = el.LoadingTemplate ?? RenderDefaultLoading();
        }
        else if (itemCount == 0)
        {
            dataContent = el.EmptyTemplate ?? RenderDefaultEmpty();
        }
        else
        {
            dataContent = RenderDataRows(state, columns, el, registry, focusDebtRef);
        }
        gridChildren.Add(dataContent.Grid(row: gridRow, column: 0));

        // Root grid: one "*" column, with `gridRow` leading "Auto" rows (search / headers / count)
        // and a final "*" row for the data area. gridRow is 0..3, so the row-def arrays and their
        // GridDefinitions are precomputed once (RootGridDefCache) instead of allocating a string[]
        // + GridDefinition every render. The stable definition reference also lets the reconciler
        // skip re-applying the root grid's row/column definitions when the row count is unchanged.
        var rootDef = gridRow < RootGridDefCache.Length
            ? RootGridDefCache[gridRow]
            : new GridDefinition(RootColsStar, BuildRootRowDefs(gridRow));
        var gridEl = new GridElement(rootDef, FilterRowChildren(gridChildren.ToArray()));

        // Commit active edit when focus leaves the DataGrid entirely.
        // Attached once at mount via Setters; the handler reads current state from the ref.
        // Hooks must run unconditionally and in the same order every render, so both refs are
        // declared outside the el.Editable branch (Editable can toggle between renders, which
        // would otherwise change the hook call sequence and throw HookOrderException).
        var lostFocusWired = UseRef(false);
        var lostFocusSetter = UseRef<Action<global::Microsoft.UI.Xaml.Controls.Grid>?>(null);

        // The live root control, captured by the setter below on every mount/update (a pooled
        // root can change across mounts), and the reference-stable park hook that reads it. Both
        // declared unconditionally for the same hook-order reason as the refs above (#1288).
        var gridRootRef = UseRef<FrameworkElement?>(null);
        var parkFocusHook = UseRef<Action?>(null);
        parkFocusHook.Current ??= () => ParkFocusOnGridRoot(gridRootRef.Current);
        state.BeforeEditTransition = parkFocusHook.Current;

        if (el.Editable)
        {
            // Cache the LostFocus setter (and its closure) in a ref so the lambda isn't
            // re-allocated every render. The handler wires g.LostFocus exactly once (guarded
            // by lostFocusWired) and reads live state through the captured refs, so a once-built
            // setter is equivalent to rebuilding it each render. The cached setter is applied
            // below through the public `.Set()` modifier.
            lostFocusSetter.Current ??=
                g =>
                {
                    gridRootRef.Current = g;
                    if (lostFocusWired.Current) return;
                    lostFocusWired.Current = true;
                    g.LostFocus += (sender, e) =>
                    {
                        // Consume the one-shot editing-Tab guard synchronously here, before the IsEditing
                        // guard. A keyboard editing-Tab owns this focus-out: it already committed the
                        // current cell and, when the next cell is editable, reopened the editor there — so
                        // skip the safety-net commit. Consuming here (not in the deferred tick) is essential:
                        // when the Tab lands on a NON-editable cell the reopen fails and IsEditing is already
                        // false by the time this fires, so the guard below would short-circuit and never
                        // schedule the tick — leaving the flag set to wrongly suppress a later legitimate
                        // blur-commit (lost edit). The flag is set synchronously in the KeyDown handler,
                        // before this LostFocus fires.
                        if (state.SuppressNextLostFocusCommit)
                        {
                            state.SuppressNextLostFocusCommit = false;
                            // The blur-commit net is now disarmed on the strength of a promise:
                            // the editing Tab said it would move focus to the next editor. Record
                            // the debt so that, if XAML then refuses that editor, ScheduleFocus can
                            // pull focus back inside the grid instead of leaving the edit open with
                            // focus outside and nothing left to commit it (#976).
                            focusDebtRef.Current = g;
                            return;
                        }
                        // An un-suppressed blur means the net is armed and will handle this
                        // focus-out on its own, so no promise is outstanding. Clear any debt a
                        // previous traversal left behind rather than letting it age into a later
                        // unrelated focus attempt.
                        focusDebtRef.Current = null;
                        if (!state.IsEditing && !state.IsRowEditing) return;
                        // Defer the entire check to the next tick. During DOM transitions
                        // (e.g., cell switching from TextBlock to TextBox), the old element
                        // fires LostFocus before the new element receives GotFocus. Checking
                        // synchronously would falsely conclude that focus left the grid.
                        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                        {
                            if (!state.IsEditing && !state.IsRowEditing) return;
                            if (IsFocusInside(g)) return;
                            if (state.IsRowEditing)
                            {
                                var origItem = state.EditingRowKey is not null
                                    ? GetOriginalItem(state, state.EditingRowKey.Value) : default;
                                var result = state.CommitRowEdit();
                                if (result is not null && el.OnRowChanged is not null)
                                    HandleAsyncCommit(state, el, result.Value.Key, result.Value.NewItem, origItem!);
                            }
                            else if (state.IsEditing)
                            {
                                var editKey = state.EditingRowKey;
                                var origItem = editKey is not null ? GetOriginalItem(state, editKey.Value) : default;
                                var result = state.CommitEdit();
                                if (result is not null && el.OnRowChanged is not null)
                                    HandleAsyncCommit(state, el, result.Value.Key, result.Value.NewItem, origItem!);
                            }
                        });
                    };
                };
            gridEl = gridEl.Set(lostFocusSetter.Current!);
        }

        Element grid = gridEl;

        // Keyboard navigation handler.
        // Use a ref to hold the current props so the OnMount handler (registered once)
        // always reads the latest values.
        var elRef = UseRef(el);
        elRef.Current = el;

        // Register the KeyDown handler with handledEventsToo: true via OnMount.
        // This is critical because WinUI's FocusManager processes Tab for focus
        // navigation and marks the event as handled BEFORE normal KeyDown handlers
        // fire. Without handledEventsToo, Tab never reaches the DataGrid when the
        // user presses Tab inside an editing TextBox.
        //
        // OnMount can run more than once for the SAME FrameworkElement: ElementPool recycles
        // grid roots, so a remount (fixture navigation, a keyed replacement) hands back a
        // control that still carries the previous mount's handler. AddHandler does not
        // de-duplicate, so the naive version left N handlers attached after N mounts and every
        // key was processed N times. That is invisible for the idempotent arms (Escape cancels
        // an already-cancelled edit) and silently wrong for the stateful ones — row-mode Tab
        // stepped the cursor once per attached handler, so with two editable columns a single
        // Tab went first → last → wrapped back to first and focus never appeared to move.
        // Re-wire rather than skip: a recycled control's stale closure captures the PREVIOUS
        // grid's state, so keeping it would drive the wrong state machine.
        //
        // WireGridKeyDown's bool ("did this displace a stale handler?") exists for the re-wire
        // tests and is deliberately discarded here — production has nothing to do with it. The
        // expression lambda still binds to OnMount's Action<FrameworkElement> because a method
        // invocation is a statement expression, which C# converts to a void-returning delegate.
        grid = grid
            .IsTabStop(true)
            .OnPointerReleased(HoldRootFocusThroughRelease)
            .OnMount(fe => WireGridKeyDown(fe, state, elRef));

        return grid;
    }

    /// <summary>
    /// Attach the grid root's KeyDown handler, replacing any handler a previous mount of the same
    /// control left behind. Returns <c>true</c> when a stale handler was displaced.
    /// </summary>
    /// <remarks>
    /// This is the production wiring path — <c>OnMount</c> calls exactly this — so a test that
    /// drives it is testing the real thing rather than a copy that can drift.
    /// </remarks>
    internal static bool WireGridKeyDown(
        FrameworkElement fe, DataGridState<T> state, Ref<DataGridElement<T>> elRef)
    {
        var wiring = DataGridKeyDownWiring.GetOrCreate(fe);
        var displaced = wiring.Handler is not null;
        if (wiring.Handler is not null)
            fe.RemoveHandler(UIElement.KeyDownEvent, wiring.Handler);

        var handler = new Microsoft.UI.Xaml.Input.KeyEventHandler((sender, e) =>
            {
                var currentEl = elRef.Current;
                // Settle the claim FIRST, from a chord with no modifiers. ShouldHandleKey is
                // modifier-blind by contract (see its remarks), so the answer is the same either
                // way — and deciding it here means the keyboard is probed only for the handful of
                // keys the grid owns, never for ordinary typing, which reaches this
                // handledEventsToo handler too. That contract is enforced by
                // DataGridKeyChordTests.ShouldHandleKey_IsModifierBlind_SoTheCaptureGateCannotDropChords,
                // so this gate cannot start silently dropping chords.
                if (ShouldHandleKey(state, currentEl, KeyChord.Unmodified(e.Key)))
                {
                    e.Handled = true;
                    // Snapshot the key AND its modifiers here, before anything else defers — this is
                    // the only moment the two are known to agree. KeyRoutedEventArgs carries no
                    // modifier state, so it has to come from the live keyboard, and dispatch below is
                    // deferred: reading Shift inside HandleKeyDown would sample the keyboard a frame
                    // or more later and race the user releasing it, making Shift+Tab intermittently
                    // wrong. (#987)
                    var chord = KeyChord.Capture(e.Key);
                    // Claim the one focus-out that an editing Tab causes, synchronously, before either
                    // handler defers. ShouldClaimNextLostFocus owns the predicate — and note it is
                    // deliberately BROADER than the cell-only guard #987 shipped inline here: row edit
                    // now moves real focus between editors within the row (#976), so that focus-out is
                    // owed the same claim whenever the row has a focus target. Direction-agnostic on
                    // purpose for row edit: Shift+Tab moves focus backward out of the grid just as
                    // Tab moves it forward out, so the same one-shot claim is owed to both. Cell
                    // edit uses the captured direction to claim only landings that can reopen an
                    // editor and therefore settle the claim.
                    if (ShouldClaimNextLostFocus(state, chord))
                        state.SuppressNextLostFocusCommit = true;
                    Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                    {
                        HandleKeyDown(state, currentEl, chord);
                    });
                }
            });

        wiring.Handler = handler;
        fe.AddHandler(
            UIElement.KeyDownEvent,
            handler,
            true); // handledEventsToo — receive Tab even after FocusManager handles it

        return displaced;
    }

    // ── Data rows ────────────────────────────────────────────────────

    /// <summary>
    /// Test seam (issue #919). Builds the virtualized data-row host exactly as
    /// <see cref="Render"/> does, so the headless regression tests can assert the
    /// virtualization mode (fixed vs measured row height) the grid asks for.
    /// </summary>
    internal static Element BuildDataRowsForTests(
        DataGridState<T> state,
        IReadOnlyList<FieldDescriptor> columns,
        DataGridElement<T> el,
        TypeRegistry registry)
        => RenderDataRows(state, columns, el, registry);

    /// <summary>
    /// Test seam (issue #919). Builds a single data row with the same column layout
    /// <see cref="RenderDataRows"/> would pass, so the headless regression tests can assert
    /// that a row's ROOT element type never changes across expand / edit / commit states.
    /// </summary>
    internal static Element BuildRowForTests(
        int index,
        DataGridState<T> state,
        IReadOnlyList<FieldDescriptor> columns,
        DataGridElement<T> el,
        TypeRegistry registry)
    {
        var (colWidths, gridDef) = state.GetColumnLayout(
            columns,
            el.RowDetailTemplate is not null,
            el.SelectionMode != SelectionMode.None,
            el.Editable && el.EditMode == EditMode.Row);
        return RenderRow(index, state, columns, el, registry, colWidths, gridDef);
    }

    private static Element RenderDataRows(
        DataGridState<T> state,
        IReadOnlyList<FieldDescriptor> columns,
        DataGridElement<T> el,
        TypeRegistry registry,
        Ref<FrameworkElement?>? focusDebtRef = null)
    {
        var totalItems = state.ItemCount;
        var selectable = el.SelectionMode != SelectionMode.None;
        var editable = el.Editable;

        // Cache the per-column pixel widths + the shared GridDefinition in state. Rebuilt only when
        // a column changes (see DataGridState.GetColumnLayout) — this eliminates the per-render
        // double[] + string[] + per-column double.ToString. The header row and every data row reuse
        // the same GridDefinition reference, so the reconciler skips re-applying its
        // ColumnDefinitions each render.
        var hasRowDetailTemplate = el.RowDetailTemplate is not null;
        var hasRowEditActions = editable && el.EditMode == EditMode.Row;
        var (colWidths, gridDef) = state.GetColumnLayout(
            columns, hasRowDetailTemplate, selectable, hasRowEditActions);

        // Issue #919 — VirtualListComponent's fixed-height fast path stamps `.Height(rowHeight)`
        // on every row, which clips an expanded row's detail pane. Fall back to measured
        // (variable-height) virtualization only while a row is actually expanded; a detail-capable
        // grid with everything collapsed keeps the O(1) offset fast path.
        var hasExpandedRow = hasRowDetailTemplate && state.ExpandedRows.Count > 0;

        return VirtualList(
            itemCount: totalItems,
            renderItem: index =>
            {
                return RenderRow(index, state, columns, el, registry, colWidths, gridDef, focusDebtRef);
            },
            itemHeight: hasExpandedRow ? null : el.RowHeight,
            estimatedItemHeight: hasExpandedRow
                ? (el.RowHeight ?? el.EstimatedRowHeight)
                : el.EstimatedRowHeight,
            spacing: 0,
            getItemKey: index =>
            {
                return state.GetRowKeyAt(index) ?? index.ToString();
            },
            @ref: vlRef =>
            {
                // Wire up the scroll guard on the factory so RefreshRealizedItems
                // can bail out if scrolling restarted after forceRender was dispatched.
                if (vlRef.Repeater?.ItemTemplate is Core.ElementFactory<int> factory)
                {
                    factory.ShouldSkipRefresh ??= () =>
                    {
                        return state.LastScrollTick > state.RenderDispatchTick
                               && state.RenderDispatchTick > 0;
                    };
                }
            },
            onVisibleRangeChanged: (first, last) =>
            {
                // Stamp scroll activity so StateChanged can defer re-renders.
                state.LastScrollTick = global::System.Diagnostics.Stopwatch.GetTimestamp();
                state.LastVisibleFirst = first;
                state.LastVisibleLast = last;

                // Prefetch blocks that are about to enter the viewport.
                // This triggers async loads; when they complete, ItemCount
                // grows and new items are realized with real data.
                state.EnsureRangeLoaded(first, last);
            }
        ).Flex(grow: 1);
    }

    private static Element RenderRow(
        int index,
        DataGridState<T> state,
        IReadOnlyList<FieldDescriptor> columns,
        DataGridElement<T> el,
        TypeRegistry registry,
        double[] colWidths,
        GridDefinition gridDef,
        Ref<FrameworkElement?>? focusDebtRef = null)
    {
        var item = state.GetItemAt(index);
        var keyStr = state.GetRowKeyAt(index);
        var isPlaceholder = item is null || keyStr is null;

        var rowKey = isPlaceholder ? default : new RowKey(keyStr!);
        var selectable = el.SelectionMode != SelectionMode.None;
        var editable = el.Editable && !isPlaceholder;
        var colCount = columns.Count;
        var isSelected = !isPlaceholder && selectable && state.IsSelected(rowKey);
        var isRowFocused = !isPlaceholder && index == state.FocusedRowIndex;

        var hasRowDetailTemplate = el.RowDetailTemplate is not null;
        var hasRowEditActions = editable && el.EditMode == EditMode.Row;
        var expandOffset = hasRowDetailTemplate ? 1 : 0;
        var cellOffset = expandOffset + (selectable ? 1 : 0);
        var cells = new Element?[colCount + cellOffset + (hasRowEditActions ? 1 : 0)];

        // Expand/collapse toggle — embedded in the Grid as column 0.
        // Avoids wrapping every row in a FlexRow (which adds Yoga layout overhead).
        if (hasRowDetailTemplate)
        {
            var isExpanded = !isPlaceholder && state.IsExpanded(rowKey);
            var expandIcon = isExpanded ? "\u25BC" : "\u25B6";
            cells[0] = TextBlock(expandIcon)
                .FontSize(10).Opacity(0.6)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                // #671: reference-stable expand handler (cached per rowKey) so the toggle cell can
                // skip across renders. Placeholders (no key) share the stable no-op.
                .OnTapped(isPlaceholder ? StableNoopTap : state.GetExpandHandler(rowKey))
                .Grid(row: 0, column: 0);
        }

        if (selectable)
        {
            cells[expandOffset] = TextBlock(isSelected ? "\u2713" : "")
                .FontSize(12)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                .Grid(row: 0, column: expandOffset);
        }

        var isRowInRowEdit = !isPlaceholder && state.IsRowEditing && state.EditingRowKey?.Equals(rowKey) == true;

        for (int c = 0; c < colCount; c++)
        {
            var col = columns[c];
            var value = isPlaceholder ? null : col.GetValue(item!);
            var isCellFocused = isRowFocused && c == state.FocusedColIndex;
            var isCellEditing = !isPlaceholder && !isRowInRowEdit
                                && state.EditingRowKey?.Equals(rowKey) == true
                                && state.EditingColumnName == col.Name;
            var isColInRowEdit = isRowInRowEdit && state.IsColumnInRowEdit(rowKey, col.Name);

            Element cellContent;
            if (isCellEditing)
            {
                cellContent = WithEditorFocusRequest(
                    RenderEditingCell(col, state, registry), state, rowKey, col.Name, focusDebtRef);
            }
            else if (isColInRowEdit)
            {
                cellContent = WithEditorFocusRequest(
                    RenderRowEditingCell(col, state, registry), state, rowKey, col.Name, focusDebtRef);
            }
            else if (!isPlaceholder && el.CellTemplate is not null)
            {
                cellContent = el.CellTemplate(new CellContext<T>(item!, rowKey, col, value, false, _ => { }));
            }
            else if (isPlaceholder)
            {
                // Placeholder cell: use custom template or default shimmer bar.
                // Must produce the same element TYPE as RenderCell (a Text with Padding)
                // so RefreshRealizedItems can patch properties without structural changes.
                cellContent = el.PlaceholderCellTemplate is not null
                    ? el.PlaceholderCellTemplate(col, colWidths[c])
                    : RenderDefaultPlaceholderCell(col, colWidths[c]);
            }
            else
            {
                cellContent = RenderCell(col, value, registry);

                // Highlight cell if it matches the search query
                if (state.SearchQuery is not null && value is not null)
                {
                    var valueStr = value.ToString() ?? "";
                    if (DataGridText.Contains(valueStr, state.SearchQuery))
                        cellContent = cellContent.Background(SystemAttentionBackground);
                }
            }

            var cell = cellContent.VAlign(VerticalAlignment.Center);

            // Validation error indicator — red border when field has errors
            var hasValidationError = (isCellEditing || isColInRowEdit)
                                     && state.EditValidation is not null
                                     && state.EditValidation.HasError(col.Name);
            if (hasValidationError)
            {
                cell = cell.WithBorder(SystemCritical, 2);
            }
            // Focus indicator — property change only, no structural change
            else if (isCellFocused && !isCellEditing && !isColInRowEdit)
            {
                cell = cell.WithBorder(Accent, 2);
            }

            // Click to edit (deferred) — only for Cell edit mode
            if (editable && el.EditMode == EditMode.Cell
                && !isCellEditing && !isRowInRowEdit
                && !col.IsReadOnly && col.SetValue is not null)
            {
                // #671: reference-stable click-to-edit handler (cached per (rowKey, column)). It
                // resolves the live row + column index at click time, so it always edits the right
                // cell after a mutation/sort, while its stable identity lets unchanged cells skip.
                cell = cell.OnTapped(state.GetCellEditHandler(rowKey, col.Name));
            }

            cells[c + cellOffset] = cell.Grid(row: 0, column: c + cellOffset);
        }

        // Row-mode edit actions column: Edit button or Save/Cancel
        if (hasRowEditActions)
        {
            var actionsCol = colCount + cellOffset;
            cells[actionsCol] = isRowInRowEdit
                ? RenderSaveCancelButtons(state, el).Grid(row: 0, column: actionsCol)
                : RenderEditButton(state, index).Grid(row: 0, column: actionsCol);
        }

        var rowBg = isSelected ? SubtleFill
            : isRowFocused ? ControlFillSecondary
            : (index % 2 == 0 ? LayerFill : CardBackground);
        // Use a WinUI Grid with pixel column definitions instead of FlexRow.
        // Grid with pixel columns avoids Yoga layout entirely — the dominant
        // cost identified by profiling. Construct it directly with the cached, shared
        // GridDefinition (FilterRowChildren mirrors the Grid(...) factory's child handling) so the
        // reconciler reuses the definition reference and skips rebuilding ColumnDefinitions.
        var needsRowShell = el.RowDetailTemplate is not null
            || el.Editable
            || el.OnRowChanged is not null;
        Element row = new GridElement(gridDef, FilterRowChildren(cells))
        {
            Key = needsRowShell ? "row" : null,
        };
        row = row.Background(rowBg);

        // Click handler — always present (maintains element tree structure).
        // #671: reference-stable per-row pointer handler (cached per rowKey) so unchanged rows can
        // skip across renders. It resolves the live row index at click time (correct after a
        // mutation/sort), commits an in-flight edit on a different row, focuses, and runs selection.
        // Placeholders (no key) share the stable no-op — the original handler early-returned for them.
        row = row.OnPointerPressed(isPlaceholder ? StableNoopPointer : state.GetRowPointerHandler(rowKey));

        // Per-row validation visualizer — always evaluate (never emitted for placeholders
        // since isEditingThisRow is false).
        Element? validationSummary = null;
        var isEditingThisRow = !isPlaceholder && state.EditingRowKey?.Equals(rowKey) == true;
        if (isEditingThisRow && state.HasValidationErrors)
        {
            var messages = state.GetAllValidationMessages();
            var errorTexts = messages
                .Where(m => m.Severity == Validation.Severity.Error)
                .Select(m => m.Text);
            var errorSummary = string.Join("; ", errorTexts);

            validationSummary = TextBlock(errorSummary)
                .Foreground(SystemCritical).FontSize(11).Padding(horizontal: 8, vertical: 2)
                .WithKey("validation");
        }

        // Async commit: loading indicator during commit
        if (!isPlaceholder && state.IsCommitting(rowKey))
        {
            row = row.Opacity(0.6);
        }

        // Async commit: error display after failed commit
        Element? commitErrorBar = null;
        var commitError = isPlaceholder ? null : state.GetCommitError(rowKey);
        if (commitError is not null)
            commitErrorBar = RenderCommitErrorBar(state, rowKey, commitError);

        // Row detail expansion — expand icon is already in the Grid (column 0).
        Element? detailPane = null;
        if (el.RowDetailTemplate is not null && !isPlaceholder && state.IsExpanded(rowKey))
        {
            detailPane = el.RowDetailTemplate(item!, rowKey)
                .Padding(horizontal: 16, vertical: 8)
                .Background(CardBackground)
                .WithKey("detail");
        }

        // Issue #919 — the row's ROOT element type must never change across renders. Rows are
        // virtualized through ItemsRepeater, and a realized container CANNOT be swapped from
        // managed code (ItemsRepeater is a FrameworkElement, not a Panel), so a Grid -> FlexPanel
        // flip on expand desynced ElementFactory's realized-row bookkeeping and threw
        // InvalidCastException on the next render pass.
        //
        // Grids that can ever grow a row therefore ALWAYS wrap the row Grid in a stable VStack
        // shell; the extras below are ordinary conditional children, which the child reconciler
        // adds/removes natively. VStack (StackPanel) is deliberate: it keeps the shell off the
        // Yoga layout path that the per-row FlexRow wrapper used to cost.
        //
        // The decision reads ONLY element-level props — never per-row or placeholder state — so an
        // async-paging placeholder resolving into a loaded row can't flip the root type either.
        // Grids without these features keep the bare Grid root and pay nothing.
        if (!needsRowShell)
            return row;

        // The shell must not inherit the fixed row height. VirtualListComponent only stamps
        // .Height(RowHeight) on the item while itemHeight is non-null, and RenderDataRows
        // drops that to null as soon as ANY row is expanded (so the detail pane isn't
        // clipped) — which would otherwise let every COLLAPSED sibling shrink from RowHeight
        // to its natural content height, i.e. the whole list visibly reflows when one row
        // opens. Pin the height on the inner row Grid instead: collapsed rows stay exactly
        // RowHeight in both modes, while the shell is free to measure row + detail.
        if (el.RowHeight.HasValue)
            row = row.Height(el.RowHeight.Value);

        // Stable keys, not positional slots. The optional children are compacted out when
        // null, so without keys a validation summary appearing would shift the detail pane
        // down a slot, diff it against a TextBlock, and remount the whole detail subtree —
        // discarding any state its component holds mid-edit.
        return VStack(
            spacing: 0,
            row,
            validationSummary,
            commitErrorBar,
            detailPane);
    }

    // ── Cell rendering ──────────────────────────────────────────────

    // Shared cell padding: left, top, right, bottom. The extra right padding
    // creates a forced gutter between adjacent columns so content — including
    // right-aligned numbers and colored pills — can't visually merge into the
    // neighbor cell.
    internal const double CellPadLeft = 8, CellPadTop = 4, CellPadRight = 12, CellPadBottom = 4;

    private static Element RenderCell(
        FieldDescriptor col, object? value, TypeRegistry registry)
    {
        if (col.CellRenderer is not null && value is not null)
            return col.CellRenderer(value).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        if (col.FormatValue is not null)
            return TextBlock(col.FormatValue(value)).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        var registryRenderer = registry.GetCellRenderer(col.FieldType);
        if (registryRenderer is not null && value is not null)
            return registryRenderer(value).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        var registryFormatter = registry.GetFormatter(col.FieldType);
        if (registryFormatter is not null)
            return TextBlock(registryFormatter(value)).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        if (value is bool boolVal)
            return TextBlock(boolVal ? "\u2713" : "").Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        if (value is double d)
            return TextBlock(d.ToString("G")).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        if (value is float f)
            return TextBlock(f.ToString("G")).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);

        return TextBlock(value?.ToString() ?? "").Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom);
    }

    private static Element RenderEditingCell(
        FieldDescriptor col, DataGridState<T> state, TypeRegistry registry)
    {
        var currentValue = state.EditingValue;

        Func<object, Action<object>, Element>? editor = col.Editor;
        if (editor is null)
            editor = registry.ResolveEditor(col.FieldType, EditorTier.Compact);
        if (editor is null)
            editor = registry.ResolveEditor(col.FieldType, EditorTier.Standard);

        if (editor is not null)
            return DataGridEditorAlignment.AlignWithCell(editor(currentValue!, v => state.UpdateEditingValue(v)));

        return DataGridEditorAlignment.AlignWithCell(TextBox(currentValue?.ToString() ?? "", s => state.UpdateEditingValue(s)));
    }

    private static Element RenderRowEditingCell(
        FieldDescriptor col, DataGridState<T> state, TypeRegistry registry)
    {
        var currentValue = state.GetRowEditValue(col.Name);

        Func<object, Action<object>, Element>? editor = col.Editor;
        if (editor is null)
            editor = registry.ResolveEditor(col.FieldType, EditorTier.Compact);
        if (editor is null)
            editor = registry.ResolveEditor(col.FieldType, EditorTier.Standard);

        var colName = col.Name;
        if (editor is not null)
            return DataGridEditorAlignment.AlignWithCell(editor(currentValue!, v => state.UpdateRowEditValue(colName, v)));

        return DataGridEditorAlignment.AlignWithCell(TextBox(currentValue?.ToString() ?? "", s => state.UpdateRowEditValue(colName, s)));
    }

    // ── Editor focus (#976) ─────────────────────────────────────────

    /// <summary>
    /// Whether this key press is about to move focus off an editor in a way the grid's
    /// <c>LostFocus</c> safety-net would misread as "the user left, commit" — i.e. whether the
    /// KeyDown handler should claim that one focus-out via
    /// <see cref="DataGridState{T}.SuppressNextLostFocusCommit"/>.
    /// </summary>
    /// <remarks>
    /// Called SYNCHRONOUSLY from the KeyDown handler, before either handler defers, so the guard
    /// is robust to dispatcher ordering.
    ///
    /// <para><b>Cell edit</b> — Tab moves real focus out of the single-tab-stop grid. When the
    /// editing-Tab path (<c>HandleKeyDown</c>) can reopen an editor on the landing cell, a second
    /// commit from LostFocus would tear that editor straight back down. When it lands on a read-only,
    /// hidden, or boundary cell, no editor-focus request will run, so there is no claim to suppress:
    /// the ordinary deferred LostFocus net is allowed to observe that the edit ended.</para>
    ///
    /// <para><b>Row edit (#976)</b> — same claim, different reason. Native Tab has already walked
    /// focus onto Save/Cancel or out of the grid, and LostFocus enqueues its "is focus still inside
    /// the grid?" check BEFORE our focus request is enqueued, so it would see focus outside and
    /// commit the whole row — exactly the symptom #976 fixes. Gated on
    /// <see cref="DataGridState{T}.HasRowEditFocusTarget"/> so we only claim a focus-out when there
    /// is an editor to pull focus back to; claiming one otherwise leaves the one-shot flag armed to
    /// swallow a later legitimate blur-commit (the bug class
    /// <c>Interactive_DataGrid_EditingTabToReadOnly_DoesNotSuppressNextCommit</c> covers).</para>
    ///
    /// <para><b>Where the guarantee actually completes.</b> This gate is LOGICAL — it asks whether a
    /// visible editable column exists, which is all that is knowable synchronously in KeyDown. It
    /// cannot promise the PHYSICAL outcome: two dispatcher ticks later a custom
    /// <c>col.Editor</c> whose whole subtree refuses focus makes <c>TryFocusEditor</c> return false,
    /// and by then this claim has already been consumed by the routed LostFocus (which returned
    /// early, scheduling no "is focus still inside?" check). The gap is closed by a one-shot
    /// <i>focus debt</i>: the LostFocus handler records the grid root it disarmed itself on, and
    /// <see cref="ScheduleFocus"/> repays that debt by pulling focus back to the root when — and
    /// only when — its own focus attempt fails. That re-arms the blur-commit net. So the invariant
    /// "a claimed focus-out is always cancelled out" is carried by the two together, never by this
    /// predicate alone — do not read the gate as a guarantee on its own.</para>
    /// </remarks>
    internal static bool ShouldClaimNextLostFocus(DataGridState<T> state, VirtualKey key)
        => ShouldClaimNextLostFocus(state, KeyChord.Unmodified(key));

    internal static bool ShouldClaimNextLostFocus(DataGridState<T> state, KeyChord chord)
    {
        if (chord.Key != VirtualKey.Tab || !state.IsEditing) return false;
        if (state.IsRowEditing) return state.HasRowEditFocusTarget();

        return state.HasCellEditFocusTarget(chord.Shift ? -1 : +1);
    }

    /// <summary>
    /// Attach a real-XAML-focus request to an editor cell, if the state has one armed for
    /// exactly this cell. Cells with no pending request are returned untouched, so they keep
    /// byte-identical modifiers and stay on the reconciler's shallow-skip path.
    /// </summary>
    /// <remarks>
    /// Deliberately not <c>ElementRef</c> + <c>FocusManager.Focus</c>. One ref shared across the
    /// row and rebound from cell A to cell B is reconcile-ORDER dependent: the reconciler clears
    /// the old cell's ref and sets the new cell's ref in child order, so moving focus *backward*
    /// sets B then clears A and the ref ends up null. A hook attached to the specific cell that
    /// should receive focus has no such ordering hazard.
    ///
    /// Both hooks are needed because the reconciler runs exactly one of them per reconcile:
    /// OnMount only when <c>oldM is null</c> (cell-mode edit — the cell flips TextBlock → editor),
    /// OnUpdate only when it isn't (row-mode Tab between two already-mounted editors).
    /// </remarks>
    private static Element WithEditorFocusRequest(
        Element editor,
        DataGridState<T> state,
        RowKey rowKey,
        string columnName,
        Ref<FrameworkElement?>? focusDebtRef = null)
    {
        return state.HasEditorFocusRequest(rowKey, columnName)
            ? ArmEditorFocus(editor, state, rowKey, columnName, focusDebtRef)
            : editor;
    }

    // Separate from WithEditorFocusRequest so an editor without a request allocates no closure.
    private static Element ArmEditorFocus(
        Element editor,
        DataGridState<T> state,
        RowKey rowKey,
        string columnName,
        Ref<FrameworkElement?>? focusDebtRef)
    {
        void Arm(FrameworkElement fe)
        {
            // One-shot: the first hook to run claims it, so a later re-render of the same
            // still-armed tree can't yank focus back out from under the user.
            if (!state.TryConsumeEditorFocusRequest(rowKey, columnName)) return;

            // Stamp the generation the claim belongs to. The actual Focus() is deferred, and
            // between now and then the edit can end or a newer request can supersede this one;
            // ScheduleFocus re-checks both against this stamp before touching XAML.
            ScheduleFocus(fe, state, rowKey, columnName, state.FocusRequestVersion, focusDebtRef);
        }

        Action<FrameworkElement> arm = Arm;
        return editor.OnMountAdd(arm).OnUpdateAdd(arm);
    }

    /// <summary>
    /// Whether a claimed-but-not-yet-applied focus request is still the one the grid wants
    /// honoured. Pure state predicate, so it is testable without a live control.
    /// </summary>
    /// <remarks>
    /// Guards the window between claiming a request and the deferred <c>Focus()</c> landing:
    ///   • A newer request superseded this one (row-mode Tab pressed again before the tick ran).
    ///     Focusing the older cell would fight the newer one and land on whichever tick is last.
    ///   • The edit that armed the request already ended — commit, cancel, or a blur-commit.
    ///     Focusing now would yank the caret back onto a control the user has moved away from,
    ///     and <c>ElementPool</c> may already have recycled that control into a different row.
    /// </remarks>
    internal static bool IsFocusRequestStillCurrent(
        DataGridState<T> state, RowKey rowKey, string columnName, int version)
    {
        if (state.FocusRequestVersion != version) return false;
        if (state.EditingRowKey is not { } editingKey || !editingKey.Equals(rowKey)) return false;

        // Row mode keeps every editable cell of the row open, so the row key is the whole
        // identity. Cell mode has exactly one open editor, so the column must match too.
        return state.IsRowEditing
               || (state.IsEditing
                   && string.Equals(state.EditingColumnName, columnName, StringComparison.Ordinal));
    }

    /// <summary>
    /// Drop an unpaid focus debt once no edit remains that could ever settle it.
    /// </summary>
    /// <remarks>
    /// Called from the not-current arm of <c>Apply</c> — the only path that returns before the
    /// unconditional settlement below it, and therefore the only path that can strand a debt.
    ///
    /// The clear is conditional because that arm covers two situations and only one is terminal:
    ///   • Superseded while the edit is STILL OPEN — request v1 loses the version check to v2.
    ///     v2's own <c>Apply</c> settles the debt, so leave it; clearing here would drop a live one
    ///     and the suppressed blur-commit would never be repaid.
    ///   • The edit ENDED — commit, cancel, or blur-commit — before this tick ran. Nothing will
    ///     arm another request for it, so the pointer would survive to be honoured by some later,
    ///     unrelated failed focus move, yanking the caret back onto an old grid root.
    /// </remarks>
    internal static void SettleStaleFocusDebt(
        DataGridState<T> state, Ref<FrameworkElement?>? focusDebtRef)
    {
        if (focusDebtRef is null) return;
        if (state.IsEditing || state.IsRowEditing) return;

        focusDebtRef.Current = null;
    }

    /// <summary>
    /// Focus <paramref name="fe"/> once it can actually take focus.
    /// </summary>
    /// <remarks>
    /// Two deferrals, for two different reasons:
    ///   • <c>Loaded</c> — on mount, ApplyModifiers runs BEFORE the control is parented, and
    ///     Focus on an unparented control fails. Also covers a virtualized row realized on a
    ///     later dispatcher wave. The handler removes itself so a recycled control can't
    ///     re-focus on a later Loaded.
    ///   • dispatcher — even once loaded, the focus move has to land after WinUI's own Tab
    ///     focus navigation, which has already run by the time our handledEventsToo KeyDown
    ///     handler fires.
    ///
    /// Both deferrals re-check <see cref="IsFocusRequestStillCurrent"/> at the moment they run,
    /// because either one can outlive the edit that armed the request.
    ///
    /// <paramref name="focusDebtRef"/> carries the grid root of a blur-commit that was suppressed
    /// and not yet repaid — see the fallback inside <c>Apply</c>. A request that loses the
    /// staleness re-check returns before that fallback, so it hands the debt to
    /// <see cref="SettleStaleFocusDebt"/> rather than stranding it.
    /// </remarks>
    private static void ScheduleFocus(
        FrameworkElement fe,
        DataGridState<T> state,
        RowKey rowKey,
        string columnName,
        int version,
        Ref<FrameworkElement?>? focusDebtRef = null)
    {
        if (fe.IsLoaded)
        {
            Enqueue();
            return;
        }

        void OnLoaded(object s, RoutedEventArgs e)
        {
            fe.Loaded -= OnLoaded;
            Enqueue();
        }

        fe.Loaded += OnLoaded;

        void Enqueue()
        {
            void Apply()
            {
                if (!IsFocusRequestStillCurrent(state, rowKey, columnName, version))
                {
                    SettleStaleFocusDebt(state, focusDebtRef);
                    return;
                }

                // Settle any outstanding focus debt on this attempt, whatever the outcome. The
                // debt is one-shot for the same reason SuppressNextLostFocusCommit is: a pointer
                // that survives its own repayment would pull focus on some later, unrelated
                // failed focus move.
                var owed = focusDebtRef?.Current;
                if (focusDebtRef is not null) focusDebtRef.Current = null;

                if (TryFocusEditor(fe)) return;

                // XAML refused the focus move. That only needs repairing when a blur-commit was
                // actually suppressed on the strength of this traversal: the routed LostFocus
                // consumed SuppressNextLostFocusCommit and returned WITHOUT scheduling the "is
                // focus still inside the grid?" check, and no further LostFocus fires while focus
                // is already outside. Nothing re-arms the blur-commit net until the next grid
                // focus round-trip, so the row edit can sit open with focus outside the grid.
                //
                // Pulling focus back to the grid root re-arms it: the root is the element the
                // LostFocus handler is wired to, so the next blur runs the deferred check and
                // commits.
                //
                // Gated on an actually-suppressed blur rather than on any failed focus, which is
                // what keeps a programmatic BeginEdit from stealing focus away from wherever the
                // user was (a toolbar button, say) just because the editor refused it. With no
                // debt there is nothing to repay and this is a quiet no-op.
                if (owed is not null && !IsFocusInside(owed))
                    owed.Focus(FocusState.Programmatic);
            }

            // Two ways the deferral can be unavailable, and both must fall back rather than drop:
            // no dispatcher at all (headless harnesses), and TryEnqueue refusing (queue shutting
            // down). Dropping either would silently lose the focus request — which is precisely
            // the "editor never got focus" symptom this whole seam exists to fix, reappearing in
            // the one configuration nobody watches. Running inline is the weaker option (the
            // control may not be parented yet, so Focus can fail) but it is strictly better than
            // not asking at all, and IsFocusRequestStillCurrent still gates it. Mirrors
            // ElementFactory.ScheduleReRealize, which handles both arms the same way.
            var queue = fe.DispatcherQueue ?? Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            if (queue is null || !queue.TryEnqueue(Apply))
                Apply();
        }
    }

    /// <summary>
    /// Move real keyboard focus into an editor. Returns whether focus was taken, so the
    /// selftests can tell "we asked and XAML refused" from "we never asked".
    /// </summary>
    internal static bool TryFocusEditor(FrameworkElement fe)
    {
        // UIElement.Focus, not Control.Focus: a custom col.Editor may hand back a focusable
        // non-Control root (a RichTextBlock with text selection on, or any UIElement with
        // IsTabStop set), which a Control-typed check would silently decline to focus.
        if (fe.Focus(FocusState.Programmatic))
            return true;

        // A composite editor (a Grid wrapping a TextBox + a glyph) has a non-focusable ROOT,
        // so reach for the first focusable thing inside it — again without narrowing to Control.
        if (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(fe) is Microsoft.UI.Xaml.UIElement inner)
            return inner.Focus(FocusState.Programmatic);

        return false;
    }

    /// <summary>
    /// Whether real keyboard focus currently sits on <paramref name="root"/> or anywhere in its
    /// visual subtree.
    /// </summary>
    /// <remarks>
    /// Shared by the LostFocus safety net (which must NOT commit while focus is still inside the
    /// grid) and by <see cref="ScheduleFocus"/>'s fallback (which must NOT yank focus to the grid
    /// root when it is already inside). Deliberately one implementation: the two callers ask the
    /// same question, so a mutation that breaks one has to break both.
    ///
    /// A null focused element, or one that is not a <c>DependencyObject</c>, reports false — focus
    /// that cannot be located is treated as outside, which is the safe direction for both callers.
    ///
    /// A null <c>XamlRoot</c> reports false for the same reason: the element is disconnected, so
    /// focus cannot be inside it. That guard is load-bearing rather than cosmetic —
    /// <c>FocusManager.GetFocusedElement(null)</c> throws <c>ArgumentException</c> (measured, not
    /// assumed), and a disconnected element's <c>XamlRoot</c> really is null. <see cref="ScheduleFocus"/>
    /// reaches here on a later dispatcher tick, so the grid captured at LostFocus can have been
    /// unmounted in the interval.
    /// </remarks>
    private static bool IsFocusInside(FrameworkElement root)
    {
        if (root.XamlRoot is null) return false;

        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root.XamlRoot) is not DependencyObject focused)
            return false;

        for (DependencyObject? parent = focused; parent is not null;
             parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
        {
            if (ReferenceEquals(parent, root)) return true;
        }

        return false;
    }

    /// <summary>
    /// Move keyboard focus onto the grid root when it currently sits on one of the grid's own
    /// DESCENDANTS. Returns whether focus was moved. Wired as
    /// <see cref="DataGridState{T}.BeforeEditTransition"/>, which explains why (#1288).
    /// </summary>
    /// <remarks>
    /// <para>The root is the right place to park: it is a tab stop (<c>IsTabStop(true)</c>), it is
    /// the element the blur-commit net is wired to, and it survives every re-render, unlike the
    /// row's Edit button or a previous cell's editor. When an editor opens, its own deferred focus
    /// request then moves focus from the root into it, entirely inside the grid. When a row click
    /// only commits (it landed on a read-only cell), focus stays on the grid the user clicked
    /// rather than jumping to the next tab stop outside it. That second case also needs the root's
    /// release handler: a press parks from a deferred callback, so the button can come up after the
    /// park, and without <see cref="HoldRootFocusThroughRelease"/> an ancestor ScrollViewer would
    /// take focus on that release.</para>
    ///
    /// <para>Leaves focus alone in every other case, each for a reason:</para>
    /// <list type="bullet">
    /// <item><description>Focus already on the root — nothing the render removes holds it.</description></item>
    /// <item><description>Focus outside the grid — a programmatic <c>BeginEdit()</c> from a toolbar
    /// must not steal focus into the grid (the editor's own request decides that, as before).</description></item>
    /// <item><description>No focus, or no live root — nothing to protect.</description></item>
    /// </list>
    ///
    /// <para>Programmatic focus state, so parking shows no focus visual on the root.</para>
    /// </remarks>
    internal static bool ParkFocusOnGridRoot(FrameworkElement? root)
    {
        if (root?.XamlRoot is not { } xamlRoot) return false;

        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(xamlRoot) is not DependencyObject focused
            || ReferenceEquals(focused, root))
            return false;

        for (var parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(focused); parent is not null;
             parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
        {
            if (ReferenceEquals(parent, root))
                return root.Focus(FocusState.Programmatic);
        }

        return false;
    }

    /// <summary>
    /// Whether keyboard focus is on <paramref name="root"/> itself — not a descendant, not
    /// elsewhere. The condition under which <see cref="HoldRootFocusThroughRelease"/> claims a
    /// pointer release: focus inside the data area is already kept by its own ScrollViewer, and
    /// focus elsewhere is not the grid's to hold.
    /// </summary>
    internal static bool IsFocusOnRoot(FrameworkElement root)
        => root.XamlRoot is { } xamlRoot
           && ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(xamlRoot), root);

    // ── Header rendering ────────────────────────────────────────────

    private static Element RenderHeaderRow(
        DataGridState<T> state,
        IReadOnlyList<FieldDescriptor> columns,
        DataGridElement<T> el)
    {
        var hasRowDetailTemplate = el.RowDetailTemplate is not null;
        var selectable = el.SelectionMode != SelectionMode.None;
        var expandOffset = hasRowDetailTemplate ? 1 : 0;
        var cellOffset = expandOffset + (selectable ? 1 : 0);
        var colCount = columns.Count;

        var editable = el.Editable;
        var hasRowEditActions = editable && el.EditMode == EditMode.Row;

        // Reuse the cached column layout (shared with the data rows) so the header doesn't
        // rebuild the column-definition strings or re-run double.ToString each render.
        var (_, gridDef) = state.GetColumnLayout(
            columns, hasRowDetailTemplate, selectable, hasRowEditActions);

        var headerCells = new List<Element?>();

        if (hasRowDetailTemplate)
        {
            headerCells.Add(Border(Empty()).Grid(row: 0, column: 0));
        }

        if (selectable)
        {
            headerCells.Add(Border(Empty()).Grid(row: 0, column: expandOffset));
        }

        for (int i = 0; i < colCount; i++)
        {
            var col = columns[i];
            var sortDir = state.GetSortDirection(col.Name);
            var colName = col.Name;

            Element headerContent;
            if (el.HeaderTemplate is not null)
            {
                headerContent = el.HeaderTemplate(new HeaderContext(
                    col, sortDir,
                    () => state.ToggleSort(colName),
                    w => state.ResizeColumn(colName, w)));
            }
            else
            {
                headerContent = RenderDefaultHeader(col, sortDir, () => state.ToggleSort(colName), state, true);
            }

            if (el.AllowColumnResize || el.AllowColumnReorder)
            {
                // Overlay the header content and optional resize grip / reorder handler.
                var overlayChildren = new List<Element>
                {
                    headerContent.Grid(row: 0, column: 0)
                };

                if (el.AllowColumnResize)
                {
                    // Spec 062 §7 Track B (B3) — lazy GLOBAL registration of the
                    // resize-grip handler at its single emit site. Replaces core's
                    // former eager per-host registration (which would have become a
                    // core→Advanced reference once the grip moved out). Registration
                    // goes through the PUBLIC ControlRegistry seam (the same entry
                    // point a third-party control library uses); reading Done runs it
                    // once per process, synchronously, before the element mounts this
                    // same render — no timing risk, no consumer call — and keeps the
                    // grip trimmable when the data grid is unreachable.
                    _ = ResizeGripRegistration.Done;
                    var grip = new ResizeGripElement { Key = $"grip-{colName}" }
                        .Width(6)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Stretch)
                        .OnMount(fe => AttachResizeHandlers(fe, state, colName));
                    overlayChildren.Add(grip.Grid(row: 0, column: 0));
                }

                headerContent = new GridElement(ResizeOverlayDef, overlayChildren.ToArray());

                if (el.AllowColumnReorder)
                {
                    var capturedIdx = i;
                    headerContent = headerContent
                        .OnMount(fe => AttachReorderHandlers(fe, state, capturedIdx, columns, cellOffset));
                }
            }

            headerCells.Add(headerContent.Grid(row: 0, column: i + cellOffset));
        }

        if (hasRowEditActions)
        {
            headerCells.Add(
                TextBlock("").Padding(horizontal: 4, vertical: 6)
                    .Grid(row: 0, column: colCount + cellOffset));
        }

        return new GridElement(gridDef, FilterRowChildren(headerCells.ToArray()));
    }

    // Cached GridDefinition for the resize grip overlay. Using a static instance
    // ensures the reconciler sees the same reference across renders and takes the
    // fast update path (property changes only) instead of remounting the Grid.
    private static readonly GridDefinition ResizeOverlayDef = new(["*"], ["*"]);

    // Root grid layout caches (#129). The root grid always has a single "*" column and `gridRow`
    // leading "Auto" rows (optional search box / header row / total-count row) followed by a final
    // "*" data row. gridRow is 0..3, so all four row-definition arrays and their GridDefinitions
    // are built once and reused — avoiding a per-render string[] + GridDefinition allocation. The
    // stable GridDefinition reference also lets the reconciler skip re-applying the root grid's
    // row/column definitions when the optional-row count is unchanged.
    private static readonly string[] RootColsStar = ["*"];

    private static readonly string[][] RootRowDefsCache =
    [
        BuildRootRowDefs(0),
        BuildRootRowDefs(1),
        BuildRootRowDefs(2),
        BuildRootRowDefs(3),
    ];

    private static readonly GridDefinition[] RootGridDefCache =
    [
        new GridDefinition(RootColsStar, RootRowDefsCache[0]),
        new GridDefinition(RootColsStar, RootRowDefsCache[1]),
        new GridDefinition(RootColsStar, RootRowDefsCache[2]),
        new GridDefinition(RootColsStar, RootRowDefsCache[3]),
    ];

    // Builds the root grid's row definitions: `gridRow` leading "Auto" rows + a final "*" data row.
    private static string[] BuildRootRowDefs(int gridRow)
    {
        var rows = new string[gridRow + 1];
        for (int i = 0; i < gridRow; i++) rows[i] = "Auto";
        rows[gridRow] = "*";
        return rows;
    }

    // RenderRow runs for every realized row. The buttons few rows show get their own methods so
    // that only the rows that show them allocate the click closures.
    private static Element RenderSaveCancelButtons(DataGridState<T> state, DataGridElement<T> el) =>
        FlexRow(
            Button(ReactorStrings.Get(ReactorStringKeys.DataGridSave), () =>
            {
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                {
                    var editKey = state.EditingRowKey;
                    var origItem = editKey is not null ? GetOriginalItem(state, editKey.Value) : default;
                    var result = state.CommitRowEdit();
                    if (result is not null && el.OnRowChanged is not null)
                        HandleAsyncCommit(state, el, result.Value.Key, result.Value.NewItem, origItem!);
                });
            }).Padding(2),
            Button(ReactorStrings.Get(ReactorStringKeys.DataGridCancel), () =>
            {
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                {
                    state.CancelRowEdit();
                });
            }).Padding(2)
        ).VAlign(VerticalAlignment.Center);

    private static Element RenderEditButton(DataGridState<T> state, int index) =>
        Button(ReactorStrings.Get(ReactorStringKeys.DataGridEdit), () =>
        {
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
            {
                state.BeginRowEdit(index);
            });
        }).VAlign(VerticalAlignment.Center).Padding(horizontal: 2, vertical: 4);

    private static Element RenderCommitErrorBar(DataGridState<T> state, RowKey rowKey, string commitError) =>
        FlexRow(
            TextBlock(commitError).Foreground(SystemCritical).FontSize(11).Flex(grow: 1),
            Button(ReactorStrings.Get(ReactorStringKeys.DataGridDismiss), () =>
            {
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                {
                    state.DismissCommitError(rowKey);
                });
            })
        ).Padding(horizontal: 8, vertical: 2).WithKey("commit-error");

    // Mirrors Dsl.FilterChildren (which is private): flattens GroupElements and removes null /
    // EmptyElement children, with a fast path that aliases the input array when no expansion is
    // needed. Replicated here so the DataGrid can build GridElements directly with a cached
    // GridDefinition while preserving the exact child semantics of the Grid(...) factory.
    private static Element[] FilterRowChildren(Element?[] children)
    {
        bool needsExpansion = false;
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is null or GroupElement or EmptyElement)
            {
                needsExpansion = true;
                break;
            }
        }
        if (!needsExpansion) return (Element[])(object)children;

        var result = new List<Element>();
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is GroupElement group)
            {
                foreach (var gc in group.Children)
                {
                    if (gc is not null and not EmptyElement)
                        result.Add(gc);
                }
            }
            else if (children[i] is not null and not EmptyElement)
            {
                result.Add(children[i]!);
            }
        }
        return result.ToArray();
    }

    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush TransparentBrush =
        new(Microsoft.UI.Colors.Transparent);
    private static readonly Microsoft.UI.Xaml.Media.SolidColorBrush ResizeHoverBrush =
        new(Microsoft.UI.ColorHelper.FromArgb(0x40, 0x00, 0x78, 0xD4));

    /// <summary>
    /// Attaches pointer event handlers to a resize grip control for column drag resizing.
    /// Uses pointer capture so the drag remains responsive even when the pointer moves
    /// outside the grip area. Calls state.ResizeColumn() on each move, which triggers a
    /// normal Reactor re-render — the reconciler updates Width on existing controls without
    /// remounting (fast path via cached GridDefinition).
    /// </summary>
    private static void AttachResizeHandlers(
        FrameworkElement fe, DataGridState<T> state, string colName)
    {
        var grip = (ResizeGripControl)fe;
        var dragging = false;
        var startX = 0.0;
        var startWidth = 0.0;

        grip.PointerEntered += (s, _) =>
        {
            if (!dragging)
                ((ResizeGripControl)s!).Background = ResizeHoverBrush;
        };

        grip.PointerExited += (s, _) =>
        {
            if (!dragging)
                ((ResizeGripControl)s!).Background = TransparentBrush;
        };

        grip.PointerPressed += (s, e) =>
        {
            var props = e.GetCurrentPoint(null).Properties;
            if (!props.IsLeftButtonPressed) return;

            var el = (UIElement)s!;
            el.CapturePointer(e.Pointer);
            dragging = true;
            startX = e.GetCurrentPoint(null).Position.X;
            startWidth = state.GetColumnWidth(colName);
            e.Handled = true;
        };

        grip.PointerMoved += (s, e) =>
        {
            if (!dragging) return;
            var x = e.GetCurrentPoint(null).Position.X;
            state.ResizeColumn(colName, startWidth + (x - startX));
        };

        grip.PointerReleased += (s, e) =>
        {
            if (!dragging) return;
            var el = (UIElement)s!;
            el.ReleasePointerCapture(e.Pointer);
            dragging = false;
            e.Handled = true;
        };
    }

    /// <summary>
    /// Attaches pointer event handlers for column drag-and-drop reorder.
    /// Drag begins after a 5px horizontal threshold to avoid interfering with clicks.
    /// On release, computes the target column index from the drop X position and
    /// calls state.ReorderColumn().
    /// </summary>
    private static void AttachReorderHandlers(
        FrameworkElement fe, DataGridState<T> state, int sourceIndex,
        IReadOnlyList<FieldDescriptor> columns, int cellOffset)
    {
        var dragging = false;
        var dragStarted = false;
        var startX = 0.0;

        fe.PointerPressed += (s, e) =>
        {
            var props = e.GetCurrentPoint(null).Properties;
            if (!props.IsLeftButtonPressed) return;

            dragging = true;
            dragStarted = false;
            startX = e.GetCurrentPoint(null).Position.X;
        };

        fe.PointerMoved += (s, e) =>
        {
            if (!dragging) return;
            var x = e.GetCurrentPoint(null).Position.X;
            var delta = Math.Abs(x - startX);

            if (!dragStarted && delta > 5)
            {
                dragStarted = true;
                var el = (UIElement)s!;
                el.CapturePointer(e.Pointer);
                fe.Opacity = 0.5;
            }
        };

        fe.PointerReleased += (s, e) =>
        {
            if (!dragging) return;
            var el = (UIElement)s!;

            if (dragStarted)
            {
                el.ReleasePointerCapture(e.Pointer);
                fe.Opacity = 1.0;

                // Compute target index from the drop X position relative to column widths.
                var dropX = e.GetCurrentPoint(null).Position.X;
                var totalDelta = dropX - startX;

                // Estimate target column: walk columns accumulating widths.
                var targetIndex = sourceIndex;
                if (totalDelta > 0)
                {
                    // Dragging right
                    double accumulated = 0;
                    for (int c = sourceIndex + 1; c < columns.Count; c++)
                    {
                        var w = state.GetColumnWidth(columns[c].Name);
                        accumulated += w;
                        if (totalDelta > accumulated - w / 2)
                            targetIndex = c;
                        else
                            break;
                    }
                }
                else if (totalDelta < 0)
                {
                    // Dragging left
                    double accumulated = 0;
                    for (int c = sourceIndex - 1; c >= 0; c--)
                    {
                        var w = state.GetColumnWidth(columns[c].Name);
                        accumulated -= w;
                        if (totalDelta < accumulated + w / 2)
                            targetIndex = c;
                        else
                            break;
                    }
                }

                if (targetIndex != sourceIndex)
                    state.ReorderColumn(sourceIndex, targetIndex);
            }

            dragging = false;
            dragStarted = false;
            e.Handled = true;
        };

        fe.PointerCanceled += (s, e) =>
        {
            if (dragStarted)
            {
                fe.Opacity = 1.0;
            }
            dragging = false;
            dragStarted = false;
        };
    }

    private static Element RenderDefaultHeader(
        FieldDescriptor col, SortDirection? sortDir, Action toggleSort)
    {
        return RenderDefaultHeader(col, sortDir, toggleSort, null, false);
    }

    private static Element RenderDefaultHeader(
        FieldDescriptor col, SortDirection? sortDir, Action toggleSort,
        DataGridState<T>? state, bool showFilter)
    {
        var label = col.DisplayName ?? col.Name;
        var sortIndicator = sortDir switch
        {
            SortDirection.Ascending => " \u25B2",
            SortDirection.Descending => " \u25BC",
            _ => "",
        };

        var hasActiveFilter = state?.GetFilter(col.Name) is not null;
        var filterIcon = showFilter && col.Filterable
            ? TextBlock(hasActiveFilter ? "\u2BC7" : "\u2BC6")
                .FontSize(10).Opacity(hasActiveFilter ? 1.0 : 0.4).Padding(horizontal: 2, vertical: 0)
            : null;

        if (col.Sortable)
        {
            return Button(
                FlexRow(
                    TextBlock(label).SemiBold().Flex(grow: 1),
                    sortIndicator.Length > 0
                        ? TextBlock(sortIndicator).FontSize(10).Opacity(0.7)
                        : null,
                    filterIcon
                ) with { AlignItems = FlexAlign.Center },
                toggleSort)
                .Background("#00000000")
                .BorderThickness(0)
                .Padding(8, 6, 8, 6)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .HAlign(HorizontalAlignment.Stretch);
        }

        if (filterIcon is not null)
            return FlexRow(TextBlock(label).SemiBold().Flex(grow: 1), filterIcon).FlexPadding(horizontal: 8, vertical: 6);

        return TextBlock(label).SemiBold().Padding(horizontal: 8, vertical: 6);
    }

    // ── Keyboard handling ───────────────────────────────────────────

    private static bool ShouldHandleKey(DataGridState<T> state, DataGridElement<T> el, KeyChord chord)
    {
        // IsEditing is true in BOTH cell- and row-edit (BeginRowEdit also sets _editingRowKey), and
        // both modes claim the same three keys. This gate runs in the grid root's handledEventsToo
        // KeyDown handler, so the event has already bubbled up from the focused editor and WinUI's
        // FocusManager has already moved focus for Tab: setting e.Handled here stops the key going
        // further UP the tree, it does not stop the editor below from seeing it. HandleKeyDown is
        // where the two modes diverge; keep the key set here in sync with it.
        //
        // The claim is deliberately modifier-blind for every key it currently answers: Shift+Tab is
        // claimed exactly as Tab is, because HandleKeyDown handles both (walking backward instead of
        // forward). Gating a claim on a modifier here would hand that chord back to FocusManager and
        // the grid would never see it. The chord is threaded through so a future modifier-dependent
        // arm (Ctrl+Home / Ctrl+End, spec 017 §6.8) can be claimed and handled in step. (#987)
        //
        // That blindness is load-bearing, not incidental: the KeyDown handler in OnMount settles this
        // claim from KeyChord.Unmodified(e.Key) and only probes the real keyboard once the key is
        // claimed, so the grid does no modifier work for keys it does not own. Making this
        // modifier-dependent therefore ALSO requires moving KeyChord.Capture() back above that gate.
        // DataGridKeyChordTests.ShouldHandleKey_IsModifierBlind_SoTheCaptureGateCannotDropChords
        // fails if this drifts.
        if (state.IsEditing)
        {
            return chord.Key is VirtualKey.Enter or VirtualKey.Escape or VirtualKey.Tab;
        }

        return chord.Key switch
        {
            VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right => true,
            VirtualKey.Tab or VirtualKey.Home or VirtualKey.End => true,
            VirtualKey.Enter or VirtualKey.F2 => el.Editable,
            VirtualKey.Space => state.FocusedKey is not null && el.SelectionMode != SelectionMode.None,
            _ => false,
        };
    }

    private static void HandleKeyDown(DataGridState<T> state, DataGridElement<T> el, KeyChord chord)
    {
        // Row-mode edit MUST be dispatched before the single-cell block below. IsEditing is true
        // here too (BeginRowEdit sets _editingRowKey while leaving _editingColumnName null as the
        // row-mode signal), so without this branch Enter and Tab fall into the cell path and commit
        // with a null column name, leaving _isRowEditing set and the row's pending values dropped. (#853)
        if (state.IsRowEditing)
        {
            switch (chord.Key)
            {
                case VirtualKey.Enter:
                    {
                        var editRowKey = state.EditingRowKey;
                        var originalItem = editRowKey is not null ? GetOriginalItem(state, editRowKey.Value) : default;
                        var rowResult = state.CommitRowEdit();
                        if (rowResult is not null && el.OnRowChanged is not null)
                            HandleAsyncCommit(state, el, rowResult.Value.Key, rowResult.Value.NewItem, originalItem!);
                    }
                    return;

                case VirtualKey.Escape:
                    state.CancelRowEdit();
                    return;

                case VirtualKey.Tab:
                    // Tab keeps the grid's own cell cursor inside the row's editable columns and
                    // leaves the row in edit mode — a row commits only on Enter, Save, or
                    // click-away (spec 017 §6.7/§6.8). Shift+Tab walks the same ring backward,
                    // with the same never-commit guarantee.
                    //
                    // #976: this moves REAL keyboard focus too, not just the logical index. Native
                    // tab order alone is not enough — it walks on into Save/Cancel and then out of
                    // the grid, which trips the LostFocus blur-commit. Both directions arm a
                    // one-shot focus request (they share MoveRowEditFocus) that the renderer honours
                    // on the cell it lands on, so focus cycles among the row's editors. The move is
                    // dispatcher-deferred (it has to land after WinUI's own tab navigation), so it is
                    // NOT complete when this returns.
                    if (chord.Shift)
                        state.FocusPrevRowEditColumn();
                    else
                        state.FocusNextRowEditColumn();
                    return;
            }
            return;
        }

        if (state.IsEditing)
        {
            switch (chord.Key)
            {
                case VirtualKey.Enter:
                    {
                        var editRowKey = state.EditingRowKey;
                        var originalItem = editRowKey is not null ? GetOriginalItem(state, editRowKey.Value) : default;
                        var commitResult = state.CommitEdit();
                        if (commitResult is not null && el.OnRowChanged is not null)
                            HandleAsyncCommit(state, el, commitResult.Value.Key, commitResult.Value.NewItem, originalItem!);
                    }
                    return;

                case VirtualKey.Escape:
                    state.CancelEdit();
                    return;

                case VirtualKey.Tab:
                    {
                        var editRowKey = state.EditingRowKey;
                        var originalItem = editRowKey is not null ? GetOriginalItem(state, editRowKey.Value) : default;
                        // Shift+Tab commits the same cell Tab would; only the cell it lands on next
                        // differs. Both then reopen the editor when the landing cell is editable.
                        var tabResult = chord.Shift ? state.CommitAndMovePrev() : state.CommitAndMoveNext();
                        if (tabResult is not null && el.OnRowChanged is not null)
                            HandleAsyncCommit(state, el, tabResult.Value.Key, tabResult.Value.NewItem, originalItem!);
                        if (el.Editable)
                            state.BeginEdit();
                    }
                    return;
            }
            return;
        }

        switch (chord.Key)
        {
            case VirtualKey.Up:    state.MoveFocus(-1, 0);  break;
            case VirtualKey.Down:  state.MoveFocus(1, 0);   break;
            case VirtualKey.Left:  state.MoveFocus(0, -1);  break;
            case VirtualKey.Right: state.MoveFocus(0, 1);   break;
            case VirtualKey.Home:  state.FocusHome();        break;
            case VirtualKey.End:   state.FocusEnd();         break;

            case VirtualKey.Tab:
                if (chord.Shift) state.FocusPrevCell();
                else             state.FocusNextCell();
                break;

            case VirtualKey.Enter:
            case VirtualKey.F2:
                if (el.Editable) state.BeginEdit();
                break;

            case VirtualKey.Space:
                if (state.FocusedKey is not null && el.SelectionMode != SelectionMode.None)
                    state.HandleRowClick(state.FocusedKey.Value);
                break;
        }
    }

    /// <summary>Gets the item at the given row key position, for capturing pre-edit state.</summary>
    private static T? GetOriginalItem(DataGridState<T> state, RowKey key)
    {
        var idx = state.GetRowIndex(key);
        return idx >= 0 ? state.GetItemAt(idx) : default;
    }

    /// <summary>
    /// Test seam (issues #853, #987). Exposes the private key filter so the headless tests can pin
    /// which keys the grid claims in each edit mode without fabricating a WinUI KeyRoutedEventArgs.
    /// </summary>
    internal static bool ShouldHandleKeyForTests(DataGridState<T> state, DataGridElement<T> el, KeyChord chord)
        => ShouldHandleKey(state, el, chord);

    /// <summary>
    /// Test seam (issues #853, #987). Drives the private keyboard dispatcher so the headless tests
    /// can assert the cell- vs row-edit branch split and the Shift+Tab direction split. Pass an
    /// element with a null <c>OnRowChanged</c> to keep the async-commit (dispatcher) path out of a
    /// headless run.
    /// </summary>
    internal static void HandleKeyDownForTests(DataGridState<T> state, DataGridElement<T> el, KeyChord chord)
        => HandleKeyDown(state, el, chord);

    /// <summary>
    /// Test seam (issue #976). Exposes the private focus-location helper so a selftest can pin the
    /// disconnected-root guard against a live <c>XamlRoot</c>. Headless tests cannot reach this —
    /// every arm needs a real WinUI element — so the caller is a selftest fixture, not an xUnit test.
    /// </summary>
    internal static bool IsFocusInsideForTests(FrameworkElement root) => IsFocusInside(root);

    /// <summary>
    /// Default placeholder cell: a rounded gray bar that mimics a text shimmer.
    /// Produces a Text element with Padding — same structure as RenderCell —
    /// so RefreshRealizedItems can patch it to real content with property-only changes.
    /// </summary>
    private static Element RenderDefaultPlaceholderCell(FieldDescriptor col, double colWidth)
    {
        // Vary the bar width per column so it looks organic, not uniform
        var barText = new string('\u2003', Math.Max(1, (int)(colWidth / 24)));
        return TextBlock(barText).Padding(CellPadLeft, CellPadTop, CellPadRight, CellPadBottom)
            .Background(ControlFillSecondary).Opacity(0.5);
    }

    private static Element RenderDefaultLoading()
        => TextBlock(ReactorStrings.Get(ReactorStringKeys.DataGridLoading)).Opacity(0.5).Padding(16)
            .HAlign(HorizontalAlignment.Center);

    private static Element RenderDefaultEmpty()
        => TextBlock(ReactorStrings.Get(ReactorStringKeys.DataGridEmpty)).Opacity(0.5).Padding(16)
            .HAlign(HorizontalAlignment.Center);

    // The heading always shows; the exception's type and message only when Reactor's built-in
    // render-error fallback would show details (a Debug build, or a debugger attached), so a
    // shipped app doesn't put load-failure details (server names, paths, query text) on screen.
    private static Element RenderDefaultError(Exception ex)
    {
        var heading = TextBlock(ReactorStrings.Get(ReactorStringKeys.DataGridLoadFailed)).FontSize(14).Bold().Foreground(SystemCritical);
        if (!ErrorFallback.ShowsDetails)
            return FlexColumn(heading).Padding(16);
        return FlexColumn(
            heading,
            TextBlock(ex.GetType().Name).FontSize(11).Opacity(0.6),
            TextBlock(ex.Message).FontSize(12).Opacity(0.8)
        ).Padding(16);
    }

    /// <summary>
    /// Routes a committed row edit to the installed <see cref="DataGridState{T}.CommitDispatcher"/>
    /// — the DataGrid's <c>UseMutation</c> handle by default — or, when none is installed, straight
    /// to <c>OnRowChanged</c> through a thread-pool fallback. No-op when the element has no
    /// <c>OnRowChanged</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Dispatcher path</b> — taken whenever <see cref="DataGridState{T}.CommitDispatcher"/> is
    /// installed, which every grid rendered through <see cref="DataGridComponent{T}"/> does on each
    /// render that has an <c>OnRowChanged</c>. What this method guarantees here is narrow: the
    /// delegate is <b>invoked on the calling thread</b>, and nothing else happens for the commit.
    /// Where <c>OnRowChanged</c> ends up is then the delegate's business. The one
    /// <see cref="DataGridComponent{T}"/> installs calls <c>Mutation.RunAsync</c>, whose
    /// <c>OnOptimistic</c> snapshots the pre-edit item into <see cref="DataGridState{T}"/>,
    /// <c>OnSuccess</c> clears the committing flag and <c>OnError</c> writes the error into the
    /// row's banner; <c>RunAsync</c> runs the mutator synchronously and the mutator calls
    /// <c>OnRowChanged</c> before its first <c>await</c>, so under that dispatcher the callback
    /// reaches the committing thread too — the UI thread for an edit commit. (Whatever the
    /// callback itself awaits may of course resume elsewhere.) A dispatcher of your own owes
    /// callers that contract if it wants to keep it.
    /// </para>
    /// <para>
    /// <b>Fallback path</b> — taken when no dispatcher is installed: the headless unit tests, and
    /// the stale-handler case in the next paragraph. It does <b>not</b> run on the calling thread:
    /// it mirrors the pre-Phase-3 pattern and offloads <c>OnRowChanged</c> with <c>Task.Run</c>, so
    /// <b>the callback runs on a thread-pool thread</b>. The committing thread's
    /// <c>DispatcherQueue</c> is captured before the offload and the follow-up
    /// <see cref="DataGridState{T}.CompleteAsyncCommit"/> /
    /// <see cref="DataGridState{T}.FailAsyncCommit"/> writes are posted back onto it with
    /// <c>TryEnqueue</c> — best-effort, since its result is not checked, so a queue that is
    /// shutting down can drop them. When the committing thread has no dispatcher queue those
    /// writes are applied directly on the pool thread instead.
    /// </para>
    /// <para>
    /// A grid rendered through <see cref="DataGridComponent{T}"/> does not normally reach the
    /// fallback: each render assigns <c>CommitDispatcher</c> non-null exactly when that render's
    /// <c>OnRowChanged</c> is non-null, and this method returns early when <c>OnRowChanged</c> is
    /// null. It is not dead code, though — the two can disagree. The blur-commit <c>LostFocus</c>
    /// handler is built once and captures its first render's element, so if <c>OnRowChanged</c> is
    /// later dropped that stale closure can still call in after <c>CommitDispatcher</c> has been
    /// cleared. This method is <c>private static</c>, so that disagreement is the only route in
    /// at runtime — a consumer holding its own <see cref="DataGridState{T}"/> cannot call it, and
    /// the unit tests reach it by reflection.
    /// </para>
    /// <para>
    /// <c>originalItem</c> is declared non-nullable, but every call site resolves it by row index
    /// immediately before committing and passes <c>default!</c> when that lookup fails — no row
    /// being edited, or a key that no longer maps to a loaded row. Both arms forward it as-is
    /// (the fallback into <see cref="DataGridState{T}.BeginAsyncCommit"/>), so the pre-edit
    /// snapshot a revert would restore can be <c>default</c>.
    /// </para>
    /// <para>
    /// Keep this description in step with the two arms below. <c>DataGridCommitThreadingTests</c>
    /// pins what each arm actually does with the callback's thread, so it is the thing to consult
    /// — and to re-run — if you change either one (issue #958).
    /// </para>
    /// </remarks>
    private static void HandleAsyncCommit(
        DataGridState<T> state,
        DataGridElement<T> el,
        RowKey key,
        T newItem,
        T originalItem)
    {
        if (el.OnRowChanged is null) return;

        if (state.CommitDispatcher is { } dispatch)
        {
            dispatch(key, newItem, originalItem);
            return;
        }

        // Fallback — no UseMutation dispatcher installed. Mirror the pre-Phase-3 Task.Run
        // pattern so headless / non-hook consumers keep working: OnRowChanged runs on a
        // thread-pool thread, not on this one. This is the fallback path described in the
        // <remarks> above — change the two together.
        CommitOnThreadPool(state, el.OnRowChanged, key, newItem, originalItem);
    }

    private static void CommitOnThreadPool(
        DataGridState<T> state,
        Func<RowKey, T, Task> onRowChanged,
        RowKey key,
        T newItem,
        T originalItem)
    {
        var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        state.BeginAsyncCommit(key, originalItem);
        _ = Task.Run(async () =>
        {
            try
            {
                await onRowChanged(key, newItem);

                if (dq is not null)
                    dq.TryEnqueue(() => state.CompleteAsyncCommit(key));
                else
                    state.CompleteAsyncCommit(key);
            }
            catch (Exception ex)
            {
                if (dq is not null)
                    dq.TryEnqueue(() => state.FailAsyncCommit(key, ex.Message));
                else
                    state.FailAsyncCommit(key, ex.Message);
            }
        });
    }
}

/// <summary>
/// Grid-root KeyDown wiring registry, keyed by the WinUI control instance.
/// </summary>
/// <remarks>
/// Deliberately <b>non-generic</b>. <see cref="DataGridComponent{T}"/> is generic, so a static
/// field declared on it would give every closed instantiation its own table. <c>ElementPool</c>
/// recycles by CLR type (<c>Microsoft.UI.Xaml.Controls.Grid</c> is on its poolable list), so the
/// same pooled grid root can be remounted under a <i>different</i> <c>DataGridComponent&lt;TOther&gt;</c>.
/// A per-instantiation table would not see the handler the previous instantiation attached, so
/// handlers would keep accumulating and a stale closure would keep driving the previous grid's
/// state — the exact defect the wiring guard exists to prevent. One shared table closes that.
/// </remarks>
internal static class DataGridKeyDownWiring
{
    internal sealed class Entry
    {
        public Microsoft.UI.Xaml.Input.KeyEventHandler? Handler;
    }

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Entry> s_entries = new();

    internal static Entry GetOrCreate(FrameworkElement fe) => s_entries.GetOrCreateValue(fe);
}