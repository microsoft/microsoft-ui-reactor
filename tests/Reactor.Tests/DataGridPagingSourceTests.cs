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
        public int? ReportedTotal { get; set; }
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
            return new DataPage<Item>(page, end < Items.Count ? end.ToString() : null, ReportedTotal ?? Items.Count);
        }
    }

    private static List<Item> CreateItems(int count)
        => Enumerable.Range(0, count).Select(i => new Item(i, $"Name {i:D4}", $"G{i % 3}")).ToList();

    private static readonly FieldDescriptor[] Columns =
    [
        new FieldDescriptor { Name = "Id", FieldType = typeof(int), GetValue = o => ((Item)o).Id, IsReadOnly = true },
        new FieldDescriptor { Name = "Name", FieldType = typeof(string), GetValue = o => ((Item)o).Name, IsReadOnly = true },
        new FieldDescriptor { Name = "Group", FieldType = typeof(string), GetValue = o => ((Item)o).Group, IsReadOnly = true },
    ];

    private static readonly SortDescriptor[] NameDescending = [new("Name", SortDirection.Descending)];

    private static FieldDescriptor[] InlineQueryColumns(double width)
        => Enumerable.Range(0, 64).Select(i => i == 0
            ? (FieldDescriptor)Microsoft.UI.Reactor.Advanced.Factories.Column<Item>("Name", static item => item.Name, width: width)
            : Microsoft.UI.Reactor.Advanced.Factories.Column<Item>($"Extra{i - 1}", static item => item.Id, width: width)).ToArray();

    private static SortDescriptor[] QuerySorts(int count)
        => Enumerable.Range(0, count).Select(i => new SortDescriptor(i == 0 ? "Name" : $"Extra{i - 1}")).ToArray();

    private static FilterDescriptor[] QueryFilters(int count)
        => Enumerable.Range(0, count).Select(i => i == 0
            ? new FilterDescriptor("Name", FilterOperator.Equals, "Name 0001")
            : new FilterDescriptor($"Extra{i - 1}", FilterOperator.IsNotNull)).ToArray();

    // ── Client sort/filter fallback ──────────────────────────────

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 32)]
    [InlineData(true, 32)]
    public void Client_Query_Version_Tracks_Only_Active_Field_Resolutions(bool filtering, int queryCount)
    {
        var columns = Columns.Concat(InlineQueryColumns(100).Skip(1)).ToArray();
        var paging = new DataGridPagingSource<Item>(
            new RecordingSource(CreateItems(3), DataSourceCapabilities.None), columns);
        SortDescriptor[] sorts = filtering ? [] : QuerySorts(queryCount);
        FilterDescriptor[] filters = filtering ? QueryFilters(queryCount) : [];
        void SetColumns(IReadOnlyList<FieldDescriptor> columns) => paging.SetColumns(columns, sorts, filters);
        SetColumns(columns);
        var version = paging.QueryVersion;

        SetColumns(columns.Select(column => column with { Width = 123 }).ToArray());
        SetColumns(columns.Select(column => column.Name == "Group"
            ? column with { GetValue = static _ => "Other" } : column).ToArray());
        Assert.Equal(version, paging.QueryVersion);

        var changed = columns.Select(column => column.Name == "Name"
            ? column with { GetValue = static item => "New " + ((Item)item).Name } : column).ToArray();
        SetColumns(changed);
        Assert.Equal(++version, paging.QueryVersion);
        var missing = changed.Where(column => column.Name != "Name").ToArray();
        SetColumns(missing);
        Assert.Equal(++version, paging.QueryVersion);
        SetColumns(missing.Select(column => column.Name == "Group"
            ? column with { GetValue = static _ => "Unqueried" } : column).ToArray());
        Assert.Equal(version, paging.QueryVersion);
        SetColumns(changed);
        Assert.Equal(++version, paging.QueryVersion);
    }

    [Theory]
    [InlineData(DataSourceCapabilities.ServerSort, false)]
    [InlineData(DataSourceCapabilities.ServerFilter, true)]
    [InlineData(DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerFilter, false)]
    [InlineData(DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerFilter, true)]
    public void Source_Handled_Fields_Do_Not_Change_Client_Query_Version(DataSourceCapabilities caps, bool filtering)
    {
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), caps), Columns);
        SortDescriptor[] sorts = filtering ? [] : NameDescending;
        FilterDescriptor[] filters = filtering ? [new("Name", FilterOperator.Equals, "Name 0001")] : [];
        paging.SetColumns(Columns, sorts, filters);
        paging.SetColumns(Columns.Select(column => column with { GetValue = static _ => "Other" }).ToArray(),
            sorts, filters);

        Assert.Equal(0, paging.QueryVersion);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(32)]
    public void Inline_Factory_Columns_Keep_The_Query_Despite_New_Object_Adapters(int queryCount)
    {
        var columns = InlineQueryColumns(100);
        var sorts = QuerySorts(queryCount);
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), DataSourceCapabilities.None), columns);
        paging.SetColumns(columns, sorts);
        var version = paging.QueryVersion;
        var rebuilt = InlineQueryColumns(200);
        Assert.NotSame(columns[0].GetValue, rebuilt[0].GetValue);
        paging.SetColumns(rebuilt, sorts);
        Assert.Equal(version, paging.QueryVersion);

        // A direct with-expression override must take precedence over the factory's identity.
        rebuilt[0] = rebuilt[0] with { GetValue = static item => -((Item)item).Id };
        paging.SetColumns(rebuilt, sorts);
        Assert.Equal(version + 1, paging.QueryVersion);
    }

    [Fact]
    public void Client_Query_Lookup_Switches_Between_Short_Long_And_Empty_Queries()
    {
        var columns = InlineQueryColumns(100);
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), DataSourceCapabilities.None), columns);
        List<SortDescriptor> sorts = [new("Name")];
        var filters = new List<FilterDescriptor>();
        paging.SetColumns(columns, sorts, filters);
        var version = paging.QueryVersion;

        foreach (var count in new[] { 31, 0, 31, 0 })
        {
            filters.Clear();
            filters.AddRange(QueryFilters(count + 1).Skip(1));
            columns = InlineQueryColumns(200);
            paging.SetColumns(columns, sorts, filters);
            Assert.Equal(++version, paging.QueryVersion);
            paging.SetColumns(InlineQueryColumns(300), sorts, filters);
            Assert.Equal(version, paging.QueryVersion);
            columns[0] = columns[0] with { GetValue = static item => ((Item)item).Id };
            paging.SetColumns(columns, sorts, filters);
            Assert.Equal(++version, paging.QueryVersion);
        }

        sorts.Clear();
        paging.SetColumns(columns, sorts, filters);
        Assert.Equal(++version, paging.QueryVersion);
        filters.AddRange(QueryFilters(32));
        paging.SetColumns(columns, sorts, filters);
        Assert.Equal(++version, paging.QueryVersion);
        paging.SetColumns(columns, sorts, filters);
        Assert.Equal(version, paging.QueryVersion);
        paging.SetColumns(columns.Take(8).ToArray(), sorts, filters);
        Assert.Equal(++version, paging.QueryVersion);
        paging.SetColumns(columns, sorts, filters);
        Assert.Equal(++version, paging.QueryVersion);
        paging.SetColumns(columns.ToArray(), sorts, filters);
        Assert.Equal(version, paging.QueryVersion);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(32)]
    public void Client_Query_Lookup_Keeps_The_First_Duplicate_Column(int queryCount)
    {
        var columns = InlineQueryColumns(100);
        var duplicate = columns[0] with { GetValue = static _ => "later" };
        columns = columns.Take(1).Append(duplicate).Concat(columns.Skip(1)).ToArray();
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), DataSourceCapabilities.None), columns);
        var sorts = QuerySorts(queryCount);
        paging.SetColumns(columns, sorts);
        var version = paging.QueryVersion;

        columns[1] = duplicate with { GetValue = static _ => "changed later" };
        paging.SetColumns(columns, sorts);
        Assert.Equal(version, paging.QueryVersion);
        columns[0] = columns[0] with { GetValue = static _ => "changed first" };
        paging.SetColumns(columns, sorts);
        Assert.Equal(++version, paging.QueryVersion);
        paging.SetColumns(columns.Skip(1).ToArray(), sorts);
        Assert.Equal(++version, paging.QueryVersion);
    }

    [Fact]
    public void Client_Query_Lookup_Column_Threshold_Does_Not_Invalidate_Unchanged_Fields()
    {
        var columns = InlineQueryColumns(100).Take(16).ToArray();
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), DataSourceCapabilities.None), columns);
        // Name is both sorted and filtered: 16 query items resolve to 15 distinct columns.
        var filters = QueryFilters(15);
        paging.SetColumns(columns, NameDescending, filters);
        var version = paging.QueryVersion;
        foreach (var count in new[] { 15, 16, 15, 16 })
        {
            paging.SetColumns(columns.Take(count).ToArray(), NameDescending, filters);
            Assert.Equal(version, paging.QueryVersion);
        }
    }

    [Fact]
    public void A_Factory_Formatter_Used_As_The_Getter_Is_A_Different_Query_Accessor()
    {
        FieldDescriptor column = Microsoft.UI.Reactor.Advanced.Factories.Column<Item>("Id", static item => item.Id, format: "N0");
        SortDescriptor[] sorts = [new("Id")];
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), DataSourceCapabilities.None), [column]);
        paging.SetColumns([column], sorts);
        var version = paging.QueryVersion;

        Func<object, object?> formatter = column.FormatValue!;
        Assert.Same(column.GetValue.Target, formatter.Target);
        paging.SetColumns([column with { GetValue = formatter }], sorts);

        Assert.Equal(version + 1, paging.QueryVersion);
    }

    [Fact]
    public async Task Replacing_A_Factory_Closure_Changes_The_Client_Query()
    {
        static FieldDescriptor[] Build(bool reverse) =>
            [Microsoft.UI.Reactor.Advanced.Factories.Column<Item>("Id", item => reverse ? -item.Id : item.Id)];
        SortDescriptor[] sorts = [new("Id")];
        var initial = Build(false);
        var paging = new DataGridPagingSource<Item>(new RecordingSource(CreateItems(3), DataSourceCapabilities.None), initial);
        paging.SetColumns(initial, sorts);
        var version = paging.QueryVersion;
        var first = await paging.GetPageAsync(new DataRequest { Sort = sorts }, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 0, 1, 2 }, first.Items.Select(item => item.Id));

        paging.SetColumns(Build(true), sorts);
        Assert.Equal(version + 1, paging.QueryVersion);
        var second = await paging.GetPageAsync(new DataRequest { Sort = sorts }, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 2, 1, 0 }, second.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Client_Fallback_Uses_Updated_Columns_For_The_Next_Query()
    {
        var inner = new RecordingSource(CreateItems(6), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner, [Columns[0]]);
        await paging.GetPageAsync(new DataRequest(), TestContext.Current.CancellationToken);

        paging.SetColumns(Columns);
        var page = await paging.GetPageAsync(new DataRequest
        {
            Sort = NameDescending,
            Filters = [new FilterDescriptor("Group", FilterOperator.Equals, "G1")],
        }, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 4, 1 }, page.Items.Select(i => i.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Client_Fallback_Keeps_The_Query_Column_Snapshot_Across_Await_And_Continuation(bool replaceInPlace)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inner = new RecordingSource(CreateItems(4), DataSourceCapabilities.None)
        {
            Gate = (_, _) => gate.Task,
        };
        var columns = Columns.ToArray();
        var paging = new DataGridPagingSource<Item>(inner, columns);
        var request = new DataRequest
        {
            PageSize = 2,
            Sort = [new SortDescriptor("Id")],
            Filters = [new FilterDescriptor("Id", FilterOperator.GreaterThan, 0)],
        };
        var pending = paging.GetPageAsync(request, TestContext.Current.CancellationToken);
        Assert.False(pending.IsCompleted);

        var replacement = new FieldDescriptor
        {
            Name = "Id", FieldType = typeof(int), GetValue = o => -((Item)o).Id,
        };
        if (replaceInPlace)
            columns[0] = replacement;
        else
            paging.SetColumns([replacement]);
        gate.SetResult();
        var first = await pending;
        Assert.Equal(new[] { 1, 2, 3 }, first.Items.Select(i => i.Id));

        var later = await paging.GetPageAsync(request with { ContinuationToken = "2" },
            TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 3 }, later.Items.Select(i => i.Id));
        Assert.Single(inner.Requests);

        var refreshed = await paging.GetPageAsync(request, TestContext.Current.CancellationToken);
        Assert.Empty(refreshed.Items);
        Assert.Equal(2, inner.Requests.Count);
    }

    [Theory]
    [InlineData("Rank")]
    [InlineData("Name")]
    public async Task Client_Sort_Uses_The_Hidden_Column_Accessor(string field)
    {
        var inner = new RecordingSource(CreateItems(4), DataSourceCapabilities.None);
        FieldDescriptor[] columns =
        [
            new() { Name = field, FieldType = typeof(int), GetValue = o => -((Item)o).Id },
        ];
        var state = new DataGridState<Item>(inner, columns, SelectionMode.None);
        state.HideColumn(field);
        state.ToggleSort(field);

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Empty(state.Columns);
        Assert.Equal(new[] { 3, 2, 1, 0 }, state.LoadedItems.Select(i => i.Id));
    }

    [Theory]
    [InlineData("Assignee")]
    [InlineData("Group")]
    public async Task Client_Filter_Uses_The_Hidden_Column_Accessor(string field)
    {
        var inner = new RecordingSource(CreateItems(4), DataSourceCapabilities.None);
        FieldDescriptor[] columns =
        [
            new() { Name = field, FieldType = typeof(string), GetValue = o => ((Item)o).Id % 2 == 0 ? "even" : "odd" },
        ];
        var state = new DataGridState<Item>(inner, columns, SelectionMode.None);
        state.HideColumn(field);
        state.SetFilter(new FilterDescriptor(field, FilterOperator.Equals, "even"));

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Empty(state.Columns);
        Assert.Equal(new[] { 0, 2 }, state.LoadedItems.Select(i => i.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Client_Fallback_Ignores_Fields_Without_A_Column(bool filter)
    {
        var inner = new RecordingSource(CreateItems(6), DataSourceCapabilities.None);
        var state = new DataGridState<Item>(inner, Columns.Where(c => c.Name != "Group").ToArray(), SelectionMode.None);
        // Group is a real CLR property, but isn't a declared column here.
        if (filter)
            state.SetFilter(new FilterDescriptor("Group", FilterOperator.Equals, "G1"));
        else
        {
            state.ToggleSort("Group");
            state.ToggleSort("Group");
        }

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(0, 6), state.LoadedItems.Select(i => i.Id));
    }

    [Theory]
    [InlineData(FilterOperator.Equals, 2, "2")]
    [InlineData(FilterOperator.NotEquals, 2, "0,1,3")]
    [InlineData(FilterOperator.Contains, "2", "2")]
    [InlineData(FilterOperator.GreaterThan, 1, "2,3")]
    [InlineData(FilterOperator.LessThan, 3, "1,2")]
    [InlineData(FilterOperator.IsNull, null, "0")]
    [InlineData(FilterOperator.IsNotNull, null, "1,2,3")]
    public async Task Client_Filter_Preserves_Operator_And_Null_Semantics(
        FilterOperator op, object? value, string expected)
    {
        var inner = new RecordingSource(CreateItems(4), DataSourceCapabilities.None);
        FieldDescriptor[] columns =
        [
            new() { Name = "Score", FieldType = typeof(int), GetValue = o => ((Item)o).Id == 0 ? null : ((Item)o).Id },
        ];
        var paging = new DataGridPagingSource<Item>(inner, columns);

        var page = await paging.GetPageAsync(new DataRequest
        {
            Filters = [new FilterDescriptor("Score", op, value)],
        }, TestContext.Current.CancellationToken);

        Assert.Equal(expected, string.Join(",", page.Items.Select(i => i.Id)));
    }

    [Fact]
    public async Task Client_Sort_Preserves_Multiple_Keys_After_An_Unknown_Field()
    {
        var inner = new RecordingSource(CreateItems(6), DataSourceCapabilities.None);
        FieldDescriptor[] columns =
        [
            new() { Name = "Parity", FieldType = typeof(int), GetValue = o => ((Item)o).Id % 2 },
            new() { Name = "Rank", FieldType = typeof(int), GetValue = o => ((Item)o).Id },
        ];
        var paging = new DataGridPagingSource<Item>(inner, columns);

        var page = await paging.GetPageAsync(new DataRequest
        {
            Sort = [new("Missing"), new("Parity"), new("Rank", SortDirection.Descending)],
        }, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 4, 2, 0, 5, 3, 1 }, page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Client_Filter_Uses_The_Request_Culture_With_Column_Accessors()
    {
        Item[] items = [new(0, "I", ""), new(1, "İ", ""), new(2, "ı", ""), new(3, "i", "")];
        FieldDescriptor[] columns =
        [
            new() { Name = "Label", FieldType = typeof(string), GetValue = o => ((Item)o).Name },
        ];
        var paging = new DataGridPagingSource<Item>(new RecordingSource(items, DataSourceCapabilities.None), columns);

        var page = await paging.GetPageAsync(new DataRequest
        {
            Filters = [new("Label", FilterOperator.Contains, "i")],
            Culture = global::System.Globalization.CultureInfo.GetCultureInfo("tr-TR"),
        }, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 1, 3 }, page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Client_Sort_Uses_The_Request_Culture_With_Column_Accessors()
    {
        Item[] items = [new(0, "z", ""), new(1, "ä", ""), new(2, "a", "")];
        FieldDescriptor[] columns =
        [
            new() { Name = "Label", FieldType = typeof(string), GetValue = o => ((Item)o).Name },
        ];
        var paging = new DataGridPagingSource<Item>(new RecordingSource(items, DataSourceCapabilities.None), columns);

        var page = await paging.GetPageAsync(new DataRequest
        {
            Sort = [new("Label")],
            Culture = global::System.Globalization.CultureInfo.GetCultureInfo("sv-SE"),
        }, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 2, 0, 1 }, page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Request_The_Source_Can_Run_Goes_Straight_To_It()
    {
        var inner = new RecordingSource(CreateItems(120),
            DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerFilter);
        FieldDescriptor[] columns =
        [
            new() { Name = "Name", FieldType = typeof(string), GetValue = _ => throw new InvalidOperationException("Client accessor must not run") },
        ];
        var paging = new DataGridPagingSource<Item>(inner, columns);
        var request = new DataRequest
        {
            PageSize = 50, ContinuationToken = "50", Sort = NameDescending,
            Filters = [new("Name", FilterOperator.Contains, "Name")],
        };

        var page = await paging.GetPageAsync(request, TestContext.Current.CancellationToken);

        Assert.Same(request, Assert.Single(inner.Requests));
        Assert.Equal(50, page.Items.Count);
        Assert.Equal(50, page.Items[0].Id);
    }

    [Fact]
    public async Task Client_Fallback_Reports_The_Rows_It_Shows_As_The_Total()
    {
        // A sort-only fallback used to report the source's own count, which overstates the rows
        // when the load is capped or the source counts differently.
        var inner = new RecordingSource(CreateItems(30), DataSourceCapabilities.None) { ReportedTotal = 5000 };
        var paging = new DataGridPagingSource<Item>(inner, Columns);

        var page = await paging.GetPageAsync(
            new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken);

        Assert.Equal(30, page.Items.Count);
        Assert.Equal(30, page.TotalCount);
    }

    [Fact]
    public async Task Client_Fallback_Later_Page_Reloads_After_A_Failed_Load()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None)
        {
            Failure = new InvalidOperationException("boom"),
        };
        var paging = new DataGridPagingSource<Item>(inner, Columns);
        await Assert.ThrowsAsync<InvalidOperationException>(() => paging.GetPageAsync(
            new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken));

        inner.Failure = null;
        var page = await paging.GetPageAsync(
            new DataRequest { PageSize = 50, ContinuationToken = "50", Sort = NameDescending },
            TestContext.Current.CancellationToken);

        Assert.Equal(2, inner.Requests.Count);
        Assert.Equal(69, page.Items[0].Id);
    }

    [Fact]
    public async Task Client_Sort_Loads_Every_Row_Once_And_Returns_Them_Sorted_In_The_First_Page()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner, Columns);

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
        var paging = new DataGridPagingSource<Item>(inner, Columns);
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
        var paging = new DataGridPagingSource<Item>(inner, Columns);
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
        var paging = new DataGridPagingSource<Item>(inner, Columns);
        await paging.GetPageAsync(new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken);

        var page = await paging.GetPageAsync(
            new DataRequest { PageSize = 50, ContinuationToken = "50", Sort = [new SortDescriptor("Name")] },
            TestContext.Current.CancellationToken);

        Assert.Equal(2, inner.Requests.Count);
        Assert.Equal(50, page.Items[0].Id);
    }

    [Fact]
    public async Task Paging_From_The_Source_Again_Releases_The_Client_Side_Result()
    {
        var inner = new RecordingSource(CreateItems(120), DataSourceCapabilities.None);
        var paging = new DataGridPagingSource<Item>(inner, Columns);
        await paging.GetPageAsync(new DataRequest { PageSize = 50, Sort = NameDescending }, TestContext.Current.CancellationToken);
        await paging.GetPageAsync(new DataRequest { PageSize = 50 }, TestContext.Current.CancellationToken);

        // The same sorted query again, a later page first: the earlier result is gone, so it reloads.
        await paging.GetPageAsync(
            new DataRequest { PageSize = 50, ContinuationToken = "50", Sort = NameDescending },
            TestContext.Current.CancellationToken);

        Assert.Equal(3, inner.Requests.Count);
    }

    [Fact]
    public async Task Client_Fallback_Sends_The_Source_Only_What_It_Can_Run()
    {
        var inner = new RecordingSource(CreateItems(9),
            DataSourceCapabilities.ServerSort | DataSourceCapabilities.ServerSearch);
        var paging = new DataGridPagingSource<Item>(inner, Columns);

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
        var paging = new DataGridPagingSource<Item>(inner, Columns);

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
    public async Task LoadDataAsync_Failed_First_Page_Faults_And_Surfaces_As_Load_Error()
    {
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount)
        {
            Failure = new InvalidOperationException("boom"),
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => state.LoadDataAsync(TestContext.Current.CancellationToken));

        Assert.Equal("boom", thrown.Message);
        var error = Assert.IsType<LoadState.Error>(state.RowsResource!.LoadState);
        Assert.Same(thrown, error.Exception);
        Assert.Equal(0, state.ItemCount);
        Assert.False(state.IsLoading);
    }

    [Fact]
    public async Task LoadDataAsync_First_Page_The_Source_Cancels_Faults_Instead_Of_Hanging()
    {
        // An HTTP timeout, say: the source's own cancellation, not the caller's.
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount)
        {
            Gate = async (_, _) => { await Task.Yield(); throw new TaskCanceledException("timed out"); },
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);

        var load = state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Same(load, await Task.WhenAny(load, Task.Delay(5000, TestContext.Current.CancellationToken)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        Assert.IsType<LoadState.Error>(state.RowsResource!.LoadState);
        Assert.Equal(0, state.ItemCount);
        Assert.False(state.IsLoading);
    }

    [Fact]
    public async Task LoadDataAsync_Replaced_By_A_Newer_Load_Completes()
    {
        var release = new TaskCompletionSource();
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount)
        {
            Gate = (_, ct) => release.Task.WaitAsync(ct),
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);
        var first = state.LoadDataAsync(TestContext.Current.CancellationToken);

        inner.Gate = null;
        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Same(first, await Task.WhenAny(first, Task.Delay(5000, TestContext.Current.CancellationToken)));
        await first;
        Assert.Equal(10, state.ItemCount);
        release.SetResult();
    }

    [Fact]
    public async Task LoadDataAsync_Replaced_By_A_Renderer_Resource_Completes()
    {
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount)
        {
            Gate = (_, ct) => Task.Delay(Timeout.Infinite, ct),
        };
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);
        var load = state.LoadDataAsync(TestContext.Current.CancellationToken);

        inner.Gate = null;
        var ctx = new RenderContext();
        ctx.BeginRender(() => { });
        var resource = ctx.UseDataSource(state.PagingSource, new DataRequest { PageSize = 50 }, new QueryCache(),
            new InfiniteResourceOptions(PageSize: 50), new InlineDispatcher());
        state.SetHookResource(resource);

        Assert.Same(load, await Task.WhenAny(load, Task.Delay(5000, TestContext.Current.CancellationToken)));
        await load;
        Assert.Same(resource, state.RowsResource);
    }

    [Fact]
    public async Task Refreshing_A_Loaded_State_Reloads_Its_Rows()
    {
        var inner = new RecordingSource(CreateItems(10), DataSourceCapabilities.ServerCount);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);
        var before = state.RowsResource;

        inner.Items = CreateItems(10).Select(i => i with { Name = "fresh" }).ToList();
        before!.Refresh();

        Assert.NotSame(before, state.RowsResource);
        Assert.Equal("fresh", state.GetItemAt(0)!.Name);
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
        Assert.Null(state.RowsResource);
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
    public async Task EnsureRangeLoaded_Fetches_Nothing_For_A_Loaded_Range()
    {
        var inner = new RecordingSource(CreateItems(1000), DataSourceCapabilities.ServerCount);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None, blockSize: 20);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);
        state.EnsureRangeLoaded(100, 110);
        var resource = state.RowsResource;
        inner.Requests.Clear();

        state.EnsureRangeLoaded(100, 110);

        Assert.Empty(inner.Requests);
        Assert.Same(resource, state.RowsResource);
    }

    [Fact]
    public async Task Rows_In_View_Stay_Loaded_While_Scrolling_Evicts_Others()
    {
        var inner = new RecordingSource(CreateItems(10_000), DataSourceCapabilities.ServerCount);
        var state = new DataGridState<Item>(inner, Columns, SelectionMode.None, blockSize: 10);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        // Fill the page cap with pages 0..19.
        for (int p = 0; p < 19; p++)
            state.EnsureRangeLoaded(p * 10 + 5, p * 10 + 5);
        Assert.True(state.IsItemLoaded(0));
        Assert.True(state.IsItemLoaded(199));

        // Rows 0..10 come back into view (pages 0 and 1), then the user jumps far ahead.
        state.EnsureRangeLoaded(0, 0);
        state.EnsureRangeLoaded(5000, 5000);

        Assert.True(state.IsItemLoaded(0));
        Assert.True(state.IsItemLoaded(15));
        Assert.False(state.IsItemLoaded(20));
        Assert.True(state.LoadedItems.Count <= DataGridState<Item>.MaxLoadedPages * 10);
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

    // ── Value-type rows ──────────────────────────────────────────

    private sealed class IntSource(int count, DataSourceCapabilities caps) : IDataSource<int>
    {
        public Exception? Failure { get; set; }
        public DataSourceCapabilities Capabilities => caps;
        public RowKey GetRowKey(int item) => item;

        public Task<DataPage<int>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
        {
            if (Failure is { } failure) return Task.FromException<DataPage<int>>(failure);
            var offset = request.ContinuationToken is { } t ? int.Parse(t) : 0;
            var page = Enumerable.Range(offset, Math.Max(0, Math.Min(request.PageSize, count - offset))).ToList();
            var end = offset + page.Count;
            return Task.FromResult(new DataPage<int>(page, end < count ? end.ToString() : null,
                caps.HasFlag(DataSourceCapabilities.ServerCount) ? count : null));
        }
    }

    private static readonly FieldDescriptor[] IntColumns =
    [
        new FieldDescriptor { Name = "Value", FieldType = typeof(int), GetValue = o => (int)o, IsReadOnly = true },
    ];

    [Fact]
    public async Task Client_Fallback_Uses_Column_Accessors_For_Value_Type_Rows()
    {
        var state = new DataGridState<int>(new IntSource(6, DataSourceCapabilities.None), IntColumns,
            SelectionMode.None);
        state.ToggleSort("Value");
        state.ToggleSort("Value");
        state.SetFilter(new("Value", FilterOperator.GreaterThan, 1));

        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new[] { 5, 4, 3, 2 }, state.LoadedItems);
    }

    [Fact]
    public async Task Value_Type_Rows_Tell_Unloaded_Rows_From_Loaded_Ones()
    {
        var state = new DataGridState<int>(new IntSource(1000, DataSourceCapabilities.ServerCount), IntColumns,
            SelectionMode.Multiple, blockSize: 20);
        await state.LoadDataAsync(TestContext.Current.CancellationToken);

        // Row 0 holds a legitimate default value; row 500 is on a page nobody requested.
        Assert.True(state.IsItemLoaded(0));
        Assert.Equal("0", state.GetRowKeyAt(0));
        Assert.False(state.IsItemLoaded(500));
        Assert.Null(state.GetRowKeyAt(500));
        Assert.Equal(20, state.LoadedItems.Count);
        Assert.Equal(-1, state.GetRowIndex(500));
    }

    [Fact]
    public async Task Value_Type_Rows_Failed_First_Page_Leaves_No_Rows()
    {
        var state = new DataGridState<int>(
            new IntSource(100, DataSourceCapabilities.None) { Failure = new InvalidOperationException("boom") },
            IntColumns, SelectionMode.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => state.LoadDataAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, state.ItemCount);
    }
}

