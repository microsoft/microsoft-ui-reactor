using Microsoft.UI.Reactor.Controls;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Data;
using Microsoft.UI.Reactor.Data.Providers;
using Microsoft.UI.Reactor.Hooks;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// The DataGrid's paging path (#1819, spec 020 §11): the client sort/filter fallback in
/// <see cref="DataGridPagingSource{T}"/>, and <see cref="DataGridState{T}.LoadDataAsync"/>
/// driving an <see cref="InfiniteResource{T}"/> without a renderer.
/// </summary>
public class DataGridPagingSourceTests
{
    private record Item(int Id, string Name, string Group);

    private sealed class InlineDispatcher : IHookDispatcher
    {
        public void Post(Action action) => action();
    }

    /// <summary>Serves pages by offset from a fixed list and records every request.</summary>
    private sealed class RecordingSource(IReadOnlyList<Item> items, DataSourceCapabilities caps) : IDataSource<Item>
    {
        public List<DataRequest> Requests { get; } = new();
        public Func<DataRequest, CancellationToken, Task>? Gate { get; set; }
        public Exception? Failure { get; set; }
        public IReadOnlyList<Item> Items { get; set; } = items;

        public DataSourceCapabilities Capabilities => caps;
        public RowKey GetRowKey(Item item) => item.Id;

        public async Task<DataPage<Item>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Gate is { } gate) await gate(request, cancellationToken);
            if (Failure is { } failure) throw failure;
            var offset = request.ContinuationToken is { } t ? int.Parse(t) : 0;
            var page = Items.Skip(offset).Take(request.PageSize).ToList();
            var end = offset + page.Count;
            return new DataPage<Item>(page, end < Items.Count ? end.ToString() : null, Items.Count);
        }
    }

    private static List<Item> CreateItems(int count)
        => Enumerable.Range(0, count).Select(i => new Item(i, $"Name {i:D4}", $"G{i % 3}")).ToList();

    private static readonly FieldDescriptor[] Columns =
    [
        new FieldDescriptor { Name = "Id", FieldType = typeof(int), GetValue = o => ((Item)o).Id, IsReadOnly = true },
        new FieldDescriptor { Name = "Name", FieldType = typeof(string), GetValue = o => ((Item)o).Name, IsReadOnly = true },
    ];

    private static readonly SortDescriptor[] NameDescending = [new("Name", SortDirection.Descending)];

    // ── Client sort/filter fallback ──────────────────────────────

    [Fact]
    public async Task Request_The_Source_Can_Run_Goes_Straight_To_It()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.ServerSort);
        var paging = new DataGridPagingSource<Item>(inner);
        var request = new DataRequest { PageSize = 50, ContinuationToken = "50", Sort = NameDescending };

        var page = await paging.GetPageAsync(request, TestContext.Current.CancellationToken);

        Assert.Same(request, Assert.Single(inner.Requests));
        Assert.Equal(50, page.Items.Count);
        Assert.Equal(50, page.Items[0].Id);
    }

    [Fact]
    public async Task Client_Sort_Loads_Every_Row_Once_And_Returns_Them_Sorted_In_The_First_Page()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner);

        var page = await paging.GetPageAsync(
            new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken);

        var sent = Assert.Single(inner.Requests);
        Assert.Equal(DataGridState<Item>.MaxClientFallbackPageSize, sent.PageSize);
        Assert.Null(sent.Sort);
        Assert.Equal(120, page.Items.Count);
        Assert.Equal(119, page.Items[0].Id);
        Assert.Equal(0, page.Items[^1].Id);
        Assert.Null(page.ContinuationToken);
        Assert.Equal(120, page.TotalCount);
    }

    [Fact]
    public async Task Client_Fallback_Later_Page_Is_A_Slice_Of_The_Same_Load()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner);
        await paging.GetPageAsync(new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken);

        var page = await paging.GetPageAsync(
            new DataRequest { PageSize = 50, ContinuationToken = "50", Sort = NameDescending.ToList() },
            TestContext.Current.CancellationToken);

        Assert.Single(inner.Requests);
        Assert.Equal(Enumerable.Range(20, 50).Reverse(), page.Items.Select(i => i.Id));
        Assert.Equal("100", page.ContinuationToken);
        Assert.Equal(120, page.TotalCount);
    }

    [Fact]
    public async Task Client_Fallback_First_Page_Always_Reloads_From_The_Source()
    {
        var inner = new RecordingSource(CreateItems(3), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner);
        var request = new DataRequest { PageSize = 50, Sort = NameDescending };
        await paging.GetPageAsync(request, TestContext.Current.CancellationToken);

        inner.Items = CreateItems(5);
        var page = await paging.GetPageAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(2, inner.Requests.Count);
        Assert.Equal(5, page.Items.Count);
    }

    [Fact]
    public async Task Client_Fallback_Later_Page_Of_Another_Query_Reloads()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner);
        await paging.GetPageAsync(new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken);

        var page = await paging.GetPageAsync(
            new DataRequest { PageSize = 50, ContinuationToken = "50", Sort = [new SortDescriptor("Name")] },
            TestContext.Current.CancellationToken);

        Assert.Equal(2, inner.Requests.Count);
        Assert.Equal(50, page.Items[0].Id);
    }

    [Fact]
    public async Task Client_Fallback_Sends_The_Source_Only_What_It_Can_Run()
    {
        var inner = new RecordingSource(CreateItems(9),
            DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerSearch);
        var paging = new DataGridPagingSource<Item>(inner);

        var page = await paging.GetPageAsync(new DataRequest
        {
            PageSize = 50,
            Sort = NameDescending,
            Filters = [new FilterDescriptor("Group", FilterOperator.Equals, "G1")],
            SearchQuery = "Name",
        }, TestContext.Current.CancellationToken);

        var sent = Assert.Single(inner.Requests);
        Assert.Same(NameDescending, sent.Sort);
        Assert.Null(sent.Filters);
        Assert.Equal("Name", sent.SearchQuery);
        Assert.Equal(new[] { 1, 4, 7 }, page.Items.Select(i => i.Id));
        Assert.Equal(3, page.TotalCount);
    }

    [Fact]
    public async Task Client_Fallback_Drops_Search_The_Source_Cannot_Run()
    {
        var inner = new RecordingSource(CreateItems(3), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner);

        await paging.GetPageAsync(
            new DataRequest { PageSize = 50, Sort = NameDescending, SearchQuery = "x" },
            TestContext.Current.CancellationToken);

        Assert.Null(Assert.Single(inner.Requests).SearchQuery);
    }

    // ── DataGridState without a renderer ─────────────────────────

    [Fact]
    public async Task LoadDataAsync_Client_Fallback_Loads_Every_Row_At_Once()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.Multiple, blockSize: 20);
        state.ToggleSort("Name");
        state.ToggleSort("Name"); // descending

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(120, state.ItemCount);
        Assert.Equal(120, state.LoadedItems.Count);
        Assert.Equal(119, state.GetItemAt(0)!.Id);
        Assert.Equal(0, state.GetItemAt(119)!.Id);
        Assert.Single(inner.Requests);
    }

    [Fact]
    public async Task LoadDataAsync_Completes_Once_An_Async_First_Page_Lands()
    {
        var inner = new RecordingSource(CreateItems(100), DataSourceCapabilities.ServerCount)
        {
            Gate = async (_, ct) => await Task.Delay(20, ct),
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None, blockSize: 20);

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(100, state.ItemCount);
        Assert.False(state.IsLoading);
        Assert.Equal(0, state.GetItemAt(0)!.Id);
        Assert.Null(state.GetItemAt(20));
    }

    [Fact]
    public async Task LoadDataAsync_Failed_First_Page_Surfaces_As_Load_Error()
    {
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount)
        {
            Failure = new InvalidOperationException("boom"),
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        var error = Assert.IsType<LoadState.Error>(state.HookResource!.LoadState);
        Assert.Equal("boom", error.Exception.Message);
        Assert.Equal(0, state.ItemCount);
        Assert.False(state.IsLoading);
    }

    [Fact]
    public async Task LoadDataAsync_Cancelled_Leaves_No_Rows_And_No_Load_In_Progress()
    {
        var release = new TaskCompletionSource();
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount)
        {
            Gate = (_, ct) => release.Task.WaitAsync(ct),
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);
        using var cts = new CancellationTokenSource();

        var load = state.LoadDataAsync(cts.Token);
        Assert.True(state.IsLoading);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        release.SetResult();
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Null(state.HookResource);
        Assert.Equal(0, state.ItemCount);
        Assert.False(state.IsLoading);
    }

    [Fact]
    public async Task EnsureRangeLoaded_Prefetches_One_Page_Each_Side()
    {
        var inner = new RecordingSource(CreateItems(1000), DataSourceCapabilities.ServerCount);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None, blockSize: 20);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);
        inner.Requests.Clear();

        state.EnsureRangeLoaded(100, 110);

        Assert.Equal(new[] { "80", "100", "120" }, inner.Requests.Select(r => r.ContinuationToken));
        Assert.True(state.IsItemLoaded(80));
        Assert.True(state.IsItemLoaded(139));
        Assert.False(state.IsItemLoaded(140));
    }

    [Fact]
    public async Task EnsureRangeLoaded_Skips_A_Loaded_Range()
    {
        var inner = new RecordingSource(CreateItems(1000), DataSourceCapabilities.ServerCount);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None, blockSize: 20);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);
        state.EnsureRangeLoaded(100, 110);
        var resource = state.HookResource;
        inner.Requests.Clear();

        state.EnsureRangeLoaded(100, 110);

        Assert.Empty(inner.Requests);
        Assert.Same(resource, state.HookResource);
    }

    [Fact]
    public async Task LoadDataAsync_On_A_Renderer_Owned_State_Refetches_From_The_Source()
    {
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);
        var ctx = new RenderContext();
        ctx.BeginRender(() => { });
        var resource = ctx.UseDataSource(state.PagingSource, new DataRequest { PageSize = 50 }, new QueryCache(),
            new InfiniteResourceOptions(PageSize: 50), new InlineDispatcher());
        state.SetHookResource(resource);
        var before = inner.Requests.Count;

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(before + 1, inner.Requests.Count);
        Assert.Null(inner.Requests[^1].ContinuationToken);
    }

    // ── Shift-click range selection without a visible order ──────

    [Fact]
    public async Task ShiftClick_Selects_The_Range_Once_Every_Row_Is_Loaded()
    {
        var source = new ListDataSource<Item>(CreateItems(10), i => i.Id);
        var state = new DataGridState<Item>(source, Columns, SelectionMode.Multiple);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        state.HandleRowClick(2);
        state.HandleRowClick(5, shiftKey: true);

        Assert.Equal(new[] { "2", "3", "4", "5" }, state.SelectedKeys.Select(k => k.Value).OrderBy(v => v));
    }

    [Fact]
    public async Task ShiftClick_Acts_As_A_Plain_Click_While_Rows_Are_Still_To_Load()
    {
        var source = new ListDataSource<Item>(CreateItems(1000), i => i.Id);
        var state = new DataGridState<Item>(source, Columns, SelectionMode.Multiple, blockSize: 20);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        state.HandleRowClick(2);
        state.HandleRowClick(5, shiftKey: true);

        Assert.Equal("5", Assert.Single(state.SelectedKeys).Value);
    }
}
