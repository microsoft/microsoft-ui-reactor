using System.Diagnostics.Tracing;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Data.Providers;
using Microsoft.UI.Reactor.Diagnostics;
using Microsoft.UI.Reactor.Controls;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Advanced.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Selfhost fixtures for the DataGrid's hook-based paging (UseInfiniteResource + the
/// UseDataSource adapter, spec 020 §11). They were written as the parity gate against the
/// DataPageCache path that hook paging replaced (#1819), and now cover the behavior that
/// path had: visible rows after scroll, commit semantics, loading on mount, and the client
/// sort/filter fallback for sources that can't sort or filter server-side.
/// </summary>
internal static class DataGridParityFixtures
{
    private record ParityItem(int Id, string Name, string Dept, string Title);

    private sealed class CountingSource : IDataSource<ParityItem>
    {
        private readonly IDataSource<ParityItem> _inner;
        public int CallCount { get; private set; }

        public CountingSource(IDataSource<ParityItem> inner) => _inner = inner;

        public DataSourceCapabilities Capabilities => _inner.Capabilities;
        public RowKey GetRowKey(ParityItem item) => _inner.GetRowKey(item);

        public async Task<DataPage<ParityItem>> GetPageAsync(DataRequest request, CancellationToken ct = default)
        {
            CallCount++;
            return await _inner.GetPageAsync(request, ct);
        }
    }

    private static CountingSource CreateSource(int count)
    {
        var items = Enumerable.Range(0, count).Select(i => new ParityItem(
            Id: i,
            Name: $"Emp-{i:D6}",
            Dept: $"Dept-{i % 12}",
            Title: $"Title-{i % 50}"));
        return new CountingSource(new ListDataSource<ParityItem>(items, p => (RowKey)p.Id));
    }

    private static IReadOnlyList<FieldDescriptor> CreateColumns()
    {
        return new FieldDescriptor[]
        {
            Column<ParityItem>("Id", p => p.Id, width: 80),
            Column<ParityItem>("Name", p => p.Name, width: 160),
            Column<ParityItem>("Dept", p => p.Dept, width: 120),
            Column<ParityItem>("Title", p => p.Title, width: 160),
        };
    }

    // ── Parity test 1: Mount + initial data on hook path ────────────────

    /// <summary>
    /// Mounts a DataGrid with 10k items on the hook path and asserts the same
    /// visible-data shape <see cref="DataGridPagingFixtures.IncrementalLoadVerification"/> checks:
    /// initial render shows rows, total-count is reported, and only a few pages
    /// are fetched (not all 10k items).
    /// </summary>
    internal class HookPagingMountAndLoad(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            CountingSource? source = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                source = ctx.UseMemo(() => CreateSource(10_000));
                return DataGrid(
                    source: source!,
                    columns: CreateColumns(),
                    rowHeight: 36
                ).Height(500);
            });

            H.Check("HookPaging_Mount_FirstRowVisible",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));

            H.Check("HookPaging_Mount_SecondRowVisible",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000001") is not null,
                    maxPasses: 25, perPassMs: 20));

            // Hook should fetch only a small number of pages to fill the viewport
            // (page-0 plus the prefetch window). Allow slack for framerate settle.
            H.Check($"HookPaging_Mount_IncrementalFetch (calls={source!.CallCount})",
                source.CallCount >= 1 && source.CallCount <= 20);
        }
    }

    // ── Parity test 2: Scroll populates data on hook path ────────────────

    /// <summary>
    /// Programmatically scrolls the DataGrid to a deep offset and asserts the
    /// rows at the target position populate with real data, matching
    /// <see cref="DataGridScrollFixtures.ScrollPopulatesData"/>.
    /// </summary>
    internal class HookPagingScrollPopulates(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var source = ctx.UseMemo(() => CreateSource(10_000));
                return DataGrid(
                    source: source,
                    columns: CreateColumns(),
                    rowHeight: 36
                ).Height(500);
            });

            H.Check("HookPaging_Scroll_InitialRender",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-") is not null,
                    maxPasses: 25, perPassMs: 20));

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("HookPaging_Scroll_ScrollViewerFound", sv is not null);
            if (sv is null) return;

            // Scroll deep into the list — the hook must request the covering pages.
            sv.ChangeView(null, 7200, null, disableAnimation: true);
            await Harness.Render(1000);

            var visibleCells = H.FindAllControls<TextBlock>(
                tb => tb.Text?.StartsWith("Emp-") == true);

            H.Check($"HookPaging_Scroll_DataVisibleAtTarget (cells={visibleCells.Count})",
                visibleCells.Count >= 4);

            // Second jump to exercise ItemAt's lazy-page-fetch path.
            sv.ChangeView(null, 14400, null, disableAnimation: true);
            await Harness.Render(1000);

            var visibleCells2 = H.FindAllControls<TextBlock>(
                tb => tb.Text?.StartsWith("Emp-") == true);

            H.Check($"HookPaging_Scroll_DataVisibleAfterSecondJump (cells={visibleCells2.Count})",
                visibleCells2.Count >= 4);
        }
    }

    // ── Parity test 3: Scroll back to top still shows data ──────────────

    internal class HookPagingScrollBack(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var source = ctx.UseMemo(() => CreateSource(5_000));
                return DataGrid(
                    source: source,
                    columns: CreateColumns(),
                    rowHeight: 36
                ).Height(400);
            });

            H.Check("HookPaging_ScrollBack_InitialData",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            if (sv is null) { H.Check("HookPaging_ScrollBack_SVFound", false); return; }

            sv.ChangeView(null, 5000, null, disableAnimation: true);

            // Assert the scroll-away actually happened before relying on it. The restore oracle
            // below is only meaningful if the view really left the top: if this ChangeView clamps
            // or no-ops, VerticalOffset stays 0, and `VerticalOffset < 1.0` is then already true
            // when WaitFor first evaluates it — putting the check straight back into the vacuous
            // state this whole gate was strengthened to escape. Same guard idiom as
            // ChartKeyboardNavTests.InvokeAndAssertFreshIndex: prove the precondition is NOT the
            // state you are about to wait for.
            bool scrolledAway = await Harness.WaitFor(() => sv.VerticalOffset > 1.0,
                maxPasses: 25, perPassMs: 20);
            H.Check("HookPaging_ScrollBack_ScrolledAwayFirst", scrolledAway);
            if (!scrolledAway) return;

            sv.ChangeView(null, 0, null, disableAnimation: true);

            // The row check alone is NOT a valid oracle here: measured, `Emp-000000` is still
            // findable while scrolled 5000px away (offset=5000, scrollable=179647), because the
            // repeater keeps it realized. So `FindTextContaining("Emp-000000") is not null` is
            // true before the scroll-back as well as after, and asserting it alone proves
            // nothing about restoration — it passed identically with the old fixed
            // `Render(600)` gate. Gate on the offset returning to the top, which the guard above
            // has now proven is false before this ChangeView.
            H.Check("HookPaging_ScrollBack_OrigRestored",
                await Harness.WaitFor(
                    () => sv.VerticalOffset < 1.0 && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
        }
    }

    // ── Parity test 4: Small-dataset end-of-list parity ─────────────────

    /// <summary>
    /// Mirrors <see cref="DataGridPagingFixtures.SmallDatasetFullyLoaded"/> for the
    /// hook path: a small source (below one page size) still renders every row
    /// and reports the correct total.
    /// </summary>
    internal class HookPagingSmallDataset(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            CountingSource? source = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                source = ctx.UseMemo(() => CreateSource(12));
                return DataGrid(
                    source: source!,
                    columns: CreateColumns(),
                    rowHeight: 36
                ).Height(600);
            });

            H.Check("HookPaging_Small_FirstRowVisible",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));

            H.Check("HookPaging_Small_LastRowVisible",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000011") is not null,
                    maxPasses: 25, perPassMs: 20));

            H.Check($"HookPaging_Small_SinglePageFetch (calls={source!.CallCount})",
                source.CallCount == 1);
        }
    }

    // ── Framerate canary: scroll 60+ frames on hook path ───────────────

    /// <summary>
    /// Drives a programmatic scroll across many offsets while the hook path is
    /// active. Asserts the grid remains responsive, no unobserved task exceptions
    /// fire, and content at the final position renders. Covers
    /// §11's "scroll regression canary" bullet for the hook-based DataGrid.
    /// </summary>
    internal class HookPagingFramerateScroll(Harness h) : SelfTestFixtureBase(h)
    {
        // 60-frame programmatic scroll has a ~3.4 s mandatory Render(ms) wall-clock
        // floor; loaded CI runners slow per-frame work 2–4x and trip the default 15 s
        // budget without anything being wedged. See INVESTIGATION.md Cluster T2.
        public override TimeSpan FixtureTimeout => TimeSpan.FromSeconds(30);

        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            var unobserved = 0;
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, args) =>
            {
                Interlocked.Increment(ref unobserved);
                args.SetObserved();
            };
            TaskScheduler.UnobservedTaskException += handler;
            try
            {
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var source = ctx.UseMemo(() => CreateSource(10_000));
                    return DataGrid(
                        source: source,
                        columns: CreateColumns(),
                        rowHeight: 36
                    ).Height(600);
                });

                await Harness.Render(400);

                var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
                H.Check("HookPaging_Framerate_SV", sv is not null);
                if (sv is null) return;

                // 60-frame scroll across the virtualized range. Each offset is picked
                // to land on a fresh page so the hook is exercised end-to-end.
                for (int frame = 0; frame < 60; frame++)
                {
                    double offset = (frame % 20) * 1800.0;
                    sv.ChangeView(null, offset, null, disableAnimation: true);
                    await Harness.Render(24);
                }

                // Settle, then assert the final position shows real data and no
                // unobserved exceptions fired during the sweep.
                sv.ChangeView(null, 0, null, disableAnimation: true);
                await Harness.Render(600);

                await Task.Run(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); });

                H.Check("HookPaging_Framerate_FinalData",
                    H.FindTextContaining("Emp-") is not null);
                H.Check($"HookPaging_Framerate_NoUnobservedExceptions (count={unobserved})",
                    unobserved == 0);
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= handler;
            }
        }
    }

    // ── Parity test 5: Edit lifecycle on hook path ──────────────────────

    /// <summary>
    /// Hook-path counterpart of <see cref="DataGridEditFixtures.EditLifecycle"/>. Mounts
    /// an editable DataGrid with an <c>onRowChanged</c>
    /// commit callback, and verifies the grid survives the edit-enabled lifecycle:
    /// data loads through <c>UseInfiniteResource</c>, editable columns render, no
    /// TextBox editor leaks before edit begins, and the commit path is wired
    /// (<see cref="DataGridState{T}.CommitDispatcher"/> is non-null when
    /// <c>onRowChanged</c> is provided — the UseMutation-backed port of the
    /// async-commit family the spec §3.1 calls out).
    /// </summary>
    internal class HookPagingEditLifecycle(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            int commitCalls = 0;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var source = ctx.UseMemo(() => CreateSource(50));
                var columns = new FieldDescriptor[]
                {
                    Column<ParityItem>("Id", p => p.Id, width: 60),
                    Column<ParityItem>("Name", p => p.Name, editable: true, width: 160),
                    Column<ParityItem>("Dept", p => p.Dept, editable: true, width: 120),
                    Column<ParityItem>("Title", p => p.Title, editable: true, width: 160),
                };
                return DataGrid(
                    source: source,
                    columns: columns,
                    selectionMode: Microsoft.UI.Reactor.Controls.SelectionMode.Single,
                    editable: true,
                    editMode: EditMode.Cell,
                    onRowChanged: (key, item) =>
                    {
                        Interlocked.Increment(ref commitCalls);
                        return Task.CompletedTask;
                    },
                    rowHeight: 36
                );
            });

            await Harness.Render(500);

            // 1. Grid renders with data loaded through the hook path.
            H.Check("HookPaging_Edit_FirstRowVisible",
                H.FindTextContaining("Emp-000000") is not null);

            H.Check("HookPaging_Edit_LaterRowVisible",
                H.FindTextContaining("Emp-000005") is not null);

            // 2. No editor should be materialized yet — editing hasn't started.
            var textBoxesBefore = H.FindAllControls<Microsoft.UI.Xaml.Controls.TextBox>(_ => true);
            H.Check("HookPaging_Edit_NoEditorInitially",
                textBoxesBefore.Count == 0);

            // 3. Grid stays alive across a few more render ticks. This is the same
            //    "does the edit-enabled lifecycle survive?" gate the
            //    EditLifecycle fixture asserts — under the hook path, data loading
            //    arrives via UseInfiniteResource and the reconciler must not trip
            //    over the lack of BlockLoaded events.
            for (int i = 0; i < 3; i++) await Harness.Render(100);

            H.Check("HookPaging_Edit_StillAlive",
                H.FindTextContaining("Emp-000000") is not null);

            // 4. Sanity: onRowChanged has not fired yet — no one has committed.
            //    This guards against a spurious "commit on mount" regression in the
            //    UseMutation dispatcher wiring.
            H.Check($"HookPaging_Edit_NoSpuriousCommit (calls={commitCalls})",
                commitCalls == 0);
        }
    }

    // ── Runtime RowHeight change keeps loaded pages ─────────────────────

    /// <summary>
    /// A runtime <c>RowHeight</c> change (e.g. a density toggle) on the hook path must not
    /// restart pagination. <c>UseDataSource</c> latches its first page size for the hook's
    /// lifetime (#1458), so the grid's page size is its mount-time value.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: before the fix the grid re-derived the page size from <c>RowHeight</c>
    /// every render (36px → 60 rows, 24px → 90 rows) and keyed its <c>DataRequest</c> memo on
    /// it. With a sort active the rebuilt request carried a new <c>Sort</c> list reference — a
    /// <c>UseDataSource</c> dep — so the hook restarted (new resource, page 0 re-fetched) and
    /// <c>UseDataSource.PageSize</c> warned about a size it then ignored. The sort step is the
    /// positive control: it proves this same probe observes a restart when one happens.
    /// </remarks>
    internal class HookPagingRowHeightChangeKeepsPages(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunInner();

        private async Task RunInner()
        {
            var pageSizeWarnings = 0;
            using var subscription = ReactorTrace.Subscribe(
                e =>
                {
                    if (e.EventName == nameof(ReactorEventSource.Warning)
                        && e.Payload.Count > 1 && e.Payload[1] as string == "UseDataSource.PageSize")
                        Interlocked.Increment(ref pageSizeWarnings);
                },
                EventLevel.Warning,
                ReactorEventSource.Keywords.Errors);
            var warningsObservable =
                ReactorEventSource.Log.IsEnabled(EventLevel.Warning, ReactorEventSource.Keywords.Errors);

            CountingSource? source = null;
            DataGridState<ParityItem>? state = null;
            Action<double>? setRowHeight = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                source = ctx.UseMemo(() => CreateSource(30));
                var (rowHeight, setRh) = ctx.UseState(36.0);
                setRowHeight = setRh;

                var grid = DataGrid(
                    source: source!,
                    columns: CreateColumns(),
                    rowHeight: rowHeight
                ).Height(500);
                grid = grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };

                return grid;
            });

            H.Check("HookPaging_RowHeight_Loaded",
                await Harness.WaitFor(
                    () => state?.RowsResource is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
            if (state is null || source is null || setRowHeight is null) return;

            H.Check($"HookPaging_RowHeight_MountTimePageSize (blockSize={state.BlockSize})",
                state.BlockSize == 60);

            // Positive control: an actual sort change restarts the hook — a new resource and a
            // re-fetch of page 0. Proves the probes below can see a restart.
            var mountResource = state.RowsResource;
            var mountCalls = source.CallCount;
            state.ToggleSort("Name");
            H.Check("HookPaging_RowHeight_SortRestartsHook",
                await Harness.WaitFor(
                    () => !ReferenceEquals(state.RowsResource, mountResource) && source.CallCount > mountCalls,
                    maxPasses: 25, perPassMs: 20));
            await Harness.Render(200);

            var sortedResource = state.RowsResource;
            var sortedCalls = source.CallCount;
            var warningsBefore = Volatile.Read(ref pageSizeWarnings);

            // Probe the grid's own row height (not the host's label), so the no-restart checks
            // below cannot pass just because the grid skipped the re-render. Positive control:
            // the same probe must first read the mounted 36px rows.
            double? RowHeightOf(string text)
            {
                DependencyObject? node = H.FindTextContaining(text);
                for (var depth = 0; node is not null && depth < 8; depth++)
                {
                    if (node is FrameworkElement fe && !double.IsNaN(fe.Height)) return fe.Height;
                    node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node);
                }
                return null;
            }
            H.Check($"HookPaging_RowHeight_ProbeReadsMountedRows (height={RowHeightOf("Emp-000000")})",
                RowHeightOf("Emp-000000") == 36.0);

            // 36px → 24px: a re-derived page size would move 60 → 90.
            setRowHeight(24.0);
            var appliedNewHeight = await Harness.WaitFor(() => RowHeightOf("Emp-000000") == 24.0,
                maxPasses: 25, perPassMs: 20);
            H.Check($"HookPaging_RowHeight_GridAppliedNewRowHeight (height={RowHeightOf("Emp-000000")})",
                appliedNewHeight);
            await Harness.Render(400);

            H.Check("HookPaging_RowHeight_ResourceNotRestarted",
                ReferenceEquals(state.RowsResource, sortedResource));
            H.Check($"HookPaging_RowHeight_NoRefetch (before={sortedCalls}, after={source.CallCount})",
                source.CallCount == sortedCalls);
            H.Check("HookPaging_RowHeight_SortedRowsStillVisible",
                H.FindTextContaining("Emp-000000") is not null);

            if (warningsObservable)
            {
                var added = Volatile.Read(ref pageSizeWarnings) - warningsBefore;
                H.Check($"HookPaging_RowHeight_NoPageSizeWarning (warnings={added})", added == 0);
            }
            else
            {
                H.Skip("HookPaging_RowHeight_NoPageSizeWarning", "EventSource disabled (NativeAOT)");
            }
        }
    }

    // ── Client sort/filter fallback through the rendered grid ───────────

    /// <summary>
    /// Serves pages by offset from a list it can sort itself, but declares only the
    /// capabilities it is given: with <see cref="DataSourceCapabilities.None"/> the grid has
    /// to sort and filter on its side. Optionally delays each page to make loads async.
    /// </summary>
    private sealed class ListBackedSource(List<ParityItem> items, DataSourceCapabilities caps, int delayMs = 0)
        : IDataSource<ParityItem>
    {
        public List<ParityItem> Items { get; } = items;
        public int CallCount;
        public Exception? Failure { get; set; }
        public Func<DataRequest, bool>? FailWhen { get; set; }
        public DataRequest? LastRequest { get; private set; }

        public DataSourceCapabilities Capabilities => caps;
        public RowKey GetRowKey(ParityItem item) => item.Id;

        public async Task<DataPage<ParityItem>> GetPageAsync(DataRequest request, CancellationToken ct = default)
        {
            Interlocked.Increment(ref CallCount);
            LastRequest = request;
            if (delayMs > 0) await Task.Delay(delayMs, ct);
            if (Failure is { } failure) throw failure;
            if (FailWhen?.Invoke(request) == true) throw new InvalidOperationException("page failed");
            IEnumerable<ParityItem> rows = Items;
            if (caps.HasFlag(DataSourceCapabilities.ServerSearch) && request.SearchQuery is { } query)
                rows = rows.Where(r => r.Name.Contains(query, StringComparison.Ordinal));
            if (caps.HasFlag(DataSourceCapabilities.ServerSort) && request.Sort is [var sort, ..])
            {
                rows = sort.Direction == SortDirection.Ascending
                    ? rows.OrderBy(r => r.Name, StringComparer.Ordinal)
                    : rows.OrderByDescending(r => r.Name, StringComparer.Ordinal);
            }
            var all = rows.ToList();
            var offset = request.ContinuationToken is { } t ? int.Parse(t) : 0;
            var page = all.Skip(offset).Take(request.PageSize).ToList();
            var end = offset + page.Count;
            return new DataPage<ParityItem>(page, end < all.Count ? end.ToString() : null, all.Count);
        }
    }

    private static List<ParityItem> CreateItems(int count)
        => Enumerable.Range(0, count).Select(i => new ParityItem(
            Id: i, Name: $"Emp-{i:D6}", Dept: $"Dept-{i % 12}", Title: $"Title-{i % 50}")).ToList();

    /// <summary>
    /// A source without <c>ServerSort</c>/<c>ServerFilter</c> still gets sorted and filtered
    /// rows on screen: the grid loads its rows in one request and sorts/filters them itself, as
    /// the removed DataPageCache path's <c>LoadDataAsync</c> did (#1819).
    /// </summary>
    /// <remarks>
    /// Non-vacuous: before the fallback was ported, the hook path forwarded the sort to a source
    /// that ignores it, so the first rows stayed <c>Emp-000000</c>... and the last row
    /// (<c>Emp-000199</c>) was never realized in a 500px viewport.
    /// </remarks>
    internal class ClientSortFilterFallback(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(200), DataSourceCapabilities.None);
            var columns = CreateColumns().Where(c => c.Name != "Title").Concat(new FieldDescriptor[]
            {
                new() { Name = "Rank", FieldType = typeof(int), GetValue = o => -((ParityItem)o).Id },
                new() { Name = "Department", FieldType = typeof(string), GetValue = o => ((ParityItem)o).Dept },
            }).ToArray();
            DataGridState<ParityItem>? state = null;
            Action<IReadOnlyList<FieldDescriptor>>? setColumns = null;
            Action<int>? rerenderColumns = null;
            Action<string>? setTitleSuffix = null;
            Func<object, object?>? titleGetter = null;
            var columnRenders = 0;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (currentColumns, updateColumns) = ctx.UseState<IReadOnlyList<FieldDescriptor>>(columns);
                setColumns = updateColumns;
                var (renderTick, setRenderTick) = ctx.UseState(0);
                rerenderColumns = setRenderTick;
                var (titleSuffix, updateTitleSuffix) = ctx.UseState(string.Empty);
                setTitleSuffix = updateTitleSuffix;
                // Capture parent state in a new closure on every render, even when its value is unchanged.
                var renderedColumns = currentColumns.Select(column =>
                {
                    if (column.Name != "Title") return column;
                    FieldDescriptor title = Column<ParityItem>("Title", item => item.Title + titleSuffix,
                        width: 160 + renderTick);
                    titleGetter = title.GetValue;
                    return title;
                }).ToArray();
                columnRenders++;
                var grid = DataGrid(source: source, columns: renderedColumns, rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });

            H.Check("Fallback_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
            if (state is null || setColumns is null || rerenderColumns is null || setTitleSuffix is null) return;

            state.ToggleSort("Name");
            state.ToggleSort("Name"); // descending
            // Rows 198 and 199 sit far below a 500px viewport until the sort brings them to the top.
            H.Check("Fallback_SortedDescendingOnScreen",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000199") is not null
                        && H.FindTextContaining("Emp-000198") is not null,
                    maxPasses: 50, perPassMs: 20));
            H.Check($"Fallback_EveryRowLoaded (count={state.ItemCount})",
                state.ItemCount == 200 && state.IsItemLoaded(199) && state.GetItemAt(0)?.Id == 199);

            state.SetFilter(new FilterDescriptor("Dept", FilterOperator.Equals, "Dept-3"));
            var expected = CreateItems(200).Count(i => i.Dept == "Dept-3");
            H.Check($"Fallback_FilteredCount (expected={expected})",
                await Harness.WaitFor(() => state.ItemCount == expected, maxPasses: 50, perPassMs: 20));
            H.Check("Fallback_FilteredRowsSortedDescending",
                state.LoadedItems.Select(i => i.Dept).All(d => d == "Dept-3")
                && state.LoadedItems.Select(i => i.Name).SequenceEqual(
                    state.LoadedItems.Select(i => i.Name).OrderByDescending(n => n, StringComparer.Ordinal)));

            // The same grid can receive a new column from its parent. Its next query must
            // use that column's accessor rather than the mount-time column set.
            var mountedState = state;
            setColumns(columns.Append(Column<ParityItem>("Title", p => p.Title, width: 160)).ToArray());
            H.Check("Fallback_AddedColumnRenderedWithoutRemount",
                await Harness.WaitFor(() => ReferenceEquals(state, mountedState)
                        && H.FindTextContaining("Title") is not null,
                    maxPasses: 25, perPassMs: 20));
            state.ClearAllFilters();
            state.ToggleSort("Title");
            state.ToggleSort("Title");
            var titleSortedIds = CreateItems(200).OrderByDescending(i => i.Title, StringComparer.Ordinal)
                .Select(i => i.Id).ToArray();
            H.Check("Fallback_AddedColumnSorts",
                await Harness.WaitFor(() => state.LoadedItems.Select(i => i.Id).SequenceEqual(titleSortedIds),
                    maxPasses: 50, perPassMs: 20));
            state.SetFilter(new FilterDescriptor("Title", FilterOperator.Equals, "Title-7"));
            H.Check("Fallback_AddedColumnFilters",
                await Harness.WaitFor(() => state.LoadedItems.Select(i => i.Id)
                        .SequenceEqual(new[] { 7, 57, 107, 157 }),
                    maxPasses: 50, perPassMs: 20));

            await Harness.Render();
            var inlineCalls = source.CallCount;
            var inlineResource = state.RowsResource;
            var inlineRenders = columnRenders;
            var previousTitleGetter = titleGetter;
            for (var tick = 1; tick <= 2; tick++)
            {
                rerenderColumns(tick);
                await Harness.Render();
            }
            H.Check("Fallback_InlineFactoryColumnWasRebuilt",
                columnRenders >= inlineRenders + 2 && !ReferenceEquals(previousTitleGetter, titleGetter));
            H.Check("Fallback_InlineColumnsDoNotRefetch",
                source.CallCount == inlineCalls && ReferenceEquals(state.RowsResource, inlineResource)
                && state.LoadedItems.Select(i => i.Id).SequenceEqual(new[] { 7, 57, 107, 157 }));

            var capturedCalls = source.CallCount;
            setTitleSuffix("-updated");
            await Harness.Render();
            H.Check("Fallback_CapturedStateWaitsForRefresh",
                source.CallCount == capturedCalls
                && state.LoadedItems.Select(i => i.Id).SequenceEqual(new[] { 7, 57, 107, 157 }));
            await state.LoadDataAsync();
            H.Check("Fallback_CapturedStateExplicitRefresh",
                await Harness.WaitFor(() => state.ItemCount == 0, maxPasses: 50, perPassMs: 20));
            await Harness.Render();
            H.Check("Fallback_CapturedStateRefetchedOnce", source.CallCount == capturedCalls + 1);

            // These column names aren't CLR properties. They must use their accessors even
            // when hidden, including in this fixture's NativeAOT run.
            state.HideColumn("Rank");
            state.HideColumn("Department");
            state.ClearAllFilters();
            state.ToggleSort("Rank");
            state.SetFilter(new FilterDescriptor("Department", FilterOperator.Equals, "Dept-5"));
            var expectedIds = CreateItems(200).Where(i => i.Dept == "Dept-5")
                .Select(i => i.Id).OrderByDescending(id => id).ToArray();
            H.Check("Fallback_ColumnAccessorsOnScreen",
                await Harness.WaitFor(() => state.ItemCount == expectedIds.Length
                        && state.GetItemAt(0)?.Id == expectedIds[0]
                        && H.FindTextContaining("Emp-000197") is not null,
                    maxPasses: 50, perPassMs: 20));
            H.Check("Fallback_ColumnAccessorsDetermineEveryRow",
                state.LoadedItems.Select(i => i.Id).SequenceEqual(expectedIds));
            H.Check("Fallback_HiddenColumnsRemainQueryable",
                state.Columns.All(c => c.Name is not ("Rank" or "Department")));

            async Task CheckColumnQuery(string name, FieldDescriptor[] nextColumns, int[] ids, bool refresh = false)
            {
                await Harness.Render();
                var calls = source.CallCount;
                var previousIds = state.LoadedItems.Select(item => item.Id).ToArray();
                setColumns(nextColumns);
                if (refresh)
                {
                    await Harness.Render();
                    H.Check(name + "_RequiresRefresh", source.CallCount == calls
                        && state.LoadedItems.Select(item => item.Id).SequenceEqual(previousIds));
                    await state.LoadDataAsync();
                }
                H.Check(name, await Harness.WaitFor(
                    () => state.LoadedItems.Select(i => i.Id).SequenceEqual(ids),
                    maxPasses: 50, perPassMs: 20));
                await Harness.Render();
                H.Check(name + "_RefetchedOnce", source.CallCount == calls + 1);
            }

            // Keep the existing Rank sort and Department filter active throughout these changes.
            columns = columns.Select(column => column.Name == "Rank"
                ? column with { GetValue = static item => ((ParityItem)item).Id }
                : column).ToArray();
            await CheckColumnQuery("Fallback_ActiveSortAccessorRefreshed", columns,
                expectedIds.Reverse().ToArray(), refresh: true);

            var department = columns.First(column => column.Name == "Department") with
            {
                GetValue = static item => ((ParityItem)item).Id % 2 == 0 ? "Dept-5" : "Other",
            };
            columns = columns.Select(column => column.Name == "Department" ? department : column).ToArray();
            var evenIds = Enumerable.Range(0, 200).Where(id => id % 2 == 0).ToArray();
            await CheckColumnQuery("Fallback_ActiveFilterAccessorRefreshed", columns, evenIds, refresh: true);
            await CheckColumnQuery("Fallback_ActiveColumnRemoved",
                columns.Where(column => column.Name != "Department").ToArray(),
                Enumerable.Range(0, 200).ToArray());
            await CheckColumnQuery("Fallback_ActiveColumnRestored", columns, evenIds);
            H.Check("Fallback_ColumnChangesPreserveQueryDescriptors",
                state.Sorts is [{ Field: "Rank", Direction: SortDirection.Ascending }]
                && state.Filters is [{ Field: "Department", Operator: FilterOperator.Equals, Value: "Dept-5" }]);
        }
    }

    /// <summary>
    /// Returning to an earlier sort fetches its rows again, so a data change made in between
    /// shows up, as it did when the removed DataPageCache path reloaded on every sort change.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: without the grid dropping its cached pages on a query change, the
    /// unsorted query's page 0 came back from the QueryCache with the old name.
    /// </remarks>
    internal class ReturningToEarlierSortRefetches(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(30),
                DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerCount);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });

            H.Check("Refetch_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
            if (state is null) return;

            // Let each sort render, so each one is a query the grid actually ran.
            async Task<bool> ToggleAndRender()
            {
                var previous = state.RowsResource;
                state.ToggleSort("Name");
                return await Harness.WaitFor(
                    () => !ReferenceEquals(state.RowsResource, previous) && !state.IsLoading,
                    maxPasses: 25, perPassMs: 20);
            }

            H.Check("Refetch_AscendingRendered", await ToggleAndRender());
            source.Items[0] = source.Items[0] with { Name = "Emp-000000-renamed" };

            H.Check("Refetch_DescendingRendered", await ToggleAndRender());
            var calls = source.CallCount;
            H.Check("Refetch_UnsortedRendered", await ToggleAndRender()); // the mount-time query again
            H.Check("Refetch_ReturnedQueryShowsChangedRow",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000000-renamed") is not null,
                    maxPasses: 50, perPassMs: 20));
            H.Check($"Refetch_SourceCalledAgain (before={calls}, after={source.CallCount})",
                source.CallCount > calls);
        }
    }

    /// <summary>
    /// Rows that land after a scroll replace their placeholders even when an earlier
    /// <c>StateChanged</c> render (a click here) has stamped the grid's render-dispatch tick.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: the realized-row refresh skips a render older than the last scroll
    /// (<c>ShouldSkipRefresh</c>). The hook's own re-render for an arriving page carried no
    /// stamp, so once any StateChanged render had stamped one, rows scrolled into view stayed
    /// placeholders. The removed DataPageCache path raised StateChanged for every block, which
    /// stamped the render or left it to the settle timer.
    /// </remarks>
    internal class RowsLandAfterScrollFollowingStateChange(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(10_000), DataSourceCapabilities.ServerCount, delayMs: 40);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(
                    source: source,
                    columns: CreateColumns(),
                    selectionMode: Microsoft.UI.Reactor.Controls.SelectionMode.Single,
                    rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });

            H.Check("LandAfterScroll_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000001") is not null,
                    maxPasses: 50, perPassMs: 20));
            if (state is null) return;

            state.HandleRowClick(1);
            await Harness.Render(300);
            H.Check("LandAfterScroll_ClickStampedARender", state.RenderDispatchTick > 0);

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("LandAfterScroll_ScrollViewerFound", sv is not null);
            if (sv is null) return;

            // Row 2000 sits on a page nothing has requested yet.
            sv.ChangeView(null, 2000 * 36, null, disableAnimation: true);
            H.Check("LandAfterScroll_TargetRowsShowData",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-002003") is not null,
                    maxPasses: 75, perPassMs: 20));
        }
    }

    /// <summary>
    /// A first page that fails shows the grid's error template with the exception message.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: the resource's row view still spanned the failed in-flight page, so the
    /// grid reported a page of placeholder rows and never reached the error template.
    /// </remarks>
    internal class FailedFirstPageShowsError(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(100), DataSourceCapabilities.ServerCount, delayMs: 20)
            {
                Failure = new InvalidOperationException("first page failed (#1819)"),
            };

            var host = H.CreateHost();
            host.Mount(ctx => DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500));

            H.Check("FailedFirstPage_ErrorTemplateShown",
                await Harness.WaitFor(() => H.FindTextContaining("Failed to load data") is not null
                        && H.FindTextContaining("first page failed (#1819)") is not null,
                    maxPasses: 50, perPassMs: 20));
        }
    }

    /// <summary>A source the test can sort, filter and raise <c>DataChanged</c> on.</summary>
    private sealed class ObservableListBackedSource(List<ParityItem> items, DataSourceCapabilities caps, int delayMs = 0)
        : IObservableDataSource<ParityItem>
    {
        private readonly ListBackedSource _inner = new(items, caps, delayMs);
        public List<ParityItem> Items => _inner.Items;
        public Exception? Failure { get => _inner.Failure; set => _inner.Failure = value; }
        public event EventHandler? DataChanged;
        public void RaiseDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);
        public DataSourceCapabilities Capabilities => _inner.Capabilities;
        public RowKey GetRowKey(ParityItem item) => item.Id;
        public Task<DataPage<ParityItem>> GetPageAsync(DataRequest request, CancellationToken ct = default)
            => _inner.GetPageAsync(request, ct);
    }

    /// <summary>
    /// An observable source's <c>DataChanged</c> reloads the rows on screen, including when the
    /// event comes from a worker thread and when the grid sorts on its side.
    /// </summary>
    internal class ObservableSourceChangesReachTheScreen(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // ObservableListDataSource: server-capable, raises DataChanged from collection changes.
            var collection = new global::System.Collections.ObjectModel.ObservableCollection<ParityItem>(CreateItems(30));
            using var observable = new ObservableListDataSource<ParityItem>(collection, p => p.Id);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: observable, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("Observable_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
            if (state is null) return;

            collection[0] = collection[0] with { Name = "Emp-000000-changed" };
            H.Check("Observable_ReplacedRowShown",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000000-changed") is not null,
                    maxPasses: 50, perPassMs: 20));

            collection.Add(new ParityItem(30, "Emp-000030", "Dept-6", "Title-30"));
            H.Check("Observable_AddedRowCounted",
                await Harness.WaitFor(() => state.ItemCount == 31, maxPasses: 50, perPassMs: 20));

            var workerFailed = false;
            await Task.Run(() =>
            {
                try { collection[1] = collection[1] with { Name = "Emp-000001-worker" }; }
                catch (Exception) { workerFailed = true; }
            });
            H.Check("Observable_WorkerThreadChangeDidNotThrow", !workerFailed);
            H.Check("Observable_WorkerThreadChangeShown",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000001-worker") is not null,
                    maxPasses: 50, perPassMs: 20));

            // A source without ServerSort, sorted on the grid's side: the first page reloads the
            // whole result, so the change shows in the sorted rows.
            var fallback = new ObservableListBackedSource(CreateItems(30), DataSourceCapabilities.None);
            DataGridState<ParityItem>? fallbackState = null;
            var fallbackHost = H.CreateHost();
            fallbackHost.Mount(ctx =>
            {
                var grid = DataGrid(source: fallback, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => fallbackState = s } };
            });
            H.Check("ObservableFallback_Mounted",
                await Harness.WaitFor(() => fallbackState is not null && fallbackState.ItemCount == 30,
                    maxPasses: 25, perPassMs: 20));
            if (fallbackState is null) return;
            fallbackState.ToggleSort("Name");
            fallbackState.ToggleSort("Name"); // descending: Emp-000029 first
            H.Check("ObservableFallback_Sorted",
                await Harness.WaitFor(() => fallbackState.GetItemAt(0)?.Id == 29, maxPasses: 50, perPassMs: 20));

            fallback.Items.Add(new ParityItem(30, "Emp-000030", "Dept-6", "Title-30"));
            fallback.RaiseDataChanged();
            H.Check("ObservableFallback_ReloadedSorted",
                await Harness.WaitFor(() => fallbackState.GetItemAt(0)?.Id == 30 && fallbackState.ItemCount == 31,
                    maxPasses: 50, perPassMs: 20));
        }
    }

    /// <summary>
    /// Typing a search reloads the grid with the query, though the search box no longer calls
    /// <c>LoadDataAsync</c>: the request rebuilt on re-render carries it.
    /// </summary>
    internal class SearchReloadsTheRows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(200),
                DataSourceCapabilities.ServerSearch | DataSourceCapabilities.ServerCount);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: source, columns: CreateColumns(), rowHeight: 36, showSearch: true).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("Search_Mounted",
                await Harness.WaitFor(() => state is not null && state.ItemCount == 200, maxPasses: 25, perPassMs: 20));
            if (state is null) return;

            var box = H.FindControl<TextBox>(_ => true);
            H.Check("Search_BoxFound", box is not null);
            if (box is null) return;
            box.Text = "Emp-00012";

            H.Check("Search_SourceGotQuery",
                await Harness.WaitFor(() => source.LastRequest?.SearchQuery == "Emp-00012", maxPasses: 50, perPassMs: 20));
            H.Check("Search_OnlyMatchingRows",
                await Harness.WaitFor(() => state.ItemCount == 10 && H.FindTextContaining("Emp-000125") is not null,
                    maxPasses: 50, perPassMs: 20));
        }
    }

    /// <summary>
    /// Scrolling through many pages keeps at most <c>DataGridState.MaxLoadedPages</c> of them
    /// loaded, as the removed DataPageCache kept at most 20 blocks, and dropped pages load again
    /// when scrolled back into view.
    /// </summary>
    internal class PageCapDropsOldPagesAndReloadsThem(Harness h) : SelfTestFixtureBase(h)
    {
        public override TimeSpan FixtureTimeout => TimeSpan.FromSeconds(30);

        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(10_000), DataSourceCapabilities.ServerCount);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("PageCap_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
            if (state is null) return;

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("PageCap_ScrollViewerFound", sv is not null);
            if (sv is null) return;

            var pageRows = state.BlockSize;
            for (int page = 0; page < 60; page += 2)
            {
                sv.ChangeView(null, (double)page * pageRows * 36.0, null, disableAnimation: true);
                await Harness.Render(30);
            }
            await Harness.Render(300);

            var loaded = state.LoadedItems.Count;
            var cap = DataGridState<ParityItem>.MaxLoadedPages * pageRows;
            H.Check($"PageCap_LoadedRowsBounded (loaded={loaded}, cap={cap})", loaded > 0 && loaded <= cap);
            H.Check("PageCap_FirstPageDropped", !state.IsItemLoaded(0));

            sv.ChangeView(null, 0, null, disableAnimation: true);
            H.Check("PageCap_DroppedPageReloads",
                await Harness.WaitFor(() => state.IsItemLoaded(0) && H.FindTextContaining("Emp-000001") is not null,
                    maxPasses: 50, perPassMs: 20));
        }
    }

    /// <summary>
    /// A data change after the user scrolled over rows that were already loaded reaches the
    /// realized rows. That scroll requested no pages, so nothing armed the settle timer, and the
    /// last stamped render is older than the scroll.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: without the grid stamping the hook's own render when rows change outside a
    /// scroll, the realized-row refresh skipped it (<c>ShouldSkipRefresh</c>) and the old name
    /// stayed on screen.
    /// </remarks>
    internal class RowsChangeAfterScrollOverLoadedRows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // Client-side sorted, so every row loads at once and scrolling requests no pages.
            var source = new ObservableListBackedSource(CreateItems(200), DataSourceCapabilities.None);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(
                    source: source,
                    columns: CreateColumns(),
                    selectionMode: Microsoft.UI.Reactor.Controls.SelectionMode.Single,
                    rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("ChangeAfterScroll_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 25, perPassMs: 20));
            if (state is null) return;
            state.ToggleSort("Name");
            H.Check("ChangeAfterScroll_AllRowsLoaded",
                await Harness.WaitFor(() => state.SortVersion > 0 && state.IsItemLoaded(199), maxPasses: 50, perPassMs: 20));

            state.HandleRowClick(1);
            await Harness.Render(300);

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("ChangeAfterScroll_ScrollViewerFound", sv is not null);
            if (sv is null) return;
            sv.ChangeView(null, 150 * 36, null, disableAnimation: true);
            H.Check("ChangeAfterScroll_ScrolledRowsShown",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000152") is not null, maxPasses: 50, perPassMs: 20));
            await Harness.Render(300); // let the scroll settle

            var index = source.Items.FindIndex(i => i.Id == 152);
            source.Items[index] = source.Items[index] with { Name = "Emp-000152-changed" };
            source.RaiseDataChanged();
            H.Check("ChangeAfterScroll_ChangedRowShown",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000152-changed") is not null,
                    maxPasses: 50, perPassMs: 20));
        }
    }

    /// <summary>
    /// A data change from a source that loads asynchronously keeps the grid where the user
    /// scrolled and reloads the rows in view.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: the refreshed resource started with no total, so the grid reported zero rows
    /// and swapped the list for the loading template, which dropped its scroll position; and only
    /// the first page was requested again, so rows in view stayed placeholders.
    /// </remarks>
    internal class ObservableRefreshKeepsScrollPosition(Harness h) : SelfTestFixtureBase(h)
    {
        public override TimeSpan FixtureTimeout => TimeSpan.FromSeconds(30);

        public override async Task RunAsync()
        {
            var source = new ObservableListBackedSource(CreateItems(5_000), DataSourceCapabilities.ServerCount, delayMs: 60);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("RefreshScroll_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 50, perPassMs: 20));
            if (state is null) return;

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("RefreshScroll_ScrollViewerFound", sv is not null);
            if (sv is null) return;
            sv.ChangeView(null, 3000 * 36, null, disableAnimation: true);
            H.Check("RefreshScroll_ScrolledRowsShown",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-003003") is not null, maxPasses: 75, perPassMs: 20));
            await Harness.Render(300);
            var offset = sv.VerticalOffset;

            source.Items[3003] = source.Items[3003] with { Name = "Emp-003003-changed" };
            source.RaiseDataChanged();

            H.Check("RefreshScroll_ChangedRowShown",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-003003-changed") is not null,
                    maxPasses: 100, perPassMs: 20));
            var current = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check($"RefreshScroll_PositionKept (before={offset:F0}, after={current?.VerticalOffset:F0})",
                current is not null && Math.Abs(current.VerticalOffset - offset) < 36 * 5);
        }
    }

    /// <summary>
    /// A refresh whose first page fails after an earlier load succeeded shows the error
    /// template, not a list of placeholders at the old extent.
    /// </summary>
    internal class FailedRefreshShowsError(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ObservableListBackedSource(CreateItems(500), DataSourceCapabilities.ServerCount, delayMs: 20);

            var host = H.CreateHost();
            host.Mount(ctx => DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500));
            H.Check("FailedRefresh_Loaded",
                await Harness.WaitFor(() => H.FindTextContaining("Emp-000000") is not null, maxPasses: 50, perPassMs: 20));

            source.Failure = new InvalidOperationException("refresh failed (#1819)");
            source.RaiseDataChanged();

            H.Check("FailedRefresh_ErrorTemplateShown",
                await Harness.WaitFor(() => H.FindTextContaining("refresh failed (#1819)") is not null,
                    maxPasses: 50, perPassMs: 20));
        }
    }

    /// <summary>
    /// Pages a fast scroll requested that land after it stopped don't leave the rows in view as
    /// placeholders, even when there are more of them than <c>DataGridState.MaxLoadedPages</c>.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: each late page evicted the least recently used one, and the pages in view
    /// were last marked when scrolling stopped, so enough late pages evicted them and nothing
    /// asked for them again until the next scroll.
    /// </remarks>
    internal class LatePagesKeepTheRowsInView(Harness h) : SelfTestFixtureBase(h)
    {
        public override TimeSpan FixtureTimeout => TimeSpan.FromSeconds(40);

        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(20_000), DataSourceCapabilities.ServerCount, delayMs: 1500);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("LatePages_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 150, perPassMs: 20));
            if (state is null) return;

            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("LatePages_ScrollViewerFound", sv is not null);
            if (sv is null) return;

            // Request far more pages than the cap, then come back to the top before any lands.
            var pageRows = state.BlockSize;
            for (int page = 2; page < 2 + 3 * DataGridState<ParityItem>.MaxLoadedPages; page += 3)
            {
                sv.ChangeView(null, (double)page * pageRows * 36.0, null, disableAnimation: true);
                await Harness.Render(16);
            }
            sv.ChangeView(null, 0, null, disableAnimation: true);
            await Harness.Render(200);

            // Let every late page land, then check the rows in view.
            await Harness.Render(4000);
            H.Check("LatePages_RowsInViewShowData",
                await Harness.WaitFor(() => state.IsItemLoaded(0) && H.FindTextContaining("Emp-000001") is not null,
                    maxPasses: 150, perPassMs: 20));
        }
    }

    /// <summary>
    /// A page that keeps failing is asked for once per scroll or <c>Retry()</c>, not over and
    /// over on its own.
    /// </summary>
    /// <remarks>
    /// Non-vacuous: every page that lands, including a failure, made the grid ask for the rows in
    /// view again, which re-requested the failed page, which failed again.
    /// </remarks>
    internal class FailingPageIsNotRequestedInALoop(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new ListBackedSource(CreateItems(10_000), DataSourceCapabilities.ServerCount, delayMs: 20);
            DataGridState<ParityItem>? state = null;

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var grid = DataGrid(source: source, columns: CreateColumns(), rowHeight: 36).Height(500);
                return grid with { Props = grid.Props with { OnStateReadyInternal = s => state = s } };
            });
            H.Check("FailingPage_Mounted",
                await Harness.WaitFor(() => state is not null && H.FindTextContaining("Emp-000000") is not null,
                    maxPasses: 50, perPassMs: 20));
            if (state is null) return;

            source.FailWhen = r => r.ContinuationToken is not null;
            var sv = H.FindControl<ScrollViewer>(s => s.Content is ItemsRepeater);
            H.Check("FailingPage_ScrollViewerFound", sv is not null);
            if (sv is null) return;
            sv.ChangeView(null, 5000 * 36, null, disableAnimation: true);
            H.Check("FailingPage_Failed",
                await Harness.WaitFor(() => state.RowsResource?.LoadState is LoadState.Error, maxPasses: 100, perPassMs: 20));
            await Harness.Render(500);

            var calls = Volatile.Read(ref source.CallCount);
            await Harness.Render(1000);
            var later = Volatile.Read(ref source.CallCount);
            H.Check($"FailingPage_RequestsSettle (before={calls}, after={later})", later == calls);
        }
    }
}

