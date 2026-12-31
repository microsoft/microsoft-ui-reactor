using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Controls.Validation;

namespace Microsoft.UI.Reactor.Controls;

/// <summary>
/// Headless state machine for the DataGrid. Manages sort state, selection,
/// column order/sizing/visibility, and editing state. Pure logic, no UI
/// dependencies — fully testable without rendering.
/// </summary>
public class DataGridState<T>
{
    /// <summary>
    /// Hard cap on the page size used for the client-fallback "load all
    /// rows" path: a source without <see cref="DataSourceCapabilities.ServerSort"/> or
    /// <see cref="DataSourceCapabilities.ServerFilter"/> has its rows loaded in one request
    /// of at most this many rows while a sort or filter it can't run is active, and sorted or
    /// filtered in memory. Apps mounting against such a source that expect more rows should
    /// configure their backing store accordingly. TASK-097.
    /// </summary>
    public static int MaxClientFallbackPageSize { get; set; } = 100_000;

    // Reactivity of ctor-captured values (issue #872 audit):
    //  • _source    — captured once, but the DataGrid factory keys its component on the source
    //                 (.WithKey($"dg-{typeof(T).Name}-{source.GetHashCode()}")), so a changed key
    //                 (i.e. a source whose GetHashCode() differs) remounts the grid with a fresh
    //                 state ⇒ effectively reactive via remount. (Two distinct sources that hash to
    //                 the same value would not remount, but that is the general WithKey contract.)
    //  • _selectionMode — reactive: reconciled from the prop each render via SetSelectionMode.
    //  • _blockSize — captured once by design: it is the page size of the grid's UseDataSource
    //                 hook, which UseDataSource latches for its lifetime, so re-deriving it (from
    //                 RowHeight) could never take effect.
    //  • _columns   — the visible grid (header/layout/cells) consumes the component's fresh columns
    //                 arg each render, so what is on screen reacts to prop column changes. The
    //                 internal _columns list below (and _columnIndexByName) additionally backs
    //                 column reorder/hide/resize AND keyboard navigation + edit/commit column
    //                 resolution; those internal paths are captured at construction and are
    //                 intentionally NOT re-synced from prop column changes (reconciling them with
    //                 user-driven column state is a separate concern beyond #872).
    private readonly IDataSource<T> _source;
    private SelectionMode _selectionMode;
    private readonly int _blockSize;

    /// <summary>
    /// Effective mount-time page size: the constructor's <c>blockSize</c>, or 50 when it was 0.
    /// The page size of both the rendered grid's <c>UseDataSource</c> hook and
    /// <see cref="LoadDataAsync"/>, and the prefetch margin of <see cref="EnsureRangeLoaded"/>.
    /// </summary>
    internal int BlockSize => _blockSize > 0 ? _blockSize : 50;

    // ── Sort state ────────────────────────────────────────────────

    private List<SortDescriptor> _sorts = new();
    private List<FilterDescriptor> _filters = new();

    /// <summary>Current sort descriptors (ordered by priority).</summary>
    public IReadOnlyList<SortDescriptor> Sorts => _sorts;

    /// <summary>Current filter descriptors.</summary>
    public IReadOnlyList<FilterDescriptor> Filters => _filters;

    // Version counters + O(1) lookup maps kept in sync with _sorts / _filters. They let the
    // component memoize sort/filter-derived render output (the sort key, the DataRequest) and
    // let header rendering look up per-column sort/filter state without re-running LINQ each
    // render. _sorts is mutated only in ToggleSort; _filters only in Set/Clear/ClearAll — every
    // one of those bumps the matching version and refreshes the matching map.
    private int _sortVersion;
    private int _filterVersion;
    private readonly Dictionary<string, SortDirection> _sortDirByField = new();
    private readonly Dictionary<string, FilterDescriptor> _filterByField = new();

    /// <summary>Monotonically increasing version, bumped whenever sort state changes.</summary>
    internal int SortVersion => _sortVersion;

    /// <summary>Monotonically increasing version, bumped whenever filter state changes.</summary>
    internal int FilterVersion => _filterVersion;

    // ── Selection state ──────────────────────────────────────────

    private readonly HashSet<RowKey> _selectedKeys = new();
    private int _selectionVersion;

    /// <summary>Currently selected row keys.</summary>
    public IReadOnlySet<RowKey> SelectedKeys => _selectedKeys;

    /// <summary>Monotonically increasing version number, bumped on every selection change.</summary>
    public int SelectionVersion => _selectionVersion;

    /// <summary>
    /// The active selection mode. Reconciled from the <c>SelectionMode</c> prop each render via
    /// <see cref="SetSelectionMode"/> (issue #872), so it stays in sync after the first mount.
    /// </summary>
    public SelectionMode SelectionMode => _selectionMode;

    /// <summary>Anchor key for shift-click range selection.</summary>
    public RowKey? AnchorKey { get; private set; }

    /// <summary>Currently focused row key (for keyboard navigation).</summary>
    public RowKey? FocusedKey { get; private set; }

    // ── Focus state (cell-level) ─────────────────────────────────

    private int _focusedRowIndex = -1;
    private int _focusedColIndex = -1;

    /// <summary>Row index of the focused cell, or -1 if no focus.</summary>
    public int FocusedRowIndex => _focusedRowIndex;

    /// <summary>Column index of the focused cell, or -1 if no focus.</summary>
    public int FocusedColIndex => _focusedColIndex;

    // ── Editing state ────────────────────────────────────────────

    private RowKey? _editingRowKey;
    private string? _editingColumnName;
    private object? _editingValue;
    private int _editingVersion;

    // Row-mode editing: pending values for all editable columns in the row.
    private Dictionary<string, object?>? _rowEditValues;
    private bool _isRowEditing;

    // Validation context for the currently editing cell/row.
    private ValidationContext? _editValidation;

    /// <summary>Row key of the cell currently being edited, or null.</summary>
    public RowKey? EditingRowKey => _editingRowKey;

    /// <summary>Column name of the cell currently being edited, or null.</summary>
    public string? EditingColumnName => _editingColumnName;

    /// <summary>The pending (uncommitted) value for the cell being edited.</summary>
    public object? EditingValue => _editingValue;

    /// <summary>Whether a cell is currently in edit mode.</summary>
    public bool IsEditing => _editingRowKey is not null;

    /// <summary>Whether the entire row is in edit mode (vs single cell).</summary>
    public bool IsRowEditing => _isRowEditing;

    /// <summary>
    /// One-shot guard, set synchronously when Tab is pressed while a cell is being edited. An
    /// editing-Tab moves real focus out of the single-tab-stop grid, which fires the grid's LostFocus
    /// handler — but the editing-Tab flow (HandleKeyDown) itself commits the current cell and reopens
    /// the editor on the next cell. Without this guard the LostFocus safety-net would commit a second
    /// time and tear down that just-reopened editor. Consumed (cleared) synchronously by the next
    /// LostFocus event handler, before it schedules its deferred commit check.
    /// </summary>
    internal bool SuppressNextLostFocusCommit { get; set; }

    /// <summary>
    /// Invoked synchronously once the grid has committed to an edit transition whose re-render
    /// destroys the element that currently holds keyboard focus: opening an editor
    /// (<see cref="BeginEdit(int, int)"/>, <see cref="BeginRowEdit"/>), or ending the in-flight
    /// edit on the first half of a commit-then-begin click (the cell tap, and the row pointer
    /// press that precedes it on a cross-row tap). Runs before that re-render, while the element
    /// still exists: ahead of the state change when an editor opens, and right after a commit
    /// that actually ended the edit on the click paths. <see cref="DataGridComponent{T}"/>
    /// reassigns it every render to park focus on the grid root when focus sits on one of the
    /// grid's own descendants. Null when the state is driven without a renderer.
    /// </summary>
    /// <remarks>
    /// <para>Why (issue #1288, measured on CI): when the focused element — the row's "Edit"
    /// button, or the previous cell's editor — is removed from the tree, XAML moves focus to the
    /// next element in tab order, which lies OUTSIDE the grid because the grid is a single tab
    /// stop. The grid's blur-commit net then races the new editor's deferred focus: when its
    /// deferred check runs first, it finds focus outside the grid and commits the edit the user
    /// just opened — a spurious unchanged <c>onRowChanged</c>, and an editor that closes as it
    /// appears.</para>
    ///
    /// <para>Parking focus on the root first means no focused element is ever destroyed, so
    /// XAML never moves focus out of the grid and there is no race to lose. It is not a timing
    /// heuristic: the render that removes the element is always a later dispatcher tick than the
    /// transition that calls this.</para>
    ///
    /// <para>Only a transition that really happens parks. A begin that is refused (read-only
    /// column, row out of range) never calls this, and neither does a commit that validation
    /// refuses: that edit stays open with its editor mounted, and focus must stay in the editor
    /// for the user to fix the value. That is why the click paths park AFTER the commit rather
    /// than before it — only then is the refusal known — and it is still early enough, because
    /// the commit's own re-render is deferred like every other.</para>
    ///
    /// <para>Deliberately NOT invoked for row-mode Tab traversal, which does not destroy the
    /// focused editor: native Tab has already moved focus, and the
    /// <see cref="SuppressNextLostFocusCommit"/> claim owns that focus-out.</para>
    /// </remarks>
    internal Action? BeforeEditTransition { get; set; }

    // ── Editor focus requests (#976) ─────────────────────────────
    //
    // The focus APIs above move a purely LOGICAL cell cursor. This is the seam that turns an
    // edit into real XAML focus: the state records which editor should receive keyboard focus,
    // and DataGridComponent's cell renderer consumes the request on that cell's mount/update.
    //
    // Keyed by (RowKey, column NAME), deliberately not by (rowIndex, colIndex):
    //   • Row keys survive sort/filter/mutation; row indices don't.
    //   • RenderRow walks the VISIBLE column projection while _focusedColIndex indexes the FULL
    //     _columns list, so a column index means different things on the two sides of the seam.
    private RowKey? _focusRequestRow;
    private string? _focusRequestColumn;
    private int _focusRequestVersion;

    /// <summary>
    /// Monotonically increasing count of editor-focus requests. Never reset — a consumed or
    /// cleared request leaves it where it was, so tests can distinguish "re-armed at the same
    /// cell" from "nothing happened".
    /// </summary>
    internal int FocusRequestVersion => _focusRequestVersion;

    /// <summary>
    /// Ask the renderer to move real XAML focus to the editor of <paramref name="columnName"/>
    /// on <paramref name="rowKey"/>. Overwrites any earlier unconsumed request — only the most
    /// recent one is meaningful. Does not raise <c>StateChanged</c>: every caller is already in
    /// the middle of an edit transition that raises it.
    /// </summary>
    internal void RequestEditorFocus(RowKey rowKey, string columnName)
    {
        _focusRequestRow = rowKey;
        _focusRequestColumn = columnName;
        _focusRequestVersion++;
    }

    /// <summary>
    /// Whether a focus request is pending for exactly this cell. Non-consuming — the renderer
    /// uses it as a cheap gate so cells with no pending request keep byte-identical modifiers
    /// and stay on the reconciler's skip path.
    /// </summary>
    internal bool HasEditorFocusRequest(RowKey rowKey, string columnName)
        => _focusRequestColumn is not null
           && _focusRequestRow is { } requested && requested.Equals(rowKey)
           && string.Equals(_focusRequestColumn, columnName, StringComparison.Ordinal);

    /// <summary>
    /// One-shot consume. Returns true (and clears the request) only for the cell the request
    /// targets; any other cell leaves it armed for its real target.
    /// </summary>
    internal bool TryConsumeEditorFocusRequest(RowKey rowKey, string columnName)
    {
        if (!HasEditorFocusRequest(rowKey, columnName)) return false;
        ClearEditorFocusRequest();
        return true;
    }

    /// <summary>
    /// Drop any pending request. Called from every commit/cancel path so a request whose edit
    /// already ended can't steal focus from whatever the user moved to afterwards.
    /// </summary>
    internal void ClearEditorFocusRequest()
    {
        _focusRequestRow = null;
        _focusRequestColumn = null;
    }

    /// <summary>Gets the pending row-edit value for a specific column, or null if not in row edit.</summary>
    public object? GetRowEditValue(string columnName)
        => _rowEditValues?.TryGetValue(columnName, out var v) == true ? v : null;

    /// <summary>Monotonically increasing version, bumped on every editing state change.</summary>
    public int EditingVersion => _editingVersion;

    /// <summary>The validation context for the current edit, or null if not editing.</summary>
    public ValidationContext? EditValidation => _editValidation;

    /// <summary>Whether the current edit has validation errors.</summary>
    public bool HasValidationErrors => _editValidation is not null && !_editValidation.IsValid();

    // ── Async commit state ─────────────────────────────────────────

    private readonly Dictionary<RowKey, T> _pendingCommitOriginals = new();
    private readonly HashSet<RowKey> _committingRows = new();
    private readonly Dictionary<RowKey, string> _commitErrors = new();

    /// <summary>Whether a specific row is currently being committed asynchronously.</summary>
    public bool IsCommitting(RowKey key) => _committingRows.Contains(key);

    /// <summary>Gets the commit error for a row, or null if no error.</summary>
    public string? GetCommitError(RowKey key) => _commitErrors.TryGetValue(key, out var err) ? err : null;

    /// <summary>Whether any rows are currently being committed.</summary>
    public bool HasPendingCommits => _committingRows.Count > 0;

    // ── Column state ─────────────────────────────────────────────

    private List<FieldDescriptor> _columns;
    private readonly Dictionary<string, double> _columnWidths = new();
    private readonly HashSet<string> _hiddenColumns = new();

    // Bumped on every column add/remove/reorder/resize/pin/hide/show. Drives the visible-column
    // cache and the per-render column-layout cache (GetColumnLayout), and lets the component
    // treat column-derived render output as stable while it is unchanged.
    private int _columnVersion;

    // O(1) name -> index map over the full _columns list. First-wins, mirroring the prior
    // FirstOrDefault/FindIndex(c => c.Name == name) semantics. Rebuilt only when column
    // membership/order changes (ctor + ReorderColumn); pin replaces a descriptor in place so the
    // index is unaffected.
    private readonly Dictionary<string, int> _columnIndexByName = new();

    // Cached visible-column projection (excludes hidden). Rebuilt lazily when _columnVersion
    // advances past the version it was last built at — avoids a Where + ToList on every access.
    private List<FieldDescriptor>? _visibleColumns;
    private int _visibleColumnsBuiltVersion = -1;

    // Per-render column-layout cache: pixel widths + a shared GridDefinition reused by the header
    // row and every data row. Keyed on _columnVersion + the layout "shape" bitfield. The stable
    // GridDefinition reference lets the reconciler skip re-applying ColumnDefinitions each render.
    private static readonly string[] RowDefStar = { "*" };
    private double[]? _cachedColWidths;
    private GridDefinition? _cachedGridDef;
    private int _layoutCacheVersion = -1;
    private int _layoutCacheShape = -1;
    // The column list the cache was built against. _columnVersion only tracks internal mutations
    // (resize/hide/show/reorder/pin); the caller-supplied columns (el.Columns / auto-generated)
    // can change independently, so reference identity is part of the cache key to avoid returning
    // a layout sized for a stale column set.
    private IReadOnlyList<FieldDescriptor>? _layoutCacheColumns;
    private int _layoutCacheColumnCount = -1;

    // Per-(row, slot) stabilized modifier-handler caches (#671). The static, virtualized
    // RenderRow attaches three routed-input modifier handlers per realized row — the row
    // .OnPointerPressed (select/range/toggle), the cell .OnTapped (click-to-edit) and the
    // expand .OnTapped (row-detail toggle). Rebuilt fresh each render, their delegate identity
    // churned, so post-#665 (per-slot ReferenceEquals modifier comparison) every cell/row failed
    // ShallowEquals and could never hit the reconciler's Update-free skip path. These caches hand
    // RenderRow a REFERENCE-STABLE delegate per (rowKey[, column]) so unchanged cells/rows skip.
    //
    // CAPTURE SAFETY (#721 bug class): the cached delegates capture only the stable rowKey (and
    // column NAME) — never the per-render row INDEX or the per-render element props. They resolve
    // the LIVE row index via GetRowIndex(key) and the live column index via _columnIndexByName at
    // INVOCATION time, and route the post-edit commit through CommitDispatcher (refreshed each
    // render from el.OnRowChanged). So after a data mutation / sort / filter that moves a row, a
    // cached handler still fires against that row's CURRENT position, not a stale one. A handler
    // for a since-removed key resolves to index -1 and no-ops, so a stale entry is harmless.
    //
    // LIFETIME: handlers persist across renders (that reference-stability IS the optimization) and
    // are NOT cleared on data-value churn or reload — the per-tick mutation path keeps the same
    // keys, so clearing would needlessly defeat the skip. They are bounded instead: a cache that
    // grows past StabilizedHandlerCacheCap (a grid scrolled across far more distinct keys than any
    // realistic working set) is dropped wholesale and lazily rebuilt for the currently-visible rows
    // — a one-render skip reset, then steady-state stable again. ClearStabilizedHandlerCaches()
    // also drops them explicitly.
    private const int StabilizedHandlerCacheCap = 50_000;
    private Dictionary<RowKey, Action<object, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs>>? _rowPointerHandlerCache;
    private Dictionary<RowKey, Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs>>? _expandHandlerCache;
    private Dictionary<(RowKey Key, string Column), Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs>>? _cellEditHandlerCache;

    /// <summary>Monotonically increasing version, bumped whenever column order/size/visibility changes.</summary>
    internal int ColumnVersion => _columnVersion;

    /// <summary>Current column definitions (in display order), excluding hidden columns.</summary>
    public IReadOnlyList<FieldDescriptor> Columns
    {
        get
        {
            // Cache the visible-column snapshot per column-version so repeated reads within a render
            // don't re-run the Where+ToList. On invalidation a *fresh* list is built (never an
            // in-place Clear/refill, and never the internal _columns list itself) so any reference
            // previously handed out keeps the contents it was observed with — preserving the
            // snapshot semantics of the old Where(...).ToList() across later column mutations
            // (ReorderColumn/PinColumn mutate _columns in place).
            if (_visibleColumns is null || _visibleColumnsBuiltVersion != _columnVersion)
            {
                var snapshot = new List<FieldDescriptor>(_columns.Count);
                for (int i = 0; i < _columns.Count; i++)
                {
                    if (_hiddenColumns.Count == 0 || !_hiddenColumns.Contains(_columns[i].Name))
                        snapshot.Add(_columns[i]);
                }
                _visibleColumns = snapshot;
                _visibleColumnsBuiltVersion = _columnVersion;
            }
            return _visibleColumns;
        }
    }

    /// <summary>All column definitions, including hidden ones.</summary>
    public IReadOnlyList<FieldDescriptor> AllColumns => _columns;

    /// <summary>Set of currently hidden column names.</summary>
    public IReadOnlySet<string> HiddenColumns => _hiddenColumns;

    // ── Data state ───────────────────────────────────────────────
    //
    // Rows come from one InfiniteResource<T>. A rendered DataGrid attaches the resource its
    // UseDataSource hook owns (SetHookResource); a state driven without a renderer gets one from
    // LoadDataAsync, which drives it with the same hook state UseDataSource uses. Either way
    // pages are fetched through _pagingSource, which adds the client-side sort/filter fallback.

    private readonly DataGridPagingSource<T> _pagingSource;

    // Committed edits, by row index, laid over the resource's rows until the next reload.
    private readonly Dictionary<int, T> _mutations = new();
    private readonly Dictionary<int, string> _keyOverrides = new();

    private InfiniteResource<T>? _hookResource;

    /// <summary>
    /// The most pages the grid keeps loaded, rendered or not; scrolling further drops the least
    /// recently used, and they load again when scrolled back into view. A rendered grid's page
    /// covers a 2160px-tall viewport, so this holds far more than the visible rows and their
    /// prefetch. The removed DataPageCache kept the same 20 blocks.
    /// </summary>
    internal const int MaxLoadedPages = 20;

    // Non-null while LoadDataAsync, rather than a renderer, drives _hookResource, with the
    // task that LoadDataAsync call is waiting on.
    private DetachedDataSourceResource<T>? _headlessLoader;
    private TaskCompletionSource? _headlessFirstPage;

    /// <summary>
    /// The source the grid pages through: the constructor's source, plus the client-side sort and
    /// filter fallback for what it can't do server-side. <see cref="DataGridComponent{T}"/> hands
    /// it to <c>UseDataSource</c>.
    /// </summary>
    internal DataGridPagingSource<T> PagingSource => _pagingSource;

    /// <summary>
    /// The <see cref="InfiniteResource{T}"/> the rows come from, loaded by
    /// <see cref="LoadDataAsync"/>: its load state, total count and pages. Null until a load has
    /// started.
    /// </summary>
    public InfiniteResource<T>? RowsResource => _hookResource;

    /// <summary>
    /// Attach (or replace) the resource a rendered DataGrid's <c>UseDataSource</c> hook owns.
    /// <see cref="DataGridComponent{T}"/> calls this every render; a deps change in the hook
    /// creates a new resource. Re-attaching the same reference is a no-op, and attaching a
    /// different one stops a load <see cref="LoadDataAsync"/> started. Pass <c>null</c> to detach.
    /// </summary>
    internal void SetHookResource(InfiniteResource<T>? resource)
    {
        if (ReferenceEquals(_hookResource, resource)) return;
        StopHeadlessLoader();
        AttachResource(resource);
    }

    private void AttachResource(InfiniteResource<T>? resource)
    {
        if (ReferenceEquals(_hookResource, resource)) return;
        _hookResource = resource;
        // A new resource is a reload: any carried-over row edits would now point at rows that
        // no longer exist.
        _mutations.Clear();
        _keyOverrides.Clear();
    }

    private void StopHeadlessLoader()
    {
        _headlessLoader?.Dispose();
        _headlessLoader = null;
        // A load that something else replaced completes rather than waiting forever: the
        // state has moved on, which is what its caller was waiting for.
        _headlessFirstPage?.TrySetResult();
        _headlessFirstPage = null;
    }

    /// <summary>
    /// Delegate installed by <see cref="DataGridComponent{T}"/> each render to
    /// route row-commit dispatch through a <c>UseMutation</c> hook. Static helpers in
    /// the component (<c>HandleKeyDown</c>, <c>RenderRow</c>) invoke it synchronously, on
    /// the thread that committed the edit, instead of spinning up their own <c>Task.Run</c>;
    /// the component's own delegate goes on to reach <c>OnRowChanged</c> on that same
    /// thread, but a delegate you install yourself is free to offload or marshal from
    /// there. When null — e.g. in headless unit tests — callers fall back to invoking
    /// <c>OnRowChanged</c> themselves on a thread-pool thread; see
    /// <c>DataGridComponent&lt;T&gt;.HandleAsyncCommit</c> for both threading contracts.
    /// </summary>
    /// <remarks>
    /// Installing a delegate of your own replaces that fallback outright. It is invoked
    /// synchronously, on the thread that committed the edit, with the row key, the post-edit
    /// item and the pre-edit item — and from there the grid does nothing further for that
    /// commit. The third argument is <c>T?</c> for a reason: the callers resolve it by row
    /// index just before committing, and it is <c>default</c> when there is no row being edited
    /// or the key no longer maps to a loaded row, so a delegate that snapshots it for an
    /// optimistic revert has to cope with that. The delegate also owns both halves the fallback
    /// used to handle: calling the element's <c>OnRowChanged</c>, and driving the row's commit
    /// lifecycle (<see cref="BeginAsyncCommit"/>, then <see cref="CompleteAsyncCommit"/> or
    /// <see cref="FailAsyncCommit"/>). Skip the lifecycle calls and the row never shows a
    /// committing state, an error banner, or an optimistic revert. Note that a grid rendered
    /// through <see cref="DataGridComponent{T}"/> reassigns this property on every
    /// render, so a custom dispatcher only survives on a state you drive yourself.
    /// </remarks>
    public Action<RowKey, T, T?>? CommitDispatcher { get; set; }

    /// <summary>
    /// Currently loaded items, with committed edits applied. Rows whose page hasn't loaded are
    /// skipped. Prefer GetItemAt for index-based access.
    /// </summary>
    public IReadOnlyList<T> LoadedItems
    {
        get
        {
            if (_hookResource is null) return Array.Empty<T>();
            var result = new List<T>();
            foreach (var (index, item) in _hookResource.LoadedRows())
                result.Add(_mutations.TryGetValue(index, out var mutated) ? mutated : item);
            return result;
        }
    }

    /// <summary>Total item count reported by the data source, or null until it reports one.</summary>
    public int? TotalCount => _hookResource?.TotalCount;

    /// <summary>Whether the first page of data is being fetched.</summary>
    public bool IsLoading => _hookResource is { } resource
        && resource.LoadState is LoadState.Loading
        && resource.TotalCount is null;

    /// <summary>
    /// Total number of items in the data set: the total count from the data source, even if not
    /// all pages are loaded yet. The VirtualList uses this for the full scrollbar extent. Unloaded
    /// items render as placeholders.
    /// </summary>
    public int ItemCount
    {
        get
        {
            var resource = _hookResource;
            if (resource is null) return 0;
            // Stable count across load transitions. Before the first page completes,
            // TotalCount is null — report 0 so the grid shows the loading template
            // instead of a placeholder-only list whose count will jump on completion.
            // ItemsRepeater doesn't reliably re-realize across a big expansion like
            // 60 → 250 000, which otherwise leaves the data area blank.
            if (resource.TotalCount is { } total) return total;
            if (resource.LoadState is LoadState.Loading) return 0;
            // No total: count up to the last loaded row. The resource's view also spans pages
            // still in flight, which the grid would otherwise show as placeholder rows it never
            // fills, since without a total it doesn't request past the rows it has.
            var count = resource.Items.Count;
            while (count > 0 && !resource.IsRowLoaded(count - 1) && !_mutations.ContainsKey(count - 1))
                count--;
            return count;
        }
    }

    /// <summary>
    /// Request that the pages covering the given row range be loaded. Prefetches one page
    /// (the constructor's <c>blockSize</c> rows, or 50) before and after the range so that
    /// small scrolls don't hit loading placeholders. Pages load in the background; watch
    /// <see cref="StateChanged"/> for them to land.
    /// </summary>
    public void EnsureRangeLoaded(int firstRow, int lastRow)
    {
        var resource = _hookResource;
        if (resource is null) return;
        var total = resource.TotalCount ?? resource.Items.Count;
        if (total == 0) return;

        var blockSize = BlockSize;
        var startRow = Math.Max(0, firstRow - blockSize);
        var endRow = Math.Min(lastRow + blockSize, total - 1);
        if (endRow < startRow) return;

        // Always ask, even for loaded rows: the resource skips loaded and in-flight pages, and
        // marks the ones in view as recently used so MaxLoadedPages evicts others first.
        resource.EnsureRange(startRow, endRow);
    }

    private static bool AreRowsLoaded(InfiniteResource<T> resource, int firstRow, int lastRow)
    {
        if (lastRow >= resource.Items.Count) return false;
        for (int i = firstRow; i <= lastRow; i++)
        {
            if (!resource.IsRowLoaded(i)) return false;
        }
        return true;
    }

    /// <summary>
    /// Get the item at a specific row index, with committed edits applied. Returns default(T)
    /// if the item's page hasn't been loaded yet. Does not trigger fetches.
    /// </summary>
    public T? GetItemAt(int index)
    {
        if (_mutations.TryGetValue(index, out var mutated))
            return mutated;
        var resource = _hookResource;
        if (resource is null || !resource.IsRowLoaded(index)) return default;
        return resource.Items[index];
    }

    /// <summary>
    /// Get the row key string for a specific index. Returns null if the item
    /// is not yet loaded.
    /// </summary>
    public string? GetRowKeyAt(int index)
    {
        if (_keyOverrides.TryGetValue(index, out var overridden))
            return overridden;
        var resource = _hookResource;
        if (resource is null || !resource.IsRowLoaded(index)) return null;
        var item = resource.Items[index];
        if (item is null) return null;
        return _source.GetRowKey(item).Value;
    }

    /// <summary>Whether any row is loaded or edited.</summary>
    internal bool HasLoadedRows
    {
        get
        {
            if (_mutations.Count > 0) return true;
            if (_hookResource is null) return false;
            using var rows = _hookResource.LoadedRows().GetEnumerator();
            return rows.MoveNext();
        }
    }

    /// <summary>Whether the item at a specific row index is loaded.</summary>
    public bool IsItemLoaded(int index)
    {
        if (_mutations.ContainsKey(index)) return true;
        return _hookResource?.IsRowLoaded(index) == true;
    }

    /// <summary>Fires when state changes requiring a re-render.</summary>
    public event Action? StateChanged;

    /// <summary>
    /// Timestamp (Stopwatch ticks) of the last scroll event. Set by the
    /// onVisibleRangeChanged callback so the StateChanged handler can
    /// defer re-renders during active scrolling.
    /// </summary>
    public long LastScrollTick;

    /// <summary>
    /// Timestamp set when a deferred forceRender is dispatched. If
    /// LastScrollTick moves past this value before RefreshRealizedItems
    /// runs, the reconciliation is skipped (scroll restarted).
    /// </summary>
    public long RenderDispatchTick;

    /// <summary>
    /// Last visible range reported by onVisibleRangeChanged. Used to
    /// re-request blocks after scroll settles, in case the final position
    /// wasn't covered by requests made during rapid scrolling.
    /// </summary>
    public int LastVisibleFirst;
    public int LastVisibleLast;

    /// <param name="source">Data source feeding rows into the grid.</param>
    /// <param name="columns">Column descriptors defining accessor + editor + renderer per column.</param>
    /// <param name="selectionMode">Single-row, multi-row, or no selection.</param>
    /// <param name="blockSize">
    /// Page size for loading rows. When 0 (default), 50 rows per page.
    /// Pass a viewport-derived value to ensure the first page fills the screen.
    /// </param>
    public DataGridState(IDataSource<T> source, IReadOnlyList<FieldDescriptor> columns, SelectionMode selectionMode, int blockSize = 0)
    {
        _source = source;
        _pagingSource = new DataGridPagingSource<T>(source, columns);
        _columns = new List<FieldDescriptor>(columns);
        _selectionMode = selectionMode;
        _blockSize = blockSize;
        RebuildColumnIndex();
    }

    // ── Sort operations ──────────────────────────────────────────

    /// <summary>
    /// Toggles sort on a column: None -> Ascending -> Descending -> None.
    /// When additive is true (Ctrl+click), adds to multi-sort. Otherwise replaces.
    /// </summary>
    /// <param name="field">The column's <see cref="FieldDescriptor.Name"/>.</param>
    /// <param name="additive">Whether to preserve other sorted columns.</param>
    /// <remarks>
    /// The grid's client-side fallback ignores fields without a declared column; hidden columns
    /// remain sortable. Data sources with <see cref="DataSourceCapabilities.ServerSort"/>
    /// resolve fields themselves.
    /// </remarks>
    public void ToggleSort(string field, bool additive = false)
    {
        var existing = IndexOfSort(field);

        if (!additive)
        {
            if (existing >= 0)
            {
                var current = _sorts[existing];
                _sorts.Clear();
                if (current.Direction == SortDirection.Ascending)
                    _sorts.Add(new SortDescriptor(field, SortDirection.Descending));
                // Descending -> None: list stays empty
            }
            else
            {
                _sorts.Clear();
                _sorts.Add(new SortDescriptor(field, SortDirection.Ascending));
            }
        }
        else
        {
            // Additive (multi-sort)
            if (existing >= 0)
            {
                var current = _sorts[existing];
                if (current.Direction == SortDirection.Ascending)
                    _sorts[existing] = new SortDescriptor(field, SortDirection.Descending);
                else
                    _sorts.RemoveAt(existing);
            }
            else
            {
                _sorts.Add(new SortDescriptor(field, SortDirection.Ascending));
            }
        }

        BumpSortVersion();
        StateChanged?.Invoke();
    }

    private int IndexOfSort(string field)
    {
        for (int i = 0; i < _sorts.Count; i++)
        {
            if (_sorts[i].Field == field) return i;
        }
        return -1;
    }

    // Rebuilds the field -> direction map from _sorts. ToggleSort keeps at most one descriptor
    // per field, so last-write-wins here matches the prior FirstOrDefault(field).Direction.
    private void BumpSortVersion()
    {
        _sortVersion++;
        _sortDirByField.Clear();
        for (int i = 0; i < _sorts.Count; i++)
            _sortDirByField[_sorts[i].Field] = _sorts[i].Direction;
    }

    /// <summary>Gets the current sort direction for a column, or null if unsorted.</summary>
    public SortDirection? GetSortDirection(string field)
        => _sortDirByField.TryGetValue(field, out var dir) ? dir : null;

    // ── Filter operations ───────────────────────────────────────

    /// <summary>Set a filter on a column. Replaces any existing filter on the same field.</summary>
    /// <param name="filter">
    /// The filter whose <see cref="FilterDescriptor.Field"/> identifies the column by
    /// <see cref="FieldDescriptor.Name"/>.
    /// </param>
    /// <remarks>
    /// The grid's client-side fallback ignores fields without a declared column; hidden columns
    /// remain filterable. Data sources with <see cref="DataSourceCapabilities.ServerFilter"/>
    /// resolve fields themselves.
    /// </remarks>
    public void SetFilter(FilterDescriptor filter)
    {
        RemoveFilter(filter.Field);
        _filters.Add(filter);
        BumpFilterVersion();
        StateChanged?.Invoke();
    }

    /// <summary>Remove the filter for a column.</summary>
    public void ClearFilter(string field)
    {
        if (RemoveFilter(field))
        {
            BumpFilterVersion();
            StateChanged?.Invoke();
        }
    }

    private bool RemoveFilter(string field)
    {
        var removed = false;
        for (var i = _filters.Count - 1; i >= 0; i--)
        {
            if (_filters[i].Field != field) continue;
            _filters.RemoveAt(i);
            removed = true;
        }
        return removed;
    }

    /// <summary>Remove all filters.</summary>
    public void ClearAllFilters()
    {
        if (_filters.Count > 0)
        {
            _filters.Clear();
            BumpFilterVersion();
            StateChanged?.Invoke();
        }
    }

    // Rebuilds the field -> filter map from _filters. SetFilter keeps at most one filter per
    // field, so last-write-wins here matches the prior FirstOrDefault(field).
    private void BumpFilterVersion()
    {
        _filterVersion++;
        _filterByField.Clear();
        for (int i = 0; i < _filters.Count; i++)
            _filterByField[_filters[i].Field] = _filters[i];
    }

    /// <summary>Gets the active filter for a column, or null.</summary>
    public FilterDescriptor? GetFilter(string field)
        => _filterByField.TryGetValue(field, out var filter) ? filter : null;

    // ── Search state ────────────────────────────────────────────

    private string? _searchQuery;

    /// <summary>Current text search query.</summary>
    public string? SearchQuery => _searchQuery;

    /// <summary>Set the text search query. Triggers a state change for data reload.</summary>
    public void SetSearchQuery(string? query)
    {
        _searchQuery = string.IsNullOrWhiteSpace(query) ? null : query;
        StateChanged?.Invoke();
    }

    // ── Selection operations ─────────────────────────────────────

    /// <summary>
    /// Updates the selection mode in response to a <c>SelectionMode</c> prop change (issue #872).
    /// When narrowing, trims the current selection so it stays valid for the new mode:
    /// <list type="bullet">
    /// <item><description><see cref="SelectionMode.None"/> — clears all selected keys and the anchor.</description></item>
    /// <item><description><see cref="SelectionMode.Single"/> — keeps at most one key (prefers the
    /// selection anchor, then the focused row, else any remaining key).</description></item>
    /// </list>
    /// Bumps <see cref="SelectionVersion"/> when the selected set actually changes, and raises
    /// <see cref="StateChanged"/>. No-ops when the mode is unchanged. The component reconciles this
    /// during render behind a <c>state.SelectionMode != el.SelectionMode</c> guard, so the deferred
    /// re-render it schedules cannot loop.
    /// </summary>
    public void SetSelectionMode(SelectionMode mode)
    {
        if (_selectionMode == mode)
            return;

        _selectionMode = mode;

        var selectionChanged = false;
        if (mode == SelectionMode.None)
        {
            if (_selectedKeys.Count > 0)
            {
                _selectedKeys.Clear();
                selectionChanged = true;
            }
            AnchorKey = null;
        }
        else if (mode == SelectionMode.Single && _selectedKeys.Count > 1)
        {
            // Narrowing Multiple -> Single: keep exactly one key. Prefer the selection anchor
            // (the last row the user acted on), then the focused row, else any remaining key.
            RowKey keep;
            if (AnchorKey is { } anchor && _selectedKeys.Contains(anchor))
                keep = anchor;
            else if (FocusedKey is { } focused && _selectedKeys.Contains(focused))
                keep = focused;
            else
            {
                keep = default;
                foreach (var k in _selectedKeys)
                {
                    keep = k;
                    break;
                }
            }

            _selectedKeys.Clear();
            _selectedKeys.Add(keep);
            AnchorKey = keep;
            selectionChanged = true;
        }

        if (selectionChanged)
            _selectionVersion++;

        StateChanged?.Invoke();
    }

    /// <summary>Handles a row click with optional modifier keys.</summary>
    public void HandleRowClick(RowKey key, bool ctrlKey = false, bool shiftKey = false, IReadOnlyList<RowKey>? visibleOrder = null)
    {
        if (_selectionMode == SelectionMode.None) return;

        if (_selectionMode == SelectionMode.Single)
        {
            _selectedKeys.Clear();
            _selectedKeys.Add(key);
            AnchorKey = key;
            FocusedKey = key;
            _selectionVersion++;
            StateChanged?.Invoke();
            return;
        }

        // Multiple selection mode. For range (shift) selection we need an ordering: prefer the
        // explicit visibleOrder, otherwise the grid's own row order — known once every row is
        // loaded, as it always is for a source served through the client sort/filter fallback,
        // whose rows load all at once. While rows are still to load, a shift-click acts as a
        // plain click.
        if (shiftKey && AnchorKey is not null && visibleOrder is not null)
        {
            SelectRange(AnchorKey.Value, key, visibleOrder);
        }
        else if (shiftKey && AnchorKey is not null && AreAllRowsLoaded())
        {
            SelectRangeByRowOrder(AnchorKey.Value, key);
        }
        else if (ctrlKey)
        {
            if (!_selectedKeys.Remove(key))
                _selectedKeys.Add(key);
            AnchorKey = key;
        }
        else
        {
            _selectedKeys.Clear();
            _selectedKeys.Add(key);
            AnchorKey = key;
        }

        FocusedKey = key;
        _selectionVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>Select a range of rows between two keys based on visible order.</summary>
    public void SelectRange(RowKey from, RowKey to, IReadOnlyList<RowKey> visibleOrder)
    {
        var fromIndex = -1;
        var toIndex = -1;
        for (int i = 0; i < visibleOrder.Count; i++)
        {
            if (visibleOrder[i].Equals(from)) fromIndex = i;
            if (visibleOrder[i].Equals(to)) toIndex = i;
        }

        if (fromIndex < 0 || toIndex < 0) return;

        var start = Math.Min(fromIndex, toIndex);
        var end = Math.Max(fromIndex, toIndex);

        _selectedKeys.Clear();
        for (int i = start; i <= end; i++)
            _selectedKeys.Add(visibleOrder[i]);

        _selectionVersion++;
        StateChanged?.Invoke();
    }

    // Whether every row of the data set is loaded, so the grid knows its full row order.
    private bool AreAllRowsLoaded()
    {
        var resource = _hookResource;
        var count = ItemCount;
        return resource is not null && count > 0 && AreRowsLoaded(resource, 0, count - 1);
    }

    // Range-select in the grid's row order, reading keys by index (GetRowKeyAt) rather than
    // materializing a List<RowKey>, which would box one RowKey per row on every shift-click.
    // Behaviourally identical to SelectRange over that order: no-ops (no version bump) when
    // either key is absent.
    private void SelectRangeByRowOrder(RowKey from, RowKey to)
    {
        var fromIndex = GetRowIndex(from);
        var toIndex = GetRowIndex(to);
        if (fromIndex < 0 || toIndex < 0) return;

        var start = Math.Min(fromIndex, toIndex);
        var end = Math.Max(fromIndex, toIndex);

        _selectedKeys.Clear();
        for (int i = start; i <= end; i++)
            _selectedKeys.Add(new RowKey(GetRowKeyAt(i)!));

        _selectionVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>Select all provided keys.</summary>
    public void SelectAll(IReadOnlyList<RowKey> allKeys)
    {
        if (_selectionMode != SelectionMode.Multiple) return;
        _selectedKeys.Clear();
        foreach (var key in allKeys)
            _selectedKeys.Add(key);
        _selectionVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>Clear all selection.</summary>
    public void ClearSelection()
    {
        _selectedKeys.Clear();
        AnchorKey = null;
        _selectionVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>Check if a row is selected.</summary>
    public bool IsSelected(RowKey key) => _selectedKeys.Contains(key);

    // ── Column operations ────────────────────────────────────────

    /// <summary>Gets the effective width for a column.</summary>
    public double GetColumnWidth(string columnName)
    {
        if (_columnWidths.TryGetValue(columnName, out var width))
            return width;

        var col = _columnIndexByName.TryGetValue(columnName, out var i) ? _columns[i] : null;
        return col?.Width ?? 120;
    }

    /// <summary>Resize a column and trigger a re-render.</summary>
    public void ResizeColumn(string columnName, double newWidth)
    {
        var col = _columnIndexByName.TryGetValue(columnName, out var i) ? _columns[i] : null;
        var minWidth = col?.MinWidth ?? 40;
        var maxWidth = col?.MaxWidth ?? double.MaxValue;
        _columnWidths[columnName] = Math.Clamp(newWidth, minWidth, maxWidth);
        _columnVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Returns the cached per-column pixel widths and the shared <see cref="GridDefinition"/> for
    /// the current visible columns + layout shape. Stable across renders (same array and
    /// definition references) until a column is added/removed/reordered/resized/pinned/hidden/
    /// shown — tracked by <see cref="ColumnVersion"/>. The header row and every data row share the
    /// one returned definition so the reconciler can skip re-applying ColumnDefinitions.
    /// </summary>
    /// <remarks>
    /// The cache treats the external <paramref name="columns"/> list by REFERENCE IDENTITY
    /// (<see cref="object.ReferenceEquals(object, object)"/>) — the same reference-identity
    /// convention the framework's <c>ShallowEquals</c> uses for element children/refs. Per
    /// Reactor's immutable-props contract, callers must pass a NEW list reference when the visible
    /// column set changes (e.g. a fresh <c>el.Columns</c>); the per-column widths themselves always
    /// come from the version-tracked <see cref="GetColumnWidth"/>, so an internal
    /// resize/hide/show/reorder/pin (which bumps <see cref="ColumnVersion"/>) invalidates correctly.
    /// Mutating the SAME list reference IN PLACE is UNSUPPORTED: a count change is still caught (the
    /// <c>columns.Count</c> guard), but a same-count in-place reorder of the passed list — with no
    /// internal mutator bumping <see cref="ColumnVersion"/> — will serve the prior layout for that
    /// reference. This is by design: detecting it would require per-render content hashing of the
    /// column list, which defeats the cache. See
    /// <c>GetColumnLayout_SameCount_InPlace_Reorder_Serves_Cached_Layout_By_Design</c>.
    /// </remarks>
    /// <param name="columns">Current visible columns (i.e. <see cref="Columns"/>).</param>
    /// <param name="hasRowDetailColumn">Whether a 24px row-detail expander column leads the grid.</param>
    /// <param name="hasSelectColumn">Whether a 40px selection column leads the grid.</param>
    /// <param name="hasRowEditActionsColumn">Whether an Auto-width row-edit actions column trails the grid.</param>
    internal (double[] ColWidths, GridDefinition GridDef) GetColumnLayout(
        IReadOnlyList<FieldDescriptor> columns,
        bool hasRowDetailColumn,
        bool hasSelectColumn,
        bool hasRowEditActionsColumn)
    {
        int shape = (hasRowDetailColumn ? 1 : 0)
                  | (hasSelectColumn ? 2 : 0)
                  | (hasRowEditActionsColumn ? 4 : 0);

        // Cache key relies on reference-identity of `columns` (per the immutable-props
        // convention — see <remarks>): a NEW list reference or a count change rebuilds; a
        // same-count in-place reorder of the SAME reference is intentionally NOT detected.
        if (_cachedColWidths is not null && _cachedGridDef is not null
            && _layoutCacheVersion == _columnVersion && _layoutCacheShape == shape
            && ReferenceEquals(_layoutCacheColumns, columns)
            && _layoutCacheColumnCount == columns.Count)
        {
            return (_cachedColWidths, _cachedGridDef);
        }

        int colCount = columns.Count;
        var colWidths = new double[colCount];
        for (int c = 0; c < colCount; c++)
            colWidths[c] = GetColumnWidth(columns[c].Name);

        int gridColCount = colCount
            + (hasRowDetailColumn ? 1 : 0)
            + (hasSelectColumn ? 1 : 0)
            + (hasRowEditActionsColumn ? 1 : 0);
        var gridColDefs = new string[gridColCount];
        int idx = 0;
        if (hasRowDetailColumn) gridColDefs[idx++] = "24";
        if (hasSelectColumn) gridColDefs[idx++] = "40";
        for (int c = 0; c < colCount; c++)
            gridColDefs[idx++] = colWidths[c].ToString(global::System.Globalization.CultureInfo.InvariantCulture);
        if (hasRowEditActionsColumn) gridColDefs[idx] = "Auto";

        var gridDef = new GridDefinition(gridColDefs, RowDefStar);

        _cachedColWidths = colWidths;
        _cachedGridDef = gridDef;
        _layoutCacheVersion = _columnVersion;
        _layoutCacheShape = shape;
        _layoutCacheColumns = columns;
        _layoutCacheColumnCount = columns.Count;
        return (colWidths, gridDef);
    }


    /// <summary>Reorder a column to a new position.</summary>
    public void ReorderColumn(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _columns.Count) return;
        if (toIndex < 0 || toIndex >= _columns.Count) return;
        if (fromIndex == toIndex) return;

        var col = _columns[fromIndex];
        _columns.RemoveAt(fromIndex);
        _columns.Insert(toIndex, col);
        RebuildColumnIndex();
        _columnVersion++;
        StateChanged?.Invoke();
    }

    // Rebuilds the name -> index map over _columns. First-wins so it mirrors the prior
    // FirstOrDefault/FindIndex(c => c.Name == name) behaviour for any duplicate names.
    private void RebuildColumnIndex()
    {
        _columnIndexByName.Clear();
        for (int i = 0; i < _columns.Count; i++)
        {
            if (!_columnIndexByName.ContainsKey(_columns[i].Name))
                _columnIndexByName[_columns[i].Name] = i;
        }
    }

    /// <summary>Hide a column.</summary>
    public void HideColumn(string columnName)
    {
        if (_hiddenColumns.Add(columnName))
        {
            _columnVersion++;
            StateChanged?.Invoke();
        }
    }

    /// <summary>Show a previously hidden column.</summary>
    public void ShowColumn(string columnName)
    {
        if (_hiddenColumns.Remove(columnName))
        {
            _columnVersion++;
            StateChanged?.Invoke();
        }
    }

    /// <summary>Toggle column visibility.</summary>
    public void ToggleColumnVisibility(string columnName)
    {
        if (!_hiddenColumns.Remove(columnName))
            _hiddenColumns.Add(columnName);
        _columnVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>Check if a column is visible.</summary>
    public bool IsColumnVisible(string columnName) => !_hiddenColumns.Contains(columnName);

    /// <summary>Get visible columns grouped by pin position.</summary>
    public (IReadOnlyList<FieldDescriptor> Left, IReadOnlyList<FieldDescriptor> Center, IReadOnlyList<FieldDescriptor> Right) GetPinnedColumnGroups()
    {
        var visible = Columns;
        var left = new List<FieldDescriptor>();
        var center = new List<FieldDescriptor>();
        var right = new List<FieldDescriptor>();

        foreach (var col in visible)
        {
            switch (col.Pin)
            {
                case PinPosition.Left: left.Add(col); break;
                case PinPosition.Right: right.Add(col); break;
                default: center.Add(col); break;
            }
        }

        return (left, center, right);
    }

    /// <summary>Pin a column to a position at runtime.</summary>
    public void PinColumn(string columnName, PinPosition position)
    {
        if (!_columnIndexByName.TryGetValue(columnName, out var idx)) return;
        _columns[idx] = _columns[idx] with { Pin = position };
        // Pin replaces the descriptor in place — name/index unchanged, so _columnIndexByName stays
        // valid — but bump the version so the visible-column and layout caches pick up the new Pin.
        _columnVersion++;
        StateChanged?.Invoke();
    }

    // ── Row detail expand/collapse ──────────────────────────────

    private readonly HashSet<RowKey> _expandedRows = new();

    /// <summary>Set of currently expanded row keys.</summary>
    public IReadOnlySet<RowKey> ExpandedRows => _expandedRows;

    /// <summary>Check if a row is expanded.</summary>
    public bool IsExpanded(RowKey key) => _expandedRows.Contains(key);

    /// <summary>Toggle the expanded state of a row.</summary>
    public void ToggleRowExpansion(RowKey key)
    {
        if (!_expandedRows.Remove(key))
            _expandedRows.Add(key);
        StateChanged?.Invoke();
    }

    /// <summary>Expand a row.</summary>
    public void ExpandRow(RowKey key)
    {
        if (_expandedRows.Add(key))
            StateChanged?.Invoke();
    }

    /// <summary>Collapse a row.</summary>
    public void CollapseRow(RowKey key)
    {
        if (_expandedRows.Remove(key))
            StateChanged?.Invoke();
    }

    /// <summary>Collapse all expanded rows.</summary>
    public void CollapseAllRows()
    {
        if (_expandedRows.Count > 0)
        {
            _expandedRows.Clear();
            StateChanged?.Invoke();
        }
    }

    // ── Stabilized row/cell modifier handlers (#671) ──────────────────
    // Each factory returns a reference-stable delegate per (rowKey[, column]). RenderRow calls
    // these instead of allocating a fresh closure per render, so post-#665 unchanged cells/rows
    // hit the reconciler's Update-free skip path. The delegates resolve the live row/column index
    // at invocation (never capture the per-render index), so they always act on the row's CURRENT
    // position after a mutation/sort/filter — the #721 stale-closure-capture hazard does not apply.

    /// <summary>
    /// Reference-stable <c>.OnPointerPressed</c> handler for the row identified by
    /// <paramref name="key"/> (row select / shift-range / ctrl-toggle). Resolves the live row
    /// index via <see cref="GetRowIndex"/> at click time; commits any in-flight edit on a
    /// DIFFERENT row first. Returns the same delegate instance across renders so the row can skip.
    /// </summary>
    internal Action<object, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs> GetRowPointerHandler(RowKey key)
    {
        _rowPointerHandlerCache ??= new();
        if (_rowPointerHandlerCache.TryGetValue(key, out var cached)) return cached;
        if (_rowPointerHandlerCache.Count >= StabilizedHandlerCacheCap) _rowPointerHandlerCache.Clear();

        var handler = CreateRowPointerHandler(key);
        _rowPointerHandlerCache[key] = handler;
        return handler;
    }

    // The three Create*Handler methods stay out of the Get*Handler methods because C# allocates
    // the closure when the method starts, which would be before the cache lookup.
    private Action<object, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs> CreateRowPointerHandler(RowKey key) =>
        (sender, e) =>
        {
            var props = e.GetCurrentPoint(null).Properties;
            if (!props.IsLeftButtonPressed) return;

            var mods = e.KeyModifiers;
            var ctrl = mods.HasFlag(global::Windows.System.VirtualKeyModifiers.Control);
            var shift = mods.HasFlag(global::Windows.System.VirtualKeyModifiers.Shift);
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
            {
                InvokeRowPointerClick(key, ctrl, shift);
            });
        };

    /// <summary>
    /// The resolved row-click action behind <see cref="GetRowPointerHandler"/>, split out so the
    /// live-index resolution + commit + focus + selection logic is testable without fabricating a
    /// WinUI <c>PointerRoutedEventArgs</c> (and without a dispatcher). Resolves the row's CURRENT
    /// index from <paramref name="key"/>, so it acts on the right row after a mutation/sort/filter.
    /// </summary>
    internal void InvokeRowPointerClick(RowKey key, bool ctrlKey, bool shiftKey)
    {
        var idx = GetRowIndex(key);
        if (idx < 0) return; // row no longer present (filtered/removed)

        // Commit any active edit when clicking a DIFFERENT row. Clicking within the same row is
        // handled by the cell's OnTapped handler (commit-then-begin); skipping it here prevents the
        // editing TextBox being dismissed when the user clicks to position the cursor.
        //
        // This runs on pointer PRESS, before the cell's Tapped (on release) opens the next editor,
        // so for a cross-row commit-then-begin tap it is this commit that schedules the removal of
        // the focused editor. Park focus once the commit has ended the edit: the removal is a
        // deferred re-render, so the editor still exists. Not when validation refused the commit —
        // that edit stays open with its editor mounted, and the caret must stay in it (#1288).
        if (IsEditing)
        {
            var editingKey = EditingRowKey;
            if (editingKey is null || !editingKey.Value.Equals(key))
            {
                CommitInFlightEditThroughDispatcher();
                if (!IsEditing) BeforeEditTransition?.Invoke();
            }
        }

        SetFocus(idx, _focusedColIndex >= 0 ? _focusedColIndex : 0);

        if (_selectionMode != SelectionMode.None)
            HandleRowClick(key, ctrlKey: ctrlKey, shiftKey: shiftKey);
    }

    /// <summary>
    /// Reference-stable expand/collapse <c>.OnTapped</c> handler for the row-detail toggle of
    /// <paramref name="key"/>. Index-free (<see cref="ToggleRowExpansion"/> keys on the row key),
    /// so it is inherently stable; cached so the toggle cell can skip across renders.
    /// </summary>
    internal Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs> GetExpandHandler(RowKey key)
    {
        _expandHandlerCache ??= new();
        if (_expandHandlerCache.TryGetValue(key, out var cached)) return cached;
        if (_expandHandlerCache.Count >= StabilizedHandlerCacheCap) _expandHandlerCache.Clear();

        var handler = CreateExpandHandler(key);
        _expandHandlerCache[key] = handler;
        return handler;
    }

    private Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs> CreateExpandHandler(RowKey key) =>
        (_, _) =>
        {
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
            {
                ToggleRowExpansion(key);
            });
        };

    /// <summary>
    /// Reference-stable click-to-edit <c>.OnTapped</c> handler for the cell at
    /// (<paramref name="key"/>, <paramref name="columnName"/>). Resolves the live row index via
    /// <see cref="GetRowIndex"/> and the live column index via the name→index map at click time,
    /// commits any in-flight edit first, then begins editing the resolved cell. Returns the same
    /// delegate instance across renders so the cell can skip.
    /// </summary>
    internal Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs> GetCellEditHandler(RowKey key, string columnName)
    {
        _cellEditHandlerCache ??= new();
        var cacheKey = (key, columnName);
        if (_cellEditHandlerCache.TryGetValue(cacheKey, out var cached)) return cached;
        if (_cellEditHandlerCache.Count >= StabilizedHandlerCacheCap) _cellEditHandlerCache.Clear();

        var handler = CreateCellEditHandler(key, columnName);
        _cellEditHandlerCache[cacheKey] = handler;
        return handler;
    }

    private Action<object, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs> CreateCellEditHandler(RowKey key, string columnName) =>
        (sender, e) =>
        {
            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
            {
                InvokeCellEditClick(key, columnName);
            });
        };

    /// <summary>
    /// The resolved click-to-edit action behind <see cref="GetCellEditHandler"/>, split out so the
    /// live row/column resolution + commit + begin-edit logic is testable without a WinUI
    /// <c>TappedRoutedEventArgs</c> or a dispatcher. Resolves the CURRENT row index from
    /// <paramref name="key"/> and the CURRENT column index from <paramref name="columnName"/>, so
    /// it edits the right cell after a mutation/sort/filter or a column reorder/hide.
    /// </summary>
    internal void InvokeCellEditClick(RowKey key, string columnName)
    {
        var rowIdx = GetRowIndex(key);
        if (rowIdx < 0) return; // row no longer present
        if (!_columnIndexByName.TryGetValue(columnName, out var colIdx)) return; // column hidden/removed

        // Commit any in-flight edit BEFORE starting a new one — BeginEdit overwrites the pending
        // value with the new cell's current value, which would destroy an in-flight edit otherwise.
        //
        // A commit that ends the edit schedules the removal of its (focused) editor, so park focus
        // then, while that editor still exists: the removal is a deferred re-render. Not when
        // validation refused the commit — that editor stays mounted and keeps focus, unless
        // BeginEdit below replaces it, which parks on its own. After a park here, BeginEdit's is a
        // no-op (#1288).
        if (IsEditing)
        {
            CommitInFlightEditThroughDispatcher();
            if (!IsEditing) BeforeEditTransition?.Invoke();
        }

        SetFocus(rowIdx, colIdx);
        BeginEdit(rowIdx, colIdx);
    }

    /// <summary>
    /// Commits the in-flight edit (if any) and routes the result through the installed
    /// <see cref="CommitDispatcher"/> (the same path <c>HandleAsyncCommit</c> uses), capturing the
    /// pre-commit item for optimistic-revert. Used by the stabilized handlers so they never capture
    /// the per-render element to reach <c>el.OnRowChanged</c>; the dispatcher is refreshed each
    /// render and is null exactly when no <c>OnRowChanged</c> is wired.
    /// </summary>
    private void CommitInFlightEditThroughDispatcher()
    {
        if (!IsEditing) return;

        var editingKey = EditingRowKey;
        T? originalItem = default;
        if (editingKey is not null)
        {
            var oi = GetRowIndex(editingKey.Value);
            if (oi >= 0) originalItem = GetItemAt(oi);
        }

        var result = CommitEdit();
        if (result is not null && CommitDispatcher is { } dispatch)
            dispatch(result.Value.Key, result.Value.NewItem, originalItem);
    }

    /// <summary>
    /// Drops all cached stabilized row/cell/expand handlers (#671). Safe to call any time — the
    /// handlers are pure functions of (rowKey[, column]) and are lazily recreated on the next
    /// render. Not called on routine reloads (that would needlessly defeat the skip); exposed for
    /// explicit invalidation and covered by the size-cap eviction in the factory methods.
    /// </summary>
    internal void ClearStabilizedHandlerCaches()
    {
        _rowPointerHandlerCache?.Clear();
        _expandHandlerCache?.Clear();
        _cellEditHandlerCache?.Clear();
    }

    // ── Focus navigation ──────────────────────────────────────────

    /// <summary>Set cell focus to a specific row and column index.</summary>
    public void SetFocus(int rowIndex, int colIndex)
    {
        var rowCount = ItemCount;
        var colCount = _columns.Count;
        if (rowCount == 0 || colCount == 0) return;

        _focusedRowIndex = Math.Clamp(rowIndex, 0, rowCount - 1);
        _focusedColIndex = Math.Clamp(colIndex, 0, colCount - 1);

        // Sync FocusedKey with the row index
        var key = GetRowKeyAt(_focusedRowIndex);
        if (key is not null)
            FocusedKey = new RowKey(key);

        StateChanged?.Invoke();
    }

    /// <summary>Move focus by a delta. Used for arrow key navigation.</summary>
    public void MoveFocus(int rowDelta, int colDelta)
    {
        if (ItemCount == 0 || _columns.Count == 0) return;

        // If no focus yet, start at (0, 0)
        if (_focusedRowIndex < 0) { SetFocus(0, 0); return; }

        SetFocus(_focusedRowIndex + rowDelta, _focusedColIndex + colDelta);
    }

    /// <summary>Move focus to the first column in the current row.</summary>
    public void FocusHome()
    {
        if (_focusedRowIndex < 0) { SetFocus(0, 0); return; }
        SetFocus(_focusedRowIndex, 0);
    }

    /// <summary>Move focus to the last column in the current row.</summary>
    public void FocusEnd()
    {
        if (_focusedRowIndex < 0) { SetFocus(0, _columns.Count - 1); return; }
        SetFocus(_focusedRowIndex, _columns.Count - 1);
    }

    /// <summary>Move focus to the next cell (left to right, top to bottom). Returns false at the end.</summary>
    public bool FocusNextCell()
    {
        var totalRows = ItemCount;
        if (totalRows == 0 || _columns.Count == 0) return false;
        if (_focusedRowIndex < 0) { SetFocus(0, 0); return true; }

        var nextCol = _focusedColIndex + 1;
        if (nextCol < _columns.Count)
        {
            SetFocus(_focusedRowIndex, nextCol);
            return true;
        }

        // Wrap to next row
        var nextRow = _focusedRowIndex + 1;
        if (nextRow < totalRows)
        {
            SetFocus(nextRow, 0);
            return true;
        }

        return false; // At the very end
    }

    /// <summary>Move focus to the previous cell (right to left, bottom to top). Returns false at the start.</summary>
    public bool FocusPrevCell()
    {
        if (ItemCount == 0 || _columns.Count == 0) return false;
        if (_focusedRowIndex < 0) { SetFocus(0, 0); return true; }

        var prevCol = _focusedColIndex - 1;
        if (prevCol >= 0)
        {
            SetFocus(_focusedRowIndex, prevCol);
            return true;
        }

        // Wrap to previous row
        var prevRow = _focusedRowIndex - 1;
        if (prevRow >= 0)
        {
            SetFocus(prevRow, _columns.Count - 1);
            return true;
        }

        return false; // At the very start
    }

    /// <summary>
    /// Advance the grid's logical cell cursor to the next visible column taking part in the active
    /// row edit, wrapping to the first one after the last. Row-mode Tab navigation stays inside the
    /// row and never commits — a row commits only on Enter, Save, or click-away (spec 017 §6.7).
    /// Returns false when no row edit is active, or when no visible column in the row has an editor.
    /// </summary>
    /// <remarks>
    /// This moves the grid's own <see cref="FocusedColIndex"/> bookkeeping AND arms an editor-focus
    /// request, so the renderer pulls real XAML keyboard focus onto the target editor once it is
    /// mounted (#976). WinUI's FocusManager has already moved native focus by the time the grid's
    /// <c>handledEventsToo</c> KeyDown handler runs — the request overrides where it landed, which
    /// is what keeps Tab cycling inside the row's editors instead of walking out of the grid.
    /// </remarks>
    public bool FocusNextRowEditColumn() => MoveRowEditFocus(+1);

    /// <summary>
    /// Move the grid's logical cell cursor back to the previous visible column taking part in the
    /// active row edit, wrapping to the last one before the first. The Shift+Tab counterpart of
    /// <see cref="FocusNextRowEditColumn"/>, with the same never-commit guarantee. Returns false
    /// when no row edit is active, or when no visible column in the row has an editor.
    /// </summary>
    /// <remarks>
    /// This is what the grid's own KeyDown handler runs for Shift+Tab during a row edit (#987) — the
    /// modifier now survives dispatch, so the backward direction is reachable from the keyboard. It
    /// is also public for the same reason <see cref="FocusPrevCell"/> is: app authors driving custom
    /// keyboard handling need both directions. It arms the same editor-focus request as
    /// <see cref="FocusNextRowEditColumn"/> — they share <c>MoveRowEditFocus</c> — so backward Tab
    /// moves real XAML focus exactly as forward Tab does (#976), rather than only the logical cursor.
    /// </remarks>
    public bool FocusPrevRowEditColumn() => MoveRowEditFocus(-1);

    /// <summary>
    /// Whether the active row edit has at least one visible column with an editor — i.e. whether
    /// <see cref="FocusNextRowEditColumn"/> / <see cref="FocusPrevRowEditColumn"/> would find a
    /// target. Non-mutating: it neither moves the cursor nor arms a focus request.
    /// </summary>
    /// <remarks>
    /// The grid's KeyDown handler needs this answer SYNCHRONOUSLY (it decides whether to arm
    /// <see cref="SuppressNextLostFocusCommit"/> before the deferred <c>HandleKeyDown</c> runs),
    /// which is why it can't just look at the bool the traversal returns.
    /// </remarks>
    internal bool HasRowEditFocusTarget()
    {
        if (!_isRowEditing || _rowEditValues is null) return false;

        var values = _rowEditValues;
        foreach (var col in _columns)
        {
            if (values.ContainsKey(col.Name) && IsColumnVisible(col.Name)) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether a cell-mode Tab/Shift+Tab would land on a visible editable cell whose editor can
    /// render and therefore settle a suppressed <c>LostFocus</c> claim.
    /// </summary>
    /// <param name="direction">+1 for Tab, -1 for Shift+Tab.</param>
    internal bool HasCellEditFocusTarget(int direction)
    {
        if (!IsEditing || _isRowEditing) return false;
        if (ItemCount == 0 || _columns.Count == 0) return false;
        if (_focusedRowIndex < 0 || _focusedColIndex < 0) return false;

        var row = _focusedRowIndex;
        var col = _focusedColIndex + direction;

        if (col >= _columns.Count)
        {
            row++;
            col = 0;
        }
        else if (col < 0)
        {
            row--;
            col = _columns.Count - 1;
        }

        if (row < 0 || row >= ItemCount) return false;
        if (col < 0 || col >= _columns.Count) return false;

        var descriptor = _columns[col];
        if (descriptor.IsReadOnly || descriptor.SetValue is null) return false;
        if (!IsColumnVisible(descriptor.Name)) return false;
        if (GetItemAt(row) is null) return false;
        if (GetRowKeyAt(row) is null) return false;

        return true;
    }

    /// <summary>
    /// Shared traversal for <see cref="FocusNextRowEditColumn"/> / <see cref="FocusPrevRowEditColumn"/>.
    /// </summary>
    /// <param name="direction">+1 to walk forward, -1 to walk backward.</param>
    private bool MoveRowEditFocus(int direction)
    {
        if (!_isRowEditing || _rowEditValues is null) return false;

        var colCount = _columns.Count;
        if (colCount == 0) return false;

        // _rowEditValues holds exactly the columns BeginRowEdit turned into editors (non-read-only
        // with a SetValue), so this traversal skips read-only columns the same way the rendered
        // editors do. BeginRowEdit snapshots from the full column list, so hidden columns can be
        // in there without a rendered editor — skip those too. Indices are into the full _columns
        // list, matching FocusNextCell and every other focus API.
        //
        // _focusedColIndex is -1 only while it still holds its initial value: every other write to
        // it is clamped or guarded non-negative, and since #976 BeginRowEdit parks the cursor on
        // whatever editor it focused. So reaching here at -1 means BeginRowEdit found NO visible
        // editable column and left the cursor alone — it still returns true, because the row's
        // pending values exist even when none of their editors is rendered.
        //
        // That state is not frozen: HideColumn/ShowColumn/ToggleColumnVisibility are public and do
        // not guard on _isRowEditing, so a column can become visible partway through a row edit and
        // make this traversal meaningful again.
        //
        // Walking forward from -1 naturally lands on column 0; walking backward has to mirror that
        // and land on the LAST column, so treat "no focus" as one position PAST the end in that
        // direction. The offset does not change WHICH columns get visited — both forms sweep all
        // colCount of them — it changes where the sweep STARTS, and so which visible editable
        // column it stops on first. Without it, backward from -1 starts at colCount - 2 and settles
        // on the second-to-last candidate instead of the last.
        var origin = _focusedColIndex < 0 && direction < 0 ? colCount : _focusedColIndex;

        for (int step = 1; step <= colCount; step++)
        {
            var idx = ((origin + (step * direction)) % colCount + colCount) % colCount;
            var name = _columns[idx].Name;
            if (_rowEditValues.ContainsKey(name) && IsColumnVisible(name))
            {
                // Arm BEFORE any notification. StateChanged can re-render synchronously, and the
                // render is what runs the hook that honours the request — arming afterwards would
                // let that render go by with nothing pending and the focus move would be lost.
                if (_editingRowKey is { } editingKey)
                    RequestEditorFocus(editingKey, name);

                if (idx != _focusedColIndex)
                {
                    SetFocus(_focusedRowIndex, idx); // raises StateChanged
                }
                else
                {
                    // A row with only one visible editable column wraps straight back to where we
                    // started, so there is no logical move for SetFocus to make. The render is
                    // still required: native Tab has ALREADY pushed keyboard focus off this editor
                    // onto Save/Cancel (or out of the grid), and RequestEditorFocus deliberately
                    // doesn't notify, so without this the request would sit armed forever and Tab
                    // would silently escape the row. (#976)
                    StateChanged?.Invoke();
                }

                return true;
            }
        }

        return false; // Every editable column in this row is hidden
    }

    /// <summary>
    /// Get the row index for a given row key, or -1 if not found.
    /// Searches committed edits, then the loaded rows.
    /// </summary>
    public int GetRowIndex(RowKey key)
    {
        var keyStr = key.Value;

        // Mutation overlay first.
        foreach (var (idx, item) in _mutations)
        {
            if (_source.GetRowKey(item).Value == keyStr) return idx;
        }
        foreach (var (idx, k) in _keyOverrides)
        {
            if (k == keyStr) return idx;
        }

        var resource = _hookResource;
        if (resource is null) return -1;
        foreach (var (index, item) in resource.LoadedRows())
        {
            if (_mutations.ContainsKey(index)) continue;
            if (item is null) continue;
            if (_source.GetRowKey(item).Value == keyStr) return index;
        }
        return -1;
    }

    // ── Editing operations ──────────────────────────────────────

    /// <summary>Begin editing the currently focused cell. Returns false if the cell is not editable.</summary>
    public bool BeginEdit()
    {
        if (_focusedRowIndex < 0 || _focusedColIndex < 0) return false;
        return BeginEdit(_focusedRowIndex, _focusedColIndex);
    }

    /// <summary>Begin editing a specific cell.</summary>
    public bool BeginEdit(int rowIndex, int colIndex)
    {
        if (rowIndex < 0 || rowIndex >= ItemCount) return false;
        if (colIndex < 0 || colIndex >= _columns.Count) return false;

        var col = _columns[colIndex];
        if (col.IsReadOnly || col.SetValue is null) return false;

        var item = GetItemAt(rowIndex);
        if (item is null) return false;
        var keyStr = GetRowKeyAt(rowIndex);
        if (keyStr is null) return false;
        var rowKey = new RowKey(keyStr);
        var currentValue = col.GetValue(item!);

        // The editor is definitely opening; move focus off anything the re-render will destroy
        // while it still exists (#1288).
        BeforeEditTransition?.Invoke();

        _editingRowKey = rowKey;
        _editingColumnName = col.Name;
        _editingValue = currentValue;
        _focusedRowIndex = rowIndex;
        _focusedColIndex = colIndex;
        FocusedKey = rowKey;

        // Opening an editor must move real keyboard focus into it, not just the logical cursor —
        // otherwise Enter/F2/click-to-edit leaves the user having to click the editor before
        // typing. The renderer consumes this when the editor mounts. (#976)
        RequestEditorFocus(rowKey, col.Name);

        // Set up cell-level validation
        _editValidation = new ValidationContext();
        _editValidation.RegisterField(col.Name);
        _editValidation.SetInitialValue(col.Name, currentValue);

        _editingVersion++;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Update the pending value during editing.</summary>
    /// <summary>Update the pending value during editing. Does NOT trigger a re-render —
    /// the editor control manages its own visual state. The value is stored for
    /// later use by CommitEdit.</summary>
    public void UpdateEditingValue(object? value)
    {
        if (!IsEditing) return;
        _editingValue = value;
        _editingVersion++;

        // Run cell-level validation
        if (_editValidation is not null && _editingColumnName is not null)
        {
            ValidateField(_editingColumnName, value);
        }
        // No StateChanged here — the editor handles its own display.
        // Re-render only on BeginEdit/CommitEdit/CancelEdit.
    }

    /// <summary>
    /// Commit the current edit. Applies SetValue to produce the new item,
    /// updates the loaded items list, and returns the (row key, new item) for async commit.
    /// Returns null if no edit is active.
    /// In row-edit mode this delegates to <see cref="CommitRowEdit"/> — mirroring
    /// <see cref="CancelEdit"/>'s delegation to <see cref="CancelRowEdit"/>.
    /// </summary>
    public (RowKey Key, T NewItem)? CommitEdit()
    {
        // Row mode keeps its pending values in _rowEditValues and leaves _editingColumnName null
        // (the "row mode" signal) while IsEditing is still true, so the single-cell path below
        // would commit with a null column name. Delegate instead, so EVERY caller — keyboard,
        // row-pointer click, the blur safety-net, user code — lands on the right path. (#853)
        if (_isRowEditing) return CommitRowEdit();
        if (!IsEditing) return null;

        // Block commit if there are validation errors
        if (_editValidation is not null && !_editValidation.IsValid())
            return null;

        var rowKey = _editingRowKey!.Value;
        var colName = _editingColumnName!;
        var newValue = _editingValue;

        // Find the row and column
        var rowIndex = GetRowIndex(rowKey);
        if (rowIndex < 0) { CancelEdit(); return null; }

        var col = _columnIndexByName.TryGetValue(colName, out var colIdx) ? _columns[colIdx] : null;
        if (col?.SetValue is null) { CancelEdit(); return null; }

        var item = GetItemAt(rowIndex);
        if (item is null) { CancelEdit(); return null; }

        // Apply return-new-owner SetValue
        var newOwner = col.SetValue(item!, newValue);
        var newItem = (T)newOwner;

        // Update in-memory state
        _mutations[rowIndex] = newItem;
        _keyOverrides[rowIndex] = _source.GetRowKey(newItem).Value;

        // Clear editing state
        var savedKey = rowKey;
        _editingRowKey = null;
        _editingColumnName = null;
        _editingValue = null;
        _editValidation = null;
        ClearEditorFocusRequest();
        _editingVersion++;
        StateChanged?.Invoke();

        return (savedKey, newItem);
    }

    /// <summary>Cancel the current edit, discarding pending changes.</summary>
    public void CancelEdit()
    {
        if (_isRowEditing) { CancelRowEdit(); return; }
        if (!IsEditing) return;

        _editingRowKey = null;
        _editingColumnName = null;
        _editingValue = null;
        _editValidation = null;
        ClearEditorFocusRequest();
        _editingVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Commit the current edit and move focus to the next cell. Focus lands on the next cell whether
    /// or not it is editable; reopening an editor there is the caller's job (see
    /// <c>DataGridComponent&lt;T&gt;</c>'s Tab handling), not this method's.
    /// </summary>
    public (RowKey Key, T NewItem)? CommitAndMoveNext()
    {
        var result = CommitEdit();
        FocusNextCell();
        return result;
    }

    /// <summary>
    /// Commit the current edit and move focus to the PREVIOUS cell — the Shift+Tab counterpart of
    /// <see cref="CommitAndMoveNext"/>, committing exactly what that would and differing only in
    /// where the cursor lands (issue #987). Like its twin it lands on the previous cell whether or
    /// not that cell is editable, and leaves reopening an editor to the caller.
    /// </summary>
    public (RowKey Key, T NewItem)? CommitAndMovePrev()
    {
        var result = CommitEdit();
        FocusPrevCell();
        return result;
    }

    // ── Row-mode editing ────────────────────────────────────────

    /// <summary>
    /// Begin editing an entire row. All editable columns switch to editors simultaneously.
    /// Returns false if the row index is invalid or there are no editable columns.
    /// </summary>
    public bool BeginRowEdit(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= ItemCount) return false;

        var item = GetItemAt(rowIndex);
        if (item is null) return false;
        var keyStr = GetRowKeyAt(rowIndex);
        if (keyStr is null) return false;
        var rowKey = new RowKey(keyStr);

        // Snapshot current values for all editable columns
        var values = new Dictionary<string, object?>();
        foreach (var col in _columns)
        {
            if (!col.IsReadOnly && col.SetValue is not null)
                values[col.Name] = col.GetValue(item!);
        }

        if (values.Count == 0) return false;

        // The row edit is definitely opening; move focus off anything the re-render will destroy
        // — above all the row's own "Edit" button, which the user just pressed (#1288).
        BeforeEditTransition?.Invoke();

        _editingRowKey = rowKey;
        _editingColumnName = null; // null signals row mode
        _editingValue = null;
        _rowEditValues = values;
        _isRowEditing = true;
        _focusedRowIndex = rowIndex;
        FocusedKey = rowKey;

        // Focus a real editor in the row, so a row edit started from the Edit button lands the
        // caret in the row rather than leaving it on the button. (#976)
        //
        // Prefer the column the roving cursor is already on when that column has a rendered editor:
        // a row edit started from a cell should keep the caret in THAT cell rather than jumping
        // back to the first one. Otherwise fall back to the row's first visible editor — walking
        // _columns, not `values`, whose Dictionary order is not the column order, and skipping
        // hidden columns, which are in `values` without a rendered editor.
        //
        // The cursor is then parked on whatever column actually got focus, so the logical cursor
        // and real focus always agree once a row edit starts. That invariant is what makes the
        // first Tab do something: MoveRowEditFocus traverses from _focusedColIndex, so any
        // disagreement makes the first keystroke merely close the gap and visibly do nothing.
        // Before #976 the cursor was left at -1 (or on a read-only/hidden column) and focus was
        // logical-only, so the dead keystroke was invisible; now it is not.
        var focusTarget = -1;
        if (_focusedColIndex >= 0 && _focusedColIndex < _columns.Count)
        {
            var current = _columns[_focusedColIndex];
            if (values.ContainsKey(current.Name) && IsColumnVisible(current.Name))
                focusTarget = _focusedColIndex;
        }

        if (focusTarget < 0)
        {
            for (var i = 0; i < _columns.Count; i++)
            {
                var col = _columns[i];
                if (values.ContainsKey(col.Name) && IsColumnVisible(col.Name))
                {
                    focusTarget = i;
                    break;
                }
            }
        }

        // No visible editor in the row: arm nothing and leave the cursor where the caller put it.
        if (focusTarget >= 0)
        {
            _focusedColIndex = focusTarget;
            RequestEditorFocus(rowKey, _columns[focusTarget].Name);
        }

        // Set up row-level validation
        _editValidation = new ValidationContext();
        foreach (var (colName, colValue) in values)
        {
            _editValidation.RegisterField(colName);
            _editValidation.SetInitialValue(colName, colValue);
        }

        _editingVersion++;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Update a pending column value during row editing.</summary>
    public void UpdateRowEditValue(string columnName, object? value)
    {
        if (!_isRowEditing || _rowEditValues is null) return;
        _rowEditValues[columnName] = value;
        _editingVersion++;

        // Run column-level validation
        ValidateField(columnName, value);
    }

    /// <summary>
    /// Commit the entire row edit. Applies all pending SetValue calls to produce
    /// the new item. Returns the (row key, new item) for async commit.
    /// </summary>
    public (RowKey Key, T NewItem)? CommitRowEdit()
    {
        if (!_isRowEditing || _rowEditValues is null) return null;

        // Block commit if there are validation errors
        if (_editValidation is not null && !_editValidation.IsValid())
            return null;

        var rowKey = _editingRowKey!.Value;
        var rowIndex = GetRowIndex(rowKey);
        if (rowIndex < 0) { CancelRowEdit(); return null; }

        var item = GetItemAt(rowIndex);
        if (item is null) { CancelRowEdit(); return null; }
        var current = item!;

        // Apply all pending values via return-new-owner SetValue
        foreach (var (colName, newValue) in _rowEditValues)
        {
            var col = _columnIndexByName.TryGetValue(colName, out var colIdx) ? _columns[colIdx] : null;
            if (col?.SetValue is null) continue;
            current = (T)col.SetValue(current, newValue);
        }

        // Update in-memory state
        _mutations[rowIndex] = current;
        _keyOverrides[rowIndex] = _source.GetRowKey(current).Value;

        // Clear row editing state
        var savedKey = rowKey;
        _editingRowKey = null;
        _editingColumnName = null;
        _editingValue = null;
        _rowEditValues = null;
        _isRowEditing = false;
        ClearEditorFocusRequest();
        _editingVersion++;
        StateChanged?.Invoke();

        return (savedKey, current);
    }

    /// <summary>Cancel the row edit, discarding all pending changes.</summary>
    public void CancelRowEdit()
    {
        if (!_isRowEditing) return;

        _editingRowKey = null;
        _editingColumnName = null;
        _editingValue = null;
        _rowEditValues = null;
        _isRowEditing = false;
        _editValidation = null;
        ClearEditorFocusRequest();
        _editingVersion++;
        StateChanged?.Invoke();
    }

    /// <summary>Check if a specific column is being edited in row mode.</summary>
    public bool IsColumnInRowEdit(RowKey rowKey, string columnName)
        => _isRowEditing && _editingRowKey?.Equals(rowKey) == true
           && _rowEditValues?.ContainsKey(columnName) == true;

    // ── Async commit lifecycle ──────────────────────────────────

    /// <summary>
    /// Begin an async commit for a row. Stores the original item for potential revert.
    /// Call after CommitEdit/CommitRowEdit to mark the row as committing.
    /// </summary>
    public void BeginAsyncCommit(RowKey key, T originalItem)
    {
        _pendingCommitOriginals[key] = originalItem;
        _committingRows.Add(key);
        _commitErrors.Remove(key);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Mark an async commit as successfully completed. Clears the pending state.
    /// </summary>
    public void CompleteAsyncCommit(RowKey key)
    {
        _pendingCommitOriginals.Remove(key);
        _committingRows.Remove(key);
        _commitErrors.Remove(key);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Mark an async commit as failed. Reverts the item to its pre-edit state
    /// and stores the error message.
    /// </summary>
    public void FailAsyncCommit(RowKey key, string errorMessage)
    {
        _committingRows.Remove(key);
        _commitErrors[key] = errorMessage;

        // Revert the optimistic update
        if (_pendingCommitOriginals.TryGetValue(key, out var original))
        {
            var rowIndex = GetRowIndex(key);
            if (rowIndex >= 0)
            {
                _mutations[rowIndex] = original;
                _keyOverrides[rowIndex] = _source.GetRowKey(original).Value;
            }
            _pendingCommitOriginals.Remove(key);
        }

        StateChanged?.Invoke();
    }

    /// <summary>Dismiss the error for a specific row.</summary>
    public void DismissCommitError(RowKey key)
    {
        if (_commitErrors.Remove(key))
            StateChanged?.Invoke();
    }

    // ── Validation ──────────────────────────────────────────────

    /// <summary>
    /// Run synchronous validators for a field and update the validation context.
    /// Called automatically when editing values change.
    /// </summary>
    private void ValidateField(string fieldName, object? value)
    {
        if (_editValidation is null) return;

        var col = _columnIndexByName.TryGetValue(fieldName, out var fieldIdx) ? _columns[fieldIdx] : null;
        if (col is null) return;

        _editValidation.ClearInternal(fieldName);
        _editValidation.NotifyValueChanged(fieldName, value);

        if (col.Validators is { Count: > 0 })
        {
            foreach (var validator in col.Validators)
            {
                var msg = validator.Validate(value, fieldName);
                if (msg is not null)
                    _editValidation.Add(msg);
            }
        }
    }

    /// <summary>
    /// Run async validators for a field. Returns when all validators complete.
    /// </summary>
    public async Task ValidateFieldAsync(string fieldName, object? value, CancellationToken cancellationToken = default)
    {
        if (_editValidation is null) return;

        var col = _columnIndexByName.TryGetValue(fieldName, out var fieldIdx) ? _columns[fieldIdx] : null;
        if (col?.AsyncValidators is not { Count: > 0 }) return;

        foreach (var validator in col.AsyncValidators)
        {
            var msg = await validator.ValidateAsync(value, fieldName, cancellationToken);
            if (msg is not null)
                _editValidation.Add(msg);
        }
    }

    /// <summary>Get validation messages for a specific field in the current edit.</summary>
    public IReadOnlyList<ValidationMessage> GetValidationMessages(string fieldName)
        => _editValidation?.GetMessages(fieldName) ?? Array.Empty<ValidationMessage>();

    /// <summary>Get all validation messages for the current edit.</summary>
    public IReadOnlyList<ValidationMessage> GetAllValidationMessages()
        => _editValidation?.GetAllMessages() ?? Array.Empty<ValidationMessage>();

    // ── Data loading ─────────────────────────────────────────────

    /// <summary>Load the rows for the current sort, filter and search state.</summary>
    /// <remarks>
    /// <para>Fetches the first page and completes once it has loaded. If it fails, the task
    /// faults with the source's exception, and <see cref="RowsResource"/> shows it as a
    /// <see cref="LoadState.Error"/>. Later pages load through <see cref="EnsureRangeLoaded"/>.
    /// Call it again after changing the sort, filter or search; a load that a newer one replaces
    /// completes without waiting for its rows.</para>
    /// <para>Rows come through the same <see cref="InfiniteResource{T}"/> machinery a rendered
    /// DataGrid uses, including the client-side sort and filter for a source that can't run them.
    /// Page completions run on the <see cref="SynchronizationContext"/> this is called on, or
    /// inline when there is none.</para>
    /// </remarks>
    public Task LoadDataAsync(CancellationToken cancellationToken = default)
    {
        // A rendered grid reloads through its hook whenever the query changes, so for the state
        // it owns this is a refetch, as an IObservableDataSource.DataChanged event triggers.
        if (_hookResource is not null && _headlessLoader is null)
        {
            _hookResource.Refresh();
            return Task.CompletedTask;
        }
        return LoadWithoutRendererAsync(cancellationToken);
    }

    private async Task LoadWithoutRendererAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StopHeadlessLoader();

        var pageSize = BlockSize;
        var request = new DataRequest
        {
            PageSize = pageSize,
            Sort = _sorts.Count > 0 ? _sorts.ToList() : null,
            Filters = _filters.Count > 0 ? _filters.ToList() : null,
            SearchQuery = _searchQuery,
            // One culture for the whole query, so every page shares one order.
            Culture = global::System.Globalization.CultureInfo.CurrentCulture,
        };

        var firstPage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        DetachedDataSourceResource<T>? loader = null;
        loader = new DetachedDataSourceResource<T>(
            _pagingSource, request, pageSize, MaxLoadedPages,
            changed: () => OnLoaderChanged(loader!, firstPage),
            dispatcher: SynchronizationContextDispatcher.CaptureCurrent());

        _headlessLoader = loader;
        _headlessFirstPage = firstPage;
        AttachResource(loader.Resource);
        loader.Start();

        try
        {
            using (cancellationToken.Register(() => firstPage.TrySetCanceled(cancellationToken)))
                await firstPage.Task;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && ReferenceEquals(_headlessLoader, loader))
        {
            StopHeadlessLoader();
            AttachResource(null);
            StateChanged?.Invoke();
            throw;
        }
    }

    // The loader's re-render callback: fires as pages go in flight, land or fail. A refresh
    // swaps in a new resource, so re-attach on every call.
    private void OnLoaderChanged(DetachedDataSourceResource<T> loader, TaskCompletionSource firstPage)
    {
        if (!ReferenceEquals(_headlessLoader, loader)) return;
        AttachResource(loader.Resource);
        if (loader.IsFirstPageSettled)
        {
            if (loader.Resource.LoadState is LoadState.Error error)
                firstPage.TrySetException(error.Exception);
            else
                firstPage.TrySetResult();
        }
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Runs page completions on the synchronization context <see cref="LoadDataAsync"/> was
    /// called on, as its <c>await</c> did before; inline when there is none.
    /// </summary>
    private sealed class SynchronizationContextDispatcher(SynchronizationContext context) : IHookDispatcher
    {
        public static IHookDispatcher? CaptureCurrent()
            => SynchronizationContext.Current is { } context ? new SynchronizationContextDispatcher(context) : null;

        public void Post(Action action) => context.Post(static a => ((Action)a!)(), action);
    }
}
